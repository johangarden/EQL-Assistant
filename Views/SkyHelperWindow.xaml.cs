using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using EQLOverlay.Interop;
using EQLOverlay.Models;
using EQLOverlay.Services;

namespace EQLOverlay.Views;

/// <summary>
/// The Sky quest helper panel — two sections, the same knowledge at two
/// moments. IN FRONT OF YOU: con or hit a known quest dropper and its quest
/// items appear, needed-first, fading ~20s after the last mention (zoning
/// clears it). HUNTING: every ★-tracked quest's still-missing items with
/// their droppers, checking themselves off through the loot counts.
/// Materializes only when it has something to say (or while unlocked, so it
/// can be placed). Right-click: admit completed quests / open the Sky window.
/// </summary>
public partial class SkyHelperWindow : Window
{
    private sealed record LineVm(string Text, Brush Fg, FontWeight Weight, double Size,
        Thickness Margin, TextDecorationCollection? Deco = null);

    private const double CardLingerSec = 20;

    private readonly SkyHelper _helper;
    private readonly SkyQuests _sky;
    private readonly QuestLines? _lines;
    private readonly PanelPlacement _placement;
    private readonly DispatcherTimer _tick;
    private nint _hwnd;
    private bool _locked;
    private bool _hidden;

    private string? _cardMob;
    private DateTime _cardAt;
    private bool _closed;
    private Action<string> _onSighted = _ => { };
    private Action _onCleared = () => { };

    /// <summary>"Open Sky quests…" from the context menu.</summary>
    public Action? OpenSkyRequested { get; set; }

    /// <summary>Persist the show-completed choice (MainWindow owns the config).</summary>
    public Action<bool>? ShowCompletedChanged { get; set; }

    private static readonly Brush UnlockedBackdrop =
        new SolidColorBrush(Color.FromArgb(0x30, 0x0A, 0x0E, 0x14));

    private static readonly Brush LabelFg = Freeze("#5C6B82");
    private static readonly Brush MobFg = Freeze("#DCE6F5");
    private static readonly Brush HintFg = Freeze("#7F93AD");
    private static readonly Brush DimFg = Freeze("#5C6B82");
    private static readonly Brush NeedFg = Freeze("#E8C15A");
    private static readonly Brush HaveFg = Freeze("#66BB6A");

    private readonly Func<string?>? _dumpFile;
    private readonly Func<string>? _zone;
    private (string Path, DateTime Stamp, List<InventoryStore.CarryRow> Rows, int In, int Of)? _dump;
    private int _rev;
    /// <summary>Two panels, one class (owner, 1 Jan: the cards had replaced the dropper list and hung on its
    /// switch): false = the quest droppers (the IN FRONT OF YOU card), true = the tracked quest cards alone.</summary>
    private readonly bool _cardsMode;
    private string _cardsSig = "";
    private readonly List<string> _cardTexts = new();

    /// <summary>Test hook: what the tracked cards say, a line each.</summary>
    internal IReadOnlyList<string> CardTexts => _cardTexts;

    public SkyHelperWindow(SkyHelper helper, SkyQuests sky, ConfigService configService, double opacity, QuestLines? lines = null,
        Func<string?>? dumpFile = null, Func<string>? zone = null, bool cards = false)
    {
        InitializeComponent();
        _cardsMode = cards;
        _dumpFile = dumpFile;
        _zone = zone;
        _helper = helper;
        _sky = sky;
        _lines = lines;
        if (_lines is not null) _lines.Changed += OnSkyChanged;
        Title = _cardsMode ? "EQL Assistant — Tracked quests" : "EQL Assistant — Quest droppers";
        if (_cardsMode)
        {
            HeaderText.Text = "Tracked quests — ★ an epic or a trial";
            Placeholder.Text = "★ an epic or a Trial of Cabilis in the Quests window and its PREFARM and PROGRESS cards stand here.";
        }
        Opacity = Math.Clamp(opacity <= 0 ? 1.0 : opacity, 0.1, 1.0);
        _placement = _cardsMode
            ? new PanelPlacement(this, configService, "trackedquests", Anchor.TopRight, 400, 320)
            : new PanelPlacement(this, configService, "skyhelper", Anchor.TopRight, 40, 320);

        // Named handlers so Closed can unhook them: the anonymous versions
        // outlived the window, and every dropper sighting after a settings
        // apply told the dead window to Show() (owner, 22 Sep — 8,260 faults
        // in one Plane of Sky evening).
        _onSighted = mob => Dispatcher.BeginInvoke(() =>
        {
            if (_closed) return;
            _cardMob = mob;
            _cardAt = DateTime.Now;
            Refresh();
        });
        _onCleared = () => Dispatcher.BeginInvoke(() => { if (_closed) return; _cardMob = null; Refresh(); });
        _helper.Sighted += _onSighted;
        _helper.Cleared += _onCleared;
        _sky.Changed += OnSkyChanged;

        _tick = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _tick.Tick += (_, _) => Refresh();

        Loaded += (_, _) => { _placement.Attach(); ApplyLockVisual(); Refresh(); _tick.Start(); };
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            ApplyClickThrough();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _tick.Stop();
            _sky.Changed -= OnSkyChanged;
            if (_lines is not null) _lines.Changed -= OnSkyChanged;
            _helper.Sighted -= _onSighted;
            _helper.Cleared -= _onCleared;
        };

        BuildContextMenu();
        Refresh(); // Loaded re-runs it; this keeps a never-shown window honest (selftest too)
    }

    private void OnSkyChanged() => Dispatcher.BeginInvoke(() => { if (!_closed) { _rev++; Refresh(); } });

    public void SetHidden(bool hidden)
    {
        _hidden = hidden;
        Refresh();
    }

    public void SetLocked(bool locked)
    {
        _locked = locked;
        ApplyClickThrough();
        ApplyLockVisual();
        Refresh();
    }

    public void ReloadPlacement() => _placement.Reload();
    public void ResetPosition() => _placement.ResetToDefault();

    /// <summary>Test hook: a dropper was just sighted (gated self-test only).</summary>
    internal void SightForTest(string mob) { _cardMob = mob; _cardAt = DateTime.Now; Refresh(); }

    /// <summary>Test hook: the rendered lines (gated self-test only).</summary>
    internal IReadOnlyList<string> LineTexts =>
        (LinesControl.ItemsSource as List<LineVm>)?.Select(l => l.Text).ToList() ?? new();

    private void Refresh()
    {
        // The card expires quietly; the next mention restarts it.
        if (_cardMob is not null && (DateTime.Now - _cardAt).TotalSeconds > CardLingerSec)
            _cardMob = null;

        var lines = new List<LineVm>();
        // No standing HUNTING list (owner, 2 Jan: "drop and rely on the con/hit card") — the Quests window and
        // the tracked cards say what to get; this panel speaks only about the mob in front of you.
        if (!_cardsMode) BuildCard(lines);
        LinesControl.ItemsSource = lines;
        if (_cardsMode) BuildTrackedCards();
        bool cards = CardsHost.Children.Count > 0;

        Placeholder.Visibility = !_locked && lines.Count == 0 && !cards
            ? Visibility.Visible : Visibility.Collapsed;
        // The line card is there for its lines, or as the drag handle while unlocked.
        RootBorder.Visibility = lines.Count > 0 || !_locked ? Visibility.Visible : Visibility.Collapsed;

        bool show = !_hidden && !_closed && (lines.Count > 0 || cards || !_locked);
        if (show && Visibility != Visibility.Visible) Show();
        else if (!show && Visibility == Visibility.Visible) Hide();
    }

    private void BuildCard(List<LineVm> lines)
    {
        if (_cardMob is null) return;
        var items = _helper.ItemsFor(_cardMob);
        if (items.Count == 0) { _cardMob = null; return; }

        lines.Add(new LineVm("IN FRONT OF YOU", LabelFg, FontWeights.Bold, 9.5,
            new Thickness(2, 0, 0, 1)));
        double ago = (DateTime.Now - _cardAt).TotalSeconds;
        lines.Add(new LineVm($"{_cardMob}  ·  seen {ago:0}s ago", MobFg, FontWeights.Bold, 13,
            new Thickness(2, 0, 0, 2)));
        const int maxCardItems = 6; // still-needed first, then hand-ins — the rest is a count
        foreach (var it in items.Take(maxCardItems))
        {
            bool have = it.Held >= it.Need;
            string state = it.QuestDone ? "DONE"
                : have ? (it.Need > 1 ? $"HAVE {it.Held}/{it.Need} — hand in" : "HAVE — hand in")
                : it.Need > 1 ? $"NEEDED {it.Held}/{it.Need}" : "NEEDED";
            Brush fg = it.QuestDone ? DimFg : have ? HaveFg : NeedFg;
            lines.Add(new LineVm($"{it.Item} — {state}", fg, FontWeights.Bold, 12,
                new Thickness(10, 1, 0, 0)));
            lines.Add(new LineVm($"{it.Quest} · {it.Class}{(it.Island.Length > 0 ? $" · {it.Island}" : "")}",
                HintFg, FontWeights.Normal, 10.5, new Thickness(10, 0, 0, 2)));
        }
        if (items.Count > maxCardItems)
            lines.Add(new LineVm($"+{items.Count - maxCardItems} more — see Needed by isle",
                HintFg, FontWeights.Normal, 10.5, new Thickness(10, 1, 0, 2)));
    }

    // ---------------------------------------------------------------- tracked class quests: two cards each

    private static readonly Brush CardBg = Freeze("#D6141A24"), CardLine = Freeze("#3A4560"), Gold = Freeze("#E8C25A"), GoldLine = Freeze("#8A7434"),
        Teal = Freeze("#4FC3C8"), Green = Freeze("#58C08A"), GreenLine = Freeze("#2F6A4A"), NextBg = Freeze("#99183024"), Track = Freeze("#263044"),
        Ink = Freeze("#E6EDF7"), Sub = Freeze("#9FB4D0"), From = Freeze("#8FA2BD"), Faint = Freeze("#6F8099"), BoxLine = Freeze("#4A5670"), Amber = Freeze("#E8A64A"), Rule = Freeze("#2A3448");
    private const int MaxPrefarmRows = 12;

    private List<InventoryStore.CarryRow>? DumpRows()
    {
        string? path = _dumpFile?.Invoke();
        if (path is null || !System.IO.File.Exists(path)) { _dump = null; return null; }
        var t = System.IO.File.GetLastWriteTime(path);
        if (_dump is not { } c || c.Path != path || c.Stamp != t)
        {
            try
            {
                var dump = InventoryStore.Parse(System.IO.File.ReadAllText(path));
                var cov = InventoryStore.Coverage(dump);
                _dump = (path, t, InventoryStore.CarryAll(dump).Rows, cov.Count(x => x.In), cov.Count);
            }
            catch { _dump = null; return null; }
        }
        return _dump!.Value.Rows;
    }

    /// <summary>A zone name as the log and the quest data may both write it: no leading "The", nothing
    /// after a comma ("The Hole, the city bank") or a " - " tier tail.</summary>
    internal static string ZoneHead(string zone)
    {
        string z = zone.Trim();
        int cut = z.IndexOf(',');
        if (cut > 0) z = z[..cut];
        cut = z.IndexOf(" - ", StringComparison.Ordinal);
        if (cut > 0) z = z[..cut];
        if (z.StartsWith("The ", StringComparison.OrdinalIgnoreCase)) z = z[4..];
        return z.Trim();
    }

    private void BuildTrackedCards()
    {
        var quests = _lines?.Quests.Where(q => QuestLines.IsClassPack(q.Pack) && _lines.IsTracked(q) && !_lines.IsComplete(q)).ToList() ?? new List<QuestLines.Quest>();
        var rows = quests.Count > 0 ? DumpRows() : null;
        string zone = _zone?.Invoke() ?? "";
        string sig = $"{string.Join(",", quests.Select(q => q.Key))}|{_dump?.Stamp.Ticks}|{zone}|{_rev}|{RootBorder.Visibility}";
        if (sig == _cardsSig) return;
        _cardsSig = sig;
        CardsHost.Children.Clear();
        _cardTexts.Clear();
        foreach (var q in quests)
        {
            if (PrefarmCard(q, rows, zone) is { } pf) CardsHost.Children.Add(pf);
            CardsHost.Children.Add(ProgressCard(q, rows));
        }
    }

    private TextBlock Say(string text, Brush fg, double size, FontWeight? weight = null, Thickness? margin = null)
    {
        _cardTexts.Add(text);
        return new TextBlock { Text = text, Foreground = fg, FontSize = size, FontWeight = weight ?? FontWeights.Normal, Margin = margin ?? default, TextWrapping = TextWrapping.Wrap };
    }

    private (Border Card, StackPanel Body) CardShell(string kind, string quest, string count, double share, Brush barInk, double ahead = 0)
    {
        var body = new StackPanel();
        var label = new TextBlock { FontSize = 9.5, FontWeight = FontWeights.Bold };
        label.Inlines.Add(new System.Windows.Documents.Run(kind) { Foreground = Gold });
        label.Inlines.Add(new System.Windows.Documents.Run(" · TRACKED") { Foreground = HintFg });
        body.Children.Add(label);
        var head = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
        var right = Say(count, Sub, 11);
        right.VerticalAlignment = VerticalAlignment.Bottom;
        DockPanel.SetDock(right, Dock.Right);
        head.Children.Add(right);
        _cardTexts.Add(kind + " " + quest);
        head.Children.Add(new TextBlock { Text = quest, Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        body.Children.Add(head);
        var bar = new Grid { Height = 4, Margin = new Thickness(0, 6, 0, 4) };
        // Done in the card's ink, then (PROGRESS) what is gathered ahead in gold, then the empty track.
        double s = Math.Clamp(share, 0, 1), a = Math.Clamp(ahead, 0, 1 - s);
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(s, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(a, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - s - a, GridUnitType.Star) });
        var track = new Border { Background = Track, CornerRadius = new CornerRadius(2) };
        Grid.SetColumnSpan(track, 3);
        bar.Children.Add(track);
        if (s > 0) bar.Children.Add(new Border { Background = barInk, CornerRadius = new CornerRadius(2), MinWidth = 3 });
        if (a > 0) { var ab = new Border { Background = GoldLine, CornerRadius = new CornerRadius(2), MinWidth = 3 }; Grid.SetColumn(ab, 1); bar.Children.Add(ab); }
        body.Children.Add(bar);
        var card = new Border
        {
            Background = CardBg, BorderBrush = CardLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(11, 9, 12, 10), Width = 330, HorizontalAlignment = HorizontalAlignment.Left, Child = body,
            Margin = new Thickness(0, CardsHost.Children.Count > 0 || RootBorder.Visibility == Visibility.Visible ? 8 : 0, 0, 0),
        };
        return (card, body);
    }

    /// <summary>PREFARM: only what is still to get, by zone, the zone you stand in first — the Quests
    /// window's own check (the dump, plus what the log saw looted, destroyed or handed in since).</summary>
    private Border? PrefarmCard(QuestLines.Quest q, List<InventoryStore.CarryRow>? dumpRows, string zone)
    {
        bool Done(QuestLines.Step s) => _lines!.IsDone(q, s);
        var items = QuestPrefarm.Items(q, Done).Where(i => !i.Optional && i.Later.Length == 0).ToList();
        if (items.Count == 0) return null;
        var rows = QuestPrefarm.Check(q, items, dumpRows ?? new List<InventoryStore.CarryRow>(), Done,
            _lines!.HeldSince(_dump?.Stamp ?? DateTime.MinValue));
        int inHand = rows.Count(r => r.InHand);
        var left = rows.Where(r => !r.InHand).ToList();
        static string ZoneOf(QuestPrefarm.Item i) => i.Zone.Length > 0 ? i.Zone : "Anywhere";
        var (card, body) = CardShell("PREFARM", q.Name, $"{inHand} / {rows.Count}", rows.Count == 0 ? 0 : (double)inHand / rows.Count, left.Count == 0 ? Green : Gold);

        var sum = new TextBlock { FontSize = 11, Foreground = Sub, TextWrapping = TextWrapping.Wrap };
        int zones = left.Select(r => ZoneOf(r.Item)).Distinct().Count();
        string lead = left.Count == 0 ? "Everything in hand" : $"{inHand} in hand", tail = left.Count == 0 ? " · nothing left to gather" : $" · {left.Count} to get in {zones} zone{(zones == 1 ? "" : "s")}";
        sum.Inlines.Add(new System.Windows.Documents.Run(lead) { Foreground = Green, FontWeight = FontWeights.SemiBold });
        sum.Inlines.Add(new System.Windows.Documents.Run(tail));
        _cardTexts.Add(lead + tail);
        body.Children.Add(sum);

        string here = ZoneHead(zone);
        bool Here(string z) => here.Length > 0 && ZoneHead(z).Equals(here, StringComparison.OrdinalIgnoreCase);
        int shown = 0;
        foreach (var g in left.GroupBy(r => ZoneOf(r.Item)).OrderByDescending(g => Here(g.Key)))
        {
            if (shown >= MaxPrefarmRows) break;
            bool isHere = Here(g.Key);
            var zh = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 1) };
            zh.Children.Add(Say(g.Key.ToUpperInvariant(), isHere ? Gold : Teal, 10, FontWeights.Bold));
            if (isHere)
            {
                _cardTexts.Add("YOU ARE HERE");
                zh.Children.Add(new Border
                {
                    BorderBrush = GoldLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = "YOU ARE HERE", Foreground = Gold, FontSize = 9, FontWeight = FontWeights.Bold },
                });
            }
            body.Children.Add(zh);
            foreach (var r in g)
            {
                if (shown++ >= MaxPrefarmRows) break;
                var line = new DockPanel { Margin = new Thickness(8, 0, 0, 0) };
                line.Children.Add(new Border { Width = 10, Height = 10, BorderBrush = BoxLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 3, 6, 0), VerticalAlignment = VerticalAlignment.Top });
                string name = (r.Item.Need > 1 ? $"×{r.Item.Need} " : "") + r.Item.Name + (r.Have > 0 ? $"  {r.Have} of {r.Item.Need}" : "");
                line.Children.Add(Say(name, Ink, 12));
                body.Children.Add(line);
                string from = r.Item.From + (r.Item.Detail.Length > 0 ? " · " + r.Item.Detail : "");
                if (from.Length > 0) body.Children.Add(Say(from, From, 10.5, null, new Thickness(24, 0, 0, 2)));
            }
        }
        if (left.Count > shown && shown > 0)
            body.Children.Add(Say($"+{left.Count - shown} more — see the Quests window", Faint, 10.5, null, new Thickness(8, 4, 0, 0)));

        if (left.Count > 0)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var foot = _dump is { } d
                ? Say($"Dump of {d.Stamp.ToString("d MMM, HH:mm", inv)} · {d.In} of {d.Of} storages", d.In < d.Of ? Amber : Faint, 10.5)
                : Say("No inventory dump — type /outputfile inventory", Amber, 10.5);
            body.Children.Add(new Border { BorderBrush = Rule, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 5, 0, 0), Margin = new Thickness(0, 8, 0, 0), Child = foot });
        }
        return card;
    }

    /// <summary>PROGRESS: steps done, the part you are in, UP NEXT with who and where, the two steps after it.</summary>
    private Border ProgressCard(QuestLines.Quest q, List<InventoryStore.CarryRow>? dumpRows)
    {
        int done = _lines!.DoneCount(q), of = _lines.RequiredCount(q);
        // What is gathered ahead is not what comes next: UP NEXT skips a farm step whose drop you hold.
        bool Done(QuestLines.Step s) => _lines!.IsDone(q, s);
        var since = _lines.HeldSince(_dump?.Stamp ?? DateTime.MinValue);
        var gathered = QuestPrefarm.Gathered(q, QuestPrefarm.Check(q, QuestPrefarm.Items(q, Done), dumpRows ?? new List<InventoryStore.CarryRow>(), Done,
            since), Done);
        int ahead = q.Steps.Count(s => !s.Optional && gathered.Contains(s));
        // What you hold counts as done, like in the Quests window (owner, 2 Jan); the gold stretch of the bar is that share.
        var (card, body) = CardShell("PROGRESS", q.Name, $"{done + ahead} / {of} steps", of == 0 ? 0 : (double)done / of, Green, of == 0 ? 0 : (double)ahead / of);
        if (ahead > 0) body.Children.Add(Say($"{ahead} of them counted from what you hold", Gold, 10.5));
        var open = q.Steps.Where(s => !s.Optional && !Done(s) && !gathered.Contains(s)).Take(3).ToList();
        if (open.Count == 0) return card;
        var next = open[0];
        var parts = q.Steps.Select(s => s.Part).Where(p => p.Length > 0).Distinct().ToList();
        if (next.Part.Length > 0 && parts.Count > 1)
        {
            var inPart = q.Steps.Where(s => s.Part == next.Part && !s.Optional).ToList();
            var pt = new TextBlock { FontSize = 10.5, Foreground = Sub, TextWrapping = TextWrapping.Wrap };
            string a = $"Part {parts.IndexOf(next.Part) + 1} of {parts.Count} · ", c = $" · {inPart.Count(s => _lines.IsDone(q, s))} / {inPart.Count}";
            pt.Inlines.Add(new System.Windows.Documents.Run(a));
            pt.Inlines.Add(new System.Windows.Documents.Run(next.Part) { Foreground = Gold, FontWeight = FontWeights.SemiBold });
            pt.Inlines.Add(new System.Windows.Documents.Run(c));
            _cardTexts.Add(a + next.Part + c);
            body.Children.Add(pt);
        }
        static string Who(QuestLines.Step s)
        {
            string who = s.KillNames.Any() ? string.Join(" / ", s.KillNames) : string.Join(" / ", s.NpcNames.Where(n => n.Length > 0));
            return who.Length > 0 && s.Zone.Length > 0 ? who + " · " + s.Zone : who + s.Zone;
        }
        var box = new StackPanel();
        box.Children.Add(Say("UP NEXT", Green, 9.5, FontWeights.Bold));
        box.Children.Add(Say(next.Title, Brushes.White, 12, FontWeights.SemiBold, new Thickness(0, 1, 0, 0)));
        if (Who(next).Length > 0) box.Children.Add(Say(Who(next), Sub, 10.5));
        // What the step takes, an item a line (owner, 2 Jan: "list the items needed for the turn in"): ticked green when the
        // dump and the loot since hold enough of it, a plain box when not — no dump, no verdict.
        foreach (var need in next.Handin.Concat(next.Bring))
        {
            string k = QuestLines.Key(need.Name);
            int have = (dumpRows?.Where(r => QuestLines.Key(r.Name) == k).Sum(r => Math.Max(1, r.Count)) ?? 0) + (since.TryGetValue(k, out var hs) ? hs.N : 0);
            bool known = dumpRows is not null, ok = known && have >= Math.Max(1, need.Count);
            string label = (need.Count > 1 ? need.Count + " × " : "") + need.Name + (known && !ok && need.Count > 1 ? $"  ({Math.Max(0, have)} of {need.Count})" : "");
            box.Children.Add(Say((ok ? "✓ " : known ? "☐ " : "· ") + label, ok ? Green : Ink, 11, null, new Thickness(0, 2, 0, 0)));
        }
        body.Children.Add(new Border { BorderBrush = GreenLine, BorderThickness = new Thickness(1), Background = NextBg, CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 5, 8, 6), Margin = new Thickness(0, 7, 0, 0), Child = box });
        foreach (var s in open.Skip(1))
        {
            var then = new TextBlock { FontSize = 11, Foreground = From, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 3, 0, 0) };
            then.Inlines.Add(new System.Windows.Documents.Run("then ") { Foreground = Faint });
            string t = s.Title + (s.Zone.Length > 0 && !s.Title.Contains(ZoneHead(s.Zone), StringComparison.OrdinalIgnoreCase) ? " · " + s.Zone : "");
            then.Inlines.Add(new System.Windows.Documents.Run(t));
            _cardTexts.Add("then " + t);
            body.Children.Add(then);
        }
        return card;
    }

    private void BuildContextMenu()
    {
        var menu = new ContextMenu();
        var completed = new MenuItem
        {
            Header = "Show items for completed quests",
            IsCheckable = true,
            IsChecked = _helper.ShowCompleted,
        };
        completed.Click += (_, _) =>
        {
            _helper.ShowCompleted = completed.IsChecked;
            ShowCompletedChanged?.Invoke(completed.IsChecked);
            Refresh();
        };
        menu.Items.Add(completed);
        var open = new MenuItem { Header = "Open Sky quests…" };
        open.Click += (_, _) => OpenSkyRequested?.Invoke();
        menu.Items.Add(open);
        if (!_cardsMode) RootBorder.ContextMenu = menu;
    }

    private void ApplyClickThrough()
    {
        // Stays clickable while unlocked (drag + right-click); locked = click-through.
        if (_hwnd != nint.Zero)
            NativeMethods.SetClickThrough(_hwnd, _locked);
    }

    private void ApplyLockVisual()
    {
        // The card look stays in both states — the content must read in game;
        // unlocked only adds the drag handle (and right-click config).
        Header.Visibility = _locked ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Header_DragMove(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && !_locked)
            DragMove();
    }

    private static Brush Freeze(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
