using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using EQLOverlay.Interop;
using EQLOverlay.Models;
using EQLOverlay.Services;
using EQLOverlay.ViewModels;

namespace EQLOverlay.Views;

public partial class TriggerManagerWindow : Window
{
    private readonly ConfigService _configService;
    private readonly LogBus _bus;
    private readonly AlertService _alerts;
    private readonly Action<string> _onApplied;

    private AppConfig _config;

    // All loadouts held in memory; persisted only on Save.
    private readonly Dictionary<string, ObservableCollection<TriggerEditViewModel>> _byName = new();
    private readonly ObservableCollection<string> _order = new();
    private string _currentName = "Default";
    private bool _initializing = true;

    private readonly ObservableCollection<string> _recent = new();

    private static readonly Regex TimestampPrefix = new(@"^\[.+?\]\s?", RegexOptions.Compiled);

    private readonly SpellDurations? _durations;

    /// <summary>Set by MainWindow: replays the whole log through the retroactive
    /// services, reporting progress, and returns a one-line summary.</summary>
    public Func<IProgress<ReparseProgress>, Task<string>>? ReparseFullLogRequested { get; set; }

    /// <summary>Set by MainWindow: wipes derived data files, then reparses.</summary>
    public Func<IProgress<ReparseProgress>, Task<string>>? ResetAndRebuildRequested { get; set; }

    /// <summary>Set by MainWindow: reparse a PICKED file (e.g. another PC's log).</summary>
    public Func<string, IProgress<ReparseProgress>, Task<string>>? ReparseOtherRequested { get; set; }

    /// <summary>Set by MainWindow: replay the logs through a fresh quest ledger
    /// and compare (summary back); the drift lines; realign to the log.</summary>
    public Func<IProgress<ReparseProgress>, Task<string>>? AuditSkyRequested { get; set; }
    public Func<IReadOnlyList<string>>? SkyDriftPreview { get; set; }
    public Func<string>? RealignSkyRequested { get; set; }

    /// <summary>Tradeskills page: your learned skill values (null = never seen) and the manual set.</summary>
    public Func<string, int?>? TradeskillValue { get; set; }
    public Action<string, int>? TradeskillValueSet { get; set; }
    /// <summary>The spell library's Efficiency tab: your real per-cast numbers, your classes, your level.</summary>
    public SpellYield? SpellYield { get; set; }
    public Func<string>? ClassesText { get; set; }
    public Func<int>? CurrentLevel { get; set; }
    public Func<string>? WhoSnapshot { get; set; }
    /// <summary>The followed log — the Invocations tab reads its stretch from it.</summary>
    public Func<string?>? LogPath { get; set; }
    /// <summary>The General page's Character block (one character, several names).</summary>
    public AliasBlock Aliases { get; }
    private readonly Dictionary<string, TextBox> _tsBoxes = new(StringComparer.OrdinalIgnoreCase);

    private async void AuditSky_Click(object sender, RoutedEventArgs e)
    {
        if (AuditSkyRequested is null) { Status("The audit isn't available right now."); return; }
        await RunReparse(AuditSkyRequested);
        var drift = SkyDriftPreview?.Invoke() ?? Array.Empty<string>();
        if (drift.Count == 0 || RealignSkyRequested is null) return;
        string list = string.Join("\n", drift.Take(10)) + (drift.Count > 10 ? $"\n… and {drift.Count - 10} more" : "");
        if (!ConfirmDialog.Show(this, "Realign the quest ledger?",
                $"The log disagrees with the saved quest ledger on {drift.Count} point(s):\n\n{list}\n\n" +
                "Realign the Plane of Sky ledger to the log? Counts, turn-ins and completions are taken from the replay; " +
                "tracking survives. Loot history, kills, durations and everything else stay as they are.",
                yesText: "Realign", noText: "Not now"))
            return;
        string result = RealignSkyRequested();
        Status(result);
        ReparseResult.Text = result;
        ReparseResult.Visibility = Visibility.Visible;
    }

    private void OpenAudit_Click(object sender, RoutedEventArgs e)
    {
        string path = SkyAudit.ReportPath;
        if (!System.IO.File.Exists(path)) { Status("No audit report yet — run the audit first."); return; }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { Status("Couldn't open the report: " + ex.Message); }
    }

    private async void ReparseOther_Click(object sender, RoutedEventArgs e)
    {
        if (ReparseOtherRequested is null)
        {
            Status("Reparse isn't available right now.");
            return;
        }
        var dlg = new OpenFileDialog
        {
            Title = "Pick a log file to merge in",
            Filter = "Log files (*.txt)|*.txt|All files (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) != true) return;

        await RunReparse(p => ReparseOtherRequested(dlg.FileName, p));
        RefreshMergedLogs();
    }

    // ---- reparse progress card (owner request 14 Sep: a bar, not a wait cursor) ----

    private bool _reparseBusy;

    /// <summary>Runs one replay job with the Data page's progress card up and
    /// the data buttons resting; the summary lands in the status bar and under
    /// the buttons (the status bar trims long lines).</summary>
    private async Task RunReparse(Func<IProgress<ReparseProgress>, Task<string>> job)
    {
        if (_reparseBusy) return;
        SetReparseBusy(true);
        Status("Replaying the log…");
        var progress = new Progress<ReparseProgress>(ShowReparseProgress);
        string result;
        try { result = await job(progress); }
        catch (Exception ex) { result = "Reparse failed: " + ex.Message; }
        finally { SetReparseBusy(false); }
        Status(result);
        ReparseResult.Text = result;
        ReparseResult.Visibility = Visibility.Visible;
    }

    private void SetReparseBusy(bool busy)
    {
        _reparseBusy = busy;
        ReparseBtn.IsEnabled = ReparseOtherBtn.IsEnabled = ResetRebuildBtn.IsEnabled = RemoveMergedBtn.IsEnabled = AuditSkyBtn.IsEnabled = !busy;
        ReparseCard.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy) ReparseResult.Visibility = Visibility.Collapsed;
    }

    /// <summary>Paints one progress tick: title (file, N of M), gold bar by
    /// bytes, percent, line count. Public so --render-manager Data:reparse can
    /// show the card mid-run.</summary>
    public void ShowReparseProgress(ReparseProgress p)
    {
        if (!_reparseBusy) SetReparseBusy(true);
        ReparseTitle.Text = p.Title;
        ReparsePct.Text = p.Percent;
        ReparseDetail.Text = p.Detail;
        double f = p.Fraction;
        ReparseFillCol.Width = new GridLength(f, GridUnitType.Star);
        ReparseRestCol.Width = new GridLength(1 - f, GridUnitType.Star);
    }

    // ---- stored merge copies (Data page) --------------------------------------

    private sealed record MergedLogItem(string Path)
    {
        public override string ToString()
        {
            var fi = new System.IO.FileInfo(Path);
            return $"{fi.Name}   ·   {fi.Length / 1048576.0:0.0} MB   ·   {fi.LastWriteTime:dd MMM yyyy HH:mm}";
        }
    }

    // ---- Cursor ring card (Companion's configurator, owner request 7 Sep) ----

    private static readonly string[] RingPalette =
        { "#E8C15A", "#FFFFFF", "#4FD1FF", "#7CE07C", "#FF5C5C", "#FF6BD6" };
    private string _ringColor = "#E8C15A";
    private bool _ringUiReady;

    private void LoadCursorRingCard()
    {
        _ringUiReady = false;
        var o = _config.Overlay;
        CursorRingCheck.IsChecked = o.CursorRingVisible;
        CursorRingSizeSlider.Value = Math.Clamp(o.CursorRingSize, CursorRingSizeSlider.Minimum, CursorRingSizeSlider.Maximum);
        CursorRingThicknessSlider.Value = Math.Clamp(o.CursorRingThickness, CursorRingThicknessSlider.Minimum, CursorRingThicknessSlider.Maximum);
        _ringColor = string.IsNullOrWhiteSpace(o.CursorRingColor) ? RingPalette[0] : o.CursorRingColor.Trim();
        BuildRingSwatches();
        _ringUiReady = true;
        RefreshCursorRingCard();
    }

    private void BuildRingSwatches()
    {
        CursorRingSwatches.Children.Clear();
        var colors = RingPalette.ToList();
        if (!colors.Any(c => string.Equals(c, _ringColor, StringComparison.OrdinalIgnoreCase)))
            colors.Add(_ringColor); // a hand-edited config color keeps its swatch
        foreach (string hex in colors)
        {
            Color c;
            try { c = (Color)ColorConverter.ConvertFromString(hex); } catch { continue; }
            var swatch = new Border
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(10),
                Margin = new Thickness(0, 0, 6, 0),
                Background = new SolidColorBrush(c),
                BorderThickness = new Thickness(2),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = hex,
                Tag = hex,
            };
            swatch.MouseLeftButtonDown += (_, _) => { _ringColor = hex; CursorRingUi_Changed(this, new RoutedEventArgs()); };
            CursorRingSwatches.Children.Add(swatch);
        }
    }

    private void CursorRingUi_Changed(object sender, RoutedEventArgs e)
    {
        if (_ringUiReady) RefreshCursorRingCard();
    }

    /// <summary>Labels carry the live value ("Size (50px)"), the status line
    /// says what the toggle means, the preview draws the ring exactly as the
    /// overlay will, and the controls dim while the ring is off.</summary>
    private void RefreshCursorRingCard()
    {
        bool on = CursorRingCheck.IsChecked == true;
        int size = (int)Math.Round(CursorRingSizeSlider.Value);
        double thick = Math.Round(CursorRingThicknessSlider.Value, 1);
        CursorRingSizeLabel.Text = $"Size ({size}px)";
        CursorRingThicknessLabel.Text = $"Thickness ({thick.ToString("0.#", CultureInfo.InvariantCulture)}px)";
        CursorRingStatus.Text = on
            ? "On. The ring follows your mouse while the game is the window you're in."
            : "Off. Nothing is drawn and nothing is tracked.";
        CursorRingControls.Opacity = on ? 1 : 0.45;

        foreach (Border swatch in CursorRingSwatches.Children)
        {
            bool picked = string.Equals(swatch.Tag as string, _ringColor, StringComparison.OrdinalIgnoreCase);
            swatch.BorderBrush = picked ? Brushes.White : (Brush)FindResource("Brush.Border");
        }

        Color c;
        try { c = (Color)ColorConverter.ConvertFromString(_ringColor); }
        catch { c = (Color)ColorConverter.ConvertFromString(RingPalette[0]); }
        double haloStroke = Math.Max(4, thick * 2.5);
        double shown = Math.Min(size, 96); // the preview box is 110px; the overlay draws the true size
        CursorRingPreview.Width = CursorRingPreview.Height = shown;
        CursorRingPreview.StrokeThickness = thick;
        CursorRingPreview.Stroke = new SolidColorBrush(Color.FromArgb(0xCC, c.R, c.G, c.B));
        CursorRingPreviewHalo.Width = CursorRingPreviewHalo.Height = shown + haloStroke;
        CursorRingPreviewHalo.StrokeThickness = haloStroke;
        CursorRingPreviewHalo.Stroke = new SolidColorBrush(Color.FromArgb(0x33, c.R, c.G, c.B));
    }

    /// <summary>"Online" in a natural voice's name = cloud synthesis per alert.</summary>
    public static bool IsOnlineVoice(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Contains("Online", StringComparison.OrdinalIgnoreCase);

    private void VoiceBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (VoiceOnlineWarn is null) return;
        VoiceOnlineWarn.Visibility = IsOnlineVoice(VoiceBox.SelectedItem as string) ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---- Offline voice packs (9 Sep) ------------------------------------------

    private void LoadVoicePacks()
    {
        // Labels, not records: the themed ComboBox template shows the item's
        // own text and ignores DisplayMemberPath.
        VoicePackBox.ItemsSource = VoicePacks.Catalog.Select(p => p.Label).ToList();
        if (VoicePackBox.SelectedIndex < 0) VoicePackBox.SelectedIndex = 0;
        var installed = VoicePacks.Installed(_configService);
        if (!VoicePacks.AdapterPresent())
            VoicePackStatus.Text = "Set up the voice adapter below first — the packs are read through it.";
        else if (installed.Count > 0)
            VoicePackStatus.Text = "Installed: " + string.Join(", ", installed.Select(p => p.Label.Split(' ')[0]))
                + $" — the adapter reads {VoicePacks.CurrentPath()}. Not in the list above? Restart EQL Assistant.";
        else
            VoicePackStatus.Text = "";
    }

    private async void InstallVoicePack_Click(object sender, RoutedEventArgs e)
    {
        if (VoicePackBox.SelectedIndex < 0 || VoicePackBox.SelectedIndex >= VoicePacks.Catalog.Count) return;
        var pack = VoicePacks.Catalog[VoicePackBox.SelectedIndex];
        if (!VoicePacks.AdapterPresent())
        {
            VoicePackStatus.Text = "The voice adapter isn't installed yet — use 'Download & set up natural voices' below first.";
            return;
        }
        VoicePackInstallBtn.IsEnabled = false;
        try
        {
            var progress = new Progress<string>(msg => VoicePackStatus.Text = msg);
            await VoicePacks.InstallAsync(_configService, pack, progress);
            VoicePackStatus.Text = $"Installed. Restart EQL Assistant, then pick \"{VoicePacks.ExpectedVoiceName(pack)}\" above.";
        }
        catch (Exception ex)
        {
            VoicePackStatus.Text = "Install failed: " + ex.Message;
            Log.Error("Voice pack install failed", ex);
        }
        finally { VoicePackInstallBtn.IsEnabled = true; }
    }

    private int _incomingWindowSec = 15;
    private Segmented? _incomingSeg;
    private Segmented? _incomingHomeSeg;
    private string _incomingHome = "panel";
    private int _stanceShare = 75, _stanceWindowSec = 10;
    private Segmented? _stanceShareSeg, _stanceWindowSeg;

    // ---- Diagnostics bundle (8 Sep) -------------------------------------------

    private int _diagMinutes = 30;
    private Segmented? _diagSeg;

    private void BuildDiagMinutes()
    {
        if (_diagSeg is not null) return;
        _diagSeg = new Segmented(new[]
        {
            new Segmented.Option("15", "15 min"),
            new Segmented.Option("30", "30 min"),
            new Segmented.Option("60", "60 min"),
        }, _diagMinutes.ToString());
        _diagSeg.Margin = new Thickness(0);
        _diagSeg.Changed += id => _diagMinutes = int.Parse(id);
        DiagMinutesHost.Children.Add(_diagSeg);
    }

    private void SaveDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        string? gameLog = Services.Diagnostics.NewestGameLog(LogDirBox.Text.Trim(), FilePatternBox.Text.Trim());
        var dlg = new SaveFileDialog
        {
            Title = "Save diagnostics bundle",
            Filter = "Zip archive (*.zip)|*.zip",
            FileName = $"EQL_Assistant_diag_{DateTime.Now:yyyyMMdd_HHmm}.zip",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            string about = Services.Diagnostics.About(_configService, _config, gameLog,
                $"log status: {_logStatus?.Invoke() ?? ""}");
            string summary = Services.Diagnostics.BuildBundle(dlg.FileName, _configService, gameLog, _diagMinutes, about);
            DiagResult.Text = $"Saved {System.IO.Path.GetFileName(dlg.FileName)} — {summary}.";
            Log.Info($"Diagnostics bundle saved: {dlg.FileName} ({summary})");
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{dlg.FileName}\"") { UseShellExecute = true }); }
            catch { /* the path is in the status line anyway */ }
        }
        catch (Exception ex)
        {
            DiagResult.Text = "Couldn't write the bundle: " + ex.Message;
            Log.Error("Diagnostics bundle failed", ex);
        }
    }

    private void RefreshMergedLogs()
    {
        if (MergedLogsList is null) return;
        var items = _configService.ListMergedLogs().Select(f => new MergedLogItem(f)).ToList();
        MergedLogsList.ItemsSource = items;
        MergedLogsList.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        MergedLogsEmptyText.Visibility = items.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        RemoveMergedBtn.IsEnabled = items.Count > 0;
    }

    private void RemoveMerged_Click(object sender, RoutedEventArgs e)
    {
        if (MergedLogsList.SelectedItem is not MergedLogItem item) { Status("Select a file first."); return; }
        try
        {
            System.IO.File.Delete(item.Path);
            Status($"Removed {System.IO.Path.GetFileName(item.Path)} — the next Reset & rebuild won't include it.");
        }
        catch (Exception ex) { Status("Couldn't remove: " + ex.Message); }
        RefreshMergedLogs();
    }

    private async void ResetRebuild_Click(object sender, RoutedEventArgs e)
    {
        if (ResetAndRebuildRequested is null)
        {
            Status("Reset isn't available right now.");
            return;
        }
        if (!ConfirmDialog.Show(this, "Reset data files & rebuild",
                "This WIPES all log-derived data — loot history, raid kills + drops, " +
                "Plane of Sky progress, seen spells and learned durations — and rebuilds " +
                "everything from a full reparse of the current log file PLUS every " +
                "stored additional log file.\n\n" +
                "NOT touched: settings, triggers/loadouts, respawns, raid targets, " +
                "★-kept fights and panel positions.\n\n" +
                "Anything that is in neither the current log nor a stored file " +
                "(a rotated/deleted old log that was never merged in) is lost for good. Continue?",
                yesText: "Reset & rebuild", noText: "Cancel"))
            return;

        await RunReparse(ResetAndRebuildRequested);
        UpdateDurationUx();
    }

    private async void Reparse_Click(object sender, RoutedEventArgs e)
    {
        if (ReparseFullLogRequested is null)
        {
            Status("Reparse isn't available right now.");
            return;
        }
        if (!ConfirmDialog.Show(this, "Reparse entire log",
                "Replay the whole log file through loot history, raid kills, Sky quests, " +
                "seen spells and duration learning?\n\nEverything dedupes — nothing is " +
                "counted twice. A large log can take a little while.",
                yesText: "Reparse", noText: "Cancel"))
            return;

        await RunReparse(ReparseFullLogRequested);
        UpdateDurationUx(); // learned-duration hint may have new samples now
    }

    public TriggerManagerWindow(ConfigService configService, AppConfig config,
        LogBus bus, AlertService alerts, RaidKills raids, SpellLibrary spellLibrary,
        CombatParser combat, Action<string> onApplied, SpellDurations? durations = null,
        Func<string>? logStatus = null)
    {
        _durations = durations;
        _logStatus = logStatus;
        InitializeComponent();
        DialogPlacement.Persist(this, "manager");
        WindowTheme.ApplyDark(this);

        _configService = configService;
        _config = config;
        _bus = bus;
        _alerts = alerts;
        _raids = raids;
        _spellLibrary = spellLibrary;
        _combat = combat;
        _onApplied = onApplied;

        // Load every loadout into memory.
        _configService.EnsureDefaultLoadout();
        foreach (var lo in _configService.ListLoadouts())
        {
            // Library triggers created before 2.9 only knew Buffs/Debuffs —
            // re-derive their type (HoTs/DoTs) from the spell data.
            spellLibrary.HealLibraryTriggers(lo.Triggers);

            // Stable type-sort so the grouped list shows each type once, in a
            // fixed order (bars types, then matrices, repops, flashes) —
            // manual matrix ordering survives inside its group.
            _byName[lo.Name] = new ObservableCollection<TriggerEditViewModel>(
                lo.Triggers.Select(TriggerEditViewModel.FromDefinition)
                    .OrderBy(vm => vm.GroupRank));
            _order.Add(lo.Name);
        }
        if (_order.Count == 0)
        {
            _byName["Default"] = new ObservableCollection<TriggerEditViewModel>();
            _order.Add("Default");
        }

        LoadoutCombo.ItemsSource = _order;
        LoadoutsList.ItemsSource = _order;
        _currentName = _order.Contains(config.ActiveLoadout) ? config.ActiveLoadout : _order[0];

        // Log feed.
        foreach (var line in bus.Snapshot().Reverse()) _recent.Add(line);
        RecentList.ItemsSource = _recent;
        _bus.LineReceived += OnLine;

        UpdateCharInfo();

        // General → Character: the alias chips. They apply at once — not part of Save.
        Aliases = new AliasBlock(() => LogPath?.Invoke());
        CharacterHost.Children.Add(Aliases);

        PopulateSoundPresets();
        RefreshMergedLogs();
        LoadSettingsFields();
        MuteCheck.IsChecked = _alerts.Muted;
        MuteCheck.Click += (_, _) => _alerts.Muted = MuteCheck.IsChecked == true;

        // Global named respawns (repop page), grouped by zone.
        foreach (var r in _configService.LoadRespawns())
            _respawns.Add(RespawnViewModel.FromEntry(r));
        RespawnList.ItemsSource = _respawns;
        var respawnView = (System.Windows.Data.ListCollectionView)
            System.Windows.Data.CollectionViewSource.GetDefaultView(_respawns);
        respawnView.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(RespawnViewModel.ZoneGroup)));
        respawnView.CustomSort = RespawnComparer.Instance; // zones A→Z, zoneless last
        respawnView.IsLiveGrouping = true;
        respawnView.IsLiveSorting = true;
        respawnView.LiveGroupingProperties.Add(nameof(RespawnViewModel.ZoneGroup));
        respawnView.LiveSortingProperties.Add(nameof(RespawnViewModel.ZoneGroup));
        respawnView.LiveSortingProperties.Add(nameof(RespawnViewModel.Name));

        // Recent kills + seen skills pickers — refresh while the window is open.
        RefreshRecentDeaths();
        RefreshSeenSkills();
        _deathsTick = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _deathsTick.Tick += (_, _) =>
        {
            RefreshRecentDeaths();
            RefreshSeenSkills();
            UpdateCharInfo();
            UpdateDurationUx(); // live play mints samples while the editor is open
            UpdateDirtyCta();   // Save lights up when edits appear
        };
        _deathsTick.Start();
        Closed += (_, _) => _deathsTick.Stop();

        _initializing = false;
        LoadoutCombo.SelectedItem = _currentName; // triggers ShowLoadout via SelectionChanged

        Closed += (_, _) => _bus.LineReceived -= OnLine;

        // Unsaved-changes guard: the clean state is what the UI would save
        // RIGHT NOW; closing with a different answer asks first.
        _cleanFingerprint = Fingerprint();
        Closing += OnClosingConfirm;
        UpdateDirtyCta(clean: true);
    }

    /// <summary>The CTA follows the state: Save wears the primary style while
    /// changes are unsaved, Close while there is nothing to save. Re-checked
    /// on the same 2s tick that refreshes the recent-deaths list.</summary>
    private void UpdateDirtyCta(bool? clean = null)
    {
        bool isClean = clean ?? Fingerprint() == _cleanFingerprint;
        var primary = (Style)FindResource("PrimaryBtn");
        var normal = (Style)FindResource(typeof(System.Windows.Controls.Button));
        SaveBtn.Style = isClean ? normal : primary;
        CloseBtn.Style = isClean ? primary : normal;
    }

    // ---- discard-changes guard -----------------------------------------------

    private string _cleanFingerprint = "";

    /// <summary>Everything Save would write, serialized — comparing this at
    /// close against the last-saved snapshot IS the dirty check (no per-field
    /// tracking to forget).</summary>
    private string Fingerprint()
    {
        try
        {
            var doc = new
            {
                Loadouts = BuildLoadouts(null),
                Config = BuildConfigFromUi(),
                Respawns = _respawns.Select(r => r.ToEntry()).ToList(),
                Anchors = new[]
                    {
                        BarsAnchorBox, EnemyDotsAnchorBox, RemindersAnchorBox, SelfAnchorBox,
                        TargetAnchorBox, TimerAnchorBox, MeterAnchorBox, FlashAnchorBox,
                    }
                    .Select(b => b.SelectedValue as string ?? "").ToList(),
                AutoStart = StartWithWindowsCheck.IsChecked == true,
            };
            return System.Text.Json.JsonSerializer.Serialize(doc);
        }
        catch
        {
            return Guid.NewGuid().ToString(); // un-buildable UI state = dirty
        }
    }

    private void OnClosingConfirm(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (Fingerprint() == _cleanFingerprint) return;
        if (!ConfirmDialog.Show(this, "Discard changes?",
                "You have unsaved changes in this window.\n\n"
                + "Close and discard them? (Save & apply keeps them.)",
                "Discard", "Keep editing"))
            e.Cancel = true;
    }

    private ObservableCollection<TriggerEditViewModel> CurrentList => _byName[_currentName];
    private TriggerEditViewModel? Selected => TriggerList.SelectedItem as TriggerEditViewModel;

    // ---- spell library --------------------------------------------------------

    private readonly SpellLibrary _spellLibrary;
    private readonly Func<string>? _logStatus;
    private SpellLibraryWindow? _libraryWindow;

    private void Library_Click(object sender, RoutedEventArgs e)
    {
        if (_libraryWindow is null)
        {
            _libraryWindow = new SpellLibraryWindow(_spellLibrary, AddFromLibrary, _durations, SpellYield, ClassesText, CurrentLevel,
                System.IO.Path.Combine(_configService.ConfigDirectory, "library-view.json"), WhoSnapshot, LogPath,
                new[] { "durations" }) { Owner = this }; // Efficiency · Invocations live in Tools
            _libraryWindow.Closed += (_, _) => _libraryWindow = null;
            _libraryWindow.Show();
        }
        _libraryWindow.Activate();
        _libraryWindow.Focus();
    }

    /// <summary>A library pick lands in the current loadout, selected and ready to tweak.</summary>
    private void AddFromLibrary(TriggerDefinition def)
    {
        // Same spell added twice would collide on id — make it unique.
        if (CurrentList.Any(t => t.Id == def.Id))
            def.Id += "-" + DateTime.Now.Ticks % 10000;

        var vm = TriggerEditViewModel.FromDefinition(def);
        CurrentList.Add(vm);
        TriggerList.SelectedItem = vm;
        TriggerList.ScrollIntoView(vm);
        Status($"Added '{def.Name}' from the library to '{_currentName}' — Save to apply.");
    }

    // ---- global named respawns (repop page) -----------------------------------

    private readonly ObservableCollection<RespawnViewModel> _respawns = new();

    /// <summary>Zoned respawns A→Z by zone then name; zoneless entries sink to the bottom.</summary>
    private sealed class RespawnComparer : System.Collections.IComparer
    {
        public static readonly RespawnComparer Instance = new();

        public int Compare(object? x, object? y)
        {
            if (x is not RespawnViewModel a || y is not RespawnViewModel b) return 0;
            bool aNone = string.IsNullOrWhiteSpace(a.Zone);
            bool bNone = string.IsNullOrWhiteSpace(b.Zone);
            if (aNone != bNone) return aNone ? 1 : -1;
            int byZone = string.Compare(a.ZoneGroup, b.ZoneGroup, StringComparison.OrdinalIgnoreCase);
            return byZone != 0 ? byZone : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        }
    }

    private RespawnViewModel? SelectedRespawn => RespawnList.SelectedItem as RespawnViewModel;

    private void RespawnList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RespawnEditor.DataContext = RespawnList.SelectedItem;
        RespawnEditor.IsEnabled = RespawnList.SelectedItem is not null;
    }

    // ---- recent-kills picker --------------------------------------------------

    private readonly RaidKills _raids;
    private readonly CombatParser _combat;
    private readonly System.Windows.Threading.DispatcherTimer _deathsTick;

    private sealed record DeathItem(string Name, string Zone, string Text)
    {
        public override string ToString() => Text;
    }

    private void RefreshRecentDeaths()
    {
        var items = _raids.RecentDeaths
            .Select(d => new DeathItem(d.Name, d.Zone,
                d.Zone.Length > 0
                    ? $"{d.Name}   ·   {Ago(d.When)}   ·   {d.Zone}"
                    : $"{d.Name}   ·   {Ago(d.When)}"))
            .ToList();

        // Keep the selection stable across refreshes.
        string? selected = (RecentDeathsList.SelectedItem as DeathItem)?.Name;
        RecentDeathsList.ItemsSource = items;
        if (selected is not null)
            RecentDeathsList.SelectedItem = items.FirstOrDefault(i => i.Name == selected);
    }

    private static string Ago(DateTime when)
    {
        var span = DateTime.Now - when;
        return span.TotalSeconds < 90 ? $"{Math.Max(0, span.TotalSeconds):0}s ago"
            : span.TotalMinutes < 90 ? $"{span.TotalMinutes:0} min ago"
            : $"{when:HH:mm}";
    }

    // ---- seen-skills picker (skill tracker page) --------------------------------

    private sealed record SeenSkillItem(string Name, string Text)
    {
        public override string ToString() => Text;
    }

    /// <summary>Every ability used this session, busiest first — exact log spelling.</summary>
    private void RefreshSeenSkills()
    {
        var selected = (SeenSkillsList.SelectedItem as SeenSkillItem)?.Name;
        var items = _combat.SessionSkills
            .Where(kv => kv.Value.Attempts > 0 || kv.Value.Level > 0)
            .OrderByDescending(kv => kv.Value.Attempts)
            .Take(30)
            .Select(kv =>
            {
                var s = kv.Value;
                string text = s.Attempts > 0
                    ? $"{kv.Key} — {s.Attempts} attempts · {s.HitRate * 100:0}%"
                    : kv.Key;
                if (s.Level > 0) text += $" · skill {s.Level}";
                return new SeenSkillItem(kv.Key, text);
            })
            .ToList();

        if (items.Select(i => i.Text).SequenceEqual(
                SeenSkillsList.Items.Cast<SeenSkillItem>().Select(i => i.Text)))
            return;

        SeenSkillsList.ItemsSource = items;
        if (selected is not null)
            SeenSkillsList.SelectedItem = items.FirstOrDefault(i => i.Name == selected);
    }

    /// <summary>Pick a seen skill → appended to the tracked list with exact spelling.</summary>
    private void SkillFromSeen_Click(object sender, RoutedEventArgs e)
    {
        if (SeenSkillsList.SelectedItem is not SeenSkillItem skill) return;

        var current = SkillListBox.Text
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        if (current.Any(s => s.Equals(skill.Name, StringComparison.OrdinalIgnoreCase))) return;

        current.Add(skill.Name);
        SkillListBox.Text = string.Join(", ", current);
        SkillsVisibleCheck.IsChecked = true; // picking a skill implies wanting the section
    }

    /// <summary>Pick a recent kill → it becomes a respawn entry, ready for its time.</summary>
    private void RespawnFromDeath_Click(object sender, RoutedEventArgs e)
    {
        if (RecentDeathsList.SelectedItem is not DeathItem death) return;

        var existing = _respawns.FirstOrDefault(r =>
            r.Name.Equals(death.Name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            RespawnList.SelectedItem = existing; // already tracked — jump to it
            return;
        }

        var vm = new RespawnViewModel { Name = death.Name, Zone = death.Zone, Seconds = 0 };
        _respawns.Add(vm);
        RespawnList.SelectedItem = vm;
        Status($"Added respawn for '{death.Name}' — Save, and its time will be learned from your kills (or type one).");
    }

    /// <summary>"Forget learned times" — clears the gap evidence; the next
    /// kill cycle starts measuring fresh.</summary>
    private void RespawnForgetGaps_Click(object sender, RoutedEventArgs e) =>
        SelectedRespawn?.ClearGaps();

    private void RespawnDelete_Click(object sender, RoutedEventArgs e)
    {
        if (RespawnList.SelectedItem is RespawnViewModel vm)
            _respawns.Remove(vm);
    }

    // ---- loadouts -----------------------------------------------------------

    private void LoadoutCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        if (LoadoutCombo.SelectedItem is not string name || !_byName.ContainsKey(name)) return;
        ShowLoadout(name);
    }

    private void ShowLoadout(string name)
    {
        _currentName = name;
        // Grouped by type with live shaping — changing a trigger's panel or
        // category moves it to the right section immediately.
        var view = new System.Windows.Data.ListCollectionView(CurrentList) { IsLiveGrouping = true };
        view.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(
            nameof(TriggerEditViewModel.GroupLabel)));
        view.LiveGroupingProperties.Add(nameof(TriggerEditViewModel.GroupLabel));
        TriggerList.ItemsSource = view;
        if (CurrentList.Count > 0) TriggerList.SelectedIndex = 0;
        else { DetailsScroller.DataContext = null; DetailsScroller.IsEnabled = false; }

        // The Loadouts page's list is a second face of the same selector.
        if (LoadoutsList is not null && !Equals(LoadoutsList.SelectedItem, name))
            LoadoutsList.SelectedItem = name;
        UpdateLoadoutsInfo();
    }

    private void LoadoutsList_SelectionChanged(object sender,
        System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        if (LoadoutsList.SelectedItem is string name && name != _currentName)
            LoadoutCombo.SelectedItem = name; // routes through ShowLoadout
    }

    private void UpdateLoadoutsInfo()
    {
        if (LoadoutsInfoText is null) return;
        LoadoutsInfoText.Text =
            $"Editing: {_currentName} ({CurrentList.Count} trigger(s)) · " +
            $"Active in overlay: {_config.ActiveLoadout} — Save makes the edited one active.";
    }

    private void NewLoadout_Click(object sender, RoutedEventArgs e)
    {
        string? name = PromptDialog.Show(this, "New loadout", "Loadout name:", "New Loadout");
        if (name is null) return;
        if (Exists(name)) { WarnExists(name); return; }
        _byName[name] = new ObservableCollection<TriggerEditViewModel>();
        _order.Add(name);
        LoadoutCombo.SelectedItem = name;
        Status($"Created loadout '{name}'.");
    }

    private void RenameLoadout_Click(object sender, RoutedEventArgs e)
    {
        string? name = PromptDialog.Show(this, "Rename loadout", "New name:", _currentName);
        if (name is null || name == _currentName) return;
        if (Exists(name)) { WarnExists(name); return; }

        var list = _byName[_currentName];
        _byName.Remove(_currentName);
        _byName[name] = list;
        int i = _order.IndexOf(_currentName);
        _order[i] = name;
        _currentName = name;
        LoadoutCombo.SelectedItem = name;
        Status($"Renamed to '{name}' (applies on Save).");
    }

    private void DuplicateLoadout_Click(object sender, RoutedEventArgs e)
    {
        string? name = PromptDialog.Show(this, "Duplicate loadout", "New name:", _currentName + " copy");
        if (name is null) return;
        if (Exists(name)) { WarnExists(name); return; }

        var copy = new ObservableCollection<TriggerEditViewModel>(
            CurrentList.Select(vm => TriggerEditViewModel.FromDefinition(vm.ToDefinition())));
        _byName[name] = copy;
        _order.Add(name);
        LoadoutCombo.SelectedItem = name;
        Status($"Duplicated to '{name}'.");
    }

    private void DeleteLoadout_Click(object sender, RoutedEventArgs e)
    {
        if (_order.Count <= 1)
        {
            MessageBox.Show("Keep at least one loadout.", "EQL Assistant",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show($"Delete loadout '{_currentName}'?", "EQL Assistant",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        _byName.Remove(_currentName);
        int i = _order.IndexOf(_currentName);
        _order.RemoveAt(i);
        LoadoutCombo.SelectedItem = _order[Math.Min(i, _order.Count - 1)];
        Status("Loadout deleted (applies on Save).");
    }

    private bool Exists(string name) =>
        _order.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));

    private void WarnExists(string name) =>
        MessageBox.Show($"A loadout named '{name}' already exists.", "EQL Assistant",
            MessageBoxButton.OK, MessageBoxImage.Warning);

    // ---- live feed ----------------------------------------------------------

    private void OnLine(string line) => Dispatcher.BeginInvoke(() =>
    {
        if (PauseFeedCheck.IsChecked == true) return;
        _recent.Insert(0, line);
        while (_recent.Count > 300) _recent.RemoveAt(_recent.Count - 1);
    });

    // ---- selection ----------------------------------------------------------

    private void TriggerList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        DetailsScroller.DataContext = Selected;
        DetailsScroller.IsEnabled = Selected != null;
        // PanelCombo only raises SelectionChanged when the panel actually
        // differs — the library/manual gating must re-evaluate every time.
        ApplyPanelVisibility();
        UpdateDurationUx();
        UpdateAnchorUx();
        UpdateLiveLogUx();
        UpdateSoundUx();
    }

    // ---- notification sound picker -------------------------------------------
    // Windows ships ~40 notification wavs in <windir>\Media on every install —
    // a ready sound library with nothing to bundle or copy between machines.

    private sealed record SoundPreset(string Name, string Path)
    {
        public override string ToString() => Name;
    }

    private bool _soundUxLoading;

    private static List<SoundPreset> LoadSoundPresets()
    {
        var items = new List<SoundPreset> { new("(no sound)", "") };
        try
        {
            string media = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");
            items.AddRange(System.IO.Directory.GetFiles(media, "*.wav")
                .Select(f => new SoundPreset(System.IO.Path.GetFileNameWithoutExtension(f), f))
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase));
        }
        catch { /* no Media folder — the combo just offers (no sound) */ }
        return items;
    }

    private void PopulateSoundPresets()
    {
        // Separate lists per combo — two Selectors sharing one IEnumerable
        // share its default collection view, which would sync their selections.
        WarnSoundBox.ItemsSource = LoadSoundPresets();
        FadedSoundBox.ItemsSource = LoadSoundPresets();
        RespawnWarnSoundBox.ItemsSource = LoadSoundPresets();
        RespawnSpawnSoundBox.ItemsSource = LoadSoundPresets();
        InterruptSoundBox.ItemsSource = LoadSoundPresets();
        ResistSoundBox.ItemsSource = LoadSoundPresets();
        ShieldSoundBox.ItemsSource = LoadSoundPresets();
        StanceSoundBox.ItemsSource = LoadSoundPresets();
    }

    private void WarnSound_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_soundUxLoading || Selected is null) return;
        if (WarnSoundBox.SelectedItem is SoundPreset p) Selected.WarnSound = p.Path;
    }

    private void FadedSound_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_soundUxLoading || Selected is null) return;
        if (FadedSoundBox.SelectedItem is SoundPreset p) Selected.FadedSound = p.Path;
    }

    /// <summary>Sync both pickers to the selected trigger: a preset shows by
    /// name, an unknown path leaves the combo blank.</summary>
    private void UpdateSoundUx()
    {
        _soundUxLoading = true;
        SyncSoundCombo(WarnSoundBox, Selected?.WarnSound);
        SyncSoundCombo(FadedSoundBox, Selected?.FadedSound);
        _soundUxLoading = false;
    }

    private static void SyncSoundCombo(System.Windows.Controls.ComboBox box, string? path)
    {
        if (box?.ItemsSource is not List<SoundPreset> items) return;
        box.SelectedItem = items.FirstOrDefault(p =>
            p.Path.Equals(path ?? "", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The live-log capture panel is manual-trigger tooling — library
    /// adds arrive with correct patterns, so it hides for them (and when
    /// nothing is selected).</summary>
    private void UpdateLiveLogUx()
    {
        if (LiveLogGroup is null || LiveLogRow is null) return;
        bool show = Selected is { IsLibrary: false };
        LiveLogGroup.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        LiveLogRow.Height = new GridLength(show ? 210 : 0);
    }

    /// <summary>Title bar carries the face + version + character (+ pet).</summary>
    private void UpdateCharInfo()
    {
        string face = _mode == "triggers" ? "Triggers" : "Settings";
        string title = $"EQL Assistant — {face} · v{UpdateService.CurrentVersion.ToString(3)}";
        string self = _combat.SelfName;
        if (!string.IsNullOrEmpty(self) && self != "You") title += $" · Character: {self}";
        string pet = _config.Overlay.PetName;
        if (!string.IsNullOrWhiteSpace(pet)) title += $" · Pet: {pet}";
        if (Title != title) Title = title;
    }

    private void DurationAuto_Changed(object sender, RoutedEventArgs e) => UpdateDurationUx();

    private bool _anchorUxLoading;

    private void CastAnchor_Changed(object sender, RoutedEventArgs e)
    {
        if (_anchorUxLoading || Selected is null) return;
        Selected.CastAnchored = CastAnchorCheck.IsChecked == true; // explicit from here on
        UpdateAnchorUx();
    }

    /// <summary>The cast-anchor checkbox shows the EFFECTIVE state: an untouched
    /// trigger is on auto — EQL is solo-first, so EVERY library trigger anchors
    /// itself (a groupmate's buff landing on you starts nothing); untick to opt
    /// into group play. Clicking stores an explicit choice.</summary>
    private void UpdateAnchorUx()
    {
        if (CastAnchorCheck is null || CastAnchorHint is null) return;
        if (Selected is null) { CastAnchorHint.Text = ""; return; }

        bool shared = _spellLibrary.IsSharedLanding(Selected.StartPattern);
        bool effective = Selected.CastAnchored
            ?? Selected.Id.StartsWith("lib-", StringComparison.Ordinal);

        _anchorUxLoading = true;
        CastAnchorCheck.IsChecked = effective;
        _anchorUxLoading = false;

        string castLine = $"\"You begin casting {Selected.Name}.\"";
        string sharedNote = shared
            ? " Several spells print this exact landing text (all hastes say the same line), so unticked the bar is a coin flip."
            : "";
        CastAnchorHint.Text = Selected.CastAnchored is null
            ? effective
                ? $"Auto: ON — solo-first: the bar only starts within 15s of your own {castLine} (Quick Buff bursts count). Untick if someone else casts this on you in a group.{sharedNote}"
                : $"Off — manually created triggers fire on any match. Tick to require your own {castLine} first.{sharedNote}"
            : effective
                ? $"On — the bar only starts within 15s of your own {castLine}"
                : $"Off — any matching line starts the bar, including someone else's cast landing on you.{sharedNote}";
    }

    private void Permanent_Changed(object sender, RoutedEventArgs e) => UpdateDurationUx();

    /// <summary>Auto-learn owns the duration: the field is disabled and the
    /// currently-learned value shows beside it. Manual re-enables the field.
    /// A PERMANENT buff owns it harder: no duration at all, the bar shows ∞.</summary>
    private void UpdateDurationUx()
    {
        if (DurationBox is null || DurationEffectiveText is null) return;

        bool permanent = PermanentCheck.IsChecked == true
                         && PermanentCheck.Visibility == Visibility.Visible;
        DurationAutoCheck.IsEnabled = !permanent;
        DurationForgetBtn.IsEnabled = !permanent;

        // The nudge: the library states NO duration for this spell — the one
        // moment the Permanent flag is worth considering (282 of 757 buffs sit
        // at 0, mostly just unstated, so this must stay a hint, never a guess).
        bool zeroDuration = Selected is { } s
            && PermanentCheck.Visibility == Visibility.Visible
            && _spellLibrary.FindByBaseName(SpellDurations.BaseName(s.Name)) is { DurationSec: <= 0 };
        PermanentHint.Visibility = zeroDuration && !permanent
            ? Visibility.Visible : Visibility.Collapsed;
        if (permanent)
        {
            DurationBox.IsEnabled = false;
            DurationEffectiveText.Text = "permanent — the bar shows ∞ until death";
            DurationForgetBtn.Visibility = Visibility.Collapsed;
            return;
        }

        bool auto = DurationAutoCheck.IsChecked == true
                    && DurationAutoCheck.Visibility == Visibility.Visible;
        DurationBox.IsEnabled = !auto;

        if (!auto || Selected is null)
        {
            DurationEffectiveText.Text = "";
            DurationForgetBtn.Visibility = Visibility.Collapsed;
            return;
        }
        double? eff = _durations?.LearnedMaxSeconds(Selected.Name);
        double? raw = _durations?.ObservedMaxSeconds(Selected.Name);
        int n = _durations?.SampleCount(Selected.Name) ?? 0;
        DurationForgetBtn.Visibility = raw is not null ? Visibility.Visible : Visibility.Collapsed;
        string change = "";
        if (eff is not null && _durations?.LastChange(Selected.Name) is { } ch)
            change = ch.From is double f
                ? $" {(ch.To > f ? "▲" : "▼")} from {DurationText.Compact(f)} on {ch.At:dd MMM HH:mm}"
                : $" · first learned {ch.At:dd MMM HH:mm}";
        DurationEffectiveText.Text = eff is { } sec
            ? $"learning → currently {DurationText.Compact(sec)}{change} ({n} samples)"
            : raw is { } r && _durations?.LibraryFloorSeconds(Selected.Name) is { } floor
                // Shared landing/wear-off sentences read short (a lesser regen
                // crossing a Chloroplast) — the evidence shows, but never rules.
                ? $"observed {DurationText.Compact(r)} ignored — below the library's {DurationText.Compact(floor)} ({n} samples)"
                : "learning → nothing observed yet, starts from this value";
        BuildDurationStrip(Selected.Name);
    }

    private static readonly Brush StripBar = new SolidColorBrush(Color.FromRgb(0x3A, 0x45, 0x60));
    private static readonly Brush StripNew = new SolidColorBrush(Color.FromRgb(0x81, 0xC7, 0x84));
    private static readonly Brush StripMax = new SolidColorBrush(Color.FromRgb(0xE8, 0xC1, 0x5A));

    /// <summary>The stored samples as a strip of bars (22 Sep): oldest left,
    /// the newest five's max framed gold, the sample that moved the estimate
    /// green. Hover a bar for its date and seconds.</summary>
    private void BuildDurationStrip(string spell)
    {
        DurationSamplesStrip.Children.Clear();
        var samples = _durations?.SamplesFor(spell) ?? new List<(DateTime, double)>();
        DurationSamplesStrip.Visibility = samples.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (samples.Count == 0) return;
        double max = Math.Max(1, samples.Max(x => x.Seconds));
        var window = samples.Skip(Math.Max(0, samples.Count - 5)).ToList();
        double windowMax = window.Max(x => x.Seconds);
        int maxIdx = samples.Count - 1 - window.AsEnumerable().Reverse().ToList().FindIndex(x => x.Seconds == windowMax);
        var change = _durations?.LastChange(spell);
        for (int i = 0; i < samples.Count; i++)
        {
            var (at, sec) = samples[i];
            bool isChange = change is not null && at == change.At;
            var bar = new Border
            {
                Width = 9, Height = 4 + 20 * (sec / max), Margin = new Thickness(0, 0, 3, 0),
                VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(2, 2, 0, 0),
                Background = isChange ? StripNew : StripBar,
                BorderBrush = i == maxIdx ? StripMax : Brushes.Transparent, BorderThickness = new Thickness(1),
                ToolTip = $"{at:dd MMM yyyy HH:mm} · {DurationText.Compact(sec)}" + (isChange ? " — moved the estimate" : i == maxIdx ? " — the current max" : ""),
            };
            DurationSamplesStrip.Children.Add(bar);
        }
    }

    /// <summary>Owner ruling: a polluted learned number needs a way back —
    /// wipe this spell's samples and let the log teach it again.</summary>
    private void DurationForget_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is null) return;
        _durations?.Forget(Selected.Name);
        UpdateDurationUx();
        Status($"Forgot learned duration for '{Selected.Name}'.");
    }

    // ---- trigger list buttons ----------------------------------------------

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var t = new TriggerEditViewModel { Name = "New Trigger", Category = "Buffs", DurationSeconds = 60 };
        CurrentList.Add(t);
        TriggerList.SelectedItem = t;
        TriggerList.ScrollIntoView(t);
    }


    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is null) return;
        int i = CurrentList.IndexOf(Selected);
        CurrentList.Remove(Selected);
        if (CurrentList.Count > 0)
            TriggerList.SelectedIndex = Math.Min(i, CurrentList.Count - 1);
    }

    // Reorder against the UNDERLYING list (the grouped view's indices differ).
    private void MoveUp_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } sel) return;
        int i = CurrentList.IndexOf(sel);
        if (i > 0) { CurrentList.Move(i, i - 1); TriggerList.SelectedItem = sel; }
    }

    private void MoveDown_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } sel) return;
        int i = CurrentList.IndexOf(sel);
        if (i >= 0 && i < CurrentList.Count - 1) { CurrentList.Move(i, i + 1); TriggerList.SelectedItem = sel; }
    }

    // ---- pattern capture / test --------------------------------------------

    private void UseAsStart_Click(object sender, RoutedEventArgs e) => CaptureInto(isStart: true);
    private void UseAsEnd_Click(object sender, RoutedEventArgs e) => CaptureInto(isStart: false);

    private void CaptureInto(bool isStart)
    {
        if (Selected is null) { Status("Select a trigger first."); return; }
        if (RecentList.SelectedItem is not string line) { Status("Select a log line first."); return; }

        string body = TimestampPrefix.Replace(line, "");
        string pattern = Regex.Escape(body);
        if (isStart) Selected.StartPattern = pattern; else Selected.EndPattern = pattern;
        Status(isStart ? "Filled start pattern." : "Filled end pattern.");
    }

    private void ClearFeed_Click(object sender, RoutedEventArgs e) => _recent.Clear();

    private void Test_Click(object sender, RoutedEventArgs e)
    {
        string line = string.IsNullOrWhiteSpace(TestLineBox.Text)
            ? RecentList.SelectedItem as string ?? ""
            : TestLineBox.Text;
        if (string.IsNullOrWhiteSpace(line)) { TestResult.Text = "Enter or select a line to test."; return; }

        string body = TimestampPrefix.Replace(line, "");
        var hits = new List<string>();
        foreach (var t in CurrentList)
        {
            if (TryMatch(t.StartPattern, body)) hits.Add($"{t.Name} (start)");
            if (!string.IsNullOrWhiteSpace(t.EndPattern) && TryMatch(t.EndPattern, body))
                hits.Add($"{t.Name} (end)");
        }
        TestResult.Text = hits.Count == 0
            ? "No triggers in this loadout match the line."
            : "Matches: " + string.Join(", ", hits);
    }

    private static bool TryMatch(string pattern, string input)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return false;
        try { return Regex.IsMatch(input, pattern); } catch { return false; }
    }

    // ---- alert previews -----------------------------------------------------

    private void WarnSpeak_Click(object sender, RoutedEventArgs e) => Preview(Selected?.WarnSpeak, null);
    private void FadedSpeak_Click(object sender, RoutedEventArgs e) => Preview(Selected?.FadedSpeak, null);
    private void WarnPlay_Click(object sender, RoutedEventArgs e) => Preview(null, Selected?.WarnSound);
    private void FadedPlay_Click(object sender, RoutedEventArgs e) => Preview(null, Selected?.FadedSound);

    private void Preview(string? speak, string? sound)
    {
        if (Selected is null) return;
        if (_alerts.Muted) { Status("Unmute to preview."); return; }
        _alerts.Fire(speak, sound);
    }

    // ---- the GLOBAL spawn-timer notices (one setting for every watched mob) ---

    private void RespawnNotice_Changed(object sender, RoutedEventArgs e) => UpdateRespawnNoticeUx();

    /// <summary>Rows follow their checkbox; the mode picks which input shows
    /// (phrase OR sound preset — one channel, never both).</summary>
    private void UpdateRespawnNoticeUx()
    {
        if (RespawnWarnRow is null || RespawnSpawnRow is null) return;
        RespawnWarnRow.IsEnabled = RespawnWarnOnCheck.IsChecked == true;
        RespawnSpawnRow.IsEnabled = RespawnSpawnOnCheck.IsChecked == true;
        bool wSound = RespawnWarnModeBox.SelectedValue as string == "sound";
        RespawnWarnSpeakBox.Visibility = wSound ? Visibility.Collapsed : Visibility.Visible;
        RespawnWarnSoundBox.Visibility = wSound ? Visibility.Visible : Visibility.Collapsed;
        bool sSound = RespawnSpawnModeBox.SelectedValue as string == "sound";
        RespawnSpawnSpeakBox.Visibility = sSound ? Visibility.Collapsed : Visibility.Visible;
        RespawnSpawnSoundBox.Visibility = sSound ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RespawnWarnTest_Click(object sender, RoutedEventArgs e) =>
        TestRespawnNotice(RespawnWarnModeBox, RespawnWarnSpeakBox, RespawnWarnSoundBox,
            Models.RespawnNotice.DefaultWarnPhrase);

    private void RespawnSpawnTest_Click(object sender, RoutedEventArgs e) =>
        TestRespawnNotice(RespawnSpawnModeBox, RespawnSpawnSpeakBox, RespawnSpawnSoundBox,
            Models.RespawnNotice.DefaultSpawnPhrase);

    /// <summary>Previews with the selected mob's name in {mob} (or a stand-in).</summary>
    private void TestRespawnNotice(System.Windows.Controls.ComboBox mode,
        System.Windows.Controls.TextBox speak, System.Windows.Controls.ComboBox sound,
        Func<string, string> defaultPhrase)
    {
        if (_alerts.Muted) { Status("Unmute to preview."); return; }
        string mob = SelectedRespawn?.Name is { Length: > 0 } n ? n : "Princess Cherista";
        if (mode.SelectedValue as string != "sound")
        {
            var p = Models.RespawnNotice.Payload(true, "speak", speak.Text.Trim(), "", mob, defaultPhrase);
            _alerts.Fire(p?.Speak, null);
        }
        else if (sound.SelectedItem is SoundPreset p && p.Path.Length > 0)
        {
            _alerts.Fire(null, p.Path);
        }
        else
        {
            Status("Pick a sound first.");
        }
    }

    /// <summary>Jump to a sidebar page by its title ("Repop timer", "General", …).</summary>
    public void SelectPage(string title)
    {
        foreach (var item in NavList.Items.OfType<System.Windows.Controls.ListBoxItem>())
            if (string.Equals(item.Content as string, title, StringComparison.OrdinalIgnoreCase))
            {
                item.IsSelected = true;
                return;
            }
    }

    // ---- the window's two faces ----------------------------------------------
    // Owner ask: Triggers should feel like its own window, not a Settings
    // page. One window class keeps the (deeply intertwined) save machinery,
    // but the ⚡ bolt opens it as TRIGGERS (triggers + loadouts only) and the
    // cog's Settings… opens it as SETTINGS (panels + app only).

    private string _mode = "settings";

    private static readonly string[] TriggerFace = { "TRIGGERS", "Triggers", "Loadouts" };

    public void SetMode(string mode)
    {
        _mode = mode;
        bool triggers = mode == "triggers";
        foreach (var item in NavList.Items.OfType<System.Windows.Controls.ListBoxItem>())
        {
            bool trigItem = TriggerFace.Contains(item.Content as string);
            item.Visibility = trigItem == triggers ? Visibility.Visible : Visibility.Collapsed;
        }
        // A selection hidden by the face switch falls to the face's first page.
        if (NavList.SelectedItem is System.Windows.Controls.ListBoxItem sel
            && sel.Visibility != Visibility.Visible)
            SelectPage(triggers ? "Triggers" : "Bars & matrices");
        UpdateCharInfo();
    }

    // ---- sidebar navigation ---------------------------------------------------

    private void NavList_SelectionChanged(object sender,
        System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (FlashPage is null) return; // still initializing
        var byTitle = new Dictionary<string, System.Windows.FrameworkElement>(StringComparer.OrdinalIgnoreCase)
        {
            ["Triggers"] = TriggersPage,
            ["Loadouts"] = LoadoutsPage,
            ["Bars & matrices"] = BarsPage,
            ["Spawn timer"] = RespawnsPage,
            ["DPS + Skills, Procs"] = MeterPage,
            ["Scrolling combat text"] = SctPage,
            ["Flash alerts"] = FlashPage,
            ["Death recap"] = DeathPage,
            ["Condition badges"] = ConditionsPage,
            ["Crowd control"] = CrowdControlPage,
            ["Tradeskills"] = TradeskillsPage,
            ["Incoming damage"] = IncomingPage,
            ["Quest droppers"] = SkyHelperPage,
            ["Cursor ring"] = CursorRingPage,
            ["General"] = GeneralPage,
            ["Log source"] = LogSourcePage,
            ["Sounds & voices"] = SoundsPage,
            ["Data"] = DataPage,
            ["Shortcuts"] = ShortcutsPage,
        };
        if (NavList.SelectedItem is not System.Windows.Controls.ListBoxItem item
            || !byTitle.TryGetValue(item.Content as string ?? "", out var page))
            return;
        foreach (var p in byTitle.Values) p.Visibility = Visibility.Collapsed;
        page.Visibility = Visibility.Visible;
    }

    // ---- contextual details form ---------------------------------------------

    private void PanelCombo_SelectionChanged(object sender,
        System.Windows.Controls.SelectionChangedEventArgs e) => ApplyPanelVisibility();

    /// <summary>
    /// Show only the fields that mean something for the selected "Show in"
    /// type — a repop trigger has no category, color, or rebuff reminder —
    /// and hide the manual-only tooling (Show in, Type, cooldown reducer)
    /// for library triggers, which arrive with all of that predefined.
    /// </summary>
    private void ApplyPanelVisibility()
    {
        if (AlertsGroup is null) return; // still initializing

        string p = PanelCombo.SelectedValue as string ?? Panels.Bars;
        bool bars = p == Panels.Bars;
        bool matrix = p is Panels.SelfBuffs or Panels.TargetDebuffs;
        bool timer = p == Panels.TimerAuto;
        bool flash = p == Panels.Flash;
        bool manual = Selected?.IsLibrary != true;

        static Visibility V(bool show) => show ? Visibility.Visible : Visibility.Collapsed;
        ShowInGroup.Visibility = V(manual);
        CategoryGroup.Visibility = V(bars); // nested in ShowInGroup → manual && bars
        DurationGroup.Visibility = V(bars || matrix || timer);
        EndGroup.Visibility = V(bars || matrix);
        BarsChecksGroup.Visibility = V(bars);
        ReducerGroup.Visibility = V(bars && manual);
        AlertsGroup.Visibility = V(bars || matrix);
        // Flash text is a flash trigger's main field; elsewhere it's a manual
        // power tool (library adds never come with one).
        FlashGroup.Visibility = V(flash || manual);

        DurationLabel.Text = timer ? "Respawn time" : "Duration";
        // Auto-learn is a spell-duration concept — respawn timers don't learn.
        DurationAutoCheck.Visibility = V(bars || matrix);
        DurationAutoHint.Visibility = V(bars || matrix);
        PermanentCheck.Visibility = V(bars || matrix);

        // Cast-anchoring is likewise a spell concept: repop death lines and
        // flash patterns fire on any match.
        AnchorGroup.Visibility = V(bars || matrix);
        UpdateAnchorUx();

        // Reordering only matters for matrix triggers (cells lay out in list
        // order); bars always sort themselves by time left.
        MoveUpBtn.Visibility = V(matrix);
        MoveDownBtn.Visibility = V(matrix);
        UpdateDurationUx();
        StartLabel.Text = timer ? "Death line (regex — starts the repop timer)"
            : flash ? "Pattern (regex — fires the flash)"
            : matrix ? "Start pattern (regex — turns the cell green)"
            : "Start pattern (regex — starts the bar)";
        FlashLabel.Text = flash ? "Flash text (empty = the trigger's name)"
            : "Flash this text on screen when the start pattern matches (optional)";
        PanelHint.Text = timer
            ? "When the pattern matches (e.g. a named mob death), the circular repop watch starts with this respawn time. Also listed in the watch's ☰ preset menu."
            : matrix ? "A red/green cell: green with seconds left while active, red when missing."
            : flash ? "Big screen-center text in the trigger's colour that fades out."
            : "A depleting countdown bar in the bars panel, grouped by category.";
    }

    // ---- settings tab -------------------------------------------------------

    private void LoadSettingsFields()
    {
        ConditionsVisibleCheck.IsChecked = _config.Overlay.ConditionsVisible;
        CharmCardVisibleCheck.IsChecked = _config.Overlay.CharmCardVisible;
        MezPanelVisibleCheck.IsChecked = _config.Overlay.MezPanelVisible;
        CcSpeakCheck.IsChecked = _config.Overlay.CcSpeak;
        {
            var cc = new CrowdControl(_spellLibrary, null);
            int charm = cc.Defs.Count(d => d.Kind == CrowdControl.Kind.Charm), mez = cc.Defs.Count(d => d.Kind == CrowdControl.Kind.Mez);
            int known = cc.Defs.Count(d => d.LandingSuffix.Length > 0);
            CcSpellsText.Text = $"{charm} charm and {mez} mez spells known; {known} carry a landing line, {cc.Defs.Count - known} start as assumed.";
        }
        SkyHelperVisibleCheck.IsChecked = _config.Overlay.SkyHelperVisible;
        SkyHelperCompletedCheck.IsChecked = _config.Overlay.SkyHelperShowCompleted;
        FactionHelperVisibleCheck.IsChecked = _config.Overlay.FactionHelperVisible;
        _soundUxLoading = true;
        InterruptOnCheck.IsChecked = _config.Overlay.InterruptNoticeEnabled;
        InterruptModeBox.SelectedValue = _config.Overlay.InterruptNoticeMode;
        // The default phrase shows IN the box — an empty field reads as broken.
        InterruptSpeakBox.Text = string.IsNullOrWhiteSpace(_config.Overlay.InterruptNoticeSpeak)
            ? "Interrupted!" : _config.Overlay.InterruptNoticeSpeak;
        SyncSoundCombo(InterruptSoundBox, _config.Overlay.InterruptNoticeSound);
        ResistOnCheck.IsChecked = _config.Overlay.ResistNoticeEnabled;
        ResistModeBox.SelectedValue = _config.Overlay.ResistNoticeMode;
        ResistSpeakBox.Text = string.IsNullOrWhiteSpace(_config.Overlay.ResistNoticeSpeak)
            ? "Resisted!" : _config.Overlay.ResistNoticeSpeak;
        SyncSoundCombo(ResistSoundBox, _config.Overlay.ResistNoticeSound);
        ShieldOnCheck.IsChecked = _config.Overlay.ShieldWarnEnabled;
        ShieldDamageBox.Text = (_config.Overlay.ShieldWarnDamage > 0
            ? _config.Overlay.ShieldWarnDamage : DamageShieldWatch.DefaultDamage).ToString(CultureInfo.InvariantCulture);
        ShieldPetsCheck.IsChecked = _config.Overlay.ShieldWarnPets;
        ShieldNoticeCheck.IsChecked = _config.Overlay.ShieldNoticeEnabled;
        ShieldModeBox.SelectedValue = _config.Overlay.ShieldNoticeMode;
        ShieldSpeakBox.Text = string.IsNullOrWhiteSpace(_config.Overlay.ShieldNoticeSpeak)
            ? "Damage shield" : _config.Overlay.ShieldNoticeSpeak;
        SyncSoundCombo(ShieldSoundBox, _config.Overlay.ShieldNoticeSound);
        _soundUxLoading = false;
        UpdateMomentNoticeUx();

        // Sounds & voices: the one speaking voice for every spoken alert.
        LoadVoicePacks();
        VoiceBox.SelectionChanged -= VoiceBox_SelectionChanged;
        VoiceBox.SelectionChanged += VoiceBox_SelectionChanged;
        VoiceBox.ItemsSource = new[] { "(system default)" }
            .Concat(_alerts.InstalledVoices()).ToList();
        VoiceBox.SelectedItem = string.IsNullOrWhiteSpace(_config.Overlay.VoiceName)
            ? "(system default)"
            : ((List<string>)VoiceBox.ItemsSource).FirstOrDefault(v =>
                  v.Equals(_config.Overlay.VoiceName, StringComparison.OrdinalIgnoreCase))
              ?? "(system default)";
        VoiceRateBox.SelectedValue = _config.Overlay.VoiceRate.ToString(CultureInfo.InvariantCulture);
        if (VoiceRateBox.SelectedValue is null) VoiceRateBox.SelectedValue = "0";

        // The global spawn-timer notices — phrase boxes show their {mob}
        // templates instead of standing empty.
        RespawnWarnOnCheck.IsChecked = _config.Overlay.RespawnWarnEnabled;
        RespawnWarnSecondsBox.Text = _config.Overlay.RespawnWarnSeconds.ToString(CultureInfo.InvariantCulture);
        RespawnWarnModeBox.SelectedValue = _config.Overlay.RespawnWarnMode;
        RespawnWarnSpeakBox.Text = string.IsNullOrWhiteSpace(_config.Overlay.RespawnWarnPhrase)
            ? "{mob} spawning soon" : _config.Overlay.RespawnWarnPhrase;
        SyncSoundCombo(RespawnWarnSoundBox, _config.Overlay.RespawnWarnSound);
        RespawnSpawnOnCheck.IsChecked = _config.Overlay.RespawnSpawnEnabled;
        RespawnSpawnModeBox.SelectedValue = _config.Overlay.RespawnSpawnMode;
        RespawnSpawnSpeakBox.Text = string.IsNullOrWhiteSpace(_config.Overlay.RespawnSpawnPhrase)
            ? "{mob} respawn" : _config.Overlay.RespawnSpawnPhrase;
        SyncSoundCombo(RespawnSpawnSoundBox, _config.Overlay.RespawnSpawnSound);
        UpdateRespawnNoticeUx();

        LogDirBox.Text = _config.Log.Directory;
        BuildDiagMinutes();
        FilePatternBox.Text = _config.Log.FilePattern;
        // The live "Following eqlog_…" line moved here from the toolbar —
        // it's diagnostics, not play-time information.
        FollowingText.Text = _logStatus?.Invoke() ?? "";

        WidthBox.Text = _config.Overlay.Width.ToString(CultureInfo.InvariantCulture);
        BarHeightBox.Text = _config.Overlay.BarHeight.ToString(CultureInfo.InvariantCulture);
        FontSizeBox.Text = _config.Overlay.FontSize.ToString(CultureInfo.InvariantCulture);
        WarnBox.Text = _config.Overlay.WarnSeconds.ToString(CultureInfo.InvariantCulture);
        RemindBox.Text = _config.Overlay.RemindIntervalSeconds.ToString(CultureInfo.InvariantCulture);
        OpacityBox.Text = _config.Overlay.Opacity.ToString(CultureInfo.InvariantCulture);
        MatrixColumnsBox.Text = _config.Overlay.MatrixColumns.ToString(CultureInfo.InvariantCulture);
        ShowHeadersCheck.IsChecked = _config.Overlay.ShowCategoryHeaders;
        StartLockedCheck.IsChecked = _config.Overlay.StartLocked;
        ToolbarLabelsCheck.IsChecked = _config.Overlay.ToolbarLabels;
        HideWhenGameAwayCheck.IsChecked = _config.Overlay.HideWhenGameAway;
        ConCardCheck.IsChecked = _config.Overlay.ConCardVisible;
        LoadCursorRingCard();
        DeathRecapCheck.IsChecked = _config.Overlay.DeathRecapAuto;
        StartWithWindowsCheck.IsChecked = IsAutoStartEnabled();
        TimerVisibleCheck.IsChecked = _config.Overlay.TimerVisible;
        MeterVisibleCheck.IsChecked = _config.Overlay.MeterVisible;
        _meterIdle = CombatParser.NormalizeIdle(_config.Overlay.MeterIdleSeconds);
        PaintMeterIdle();
        SkillsVisibleCheck.IsChecked = _config.Overlay.SkillTrackerVisible;
        ProcsVisibleCheck.IsChecked = _config.Overlay.ProcWatcherVisible;
        SkillListBox.Text = string.Join(", ", _config.Overlay.SkillTrackerSkills);
        SctVisibleCheck.IsChecked = _config.Overlay.SctVisible;
        SctProgressCheck.IsChecked = _config.Overlay.SctProgress;
        FlashVisibleCheck.IsChecked = _config.Overlay.FlashVisible;
        PetNameBox.Text = _config.Overlay.PetName;
        FlashFontBox.Text = _config.Overlay.FlashFontSize.ToString(CultureInfo.InvariantCulture);
        FlashWidthBox.Text = _config.Overlay.FlashWidth.ToString(CultureInfo.InvariantCulture);

        SctIncomingCheck.IsChecked = _config.Overlay.SctIncoming;
        SctOutgoingCheck.IsChecked = _config.Overlay.SctOutgoing;
        SctHealsCheck.IsChecked = _config.Overlay.SctHeals;
        SctHealsInCheck.IsChecked = _config.Overlay.SctHealsIn;
        SctPetInCheck.IsChecked = _config.Overlay.SctPetIncoming;
        SctPetOutCheck.IsChecked = _config.Overlay.SctPetOutgoing;
        SctFontBox.Text = _config.Overlay.SctFontSize.ToString(CultureInfo.InvariantCulture);
        SctBigHitBox.Text = _config.Overlay.SctBigHit.ToString(CultureInfo.InvariantCulture);
        SctLaneWidthBox.Text = _config.Overlay.SctLaneWidth.ToString(CultureInfo.InvariantCulture);
        SctLaneHeightBox.Text = _config.Overlay.SctLaneHeight.ToString(CultureInfo.InvariantCulture);
        SctXpLifetimeBox.Text = _config.Overlay.SctXpLifetime.ToString(CultureInfo.InvariantCulture);

        EnemyDotsVisibleCheck.IsChecked = _config.Overlay.EnemyDotsVisible;
        IncomingVisibleCheck.IsChecked = _config.Overlay.IncomingVisible;
        _incomingWindowSec = _config.Overlay.IncomingWindowSec is 10 or 15 ? _config.Overlay.IncomingWindowSec : 15;
        if (_incomingSeg is null)
        {
            _incomingSeg = new Segmented(new[]
            {
                new Segmented.Option("10", "10 s"),
                new Segmented.Option("15", "15 s"),
            }, _incomingWindowSec.ToString(), "#E8C15A");
            _incomingSeg.Margin = new Thickness(0);
            _incomingSeg.Changed += id => _incomingWindowSec = int.Parse(id);
            IncomingWindowHost.Children.Add(_incomingSeg);
        }
        else _incomingSeg.Select(_incomingWindowSec.ToString());
        // Where the chart lives (21 Sep): its own panel or the meter's cap.
        _incomingHome = _config.Overlay.IncomingOnMeter ? "meter" : "panel";
        if (_incomingHomeSeg is null)
        {
            _incomingHomeSeg = new Segmented(new[]
            {
                new Segmented.Option("panel", "Own panel"),
                new Segmented.Option("meter", "Top of the DPS meter"),
            }, _incomingHome, "#E8C15A") { Margin = new Thickness(0) };
            _incomingHomeSeg.Changed += id => _incomingHome = id;
            IncomingHomeHost.Children.Add(_incomingHomeSeg);
        }
        else _incomingHomeSeg.Select(_incomingHome);
        IncomingFoldCheck.IsChecked = _config.Overlay.IncomingFoldQuiet;
        // Tradeskills (21 Sep).
        TsLadderCheck.IsChecked = _config.Overlay.TradeskillLadder;
        TsBagCountsCheck.IsChecked = _config.Overlay.TradeskillBagCounts;
        TsToolbarCheck.IsChecked = _config.Overlay.TradeskillToolbarBtn;
        TsNoticeCheck.IsChecked = _config.Overlay.TradeskillNoticeEnabled;
        TsModeBox.SelectedValue = _config.Overlay.TradeskillNoticeMode;
        TsSpeakBox.Text = string.IsNullOrWhiteSpace(_config.Overlay.TradeskillNoticeSpeak) ? "{item} is trivial" : _config.Overlay.TradeskillNoticeSpeak;
        SyncSoundCombo(TsSoundBox, _config.Overlay.TradeskillNoticeSound);
        BuildTradeskillTable();
        // The wrong-stance notice (14 Sep).
        StanceOnCheck.IsChecked = _config.Overlay.StanceNoticeEnabled;
        StanceModeBox.SelectedValue = _config.Overlay.StanceNoticeMode;
        StanceSpeakBox.Text = string.IsNullOrWhiteSpace(_config.Overlay.StanceNoticeSpeak) ? "Switch to {stance}" : _config.Overlay.StanceNoticeSpeak;
        SyncSoundCombo(StanceSoundBox, _config.Overlay.StanceNoticeSound);
        _stanceShare = _config.Overlay.StanceNoticeShare is 60 or 75 or 90 ? _config.Overlay.StanceNoticeShare : 75;
        _stanceWindowSec = _config.Overlay.StanceNoticeWindowSec is 5 or 10 ? _config.Overlay.StanceNoticeWindowSec : 10;
        if (_stanceShareSeg is null)
        {
            _stanceShareSeg = new Segmented(new[]
            {
                new Segmented.Option("60", "60%"),
                new Segmented.Option("75", "75%"),
                new Segmented.Option("90", "90%"),
            }, _stanceShare.ToString(), "#E8C15A") { Margin = new Thickness(0) };
            _stanceShareSeg.Changed += id => _stanceShare = int.Parse(id);
            StanceShareHost.Children.Add(_stanceShareSeg);
            _stanceWindowSeg = new Segmented(new[]
            {
                new Segmented.Option("5", "5 s"),
                new Segmented.Option("10", "10 s"),
            }, _stanceWindowSec.ToString(), "#E8C15A") { Margin = new Thickness(0) };
            _stanceWindowSeg.Changed += id => _stanceWindowSec = int.Parse(id);
            StanceWindowHost.Children.Add(_stanceWindowSeg);
        }
        else
        {
            _stanceShareSeg.Select(_stanceShare.ToString());
            _stanceWindowSeg!.Select(_stanceWindowSec.ToString());
        }
        UpdateMomentNoticeUx();
        EnemyDotsGroupBox.SelectedValue = _config.Overlay.EnemyDotsGroupByMob ? "mob" : "spell";
        EnemyDotsAnchorBox.SelectedValue = (_configService.LoadPlacement("enemyDots")?.Anchor ?? Anchor.TopLeft).ToString();
        RemindersAnchorBox.SelectedValue = (_configService.LoadPlacement("reminders")?.Anchor ?? Anchor.TopLeft).ToString();
        BarsAnchorBox.SelectedValue = (_configService.LoadPlacement("main")?.Anchor ?? Anchor.TopLeft).ToString();
        SelfAnchorBox.SelectedValue = (_configService.LoadPlacement("selfMatrix")?.Anchor ?? Anchor.TopLeft).ToString();
        TargetAnchorBox.SelectedValue = (_configService.LoadPlacement("targetDebuffs")?.Anchor ?? Anchor.TopLeft).ToString();
        TimerAnchorBox.SelectedValue = (_configService.LoadPlacement("timer")?.Anchor ?? Anchor.TopRight).ToString();
        MeterAnchorBox.SelectedValue = (_configService.LoadPlacement("meter")?.Anchor ?? Anchor.TopRight).ToString();
        FlashAnchorBox.SelectedValue = (_configService.LoadPlacement("flash")?.Anchor ?? Anchor.TopLeft).ToString();
    }

    private void ApplyAnchor(string panel, System.Windows.Controls.ComboBox combo)
    {
        if (combo.SelectedValue is string s && Enum.TryParse<Anchor>(s, out var a))
            _configService.SetPanelAnchor(panel, a);
    }

    // ---- interrupt / resist notice UX ---------------------------------------

    private void MomentNotice_Changed(object sender, RoutedEventArgs e) => UpdateMomentNoticeUx();

    /// <summary>Rows follow their checkbox; the mode picks which input shows
    /// (sound preset OR phrase — one channel, never both).</summary>
    private void UpdateMomentNoticeUx()
    {
        if (InterruptRow is null || ResistRow is null) return;
        InterruptRow.IsEnabled = InterruptOnCheck.IsChecked == true;
        ResistRow.IsEnabled = ResistOnCheck.IsChecked == true;
        bool iSound = InterruptModeBox.SelectedValue as string != "speak";
        InterruptSoundBox.Visibility = iSound ? Visibility.Visible : Visibility.Collapsed;
        InterruptSpeakBox.Visibility = iSound ? Visibility.Collapsed : Visibility.Visible;
        bool rSound = ResistModeBox.SelectedValue as string != "speak";
        ResistSoundBox.Visibility = rSound ? Visibility.Visible : Visibility.Collapsed;
        ResistSpeakBox.Visibility = rSound ? Visibility.Collapsed : Visibility.Visible;
        if (ShieldBlock is not null && ShieldRow is not null && ShieldSoundBox is not null && ShieldSpeakBox is not null)
        {
            ShieldBlock.IsEnabled = ShieldOnCheck.IsChecked == true;
            ShieldRow.IsEnabled = ShieldNoticeCheck.IsChecked == true;
            bool dSound = ShieldModeBox.SelectedValue as string != "speak";
            ShieldSoundBox.Visibility = dSound ? Visibility.Visible : Visibility.Collapsed;
            ShieldSpeakBox.Visibility = dSound ? Visibility.Collapsed : Visibility.Visible;
        }
        if (StanceRow is null) return;
        StanceRow.IsEnabled = StanceOnCheck.IsChecked == true;
        bool sSound = StanceModeBox.SelectedValue as string != "speak";
        StanceSoundBox.Visibility = sSound ? Visibility.Visible : Visibility.Collapsed;
        StanceSpeakBox.Visibility = sSound ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>The nine tradeskills with their learned values; a box per skill for the ones the log never saw.</summary>
    private void BuildTradeskillTable()
    {
        TsSkillsHost.Children.Clear();
        _tsBoxes.Clear();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int r = 0;
        foreach (string name in TradeskillData.Names)
        {
            grid.RowDefinitions.Add(new RowDefinition());
            int? v = TradeskillValue?.Invoke(name);
            var label = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 0, 3) };
            Grid.SetRow(label, r); Grid.SetColumn(label, 0); grid.Children.Add(label);
            var box = new TextBox { Text = v?.ToString() ?? "", Width = 60, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 2), ToolTip = "Your skill value — blank = unknown" };
            Grid.SetRow(box, r); Grid.SetColumn(box, 1); grid.Children.Add(box);
            _tsBoxes[name] = box;
            var hint = new TextBlock
            {
                Text = v is null ? "? — not seen in the log yet" : "learned from the log",
                Style = (Style)FindResource("Hint"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
            };
            Grid.SetRow(hint, r); Grid.SetColumn(hint, 2); grid.Children.Add(hint);
            r++;
        }
        TsSkillsHost.Children.Add(grid);
    }

    /// <summary>Save: hand-typed skill values go to the engine (only what changed).</summary>
    private void PushTradeskillValues()
    {
        if (TradeskillValueSet is null) return;
        foreach (var (name, box) in _tsBoxes)
        {
            string t = box.Text.Trim();
            int? was = TradeskillValue?.Invoke(name);
            if (t.Length == 0) { if (was is not null) TradeskillValueSet(name, 0); continue; }
            if (int.TryParse(t, out int v) && v > 0 && v <= 400 && v != was) TradeskillValueSet(name, v);
        }
    }

    private void TsTest_Click(object sender, RoutedEventArgs e)
    {
        if (_alerts.Muted) { Status("Unmute to preview."); return; }
        if (TsModeBox.SelectedValue as string == "speak")
            _alerts.Fire(MainWindow.TradeskillPhrase(TsSpeakBox.Text, "Metal Bits"), null);
        else if (TsSoundBox.SelectedItem is SoundPreset p && p.Path.Length > 0)
            _alerts.Fire(null, p.Path);
    }

    private void StanceTest_Click(object sender, RoutedEventArgs e)
    {
        if (_alerts.Muted) { Status("Unmute to preview."); return; }
        if (StanceModeBox.SelectedValue as string == "speak")
            _alerts.Fire(MainWindow.StancePhrase(StanceSpeakBox.Text, "mage hunter"), null);
        else if (StanceSoundBox.SelectedItem is SoundPreset p && p.Path.Length > 0)
            _alerts.Fire(null, p.Path);
    }

    /// <summary>The damage shield trigger value as typed: a whole number 1 … 9,999, else the default.</summary>
    private int ShieldDamage() =>
        int.TryParse(ShieldDamageBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v > 0
            ? Math.Min(v, 9999) : DamageShieldWatch.DefaultDamage;

    private void ShieldLess_Click(object sender, RoutedEventArgs e) =>
        ShieldDamageBox.Text = Math.Max(1, ShieldDamage() - 5).ToString(CultureInfo.InvariantCulture);

    private void ShieldMore_Click(object sender, RoutedEventArgs e) =>
        ShieldDamageBox.Text = Math.Min(9999, ShieldDamage() + 5).ToString(CultureInfo.InvariantCulture);

    private void ShieldTest_Click(object sender, RoutedEventArgs e) =>
        TestMomentNotice(ShieldModeBox, ShieldSpeakBox, ShieldSoundBox, "Damage shield");

    private void InterruptTest_Click(object sender, RoutedEventArgs e) =>
        TestMomentNotice(InterruptModeBox, InterruptSpeakBox, InterruptSoundBox, "Interrupted!");

    private void ResistTest_Click(object sender, RoutedEventArgs e) =>
        TestMomentNotice(ResistModeBox, ResistSpeakBox, ResistSoundBox, "Resisted!");

    private void TestMomentNotice(System.Windows.Controls.ComboBox mode,
        System.Windows.Controls.TextBox speak, System.Windows.Controls.ComboBox sound, string def)
    {
        if (_alerts.Muted) { Status("Unmute to preview."); return; }
        if (mode.SelectedValue as string == "speak")
            _alerts.Fire(string.IsNullOrWhiteSpace(speak.Text) ? def : speak.Text.Trim(), null);
        else if (sound.SelectedItem is SoundPreset p && p.Path.Length > 0)
            _alerts.Fire(null, p.Path);
        else
            Status("Pick a sound first.");
    }

    // ---- sounds & voices ------------------------------------------------------

    /// <summary>Applies the pick right away and says a line in it — hearing
    /// the actual voice beats reading its name. Save persists the choice.</summary>
    private void VoiceTest_Click(object sender, RoutedEventArgs e)
    {
        if (_alerts.Muted) { Status("Unmute to preview."); return; }
        string name = VoiceBox.SelectedItem as string is "(system default)" or null
            ? "" : (string)VoiceBox.SelectedItem;
        int rate = int.TryParse(VoiceRateBox.SelectedValue as string, out int r) ? r : 0;
        _alerts.ApplyVoice(name, rate);
        _alerts.Speak("Kurven the Cruel respawn");
    }

    /// <summary>One-click natural-voice setup: fetch the adapter's LATEST
    /// official release (we bundle nothing — no stale copy, no COM DLLs in
    /// our download), unpack it into a PERMANENT home (its DLLs must stay
    /// where registered — the project's own rule, which also rules out temp)
    /// and open its installer. The admin prompt and the Install click stay
    /// with the user — a system-wide change should never be silent.</summary>
    private async void VoiceAdapterSetup_Click(object sender, RoutedEventArgs e)
    {
        var btn = (System.Windows.Controls.Button)sender;
        btn.IsEnabled = false;
        try
        {
            VoiceAdapterStatus.Text = "Fetching the latest release…";
            using var http = new System.Net.Http.HttpClient();
            http.DefaultRequestHeaders.UserAgent.ParseAdd("EQL-Assistant");
            string json = await http.GetStringAsync(
                "https://api.github.com/repos/gexgd0419/NaturalVoiceSAPIAdapter/releases/latest");
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            string tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "latest";
            string wanted = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture
                == System.Runtime.InteropServices.Architecture.Arm64 ? "ARM64" : "x86_x64";
            string? url = null, assetName = null;
            foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
            {
                string n = a.GetProperty("name").GetString() ?? "";
                if (n.Contains(wanted, StringComparison.OrdinalIgnoreCase)
                    && n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    url = a.GetProperty("browser_download_url").GetString();
                    assetName = n;
                    break;
                }
            }
            if (url is null || assetName is null)
            {
                VoiceAdapterStatus.Text = "No matching download in the latest release — use the project page instead.";
                return;
            }

            string home = System.IO.Path.Combine(_configService.ConfigDirectory, "voice-adapter", tag);
            VoiceAdapterStatus.Text = $"Downloading {assetName}…";
            byte[] zip = await http.GetByteArrayAsync(url);
            System.IO.Directory.CreateDirectory(home);
            string zipPath = System.IO.Path.Combine(home, assetName);
            await System.IO.File.WriteAllBytesAsync(zipPath, zip);
            VoiceAdapterStatus.Text = "Unpacking…";
            System.IO.Compression.ZipFile.ExtractToDirectory(zipPath, home, overwriteFiles: true);
            try { System.IO.File.Delete(zipPath); } catch { /* tidy-up only */ }

            string? installer = System.IO.Directory
                .GetFiles(home, "Installer.exe", System.IO.SearchOption.AllDirectories)
                .FirstOrDefault();
            if (installer is null)
            {
                VoiceAdapterStatus.Text = "Installer.exe not found in the download — use the project page instead.";
                return;
            }
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(installer) { UseShellExecute = true });
            VoiceAdapterStatus.Text = $"Installer opened ({tag}). Click Install there — Windows asks for admin — "
                + "then restart EQL Assistant and the natural voices appear in the picker above. "
                + "The files live in the app's config folder; leave them in place.";
            Log.Info($"Voice adapter {tag} downloaded to '{home}', installer launched.");
        }
        catch (Exception ex)
        {
            VoiceAdapterStatus.Text = "Setup failed: " + ex.Message + " — the project page button still works.";
            Log.Error("Voice adapter setup failed", ex);
        }
        finally
        {
            btn.IsEnabled = true;
        }
    }

    private void VoiceAdapter_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                "https://github.com/gexgd0419/NaturalVoiceSAPIAdapter") { UseShellExecute = true });
        }
        catch { /* no browser is not our problem to solve */ }
    }

    private void BrowseLogDir_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select your log folder" };
        if (!string.IsNullOrWhiteSpace(LogDirBox.Text)) dlg.InitialDirectory = LogDirBox.Text;
        if (dlg.ShowDialog(this) == true) LogDirBox.Text = dlg.FolderName;
    }

    // ---- save ---------------------------------------------------------------

    /// <summary>Every loadout's triggers as definitions; with an error sink,
    /// each pattern is also compile-checked (the save-time validation).</summary>
    private List<Loadout> BuildLoadouts(List<string>? errors)
    {
        var loadouts = new List<Loadout>();
        foreach (var name in _order)
        {
            var defs = new List<TriggerDefinition>();
            foreach (var vm in _byName[name])
            {
                var d = vm.ToDefinition();
                if (errors is not null)
                {
                    try { ConfigService.CompileOne(d); }
                    catch (ArgumentException ex) { errors.Add($"  • [{name}] {d.Name}: {ex.Message}"); }
                }
                defs.Add(d);
            }
            loadouts.Add(new Loadout { Name = name, Triggers = defs });
        }
        return loadouts;
    }

    // ---- DPS page: a fight ends after 5 · 10 · 15 quiet seconds ----
    private int _meterIdle = 10;
    private static readonly Brush IdleOnBg = new SolidColorBrush(Color.FromRgb(0x16, 0x28, 0x3E));
    private static readonly Brush IdleOnFg = new SolidColorBrush(Color.FromRgb(0x4F, 0xC3, 0xF7));
    private static readonly Brush IdleOffFg = new SolidColorBrush(Color.FromRgb(0x7F, 0x93, 0xAD));

    private void PaintMeterIdle()
    {
        foreach (var pill in new[] { MeterIdle5, MeterIdle10, MeterIdle15 })
        {
            bool on = (string)pill.Tag == _meterIdle.ToString(CultureInfo.InvariantCulture);
            pill.Background = on ? IdleOnBg : Brushes.Transparent;
            ((TextBlock)pill.Child).Foreground = on ? IdleOnFg : IdleOffFg;
        }
    }

    private void MeterIdle_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _meterIdle = int.Parse((string)((Border)sender).Tag, CultureInfo.InvariantCulture);
        PaintMeterIdle();
    }

    internal int MeterIdleForTest => _meterIdle;

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        // Validate every trigger in every loadout.
        var errors = new List<string>();
        var loadouts = BuildLoadouts(errors);

        if (errors.Count > 0)
        {
            MessageBox.Show("Fix these invalid regex patterns before saving:\n\n" +
                string.Join("\n", errors), "Invalid pattern",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var cfg = BuildConfigFromUi();

        try
        {
            foreach (var lo in loadouts) _configService.SaveLoadout(lo);
            _configService.SyncDeleteLoadouts(_order);
            _configService.SaveSettings(cfg);
            _configService.SaveRespawns(_respawns.Select(r => r.ToEntry())
                .Where(r => !string.IsNullOrWhiteSpace(r.Name)).ToList());
        }
        catch (Exception ex)
        {
            MessageBox.Show("Couldn't write files:\n" + ex.Message, "Save failed",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        ApplyAutoStart(StartWithWindowsCheck.IsChecked == true);

        // Persist panel anchors (offsets are preserved) before the overlay re-applies.
        ApplyAnchor("main", BarsAnchorBox);
        ApplyAnchor("enemyDots", EnemyDotsAnchorBox);
        ApplyAnchor("reminders", RemindersAnchorBox);
        ApplyAnchor("selfMatrix", SelfAnchorBox);
        ApplyAnchor("targetDebuffs", TargetAnchorBox);
        ApplyAnchor("timer", TimerAnchorBox);
        ApplyAnchor("meter", MeterAnchorBox);
        ApplyAnchor("flash", FlashAnchorBox);

        _config = cfg;
        _onApplied(_currentName);
        _cleanFingerprint = Fingerprint(); // this IS the saved state now
        UpdateDirtyCta(clean: true);
        Status($"Saved {loadouts.Count} loadout(s). Active: {_currentName}.");
    }

    /// <summary>The AppConfig exactly as Save would write it, read from the UI
    /// (shared by the save and the dirty-check fingerprint).</summary>
    private AppConfig BuildConfigFromUi()
    {
        PushTradeskillValues();
        return new AppConfig
        {
            CharacterName = _config.CharacterName, // auto-detected; hand-editable in config.json only
            ActiveLoadout = _currentName,
            Log =
            {
                Directory = LogDirBox.Text.Trim(),
                FilePattern = string.IsNullOrWhiteSpace(FilePatternBox.Text) ? "eqlog_*.txt" : FilePatternBox.Text.Trim(),
                PollIntervalMs = _config.Log.PollIntervalMs,
            },
            Overlay =
            {
                Left = _config.Overlay.Left,
                Top = _config.Overlay.Top,
                Locked = _config.Overlay.Locked,
                Width = ParseOr(WidthBox.Text, _config.Overlay.Width),
                BarHeight = ParseOr(BarHeightBox.Text, _config.Overlay.BarHeight),
                FontSize = ParseOr(FontSizeBox.Text, _config.Overlay.FontSize),
                WarnSeconds = ParseOr(WarnBox.Text, _config.Overlay.WarnSeconds),
                RemindIntervalSeconds = ParseOr(RemindBox.Text, _config.Overlay.RemindIntervalSeconds),
                Opacity = Math.Clamp(ParseOr(OpacityBox.Text, _config.Overlay.Opacity), 0.1, 1.0),
                MatrixColumns = Math.Max(1, (int)ParseOr(MatrixColumnsBox.Text, _config.Overlay.MatrixColumns)),
                ShowCategoryHeaders = ShowHeadersCheck.IsChecked == true,
                StartLocked = StartLockedCheck.IsChecked == true,
                CursorRingVisible = CursorRingCheck.IsChecked == true,
                CursorRingSize = (int)Math.Round(CursorRingSizeSlider.Value),
                CursorRingThickness = Math.Round(CursorRingThicknessSlider.Value, 1),
                CursorRingColor = _ringColor,
                HideWhenGameAway = HideWhenGameAwayCheck.IsChecked == true,
                ConCardVisible = ConCardCheck.IsChecked == true,
                Muted = MuteCheck.IsChecked == true,
                VoiceName = VoiceBox.SelectedItem as string is "(system default)" or null
                    ? "" : (string)VoiceBox.SelectedItem,
                VoiceRate = int.TryParse(VoiceRateBox.SelectedValue as string, out int vr) ? vr : 0,
                DeathRecapAuto = DeathRecapCheck.IsChecked == true,
                ToolbarVisible = _config.Overlay.ToolbarVisible, // tray-toggled — carried through
                ToolbarLabels = ToolbarLabelsCheck.IsChecked == true,
                BarsVisible = _config.Overlay.BarsVisible,       // tray-toggled — carried through
                SelfMatrixVisible = _config.Overlay.SelfMatrixVisible,     // tray-toggled
                TargetMatrixVisible = _config.Overlay.TargetMatrixVisible, // tray-toggled
                RemindersVisible = _config.Overlay.RemindersVisible,       // tray-toggled
                EnemyDotsVisible = EnemyDotsVisibleCheck.IsChecked == true,
                IncomingVisible = IncomingVisibleCheck.IsChecked == true,
                IncomingWindowSec = _incomingWindowSec,
                IncomingOnMeter = _incomingHome == "meter",
                IncomingFoldQuiet = IncomingFoldCheck.IsChecked == true,
                TradeskillOpen = _config.Overlay.TradeskillOpen, // picked on the card — carried through
                TradeskillVisible = _config.Overlay.TradeskillVisible, // anvil-toggled — carried through
                TradeskillLadder = TsLadderCheck.IsChecked == true,
                TradeskillBagCounts = TsBagCountsCheck.IsChecked == true,
                TradeskillToolbarBtn = TsToolbarCheck.IsChecked == true,
                TradeskillNoticeEnabled = TsNoticeCheck.IsChecked == true,
                TradeskillNoticeMode = TsModeBox.SelectedValue as string ?? "speak",
                TradeskillNoticeSpeak = TsSpeakBox.Text.Trim(),
                TradeskillNoticeSound = (TsSoundBox.SelectedItem as SoundPreset)?.Path ?? _config.Overlay.TradeskillNoticeSound,
                StanceNoticeEnabled = StanceOnCheck.IsChecked == true,
                StanceNoticeShare = _stanceShare,
                StanceNoticeWindowSec = _stanceWindowSec,
                StanceNoticeMode = StanceModeBox.SelectedValue as string ?? "speak",
                StanceNoticeSpeak = StanceSpeakBox.Text.Trim(),
                StanceNoticeSound = (StanceSoundBox.SelectedItem as SoundPreset)?.Path ?? _config.Overlay.StanceNoticeSound,
                EnemyDotsGroupByMob = EnemyDotsGroupBox.SelectedValue as string != "spell",
                ConditionsVisible = ConditionsVisibleCheck.IsChecked == true,
                CharmCardVisible = CharmCardVisibleCheck.IsChecked == true,
                MezPanelVisible = MezPanelVisibleCheck.IsChecked == true,
                CcSpeak = CcSpeakCheck.IsChecked == true,
                SkyHelperVisible = SkyHelperVisibleCheck.IsChecked == true,
                TrackedCardsVisible = _config.Overlay.TrackedCardsVisible, // Panels-toggled — carried through
                SkyHelperShowCompleted = SkyHelperCompletedCheck.IsChecked == true,
                FactionHelperVisible = FactionHelperVisibleCheck.IsChecked == true,
                InterruptNoticeEnabled = InterruptOnCheck.IsChecked == true,
                InterruptNoticeMode = InterruptModeBox.SelectedValue as string ?? "sound",
                InterruptNoticeSpeak = InterruptSpeakBox.Text.Trim(),
                InterruptNoticeSound = (InterruptSoundBox.SelectedItem as SoundPreset)?.Path
                    ?? _config.Overlay.InterruptNoticeSound,
                ShieldWarnEnabled = ShieldOnCheck.IsChecked == true,
                ShieldWarnDamage = ShieldDamage(),
                ShieldWarnPets = ShieldPetsCheck.IsChecked == true,
                ShieldNoticeEnabled = ShieldNoticeCheck.IsChecked == true,
                ShieldNoticeMode = ShieldModeBox.SelectedValue as string ?? "speak",
                ShieldNoticeSpeak = ShieldSpeakBox.Text.Trim(),
                ShieldNoticeSound = (ShieldSoundBox.SelectedItem as SoundPreset)?.Path
                    ?? _config.Overlay.ShieldNoticeSound,
                ResistNoticeEnabled = ResistOnCheck.IsChecked == true,
                ResistNoticeMode = ResistModeBox.SelectedValue as string ?? "sound",
                ResistNoticeSpeak = ResistSpeakBox.Text.Trim(),
                ResistNoticeSound = (ResistSoundBox.SelectedItem as SoundPreset)?.Path
                    ?? _config.Overlay.ResistNoticeSound,
                RespawnWarnEnabled = RespawnWarnOnCheck.IsChecked == true,
                RespawnWarnSeconds = double.TryParse(RespawnWarnSecondsBox.Text,
                    NumberStyles.Float, CultureInfo.InvariantCulture, out double rws) && rws > 0 ? rws : 15,
                RespawnWarnMode = RespawnWarnModeBox.SelectedValue as string ?? "speak",
                RespawnWarnPhrase = RespawnWarnSpeakBox.Text.Trim(),
                RespawnWarnSound = (RespawnWarnSoundBox.SelectedItem as SoundPreset)?.Path
                    ?? _config.Overlay.RespawnWarnSound,
                RespawnSpawnEnabled = RespawnSpawnOnCheck.IsChecked == true,
                RespawnSpawnMode = RespawnSpawnModeBox.SelectedValue as string ?? "speak",
                RespawnSpawnPhrase = RespawnSpawnSpeakBox.Text.Trim(),
                RespawnSpawnSound = (RespawnSpawnSoundBox.SelectedItem as SoundPreset)?.Path
                    ?? _config.Overlay.RespawnSpawnSound,
                MeterSoloMode = _config.Overlay.MeterSoloMode,           // meter-toggled
                SessionStatsVisible = _config.Overlay.SessionStatsVisible,       // tray-toggled
                SessionStatsSlice = _config.Overlay.SessionStatsSlice,           // panel-toggled
                SessionStatsExactTier = _config.Overlay.SessionStatsExactTier,   // panel-toggled
                SessionStatsActiveBasis = _config.Overlay.SessionStatsActiveBasis, // panel-toggled
                SessionStatsResetAt = _config.Overlay.SessionStatsResetAt,         // the panel's RESET key
                TimerSeconds = _config.Overlay.TimerSeconds, // not edited here — carried through
                TimerVisible = TimerVisibleCheck.IsChecked == true,
                MeterVisible = MeterVisibleCheck.IsChecked == true,
                MeterIdleSeconds = _meterIdle,
                MeterMinimized = _config.Overlay.MeterMinimized,         // meter-toggled
                MeterSelfFolded = _config.Overlay.MeterSelfFolded,       // meter-toggled — carried through (a save used to re-fold it)
                SkillTrackerVisible = SkillsVisibleCheck.IsChecked == true,
                ProcWatcherVisible = ProcsVisibleCheck.IsChecked == true,
                SkillTrackerSkills = SkillListBox.Text
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                PetName = PetNameBox.Text.Trim(),
                FlashVisible = FlashVisibleCheck.IsChecked == true,
                FlashFontSize = Math.Clamp(ParseOr(FlashFontBox.Text, _config.Overlay.FlashFontSize), 10, 200),
                FlashWidth = Math.Clamp(ParseOr(FlashWidthBox.Text, _config.Overlay.FlashWidth), 200, 3000),
                SctVisible = SctVisibleCheck.IsChecked == true,
                SctIncoming = SctIncomingCheck.IsChecked == true,
                SctOutgoing = SctOutgoingCheck.IsChecked == true,
                SctHeals = SctHealsCheck.IsChecked == true,
                SctHealsIn = SctHealsInCheck.IsChecked == true,
                SctPetIncoming = SctPetInCheck.IsChecked == true,
                SctPetOutgoing = SctPetOutCheck.IsChecked == true,
                SctProgress = SctProgressCheck.IsChecked == true,
                SctFontSize = Math.Clamp(ParseOr(SctFontBox.Text, _config.Overlay.SctFontSize), 10, 72),
                SctBigHit = Math.Max(0, ParseOr(SctBigHitBox.Text, _config.Overlay.SctBigHit)),
                SctLaneWidth = Math.Clamp(ParseOr(SctLaneWidthBox.Text, _config.Overlay.SctLaneWidth), 80, 800),
                SctLaneHeight = Math.Clamp(ParseOr(SctLaneHeightBox.Text, _config.Overlay.SctLaneHeight), 100, 1500),
                SctXpLifetime = Math.Clamp(ParseOr(SctXpLifetimeBox.Text, _config.Overlay.SctXpLifetime), 1, 15),
            },
        };
    }

    // ---- start with Windows (HKCU Run key) -----------------------------------

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "EQL_Assistant";

    private static bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(RunValueName) is string;
        }
        catch { return false; }
    }

    private static void ApplyAutoStart(bool enable)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null) return;
            if (enable && Environment.ProcessPath is { } exe)
                key.SetValue(RunValueName, $"\"{exe}\"");
            else if (!enable)
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
        }
        catch (Exception ex)
        {
            Log.Warn("Start-with-Windows setting failed: " + ex.Message);
        }
    }

    private static double ParseOr(string text, double fallback) =>
        double.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Status(string msg) => StatusText.Text = msg;
}
