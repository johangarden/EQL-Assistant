using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using EQLOverlay.Services;

namespace EQLOverlay.Views;

/// <summary>
/// The Notable quests pack in the Quests window: quest lines on the left
/// (progress ring, class fit, prerequisites), the chosen line on the right
/// — reward and gates, an "Up next" card, then the step timeline with what
/// to bring (held counts from the dump and the ledger), what to say, what
/// the NPC answers, and the log evidence that ticked each step.
/// </summary>
public partial class QuestLinesView : UserControl
{
    private static readonly Brush Card = Freeze("#20293A");
    private static readonly Brush CardSel = Freeze("#242A36");
    private static readonly Brush Field = Freeze("#232B3D");
    private static readonly Brush Line = Freeze("#3A4560");
    private static readonly Brush Hair = Freeze("#1F2637");
    private static readonly Brush Text = Freeze("#E6ECF5");
    private static readonly Brush Dim = Freeze("#C9D4E3");
    private static readonly Brush Hint = Freeze("#7F93AD");
    private static readonly Brush Faint = Freeze("#5C6B82");
    private static readonly Brush Gold = Freeze("#E8C15A");
    private static readonly Brush Cyan = Freeze("#4FC3F7");
    private static readonly Brush Green = Freeze("#7CE07C");
    private static readonly Brush GreenLine = Freeze("#2E5A3A");
    private static readonly Brush GreenBg = Freeze("#1E2A22");
    private static readonly Brush Amber = Freeze("#FFB74D");
    private static readonly Brush AmberLine = Freeze("#5A4A2E");
    private static readonly Brush Red = Freeze("#FF5C5C");
    private static readonly Brush Violet = Freeze("#B39DDB");
    private static readonly Brush Quote = Freeze("#D1C4E9");
    private static readonly Brush GoldBg = Freeze("#2A2614");
    private static readonly Brush ChipOnBg = Freeze("#232B40");
    private static readonly Brush ChipOnLine = Freeze("#5A6B8C");
    private static readonly Brush PreLine = Freeze("#2C4E66");
    private static readonly Brush WinBg = Freeze("#141A26");

    private QuestLines? _lines;
    private Func<string?>? _dumpFile;
    private Func<string>? _classes;
    private string? _selected;
    private string _lens = "all";   // all · mine · tracked
    private bool _leftOnly;         // "What's left"
    private string _pack = "";      // "" = Notable quests · "epics" = the class epics (25 Nov)
    private bool _othersOpen;       // the folded list of classes outside your combo
    private readonly HashSet<string> _partFlips = new(StringComparer.Ordinal); // parts toggled away from their default fold
    private static readonly Brush Rule = Freeze("#2A3346");
    private static readonly Brush AmberBg = Freeze("#2A2414");
    private Segmented? _showSeg;
    private (string Path, DateTime Stamp, List<InventoryStore.CarryRow> Rows)? _dumpCache;
    // Prefarm (31 Dec): the section's fold, whether the owner has asked for the check, the optional parts' rows.
    private bool _prefarmOpen = true, _prefarmChecked = true, _prefarmOptional;   // always against the newest dump — no button (owner, 31 Dec)
    private bool _house;            // the right side shows the pack's left-over quest items instead of a quest
    private DateTime _prefarmStamp;
    /// <summary>The storages the dump in hand does not speak for (the game writes a storage only while its window is open).</summary>
    private List<string> _dumpMissing = new();
    private List<(string Label, bool In)> _dumpCoverage = new();
    private System.Windows.Threading.DispatcherTimer? _prefarmPoll;
    private static readonly Brush Teal = Freeze("#4FB8B0"), CheckBg = Freeze("#16283E"), HaveBg = Freeze("#152419"), HaveLine = Freeze("#3E7B4E");

    public QuestLinesView()
    {
        InitializeComponent();
    }

    /// <summary>Which pack the view shows: "" = Notable quests, "epics" = the class epics. The epics
    /// open on "Fits my combo" — fifteen classes, three of them yours. Set it before Attach.</summary>
    public string Pack
    {
        get => _pack;
        set
        {
            if (_pack.Equals(value, StringComparison.OrdinalIgnoreCase)) return;
            _pack = value;
            _selected = null;
            _lens = "all";
            _class = "";
            _othersOpen = false;
            _partFlips.Clear();
        }
    }

    private IReadOnlyList<QuestLines.Quest> PackQuests() => _lines!.QuestsIn(_pack);

    public void Attach(QuestLines lines, Func<string?>? dumpFile, Func<string>? classesProvider)
    {
        if (_lines is not null) _lines.Changed -= OnChanged;
        _lines = lines;
        _dumpFile = dumpFile;
        _classes = classesProvider;
        _lines.Changed += OnChanged;
        Unloaded += (_, _) => { if (_lines is not null) _lines.Changed -= OnChanged; _prefarmPoll?.Stop(); };
        Loaded += (_, _) => FollowDump();
        FollowDump();
        BuildPills();
        Refresh();
    }

    private void OnChanged() => Dispatcher.BeginInvoke(Refresh);

    /// <summary>Which quest the right side shows (selftest + deep links).</summary>
    public string? SelectedKey => _selected;
    public void Select(string key) { _selected = key; Refresh(); }

    // ---------------------------------------------------------------- class badges
    // The Plane of Sky's overview header on every quest pack (owner, 26 Dec: "i want the overview header"):
    // ALL · the finished classes · the rest, most complete first. A class pack (epics, Cabilis) has one
    // quest per class, so its ring fills with that quest's STEPS; Notable quests counts quest LINES. Only
    // classes the pack has a quest for get a badge. A click shows that class alone; ALL shows everything
    // and takes the place of the old "All" pill.
    private string _class = "";     // the picked badge; "" = none (the lens decides)
    private static readonly Brush BadgeTrack = Freeze("#2A3347"), BadgeLabel = Freeze("#7F93AD"), BadgeDone = Freeze("#81C784"), BadgeDoneInk = Freeze("#0B1A10");

    /// <summary>Selftest: "ALL 1/16", "SHD DONE", "SHM 11/27 mine", … in the order drawn; a picked one ends " *".</summary>
    internal List<string> BadgeLinesForTest { get; } = new();
    internal void ClickBadgeForTest(string abbr) => PickBadge(abbr);

    private void PickBadge(string abbr)
    {
        _class = abbr;
        _lens = "all";
        _othersOpen = false;
        if (abbr.Length > 0 && _lines is not null && QuestLines.IsClassPack(_pack)
            && PackQuests().FirstOrDefault(q => q.Classes.Contains(abbr, StringComparer.OrdinalIgnoreCase)) is { } own)
            _selected = own.Key;
        Refresh();
    }

    private bool OfClass(QuestLines.Quest q, string abbr) =>
        q.Classes.Contains(abbr, StringComparer.OrdinalIgnoreCase) || (q.Classes.Count == 0 && !QuestLines.IsClassPack(_pack));

    private void BuildBadges(IReadOnlyList<QuestLines.Quest> all, HashSet<string> mine)
    {
        BadgeHost.Children.Clear();
        BadgeLinesForTest.Clear();
        bool steps = QuestLines.IsClassPack(_pack);
        (int Done, int Total) Tally(string abbr)
        {
            var qs = all.Where(q => q.Classes.Contains(abbr, StringComparer.OrdinalIgnoreCase)).ToList();
            return steps ? (qs.Sum(DoneOrHeld), qs.Sum(_lines!.RequiredCount)) : (qs.Count(_lines!.IsComplete), qs.Count);
        }
        var have = SkyWindow.ClassBadges.Where(b => Tally(b.Abbr).Total > 0).ToList();
        BadgeHost.Visibility = have.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (have.Count == 0) return;
        if (_class.Length > 0 && have.All(b => !b.Abbr.Equals(_class, StringComparison.OrdinalIgnoreCase))) _class = "";

        void Add(string name, string abbr, string hex, int done, int total, bool sep, string cap)
        {
            var tint = (Color)ColorConverter.ConvertFromString(hex);
            var tintB = new SolidColorBrush(tint); tintB.Freeze();
            bool complete = total > 0 && done == total, all_ = abbr.Length == 0;
            bool selected = all_ ? _class.Length == 0 && _lens == "all" : _class.Equals(abbr, StringComparison.OrdinalIgnoreCase);
            bool me = !all_ && mine.Contains(abbr);
            Brush Soft(byte a) { var b = new SolidColorBrush(Color.FromArgb(a, tint.R, tint.G, tint.B)); b.Freeze(); return b; }
            var ink = complete ? BadgeDoneInk : selected ? Brushes.White : Soft(0xD8);

            var ring = new Grid { Width = 38, Height = 38, HorizontalAlignment = HorizontalAlignment.Center };
            ring.Children.Add(new Ellipse { Stroke = BadgeTrack, StrokeThickness = 3 });
            if (complete) ring.Children.Add(new Ellipse { Fill = tintB, Margin = new Thickness(1.5) });
            if (SkyWindow.BuildArc(done, total) is { } arc)
                ring.Children.Add(new Path { Data = arc, Stroke = tintB, StrokeThickness = 3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            if (!all_ && ClassGlyphs.For(name) is { } glyph)
                ring.Children.Add(new Path { Data = glyph, Fill = ink, Width = 20, Height = 20, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            else
                ring.Children.Add(new TextBlock { Text = all_ ? "ALL" : abbr, Foreground = ink, FontSize = 10.5, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            if (complete)
                ring.Children.Add(new Border
                {
                    Width = 15, Height = 15, CornerRadius = new CornerRadius(7.5), Background = BadgeDone, BorderBrush = WinBg, BorderThickness = new Thickness(2),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -3, -4, 0),
                    Child = new TextBlock { Text = "✓", Foreground = BadgeDoneInk, FontSize = 8, FontWeight = FontWeights.ExtraBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -1, 0, 0) },
                });

            string count = complete ? "DONE" : $"{done}/{total}";
            var col = new StackPanel { Width = 46 };
            col.Children.Add(new TextBlock { Text = all_ ? "" : abbr, Foreground = complete ? BadgeDone : BadgeLabel, FontSize = 9.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 2) });
            col.Children.Add(ring);
            col.Children.Add(new TextBlock { Text = count, Foreground = complete ? BadgeDone : BadgeLabel, FontSize = 9.5, FontWeight = complete ? FontWeights.Bold : FontWeights.Normal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) });
            col.Children.Add(new Ellipse { Width = 5, Height = 5, Fill = Cyan, Margin = new Thickness(0, 2, 0, 0), Visibility = me ? Visibility.Visible : Visibility.Hidden, ToolTip = "One of your classes (from /who)" });

            string what = steps ? "steps" : "quest lines";
            var badge = new Border
            {
                CornerRadius = new CornerRadius(8), Padding = new Thickness(5, 4, 5, 4), Margin = new Thickness(0, 0, 3, 3), Cursor = Cursors.Hand, Child = col,
                Background = selected ? Soft(0x50) : Brushes.Transparent,
                ToolTip = all_ ? $"Everything — {done} of {total} {(steps ? "quests" : "quest lines")} complete" : $"{name} — {done} of {total} {what} done · click to show this class alone",
            };
            string pick = abbr;
            badge.MouseLeftButtonUp += (_, _) => PickBadge(pick);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            if (sep) row.Children.Add(new Border { Width = 1, Background = Line, Margin = new Thickness(2, 12, 5, 12) });
            row.Children.Add(badge);
            if (cap.Length > 0)
                row.Children.Add(new TextBlock { Text = cap, Foreground = BadgeDone, FontSize = 9, Opacity = 0.85, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 2, 0), LayoutTransform = new RotateTransform(-90) });
            BadgeHost.Children.Add(row);
            BadgeLinesForTest.Add($"{(all_ ? "ALL" : abbr)} {count}{(me ? " mine" : "")}{(selected ? " *" : "")}");
        }

        Add("", "", "#FFC12E", all.Count(_lines!.IsComplete), all.Count, false, "");
        var ranked = SkyWindow.RankClasses(have, b => Tally(b.Abbr));
        int doneClasses = ranked.Count(b => Tally(b.Abbr) is var t && t.Done == t.Total);
        for (int k = 0; k < ranked.Count; k++)
        {
            var (name, abbr, hex) = ranked[k];
            var (d, n) = Tally(abbr);
            Add(name, abbr, hex, d, n, k == 0 || (doneClasses > 0 && k == ranked.Count - doneClasses), doneClasses > 0 && k == ranked.Count - 1 ? $"{doneClasses} done" : "");
        }
    }

    // ---------------------------------------------------------------- pills

    private void BuildPills()
    {
        Pills.Children.Clear();
        foreach (var (id, label, tip) in new[]
        {
            ("tracked", "★ Tracked", "Lines you starred"),
        })
        {
            var pill = Chip(label, id);
            pill.ToolTip = tip;
            pill.Padding = new Thickness(10, 2, 10, 3);
            pill.MouseLeftButtonDown += (_, _) => { _lens = _lens == id ? "all" : id; _class = ""; Refresh(); }; // a second click = back to ALL
            Pills.Children.Add(pill);
        }
        if (QuestLines.IsClassPack(_pack))
        {
            // Left-over quest items, the Sky tab's housekeeping for the class packs (31 Dec).
            var house = Chip("Left-over items", "house");
            house.ToolTip = "Quest items in your bags and bank that no open step wants any more — per your inventory dump";
            house.Padding = new Thickness(10, 2, 10, 3);
            house.Margin = new Thickness(10, 0, 6, 0);
            house.MouseLeftButtonDown += (_, _) => { _house = !_house; if (_house) _dumpCache = null; Refresh(); };
            Pills.Children.Add(house);
        }
        ShowRow.Children.Clear();
        ShowRow.Children.Add(new TextBlock { Text = "Show:", Foreground = Hint, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        _showSeg = new Segmented(new[]
        {
            new Segmented.Option("all", "Every step"),
            new Segmented.Option("left", "What's left", "Hide the steps already done"),
        }, _leftOnly ? "left" : "all", "#E8C15A");
        _showSeg.Margin = new Thickness(0);
        _showSeg.Changed += id => { _leftOnly = id == "left"; Refresh(); };
        ShowRow.Children.Add(_showSeg);
    }

    private void PaintPills()
    {
        foreach (var child in Pills.Children)
        {
            if (child is not Border pill || pill.Tag is not string id) continue;
            bool on = id == "house" ? _house : id == _lens;
            pill.Background = on ? Freeze("#16283E") : Field;
            pill.BorderBrush = on ? Cyan : Line;
            if (pill.Child is TextBlock tb) tb.Foreground = on ? Cyan : Hint;
        }
    }

    // ---------------------------------------------------------------- refresh

    private HashSet<string> MyClasses()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in (_classes?.Invoke() ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            set.Add(a);
        return set;
    }

    private static bool Fits(QuestLines.Quest q, HashSet<string> mine) =>
        q.Classes.Count == 0 || q.Classes.Any(mine.Contains);

    public void Refresh()
    {
        if (_lines is null) return;
        _held.Clear();
        PaintPills();
        var mine = MyClasses();
        var all = PackQuests();
        string notice = _lines.NoticeOf(_pack);
        NoticeText.Text = notice;
        NoticeBox.Visibility = notice.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        BuildBadges(all, mine);
        var quests = all.Where(q => _class.Length > 0 ? OfClass(q, _class) : Grouped ? Started(q) : _lens switch
        {
            "mine" => Fits(q, mine),
            "tracked" => _lines.IsTracked(q),
            _ => true,
        }).ToList();
        // Yours first: tracked, then the furthest along, the finished ones last (owner, 2 Jan).
        if (Grouped)
            quests = quests.OrderBy(q => _lines.IsComplete(q)).ThenByDescending(q => _lines.IsTracked(q))
                .ThenByDescending(q => DoneOrHeld(q) / (double)Math.Max(1, _lines.RequiredCount(q))).ToList();

        if (_selected is null || all.All(q => q.Key != _selected))
            _selected = (all.FirstOrDefault(q => _lines.IsTracked(q) && !_lines.IsComplete(q))
                         ?? all.FirstOrDefault(q => Started(q) && !_lines.IsComplete(q))
                         ?? all.FirstOrDefault(q => Fits(q, mine) && !_lines.IsComplete(q))
                         ?? all.FirstOrDefault())?.Key;

        BuildList(quests, mine, all);
        var sel = all.FirstOrDefault(q => q.Key == _selected);
        DetailHost.Children.Clear();
        if (_house && QuestLines.IsClassPack(_pack)) BuildLeftovers(all);
        else if (sel is not null) BuildDetail(sel, mine);
    }

    // ---------------------------------------------------------------- the list

    private void BuildList(List<QuestLines.Quest> quests, HashSet<string> mine, IReadOnlyList<QuestLines.Quest> all)
    {
        ListHost.Children.Clear();
        foreach (var q in quests)
        {
            bool sel = q.Key == _selected && !_house;
            int done = DoneOrHeld(q), total = _lines!.RequiredCount(q);
            bool complete = _lines.IsComplete(q);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var name = new TextBlock { Text = q.Name, FontWeight = FontWeights.Bold, Foreground = Brushes.White, FontSize = 13 };
            grid.Children.Add(name);

            var meta = new TextBlock { Foreground = Hint, FontSize = 11, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
            meta.Inlines.Add(RewardLink(q.Reward));
            meta.Inlines.Add(new System.Windows.Documents.Run(" · " + RewardShort(q)));
            if (q.MinLevel > 1) meta.Inlines.Add(new System.Windows.Documents.Run($" · lvl {q.MinLevel}"));
            Grid.SetRow(meta, 1);
            grid.Children.Add(meta);

            var chips = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
            Grid.SetRow(chips, 2); Grid.SetColumnSpan(chips, 2);
            if (q.Classes.Count == 0)
                chips.Children.Add(Badge("any class", Hint, Line));
            else
                foreach (var c in q.Classes)
                {
                    bool me = mine.Contains(c);
                    bool pack = QuestLines.IsClassPack(_pack);   // a class pack never sorts by your combo: a plain class chip
                    chips.Children.Add(me && !pack ? Badge(c + " · in your combo", Gold, ChipOnLine, ChipOnBg) : Badge(c, Hint, Line));
                }
            foreach (var p in q.Prereqs)
            {
                var pq = _lines.Quests.FirstOrDefault(x => x.Key == p.Quest);
                bool have = (pq is not null && _lines.IsComplete(pq)) || Holds(p.Item).Held;
                chips.Children.Add(Badge($"needs {p.Item}" + (have ? " ✓" : ""), have ? Green : Cyan, have ? GreenLine : PreLine));
            }
            int partCount = q.Steps.Select(x => x.Part).Where(x => x.Length > 0).Distinct().Count();
            if (partCount > 1) chips.Children.Add(Badge($"{partCount} parts", Hint, Line));
            if (_prefarmChecked && QuestLines.IsClassPack(q.Pack) && PrefarmRows(q) is { Count: > 0 } pf)
            {
                int inHand = pf.Count(r => r.InHand);
                chips.Children.Add(Badge($"Prefarm {inHand} / {pf.Count}", inHand == pf.Count ? Green : Amber, inHand == pf.Count ? GreenLine : AmberLine));
            }
            grid.Children.Add(chips);

            // progress ring
            var ring = Ring(done, total, complete);
            Grid.SetColumn(ring, 1); Grid.SetRowSpan(ring, 2);
            ring.Margin = new Thickness(10, 0, 0, 0);
            ring.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(ring);

            var card = new Border
            {
                Background = sel ? CardSel : Card,
                BorderBrush = sel ? Gold : Brushes.Transparent,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(11, 9, 11, 10),
                Margin = new Thickness(0, 0, 0, 8),
                Cursor = Cursors.Hand,
                Child = grid,
                Tag = q.Key,
            };
            string key = q.Key;
            card.MouseLeftButtonDown += (_, _) => { _selected = key; _house = false; Refresh(); };
            ListHost.Children.Add(card);
        }
        // The classes you have neither tracked nor started, folded to one line each.
        var others = Grouped ? all.Where(q => !quests.Contains(q)).ToList() : new List<QuestLines.Quest>();
        if (others.Count > 0)
        {
            bool open = _othersOpen || quests.Count == 0 || others.Any(q => q.Key == _selected);
            var head = new TextBlock
            {
                Text = $"{(open ? "▾" : "▸")}  {others.Count} {(quests.Count > 0 ? "other " : "")}class{(others.Count == 1 ? "" : "es")}",
                Foreground = Hint, FontSize = 11.5, Cursor = Cursors.Hand, Margin = new Thickness(2, 2, 0, 6),
                ToolTip = "Quests you have neither ★ tracked nor started",
            };
            head.MouseLeftButtonDown += (_, _) => { _othersOpen = !open; Refresh(); };
            ListHost.Children.Add(head);
            if (open)
                foreach (var q in others)
                {
                    bool sel = q.Key == _selected;
                    var row = new DockPanel { Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(2, 0, 0, 0) };
                    var count = new TextBlock { Text = $"{DoneOrHeld(q)}/{_lines!.RequiredCount(q)}", Foreground = Faint, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
                    DockPanel.SetDock(count, Dock.Right);
                    row.Children.Add(count);
                    row.Children.Add(new TextBlock
                    {
                        Text = $"{q.Name.Replace(" Epic", "")} · {q.Reward}", Foreground = sel ? Gold : Dim, FontSize = 12,
                        FontWeight = sel ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 8, 3),
                    });
                    string key = q.Key;
                    row.MouseLeftButtonDown += (_, _) => { _selected = key; _house = false; Refresh(); };
                    ListHost.Children.Add(row);
                }
        }
        string foot = _lines!.FooterOf(_pack);
        ListHost.Children.Add(new TextBlock
        {
            Text = quests.Count == 0 && others.Count == 0
                ? "Nothing under this lens — try All."
                : foot.Length > 0 ? foot
                : $"{all.Count} quest line{(all.Count == 1 ? "" : "s")} from eqlwiki so far. More join as they're written up.",
            Foreground = Faint, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 6, 0, 0),
        });
    }

    /// <summary>The reward's name as a link to its eqlwiki page (owner, 23 Sep).</summary>
    private static System.Windows.Documents.Run RewardLink(string reward)
    {
        var run = new System.Windows.Documents.Run(reward)
        {
            Foreground = Dim, FontWeight = FontWeights.SemiBold,
            TextDecorations = TextDecorations.Underline, Cursor = Cursors.Hand,
            ToolTip = "Open on eqlwiki",
        };
        string url = SkyWindow.WikiUrl(reward);
        run.MouseLeftButtonDown += (_, e) => { SkyWindow.OpenUrl(url); e.Handled = true; };
        return run;
    }

    private static string RewardShort(QuestLines.Quest q)
    {
        var st = q.RewardStats;
        string skill = System.Text.RegularExpressions.Regex.Match(st, @"Skill:\s*(?<s>[^\n]+?)\s+Atk Delay:\s*(?<d>\d+)").Groups["s"].Value;
        string dly = System.Text.RegularExpressions.Regex.Match(st, @"Atk Delay:\s*(?<d>\d+)").Groups["d"].Value;
        string dmg = System.Text.RegularExpressions.Regex.Match(st, @"DMG:\s*(?<d>\d+)").Groups["d"].Value;
        return skill.Length > 0 ? $"{skill} {dmg}/{dly}" : "quest reward";
    }

    private FrameworkElement Ring(int done, int total, bool complete)
    {
        const double size = 38, r = 16, stroke = 4;
        var grid = new Grid { Width = size, Height = size };
        grid.Children.Add(new Ellipse { Width = r * 2 + stroke, Height = r * 2 + stroke, Stroke = Freeze("#2A3346"), StrokeThickness = stroke, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        double frac = total == 0 ? 0 : (double)done / total;
        if (frac >= 0.999)
            grid.Children.Add(new Ellipse { Width = r * 2 + stroke, Height = r * 2 + stroke, Stroke = Green, StrokeThickness = stroke, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        else if (frac > 0)
        {
            double c = size / 2, ang = frac * 2 * Math.PI;
            var start = new Point(c, c - r);
            var end = new Point(c + r * Math.Sin(ang), c - r * Math.Cos(ang));
            var fig = new PathFigure { StartPoint = start };
            fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0, ang > Math.PI, SweepDirection.Clockwise, true));
            var geo = new PathGeometry(); geo.Figures.Add(fig);
            grid.Children.Add(new System.Windows.Shapes.Path { Data = geo, Stroke = Gold, StrokeThickness = stroke, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        }
        grid.Children.Add(new TextBlock
        {
            Text = complete ? "✓" : $"{done}/{total}",
            FontSize = 10, FontWeight = FontWeights.SemiBold,
            Foreground = complete ? Green : Dim,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
        return grid;
    }

    // ---------------------------------------------------------------- the detail

    private void BuildDetail(QuestLines.Quest q, HashSet<string> mine)
    {
        int done = DoneOrHeld(q), total = _lines!.RequiredCount(q);

        // header
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var titleRow = new DockPanel();
        var star = new TextBlock
        {
            Text = _lines.IsTracked(q) ? "★" : "☆", FontSize = 15, Cursor = Cursors.Hand,
            Foreground = _lines.IsTracked(q) ? Gold : Faint, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Track this line — it leads the list and the Up next card follows it",
        };
        star.MouseLeftButtonDown += (_, _) => _lines.SetTracked(q, !_lines.IsTracked(q));
        DockPanel.SetDock(star, Dock.Left);
        titleRow.Children.Add(star);
        titleRow.Children.Add(new TextBlock { Text = q.Name, FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(titleRow);

        var prog = new TextBlock { TextAlignment = TextAlignment.Right, Foreground = Dim, FontSize = 12 };
        prog.Inlines.Add(new System.Windows.Documents.Run(done.ToString()) { Foreground = Gold, FontSize = 18, FontWeight = FontWeights.Bold });
        prog.Inlines.Add(new System.Windows.Documents.Run($" of {total} steps"));
        var last = q.Steps.Select(s => _lines.MarkOf(q, s)).Where(m => m is not null && m.How != "implied").OrderByDescending(m => m!.When).FirstOrDefault();
        if (last is not null)
        {
            prog.Inlines.Add(new System.Windows.Documents.LineBreak());
            prog.Inlines.Add(new System.Windows.Documents.Run($"last progress {last.When:d MMM, HH:mm}") { Foreground = Hint, FontSize = 11 });
        }
        Grid.SetColumn(prog, 1); Grid.SetRowSpan(prog, 2);
        prog.Margin = new Thickness(14, 0, 0, 0);
        head.Children.Add(prog);

        var stats = new TextBlock { Foreground = Hint, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        stats.Inlines.Add(RewardLink(q.Reward));
        if (q.RewardStats.Length > 0) stats.Inlines.Add(new System.Windows.Documents.Run(" · " + StatsLine(q.RewardStats))); // the Beastlord claw has no stats line yet
        Grid.SetRow(stats, 1);
        head.Children.Add(stats);

        var req = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        Grid.SetRow(req, 2); Grid.SetColumnSpan(req, 2);
        if (q.MinLevel > 1) req.Children.Add(Badge($"Level {q.MinLevel}", Hint, Line));
        if (q.Classes.Count > 0)
        {
            bool fit = Fits(q, mine);
            req.Children.Add(Badge(string.Join(" / ", q.Classes) + (fit ? " · in your combo ✓" : " · not in your /who combo"), fit ? Green : Amber, fit ? GreenLine : AmberLine));
        }
        foreach (var p in q.Prereqs)
        {
            var pq = _lines.Quests.FirstOrDefault(x => x.Key == p.Quest);
            var h = Holds(p.Item);
            bool have = (pq is not null && _lines.IsComplete(pq)) || h.Held;
            req.Children.Add(Badge($"{p.Item} in hand" + (have ? " ✓" : " — " + (pq?.Name ?? "quest")), have ? Green : Amber, have ? GreenLine : AmberLine));
        }
        foreach (var r in q.Requires) req.Children.Add(Badge(r, Hint, Line));
        if (q.Start.Length > 0) req.Children.Add(Badge("starts with " + q.Start, Hint, Line));
        if (q.Wiki.Length > 0)
        {
            var wiki = Badge((q.Wiki.Contains("eqprogression", StringComparison.OrdinalIgnoreCase) ? "eqprogression" : "eqlwiki") + " ↗", Cyan, PreLine);
            wiki.Cursor = Cursors.Hand;
            wiki.ToolTip = q.Wiki;
            string url = q.Wiki;
            wiki.MouseLeftButtonDown += (_, _) => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { /* no browser */ } };
            req.Children.Add(wiki);
        }
        head.Children.Add(req);

        DetailHost.Children.Add(new Border { Background = Card, CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 12, 14, 12), Child = head });
        if (q.Note.Length > 0)
            DetailHost.Children.Add(new TextBlock { Text = q.Note, Foreground = Hint, FontSize = 11, Margin = new Thickness(2, 6, 0, 0), TextWrapping = TextWrapping.Wrap });
        if (q.Warning.Length > 0)
        {
            // The one thing that ruins the whole quest (the shadow knight's cons, the shaman's faction).
            var w = new TextBlock { Foreground = Amber, FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
            w.Inlines.Add(new System.Windows.Documents.Run("Whole quest: ") { FontWeight = FontWeights.SemiBold });
            w.Inlines.Add(new System.Windows.Documents.Run(q.Warning));
            DetailHost.Children.Add(new Border { Background = AmberBg, BorderBrush = AmberLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 7, 12, 8), Margin = new Thickness(0, 10, 0, 0), Child = w });
        }

        // up next
        // A farm step whose drop the prefarm check finds in hand is not what comes next (owner, 2 Jan).
        var gathered = Held(q);
        var next = q.Steps.FirstOrDefault(s => !s.Optional && !_lines.IsDone(q, s) && !gathered.Contains(s)) ?? _lines.NextStep(q);
        if (next is not null)
        {
            var g = new Grid { Margin = new Thickness(0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var k = new TextBlock { Text = _lines.AwaitsClick(q, next) ? "TICK IT" : "UP NEXT", FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = Green, Margin = new Thickness(0, 2, 14, 0) };
            g.Children.Add(k);
            var t = new TextBlock { Foreground = Brushes.White, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap };
            string whereNext = string.Join(" · ", new[] { next.Npc, next.Zone }.Where(x => x.Length > 0));
            t.Text = whereNext.Length > 0 ? $"{next.Title} — {whereNext}" : next.Title;
            Grid.SetColumn(t, 1);
            g.Children.Add(t);
            var d = new TextBlock { Foreground = Dim, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
            Grid.SetColumn(d, 1); Grid.SetRow(d, 1);
            d.Inlines.Add(new System.Windows.Documents.Run(NextAdvice(q, next)));
            g.Children.Add(d);
            DetailHost.Children.Add(new Border { Background = GreenBg, BorderBrush = GreenLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 10, 0, 0), Child = g });
        }
        else
        {
            DetailHost.Children.Add(new Border
            {
                Background = GreenBg, BorderBrush = GreenLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 10, 0, 0),
                Child = new TextBlock { Text = $"Done — {q.Reward} is yours.", Foreground = Green, FontWeight = FontWeights.Bold },
            });
        }

        if (QuestLines.IsClassPack(q.Pack) && BuildPrefarm(q) is { } prefarm) DetailHost.Children.Add(prefarm);

        // steps
        var steps = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        int hidden = 0;
        // An epic's steps come in named PARTS: a header each (its own count, OPTIONAL when nothing in
        // it is required), folded unless it holds the next step — a click flips it.
        bool parted = q.Steps.Any(x => x.Part.Length > 0);
        string? curPart = null;
        bool partOpen = true;
        int partNo = 0;
        for (int i = 0; i < q.Steps.Count; i++)
        {
            var s = q.Steps[i];
            bool isDone = _lines.IsDone(q, s) || gathered.Contains(s);   // what you hold counts: its kill, loot, purchase is behind you
            if (parted && s.Part != curPart)
            {
                curPart = s.Part;
                partNo++;
                var inPart = q.Steps.Where(x => x.Part == curPart).ToList();
                if (_leftOnly && inPart.All(x => _lines.IsDone(q, x) || gathered.Contains(x))) { partOpen = false; hidden += inPart.Count; continue; }
                string flipKey = q.Key + "|" + curPart;
                partOpen = (next is not null && inPart.Contains(next)) ^ _partFlips.Contains(flipKey);
                steps.Children.Add(PartHeader(q, curPart, partNo, inPart, partOpen, flipKey));
            }
            if (parted && !partOpen) continue;
            if (_leftOnly && isDone) { hidden++; continue; }
            steps.Children.Add(StepCard(q, s, i + 1, isDone, ReferenceEquals(s, next), !parted && steps.Children.Count > 0));
        }
        if (hidden > 0)
            steps.Children.Insert(0, new TextBlock { Text = $"{hidden} step{(hidden == 1 ? "" : "s")} done — hidden by What's left", Foreground = Faint, FontSize = 11, Margin = new Thickness(44, 0, 0, 6) });
        DetailHost.Children.Add(steps);

        DetailHost.Children.Add(new TextBlock
        {
            Text = "Steps are read from your log the way the Sky quests are: loot lines, \"You have slain\", \"You offered … / You complete the trade with …\" and \"You say, '…'\". Reparsing or merging a log never double-counts. " + (q.Steps.Any(x => x.Part.Length > 0)
                ? "The parts run side by side: a hand-in or a combine marks the steps that made its items, and the last step marks the whole quest. Steps the log cannot see — a purchase, a ground spawn, an item the wiki does not name — wait for your tick."
                : "A later step proving itself marks the earlier ones done, so a quest you started before EQL Assistant still fills in."),
            Foreground = Faint, FontSize = 11, TextWrapping = TextWrapping.Wrap, MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 8),
        });
    }

    // ---------------------------------------------------------------- left-over items

    internal void ShowLeftoversForTest() { _house = true; Refresh(); }

    /// <summary>The pack's left-over quest items (31 Dec): what the dump holds that no open step still
    /// wants, a block per quest, every copy with its place — the Sky tab's housekeeping, read from
    /// the dump alone (these packs keep no loot ledger of their own).</summary>
    private void BuildLeftovers(IReadOnlyList<QuestLines.Quest> pack)
    {
        var head = new StackPanel();
        head.Children.Add(new TextBlock { Text = "Left-over quest items", FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Brushes.White });
        var hint = new TextBlock { Foreground = Hint, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        head.Children.Add(hint);
        DetailHost.Children.Add(new Border { Background = Card, CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 12, 14, 12), Child = head });

        var rows = DumpRows();
        if (rows is null)
        {
            hint.Text = "No inventory dump found — type /outputfile inventory in game, then open this again.";
            hint.Foreground = Amber;
            return;
        }
        var left = QuestPrefarm.Leftovers(_lines!.Quests, pack, (q, s) => _lines.IsDone(q, s), q => _lines.IsComplete(q), rows,
            _dumpCache is { } dc ? _lines.GoneSince(dc.Stamp) : null,
            _dumpCache is { } dl ? _lines.LootedSince(dl.Stamp) : null);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string stamp = _dumpCache is { } c ? c.Stamp.ToString("d MMM, HH:mm", inv) : "?";
        hint.Text = left.Count == 0
            ? $"Nothing to clear out — every quest item in your inventory dump of {stamp} is still wanted by an open step."
            : $"{left.Count} item{(left.Count == 1 ? "" : "s")} · {left.Sum(l => l.Spare)} spare. Quest items in your inventory dump of {stamp} that no open step still asks for: the step that took them is done, or you hold more than the quests want. " +
              "Worn items are left out. A step you finished without the log seeing it still counts as open — tick it and its items show up here.";

        foreach (var group in left.GroupBy(l => l.Quest))
        {
            var box = new StackPanel();
            var title = new TextBlock { FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = Teal, Margin = new Thickness(12, 9, 12, 4) };
            title.Inlines.Add(new System.Windows.Documents.Run(group.Key.ToUpperInvariant()));
            title.Inlines.Add(new System.Windows.Documents.Run($"   {group.Count()} item{(group.Count() == 1 ? "" : "s")} · {group.Sum(l => l.Spare)} spare") { Foreground = Faint, FontWeight = FontWeights.Normal });
            box.Children.Add(title);
            foreach (var l in group)
            {
                var g = new Grid { Margin = new Thickness(12, 4, 12, 4) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                if (SkyWindow.IconFor(l.Item) is { } icon)
                    g.Children.Add(new Image { Source = icon, Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) });
                var text = new TextBlock { FontSize = 12, Foreground = Text, TextWrapping = TextWrapping.Wrap };
                text.Inlines.Add(new System.Windows.Documents.Run(l.Item) { FontWeight = FontWeights.SemiBold });
                text.Inlines.Add(new System.Windows.Documents.LineBreak());
                text.Inlines.Add(new System.Windows.Documents.Run(string.Join("  ·  ", l.Rows.Select(r => r.Count > 1 ? $"{r.Location} ×{r.Count}" : r.Location))) { Foreground = Dim, FontSize = 11.5 });
                text.Inlines.Add(new System.Windows.Documents.LineBreak());
                text.Inlines.Add(new System.Windows.Documents.Run(l.Why) { Foreground = Faint, FontSize = 11 });
                Grid.SetColumn(text, 1);
                g.Children.Add(text);
                var tag = TagOf($"×{l.Spare} spare", Amber, AmberLine, null);
                tag.VerticalAlignment = VerticalAlignment.Top;
                Grid.SetColumn(tag, 2);
                g.Children.Add(tag);
                box.Children.Add(g);
            }
            box.Children.Add(new Border { Height = 6 });
            DetailHost.Children.Add(new Border { Background = WinBg, BorderBrush = Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 10, 0, 0), Child = box });
        }
    }

    // ---------------------------------------------------------------- prefarm

    internal void CheckPrefarmForTest() { _prefarmChecked = true; Refresh(); }
    internal void ShowPrefarmOptionalForTest() { _prefarmOptional = true; Refresh(); }

    private readonly Dictionary<string, HashSet<QuestLines.Step>> _held = new(StringComparer.Ordinal);
    /// <summary>The quest's steps that are IN HAND (owner, 2 Jan: "if the prefarm shows that I have it, it should imply that I
    /// killed the npc for the drop"): undone world steps whose every drop the prefarm check finds. They draw as done with
    /// an IN HAND tag and count in the rings and the part counts; a later dump without the item opens them again. Never
    /// a hand-in or a combine, and never what makes a quest "started". Worked out once per refresh.</summary>
    private HashSet<QuestLines.Step> Held(QuestLines.Quest q)
    {
        if (!_held.TryGetValue(q.Key, out var set)) _held[q.Key] = set = GatheredSteps(q);
        return set;
    }
    private int DoneOrHeld(QuestLines.Quest q) => _lines!.DoneCount(q) + Held(q).Count(s => !s.Optional);

    /// <summary>The undone farm steps whose drops are in hand by the prefarm check — none without a dump.</summary>
    private HashSet<QuestLines.Step> GatheredSteps(QuestLines.Quest q)
    {
        var rows = _prefarmChecked && QuestLines.IsClassPack(q.Pack) ? DumpRows() : null;
        if (rows is null) return new HashSet<QuestLines.Step>();
        bool Done(QuestLines.Step s) => _lines!.IsDone(q, s);
        return QuestPrefarm.Gathered(q, QuestPrefarm.Check(q, QuestPrefarm.Items(q, Done), rows, Done,
            _dumpCache is { } dc ? _lines!.HeldSince(dc.Stamp) : null), Done);
    }

    /// <summary>The quest's required prefarm items against the dump — null without a dump.</summary>
    private List<QuestPrefarm.Row>? PrefarmRows(QuestLines.Quest q)
    {
        var rows = DumpRows();
        if (rows is null) return null;
        bool Done(QuestLines.Step s) => _lines!.IsDone(q, s);
        return QuestPrefarm.Check(q, QuestPrefarm.Items(q, Done).Where(i => !i.Optional && i.Later.Length == 0).ToList(), rows, Done,
            _dumpCache is { } dc ? _lines!.HeldSince(dc.Stamp) : null);
    }

    /// <summary>The prefarm lists follow the inventory dump like the Sky tab does (owner, 31 Dec: one check
    /// for every quest, never a button to press per quest): a 5 s look at the dump's clock, a newer
    /// dump redraws every card. Stopped on Unloaded, started again on Loaded.</summary>
    private void FollowDump()
    {
        if (_prefarmPoll is null)
        {
            _prefarmPoll = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _prefarmPoll.Tick += (_, _) =>
            {
                string? path = _dumpFile?.Invoke();
                DateTime stamp = path is not null && System.IO.File.Exists(path) ? System.IO.File.GetLastWriteTime(path) : default;
                if (stamp == _prefarmStamp) return;
                _prefarmStamp = stamp;
                if (IsVisible && _lines is not null && QuestLines.IsClassPack(_pack)) Refresh();
            };
        }
        if (!_prefarmPoll.IsEnabled) _prefarmPoll.Start();
    }

    /// <summary>PREFARM (31 Dec, mock agreed): what the quest takes from the world, by zone; after
    /// "Check what I have" each row says HAVE and where, or what is left to do — the zones still to
    /// visit first, everything in hand folded to the bottom.</summary>
    private FrameworkElement? BuildPrefarm(QuestLines.Quest q)
    {
        bool Done(QuestLines.Step s) => _lines!.IsDone(q, s);
        var all = QuestPrefarm.WithLedger(QuestPrefarm.Items(q, Done, s => _lines!.MarkOf(q, s)?.When), n => _lines!.LastLooted(n));
        if (all.Count == 0) return null;
        // A mob the quest itself calls cannot be farmed ahead: its drops are listed last, never counted.
        var later = all.Where(i => i.Later.Length > 0 && (_prefarmOptional || !i.Optional)).ToList();
        all = all.Where(i => i.Later.Length == 0).ToList();
        if (all.Count == 0 && later.Count == 0) return null;
        var optional = all.Where(i => i.Optional).ToList();
        var items = _prefarmOptional ? all : all.Where(i => !i.Optional).ToList();

        List<InventoryStore.CarryRow>? dump = _prefarmChecked ? DumpRows() : null;
        string? dumpPath = _dumpFile?.Invoke();
        _prefarmStamp = dumpPath is not null && System.IO.File.Exists(dumpPath) ? System.IO.File.GetLastWriteTime(dumpPath) : default;
        var rows = dump is null
            ? items.Select(i => new QuestPrefarm.Row(i, 0, "", "")).ToList()
            : QuestPrefarm.Check(q, items, dump, Done, _dumpCache is { } dcs ? _lines!.HeldSince(dcs.Stamp) : null);
        bool checkedNow = dump is not null;
        static string ZoneOf(QuestPrefarm.Item i) => i.Zone.Length > 0 ? i.Zone : "Anywhere";

        var body = new StackPanel();

        // head: chevron · PREFARM · the count · the button
        var head = new DockPanel { Background = Brushes.Transparent, Margin = new Thickness(12, 8, 12, 8) };
        var fold = new StackPanel { Orientation = Orientation.Horizontal, Cursor = Cursors.Hand, Background = Brushes.Transparent, ToolTip = _prefarmOpen ? "Fold the prefarm list" : "Show the prefarm list" };
        fold.Children.Add(new TextBlock { Text = _prefarmOpen ? "▾" : "▸", Foreground = Hint, FontSize = 11, Width = 14, VerticalAlignment = VerticalAlignment.Center });
        fold.Children.Add(new TextBlock { Text = "PREFARM", Foreground = Gold, FontSize = 11.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
        var count = new TextBlock { Foreground = Hint, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        int inHand = rows.Count(r => r.InHand), zonesLeft = rows.Where(r => !r.InHand).Select(r => ZoneOf(r.Item)).Distinct().Count();
        if (checkedNow)
        {
            count.Inlines.Add(new System.Windows.Documents.Run($"{inHand} of {rows.Count} in hand") { Foreground = Green, FontWeight = FontWeights.SemiBold });
            count.Inlines.Add(new System.Windows.Documents.Run(inHand == rows.Count ? " · nothing left to gather"
                : $" · {rows.Count - inHand} to get in {zonesLeft} zone{(zonesLeft == 1 ? "" : "s")}"));
        }
        else
        {
            int zones = rows.Select(r => ZoneOf(r.Item)).Distinct().Count();
            count.Text = $"{rows.Count} item{(rows.Count == 1 ? "" : "s")} · {zones} zone{(zones == 1 ? "" : "s")}";
        }
        fold.Children.Add(count);
        fold.MouseLeftButtonDown += (_, _) => { _prefarmOpen = !_prefarmOpen; Refresh(); };
        head.Children.Add(fold);
        body.Children.Add(head);

        if (_prefarmOpen)
        {
            if (_prefarmChecked)
            {
                var note = new TextBlock { Foreground = Hint, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 6, 12, 6) };
                if (dump is null)
                    note.Inlines.Add(new System.Windows.Documents.Run("No inventory dump found — type /outputfile inventory in game and every list here checks itself against it.") { Foreground = Amber });
                else
                {
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    note.Inlines.Add(new System.Windows.Documents.Run($"Checked by itself against your inventory dump of {_prefarmStamp.ToString("d MMM, HH:mm", inv)} — "));
                    note.Inlines.Add(new System.Windows.Documents.Run($"{_dumpCoverage.Count(c => c.In)} of {_dumpCoverage.Count} storages") { Foreground = _dumpMissing.Count > 0 ? Amber : Green, FontWeight = FontWeights.SemiBold });
                    note.Inlines.Add(new System.Windows.Documents.Run(":"));
                    foreach (var (label, isIn) in _dumpCoverage)
                        note.Inlines.Add(new System.Windows.Documents.Run((isIn ? "  ✓ " : "  ✗ ") + label) { Foreground = isIn ? Green : Amber });
                    note.Inlines.Add(new System.Windows.Documents.Run(_dumpMissing.Count > 0 ? ". The game writes a storage only while its window is open — open the missing ones and dump again. " : ". "));
                    var age = DateTime.Now - _prefarmStamp;
                    if (age.TotalMinutes >= 60)
                    {
                        string old = age.TotalDays >= 2 ? $"{(int)age.TotalDays} days" : age.TotalHours >= 2 ? $"{(int)age.TotalHours} hours" : "an hour";
                        note.Inlines.Add(new System.Windows.Documents.Run($"It is {old} old") { Foreground = Amber });
                        note.Inlines.Add(new System.Windows.Documents.Run(" — type /outputfile inventory in game and it re-checks by itself."));
                    }
                }
                body.Children.Add(new Border { BorderBrush = Rule, BorderThickness = new Thickness(0, 1, 0, 0), Child = note });
            }

            var list = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            void Zone(string name, string sub, Brush ink)
            {
                var z = new TextBlock { FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = ink, Margin = new Thickness(12, 8, 12, 2) };
                z.Inlines.Add(new System.Windows.Documents.Run(name.ToUpperInvariant()));
                if (sub.Length > 0) z.Inlines.Add(new System.Windows.Documents.Run("   " + sub) { Foreground = Faint, FontWeight = FontWeights.Normal });
                list.Children.Add(z);
            }
            static string LootDay(QuestPrefarm.Item i) => i.LootedAt is { } at ? " " + at.ToString("d MMM, HH:mm", System.Globalization.CultureInfo.InvariantCulture) : "";
            void RowOf(QuestPrefarm.Row r, bool folded, bool isLater = false)
            {
                var it = r.Item;
                var g = new Grid { Margin = new Thickness(12, 3, 12, 3) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });   // fixed: every row is its own grid, the sources must line up
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                bool covered = r.CoveredBy.Length > 0 && r.Have < it.Need, have = r.Have >= it.Need;
                g.Children.Add(new Border
                {
                    Width = 13, Height = 13, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                    BorderBrush = have ? HaveLine : covered ? PreLine : Line, Background = have ? HaveBg : covered ? CheckBg : Brushes.Transparent,
                    Child = have || covered ? new TextBlock { Text = "✓", FontSize = 9, FontWeight = FontWeights.Bold, Foreground = have ? Green : Cyan, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -1, 0, 0) } : null,
                });
                var name = new TextBlock { Foreground = r.InHand ? Hint : Text, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), ToolTip = it.Name };
                if (it.Need > 1) name.Inlines.Add(new System.Windows.Documents.Run($"×{it.Need} ") { Foreground = Gold, FontWeight = FontWeights.Bold });
                name.Inlines.Add(new System.Windows.Documents.Run(it.Name));
                if (it.Optional) name.Inlines.Add(new System.Windows.Documents.Run("  optional") { Foreground = Faint, FontSize = 10.5 });
                Grid.SetColumn(name, 1);
                g.Children.Add(name);
                string from = folded ? ZoneOf(it) : isLater ? $"{it.From} · {ZoneOf(it)} — {it.Later}" : it.From + (it.Detail.Length > 0 ? " · " + it.Detail : "");
                var src = new TextBlock { Text = from, Foreground = Hint, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), ToolTip = it.From + (it.Zone.Length > 0 ? " · " + it.Zone : "") + (it.Detail.Length > 0 ? " · " + it.Detail : "") + (it.Later.Length > 0 ? "\n" + it.Later : "") };
                Grid.SetColumn(src, 2);
                g.Children.Add(src);
                FrameworkElement right;
                if (isLater && !have) right = TagOf("LATER", Hint, Line, null);
                else if (!checkedNow)
                    right = it.Looted
                        ? TagOf("LOOTED" + LootDay(it) + " · no dump to confirm you still hold it", Amber, AmberLine, null)
                        : new TextBlock { Text = it.Part, Foreground = Faint, FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 210, TextTrimming = TextTrimming.CharacterEllipsis };
                // Looted after the dump and not seen destroyed or handed in since: yours, with the day.
                else if (have && r.Where.StartsWith(QuestPrefarm.LootedPrefix, StringComparison.Ordinal))
                    right = TagOf("LOOTED " + r.Where[QuestPrefarm.LootedPrefix.Length..] + " · after your dump", Green, HaveLine, HaveBg);
                else if (have) right = TagOf("HAVE · " + r.Where, Green, HaveLine, HaveBg);
                else if (covered) right = TagOf("COVERED · you hold " + r.CoveredBy, Cyan, PreLine, null);
                else if (r.Have > 0) right = TagOf($"{r.Have} of {it.Need} · {r.Where}", Amber, AmberLine, null);
                // Looted, and not in the dump: after the dump = likely still yours; a partial dump cannot say; a FULL
                // dump without it means it is gone — the row is plain FARM again (owner, 31 Dec).
                else if (it.Looted && (it.LootedAt is { } at && at > _prefarmStamp || _dumpMissing.Count > 0))
                    right = TagOf("LOOTED" + LootDay(it) + (it.LootedAt is { } at2 && at2 > _prefarmStamp ? " · after your dump" : " · not in your dump — it has no " + string.Join(", ", _dumpMissing)), Amber, AmberLine, null);
                else right = TagOf(QuestPrefarm.Verb(it.How), Amber, AmberLine, null);
                Grid.SetColumn(right, 3);
                g.Children.Add(right);
                list.Children.Add(g);
            }

            var todo = rows.Where(r => !r.InHand).ToList();
            foreach (var zone in todo.Select(r => ZoneOf(r.Item)).Distinct().ToList())
            {
                var inZone = todo.Where(r => ZoneOf(r.Item) == zone).ToList();
                Zone(zone, checkedNow ? $"{inZone.Count} to get" : inZone.Count > 1 ? $"{inZone.Count} items" : "", Teal);
                foreach (var r in inZone) RowOf(r, false);
            }
            var held = rows.Where(r => r.InHand).ToList();
            if (held.Count > 0)
            {
                var cleared = held.Select(r => ZoneOf(r.Item)).Distinct().Where(z => z != "Anywhere" && todo.All(r => ZoneOf(r.Item) != z)).ToList();
                Zone("In hand", $"{held.Count} item{(held.Count == 1 ? "" : "s")}" + (cleared.Count > 0 ? " — nothing left to do in " + string.Join(", ", cleared) : ""), Faint);
                foreach (var r in held) RowOf(r, true);
            }
            if (later.Count > 0)
            {
                Zone("Only during the quest", $"{later.Count} item{(later.Count == 1 ? "" : "s")} — cannot be gathered ahead", Faint);
                var laterRows = dump is null ? later.Select(i => new QuestPrefarm.Row(i, 0, "", "")).ToList() : QuestPrefarm.Check(q, later, dump, Done);
                foreach (var r in laterRows) RowOf(r, false, true);
            }
            body.Children.Add(new Border { BorderBrush = Rule, BorderThickness = new Thickness(0, 1, 0, 0), Child = list });

            if (optional.Count > 0)
            {
                var foot = new TextBlock
                {
                    Text = _prefarmOptional
                        ? $"▾ {optional.Count} of these are for the optional parts — hide them"
                        : $"▸ {optional.Count} more for the optional parts ({string.Join(" · ", optional.Take(4).Select(i => i.Name))}{(optional.Count > 4 ? " …" : "")})",
                    Foreground = Faint, FontSize = 11, Cursor = Cursors.Hand, Margin = new Thickness(12, 6, 12, 8), TextTrimming = TextTrimming.CharacterEllipsis,
                };
                foot.MouseLeftButtonDown += (_, _) => { _prefarmOptional = !_prefarmOptional; Refresh(); };
                body.Children.Add(new Border { BorderBrush = Rule, BorderThickness = new Thickness(0, 1, 0, 0), Child = foot });
            }
        }
        return new Border { Background = WinBg, BorderBrush = Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 10, 0, 0), Child = body };
    }

    private static Border TagOf(string text, Brush fg, Brush line, Brush? bg) => new()
    {
        CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = line, Background = bg ?? Brushes.Transparent,
        Padding = new Thickness(7, 1, 7, 2), VerticalAlignment = VerticalAlignment.Center, MaxWidth = 280,
        Child = new TextBlock { Text = text, FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = fg, TextTrimming = TextTrimming.CharacterEllipsis },
    };

    /// <summary>A part's header line: chevron · PART n · its name · OPTIONAL · a rule · the count.</summary>
    private FrameworkElement PartHeader(QuestLines.Quest q, string part, int no, List<QuestLines.Step> inPart, bool open, string flipKey)
    {
        var required = inPart.Where(x => !x.Optional).ToList();
        bool optionalPart = required.Count == 0;
        var counted = optionalPart ? inPart : required;
        var heldHere = Held(q);
        int done = counted.Count(x => _lines!.IsDone(q, x) || heldHere.Contains(x));
        bool complete = !optionalPart && done == counted.Count;

        var dock = new DockPanel { Margin = new Thickness(0, no == 1 ? 0 : 6, 0, 8), Cursor = Cursors.Hand, Background = Brushes.Transparent, ToolTip = open ? "Fold this part" : "Show this part's steps" };
        var count = new TextBlock
        {
            Text = (complete ? "✓ " : "") + $"{done} of {counted.Count}" + (!optionalPart && inPart.Count > required.Count ? $" · {inPart.Count - required.Count} optional" : ""),
            Foreground = complete ? Green : Hint, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
        };
        DockPanel.SetDock(count, Dock.Right);
        dock.Children.Add(count);
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(left, Dock.Left);
        left.Children.Add(new TextBlock { Text = open ? "▾" : "▸", Foreground = Hint, FontSize = 11, Width = 14, VerticalAlignment = VerticalAlignment.Center });
        left.Children.Add(new TextBlock { Text = $"PART {no}", Foreground = complete ? Green : Dim, FontSize = 11, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
        left.Children.Add(new TextBlock { Text = part, Foreground = Hint, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 8, 0) });
        if (optionalPart)
        {
            var opt = Badge("OPTIONAL", Hint, Line);
            opt.Margin = new Thickness(0);
            opt.VerticalAlignment = VerticalAlignment.Center;
            left.Children.Add(opt);
        }
        dock.Children.Add(left);
        dock.Children.Add(new Border { Height = 1, Background = Rule, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 1, 0, 0) });
        dock.MouseLeftButtonDown += (_, _) => { if (!_partFlips.Add(flipKey)) _partFlips.Remove(flipKey); Refresh(); };
        return dock;
    }

    private string NextAdvice(QuestLines.Quest q, QuestLines.Step s)
    {
        var parts = new List<string>();
        if (s.Part.Length > 0) parts.Add(s.Part + ".");
        if (_lines!.AwaitsClick(q, s)) parts.Add(s.ClickText.Length > 0
            ? $"The log saw the kill and the loot — right-click {s.Click}; its own line checks the step off (or flip the switch)."
            : $"The log saw the kill and the loot — right-click {s.Click}, then flip the switch on the step.");
        else
        {
            if (s.Kill.Count > 0) parts.Add("Kill " + string.Join(" / ", s.Kill) + ".");
            if (s.KillAny.Count > 0) parts.Add("Kill any one of " + JoinOr(s.KillAny) + ".");
            if (s.Make.Count > 0) parts.Add("Combine for " + Join(s.Make) + ".");
            if (s.Loot.Count > 0) parts.Add("Loot " + Join(s.Loot) + ".");
            if (s.Say.Length > 0) parts.Add($"Say \"{s.Say}\".");
            if (s.Handin.Count > 0)
            {
                var missing = s.Handin.Where(h => !Holds(h.Name).Held).Select(h => h.Name).ToList();
                parts.Add(missing.Count == 0
                    ? "Everything to hand in is in your bags."
                    : "Still missing: " + Join(missing) + ".");
            }
            if (s.Coins.Length > 0) parts.Add($"Bring {s.Coins}.");
            if (s.Click.Length > 0) parts.Add($"Then right-click {s.Click}.");
        }
        if (s.Faction.Length > 0) parts.Add($"Needs {s.Faction}.");
        if (s.Note.Length > 0) parts.Add(s.Note);
        return string.Join(" ", parts);
    }

    private static string Join(IReadOnlyList<string> items) =>
        items.Count <= 1 ? string.Join("", items) : string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1];
    private static string JoinOr(IReadOnlyList<string> items) =>
        items.Count <= 1 ? string.Join("", items) : string.Join(", ", items.Take(items.Count - 1)) + " or " + items[^1];

    private FrameworkElement StepCard(QuestLines.Quest q, QuestLines.Step s, int no, bool done, bool current, bool connect)
    {
        var mark = _lines!.MarkOf(q, s);
        bool proven = _lines.IsDone(q, s), inHand = !proven && Held(q).Contains(s);
        var row = new Grid { Margin = new Thickness(0, connect ? 4 : 0, 0, 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var circle = new Border
        {
            Width = 32, Height = 32, CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(2),
            BorderBrush = done ? GreenLine : current ? Gold : Line,
            Background = done ? GreenBg : current ? GoldBg : WinBg,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = done ? "✓" : no.ToString(), FontWeight = FontWeights.Bold, FontSize = 12,
                Foreground = done ? Green : current ? Gold : Hint,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        row.Children.Add(circle);

        var body = new StackPanel();
        // title + kind
        var h = new DockPanel();
        var kind = new TextBlock { Text = KindLabel(s), FontSize = 10, FontWeight = FontWeights.Bold, Foreground = KindBrush(s), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        DockPanel.SetDock(kind, Dock.Right);
        h.Children.Add(kind);
        h.Children.Add(new TextBlock { Text = s.Title, FontWeight = FontWeights.Bold, Foreground = done ? Dim : Brushes.White, TextWrapping = TextWrapping.Wrap });
        body.Children.Add(h);
        // where
        var where = new TextBlock { Foreground = Hint, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
        if (s.Npc.Length > 0) where.Inlines.Add(new System.Windows.Documents.Run(s.Npc) { Foreground = Dim, FontWeight = FontWeights.SemiBold });
        if (s.Zone.Length > 0) where.Inlines.Add(new System.Windows.Documents.Run((s.Npc.Length > 0 ? " · " : "") + s.Zone));
        if (s.Faction.Length > 0) where.Inlines.Add(new System.Windows.Documents.Run(" · " + s.Faction));
        body.Children.Add(where);
        // bring / yields / get
        var bring = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
        var partial = _lines.PartialOf(q, s);
        if (s.Handin.Count > 0 || s.Bring.Count > 0 || s.Coins.Length > 0)
        {
            bring.Children.Add(Label(s.Kind == "combine" ? "Use" : "Bring"));
            foreach (var n in s.Handin.Concat(s.Bring))
            {
                bool sealedOff = partial.Contains("offer:" + LootTracker.ItemKey(n.Name)) || done;
                var hold = Holds(n.Name);
                string text = n.Count > 1 ? $"{n.Count}× {n.Name}" : n.Name;
                if (sealedOff && s.Handin.Any(x => x.Name == n.Name)) bring.Children.Add(ItemChip(text, "handed in", Faint, Hair, strike: true));
                else if (hold.Held) bring.Children.Add(ItemChip(text, hold.Where, Green, GreenLine));
                else bring.Children.Add(ItemChip(text, "not in your bags", Amber, AmberLine));
            }
            if (s.Coins.Length > 0) bring.Children.Add(ItemChip(s.Coins, "", Dim, Line));
        }
        if (s.KillAny.Count > 0)
        {
            bring.Children.Add(Label("Any one of"));
            foreach (var k in s.KillAny)
            {
                bool slain = QuestLines.KillSeen(partial, k);
                bring.Children.Add(ItemChip(k, slain ? "slain" : "", slain ? Green : Dim, slain ? GreenLine : Line));
            }
        }
        if (s.Loot.Count > 0)
        {
            bring.Children.Add(Label("Yields"));
            foreach (var l in s.Loot)
            {
                bool got = done || partial.Contains("loot:" + LootTracker.ItemKey(l));
                var hold = Holds(l);
                bring.Children.Add(got
                    ? ItemChip(l, hold.Held ? hold.Where : "looted", Green, GreenLine)
                    : ItemChip(l, current ? "not looted yet" : "", current ? Amber : Dim, current ? AmberLine : Line));
            }
        }
        if (s.Get.Count > 0)
        {
            bring.Children.Add(Label("Get"));
            foreach (var g in s.Get)
            {
                var hold = Holds(g);
                bring.Children.Add(hold.Held ? ItemChip(g, hold.Where, Green, GreenLine) : ItemChip(g, "", Dim, Line));
            }
        }
        if (s.Make.Count > 0)
        {
            bring.Children.Add(Label("Makes"));
            foreach (var mk in s.Make)
            {
                var hold = Holds(mk);
                bring.Children.Add(hold.Held ? ItemChip(mk, hold.Where, Green, GreenLine) : ItemChip(mk, "", Dim, Line));
            }
        }
        if (bring.Children.Count > 0) body.Children.Add(bring);
        // say / reply
        if (s.Say.Length > 0 || s.Reply.Length > 0)
        {
            var say = new TextBlock { FontSize = 12, Foreground = Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) };
            if (s.Say.Length > 0)
            {
                say.Inlines.Add(new System.Windows.Documents.Run("You say: ") { Foreground = Hint });
                say.Inlines.Add(new System.Windows.Documents.Run($"“{s.Say}”") { Foreground = Quote, FontStyle = FontStyles.Italic });
                if (s.Reply.Length > 0) say.Inlines.Add(new System.Windows.Documents.Run("   "));
            }
            if (s.Reply.Length > 0)
            {
                say.Inlines.Add(new System.Windows.Documents.Run(FirstName(s.Npc) + ": ") { Foreground = Hint });
                say.Inlines.Add(new System.Windows.Documents.Run($"“{s.Reply}”") { Foreground = Quote, FontStyle = FontStyles.Italic });
            }
            body.Children.Add(say);
        }
        if (s.Note.Length > 0 && (s.Say.Length == 0 || s.Reply.Length == 0))
            body.Children.Add(new TextBlock { Text = s.Note, Foreground = Hint, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        if (s.Caution.Length > 0)
            body.Children.Add(new TextBlock { Text = "⚠ " + s.Caution, Foreground = Amber, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        // evidence + switch
        var ev = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var sw = new CheckBox
        {
            IsChecked = done,
            Content = s.Click.Length > 0 ? "right-clicked" : "done",
            FontSize = 11, Foreground = Hint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0),
            ToolTip = s.Click.Length > 0
                ? (s.ClickText.Length > 0 ? $"Right-clicking {s.Click} prints a line the log reads — flip this only if it didn't" : $"The log can't see a right-click — flip this once you've clicked {s.Click}")
                : "Tick a step the log missed; a step the log proved itself stays ticked (Data → reset clears it)",
        };
        if (inHand) sw.ToolTip = "Counted because you hold what this step yields — it opens again if a later inventory dump no longer has it";
        sw.Checked += (_, _) => { if (!done) _lines.Tick(q, s); };
        sw.Unchecked += (_, _) => { if (inHand || (done && !_lines.Untick(q, s))) sw.IsChecked = true; };
        DockPanel.SetDock(sw, Dock.Right);
        ev.Children.Add(sw);
        var evText = new TextBlock { FontSize = 10.5, Foreground = Faint, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        if (mark is not null)
        {
            evText.Inlines.Add(EvTag(mark.How == "you" ? "you" : mark.How == "implied" ? "implied" : "auto",
                mark.How == "you" ? Gold : Green));
            evText.Inlines.Add(new System.Windows.Documents.Run(" " + (mark.How == "auto" ? mark.Evidence : mark.Evidence + $" · {mark.When:d MMM HH:mm}")));
        }
        else if (inHand)
        {
            evText.Inlines.Add(EvTag("in hand", Gold));
            evText.Inlines.Add(new System.Windows.Documents.Run(" you hold " + Join(QuestPrefarm.Yields(s)) + (partial.Count > 0 ? " · " + string.Join(" · ", _lines.EvidenceOf(q, s)) : " — by your inventory dump and the loot since")));
        }
        else if (partial.Count > 0)
        {
            evText.Inlines.Add(EvTag("partly", Amber));
            evText.Inlines.Add(new System.Windows.Documents.Run(" " + string.Join(" · ", _lines.EvidenceOf(q, s))));
            if (_lines.AwaitsClick(q, s)) evText.Inlines.Add(new System.Windows.Documents.Run(s.ClickText.Length > 0 ? $" — now right-click {s.Click}; the log checks it off" : $" — now right-click {s.Click} and flip the switch"));
        }
        else
        {
            evText.Inlines.Add(EvTag(current ? "waiting" : "later", Faint));
            evText.Inlines.Add(new System.Windows.Documents.Run(" " + Proof(s)));
        }
        ev.Children.Add(evText);
        body.Children.Add(ev);

        var card = new Border
        {
            Background = Card, CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 9, 12, 10),
            BorderBrush = current ? Gold : Brushes.Transparent, BorderThickness = new Thickness(1),
            Opacity = done || current ? 1 : 0.72,
            Child = body,
        };
        Grid.SetColumn(card, 2);
        row.Children.Add(card);
        return row;
    }

    private static string Proof(QuestLines.Step s)
    {
        var bits = new List<string>();
        foreach (var k in s.Kill) bits.Add($"\"You have slain {k}!\"");
        if (s.KillAny.Count > 0) bits.Add("the death of " + JoinOr(s.KillAny));
        if (s.Loot.Count > 0) bits.Add("the loot line");
        if (s.Make.Count > 0) bits.Add($"the game's combine line naming {Join(s.Make)}");
        if (s.Say.Length > 0) bits.Add($"\"You say, '{s.Say}'\"");
        if (s.HasTrade) bits.Add($"\"You complete the trade with {s.NpcNames.First()}\"");
        if (s.Click.Length > 0) bits.Add("your switch for the right-click");
        if (bits.Count == 0)
            return s.Kind switch
            {
                "combine" => "the wiki does not name what this makes — tick it once the combine is done",
                "buy" or "forage" or "ground" or "pickpocket" or "talk" or "cast" => "the log prints nothing it could be told by — tick it yourself",
                "give" => "the wiki does not name who takes it — tick it yourself",
                "quest" => "a quest of its own — tick it once you hold the reward",
                _ => "tick it yourself",
            };
        return "checks itself off on " + Join(bits);
    }

    private static string KindLabel(QuestLines.Step s)
    {
        var bits = new List<string>();
        if (s.Optional) bits.Add("OPTIONAL");
        if (s.Say.Length > 0) bits.Add("SAY");
        if (s.Kill.Count > 0 || s.KillAny.Count > 0) bits.Add("KILL");
        if (s.Loot.Count > 0) bits.Add("LOOT");
        if (s.HasTrade) bits.Add("HAND IN");
        if (s.Click.Length > 0) bits.Add("CLICK");
        if (bits.Count == (s.Optional ? 1 : 0))
            bits.Add(s.Kind switch
            {
                "combine" => "COMBINE", "buy" => "BUY", "forage" => "FORAGE", "ground" => "PICK UP",
                "pickpocket" => "PICKPOCKET", "talk" => "TALK", "give" => "HAND IN", var k => k.ToUpperInvariant(),
            });
        return string.Join(" · ", bits);
    }

    private static Brush KindBrush(QuestLines.Step s) =>
        s.Kill.Count > 0 || s.KillAny.Count > 0 ? Red : s.Say.Length > 0 ? Violet : s.HasTrade ? Cyan : s.Loot.Count > 0 ? Amber
        : s.Kind == "combine" ? Violet : s.Kind is "buy" or "forage" or "ground" or "pickpocket" ? Amber : Hint;

    // ---- test hooks ----
    internal IEnumerable<string> ListTextsForTest => ListHost.Children.OfType<FrameworkElement>().SelectMany(TextsOf);
    internal IEnumerable<string> DetailTextsForTest => DetailHost.Children.OfType<FrameworkElement>().SelectMany(TextsOf);
    internal string NoticeForTest => NoticeBox.Visibility == Visibility.Visible ? NoticeText.Text : "";
    internal void SetLensForTest(string lens) { _lens = lens; _class = ""; Refresh(); }
    internal void OpenOthersForTest() { _othersOpen = true; Refresh(); }
    internal IEnumerable<string> PillsForTest => Pills.Children.OfType<Border>().Select(b => (b.Child as TextBlock)?.Text ?? "");
    /// <summary>A class pack under ALL: the quests you ★ tracked or started as cards, the other classes folded to a
    /// line each. The /who combo has no say in it (owner, 2 Jan: he works a Magician epic as SHD/SHM/ENC).</summary>
    private bool Started(QuestLines.Quest q) => _lines!.IsTracked(q) || _lines.DoneCount(q) > 0;
    private bool Grouped => _class.Length == 0 && (_lens == "mine" || (_lens == "all" && QuestLines.IsClassPack(_pack)));
    internal void FlipPartForTest(string questKey, string part) { if (!_partFlips.Add(questKey + "|" + part)) _partFlips.Remove(questKey + "|" + part); Refresh(); }
    private static IEnumerable<string> TextsOf(DependencyObject root)
    {
        if (root is TextBlock tb)
        {
            yield return tb.Inlines.Count > 0 ? string.Concat(tb.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text)) : tb.Text;
            yield break;
        }
        int n = VisualTreeHelper.GetChildrenCount(root);
        if (n == 0)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
                foreach (var t in TextsOf(child)) yield return t;
            yield break;
        }
        for (int i = 0; i < n; i++)
            foreach (var t in TextsOf(VisualTreeHelper.GetChild(root, i))) yield return t;
    }

    private static string FirstName(string npc) =>
        npc.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !w.Equals("Lord", StringComparison.OrdinalIgnoreCase) && !w.Equals("Brother", StringComparison.OrdinalIgnoreCase)).FirstOrDefault() ?? npc;

    private static string StatsLine(string stats) =>
        string.Join(" · ", stats.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => !l.StartsWith("MAGIC ITEM", StringComparison.Ordinal) && !l.StartsWith("Race:", StringComparison.Ordinal)));

    // ---------------------------------------------------------------- held?

    /// <summary>Where a copy of the item sits: the inventory dump first
    /// (rewards never hit the ledger), then the ledger's looted-minus-handed-in.</summary>
    private (bool Held, string Where) Holds(string item)
    {
        var rows = DumpRows();
        if (rows is not null)
        {
            string key = FocusEffects.ItemKey(item);
            var hit = rows.FirstOrDefault(r => FocusEffects.ItemKey(r.Name) == key && !r.Name.EndsWith("(Exaltation)", StringComparison.Ordinal));
            if (hit is not null) return (true, hit.Location);
        }
        int n = _lines?.LedgerHeld(item) ?? 0;
        if (n > 0) return (true, rows is null ? "looted (no inventory snapshot)" : "looted after the snapshot");
        return (false, "");
    }

    private List<InventoryStore.CarryRow>? DumpRows()
    {
        string? path = _dumpFile?.Invoke();
        if (path is null || !System.IO.File.Exists(path)) return null;
        var t = System.IO.File.GetLastWriteTime(path);
        if (_dumpCache is not { } c || c.Path != path || c.Stamp != t)
        {
            try
            {
                var dump = InventoryStore.Parse(System.IO.File.ReadAllText(path));
                _dumpCache = (path, t, InventoryStore.CarryAll(dump).Rows);
                _dumpCoverage = InventoryStore.Coverage(dump);
                _dumpMissing = _dumpCoverage.Where(c => !c.In).Select(c => c.Label).ToList();
            }
            catch { return null; }
        }
        return _dumpCache!.Value.Rows;
    }

    // ---------------------------------------------------------------- bits

    private static Border Chip(string text, string tag) => new()
    {
        Tag = tag,
        CornerRadius = new CornerRadius(10),
        BorderThickness = new Thickness(1),
        Padding = new Thickness(9, 2, 9, 3),
        Margin = new Thickness(0, 0, 6, 0),
        Cursor = Cursors.Hand,
        Background = Field, BorderBrush = Line,
        Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Hint },
    };

    private static Border Badge(string text, Brush fg, Brush line, Brush? bg = null) => new()
    {
        CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = line,
        Background = bg ?? Brushes.Transparent,
        Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(0, 0, 4, 4),
        Child = new TextBlock { Text = text, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = fg },
    };

    private static TextBlock Label(string text) => new()
    {
        Text = text.ToUpperInvariant(), FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Faint,
        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 4),
    };

    private static Border ItemChip(string name, string sub, Brush fg, Brush line, bool strike = false)
    {
        var tb = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = fg };
        tb.Inlines.Add(new System.Windows.Documents.Run(name) { TextDecorations = strike ? TextDecorations.Strikethrough : null });
        if (sub.Length > 0) tb.Inlines.Add(new System.Windows.Documents.Run(" · " + sub) { Foreground = Hint, FontWeight = FontWeights.Normal });
        return new Border
        {
            CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), BorderBrush = line, Background = Field,
            Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(0, 0, 6, 4), Child = tb,
        };
    }

    private static System.Windows.Documents.Inline EvTag(string text, Brush fg) =>
        new System.Windows.Documents.Run(text.ToUpperInvariant()) { Foreground = fg, FontWeight = FontWeights.Bold, FontSize = 9.5 };

    private static Brush Freeze(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
