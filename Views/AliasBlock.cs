using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using EQLOverlay.Services;

namespace EQLOverlay.Views;

/// <summary>
/// The Manager's General page → "Character" (26 Dec, mock agreed): the main name in gold, its
/// aliases as chips (✕ removes, a green dot on the one being followed), and "＋ Add a name" —
/// which unfolds a box to type in and the names the log folder holds a log for on the same
/// server. Every change applies AT ONCE (<see cref="CharacterProfile"/> saves itself); the
/// page's Save button has nothing to do with it. No stock controls but the themed text box.
/// </summary>
public sealed class AliasBlock : StackPanel
{
    private static Brush F(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
    private static readonly Brush Edge = F("#3A4560"), ChipBg = F("#161C29"), Ink = F("#DCE6F5"), Dim = F("#7F93AD"), Faint = F("#5C6B82"),
        Gold = F("#FFD54F"), GoldDim = F("#B79A4A"), GoldBg = F("#2A2413"), GoldEdge = F("#8A6F2A"), Blue = F("#4FC3F7"), BlueEdge = F("#2E5576"),
        BlueBg = F("#16283E"), Green = F("#66BB6A"), DropBg = F("#141A24"), Amber = F("#FFB74D"), AmberEdge = F("#7A5A2A"), NoteInk = F("#8FA6C4");

    private readonly Func<string?> _logPath;
    private readonly StackPanel _body = new();
    private bool _open;
    private CharacterProfile? _hooked;

    public AliasBlock(Func<string?> logPath)
    {
        _logPath = logPath;
        var title = new TextBlock { Text = "Character" };
        title.SetResourceReference(StyleProperty, "SectionTitle");
        var hint = new TextBlock { Text = "One character can play under several names, and each name writes its own log and its own /outputfile dumps. Names listed here are read as one character." };
        hint.SetResourceReference(StyleProperty, "Hint");
        Children.Add(title);
        Children.Add(hint);
        Children.Add(_body);
        Loaded += (_, _) => { Hook(); Rebuild(); };
        Unloaded += (_, _) => { if (_hooked is not null) _hooked.Changed -= Rebuild; _hooked = null; };
    }

    private void Hook()
    {
        if (ReferenceEquals(_hooked, CharacterProfile.Current)) return;
        if (_hooked is not null) _hooked.Changed -= Rebuild;
        _hooked = CharacterProfile.Current;
        _hooked.Changed += Rebuild;
    }

    /// <summary>Unfold the add box (the render page and the checks).</summary>
    public void OpenAdd() { _open = true; Rebuild(); }
    public IReadOnlyList<string> ChipsForTest { get; private set; } = Array.Empty<string>();
    public IReadOnlyList<string> OffersForTest { get; private set; } = Array.Empty<string>();

    public void Rebuild()
    {
        Hook();
        var p = CharacterProfile.Current;
        string followed = _logPath() ?? "";
        var (fName, fServer) = CharacterProfile.Parse(followed);
        if (followed.Length > 0) p.EnsureMain(followed);
        string server = p.Server.Length > 0 ? p.Server : fServer;
        var logs = CharacterProfile.Candidates(followed.Length > 0 ? System.IO.Path.GetDirectoryName(followed) ?? "" : "");
        _body.Children.Clear();
        var chips = new List<string>();

        if (p.MainName.Length == 0)
        {
            _body.Children.Add(new TextBlock { Text = "No log is being followed yet — the first one names the character.", Foreground = Faint, FontSize = 11.5, Margin = new Thickness(0, 10, 0, 0) });
            ChipsForTest = chips; OffersForTest = Array.Empty<string>();
            return;
        }

        _body.Children.Add(Line("Main name", new UIElement[] { Chip(p.MainName, server, main: true, dot: false, null) }));
        chips.Add(p.MainName);

        var row = new List<UIElement>();
        foreach (string a in p.Aliases)
        {
            bool live = fName.Length > 0 && string.Equals(a, fName, StringComparison.OrdinalIgnoreCase);
            var log = logs.FirstOrDefault(c => string.Equals(c.Name, a, StringComparison.OrdinalIgnoreCase) && string.Equals(c.Server, server, StringComparison.OrdinalIgnoreCase));
            string small = live ? "following now" : log is not null ? $"last played {log.LastWrite:d MMM}" : "no log yet";
            string name = a;
            row.Add(Chip(a, small, main: false, dot: live, () => CharacterProfile.Current.Remove(name)));
            chips.Add(a);
        }
        row.Add(AddChip());
        _body.Children.Add(Line("Also known as", row));
        ChipsForTest = chips;

        OffersForTest = Array.Empty<string>();
        if (_open) _body.Children.Add(Drop(p, logs, server));

        var note = new TextBlock { FontSize = 11, Foreground = Faint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
        note.Inlines.Add(new System.Windows.Documents.Run("What a listed name shares: ") { Foreground = NoteInk, FontWeight = FontWeights.SemiBold });
        note.Inlines.Add(new System.Windows.Documents.Run("reparse and rebuild replay every name's log · the newest inventory, achievements and faction dump of any name is used · reincarnation plan, BiS priorities and tool picks stay with the main name. A change here applies at once."));
        _body.Children.Add(note);
    }

    private static FrameworkElement Line(string label, IEnumerable<UIElement> items)
    {
        var g = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.Children.Add(new TextBlock { Text = label, Foreground = Dim, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center });
        var wrap = new WrapPanel();
        foreach (var i in items) wrap.Children.Add(i);
        Grid.SetColumn(wrap, 1);
        g.Children.Add(wrap);
        return g;
    }

    private static Border Chip(string name, string small, bool main, bool dot, Action? remove)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        if (dot) sp.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = Green, Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(new TextBlock { Text = name, FontSize = 12.5, Foreground = main ? Gold : Ink, FontWeight = main ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center });
        if (small.Length > 0)
            sp.Children.Add(new TextBlock { Text = small, FontSize = 10.5, Foreground = main ? GoldDim : Dim, Margin = new Thickness(7, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        if (remove is not null)
        {
            var x = new TextBlock { Text = "✕", FontSize = 10.5, Foreground = Dim, Margin = new Thickness(9, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, ToolTip = $"{name} is another character after all" };
            x.MouseEnter += (_, _) => x.Foreground = Ink;
            x.MouseLeave += (_, _) => x.Foreground = Dim;
            x.MouseLeftButtonUp += (_, e) => { e.Handled = true; remove(); };
            sp.Children.Add(x);
        }
        return new Border
        {
            CornerRadius = new CornerRadius(14), Padding = new Thickness(11, 4, 11, 5), Margin = new Thickness(0, 0, 8, 4),
            BorderThickness = new Thickness(1), BorderBrush = main ? GoldEdge : Edge, Background = main ? GoldBg : ChipBg, Child = sp,
        };
    }

    private Border AddChip()
    {
        var b = new Border
        {
            CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 4, 12, 5), Margin = new Thickness(0, 0, 8, 4),
            BorderThickness = new Thickness(1), BorderBrush = BlueEdge, Background = _open ? BlueBg : Brushes.Transparent, Cursor = Cursors.Hand,
            Child = new TextBlock { Text = _open ? "－  Close" : "＋  Add a name", FontSize = 12.5, Foreground = Blue },
        };
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; _open = !_open; Rebuild(); };
        return b;
    }

    private FrameworkElement Drop(CharacterProfile p, List<CharacterProfile.Candidate> logs, string server)
    {
        var sp = new StackPanel();
        var box = new TextBox { FontSize = 12.5, Margin = new Thickness(0, 0, 0, 2), ToolTip = "Type a name and press Enter" };
        var typed = new Grid();
        typed.ColumnDefinitions.Add(new ColumnDefinition());
        typed.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        typed.Children.Add(box);
        var go = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 3, 12, 4), Margin = new Thickness(8, 0, 0, 2), BorderThickness = new Thickness(1), BorderBrush = BlueEdge, Background = BlueBg, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = "Add", FontSize = 12, Foreground = Blue } };
        Grid.SetColumn(go, 1);
        typed.Children.Add(go);
        var err = new TextBlock { FontSize = 10.5, Foreground = Amber, Visibility = Visibility.Collapsed, Margin = new Thickness(2, 2, 0, 0) };
        void AddTyped()
        {
            string t = box.Text.Trim();
            if (t.Length == 0) return;
            if (CharacterProfile.Current.Add(t)) return; // Changed rebuilds the block
            err.Text = CharacterProfile.Current.IsMine(t) ? $"{t} is already listed." : "A name is letters only, no spaces.";
            err.Visibility = Visibility.Visible;
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; AddTyped(); } };
        go.MouseLeftButtonUp += (_, e) => { e.Handled = true; AddTyped(); };
        sp.Children.Add(new TextBlock { Text = "TYPE A NAME, OR PICK ONE BELOW", FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Faint, Margin = new Thickness(2, 0, 0, 4) });
        sp.Children.Add(typed);
        sp.Children.Add(err);

        var here = logs.Where(c => string.Equals(c.Server, server, StringComparison.OrdinalIgnoreCase) && !p.IsMine(c.Name)).ToList();
        var elsewhere = logs.Where(c => !string.Equals(c.Server, server, StringComparison.OrdinalIgnoreCase)).ToList();
        OffersForTest = here.Select(c => c.Name).ToList();
        if (here.Count > 0)
        {
            sp.Children.Add(Head($"FOUND IN YOUR LOG FOLDER · {server.ToUpperInvariant()}"));
            foreach (var c in here) sp.Children.Add(Option(c, pickable: true));
        }
        else
            sp.Children.Add(new TextBlock { Text = "No other names have a log on this server yet.", FontSize = 11, Foreground = Faint, Margin = new Thickness(2, 8, 0, 2) });
        if (elsewhere.Count > 0)
        {
            sp.Children.Add(Head("OTHER SERVERS — CANNOT BE THE SAME CHARACTER"));
            foreach (var c in elsewhere) sp.Children.Add(Option(c, pickable: false));
        }
        return new Border
        {
            Margin = new Thickness(92, 2, 0, 0), Padding = new Thickness(8), CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1), BorderBrush = Edge, Background = DropBg, Child = sp,
        };
    }

    private static TextBlock Head(string text) =>
        new() { Text = text, FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Faint, Margin = new Thickness(2, 10, 0, 3) };

    private static Border Option(CharacterProfile.Candidate c, bool pickable)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new TextBlock { Text = c.Name, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = pickable ? Brushes.White : Faint, VerticalAlignment = VerticalAlignment.Center });
        var file = new TextBlock { Text = $"{System.IO.Path.GetFileName(c.Path)} · {Size(c.Bytes)}", FontSize = 10.5, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(file, 1);
        g.Children.Add(file);
        FrameworkElement right = pickable
            ? new TextBlock { Text = $"last line {c.LastWrite:d MMM}", FontSize = 10.5, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) }
            : new Border { BorderThickness = new Thickness(1), BorderBrush = AmberEdge, CornerRadius = new CornerRadius(3), Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = "OTHER SERVER", FontSize = 9, FontWeight = FontWeights.Bold, Foreground = Amber } };
        Grid.SetColumn(right, 2);
        g.Children.Add(right);
        var b = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 5, 8, 6), Background = Brushes.Transparent, Child = g };
        if (pickable)
        {
            b.Cursor = Cursors.Hand;
            b.MouseEnter += (_, _) => b.Background = BlueBg;
            b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
            string name = c.Name;
            b.MouseLeftButtonUp += (_, e) => { e.Handled = true; CharacterProfile.Current.Add(name); };
        }
        return b;
    }

    private static string Size(long bytes) =>
        bytes >= 1_000_000 ? $"{bytes / 1_000_000.0:0} MB" : bytes >= 1_000 ? $"{bytes / 1_000.0:0} KB" : $"{bytes} B";
}
