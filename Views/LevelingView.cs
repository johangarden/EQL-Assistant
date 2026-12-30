using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using EQLOverlay.Services;

namespace EQLOverlay.Views;

/// <summary>
/// Tools → Leveling (30 Dec 2026, mock agreed): WHERE TO FARM — a row per zone, a column per level
/// range, each cell your levels (gold · Major motes) per hour there from your own log, the best of a
/// range framed gold, your range's column marked; beside it the fastest route to 55, the Dungeon
/// Crawls toward a reincarnation token and the current trio's climb. Everything from
/// <see cref="LevelingBook"/>; the switches are remembered for the session only.
/// </summary>
public sealed class LevelingView : DockPanel
{
    private static Brush F(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
    private static readonly Brush Card = F("#161C2A"), Line = F("#2A3347"), Edge = F("#3A4560"), Text = F("#E6ECF5"), Dim = F("#C9D4E3"),
        Hint = F("#7F93AD"), Faint = F("#5C6B82"), Gold = F("#E8C15A"), GoldBg = F("#2A2210"), Green = F("#81C784"), Teal = F("#5FD4C4"),
        Blue = F("#7FB2FF"), Empty = F("#1A2030"), MeCol = F("#1E2538"), Pip = F("#2A3347");
    private static readonly Brush[] Heat = { F("#17283A"), F("#18364A"), F("#1A4A5C"), F("#1C6070") };

    private LevelingBook _book = new(null);
    private Func<string> _classes = () => "";
    private Func<int> _level = () => 0;
    private Func<string, string> _era = _ => "";

    private LevelingBook.Metric _metric = LevelingBook.Metric.Levels;
    private LevelingBook.Mode _mode = LevelingBook.Mode.Best;
    private LevelingBook.Side _side = LevelingBook.Side.Either;
    private int _days;      // 0 = all
    private bool _all;

    private readonly StackPanel _top = new();
    private readonly Grid _body = new();
    private const int ShortList = 14;

    public LevelingView()
    {
        DockPanel.SetDock(_top, Dock.Top);
        Children.Add(_top);
        Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _body });
    }

    /// <param name="era">A zone's era tag ("Kunark") or "".</param>
    public void Init(LevelingBook book, Func<string> classes, Func<int> level, Func<string, string> era)
    {
        _book = book; _classes = classes; _level = level; _era = era;
        BuildTop(); Build();
    }

    // ---- selftest hooks ----------------------------------------------------------------------------
    internal List<string> ZonesForTest { get; private set; } = new();
    internal List<string> RouteForTest { get; private set; } = new();
    internal string TokenForTest { get; private set; } = "";
    internal string ClimbForTest { get; private set; } = "";
    internal string MessageForTest { get; private set; } = "";
    internal void PickForTest(LevelingBook.Metric metric, LevelingBook.Mode mode, LevelingBook.Side side, int days = 0)
    { _metric = metric; _mode = mode; _side = side; _days = days; BuildTop(); Build(); }

    // ---- the switches ------------------------------------------------------------------------------

    private void BuildTop()
    {
        _top.Children.Clear();
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 14), LastChildFill = false };
        var side = Seg(new[] { ("solo", "Solo"), ("group", "Group"), ("either", "Either") }, _side.ToString().ToLowerInvariant(),
            id => _side = id == "solo" ? LevelingBook.Side.Solo : id == "group" ? LevelingBook.Side.Group : LevelingBook.Side.Either);
        DockPanel.SetDock(side, Dock.Right);
        row.Children.Add(side);
        row.Children.Add(Labelled("SHOW", Seg(new[] { ("levels", "Levels / hour"), ("gold", "Gold / hour"), ("majors", "Major motes / hour") },
            _metric.ToString().ToLowerInvariant(),
            id => _metric = id == "gold" ? LevelingBook.Metric.Gold : id == "majors" ? LevelingBook.Metric.Majors : LevelingBook.Metric.Levels)));
        row.Children.Add(Labelled("RATE", Seg(new[] { ("best", "Best visit"), ("typical", "Typical"), ("every", "Every visit") }, _mode.ToString().ToLowerInvariant(),
            id => _mode = id == "typical" ? LevelingBook.Mode.Typical : id == "every" ? LevelingBook.Mode.Every : LevelingBook.Mode.Best)));
        row.Children.Add(Labelled("SINCE", Seg(new[] { ("0", "All"), ("90", "90 d"), ("30", "30 d"), ("7", "7 d") }, _days.ToString(CultureInfo.InvariantCulture),
            id => _days = int.Parse(id, CultureInfo.InvariantCulture))));
        _top.Children.Add(row);
    }

    private Segmented Seg((string Id, string Label)[] options, string selected, Action<string> pick)
    {
        var seg = new Segmented(options.Select(o => new Segmented.Option(o.Id, o.Label)).ToArray(), selected, "#E8C15A") { Margin = new Thickness(0) };
        seg.Changed += id => { pick(id); Build(); };
        return seg;
    }

    private static UIElement Labelled(string label, UIElement field)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 0) };
        sp.Children.Add(new TextBlock { Text = label, Foreground = Faint, FontSize = 10.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        sp.Children.Add(field);
        return sp;
    }

    // ---- the page ----------------------------------------------------------------------------------

    private string Unit => _metric switch { LevelingBook.Metric.Levels => "levels per hour", LevelingBook.Metric.Gold => "platinum per hour", _ => "Major motes per hour" };

    private static string Num(double v) => v.ToString(v >= 100 ? "0" : "0.0", CultureInfo.InvariantCulture);

    public void Build()
    {
        _body.Children.Clear(); _body.ColumnDefinitions.Clear();
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });

        DateTime? since = _days > 0 ? DateTime.Now.AddDays(-_days) : null;
        var table = _book.Table(_metric, _mode, _side, since);
        var best = LevelingBook.Best(table);
        int level = _level();
        int me = LevelingBook.BandOf(level);

        var left = table.Count == 0 ? Note() : FarmCard(table, best, me, level);
        _body.Children.Add(left);

        var right = new StackPanel();
        right.Children.Add(RouteCard(best, me, level));
        right.Children.Add(TokenCard());
        if (ClimbCard() is { } climb) right.Children.Add(climb);
        Grid.SetColumn(right, 2);
        _body.Children.Add(right);
    }

    private UIElement Note()
    {
        ZonesForTest = new();
        bool none = _book.Stretches.Count == 0;
        MessageForTest = none ? "Nothing counted yet" : "Nothing under these switches";
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = MessageForTest, Foreground = Text, FontSize = 16, FontWeight = FontWeights.SemiBold });
        sp.Children.Add(new TextBlock
        {
            Text = none ? "The page fills as you play. Manager → Data → Reparse reads your old logs into it — a visit needs ten active minutes and a level the log has stated (a ding, or /who)."
                        : "No visit of ten active minutes fits. Try All, Either or Every visit.",
            Foreground = Hint, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0),
        });
        return Framed(sp);
    }

    private static Border Framed(UIElement child) => new()
    {
        Background = Card, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
        Padding = new Thickness(18, 15, 18, 15), Margin = new Thickness(0, 0, 0, 14), Child = child, VerticalAlignment = VerticalAlignment.Top,
    };

    private UIElement FarmCard(Dictionary<string, LevelingBook.Cell?[]> table, (string Zone, LevelingBook.Cell Cell)?[] best, int me, int level)
    {
        MessageForTest = "";
        // Order: by the first level range a zone has a number in, then by that number.
        var rows = table.OrderBy(r => Array.FindIndex(r.Value, c => c is not null))
            .ThenByDescending(r => r.Value.First(c => c is not null)!.Rate).ToList();
        int total = rows.Count;
        if (!_all && total > ShortList)
        {
            // The short list: the three best of every level range.
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < LevelingBook.Bands.Length; i++)
                foreach (var r in table.Where(r => r.Value[i] is not null).OrderByDescending(r => r.Value[i]!.Rate).Take(3)) keep.Add(r.Key);
            rows = rows.Where(r => keep.Contains(r.Key)).ToList();
        }
        ZonesForTest = rows.Select(r => r.Key).ToList();

        var sp = new StackPanel();
        var head = new DockPanel();
        var count = new TextBlock { Foreground = Hint, FontSize = 12, VerticalAlignment = VerticalAlignment.Bottom };
        count.Inlines.Add(new Run($"{Unit} of active play  ·  {rows.Count} of {total} zones"));
        if (total > ShortList)
        {
            var link = new Run(_all ? "  ·  show fewer" : "  ·  show all") { Foreground = Teal, Cursor = Cursors.Hand };
            link.MouseLeftButtonUp += (_, _) => { _all = !_all; Build(); };
            count.Inlines.Add(link);
        }
        DockPanel.SetDock(count, Dock.Right);
        head.Children.Add(count);
        head.Children.Add(new TextBlock { Text = "Where to farm", Foreground = Text, FontSize = 17, FontWeight = FontWeights.SemiBold });
        sp.Children.Add(head);
        double hours = _book.Stretches.Sum(s => s.ActiveSec) / 3600.0;
        string who = level > 0 ? $"level {level}{(_classes() is { Length: > 0 } c ? " " + c : "")}  ·  " : "";
        sp.Children.Add(new TextBlock { Text = FormattableString.Invariant($"{who}{hours:0} active hours of log counted"), Foreground = Hint, FontSize = 12, Margin = new Thickness(0, 3, 0, 12) });

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(185) });
        for (int i = 0; i < LevelingBook.Bands.Length; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 58 });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        foreach (var _ in rows) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });

        if (me >= 0)
        {
            var shade = new Border { Background = MeCol, CornerRadius = new CornerRadius(6) };
            Grid.SetColumn(shade, me + 1); Grid.SetRow(shade, 0); Grid.SetRowSpan(shade, rows.Count + 1);
            grid.Children.Add(shade);
        }
        grid.Children.Add(new TextBlock { Text = "ZONE", Foreground = Faint, FontSize = 10.5, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 4, 0, 6) });
        for (int i = 0; i < LevelingBook.Bands.Length; i++)
        {
            var h = new TextBlock
            {
                Text = LevelingBook.BandText(i) + (i == me ? " · YOU" : ""), Foreground = i == me ? Gold : Faint, FontSize = 10.5, FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 6),
            };
            Grid.SetColumn(h, i + 1);
            grid.Children.Add(h);
        }

        // Heat steps follow the numbers shown: quarters of the largest.
        double top = rows.SelectMany(r => r.Value).Where(c => c is not null).Select(c => c!.Rate).DefaultIfEmpty(1).Max();
        for (int r = 0; r < rows.Count; r++)
        {
            var name = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0) };
            name.Inlines.Add(new Run(rows[r].Key) { Foreground = Text, FontSize = 13.5 });
            if (_era(rows[r].Key) is { Length: > 0 } era && !era.Equals("Classic", StringComparison.OrdinalIgnoreCase)) name.Inlines.Add(new Run("  " + era) { Foreground = Faint, FontSize = 11 });
            Grid.SetRow(name, r + 1);
            grid.Children.Add(name);
            for (int i = 0; i < LevelingBook.Bands.Length; i++)
            {
                var cell = CellOf(rows[r].Key, i, rows[r].Value[i], best[i] is { } b && b.Zone.Equals(rows[r].Key, StringComparison.OrdinalIgnoreCase), top);
                Grid.SetRow(cell, r + 1); Grid.SetColumn(cell, i + 1);
                grid.Children.Add(cell);
            }
        }
        sp.Children.Add(grid);

        var legend = new TextBlock { Foreground = Faint, FontSize = 11.5, Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap };
        legend.Inlines.Add(new Run("gold frame") { Foreground = Gold });
        legend.Inlines.Add(new Run(" = the best of its level range   "));
        legend.Inlines.Add(new Run("S") { Foreground = Gold, FontWeight = FontWeights.Bold });
        legend.Inlines.Add(new Run(" solo   "));
        legend.Inlines.Add(new Run("G") { Foreground = Blue, FontWeight = FontWeights.Bold });
        legend.Inlines.Add(new Run(" group   · = no visit of ten active minutes at those levels"));
        sp.Children.Add(legend);
        sp.Children.Add(new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(0, 9, 0, 0), Child = new TextBlock
        {
            Text = "Mouse over a cell for the visits behind it. Rates are as you played them — a run levelled under a reincarnation penalty reads slower.",
            Foreground = Faint, FontSize = 11.5, TextWrapping = TextWrapping.Wrap,
        } });
        return Framed(sp);
    }

    private FrameworkElement CellOf(string zone, int band, LevelingBook.Cell? cell, bool best, double top)
    {
        var box = new Border { CornerRadius = new CornerRadius(5), Margin = new Thickness(3, 2, 3, 2), Background = Empty };
        if (cell is null)
        {
            box.Child = new TextBlock { Text = "·", Foreground = Faint, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            return box;
        }
        int step = top <= 0 ? 0 : Math.Clamp((int)(cell.Rate / top * 4), 0, 3);
        box.Background = Heat[step];
        if (best) { box.BorderBrush = Gold; box.BorderThickness = new Thickness(1.5); }
        var tb = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
        tb.Inlines.Add(new Run(Num(cell.Rate)) { Foreground = best || step >= 2 ? Text : Dim, FontWeight = best ? FontWeights.Bold : FontWeights.Normal });
        tb.Inlines.Add(new Run(cell.Group ? " G" : " S") { Foreground = cell.Group ? Blue : Gold, FontSize = 9, FontWeight = FontWeights.Bold });
        box.Child = tb;
        box.ToolTip = "";
        ToolTipService.SetInitialShowDelay(box, 250);
        box.ToolTipOpening += (_, _) => box.ToolTip = VisitsTip(zone, band, cell);
        return box;
    }

    /// <summary>The visits behind a cell: when, how long, what it gave, the trio.</summary>
    private ToolTip VisitsTip(string zone, int band, LevelingBook.Cell cell)
    {
        var sp = new StackPanel { Margin = new Thickness(2) };
        sp.Children.Add(new TextBlock { Text = $"{zone}  ·  levels {LevelingBook.BandText(band)}  ·  {(cell.Group ? "group" : "solo")}", Foreground = Text, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        foreach (var v in cell.Visits.Take(8)) sp.Children.Add(new TextBlock { Text = VisitLine(v), Foreground = Dim, FontSize = 12, Margin = new Thickness(0, 1, 0, 1) });
        if (cell.Visits.Count > 8) sp.Children.Add(new TextBlock { Text = $"and {cell.Visits.Count - 8} more", Foreground = Hint, FontSize = 11.5, Margin = new Thickness(0, 3, 0, 0) });
        return new ToolTip { Content = sp, Background = F("#10151F"), BorderBrush = Edge, BorderThickness = new Thickness(1), Padding = new Thickness(10, 8, 10, 8), HasDropShadow = true };
    }

    internal static string VisitLine(LevelingBook.Stretch v)
    {
        string what = FormattableString.Invariant($"{v.Levels:0.00} levels · {v.Copper / 1000.0:0} pp") + (v.Majors > 0 ? $" · {v.Majors} Major" : "");
        return FormattableString.Invariant($"{v.Start:d MMM}") + $" · {LevelingBook.HoursText(v.ActiveSec)} at {v.Level} · {what}" + (v.Trio.Length > 0 ? " · " + v.Trio : "");
    }

    private static TextBlock CardTitle(string text) => new() { Text = text, Foreground = Faint, FontSize = 10.5, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 6) };

    private UIElement RouteCard((string Zone, LevelingBook.Cell Cell)?[] best, int me, int level)
    {
        RouteForTest = new();
        var sp = new StackPanel();
        string unit = _metric == LevelingBook.Metric.Levels ? " / h" : _metric == LevelingBook.Metric.Gold ? " pp / h" : " / h";
        sp.Children.Add(CardTitle(_metric == LevelingBook.Metric.Levels ? "FASTEST ROUTE TO 55" : _metric == LevelingBook.Metric.Gold ? "BEST GOLD BY LEVEL RANGE" : "BEST MAJOR MOTES BY LEVEL RANGE"));
        double left = 0; bool whole = true;
        for (int i = 0; i < LevelingBook.Bands.Length; i++)
        {
            bool now = i == me, past = me >= 0 && i < me;
            var row = new Grid { Margin = new Thickness(0, 0, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new Border
            {
                BorderBrush = now ? Gold : Edge, Background = now ? GoldBg : Empty, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
                Padding = new Thickness(0, 2, 0, 3), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = LevelingBook.BandText(i), Foreground = now ? Gold : Hint, FontSize = 11, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center },
            });
            var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var end = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            if (best[i] is { } b)
            {
                var name = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
                name.Inlines.Add(new Run(b.Zone) { Foreground = past ? Hint : Text, FontSize = 13.5, FontWeight = past ? FontWeights.Normal : FontWeights.SemiBold });
                if (now) name.Inlines.Add(new Run($"   YOU · {level}") { Foreground = Gold, FontSize = 10, FontWeight = FontWeights.Bold });
                mid.Children.Add(name);
                if (!past && b.Cell.Group) mid.Children.Add(new TextBlock { Text = "in a group", Foreground = Hint, FontSize = 11.5 });
                end.Children.Add(new TextBlock { Text = Num(b.Cell.Rate) + unit, Foreground = past ? Hint : Dim, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Right });
                string line = $"{LevelingBook.BandText(i)} {b.Zone} {Num(b.Cell.Rate)}";
                if (_metric == LevelingBook.Metric.Levels && !past)
                {
                    int levels = LevelingBook.LevelsLeft(i, now ? level : 0);
                    if (levels > 0)
                    {
                        double sec = levels / b.Cell.Rate * 3600;
                        left += sec;
                        end.Children.Add(new TextBlock { Text = "≈ " + LevelingBook.HoursText(sec), Foreground = Faint, FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Right });
                        line += " " + LevelingBook.HoursText(sec);
                    }
                }
                RouteForTest.Add(line);
            }
            else
            {
                mid.Children.Add(new TextBlock { Text = "not played yet", Foreground = Faint, FontSize = 13 });
                if (!past) whole = false;
                RouteForTest.Add($"{LevelingBook.BandText(i)} -");
            }
            Grid.SetColumn(mid, 1); Grid.SetColumn(end, 2);
            row.Children.Add(mid); row.Children.Add(end);
            sp.Children.Add(new Border { BorderBrush = Line, BorderThickness = new Thickness(0, i == 0 ? 0 : 1, 0, 0), Padding = new Thickness(0, 8, 0, 8), Child = row });
        }
        if (_metric == LevelingBook.Metric.Levels && left > 0)
            sp.Children.Add(new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 9, 0, 0), Child = new TextBlock
            {
                Text = $"≈ {LevelingBook.HoursText(left)} of play to 55 at these rates" + (whole ? "" : " — for the ranges you have played"),
                Foreground = Hint, FontSize = 12, TextWrapping = TextWrapping.Wrap,
            } });
        return Framed(sp);
    }

    private UIElement TokenCard()
    {
        var climb = _book.ClimbOf(_classes() ?? "");
        DateTime since = climb?.Start ?? DateTime.MinValue;
        var crawls = _book.TokenCrawls(since);
        int n = Math.Min(crawls.Count, LevelingBook.TokenCrawlsNeeded);
        TokenForTest = $"{n}/{LevelingBook.TokenCrawlsNeeded} {string.Join(",", crawls.Select(c => c.Zone))}";
        var sp = new StackPanel();
        sp.Children.Add(CardTitle("REINCARNATION TOKEN"));
        var line = new TextBlock { FontSize = 12.5, Foreground = Hint, TextWrapping = TextWrapping.Wrap };
        line.Inlines.Add(new Run($"{n} of {LevelingBook.TokenCrawlsNeeded}") { Foreground = n >= LevelingBook.TokenCrawlsNeeded ? Green : Text, FontWeight = FontWeights.SemiBold });
        line.Inlines.Add(new Run(" Dungeon Crawls in different zones" + (climb is not null ? FormattableString.Invariant($" since {climb.Start:d MMM}") : "")));
        sp.Children.Add(line);
        var pips = new UniformGrid5();
        for (int i = 0; i < LevelingBook.TokenCrawlsNeeded; i++) pips.Add(new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = i < n ? Green : Pip, Margin = new Thickness(i == 0 ? 0 : 6, 9, 0, 8) });
        sp.Children.Add(pips);
        sp.Children.Add(new TextBlock
        {
            Text = crawls.Count > 0 ? "Done: " + string.Join(" · ", crawls.Select(c => c.Zone)) + "\nA second crawl in the same zone does not count."
                                    : "None finished yet. A second crawl in the same zone does not count.",
            Foreground = Hint, FontSize = 12, TextWrapping = TextWrapping.Wrap,
        });
        return Framed(sp);
    }

    private sealed class UniformGrid5 : Grid
    {
        public void Add(UIElement e) { ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); SetColumn(e, Children.Count); Children.Add(e); }
    }

    private UIElement? ClimbCard()
    {
        var climb = _book.ClimbOf(_classes() ?? "");
        ClimbForTest = "";
        if (climb is null) return null;
        var sp = new StackPanel();
        sp.Children.Add(CardTitle("THIS CLIMB"));
        var head = new TextBlock { FontSize = 12.5, Foreground = Hint, TextWrapping = TextWrapping.Wrap };
        head.Inlines.Add(new Run(FormattableString.Invariant($"{climb.Trio} · started {climb.Start:d MMM} · ")));
        head.Inlines.Add(new Run(LevelingBook.HoursText(climb.TotalSec)) { Foreground = Text, FontWeight = FontWeights.SemiBold });
        head.Inlines.Add(new Run(" played"));
        sp.Children.Add(head);
        var bands = new TextBlock { FontSize = 12.5, Foreground = Hint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
        bool first = true;
        var parts = new List<string>();
        for (int i = 0; i < LevelingBook.Bands.Length; i++)
        {
            if (climb.BandSec[i] < 60) continue;
            if (!first) bands.Inlines.Add(new Run(" · "));
            bands.Inlines.Add(new Run(LevelingBook.BandText(i) + " "));
            bands.Inlines.Add(new Run(LevelingBook.HoursText(climb.BandSec[i])) { Foreground = Dim, FontWeight = FontWeights.SemiBold });
            parts.Add(LevelingBook.BandText(i) + " " + LevelingBook.HoursText(climb.BandSec[i]));
            first = false;
        }
        sp.Children.Add(bands);
        ClimbForTest = $"{climb.Trio} {LevelingBook.HoursText(climb.TotalSec)} | {string.Join(" | ", parts)}";
        return Framed(sp);
    }
}
