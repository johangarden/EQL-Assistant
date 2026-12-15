using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EQLOverlay.Interop;
using EQLOverlay.Services;

namespace EQLOverlay.Views;

/// <summary>
/// Raid progression viewer: targets grouped by zone tier, with kill counts and
/// last-kill dates. A killed target unfolds into its full kill history — when,
/// difficulty, time-to-kill, what dropped — with a "fight ↗" jump into the DPS
/// history for kills recorded live. Refreshes itself while open.
/// </summary>
public partial class RaidKillsWindow : Window
{
    public sealed record BadgeVm(string Text, Brush Bg, Brush Fg, Brush? Line = null)
    {
        public Brush LineBrush => Line ?? Brushes.Transparent;
    }
    public sealed record KillDetailVm(string Header, string ItemsText, Brush ItemsBrush,
        Visibility FightVisibility, DateTime FightEndedAt, string FightLabel);
    public sealed record KillRow(string Name, string Detail, Brush NameBrush, FontWeight Weight,
        List<BadgeVm> Badges, string Chevron, Visibility DetailsVisibility, List<KillDetailVm> Details,
        Geometry? Glyph, Brush GlyphBrush, Brush GlyphBg, Brush GlyphRing, string Monogram,
        double GlyphOpacity, WayVm? Way = null)
    {
        public bool Expandable => Chevron.Length > 0;
        /// <summary>The fixed columns exist for the rows that have something in them.</summary>
        public Visibility PillsVisibility => Badges.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        public double DetailWidth => Badges.Count > 0 ? 182 : 24;
        public Visibility WayVisibility => Way is null ? Visibility.Collapsed : Visibility.Visible;
    }
    public sealed record TierRow(string Title, Visibility ClearedVisibility, List<KillRow> Rows, WayVm? Way = null)
    {
        public Visibility WayVisibility => Way is null ? Visibility.Collapsed : Visibility.Visible;
    }
    /// <summary>The way in to the rows under it: the tag, the zone, a note and the /way chip ("" = no location known).</summary>
    public sealed record WayVm(string Tag, Brush TagFg, Brush TagLine, string Zone, string Note, string Way, bool Copied)
    {
        public string ChipText => Copied ? "copied \u2713" : Way;
        public Brush ChipFg => Copied ? BadgeOnFg : ChipInk;
        public Brush ChipBg => Copied ? BadgeOnBg : SegOnBg;
        public Brush ChipLine => Copied ? CopiedLine : ChipEdge;
        public Visibility ChipVisibility => Way.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private readonly RaidKills _raids;
    private readonly DispatcherTimer _tick;
    private readonly HashSet<string> _expanded = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Set by the opener: jump to a fight (EndedAt + Label) in the DPS history.</summary>
    public Action<DateTime, string>? OpenFightRequested { get; set; }

    private const int MaxDetailKills = 15;

    private static readonly Brush KilledFg = Freeze(Color.FromRgb(0x81, 0xC7, 0x84));
    private static readonly Brush UnkilledFg = Freeze(Color.FromRgb(0x6E, 0x7C, 0x93));
    private static readonly Brush BadgeOnBg = Freeze(Color.FromRgb(0x1F, 0x6B, 0x2E));
    private static readonly Brush BadgeOnFg = Freeze(Color.FromRgb(0xC9, 0xF0, 0xD2));
    private static readonly Brush BadgeOffBg = Freeze(Color.FromRgb(0x20, 0x29, 0x3A));
    private static readonly Brush BadgeOffFg = Freeze(Color.FromRgb(0x5C, 0x6B, 0x82));
    private static readonly Brush BadgeTopLine = Freeze(Color.FromRgb(0xE8, 0xC1, 0x5A));
    private static readonly Brush ItemsFg = Freeze(Color.FromRgb(0x8F, 0xA6, 0xC4));
    private static readonly Brush NoItemsFg = Freeze(Color.FromRgb(0x5C, 0x6B, 0x82));
    private static readonly Brush SegOnBg = Freeze(Color.FromRgb(0x16, 0x28, 0x3E));
    private static readonly Brush SegOnFg = Freeze(Color.FromRgb(0x4F, 0xC3, 0xF7));
    private static readonly Brush SegOffFg = Freeze(Color.FromRgb(0x7F, 0x93, 0xAD));
    private static readonly Brush VoidFg = Freeze(Color.FromRgb(0x4D, 0xB6, 0xAC));
    private static readonly Brush VoidLine = Freeze(Color.FromRgb(0x2C, 0x6B, 0x66));
    private static readonly Brush NoVoidFg = Freeze(Color.FromRgb(0xFF, 0xB7, 0x4D));
    private static readonly Brush NoVoidLine = Freeze(Color.FromRgb(0x7A, 0x5A, 0x2A));
    private static readonly Brush ChipInk = Freeze(Color.FromRgb(0x9F, 0xD8, 0xF5));
    private static readonly Brush ChipEdge = Freeze(Color.FromRgb(0x2E, 0x55, 0x76));
    private static readonly Brush CopiedLine = Freeze(Color.FromRgb(0x2E, 0x8B, 0x45));

    /// <summary>This-week (the loot lockout window) vs all-time. Week default:
    /// the lockout is the question you open this window to answer.</summary>
    private bool _weekMode = true;

    /// <summary>The era tab: "classic" or "kunark". Opens on Kunark once a Kunark target has died.</summary>
    private string _era = "classic";
    private string _copied = "";
    private DateTime _copiedAt;

    public RaidKillsWindow(RaidKills raids)
    {
        InitializeComponent();
        _raids = raids;
        if (raids.GetView().Any(t => RaidKills.EraOf(t.Name) == "kunark" && t.Killed > 0)) _era = "kunark";
        RenderMenu();
        DialogPlacement.Persist(this, "raidkills");
        TitleRow.Children.Insert(0, DialogPlacement.Pin(this, "raidkills"));
        WindowTheme.ApplyDark(this);

        _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _tick.Tick += (_, _) => Refresh();
        _tick.Start();

        Loaded += (_, _) => Refresh();
        Closed += (_, _) => _tick.Stop();
    }

    private void RenderMenu() => MenuTabs.Render(MenuRow, new[]
    {
        new MenuTabs.Item("classic", "Classic"),
        new MenuTabs.Item("kunark", "Kunark"),
    }, _era, ShowEra);

    /// <summary>Switch the era tab ("classic" / "kunark").</summary>
    public void ShowEra(string era)
    {
        _era = era.Equals("kunark", StringComparison.OrdinalIgnoreCase) ? "kunark" : "classic";
        RenderMenu();
        Refresh();
    }

    /// <summary>Selftest: the tab, the cards as drawn, the title's count.</summary>
    internal string EraForTest => _era;
    internal IReadOnlyList<TierRow> TiersForTest => (TiersControl.ItemsSource as IEnumerable<TierRow>)?.ToList() ?? new List<TierRow>();
    internal string SummaryForTest => SummaryText.Text;
    /// <summary>Selftest: a chip was clicked (the clipboard stays out of it).</summary>
    internal void MarkCopiedForTest(string way) { _copied = way; _copiedAt = DateTime.Now; Refresh(); }

    private WayVm ToVm(RaidKills.Entrance e)
    {
        string way = e.Way ?? "";
        return new WayVm(e.Voidling ? "VOIDLING" : "NO VOIDLING", e.Voidling ? VoidFg : NoVoidFg, e.Voidling ? VoidLine : NoVoidLine,
            e.Zone, e.Note, way, way.Length > 0 && way == _copied && (DateTime.Now - _copiedAt).TotalSeconds < 2.5);
    }

    private void Way_Click(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not WayVm vm || vm.Way.Length == 0) return;
        try { Clipboard.SetText(vm.Way); } catch { /* clipboard busy — nothing to do */ }
        _copied = vm.Way; _copiedAt = DateTime.Now;
        e.Handled = true;
        Refresh();
    }

    private void WeekBtn_Click(object sender, MouseButtonEventArgs e) { _weekMode = true; Refresh(); }
    private void AllBtn_Click(object sender, MouseButtonEventArgs e) { _weekMode = false; Refresh(); }

    private void Refresh()
    {
        (DateTime weekStart, DateTime nextReset) = RaidKills.WeekBoundsLocal(DateTime.Now);
        DateTime? since = _weekMode ? weekStart : null;

        WeekBtn.Background = _weekMode ? SegOnBg : Brushes.Transparent;
        WeekBtnText.Foreground = _weekMode ? SegOnFg : SegOffFg;
        WeekBtnText.FontWeight = _weekMode ? FontWeights.SemiBold : FontWeights.Normal;
        AllBtn.Background = _weekMode ? Brushes.Transparent : SegOnBg;
        AllBtnText.Foreground = _weekMode ? SegOffFg : SegOnFg;
        AllBtnText.FontWeight = _weekMode ? FontWeights.Normal : FontWeights.SemiBold;

        // The tab's own tiers, and the count that goes with them.
        var view = _raids.GetView(since).Where(t => RaidKills.EraOf(t.Name) == _era).ToList();
        int killed = view.Sum(t => t.Killed), total = view.Sum(t => t.Targets.Count);
        SummaryText.Text = _weekMode
            ? $"{killed} / {total} this week"
            : $"{killed} / {total} defeated";

        var left = nextReset - DateTime.Now;
        ResetText.Text = _weekMode
            ? $"resets in {(int)left.TotalDays}d {left.Hours}h (Tue 08:00 Pacific)"
            : "";

        var cards = view.Select(t =>
        {
          RaidKills.Entrance? above = null; // the way in already drawn over the rows so far
          return new TierRow(
            $"{t.Name}  ({t.Killed}/{t.Targets.Count})",
            t.Cleared ? Visibility.Visible : Visibility.Collapsed,
            t.Targets.Select(x =>
            {
                // One strip per run of targets that share a way in (the three Skyfire dragons).
                var entrance = RaidKills.EntranceOf(x.Name);
                WayVm? way = entrance is not null && entrance != above ? ToVm(entrance) : null;
                above = entrance;
                bool killed = x.Count > 0;
                bool expanded = killed && _expanded.Contains(x.Name);
                int drops = killed
                    ? _raids.KillsFor(x.Name, since).Sum(k => k.Items.Sum(i => i.Count)) : 0;
                var badge = RaidGlyphs.For(x.Name);
                var c = badge.Tint;
                return new KillRow(
                    x.Name,
                    killed
                        ? $"{x.Count}× · last {x.Last:dd MMM yyyy}{(drops > 0 ? $" · {drops} drops" : "")}"
                        : "—",
                    killed ? KilledFg : UnkilledFg,
                    killed ? FontWeights.SemiBold : FontWeights.Normal,
                    // Killed chips carry their count ("D2 ×3"); the single tier
                    // with the most kills wears a gold frame (owner, 22 Sep).
                    killed
                        ? Enumerable.Range(0, 5).Select(d => new BadgeVm(
                            x.Tiers.Contains(d) ? $"D{d} ×{x.CountOn(d)}" : $"D{d}",
                            x.Tiers.Contains(d) ? BadgeOnBg : BadgeOffBg,
                            x.Tiers.Contains(d) ? BadgeOnFg : BadgeOffFg,
                            x.TopTier == d ? BadgeTopLine : null)).ToList()
                        : new List<BadgeVm>(),
                    killed ? (expanded ? "▾" : "▸") : "",
                    expanded ? Visibility.Visible : Visibility.Collapsed,
                    expanded ? BuildDetails(x.Name, since) : new List<KillDetailVm>(),
                    badge.Glyph,
                    Freeze(c),
                    Freeze(Color.FromArgb(40, c.R, c.G, c.B)),
                    Freeze(Color.FromArgb(96, c.R, c.G, c.B)),
                    badge.Monogram ?? "",
                    killed ? 1.0 : 0.35, // unearned targets show a faded tease
                    way);
            }).ToList());
        }).ToList();
        // Veeshan's Peak keeps its place until the boss names are known (owner, 15 Dec: "keep the VP card").
        if (_era == "kunark" && !view.Any(t => t.Name.Equals(RaidKills.VeeshansPeakTier, StringComparison.OrdinalIgnoreCase)))
            cards.Add(new TierRow($"{RaidKills.VeeshansPeakTier}  (names to come)", Visibility.Collapsed, new List<KillRow>(),
                ToVm(RaidKills.VeeshansPeakEntrance)));
        TiersControl.ItemsSource = cards;
    }

    /// <summary>One line per recorded kill, newest first: timestamp · difficulty
    /// · time-to-kill (when the fight was captured live) · the drops.</summary>
    private List<KillDetailVm> BuildDetails(string name, DateTime? since)
    {
        var list = new List<KillDetailVm>();
        var kills = _raids.KillsFor(name, since);
        foreach (var k in kills.Take(MaxDetailKills))
        {
            var parts = new List<string> { $"{k.When:ddd dd MMM yyyy HH:mm}", $"D{k.D}" };
            if (!string.IsNullOrEmpty(k.Zone)) parts.Add(k.Zone);
            if (k.FightSeconds > 0) parts.Add($"killed in {Ttk(k.FightSeconds)}");

            string items = k.Items.Count == 0
                ? "no drops recorded"
                : string.Join("    ", k.Items.Select(i =>
                    $"• {i.Item}{(i.Count > 1 ? $" ×{i.Count}" : "")} ({i.Kind.ToLowerInvariant()})"));

            list.Add(new KillDetailVm(
                string.Join(" · ", parts), items,
                k.Items.Count == 0 ? NoItemsFg : ItemsFg,
                k.FightEndedAt is not null && OpenFightRequested is not null
                    ? Visibility.Visible : Visibility.Collapsed,
                k.FightEndedAt ?? default,
                k.FightLabel ?? ""));
        }
        if (kills.Count > MaxDetailKills)
            list.Add(new KillDetailVm($"… and {kills.Count - MaxDetailKills} earlier kill(s)",
                "", NoItemsFg, Visibility.Collapsed, default, ""));
        return list;
    }

    private static string Ttk(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}"
            : $"{ts.Minutes}:{ts.Seconds:00}";
    }

    private void Row_Click(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not KillRow row || !row.Expandable) return;
        if (!_expanded.Remove(row.Name)) _expanded.Add(row.Name);
        Refresh();
    }

    private void Fight_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is KillDetailVm vm && vm.FightLabel.Length > 0)
            OpenFightRequested?.Invoke(vm.FightEndedAt, vm.FightLabel);
    }

    private static Brush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
