using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using EQLOverlay.Interop;
using EQLOverlay.Services;

namespace EQLOverlay.Views;

/// <summary>
/// The level-up card: "Level 46!" and the spells your class combo unlocks at
/// that level, from the spell library's per-class levels (1,074 spells carry
/// them). Sits at the top-centre of the primary screen, above the game,
/// never takes focus; fades after a while, a click pins it, "Got it" closes.
/// Skills and disciplines aren't in the library — the footer says so.
/// </summary>
public partial class LevelUpWindow : Window
{
    private static readonly Brush Chip = Freeze("#232B40");
    private static readonly Brush ChipLine = Freeze("#5A6B8C");
    private static readonly Brush Text = Freeze("#E6ECF5");
    private static readonly Brush Dim = Freeze("#9FB4D0");
    private static readonly Brush Gold = Freeze("#E8C15A");
    private static readonly Brush Faint = Freeze("#5C6B82");
    private static readonly TimeSpan Linger = TimeSpan.FromSeconds(90);

    private readonly DispatcherTimer _fade;
    private bool _pinned;

    public int RowCount { get; private set; }
    /// <summary>Selftest: the kind labels in row order.</summary>
    public List<string> KindTexts { get; } = new();
    /// <summary>Selftest: the "within reach" lines as painted — "RANK II · 51 · Spell (CLS), …".</summary>
    public List<string> ReachTexts { get; } = new();
    private static readonly Brush Amber = Freeze("#FFB074");

    public LevelUpWindow()
    {
        InitializeComponent();
        Title = "EQL Assistant — New at this level";
        _fade = new DispatcherTimer { Interval = Linger };
        _fade.Tick += (_, _) => { _fade.Stop(); if (!_pinned) Close(); };
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.SetClickThrough(hwnd, false); // interactive, never steals focus from the game
        };
        Loaded += (_, _) =>
        {
            // Top-centre of the primary screen, under the game's top HUD.
            Left = (SystemParameters.PrimaryScreenWidth - ActualWidth) / 2;
            Top = 90;
            _fade.Start();
        };
        Closed += (_, _) => _fade.Stop(); // panel law: timers die with the window
    }

    /// <summary>Fill the card. <paramref name="classes"/> empty = combo unknown
    /// (the card lists every class and says to /who).</summary>
    public void Show(int level, IReadOnlyCollection<string> classes, IReadOnlyList<(SpellLibrary.Spell Spell, string Cls)> unlocks,
        IReadOnlyList<(int Level, int Rank, IReadOnlyList<(SpellLibrary.Spell Spell, string Cls)> Spells)>? reach = null)
    {
        TitleText.Text = $"Level {level}!";
        string combo = classes.Count > 0 ? string.Join("/", classes) : "";
        SubText.Text = unlocks.Count == 0
            ? (combo.Length > 0 ? $"{combo} · nothing new in the spellbook at {level}." : $"Nothing in the library unlocks at {level}.")
            : combo.Length > 0
                ? $"{combo} · {unlocks.Count} new spell{(unlocks.Count == 1 ? "" : "s")} to buy or scribe"
                : $"{unlocks.Count} spell{(unlocks.Count == 1 ? "" : "s")} unlock at {level} across all classes — type /who to narrow to your combo";

        Rows.Children.Clear();
        RowCount = 0;
        KindTexts.Clear();
        string lastCls = "";
        foreach (var (spell, cls) in unlocks.OrderBy(u => u.Cls).ThenBy(u => u.Spell.Name, StringComparer.OrdinalIgnoreCase))
        {
            // A hairline between one class's spells and the next (owner, 21 Sep).
            if (lastCls.Length > 0 && !cls.Equals(lastCls, StringComparison.Ordinal))
                Rows.Children.Add(new Border { Height = 1, Background = ChipLine, Margin = new Thickness(0, 3, 0, 6), Opacity = 0.8 });
            lastCls = cls;
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 3) };
            var chip = new Border
            {
                Background = Chip, BorderBrush = ChipLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
                Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = cls, FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Gold },
            };
            DockPanel.SetDock(chip, Dock.Left);
            row.Children.Add(chip);
            // What the spell does (eqlwiki effect slots), tinted by the trigger
            // type it would be: damage red, heals green, control yellow, buffs blue.
            string label = spell.EffectLabel;
            var kind = new TextBlock
            {
                Text = label.ToUpperInvariant(),
                FontSize = 9.5, FontWeight = FontWeights.Bold,
                Foreground = spell.Effect.Length > 0 ? Freeze(SpellLibrary.EffectColor(spell.Effect)) : Faint,
                Opacity = 0.85,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
            };
            KindTexts.Add(kind.Text);
            DockPanel.SetDock(kind, Dock.Right);
            row.Children.Add(kind);
            row.Children.Add(new TextBlock { Text = spell.Name, FontSize = 12.5, Foreground = Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            Rows.Children.Add(row);
            RowCount++;
        }
        // WITHIN REACH BY RANK (owner, 27 Dec): a spell's rank lowers its level, one every two ranks —
        // the next five book levels, one line each. Only for a known combo (every class would be a wall).
        ReachTexts.Clear();
        if (reach is { Count: > 0 } && classes.Count > 0)
        {
            Rows.Children.Add(new Border { Height = 1, Background = ChipLine, Margin = new Thickness(0, 6, 0, 6), Opacity = 0.8 });
            var head = new TextBlock { FontSize = 10, Margin = new Thickness(0, 0, 0, 5), TextWrapping = TextWrapping.Wrap };
            head.Inlines.Add(new System.Windows.Documents.Run("WITHIN REACH BY RANK") { Foreground = Amber, FontWeight = FontWeights.Bold });
            head.Inlines.Add(new System.Windows.Documents.Run("  a spell's rank lowers its level, one every two ranks") { Foreground = Faint });
            Rows.Children.Add(head);
            foreach (var (lv, rank, spells) in reach)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var chip = new Border
                {
                    BorderBrush = Amber, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), MinWidth = 62,
                    Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = "RANK " + SpellEfficiency.Roman(rank), FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Amber, HorizontalAlignment = HorizontalAlignment.Center },
                    ToolTip = $"Written at level {lv} — rank {SpellEfficiency.Roman(rank)} brings it down to {level}",
                };
                DockPanel.SetDock(chip, Dock.Left);
                row.Children.Add(chip);
                var names = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                names.Inlines.Add(new System.Windows.Documents.Run($"{lv}  ") { Foreground = Faint, FontWeight = FontWeights.Bold });
                var ordered = spells.OrderBy(u => u.Cls).ThenBy(u => u.Spell.Name, StringComparer.OrdinalIgnoreCase).ToList();
                for (int i = 0; i < ordered.Count; i++)
                {
                    names.Inlines.Add(new System.Windows.Documents.Run(ordered[i].Spell.Name) { Foreground = Text });
                    names.Inlines.Add(new System.Windows.Documents.Run(" " + ordered[i].Cls + (i < ordered.Count - 1 ? " · " : "")) { Foreground = Dim, FontSize = 9.5 });
                }
                row.Children.Add(names);
                Rows.Children.Add(row);
                ReachTexts.Add($"RANK {SpellEfficiency.Roman(rank)} · {lv} · " + string.Join(", ", ordered.Select(u => $"{u.Spell.Name} ({u.Cls})")));
            }
        }
        FootText.Text = "Spells only — skills and disciplines aren't in the library yet. The card fades on its own; click it to keep it.";
        if (!IsVisible) base.Show();
        else { Left = (SystemParameters.PrimaryScreenWidth - ActualWidth) / 2; _fade.Stop(); _fade.Start(); }
    }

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
