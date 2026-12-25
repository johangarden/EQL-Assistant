using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace EQLOverlay.Views;

/// <summary>
/// "New name: Grubnok — the same character as Thorrak?" (26 Dec): asked ONCE, the first time
/// the app follows a log under a name nobody has ruled on. Yes lists it as an alias, No is
/// remembered, "ask me later" asks again on the next start. A small card above the game —
/// never activated by itself, hand-drawn pills, gold frame like every notice that wants an answer.
/// </summary>
public sealed class AliasPromptWindow : Window
{
    public enum Answer { Alias, Other, Later }

    private static Brush F(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
    private static readonly Brush Bg = F("#141A24"), GoldEdge = F("#8A6F2A"), Gold = F("#FFD54F"), Body = F("#8FA6C4"), Edge = F("#3A4560"),
        Card = F("#1B2130"), Ink = F("#C9D4E3"), Dim = F("#7F93AD"), Go = F("#1E5FA8"), GoEdge = F("#2F7BD0"), GoHot = F("#2A70BF"), Hot = F("#232B40");

    private bool _answered;
    public string TitleForTest { get; }
    public string BodyForTest { get; }

    public AliasPromptWindow(string name, string mainName, string logFile, Action<Answer> onAnswer)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.Height;
        Width = 470;
        Title = "EQL Assistant — new name";
        FontFamily = new FontFamily("Segoe UI");
        TitleForTest = $"New name: {name}";
        BodyForTest = $"The game is now writing {logFile}. Is {name} the same character as {mainName}?";

        void Done(Answer a)
        {
            if (_answered) return;
            _answered = true;
            onAnswer(a);
            Close();
        }

        var buttons = new Grid();
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        var yes = Pill("Yes, an alias", Brushes.White, Go, GoEdge, GoHot, bold: true, () => Done(Answer.Alias));
        var no = Pill("No, another character", Ink, Card, Edge, Hot, bold: false, () => Done(Answer.Other));
        var later = Pill("ask me later", Dim, Brushes.Transparent, Brushes.Transparent, Hot, bold: false, () => Done(Answer.Later));
        no.Margin = new Thickness(8, 0, 0, 0);
        later.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(no, 1);
        Grid.SetColumn(later, 2);
        buttons.Children.Add(yes);
        buttons.Children.Add(no);
        buttons.Children.Add(later);

        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = TitleForTest, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Gold });
        sp.Children.Add(new TextBlock { Text = BodyForTest, FontSize = 11.5, Foreground = Body, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 10) });
        sp.Children.Add(buttons);
        Content = new Border
        {
            Background = Bg, BorderBrush = GoldEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 12, 14, 12), Child = sp,
        };
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch { /* not pressed any more */ } } };
        Closed += (_, _) => { if (!_answered) { _answered = true; onAnswer(Answer.Later); } };
    }

    private static Border Pill(string text, Brush ink, Brush bg, Brush edge, Brush hot, bool bold, Action click)
    {
        var b = new Border
        {
            CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 5, 14, 6), BorderThickness = new Thickness(1),
            BorderBrush = edge, Background = bg, Cursor = Cursors.Hand,
            Child = new TextBlock { Text = text, FontSize = 12, Foreground = ink, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal },
        };
        b.MouseEnter += (_, _) => b.Background = hot;
        b.MouseLeave += (_, _) => b.Background = bg;
        b.MouseLeftButtonDown += (_, e) => e.Handled = true; // a press on a pill is not a drag
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return b;
    }
}
