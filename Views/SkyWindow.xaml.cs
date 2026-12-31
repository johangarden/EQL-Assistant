using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EQLOverlay.Interop;
using EQLOverlay.Services;

namespace EQLOverlay.Views;

/// <summary>
/// Plane of Sky quest browser: class filter + search, quests sorted
/// closest-to-done, have/need chips per turn-in item with dropper tooltips,
/// reward stats on hover, and a manual/automatic completion checkmark.
/// </summary>
public partial class SkyWindow : Window
{
    private readonly SkyQuests _sky;
    private bool _initializing = true;

    private static readonly Brush HaveBg = Freeze(Color.FromRgb(0x1F, 0x6B, 0x2E));
    private static readonly Brush HaveFg = Freeze(Color.FromRgb(0xC9, 0xF0, 0xD2));
    private static readonly Brush PartBg = Freeze(Color.FromRgb(0x5A, 0x46, 0x1B));
    private static readonly Brush PartFg = Freeze(Color.FromRgb(0xFF, 0xE0, 0x82));
    private static readonly Brush NeedBg = Freeze(Color.FromRgb(0x20, 0x29, 0x3A));
    private static readonly Brush NeedFg = Freeze(Color.FromRgb(0x7F, 0x93, 0xAD));
    private static readonly Brush DoneFg = Freeze(Color.FromRgb(0x81, 0xC7, 0x84));
    private static readonly Brush OpenFg = Freeze(Color.FromRgb(0xDC, 0xE6, 0xF5));

    /// <param name="Where">Where the held copies sit per the inventory dump
    /// ("in General 11-Slot 9"; "" when none held or no dump) — owner request,
    /// 11 Sep: "I can't find the items that are ready for turn-in".</param>
    public sealed record ChipVm(string Name, string CountText, string Sub, Brush Bg, Brush Fg,
        string Tip, string Url, string Where = "");

    private List<InventoryStore.CarryRow>? _chipInv;

    /// <summary>The chip's "in …" text: up to two dump locations for the held
    /// copies, "+N more" beyond, tier-tolerant on the name; "" when nothing is
    /// held, no dump exists, or the dump doesn't list the item (moved after
    /// the dump — run /outputfile inventory again).</summary>
    public static string WhereText(IReadOnlyList<InventoryStore.CarryRow>? inv, string item, int held)
    {
        if (inv is null || held <= 0) return "";
        string key = FocusEffects.ItemKey(item);
        var spots = inv.Where(r => FocusEffects.ItemKey(r.Name) == key && !r.Name.EndsWith("(Exaltation)", StringComparison.Ordinal))
            .Select(r => r.Count > 1 ? $"{r.Location} ×{r.Count}" : r.Location)
            .ToList();
        if (spots.Count == 0) return "";
        return "in " + string.Join(", ", spots.Take(2)) + (spots.Count > 2 ? $" +{spots.Count - 2} more" : "");
    }

    // The REWARD wears its wiki icon (the same embedded set the Character
    // window draws) — the drop rows stay text-only, by owner taste.
    private static readonly Lazy<ItemStats> SharedItemStats = new(() => new ItemStats());

    /// <summary>A chip is a door to the item's wiki page.</summary>
    private void Chip_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ChipVm { Url.Length: > 0 } vm) return;
        OpenUrl(vm.Url);
        e.Handled = true;
    }

    /// <summary>The reward line opens the item's eqlwiki page (owner, 23 Sep).</summary>
    private void Reward_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not QuestVm { Reward.Length: > 0 } vm) return;
        OpenUrl(WikiUrl(vm.Reward));
        e.Handled = true;
    }

    internal static void OpenUrl(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { /* no browser is not our problem to solve */ }
    }

    /// <summary>The eqlwiki page for a name — pages live at the site ROOT,
    /// spaces spelled as underscores.</summary>
    internal static string WikiUrl(string name) =>
        "https://eqlwiki.com/" + Uri.EscapeDataString(name.Trim().Replace(' ', '_'));

    /// <summary>One class badge: glyph (or ALL-text) ring + completion arc.</summary>
    public sealed record BadgeVm(string ClassName, string Abbr, string CountText, string Tip,
        Brush Ring, Brush Ink, Brush SelBg, Geometry? Arc, Visibility DoneVisibility,
        Geometry? Glyph,
        Brush? FillBg = null, Brush? CountFg = null, Brush? LabelFg = null, bool CountBold = false,
        Visibility MineVisibility = Visibility.Hidden, Visibility SepVisibility = Visibility.Collapsed,
        string CapText = "")
    {
        public Visibility CapVisibility => CapText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        public FontWeight CountWeight => CountBold ? FontWeights.Bold : FontWeights.Normal;
        public Visibility AbbrVisibility => Glyph is null ? Visibility.Visible : Visibility.Collapsed;

        /// <summary>Class abbreviation over the icon (these aren't the game's
        /// icons, so the name rides along); ALL names itself in the ring.</summary>
        public string TopLabel => Glyph is null ? "" : Abbr;
    }

    // The 16 Sky test classes, each with a fixed badge tint (decoration — the
    // abbreviation is the identifier; tooltips carry the full name).
    internal static readonly (string Name, string Abbr, string Hex)[] ClassBadges =
    {
        ("Warrior", "WAR", "#C97C5D"), ("Cleric", "CLR", "#EFE3B0"),
        ("Paladin", "PAL", "#EFA9C4"), ("Ranger", "RNG", "#6FBF73"),
        ("Shadow Knight", "SHD", "#A883D9"), ("Druid", "DRU", "#C9A15C"),
        ("Monk", "MNK", "#9FD9C3"), ("Bard", "BRD", "#E8C15A"),
        ("Rogue", "ROG", "#F2E063"), ("Shaman", "SHM", "#6FD3D3"),
        ("Necromancer", "NEC", "#86E0B0"), ("Wizard", "WIZ", "#6FA8F0"),
        ("Magician", "MAG", "#E06060"), ("Enchanter", "ENC", "#C883E8"),
        ("Beastlord", "BST", "#D9A06F"), ("Berserker", "BER", "#E07F7F"),
    };

    /// <summary>The selected class filter; "" = all quests.</summary>
    private string _selectedClass = "";

    public sealed record QuestVm(SkyQuests.SkyQuest Quest, string Title, string Subtitle,
        string Reward, string RewardStats, string Slot, string ProgressText, Brush ProgressBrush,
        bool Done, double CardOpacity, List<ChipVm> Chips, bool Tracked, ImageSource? RewardIcon)
    {
        public Visibility SlotVisibility => Slot.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        public Visibility RewardIconVis => RewardIcon is null ? Visibility.Collapsed : Visibility.Visible;
        public string TrackText => Tracked ? "★" : "☆";
        // Done cards keep a ghost star so titles stay aligned; it does nothing.
        public Brush TrackFg => Done ? TrackGhostFg : Tracked ? TrackOnFg : TrackOffFg;
    }

    private static readonly Brush TrackOnFg = Freeze(Color.FromRgb(0xE8, 0xC1, 0x5A));
    private static readonly Brush TrackOffFg = Freeze(Color.FromRgb(0x9F, 0xB4, 0xD0));
    private static readonly Brush TrackGhostFg = Freeze(Color.FromRgb(0x3A, 0x45, 0x60));

    private void Track_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is QuestVm { Done: false } vm)
            _sky.SetTracked(vm.Quest, !vm.Tracked);
    }

    /// <summary>Your /who class abbreviations ("SHD/SHM/NEC"), for the MINE badge.</summary>
    private readonly Func<string>? _classesProvider;

    /// <summary>The MINE filter: your /who classes as quest class names joined
    /// with '|' — "" when no /who is known yet.</summary>
    private string MineFilter()
    {
        string abbrs = _classesProvider?.Invoke() ?? "";
        var names = abbrs.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(a => ClassBadges.FirstOrDefault(b => b.Abbr.Equals(a.Trim(), StringComparison.OrdinalIgnoreCase)).Name)
            .Where(n => !string.IsNullOrEmpty(n))
            .ToList();
        return string.Join("|", names);
    }

    private string _pack = "sky";
    private readonly QuestLines? _lines;

    public SkyWindow(SkyQuests sky, Func<string?>? inventoryDumpFile = null, Func<string>? classesProvider = null,
        QuestLines? lines = null)
    {
        InitializeComponent();
        _lines = lines;
        RenderMenu();
        DialogPlacement.Persist(this, "sky");
        TitleRow.Children.Insert(0, DialogPlacement.Pin(this, "sky"));
        WindowTheme.ApplyDark(this);
        _sky = sky;
        _dumpFile = inventoryDumpFile;
        _classesProvider = classesProvider;

        // Slots split into tokens — "FACE BACK" filters under both FACE and BACK.
        SlotBox.ItemsSource = new[] { "All slots" }
            .Concat(_sky.Quests.SelectMany(q => q.Slot.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s))
            .ToList();
        SlotBox.SelectedIndex = 0;

        _sky.Changed += OnSkyChanged;
        Closed += (_, _) => _sky.Changed -= OnSkyChanged;

        _initializing = false;
        Refresh();
    }

    private void OnSkyChanged() => Dispatcher.BeginInvoke(Refresh);

    private void RenderMenu()
    {
        var items = new List<MenuTabs.Item> { new("sky", "Plane of Sky · class quests") };
        if (_lines is not null && _lines.QuestsIn("").Count > 0)
            items.Add(new MenuTabs.Item("lines", "Notable quests", Tip: "Multi-step weapon quests from eqlwiki, tracked from your log"));
        if (_lines is not null && _lines.QuestsIn("epics").Count > 0)
            items.Add(new MenuTabs.Item("epics", "Epics", Tip: "The class epics, part by part — from eqlwiki's walkthroughs, tracked from your log"));
        else
            items.Add(new MenuTabs.Item("epics", "Epics · when the game gets them", Soon: true, Tip: "EQ Legends has no epic quests yet"));
        if (_lines is not null && _lines.QuestsIn("cabilis").Count > 0)
            items.Add(new MenuTabs.Item("cabilis", "Trials of Cabilis", Tip: "Kunark's six Cabilis class quest lines — Greenmist, the Whistling Fists and their kin — from eqlwiki, tracked from your log"));
        MenuTabs.Render(MenuRow, items, _pack, ShowPack);
    }

    /// <summary>Switch the window between its packs: the Sky pieces or the
    /// Notable quests view — one shows, the other collapses.</summary>
    /// <summary>Renders: pick a status filter ("all" shows every card on an empty ledger).</summary>
    internal void ShowHousekeepingForTest(bool openAll)
    {
        _view = "house";
        _houseOpenAllForTest = openAll;
        Refresh();
    }
    private bool _houseOpenAllForTest;

    internal void ShowStatusForTest(string tag)
    {
        foreach (var item in StatusBox.Items)
            if (item is ComboBoxItem { Tag: string t } cbi && t == tag) { StatusBox.SelectedItem = cbi; break; }
        Refresh();
    }

    public void ShowPack(string pack)
    {
        if (pack != "sky" && _lines is null) return;
        if (QuestLines.IsClassPack(pack) && _lines!.QuestsIn(pack).Count == 0) return;
        _pack = pack;
        RenderMenu();
        bool sky = pack == "sky";
        var v = sky ? Visibility.Visible : Visibility.Collapsed;
        SkyHint.Visibility = v;
        BadgesControl.Visibility = v;
        SkyPills.Visibility = v;
        FiltersRow.Visibility = v;
        if (sky)
        {
            LinesView.Visibility = Visibility.Collapsed;
            Refresh();
        }
        else
        {
            QuestsScroll.Visibility = IsleScroll.Visibility = HouseScroll.Visibility = Visibility.Collapsed;
            LinesView.Visibility = Visibility.Visible;
            bool epics = QuestLines.IsClassPack(pack);
            LinesView.Pack = epics ? pack : "";
            LinesView.Attach(_lines!, _dumpFile, _classesProvider);
            var inPack = _lines!.QuestsIn(LinesView.Pack);
            int active = inPack.Count(q => !_lines.IsComplete(q) && _lines.DoneCount(q) > 0);
            if (epics)
            {
                var mine = (_classesProvider?.Invoke() ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                int fit = inPack.Count(q => q.Classes.Any(c => mine.Contains(c, StringComparer.OrdinalIgnoreCase)));
                string one = pack == "epics" ? "epic" : "trial";
                SummaryText.Text = active > 0 ? $"{active} {one}{(active == 1 ? "" : "s")} in progress"
                    : fit > 0 ? $"{fit} {one}{(fit == 1 ? "" : "s")} fit{(fit == 1 ? "s" : "")} your combo"
                    : pack == "epics" ? $"{inPack.Count} class epics" : $"{inPack.Count} class trials";
            }
            else
                SummaryText.Text = active > 0 ? $"{active} line{(active == 1 ? "" : "s")} in progress" : $"{inPack.Count} quest lines";
        }
    }

    public string Pack => _pack;
    internal QuestLinesView LinesViewForTest => LinesView;

    private void Filters_Changed(object sender, RoutedEventArgs e) => Refresh();

    private void Done_Checked(object sender, RoutedEventArgs e) => SetDone(sender, true);
    private void Done_Unchecked(object sender, RoutedEventArgs e) => SetDone(sender, false);

    private void SetDone(object sender, bool done)
    {
        if (_initializing) return;
        if ((sender as FrameworkElement)?.DataContext is not QuestVm vm) return;
        if (done && !ConfirmDialog.Show(this, "Mark quest complete",
            $"Mark '{vm.Quest.Name}' as done?\n\nIt leaves the open list (and drops its ★ hunt, "
            + "if tracked). The reward line in the log normally checks this off by itself.",
            "Mark done", "Cancel"))
        {
            Refresh(); // snap the checkbox back — nothing changed
            return;
        }
        _sky.SetCompleted(vm.Quest, done);
    }

    private void Badge_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not BadgeVm vm) return;
        _selectedClass = vm.ClassName;
        Refresh();
    }

    /// <summary>A completion arc: from 12 o'clock, clockwise, done/total of the
    /// ring (radius 17 in the badge's 38px box). Full = the whole circle.</summary>
    internal static Geometry? BuildArc(int done, int total)
    {
        if (done <= 0 || total <= 0) return null;
        const double cx = 19, cy = 19, r = 17;
        double f = Math.Min(1.0, (double)done / total);
        if (f >= 1.0) return new EllipseGeometry(new Point(cx, cy), r, r);
        double angle = -Math.PI / 2 + f * 2 * Math.PI;
        var start = new Point(cx, cy - r);
        var end = new Point(cx + r * Math.Cos(angle), cy + r * Math.Sin(angle));
        var fig = new PathFigure { StartPoint = start, IsClosed = false, IsFilled = false };
        fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0,
            isLargeArc: f > 0.5, SweepDirection.Clockwise, isStroked: true));
        var g = new PathGeometry();
        g.Figures.Add(fig);
        g.Freeze();
        return g;
    }

    private static readonly Brush BadgeLabelFg = Freeze(Color.FromRgb(0x7F, 0x93, 0xAD));
    private static readonly Brush BadgeDoneFg = Freeze(Color.FromRgb(0x81, 0xC7, 0x84));
    private static readonly Brush BadgeDoneInk = Freeze(Color.FromRgb(0x0B, 0x1A, 0x10));

    /// <summary>Most complete first: share complete descending, then the fewest
    /// quests left, then the game's class order. Finished classes lead.</summary>
    public static List<T> RankClasses<T>(IEnumerable<T> items, Func<T, (int Done, int Total)> tally) =>
        items.Select((x, i) => (x, i, t: tally(x)))
            .OrderBy(e => e.t.Total > 0 && e.t.Done == e.t.Total)      // what is left to do leads, the finished close the row (owner, 31 Dec)
            .ThenByDescending(e => e.t.Total == 0 ? -1.0 : (double)e.t.Done / e.t.Total)
            .ThenBy(e => e.t.Total - e.t.Done)
            .ThenBy(e => e.i)
            .Select(e => e.x)
            .ToList();

    /// <summary>The rendered badge abbreviations in order — selftest.</summary>
    internal IReadOnlyList<string> BadgeOrderForTest =>
        (BadgesControl.ItemsSource as List<BadgeVm>)?.Select(b => b.Abbr).ToList() ?? new List<string>();
    internal BadgeVm? BadgeForTest(string abbr) =>
        (BadgesControl.ItemsSource as List<BadgeVm>)?.FirstOrDefault(b => b.Abbr == abbr);

    private void RefreshBadges()
    {
        var badges = new List<BadgeVm>();
        var mine = MineFilter().Split('|', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (_selectedClass.Contains('|')) _selectedClass = ""; // the old MINE lens (removed 22 Sep)

        BadgeVm Make(string className, string abbr, Color tint, bool sepBefore, string capAfter)
        {
            var quests = className.Length == 0
                ? (IReadOnlyList<SkyQuests.SkyQuest>)_sky.Quests
                : _sky.Quests.Where(q => SkyQuests.ClassMatches(q.Class, className)).ToList();
            int done = quests.Count(_sky.IsCompleted);
            bool complete = quests.Count > 0 && done == quests.Count;
            bool selected = _selectedClass.Equals(className, StringComparison.OrdinalIgnoreCase);
            var tintB = Freeze(tint);
            return new BadgeVm(className, abbr, complete ? "DONE" : $"{done}/{quests.Count}",
                $"{(className.Length == 0 ? "All quests" : className)} — {done} of {quests.Count} complete",
                tintB,
                complete ? BadgeDoneInk : selected ? Brushes.White : Freeze(Color.FromArgb(0xD8, tint.R, tint.G, tint.B)),
                selected ? Freeze(Color.FromArgb(0x50, tint.R, tint.G, tint.B)) : Brushes.Transparent,
                BuildArc(done, quests.Count),
                complete ? Visibility.Visible : Visibility.Collapsed,
                className.Length == 0 ? null : ClassGlyphs.For(className),
                FillBg: complete ? tintB : Brushes.Transparent,
                CountFg: complete ? BadgeDoneFg : BadgeLabelFg,
                LabelFg: complete ? BadgeDoneFg : BadgeLabelFg,
                CountBold: complete,
                MineVisibility: mine.Contains(className) ? Visibility.Visible : Visibility.Hidden,
                SepVisibility: sepBefore ? Visibility.Visible : Visibility.Collapsed,
                CapText: capAfter);
        }

        badges.Add(Make("", "ALL", Color.FromRgb(0xFF, 0xC1, 0x2E), false, ""));

        (int Done, int Total) Tally((string Name, string Abbr, string Hex) b)
        {
            var qs = _sky.Quests.Where(q => SkyQuests.ClassMatches(q.Class, b.Name)).ToList();
            return (qs.Count(_sky.IsCompleted), qs.Count);
        }
        var ranked = RankClasses(ClassBadges, Tally);
        int doneClasses = ranked.Count(b => Tally(b) is { Total: > 0 } t && t.Done == t.Total);
        for (int k = 0; k < ranked.Count; k++)
        {
            var (name, abbr, hex) = ranked[k];
            int firstDone = ranked.Count - doneClasses;
            bool sep = k == 0 || (doneClasses > 0 && k == firstDone);
            string cap = doneClasses > 0 && k == ranked.Count - 1 ? $"{doneClasses} done" : "";
            badges.Add(Make(name, abbr, (Color)ColorConverter.ConvertFromString(hex), sep, cap));
        }

        BadgesControl.ItemsSource = badges;
    }

    /// <summary>Isle/housekeeping row VMs (simple text rows).</summary>
    public sealed record LineVm(string Main, string Count, string Sub = "", Brush? CountFg = null)
    {
        /// <summary>Red for "need N"; green once the isle's item is in hand.</summary>
        public Brush CountBrush => CountFg ?? IsleNeedFg;
    }

    private static readonly Brush IsleNeedFg = Freeze(Color.FromRgb(0xFF, 0x8A, 0x80));
    /// <summary>Housekeeping row: the spare item, foldable to WHERE it sits
    /// (per the last /outputfile inventory snapshot).</summary>
    /// <summary>A storage section of the housekeeping view (bags, bank, …).</summary>
    public sealed record HouseSectionVm(string Key, string Title, string CountText, bool Open,
        List<HouseVm> Items)
    {
        public string Arrow => Open ? "▾" : "▸";
        public Visibility RowsVisibility => Open ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <param name="Icon">The item's own icon (owner, 25 Sep: "sometimes it's hard
    /// to find them based on slot id") — small on the row, large in the fold-out.</param>
    public sealed record HouseVm(string Key, string Main, string Count, bool Open, List<string> Locations, ImageSource? Icon = null)
    {
        public string Arrow => Open ? "▾" : "▸";
        public Visibility RowsVisibility => Open ? Visibility.Visible : Visibility.Collapsed;
        public Visibility IconVis => Icon is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>An item's icon from the embedded item data (null when it has none).</summary>
    internal static ImageSource? IconFor(string item) => ItemIcons.Get(SharedItemStats.Value.Lookup(item)?.Icon);

    public sealed record IsleVm(string Isle, string NeedText, bool Open, List<LineVm> Rows)
    {
        public string Arrow => Open ? "▾" : "▸";
        public Visibility RowsVisibility => Open ? Visibility.Visible : Visibility.Collapsed;
    }

    // Folded by default — a glance gives the per-isle tallies, expand to farm.
    private readonly HashSet<string> _isleOpen = new(StringComparer.OrdinalIgnoreCase);

    // ---- the view pills -------------------------------------------------------

    private string _view = "quests";

    private static readonly Brush PillOnBg = Freeze(Color.FromRgb(0x23, 0x2B, 0x40));
    private static readonly Brush PillOnLine = Freeze(Color.FromRgb(0x5A, 0x6B, 0x8C));
    private static readonly Brush PillOnFg = Freeze(Color.FromRgb(0xE8, 0xC1, 0x5A));
    private static readonly Brush PillOffBg = Freeze(Color.FromRgb(0x1B, 0x21, 0x30));
    private static readonly Brush PillOffLine = Freeze(Color.FromRgb(0x3A, 0x45, 0x60));
    private static readonly Brush PillOffFg = Freeze(Color.FromRgb(0x7F, 0x93, 0xAD));

    private void View_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string v || v == _view) return;
        _view = v;
        Refresh();
    }

    private void StylePills()
    {
        foreach (var (pill, key) in new[]
                 { (QuestsPill, "quests"), (IslePill, "isle"), (HousePill, "house") })
        {
            bool on = key == _view;
            pill.Background = on ? PillOnBg : PillOffBg;
            pill.BorderBrush = on ? PillOnLine : PillOffLine;
            if (pill.Child is TextBlock tb) tb.Foreground = on ? PillOnFg : PillOffFg;
        }
    }

    private void Isle_Toggle(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string isle) return;
        if (!_isleOpen.Add(isle)) _isleOpen.Remove(isle);
        RefreshIsles();
    }

    /// <summary>Copies of an item in the dump rows, tier-tolerant, exaltation
    /// rows skipped; 0 when the dump doesn't list it.</summary>
    public static int CountInDump(IReadOnlyList<InventoryStore.CarryRow> inv, string item)
    {
        string key = FocusEffects.ItemKey(item);
        return inv.Where(r => FocusEffects.ItemKey(r.Name) == key && !r.Name.EndsWith("(Exaltation)", StringComparison.Ordinal))
            .Sum(r => Math.Max(1, r.Count));
    }

    private void Refresh()
    {
        _chipInv = DumpRows(out _); // the chips say where a held copy sits
        if (_initializing || QuestsControl is null) return; // XAML init fires this before _sky is set
        // The bags win: for physical items the dump caps the ledger's count.
        var inv = _chipInv;
        _sky.SnapshotCopies = inv is null ? null : item => CountInDump(inv, item);
        _sky.SnapshotAt = inv is null ? null : _dumpCache?.Stamp;

        RefreshBadges();
        StylePills();
        QuestsScroll.Visibility = _view == "quests" ? Visibility.Visible : Visibility.Collapsed;
        IsleScroll.Visibility = _view == "isle" ? Visibility.Visible : Visibility.Collapsed;
        HouseScroll.Visibility = _view == "house" ? Visibility.Visible : Visibility.Collapsed;

        // Filters belong to the Quests view; search also serves the isle list.
        FiltersRow.Visibility = _view == "house" ? Visibility.Collapsed : Visibility.Visible;
        StatusBox.Visibility = _view == "quests" ? Visibility.Visible : Visibility.Collapsed;
        SlotBox.Visibility = _view == "quests" ? Visibility.Visible : Visibility.Collapsed;

        if (_view == "isle") { RefreshIsles(); return; }
        if (_view == "house") { RefreshHousekeeping(); return; }
        string cls = _selectedClass;
        string slot = SlotBox.SelectedIndex > 0 ? (string)SlotBox.SelectedItem : "";
        string search = SearchBox.Text.Trim();
        string status = StatusBox.SelectedValue as string ?? "ready";

        var vms = new List<QuestVm>();
        foreach (var q in _sky.Quests)
        {
            if (!SkyQuests.ClassMatches(q.Class, cls)) continue;
            if (slot.Length > 0 && !q.Slot.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Contains(slot, StringComparer.OrdinalIgnoreCase)) continue;
            bool done = _sky.IsCompleted(q);
            var (have, need) = _sky.Progress(q);
            bool keep = status switch
            {
                "all" => true,
                "done" => done,
                "ready" => !done && need > 0 && have >= need,
                "partly" => !done && have > 0 && have < need,
                _ => !done, // active
            };
            if (!keep) continue;
            if (search.Length > 0
                && !q.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !q.Reward.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !q.Items.Any(i => i.Name.Contains(search, StringComparison.OrdinalIgnoreCase)))
                continue;

            vms.Add(ToVm(q, done));
        }

        // Closest-to-done first; completed sink to the bottom.
        vms.Sort((a, b) =>
        {
            if (a.Done != b.Done) return a.Done ? 1 : -1;
            var (ah, an) = _sky.Progress(a.Quest);
            var (bh, bn) = _sky.Progress(b.Quest);
            int cmp = (bn > 0 ? (double)bh / bn : 0).CompareTo(an > 0 ? (double)ah / an : 0);
            return cmp != 0 ? cmp : string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
        });

        QuestsControl.ItemsSource = vms;
        SummaryText.Text = $"{_sky.CompletedCount} / {_sky.Quests.Count} complete";
    }

    /// <summary>The shopping list — everything ACTIVE quests still need,
    /// grouped by isle; the class badge and search narrow it.</summary>
    private void RefreshIsles()
    {
        string search = SearchBox.Text.Trim();
        // Held items ride along (Missing 0): the isle is a CHECKLIST, and
        // "need 6 of 7" must count the Gorgon Head you're carrying.
        var rows = _sky.MissingByIsle(_selectedClass, includeHeld: true)
            .Where(r => search.Length == 0
                        || r.Item.Contains(search, StringComparison.OrdinalIgnoreCase)
                        || r.Quests.Any(q => q.Contains(search, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var isles = rows.GroupBy(r => r.Isle)
            .Select(g => new IsleVm(
                g.Key,
                g.Sum(r => r.Missing) == 0
                    ? $"all {g.Sum(r => r.Needed)} in hand — hand in"
                    : $"need {g.Sum(r => r.Missing)} of {g.Sum(r => r.Needed)}",
                _isleOpen.Contains(g.Key),
                g.Select(r => new LineVm(
                    r.Item,
                    r.Missing > 0
                        ? $"need {r.Missing}"
                        : $"have {Math.Min(r.Held, r.Needed)} of {r.Needed} — hand in",
                    (r.Who.Length > 0 ? $"drops: {r.Who} · " : "") +
                    $"for: {string.Join(", ", r.Quests.Take(4))}{(r.Quests.Count > 4 ? $" +{r.Quests.Count - 4}" : "")}",
                    r.Missing > 0 ? null : DoneFg))
                    .ToList()))
            .ToList();

        IsleControl.ItemsSource = isles;
        SummaryText.Text = $"{rows.Sum(r => r.Missing)} items still to collect · {isles.Count} isles";
    }

    // ---- where a spare actually sits: the inventory snapshot ------------------

    private readonly Func<string?>? _dumpFile;
    private readonly HashSet<string> _houseOpen = new(StringComparer.OrdinalIgnoreCase);
    private (string Path, DateTime Stamp, List<InventoryStore.CarryRow> Rows)? _dumpCache;

    /// <summary>The parsed /outputfile inventory snapshot, re-read only when
    /// the file on disk changed. Null = no dump found.</summary>
    private List<InventoryStore.CarryRow>? DumpRows(out string stamp)
    {
        stamp = "";
        string? path = _dumpFile?.Invoke();
        if (path is null || !System.IO.File.Exists(path)) return null;
        var t = System.IO.File.GetLastWriteTime(path);
        if (_dumpCache is not { } c || c.Path != path || c.Stamp != t)
        {
            try
            {
                var dump = InventoryStore.Parse(System.IO.File.ReadAllText(path));
                _dumpCache = (path, t, InventoryStore.CarryAll(dump).Rows);
            }
            catch { return null; }
        }
        stamp = _dumpCache!.Value.Stamp.ToString("dd MMM HH:mm");
        return _dumpCache.Value.Rows;
    }

    private readonly HashSet<string> _houseSectionOpen = new(StringComparer.OrdinalIgnoreCase);

    private void HouseSection_Toggle(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string key) return;
        if (!_houseSectionOpen.Add(key)) _houseSectionOpen.Remove(key);
        RefreshHousekeeping();
    }

    private void House_Toggle(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string item) return;
        if (!_houseOpen.Add(item)) _houseOpen.Remove(item);
        RefreshHousekeeping();
    }

    private List<string> HouseLocations(string item,
        List<InventoryStore.CarryRow>? inv, string stamp)
    {
        if (inv is null)
            return new List<string>
            { "Where it sits: no inventory snapshot found — run /outputfile inventory in game." };
        // The dump spells tiers into names ("Golden Efreeti Boots +3") and
        // the ledger doesn't always — match on the tier-stripped key, and
        // skip the nested exaltation rows (they'd echo the parent's slot).
        string key = FocusEffects.ItemKey(item);
        var hits = inv.Where(r => FocusEffects.ItemKey(r.Name) == key
                                  && !r.Name.EndsWith("(Exaltation)", StringComparison.Ordinal))
            .Select(r => (r.Count > 1 ? $"{r.Location} · ×{r.Count}" : r.Location)
                         + (r.Name.Equals(item, StringComparison.OrdinalIgnoreCase) ? "" : $"  ({r.Name})"))
            .ToList();
        if (hits.Count == 0)
            hits.Add(item.StartsWith("Wind Rune", StringComparison.OrdinalIgnoreCase)
                ? "Currency tab (runes never appear in the inventory dump)."
                : "Not in the inventory snapshot — looted after it, or already gone.");
        hits.Add($"— snapshot from {(stamp.Length > 0 ? stamp : "?")}");
        return hits;
    }

    // Storage order for the sections: what's on you, then what's stashed.
    private static readonly string[] HouseLaneOrder = { "worn", "bags", "bank", "depot", "hoard" };
    // Clearing order: the spares you'd destroy first sit in your bags (that is
    // the space you want back); worn copies are the last to call spare.
    private static readonly string[] HouseClearOrder = { "bags", "bank", "depot", "hoard", "worn" };

    /// <summary>Spread an item's spare count over the lanes that hold copies:
    /// each lane gets at most its own copies, in clearing order, until the
    /// spares run out. A lane whose copies are all still needed is left out.
    /// Pure — the selftest pins it.</summary>
    public static List<(string Lane, int Spare)> AllocateSpares(int surplus, IReadOnlyList<(string Lane, int Copies)> lanes)
    {
        var result = new List<(string, int)>();
        int remaining = surplus;
        foreach (var lane in HouseClearOrder.Concat(lanes.Select(l => l.Lane).Except(HouseClearOrder, StringComparer.Ordinal).OrderBy(k => k)))
        {
            int copies = lanes.Where(l => l.Lane == lane).Sum(l => l.Copies);
            if (copies == 0) continue;
            int take = Math.Min(copies, remaining);
            if (take <= 0) break;
            result.Add((lane, take));
            remaining -= take;
        }
        return result;
    }

    /// <summary>The ledger's reasoning for one spare, plus the dump's
    /// cross-check — "spare" must never mean "safe to destroy" on a stale
    /// count (owner, 6 Sep: "don't want to delete anything if it is in fact
    /// needed").</summary>
    private string LedgerLine(string item, int spare, int dumpCopies, bool haveDump)
    {
        var (_, needed) = _sky.LedgerFor(item);
        int held = _sky.LedgerHeld(item); // the ledger's own word, before the bags
        string line = $"Ledger: held {held} · active quests still need {needed} → {spare} spare";
        if (!haveDump) return line + ".";
        if (dumpCopies < held)
            return line + $" · the snapshot shows only {dumpCopies}, so the spare count follows the snapshot (the ledger missed an exit — a merge, a sale, a give).";
        if (dumpCopies > held)
            return line + $" · the snapshot shows {dumpCopies} copies (more than the ledger knows) — even safer.";
        return line + $" · the snapshot agrees ({dumpCopies} copies).";
    }

    private void RefreshHousekeeping()
    {
        var inv = DumpRows(out string stamp);
        // The snapshot's copy count per item (tier-tolerant, exaltation rows
        // skipped) caps the ledger: fewer in the bags than the ledger thinks
        // means the ledger missed an exit — trust the bags.
        int SnapshotCopies(string item)
        {
            if (inv is null) return -1;
            string key = FocusEffects.ItemKey(item);
            var hits = inv.Where(r => FocusEffects.ItemKey(r.Name) == key
                                      && !r.Name.EndsWith("(Exaltation)", StringComparison.Ordinal)).ToList();
            return hits.Count == 0 ? -1 : hits.Sum(r => Math.Max(1, r.Count));
        }
        var spares = _sky.Surplus(); // the instance's snapshot hooks already cap the counts
        var sections = new List<HouseSectionVm>();

        // Per item: its dump copies (tier-tolerant, exaltation rows skipped),
        // grouped by the storage they sit in.
        // One spare is one copy — an item split across bags and bank shows
        // each lane's OWN copies, never the whole spare count twice (owner,
        // 16 Sep: "x2 spare on both bank and bags — misleading"). Spares are
        // allocated to lanes in the order you'd clear them: bags first.
        var byLane = new Dictionary<string, List<(SkyQuests.SurplusItem Spare, int Here, List<InventoryStore.CarryRow> Rows)>>(StringComparer.Ordinal);
        var notInDump = new List<SkyQuests.SurplusItem>();
        var copiesOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in spares)
        {
            string key = FocusEffects.ItemKey(s.Item);
            var hits = inv?.Where(r => FocusEffects.ItemKey(r.Name) == key
                                       && !r.Name.EndsWith("(Exaltation)", StringComparison.Ordinal))
                .ToList() ?? new List<InventoryStore.CarryRow>();
            copiesOf[s.Item] = hits.Sum(r => Math.Max(1, r.Count));
            if (hits.Count == 0) { notInDump.Add(s); continue; }
            var lanes = hits.GroupBy(r => r.Lane, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            var alloc = AllocateSpares(s.Surplus, lanes.Select(kv => (kv.Key, kv.Value.Sum(r => Math.Max(1, r.Count)))).ToList());
            foreach (var (lane, here) in alloc)
            {
                if (!byLane.TryGetValue(lane, out var list)) byLane[lane] = list = new();
                list.Add((s, here, lanes[lane]));
            }
        }

        HouseVm Item(SkyQuests.SurplusItem s, string sectionKey, int here, IEnumerable<string> slotLines)
        {
            string key = s.Item + "|" + sectionKey;
            bool open = _houseOpen.Contains(key) || _houseOpenAllForTest;
            var lines = new List<string>();
            if (open)
            {
                lines.AddRange(slotLines);
                lines.Add(LedgerLine(s.Item, s.Surplus, copiesOf.GetValueOrDefault(s.Item), inv is not null));
                lines.Add($"— snapshot from {(stamp.Length > 0 ? stamp : "?")}");
            }
            // Just the copies in THIS lane (owner, 17 Sep: "remove the '2 in all'");
            // the fold-out's ledger line still carries the whole count.
            return new HouseVm(key, s.Item, $"×{here} spare", open, lines, IconFor(s.Item));
        }

        foreach (var lane in HouseLaneOrder.Concat(byLane.Keys.Except(HouseLaneOrder, StringComparer.Ordinal).OrderBy(k => k)))
        {
            if (!byLane.TryGetValue(lane, out var list)) continue;
            string title = InventoryStore.LaneLabels.GetValueOrDefault(lane, lane);
            var items = list.Select(x => Item(x.Spare, lane, x.Here, x.Rows.Select(r =>
                    (r.Count > 1 ? $"{r.Location} · ×{r.Count}" : r.Location)
                    + (r.Name.Equals(x.Spare.Item, StringComparison.OrdinalIgnoreCase) ? "" : $"  ({r.Name})"))))
                .ToList();
            sections.Add(new HouseSectionVm(lane, title,
                $"{items.Count} item(s) · {list.Sum(x => x.Here)} spare",
                (_houseSectionOpen.Contains(lane) || _houseOpenAllForTest), items));
        }
        if (notInDump.Count > 0)
        {
            string title = inv is null ? "No inventory snapshot" : "Not in the snapshot";
            var items = notInDump.Select(s => Item(s, "none", s.Surplus, new[]
            {
                inv is null
                    ? "Run /outputfile inventory in game to see where it sits."
                    : "Not in the inventory snapshot — looted after it, or already gone.",
            })).ToList();
            sections.Add(new HouseSectionVm("none", title,
                $"{items.Count} item(s) · {notInDump.Sum(s => s.Surplus)} spare",
                (_houseSectionOpen.Contains("none") || _houseOpenAllForTest), items));
        }

        HouseControl.ItemsSource = sections;
        var rows = spares;
        HouseHint.Text = rows.Count > 0
            ? "Per the loot ledger (looted minus turned in): spare copies no ACTIVE Plane of Sky quest still needs — every quest wanting them is done, or you hold extras. Grouped by where they sit; fold an item out for the ledger's reasoning and the snapshot's cross-check before you clear anything out. Wind runes stay out: they stack in the currency tab and take no space."
            : "Nothing to clear out — everything you hold is still wanted by an open quest (per the loot ledger).";
        SummaryText.Text = $"{rows.Count} item(s) with spares";
    }

    private QuestVm ToVm(SkyQuests.SkyQuest q, bool done)
    {
        var (have, need) = _sky.Progress(q);
        var chips = q.Items.Select(it =>
        {
            int held = _sky.AllocatedHeld(q, it); // one copy serves one quest
            var (bg, fg) = held >= it.Count ? (HaveBg, HaveFg)
                : held > 0 ? (PartBg, PartFg)
                : (NeedBg, NeedFg);
            // The dropper rides ON the chip (full log names when the library
            // has them, the wiki shorthand otherwise); wind runes say their
            // "random drop" piece and skip the redundant zone.
            string sub = it.Mobs.Count > 0
                ? string.Join(" / ", it.Mobs) + (it.Where.Length > 0 ? $" · {it.Where}" : "")
                : it.Who;
            string where = WhereText(_chipInv, it.Name, held);
            string dumpNote = where.Length > 0 ? $"\n{where} (per the last inventory dump — moved since? dump again)"
                : _sky.DumpDecided(it.Name) ? $"\nThe loot ledger counted {_sky.LedgerHeld(it.Name)}, but the last inventory dump doesn't list it — the bags win. Back in your bags? Dump again."
                : held > 0 && _chipInv is not null ? "\nNot in the last inventory dump — picked up after it? run /outputfile inventory again." : "";
            return new ChipVm(it.Name, $"{held}/{it.Count}", sub, bg, fg,
                $"{it.Name} — drops from {it.Who} ({it.Where}). Click for the wiki page."
                + dumpNote
                + (it.Stats is null ? "" : "\n\n" + it.Stats),
                WikiUrl(it.Name), where);
        }).ToList();

        return new QuestVm(q,
            $"{q.Name}",
            $"{q.Class} · turn in to {q.Giver}",
            q.Reward, q.RewardStats, q.Slot,
            done ? "✓ done" : $"{have}/{need}",
            done ? DoneFg : OpenFg,
            done, done ? 0.55 : 1.0, chips, _sky.IsTracked(q),
            ItemIcons.Get(SharedItemStats.Value.Lookup(q.Reward)?.Icon));
    }

    private static Brush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
