using System.Globalization;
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
/// The inventory dump card (owner, 31 Dec — mock agreed): "/outputfile inventory" just wrote a dump,
/// and the game writes a storage only while its window is open — so the card says which of the seven
/// storages this dump holds (with its item count) and which it does not (with when a dump last held
/// it). Top-centre like the Dungeon Crawl card, never takes focus; fades after a while, a click pins
/// it, "Got it" closes.
/// </summary>
public partial class DumpCardWindow : Window
{
    private static readonly Brush Text = Freeze("#D7DDE8");
    private static readonly Brush Dim = Freeze("#7D8798");
    private static readonly Brush Foot = Freeze("#8A94A6");
    private static readonly Brush Green = Freeze("#6FDC8C");
    private static readonly Brush Amber = Freeze("#FFB454");
    private static readonly Brush AmberDim = Freeze("#C9964A");
    private static readonly Brush Edge = Freeze("#2A3344");
    private static readonly TimeSpan Linger = TimeSpan.FromSeconds(45);

    private readonly DispatcherTimer _fade;
    private bool _pinned;

    /// <summary>Selftest: the card as painted — "5 of 7 storages updated|412 items", "✓ Worn|23 items", "✗ Depot|not in this dump · last seen 27 Dec, 21:10", the foot.</summary>
    public List<string> LinesForTest { get; } = new();

    public DumpCardWindow()
    {
        InitializeComponent();
        Title = "EQL Assistant — inventory dump";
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

    public void Show(InventoryStore.DumpCard card)
    {
        Paint(card);
        if (!IsVisible) base.Show();
        else { _fade.Stop(); _fade.Start(); }
    }

    private void Paint(InventoryStore.DumpCard c)
    {
        var inv = CultureInfo.InvariantCulture;
        WhenText.Text = string.Join(" · ", new[] { c.Name, c.When.ToString("HH:mm", inv) }.Where(s => s.Length > 0));
        int have = c.Rows.Count(r => r.In), total = c.Rows.Count, items = c.Rows.Sum(r => r.Items);
        bool full = have == total;
        string ItemsOf(int n) => n.ToString("N0", inv) + (n == 1 ? " item" : " items");

        BigText.Inlines.Clear();
        BigText.Inlines.Add(new Run($"{have} of {total}") { Foreground = full ? Green : Amber, FontWeight = FontWeights.Bold });
        BigText.Inlines.Add(new Run(" storages updated"));
        BigText.Inlines.Add(new Run("   " + ItemsOf(items)) { Foreground = Foot, FontSize = 12.5, FontWeight = FontWeights.Normal });

        LinesForTest.Clear();
        LinesForTest.Add($"{have} of {total} storages updated|{ItemsOf(items)}");
        Rows.Children.Clear();
        foreach (var r in c.Rows)
        {
            string detail = r.In ? ItemsOf(r.Items)
                : "not in this dump · " + (r.LastSeen is { } seen ? "last seen " + seen.ToString("d MMM, HH:mm", inv) : "never seen");
            var g = new Grid { Margin = new Thickness(16, 4, 16, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new TextBlock { Text = r.In ? "✓" : "✗", Foreground = r.In ? Green : Amber, FontWeight = FontWeights.Bold, FontSize = 12.5 });
            var name = new TextBlock { Text = r.Label, Foreground = r.In ? Text : Amber, FontSize = 12.5 };
            Grid.SetColumn(name, 1);
            g.Children.Add(name);
            var d = new TextBlock { Text = detail, Foreground = r.In ? Dim : AmberDim, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(d, 2);
            g.Children.Add(d);
            Rows.Children.Add(g);
            LinesForTest.Add($"{(r.In ? "✓" : "✗")} {r.Label}|{detail}");
        }

        var missing = c.Rows.Where(r => !r.In).Select(r => "the " + r.Label).ToList();
        FootText.Inlines.Clear();
        if (full)
        {
            FootText.Foreground = Green;
            FootText.Inlines.Add(new Run("A full dump — quests, BiS and the finders now know everything you hold."));
        }
        else
        {
            FootText.Foreground = Foot;
            string list = missing.Count == 1 ? missing[0] : string.Join(", ", missing.Take(missing.Count - 1)) + " and " + missing[^1];
            FootText.Inlines.Add(new Run($"Open {list}, then "));
            FootText.Inlines.Add(new Run("/outputfile inventory") { Foreground = Text, FontFamily = new FontFamily("Consolas") });
            FootText.Inlines.Add(new Run(" again for a full check."));
        }
        LinesForTest.Add(new TextRange(FootText.ContentStart, FootText.ContentEnd).Text);
    }

    private void Card_Click(object sender, MouseButtonEventArgs e)
    {
        _pinned = true;
        RootBorder.BorderBrush = Edge;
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
