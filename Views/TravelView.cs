using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EQLOverlay.Services;

namespace EQLOverlay.Views;

/// <summary>
/// Tools → Travel (30 Dec 2026, mock agreed): FROM is the zone the log says you are in (or one you
/// pick), TO a search box over every zone; the route is a list of steps — PORT · WALK · TRANSLOCATOR
/// · CLICK — each with where it leaves from as a "/way" chip and a time. Steps tick themselves off
/// as the log sees you zone; leave the route and it is planned again from where you are. The other
/// ways (another port, no ports at all) sit beside it, one click each.
/// </summary>
public sealed class TravelView : DockPanel
{
    private static Brush F(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
    private static readonly Brush Surface = F("#1B2130"), Card = F("#161C2A"), Line = F("#2A3347"), Edge = F("#3A4560"), Row = F("#232B3D"),
        Text = F("#E6ECF5"), Dim = F("#C9D4E3"), Hint = F("#7F93AD"), Faint = F("#5C6B82"), Gold = F("#E8C15A"), GoldBg = F("#2A2210"),
        Green = F("#81C784"), GreenBg = F("#1D3A2A"), Warn = F("#FFB074"),
        Teal = F("#5FD4C4"), TealEdge = F("#2C7F77"), TealBg = F("#11282A"),
        Purple = F("#C7A2F5"), PurpleEdge = F("#6A4FA0"), PurpleBg = F("#221A36"),
        WalkFg = F("#9AA5BD"), WalkEdge = F("#333C55"), WalkBg = F("#181E30"),
        Amber = F("#E8913A"), AmberEdge = F("#8A5A26"), AmberBg = F("#2B1F12");

    private TravelGuide _guide = new("");
    private TravelGuide.Memory _mem = new();
    private Func<string> _zone = () => "", _classes = () => "";
    private Func<int> _level = () => 0;

    private readonly StackPanel _top = new();
    private readonly Grid _body = new();
    private SearchField? _fromField, _toField;
    private TravelGuide.Zone? _fromPick;   // null = follow the log
    private TravelGuide.Zone? _to;
    private string _choice = "";           // the title of the route shown, "" = the best
    private readonly List<TravelGuide.Step> _walked = new();
    private string _lastZone = "";
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(2) };

    public TravelView()
    {
        DockPanel.SetDock(_top, Dock.Top);
        Children.Add(_top);
        Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _body });
        _poll.Tick += (_, _) => Follow();
        Loaded += (_, _) => { _poll.Start(); Follow(); };
        Unloaded += (_, _) => { _poll.Stop(); _fromField?.Close(); _toField?.Close(); };
    }

    public void Init(TravelGuide guide, TravelGuide.Memory memory, Func<string> zone, Func<string> classes, Func<int> level)
    {
        _guide = guide; _mem = memory; _zone = zone; _classes = classes; _level = level;
        LearnClasses();
        _lastZone = Here()?.Id ?? "";
        BuildTop();
        Build();
    }

    // ---- selftest hooks --------------------------------------------------------------------------
    internal TravelGuide.Route? RouteForTest { get; private set; }
    internal List<string> OtherWaysForTest { get; } = new();
    internal string MessageForTest { get; private set; } = "";
    internal int WalkedForTest => _walked.Count;
    internal void GoForTest(string to, string? from = null)
    {
        if (from is not null) _fromPick = _guide.ZoneOf(from);
        _to = _guide.Search(to, 1).FirstOrDefault();
        _walked.Clear(); _choice = "";
        BuildTop(); Build();
    }
    internal void FollowForTest() => Follow();
    /// <summary>Selftest: the port classes the page counts, and a click on a class chip outside the combo.</summary>
    internal List<string> PortClassesForTest => PortClasses();
    internal void TickLeveledForTest(string cls) { if (!_mem.Leveled.Remove(cls)) _mem.Leveled[cls] = TravelGuide.Memory.ByHand; BuildTop(); Build(); }
    /// <summary>Selftest: type into the TO box — the list under it (open?, its zone names), then Enter on the first.</summary>
    internal (bool Open, List<string> Names) TypeToForTest(string text) => _toField!.TypeForTest(text);
    internal void EnterToForTest() => _toField!.EnterForTest();
    /// <summary>Render pages and the suite: another character standing somewhere else.</summary>
    internal void DemoForTest(Func<string> zone, string classes, int level, string bind = "", bool ports = true, bool docks = true, string leveled = "")
    {
        _zone = zone; _classes = () => classes; _level = () => level;
        _mem = new TravelGuide.Memory { BindZone = bind, UseGate = bind.Length > 0, UsePorts = ports, UseDocks = docks };
        foreach (string part in leveled.Split(',', StringSplitOptions.RemoveEmptyEntries)) { var kv = part.Split(':'); _mem.Leveled[kv[0]] = int.Parse(kv[1]); }
        _fromPick = null; _to = null; _walked.Clear(); _choice = ""; _lastZone = Here()?.Id ?? "";
        BuildTop(); Build();
    }

    // ---- state -----------------------------------------------------------------------------------

    private TravelGuide.Zone? Here() => _guide.ZoneOf(_zone());
    private TravelGuide.Zone? From() => _fromPick ?? Here();

    private List<string> MyClasses() => Regex.Matches(_classes() ?? "", @"\b[A-Z]{3}\b").Select(m => m.Value).Distinct().ToList();

    /// <summary>The classes whose ports are yours: the combo's at your level, and every one levelled before.</summary>
    private List<string> PortClasses() => _guide.PortsFor(MyClasses(), _level(), _mem.Leveled).Select(p => p.Cls).Distinct().OrderBy(c => c).ToList();

    /// <summary>Every class the map has a port for.</summary>
    private List<string> PortGivers() => _guide.Ports.Select(p => p.Cls).Distinct().OrderBy(c => c).ToList();

    private void LearnClasses() { if (_classes() is { Length: > 0 }) _mem.Learn(MyClasses(), _level()); }

    private TravelGuide.Zone? Bind() => _guide.ZoneOf(_mem.BindZone);

    private TravelGuide.Options Opts() => new()
    {
        Classes = MyClasses(), Level = _level(), Leveled = _mem.Leveled, UsePorts = _mem.UsePorts, UseDocks = _mem.UseDocks,
        GateZone = _mem.UseGate && Bind() is { } b ? b.Id : "", Quickest = _mem.Quickest,
    };

    /// <summary>The log moved you: a step of the route is done, or the route starts over from here.</summary>
    private void Follow()
    {
        string now = Here()?.Id ?? "";
        if (now == _lastZone) return;
        _lastZone = now;
        if (_fromPick is not null || _to is null) { BuildTop(); Build(); return; }
        var next = RouteForTest?.Steps.FirstOrDefault();
        if (next is not null && next.To.Id == now) _walked.Add(next);
        else _walked.Clear();
        BuildTop();
        Build();
    }

    // ---- the top: from, to, the switches -----------------------------------------------------------

    private void BuildTop()
    {
        _fromField?.Close(); _toField?.Close();
        _top.Children.Clear();
        var bar = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var here = Here();
        string hereText = here is not null ? here.Name + "  ·  your zone" : _zone().Length > 0 ? $"{_zone()} is not on the travel map — pick a start" : "no zone read yet — pick a start";
        _fromField = new SearchField(_guide, _fromPick?.Name ?? "", hereText, null, here is not null && _fromPick is null);
        _fromField.Picked += z => { _fromPick = z; _walked.Clear(); _choice = ""; BuildTop(); Build(); };
        _fromField.Cleared += () => { if (_fromPick is null) return; _fromPick = null; _walked.Clear(); _choice = ""; BuildTop(); Build(); };
        bar.Children.Add(Labelled("FROM", _fromField));

        var arrow = new TextBlock { Text = "→", Foreground = Faint, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 9) };
        Grid.SetColumn(arrow, 1);
        bar.Children.Add(arrow);

        _toField = new SearchField(_guide, _to?.Name ?? "", "type a zone — Lower Guk, KC, Sol B…", From, false);
        _toField.Picked += z => { _to = z; _walked.Clear(); _choice = ""; _mem.Visit(z.Id); BuildTop(); Build(); };
        _toField.Cleared += () => { if (_to is null) return; _to = null; _walked.Clear(); Build(); };
        var toCell = Labelled("TO", _toField);
        Grid.SetColumn(toCell, 2);
        bar.Children.Add(toCell);
        _top.Children.Add(bar);

        var opts = new DockPanel { Margin = new Thickness(0, 0, 0, 14), LastChildFill = false };
        var seg = new Segmented(new[] { new Segmented.Option("quick", "Quickest"), new Segmented.Option("few", "Fewest zones") }, _mem.Quickest ? "quick" : "few", "#E8C15A") { Margin = new Thickness(0) };
        seg.Changed += id => { _mem.Quickest = id == "quick"; _mem.Save(); _choice = ""; Build(); };
        DockPanel.SetDock(seg, Dock.Right);
        opts.Children.Add(seg);

        LearnClasses();
        var mine = PortClasses();
        opts.Children.Add(Pill("My ports", mine.Count > 0 ? string.Join(" · ", mine) : MyClasses().Count > 0 ? "none yet" : "type /who in game",
            _mem.UsePorts && mine.Count > 0, mine.Count > 0, Gold, GoldBg, () => { _mem.UsePorts = !_mem.UsePorts; }));
        // A port class outside your combo: its spells are yours once you have levelled it — the app knows from a /who in
        // that combo, or from your tick here.
        var combo = MyClasses();
        foreach (string c in PortGivers().Where(c => !combo.Contains(c)))
        {
            bool has = _mem.Leveled.TryGetValue(c, out int was);
            string cls = c;
            var chip = Pill(c, has ? (was >= TravelGuide.Memory.ByHand ? "levelled" : "levelled to " + was) : "levelled?", has, true, Gold, GoldBg,
                () => { if (!_mem.Leveled.Remove(cls)) _mem.Leveled[cls] = TravelGuide.Memory.ByHand; });
            chip.ToolTip = has ? cls + "'s ports count in every combo — click if you have not levelled " + cls
                               : "Click if you have levelled " + cls + ": its port spells are yours in every combo";
            opts.Children.Add(chip);
        }
        opts.Children.Add(Pill("Translocators", "", _mem.UseDocks, true, Teal, TealBg, () => { _mem.UseDocks = !_mem.UseDocks; }));
        var bind = Bind();
        opts.Children.Add(Pill("Gate", bind is not null ? "bound in " + bind.Name : _mem.BindZone.Length > 0 ? _mem.BindZone + " is not on the map" : "bind point not seen yet",
            _mem.UseGate && bind is not null, bind is not null, Amber, AmberBg, () => { _mem.UseGate = !_mem.UseGate; }));
        _top.Children.Add(opts);
    }

    private static UIElement Labelled(string label, UIElement field)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = label, Foreground = Faint, FontSize = 10.5, FontWeight = FontWeights.Bold, Margin = new Thickness(2, 0, 0, 5) });
        sp.Children.Add(field);
        return sp;
    }

    private Border Pill(string label, string note, bool lit, bool enabled, Brush fg, Brush bg, Action toggle)
    {
        var tb = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        tb.Inlines.Add(new Run(label) { Foreground = lit ? fg : enabled ? Hint : Faint, FontWeight = lit ? FontWeights.SemiBold : FontWeights.Normal });
        if (note.Length > 0) tb.Inlines.Add(new Run("   " + note) { Foreground = lit ? Dim : Faint, FontSize = 11.5 });
        var b = new Border
        {
            Background = lit ? bg : Card, BorderBrush = lit ? fg : Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(13),
            Padding = new Thickness(12, 4, 12, 5), Margin = new Thickness(0, 0, 8, 0), Child = tb, Cursor = enabled ? Cursors.Hand : Cursors.Arrow,
            ToolTip = enabled ? (lit ? "On — click to leave it out of the route" : "Off — click to use it") : null,
        };
        if (enabled) b.MouseLeftButtonUp += (_, _) => { toggle(); _mem.Save(); _choice = ""; BuildTop(); Build(); };
        return b;
    }

    // ---- the route ---------------------------------------------------------------------------------

    public void Build()
    {
        _body.Children.Clear(); _body.ColumnDefinitions.Clear();
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
        RouteForTest = null; OtherWaysForTest.Clear(); MessageForTest = "";

        var side = new StackPanel();
        Grid.SetColumn(side, 2);
        _body.Children.Add(side);
        var from = From();
        List<TravelGuide.Route> routes = from is not null && _to is not null ? _guide.Plan(from, _to, Opts()) : new List<TravelGuide.Route>();

        UIElement main;
        if (_to is null) main = Note("Where to?", "Type a zone in the box above. The route starts from the zone your log says you are in.");
        else if (from is null) main = Note("Where from?", "Your zone is not on the travel map (a raid instance, or nothing read yet). Pick a start in the FROM box.");
        else if (from.Id == _to.Id) main = RouteCard(from, _to, new TravelGuide.Route(Array.Empty<TravelGuide.Step>(), 0), true);
        else if (routes.Count == 0) main = Note("No way found", $"Nothing connects {from.Name} to {_to.Name} with these switches — turn Translocators or your ports back on.");
        else
        {
            var shown = routes.FirstOrDefault(r => r.Title == _choice) ?? routes[0];
            RouteForTest = shown;
            main = RouteCard(from, _to, shown, false);
            // Beside it: the next two by cost, and always the walk when it is not the one shown.
            // (a port that costs far more than the best way is noise, not a choice)
            double near = Math.Max(routes[0].Seconds * 2, routes[0].Seconds + 240);
            var others = routes.Where(r => r != shown && (_mem.Quickest ? r.Seconds <= near : r.Hops <= routes[0].Hops + 2)).Take(2).ToList();
            if (routes.FirstOrDefault(r => r.Ports == 0) is { } walk && walk != shown && !others.Contains(walk)) others.Add(walk);
            side.Children.Add(OtherWays(shown, others));
        }
        _body.Children.Add(main);
        if (_mem.Recent.Select(_guide.ById).Where(z => z is not null).ToList() is { Count: > 0 } recent)
            side.Children.Add(RecentCard(recent!));
    }

    private UIElement Note(string title, string text)
    {
        MessageForTest = title;
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = title, Foreground = Text, FontSize = 16, FontWeight = FontWeights.SemiBold });
        sp.Children.Add(new TextBlock { Text = text, Foreground = Hint, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) });
        return Framed(sp);
    }

    private static Border Framed(UIElement child, double bottom = 14) => new()
    {
        Background = Card, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
        Padding = new Thickness(18, 15, 18, 15), Margin = new Thickness(0, 0, 0, bottom), Child = child, VerticalAlignment = VerticalAlignment.Top,
    };

    private UIElement RouteCard(TravelGuide.Zone from, TravelGuide.Zone to, TravelGuide.Route route, bool there)
    {
        var sp = new StackPanel();
        var head = new DockPanel();
        var big = new TextBlock { Text = there ? "You are there" : TravelGuide.TimeText(route.Seconds), Foreground = there ? Green : Gold, FontSize = 20, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Bottom };
        DockPanel.SetDock(big, Dock.Right);
        head.Children.Add(big);
        string start = _walked.Count > 0 ? _walked[0].From.Name : from.Name;
        head.Children.Add(new TextBlock { Text = $"{start} → {to.Name}", Foreground = Text, FontSize = 17, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        sp.Children.Add(head);
        if (there) MessageForTest = "You are there";

        var bits = new List<string>();
        int left = route.Steps.Count;
        if (left > 0) bits.Add($"{left} step{(left == 1 ? "" : "s")}{(_walked.Count > 0 ? " to go" : "")}");
        if (route.Ports > 0) bits.Add($"{route.Ports} port{(route.Ports == 1 ? "" : "s")}");
        if (route.Docks > 0) bits.Add($"{route.Docks} translocator{(route.Docks == 1 ? "" : "s")}");
        if (left > 0) bits.Add("times are estimates at run speed");
        sp.Children.Add(new TextBlock { Text = string.Join("  ·  ", bits), Foreground = Hint, FontSize = 12, Margin = new Thickness(0, 3, 0, 10) });

        int n = 0;
        foreach (var s in _walked) sp.Children.Add(StepRow(++n, s, done: true, next: false));
        bool first = true;
        foreach (var s in route.Steps) { sp.Children.Add(StepRow(++n, s, done: false, next: first)); first = false; }

        sp.Children.Add(new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 2, 0, 0), Padding = new Thickness(0, 10, 0, 0),
            Child = new TextBlock { Text = "Click a /way chip to copy it for the game. The app knows where a zone line is, not the path to it through a dungeon.", Foreground = Faint, FontSize = 11.5, TextWrapping = TextWrapping.Wrap } });
        return Framed(sp);
    }

    private UIElement StepRow(int n, TravelGuide.Step s, bool done, bool next)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(122) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });

        var dot = new Border
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(1.5), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            BorderBrush = done ? Green : next ? Gold : Edge, Background = done ? GreenBg : Brushes.Transparent,
            Child = new TextBlock { Text = done ? "✓" : n.ToString(), Foreground = done ? Green : next ? Gold : Hint, FontSize = 12, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        g.Children.Add(dot);

        var (label, fg, edge, bg) = s.Kind switch
        {
            "port" => ("PORT", Purple, PurpleEdge, PurpleBg),
            "gate" => ("GATE", Amber, AmberEdge, AmberBg),
            "dock" => ("TRANSLOCATOR", Teal, TealEdge, TealBg),
            "portal" => ("CLICK", Teal, TealEdge, TealBg),
            _ => ("WALK", WalkFg, WalkEdge, WalkBg),
        };
        var kind = new Border { Background = bg, BorderBrush = edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(0, 3, 0, 4), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = done ? 0.55 : 1,
            Child = new TextBlock { Text = label, Foreground = fg, FontSize = 10, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center } };
        Grid.SetColumn(kind, 1);
        g.Children.Add(kind);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var to = new TextBlock { FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis };
        to.Inlines.Add(new Run(s.To.Name) { Foreground = done ? Faint : Text, FontWeight = done ? FontWeights.Normal : FontWeights.SemiBold, TextDecorations = done ? TextDecorations.Strikethrough : null });
        if (next) to.Inlines.Add(new Run("   NEXT") { Foreground = Gold, FontSize = 10, FontWeight = FontWeights.Bold });
        text.Children.Add(to);
        text.Children.Add(new TextBlock { Text = s.How, Foreground = done ? Faint : Hint, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) });
        Grid.SetColumn(text, 2);
        g.Children.Add(text);

        if (s.Way is { } way && !done)
        {
            var chipText = new TextBlock { Text = way, Foreground = Teal, FontFamily = new FontFamily("Consolas"), FontSize = 12 };
            var chip = new Border { Background = TealBg, BorderBrush = TealEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 3, 8, 4), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, Child = chipText, ToolTip = $"Copy — paste it in game to mark the spot in {s.From.Name}" };
            chip.MouseLeftButtonUp += (_, _) =>
            {
                try { Clipboard.SetText(way); } catch { /* the clipboard is busy — the next click gets it */ }
                chipText.Text = "copied ✓";
                var back = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
                back.Tick += (_, _) => { back.Stop(); chipText.Text = way; };
                back.Start();
            };
            Grid.SetColumn(chip, 3);
            g.Children.Add(chip);
        }

        var time = new TextBlock { Text = done ? "" : s.Kind is "port" or "gate" ? "cast" : TravelGuide.TimeText(s.Seconds).Replace("≈ ", ""), Foreground = Hint, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(time, 4);
        g.Children.Add(time);

        return new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 10, 0, 10), Child = g };
    }

    private UIElement OtherWays(TravelGuide.Route shown, List<TravelGuide.Route> others)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = "OTHER WAYS", Foreground = Faint, FontSize = 10.5, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4) });
        bool first = true;
        foreach (var r in others.Prepend(shown))
        {
            bool sel = r == shown;
            OtherWaysForTest.Add(r.Title);
            var row = new StackPanel();
            var a = new DockPanel();
            var t = new TextBlock { Text = TravelGuide.TimeText(r.Seconds), Foreground = sel ? Gold : Dim, FontSize = 13, FontWeight = FontWeights.SemiBold };
            DockPanel.SetDock(t, Dock.Right);
            a.Children.Add(t);
            a.Children.Add(new TextBlock { Text = r.Title, Foreground = sel ? Gold : Text, FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            row.Children.Add(a);
            var sub = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0), Foreground = Hint };
            sub.Inlines.Add(new Run($"{r.Hops} step{(r.Hops == 1 ? "" : "s")}" + (sel ? " · shown" : "")));
            var via = r.Steps.Where(s => s.Kind is not ("port" or "gate")).Select(s => s.To.Name).ToList();
            if (via.Count > 1) sub.Inlines.Add(new Run(" · via " + string.Join(" → ", via.Take(via.Count - 1).Take(4)) + (via.Count - 1 > 4 ? " …" : "")));
            if (r.Docks > 0) { sub.Inlines.Add(new LineBreak()); sub.Inlines.Add(new Run($"{r.Docks} translocator fare{(r.Docks == 1 ? "" : "s")}") { Foreground = Warn }); }
            row.Children.Add(sub);
            var b = new Border { BorderBrush = Line, BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0), Padding = new Thickness(0, 9, 0, 9), Child = row, Background = Brushes.Transparent, Cursor = sel ? Cursors.Arrow : Cursors.Hand };
            if (!sel) { string title = r.Title; b.MouseLeftButtonUp += (_, _) => { _choice = title; Build(); }; b.ToolTip = "Show this route"; }
            sp.Children.Add(b);
            first = false;
        }
        return Framed(sp);
    }

    private UIElement RecentCard(List<TravelGuide.Zone> recent)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = "RECENT", Foreground = Faint, FontSize = 10.5, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) });
        var wrap = new WrapPanel();
        foreach (var z in recent)
        {
            var chip = new Border { Background = Surface, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(9, 3, 9, 4), Margin = new Thickness(0, 0, 7, 7), Cursor = Cursors.Hand,
                Child = new TextBlock { Text = z.Name, Foreground = Dim, FontSize = 12 } };
            chip.MouseLeftButtonUp += (_, _) => { _to = z; _walked.Clear(); _choice = ""; _mem.Visit(z.Id); BuildTop(); Build(); };
            wrap.Children.Add(chip);
        }
        sp.Children.Add(wrap);
        return Framed(sp, 0);
    }

    // ---- the search box ----------------------------------------------------------------------------

    /// <summary>A text box with its matches in a list under it: ↑ ↓ Enter, or a click. Empty = cleared.</summary>
    private sealed class SearchField : Grid
    {
        private readonly TravelGuide _guide;
        private readonly Func<TravelGuide.Zone?>? _origin;
        private readonly TextBox _box = new() { FontSize = 14.5, Padding = new Thickness(10, 8, 10, 9) };
        private readonly TextBlock _hint;
        private readonly Popup _pop = new() { Placement = PlacementMode.Bottom, AllowsTransparency = true, StaysOpen = true, VerticalOffset = 4 };
        private readonly StackPanel _rows = new();
        private List<TravelGuide.Zone> _hits = new();
        private int _sel;
        private bool _setting;

        public event Action<TravelGuide.Zone>? Picked;
        public event Action? Cleared;

        public SearchField(TravelGuide guide, string text, string hint, Func<TravelGuide.Zone?>? origin, bool live)
        {
            _guide = guide; _origin = origin;
            _setting = true; _box.Text = text; _setting = false;
            Children.Add(_box);
            _hint = new TextBlock { Foreground = live ? Dim : Faint, FontSize = live ? 14.5 : 12.5, Margin = new Thickness(13, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, TextTrimming = TextTrimming.CharacterEllipsis };
            if (live) { _hint.Inlines.Add(new Run("●  ") { Foreground = Green, FontSize = 10 }); }
            _hint.Inlines.Add(new Run(hint));
            _hint.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Children.Add(_hint);

            _pop.PlacementTarget = _box;
            _pop.Child = new Border { Background = Surface, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(5), Child = _rows };
            _box.TextChanged += (_, _) =>
            {
                _hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (_setting) return;
                if (_box.Text.Trim().Length == 0) { Close(); Cleared?.Invoke(); return; }
                _hits = _guide.Search(_box.Text); _sel = 0;
                Paint();
            };
            _box.PreviewKeyDown += (_, e) =>
            {
                if (!_pop.IsOpen || _hits.Count == 0) return;
                if (e.Key == Key.Down) { _sel = (_sel + 1) % _hits.Count; Paint(); e.Handled = true; }
                else if (e.Key == Key.Up) { _sel = (_sel + _hits.Count - 1) % _hits.Count; Paint(); e.Handled = true; }
                else if (e.Key == Key.Enter) { Pick(_hits[_sel]); e.Handled = true; }
                else if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            };
            _box.LostKeyboardFocus += (_, _) => { if (!_pop.IsMouseOver) Close(); };
            _box.GotKeyboardFocus += (_, _) => _box.SelectAll();
        }

        public void Close() => _pop.IsOpen = false;

        internal (bool Open, List<string> Names) TypeForTest(string text) { _box.Text = text; return (_pop.IsOpen, _hits.Select(h => h.Name).ToList()); }
        internal void EnterForTest() { if (_pop.IsOpen && _hits.Count > 0) Pick(_hits[_sel]); }

        private void Pick(TravelGuide.Zone z)
        {
            _setting = true; _box.Text = z.Name; _setting = false;
            Close();
            Picked?.Invoke(z);
        }

        private void Paint()
        {
            _rows.Children.Clear();
            _pop.Width = Math.Max(320, _box.ActualWidth);
            if (_hits.Count == 0)
            {
                _rows.Children.Add(new TextBlock { Text = "No zone by that name.", Foreground = Hint, FontSize = 12.5, Margin = new Thickness(9, 6, 9, 7) });
                _pop.IsOpen = true;
                return;
            }
            var origin = _origin?.Invoke();
            for (int i = 0; i < _hits.Count; i++)
            {
                var z = _hits[i];
                var dp = new DockPanel();
                int hops = origin is null ? -1 : _guide.HopsBetween(origin, z);
                var right = new TextBlock { Text = (z.Era == "kunark" ? "Kunark" : "Classic") + (hops > 0 ? $"  ·  {hops} zone{(hops == 1 ? "" : "s")} away" : hops == 0 ? "  ·  you are here" : ""), Foreground = Faint, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(right, Dock.Right);
                dp.Children.Add(right);
                var name = new TextBlock { FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis };
                name.Inlines.Add(new Run(z.Name) { Foreground = i == _sel ? Text : Dim });
                string q = TravelGuide.Key(_box.Text);
                if (!TravelGuide.Key(z.Name).Contains(q, StringComparison.Ordinal) && z.Aliases.FirstOrDefault(a => TravelGuide.Key(a).Contains(q, StringComparison.Ordinal)) is { } alias)
                    name.Inlines.Add(new Run("   " + alias) { Foreground = Gold, FontSize = 12 });
                dp.Children.Add(name);
                var row = new Border { Background = i == _sel ? Row : Brushes.Transparent, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 7, 10, 8), Child = dp, Cursor = Cursors.Hand };
                row.MouseLeftButtonDown += (_, e) => { e.Handled = true; Pick(z); };
                int at = i;
                row.MouseEnter += (_, _) => { if (_sel != at) { _sel = at; Paint(); } };
                _rows.Children.Add(row);
            }
            _pop.IsOpen = true;
        }
    }
}
