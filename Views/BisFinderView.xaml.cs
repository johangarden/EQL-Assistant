using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using EQLOverlay.Services;

namespace EQLOverlay.Views;

/// <summary>
/// The Best-in-slot tab: class-combo chips (prefilled from /who), three
/// weighted priorities, the storages to search — and per slot the top
/// candidates you OWN, with WORN / UPGRADE badges, where each sits, and the
/// items the combo can't wear kept visible but unranked. All scoring in
/// <see cref="BisFinder"/>.
/// </summary>
public partial class BisFinderView : UserControl
{
    private ItemStats _stats = null!;
    private ConfigService? _config;
    private string _charKey = "";
    private List<InventoryStore.CarryRow> _rows = new();
    private string _dumpStamp = "";
    private bool _building;

    private readonly List<string> _combo = new(); // insertion order: the 4th pick evicts the 1st

    /// <summary>The Tools home's line: upgrades sitting in storage on the last board.</summary>
    public int UpgradeCount { get; private set; }
    /// <summary>A board was built from dump rows.</summary>
    public bool HasBoard { get; private set; }
    /// <summary>Owned items that would be BiS at a higher tier — selftest.</summary>
    public int WouldBeCount { get; private set; }

    /// <summary>Your level (the character window's /who or ding) — pool points scale with it.</summary>
    public Func<int>? LevelProvider { get; set; }

    /// <summary>Selftest: the pool rates the board was scored with last.</summary>
    internal BisFinder.PoolRates? RatesForTest { get; private set; }
    // Armor and weapons score on different questions — each view keeps its
    // own priorities; _prio points at whichever is active.
    private string[] _prioArmor = { "AC", "STA", "INT" };
    private string[] _prioWeapon = { "DMG_DLY", "STR", "STA" };
    private string[] _prio;
    private bool _weapons; // false = Armor view
    private BisFinder.WeaponStyle _style = BisFinder.WeaponStyle.DualWield;
    private BisFinder.RangeMode _range = BisFinder.RangeMode.Dps;
    private double _tail; // armor only: weight for every stat outside the three picks
    private readonly double[] _weights = (double[])BisFinder.DefaultWeights.Clone(); // the ×N pills (owner, 3 Oct: 3·2·1 was too steep)
    private bool _backstab; // weapons: only main-hand weapons with a backstab number
    private readonly Dictionary<string, bool> _fold = new(StringComparer.Ordinal); // explicit toggles
    private readonly HashSet<string> _showAll = new(StringComparer.Ordinal); // slots showing every ranked item, not the top three (owner, 17 Oct: Dagas sat fourth)

    private static readonly Brush ChipOnBg = Freeze("#16283E");
    private static readonly Brush ChipOnFg = Freeze("#4FC3F7");
    private static readonly Brush ChipOnLine = Freeze("#4FC3F7");
    private static readonly Brush LaneOnFg = Freeze("#E8C15A");
    private static readonly Brush LaneOnLine = Freeze("#5A6B8C");
    private static readonly Brush ChipOffBg = Freeze("#232B40");
    private static readonly Brush ChipOffFg = Freeze("#7F93AD");
    private static readonly Brush ChipOffLine = Freeze("#3A4560");
    private static readonly Brush HeadFg = Freeze("#5C6B82");
    private static readonly Brush SlotFg = Freeze("#E8C15A");
    private static readonly Brush NameFg = Freeze("#C9D4E3");
    private static readonly Brush DimFg = Freeze("#7F93AD");
    private static readonly Brush DimmerFg = Freeze("#5C6B82");
    private static readonly Brush LineBrush = Freeze("#1F2637");
    private static readonly Brush ScoreFg = Freeze("#81C784");
    private static readonly Brush TierFg = Freeze("#4FC3F7");
    private static readonly Brush Stat1Fg = Freeze("#E8C15A");
    private static readonly Brush UpFg = Freeze("#FFA85C");
    private static readonly Brush WornFg = Freeze("#81C784");
    private static readonly Brush ForeignFg = Freeze("#E57373");
    private static readonly Brush BadgeBg = Freeze("#232B40");

    public BisFinderView()
    {
        InitializeComponent();
        _prio = _prioArmor;
        Board.LayoutUpdated += (_, _) => SyncHeadWidths();
        BuildClassChips();
        BuildViewPills();
        SyncPrioBoxes();
    }

    /// <summary>The priorities a view can pick from — DMG/DLY only means
    /// something for weapons.</summary>
    private (string Key, string Label)[] _options = Array.Empty<(string, string)>();

    private (string Key, string Label)[] OptionsFor(bool weapons) =>
        BisFinder.Priorities.Where(p => weapons || !BisFinder.WeaponOnlyPriorities.Contains(p.Key)).ToArray();

    // ---- Armor | Weapons, and the fighting style --------------------------------

    private static readonly (BisFinder.WeaponStyle Style, string Label)[] Styles =
    {
        (BisFinder.WeaponStyle.DualWield, "Dual wield"),
        (BisFinder.WeaponStyle.ShieldAndOne, "1H + Shield"),
        (BisFinder.WeaponStyle.TwoHanded, "Two-handed"),
    };

    // Segmented controls (owner request, 7 Sep): every one-of-a-few pick is
    // one sliding pill; "Backstab only" is the one true on/off — a switch.
    private Segmented? _viewSeg, _styleSeg, _tailSeg, _rangeSeg;
    private CheckBox? _bsSwitch;
    private static string TailId(double w) => w.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private void BuildViewPills()
    {
        ViewPills.Children.Clear();
        _viewSeg = new Segmented(new[]
        {
            new Segmented.Option("armor", "Armor"),
            new Segmented.Option("weapons", "Weapons"),
        }, _weapons ? "weapons" : "armor", "#E8C15A");
        _viewSeg.Changed += id =>
        {
            _weapons = id == "weapons";
            _prio = _weapons ? _prioWeapon : _prioArmor;
            SyncPrioBoxes();
            Refresh();
        };
        ViewPills.Children.Add(_viewSeg);

        // Everything view-specific lives UNDER the three dropdowns (owner
        // ruling, 4 Sep): the armor tail, or the weapon style + backstab +
        // range — each row shows only for its view.
        TailPills.Children.Clear();
        _styleSeg = new Segmented(Styles.Select(x => new Segmented.Option(x.Style.ToString(), x.Label)), _style.ToString());
        _styleSeg.Changed += id =>
        {
            _style = Enum.Parse<BisFinder.WeaponStyle>(id);
            SavePrefs();
            Refresh();
        };
        TailPills.Children.Add(_styleSeg);

        // Weapons: the rogue's filter — main-hand weapons that carry a backstab number.
        _bsSwitch = new CheckBox
        {
            Content = "Backstab only",
            IsChecked = _backstab,
            FontSize = 11,
            Margin = new Thickness(8, 0, 10, 4),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Show only main-hand weapons the wiki lists with Backstab damage",
        };
        _bsSwitch.Checked += (_, _) => { if (!_building) { _backstab = true; SavePrefs(); Refresh(); } };
        _bsSwitch.Unchecked += (_, _) => { if (!_building) { _backstab = false; SavePrefs(); Refresh(); } };
        TailPills.Children.Add(_bsSwitch);

        // What the range slot is for: a bow build or a stat brooch.
        TailPills.Children.Add(new TextBlock { Text = "Range:", Foreground = DimmerFg, FontSize = 11, Margin = new Thickness(0, 3, 8, 0), Tag = "weapons-gap" });
        _rangeSeg = new Segmented(new[]
        {
            new Segmented.Option(BisFinder.RangeMode.Dps.ToString(), "DPS", "The range slot fights: bows and throwers score by damage"),
            new Segmented.Option(BisFinder.RangeMode.Stat.ToString(), "Stat", "The range slot is a stat slot: brooches and idols score by your priorities"),
        }, _range.ToString());
        _rangeSeg.Changed += id =>
        {
            _range = Enum.Parse<BisFinder.RangeMode>(id);
            SavePrefs();
            Refresh();
        };
        TailPills.Children.Add(_rangeSeg);

        // Armor only: the tail — every other stat at a small weight, so the
        // well-rounded piece isn't scored as nothing (owner request, 4 Sep).
        TailPills.Children.Add(new TextBlock { Text = "Other stats:", Foreground = DimmerFg, FontSize = 11, Margin = new Thickness(0, 3, 8, 0), Tag = "armor-gap" });
        _tailSeg = new Segmented(new[]
        {
            new Segmented.Option(TailId(0), "Off"),
            new Segmented.Option(TailId(0.25), "×0.25"),
            new Segmented.Option(TailId(0.5), "×0.5"),
        }, TailId(_tail));
        _tailSeg.ToolTip = "Every stat outside your three picks counts at this weight (HP/Mana/End at a fifth) — rewards well-rounded pieces";
        _tailSeg.Changed += id =>
        {
            _tail = double.Parse(id, System.Globalization.CultureInfo.InvariantCulture);
            SavePrefs();
            Refresh();
        };
        TailPills.Children.Add(_tailSeg);
    }

    /// <summary>Sync the segments and the switch to the fields (prefs load,
    /// combo reset) and show only the active view's row.</summary>
    private void StyleViewPills()
    {
        _viewSeg?.Select(_weapons ? "weapons" : "armor");
        _styleSeg?.Select(_style.ToString());
        _rangeSeg?.Select(_range.ToString());
        _tailSeg?.Select(TailId(_tail));
        if (_bsSwitch is not null && _bsSwitch.IsChecked != _backstab)
        {
            bool was = _building; _building = true;
            _bsSwitch.IsChecked = _backstab;
            _building = was;
        }
        var weaponsRow = _weapons ? Visibility.Visible : Visibility.Collapsed;
        var armorRow = _weapons ? Visibility.Collapsed : Visibility.Visible;
        if (_styleSeg is not null) _styleSeg.Visibility = weaponsRow;
        if (_bsSwitch is not null) _bsSwitch.Visibility = weaponsRow;
        if (_rangeSeg is not null) _rangeSeg.Visibility = weaponsRow;
        if (_tailSeg is not null) _tailSeg.Visibility = armorRow;
        foreach (var child in TailPills.Children)
            if (child is TextBlock gap)
                gap.Visibility = (gap.Tag is "armor-gap" ? !_weapons : _weapons) ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Init(ItemStats stats, ConfigService? config, string charKey)
    {
        _stats = stats;
        _config = config;
        _charKey = charKey;
        // Priorities and style persist; the combo does NOT — the tab always
        // opens on the character's own /who classes (a saved what-if would
        // only mislead a week later).
        var (_, prio) = _config?.LoadBisPrefs(_charKey) ?? ("", "");
        // "AC/STA/INT;DMG_DLY/STR/STA;DualWield" — armor set, weapon set, style.
        var parts = prio.Split(';');
        if (parts.Length > 0 && parts[0].Split('/', StringSplitOptions.RemoveEmptyEntries) is { Length: 3 } a)
            _prioArmor = a;
        if (parts.Length > 1 && parts[1].Split('/', StringSplitOptions.RemoveEmptyEntries) is { Length: 3 } w)
            _prioWeapon = w;
        if (parts.Length > 2 && Enum.TryParse(parts[2], out BisFinder.WeaponStyle st)) _style = st;
        if (parts.Length > 3 && Enum.TryParse(parts[3], out BisFinder.RangeMode rm)) _range = rm;
        if (parts.Length > 4 && double.TryParse(parts[4], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double tail)) _tail = tail;
        if (parts.Length > 5) _backstab = parts[5] == "bs";
        if (parts.Length > 6 && parts[6].Split('/') is { Length: 3 } wtxt)
            for (int i = 0; i < 3; i++)
                if (double.TryParse(wtxt[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double wv)
                    && BisFinder.WeightSteps.Any(x => Math.Abs(x - wv) < 0.001)) _weights[i] = wv;
        _prio = _weapons ? _prioWeapon : _prioArmor;
        SyncPrioBoxes();
        SyncWeightPills();
    }

    /// <summary>The ×N pills and the panel title say what the picks weigh right now.</summary>
    private void SyncWeightPills()
    {
        var pills = new[] { W1, W2, W3 };
        for (int i = 0; i < 3; i++)
            if (pills[i]?.Child is TextBlock t) t.Text = "×" + BisFinder.WeightText(_weights[i]);
        if (PrioTitle is not null) PrioTitle.Text = "PRIORITIES · WEIGHTED " + string.Join(" · ", _weights.Select(BisFinder.WeightText));
    }

    private void Weight_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement fe && fe.Tag is string tag && int.TryParse(tag, out int i)) CycleWeight(i);
    }

    private void CycleWeight(int i)
    {
        _weights[i] = BisFinder.NextWeight(_weights[i]);
        SyncWeightPills();
        SavePrefs();
        Refresh();
    }

    internal IReadOnlyList<double> WeightsForTest => _weights;
    internal void CycleWeightForTest(int i) => CycleWeight(i);
    internal string ScoreNoteForTest => ScoreNote.Text;
    internal string PrioTitleForTest => PrioTitle.Text;

    /// <summary>Entering the tab starts from who you ARE (owner ruling,
    /// 3 Sep): the combo snaps back to the character's /who classes; the
    /// chips are for what-if detours while you're on the page.</summary>
    public void ResetCombo(string whoClasses)
    {
        if (whoClasses.Length == 0) return;
        _combo.Clear();
        _combo.AddRange(whoClasses.Split('/', StringSplitOptions.RemoveEmptyEntries).Take(3));
        Refresh();
    }

    /// <summary>New dump rows (and the /who combo to prefill when nothing
    /// was chosen yet).</summary>
    public void Update(List<InventoryStore.CarryRow> rows, string whoClasses, string dumpStamp)
    {
        _rows = rows;
        _dumpStamp = dumpStamp;
        if (_combo.Count == 0 && whoClasses.Length > 0)
            _combo.AddRange(whoClasses.Split('/', StringSplitOptions.RemoveEmptyEntries).Take(3));
        Refresh();
    }

    // ---- controls ---------------------------------------------------------------

    private void BuildClassChips()
    {
        ClassChips.Children.Clear();
        foreach (var cls in BisFinder.AllClasses)
        {
            var chip = Chip(cls, cls);
            chip.Width = 58; // equal cells — the grid stays put as the selection changes
            chip.HorizontalAlignment = HorizontalAlignment.Left;
            if (chip.Child is TextBlock tb) tb.HorizontalAlignment = HorizontalAlignment.Center;
            chip.MouseLeftButtonDown += (_, _) =>
            {
                if (!_combo.Remove(cls))
                {
                    _combo.Add(cls);
                    while (_combo.Count > 3) _combo.RemoveAt(0);
                }
                SavePrefs();
                Refresh();
            };
            ClassChips.Children.Add(chip);
        }
    }

    private static Border Chip(string text, string tag) => new()
    {
        Tag = tag,
        CornerRadius = new CornerRadius(9),
        BorderThickness = new Thickness(1),
        Padding = new Thickness(9, 2, 9, 3),
        Margin = new Thickness(0, 0, 5, 5),
        Cursor = System.Windows.Input.Cursors.Hand,
        Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold },
    };

    private static void Paint(Border chip, bool on, Brush onFg, Brush onLine)
    {
        chip.Background = on ? ChipOnBg : ChipOffBg;
        chip.BorderBrush = on ? onLine : ChipOffLine;
        if (chip.Child is TextBlock tb) tb.Foreground = on ? onFg : ChipOffFg;
    }

    private void SyncPrioBoxes()
    {
        _building = true;
        _options = OptionsFor(_weapons);
        var labels = _options.Select(p => p.Label).ToList();
        var boxes = new[] { P1, P2, P3 };
        for (int i = 0; i < 3; i++)
        {
            boxes[i].ItemsSource = labels;
            int ix = Array.FindIndex(_options, p => p.Key == _prio[i]);
            if (ix < 0) { ix = 0; _prio[i] = _options[0].Key; } // a weapon-only key in armor view
            boxes[i].SelectedIndex = ix;
        }
        _building = false;
    }

    private void Prio_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_building) return;
        var boxes = new[] { P1, P2, P3 };
        for (int i = 0; i < 3; i++)
            if (boxes[i].SelectedIndex >= 0 && boxes[i].SelectedIndex < _options.Length)
                _prio[i] = _options[boxes[i].SelectedIndex].Key;
        SavePrefs();
        Refresh();
    }

    private void SavePrefs() =>
        _config?.SaveBisPrefs(_charKey, string.Join("/", _combo),
            string.Join("/", _prioArmor) + ";" + string.Join("/", _prioWeapon) + ";" + _style + ";" + _range
            + ";" + _tail.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ";" + (_backstab ? "bs" : "")
            + ";" + string.Join("/", _weights.Select(BisFinder.WeightText)));

    // ---- the board -----------------------------------------------------------------

    private void Refresh()
    {
        if (_stats is null || Board is null) return;

        foreach (var child in ClassChips.Children)
            if (child is Border c && c.Tag is string cls)
                Paint(c, _combo.Contains(cls), ChipOnFg, ChipOnLine);
        ClassHint.Text = _combo.Count == 0
            ? "No combo picked — every wearable item counts. Run /who in game to prefill yours."
            : $"Ranking for {string.Join("/", _combo)} — an item counts when ANY of these classes may wear it."
              + (_dumpStamp.Length > 0 ? $"  Snapshot {_dumpStamp}." : "");

        StyleViewPills();
        // Pools as stat points at your combo and level (owner, 28 Sep: HP counted 1:1 with STA).
        var rates = BisFinder.RatesFor(_combo, LevelProvider?.Invoke() ?? 0);
        RatesForTest = rates;
        ScoreNote.Text = $"Score = {BisFinder.WeightText(_weights[0])}·p1 + {BisFinder.WeightText(_weights[1])}·p2 + {BisFinder.WeightText(_weights[2])}·p3 on tier-scaled values — click a ×N to change it. HP and mana count as the stat points they equal: "
            + $"1 STA ≈ {rates.HpPerSta:0.#} HP{(rates.HpClass.Length > 0 ? $" ({rates.HpClass})" : "")}"
            + (rates.ManaStats.Length > 0 ? $" · 1 {rates.ManaStats} ≈ {rates.ManaPerPoint:0.#} mana" : " · mana counts nothing — no mana class")
            + $" at level {rates.Level}{(LevelProvider?.Invoke() is > 0 ? "" : " (assumed — type /who)")}. Rates from eqlwiki's Game Mechanics and Statistics pages.";
        var all = BisFinder.Build(_rows, _stats, _combo, _prio, tailWeight: _weapons ? 0 : _tail, rates: rates, weights: _weights);
        var result = _weapons ? BisFinder.WeaponView(all, _style, _range, _backstab) : BisFinder.ArmorView(all);
        BuildVerdicts(result);
        BuildBoard(result);
        UpgradeCount = result.Slots.Sum(sl => sl.Upgrades.Count());
        HasBoard = _rows.Count > 0;
    }

    private void BuildVerdicts(BisFinder.Result result)
    {
        Verdicts.Children.Clear();
        string PrioText() => string.Join(" → ", _prio.Select(Label));

        var upgrades = result.Slots
            .SelectMany(s => s.Upgrades.Select(u => (Slot: s, Pick: u)))
            .ToList();
        if (upgrades.Count > 0)
        {
            var slotNames = upgrades.Select(u => u.Slot.Label).Distinct().ToList();
            Verdict($"{upgrades.Count} upgrade(s) sitting in storage under {PrioText()}: "
                    + string.Join(", ", slotNames) + ".", caveat: false);
            // The biggest jump: pick score minus the weakest worn score in its slot.
            var best = upgrades
                .Select(u =>
                {
                    double worn = u.Slot.Ranked.Where(c => c.Worn).Select(c => c.Score)
                        .DefaultIfEmpty(0).Min();
                    return (u.Slot, u.Pick, Gain: u.Pick.Score - worn);
                })
                .OrderByDescending(x => x.Gain).First();
            var wornItem = best.Slot.Ranked.Where(c => c.Worn).OrderBy(c => c.Score).FirstOrDefault();
            Verdict($"Biggest jump: {best.Pick.Name} ({SlotFinder.LaneLabel(best.Pick.Lane)} · {SlotFinder.PrettyLocation(best.Pick.Location, best.Pick.Lane)}) "
                    + (wornItem is null
                        ? $"fills your empty {best.Slot.Label} slot — score {best.Pick.Score:0}."
                        : $"beats your worn {wornItem.Name} by {best.Gain:0} points in {best.Slot.Label}."),
                caveat: false);
        }
        else if (result.Considered > 0)
        {
            Verdict($"Nothing in storage beats what you wear under {PrioText()} — you're wearing your best.", caveat: false);
        }
        else
        {
            Verdict("No wearable items in the searched storages (or no dump yet).", caveat: true);
        }
        // What would be BiS with motes (owner, 5 Oct): the cheapest climbs first, three named.
        var wouldBe = result.Slots.SelectMany(sl => sl.Projected.Select(pj => (Slot: sl, Pj: pj))).OrderBy(x => x.Pj.Xp).ThenByDescending(x => x.Pj.Score).ToList();
        if (wouldBe.Count > 0)
        {
            WouldBeCount = wouldBe.Count;
            Verdict($"{wouldBe.Count} item(s) you own would be BiS if upgraded: "
                    + string.Join(", ", wouldBe.Take(3).Select(x => $"{x.Pj.Item.BaseName} +{x.Pj.Item.Tier} → +{x.Pj.Tier} ({x.Slot.Label}, {x.Pj.Item.Score:0} → {x.Pj.Score:0}, {x.Pj.Xp} XP)"))
                    + (wouldBe.Count > 3 ? ", …" : "") + ". Cheapest climb first; each row says what it takes.", caveat: false);
        }
        else WouldBeCount = 0;

        if (result.Unknown.Count > 0)
            Verdict($"{result.Unknown.Count} item(s) skipped — no wiki entry yet, stats unknown, not ranked: "
                    + string.Join(", ", result.Unknown.Take(4))
                    + (result.Unknown.Count > 4 ? ", …" : "") + ".", caveat: true);
    }

    private void Verdict(string text, bool caveat)
    {
        var line = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2) };
        line.Inlines.Add(new Run(caveat ? "◇ " : "◆ ") { Foreground = caveat ? DimmerFg : SlotFg, FontSize = 9 });
        line.Inlines.Add(new Run(text) { Foreground = caveat ? DimFg : NameFg });
        Verdicts.Children.Add(line);
    }

    private static string Label(string key) =>
        Array.Find(BisFinder.Priorities, p => p.Key == key).Label is { Length: > 0 } l ? l : key;

    private void BuildBoard(BisFinder.Result result)
    {
        Board.Children.Clear();
        Board.RowDefinitions.Clear();
        Board.ColumnDefinitions.Clear();
        BoardHead.Children.Clear();
        BoardHead.RowDefinitions.Clear();
        BoardHead.ColumnDefinitions.Clear();

        // ITEM · SCORE · p1 · p2 · p3 · OTHER · WHERE · CLASSES — the item line keeps
        // room for its pills; OTHER and CLASSES wrap instead of squeezing it.
        Board.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.5, GridUnitType.Star), MinWidth = 320 });
        for (int i = 0; i < 4; i++)
            Board.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Board.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 160 });
        Board.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Board.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MaxWidth = 200 });
        // The sticky title row mirrors the columns; SyncHeadWidths pins each to the board's measured width.
        foreach (var cd in Board.ColumnDefinitions)
            BoardHead.ColumnDefinitions.Add(new ColumnDefinition { Width = cd.Width, MinWidth = cd.MinWidth, MaxWidth = cd.MaxWidth });
        BoardHead.RowDefinitions.Add(new RowDefinition());
        Cell("ITEM", 0, 0, HeadFg, right: false, size: 9.5, bold: true, host: BoardHead);
        Cell("SCORE", 0, 1, HeadFg, right: true, size: 9.5, bold: true, host: BoardHead);
        for (int i = 0; i < 3; i++)
            Cell(Label(_prio[i]).ToUpperInvariant(), 0, 2 + i, HeadFg, right: true, size: 9.5, bold: true, host: BoardHead);
        Cell("OTHER", 0, 5, HeadFg, right: false, size: 9.5, bold: true, host: BoardHead);
        Cell("WHERE", 0, 6, HeadFg, right: false, size: 9.5, bold: true, host: BoardHead);
        Cell("CLASSES", 0, 7, HeadFg, right: false, size: 9.5, bold: true, host: BoardHead);
        // The titles no longer share the board's measure, so a number column must be at
        // least as wide as its title — else "SCORE" over a "17" reads "S…".
        foreach (var hb in BoardHead.Children.OfType<Border>())
        {
            hb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var cd = Board.ColumnDefinitions[Grid.GetColumn(hb)];
            cd.MinWidth = Math.Max(cd.MinWidth, hb.DesiredSize.Width);
        }

        int row = 0;

        // Owner rulings (2 Sep): only what the combo can wear; two-slot
        // slots split into SLOT 1 / SLOT 2, each its pick + ONE alternative;
        // single slots the pick + two alternatives. Worn items always show,
        // even when they fell below the alternatives — you should see what
        // you're wearing against the winner.
        // Slot headers fold (Johan, 2 Sep): a slot you already wear the best
        // of collapses to "HEAD  BiS"; a slot with an upgrade in storage opens
        // with "1 UPGRADE". Any header toggles on click.
        void SlotHeader(string key, string label, bool open, bool upgrade, BisFinder.Projection? wouldBe = null, int hidden = 0, string? allKey = null)
        {
            Board.RowDefinitions.Add(new RowDefinition());
            var head = new TextBlock
            {
                FontSize = 10.5, FontWeight = FontWeights.Bold,
                Margin = new Thickness(2, open ? 12 : 7, 0, open ? 3 : 2),
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            head.Inlines.Add(new Run(open ? "▾ " : "▸ ") { Foreground = SlotFg, FontSize = 9.5 });
            head.Inlines.Add(new Run(label.ToUpperInvariant()) { Foreground = open ? SlotFg : DimFg });
            Badge(head, upgrade ? "UPGRADE" : "BiS", upgrade ? UpFg : WornFg);
            if (wouldBe is not null) Badge(head, $"{wouldBe.Item.BaseName.ToUpperInvariant()} WOULD BEAT IT AT +{wouldBe.Tier}", UpFg); // folded slots still tell (owner, 5 Oct)
            if (allKey is not null && (hidden > 0 || _showAll.Contains(allKey)))
            {
                // SHOW ALL · 4 opens the slot's whole ranking; TOP 3 folds it back to the picks and the nearest alternatives.
                bool all = _showAll.Contains(allKey);
                var more = Badge(head, all ? "TOP 3" : $"SHOW ALL · {hidden} MORE", HeadFg);
                more.Cursor = System.Windows.Input.Cursors.Hand;
                more.ToolTip = all ? "Back to the picks and the nearest alternatives" : $"{hidden} more ranked item(s) sit below the three shown — list them all";
                string ak = allKey;
                more.MouseLeftButtonDown += (_, e) => { e.Handled = true; if (!_showAll.Add(ak)) _showAll.Remove(ak); _fold[key] = true; Refresh(); };
            }
            head.MouseLeftButtonDown += (_, _) =>
            {
                _fold[key] = !open;
                Refresh();
            };
            Grid.SetRow(head, row);
            Grid.SetColumnSpan(head, 8);
            Board.Children.Add(head);
            row++;
        }

        void Divider()
        {
            Board.RowDefinitions.Add(new RowDefinition());
            var line = new Border
            {
                Height = 1, Background = Freeze("#2C3650"), Margin = new Thickness(0, 14, 0, 4),
            };
            Grid.SetRow(line, row);
            Grid.SetColumnSpan(line, 8);
            Board.Children.Add(line);
            row++;
        }

        void RenderRow(BisFinder.Candidate c, bool pick, bool upgrade, BisFinder.Projection? at = null)
        {
            Board.RowDefinitions.Add(new RowDefinition());
            // The slot finder's item line (owner, 1 Oct): icon · name · +N pill · tags.
            var tags = new List<ItemChips.Tag>();
            if (c.Worn) tags.Add(ItemChips.Tag.Worn);
            if (upgrade) tags.Add(ItemChips.Tag.Upgrade);
            if (c.ClassesUnknown) tags.Add(ItemChips.Tag.Unknown);
            var name = ItemChips.Linkify(ItemChips.Name(c.BaseName, c.Tier, c.Rec.Icon, pick ? NameFg : DimFg, c.Copies, tags.ToArray()), c.Rec.Name);
            if (at is not null) name.Children.Add(ItemChips.Chip(ItemChips.Tag.WouldBe, $"BiS AT +{at.Tier}"));
            CellHost(name, row, 0);
            if (at is null) Cell($"{c.Score:0}", row, 1, pick ? ScoreFg : DimFg, right: true, size: 13, bold: pick);
            else
            {
                // "17 → 31": what it scores now, what it would at the tier that beats the pick.
                var sc = new TextBlock { FontSize = 13, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                sc.Inlines.Add(new Run($"{c.Score:0}") { Foreground = DimFg });
                sc.Inlines.Add(new Run(" → ") { Foreground = DimmerFg, FontSize = 11 });
                sc.Inlines.Add(new Run($"{at.Score:0}") { Foreground = UpFg, FontWeight = FontWeights.SemiBold });
                CellHost(sc, row, 1);
            }
            // At a projected tier the stat columns show the item AS IT WOULD BE, so the score adds up.
            var statsShown = at is null ? c.Stats : BisFinder.ScaledStats(c.Rec, at.Tier);
            for (int i = 0; i < 3; i++)
            {
                int v = statsShown.GetValueOrDefault(_prio[i]);
                Cell(v != 0 ? StatText(_prio[i], v) : "—", row, 2 + i,
                    v != 0 ? (at is not null ? UpFg : i == 0 ? Stat1Fg : NameFg) : DimmerFg, right: true);
            }
            CellHost(new TextBlock { Text = OtherText(c), FontSize = 11, Foreground = DimFg, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }, row, 5);
            CellHost(WhereCell(c), row, 6);
            CellHost(new TextBlock { Text = c.Rec.Classes.Length > 0 ? c.Rec.Classes : "—", FontSize = 10.5, Foreground = DimmerFg, TextWrapping = TextWrapping.Wrap, MaxWidth = 180, VerticalAlignment = VerticalAlignment.Center }, row, 7);
            row++;
        }

        // Every slot becomes one foldable entry — paired slots become TWO
        // (EAR 1, EAR 2 …), each with its own verdict. Upgrades list first,
        // then a divider, then the slots you already wear the best of.
        var entries = new List<(string Key, string Label, bool Upgrade, BisFinder.Projection? WouldBe, int Hidden, string? AllKey, Action Render)>();
        // Under a slot's rows: the owned items that would be BiS at a higher tier (owner, 5 Oct), best first.
        void ProjectedRows(List<BisFinder.Projection> projected)
        {
            if (projected.Count == 0) return;
            Board.RowDefinitions.Add(new RowDefinition());
            var sub = new TextBlock { Text = "WOULD BE BiS IF UPGRADED — stats and score at the tier that beats the pick · cheapest climb first", Foreground = HeadFg, FontSize = 9, FontWeight = FontWeights.Bold, Margin = new Thickness(2, 6, 0, 1) };
            Grid.SetRow(sub, row); Grid.SetColumnSpan(sub, 8); Board.Children.Add(sub);
            row++;
            foreach (var pj in projected.Take(3))
            {
                RenderRow(pj.Item, false, false, pj);
                // The bill (eqlwiki's doubling XP) and the two ways to pay it: motes Majors-first by step,
                // or duplicates — merged as they drop, or filled to +4 with Majors and merged (the ceiling trick).
                Board.RowDefinitions.Add(new RowDefinition());
                var cost = new TextBlock { FontSize = 10.5, Margin = new Thickness(32, -2, 0, 5), TextWrapping = TextWrapping.Wrap };
                cost.Inlines.Add(new Run(pj.Climb + ".  ") { Foreground = NameFg });
                cost.Inlines.Add(new Run("Motes: ") { Foreground = DimFg, FontWeight = FontWeights.SemiBold });
                cost.Inlines.Add(new Run(pj.MoteRoute + ".  ") { Foreground = DimFg });
                cost.Inlines.Add(new Run("Fragments: ") { Foreground = DimFg, FontWeight = FontWeights.SemiBold });
                cost.Inlines.Add(new Run(pj.FragmentRoute + ".  ") { Foreground = DimFg });
                cost.Inlines.Add(new Run("Duplicates: ") { Foreground = DimFg, FontWeight = FontWeights.SemiBold });
                cost.Inlines.Add(new Run(pj.CopyRoute + ".") { Foreground = DimFg });
                Grid.SetRow(cost, row); Grid.SetColumnSpan(cost, 8); Board.Children.Add(cost);
                row++;
            }
        }
        foreach (var slot in result.Slots)
        {
            if (slot.Ranked.Count == 0) continue;
            var upgrades = slot.Upgrades.ToHashSet();
            var picks = slot.Picks.ToList();
            var projected = slot.Projected.OrderBy(pj => pj.Xp).ThenByDescending(pj => pj.Score).ToList(); // cheapest climb first — XP, not steps
            var headline = projected.FirstOrDefault();

            if (slot.Count == 1)
            {
                bool all1 = _showAll.Contains(slot.Key);
                var top = slot.Ranked.Take(3).Concat(slot.Ranked.Skip(3).Where(c => c.Worn)).ToList();
                int hidden1 = slot.Ranked.Count - top.Count;
                entries.Add((slot.Key, slot.Label, upgrades.Count > 0, headline, hidden1, slot.Key, () =>
                {
                    foreach (var c in all1 ? slot.Ranked : top)
                        RenderRow(c, picks.Contains(c), upgrades.Contains(c));
                    ProjectedRows(projected);
                }));
                continue;
            }

            // Two slots, one earring per ear (Johan, 2 Sep): a worn pick keeps
            // its slot; a storage pick takes the slot of the WEAKEST worn item
            // it displaces, which shows right under it as what it replaces.
            // Then one alternative from storage per slot.
            var wornPicks = picks.Where(c => c.Worn).ToList();
            var freePicks = picks.Where(c => !c.Worn).ToList();
            var displaced = slot.Ranked.Where(c => c.Worn && !picks.Contains(c))
                .OrderBy(c => c.Score).ToList(); // weakest goes first
            var alts = slot.Ranked.Where(c => !c.Worn && !picks.Contains(c)).ToList();
            int dispIx = 0;

            var subSlots = new List<(BisFinder.Candidate? Pick, BisFinder.Candidate? Replaces)>();
            foreach (var w in wornPicks) subSlots.Add((w, null));
            foreach (var f in freePicks)
                subSlots.Add((f, dispIx < displaced.Count ? displaced[dispIx++] : null));
            while (subSlots.Count < slot.Count) subSlots.Add((null, null));

            // Rows the pair shows by default: each sub-slot's pick, what it displaces and one alternative.
            var pairShown = new HashSet<BisFinder.Candidate>(subSlots.Select(x => x.Pick).Concat(subSlots.Select(x => x.Replaces)).Where(c => c is not null)!.Cast<BisFinder.Candidate>().Concat(alts.Take(subSlots.Count)));
            var pairRest = slot.Ranked.Where(c => !pairShown.Contains(c)).ToList();
            bool allPair = _showAll.Contains(slot.Key);
            for (int s = 0; s < subSlots.Count; s++)
            {
                var (pick, replaces) = subSlots[s];
                var alt = s < alts.Count ? alts[s] : null;
                bool upgrade = pick is not null && upgrades.Contains(pick);
                bool last = s == subSlots.Count - 1; // the pair's projections (and the rest of the ranking) hang under its last sub-slot
                entries.Add(($"{slot.Key}{s + 1}", $"{slot.Label} {s + 1}", upgrade, last ? headline : null, last ? pairRest.Count : 0, last ? slot.Key : null, () =>
                {
                    if (pick is not null) RenderRow(pick, true, upgrade);
                    if (replaces is not null) RenderRow(replaces, false, false);
                    if (alt is not null) RenderRow(alt, false, false);
                    if (last && allPair) foreach (var c in pairRest) RenderRow(c, false, false);
                    if (last) ProjectedRows(projected);
                }));
            }
        }

        void Emit((string Key, string Label, bool Upgrade, BisFinder.Projection? WouldBe, int Hidden, string? AllKey, Action Render) e)
        {
            // Weapons: three slots, room for all — open even when BiS (owner ruling).
            bool open = _fold.TryGetValue(e.Key, out bool o) ? o : (e.Upgrade || _weapons);
            SlotHeader(e.Key, e.Label, open, e.Upgrade, e.WouldBe, e.Hidden, e.AllKey);
            if (open) e.Render();
        }

        // Weapons keep the hands' order - Primary, Secondary, Range, Ammo -
        // no matter what's an upgrade (owner ruling). Armor sorts upgrades
        // to the top, a divider, then the slots you already wear the best of.
        if (_weapons)
        {
            foreach (var e in entries) Emit(e);
            return;
        }
        var withUpgrades = entries.Where(e => e.Upgrade).ToList();
        var solved = entries.Where(e => !e.Upgrade).ToList();
        foreach (var e in withUpgrades) Emit(e);
        if (withUpgrades.Count > 0 && solved.Count > 0) Divider();
        foreach (var e in solved) Emit(e);
    }

    private static string StatText(string key, int v) => key switch
    {
        "AC" or "DMG_DLY" => v.ToString(),
        "HASTE" => v + "%",
        _ => (v > 0 ? "+" : "") + v,
    };

    /// <summary>Everything the item grants that isn't a priority column —
    /// the three biggest, weapons leading with DMG/DLY, 2H called out.</summary>
    private string OtherText(BisFinder.Candidate c)
    {
        var parts = new List<string>();
        if (c.Stats.TryGetValue("DMG", out int dmg) && c.Stats.TryGetValue("DELAY", out int dly))
            parts.Add($"{dmg}/{dly}");
        if (c.TwoHanded) parts.Add("2H");
        if (c.Stats.TryGetValue("BACKSTAB", out int bs)) parts.Add($"BS {bs}");
        var skip = new HashSet<string>(_prio, StringComparer.Ordinal)
            { "DMG", "DELAY", "DMG_DLY", "BACKSTAB", "RESISTS" };
        parts.AddRange(c.Stats
            .Where(kv => !skip.Contains(kv.Key) && kv.Value != 0)
            .OrderByDescending(kv => Math.Abs(kv.Value))
            .Take(3)
            .Select(kv => $"{ItemStats.StatLabel(kv.Key.Replace('_', ' '))} {StatText(kv.Key, kv.Value)}"));
        if (c.Rec.Effects.Length > 0)
            parts.Add(c.Rec.Effects.Length > 28 ? c.Rec.Effects[..28] + "…" : c.Rec.Effects);
        return parts.Count > 0 ? string.Join(" · ", parts) : "—";
    }

    private static Border Badge(TextBlock host, string text, Brush fg)
    {
        host.Inlines.Add(new Run("  "));
        var badge = new Border
        {
            Background = BadgeBg, CornerRadius = new CornerRadius(7),
            Padding = new Thickness(6, 0, 6, 1),
            Child = new TextBlock { Text = text, FontSize = 9.5, FontWeight = FontWeights.SemiBold, Foreground = fg },
        };
        host.Inlines.Add(new InlineUIContainer(badge) { BaselineAlignment = BaselineAlignment.Center });
        return badge;
    }

    private void CellHost(UIElement child, int row, int col, Grid? host = null)
    {
        var border = new Border
        {
            BorderBrush = LineBrush, BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(2, 4, 8, 3), Child = child,
        };
        Grid.SetRow(border, row);
        Grid.SetColumn(border, col);
        (host ?? Board).Children.Add(border);
    }

    /// <summary>The title row is a separate grid above the scroller: after every board
    /// layout, pin its columns to the board's measured widths so they line up.</summary>
    private void SyncHeadWidths()
    {
        if (Board.ActualWidth < 1 || BoardHead.ColumnDefinitions.Count != Board.ColumnDefinitions.Count) return;
        for (int i = 0; i < Board.ColumnDefinitions.Count; i++)
        {
            double w = Board.ColumnDefinitions[i].ActualWidth;
            var cd = BoardHead.ColumnDefinitions[i];
            if (!cd.Width.IsAbsolute || Math.Abs(cd.Width.Value - w) > 0.5) { cd.MinWidth = 0; cd.Width = new GridLength(w); }
        }
        if (Math.Abs(BoardHead.Width - Board.ActualWidth) > 0.5) BoardHead.Width = Board.ActualWidth;
    }

    internal Grid BoardHeadForTest => BoardHead;
    /// <summary>Unfold one slot entry ("WRIST2", "HEAD") — selftest and the render's EQL_BIS_OPEN.</summary>
    internal void OpenForTest(string key) { _fold[key] = true; Refresh(); }
    /// <summary>List a slot's whole ranking ("WRIST", "PRIMARY") — selftest.</summary>
    internal void ShowAllForTest(string slotKey) { _showAll.Add(slotKey); Refresh(); }
    internal Grid BoardForTest => Board;

    /// <summary>The place, the slot finder's way: a lane badge and the dump's words
    /// made readable ("BANK  Bank 2 · slot 2", "STORAGE  Storage").</summary>
    private static TextBlock WhereCell(BisFinder.Candidate c)
    {
        var tb = new TextBlock { FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        Brush laneFg = c.Lane == "worn" ? LaneOnFg : c.Lane == "bank" ? TierFg : DimFg;
        var badge = new Border
        {
            BorderBrush = laneFg, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), Padding = new Thickness(4, 0, 4, 0),
            Child = new TextBlock { Text = SlotFinder.LaneLabel(c.Lane).ToUpperInvariant(), FontSize = 8.5, FontWeight = FontWeights.Bold, Foreground = laneFg },
        };
        tb.Inlines.Add(new System.Windows.Documents.InlineUIContainer(badge) { BaselineAlignment = System.Windows.BaselineAlignment.Center });
        tb.Inlines.Add(new System.Windows.Documents.Run("  " + SlotFinder.PrettyLocation(c.Location, c.Lane)) { Foreground = NameFg });
        return tb;
    }

    private void Cell(string text, int row, int col, Brush fg, bool right,
        double size = 12, bool bold = false, Grid? host = null)
    {
        CellHost(new TextBlock
        {
            Text = text, FontSize = size, Foreground = fg,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(col == 0 ? 0 : 8, 0, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = col == 5 ? 260 : 400,
        }, row, col, host);
    }

    private static Brush Freeze(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
