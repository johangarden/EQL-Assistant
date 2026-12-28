using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using EQLOverlay.Interop;
using EQLOverlay.Services;

namespace EQLOverlay.Views;

/// <summary>
/// The Dungeon Crawl reward card (owner, 28 Dec — mock agreed): everything the Reward Chest
/// held, by what became of it — upgraded · motes &amp; currency · kept · tradeskill depot · sold —
/// under the zone, the time and two pills (reward XP, the instance charge refunded or not).
/// Top-centre of the primary screen like the level-up card, never takes focus; fades after a
/// while, a click pins it, "Got it" closes. A long sold list shows its five best and folds the rest.
/// </summary>
public partial class DungeonCrawlWindow : Window
{
    private static readonly Brush Text = Freeze("#E6ECF5");
    private static readonly Brush Dim = Freeze("#9FB4D0");
    private static readonly Brush Dimmer = Freeze("#7F93AD");
    private static readonly Brush Faint = Freeze("#5C6B82");
    private static readonly Brush Line = Freeze("#2A3347");
    private static readonly Brush Gold = Freeze("#E8C15A");
    private static readonly Brush GoldLine = Freeze("#7A6A2A");
    private static readonly Brush Green = Freeze("#8FD9A0");
    private static readonly Brush GreenLine = Freeze("#2E6B3C");
    private static readonly Brush Amber = Freeze("#FFB074");
    private static readonly Brush AmberLine = Freeze("#7A5A2A");
    private static readonly Brush Blue = Freeze("#7FC4F0");
    private static readonly TimeSpan Linger = TimeSpan.FromSeconds(90);
    /// <summary>A sold list this long or shorter is one wrapping line; a longer one shows its best five.</summary>
    private const int SoldInline = 4;
    private const int SoldTop = 5;

    private readonly DispatcherTimer _fade;
    private bool _pinned;
    private bool _soldOpen;
    private DungeonCrawl.Chest? _chest;

    /// <summary>Selftest: the card as painted, one string per line — "UPGRADED|1 item", "Cracked Femur +4 → Cracked Femur +9" …</summary>
    public List<string> LinesForTest { get; } = new();
    public List<string> FactsForTest { get; } = new();
    public string SubForTest => SubText.Text;

    public DungeonCrawlWindow()
    {
        InitializeComponent();
        Title = "EQL Assistant — Dungeon Crawl reward";
        _fade = new DispatcherTimer { Interval = Linger };
        _fade.Tick += (_, _) => { _fade.Stop(); if (!_pinned) Close(); };
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.SetClickThrough(hwnd, false); // interactive, never steals focus from the game
        };
        Loaded += (_, _) =>
        {
            Left = (SystemParameters.PrimaryScreenWidth - ActualWidth) / 2;
            Top = 90;
            _fade.Start();
        };
        Closed += (_, _) => _fade.Stop(); // panel law: timers die with the window
    }

    public void Show(DungeonCrawl.Chest chest)
    {
        _chest = chest;
        _soldOpen = false;
        Paint();
        if (!IsVisible) base.Show();
        else { _fade.Stop(); _fade.Start(); }
    }

    /// <summary>Selftest / the fold line: unfold the whole sold list.</summary>
    public void OpenSold() { _soldOpen = true; Paint(); }

    private void Paint()
    {
        if (_chest is not { } c) return;
        int pieces = c.PieceCount;
        SubText.Text = string.Join(" · ", new[]
        {
            c.Zone, c.When.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            pieces == 0 ? "the Reward Chest was empty" : $"{pieces} item{(pieces == 1 ? "" : "s")} from the Reward Chest",
        }.Where(s => s.Length > 0));

        Facts.Children.Clear();
        FactsForTest.Clear();
        if (c.RewardXp) Fact("REWARD XP", Green, GreenLine);
        if (c.Refund == true) Fact("INSTANCE CHARGE REFUNDED", Green, GreenLine);
        else if (c.Refund == false) Fact("NO REFUND — OPPONENTS TOO LOW", Amber, AmberLine);
        Facts.Visibility = Facts.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        Rows.Children.Clear();
        LinesForTest.Clear();
        bool first = true;

        var up = c.Of(DungeonCrawl.Kind.Upgraded);
        if (up.Count > 0)
        {
            Section("UPGRADED", Green, Count(c.Pieces(DungeonCrawl.Kind.Upgraded), "item"), ref first);
            foreach (var i in up)
            {
                var tb = RowText();
                if (i.Count > 1) tb.Inlines.Add(new Run($"{i.Count}×  ") { Foreground = Dim, FontSize = 11 });
                AddTiered(tb, i.Name);
                tb.Inlines.Add(new Run("  →  ") { Foreground = Faint });
                AddTiered(tb, i.Result);
                Rows.Children.Add(tb);
                LinesForTest.Add((i.Count > 1 ? $"{i.Count}× " : "") + $"{i.Name} → {i.Result}");
            }
        }

        var cur = c.Of(DungeonCrawl.Kind.Currency);
        if (cur.Count > 0)
        {
            Section("MOTES & CURRENCY", Gold, Count(c.Pieces(DungeonCrawl.Kind.Currency), "piece"), ref first);
            // Fragments first, then the higher rank: the chest's best currency leads.
            foreach (var i in cur.OrderByDescending(i => MoteFarm.IsFragment(i.Name)).ThenByDescending(i => MoteFarm.GradeOf(i.Name)).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase))
            {
                var tb = Counted(i);
                bool frag = MoteFarm.IsFragment(i.Name);
                if (frag) tb.Inlines.Add(new InlineUIContainer(Pill("FRAGMENT", Gold, GoldLine, 9)) { BaselineAlignment = BaselineAlignment.Center });
                Rows.Children.Add(tb);
                LinesForTest.Add($"{i.Count}× {i.Name}" + (frag ? " [FRAGMENT]" : ""));
            }
        }

        var kept = c.Of(DungeonCrawl.Kind.Kept);
        if (kept.Count > 0)
        {
            Section("KEPT", Blue, "to your bags", ref first);
            foreach (var i in kept) { Rows.Children.Add(Counted(i)); LinesForTest.Add($"{i.Count}× {i.Name}"); }
        }

        var depot = c.Of(DungeonCrawl.Kind.Depot);
        if (depot.Count > 0)
        {
            Section("TRADESKILL DEPOT", Dim, Count(c.Pieces(DungeonCrawl.Kind.Depot), "item"), ref first);
            foreach (var i in depot) { Rows.Children.Add(Counted(i)); LinesForTest.Add($"{i.Count}× {i.Name}"); }
        }

        var sold = c.Of(DungeonCrawl.Kind.Sold);
        if (sold.Count > 0)
        {
            Section("SOLD", Dimmer, Count(c.Pieces(DungeonCrawl.Kind.Sold), "item") + " · " + Coins(c.SoldCopper), ref first);
            if (sold.Count <= SoldInline)
            {
                var tb = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Foreground = Dim };
                for (int k = 0; k < sold.Count; k++)
                {
                    tb.Inlines.Add(new Run(SoldName(sold[k])));
                    tb.Inlines.Add(new Run(" " + Coins(sold[k].Copper) + (k < sold.Count - 1 ? "  ·  " : "")) { Foreground = Faint });
                }
                Rows.Children.Add(tb);
                LinesForTest.Add(string.Join(" · ", sold.Select(i => $"{SoldName(i)} {Coins(i.Copper)}")));
            }
            else
            {
                var shown = _soldOpen ? sold : sold.Take(SoldTop).ToList();
                foreach (var i in shown)
                {
                    var row = new DockPanel { Margin = new Thickness(0, 0, 0, 3) };
                    var price = new TextBlock { Text = Coins(i.Copper), FontSize = 11, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                    DockPanel.SetDock(price, Dock.Right);
                    row.Children.Add(price);
                    var name = new TextBlock { FontSize = 12.5, Foreground = Text, TextTrimming = TextTrimming.CharacterEllipsis };
                    name.Inlines.Add(new Run(i.Name));
                    if (i.Count > 1) name.Inlines.Add(new Run($"  ×{i.Count}") { Foreground = Dimmer, FontSize = 11 });
                    row.Children.Add(name);
                    Rows.Children.Add(row);
                    LinesForTest.Add($"{SoldName(i)} {Coins(i.Copper)}");
                }
                if (!_soldOpen)
                {
                    var rest = sold.Skip(SoldTop).ToList();
                    string text = $"▸ {rest.Count} more for {Coins(rest.Sum(i => i.Copper))}";
                    var fold = new TextBlock { Text = text, FontSize = 11, Foreground = Dimmer, Cursor = Cursors.Hand, Margin = new Thickness(0, 1, 0, 0), ToolTip = "Show every sale" };
                    fold.MouseLeftButtonDown += (_, e) => { e.Handled = true; OpenSold(); };
                    Rows.Children.Add(fold);
                    LinesForTest.Add(text);
                }
            }
        }

        FootText.Text = _pinned ? "Pinned — Got it closes it." : "Fades on its own; click it to keep it. The loot history has the rest of the run.";
    }

    private static string Count(int n, string noun) => $"{n} {noun}{(n == 1 ? "" : "s")}";
    private static string Coins(long copper) => copper <= 0 ? "free" : LootTracker.FormatCoins(copper);
    private static string SoldName(DungeonCrawl.Item i) => i.Name + (i.Count > 1 ? $" ×{i.Count}" : "");

    private void Fact(string text, Brush fg, Brush line)
    {
        var p = Pill(text, fg, line, 10);
        p.Margin = new Thickness(0, 0, 6, 0);
        Facts.Children.Add(p);
        FactsForTest.Add(text);
    }

    private void Section(string title, Brush fg, string right, ref bool first)
    {
        var dock = new DockPanel { Margin = new Thickness(0, first ? 0 : 7, 0, 4) };
        var r = new TextBlock { Text = right, FontSize = 10.5, Foreground = Dim, VerticalAlignment = VerticalAlignment.Bottom };
        DockPanel.SetDock(r, Dock.Right);
        dock.Children.Add(r);
        dock.Children.Add(new TextBlock { Text = title, FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = fg, VerticalAlignment = VerticalAlignment.Bottom });
        if (first) Rows.Children.Add(dock);
        else Rows.Children.Add(new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 5, 0, 0), Child = dock });
        first = false;
        LinesForTest.Add(title + "|" + right);
    }

    private static TextBlock RowText() => new() { FontSize = 12.5, Foreground = Text, Margin = new Thickness(0, 0, 0, 3), TextWrapping = TextWrapping.Wrap };

    private static TextBlock Counted(DungeonCrawl.Item i)
    {
        var tb = RowText();
        tb.Inlines.Add(new Run($"{i.Count}×  ") { Foreground = Dim, FontSize = 11 });
        AddTiered(tb, i.Name);
        return tb;
    }

    /// <summary>"Cracked Femur +4" → the name and a green +4 pill.</summary>
    private static void AddTiered(TextBlock tb, string name)
    {
        var (bare, tier) = DungeonCrawl.SplitTier(name);
        tb.Inlines.Add(new Run(bare));
        if (tier >= 0) tb.Inlines.Add(new InlineUIContainer(Pill("+" + tier, Green, GreenLine, 10)) { BaselineAlignment = BaselineAlignment.Center });
    }

    private static Border Pill(string text, Brush fg, Brush line, double size) => new()
    {
        BorderBrush = line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
        Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = size, FontWeight = FontWeights.Bold, Foreground = fg },
    };

    private void Card_Click(object sender, MouseButtonEventArgs e)
    {
        _pinned = true;
        RootBorder.BorderBrush = Dim; // pinned: the gold edge relaxes
        FootText.Text = "Pinned — Got it closes it.";
    }

    private void Close_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Close();
    }

    private static Brush Freeze(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
