using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using EQLOverlay.Interop;
using EQLOverlay.Models;
using EQLOverlay.Services;
using EQLOverlay.ViewModels;
using EQLOverlay.Views;

namespace EQLOverlay;

public partial class MainWindow : Window
{
    private readonly ConfigService _configService = new();
    private readonly AlertService _alerts = new();
    private readonly LogBus _logBus = new();
    private AppConfig _config = new();
    private TriggerEngine _engine = null!;
    private OverlayViewModel _vm = null!;
    private LogWatcher? _watcher;
    private TriggerManagerWindow? _manager;
    private MatrixWindow? _selfMatrix;
    private MatrixWindow? _targetMatrix;
    private TimerWindow? _timer;
    private FlashWindow? _flash;
    private MeterWindow? _meter;
    private EnemyDotsWindow? _enemyDotsWin;
    private IncomingWindow? _incomingWin;
    private readonly IncomingWatch _incoming = new();
    private CharmWindow? _charmWin;
    private MezWindow? _mezWin;
    private CrowdControl _cc = null!;
    private CharmBook _charms = null!;
    // The tradeskill helper (21 Sep): the wiki ladders + the combine engine + the card you open on purpose.
    private readonly TradeskillData _tsData = new();
    private TradeskillWatch _tradeskills = null!;
    private TradeskillWindow? _tsWin;
    // Race unlocks (22 Sep): the dumps + the log's faction lines; the Races tab and the faction helper card.
    private RaceBook _races = null!;
    private SpellYield _yield = null!;
    private bool _yieldBusy;
    private FactionHelperWindow? _factionWin;
    private ToolsWindow? _toolsWin;
    private LevelingBook _leveling = null!; // where you level fastest — the Tools → Leveling page
    private LevelingBook? _levelingReplay;  // the reparse's own reader over the same book
    private Statistics _stats = null!; // built with the other books, not in the constructor
    private (string Path, DateTime Stamp, List<InventoryStore.CarryRow> Rows, InventoryStore.Dump Dump)? _dumpCache;
    // Toolbar news badges (21 Sep): live drops / raid kills since their window was last opened.
    private int _lootNew, _raidNew;
    private bool _badgeHooks;
    private MoteTickerWindow? _moteTickerWin;
    private ConditionsWindow? _conditionsWin;
    private SkyHelperWindow? _skyHelperWin;
    private SkyHelperWindow? _trackedWin;
    private SkyHelper _skyHelper = null!;
    private SessionStatsWindow? _sessionWin;
    private RemindersWindow? _remindersWin;
    private ConditionWatcher _conditions = null!;
    private readonly DamageShieldWatch _shields = new();
    private readonly SessionStats _session = new();
    private readonly CombatParser _combat = new();
    private RaidKills _raids = null!;
    private LootTracker _loot = null!;
    private SkyQuests _skyQuests = null!;
    private QuestLines _questLines = null!;
    private ResistBook _resists = null!;
    private SpellLibrary _spellLib = null!;
    private SpellDurations _durations = null!;
    private RaidKillsWindow? _raidsWindow;
    private readonly Dictionary<CombatParser.SctKind, SctLaneWindow> _sctLanes = new();
    private PanelPlacement? _mainPlacement;
    private bool _userHidden;   // the whole-overlay hide (Ctrl+Alt+H, tray)
    private bool _gameAway;     // the game-focus watch (Manager → General)
    private bool _panelsHidden; // the toolbar's eye: panels off, toolbar stays
    private bool _hidden => _userHidden || _gameAway || _panelsHidden; // what every panel reads
    private readonly GameAwayTracker _gameAwayTracker = new();
    private System.Windows.Threading.DispatcherTimer? _focusTimer;
    private bool _timerHidden;
    private bool _meterHidden;
    private bool _skillsHidden;
    private bool _flashHidden;
    private bool _sctHidden;
    private bool _suppressSct;   // true while replaying old lines (catch-up)
    private System.Windows.Forms.NotifyIcon? _tray;

    /// <summary>Set by self-tests so they never persist window position/lock.</summary>
    internal bool SuppressStatePersistence;

    private nint _hwnd;

    // Hotkey ids.
    private const int HK_LOCK    = 1;
    private const int HK_TEST    = 4;
    private const int HK_HIDE    = 5;
    private const int HK_MUTE    = 7;
    private const int HK_QUIT    = 9;
    private const int HK_REPOP   = 10;
    private const int HK_METER   = 11;
    private const int HK_SCT     = 12;
    private const int HK_PANELS  = 13;

    private static readonly Brush UnlockedBackdrop =
        new SolidColorBrush(Color.FromArgb(0x30, 0x0A, 0x0E, 0x14));

    public MainWindow()
    {
        InitializeComponent();
        Opacity = 0;   // nothing of the bars shows before the update check is through (see OnLoaded)
        Loaded += OnLoaded;
        SourceInitialized += OnSourceInitialized;
        Closing += OnClosing;
    }

    /// <summary>The update check comes BEFORE anything is built (owner, 2 Jan: the panels all came up and
    /// then closed again for the update). Nothing but this window — empty, transparent — exists yet.</summary>
    private async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        // This window IS the buff bars, and unlocked it wears its drag handle: invisible until the check is
        // through (owner, 2 Jan: "one bar showed" beside the update question). StartUp's ApplyOpacity brings it back.
        Opacity = 0;
        await PreflightUpdateAsync();   // hands off and exits the process when an update is taken
        try { StartUp(); }
        finally { if (Opacity == 0) Opacity = 1; }
    }

    private bool _preflightAnswered;   // GitHub answered before the panels: the startup flow does not ask again
    private const int PreflightMs = 3000;

    private async Task PreflightUpdateAsync()
    {
        try
        {
            var (answered, rel) = await UpdateService.Within(UpdateService.CheckLatestAsync(), PreflightMs);
            if (!answered) { Log.Info("Update check: no answer in 3 s — the panels load first, the check follows."); return; }
            _preflightAnswered = true;
            if (rel is null || !UpdateService.IsNewer(rel.Version))
            {
                Log.Info(rel is null ? "Update check: no downloadable release found." : $"Update check: up to date (latest is {rel.Tag}).");
                return;
            }
            Log.Info($"Update available: {rel.Tag} ({rel.AssetName}, {rel.AssetSize / (1024 * 1024)} MB) — asked before the panels load.");
            if (!AskUpdate(rel)) return;
            var progress = new Views.UpdateProgressDialog(rel.Tag);
            progress.Show();
            string tempExe;
            try { tempExe = await UpdateService.DownloadAsync(rel, new Progress<double>(progress.SetProgress), progress.Cancellation); }
            catch (OperationCanceledException) { Log.Info("Update cancelled by user."); return; }
            catch (Exception ex) { progress.Close(); Log.Error("Update download failed", ex); return; }
            progress.SetStatus("Restarting…");
            string target = Environment.ProcessPath!;
            Log.Info($"Update: handing off to '{tempExe}' -> '{target}' before anything was loaded.");
            UpdateService.LaunchFinisher(tempExe, target);
            Environment.Exit(0);   // nothing was loaded, so there is no state to save and no tray to dispose
        }
        catch (Exception ex)
        {
            _preflightAnswered = true;   // GitHub not reachable: asking again a second later changes nothing
            Log.Warn("Update check failed: " + ex.Message);
        }
    }

    private static bool AskUpdate(ReleaseInfo rel) => ConfirmDialog.Show(null, "Update available",
        $"EQL Assistant {rel.Tag} is available — you have v{UpdateService.CurrentVersion.ToString(3)}.\n\n" +
        "Update now? The new version is downloaded, the app restarts itself, " +
        "and all your settings and history are untouched.",
        yesText: "Update now", noText: "Later");

    private void StartUp()
    {
        try
        {
            _config = _configService.LoadSettings();
            _configService.EnsureDefaultLoadout();
            _configService.MigrateRespawnsFromLoadouts();
            LoadActiveLoadoutInto(_config);
            Log.Info($"Config loaded. loadout='{_config.ActiveLoadout}', triggers={_config.Triggers.Count}, " +
                     $"logDir='{_config.Log.Directory}', startLocked={_config.Overlay.StartLocked}");
            Log.Info($"Config dir: {_configService.ConfigDirectory}");
        }
        catch (Exception ex)
        {
            Log.Error("Config load failed", ex);
            MessageBox.Show(ex.Message, "EQL Assistant — config problem",
                MessageBoxButton.OK, MessageBoxImage.Error);
            _config = new AppConfig(); // run empty rather than crash
        }

        _alerts.Muted = _config.Overlay.Muted;
        _alerts.ApplyVoice(_config.Overlay.VoiceName, _config.Overlay.VoiceRate);
        _raids = new RaidKills(_configService);
        _loot = new LootTracker(_configService);
        _loot.Added += e => _raids.AttributeLoot(e);   // pin drops to raid kills
        _raids.BackfillLoot(_loot.Entries);            // one-time: history -> past kills
        _skyQuests = new SkyQuests(_configService, _loot);
        // One character, several names (26 Dec): the owner's alias list, before anything looks for a dump.
        CharacterProfile.Current = new CharacterProfile(Path.Combine(_configService.ConfigDirectory, "aliases.json"));
        CharacterProfile.Current.Changed += OnProfileChanged;
        _questLines = new QuestLines(_configService, _loot);
        _resists = new ResistBook(_configService, _combat);
        _stats = new Statistics(Path.Combine(_configService.ConfigDirectory, "stats.json"));
        _leveling = new LevelingBook(Path.Combine(_configService.ConfigDirectory, "leveling.json"));
        _resists.Conned += (mob, lvl) =>
        {
            if (_suppressSct || _hidden || !_config.Overlay.ConCardVisible) return; // replays, hidden overlay, switched off
            ShowConCard(mob, lvl);
        };
        _questLines.StepDone += (q, s) =>
        {
            if (_suppressSct) return; // replay/reparse re-proofs shouldn't flash-spam
            int done = _questLines.DoneCount(q), total = _questLines.RequiredCount(q);
            OnFlashRequested(_questLines.IsComplete(q)
                ? $"{q.Name} complete — {q.Reward}!"
                : s.Optional ? $"{q.Name} — optional step done: {s.Title}"
                : $"{q.Name} — step {done} of {total} done", "#FFD54F");
        };
        _skyHelper = new SkyHelper(_skyQuests, _questLines); // never class-locked (owner ruling); the lines' droppers too (17 Sep)
        // A quest line's item dropping — or being destroyed — gets a shout,
        // started line or not: the hilt must not leave with the junk again.
        _questLines.ItemLooted += (q, s, item) =>
        {
            if (_suppressSct) return;
            OnFlashRequested($"{item} — {q.Name}, step {q.Steps.IndexOf(s) + 1}. Keep it!", "#FFD54F");
        };
        _questLines.ItemDestroyed += (q, s, item) =>
        {
            if (_suppressSct) return;
            OnFlashRequested($"Destroyed {item} — {q.Name} still needs it (step {q.Steps.IndexOf(s) + 1})", "#FF8A80");
        };
        _skyQuests.QuestCompleted += q =>
        {
            if (!_suppressSct) // replay/reparse re-completions shouldn't flash-spam
                OnFlashRequested($"Sky quest complete — {q.Reward}!", "#FFD54F");
        };
        _spellLib = new SpellLibrary(_configService);
        Log.Info($"Spell library: {_spellLib.Spells.Count} spells, {_spellLib.SeenCount} seen.");
        int retyped = _spellLib.HealLibraryTriggers(_config.Triggers); // pre-2.9 lib types heal
        if (retyped > 0) Log.Info($"Retyped {retyped} library trigger(s) (HoTs/DoTs split).");
        _durations = new SpellDurations(_configService, _spellLib);
        _yield = new SpellYield(_configService); // what your spells really do per cast — the Efficiency tab
        _conditions = new ConditionWatcher(_spellLib);
        _conditions.Moment += (kind, _) => OnConditionMoment(kind);
        _shields.IsPet = name => _combat.IsPet(name);
        _shields.Warned += OnShieldWarned;
        ApplyShieldSettings();
        // Crowd control on mobs (14 Sep): charm card + mez panel. Live-only —
        // fed from the live line feed and the parser's damage lines, never
        // on catch-up or reparse.
        _cc = new CrowdControl(_spellLib, Path.Combine(_configService.ConfigDirectory, "cc-landings.json"))
        {
            IsSelf = n => n.Equals("You", StringComparison.OrdinalIgnoreCase)
                || n.Equals(_combat.SelfName, StringComparison.OrdinalIgnoreCase),
        };
        _combat.DamageDealt += (att, tgt, amount, time, dot) => { if (!_suppressSct) _cc.NoteDamage(att, tgt, amount, time, dot); };
        _charms = new CharmBook(_configService); // the charm ledger (21 Sep)
        _tradeskills = new TradeskillWatch(_tsData, _configService);
        _races = new RaceBook(_configService);
        _races.UseFinder(RaceDumpFiles);
        _tradeskills.WentTrivial += p => Dispatcher.BeginInvoke(() => OnTradeskillTrivial(p));
        _cc.CharmEnded += ep => { if (!_suppressSct) _charms.Add(ep); };
        _cc.CharmAttemptFailed += a => { if (!_suppressSct) _charms.AddAttempt(a); };
        _cc.LevelLookup = _combat.ConLevelOf;
        _cc.OwnLevel = () => _combat.CurrentLevel;
        _cc.MezLoose += mob => { if (!_suppressSct && _config.Overlay.CcSpeak) _alerts.Fire($"Loose {mob} — mez it", null); };
        // The charmed mob is the meter's pet while the charm holds (21 Sep).
        _cc.Changed += () => _combat.CharmedPet = _cc.Charm is { BrokeAt: null } cp && cp.Pet != "your target" ? cp.Pet : "";
        _cc.CharmBroke += pet =>
        {
            if (_suppressSct) return;
            _conditions.Flash(ConditionWatcher.CharmBroke, pet, 6);
            if (_config.Overlay.CcSpeak) _alerts.Fire("Charm broke!", null);
        };
        _cc.MezBroke += (mob, who) => { if (!_suppressSct && _config.Overlay.CcSpeak) _alerts.Fire($"Mez broke on {mob}", null); };
        _cc.MezDue += mob => { if (!_suppressSct && _config.Overlay.CcSpeak) _alerts.Fire($"Re-mez {mob}", null); };
        WireRespawnLearner();
        // Enemy-DoT countdowns: learned first, library figure as the fallback.
        _combat.DotDurationLookup = spell =>
            spell.StartsWith("Demo ", StringComparison.Ordinal) ? 30 // Ctrl+Alt+T bars
            : _durations.LearnedMaxSeconds(spell)
              ?? (_spellLib.FindByBaseName(spell)?.DurationSec is > 0 and var libSec ? libSec : null);
        // A known beneficial spell's own heal/damage component is a buff at
        // work (Quick Buff bursts land them with no cast line) — never a proc.
        _combat.BeneficialLookup = name => _spellLib.FindByBaseName(name)?.Bucket == "Buff";
        // Non-damaging debuffs (slow/malo/cripple) tint orange in the panel.
        _combat.DebuffLookup = name =>
            name.StartsWith("Demo ", StringComparison.Ordinal) ? name.Contains("Slow")
            : _spellLib.FindByBaseName(name) is { } sp && SpellLibrary.TriggerCategory(sp) == "Debuffs";
        _combat.OtherLandingLookup = _spellLib.OtherLanding;
        // Fight context: CC spans, the buff snapshot, loadout and stance —
        // the recorder freezes them at fight start / rides them as events.
        _conditions.StateChanged += (kind, started, when) => _combat.NoteCondition(kind, started, when);
        _combat.LoadoutLookup = () => _config.ActiveLoadout;
        _combat.StanceChanged += s => _configService.SaveLastStance(ProfileKey(), s);
        _crawl.Opened += OnCrawlCompleted;
        _combat.ClassesChanged += (c, l) => _configService.SaveLastClasses(ProfileKey(), c, l);
        _combat.LeveledUp += lvl =>
        {
            if (_suppressSct) return; // catch-up/reparse replays old dings
            ShowLevelUp(lvl);
        };
        _combat.SwapDetected += () =>
        {
            if (_suppressSct) return; // catch-up/reparse replays old swaps
            OnFlashRequested("Loadout changed — /who to relabel your parses", "#FFA85C");
            _alerts.Fire(null, System.IO.Path.Combine(
                Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows",
                "Media", "Windows Ding.wav"));
        };
        // Pet names persist per character — a re-summon gets a NEW name, and
        // forgetting the old ones makes solo fights read as "group".
        _combat.PetDetected += p => _configService.AddKnownPet(_combat.SelfName, p);
        _timerHidden = !_config.Overlay.TimerVisible;
        _meterHidden = !_config.Overlay.MeterVisible;
        _skillsHidden = !_config.Overlay.SkillTrackerVisible;
        _flashHidden = !_config.Overlay.FlashVisible;
        _sctHidden = !_config.Overlay.SctVisible;
        _toolbarHidden = !_config.Overlay.ToolbarVisible;
        _barsHidden = !_config.Overlay.BarsVisible;
        ApplySelfName();
        _combat.PetName = _config.Overlay.PetName;
        _combat.IdleSeconds = CombatParser.NormalizeIdle(_config.Overlay.MeterIdleSeconds);
        _session.SessionMark = _config.Overlay.SessionStatsResetAt; // a session reset by hand survives a restart
        // The pet names itself on any /pet order — remember it so the meter's
        // pet lanes work without ever typing the name into the Manager.
        _combat.PetDetected += pet => Dispatcher.BeginInvoke(() =>
        {
            _config.Overlay.PetName = pet;
            _configService.SaveSettings(_config);
            _vm.Flash($"Pet detected: {pet}");
            Log.Info($"Pet auto-detected: {pet}");
        });
        _combat.SctEvent += OnSctEvent;
        _combat.PlayerDied += OnPlayerDied;
        _combat.FightArchived += OnFightArchived;
        _combat.KnownEnemy = _raids.IsTarget;
        Closed += (_, _) => _leveling.Save();
        Closed += (_, _) => _stats.Save(); // one-word raid bosses (Dread) are mobs
        _engine = new TriggerEngine(_config, _alerts);
        _engine.LearnedDuration = name => _durations.LearnedMaxSeconds(name);
        _engine.LearnedFresh = name => _durations.ConsumeFresh(name);
        _durations.EstimateChanged += (spell, from, to, when) => Dispatcher.BeginInvoke(() =>
            _vm.Flash(from is double f
                ? $"Learned: {spell} now runs {DurationText.Compact(to)} {(to > f ? "▲" : "▼")} (was {DurationText.Compact(f)}) · from your cast at {when:HH:mm}"
                : $"Learned: {spell} runs {DurationText.Compact(to)} · first sample, from your cast at {when:HH:mm}"));
        _engine.IsPetName = name => _combat.IsPet(name);
        _engine.TimerRequested += OnTimerRequested;
        _engine.FlashRequested += OnFlashRequested;
        _engine.BarReduced += OnBarReduced;
        // The fight recorder's "went in buffed?" snapshot: running bars + lit cells.
        _combat.ActiveBuffsLookup = () =>
            _engine.Bars.Select(b => b.Name)
                .Concat(_engine.SelfCells.Where(c => c.IsActive).Select(c => c.Name))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _vm = new OverlayViewModel(_engine, _config) { LoadoutName = _config.ActiveLoadout };
        DataContext = _vm;

        SizerHost.Width = _config.Overlay.Width;
        _mainPlacement = new PanelPlacement(this, _configService, "main", Anchor.TopLeft, 60, 140);
        _mainPlacement.Attach();

        // Start locked (game-ready) if configured — overrides the remembered state.
        if (_config.Overlay.StartLocked)
        {
            _vm.Locked = true;
            _config.Overlay.Locked = true;
        }

        ApplyOpacity();
        ApplyLockVisual();
        ApplyClickThrough(); // safe now that _vm exists (also called in OnSourceInitialized)
        SetupTrayIcon();
        StartWatcher();
        RebuildMatrixWindows();
        RebuildTimerWindow();
        RebuildMeterWindow();
        RebuildFlashWindow();
        RebuildSctLanes();
        BuildToolbarWindow();
        UpdateBarsVisibility(); // bars may start hidden (Panels toggle persisted)
        ApplyGameFocusWatch();

        // Crash-tolerant last-seen marker: persisted every minute while lines flow.
        var lastSeenTick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        lastSeenTick.Tick += (_, _) => SaveLastSeen();
        lastSeenTick.Start();

        // Startup flow: the update check ran before the panels (PreflightUpdateAsync); it is asked
        // here only when GitHub had not answered by then. Then catch-up ALWAYS runs:
        // log data is the app's foundation, every consumer dedupes, and alerts
        // stay quiet for old lines, so there is no reason to ask.
        var startupFlow = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        startupFlow.Tick += async (_, _) =>
        {
            startupFlow.Stop();
            if (!_preflightAnswered) await CheckForUpdates(manual: false);   // only when GitHub was too slow before the panels
            if (_updateHandoff) return;

            // Give the watcher a moment to resolve which log file to follow.
            var once = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            once.Tick += (_, _) =>
            {
                once.Stop();
                _ = CatchUpTodayAsync();
            };
            once.Start();
        };
        startupFlow.Start();
    }

    // ---- self-update ----------------------------------------------------------

    private bool _updateBusy;
    private bool _updateHandoff; // true once we've handed off to the new exe

    /// <summary>Answer where the question was asked: a Windows notification from
    /// the tray icon (the overlay flash is invisible from the tray corner).</summary>
    private void TrayNotify(string text)
    {
        if (_tray is null) { _vm.Flash(text); return; }
        _tray.BalloonTipTitle = "EQL Assistant";
        _tray.BalloonTipText = text;
        _tray.ShowBalloonTip(4000);
    }

    /// <summary>Check GitHub for a newer release; offer to download + restart.
    /// Manual checks (tray) also report "up to date" / failures.</summary>
    private async Task CheckForUpdates(bool manual)
    {
        if (_updateBusy) return;
        _updateBusy = true;
        try
        {
            ReleaseInfo? rel;
            try
            {
                rel = await UpdateService.CheckLatestAsync();
            }
            catch (Exception ex)
            {
                Log.Warn("Update check failed: " + ex.Message);
                if (manual) TrayNotify("Update check failed — GitHub not reachable?");
                return;
            }
            if (rel is null)
            {
                if (manual) TrayNotify("Update check: no downloadable release found.");
                return;
            }
            if (!UpdateService.IsNewer(rel.Version))
            {
                Log.Info($"Update check: up to date (latest is {rel.Tag}).");
                if (manual) TrayNotify($"You're up to date (v{UpdateService.CurrentVersion.ToString(3)} is the latest).");
                return;
            }

            Log.Info($"Update available: {rel.Tag} ({rel.AssetName}, {rel.AssetSize / (1024 * 1024)} MB).");
            if (AskUpdate(rel)) await RunUpdateAsync(rel);
        }
        finally
        {
            _updateBusy = false;
        }
    }

    /// <summary>Download the release and hand off to the temp exe (see UpdateService).</summary>
    private async Task RunUpdateAsync(ReleaseInfo rel)
    {
        var progress = new Views.UpdateProgressDialog(rel.Tag);
        progress.Show();
        string tempExe;
        try
        {
            tempExe = await UpdateService.DownloadAsync(rel,
                new Progress<double>(progress.SetProgress), progress.Cancellation);
        }
        catch (OperationCanceledException)
        {
            Log.Info("Update cancelled by user.");
            return;
        }
        catch (Exception ex)
        {
            progress.Close();
            Log.Error("Update download failed", ex);
            _vm.Flash("Update download failed — see the log file.");
            return;
        }

        progress.SetStatus("Restarting…");
        string target = Environment.ProcessPath!;
        Log.Info($"Update: handing off to '{tempExe}' -> '{target}'.");
        _updateHandoff = true;
        UpdateService.LaunchFinisher(tempExe, target);
        Close(); // normal quit path: saves state, disposes tray, releases the exe
    }

    // ---- last-seen marker (how far the app has parsed) ------------------------

    private DateTime _lastLineSeen;

    private void NoteLineSeen(DateTime t)
    {
        if (t > _lastLineSeen) _lastLineSeen = t;
    }

    private void SaveLastSeen()
    {
        string? path = _watcher?.CurrentPath;
        if (_lastLineSeen != default && path is not null)
            _configService.SaveLastSeen(Path.GetFileName(path), _lastLineSeen);
    }

    /// <summary>
    /// Replay today's lines from the followed log into the combat history,
    /// raid kills and seen spells — for when the app was started late.
    /// Triggers/alerts and combat text are NOT fired for old lines.
    /// Yields every 2000 lines so the toolbar's progress card paints; the read
    /// starts at today's first line (<see cref="LogDay"/>), not at the file's;
    /// live lines landing in the gaps queue up and replay after — the same
    /// order the old blocking read produced.
    /// </summary>
    private async Task CatchUpTodayAsync()
    {
        string? path = _watcher?.CurrentPath;
        if (path is null || !File.Exists(path))
        {
            _vm.Flash("Catch-up: no log file is being followed yet.");
            return;
        }
        if (_reparsing)
        {
            _vm.Flash("A replay is already running — try again when it finishes.");
            return;
        }

        int fightsBefore = _combat.History.Count;
        int lines = 0, read = 0;
        string name = Path.GetFileName(path);
        _suppressSct = true;
        _reparsing = true;
        // Session stats rebuild EXACTLY: the file read includes every line the
        // live feed already processed, so reset-and-refeed never double-counts.
        _session.Reset();
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var today = DateTime.Today;
            // Straight to today's first line (LogDay): the days before it are not read at all.
            long start = LogDay.StartOf(fs, today, TryParseLineTime);
            fs.Seek(start, SeekOrigin.Begin);
            long total = fs.Length - start;
            using var reader = new StreamReader(fs, System.Text.Encoding.UTF8, true, 1 << 16);
            if (start > 0) reader.ReadLine(); // the rest of the line the search landed in
            string? line;
            _vm.Progress = new ReparseProgress(name, 1, 1, 0, total, 0, Verb: "Catching up");
            while ((line = reader.ReadLine()) is not null)
            {
                if (++read % 2000 == 0)
                {
                    _vm.Progress = new ReparseProgress(name, 1, 1, fs.Position - start, total, lines, Verb: "Catching up");
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                }
                if (!TryParseLineTime(line, out var t) || t.Date != today) continue;
                _combat.Replay(line);
                _raids.ProcessLine(line, t);
                _loot.ProcessLine(line, live: false); // uses the line's own timestamp; exact dedupe
                _skyQuests.ProcessLine(line);
                _questLines.ProcessLine(line);
                _resists.ProcessLine(line);
                _stats.ProcessLine(line);
                _leveling.ProcessLine(line);
                _spellLib.MarkSeenFromLine(line);
                _durations.ProcessLine(line);
                _session.ProcessLine(line);
                _tradeskills.ProcessLine(line, live: false);
                _races.ProcessLine(line, live: false);
                _yield.ProcessLine(line); // today's lines the live feed missed; older ones skip themselves
                NoteLineSeen(t);
                lines++;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Catch-up failed: " + ex.Message);
            _vm.Flash("Catch-up failed — see the log file.");
            return;
        }
        finally
        {
            _suppressSct = false;
            _vm.Progress = null;
            EndReplay();
        }

        _spellLib.SaveSeenIfDirty();
        SaveLastSeen();
        int fights = _combat.History.Count - fightsBefore + (_combat.InCombat ? 1 : 0);
        _vm.Flash($"Caught up: {lines:N0} lines, {fights} fight(s) from today's log.");
        Log.Info($"Catch-up: {lines} lines replayed from {Path.GetFileName(path)}, {fights} fights.");
    }

    /// <summary>
    /// Full-history reparse (Manager → General): the WHOLE log through the
    /// retroactive services — loot, raid kills (+drop attribution via
    /// loot.Added), Sky quests, seen spells, duration learning. NOT the combat
    /// parser: ancient fights would pollute the session's fight history. Every
    /// consumer dedupes (loot exact, kills 10-min window, duration samples by
    /// timestamp), so running this twice never double-counts.
    /// </summary>
    private async Task<string> ReparseFullLogAsync(IProgress<ReparseProgress>? progress)
    {
        string? path = _watcher?.CurrentPath;
        if (path is null || !File.Exists(path))
            return "Reparse: no log file is being followed yet.";
        // One character, several names: every alias writes its own log — replay them all.
        var others = CharacterProfile.Current.OtherLogs(path);
        string result = await ReparseFileAsync(path, progress, 1, 1 + others.Count);
        int index = 2;
        foreach (var f in others) await ReparseFileAsync(f, progress, index++, 1 + others.Count);
        if (others.Count > 0)
            result += $" Also replayed the log of {others.Count} other name(s) of this character.";
        return result;
    }

    /// <summary>Reparse ANY log file (e.g. one carried over from another PC) —
    /// same retroactive pipeline, same dedupes, so histories merge safely.
    /// Runs on the UI thread (the consumers are UI-affine) but yields every
    /// 2000 lines so the Manager's progress card paints and the window stays
    /// alive; live lines that land in the gaps are queued and replayed after.</summary>
    private async Task<string> ReparseFileAsync(string path, IProgress<ReparseProgress>? progress,
        int fileIndex = 1, int fileCount = 1)
    {
        int lootBefore = _loot.Entries.Count;
        int killsBefore = 0, durBefore = 0;
        Action<string, DateTime> onKill = (_, _) => killsBefore++;      // counts NEW kills
        Action<string, double, int> onSample = (_, _, _) => durBefore++; // counts NEW samples
        _raids.KillRecorded += onKill;
        _durations.SampleLearned += onSample;

        int lines = 0;
        var petsSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string name = Path.GetFileName(path);
        _suppressSct = true;
        _reparsing = true;
        // An alias's log says the alias: "slain by Grubnok" is YOUR kill while that file is read.
        string statsSelf = _stats.SelfName;
        string fileChar = ExtractCharacterName(path);
        if (fileChar.Length > 0 && CharacterProfile.Current.SameCharacter(fileChar, _detectedName)) _stats.SelfName = fileChar;
        _levelingReplay = _leveling.Replayer();   // its own place in its own file: the live feed goes on meanwhile
        _levelingReplay.SelfName = fileChar.Length > 0 ? fileChar : _leveling.SelfName;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            long total = fs.Length;
            using var reader = new StreamReader(fs, System.Text.Encoding.UTF8, true, 1 << 16);
            string? line;
            progress?.Report(new ReparseProgress(name, fileIndex, fileCount, 0, total, 0));
            while ((line = reader.ReadLine()) is not null)
            {
                if (++lines % 2000 == 0)
                {
                    progress?.Report(new ReparseProgress(name, fileIndex, fileCount, fs.Position, total, lines));
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                }
                if (!TryParseLineTime(line, out var t)) continue;
                _raids.ProcessLine(line, t);
                _loot.ProcessLine(line, live: false);
                _skyQuests.ProcessLine(line);
                _questLines.ProcessLine(line);
                _resists.ProcessLine(line);
                _stats.ProcessLine(line);
                _levelingReplay.ProcessLine(line);
                _spellLib.MarkSeenFromLine(line);
                _durations.ProcessLine(line);
                _tradeskills.ProcessLine(line, live: false); // skill values + vendors from history
                _races.ProcessLine(line, live: false);       // mob → faction hits from history
                // Pet names ride the reparse: every "… Master." speech in the
                // whole history teaches the known-pets ledger, so last month's
                // pet never reads as an ally or a group member again.
                if (_combat.TryParsePetSpeech(line, out string petName))
                    petsSeen.Add(petName);
            }
            progress?.Report(new ReparseProgress(name, fileIndex, fileCount, total, total, lines, Done: true));
        }
        catch (Exception ex)
        {
            Log.Warn("Full reparse failed: " + ex.Message);
            return "Reparse failed — see the log file.";
        }
        finally
        {
            _stats.SelfName = statsSelf;
            _levelingReplay?.Flush(); _levelingReplay = null;
            _suppressSct = false;
            _raids.KillRecorded -= onKill;
            _durations.SampleLearned -= onSample;
            EndReplay();
        }
        // Kills this replay recorded for the first time: their loot is already in the history.
        _raids.BackfillLoot(_loot.Entries);

        _spellLib.SaveSeenIfDirty();
        foreach (var p in petsSeen) _configService.AddKnownPet(ProfileKey(), p);
        int lootNew = Math.Max(0, _loot.Entries.Count - lootBefore);
        string summary = $"Reparsed {lines:N0} lines from {Path.GetFileName(path)}: " +
            $"{lootNew} new loot, {killsBefore} new raid kills, {durBefore} new duration samples" +
            $"{(petsSeen.Count > 0 ? $", {petsSeen.Count} pet name(s) learned" : "")}.";
        Log.Info(summary);
        return summary;
    }

    /// <summary>Data page's "Merge in another log file…": store a timestamped
    /// COPY in the config folder FIRST — the original may be deleted or moved,
    /// and Reset &amp; rebuild replays the stored copies — then run the
    /// retroactive replay on the copy.</summary>
    private Task<string> MergeLogFileAsync(string pickedPath, IProgress<ReparseProgress>? progress)
    {
        string copy;
        try { copy = _configService.StoreMergedLogCopy(pickedPath); }
        catch (Exception ex)
        {
            Log.Warn("Merge copy failed: " + ex.Message);
            return Task.FromResult("Couldn't copy the file into the config folder — nothing was merged.");
        }
        Log.Info($"Merged log stored as {Path.GetFileName(copy)}."); // shows under Additional log files
        var run = ReparseFileAsync(copy, progress);
        run.ContinueWith(_ => Dispatcher.BeginInvoke(() => _ = RefreshYieldAsync(rebuild: true))); // older history joins in time order
        return run;
    }

    /// <summary>The spell yield's own pass over the log, on a background thread:
    /// at startup it continues where it stopped (the app may have been closed
    /// for days; catch-up only replays today), a rebuild (Reset &amp; rebuild,
    /// a merge) starts empty over the merged copies + the followed log, oldest
    /// first — the learner dedupes by the log's own clock.</summary>
    private async Task RefreshYieldAsync(bool rebuild, string? followed = null)
    {
        string? path = followed ?? _watcher?.CurrentPath;
        if (_yieldBusy || path is null || !File.Exists(path)) return;
        _yieldBusy = true;
        try
        {
            var files = new List<string>();
            if (rebuild) files.AddRange(_configService.ListMergedLogs());
            if (rebuild) files.AddRange(CharacterProfile.Current.OtherLogs(path)); // the character's other names
            files.Add(path);
            var seed = rebuild ? new SpellYield(null, null) : _yield.Clone();
            seed.SelfName = _combat.SelfName;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var done = await SpellYield.FeedAsync(seed, files);
            _yield.AdoptFrom(done);
            Log.Info($"spell yield: {(rebuild ? "rebuilt" : "caught up")} from {files.Count} file(s) in {sw.Elapsed.TotalSeconds:0.0} s — {done.Spells.Count} spell(s)");
        }
        catch (Exception ex) { Log.Warn("spell yield: " + ex.Message); }
        finally { _yieldBusy = false; }
    }

    /// <summary>Data page's "Reset & rebuild": wipe every log-DERIVED data file
    /// (loot, raid kills, Sky progress, seen spells, learned durations), then
    /// rebuild them all with a full reparse of the followed log PLUS every
    /// stored merge copy. Config, loadouts, respawns, raid targets, kept
    /// fights and window positions are untouched.</summary>
    // ---- quest ledger audit (Data page, 15 Sep) ------------------------------------

    private SkyAudit.Result? _lastSkyAudit;
    private IReadOnlyList<string> _skyDrift = Array.Empty<string>();

    /// <summary>Replay the followed log plus every merged copy through a fresh
    /// ledger and compare with the live one; the report lands in %TEMP%.</summary>
    private async Task<string> AuditSkyLedgerAsync(IProgress<ReparseProgress>? progress)
    {
        var paths = new List<string>();
        string? cur = _watcher?.CurrentPath;
        if (cur is not null && File.Exists(cur)) { paths.Add(cur); paths.AddRange(CharacterProfile.Current.OtherLogs(cur)); }
        paths.AddRange(_configService.ListMergedLogs());
        if (paths.Count == 0) return "Audit: no log file is being followed yet.";
        try
        {
            _lastSkyAudit = await SkyAudit.ReplayAsync(_configService, paths, "", progress,
                async () => await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background));
        }
        catch (Exception ex)
        {
            Log.Warn("Sky audit failed: " + ex.Message);
            return "Audit failed — see the log file.";
        }
        try { File.WriteAllText(SkyAudit.ReportPath, _lastSkyAudit.Report); } catch { /* report is optional */ }
        _skyDrift = _skyQuests.DriftAgainst(_lastSkyAudit.Sky);
        int items = _lastSkyAudit.Sky.Quests.SelectMany(q => q.Items).Select(i => i.Name).Distinct().Count();
        int done = _lastSkyAudit.Sky.Quests.Count(_lastSkyAudit.Sky.IsCompleted);
        string summary = _skyDrift.Count == 0
            ? $"Quest ledger agrees with the log — {items} quest items, {done} of {_lastSkyAudit.Sky.Quests.Count} quests complete ({_lastSkyAudit.Lines:N0} lines from {paths.Count} file(s)). Report: {SkyAudit.ReportPath}"
            : $"Quest ledger differs from the log on {_skyDrift.Count} point(s): {string.Join("; ", _skyDrift.Take(3))}{(_skyDrift.Count > 3 ? "; …" : "")}. Report: {SkyAudit.ReportPath}";
        Log.Info(summary);
        return summary;
    }

    private IReadOnlyList<string> SkyDriftPreview() => _skyDrift;

    private string RealignSkyLedger()
    {
        if (_lastSkyAudit is null) return "Run the audit first.";
        int before = _skyQuests.Quests.Count(_skyQuests.IsCompleted);
        _skyQuests.AdoptFrom(_lastSkyAudit.Sky);
        int after = _skyQuests.Quests.Count(_skyQuests.IsCompleted);
        _skyDrift = Array.Empty<string>();
        string msg = $"Quest ledger realigned to the log — {before} → {after} quests complete. Only the Plane of Sky ledger changed.";
        Log.Info(msg);
        return msg;
    }

    private async Task<string> ResetAndRebuildAsync(IProgress<ReparseProgress>? progress)
    {
        Log.Info("Data reset: wiping derived data files before full reparse.");
        _loot.ResetAll();
        _raids.ResetKills();
        _skyQuests.ResetProgress();
        _questLines.ResetProgress();
        _resists.ResetAll();
        _stats.Reset();
        _leveling.Reset();
        _spellLib.ResetSeen();
        _durations.ResetAll();

        string? path = _watcher?.CurrentPath;
        var merged = (path is null ? new List<string>() : CharacterProfile.Current.OtherLogs(path)); // the character's other names first
        merged.AddRange(_configService.ListMergedLogs());
        int count = 1 + merged.Count; // the progress card says "file 2 of 3"
        string result = "Data files reset. " + (path is null || !File.Exists(path)
            ? "Reparse: no log file is being followed yet."
            : await ReparseFileAsync(path, progress, 1, count));
        int index = 2;
        foreach (var f in merged) await ReparseFileAsync(f, progress, index++, count); // each logs its own summary
        if (merged.Count > 0)
            result += $" Also replayed {merged.Count} more log file(s) — other names and stored merges.";
        await RefreshYieldAsync(rebuild: true); // the Efficiency tab's own numbers, every file oldest first
        return result;
    }

    private static readonly string[] LineTimeFormats =
    {
        "ddd MMM d HH:mm:ss yyyy",
        "ddd MMM dd HH:mm:ss yyyy",
    };

    internal static bool TryParseLineTime(string line, out DateTime time)
    {
        time = default;
        int close = line.IndexOf(']');
        if (!line.StartsWith('[') || close < 0) return false;
        string ts = System.Text.RegularExpressions.Regex.Replace(
            line[1..close].Trim(), @"\s+", " ");
        return DateTime.TryParseExact(ts, LineTimeFormats,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out time);
    }

    // ---- scrolling combat text ------------------------------------------------

    // Per-lane colors: melee / spell / proc (heals use one green).
    private static readonly (CombatParser.SctKind Kind, string Key, string Title,
        Color Melee, Color Spell, Color Proc, double OffsetFromCenter)[] SctLaneDefs =
    {
        (CombatParser.SctKind.IncomingSelf,  "sctIncoming",  "Incoming",
            Color.FromRgb(0xFF, 0x8A, 0x80), Color.FromRgb(0xFF, 0xAB, 0x40), Color.FromRgb(0xCE, 0x93, 0xD8), -280),
        (CombatParser.SctKind.OutgoingSelf,  "sctOutgoing",  "Outgoing",
            Color.FromRgb(0xF5, 0xF5, 0xF5), Color.FromRgb(0xFF, 0xD5, 0x4F), Color.FromRgb(0xBA, 0x68, 0xC8),  110),
        (CombatParser.SctKind.HealOut,       "sctHeals",     "Your heals",
            Color.FromRgb(0x81, 0xC7, 0x84), Color.FromRgb(0x81, 0xC7, 0x84), Color.FromRgb(0x81, 0xC7, 0x84),  300),
        (CombatParser.SctKind.HealIn,        "sctHealsIn",   "Heals on you",
            Color.FromRgb(0xA5, 0xD6, 0xA7), Color.FromRgb(0xA5, 0xD6, 0xA7), Color.FromRgb(0xA5, 0xD6, 0xA7),  -85),
        (CombatParser.SctKind.IncomingPet,   "sctPetIn",     "Pet incoming",
            Color.FromRgb(0xF0, 0x62, 0x92), Color.FromRgb(0xF4, 0x8F, 0xB1), Color.FromRgb(0xCE, 0x93, 0xD8), -470),
        (CombatParser.SctKind.OutgoingPet,   "sctPetOut",    "Pet outgoing",
            Color.FromRgb(0xFF, 0xB7, 0x4D), Color.FromRgb(0xFF, 0xE0, 0x82), Color.FromRgb(0xB3, 0x9D, 0xDB),  490),
        // Progress floats: melee slot = xp/AA gold, spell slot = faction up,
        // proc slot = faction down.
        (CombatParser.SctKind.Progress,      "sctProgress",  "XP & faction",
            Color.FromRgb(0xFF, 0xD5, 0x4F), Color.FromRgb(0x4D, 0xB6, 0xAC), Color.FromRgb(0xE5, 0x73, 0x73), -660),
    };

    private bool SctLaneEnabled(CombatParser.SctKind kind) => kind switch
    {
        CombatParser.SctKind.IncomingSelf => _config.Overlay.SctIncoming,
        CombatParser.SctKind.OutgoingSelf => _config.Overlay.SctOutgoing,
        CombatParser.SctKind.HealOut => _config.Overlay.SctHeals,
        CombatParser.SctKind.HealIn => _config.Overlay.SctHealsIn,
        CombatParser.SctKind.IncomingPet => _config.Overlay.SctPetIncoming,
        CombatParser.SctKind.OutgoingPet => _config.Overlay.SctPetOutgoing,
        CombatParser.SctKind.Progress => _config.Overlay.SctProgress,
        _ => false,
    };

    private void RebuildSctLanes()
    {
        foreach (var lane in _sctLanes.Values) { try { lane.Close(); } catch { /* ignore */ } }
        _sctLanes.Clear();

        double centerX = SystemParameters.WorkArea.Width / 2;
        double topY = SystemParameters.WorkArea.Height * 0.32;
        var o = _config.Overlay;
        foreach (var def in SctLaneDefs)
        {
            if (!SctLaneEnabled(def.Kind)) continue;
            var lane = new SctLaneWindow(_configService, def.Key, def.Title,
                new SolidColorBrush(def.Melee), new SolidColorBrush(def.Spell), new SolidColorBrush(def.Proc),
                o.Opacity, o.SctFontSize, o.SctBigHit,
                o.SctLaneWidth, o.SctLaneHeight,
                centerX + def.OffsetFromCenter - o.SctLaneWidth / 2, topY,
                // xp/faction floats are rare and worth reading — drift up slowly
                // (how slowly is the player's call: Manager → Combat text).
                lifetimeSeconds: def.Kind == CombatParser.SctKind.Progress ? o.SctXpLifetime : 2.6);
            lane.Show();
            lane.SetLocked(_vm.Locked);
            _sctLanes[def.Kind] = lane;
        }
        UpdateSctVisibility();
    }

    /// <summary>A cooldown reducer fired — float the cut on the progress lane
    /// ("-60s Harm Touch") so the jump on the bar is impossible to miss.</summary>
    private void OnBarReduced(string triggerName, double seconds)
    {
        if (_hidden || _sctHidden) return;
        if (_sctLanes.TryGetValue(CombatParser.SctKind.Progress, out var lane))
            lane.Post(triggerName, -seconds,
                flavor: CombatParser.SctFlavor.Spell, text: $"-{seconds:0}s");
    }

    private void OnSctEvent(CombatParser.SctHit hit)
    {
        // The incoming-damage watch eats every live hit on you, HUD hidden or
        // not (it must be current the moment the panel returns); never on
        // catch-up or reparse.
        if (!_suppressSct && hit.Kind == CombatParser.SctKind.IncomingSelf)
        {
            _incoming.Add(DateTime.Now, hit.Amount, hit.Flavor != CombatParser.SctFlavor.Melee);
            CheckStanceNotice();
        }
        if (_hidden || _sctHidden || _suppressSct) return;
        if (_sctLanes.TryGetValue(hit.Kind, out var lane))
            lane.Post(SctLabel(hit), hit.Amount,
                plus: hit.Kind is CombatParser.SctKind.HealOut or CombatParser.SctKind.HealIn,
                flavor: hit.Flavor, crit: hit.Crit, text: hit.Text);
    }

    /// <summary>The small word after a float's number: the ability — and "(pet)" on the pet lanes,
    /// so a pet lane dragged next to yours still reads as the pet's (owner, 16 Oct).</summary>
    internal static string SctLabel(CombatParser.SctHit hit) =>
        hit.Kind is CombatParser.SctKind.IncomingPet or CombatParser.SctKind.OutgoingPet
            ? (hit.Ability.Length > 0 ? hit.Ability + " (pet)" : "(pet)")
            : hit.Ability;

    private void UpdateSctVisibility()
    {
        foreach (var lane in _sctLanes.Values)
            SetWindowVisibility(lane, (_hidden || _sctHidden) ? Visibility.Hidden : Visibility.Visible, "SCT lane");
    }

    /// <summary>WPF throws "Cannot set Visibility ... after a Window has
    /// closed" — and a fault on a timer becomes a dialog flood. A window we
    /// still hold that has already closed is a bookkeeping slip, logged
    /// with its name so the log names the culprit; never a dialog.</summary>
    private static void SetWindowVisibility(Window w, Visibility v, string what)
    {
        try
        {
            if (w.Visibility != v) w.Visibility = v;
        }
        catch (InvalidOperationException ex)
        {
            Log.Warn($"{what} ({w.GetType().Name}) is closed but still referenced - visibility skipped: {ex.Message}");
        }
    }

    /// <summary>Master SCT toggle (toolbar ⚡ / tray / Ctrl+Alt+C), remembered.</summary>
    private void ToggleSct()
    {
        _sctHidden = !_sctHidden;
        _config.Overlay.SctVisible = !_sctHidden;
        _configService.SaveSettings(_config);
        if (_hidden && !_sctHidden) UnhideAll();
        UpdateSctVisibility();
        _vm.Flash(_sctHidden ? "Combat text hidden." : "Combat text shown.");
    }

    private void RebuildFlashWindow()
    {
        if (_flash is not null) { try { _flash.Close(); } catch { /* ignore */ } }
        _flash = new FlashWindow(_configService, _config.Overlay.Opacity,
            _config.Overlay.FlashFontSize, _config.Overlay.FlashWidth);
        _flash.Show();
        _flash.SetLocked(_vm.Locked);
        UpdateFlashVisibility();
    }

    private void UpdateFlashVisibility()
    {
        if (_flash is not null)
            SetWindowVisibility(_flash, (_hidden || _flashHidden) ? Visibility.Hidden : Visibility.Visible, "flash area");
    }

    /// <summary>Show/hide the flash-alert area (tray / Manager page), and remember it.</summary>
    private void ToggleFlash()
    {
        _flashHidden = !_flashHidden;
        _config.Overlay.FlashVisible = !_flashHidden;
        _configService.SaveSettings(_config);
        if (_hidden && !_flashHidden) UnhideAll(); // unhide everything if it was globally hidden
        UpdateFlashVisibility();
        _vm.Flash(_flashHidden ? "Flash alerts hidden." : "Flash alerts shown.");
    }

    private void OnFlashRequested(string text, string color)
    {
        if (_hidden || _flashHidden) return;
        _flash?.Flash(text, BrushFromColor(color));
    }

    private static Brush BrushFromColor(string color)
    {
        try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); }
        catch { return new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x33)); }
    }

    // ---- timer panel --------------------------------------------------------

    private void RebuildTimerWindow()
    {
        if (_timer is not null) { try { _timer.Close(); } catch { /* ignore */ } }
        _timer = new TimerWindow(_configService, _alerts, _config.Overlay.TimerSeconds, _config.Overlay.Opacity,
            onDurationSet: s => { _config.Overlay.TimerSeconds = s; _configService.SaveSettings(_config); });
        _timer.RecentKillsProvider = () =>
        {
            var tracked = _configService.LoadRespawns();
            return (IReadOnlyList<(string, string, DateTime, bool)>)_raids.RecentDeaths
                .Select(d => (d.Name, d.Zone, d.When,
                    tracked.Any(r => r.Name.Equals(d.Name, StringComparison.OrdinalIgnoreCase))))
                .ToList();
        };
        _timer.AddRespawnRequested = (name, zone) =>
        {
            var list = _configService.LoadRespawns();
            if (list.Any(r => r.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return;
            list.Add(new Models.RespawnEntry { Name = name, Zone = MoteFarm.BaseZone(zone) }); // tier-blind: the mob lives in Guk, not in "Guk 4 (Refined)"
            _configService.SaveRespawns(list);
            // The engine holds the same trigger list instance, so re-merging the
            // timerAuto triggers makes the new respawn live immediately.
            MergeGlobalRespawns(_config);
            _vm.Flash($"Respawn added: {name} — learning its time from your kills.");
        };
        _timer.ManageRespawnsRequested = () => OpenManager("Spawn timer");
        _timer.RespawnLookup = name => _respawnCache.FirstOrDefault(
            r => r.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        _timer.RespawnsProvider = () => _respawnCache;
        // The GLOBAL notices, resolved per mob ("{mob}" in a phrase becomes
        // the name) — read live so Manager saves apply to running timers.
        _timer.AlertPayloads = name =>
        {
            var o = _config.Overlay;
            return new Views.TimerWindow.RespawnAlerts(
                Models.RespawnNotice.Payload(o.RespawnWarnEnabled, o.RespawnWarnMode,
                    o.RespawnWarnPhrase, o.RespawnWarnSound, name, Models.RespawnNotice.DefaultWarnPhrase),
                o.RespawnWarnSeconds,
                Models.RespawnNotice.Payload(o.RespawnSpawnEnabled, o.RespawnSpawnMode,
                    o.RespawnSpawnPhrase, o.RespawnSpawnSound, name, Models.RespawnNotice.DefaultSpawnPhrase));
        };
        _timer.Show();
        _timer.RefreshWatching(); // quiet rows for the current zone's watched mobs
        UpdateTimerVisibility();
    }

    private void UpdateTimerVisibility()
    {
        if (_timer is not null)
            SetWindowVisibility(_timer, (_hidden || _timerHidden) ? Visibility.Hidden : Visibility.Visible, "spawn timer");
    }

    /// <summary>Show/hide the repop timer watch (⏱ button / tray / Ctrl+Alt+R), and remember it.</summary>
    private void ToggleTimer()
    {
        _timerHidden = !_timerHidden;
        _config.Overlay.TimerVisible = !_timerHidden;
        _configService.SaveSettings(_config);
        if (_hidden && !_timerHidden) UnhideAll(); // unhide everything if it was globally hidden
        UpdateTimerVisibility();
        _vm.Flash(_timerHidden ? "Spawn timer hidden." : "Spawn timer shown.");
    }

    // ---- DPS meter panel ----------------------------------------------------

    private void RebuildMeterWindow()
    {
        if (_meter is not null) { try { _meter.Close(); } catch { /* ignore */ } }
        _meter = new MeterWindow(_configService, _combat, _loot,
            _config.Overlay.Opacity,
            _config.Overlay.SkillTrackerSkills, _config.Overlay.SkillTrackerVisible,
            _config.Overlay.ProcWatcherVisible, _config.Overlay.MeterSoloMode, _config.Overlay.MeterSelfFolded,
            _config.Overlay.MeterMinimized);
        _meter.Resists = _resists;
        _meter.MinimizedChanged += mini =>
        {
            _config.Overlay.MeterMinimized = mini;
            _configService.SaveSettings(_config);
        };
        _meter.SoloModeChanged += solo =>
        {
            _config.Overlay.MeterSoloMode = solo;
            _configService.SaveSettings(_config);
        };
        _meter.SelfFoldChanged += folded =>
        {
            _config.Overlay.MeterSelfFolded = folded;
            _configService.SaveSettings(_config);
        };
        _meter.Show();
        ApplyIncomingHome();
        UpdateMeterVisibility();
    }

    private void UpdateMeterVisibility()
    {
        if (_meter is not null)
            SetWindowVisibility(_meter, (_hidden || _meterHidden) ? Visibility.Hidden : Visibility.Visible, "DPS meter");
    }

    /// <summary>Show/hide the DPS meter (toolbar button / tray / Ctrl+Alt+D), and remember it.</summary>
    private void ToggleMeter()
    {
        _meterHidden = !_meterHidden;
        _config.Overlay.MeterVisible = !_meterHidden;
        _configService.SaveSettings(_config);
        if (_hidden && !_meterHidden) UnhideAll(); // unhide everything if it was globally hidden
        UpdateMeterVisibility();
        _vm.Flash(_meterHidden ? "DPS meter hidden." : "DPS meter shown.");
    }

    /// <summary>Show/hide the proc watcher on the meter (tray / Manager page), and remember it.</summary>
    private void ToggleProcs()
    {
        _config.Overlay.ProcWatcherVisible = !_config.Overlay.ProcWatcherVisible;
        _configService.SaveSettings(_config);
        if (_hidden && _config.Overlay.ProcWatcherVisible) UnhideAll();
        _meter?.SetProcsVisible(_config.Overlay.ProcWatcherVisible);
        if (_config.Overlay.ProcWatcherVisible && _meterHidden) ToggleMeter(); // it lives on the meter
        _vm.Flash(_config.Overlay.ProcWatcherVisible ? "Proc watcher shown." : "Proc watcher hidden.");
    }

    /// <summary>Show/hide the skills section on the meter (tray / Manager page), and remember it.</summary>
    private void ToggleSkills()
    {
        _skillsHidden = !_skillsHidden;
        _config.Overlay.SkillTrackerVisible = !_skillsHidden;
        _configService.SaveSettings(_config);
        if (_hidden && !_skillsHidden) UnhideAll(); // unhide everything if it was globally hidden
        _meter?.SetSkillsVisible(!_skillsHidden);
        if (!_skillsHidden && _meterHidden) ToggleMeter(); // the section lives on the meter
        _vm.Flash(_skillsHidden ? "Skill tracker hidden." : "Skill tracker shown.");
    }

    // ---- matrix panels ------------------------------------------------------

    private void RebuildMatrixWindows()
    {
        _selfMatrix = RebuildPanel(_selfMatrix, "selfMatrix", "Self Buffs",
            _engine.SelfCells, defaultLeft: 60, defaultTop: 420);
        _targetMatrix = RebuildPanel(_targetMatrix, "targetDebuffs", "Target Debuffs",
            _engine.TargetCells, defaultLeft: 420, defaultTop: 420);
        RebuildEnemyDotsWindow();
        RebuildIncomingWindow();
        RebuildCharmWindow();
        RebuildMezWindow();
        RebuildTradeskillWindow();
        RebuildMoteTickerWindow();
        RebuildConditionsWindow();
        RebuildSkyHelperWindow();
        RebuildFactionHelperWindow();
        RebuildSessionStatsWindow();
        RebuildRemindersWindow();
        ApplyCursorRing();
        UpdateMatrixVisibility();
    }

    private CursorRingWindow? _cursorRing;

    /// <summary>The cursor ring exists exactly when its toggle says so and the
    /// overlay isn't hidden — cheap enough to create/close on every apply.</summary>
    private void ApplyCursorRing()
    {
        bool want = _config.Overlay.CursorRingVisible && !_hidden;
        if (!want)
        {
            if (_cursorRing is not null) { try { _cursorRing.Close(); } catch { /* ignore */ } _cursorRing = null; }
            return;
        }
        var o = _config.Overlay;
        // Over the game (or this app) only — the watch's own rule. With no
        // recognisable install root the ring shows everywhere, as before.
        Func<bool>? overGame = null;
        string eqRoot = InventoryStore.EqRootOf(_watcher?.CurrentPath ?? "");
        if (eqRoot.Length > 0)
            overGame = () =>
            {
                var (pid, exe) = NativeMethods.ForegroundProcess();
                return GameFocus.Keep(exe, pid, Environment.ProcessId, eqRoot);
            };
        if (_cursorRing is not null)
        {
            _cursorRing.ApplySettings(o.CursorRingSize, o.CursorRingThickness, o.CursorRingColor, overGame);
            return;
        }
        _cursorRing = new CursorRingWindow();
        _cursorRing.ApplySettings(o.CursorRingSize, o.CursorRingThickness, o.CursorRingColor, overGame);
        _cursorRing.Closed += (_, _) => _cursorRing = null;
        _cursorRing.Show();
    }

    private void RebuildRemindersWindow()
    {
        if (_remindersWin is not null) { try { _remindersWin.Close(); } catch { /* ignore */ } _remindersWin = null; }
        if (!_config.Overlay.RemindersVisible) return;
        _remindersWin = new RemindersWindow(_engine.Reminders, _configService, _config.Overlay.Opacity);
        _remindersWin.Show();
        _remindersWin.SetLocked(_vm.Locked);
        _remindersWin.SetHidden(_hidden);
    }

    private void ToggleSelfMatrix()
    {
        _config.Overlay.SelfMatrixVisible = !_config.Overlay.SelfMatrixVisible;
        _configService.SaveSettings(_config);
        UpdateMatrixVisibility();
        _vm.Flash(_config.Overlay.SelfMatrixVisible ? "Self buffs shown." : "Self buffs hidden.");
    }

    private void ToggleTargetMatrix()
    {
        _config.Overlay.TargetMatrixVisible = !_config.Overlay.TargetMatrixVisible;
        _configService.SaveSettings(_config);
        UpdateMatrixVisibility();
        _vm.Flash(_config.Overlay.TargetMatrixVisible ? "Target debuffs shown." : "Target debuffs hidden.");
    }

    private void ToggleReminders()
    {
        _config.Overlay.RemindersVisible = !_config.Overlay.RemindersVisible;
        _configService.SaveSettings(_config);
        RebuildRemindersWindow();
        _vm.Flash(_config.Overlay.RemindersVisible ? "Rebuff reminders shown." : "Rebuff reminders hidden.");
    }

    private void RebuildIncomingWindow()
    {
        if (_incomingWin is not null) { try { _incomingWin.Close(); } catch { /* ignore */ } _incomingWin = null; }
        _incoming.WindowSec = _config.Overlay.IncomingWindowSec;
        ApplyIncomingHome();
        if (!_config.Overlay.IncomingVisible || _config.Overlay.IncomingOnMeter) return;
        _incomingWin = new IncomingWindow(_incoming, () => _combat.CurrentStance, _configService,
            _config.Overlay.Opacity, _config.Overlay.IncomingWindowSec);
        _incomingWin.Show();
        _incomingWin.SetLocked(_vm.Locked);
        _incomingWin.SetHidden(_hidden);
    }

    /// <summary>Where the incoming chart lives (21 Sep): on the meter it is the
    /// card's cap and the standalone window is never built; off the meter the
    /// cap collapses. Idempotent — called from both rebuilds.</summary>
    private void ApplyIncomingHome()
    {
        bool onMeter = _config.Overlay.IncomingVisible && _config.Overlay.IncomingOnMeter;
        _meter?.SetIncoming(onMeter ? _incoming : null, () => _combat.CurrentStance,
            _config.Overlay.IncomingWindowSec, _config.Overlay.IncomingFoldQuiet);
    }

    // ---- tradeskill helper (21 Sep) -------------------------------------------

    /// <summary>The card follows <see cref="OverlayConfig.TradeskillVisible"/>
    /// (the anvil toggles it) on <see cref="OverlayConfig.TradeskillOpen"/>
    /// (picked on the card, remembered). Created once, settings applied in
    /// place. Idempotent — the rebuild chain and every toggle call it.</summary>
    private void RebuildTradeskillWindow()
    {
        _toolbarWin?.SetTradeskillButton(_config.Overlay.TradeskillToolbarBtn);
        if (_vm is not null) _vm.TradeskillOpen = _config.Overlay.TradeskillVisible;
        if (!_config.Overlay.TradeskillVisible)
        {
            if (_tsWin is not null) { try { _tsWin.Close(); } catch { /* ignore */ } _tsWin = null; }
            if (_tradeskills.Selected is not null) _tradeskills.EndSession();
            return;
        }
        string skill = _tsData.Find(_config.Overlay.TradeskillOpen)?.Name ?? "";
        if (skill.Length > 0 && !skill.Equals(_tradeskills.Selected, StringComparison.OrdinalIgnoreCase)) _tradeskills.StartSession(skill);
        if (_tsWin is null)
        {
            _tsWin = new TradeskillWindow(_tradeskills, _configService, _config.Overlay.Opacity,
                _config.Overlay.TradeskillLadder, _config.Overlay.TradeskillBagCounts)
            {
                BagCount = TradeskillBagCount,
                BagNote = TradeskillBagNote,
                SkillPicked = OpenTradeskill,
                CloseRequested = () => ToggleTradeskill(),
                LadderToggled = on => { _config.Overlay.TradeskillLadder = on; _configService.SaveSettings(_config); },
            };
            _tsWin.Show();
            _tsWin.SetLocked(_vm.Locked);
            _tsWin.SetHidden(_hidden);
        }
        else _tsWin.ApplySettings(_config.Overlay.Opacity, _config.Overlay.TradeskillLadder, _config.Overlay.TradeskillBagCounts);
    }

    /// <summary>The card's own ▼: work another skill (a fresh session).</summary>
    /// <summary>The Tools window (29 Sep): every tool you open on purpose, one place.</summary>
    private void OpenTools(string page = "home")
    {
        if (_toolsWin is null)
        {
            _toolsWin = new ToolsWindow(new ToolsWindow.Context
            {
                Library = _spellLib,
                Yield = _yield,
                Classes = () => KnownClassesText() is { Length: > 0 } k ? k : SpellEfficiency.ClassesFromName(_config.ActiveLoadout),
                Level = EffLevel,
                Snapshot = EffSnapshotText,
                LogPath = () => _watcher?.CurrentPath,
                ViewStatePath = Path.Combine(_configService.ConfigDirectory, "tools-view.json"),
                ToolPrefsPath = Path.Combine(_configService.ConfigDirectory, "tools-prefs.json"),
                ReincarnationPath = Path.Combine(_configService.ConfigDirectory, "reincarnation.json"),
                Stats = _stats,
                Leveling = _leveling,
                Raids = _raids,
                Races = _races,
                Resists = _resists,
                Zone = () => _combat.CurrentZone,
                TsData = _tsData,
                Ts = _tradeskills,
                TsVisible = () => _config.Overlay.TradeskillVisible,
                TsSkill = () => _config.Overlay.TradeskillOpen,
                ToggleTs = ToggleTradeskill,
                PickTs = PickTradeskill,
                Dump = () => { var rows = DumpRows(out var st); return (rows, st, rows is null ? null : _dumpCache?.Dump); },
                Charms = _charms,
                Session = _session,
                Travel = _travelMem ??= TravelGuide.Memory.Load(Path.Combine(_configService.ConfigDirectory, "travel-view.json")),
                Character = () =>
                {
                    string lp = _watcher?.CurrentPath ?? "";
                    var (n, sv) = ProfileOfLog(lp);
                    return (InventoryStore.EqRootOf(lp), n, sv);
                },
                Config = _configService,
                CharKey = () =>
                {
                    var (n, sv) = ProfileOfLog(_watcher?.CurrentPath ?? "");
                    return $"{n}_{sv}".ToLowerInvariant();
                },
            });
            _toolsWin.Closed += (_, _) => _toolsWin = null;
            _toolsWin.Show();
        }
        _toolsWin.ShowPage(page);
        BringToFront(_toolsWin);
    }

    /// <summary>Tools → the skill picker: the card follows that skill (shown or not).</summary>
    private void PickTradeskill(string skill)
    {
        if (_tsData.Find(skill) is not { } sk) return;
        _config.Overlay.TradeskillOpen = sk.Name;
        _configService.SaveSettings(_config);
        _tradeskills.StartSession(sk.Name);
        _tsWin?.Refresh();
        if (_tsWin is null && _config.Overlay.TradeskillVisible) RebuildTradeskillWindow();
    }

    private void OpenTradeskill(string skill)
    {
        if (_tsData.Find(skill) is not { } sk) return;
        _config.Overlay.TradeskillOpen = sk.Name;
        _config.Overlay.TradeskillVisible = true;
        _configService.SaveSettings(_config);
        _tradeskills.StartSession(sk.Name);
        RebuildTradeskillWindow();
        _tsWin?.Refresh();
        _vm.Flash($"Tradeskill helper: {sk.Name}.");
        Log.Info($"Tradeskill helper on {sk.Name} (skill {_tradeskills.ValueOf(sk.Name)?.ToString() ?? "?"})");
    }

    /// <summary>Tools → the switch / ☰ → Panels / the card's ✕: show or hide, the skill stays.</summary>
    private void ToggleTradeskill()
    {
        _config.Overlay.TradeskillVisible = !_config.Overlay.TradeskillVisible;
        _configService.SaveSettings(_config);
        if (_hidden && _config.Overlay.TradeskillVisible) UnhideAll();
        RebuildTradeskillWindow();
        _toolsWin?.TradeskillChanged();
        string skill = _config.Overlay.TradeskillOpen.Length > 0 ? $" ({_config.Overlay.TradeskillOpen})" : "";
        _vm.Flash(_config.Overlay.TradeskillVisible ? $"Tradeskill helper shown{skill}." : "Tradeskill helper hidden.");
    }

    /// <summary>Rows of the last /outputfile inventory dump (the file the
    /// Character and Sky windows read), re-parsed when its clock moves; null
    /// when there is no dump.</summary>
    private List<InventoryStore.CarryRow>? DumpRows(out DateTime stamp)
    {
        stamp = default;
        try
        {
            string logPath = _watcher?.CurrentPath ?? "";
            if (logPath.Length == 0) return null;
            var (name, server) = ProfileOfLog(logPath);
            string? path = InventoryStore.FindDumpFile(InventoryStore.EqRootOf(logPath), name, server);
            if (path is null || !File.Exists(path)) return null;
            stamp = File.GetLastWriteTime(path);
            if (_dumpCache is not { } c || c.Path != path || c.Stamp != stamp)
            {
                var parsed = InventoryStore.Parse(File.ReadAllText(path));
                _dumpCache = (path, stamp, InventoryStore.CarryAll(parsed).Rows, parsed);
            }
            return _dumpCache.Value.Rows;
        }
        catch { return null; }
    }

    /// <summary>Copies of an ingredient in the last inventory dump; −1 = no dump.</summary>
    /// <summary>What you have of an ingredient: the inventory dump's count, plus what you bought
    /// since it was taken, minus what your combines used since (owner, 4 Oct: a 46-day-old dump
    /// said 0 Frosting right after buying 100). No dump at all: bought minus used, or unknown.</summary>
    private int TradeskillBagCount(string item)
    {
        var rows = DumpRows(out var stamp);
        DateTime since = rows is null ? DateTime.MinValue : stamp;
        int bought = _tradeskills.BoughtSince(item, since), used = _tradeskills.UsedSince(item, since);
        if (rows is null) return bought == 0 ? -1 : Math.Max(0, bought - used);
        return Math.Max(0, SkyWindow.CountInDump(rows, item) + bought - used);
    }

    private string TradeskillBagNote(string item)
    {
        var rows = DumpRows(out var stamp);
        DateTime since = rows is null ? DateTime.MinValue : stamp;
        int bought = _tradeskills.BoughtSince(item, since), used = _tradeskills.UsedSince(item, since);
        if (rows is null) return $"No inventory dump — {bought} bought, {used} used in combines (type /outputfile inventory in game for a count).";
        return $"{SkyWindow.CountInDump(rows, item)} in your inventory dump ({stamp:dd MMM HH:mm}) + {bought} bought since − {used} used in combines since.";
    }

    /// <summary>Hand the Sky tracker the same inventory cap the Quests window
    /// applies (the bags win over the ledger for physical items). The window
    /// used to be the only one setting it, so at startup the toolbar's Quest
    /// badge counted a quest READY on ledger alone — an item long gone from
    /// the bags — while the window, capped, listed nothing (owner, 23 Sep).</summary>
    private void ApplySkySnapshot()
    {
        var rows = DumpRows(out var stamp);
        _skyQuests.SnapshotCopies = rows is null ? null : item => SkyWindow.CountInDump(rows, item);
        _skyQuests.SnapshotAt = rows is null ? null : stamp;
    }

    /// <summary>The game said a recipe is trivial now — while the helper is
    /// open, say so (phrase or sound), once per recipe per session.</summary>
    private void OnTradeskillTrivial(string product)
    {
        var o = _config.Overlay;
        Log.Info($"Tradeskill: {product} is trivial now.");
        if (!o.TradeskillNoticeEnabled || _tsWin is null) return;
        if (o.TradeskillNoticeMode == "speak") _alerts.Fire(TradeskillPhrase(o.TradeskillNoticeSpeak, product), null);
        else if (!string.IsNullOrWhiteSpace(o.TradeskillNoticeSound)) _alerts.Fire(null, o.TradeskillNoticeSound);
    }

    /// <summary>"{item} is trivial" → "Metal Bits is trivial"; an empty template speaks the default.</summary>
    public static string TradeskillPhrase(string template, string item) =>
        (string.IsNullOrWhiteSpace(template) ? "{item} is trivial" : template).Replace("{item}", item, StringComparison.OrdinalIgnoreCase);

    // ---- race unlocks (22 Sep) ----------------------------------------------------

    /// <summary>Where the two dumps live: next to the followed log's game folder.</summary>
    private (string? Factions, string? Achievements) RaceDumpFiles()
    {
        string logPath = _watcher?.CurrentPath ?? "";
        if (logPath.Length == 0) return (null, null);
        var (name, server) = ProfileOfLog(logPath);
        string root = InventoryStore.EqRootOf(logPath);
        return (FactionDumps.FindFactionsFile(root, name, server), FactionDumps.FindAchievementsFile(root, name, server));
    }

    private void RebuildFactionHelperWindow()
    {
        if (_factionWin is not null) { try { _factionWin.Close(); } catch { /* ignore */ } _factionWin = null; }
        if (!_config.Overlay.FactionHelperVisible) return;
        _races.RefreshDumps(force: true);
        _factionWin = new FactionHelperWindow(_races, _configService, _config.Overlay.Opacity)
        {
            OpenRacesRequested = () => OpenTools("races"),
        };
        _factionWin.Show();
        _factionWin.SetLocked(_vm.Locked);
        _factionWin.SetHidden(_hidden);
    }

    private void ToggleFactionHelper()
    {
        _config.Overlay.FactionHelperVisible = !_config.Overlay.FactionHelperVisible;
        _configService.SaveSettings(_config);
        RebuildFactionHelperWindow();
        _vm.Flash(_config.Overlay.FactionHelperVisible ? "Faction helper shown." : "Faction helper hidden.");
    }

    private void RebuildCharmWindow()
    {
        if (_charmWin is not null) { try { _charmWin.Close(); } catch { /* ignore */ } _charmWin = null; }
        if (!_config.Overlay.CharmCardVisible) return;
        _charmWin = new CharmWindow(_cc, _configService, _config.Overlay.Opacity, _charms);
        _charmWin.Show();
        _charmWin.SetLocked(_vm.Locked);
        _charmWin.SetHidden(_hidden);
    }

    private void RebuildMezWindow()
    {
        if (_mezWin is not null) { try { _mezWin.Close(); } catch { /* ignore */ } _mezWin = null; }
        if (!_config.Overlay.MezPanelVisible) return;
        _mezWin = new MezWindow(_cc, _configService, _config.Overlay.Opacity);
        _mezWin.Show();
        _mezWin.SetLocked(_vm.Locked);
        _mezWin.SetHidden(_hidden);
    }

    private void ToggleCharmCard()
    {
        _config.Overlay.CharmCardVisible = !_config.Overlay.CharmCardVisible;
        _configService.SaveSettings(_config);
        RebuildCharmWindow();
        _vm.Flash(_config.Overlay.CharmCardVisible ? "Charm card shown." : "Charm card hidden.");
    }

    private void ToggleMezPanel()
    {
        _config.Overlay.MezPanelVisible = !_config.Overlay.MezPanelVisible;
        _configService.SaveSettings(_config);
        RebuildMezWindow();
        _vm.Flash(_config.Overlay.MezPanelVisible ? "Mez panel shown." : "Mez panel hidden.");
    }

    private void ToggleIncoming()
    {
        _config.Overlay.IncomingVisible = !_config.Overlay.IncomingVisible;
        _configService.SaveSettings(_config);
        RebuildIncomingWindow();
        _vm.Flash(_config.Overlay.IncomingVisible ? "Incoming damage panel shown." : "Incoming damage panel hidden.");
    }

    private void RebuildEnemyDotsWindow()
    {
        if (_enemyDotsWin is not null) { try { _enemyDotsWin.Close(); } catch { /* ignore */ } _enemyDotsWin = null; }
        if (!_config.Overlay.EnemyDotsVisible) return;
        _enemyDotsWin = new EnemyDotsWindow(_combat, _configService, _config.Overlay.Opacity,
            _config.Overlay.EnemyDotsGroupByMob);
        _enemyDotsWin.Show();
        _enemyDotsWin.SetLocked(_vm.Locked);
        _enemyDotsWin.SetHidden(_hidden);
    }

    private void RebuildMoteTickerWindow()
    {
        if (_moteTickerWin is not null) { try { _moteTickerWin.Close(); } catch { /* ignore */ } _moteTickerWin = null; }
        if (!_config.Overlay.MoteTickerVisible) return;
        _moteTickerWin = new MoteTickerWindow(_loot, _configService, _config.Overlay.Opacity);
        _moteTickerWin.Show();
        _moteTickerWin.SetLocked(_vm.Locked);
        _moteTickerWin.SetHidden(_hidden);
    }

    private void RebuildConditionsWindow()
    {
        if (_conditionsWin is not null) { try { _conditionsWin.Close(); } catch { /* ignore */ } _conditionsWin = null; }
        if (!_config.Overlay.ConditionsVisible) return;
        _conditionsWin = new ConditionsWindow(_conditions, _configService, _config.Overlay.Opacity, _shields);
        _conditionsWin.Show();
        _conditionsWin.SetLocked(_vm.Locked);
        _conditionsWin.SetHidden(_hidden);
    }

    private void ToggleConditions()
    {
        _config.Overlay.ConditionsVisible = !_config.Overlay.ConditionsVisible;
        _configService.SaveSettings(_config);
        RebuildConditionsWindow();
        _vm.Flash(_config.Overlay.ConditionsVisible ? "Condition badges shown." : "Condition badges hidden.");
    }

    private void RebuildSkyHelperWindow()
    {
        if (_skyHelperWin is not null) { try { _skyHelperWin.Close(); } catch { /* ignore */ } _skyHelperWin = null; }
        if (_trackedWin is not null) { try { _trackedWin.Close(); } catch { /* ignore */ } _trackedWin = null; }
        string? DumpFile()
        {
            string logPath = _watcher?.CurrentPath ?? "";
            if (logPath.Length == 0) return null;
            var (name, server) = ProfileOfLog(logPath);
            return InventoryStore.FindDumpFile(InventoryStore.EqRootOf(logPath), name, server);
        }
        // The tracked quest cards are their own panel with their own switch and place (owner, 1 Jan).
        if (_config.Overlay.TrackedCardsVisible)
        {
            _trackedWin = new SkyHelperWindow(_skyHelper, _skyQuests, _configService, _config.Overlay.Opacity, _questLines,
                DumpFile, () => _combat.CurrentZone, cards: true);
            _trackedWin.Show();
            _trackedWin.SetLocked(_vm.Locked);
            _trackedWin.SetHidden(_hidden);
        }
        if (!_config.Overlay.SkyHelperVisible) return;
        _skyHelper.ShowCompleted = _config.Overlay.SkyHelperShowCompleted;
        _skyHelperWin = new SkyHelperWindow(_skyHelper, _skyQuests, _configService, _config.Overlay.Opacity, _questLines)
        {
            OpenSkyRequested = OpenSkyQuests,
            ShowCompletedChanged = on =>
            {
                _config.Overlay.SkyHelperShowCompleted = on;
                _configService.SaveSettings(_config);
            },
        };
        _skyHelperWin.Show();
        _skyHelperWin.SetLocked(_vm.Locked);
        _skyHelperWin.SetHidden(_hidden);
    }

    private void ToggleTrackedCards()
    {
        _config.Overlay.TrackedCardsVisible = !_config.Overlay.TrackedCardsVisible;
        _configService.SaveSettings(_config);
        RebuildSkyHelperWindow();
        _vm.Flash(_config.Overlay.TrackedCardsVisible ? "Tracked quest cards on." : "Tracked quest cards off.");
    }

    private void ToggleSkyHelper()
    {
        _config.Overlay.SkyHelperVisible = !_config.Overlay.SkyHelperVisible;
        _configService.SaveSettings(_config);
        RebuildSkyHelperWindow();
        RebuildFactionHelperWindow();
        _vm.Flash(_config.Overlay.SkyHelperVisible ? "Quest droppers on." : "Quest droppers off.");
    }

    private void RebuildSessionStatsWindow()
    {
        if (_sessionWin is not null) { try { _sessionWin.Close(); } catch { /* ignore */ } _sessionWin = null; }
        if (!_config.Overlay.SessionStatsVisible) return;
        _sessionWin = new SessionStatsWindow(_session, _configService, _config.Overlay.Opacity,
            ParseStatsSlice(_config.Overlay.SessionStatsSlice),
            _config.Overlay.SessionStatsExactTier,
            _config.Overlay.SessionStatsActiveBasis ? SessionStats.Basis.Active : SessionStats.Basis.Elapsed);
        _sessionWin.SettingsChanged += (slice, exactTier, basis) =>
        {
            _config.Overlay.SessionStatsSlice = slice switch
            {
                SessionStats.Slice.Session => "session",
                SessionStats.Slice.Zone => "zone",
                SessionStats.Slice.All => "all",
                _ => "zoneSession",
            };
            _config.Overlay.SessionStatsExactTier = exactTier;
            _config.Overlay.SessionStatsActiveBasis = basis == SessionStats.Basis.Active;
            _configService.SaveSettings(_config);
        };
        _sessionWin.SessionResetRequested += at =>
        {
            _config.Overlay.SessionStatsResetAt = at;
            _configService.SaveSettings(_config);
            _vm.Flash("Session reset — counting from now.");
        };
        _sessionWin.Show();
        _sessionWin.SetLocked(_vm.Locked);
        _sessionWin.SetHidden(_hidden);
    }

    private static SessionStats.Slice ParseStatsSlice(string s) => s switch
    {
        "session" => SessionStats.Slice.Session,
        "zone" => SessionStats.Slice.Zone,
        "all" => SessionStats.Slice.All,
        _ => SessionStats.Slice.ZoneSession,
    };

    private void ToggleSessionStats()
    {
        _config.Overlay.SessionStatsVisible = !_config.Overlay.SessionStatsVisible;
        _configService.SaveSettings(_config);
        RebuildSessionStatsWindow();
        _vm.Flash(_config.Overlay.SessionStatsVisible ? "Session stats shown." : "Session stats hidden.");
    }

    private MatrixWindow RebuildPanel(MatrixWindow? existing, string key, string title,
        System.Collections.ObjectModel.ObservableCollection<ViewModels.MatrixCellViewModel> cells,
        double defaultLeft, double defaultTop)
    {
        if (existing is not null) { try { existing.Close(); } catch { /* ignore */ } }
        var w = new MatrixWindow(key, title, cells, _config.Overlay.MatrixColumns,
            _configService, _config.Overlay.Opacity, defaultLeft, defaultTop);
        w.Show();
        w.SetLocked(_vm.Locked);
        return w;
    }

    private void UpdateMatrixVisibility()
    {
        SetPanelVisible(_selfMatrix, _engine.SelfCells.Count, _config.Overlay.SelfMatrixVisible);
        SetPanelVisible(_targetMatrix, _engine.TargetCells.Count, _config.Overlay.TargetMatrixVisible);
    }

    private void SetPanelVisible(MatrixWindow? w, int cellCount, bool enabled)
    {
        if (w is null) return;
        w.Visibility = (!_hidden && enabled && cellCount > 0) ? Visibility.Visible : Visibility.Hidden;
    }

    private void ApplyOpacity() =>
        Opacity = Math.Clamp(_config.Overlay.Opacity <= 0 ? 1.0 : _config.Overlay.Opacity, 0.1, 1.0);

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        var source = HwndSource.FromHwnd(_hwnd);
        source?.AddHook(WndProc);

        ApplyClickThrough();
        RegisterHotKeys();
    }

    // ---- log watcher --------------------------------------------------------

    private void StartWatcher()
    {
        _watcher?.Dispose();
        _watcher = new LogWatcher(
            _config.Log,
            onLine: line => Dispatcher.BeginInvoke(() =>
            {
                // A reparse yields to the UI between chunks (progress bar);
                // live lines arriving in those gaps wait until it's done so
                // the consumers see history first, then the present.
                if (_reparsing) { _deferredLive.Add(line); return; }
                ProcessLiveLine(line);
            }),
            onStatus: msg => Dispatcher.BeginInvoke(() => _vm.LogStatus = msg),
            onFileChanged: path => Dispatcher.BeginInvoke(() =>
            {
                _detectedName = ExtractCharacterName(path);
                ApplySelfName();
                AskAboutName(path);
                _ = RefreshYieldAsync(rebuild: false, followed: path);
            }));
        _watcher.Start();
    }

    /// <summary>The live pipeline for one log line — every consumer, then the bus.</summary>
    private void ProcessLiveLine(string line)
    {
        // A dump written from this log under another name IS this character under an alias — listed
        // BEFORE the consumers run, so the dump finders and the /who that follows already know it.
        if (line.Contains("] Outputfile Complete: ", StringComparison.Ordinal))
        {
            var (fName, fServer) = InventoryStore.ParseLogName(_watcher?.CurrentPath ?? "");
            if (CharacterProfile.Current.LearnFromDump(line, fName, fServer) is { } alias)
            {
                _vm.Flash($"{alias} is {CharacterProfile.Current.MainName} under an alias — the game just wrote its dump from your log. Listed under Manager → General → Character.");
                Log.Info($"Aliases: {alias} learned from an /outputfile line in {Path.GetFileName(_watcher?.CurrentPath ?? "")}.");
            }
        }
        // A dump just written says at once how much of you it holds (owner, 31 Dec).
        if (line.Contains("] Outputfile Complete: ", StringComparison.Ordinal) && line.TrimEnd().EndsWith("-Inventory.txt", StringComparison.Ordinal))
        {
            try
            {
                string logPath = _watcher?.CurrentPath ?? "";
                var (dName, dServer) = ProfileOfLog(logPath);
                string? dPath = logPath.Length == 0 ? null : InventoryStore.FindDumpFile(InventoryStore.EqRootOf(logPath), dName, dServer);
                if (dPath is not null && File.Exists(dPath)) ShowDumpCard(dPath, dName, dServer);
            }
            catch (Exception ex) { Log.Info("Dump coverage: " + ex.Message); }
        }
        _engine.ProcessLine(line);
        _combat.ProcessLine(line);
        _raids.ProcessLine(line);
        _loot.ProcessLine(line);
        _skyQuests.ProcessLine(line);
        _questLines.ProcessLine(line);
        _resists.ProcessLine(line);
        _stats.ProcessLine(line);
        _leveling.ProcessLine(line, _combat.CurrentZone);
        _spellLib.MarkSeenFromLine(line);
        _durations.ProcessLine(line);
        _conditions.ProcessLine(line); // live CC state — not fed on catch-up
        _shields.ProcessLine(line);    // ibid. — a mob's damage shield on you / your pet
        _respawnLearner.ProcessLine(line); // live-only too: stale lines would mint stale sightings
        _skyHelper.ProcessLine(line);      // ibid. — quest-dropper sightings
        _cc.ProcessLine(line);             // ibid. — charm and mez you hold
        _crawl.ProcessLine(line);          // ibid. — a finished Dungeon Crawl's Reward Chest
        (_travelMem ??= TravelGuide.Memory.Load(Path.Combine(_configService.ConfigDirectory, "travel-view.json"))).ProcessLine(line, _combat.CurrentZone); // "Bind Point: X" / "You feel yourself bind to the area."
        if (line.Contains("] [", StringComparison.Ordinal) && KnownClassesText() is { Length: > 0 } whoNow) // a /who row: a levelled class keeps its ports in every combo
            _travelMem.Learn(System.Text.RegularExpressions.Regex.Matches(whoNow, @"\b[A-Z]{3}\b").Select(m => m.Value), EffLevel());
        _tradeskills.ProcessLine(line);    // combines, skill-ups, purchases — the tradeskill helper
        _races.ProcessLine(line);          // faction hits → race unlocks + the faction helper
        _yield.SelfName = _combat.SelfName;
        _yield.ProcessLine(line);          // own casts / damage / heals per spell (monotonic dedupe)
        _yield.SaveIfDirty();
        _session.ProcessLine(line);    // leveling pace (rebuilt by catch-up)
        if (TryParseLineTime(line, out var lineTime)) NoteLineSeen(lineTime);
        _logBus.Publish(line);
    }

    /// <summary>True while a replay (catch-up or reparse) runs; live lines queue
    /// in <see cref="_deferredLive"/> and follow once it ends.</summary>
    private bool _reparsing;
    private readonly List<string> _deferredLive = new();

    /// <summary>The replay is over: the live feed resumes, queued lines first.</summary>
    private void EndReplay()
    {
        _reparsing = false;
        _tradeskills.SaveLearned();
        _races.SaveLearned();
        _yield.SaveIfDirty(force: true);
        if (_deferredLive.Count == 0) return;
        var queued = _deferredLive.ToArray();
        _deferredLive.Clear();
        foreach (var q in queued) ProcessLiveLine(q);
    }

    // ---- character-name auto-detection ---------------------------------------

    private string _detectedName = "";

    // ---- one character, several names (26 Dec) ----------------------------------

    /// <summary>The followed log's character as the dumps and the per-character settings know it:
    /// an alias reads as the MAIN name (the dump finders then take the newest dump of any name).</summary>
    private static (string Name, string Server) ProfileOfLog(string logPath)
    {
        var (name, server) = InventoryStore.ParseLogName(logPath);
        return (CharacterProfile.Current.Main(name), server);
    }

    /// <summary>The key of everything remembered per character: the main name of whoever is playing.</summary>
    private string ProfileKey() => CharacterProfile.Current.Main(_combat.SelfName);

    private readonly HashSet<string> _aliasAskLater = new(StringComparer.OrdinalIgnoreCase);
    private Views.AliasPromptWindow? _aliasPrompt;

    /// <summary>The first log ever followed names the main character; a log under a name nobody has
    /// ruled on (same server) gets ONE question — alias or another character.</summary>
    private void AskAboutName(string path)
    {
        var profile = CharacterProfile.Current;
        profile.EnsureMain(path);
        var (name, server) = InventoryStore.ParseLogName(path);
        if (!profile.ShouldAsk(name, server) || _aliasAskLater.Contains(name) || _aliasPrompt is not null) return;
        _aliasPrompt = new Views.AliasPromptWindow(name, profile.MainName, Path.GetFileName(path), answer =>
        {
            _aliasPrompt = null;
            switch (answer)
            {
                case Views.AliasPromptWindow.Answer.Alias:
                    if (CharacterProfile.Current.Add(name))
                        _vm.Flash($"{name} is read as {CharacterProfile.Current.MainName} from now on — Manager → Data → Reparse brings in its history.");
                    break;
                case Views.AliasPromptWindow.Answer.Other:
                    CharacterProfile.Current.Decline(name);
                    break;
                default:
                    _aliasAskLater.Add(name); // this run only: the next start asks again
                    break;
            }
        });
        var area = SystemParameters.WorkArea;
        _aliasPrompt.WindowStartupLocation = WindowStartupLocation.Manual;
        _aliasPrompt.Left = area.Left + (area.Width - _aliasPrompt.Width) / 2;
        _aliasPrompt.Top = area.Top + 120;
        _aliasPrompt.Show();
        Log.Info($"Aliases: asked whether {name} is {profile.MainName}.");
    }

    /// <summary>The alias list changed: what is remembered per character is the main name's, and the
    /// dumps may now be another name's.</summary>
    private void OnProfileChanged()
    {
        _dumpCache = null;
        string key = ProfileKey();
        if (key.Length > 0)
        {
            if (_combat.CurrentStance.Length == 0) _combat.CurrentStance = _configService.LoadLastStances().GetValueOrDefault(key, "");
            if (_combat.CurrentClasses.Length == 0) (_combat.CurrentClasses, _combat.CurrentLevel) = _configService.LoadLastClasses(key);
            _combat.SeedKnownPets(_configService.LoadKnownPets(key));
        }
        try { _races.RefreshDumps(force: true); } catch { /* no dumps yet */ }
        Log.Info($"Aliases: {CharacterProfile.Current.MainName} is also {string.Join(", ", CharacterProfile.Current.Aliases.DefaultIfEmpty("nobody else"))}.");
    }

    /// <summary>"eqlog_Thorrak_paineel.txt" → "Thorrak".</summary>
    private static string ExtractCharacterName(string path)
    {
        var m = System.Text.RegularExpressions.Regex.Match(
            Path.GetFileName(path), @"^eqlog_(?<name>[A-Za-z]+)[_.]",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? m.Groups["name"].Value : "";
    }

    /// <summary>An explicit Character name in Settings wins; otherwise the log filename's.</summary>
    private void ApplySelfName()
    {
        _stats.SelfName = _detectedName is { Length: > 0 } dn ? dn : "You";
        _leveling.SelfName = _detectedName ?? "";
        // A typed name that is the SAME character as the followed log yields to the log's own: the
        // lines inside say the alias (pet possessive, "slain by", /who).
        string name = !string.IsNullOrWhiteSpace(_config.CharacterName)
                && !(_detectedName.Length > 0 && CharacterProfile.Current.SameCharacter(_config.CharacterName.Trim(), _detectedName))
            ? _config.CharacterName
            : _detectedName;
        if (string.IsNullOrWhiteSpace(name) || _combat.SelfName == name) return;
        _combat.SelfName = name;
        _session.SelfName = name; // the /who level row must be YOUR row
        // The log only prints stances on CHANGE — seed this character's last
        // remembered one so the first fight of the session isn't "unknown".
        // The LIVE name is the followed log's own (the lines say the alias); what is REMEMBERED per
        // character lives under the main name.
        string key = CharacterProfile.Current.Main(name);
        _combat.CurrentStance = _configService.LoadLastStances().GetValueOrDefault(key, "");
        (_combat.CurrentClasses, _combat.CurrentLevel) = _configService.LoadLastClasses(key);
        _combat.SeedKnownPets(_configService.LoadKnownPets(key));
        Log.Info($"Combat parser character name: '{name}'" +
                 (string.IsNullOrWhiteSpace(_config.CharacterName) ? " (auto-detected from log filename)" : ""));
    }

    // ---- hotkeys ------------------------------------------------------------

    private void RegisterHotKeys()
    {
        uint mods = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT;
        NativeMethods.RegisterHotKey(_hwnd, HK_LOCK,   mods, 0x4C); // L
        NativeMethods.RegisterHotKey(_hwnd, HK_TEST,   mods, 0x54); // T
        NativeMethods.RegisterHotKey(_hwnd, HK_HIDE,   mods, 0x48); // H
        NativeMethods.RegisterHotKey(_hwnd, HK_MUTE,   mods, 0x53); // S
        NativeMethods.RegisterHotKey(_hwnd, HK_QUIT,   mods, 0x51); // Q
        NativeMethods.RegisterHotKey(_hwnd, HK_REPOP,  mods, 0x52); // R
        NativeMethods.RegisterHotKey(_hwnd, HK_METER,  mods, 0x44); // D
        NativeMethods.RegisterHotKey(_hwnd, HK_SCT,    mods, 0x43); // C
        NativeMethods.RegisterHotKey(_hwnd, HK_PANELS, mods, 0x50); // P
    }

    private void UnregisterHotKeys()
    {
        foreach (int id in new[] { HK_LOCK, HK_TEST, HK_HIDE, HK_MUTE, HK_QUIT, HK_REPOP, HK_METER, HK_SCT, HK_PANELS })
            NativeMethods.UnregisterHotKey(_hwnd, id);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            switch (wParam.ToInt32())
            {
                case HK_LOCK:   ToggleLock();       handled = true; break;
                case HK_TEST:
                    _engine.AddDemoTimer(); _engine.AddDemoMatrixCell(); _engine.AddDemoTargetCell();
                    _engine.AddDemoReminder();
                    _combat.AddDemoFight(); _combat.AddDemoEnemyDots(); _conditions.AddDemo();
                    if (_sessionWin is not null && !_session.HasData)
                    { _session.AddDemo(DateTime.Now); _sessionWin.Refresh(); }
                    // The newer panels join the demo (owner, 21 Sep: "the last few
                    // panels don't show on Ctrl+Alt+T"): a spell-heavy window on the
                    // incoming panel (it empties by itself), a charm and a mezzed
                    // room on the crowd-control panels (cleared after 15 s).
                    {
                        var dnow = DateTime.Now;
                        double[] dm = { 80, 300, 500, 0, 0, 60, 0, 40, 180, 0, 0, 0, 0, 0, 100 };
                        double[] dsp = { 100, 0, 0, 400, 0, 0, 420, 0, 0, 80, 0, 0, 550, 550, 0 };
                        for (int i = 0; i < 15; i++)
                        {
                            if (dm[i] > 0) _incoming.Add(dnow.AddSeconds(-(14 - i)), dm[i], spell: false);
                            if (dsp[i] > 0) _incoming.Add(dnow.AddSeconds(-(14 - i)), dsp[i], spell: true);
                        }
                        _cc.SeedDemo(dnow, broke: false);
                        var ccDemo = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
                        ccDemo.Tick += (_, _) => { ccDemo.Stop(); _cc.ClearDemo(); };
                        ccDemo.Start();
                    }
                    UpdateMatrixVisibility();
                    OnFlashRequested("FLASH TEST — Get out of the fire!", "#FFCC33");
                    if (!_hidden && !_sctHidden)
                        foreach (var (kind, lane) in _sctLanes)
                            if (kind == CombatParser.SctKind.Progress)
                            {
                                lane.Post("xp", 2.4, flavor: CombatParser.SctFlavor.Melee, text: "+2,4%");
                                lane.Post("Steel Warriors", 5, flavor: CombatParser.SctFlavor.Spell, text: "+5");
                                lane.Post("Befallen Inhabitants", -30, flavor: CombatParser.SctFlavor.Proc, text: "-30");
                            }
                            else lane.SpawnDemo();
                    handled = true; break;
                case HK_HIDE:   ToggleHide();       handled = true; break;
                case HK_PANELS: TogglePanels();     handled = true; break;
                case HK_MUTE:   ToggleMute();       handled = true; break;
                case HK_QUIT:   Close();            handled = true; break;
                case HK_REPOP:  ToggleTimer();      handled = true; break;
                case HK_METER:  ToggleMeter();      handled = true; break;
                case HK_SCT:    ToggleSct();        handled = true; break;
            }
        }
        return nint.Zero;
    }

    // ---- lock / click-through -----------------------------------------------

    private void ToggleLock()
    {
        _vm.Locked = !_vm.Locked;
        _config.Overlay.Locked = _vm.Locked;
        ApplyClickThrough();
        ApplyLockVisual();
        _selfMatrix?.SetLocked(_vm.Locked);
        _targetMatrix?.SetLocked(_vm.Locked);
        _enemyDotsWin?.SetLocked(_vm.Locked);
        _incomingWin?.SetLocked(_vm.Locked);
        _tsWin?.SetLocked(_vm.Locked);
        _charmWin?.SetLocked(_vm.Locked);
        _mezWin?.SetLocked(_vm.Locked);
        _moteTickerWin?.SetLocked(_vm.Locked);
        _conditionsWin?.SetLocked(_vm.Locked);
        _skyHelperWin?.SetLocked(_vm.Locked);
        _trackedWin?.SetLocked(_vm.Locked);
        _factionWin?.SetLocked(_vm.Locked);
        _sessionWin?.SetLocked(_vm.Locked);
        _remindersWin?.SetLocked(_vm.Locked);
        _flash?.SetLocked(_vm.Locked);
        foreach (var lane in _sctLanes.Values) lane.SetLocked(_vm.Locked);
        _configService.SaveWindowState(_config.Overlay);
    }

    private void ApplyClickThrough()
    {
        if (_hwnd != nint.Zero && _vm is not null)
            NativeMethods.SetClickThrough(_hwnd, _vm.Locked);
    }

    private void ApplyLockVisual() =>
        RootBorder.Background = _vm.Locked ? Brushes.Transparent : UnlockedBackdrop;

    private void ToggleEnemyDots()
    {
        _config.Overlay.EnemyDotsVisible = !_config.Overlay.EnemyDotsVisible;
        _configService.SaveSettings(_config);
        RebuildEnemyDotsWindow();
        RebuildIncomingWindow();
        RebuildCharmWindow();
        RebuildMezWindow();
        _vm.Flash(_config.Overlay.EnemyDotsVisible ? "Enemy DoTs shown." : "Enemy DoTs hidden.");
    }

    private void ToggleMoteTicker()
    {
        _config.Overlay.MoteTickerVisible = !_config.Overlay.MoteTickerVisible;
        _configService.SaveSettings(_config);
        RebuildMoteTickerWindow();
        _vm.Flash(_config.Overlay.MoteTickerVisible ? "Mote ticker shown." : "Mote ticker hidden.");
    }

    private void ToggleHide()
    {
        _userHidden = !_userHidden;
        ApplyHidden();
    }

    /// <summary>The toolbar's eye (owner request, 7 Sep): every panel hides,
    /// the toolbar stays so the eye is still there to click. Like mute, a
    /// state the toolbar glyph mirrors.</summary>
    private void TogglePanels()
    {
        _panelsHidden = !_panelsHidden;
        _vm.PanelsHidden = _panelsHidden;
        ApplyHidden();
        _vm.Flash(_panelsHidden ? "Panels hidden — toolbar stays." : "Panels back.");
    }

    /// <summary>Showing a specific panel while everything is hidden means
    /// "bring the overlay back" — every user-made hide clears (the game-focus
    /// watch is not the user's and keeps its say).</summary>
    private void UnhideAll()
    {
        _userHidden = false;
        _panelsHidden = false;
        _vm.PanelsHidden = false;
        ApplyHidden();
    }

    /// <summary>Push the effective hidden state (<see cref="_hidden"/>) to
    /// every panel — and, for the game-focus watch only, to the pages pinned
    /// above the game: a pinned Quests window follows the HUD out of the way
    /// while you read the wiki, and comes back with it.</summary>
    private void ApplyHidden()
    {
        foreach (var page in new Window?[] { _skyWindow, _lootWindow, _inventoryWindow, _historyWindow, _raidsWindow })
            if (page is { Topmost: true })
                SetWindowVisibility(page, _gameAway ? Visibility.Hidden : Visibility.Visible, "pinned page");
        ApplyCursorRing(); // the ring hides with everything else
        _enemyDotsWin?.SetHidden(_hidden);
        _incomingWin?.SetHidden(_hidden);
        _charmWin?.SetHidden(_hidden);
        _mezWin?.SetHidden(_hidden);
        _tsWin?.SetHidden(_hidden);
        _moteTickerWin?.SetHidden(_hidden);
        _conditionsWin?.SetHidden(_hidden);
        _skyHelperWin?.SetHidden(_hidden);
        _trackedWin?.SetHidden(_hidden);
        _factionWin?.SetHidden(_hidden);
        _sessionWin?.SetHidden(_hidden);
        _remindersWin?.SetHidden(_hidden);
        UpdateBarsVisibility();
        UpdateMatrixVisibility();
        UpdateTimerVisibility();
        UpdateMeterVisibility();
        UpdateSctVisibility();
        UpdateFlashVisibility();
        UpdateToolbarVisibility();
    }

    /// <summary>
    /// Tray recovery hammer: home every panel AND unlock + unhide. A locked
    /// overlay with no active bars is invisible — recovery must reveal it.
    /// </summary>
    private void ResetPosition()
    {
        _userHidden = false;
        _panelsHidden = false;
        _vm.PanelsHidden = false;
        _gameAway = false;
        _gameAwayTracker.Reset();
        Visibility = Visibility.Visible;
        Topmost = true;
        Activate();

        if (_vm.Locked)
        {
            _vm.Locked = false;
            _config.Overlay.Locked = false;
            ApplyClickThrough();
            ApplyLockVisual();
            _selfMatrix?.SetLocked(false);
            _targetMatrix?.SetLocked(false);
            _enemyDotsWin?.SetLocked(false);
            _incomingWin?.SetLocked(false);
            _tsWin?.SetLocked(false);
            _charmWin?.SetLocked(false);
            _mezWin?.SetLocked(false);
            _moteTickerWin?.SetLocked(false);
            _conditionsWin?.SetLocked(false);
            _skyHelperWin?.SetLocked(false);
            _trackedWin?.SetLocked(false);
            _factionWin?.SetLocked(false);
            _sessionWin?.SetLocked(false);
            _remindersWin?.SetLocked(false);
            _flash?.SetLocked(false);
            foreach (var lane in _sctLanes.Values) lane.SetLocked(false);
            _configService.SaveWindowState(_config.Overlay);
        }

        _mainPlacement?.ResetToDefault();
        _selfMatrix?.ResetPosition();
        _targetMatrix?.ResetPosition();
        _enemyDotsWin?.ResetPosition();
        _incomingWin?.ResetPosition();
        _tsWin?.ResetPosition();
        _charmWin?.ResetPosition();
        _mezWin?.ResetPosition();
        _moteTickerWin?.ResetPosition();
        _conditionsWin?.ResetPosition();
        _skyHelperWin?.ResetPosition();
        _trackedWin?.ResetPosition();
        _factionWin?.ResetPosition();
        _sessionWin?.ResetPosition();
        _remindersWin?.ResetPosition();
        _timer?.ResetPosition();
        _meter?.ResetPosition();
        _flash?.ResetPosition();
        _toolbarWin?.ResetPosition();
        foreach (var lane in _sctLanes.Values) lane.ResetPosition();
        _toolbarHidden = false; // recovery must reveal everything
        _config.Overlay.ToolbarVisible = true;
        _barsHidden = false;
        _config.Overlay.BarsVisible = true;
        UpdateBarsVisibility();
        UpdateMatrixVisibility();
        UpdateTimerVisibility();
        UpdateMeterVisibility();
        UpdateSctVisibility();
        UpdateToolbarVisibility();
        _vm?.Flash("Panels reset — overlay unlocked.");
    }

    // ---- config -------------------------------------------------------------

    private void OpenManager(string? page = null)
    {
        if (_manager is null)
        {
            _manager = new TriggerManagerWindow(_configService, _config, _logBus, _alerts, _raids, _spellLib, _combat, OnManagerApplied, _durations,
                logStatus: () => _vm.LogStatus)
            {
                ReparseFullLogRequested = ReparseFullLogAsync,
                ReparseOtherRequested = MergeLogFileAsync,
                ResetAndRebuildRequested = ResetAndRebuildAsync,
                AuditSkyRequested = AuditSkyLedgerAsync,
                SkyDriftPreview = SkyDriftPreview,
                RealignSkyRequested = RealignSkyLedger,
                TradeskillValue = sk => _tradeskills.ValueOf(sk),
                TradeskillValueSet = (sk, v) => _tradeskills.SetValue(sk, v),
                SpellYield = _yield,
                // /who first; the loadout name ("Enc-Shm-SK") until a /who names the combo.
                ClassesText = () => KnownClassesText() is { Length: > 0 } k ? k : SpellEfficiency.ClassesFromName(_config.ActiveLoadout),
                CurrentLevel = EffLevel,
                WhoSnapshot = EffSnapshotText,
                LogPath = () => _watcher?.CurrentPath,
            };
            _manager.Closed += (_, _) => _manager = null;
            _manager.Show();
        }
        // The window has two faces: the bolt's pages open it as TRIGGERS,
        // everything else as SETTINGS (Johan's split, one save machinery).
        _manager.SetMode(page is "Triggers" or "Loadouts" ? "triggers" : "settings");
        if (page is not null) _manager.SelectPage(page);
        BringToFront(_manager);
    }

    /// <summary>Start or stop the game-focus watch per the General setting.
    /// Twice a second: who owns the foreground window? Our own windows and
    /// the game (any exe under the followed log's install root) keep the
    /// overlay; anything else, after a short grace, hides it (see
    /// <see cref="GameFocus"/>). Turning the setting off always unhides.</summary>
    private void ApplyGameFocusWatch()
    {
        if (_config.Overlay.HideWhenGameAway)
        {
            if (_focusTimer is not null) return;
            _focusTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _focusTimer.Tick += (_, _) => PollGameFocus();
            _focusTimer.Start();
        }
        else
        {
            _focusTimer?.Stop();
            _focusTimer = null;
            _gameAwayTracker.Reset();
            if (_gameAway)
            {
                _gameAway = false;
                ApplyHidden();
            }
        }
    }

    private void PollGameFocus()
    {
        var (pid, exe) = NativeMethods.ForegroundProcess();
        string eqRoot = InventoryStore.EqRootOf(_watcher?.CurrentPath ?? "");
        bool keep = GameFocus.Keep(exe, pid, Environment.ProcessId, eqRoot);
        bool away = _gameAwayTracker.Update(keep, DateTime.Now);
        if (away == _gameAway) return;
        _gameAway = away;
        ApplyHidden();
    }

    /// <summary>
    /// Force a window to the foreground. The overlay is a no-activate topmost
    /// window, so a child window it opens won't come to front on its own — the
    /// brief Topmost toggle bumps it above everything, then releases.
    /// </summary>
    private static void BringToFront(Window w)
    {
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        try { w.Show(); }
        catch (InvalidOperationException ex)
        {
            Log.Warn($"BringToFront: {w.GetType().Name} is already closed - {ex.Message}");
            return;
        }
        w.Activate();
        bool pinned = w.Topmost; // a pinned page (title-row pin) stays pinned
        w.Topmost = true;
        w.Topmost = pinned;
        w.Focus();
    }

    /// <summary>Load the active loadout's (compiled) triggers into <paramref name="cfg"/>.</summary>
    private void LoadActiveLoadoutInto(AppConfig cfg)
    {
        Loadout? lo = null;
        try { lo = _configService.LoadLoadout(cfg.ActiveLoadout); }
        catch (Exception ex)
        {
            MessageBox.Show($"Loadout '{cfg.ActiveLoadout}' has an invalid pattern:\n{ex.Message}",
                "EQL Assistant", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        if (lo is null)
        {
            foreach (var candidate in _configService.ListLoadouts())
            {
                try { lo = _configService.LoadLoadout(candidate.Name); if (lo is not null) break; }
                catch { /* skip a broken loadout */ }
            }
        }

        if (lo is not null)
        {
            cfg.Triggers = lo.Triggers;
            cfg.ActiveLoadout = lo.Name;
        }

        MergeGlobalRespawns(cfg);
    }

    /// <summary>
    /// Respawn timers are global (respawns.json), not per-loadout — merge them
    /// into the active trigger set so they survive loadout switches.
    /// </summary>
    /// <summary>In-memory respawn entries, refreshed on every merge — the
    /// repop watch reads alert config from here every tick, never the disk.</summary>
    private List<Models.RespawnEntry> _respawnCache = new();

    private void MergeGlobalRespawns(AppConfig cfg)
    {
        _respawnCache = _configService.LoadRespawns();
        cfg.Triggers.RemoveAll(t => t.Panel == Panels.TimerAuto);
        cfg.Triggers.AddRange(_configService.BuildRespawnTriggers());
        _respawnLearner.UpdateEntries(_respawnCache);
        _timer?.RefreshWatching(); // the watching rows mirror the list
    }

    // ---- respawn learner (death → next-appearance gaps + UP sightings) --------

    private readonly Services.RespawnLearner _respawnLearner = new();

    private void WireRespawnLearner()
    {
        _respawnLearner.Sighted += name => _timer?.NotifySighted(name);
        _respawnLearner.ZoneChanged += zone => _timer?.SetZone(zone);
        _respawnLearner.GapLearned += (name, gap, when) =>
        {
            var entry = _respawnCache.FirstOrDefault(r =>
                r.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (entry is null) return;
            entry.AddGap(gap, when);
            _configService.SaveRespawns(_respawnCache);
            // Re-merge so the timerAuto trigger picks up the new estimate —
            // the engine holds the same trigger list instance.
            MergeGlobalRespawns(_config);
            _engine.UpdateConfig(_config);
            double est = entry.EffectiveSeconds ?? gap;
            _vm.Flash($"{name}: respawn ≤ {Services.DurationText.Compact(est)} ({entry.Gaps.Count} gap{(entry.Gaps.Count == 1 ? "" : "s")})");
            Log.Info($"[respawn] {name} gap {gap:0}s recorded — estimate now {est:0}s from {entry.Gaps.Count} gap(s).");
        };
    }

    /// <summary>Apply settings + active loadout saved from the manager, live.</summary>
    private void OnManagerApplied(string activeName)
    {
        AppConfig cfg;
        try { cfg = _configService.LoadSettings(); }
        catch { cfg = _config; }

        // Keep the live window position/lock rather than the persisted values.
        cfg.Overlay.Left = Left;
        cfg.Overlay.Top = Top;
        cfg.Overlay.Locked = _vm.Locked;
        cfg.ActiveLoadout = activeName;
        LoadActiveLoadoutInto(cfg);

        _config = cfg;
        _alerts.Muted = cfg.Overlay.Muted;
        _alerts.ApplyVoice(cfg.Overlay.VoiceName, cfg.Overlay.VoiceRate);
        _timerHidden = !cfg.Overlay.TimerVisible;
        _meterHidden = !cfg.Overlay.MeterVisible;
        _skillsHidden = !cfg.Overlay.SkillTrackerVisible;
        _flashHidden = !cfg.Overlay.FlashVisible;
        _sctHidden = !cfg.Overlay.SctVisible;
        _toolbarHidden = !cfg.Overlay.ToolbarVisible;
        _barsHidden = !cfg.Overlay.BarsVisible;
        _combat.PetName = cfg.Overlay.PetName;
        _combat.IdleSeconds = CombatParser.NormalizeIdle(cfg.Overlay.MeterIdleSeconds);
        ApplySelfName();

        bool wasLocked = _vm.Locked;
        // No Reset here: UpdateConfig prunes what the new config dropped but
        // keeps running bars and active matrix timers alive across a save.
        _engine.UpdateConfig(cfg);

        // Rebuild the VM so sizing/header changes take effect immediately.
        _vm = new OverlayViewModel(_engine, cfg)
        {
            Locked = wasLocked,
            LoadoutName = cfg.ActiveLoadout,
        };
        DataContext = _vm;

        SizerHost.Width = cfg.Overlay.Width;
        ApplyOpacity();
        ApplyLockVisual();
        StartWatcher();
        _mainPlacement?.Reload();   // pick up any anchor change from Settings
        RebuildMatrixWindows();

        // The watch and meter are updated IN PLACE: rebuilding them would wipe
        // running repop timers (and close an open fight-history window).
        if (_timer is null) RebuildTimerWindow();
        else { _timer.ApplySettings(cfg.Overlay.Opacity); UpdateTimerVisibility(); }
        if (_meter is null) RebuildMeterWindow();
        else
        {
            _meter.ApplySettings(cfg.Overlay.Opacity,
                cfg.Overlay.SkillTrackerSkills, cfg.Overlay.SkillTrackerVisible,
                cfg.Overlay.ProcWatcherVisible, cfg.Overlay.MeterSoloMode);
            UpdateMeterVisibility();
        }

        RebuildFlashWindow();
        RebuildSctLanes();
        ApplyShieldSettings();
        RebuildConditionsWindow(); // its page owns visibility now
        RebuildSkyHelperWindow();  // ditto — the Sky helper page arrived
        RebuildFactionHelperWindow();
        ApplyCursorRing();
        ApplyGameFocusWatch();
        if (_toolbarWin is not null)
        {
            _toolbarWin.DataContext = _vm; // rebound: the VM was rebuilt above
            SyncToolbarVm();
            _toolbarWin.ReloadPlacement();
            UpdateToolbarVisibility();
        }
        UpdateBarsVisibility();
        _vm.Flash("Settings applied.");
        Log.Info($"Settings applied from manager. loadout='{cfg.ActiveLoadout}', triggers={cfg.Triggers.Count}, " +
                 $"selfCells={_engine.SelfCells.Count}");
    }

    private void ApplyLoadout(string name)
    {
        Loadout? lo;
        try { lo = _configService.LoadLoadout(name); }
        catch { _vm.Flash($"Loadout '{name}' has a bad pattern."); return; }
        if (lo is null) return;

        _config.Triggers = lo.Triggers;
        _config.ActiveLoadout = lo.Name;
        _spellLib.HealLibraryTriggers(_config.Triggers); // pre-2.9 lib types heal
        MergeGlobalRespawns(_config);
        _configService.SaveSettings(_config); // remember the choice

        _engine.Reset();
        _engine.UpdateConfig(_config);
        UpdateMatrixVisibility();
        _vm.LoadoutName = lo.Name;
        _vm.Flash($"Switched to: {lo.Name}");
        Log.Info($"Loadout switched to '{lo.Name}' ({lo.Triggers.Count} triggers)");
    }

    // ---- repop / respawn timer ----------------------------------------------

    // ---- detached toolbar (command strip) -------------------------------------

    private Views.ToolbarWindow? _toolbarWin;
    private bool _toolbarHidden;

    /// <summary>The command strip lives in its own always-clickable window; the
    /// padlock only governs the other panels. Hide it via ☰/tray → Panels.</summary>
    private void BuildToolbarWindow()
    {
        _toolbarWin = new Views.ToolbarWindow(_configService)
        {
            DataContext = _vm,
            QuitRequested = Close,
            LockRequested = ToggleLock,
            MuteRequested = ToggleMute,
            PanelsRequested = TogglePanels,
            ManageRequested = () => OpenManager(),
            TriggerRequested = () => OpenManager("Triggers"),
            MenuRequested = el => ShowMainMenu(el as UIElement),
            RaidRequested = OpenRaidKills,
            QuestsRequested = OpenSkyQuests,
            LootRequested = OpenLootHistory,
            SheetRequested = OpenCharacterSheet,
            ToolsRequested = _ => OpenTools(),
        };
        _toolbarWin.SetTradeskillButton(_config.Overlay.TradeskillToolbarBtn);
        _toolbarWin.Show();
        HookBadges();
        SyncToolbarVm();
        UpdateToolbarVisibility();
    }

    private void UpdateToolbarVisibility()
    {
        if (_toolbarWin is not null)
            SetWindowVisibility(_toolbarWin, !_userHidden && !_gameAway && !_toolbarHidden
                ? Visibility.Visible : Visibility.Hidden, "toolbar"); // the eye's hide spares the toolbar
    }

    private void ToggleToolbar()
    {
        _toolbarHidden = !_toolbarHidden;
        _config.Overlay.ToolbarVisible = !_toolbarHidden;
        _configService.SaveSettings(_config);
        UpdateToolbarVisibility();
    }

    // ---- buff bars panel (this window) ----------------------------------------

    private bool _barsHidden;

    private void UpdateBarsVisibility() =>
        Visibility = !_hidden && !_barsHidden ? Visibility.Visible : Visibility.Hidden;

    private void ToggleBars()
    {
        _barsHidden = !_barsHidden;
        _config.Overlay.BarsVisible = !_barsHidden;
        _configService.SaveSettings(_config);
        UpdateBarsVisibility();
        _vm.Flash(_barsHidden ? "Buff bars hidden." : "Buff bars shown.");
    }

    /// <summary>Toolbar ☰ — the SLIM play-time menu: what isn't already a
    /// toolbar button. A WPF ContextMenu, so it wears the app's dark theme
    /// (the WinForms tray menu stays native — the OS look is expected there)
    /// and each Panels row carries a REAL settings-cog button.</summary>
    private ContextMenu? _burgerMenu;

    private void ShowMainMenu(UIElement? target)
    {
        _burgerMenu ??= BuildBurgerMenu();
        // A PlacementTarget is load-bearing, not cosmetic: without one a
        // programmatically-opened ContextMenu has no tree context — Windows'
        // handedness setting decides which side it opens on, and SUBMENUS
        // silently refuse to open at all.
        _burgerMenu.PlacementTarget = target;
        _burgerMenu.Placement = target is null
            ? System.Windows.Controls.Primitives.PlacementMode.MousePoint
            : System.Windows.Controls.Primitives.PlacementMode.Bottom;
        _burgerMenu.IsOpen = true;
    }

    private ContextMenu BuildBurgerMenu()
    {
        var menu = new ContextMenu();

        // Create-trigger moved to its own toolbar button; the cog's menu
        // leads with the Manager itself.
        var settings = new MenuItem { Header = "Settings…" };
        settings.Click += (_, _) => OpenManager();
        menu.Items.Add(settings);
        var tools = new MenuItem { Header = "Tools…" };
        tools.Click += (_, _) => OpenTools();
        menu.Items.Add(tools);
        menu.Items.Add(new Separator());

        var panels = new MenuItem { Header = "Panels" };
        panels.Items.Add(BurgerPanelRow("Toolbar", ToggleToolbar, "General", () => !_toolbarHidden));
        panels.Items.Add(BurgerPanelRow("Buff bars", ToggleBars, "Bars & matrices", () => !_barsHidden));
        panels.Items.Add(BurgerPanelRow("Self-buffs matrix", ToggleSelfMatrix, "Bars & matrices", () => _config.Overlay.SelfMatrixVisible));
        panels.Items.Add(BurgerPanelRow("Target-debuffs matrix", ToggleTargetMatrix, "Bars & matrices", () => _config.Overlay.TargetMatrixVisible));
        panels.Items.Add(BurgerPanelRow("Rebuff reminders", ToggleReminders, "Bars & matrices", () => _config.Overlay.RemindersVisible));
        panels.Items.Add(BurgerPanelRow("Enemy DoTs", ToggleEnemyDots, "Bars & matrices", () => _config.Overlay.EnemyDotsVisible));
        panels.Items.Add(BurgerPanelRow("Incoming damage (stance helper)", ToggleIncoming, "Incoming damage", () => _config.Overlay.IncomingVisible));
        panels.Items.Add(BurgerPanelRow("Charm card", ToggleCharmCard, "Crowd control", () => _config.Overlay.CharmCardVisible));
        panels.Items.Add(BurgerPanelRow("Mez panel", ToggleMezPanel, "Crowd control", () => _config.Overlay.MezPanelVisible));
        panels.Items.Add(BurgerPanelRow("Mote ticker", ToggleMoteTicker, "Bars & matrices", () => _config.Overlay.MoteTickerVisible));
        panels.Items.Add(BurgerPanelRow("Condition badges (stun/fear)", ToggleConditions, "Condition badges", () => _config.Overlay.ConditionsVisible));
        // "Sky droppers", NOT "Sky quest helper": the Quests WINDOW (toolbar !)
        // is a different thing, and the old name kept getting mistaken for it.
        panels.Items.Add(BurgerPanelRow("Quest droppers", ToggleSkyHelper, "Quest droppers", () => _config.Overlay.SkyHelperVisible));
        panels.Items.Add(BurgerPanelRow("Tracked quest cards (epics, trials)", ToggleTrackedCards, "Quest droppers", () => _config.Overlay.TrackedCardsVisible));
        panels.Items.Add(BurgerPanelRow("Faction helper (race unlocks)", ToggleFactionHelper, "Quest droppers", () => _config.Overlay.FactionHelperVisible));
        panels.Items.Add(BurgerPanelRow("Session stats (XP/AA/motes)", ToggleSessionStats, null, () => _config.Overlay.SessionStatsVisible));
        panels.Items.Add(BurgerPanelRow("Spawn timer", ToggleTimer, "Spawn timer", () => !_timerHidden));
        panels.Items.Add(BurgerPanelRow("Tradeskill helper", ToggleTradeskill, "Tradeskills", () => _config.Overlay.TradeskillVisible));
        panels.Items.Add(BurgerPanelRow("DPS meter", ToggleMeter, "DPS + Skills, Procs", () => !_meterHidden));
        panels.Items.Add(BurgerPanelRow("DPS meter · skills section", ToggleSkills, "DPS + Skills, Procs", () => !_skillsHidden));
        panels.Items.Add(BurgerPanelRow("DPS meter · proc watcher", ToggleProcs, "DPS + Skills, Procs", () => _config.Overlay.ProcWatcherVisible));
        panels.Items.Add(BurgerPanelRow("Scrolling combat text", ToggleSct, "Scrolling combat text", () => !_sctHidden));
        panels.Items.Add(BurgerPanelRow("Flash alerts", ToggleFlash, "Flash alerts", () => !_flashHidden));
        panels.SubmenuOpened += (_, _) =>
        {
            foreach (var it in panels.Items.OfType<MenuItem>())
                if (it.Tag is Func<bool> isOn) it.IsChecked = isOn();
        };
        menu.Items.Add(panels);

        int knownLevel = KnownLevel();
        var whatsNew = new MenuItem
        {
            Header = knownLevel > 0 ? $"What's new at level {knownLevel}…" : "What's new at your level… (type /who first)",
            IsEnabled = knownLevel > 0,
            ToolTip = "The spells your combo unlocks at your current level — the card that shows on a ding",
        };
        whatsNew.Click += (_, _) => ShowLevelUp(KnownLevel());
        menu.Items.Add(whatsNew);

        var loadout = new MenuItem { Header = "Loadout" };
        loadout.Items.Add(new MenuItem { Header = "…" }); // arrow seed; replaced on open
        loadout.SubmenuOpened += (_, _) =>
        {
            loadout.Items.Clear();
            foreach (var name in _configService.ListLoadouts().Select(l => l.Name))
            {
                string captured = name;
                var mi = new MenuItem
                {
                    Header = name,
                    IsChecked = string.Equals(name, _config.ActiveLoadout, StringComparison.OrdinalIgnoreCase),
                };
                mi.Click += (_, _) => ApplyLoadout(captured);
                loadout.Items.Add(mi);
            }
            loadout.Items.Add(new Separator());
            var manage = new MenuItem { Header = "Manage loadouts…" };
            manage.Click += (_, _) => OpenManager("Loadouts");
            loadout.Items.Add(manage);
        };
        menu.Items.Add(loadout);

        menu.Items.Add(new Separator());
        var recap = new MenuItem { Header = "Show last death recap" };
        recap.Click += (_, _) => OpenDeathRecap();
        menu.Items.Add(recap);
        var catchUp = new MenuItem { Header = "Catch up from today's log" };
        catchUp.Click += (_, _) => _ = CatchUpTodayAsync();
        menu.Items.Add(catchUp);

        return menu;
    }

    /// <summary>One Panels row: the NAME toggles the panel (with a live
    /// checkmark); the right-aligned ⚙ — a real button — jumps to that
    /// panel's settings page. Rows without a page carry no cog.</summary>
    private MenuItem BurgerPanelRow(string text, Action toggle, string? settingsPage, Func<bool> isOn)
    {
        var item = new MenuItem { Tag = isOn };
        if (settingsPage is null)
        {
            item.Header = text;
        }
        else
        {
            var dock = new DockPanel { LastChildFill = true, MinWidth = 220 };
            var cog = new Button
            {
                Content = "\uE713", // MDL2 gear, same as the toolbar cog
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 12,
                Padding = new Thickness(4, 1, 4, 1),
                Margin = new Thickness(10, 0, 0, 0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = new SolidColorBrush(Color.FromRgb(0x7F, 0x93, 0xAD)),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = $"Settings — {settingsPage}",
            };
            cog.Click += (_, e) =>
            {
                e.Handled = true;
                if (_burgerMenu is not null) _burgerMenu.IsOpen = false;
                OpenManager(settingsPage);
            };
            DockPanel.SetDock(cog, Dock.Right);
            dock.Children.Add(cog);
            dock.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            item.Header = dock;
        }
        item.Click += (_, _) => toggle();
        return item;
    }

    /// <summary>A "timerAuto" trigger matched (e.g. a named mob death) — start the watch.</summary>
    private void OnTimerRequested(double seconds, string name)
    {
        // A kill starts the clock — it never re-opens a panel you hid (owner,
        // 21 Sep: "I turn off the panel and it comes back"). The clock runs
        // behind the scenes; the spawn notice still speaks.
        _timer?.StartWith(seconds, name);
        _vm.Flash($"{name} down — spawn timer started.");
        Log.Info($"Auto-started spawn timer ({seconds:0}s) from trigger '{name}'.");
    }

    // ---- interrupt / resist notices ------------------------------------------

    private DateTime _lastInterruptAlert, _lastResistAlert;

    /// <summary>The audible half of a moment badge. A short per-kind cooldown
    /// keeps a chain-bashed cast from stacking dings on dings.</summary>
    private DateTime _lastStanceAlert = DateTime.MinValue;
    private const double StanceNoticeCooldownSec = 12;

    /// <summary>The wrong-stance notice: evaluated on every hit you take —
    /// when the other stance would halve most of it, say so, once per 12 s.</summary>
    private void CheckStanceNotice()
    {
        var o = _config.Overlay;
        if (!o.StanceNoticeEnabled) return;
        var now = DateTime.Now;
        if ((now - _lastStanceAlert).TotalSeconds < StanceNoticeCooldownSec) return;
        var adv = _incoming.SwitchAdvice(now, _combat.CurrentStance, o.StanceNoticeWindowSec, Math.Clamp(o.StanceNoticeShare, 50, 100) / 100.0);
        if (adv.Target.Length == 0) return;
        _lastStanceAlert = now;
        Log.Info($"Stance notice: {adv.Share * 100:0}% over {o.StanceNoticeWindowSec} s ({adv.Hits} hits) — switch to {adv.Target} (in '{_combat.CurrentStance}')");
        if (o.StanceNoticeMode == "speak")
            _alerts.Fire(StancePhrase(o.StanceNoticeSpeak, adv.Target), null);
        else if (!string.IsNullOrWhiteSpace(o.StanceNoticeSound))
            _alerts.Fire(null, o.StanceNoticeSound);
    }

    /// <summary>"Switch to {stance}" → "Switch to mage hunter"; an empty template speaks the default.</summary>
    public static string StancePhrase(string template, string target) =>
        (string.IsNullOrWhiteSpace(template) ? "Switch to {stance}" : template).Replace("{stance}", target, StringComparison.OrdinalIgnoreCase);

    /// <summary>The Manager's damage shield block → the watcher (start-up and every save).</summary>
    private void ApplyShieldSettings()
    {
        var o = _config.Overlay;
        _shields.Enabled = o.ShieldWarnEnabled;
        _shields.Threshold = o.ShieldWarnDamage > 0 ? o.ShieldWarnDamage : DamageShieldWatch.DefaultDamage;
        _shields.Pets = o.ShieldWarnPets;
        if (!o.ShieldWarnEnabled) _shields.Clear();
    }

    /// <summary>A shielded mob's badge just opened: the one notice for that mob.</summary>
    private void OnShieldWarned(DamageShieldWatch.View shield)
    {
        var o = _config.Overlay;
        if (!o.ShieldNoticeEnabled) return;
        if (o.ShieldNoticeMode == "speak")
            _alerts.Fire(string.IsNullOrWhiteSpace(o.ShieldNoticeSpeak) ? "Damage shield" : o.ShieldNoticeSpeak, null);
        else if (!string.IsNullOrWhiteSpace(o.ShieldNoticeSound))
            _alerts.Fire(null, o.ShieldNoticeSound);
    }

    private void OnConditionMoment(string kind)
    {
        if (kind is not (ConditionWatcher.Interrupted or ConditionWatcher.Resisted)) return; // the charm break speaks for itself
        bool interrupt = kind == ConditionWatcher.Interrupted;
        var o = _config.Overlay;
        if (!(interrupt ? o.InterruptNoticeEnabled : o.ResistNoticeEnabled)) return;

        var now = DateTime.Now;
        if ((now - (interrupt ? _lastInterruptAlert : _lastResistAlert)).TotalSeconds < 2.5) return;
        if (interrupt) _lastInterruptAlert = now; else _lastResistAlert = now;

        if ((interrupt ? o.InterruptNoticeMode : o.ResistNoticeMode) == "speak")
        {
            string phrase = interrupt ? o.InterruptNoticeSpeak : o.ResistNoticeSpeak;
            _alerts.Fire(string.IsNullOrWhiteSpace(phrase)
                ? (interrupt ? "Interrupted!" : "Resisted!") : phrase, null);
        }
        else
        {
            string sound = interrupt ? o.InterruptNoticeSound : o.ResistNoticeSound;
            if (!string.IsNullOrWhiteSpace(sound)) _alerts.Fire(null, sound);
        }
    }

    private void ToggleMute()
    {
        _alerts.Muted = !_alerts.Muted;
        _config.Overlay.Muted = _alerts.Muted;
        _vm.Muted = _alerts.Muted;
        _vm.Flash(_alerts.Muted ? "Alerts muted." : "Alerts on.");
    }

    /// <summary>Raid-target fights are keepers by definition: auto-★ them into
    /// the persistent history and stamp the kill with time-to-kill + the fight
    /// link (the Raid Kills window's "fight ↗" button).</summary>
    private void OnFightArchived(CombatParser.FightRecord rec)
    {
        if (!_raids.IsTarget(rec.Label)) return;
        _raids.AttachFight(rec.Label, rec.EndedAt, rec.DurationSeconds);

        var saved = _configService.SavedFights;
        if (saved.Any(s => s.EndedAt == rec.EndedAt && s.Label == rec.Label)) return;
        saved.Add(rec);
        saved.Sort((a, b) => b.EndedAt.CompareTo(a.EndedAt));
        _configService.SaveSavedFights();
        Log.Info($"Raid fight auto-kept: {rec.Label} ({rec.DurationSeconds:0}s).");
    }

    private HistoryWindow? _historyWindow;

    /// <summary>Open the fight history focused on one fight (raid kill links).</summary>
    private void OpenFightHistory(DateTime endedAt, string label)
    {
        if (_historyWindow is null)
        {
            _historyWindow = new HistoryWindow(_combat, _configService, _loot,
                () => _config.Overlay.MeterSoloMode, _resists);
            _historyWindow.Closed += (_, _) => _historyWindow = null;
            _historyWindow.Show();
        }
        BringToFront(_historyWindow);
        _historyWindow.SelectFight(endedAt, label);
    }

    // ---- toolbar state + badges (21 Sep) ---------------------------------------

    /// <summary>The view-model carries the toolbar's states; it is rebuilt on
    /// every settings apply, so this runs after each rebuild too.</summary>
    private void SyncToolbarVm()
    {
        _vm.ToolbarLabels = _config.Overlay.ToolbarLabels;
        _vm.TradeskillOpen = _config.Overlay.TradeskillVisible;
        _vm.Muted = _alerts.Muted;
        SyncBadges();
    }

    /// <summary>Quests ready to hand in (standing); drops and raid kills since
    /// their window was last looked at (live lines only, never replays).</summary>
    private void SyncBadges()
    {
        _vm.QuestBadge = ReadyQuestCount();
        _vm.LootBadge = _lootWindow is null ? _lootNew : 0;
        _vm.RaidBadge = _raidsWindow is null ? _raidNew : 0;
    }

    private int ReadyQuestCount()
    {
        try
        {
            ApplySkySnapshot();
            return _skyQuests.Quests.Count(q => !_skyQuests.IsCompleted(q)
                && _skyQuests.Progress(q) is { Need: > 0 } pr && pr.Have >= pr.Need);
        }
        catch { return 0; }
    }

    private void HookBadges()
    {
        if (_badgeHooks) return;
        _badgeHooks = true;
        _loot.Added += _ => { if (!_reparsing && _lootWindow is null) { _lootNew++; Dispatcher.BeginInvoke(SyncBadges); } };
        _raids.KillRecorded += (_, _) => { if (!_reparsing && _raidsWindow is null) { _raidNew++; Dispatcher.BeginInvoke(SyncBadges); } };
        _skyQuests.Changed += () => Dispatcher.BeginInvoke(SyncBadges);
    }

    private void OpenRaidKills()
    {
        _raidNew = 0;
        SyncBadges();
        if (_raidsWindow is null)
        {
            _raidsWindow = new RaidKillsWindow(_raids) { OpenFightRequested = OpenFightHistory };
            _raidsWindow.Closed += (_, _) => _raidsWindow = null;
            _raidsWindow.Show();
        }
        BringToFront(_raidsWindow);
    }

    private Views.LootWindow? _lootWindow;

    private void OpenLootHistory()
    {
        _lootNew = 0;
        SyncBadges();
        if (_lootWindow is null)
        {
            // The Loot window also hosts the item browser (All items ·
            // Exaltations · Armor sets) over the same dump the Character
            // window reads.
            string logPath = _watcher?.CurrentPath ?? "";
            var (name, server) = ProfileOfLog(logPath);
            _lootWindow = new Views.LootWindow(_loot,
                InventoryStore.EqRootOf(logPath), name, server, _session);
            _lootWindow.Closed += (_, _) => _lootWindow = null;
            _lootWindow.Show();
        }
        BringToFront(_lootWindow);
    }

    private Views.InventoryWindow? _inventoryWindow;

    /// <summary>The ONE Character window (sheet · all items · exaltations ·
    /// focus board) over the game's own inventory dump. The toolbar's helm
    /// and chest are two doors into it, each landing on its own tab.</summary>
    private void OpenCharacterWindow(string tab)
    {
        if (_inventoryWindow is null)
        {
            string logPath = _watcher?.CurrentPath ?? "";
            var (name, server) = ProfileOfLog(logPath);
            _inventoryWindow = new Views.InventoryWindow(
                InventoryStore.EqRootOf(logPath), name, server, _session, _charms, _races);
            _inventoryWindow.Closed += (_, _) => _inventoryWindow = null;
            _inventoryWindow.FocusBoardRequested = () => OpenTools("fx"); // the board lives in Tools now (3 Oct)
            _inventoryWindow.Show();
        }
        _inventoryWindow.ShowTab(tab);
        BringToFront(_inventoryWindow);
    }

    private void OpenCharacterSheet() => OpenCharacterWindow("sheet");

    private Views.DeathRecapWindow? _recapWindow;
    private CombatParser.DeathEvent? _lastDeath;

    /// <summary>A death line appeared — remember it and (optionally) pop the recap.
    /// Catch-up replay records the death quietly instead of popping old news.</summary>
    private void OnPlayerDied(CombatParser.DeathEvent death)
    {
        _lastDeath = death;
        Log.Info($"Player died ({(death.Killer.Length > 0 ? death.Killer : "no killer line")}), " +
                 $"recap events={death.Events.Count}");
        if (_suppressSct || !_config.Overlay.DeathRecapAuto) return;
        OpenDeathRecap(activate: false); // appear over the game without stealing focus
    }

    private void OpenDeathRecap(bool activate = true)
    {
        if (_lastDeath is null)
        {
            // A visible answer — the toolbar status flash was easy to miss.
            // (Catch-up replays today's log, so today's deaths survive a restart.)
            System.Windows.MessageBox.Show(
                "No deaths recorded from today's log — long may it last.",
                "EQL Assistant", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (_recapWindow is null)
        {
            _recapWindow = new Views.DeathRecapWindow(_lastDeath);
            _recapWindow.Closed += (_, _) => _recapWindow = null;
            _recapWindow.Show();
        }
        else _recapWindow.Update(_lastDeath);
        if (activate) BringToFront(_recapWindow);
    }

    private Views.SkyWindow? _skyWindow;

    /// <summary>Your class combo as /who prints it ("SHD/SHM/NEC"): this
    /// session's /who first, else the combo the parser saved last time.</summary>
    /// <summary>Your level for the Efficiency tab: the session's latest statement
    /// (/who or a ding — whichever is newer), else the parser's saved one.</summary>
    private int EffLevel() => _session?.LevelStatement is { Level: > 0 } st ? st.Level : _combat.CurrentLevel;

    /// <summary>The spell library's USING line — which snapshot the Efficiency
    /// tab is ranking for, and where it came from.</summary>
    private string EffSnapshotText()
    {
        string classes = KnownClassesText();
        int level = EffLevel();
        string src;
        if (_session?.LevelStatement is { } st && st.Level > 0)
            src = (st.FromWho ? "stated by /who" : "from your last ding") + $" at {st.Ts.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)}" + (st.Ts.Date != DateTime.Today ? $" on {st.Ts:d MMM}" : "");
        else if (classes.Length > 0 || level > 0) src = "saved from your last /who";
        else
        {
            classes = SpellEfficiency.ClassesFromName(_config.ActiveLoadout);
            return classes.Length > 0 ? $"{classes} · read off the loadout name \"{_config.ActiveLoadout}\" — type /who for your level" : "";
        }
        return $"{(level > 0 ? $"Level {level} " : "")}{(classes.Length > 0 ? classes : "classes unknown")} · {src}";
    }

    private string KnownClassesText()
    {
        string live = _session?.WhoClasses ?? "";
        return live.Length > 0 ? live : _combat.CurrentClasses;
    }

    // ---- the con card (owner pick, 8 Sep) ------------------------------------------

    private Views.ConCardWindow? _conCard;

    private void ShowConCard(string mob, int level)
    {
        int casts = _resists.CastsOn(mob);
        if (casts < ResistBook.SampleFloor) return; // the book doesn't know this mob yet
        if (_conCard is null)
        {
            _conCard = new Views.ConCardWindow();
            _conCard.Closed += (_, _) => _conCard = null;
        }
        _conCard.Show(mob, level, casts, _resists.Notable(mob));
    }

    // ---- "New at this level" (owner pick, 8 Sep) ---------------------------------

    private Views.LevelUpWindow? _levelUpWin;

    /// <summary>The level the card should speak about: the live one, else the
    /// last /who saved for this character, else 0 (unknown).</summary>
    private int KnownLevel()
    {
        if (_combat.CurrentLevel > 0) return _combat.CurrentLevel;
        var saved = _configService.LoadLastClasses(ProfileKey());
        return saved.Level;
    }

    // ---- the Dungeon Crawl's reward card (28 Dec) ---------------------------------

    private readonly DungeonCrawl _crawl = new();
    /// <summary>The travel guide's bind zone, recents and switches (travel-view.json) — the bind zone is read off live lines.</summary>
    private TravelGuide.Memory? _travelMem;
    private Views.DungeonCrawlWindow? _crawlWin;
    private System.Windows.Threading.DispatcherTimer? _crawlTimer;

    /// <summary>The completion line came; the chest's loot lines follow in the same second or the
    /// next — the card waits a moment so it opens whole.</summary>
    private void OnCrawlCompleted()
    {
        if (_crawlTimer is null)
        {
            _crawlTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            _crawlTimer.Tick += (_, _) =>
            {
                _crawlTimer!.Stop();
                if (_crawl.Take() is not { } chest) return;
                if (chest.Zone.Length == 0) chest.Zone = _combat.CurrentZone;
                if (_crawlWin is null)
                {
                    _crawlWin = new Views.DungeonCrawlWindow();
                    _crawlWin.Closed += (_, _) => _crawlWin = null;
                }
                _crawlWin.Show(chest);
                Log.Info($"Dungeon Crawl card: {chest.Zone}, {chest.PieceCount} items, sold for {LootTracker.FormatCoins(chest.SoldCopper)}");
            };
        }
        _crawlTimer.Stop();
        _crawlTimer.Start();
    }

    private Views.DumpCardWindow? _dumpCardWin;

    /// <summary>"/outputfile inventory" just wrote a dump: the card says which storages it holds — and the
    /// ones it does hold are remembered as captured now, the way the Tools pages remember them.</summary>
    private void ShowDumpCard(string path, string name, string server)
    {
        var dump = InventoryStore.Parse(File.ReadAllText(path));
        DateTime stamp = File.GetLastWriteTime(path);
        string key = $"{name}_{server}".ToLowerInvariant();
        var seen = _configService.LoadSectionTimes(key);
        var card = InventoryStore.CardOf(dump, name, stamp, seen);
        bool changed = false;
        foreach (var (k, _) in InventoryStore.StorageDefs)
            if ((dump.Covered.Contains(k) || (k == "hoard" && dump.HasExtraItemSection)) && (!seen.TryGetValue(k, out var t) || t < stamp)) { seen[k] = stamp; changed = true; }
        if (changed) _configService.SaveSectionTimes(key, seen);
        if (_dumpCardWin is null)
        {
            _dumpCardWin = new Views.DumpCardWindow();
            _dumpCardWin.Closed += (_, _) => _dumpCardWin = null;
        }
        _dumpCardWin.Show(card);
        Log.Info("Dump card: " + InventoryStore.CoverageText(dump));
    }

    /// <summary>Render pages `dumpcard` / `dumpcard:full`: a dump with the depot and the hoard closed / everything open.</summary>
    internal static InventoryStore.DumpCard DumpCardDemo(bool full) => new("Thorrak", new DateTime(2026, 12, 31, full ? 16 : 16, full ? 47 : 42, 0), new()
    {
        new("Worn", true, 23, null), new("Bags", true, 96, null), new("Bank", true, 188, null), new("Shared bank", true, 14, null),
        full ? new("Depot", true, 201, null) : new("Depot", false, 0, new DateTime(2026, 12, 27, 21, 10, 0)),
        full ? new("Dragon's Hoard", true, 42, null) : new("Dragon's Hoard", false, 0, null),
        new("Exaltations & storage", true, 91, null),
    });

    private void ShowLevelUp(int level)
    {
        if (level <= 0) return;
        var classes = KnownClassesText().Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var unlocks = _spellLib.UnlocksAt(level, classes);
        if (_levelUpWin is null)
        {
            _levelUpWin = new Views.LevelUpWindow();
            _levelUpWin.Closed += (_, _) => _levelUpWin = null;
        }
        _levelUpWin.Show(level, classes, unlocks, _spellLib.ReachAt(level, classes));
        Log.Info($"Level-up card: level {level}, combo '{string.Join("/", classes)}', {unlocks.Count} spells");
    }

    private void OpenSkyQuests()
    {
        if (_skyWindow is null)
        {
            _skyWindow = new Views.SkyWindow(_skyQuests, () =>
            {
                // The housekeeping fold-outs read the game's own inventory
                // dump for WHERE a spare sits — same file the Character
                // window follows.
                string logPath = _watcher?.CurrentPath ?? "";
                if (logPath.Length == 0) return null;
                var (name, server) = ProfileOfLog(logPath);
                return InventoryStore.FindDumpFile(
                    InventoryStore.EqRootOf(logPath), name, server);
            }, KnownClassesText, _questLines);
            _skyWindow.Closed += (_, _) => _skyWindow = null;
            _skyWindow.Show();
        }
        BringToFront(_skyWindow);
    }

    private void OpenConfigFolder()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _configService.ConfigDirectory,
                UseShellExecute = true,
            });
        }
        catch { /* ignore */ }
    }

    // ---- toolbar buttons ----------------------------------------------------

    private void Toolbar_DragMove(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && !_vm.Locked)
            DragMove();
    }


    /// <summary>Test hook: add a demo bar so a self-test can force the bar template to render.</summary>
    internal void AddDemoForTest() => _engine?.AddDemoTimer();

    // ---- system tray --------------------------------------------------------

    private void SetupTrayIcon()
    {
        if (_tray is not null) return;

        _tray = new System.Windows.Forms.NotifyIcon
        {
            Text = "EQL Assistant",
            Visible = true,
            Icon = LoadAppIcon(),
        };

        // Grouped: settings · overlay state · Panels/Loadout · tools · recovery · quit.
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Manage settings…", null, (_, _) => OpenManager());
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Show / Hide", null, (_, _) => ToggleHide());
        menu.Items.Add("Lock / Unlock", null, (_, _) => ToggleLock());
        menu.Items.Add("Mute / Unmute", null, (_, _) => ToggleMute());
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(BuildPanelsMenu());
        menu.Items.Add(BuildLoadoutMenu());
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

        menu.Items.Add("Raid kills…", null, (_, _) => OpenRaidKills());
        menu.Items.Add("Loot & Inventory…", null, (_, _) => OpenLootHistory());
        menu.Items.Add("Character…", null, (_, _) => OpenCharacterSheet());
        menu.Items.Add("Quests…", null, (_, _) => OpenSkyQuests());
        menu.Items.Add("Show last death recap", null, (_, _) => OpenDeathRecap());
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

        menu.Items.Add("Catch up from today's log", null, (_, _) => _ = CatchUpTodayAsync());
        menu.Items.Add("Check for updates…", null, (_, _) => _ = CheckForUpdates(manual: true));
        menu.Items.Add("Open config folder", null, (_, _) => OpenConfigFolder());
        menu.Items.Add("Reset position", null, (_, _) => ResetPosition());
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => Close());

        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => ToggleHide();
    }

    /// <summary>The Panels submenu with live checkmarks — built fresh per menu
    /// (a WinForms item can only live in one strip at a time).</summary>
    private System.Windows.Forms.ToolStripMenuItem BuildPanelsMenu()
    {
        var panelsItem = new System.Windows.Forms.ToolStripMenuItem("Panels");
        var panelTimer = new System.Windows.Forms.ToolStripMenuItem("Spawn timer", null, (_, _) => ToggleTimer());
        var panelMeter = new System.Windows.Forms.ToolStripMenuItem("DPS meter", null, (_, _) => ToggleMeter());
        var panelSkills = new System.Windows.Forms.ToolStripMenuItem("DPS meter · skills section", null, (_, _) => ToggleSkills());
        var panelProcs = new System.Windows.Forms.ToolStripMenuItem("DPS meter · proc watcher", null, (_, _) => ToggleProcs());
        var panelSct = new System.Windows.Forms.ToolStripMenuItem("Scrolling combat text", null, (_, _) => ToggleSct());
        var panelFlash = new System.Windows.Forms.ToolStripMenuItem("Flash alerts", null, (_, _) => ToggleFlash());
        var panelToolbar = new System.Windows.Forms.ToolStripMenuItem("Toolbar", null, (_, _) => ToggleToolbar());
        var panelBars = new System.Windows.Forms.ToolStripMenuItem("Buff bars", null, (_, _) => ToggleBars());
        var panelDots = new System.Windows.Forms.ToolStripMenuItem("Enemy DoTs", null, (_, _) => ToggleEnemyDots());
        var panelConds = new System.Windows.Forms.ToolStripMenuItem("Condition badges (stun/fear)", null, (_, _) => ToggleConditions());
        var panelSession = new System.Windows.Forms.ToolStripMenuItem("Session stats (XP/AA/motes)", null, (_, _) => ToggleSessionStats());
        var panelSelfM = new System.Windows.Forms.ToolStripMenuItem("Self-buffs matrix", null, (_, _) => ToggleSelfMatrix());
        var panelTargetM = new System.Windows.Forms.ToolStripMenuItem("Target-debuffs matrix", null, (_, _) => ToggleTargetMatrix());
        var panelRemind = new System.Windows.Forms.ToolStripMenuItem("Rebuff reminders", null, (_, _) => ToggleReminders());
        panelsItem.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[]
            { panelToolbar, panelBars, panelSelfM, panelTargetM, panelRemind, panelDots,
              panelConds, panelSession, panelTimer, panelMeter, panelSkills, panelProcs, panelSct, panelFlash });
        panelsItem.DropDownOpening += (_, _) =>
        {
            panelToolbar.Checked = !_toolbarHidden;
            panelBars.Checked = !_barsHidden;
            panelSelfM.Checked = _config.Overlay.SelfMatrixVisible;
            panelTargetM.Checked = _config.Overlay.TargetMatrixVisible;
            panelRemind.Checked = _config.Overlay.RemindersVisible;
            panelDots.Checked = _config.Overlay.EnemyDotsVisible;
            panelConds.Checked = _config.Overlay.ConditionsVisible;
            panelSession.Checked = _config.Overlay.SessionStatsVisible;
            panelTimer.Checked = !_timerHidden;
            panelMeter.Checked = !_meterHidden;
            panelSkills.Checked = !_skillsHidden;
            panelProcs.Checked = _config.Overlay.ProcWatcherVisible;
            panelSct.Checked = !_sctHidden;
            panelFlash.Checked = !_flashHidden;
        };
        return panelsItem;
    }

    /// <summary>The Loadout submenu, rebuilt with checkmarks on open.</summary>
    private System.Windows.Forms.ToolStripMenuItem BuildLoadoutMenu()
    {
        var loadoutItem = new System.Windows.Forms.ToolStripMenuItem("Loadout");
        // Seed a dummy so the submenu ARROW renders before first open —
        // WinForms only draws it when DropDownItems is non-empty, and the
        // real list is built lazily on DropDownOpening.
        loadoutItem.DropDownItems.Add("…");
        loadoutItem.DropDownOpening += (_, _) =>
        {
            loadoutItem.DropDownItems.Clear();
            foreach (var name in _configService.ListLoadouts().Select(l => l.Name))
            {
                string captured = name;
                var mi = new System.Windows.Forms.ToolStripMenuItem(name)
                {
                    Checked = string.Equals(name, _config.ActiveLoadout, StringComparison.OrdinalIgnoreCase),
                };
                mi.Click += (_, _) => ApplyLoadout(captured);
                loadoutItem.DropDownItems.Add(mi);
            }
            loadoutItem.DropDownItems.Add(new System.Windows.Forms.ToolStripSeparator());
            loadoutItem.DropDownItems.Add("Manage loadouts…", null, (_, _) => OpenManager("Loadouts"));
        };
        return loadoutItem;
    }

    /// <summary>The app's embedded exe icon (falls back to a drawn one).</summary>
    private static System.Drawing.Icon LoadAppIcon()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                var ico = System.Drawing.Icon.ExtractAssociatedIcon(exe);
                if (ico is not null) return ico;
            }
        }
        catch { /* fall through to the drawn icon */ }
        return CreateTrayIcon();
    }

    private static System.Drawing.Icon CreateTrayIcon()
    {
        using var bmp = new System.Drawing.Bitmap(16, 16);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.Clear(System.Drawing.Color.FromArgb(24, 30, 42));
            using var blue = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(79, 195, 247));
            g.FillRectangle(blue, 2, 4, 12, 3);
            using var green = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(129, 199, 132));
            g.FillRectangle(green, 2, 9, 8, 3);
        }
        return System.Drawing.Icon.FromHandle(bmp.GetHicon());
    }

    // ---- persistence / teardown ---------------------------------------------


    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        try
        {
            if (!SuppressStatePersistence)
            {
                _config.Overlay.Left = Left;
                _config.Overlay.Top = Top;
                _configService.SaveWindowState(_config.Overlay);
                SaveLastSeen();
            }
        }
        catch { /* ignore */ }

        Log.Info("Shutting down");
        _spellLib?.SaveSeenIfDirty(); // null if the window closes before OnLoaded ran
        _yield?.SaveIfDirty(force: true);
        UnregisterHotKeys();
        _watcher?.Dispose();
        try { _selfMatrix?.Close(); } catch { /* ignore */ }
        try { _targetMatrix?.Close(); } catch { /* ignore */ }
        try { _enemyDotsWin?.Close(); } catch { /* ignore */ }
        try { _incomingWin?.Close(); } catch { /* ignore */ }
        try { _tsWin?.Close(); } catch { /* ignore */ }
        try { _charmWin?.Close(); } catch { /* ignore */ }
        try { _mezWin?.Close(); } catch { /* ignore */ }
        try { _moteTickerWin?.Close(); } catch { /* ignore */ }
        try { _conditionsWin?.Close(); } catch { /* ignore */ }
        try { _skyHelperWin?.Close(); } catch { /* ignore */ }
        try { _trackedWin?.Close(); } catch { /* ignore */ }
        try { _factionWin?.Close(); } catch { /* ignore */ }
        try { _sessionWin?.Close(); } catch { /* ignore */ }
        try { _remindersWin?.Close(); } catch { /* ignore */ }
        try { _timer?.Close(); } catch { /* ignore */ }
        try { _meter?.Close(); } catch { /* ignore */ }
        try { _flash?.Close(); } catch { /* ignore */ }
        try { _toolbarWin?.Close(); } catch { /* ignore */ }
        try { _raidsWindow?.Close(); } catch { /* ignore */ }
        try { _inventoryWindow?.Close(); } catch { /* ignore */ }
        foreach (var lane in _sctLanes.Values) { try { lane.Close(); } catch { /* ignore */ } }
        if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
    }
}
