using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using EQLOverlay.Interop;
using EQLOverlay.Models;
using EQLOverlay.Services;
using EQLOverlay.ViewModels;

namespace EQLOverlay.Views;

/// <summary>
/// ACT-style parse meter: ranked damage (or healing) sources for the current
/// fight, with an incoming-damage footer for the player and their pet.
/// Interactive (never click-through) but no-activate, like the repop watch.
/// </summary>
public partial class MeterWindow : Window
{
    private const int MaxRows = 8;

    private readonly CombatParser _parser;
    private readonly ConfigService _config;
    private readonly LootTracker _loot;
    private readonly PanelPlacement _placement;
    private readonly DispatcherTimer _tick;
    private readonly ObservableCollection<MeterRowViewModel> _rows = new();
    private readonly ObservableCollection<MeterRowViewModel> _skillRows = new();
    private readonly Dictionary<string, Brush> _fillByName = new(StringComparer.OrdinalIgnoreCase);
    private List<string> _skillNames;
    private bool _skillsVisible;
    private bool _procsVisible;
    private readonly ObservableCollection<MeterRowViewModel> _procRows = new();
    // Always false since the DPS/HPS toggle was removed (never used — healing
    // lives in the fight report). The plumbing stays: GetRows(healing) etc.
    private readonly bool _showHealing = false;
    private bool _soloMode;
    // Each pet folds on its own (27 Dec: two and three pets at once).
    private readonly HashSet<string> _petsExpanded = new(StringComparer.OrdinalIgnoreCase);
    private bool _selfExpanded; // your split opens as you left it — folded by default (16 Oct); the pet's starts folded
    private readonly MeterRowViewModel _selfHeaderVm = new();

    // The two total bars wear FIXED, distinct colors — the name-hash palette
    // once dressed player and pet in near-twin golds.
    private static readonly Brush SelfBarFill = Freeze(Color.FromRgb(0x4F, 0xC3, 0xF7));
    private static readonly Brush PetBarFill = Freeze(Color.FromRgb(0x9C, 0xCC, 0x65));
    // The first pet keeps the green every pet has worn; a second and a third get their own.
    private static readonly Brush[] PetFills =
    {
        PetBarFill,
        Freeze(Color.FromRgb(0xD4, 0x8A, 0xC0)),
        Freeze(Color.FromRgb(0x4D, 0xB6, 0xAC)),
    };
    private int _nextColor;

    private const int MaxSoloRows = 10; // a dot build runs more lanes than a group does players

    /// <summary>The resist book, so the meter's own Fight history carries the Resists view.</summary>
    public ResistBook? Resists { get; set; }

    // The incoming-damage chart docked as the card's cap (21 Sep). Null watch
    // = the chart lives in its own window (or is off) and the cap is collapsed.
    private IncomingWatch? _incomingWatch;
    private Func<string> _stance = () => "";

    /// <summary>Host the incoming-damage chart on top of the card (Manager →
    /// Incoming damage → "Top of the DPS meter"); null takes it off again.</summary>
    public void SetIncoming(IncomingWatch? watch, Func<string> stance, int windowSec, bool foldQuiet)
    {
        _incomingWatch = watch;
        _stance = stance;
        if (watch is not null) watch.WindowSec = windowSec;
        IncomingCap.FoldQuiet = foldQuiet;
        ApplyMinimized();
        RefreshCap();
    }

    /// <summary>The cap's verdict / pill / body state after the last paint — selftest.</summary>
    public string IncomingCapKind => IncomingCap.LastKind;
    public string IncomingCapChip => IncomingCap.LastChip;
    public bool IncomingCapBodyShown => IncomingCap.BodyShown;
    public bool IncomingCapShown => IncomingCapHost.Visibility == Visibility.Visible;

    private void RefreshCap()
    {
        if (_incomingWatch is null) return;
        IncomingCap.Paint(_incomingWatch.Take(DateTime.Now, _stance()));
    }

    // MINIMIZED (owner, 29 Dec, mock agreed): the header's fold key leaves the title, the clock line
    // and ONE bar — your total (SOLO) or your own ranked row (GROUP). Pets, abilities, other players,
    // enemies, damage taken, skills, procs and the incoming cap are hidden, not stopped.
    private bool _minimized;
    private static readonly Brush MinGold = Freeze(Color.FromRgb(0xE8, 0xC1, 0x5A));

    /// <summary>Raised when the fold key flips, so the choice persists.</summary>
    public event Action<bool>? MinimizedChanged;

    private void OnMinimize(object sender, RoutedEventArgs e)
    {
        _minimized = !_minimized;
        Refresh();
        MinimizedChanged?.Invoke(_minimized);
    }

    /// <summary>Every section's visibility in one place — Refresh and the setters all end here.</summary>
    private void ApplyMinimized()
    {
        var rest = _minimized ? Visibility.Collapsed : Visibility.Visible;
        TakenSection.Visibility = rest;
        SkillsSection.Visibility = !_minimized && _skillsVisible ? Visibility.Visible : Visibility.Collapsed;
        ProcsSection.Visibility = !_minimized && _procsVisible ? Visibility.Visible : Visibility.Collapsed;
        IncomingCapHost.Visibility = !_minimized && _incomingWatch is not null ? Visibility.Visible : Visibility.Collapsed;
        SelfHeaderChevron.Visibility = rest;
        if (_minimized) EnemiesRow.Visibility = Visibility.Collapsed;
        MinBtn.Content = _minimized ? "\uE70D" : "\uE70E";
        MinBtn.ToolTip = _minimized ? "Open the meter again" : "Minimize the meter to its top part — title, clock and your total bar";
        if (_minimized) { MinBtn.Foreground = MinGold; MinBtn.BorderBrush = MinGold; }
        else { MinBtn.ClearValue(ForegroundProperty); MinBtn.ClearValue(BorderBrushProperty); }
    }

    internal void SetMinimizedForTest(bool minimized) { _minimized = minimized; Refresh(); }
    internal bool MinimizedForTest => _minimized;
    internal bool TakenShownForTest => TakenSection.Visibility == Visibility.Visible;
    internal bool EnemiesShownForTest => EnemiesRow.Visibility == Visibility.Visible;
    internal bool HeaderBarShownForTest => SelfHeaderRow.Visibility == Visibility.Visible;

    /// <summary>Raised when the SOLO/GROUP button flips, so the choice persists.</summary>
    public event Action<bool>? SoloModeChanged;
    /// <summary>Your split folded (true) or open — the host remembers it.</summary>
    public event Action<bool>? SelfFoldChanged;

    private static readonly Brush SkillLowFill = Freeze(Color.FromRgb(0xE5, 0x73, 0x73));  // < 60%
    private static readonly Brush SkillMidFill = Freeze(Color.FromRgb(0xFF, 0xB7, 0x4D));  // 60–85%
    private static readonly Brush SkillHighFill = Freeze(Color.FromRgb(0x81, 0xC7, 0x84)); // ≥ 85%

    private static readonly Brush SelfFill = Freeze(Color.FromRgb(0xFF, 0xC1, 0x2E));
    // Ability-row palette. The header's cyan (4FC3F7) and anything near the
    // pet's green (9CCC65) are deliberately ABSENT — those two colors are
    // identities, and 'slash' once wore pet-green by pure hash luck.
    private static readonly Brush[] Palette =
    {
        Freeze(Color.FromRgb(0xE5, 0x73, 0x73)),
        Freeze(Color.FromRgb(0xBA, 0x68, 0xC8)),
        Freeze(Color.FromRgb(0xFF, 0xB7, 0x4D)),
        Freeze(Color.FromRgb(0x64, 0xB5, 0xF6)),
        Freeze(Color.FromRgb(0x4D, 0xB6, 0xAC)),
        Freeze(Color.FromRgb(0xF0, 0x62, 0x92)),
        Freeze(Color.FromRgb(0xFF, 0x8A, 0x65)),
        Freeze(Color.FromRgb(0x79, 0x86, 0xCB)),
        Freeze(Color.FromRgb(0xA1, 0x88, 0x7F)),
    };

    public MeterWindow(ConfigService config, CombatParser parser, LootTracker loot,
        double opacity, IEnumerable<string> skills, bool skillsVisible,
        bool procsVisible = false, bool soloMode = true, bool selfFolded = true, bool minimized = false)
    {
        InitializeComponent();
        _soloMode = soloMode;
        _selfExpanded = !selfFolded;
        _minimized = minimized;

        _parser = parser;
        _config = config;
        _loot = loot;
        _skillNames = CleanSkills(skills);
        _skillsVisible = skillsVisible;
        Opacity = Math.Clamp(opacity <= 0 ? 1.0 : opacity, 0.1, 1.0);
        _placement = new PanelPlacement(this, config, "meter", Anchor.TopRight, 40, 300);

        _procsVisible = procsVisible;
        RowsControl.ItemsSource = _rows;
        SkillRowsControl.ItemsSource = _skillRows;
        ProcRowsControl.ItemsSource = _procRows;
        SelfHeaderBar.Content = _selfHeaderVm;
        ScopeBtn.Content = _soloMode ? "SOLO" : "GROUP";
        SkillsSection.Visibility = _skillsVisible ? Visibility.Visible : Visibility.Collapsed;
        ProcsSection.Visibility = _procsVisible ? Visibility.Visible : Visibility.Collapsed;

        _tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        _tick.Tick += (_, _) => Refresh();

        Loaded += OnLoaded;
        SourceInitialized += OnSourceInitialized;
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        _placement.Attach();
        Refresh();
        _tick.Start();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        // Interactive (NOT click-through) but no-activate + tool-window, so the
        // DPS/HPS toggle always works yet it never steals focus from the game.
        NativeMethods.SetClickThrough(new WindowInteropHelper(this).Handle, false);
    }

    public void ResetPosition() => _placement.ResetToDefault();

    /// <summary>Apply changed settings live — the fight and any open history window survive.</summary>
    public void ApplySettings(double opacity, IEnumerable<string> skills, bool skillsVisible,
        bool procsVisible = false, bool? soloMode = null)
    {
        Opacity = Math.Clamp(opacity <= 0 ? 1.0 : opacity, 0.1, 1.0);
        _skillNames = CleanSkills(skills);
        SetSkillsVisible(skillsVisible);
        SetProcsVisible(procsVisible);
        if (soloMode is bool solo && solo != _soloMode)
        {
            _soloMode = solo;
            ScopeBtn.Content = _soloMode ? "SOLO" : "GROUP";
            Refresh();
        }
        _placement.Reload();
    }

    /// <summary>Show/hide the proc watcher section (Manager page).</summary>
    public void SetProcsVisible(bool visible)
    {
        _procsVisible = visible;
        ApplyMinimized();
        if (visible) RefreshProcs();
    }

    /// <summary>Show/hide the skills section (tray toggle / Manager page).</summary>
    public void SetSkillsVisible(bool visible)
    {
        _skillsVisible = visible;
        ApplyMinimized();
        if (visible) RefreshSkills();
    }

    private static List<string> CleanSkills(IEnumerable<string> skills) =>
        skills.Select(s => s.Trim()).Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    protected override void OnClosed(EventArgs e)
    {
        _tick.Stop();
        try { _historyWindow?.Close(); } catch { /* ignore */ }
        base.OnClosed(e);
    }

    // ---- controls -------------------------------------------------------------

    private void OnToggleScope(object sender, RoutedEventArgs e)
    {
        _soloMode = !_soloMode;
        ScopeBtn.Content = _soloMode ? "SOLO" : "GROUP";
        SoloModeChanged?.Invoke(_soloMode);
        Refresh();
    }

    /// <summary>The pet's ranked row folds like a header — the click finds
    /// its view-model through whatever visual it landed on.</summary>
    private void Rows_Click(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is MeterRowViewModel { IsFold: true } fold)
        {
            e.Handled = true; // don't start a window drag
            if (!_petsExpanded.Remove(fold.FoldKey)) _petsExpanded.Add(fold.FoldKey);
            Refresh();
        }
    }

    /// <summary>Selftest hooks: fold/unfold the solo header and read the rows.</summary>
    internal void SetSelfExpandedForTest(bool expanded) { _selfExpanded = expanded; Refresh(); }
    internal void SetPetExpandedForTest(bool expanded)
    {
        _petsExpanded.Clear();
        if (expanded) foreach (var n in _parser.FightPets(_showHealing)) _petsExpanded.Add(n);
        Refresh();
    }
    internal void SetPetExpandedForTest(string pet, bool expanded)
    {
        if (expanded) _petsExpanded.Add(pet); else _petsExpanded.Remove(pet);
        Refresh();
    }
    internal string SelfHeaderForTest => _selfHeaderVm.Name + " | " + _selfHeaderVm.ValueText;
    internal string IncomingPetForTest => IncomingPetRow.Visibility == Visibility.Visible
        ? IncomingPetLabel.Text + " | " + IncomingPetValue.Text + " | " + (IncomingPetRow.ToolTip as string ?? "") : "";
    internal IReadOnlyList<MeterRowViewModel> RowsForTest => _rows;

    private void SelfHeader_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // don't start a window drag
        if (_minimized) return; // nothing to fold while only the header shows
        _selfExpanded = !_selfExpanded;
        Refresh();
        SelfFoldChanged?.Invoke(!_selfExpanded);
    }

    internal bool SelfFoldedForTest => !_selfExpanded;

    private void OnClear(object sender, RoutedEventArgs e)
    {
        _parser.Reset();
        Refresh();
    }

    private void OnSkillsReset(object sender, RoutedEventArgs e)
    {
        _parser.ResetSessionSkills(); // clears skills, procs and session active time
        RefreshSkills();
        RefreshProcs();
    }

    private HistoryWindow? _historyWindow;

    private void OnHistory(object sender, RoutedEventArgs e)
    {
        if (_historyWindow is null)
        {
            _historyWindow = new HistoryWindow(_parser, _config, _loot, () => _soloMode, Resists);
            _historyWindow.Closed += (_, _) => _historyWindow = null;
            _historyWindow.Show();
        }

        // This panel is no-activate, so its child won't come to front on its
        // own — the brief Topmost toggle bumps it above everything.
        var w = _historyWindow;
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Show();
        w.Activate();
        w.Topmost = true;
        w.Topmost = false;
        w.Focus();
    }

    private void Card_DragMove(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    // ---- refresh ----------------------------------------------------------------

    /// <summary>The subline's countdown (owner, 25 Nov): once the fight has been quiet for two
    /// seconds, " · ends in 7s" — the whole seconds left before the meter freezes it. Nothing
    /// while the hits keep coming, so it never flickers mid-fight.</summary>
    internal static string EndsInText(double quietSeconds, double idleSeconds)
    {
        double left = idleSeconds - quietSeconds;
        return quietSeconds >= 2 && left > 0 ? $" · ends in {Math.Ceiling(left):0}s" : "";
    }

    internal string SummaryForTest => SummaryText.Text;

    private void Refresh()
    {
        RefreshCap();
        _parser.Tick(DateTime.Now);

        string metric = _showHealing ? "HPS" : "DPS";
        if (!_parser.HasData)
        {
            TitleText.Text = $"{metric} meter";
            SummaryText.Text = "waiting for combat…";
            _rows.Clear();
            SelfHeaderRow.Visibility = Visibility.Collapsed;
            EnemiesRow.Visibility = Visibility.Collapsed;
            UpdateIncoming();
            RefreshSkills();
            ApplyMinimized();
            return;
        }

        string target = _parser.TargetLabel;
        TitleText.Text = string.IsNullOrEmpty(target) ? $"{metric} meter" : $"{metric} — {target}";

        string state = _parser.InCombat ? EndsInText(_parser.QuietSeconds(DateTime.Now), _parser.IdleSeconds) : " · ended";
        SummaryText.Text =
            $"{FormatDuration(_parser.DurationSeconds)} · total {FormatDps(_parser.TotalPerSecond(_showHealing))} {metric.ToLowerInvariant()}{state}";

        if (_soloMode) RefreshSoloRows();
        else RefreshGroupRows();

        int enemyCount = 0; double enemyTotal = 0, enemyDps = 0;
        var ranked = _parser.GetRows(_showHealing);
        foreach (var r in ranked)
        {
            if (!r.Enemy) continue;
            enemyCount++;
            enemyTotal += r.Total;
            enemyDps += r.Dps;
        }
        EnemiesRow.Visibility = enemyCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (enemyCount > 0)
        {
            EnemiesLabel.Text = enemyCount == 1 ? "Enemies (1 name)" : $"Enemies ({enemyCount} names)";
            EnemiesValue.Text = $"{FormatDps(enemyDps)}  ({FormatNum(enemyTotal)})";
        }

        UpdateIncoming();
        RefreshSkills();
        RefreshProcs();
        ApplyMinimized();
    }

    /// <summary>GROUP scope: rank players/pets; enemy-shaped sources collapse
    /// into one dim row below (same-named mobs are indistinguishable anyway).</summary>
    private void RefreshGroupRows()
    {
        SelfHeaderRow.Visibility = Visibility.Collapsed;
        RowsControl.Margin = new Thickness(0);

        var friendly = _parser.GetRows(_showHealing).Where(r => !r.Enemy).ToList();
        int count = Math.Min(MaxRows, friendly.Count);
        double top = count > 0 ? friendly[0].Total : 0;
        // Minimized: your own row alone, its rank in front ("#2 Thorrak"), its bar still against the top.
        int mine = _minimized ? friendly.FindIndex(r => string.Equals(r.Name, _parser.SelfName.Trim(), StringComparison.OrdinalIgnoreCase)) : -1;
        if (_minimized)
        {
            friendly = mine >= 0 ? new() { friendly[mine] } : new();
            count = friendly.Count;
        }

        while (_rows.Count > count) _rows.RemoveAt(_rows.Count - 1);
        while (_rows.Count < count) _rows.Add(new MeterRowViewModel());

        for (int i = 0; i < count; i++)
        {
            var r = friendly[i];
            var row = _rows[i];
            row.Name = _minimized ? $"#{mine + 1} {r.Name}" : r.Name;
            row.Fraction = top > 0 ? r.Total / top : 0;
            row.ValueText = $"{FormatDps(r.Dps)}  ({FormatNum(r.Total)}, {r.Percent:0}%)";
            row.Detail = "";
            row.Fill = FillFor(r.Name);
            row.Margin = new Thickness(0, 0, 0, 3); // rows are recycled across scopes
            row.IsFold = false;
            row.BarHeight = 17;
        }
    }

    /// <summary>SOLO scope: ONE header bar for your whole output (you + pet —
    /// the same number the summary calls total), and the pet ranked INSIDE
    /// the ability list as a green foldable row, so "how much is the pet"
    /// reads directly against melee, spells and procs. Folded, the header
    /// splits into two total bars — you and the pet (owner, 8 Sep).</summary>
    private void RefreshSoloRows()
    {
        var mine = _showHealing
            ? _parser.GetHealAbilityRows(_parser.SelfName)
            : _parser.GetAbilityRows(_parser.SelfName);
        // A utility spell (a slow, a snare) earns a lane only through its
        // resists and would sit at "0,0 dps" forever — the DPS ranking is
        // for things that deal damage. The drill-down keeps the resist rows.
        mine = mine.Where(r => r.Total > 0 || r.Hits > 0).ToList();

        // A bar per pet with numbers in this fight (27 Dec, mock agreed): the warder and a
        // summoned pet side by side under bifurcation, up to three under the new stances.
        var pets = _parser.FightPets(_showHealing)
            .Select(n => (Name: n, Rows: _showHealing ? _parser.GetHealAbilityRows(n) : _parser.GetAbilityRows(n)))
            .Select(p => (p.Name, p.Rows, Total: p.Rows.Sum(r => r.Total)))
            .Where(p => p.Total > 0)
            .OrderByDescending(p => p.Total)
            .ToList();
        // A pet's colour follows its NAME, not its rank — the bars trade places, never colours.
        var colourOf = pets.Select(p => p.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        Brush PetFill(string name) => PetFills[Math.Max(0, colourOf.IndexOf(name)) % PetFills.Length];

        double dur = _parser.DurationSeconds;
        double selfTotal = mine.Sum(r => r.Total);
        double petTotal = pets.Sum(p => p.Total);
        double combined = selfTotal + petTotal;

        SelfHeaderRow.Visibility = Visibility.Visible;
        RowsControl.Margin = new Thickness(24, 3, 0, 0);
        _selfHeaderVm.Name = pets.Count switch
        {
            0 => _parser.SelfName.Trim(),
            1 => $"{_parser.SelfName.Trim()} + pet",
            _ => $"{_parser.SelfName.Trim()} + {pets.Count} pets",
        };
        _selfHeaderVm.Fraction = combined > 0 ? 1 : 0;
        _selfHeaderVm.ValueText = $"{FormatDps(dur > 0 ? combined / dur : 0)}  ({FormatNum(combined)})";
        _selfHeaderVm.Fill = SelfBarFill;
        _selfHeaderVm.BarHeight = 22; // the totals stand taller than ability rows
        SelfHeaderChevron.Text = _selfExpanded ? "▼" : "▶";
        if (_minimized) { RowsControl.Margin = new Thickness(0); _rows.Clear(); return; }

        var fills = new List<Action<MeterRowViewModel>>();

        // One pet's TOTAL bar, and its own split tabbed in beneath when that pet is unfolded
        // (percentages there are shares of that pet's total).
        void AddPet((string Name, List<CombatParser.Row> Rows, double Total) p, double top)
        {
            bool open = _petsExpanded.Contains(p.Name);
            fills.Add(vm =>
            {
                vm.Name = (open ? "▼ " : "▶ ") + $"{p.Name} (pet)";
                vm.Fraction = p.Total / top;
                double pct = combined > 0 ? p.Total / combined * 100 : 0;
                vm.ValueText = $"{FormatDps(dur > 0 ? p.Total / dur : 0)}  ({FormatNum(p.Total)}, {pct:0}%)";
                vm.Fill = PetFill(p.Name);
                vm.Detail = "click to fold this pet's per-ability split in and out";
                vm.IsFold = true;
                vm.FoldKey = p.Name;
                vm.Margin = new Thickness(0, 0, 0, 3);
                vm.BarHeight = 22; // a TOTAL bar, like the header
            });
            if (!open) return;
            double petTop = p.Rows.Count > 0 ? Math.Max(p.Rows[0].Total, 1) : 1;
            foreach (var pr in p.Rows.Take(MaxSoloRows))
                fills.Add(vm => FillAbilityVm(vm, pr, petTop, p.Total, new Thickness(16, 0, 0, 3)));
        }

        if (_selfExpanded)
        {
            // Your top abilities and the pets, ranked together on one scale;
            // percentages read against the header's combined total.
            var ranked = mine.Take(MaxSoloRows)
                .Select(r => (r.Total, Row: (CombatParser.Row?)r, Pet: -1))
                .ToList();
            for (int i = 0; i < pets.Count; i++) ranked.Add((pets[i].Total, null, i));
            ranked.Sort((x, y) => y.Total.CompareTo(x.Total));
            double top = ranked.Count > 0 ? Math.Max(ranked[0].Total, 1) : 1;

            foreach (var (_, maybeRow, petIx) in ranked)
            {
                if (maybeRow is { } r)
                    fills.Add(vm => FillAbilityVm(vm, r, top, combined, new Thickness(0, 0, 0, 3)));
                else
                    AddPet(pets[petIx], top);
            }
        }
        else if (petTotal > 0)
        {
            // Folded with pets in play (owner, 8 Sep): the header keeps the
            // combined number, and total bars beneath it split it — you
            // and each pet, ranked, each a share of the combined total — so
            // "how much is the pet" still reads at a glance without the
            // ability list. The bars are shares of the HEADER (67% + 33%
            // fills the header's width), not of the largest
            // (owner, 11 Sep: "shouldn't 67% fill 67%?"). A pet's bar folds its
            // own split out even here (owner, 16 Oct).
            double top = Math.Max(1, combined);
            var bars = new List<(double Total, int Pet)> { (selfTotal, -1) };
            for (int i = 0; i < pets.Count; i++) bars.Add((pets[i].Total, i));
            bars.Sort((x, y) => y.Total.CompareTo(x.Total));
            foreach (var (total, petIx) in bars)
            {
                if (petIx >= 0) { AddPet(pets[petIx], top); continue; }
                fills.Add(vm =>
                {
                    vm.Name = _parser.SelfName.Trim();
                    vm.Fraction = total / top;
                    double pct = combined > 0 ? total / combined * 100 : 0;
                    vm.ValueText = $"{FormatDps(dur > 0 ? total / dur : 0)}  ({FormatNum(total)}, {pct:0}%)";
                    vm.Fill = SelfBarFill;
                    vm.Detail = "expand the header for your per-ability split";
                    vm.IsFold = false;
                    vm.Margin = new Thickness(0, 0, 0, 3);
                    vm.BarHeight = 22; // TOTAL bars, like the header
                });
            }
        }

        while (_rows.Count > fills.Count) _rows.RemoveAt(_rows.Count - 1);
        while (_rows.Count < fills.Count) _rows.Add(new MeterRowViewModel());
        for (int i = 0; i < fills.Count; i++) fills[i](_rows[i]);
    }

    /// <summary>One ability row: bar vs `top`, percent vs `pctOf`, drill-down
    /// details (hits, crits, range, misses/resists) on the tooltip.</summary>
    private void FillAbilityVm(MeterRowViewModel row, CombatParser.Row r,
        double top, double pctOf, Thickness margin)
    {
        row.Name = r.Name;
        row.Fraction = top > 0 ? r.Total / top : 0;
        double pct = pctOf > 0 ? r.Total / pctOf * 100 : 0;
        row.ValueText = $"{FormatDps(r.Dps)}  ({FormatNum(r.Total)}, {pct:0}%)";
        row.Fill = FillFor(r.Name);
        row.Margin = margin;
        row.IsFold = false;
        row.BarHeight = 17; // rows recycle — a former pet row must shrink back

        var extra = new List<string>();
        if (r.Hits > 0) extra.Add($"{r.Hits} hit{(r.Hits == 1 ? "" : "s")}");
        if (r.Crits > 0) extra.Add($"{r.Crits} crit");
        if (r.Misses > 0) extra.Add($"{r.Misses} missed");
        if (r.Resists > 0) extra.Add($"{r.Resists} resisted");
        if (r.Max > 0) extra.Add(r.Min < r.Max ? $"{r.Min:N0}–{r.Max:N0}" : $"max {r.Max:N0}");
        row.Detail = string.Join(" · ", extra);
    }

    // Rates hide below these floors rather than lying: 1 proc in a 5-second
    // pull is not "12/min" (the Companion's law 5 — aggregates lie).
    private const double MinActiveSecForPpm = 10;
    private const int MinSwingsForRate = 20;
    private const int MaxProcRows = 8;

    /// <summary>One row per proc lane, busiest first, with PPM and per-100-swings
    /// when the denominators are meaningful. Bars scale to the busiest lane.</summary>
    private void RefreshProcs()
    {
        if (!_procsVisible) return;

        var lanes = _parser.SessionProcs
            .OrderByDescending(kv => kv.Value.Count)
            .Take(MaxProcRows)
            .ToList();
        ProcsHint.Visibility = lanes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        double activeSec = _parser.SessionActiveSeconds;
        int swings = _parser.SessionSwings;
        double maxCount = lanes.Count > 0 ? lanes[0].Value.Count : 1;

        while (_procRows.Count > lanes.Count) _procRows.RemoveAt(_procRows.Count - 1);
        while (_procRows.Count < lanes.Count) _procRows.Add(new MeterRowViewModel());

        for (int i = 0; i < lanes.Count; i++)
        {
            var (name, p) = (lanes[i].Key, lanes[i].Value);
            var row = _procRows[i];
            row.Name = name;
            row.Fraction = p.Count / Math.Max(1, maxCount);
            row.Fill = FillFor(name);

            string ppm = activeSec >= MinActiveSecForPpm
                ? $" · {p.Count * 60 / activeSec:0.0}/min" : "";
            string per100 = swings >= MinSwingsForRate
                ? $" · {100.0 * p.Count / swings:0.0}/100" : "";
            row.ValueText = $"×{p.Count}{ppm}{per100}";

            var extra = new List<string>();
            if (p.Damage > 0) extra.Add($"{FormatNum(p.Damage)} dmg");
            if (p.Heal > 0) extra.Add($"{FormatNum(p.Heal)} healed");
            if (p.Crits > 0) extra.Add($"{p.Crits} crit");
            if (p.Max > 0) extra.Add($"max {p.Max:N0}");
            row.Detail = string.Join(" · ", extra);
        }

        int total = _parser.SessionProcs.Sum(kv => kv.Value.Count);
        ProcsSummary.Text = total == 0 ? "session"
            : activeSec >= MinActiveSecForPpm
                ? $"session · {total:N0} procs · {total * 60 / activeSec:0.0}/min"
                : $"session · {total:N0} procs";
    }

    /// <summary>One bar per configured skill, filled and colored by session hit rate.</summary>
    private void RefreshSkills()
    {
        if (!_skillsVisible) return;

        SkillsHint.Visibility = _skillNames.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        int attempts = 0;
        while (_skillRows.Count > _skillNames.Count) _skillRows.RemoveAt(_skillRows.Count - 1);
        while (_skillRows.Count < _skillNames.Count) _skillRows.Add(new MeterRowViewModel());

        for (int i = 0; i < _skillNames.Count; i++)
        {
            var row = _skillRows[i];
            row.Name = _skillNames[i];

            var s = _parser.GetSessionSkill(_skillNames[i]);
            if (s is null || s.Attempts == 0)
            {
                row.Fraction = 0;
                row.ValueText = "—";
                row.Fill = SkillMidFill;
                row.Detail = s is { Level: > 0 }
                    ? $"skill {s.Level} · no attempts yet this session"
                    : "no attempts yet this session";
                continue;
            }

            attempts += s.Attempts;
            double rate = s.HitRate;
            row.Fraction = rate;
            string crit = s.Crits > 0 && s.Hits > 0 ? $" · {100.0 * s.Crits / s.Hits:0}% crit" : "";
            string max = s.Max > 0 ? $" · max {s.Max:N0}" : "";
            row.ValueText = $"{s.Hits}/{s.Attempts} · {rate * 100:0}%{crit}{max}";
            row.Fill = rate < 0.60 ? SkillLowFill : rate < 0.85 ? SkillMidFill : SkillHighFill;

            var extra = new List<string>();
            if (s.Level > 0)
                extra.Add(s.Ups > 0 ? $"skill {s.Level} (+{s.Ups} this session)" : $"skill {s.Level}");
            if (s.Misses > 0) extra.Add($"{s.Misses} missed");
            if (s.Resists > 0) extra.Add($"{s.Resists} resisted");
            if (s.Crits > 0) extra.Add($"{s.Crits} crit");
            if (s.Max > 0) extra.Add($"max {s.Max:N0}");
            row.Detail = extra.Count > 0 ? string.Join(" · ", extra) : "all landed";
        }

        SkillsSummary.Text = attempts > 0 ? $"session · {attempts:N0} attempts" : "session";
    }

    private void UpdateIncoming()
    {
        IncomingSelfValue.Text = _parser.HasData
            ? $"{FormatDps(_parser.IncomingSelfDps)} dps · {FormatNum(_parser.IncomingSelfTotal)}"
            : "—";

        // Several pets took hits: one line that adds them up, the split on its mouse-over.
        var hurt = _parser.IncomingByPet.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).ToList();
        bool hasPet = hurt.Count > 0 || !string.IsNullOrWhiteSpace(_parser.ActivePet);
        IncomingPetRow.Visibility = hasPet ? Visibility.Visible : Visibility.Collapsed;
        if (hasPet)
        {
            IncomingPetLabel.Text = hurt.Count switch
            {
                0 => _parser.ActivePet + " (pet)",
                1 => hurt[0].Key + " (pet)",
                _ => $"{hurt.Count} pets",
            };
            IncomingPetRow.ToolTip = hurt.Count > 1
                ? string.Join("\n", hurt.Select(kv => $"{kv.Key} · {FormatNum(kv.Value)}"))
                : null;
            IncomingPetValue.Text = _parser.HasData
                ? $"{FormatDps(_parser.IncomingPetDps)} dps · {FormatNum(_parser.IncomingPetTotal)}"
                : "—";
        }
    }

    /// <summary>Stable per-name row color; the logging character is always gold.</summary>
    private Brush FillFor(string name)
    {
        if (name.Equals(_parser.SelfName, StringComparison.OrdinalIgnoreCase)
            || name.Equals("You", StringComparison.OrdinalIgnoreCase))
            return SelfFill;

        if (_fillByName.TryGetValue(name, out var brush)) return brush;
        brush = Palette[_nextColor++ % Palette.Length];
        _fillByName[name] = brush;
        return brush;
    }

    // ---- formatting -------------------------------------------------------------

    private static string FormatDuration(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}"
            : $"{ts.Minutes}:{ts.Seconds:00}";
    }

    private static string FormatDps(double v) =>
        v >= 100 ? v.ToString("N0") : v.ToString("0.0");

    private static string FormatNum(double v) => v.ToString("N0");

    private static Brush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
