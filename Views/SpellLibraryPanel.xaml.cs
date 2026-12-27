using System.Windows;
using System.Windows.Controls;
using EQLOverlay.Interop;
using EQLOverlay.Models;
using EQLOverlay.Services;

namespace EQLOverlay.Views;

/// <summary>
/// The spell library window, one view (owner ruling): the learned-durations
/// insight table — estimate with its log/db source, sample count, median,
/// IQR and min–max per sampled spell — with a ＋ button per row that adds a
/// ready-made countdown bar trigger. The search box reaches the WHOLE
/// library: matches without samples join the table with the library's
/// duration and honest dashes, so any spell is one search from a trigger.
/// </summary>
public partial class SpellLibraryPanel : UserControl
{
    /// <summary>The tabs this host shows (the trigger editor's Library: Durations;
    /// the Tools window: Efficiency and Invocations, picked from its rail). One
    /// tab = no tab row.</summary>
    public IReadOnlyList<string> Tabs { get; }

    /// <summary>A ＋ Me / ＋ Pet landed a trigger — the Library window closes on it.</summary>
    public event Action? TriggerAdded;

    private const int MaxSearchRows = 120;

    private readonly SpellLibrary _library;
    private readonly Action<TriggerDefinition> _onAdd;
    private readonly SpellDurations? _durations;

    public SpellLibraryPanel(SpellLibrary library, Action<TriggerDefinition> onAdd,
        SpellDurations? durations = null, SpellYield? yield = null,
        Func<string>? classesProvider = null, Func<int>? levelProvider = null, string? viewStatePath = null,
        Func<string>? snapshotText = null, Func<string?>? logPath = null, IReadOnlyList<string>? tabs = null)
    {
        InitializeComponent();
        Tabs = tabs is { Count: > 0 } ? tabs : new[] { "durations", "efficiency", "invocations" };
        _library = library;
        _onAdd = onAdd;
        _durations = durations;
        _yield = yield;
        _classesProvider = classesProvider;
        _levelProvider = levelProvider;
        _viewPath = viewStatePath;
        _snapshotText = snapshotText;
        _logPath = logPath;
        LoadViewState();
        if (!Tabs.Contains(_tab)) _tab = Tabs[0];
        RenderTabs();

        ClassBox.ItemsSource = new[]
        {
            "All classes", "WAR", "CLR", "PAL", "RNG", "SHD", "DRU", "MNK", "BRD",
            "ROG", "SHM", "NEC", "WIZ", "MAG", "ENC", "BST", "BER",
        };
        ClassBox.SelectedIndex = 0;

        if (_tab != "durations") ShowTab(_tab); else Refresh();
    }

    private void Filters_Changed(object sender, RoutedEventArgs e) => Refresh();

    /// <summary>Selftest / render: search as if typed.</summary>
    internal void SearchForTest(string text) { SearchBox.Text = text; Refresh(); }

    /// <summary>Selftest: the EFFECT column in row order ("" = the wiki is silent).</summary>
    internal List<string> EffectTexts { get; } = new();

    private static readonly Dictionary<string, System.Windows.Media.Brush> _effectBrushes = new();
    private static System.Windows.Media.Brush EffectBrush(string effect)
    {
        if (_effectBrushes.TryGetValue(effect, out var b)) return b;
        var c = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(SpellLibrary.EffectColor(effect));
        var nb = new System.Windows.Media.SolidColorBrush(c) { Opacity = 0.9 };
        nb.Freeze();
        return _effectBrushes[effect] = nb;
    }

    private void Refresh()
    {
        if (DurTableHost is null || EffTableHost is null || InvHost is null) return; // during InitializeComponent
        if (_tab == "efficiency") { RefreshEfficiency(); return; }
        if (_tab == "invocations") { RefreshInvocations(); return; }

        DurTableHost.Children.Clear();
        EffectTexts.Clear();
        DurTableHost.RowDefinitions.Clear();
        DurTableHost.ColumnDefinitions.Clear();

        string search = SearchBox?.Text.Trim() ?? "";
        string cls = ClassBox?.SelectedIndex > 0 ? (string)ClassBox.SelectedItem : "";

        bool InClass(string name) =>
            cls.Length == 0
            || (_library.FindByBaseName(SpellDurations.BaseName(name))?.Classes
                .Contains(cls, StringComparison.OrdinalIgnoreCase) ?? false);

        var rows = (_durations?.Insights()
                    ?? (IReadOnlyList<SpellDurations.DurationInsight>)Array.Empty<SpellDurations.DurationInsight>())
            .Where(r => search.Length == 0
                        || r.Spell.Contains(search, StringComparison.OrdinalIgnoreCase))
            .Where(r => InClass(r.Spell))
            .ToList();

        // The search reaches the whole library: unsampled matches join with
        // the library's duration and honest dashes.
        int unsampled = 0;
        if (search.Length > 0)
        {
            var have = new HashSet<string>(
                rows.Select(r => SpellDurations.BaseKey(r.Spell)), StringComparer.Ordinal);
            foreach (var s in _library.Search(search, "", cls).Take(MaxSearchRows))
            {
                if (!have.Add(SpellDurations.BaseKey(s.Name))) continue;
                double? lib = s.DurationSec > 0 ? s.DurationSec : null;
                rows.Add(new SpellDurations.DurationInsight(
                    s.Name, SpellLibrary.TriggerCategory(s), lib, FromLog: false,
                    0, 0, 0, 0, 0, 0, lib));
                unsampled++;
            }
            rows = rows.OrderBy(r => r.Category, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Spell, StringComparer.OrdinalIgnoreCase).ToList();
        }

        CountText.Text = search.Length > 0
            ? $"{rows.Count} match(es) · {rows.Count - unsampled} with samples"
            : $"{rows.Count} spell(s) with learned durations · {_library.SeenCount} seen in your log";

        if (rows.Count == 0)
        {
            DurTableHost.ColumnDefinitions.Add(new ColumnDefinition());
            DurTableHost.RowDefinitions.Add(new RowDefinition());
            DurTableHost.Children.Add(new TextBlock
            {
                Text = search.Length > 0 || cls.Length > 0
                    ? "No spell matches the filters."
                    : "No samples yet — durations learn from your own cast → landing → fade cycles. Search to reach the whole library.",
                Foreground = DurDimFg,
                FontSize = 12,
                Margin = new Thickness(2, 6, 0, 0),
            });
            return;
        }

        string[] heads = { "SPELL", "EFFECT", "ESTIMATE", "", "N", "MEDIAN", "IQR (P25–P75)", "MIN–MAX", "" };
        for (int i = 0; i < heads.Length; i++)
            DurTableHost.ColumnDefinitions.Add(new ColumnDefinition
            { Width = i == 0 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });

        int row = 0;
        DurTableHost.RowDefinitions.Add(new RowDefinition());
        for (int i = 0; i < heads.Length; i++)
            DurCell(heads[i], row, i, DurHeadFg, right: i > 1, size: 9.5, bold: true);
        row++;

        string lastCat = "";
        foreach (var r in rows)
        {
            if (!r.Category.Equals(lastCat, StringComparison.OrdinalIgnoreCase))
            {
                lastCat = r.Category;
                DurTableHost.RowDefinitions.Add(new RowDefinition());
                var cat = new TextBlock
                {
                    Text = r.Category.ToUpperInvariant(),
                    Foreground = DurCatFg,
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(2, 10, 0, 3),
                };
                Grid.SetRow(cat, row);
                Grid.SetColumnSpan(cat, heads.Length);
                DurTableHost.Children.Add(cat);
                row++;
            }

            bool sampled = r.N > 0;
            DurTableHost.RowDefinitions.Add(new RowDefinition());
            DurCell(r.Spell, row, 0, DurNameFg, right: false, bold: true);
            // What it does (eqlwiki effect slots), tinted like the trigger types.
            var libSpell = _library.FindByBaseName(SpellDurations.BaseName(r.Spell));
            string effect = libSpell?.Effect ?? "";
            DurCell(effect.Length > 0 ? effect.ToUpperInvariant() : "—", row, 1,
                effect.Length > 0 ? EffectBrush(effect) : DurDimFg, right: false, size: 9.5, bold: true);
            EffectTexts.Add(effect);
            DurCell(r.Estimate is { } est ? DurationText.Compact(est) : "—",
                row, 2, DurValFg, right: true);
            DurBadge(r.Estimate is null ? "" : r.FromLog ? "log" : "db", row, 3, r.FromLog);
            DurCell(sampled ? r.N.ToString() : "—", row, 4, sampled ? DurValFg : DurDimFg, right: true);
            DurCell(sampled ? DurationText.Compact(Math.Round(r.Median)) : "—",
                row, 5, sampled ? DurValFg : DurDimFg, right: true);
            DurCell(sampled
                    ? $"{DurationText.Compact(Math.Round(r.P25))} – {DurationText.Compact(Math.Round(r.P75))}"
                    : "—", row, 6, DurDimFg, right: true);
            DurCell(sampled
                    ? $"{DurationText.Compact(Math.Round(r.Min))} – {DurationText.Compact(Math.Round(r.Max))}"
                    : "—", row, 7, DurDimFg, right: true);
            AddButton(r.Spell, row, heads.Length - 1);
            row++;
        }
    }

    /// <summary>The ＋ per row: the same ready-made bar the old browser added
    /// — type, color, duration and spoken fade warning prefilled. Spells with
    /// a usable third-person landing get a second ＋Pet pill that tracks the
    /// buff on your pet instead.</summary>
    private void AddButton(string spellName, int row, int col)
    {
        var host = new Border
        {
            BorderBrush = DurLine,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(10, 2, 2, 2),
        };
        var spell = _library.FindByBaseName(SpellDurations.BaseName(spellName));
        if (spell is not null)
        {
            var pills = new StackPanel { Orientation = Orientation.Horizontal };
            if (!SpellLibrary.PetOnly(spell))
                pills.Children.Add(MakePill("＋ Me",
                    "Countdown bar with the right type, color and duration, plus a spoken fade warning — everything editable on the trigger afterwards",
                    () => SpellLibrary.BarTrigger(spell, spokenWarning: true)));
            if (SpellLibrary.HasPetLanding(spell))
                pills.Children.Add(MakePill("＋ Pet",
                    "Track this buff on your PET — starts when it lands on the pet (anchored to your cast or the pet's own), shows under its own PET group in the bars",
                    () => SpellLibrary.PetBarTrigger(spell, spokenWarning: true)));
            host.Child = pills;
        }
        Grid.SetRow(host, row);
        Grid.SetColumn(host, col);
        DurTableHost.Children.Add(host);
    }

    /// <summary>A themed pill, never stock chrome (house rule, day one).</summary>
    private Border MakePill(string text, string tooltip, Func<TriggerDefinition?> make)
    {
        var btn = new Border
        {
            Background = DurBadgeBg,
            BorderBrush = FreezeBrush(0x3A, 0x45, 0x60),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(11, 1, 11, 2),
            Margin = new Thickness(0, 0, 6, 0),
            Cursor = System.Windows.Input.Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = tooltip,
            Child = new TextBlock
            {
                Text = text,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = DurLogFg,
            },
        };
        btn.MouseEnter += (_, _) => btn.BorderBrush = FreezeBrush(0x5A, 0x6B, 0x8C);
        btn.MouseLeave += (_, _) => btn.BorderBrush = FreezeBrush(0x3A, 0x45, 0x60);
        btn.MouseLeftButtonDown += (_, _) =>
        {
            if (make() is not { } def) return;
            _onAdd(def);
            TriggerAdded?.Invoke(); // it lands in the trigger list the Library window covers
        };
        return btn;
    }

    // ---- table cells -----------------------------------------------------------

    private static readonly System.Windows.Media.Brush DurHeadFg = FreezeBrush(0x5C, 0x6B, 0x82);
    private static readonly System.Windows.Media.Brush DurCatFg = FreezeBrush(0xE8, 0xC1, 0x5A);
    private static readonly System.Windows.Media.Brush DurNameFg = FreezeBrush(0x9F, 0xB4, 0xD0);
    private static readonly System.Windows.Media.Brush DurValFg = FreezeBrush(0xC9, 0xD4, 0xE3);
    private static readonly System.Windows.Media.Brush DurDimFg = FreezeBrush(0x7F, 0x93, 0xAD);
    private static readonly System.Windows.Media.Brush DurLine = FreezeBrush(0x1F, 0x26, 0x37);
    private static readonly System.Windows.Media.Brush DurLogFg = FreezeBrush(0xE8, 0xC1, 0x5A);
    private static readonly System.Windows.Media.Brush DurDbFg = FreezeBrush(0x4F, 0xC3, 0xF7);
    private static readonly System.Windows.Media.Brush DurBadgeBg = FreezeBrush(0x23, 0x2B, 0x40);

    private static System.Windows.Media.Brush FreezeBrush(byte r, byte g, byte b)
    {
        var brush = new System.Windows.Media.SolidColorBrush(
            System.Windows.Media.Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void DurCell(string text, int row, int col, System.Windows.Media.Brush fg,
        bool right, double size = 12, bool bold = false)
    {
        var border = new Border
        {
            BorderBrush = DurLine,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(col == 0 ? 2 : 12, 4, col == 0 ? 12 : 2, 3),
            Child = new TextBlock
            {
                Text = text,
                FontSize = size,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = fg,
                HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        Grid.SetRow(border, row);
        Grid.SetColumn(border, col);
        DurTableHost.Children.Add(border);
    }

    private void DurBadge(string text, int row, int col, bool log)
    {
        var host = new Border
        {
            BorderBrush = DurLine,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(6, 4, 2, 3),
        };
        if (text.Length > 0)
            host.Child = new Border
            {
                Background = DurBadgeBg,
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(7, 0, 7, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = text,
                    FontSize = 9.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = log ? DurLogFg : DurDbFg,
                },
            };
        Grid.SetRow(host, row);
        Grid.SetColumn(host, col);
        DurTableHost.Children.Add(host);
    }
}
