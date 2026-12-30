using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using EQLOverlay.Interop;
using EQLOverlay.Services;

namespace EQLOverlay.Views;

/// <summary>
/// The Tools window (owner, 29 Sep: "we built a lot of tools lately and placed
/// them under other functions — pull them out into a Tools section"). One
/// place for everything you open ON PURPOSE to make a decision: spell
/// efficiency, invocations, the BiS finder, race unlocks, resists and the
/// tradeskill helper (its card is shown and hidden from here — the toolbar's
/// hammer opens this window). Live panels stay under ☰ → Panels; records
/// (loot, raid kills, fights, charmed pets) stay in their own windows.
/// </summary>
public sealed class ToolsWindow : Window
{
    /// <summary>What the tools need from the app.</summary>
    public sealed class Context
    {
        public required SpellLibrary Library { get; init; }
        public SpellYield? Yield { get; init; }
        public Func<string> Classes { get; init; } = () => "";
        public Func<int> Level { get; init; } = () => 0;
        public Func<string> Snapshot { get; init; } = () => "";
        public Func<string?> LogPath { get; init; } = () => null;
        public string? ViewStatePath { get; init; }
        public RaceBook? Races { get; init; }
        /// <summary>reincarnation.json — the reincarnation planner's ticks and priorities, per character.</summary>
        public string? ReincarnationPath { get; init; }
        public ResistBook? Resists { get; init; }
        public Func<string> Zone { get; init; } = () => "";
        public required TradeskillData TsData { get; init; }
        public TradeskillWatch? Ts { get; init; }
        public Func<bool> TsVisible { get; init; } = () => false;
        public Func<string> TsSkill { get; init; } = () => "";
        public Action ToggleTs { get; init; } = () => { };
        public Action<string> PickTs { get; init; } = _ => { };
        public Func<(List<InventoryStore.CarryRow>? Rows, DateTime Stamp, InventoryStore.Dump? Dump)> Dump { get; init; } = () => (null, default, null);
        public ConfigService? Config { get; init; }
        public Func<string> CharKey { get; init; } = () => "";
        /// <summary>tools-prefs.json — the slot finder's and focus planner's remembered picks.</summary>
        public string? ToolPrefsPath { get; init; }
        public Statistics? Stats { get; init; }
        public RaidKills? Raids { get; init; }
        /// <summary>The charm ledger behind Charmed pets (moved from the Character window, 3 Oct).</summary>
        public CharmBook? Charms { get; init; }
        /// <summary>The Focus effects page hosts the Character window's audit board on its own: it reads the dump itself.</summary>
        public Func<(string EqRoot, string Name, string Server)> Character { get; init; } = () => ("", "", "");
        public SessionStats? Session { get; init; }
        /// <summary>The travel guide's memory (bind zone, recent destinations, switches) — the main window feeds it the log.</summary>
        public TravelGuide.Memory? Travel { get; init; }
        /// <summary>Where you level fastest, counted from the log — the Leveling page.</summary>
        public LevelingBook? Leveling { get; init; }
    }

    private static Brush F(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
    private static readonly Brush RailBg = F("#121824"), Surface = F("#1B2130"), Card = F("#232B3D"), Line = F("#2A3347"), Edge = F("#3A4560"),
        Text = F("#E6ECF5"), Dim = F("#C9D4E3"), Hint = F("#7F93AD"), Faint = F("#5C6B82"), Gold = F("#E8C15A"), GoldBg = F("#2A2210"),
        GoldEdge = F("#7A5B22"), Green = F("#81C784"), GreenDark = F("#3D7A46"), Warn = F("#FFB074");

    public static readonly (string Id, string Label, string Icon)[] Pages =
    {
        ("home", "Home", "M4 11 L12 4 L20 11 L20 20 L4 20 Z"),
        ("eff", "Spell efficiency", "M4 20 L4 10 L6 10 L6 20 Z M10 20 L10 4 L12 4 L12 20 Z M16 20 L16 13 L18 13 L18 20 Z"),
        ("inv", "Invocations", "M12 4 A8 8 0 1 0 12.01 4 Z M11 7 L13 7 L13 12 L16 14 L15 15.6 L11 13 Z"),
        ("bis", "BiS finder", "M12 3 L19 6 L19 12 C19 16 16 19 12 21 C8 19 5 16 5 12 L5 6 Z"),
        ("slots", "Slot finder", "M4 4 H10 V10 H4 Z M14 4 H20 V10 H14 Z M4 14 H10 V20 H4 Z M16 14 H18 V16.5 H20.5 V18.5 H18 V21 H16 V18.5 H13.5 V16.5 H16 Z"),
        ("focus", "Focus planner", "M12 2.5 L14.7 8.4 L21 9.2 L16.4 13.6 L17.6 20 L12 16.9 L6.4 20 L7.6 13.6 L3 9.2 L9.3 8.4 Z"),
        ("races", "Race unlocks", "M9 5 A3.5 3.5 0 1 0 9.01 5 Z M3 20 C3 15 6 13 9 13 C12 13 15 15 15 20 Z M16.5 7 A2.8 2.8 0 1 0 16.51 7 Z M16 20 C16 16 17 14.5 18.5 14.5 C20 14.5 21.5 16 21.5 20 Z"),
        ("reinc", "Reincarnation", "M12 4 A8 8 0 1 1 4.5 9.2 L6.4 9.9 A6 6 0 1 0 12 6 L12 8.5 L7.5 5 L12 1.5 Z"),
        ("fx", "Focus effects", "M12 3 L21 12 L12 21 L3 12 Z M12 8.2 L15.8 12 L12 15.8 L8.2 12 Z"),
        ("charms", "Charmed pets", "M12 21 C7 16.5 3 13.5 3 9 A4.5 4.5 0 0 1 12 6.5 A4.5 4.5 0 0 1 21 9 C21 13.5 17 16.5 12 21 Z"),
        ("res", "Resists", "M12 3 C15 7 18 9 18 13 A6 6 0 0 1 6 13 C6 9 9 7 12 3 Z"),
        ("ts", "Tradeskills", "M5 21 L4 20 L13 11 L14 12 Z M11.5 6.5 L14.5 3.5 L20.5 9.5 L17.5 12.5 Z"),
        ("travel", "Travel", "M12 2 C8 2 5 5 5 9 C5 14 12 22 12 22 C12 22 19 14 19 9 C19 5 16 2 12 2 Z M12 6.2 A2.8 2.8 0 1 0 12.01 6.2 Z"),
        ("level", "Leveling", "M4 20 L4 14 L8 14 L8 20 Z M10 20 L10 9 L14 9 L14 20 Z M16 20 L16 4 L20 4 L20 20 Z M3 9 L7 5 L7 7.5 L11 3.5 L12.4 4.9 L8.4 8.9 L11 9 Z"),
        // Statistics last on the rail (owner, 4 Oct: "move statistics down at the bottom").
        ("stats", "Statistics", "M3 21 L3 19 L21 19 L21 21 Z M5 17 L5 11 L8 11 L8 17 Z M10.5 17 L10.5 4 L13.5 4 L13.5 17 Z M16 17 L16 8 L19 8 L19 17 Z"),
    };

    private readonly Context _c;
    private readonly StackPanel _rail = new() { Margin = new Thickness(8, 12, 8, 12) };
    private readonly PagePin _pin; // PIN ABOVE GAME, like every other window (owner, 4 Oct: "tool page missing the pin")
    private readonly ContentControl _host = new();
    private string _page = "home";
    private SpellLibraryPanel? _library;
    private BisFinderView? _bis;
    private RacesView? _races;
    private ReincarnationView? _reinc;
    private Reincarnation? _reincStore;
    private ResistsView? _resists;
    private SlotFinderView? _slots;
    private FocusPlannerView? _focus;
    private StatisticsView? _statsView;
    private InventoryPanel? _fx;          // the focus audit board — the Character window's panel on its focus tab alone
    private (string, string, string) _fxFor;
    private CharmsView? _charms;
    private TravelView? _travel;
    private readonly Lazy<TravelGuide> _travelData = new(() => new TravelGuide());
    private TravelGuide.Memory? _travelMem;
    private LevelingView? _leveling;
    // One wiki item table for the BiS finder, the slot finder and the focus planner.
    private readonly Lazy<ItemStats> _stats = new(() => new ItemStats());
    private readonly Lazy<FocusEffects> _focusData = new(() => new FocusEffects());
    private ToolPrefs? _prefs;

    public ToolsWindow(Context context)
    {
        _c = context;
        Title = "EQL Assistant — Tools";
        // Wide enough for the Efficiency table beside the rail.
        Width = Math.Min(1320, SystemParameters.WorkArea.Width - 40); Height = Math.Min(820, SystemParameters.WorkArea.Height - 40);
        MinWidth = 760; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        DialogPlacement.Persist(this, "tools"); // remembered bounds + the pin's Topmost
        _pin = DialogPlacement.Pin(this, "tools");
        _pin.Margin = new Thickness(0);
        _pin.VerticalAlignment = VerticalAlignment.Center;
        SetResourceReference(BackgroundProperty, "Brush.Window");
        Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/assets/eqloverlay.ico"));
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Themes/Controls.xaml", UriKind.Relative) });

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var rail = new Border { Background = RailBg, BorderBrush = Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = _rail };
        grid.Children.Add(rail);
        var main = new Border { Padding = new Thickness(16, 14, 16, 14), Child = _host };
        Grid.SetColumn(main, 1);
        grid.Children.Add(main);
        Content = grid;
        WindowTheme.ApplyDark(this);
        ShowPage("home");
    }

    /// <summary>Selftest / deep links: the page showing.</summary>
    public string PageShown => _page;

    /// <summary>Selftest: the home cards' live lines, in order.</summary>
    internal List<string> HomeLines { get; } = new();
    internal bool HasPinForTest => _pin.Parent is DockPanel dp && dp.Parent == _rail;

    public void ShowPage(string id)
    {
        if (Pages.All(p => p.Id != id)) id = "home";
        _page = id;
        BuildRail();
        _host.Content = id switch
        {
            "eff" or "inv" => LibraryPage(id == "eff" ? "efficiency" : "invocations"),
            "bis" => BisPage(),
            "slots" => SlotPage(),
            "focus" => FocusPage(),
            "stats" => StatsPage(),
            "races" => RacesPage(),
            "reinc" => ReincarnationPage(),
            "fx" => FocusEffectsPage(),
            "charms" => CharmsPage(),
            "res" => ResistsPage(),
            "ts" => TradeskillPage(),
            "travel" => TravelPage(),
            "level" => LevelingPage(),
            _ => HomePage(),
        };
    }

    /// <summary>The tradeskill card came or went (the toolbar, ☰, the card's ✕) — mirror it.</summary>
    public void TradeskillChanged() { if (_page is "home" or "ts") ShowPage(_page); }

    private void BuildRail()
    {
        _rail.Children.Clear();
        (_pin.Parent as Panel)?.Children.Remove(_pin); // the rail is rebuilt per page; the one pin moves along
        var head = new DockPanel { Margin = new Thickness(8, 2, 0, 10), LastChildFill = true };
        DockPanel.SetDock(_pin, Dock.Right);
        head.Children.Add(_pin);
        head.Children.Add(new TextBlock { Text = "Tools", Foreground = Text, FontSize = 15, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
        _rail.Children.Add(head);
        foreach (var (id, label, icon) in Pages)
        {
            bool on = id == _page;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse(icon), Fill = on ? Gold : Hint, Width = 15, Height = 15, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = label, Foreground = on ? Gold : Hint, FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            var b = new Border
            {
                Child = row, Padding = new Thickness(9, 7, 9, 7), CornerRadius = new CornerRadius(5), Cursor = Cursors.Hand,
                Background = on ? GoldBg : Brushes.Transparent, BorderBrush = Gold, BorderThickness = new Thickness(on ? 2 : 0, 0, 0, 0),
                Margin = new Thickness(0, 0, 0, 2), ToolTip = label,
            };
            string pid = id;
            b.MouseLeftButtonDown += (_, e) => { e.Handled = true; ShowPage(pid); };
            b.MouseEnter += (_, _) => { if (pid != _page) b.Background = Surface; };
            b.MouseLeave += (_, _) => { if (pid != _page) b.Background = Brushes.Transparent; };
            _rail.Children.Add(b);
            if (id == "home") _rail.Children.Add(new Border { Height = 1, Background = Line, Margin = new Thickness(6, 6, 6, 8) });
        }
    }

    // ---- home ----------------------------------------------------------------------

    private UIElement HomePage()
    {
        HomeLines.Clear();
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = "Tools", Foreground = Brushes.White, FontSize = 17, FontWeight = FontWeights.Bold });
        sp.Children.Add(new TextBlock
        {
            Text = "Everything you open on purpose to make a decision. Live panels stay under ☰ → Panels; records (loot, raid kills, fights) stay in their own windows.",
            Foreground = Hint, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 14), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left,
        });
        sp.Children.Add(TradeskillCard(compact: true));
        var cards = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var (id, label, icon) in Pages.Where(p => p.Id is not ("home" or "ts")))
        {
            var (purpose, live) = HomeText(id);
            HomeLines.Add(live);
            cards.Children.Add(ToolCard(id, label, icon, purpose, live));
        }
        sp.Children.Add(cards);
        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = sp };
    }

    private (string Purpose, string Live) HomeText(string id)
    {
        var combo = _c.Classes().Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        try
        {
            switch (id)
            {
                case "eff":
                {
                    var band = SpellEfficiency.Bands[SpellEfficiency.BandFor(_c.Level())];
                    var best = SpellEfficiency.Rows(_c.Library, _c.Yield, combo, band.Lo, band.Hi, false, 1).OrderByDescending(r => r.BestPerMana).FirstOrDefault();
                    return ("Damage and healing per mana — the wiki, at your rank, and yours.",
                        best is null ? "Type /who in game for your classes." : $"Best per mana at {band.Label}: {best.Spell.Name} · {best.BestPerMana:0.#} a mana{(best.Rank is > 0 and var rk ? $" at {SpellEfficiency.Roman(rk)}" : "")}");
                }
                case "inv":
                {
                    string s = _library?.InvocationSummary ?? "";
                    return ("Your last fights replayed under each invocation.", s.Length > 0 ? s : "Open it to replay your last hour of fights.");
                }
                case "bis":
                {
                    EnsureBis();
                    int n = _bis?.UpgradeCount ?? 0;
                    return ("The best of what you own, slot by slot.",
                        _bis is null || !_bis.HasBoard ? "Type /outputfile inventory in game for your gear." : n > 0 ? $"{n} upgrade(s) sitting in storage" : "You're wearing your best.");
                }
                case "slots":
                {
                    var (rows, _, _) = _c.Dump();
                    if (rows is null) return ("Every item that fits one slot, wherever it sits, lit for the classes that can wear it.", "Type /outputfile inventory in game for your gear.");
                    var you = combo;
                    var busiest = SlotFinder.Build(rows, _stats.Value).OrderByDescending(s => s.Items.Sum(i => i.Count)).FirstOrDefault();
                    if (busiest is null || busiest.Items.Count == 0) return ("Every item that fits one slot, wherever it sits, lit for the classes that can wear it.", "Nothing wearable in the dump.");
                    int yours = busiest.Items.Where(i => SlotFinder.FitOf(i, you, Array.Empty<string>()) == SlotFinder.Fit.You).Sum(i => i.Count);
                    return ("Every item that fits one slot, wherever it sits, lit for the classes that can wear it.",
                        $"{busiest.Label} is the fullest: {busiest.Items.Sum(i => i.Count)} items, {yours} your combo can wear");
                }
                case "focus":
                {
                    var (rows, _, _) = _c.Dump();
                    if (rows is null) return ("Which focus exaltation goes in which socket — needs first, nice-to-haves after.", "Type /outputfile inventory in game for your gear.");
                    if (combo.Count == 0) return ("Which focus exaltation goes in which socket — needs first, nice-to-haves after.", "Type /who in game for your classes.");
                    var prefs = _prefs ??= new ToolPrefs(_c.ToolPrefsPath);
                    var wants = FocusPlanner.Unpack(prefs.Get($"focus:{_c.CharKey()}:{string.Join("/", combo)}"), FocusPlanner.DefaultWants(combo));
                    var plan = FocusPlanner.Build(rows, _focusData.Value, _stats.Value, combo, _c.Level(), wants);
                    return ("Which focus exaltation goes in which socket — needs first, nice-to-haves after.",
                        plan.Sockets.Count == 0 ? "No open focus sockets yet — they open at +1."
                        : plan.Moves == 0 ? $"Your sockets hold the best you own · needs {plan.NeedsPlaced} of {plan.Needs}"
                        : $"{plan.Moves} move{(plan.Moves == 1 ? "" : "s")} would socket {plan.NeedsPlaced} of {plan.Needs} needs and {plan.NicesPlaced} of {plan.Nices} nice-to-haves");
                }
                case "stats":
                {
                    if (_c.Stats is null) return ("Your log, counted — kills, casts, loot, zones, deaths, records.", "");
                    var sm = _c.Stats.Summarize(null, 1);
                    return ("Your log, counted — kills, casts, loot, zones, deaths, records.",
                        sm.First is null ? "Nothing counted yet — Data → Reparse fills it from your whole log."
                        : $"{sm.Kills:N0} kills · {sm.Casts:N0} casts · {sm.Hours:0} h played" + (sm.TopKills.Count > 0 ? $" · most killed: {sm.TopKills[0].Name}" : ""));
                }
                case "races":
                {
                    var views = _c.Races?.Views() ?? new List<RaceBook.RaceView>();
                    var tracked = views.Where(v => v.Tracked && !v.Done).ToList();
                    return ("Every race's factions, and the mobs that move them.",
                        views.Count == 0 ? "Type /outputfile achievements and /outputfile faction in game."
                        : tracked.Count > 0 ? string.Join(" · ", tracked.Select(t => $"★ {t.Name} {t.DoneCount}/{t.Factions.Count}"))
                        : $"{views.Count(v => v.Done)} of {views.Count} races unlocked — ★ one to follow it");
                }
                case "reinc":
                {
                    const string purpose = "All 48 class ranks and 48 race ranks — your loadouts in your order, run by run.";
                    var store = _reincStore ??= new Reincarnation(_c.ReincarnationPath);
                    var (lockedRaces, unlockedRaces) = Reincarnation.RacesFrom(_c.Races);
                    var road = Reincarnation.Build(store.For(_c.CharKey(), combo, unlockedRaces), lockedRaces);
                    int ticked = road.Runs.Count(r => r.Done);
                    return (purpose, road.Next is { } nx
                        ? $"{ticked} of {road.Runs.Count} runs done · next: {nx.Race} · {string.Join(" / ", nx.Classes)} at +{nx.Penalty}% XP"
                        : "Every class and race at rank 3.");
                }
                case "fx":
                {
                    var (rows, _, _) = _c.Dump();
                    const string purpose = "Which focus effects your gear carries, family by family — and the gaps.";
                    if (rows is null) return (purpose, "Type /outputfile inventory in game for your gear.");
                    var audit = _focusData.Value.Audit(rows).Where(a => a.Family.Group != "summoned").ToList();
                    return (purpose, $"{audit.Count(a => a.Status == 2)} of {audit.Count} focus families worn at their best · {audit.Count(a => a.BestTier == 0)} not owned");
                }
                case "travel":
                {
                    var g = _travelData.Value;
                    var here = g.ZoneOf(_c.Zone());
                    var mine = System.Text.RegularExpressions.Regex.Matches(_c.Classes() ?? "", @"\b[A-Z]{3}\b").Select(m => m.Value).ToList();
                    int ports = g.PortsFor(mine, _c.Level()).Count;
                    return ("The way from where you stand to any zone — ports, translocators and zone lines.",
                        (here is null ? "Your zone is not read yet" : "You are in " + here.Name) + (ports > 0 ? $" · {ports} ports in your combo" : " · no ports in your combo"));
                }
                case "level":
                {
                    const string purpose = "Where your own log says you level fastest — per zone and level range.";
                    var book = _c.Leveling;
                    if (book is null || book.Stretches.Count == 0) return (purpose, "Nothing counted yet — it fills as you play, Reparse reads your old logs.");
                    var best = LevelingBook.Best(book.Table(LevelingBook.Metric.Levels, LevelingBook.Mode.Best, LevelingBook.Side.Either, null));
                    int band = LevelingBook.BandOf(_c.Level());
                    if (band >= 0 && best[band] is { } b)
                        return (purpose, FormattableString.Invariant($"Levels {LevelingBook.BandText(band)}: {b.Zone} is your fastest, {b.Cell.Rate:0.0} levels an hour"));
                    return (purpose, $"{best.Count(x => x is not null)} of {LevelingBook.Bands.Length} level ranges have a fastest zone");
                }
                case "charms":
                {
                    const string purpose = "Every charm that ended — the pet, the spell, how long it held, what it did.";
                    var eps = _c.Charms?.Episodes ?? (IReadOnlyList<CharmBook.Episode>)Array.Empty<CharmBook.Episode>();
                    if (eps.Count == 0) return (purpose, "No charms recorded yet — it fills as you charm.");
                    var last = eps.OrderByDescending(e => e.End).First();
                    return (purpose, $"{eps.Count} charm{(eps.Count == 1 ? "" : "s")} on {eps.Select(e => e.Mob).Distinct(StringComparer.OrdinalIgnoreCase).Count()} mobs · last: {last.Mob} ({last.Spell})");
                }
                case "res":
                {
                    var worst = (_c.Resists?.ByMob("", "") ?? new List<(string, int, string, IReadOnlyList<ResistBook.Cell>)>())
                        .SelectMany(g => _c.Resists!.Notable(g.Mob)).OrderByDescending(v => v.Rate).FirstOrDefault();
                    return ("Which mobs shrug off which spells — from your own casts.",
                        worst is null ? "Nothing notable yet — it learns from every cast." : $"Worst: {worst.Mob} resists {worst.Spell} {worst.Rate * 100:0}%");
                }
            }
        }
        catch (Exception ex) { Log.Warn("tools home: " + ex.Message); }
        return ("", "");
    }

    private Border ToolCard(string id, string label, string icon, string purpose, string live)
    {
        var sp = new StackPanel();
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        top.Children.Add(new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(6), Background = Card, BorderBrush = Edge, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 9, 0),
            Child = new System.Windows.Shapes.Path { Data = Geometry.Parse(icon), Fill = Gold, Width = 16, Height = 16, Stretch = Stretch.Uniform },
        });
        top.Children.Add(new TextBlock { Text = label, Foreground = Text, FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(top);
        sp.Children.Add(new TextBlock { Text = purpose, Foreground = Hint, FontSize = 11.5, TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(new Border
        {
            BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 7, 0, 0), Padding = new Thickness(0, 6, 0, 0),
            Child = new TextBlock { Text = live, Foreground = Dim, FontSize = 11.5, TextWrapping = TextWrapping.Wrap },
        });
        var card = new Border
        {
            Width = 262, MinHeight = 128, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(12, 11, 12, 12), CornerRadius = new CornerRadius(7),
            Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(1), Cursor = Cursors.Hand, Child = sp,
        };
        card.MouseEnter += (_, _) => card.BorderBrush = Edge;
        card.MouseLeave += (_, _) => card.BorderBrush = Line;
        card.MouseLeftButtonDown += (_, e) => { e.Handled = true; ShowPage(id); };
        return card;
    }

    // ---- tradeskills ---------------------------------------------------------------------

    /// <summary>The card switch, the skill, your value and step — the home's top card and the page's head.</summary>
    private Border TradeskillCard(bool compact)
    {
        var sp = new StackPanel();
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(6), Background = Card, BorderBrush = Edge, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 9, 0),
            Child = new System.Windows.Shapes.Path { Data = Geometry.Parse(Pages.First(p => p.Id == "ts").Icon), Fill = Gold, Width = 16, Height = 16, Stretch = Stretch.Uniform },
        });
        top.Children.Add(new TextBlock { Text = "Tradeskill helper", Foreground = Text, FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(top);

        var row = new WrapPanel();
        bool shown = _c.TsVisible();
        row.Children.Add(Switch(shown, shown ? "Card shown" : "Card hidden", () => { _c.ToggleTs(); ShowPage(_page); }));
        var picker = new ComboBox { Width = 150, MinHeight = 26, Margin = new Thickness(14, 0, 0, 0), ItemsSource = TradeskillData.Names, ToolTip = "The skill the card follows" };
        string skill = _c.TsSkill();
        picker.SelectedItem = TradeskillData.Names.FirstOrDefault(n => n.Equals(TradeskillData.Canonical(skill), StringComparison.OrdinalIgnoreCase));
        picker.SelectionChanged += (_, _) => { if (picker.SelectedItem is string s && !s.Equals(_c.TsSkill(), StringComparison.OrdinalIgnoreCase)) { _c.PickTs(s); ShowPage(_page); } };
        row.Children.Add(picker);
        var sk = _c.TsData.Find(skill);
        if (sk is not null)
        {
            int? v = _c.Ts?.ValueOf(sk.Name);
            var steps = sk.Steps.ToList();
            int idx = v is { } vv ? Math.Max(0, steps.FindIndex(s => vv < s.To)) : 0;
            if (v is { } v2 && steps.Count > 0 && v2 >= steps[^1].To) idx = steps.Count - 1;
            row.Children.Add(Pill($"{(v?.ToString() ?? "?")} / {sk.Cap} · step {idx + 1} of {steps.Count}"));
            if (compact)
            {
                var open = Pill("Open the ladder →");
                open.Cursor = Cursors.Hand;
                open.MouseLeftButtonDown += (_, e) => { e.Handled = true; ShowPage("ts"); };
                row.Children.Add(open);
            }
            sp.Children.Add(row);
            var ladder = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(0, 8, 0, 0), Height = 6 };
            for (int i = 0; i < steps.Count; i++)
                ladder.Children.Add(new Border { CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 3, 0), Background = i < idx ? GreenDark : i == idx ? Gold : Card });
            sp.Children.Add(ladder);
        }
        else sp.Children.Add(row);
        sp.Children.Add(new TextBlock
        {
            Text = "The card floats over the game while you combine — this switch shows and hides it (the toolbar used to have an anvil for it).",
            Foreground = Hint, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
        });
        return new Border { Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(12, 11, 12, 12), Child = sp, MaxWidth = 1086, HorizontalAlignment = HorizontalAlignment.Stretch };
    }

    /// <summary>Selftest: the ladder rows painted last on the Tradeskills page.</summary>
    internal List<string> LadderLines { get; } = new();

    private UIElement TradeskillPage()
    {
        LadderLines.Clear();
        var sp = new StackPanel();
        sp.Children.Add(PageTitle("Tradeskills", "The card's switch, the skill it follows, and the whole leveling ladder with what each step needs."));
        sp.Children.Add(TradeskillCard(compact: false));
        var sk = _c.TsData.Find(_c.TsSkill());
        if (sk is null)
        {
            sp.Children.Add(new TextBlock { Text = "Pick a skill above.", Foreground = Hint, FontSize = 12, Margin = new Thickness(2, 12, 0, 0) });
            return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = sp };
        }
        int? v = _c.Ts?.ValueOf(sk.Name);
        foreach (var tier in sk.Tiers)
        {
            sp.Children.Add(new TextBlock { Text = tier.Name.ToUpperInvariant(), Foreground = Gold, FontSize = 10, FontWeight = FontWeights.Bold, Margin = new Thickness(2, 14, 0, 4) });
            foreach (var step in tier.Steps)
            {
                bool now = v is { } vv && vv >= step.From && vv < step.To;
                bool done = v is { } vd && vd >= step.To;
                var recipe = _c.TsData.RecipeFor(step.Recipe);
                string tag = recipe is null ? "CHECK" : _c.TsData.SourcingOf(recipe).Tag;
                var g = new Grid { Margin = new Thickness(0, 0, 0, 1) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(new TextBlock { Text = $"{step.From}–{step.To}", Foreground = done ? Faint : now ? Gold : Hint, FontSize = 12, FontWeight = now ? FontWeights.Bold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center });
                var name = new TextBlock { Text = step.Title + (recipe?.Container is { Length: > 0 } ct ? $"  ·  {ct}" : ""), Foreground = done ? Faint : now ? Text : Dim, FontSize = 12.5, FontWeight = now ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(name, 1); g.Children.Add(name);
                var tg = new Border
                {
                    CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 1, 7, 2), BorderThickness = new Thickness(1), Margin = new Thickness(10, 0, 0, 0),
                    BorderBrush = tag == "ALL BOUGHT" ? GreenDark : GoldEdge, Background = tag == "ALL BOUGHT" ? F("#12261C") : GoldBg,
                    Child = new TextBlock { Text = tag, FontSize = 10, FontWeight = FontWeights.Bold, Foreground = tag == "ALL BOUGHT" ? Green : Warn },
                };
                Grid.SetColumn(tg, 2); g.Children.Add(tg);
                sp.Children.Add(new Border { Child = g, Padding = new Thickness(8, 5, 8, 5), CornerRadius = new CornerRadius(4), Background = now ? GoldBg : Brushes.Transparent, BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 1) });
                LadderLines.Add($"{step.From}-{step.To} {step.Title} {tag}{(now ? " NOW" : "")}");
            }
        }
        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = sp };
    }

    // ---- the tool pages -------------------------------------------------------------------

    private UIElement LibraryPage(string tab)
    {
        _library ??= new SpellLibraryPanel(_c.Library, _ => { }, null, _c.Yield, _c.Classes, _c.Level, _c.ViewStatePath, _c.Snapshot, _c.LogPath,
            new[] { "efficiency", "invocations" }) { TabRowShown = false };
        _library.Heading = tab == "efficiency" ? "Spell efficiency" : "Invocations";
        _library.ShowTab(tab);
        if (!ReferenceEquals(_host.Content, _library)) Detach(_library);
        return _library;
    }

    /// <summary>Selftest / render: the shared spell library panel (Efficiency · Invocations).</summary>
    internal SpellLibraryPanel? LibraryForTest => _library;

    private void EnsureBis()
    {
        if (_bis is not null) return;
        var (rows, stamp, dump) = _c.Dump();
        if (rows is null) return;
        _bis = new BisFinderView();
        _bis.Init(_stats.Value, _c.Config, _c.CharKey());
        _bis.LevelProvider = _c.Level;
        _bis.Update(rows, _c.Classes(), stamp.ToString("dd MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture));
    }

    private UIElement BisPage()
    {
        EnsureBis();
        var (rows, stamp, dump) = _c.Dump();
        if (_bis is null || rows is null)
            return Framed("BiS finder", "The best of what you own, slot by slot.", Sources(dump, stamp));
        _bis.Update(rows, _c.Classes(), stamp.ToString("dd MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture));
        return Framed("BiS finder", "The best of what you own, slot by slot — moved here from the Character window.", _bis, Sources(dump, stamp));
    }

    /// <summary>The /who and dump lines every dump-fed page opens with — the character
    /// sheet's words and its storage pills. Storages this dump carries are remembered
    /// as captured now, the way the Character window remembers them.</summary>
    private UIElement Sources(InventoryStore.Dump? dump, DateTime stamp)
    {
        Dictionary<string, DateTime>? seen = null;
        try
        {
            if (dump is not null && _c.Config is { } cfg)
            {
                string key = _c.CharKey();
                seen = cfg.LoadSectionTimes(key);
                bool changed = false;
                foreach (var (k, _) in InventoryStore.StorageDefs)
                    if ((dump.Covered.Contains(k) || (k == "hoard" && dump.HasExtraItemSection)) && (!seen.TryGetValue(k, out var t) || t < stamp)) { seen[k] = stamp; changed = true; }
                if (changed) cfg.SaveSectionTimes(key, seen);
            }
        }
        catch (Exception ex) { Log.Warn("tools sources: " + ex.Message); }
        return SourceStrip.Both(_c.Snapshot(), dump, stamp, seen);
    }

    /// <summary>Selftest: the BiS finder once built.</summary>
    internal BisFinderView? BisForTest => _bis;

    private UIElement SlotPage()
    {
        var (rows, stamp, dump) = _c.Dump();
        if (rows is null)
            return Framed("Slot finder", "Every item that fits one slot, wherever it sits.", Sources(dump, stamp));
        if (_slots is null)
        {
            _slots = new SlotFinderView();
            _slots.Init(_stats.Value, _prefs ??= new ToolPrefs(_c.ToolPrefsPath), _c.CharKey());
        }
        _slots.Update(rows, _c.Classes(), stamp.ToString("dd MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture));
        return Framed("Slot finder", "Every item that fits one slot, wherever it sits — worn, bags, bank, depot, hoard, storage — lit for the classes you play now, and for a combo you might switch to.", _slots, Sources(dump, stamp));
    }

    /// <summary>Selftest: the slot finder once built.</summary>
    internal SlotFinderView? SlotsForTest => _slots;

    private UIElement FocusPage()
    {
        var (rows, stamp, dump) = _c.Dump();
        if (rows is null)
            return Framed("Focus planner", "Which focus exaltation goes in which of your worn items' focus sockets.", Sources(dump, stamp));
        if (_focus is null)
        {
            _focus = new FocusPlannerView();
            _focus.Init(_focusData.Value, _stats.Value, _prefs ??= new ToolPrefs(_c.ToolPrefsPath), _c.CharKey());
        }
        _focus.Update(rows, _c.Classes(), _c.Level());
        return Framed("Focus planner", "Which focus exaltation goes in which of your worn items' focus sockets. Mark what you need; nice-to-haves fill the sockets left over. Instrument foci show only with a bard in the combo.", _focus, Sources(dump, stamp));
    }

    /// <summary>Selftest: the focus planner once built.</summary>
    internal FocusPlannerView? FocusForTest => _focus;

    private UIElement StatsPage()
    {
        if (_c.Stats is null)
            return Framed("Statistics", "Your log, counted.", new TextBlock { Text = "Statistics aren't wired up in this build.", Foreground = Hint, FontSize = 12 });
        if (_statsView is null) { _statsView = new StatisticsView(); _statsView.Init(_c.Stats, _c.Raids, _c.Library); }
        else _statsView.Build();
        return Framed("Statistics", "Your log, counted: what you killed, cast, looted, where you were and when. Built from the whole log at Data → Reparse, kept live after that; a merged log from another PC counts too.", _statsView);
    }

    /// <summary>Selftest: the statistics page once built.</summary>
    internal StatisticsView? StatsForTest => _statsView;

    private UIElement RacesPage()
    {
        _races ??= new RacesView();
        _races.Init(_c.Races);
        return Framed("Race unlocks", "Every race's factions, and the mobs that move them — moved here from the Character window. The faction helper card still floats over the game for ★-tracked races.", _races);
    }

    /// <summary>Selftest: the races tab once built.</summary>
    internal RacesView? RacesForTest => _races;

    /// <summary>The reincarnation planner (26 Nov, ahead of Kunark): priorities in, the 48-run road out.</summary>
    private UIElement ReincarnationPage()
    {
        _reincStore ??= new Reincarnation(_c.ReincarnationPath);
        _reinc ??= new ReincarnationView();
        _reinc.Init(_reincStore, _c.CharKey(), _c.Classes().Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), _c.Races);
        return Framed("Reincarnation", "All 48 class ranks and 48 race ranks take 48 runs. The order barely changes the XP bill — it decides which ranks come first.", _reinc);
    }

    internal ReincarnationView? ReincForTest => _reinc;

    /// <summary>The focus audit board (moved from the Character window, 3 Oct): the Character
    /// window's own panel, attached to its focus tab alone, header and tab row hidden. It
    /// reads and watches the dump itself; a new character gets a fresh panel.</summary>
    private UIElement FocusEffectsPage()
    {
        var who = _c.Character();
        if (_fx is null || _fxFor != who)
        {
            _fx = new InventoryPanel();
            _fx.Attach(who.EqRoot, who.Name, who.Server, _c.Session, new[] { "focus" }, showHeader: false, showTabRow: false);
            _fx.Reload(); // Loaded (which starts the panel) is asynchronous — fill the board now, the watcher follows
            _fxFor = who;
        }
        return Framed("Focus effects", "Every focus family over your gear: the tier you carry and where it sits, what the next tier is and who drops it — moved here from the Character window. Read straight off your inventory dump; the Focus planner says where each exaltation should go.", _fx);
    }

    internal InventoryPanel? FocusEffectsForTest => _fx;

    private UIElement CharmsPage()
    {
        _charms ??= new CharmsView();
        _charms.Init(_c.Charms);
        return Framed("Charmed pets", "Every charm that ended — the pet, the spell and rank, how long it held, what it did and how it ended; failed attempts per mob too — moved here from the Character window.", _charms);
    }

    internal CharmsView? CharmsForTest => _charms;

    private UIElement TravelPage()
    {
        if (_travel is null)
        {
            _travel = new TravelView();
            _travel.Init(_travelData.Value, _travelMem ??= _c.Travel ?? new TravelGuide.Memory(), _c.Zone, _c.Classes, _c.Level);
        }
        else _travel.Build();
        return Framed("Travel", "Zone to zone, with the ports your classes cast and the translocators at the docks. Steps tick themselves off as you zone.", _travel);
    }

    private UIElement LevelingPage()
    {
        _leveling ??= new LevelingView();
        _leveling.Init(_c.Leveling ?? new LevelingBook(null), _c.Classes, _c.Level,
            z => _travelData.Value.ZoneOf(z)?.Era is "kunark" ? "Kunark" : "");
        return Framed("Leveling", "Where your own log says you level fastest — per zone and level range, counted from every visit. Reparse fills it from your old logs.", _leveling);
    }

    internal LevelingView? LevelingForTest => _leveling;

    /// <summary>Selftest: the travel page once built.</summary>
    internal TravelView? TravelForTest => _travel;

    private UIElement ResistsPage()
    {
        _resists ??= new ResistsView();
        _resists.Init(_c.Resists, _c.Zone);
        return Framed("Resists", "Per mob, per spell: landed vs resisted, from your own casts. Fight history shows the same table.", _resists);
    }

    // ---- bits ---------------------------------------------------------------------------------

    private static UIElement PageTitle(string title, string sub)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        sp.Children.Add(new TextBlock { Text = title, Foreground = Brushes.White, FontSize = 17, FontWeight = FontWeights.Bold });
        sp.Children.Add(new TextBlock { Text = sub, Foreground = Hint, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        return sp;
    }

    private static UIElement Framed(string title, string sub, UIElement body, UIElement? sources = null)
    {
        Detach(body); // the page's control is cached — last visit's frame still holds it (owner, 29 Sep: "already the logical child")
        var dp = new DockPanel();
        var t = PageTitle(title, sub);
        DockPanel.SetDock(t, Dock.Top);
        dp.Children.Add(t);
        if (sources is not null) { DockPanel.SetDock(sources, Dock.Top); dp.Children.Add(sources); }
        dp.Children.Add(body);
        return dp;
    }

    /// <summary>Unhook a cached page control from whatever held it last.</summary>
    private static void Detach(UIElement el)
    {
        switch (el is FrameworkElement fe ? fe.Parent : null)
        {
            case Panel p: p.Children.Remove(el); break;
            case ContentControl cc: cc.Content = null; break;
            case Decorator d: d.Child = null; break;
        }
    }

    private static Border Pill(string text) => new()
    {
        CornerRadius = new CornerRadius(12), BorderBrush = Edge, BorderThickness = new Thickness(1), Background = Card, Padding = new Thickness(10, 3, 10, 4),
        Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, Foreground = Dim, FontSize = 11.5, FontWeight = FontWeights.SemiBold },
    };

    private static Border Switch(bool on, string label, Action toggle)
    {
        var track = new Border { Width = 34, Height = 18, CornerRadius = new CornerRadius(9), Background = on ? GoldBg : Card, BorderBrush = on ? GoldEdge : Edge, BorderThickness = new Thickness(1) };
        var knob = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = on ? Gold : Hint, HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new Thickness(2, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
        track.Child = knob;
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(track);
        sp.Children.Add(new TextBlock { Text = label, Foreground = Dim, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var b = new Border { Child = sp, Cursor = Cursors.Hand, Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center, ToolTip = on ? "Hide the tradeskill card" : "Show the tradeskill card" };
        b.MouseLeftButtonDown += (_, e) => { e.Handled = true; toggle(); };
        return b;
    }
}
