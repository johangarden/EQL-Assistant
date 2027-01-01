using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace EQLOverlay.Models;

/// <summary>Global settings, stored in config.json.</summary>
public sealed class AppConfig
{
    public LogConfig Log { get; set; } = new();
    public OverlayConfig Overlay { get; set; } = new();

    /// <summary>Optional; lets patterns use {char} if you templatize them later.</summary>
    public string CharacterName { get; set; } = "";

    /// <summary>Name of the loadout to load on startup.</summary>
    public string ActiveLoadout { get; set; } = "Default";

    // (Catch-up modes removed in 2.7: today's log is ALWAYS caught up on start —
    // log data is the app's foundation and every consumer dedupes. Old configs'
    // catchUpMode/catchUpOnStart JSON properties are simply ignored on load.)

    /// <summary>
    /// The active loadout's triggers, loaded at runtime from a loadout file.
    /// Not stored in config.json (triggers live in loadouts/*.json).
    /// </summary>
    [JsonIgnore] public List<TriggerDefinition> Triggers { get; set; } = new();
}

public sealed class LogConfig
{
    /// <summary>Folder that holds eqlog_*.txt files.</summary>
    public string Directory { get; set; } = "";

    /// <summary>Glob-ish pattern; the newest matching file is followed automatically.</summary>
    public string FilePattern { get; set; } = "eqlog_*.txt";

    /// <summary>LEGACY (pre-2.7): an exact file to follow. On load its folder is
    /// migrated into <see cref="Directory"/> — newest-file following covers it,
    /// and auto-catch-up made "start at end of file" moot too.</summary>
    public string ExplicitFile { get; set; } = "";

    /// <summary>How often to poll the log for new lines.</summary>
    /// <summary>How often the tailer looks for new lines. 100 ms (8 Sep;
    /// was 200): the read costs nothing when nothing changed, and the poll
    /// is the largest fixed slice of alert latency.</summary>
    public int PollIntervalMs { get; set; } = 100;
}

/// <summary>App-managed window state, persisted separately in window-state.json.</summary>
public sealed class OverlayConfig
{
    public double Left { get; set; } = 60;
    public double Top { get; set; } = 140;
    public double Width { get; set; } = 320;

    public double BarHeight { get; set; } = 24;
    public double Spacing { get; set; } = 4;
    public double FontSize { get; set; } = 13;

    /// <summary>Locked = click-through, no chrome. Unlocked = movable, shows toolbar.</summary>
    public bool Locked { get; set; } = false;

    public bool ShowCategoryHeaders { get; set; } = true;

    /// <summary>Bars pulse/turn red when remaining time drops below this.</summary>
    public double WarnSeconds { get; set; } = 6;

    /// <summary>Seconds between spoken "missing buff" reminders while a buff is absent.</summary>
    public double RemindIntervalSeconds { get; set; } = 20;

    /// <summary>Global mute for all sound/TTS alerts.</summary>
    public bool Muted { get; set; } = false;

    /// <summary>Start locked (click-through, no toolbar) so it's game-ready immediately.</summary>
    public bool StartLocked { get; set; } = false;

    /// <summary>Whole-overlay opacity, 0.1–1.0 (lower = more see-through).</summary>
    public double Opacity { get; set; } = 1.0;

    /// <summary>Number of columns in the present/missing matrix panels.</summary>
    public int MatrixColumns { get; set; } = 4;

    /// <summary>Last-used repop/respawn timer duration, in seconds (default 6:40).</summary>
    public double TimerSeconds { get; set; } = 400;

    /// <summary>Whether the repop timer watch is shown (toggled from ⏱ / tray / Ctrl+Alt+R).</summary>
    public bool TimerVisible { get; set; } = true;

    /// <summary>Whether the DPS meter panel is shown (toggled from toolbar / tray / Ctrl+Alt+D).</summary>
    public bool MeterVisible { get; set; } = true;

    /// <summary>Meter scope: solo (your abilities ranked, pet collapsible) vs
    /// group (everyone the log shows, ranked). EQL is solo-first.</summary>
    public bool MeterSoloMode { get; set; } = true;

    /// <summary>The meter's own split (your abilities ranked) folded to its header — how it
    /// opens (owner, 16 Oct: "start in collapsed mode") and how you left it; a click flips it.</summary>
    public bool MeterSelfFolded { get; set; } = true;

    /// <summary>The meter minimized to its top part — title, clock line, your total bar (owner, 29 Dec,
    /// mock agreed); the header's fold key flips it, remembered.</summary>
    public bool MeterMinimized { get; set; }

    /// <summary>Seconds without a hit before the meter ends the fight — 5, 10 or 15
    /// (the Manager's DPS page; owner, 25 Nov). The meter counts them down once it goes quiet.</summary>
    public int MeterIdleSeconds { get; set; } = 10;

    /// <summary>Your pet's name — enables the pet line in the DPS meter's incoming footer.</summary>
    public string PetName { get; set; } = "";

    /// <summary>Whether the skill tracker panel is shown.</summary>
    public bool SkillTrackerVisible { get; set; } = false;

    /// <summary>Abilities the skill tracker watches (backstab, reave, Smite, …).</summary>
    public List<string> SkillTrackerSkills { get; set; } = new();

    /// <summary>Whether the meter shows the proc watcher section (procs + PPM).</summary>
    public bool ProcWatcherVisible { get; set; } = false;

    /// <summary>Whether the automatic Enemy DoTs panel is shown (it only
    /// materializes on screen while it has rows, or while unlocked).</summary>
    public bool EnemyDotsVisible { get; set; } = true;

    /// <summary>Enemy DoTs grouping: by MOB name (default — the tab-target
    /// view: one header per mob, its dots under it) or by SPELL.</summary>
    public bool EnemyDotsGroupByMob { get; set; } = true;

    /// <summary>Whether the big stun/fear/charm/mez condition badges are shown
    /// (materializes only while a condition is active, or unlocked).</summary>
    public bool ConditionsVisible { get; set; } = true;

    /// <summary>Crowd control you put on mobs (14 Sep): the charm card (one
    /// pet) and the mez panel (a row per mob). Both materialise only while
    /// they have something to say, or while unlocked.</summary>
    public bool CharmCardVisible { get; set; } = true;
    public bool MezPanelVisible { get; set; } = true;
    /// <summary>Spoken notices: "Charm broke!", "Mez broke on X", "Re-mez X".</summary>
    public bool CcSpeak { get; set; } = true;

    /// <summary>The cursor ring: a gold circle following the mouse, so the
    /// cursor is findable in the heat of battle. Off by default.</summary>
    public bool CursorRingVisible { get; set; }

    /// <summary>Cursor ring diameter in px (Manager → General card, 7 Sep).</summary>
    public int CursorRingSize { get; set; } = 44;

    /// <summary>Cursor ring stroke in px.</summary>
    public double CursorRingThickness { get; set; } = 3;

    /// <summary>Cursor ring color, "#RRGGBB".</summary>
    public string CursorRingColor { get; set; } = "#E8C15A";

    /// <summary>Hide the whole overlay (HUD panels + pinned pages) while the
    /// game isn't the foreground window — alt-tab to the wiki and the HUD
    /// gets out of the way, click the game and it returns. Off by default;
    /// the game is recognised by the followed log's install root
    /// (<see cref="Services.GameFocus"/>).</summary>
    public bool HideWhenGameAway { get; set; }

    /// <summary>The con card (8 Sep): /con a mob and what it shrugs off, from
    /// your resist history, appears at the top of the screen for a moment.
    /// Only for mobs the book has met past its sample floor.</summary>
    public bool ConCardVisible { get; set; } = true;

    /// <summary>The incoming-damage panel (11 Sep): the last N seconds of
    /// damage taken split melee / spells with the stance verdict, live.
    /// Materialises only while something hits you (or while unlocked).</summary>
    public bool IncomingVisible { get; set; } = true;

    /// <summary>The panel's window in seconds (10 or 15).</summary>
    public int IncomingWindowSec { get; set; } = 15;

    /// <summary>Where the chart lives (21 Sep): false = its own floating
    /// panel (today's), true = painted as the cap of the DPS meter card —
    /// one card, one drag, shows and hides with the meter.</summary>
    public bool IncomingOnMeter { get; set; } = false;

    /// <summary>On the meter: fold the cap to its header row while nothing
    /// hits you (off = keep a one-line placeholder under it).</summary>
    public bool IncomingFoldQuiet { get; set; } = true;

    /// <summary>The wrong-stance notice (14 Sep): when one kind is at least
    /// <see cref="StanceNoticeShare"/>% of the damage taken over the last
    /// <see cref="StanceNoticeWindowSec"/> s and the other stance would halve
    /// it — a phrase ("{stance}" becomes the target) or a sound, at most one
    /// every 12 s.</summary>
    public bool StanceNoticeEnabled { get; set; } = true;
    public int StanceNoticeShare { get; set; } = 75;
    public int StanceNoticeWindowSec { get; set; } = 10;
    public string StanceNoticeMode { get; set; } = "speak";
    public string StanceNoticeSpeak { get; set; } = "Switch to {stance}";
    public string StanceNoticeSound { get; set; } = @"C:\Windows\Media\Windows Exclamation.wav";

    /// <summary>Whether the Sky quest helper panel is enabled (materializes
    /// only when a dropper is sighted or quests are tracked).</summary>
    public bool SkyHelperVisible { get; set; } = true;
    /// <summary>The PREFARM + PROGRESS cards of ★-tracked epics and trials — a panel of their own (☰ → Panels).</summary>
    public bool TrackedCardsVisible { get; set; } = true;

    /// <summary>The faction helper card (22 Sep): hits on the races you ★
    /// track on the Character window's Races tab. Materialises on a hit.</summary>
    public bool FactionHelperVisible { get; set; } = true;

    /// <summary>Tradeskill helper (21 Sep): the skill the card was last on
    /// ("" = never picked; the card then asks). Kept when the card is hidden.</summary>
    public string TradeskillOpen { get; set; } = "";
    /// <summary>Whether the card is shown — the toolbar anvil / ☰ → Panels
    /// toggles it, ✕ hides it; survives a restart so a brewing evening does.</summary>
    public bool TradeskillVisible { get; set; } = false;
    /// <summary>Card shows the whole ladder (true) or the step you are on.</summary>
    public bool TradeskillLadder { get; set; } = false;
    /// <summary>Ingredient chips carry the count from the last inventory dump.</summary>
    public bool TradeskillBagCounts { get; set; } = true;
    /// <summary>The anvil button on the toolbar (☰ → Tradeskill helper always works).</summary>
    public bool TradeskillToolbarBtn { get; set; } = true;

    /// <summary>Toolbar (21 Sep, card chrome): a five-letter label under every
    /// key — taller 34×32 keys; off = the compact 22 px bar.</summary>
    public bool ToolbarLabels { get; set; } = false;
    /// <summary>Say so when the game prints that a recipe went trivial (once per recipe, helper open).</summary>
    public bool TradeskillNoticeEnabled { get; set; } = true;
    public string TradeskillNoticeMode { get; set; } = "speak";
    public string TradeskillNoticeSpeak { get; set; } = "{item} is trivial";
    public string TradeskillNoticeSound { get; set; } = @"C:\Windows\Media\Windows Exclamation.wav";

    /// <summary>The live mote-farming ticker (materializes only while a
    /// stint is running — a mote looted within the last 15 minutes).</summary>
    public bool MoteTickerVisible { get; set; } = true;

    /// <summary>Helper panel: admit items whose quest is already completed.</summary>
    public bool SkyHelperShowCompleted { get; set; }

    // ---- interrupt / resist notices: the badge flashes regardless; these add
    // sound. Default = a short SOUND, not speech — too many spoken phrases
    // clutter (owner ruling); Phrase mode speaks "Interrupted!" / "Resisted!".

    public bool InterruptNoticeEnabled { get; set; } = true;
    /// <summary>"sound" | "speak".</summary>
    public string InterruptNoticeMode { get; set; } = "sound";
    public string InterruptNoticeSpeak { get; set; } = "";
    public string InterruptNoticeSound { get; set; } = @"C:\Windows\Media\Windows Exclamation.wav";

    public bool ResistNoticeEnabled { get; set; } = true;
    public string ResistNoticeMode { get; set; } = "sound";
    public string ResistNoticeSpeak { get; set; } = "";
    public string ResistNoticeSound { get; set; } = @"C:\Windows\Media\Windows Ding.wav";

    // ---- damage shield warning (30 Dec): a mob whose shield hits you for this much or more per
    // hit gets a badge in the Conditions panel; the notice is spoken or played once per mob.

    public bool ShieldWarnEnabled { get; set; } = true;
    public int ShieldWarnDamage { get; set; } = 20;
    /// <summary>Count the hits your pets take as well.</summary>
    public bool ShieldWarnPets { get; set; }
    public bool ShieldNoticeEnabled { get; set; } = true;
    /// <summary>"sound" | "speak".</summary>
    public string ShieldNoticeMode { get; set; } = "speak";
    public string ShieldNoticeSpeak { get; set; } = "";
    public string ShieldNoticeSound { get; set; } = @"C:\Windows\Media\Windows Exclamation.wav";

    // ---- spawn-timer notices, GLOBAL (one setting for every watched mob;
    // "{mob}" in a phrase becomes the mob's name — see RespawnNotice).

    public bool RespawnWarnEnabled { get; set; }
    public double RespawnWarnSeconds { get; set; } = 15;
    /// <summary>"speak" | "sound".</summary>
    public string RespawnWarnMode { get; set; } = "speak";
    public string RespawnWarnPhrase { get; set; } = "";
    public string RespawnWarnSound { get; set; } = "";

    /// <summary>On by default — the spoken "&lt;mob&gt; respawn" everyone knows.</summary>
    public bool RespawnSpawnEnabled { get; set; } = true;
    public string RespawnSpawnMode { get; set; } = "speak";
    public string RespawnSpawnPhrase { get; set; } = "";
    public string RespawnSpawnSound { get; set; } = "";

    /// <summary>The speaking voice by SAPI description; empty = system default.</summary>
    public string VoiceName { get; set; } = "";
    /// <summary>SAPI rate, -10 slow … 10 fast (0 = normal).</summary>
    public int VoiceRate { get; set; }

    /// <summary>Whether the Session stats panel (XP/AA/motes per hour) is shown.</summary>
    public bool SessionStatsVisible { get; set; } = false;

    /// <summary>Session stats slice: "zoneSession" (default), "session", "zone", "all".</summary>
    public string SessionStatsSlice { get; set; } = "zoneSession";

    /// <summary>Session stats tier scoping: count only the exact zone spelling
    /// ("Befallen 3 (Fused)") vs every tier of the camp.</summary>
    public bool SessionStatsExactTier { get; set; } = true;

    /// <summary>Session stats rate denominator: elapsed (default — your evening)
    /// vs active (minus 5+ minute silences — the camp's pace).</summary>
    public bool SessionStatsActiveBasis { get; set; } = false;

    /// <summary>When the owner last pressed the session panel's RESET key — the session views
    /// count from here until the game's next login (25 Nov). Null = never.</summary>
    public DateTime? SessionStatsResetAt { get; set; }

    /// <summary>Panels-menu master toggles: every panel that can appear gets
    /// one. Matrices still need cells, reminders still need a missing buff.</summary>
    public bool SelfMatrixVisible { get; set; } = true;
    public bool TargetMatrixVisible { get; set; } = true;
    public bool RemindersVisible { get; set; } = true;

    /// <summary>Whether the flash-alert area is shown (flash triggers stay quiet when off).</summary>
    public bool FlashVisible { get; set; } = true;

    /// <summary>Pop the death recap window automatically when you die.</summary>
    public bool DeathRecapAuto { get; set; } = true;

    /// <summary>Whether the detached toolbar (command strip) is shown.</summary>
    public bool ToolbarVisible { get; set; } = true;

    /// <summary>Whether the buff-bars panel is shown.</summary>
    public bool BarsVisible { get; set; } = true;

    /// <summary>Font size of screen flash alerts.</summary>
    public double FlashFontSize { get; set; } = 54;

    /// <summary>Width of the flash-alert area (text wraps inside it).</summary>
    public double FlashWidth { get; set; } = 900;

    // ---- scrolling combat text ------------------------------------------------

    /// <summary>Master switch for scrolling combat text (toolbar ⚡ / tray / Ctrl+Alt+C).</summary>
    public bool SctVisible { get; set; } = true;

    /// <summary>Which SCT lanes exist (each is its own movable panel).</summary>
    public bool SctIncoming { get; set; } = true;
    public bool SctOutgoing { get; set; } = true;
    public bool SctHeals { get; set; } = true;
    public bool SctHealsIn { get; set; } = true;
    public bool SctPetIncoming { get; set; } = false;
    public bool SctPetOutgoing { get; set; } = false;

    /// <summary>XP gains, faction adjustments and AA points as floating text.</summary>
    public bool SctProgress { get; set; } = true;

    /// <summary>SCT number size; hits at/above the big-hit threshold render 40% larger.</summary>
    public double SctFontSize { get; set; } = 18;
    public double SctBigHit { get; set; } = 200;

    /// <summary>Size of each SCT lane.</summary>
    public double SctLaneWidth { get; set; } = 170;
    public double SctLaneHeight { get; set; } = 300;

    /// <summary>How long an XP/faction float takes to rise and fade (seconds).
    /// These are rare and worth reading, so they run far slower than the
    /// 2.6s combat lanes.</summary>
    public double SctXpLifetime { get; set; } = 10;
}
