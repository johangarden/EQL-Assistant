using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using EQLOverlay.Interop;
using EQLOverlay.Models;
using EQLOverlay.Services;

namespace EQLOverlay.Views;

/// <summary>
/// Big-badge crowd-control panel: while you are stunned / feared / charmed /
/// mesmerized, a large glyph badge sits on screen for the whole duration
/// (landing line to wear-off line — see <see cref="ConditionWatcher"/>).
/// Materializes only while a condition is active, or while unlocked so it
/// can be placed.
/// </summary>
public partial class ConditionsWindow : Window
{
    private sealed record BadgeVm(string Kind, string Elapsed, Brush Stroke, Geometry Glyph,
        string Number = "", double GlyphOpacity = 1, string Who = "",
        Visibility WhoVisibility = Visibility.Collapsed, double Width = 96);

    private readonly ConditionWatcher _watcher;
    private readonly DamageShieldWatch? _shields;

    // A mob's damage shield: the number over a faded shield, tinted by what burns you.
    private static readonly Geometry ShieldGlyph = Geometry.Parse(
        "M12 1.5 L20.5 4.8 L20.5 11 C20.5 17 17 20.7 12 22.500 C7 20.7 3.5 17 3.5 11 L3.5 4.8 Z");
    private static readonly Brush FlamesInk = Freeze("#FF8A4C"), ThornsInk = Freeze("#6FCF7A"), FrostInk = Freeze("#6FB7FF");

    private static Brush ShieldInk(string kind) => kind switch
    {
        "thorns" => ThornsInk,
        "frost" => FrostInk,
        _ => FlamesInk,
    };
    private readonly PanelPlacement _placement;
    private readonly DispatcherTimer _tick;
    private nint _hwnd;
    private bool _locked;
    private bool _hidden;

    private static readonly Brush UnlockedBackdrop =
        new SolidColorBrush(Color.FromArgb(0x30, 0x0A, 0x0E, 0x14));

    // Type-owned condition colors + hand-drawn glyphs (24×24 boxes).
    private static readonly Dictionary<string, (Brush Stroke, Geometry Glyph)> Badges = new()
    {
        [ConditionWatcher.Stunned] = (Freeze("#FFD54F"), Geometry.Parse(
            // 8-point starburst — the classic "seeing stars".
            "M12 0 L14.6 8.1 L22.4 4.4 L17 11 L24 12 L17 13 L22.4 19.6 L14.6 15.9 " +
            "L12 24 L9.4 15.9 L1.6 19.6 L7 13 L0 12 L7 11 L1.6 4.4 L9.4 8.1 Z")),
        [ConditionWatcher.Feared] = (Freeze("#E57373"), Geometry.Parse(
            // warning triangle with an exclamation cut out (even-odd holes)
            "M12 1 L23.5 21.5 L0.5 21.5 Z " +
            "M10.9 8 L13.1 8 L12.6 15 L11.4 15 Z " +
            "M10.8 17.6 A1.2 1.2 0 1 0 13.2 17.6 A1.2 1.2 0 1 0 10.8 17.6 Z")),
        [ConditionWatcher.Charmed] = (Freeze("#F06292"), Geometry.Parse(
            "M12 21 C5 14 2 10.5 2 7.3 C2 4.4 4.2 2.5 6.8 2.5 C8.8 2.5 10.8 3.7 12 5.7 " +
            "C13.2 3.7 15.2 2.5 17.2 2.5 C19.8 2.5 22 4.4 22 7.3 C22 10.5 19 14 12 21 Z")),
        [ConditionWatcher.Mezzed] = (Freeze("#64B5F6"), Geometry.Parse(
            // crescent moon — two DIFFERENT arcs (30 Dec: the old pair traced one line, no area, a blank badge)
            "M21 12.79 A9 9 0 1 1 11.21 3 A7 7 0 0 0 21 12.79 Z")),
        [ConditionWatcher.Interrupted] = (Freeze("#FFB74D"), Geometry.Parse(
            // a cast bar snapped by a bolt
            "M1.5 10.5 L8.5 10.5 L8.5 13.5 L1.5 13.5 Z M15.5 10.5 L22.5 10.5 L22.5 13.5 L15.5 13.5 Z " +
            "M14 2 L9 11.5 L11.7 11.5 L10 22 L15 12.5 L12.3 12.5 Z")),
        [ConditionWatcher.CharmBroke] = (Freeze("#FF8A80"), Geometry.Parse(
            // the charm heart, cracked down the middle (even-odd crack)
            "M12 21 C5 14 2 10.5 2 7.3 C2 4.4 4.2 2.5 6.8 2.5 C8.8 2.5 10.8 3.7 12 5.7 " +
            "C13.2 3.7 15.2 2.5 17.2 2.5 C19.8 2.5 22 4.4 22 7.3 C22 10.5 19 14 12 21 Z " +
            "M11.2 6.5 L13.6 6.5 L12.2 10.5 L14.2 12.5 L11.6 17.5 L12.4 12.8 L10.4 10.8 Z")),
        [ConditionWatcher.Resisted] = (Freeze("#4DD0E1"), Geometry.Parse(
            // a shield, the spell turned away (even-odd X cut)
            "M12 1.5 L20.5 4.8 L20.5 11 C20.5 17 17 20.7 12 22.5 C7 20.7 3.5 17 3.5 11 L3.5 4.8 Z " +
            "M8.6 7.2 L12 10.6 L15.4 7.2 L16.8 8.6 L13.4 12 L16.8 15.4 L15.4 16.8 L12 13.4 " +
            "L8.6 16.8 L7.2 15.4 L10.6 12 L7.2 8.6 Z")),
    };

    public ConditionsWindow(ConditionWatcher watcher, ConfigService configService, double opacity,
        DamageShieldWatch? shields = null)
    {
        InitializeComponent();
        _watcher = watcher;
        _shields = shields;
        if (_shields is not null)
        {
            _shields.Changed += OnShieldsChanged;
            Closed += (_, _) => _shields.Changed -= OnShieldsChanged;
        }
        Title = "EQL Assistant — Conditions";
        Opacity = Math.Clamp(opacity <= 0 ? 1.0 : opacity, 0.1, 1.0);
        // Default near screen centre — a stun badge must land where you look.
        _placement = new PanelPlacement(this, configService, "conditions", Anchor.TopLeft, 760, 300);

        _tick = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(300)
        };
        _tick.Tick += (_, _) => Refresh();
        // The badge must land the moment the line lands: the watcher's
        // state change repaints at once (owner, 8 Sep — "the badge felt
        // late"; the 300 ms Background-priority tick alone could sit a
        // frame or two behind under combat load). The tick keeps the clock.
        _watcher.StateChanged += OnStateChanged;
        Closed += (_, _) => _watcher.StateChanged -= OnStateChanged;

        Loaded += (_, _) => { _placement.Attach(); ApplyLockVisual(); Refresh(); _tick.Start(); };
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            ApplyClickThrough();
        };
        Closed += (_, _) => _tick.Stop();
    }

    /// <summary>Global show/hide (tray Panels toggle / hide-all).</summary>
    private void OnStateChanged(string condition, bool active, DateTime at)
    {
        if (Dispatcher.CheckAccess()) Refresh();
        else Dispatcher.BeginInvoke(Refresh, System.Windows.Threading.DispatcherPriority.Send);
    }

    private void OnShieldsChanged()
    {
        if (Dispatcher.CheckAccess()) Refresh();
        else Dispatcher.BeginInvoke(Refresh, System.Windows.Threading.DispatcherPriority.Send);
    }

    /// <summary>Repaint now (the render pages).</summary>
    public void RefreshNow() => Refresh();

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

    private void Refresh()
    {
        var active = _watcher.Active(DateTime.Now);
        var badges = active
            .Where(v => Badges.ContainsKey(v.Kind))
            // Moment badges (interrupt/resist) name the SPELL where a state
            // badge counts its seconds.
            .Select(v => new BadgeVm(v.Kind,
                v.Detail.Length > 0 ? v.Detail : $"+{v.ElapsedSeconds:0}s",
                Badges[v.Kind].Stroke, Badges[v.Kind].Glyph))
            .ToList();
        // Damage shields after the conditions, the hardest first: the number, the mob, who takes it.
        if (_shields is not null)
            foreach (var s in _shields.Active(DateTime.Now))
                badges.Add(new BadgeVm("DMG SHIELD", s.Mob, ShieldInk(s.Kind), ShieldGlyph,
                    s.Damage.ToString(System.Globalization.CultureInfo.InvariantCulture), 0.22,
                    s.Who, Visibility.Visible, 122));
        BadgesControl.ItemsSource = badges;

        Placeholder.Visibility = !_locked && badges.Count == 0
            ? Visibility.Visible : Visibility.Collapsed;

        bool show = !_hidden && (badges.Count > 0 || !_locked);
        if (show && Visibility != Visibility.Visible) Show();
        else if (!show && Visibility == Visibility.Visible) Hide();
    }

    private void ApplyClickThrough()
    {
        if (_hwnd != nint.Zero)
            NativeMethods.SetClickThrough(_hwnd, _locked);
    }

    private void ApplyLockVisual()
    {
        Header.Visibility = _locked ? Visibility.Collapsed : Visibility.Visible;
        RootBorder.Background = _locked ? Brushes.Transparent : UnlockedBackdrop;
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
