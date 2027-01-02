# CLAUDE.md — project guide for AI-assisted development

EQL Assistant is a Windows 11 WPF overlay suite for the MMO *EQ Legends*. It
works **exclusively by parsing the game's `eqlog_*.txt` log file** — no
injection, no memory reading, ever. Features: trigger-driven buff bars &
matrices, repop timer, DPS meter with skills + proc watcher, scrolling combat
text, flash alerts, death recap, raid kill tracker, loot history, Plane of Sky
quest tracker, spell library, learned buff durations, self-updater.

.NET 9 (`net9.0-windows`), WPF + WinForms (tray icon only), single project.
Code namespaces are `EQLOverlay` (historical, internal only); the product,
exe and repo say **EQL Assistant**.

## Working with Johan (the owner)

Johan is Danish, plays EQ Legends as **Thorrak** (Ogre; combos seen SHD/SHM/ENC
and DRU/BRD/WIZ, levels 44–50). Two machines: the **dev PC** (this repo) and
the **gamer rig** (the game runs there; its logs come over as
`eqlog_Thorrak_paineel*.txt`, dumps as `Thorrak_paineel-Inventory_*.txt`).
Push when you stop on one machine, pull when you start on the other.

- **Questions are not orders.** "does it…?", "is it possible…?", "how
  would…?", "what about…?" get an assessment of how it works today and what
  that means for the choice he's weighing — then stop, offering the change
  in one line. Build only on go-words: "build it", "fix it", "go", "mock
  plz", "cut plz", "rebuild". A bug report with a screenshot still gets
  fixed. (29 Sep: an Invocations refactor pre-empted a design question —
  "it was a question not an order".)
- **New UI gets an HTML mock first** (`mock plz`), rendered as a screenshot
  for him to react to, before any WPF is written. Build the whole thing
  once agreed, then iterate on his screenshots.
- **No stock controls, ever.** Every control dark-themed from day one;
  overlay panels need window-local styles (dialogs merge
  `Themes/Controls.xaml`, panels don't). Prefer the app's pill/segment look.
  A control that never got styled is a bug ("ugly dropdown §!", twice).
- **Commit each logical change on dev** (standing authorization, present-
  tense story-telling subjects). **Cut only on "cut"**; the ritual is under
  Branch & release. **"rebuild"** = rebuild the Debug exe he runs (fails
  with MSB3027 while the app is up — he closes it first).
- **Edit files with a Python patch script** written with the Write tool
  (`rw`/`wr`/`rep` with asserts), then run it. **Never pipe Python through
  a shell heredoc** — it eats `\t`, `\r\n`, `\b` and once committed a broken
  test string. C# test strings that need tabs use `((char)9).ToString()`.
- **Verify before committing**: build to a scratch folder (`-o <tmp>`), run
  the affected suites with `Start-Process -Wait`, and for UI render the page
  (`--render-manager …`) and look at the PNG. The Tools/focus/slot/stats
  checks live in the ENGINE suite (`ToolsChecks`), not the main one.
- **Report facts, short.** After a cut: the release link, the ritual steps
  that went green with suite counts, and what the notes say.
- **Credits stay** in README and release notes: Josh Moyers (FSL-1.1-MIT) and eqlwiki.

## Build, test, run

```
dotnet build EQL_Assistant.csproj
```

The user runs `bin\Debug\net9.0-windows\EQL_Assistant.exe`. **The build fails
with MSB3027 while the app is running** — ask them to close it, or build to a
scratch output folder (`-o <tmp>`) for verification.

Selftest suites are gated exe arguments; results land in `%TEMP%`:

| arg | result file |
|---|---|
| `--selftest` | `eql_selftest.txt` (OK / FAIL+exception) |
| `--selftest-engine` | `eql_selftest_engine.txt` |
| `--selftest-meter` | `eql_selftest_meter.txt` |
| `--selftest-loadout` | `eql_selftest_loadout.txt` |
| `--selftest-repop` | `eql_selftest_repop.txt` |
| `--replay <log>` | `eql_replay.txt` (parser coverage report on a real log) |
| `--bench <log>` | `eql_bench.txt` — µs/line per live consumer on a real log with the real loadout, headroom vs the log's peak rate (65 lines/s observed) |
| `--leveling-audit <log> [more logs…]` | `eql_leveling.txt` — the logs cut into leveling stretches on a scratch book (`LevelingBook`): the zone × level-range table per metric and rate, the trios' climbs, every stretch. Read it when a cell looks wrong |
| `--sky-audit <log> [item filter]` | `eql_sky_audit.txt` — replays a log through the loot ledger + Sky tracker on scratch files (`SkyAudit`): every quest item's looted / offered / destroyed / held with the lines behind them. The Data page's "Audit quest ledger" runs the same replay on the followed log + merged copies, shows the drift against the live ledger and offers to realign it (`SkyQuests.AdoptFrom`) |
| `--render-glyphs [png]` | raid-badge contact sheet (iterate vectors visually) |
| `--render-manager <page> <png> [--bottom]` | screenshot one Manager page off-screen (compare a build against a design mock); `character:<tab>` renders the Character window, `toolbar` / `toolbar:hidden` / `toolbar:catchup` / `toolbar:working` / `toolbar:labels` / `toolbar:playing` / `toolbar:open` the toolbar (eye struck; catch-up progress card; locked + muted + anvil lit + badges; the same with labels under the keys; labels with every state key neutral — sound on, shown, locked; labels with all three red — muted, hidden, unlocked), `quests:lines` / `quests:sky` / `quests:sky:all` / `quests:house` the Quests window on the Notable quests pack / the Plane of Sky pack (class badges) / the same with every card shown (reward links) / quest item housekeeping unfolded (item icons), `conditions` / `conditions:ds` the condition badges (every badge with three damage shields beside them / the shields alone), `recap` a synthetic death recap, `incoming` the incoming-damage panel, `faction` / `faction:maxed` / `faction:bad` / `faction:standing` the faction helper card (a hit · the cap · the wrong way · between hits), `character:races` the Races tab on demo dumps (the Character window no longer lists it — see Tools), `tools` / `tools:<page>` the Tools window on demo data (home · eff · inv · bis · slots · focus · stats · races · reinc · fx · charms · res · ts — and `tools:reinc:tip` the reincarnation page's mouse-over cards side by side, `tools:reinc:wide` the page at 1720 px with its fourth column, `tools:reinc:now` the narrow page's right card on "Have now", `tools:reinc:walkwide` the page with the loadout rows walked wide, `tools:reinc:pick` a slot's class strip open under its row, `tools:level` / `tools:level:gold` / `tools:level:majors` the Leveling page on its demo climb (levels per hour at 44 / platinum per hour / Major motes per hour over every visit), `tools:travel` / `tools:travel:walk` / `tools:travel:kunark` / `tools:travel:leveled` / `tools:travel:empty` the travel guide (a DRU/BRD/WIZ one port into Lake of Ill Omen → Lower Guk / the same with ports off / a shadow knight from East Freeport to Karnor's Castle by translocator / before a destination is typed), `tools:reinc:hover` the wide page with the mouse on "Chance to hit" (the Ranger's pills lit); a real inventory dump in env EQL_TOOLS_DUMP replaces the demo one — the fx board reads it from a temp copy, a real log in EQL_STATS_LOG feeds the statistics, EQL_FOCUS_OPEN=1 unfolds the focus marks), `meter:pets` / `meter:pets:open` the DPS meter with two pets at once (folded / everything ranked, the warder unfolded), `meter:incoming` / `meter:incoming:quiet` / `meter:ending` the DPS meter with that chart docked as its cap (mid-fight / folded / a fight gone quiet 3 s ago — the subline's "ends in 7s"), `meter:mini` the meter minimized to title, clock and the total bar, `charm` / `charm:broke` the charm card, `mez` the mez panel, `library:<search>` the spell library window searched as typed (EFFECT column), `library:eff` / `library:eff:heal` / `library:eff:fire` / `library:eff:55` its Efficiency tab on a demo yield (damage · healing · a Wizard's fire nukes · at level 55, the 51–60 band with each row's rank needed), `library:inv` its Invocations tab on a synthetic stretch (`library:invfile` on the log in env EQL_INV_LOG, 60 min to EQL_INV_END "yyyy-MM-dd HH:mm", regen EQL_INV_REGEN, max mana EQL_INV_POOL, combo EQL_INV_CLASSES), `loot:motes` / `loot:motes:open` the Loot window's mote farming board on a scratch ledger (two farms with fragments marked "◆N", one zone under the dial / the first farm unfolded), `tracked` / `tracked:done` the tracked-quest cards (a shadow knight's epic: PREFARM with two to get + PROGRESS / everything in hand), `dumpcard` / `dumpcard:full` the inventory dump card (two storages closed / a full dump), `crawl` / `crawl:big` the Dungeon Crawl reward card (the owner's chest of 28 Dec / a 19-line chest, the sold list folded), `levelup` / `levelup:15` / `levelup:55` the level-up card (SHD/SHM/ENC at 44 / DRU/BRD/WIZ at 15 / SHD/SHM/ENC at Kunark's cap), `tradeskill` / `tradeskill:ladder` / `tradeskill:trivial` the tradeskill helper card (Brewing mid-step / the whole ladder / Blacksmithing gone trivial), `sct` a combat-text lane with a crit frozen mid-flight, `quests:epics` / `quests:epics:open` / `quests:epics:bst` / `quests:epics:prefarm` the Epics pack mid-quest on a scratch progress file (the shadow knight's current part / the last two parts unfolded / a WAR/BST on the Beastlord epic / a tall window with the prefarm section checked against a scratch dump; `quests:epics:left` the left-over items on a dump with spares), `quests:cabilis` / `quests:cabilis:mnk` the Trials of Cabilis pack (a shadow knight two tests in / a monk's card), `raids` / `raids:classic` the Raid kills window on a scratch first-run list with a few Kunark kills (the Kunark tab with one chip just copied / the Classic tab), `General:alias` / `General:alias:open` the General page's Character block on a scratch log folder (main + two aliases / "Add a name" unfolded), `aliasprompt` the new-name question, `session` / `session:armed` / `session:afk` the session stats panel on its demo evening (the running clock + RESET / after the first click, "RESET?" / paused by an A.F.K. line six minutes ago), `Data:reparse` the Data page with the reparse progress card mid-run |

**CRITICAL: the exe is a GUI-subsystem app — PowerShell `&` does NOT wait for
it.** Reading the result file immediately returns a STALE pass from a previous
run. Always `Start-Process -FilePath <exe> -ArgumentList '--selftest' -Wait`
before trusting result files. Every code change gets selftest coverage; run
the affected suites (with `-Wait`) before committing.

## Branch & release workflow

- `dev` = daily branch. **Commit each logical change on dev as you go**
  (standing authorization). Present-tense, story-telling commit subjects.
- `main` = release-only. Never commit to it directly.
- **Only cut a release when the user explicitly says "cut X.Y"**. Ritual:
  bump `<Version>` in the csproj → commit dev → `git switch main` → merge dev
  → `git tag vX.Y.Z` → back to dev → publish:
  `dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist`
  → smoke-test ALL selftest suites on `dist\EQL_Assistant.exe` (with `-Wait`)
  → push main+dev+tag →
  `gh release create vX.Y.Z dist\EQL_Assistant.exe --title "EQL Assistant vX.Y" --notes-file <notes> -R johangarden/EQL-Assistant`
  (run it from PowerShell after refreshing `$env:PATH` from the Machine +
  User registry values — a fresh agent shell may not see `gh`). The publish
  plus five suites takes over two minutes: run them as ONE background
  command and read its output file.
  The release asset is the **PLAIN-NAMED exe** — the self-updater overwrites
  in place, so versioned filenames go stale on user machines. Notes lead with
  a download-first intro (SmartScreen hint), then New/Fixed, then data credits.
- Multi-machine: push when you stop, pull when you start. All app data
  consumers dedupe, so log histories from several PCs merge safely
  (Manager → Data → "Merge in another log file…").

## Architecture map

`Services/` — the brains, all fed line-by-line from `LogWatcher` via `LogBus`:
- `ConditionWatcher` — big stun/fear/charm/mez badges (`ConditionsWindow`).
  Landing/wear-off sets DERIVE from the spell library's uniform wear-off
  families ("You are no longer stunned/afraid/charmed/mesmerized.") — never
  keyword guessing. Badge shows landing→wear-off; censors: own death, zoning;
  hygiene caps per condition (stun 30s … charm 21m). Live-only (not fed on
  catch-up).
- `CrowdControl` — charm card + mez panel (CC you put ON MOBS): your
  begin-cast anchors the spell's third-person landing (Beguile Undead →
  "a greater ice bones moans.", observed), "Your X spell has worn off of Y."
  ends it, damage on a mezzed mob breaks its row (and names who), death/
  zoning censor. An AE mez opens a row per landing within 2.5 s of the
  first (twins = two landings on one name within 5 s; anything later on a
  name is a RE-MEZ and refreshes). Clocks: learned MAX of the last 5
  unbroken landing→wear-off spans over the library figure (ranks/focus/AA
  stretch it — Mesmerization VI 24 s, VIII 31 s observed); a row past its
  clock OVERRUNS grey until the wear-off (hygiene max(90 s, 3×)). LOOSE
  adds: a mezzed mob never acts, so a held name hitting/casting (not DoT
  ticks) flags a loose add — damage on the name is the add's (no false
  break), its death spares the rows, the next landing appends. ONE BREAK,
  ONE ROW (23 Sep, rig log): a break prints up to three lines — "Your X
  spell has worn off of <mob>.", "<mob> has been awakened by <who>." and
  the hit — in any order within 3 s (`BreakPairSec`); the first takes a
  row (a wear-off's row waits in `_recentWorn`), the others fill it in.
  A wear-off nobody hits after is an expiry of the OLDEST held row. Unknown
  landings (necro undead charms) open ASSUMED and are LEARNED from the
  emote after the cast once a wear-off names the mob. Both learned sets
  persist in `cc-landings.json`. Live-only. Charm break = badge + phrase.
  Every charm that ends (broke / died / zoned / replaced / you died) is a
  `CharmBook` episode (`charms.json`: pet, spell + cast rank, zone, hold,
  pet hits/dmg/max hit/taken, kills, mob /con level, your level; failed
  attempts per mob too) → Tools → Charmed pets (`CharmsView`; moved out of
  the Character window 3 Oct) + the card's "before:" line; the card counts DOWN a known
  ceiling and overruns grey past it.
- `TradeskillWatch` + `TradeskillData` — the tradeskill helper (21 Sep), a
  card you SHOW ON PURPOSE (toolbar anvil / ☰ → Panels toggle
  `TradeskillVisible`; ✕ hides). The skill is picked on the card's own ▼
  and remembered (`TradeskillOpen`); STEP | LADDER in the header switches
  the step's details and the clean ladder (rows + verdict tags only).
  Data: `data/tradeskills.json` — eqlwiki's leveling ladders for the nine
  skills (hand-curated in the scratch `build-tradeskills.py`; the guides'
  shapes differ too much to parse) + every ladder recipe from the item
  pages' uniform template (ingredients, container, yield, trivial) + where
  each ingredient comes from (vendor · drop with mob/zone · forage · made).
  A step reads ALL BOUGHT only when the whole sub-combine chain is vendor;
  FARM n / FORAGE / CHECK otherwise (`SourcingOf`). Engine lines: skill-up
  `You have become better at <skill>! (N)` (the value; Jewelry Making =
  Jewelcrafting), success `You have fashioned the items together to create
  something new|an alternate product: <item>.`, fail `You lacked the skills
  to fashion <item>.`, trivial `You can no longer advance your skill from
  making this item.` (printed right BEFORE the success line — pairs within
  3 s → amber MOVE ON + notice, once per recipe), `You purchased N <item>
  from <npc> for  <coins>.` (spend + vendor memory with zone). Skill values
  and vendors persist in `tradeskill-log.json` and are LEARNED on replays
  (`live: false`); the session (combines, skill-ups, pace, spend) is live
  only. Fletching's arrows share one product name over several steps —
  recipes are keyed by step label, `StepFor` picks by skill range.
  INGREDIENT COUNTS (4 Oct): the dump's count + bought since its stamp −
  used by combines since (every combine, ok or fail, eats its non-returned
  ingredients) — the watch keeps `Bought` / `Used` ledgers in
  `tradeskill-log.json`, learned live AND on replays, deduped by the log's
  own line; the chip's tooltip shows the sum. STATIONS (4 Oct): a recipe
  whose container is stationary (`Stations.KindOf`: forge · oven · brew
  barrel · pottery wheel · kiln · loom; kits/boxes/bowls/bags are carried)
  gets a line with the ones in your current zone as "/way X Y Z" chips
  (click = copied to the clipboard; the game's /loc prints Y X Z, `Stations.Way`
  swaps, Z only when known) —
  `data/stations.json` from the Project 1999 wiki's container pages
  (scratch `build-stations.py`; classic zones match, Kunark/Velious rows
  tagged), and FIRST where YOU combined: a "Your Location is Y, X, Z" line
  within 180 s before a combine teaches (kind, zone) → /loc, persisted.
- `RaceBook` + `FactionDumps` — race unlocks (22 Sep). `/outputfile
  achievements` → `<char>_<server>-Achievements.txt` ("Untapped Potential:
  Races": C/I + one tab = a race, two tabs = its conditions — three "Get
  maximum faction with X." lines, or Kerran's task, Half Elf's "unlock
  Human or Wood Elf", the "created as" line marks YOUR race) and
  `/outputfile faction` → `<char>_<server>-<CLASS>-Factions.txt` (ID · Name ·
  StandingValue · PointsToMax; max = value + toMax = 2,000). Found next to
  the inventory dump, re-read when their clocks move. The log keeps them
  live: "Your faction standing with X has been adjusted by N." moves a
  standing (lines AFTER the dump only; deduped by line — second + faction +
  amount + WHICH of that second's identical lines it is, counted per reader,
  live feed and replay apart: a four-item hand-in prints four identical
  lines in one second and the bare triple kept one of them, half of the rig
  log's 18,383 hits — owner, 3 Dec), "could not
  possibly get any better" marks maxed AND records that standing as YOUR
  cap (`CapOf`, persisted — an Ogre caps Dark Bargainers at −220, far under
  the dump's 2,000; MAXED bars draw full, "your cap −220"), and "You have
  slain X!" / "X has been slain by <pet/group>!" within 3 s before teaches
  mob → faction → hit (persisted in `races.json` with the
  ★-tracked races); an NPC's "X says, '…'" within 3 s is the source of a
  hand-in's hit ("X (hand-in)"); "You have completed achievement: <faction>"
  MAXES that faction for you whatever the dump said, and "… Race Unlock - X"
  marks the race DONE — both persisted (`Achieved` / `Unlocked`) until the
  dumps catch up (owner, 5 Oct: Dwarf unlocked, the panel read 1/3). Character window "Races" tab (`RacesView`, badges like
  the Sky classes: done first, DONE/YOU/AUTO/TASK) + the faction helper
  card (`FactionHelperWindow`, tracked races only: between hits it stays
  open with the tracked races' unfinished factions as bars — owner, 22 Sep
  "keep open" — a hit takes over for 20 s).
- `TriggerEngine` — bars/matrix/flash/repop triggers; cast-anchor gate;
  learned-duration hook. `CombatParser` — fights, drill-down, SCT events,
  death recap, session skills + proc watcher; enemy = a multi-word name, OR a
  one-word name that hit you/your pet or took your hits (learned per zone —
  Dread, Fright, Terror, 30 Sep) OR a raid target (`KnownEnemy`), which also
  names the pull over its adds; your own spell on yourself (Cannibalize) is
  no fight. THE FIGHT CLOCK (25 Nov): hits, misses and resists start a fight
  and keep it open, `IdleSeconds` of silence freezes it — 5 · 10 · 15 from
  the Manager's DPS page (`MeterIdleSeconds`, default 10, `NormalizeIdle`),
  and the meter's subline counts it down once the fight has been quiet 2 s
  ("· ends in 7s", `MeterWindow.EndsInText`); HEALS are
  counted in a running fight but never start one or extend it (a 40 s HoT
  cast at the end once held the fight open for its whole run) — outside a
  fight they still float as combat text and feed the death recap. PETS: a one-word name that spoke a pet phrase ("Jobaner told
  you, 'Attacking X Master.'"), the charmed mob, or YOUR POSSESSIVE —
  "Thorrak`s warder" / "Thorrak`s pet" is your pet by construction, two
  words or not, and names the pet on first sight (27 Oct: the beastlord's
  warder had read as a mob). SEVERAL PETS AT ONCE (27 Dec, Kunark — the
  bifurcation invocation fields the warder beside a summoned pet, stances up
  to three; rig log, mock agreed): `FightPets()` = every pet with numbers in
  THIS fight, biggest first — the meter's header reads "Thorrak + 2 pets",
  each pet has its own total bar, colour (by NAME, so bars trade places, not
  colours) and fold (`_petsExpanded`, `MeterRowViewModel.FoldKey`); the
  damage-taken line reads "2 pets" with the split on its mouse-over
  (`IncomingByPet`). Both pets answer every order in the same second, so a
  pet already heard this session answering again never takes `PetName` back
  (`_spokenPets`) — only a NEW voice does. Never show `ActivePet` where a
  fight has pets of its own. `RaidKills`, `LootTracker`,
  `SkyQuests`, `QuestLines` (embedded `data/quest-lines.json`: multi-step
  weapon quests tracked as proven-condition SETS — kills, loot, sealed
  trades, said keywords; right-clicks are owner ticks — unless the step
  carries `clickText`, the item's own line ("As you stare into the fading
  embers within your palm, …" — the three souls do print one, 7 Oct), which
  proves the click from the log. INTENT rule (17 Sep):
  only anchoring steps (hand-ins, said keywords) or ticks start a line and
  imply the steps before them; kill/loot steps vouch for nothing and are
  marked only once the line is started (their evidence waits); coins-only
  trades likewise. Old chains implied by a kill are withdrawn on load; NAMES
  are compared through `QuestLines.Key` / `Who` — a leading article, hyphens,
  case, the +N tier, backtick-vs-apostrophe (Sir Lucan D`Lere) and the game's
  leading * on quest NPCs (*Inte Akera, "You have slain *Guard Willia!") all
  fold away, and `data/quest-lines.json` carries the game's own item names
  (Inte's First / Second Blessing, Torn, Frost-Covered Book) — 6 Oct, two
  SoulFires and a Fiery Avenger the tracker had lost),
  `BisFinder` + `SlotFinder` browse the SAME lanes — worn, bags, bank (+ shared), depot, hoard and the key ring's Storage (owner, 1 Oct); the BiS board's three picks weigh 2 · 1.5 · 1 by default and the ×N pill beside each cycles 1 → 1.5 → 2 → 3, remembered per character in the BiS prefs (owner, 3 Oct: 3 · 2 · 1 buried the third pick); WOULD BE BiS IF UPGRADED (owner, 5 Oct): every candidate carries `ScoreByTier` (0..+10 under the same priorities); `SlotResult.Projected` names the owned items that would beat the slot's weakest pick at a higher tier, at the LOWEST such tier — rows under the slot show stats and score AT that tier with a "BiS AT +N" chip, a folded slot's header says "X WOULD BEAT IT AT +N", the verdicts count them; projections sort by XP (`Projection.Xp`), not steps, and each row carries the bill (`ItemUpgrade.ClimbText`: eqlwiki's Item Upgrade System + Mote Guide, 5 Oct — tier t → t+1 costs 2^t XP, a +t duplicate adds 2^t, motes add 1/1/2/4/5/6/7/8/9/10 and work only up to their tier limit; `RouteMotes` pays Majors-first — the D4 drop, good on items to +4 — then the lowest mote each higher step allows; `RouteCopies` = copies merged as they drop, or copies FILLED to +4 with 3 Majors each and merged, the way the common mote dodges its ceiling — XP is conserved, a +t copy merges for 2^t); the TWO ANY SLOTS (owner, 7 Oct: `Slots` ends with ("ANY", "Any", 2)) take the best allowed armor / jewelry the named slots' picks left over (one entry per physical row, a second copy stays available; weapons, shields, range and ammo assumed out) — an item worn in Any Slot is NOT worn in its own slot (`WornSlotKey` → ANY), so its own slot may want it back (a move, WHERE "worn · Any Slot"); the board's column titles are a separate grid ABOVE the scroller, pinned to the board's measured column widths on every layout, so they stay put while the list scrolls (owner, 3 Oct); `SpellLibrary` (embedded `data/spell-library.json`, 1920
  spells — 482 joined on 27 Dec, see Data sweeps; each carries an `effect` — Direct damage / Damage over time /
  Heal / Mez / Snare / Haste… — derived from its eqlwiki page's effect
  slots + target type + duration by the scratch `classify-spells.py`,
  25 Sep; the level-up card and the spell library's EFFECT column show it,
  tinted by `EffectColor`; `TriggerCategory` types by it FIRST — DoTs,
  HoTs, control → Debuffs — and heals/travel/summons fall back to the
  landing rules; library search takes effects + aliases like dd/dot/hot),
  `SpellEfficiency` + `SpellYield` (25 Sep — the spell library's
  EFFICIENCY tab: damage/heal per mana at the wiki's rank 0, AT YOUR RANK
  (rank from your cast lines, scaled by eqlwiki's Spell Upgrades rules,
  additive steps), and YOURS — `SpellYield` learns your real per-cast
  damage/heal from the log, pooled by base name, deduped by the log's own
  clock, fed live + by its own background pass at startup / after a
  rebuild; mana always from the wiki. SUSTAINED = total ÷ (cast + reuse),
  never under a DoT's own run; resist school filter; level bands All ·
  1–20 · 21–30 · 31–40 · 41–50 · 51–60 under `SpellEfficiency.LevelCap` = 60 —
  the SPELL cap, not the character's (owner, 27 Dec: Kunark stops you at 55
  but every spell to 60 is in, a spell's rank lowers its level requirement,
  one level every two ranks, −5 at rank X — `LevelDrop` / `RankNeeded`; a row
  above your level says so in its sub line via `SpellEfficiency.Reach`:
  "needs rank VI at 55" amber, "yours at 55 — rank X lowers it to 55" gold,
  "out of reach at 54" faint; how a spell you cannot cast yet gains ranks is
  not known; the LEVEL-UP CARD ends with WITHIN REACH BY RANK — the next five
  book levels, one wrapping line each behind a RANK II … RANK X chip
  (`SpellLibrary.ReachAt`, never past 60, only for a known combo)); DD / DoT / AE (heals Direct / HoT /
  Group) sub-filter; chips for all 16 classes, yours lit on open (/who,
  else the loadout name — `ClassesFromName`, "Enc-Shm-SK"), your level's
  band (else the top band, never All); a NEW level or combo moves the
  band / relights the chips even over a remembered pick (owner, 28 Sep),
  a USING line names the snapshot ("Level 21 DRU/BRD/WIZ · stated by /who
  at 14:37"), a 3 s poll picks up a /who while it shows; the tab
  remembers itself in `library-view.json`); library fields
  mana/castSec/hit/tick/ticks/targets/resist/resistMod/recastSec/durSec
  from the scratch `efficiency-fields.py`),
  `InvocationPlanner` (29 Sep — the spell library's INVOCATIONS tab: a
  real stretch of your log — the last 30/60/90 min read BACKWARDS off the
  followed log's tail, or fights you Record (start/stop marks, remembered)
  — replayed under every invocation your combo recites by eqlwiki's
  Stances & Invocations rules: extra pure INT classes deepen Arcane
  Mastery, extra pure casters Empower + Over Channel; costs at the cast
  line's rank from the wiki (EVERY library spell now carries mana +
  castSec); MANA CARRIES (30 Sep): a fight starts with what the last left
  + the gap's regen (your invocation's until RESTED 10 s after the last
  hit, then Recovery's ×2 for everyone — owner + eqlwiki), capped at max
  mana, the stretch starts full; the picks are the PLAN — the switches with
  the most spell damage over the whole stretch (bucketed DP; a fight you'd
  run dry in counts only the casts you could pay for); the ledger's DAMAGE
  / DRY = staying in one all stretch; "as you played" dry fights are
  checked against the log's "Insufficient Mana" fights; the log PROVES a
  regen floor (fights not ended dry had to be paid for) and the replay
  uses max(typed, proven); Over Channel from the stretch's own resist
  rates by invocation — per hit or resist LINE of a damage spell (an AE
  on four mobs is four tries; songs and snares stay out — Largo's pulses once
  read 49% resisted, 30 Sep), else no change; base regen + max mana typed from
  the character sheet, remembered in `library-view.json`),
  `SpellDurations` (observed-duration learner), `TriggerColors`
  (type→color), `ConfigService` (all persistence), `AlertService` (TTS/wav),
  `UpdateService` (GitHub-releases self-update).

**Tools window** (29 Sep, `ToolsWindow`): everything you open ON PURPOSE to
make a decision — spell efficiency, invocations (one shared
`SpellLibraryPanel`, the tab picked by the rail), the BiS finder, the SLOT
FINDER (30 Sep, `SlotFinder` + `SlotFinderView`: every wearable dump item
indexed by the slot it fits — a 1H under Primary AND Secondary — copies folded
by name with every location (no place filter — the place on each row is
enough), your combo's items gold, the rest folded with a per-class tally; a
16-class strip per row; items the wiki table doesn't know are NAMED under
the table, never hidden — and `ItemStats.Lookup` reads a hyphen as a space,
the game's "Cazic-Thule" being the wiki's "Cazic Thule", 1 Oct), the FOCUS
PLANNER (30 Sep, `FocusPlanner` + `FocusPlannerView`: eqlwiki's Exaltations
rules — a worn item's Focus socket (Slot7) opens at +1, an exaltation keeps
its source item's SLOT and its CLASSES — the socketed item keeps only the
classes both lists share, so a pair the combo can't wear is never planned
(`Plan.ClassBlocked`, shown as WOULD LOCK YOU OUT; the game's ruling, 2 Oct:
Rokyl's Crystal in a Bladestopper left it BRD-only), the same focus never
stacks; the pool = "(Exaltation)" rows in worn/stored sockets + the key
ring's Augmentation rows + a worn +0 item's own fixed focus; each family
marked Need (100) / Nice (10) / Off × strength (1 at or under the tier's
level cap, fading to 0.3 over 30 levels past it); the plan is the EXACT
best assignment — one exaltation per family, one per socket, DFS with a
bound, greedy past 400k nodes; an exaltation fits an ITEM whose own wiki
slots meet its source slots (`Socket.Accepts` — a Neck item in Any Slot is
still Neck; the game refused a Secondary exaltation there, 2 Oct);
instrument foci only with BRD, summoned families only when owned; conflicts
= a socket several wanted foci fit where one went without; hunts = the next
tier up per wanted family with its carriers and an open socket; marks per
combo in `tools-prefs.json` via `ToolPrefs`, a what-if combo has its own),
STATISTICS (1 Oct, `Statistics` + `StatisticsView`: the log counted into
PER-DAY buckets — kills (+ "slain by" credits, raid bosses read from both),
casts (ranks folded), loot, zone visits + time (instances FOLD into their
zone), deaths + killers, skill-ups, hits/crits/damage/healed, dings,
sessions (30 quiet min end one), hour-of-day lines — fed by the live
pipeline, the catch-up and Data → Reparse (merged logs too), reset on
Reset & rebuild; DEDUPE = a per-day BITMAP OF MINUTES already counted (a
closed minute is never counted from another pass; `Save` closes the one in
progress); `stats.json`; the page: All · 30 · 7 · Today, six tiles, ten
cards, every number from `Summarize(since)`),
REINCARNATION (26 Nov, ahead of Kunark — `Reincarnation` + `ReincarnationView`, rail id `reinc`): every
class and race has three reincarnation ranks, a run reincarnates ONE race and THREE classes, so all 96
ranks take 48 runs. THE RULE (the official Rulers of Kunark FAQ, pasted by the owner 27 Nov — it confirmed what Witty
Waypoint's community planner had reported): each finished reincarnation adds +10% XP needed to
that class or race, the HIGHEST of the run's four sets the rate (never the sum), cap +300%, AA XP
untouched; a fourth run earns no rank but still counts. What follows: 144 class slots over 16 classes
= nine uses each, so every balanced order averages ~+41% and peaks at +80% (the community 48-run
sheet too, `SheetOrder`) — the order cannot lower the bill, it decides WHICH ranks come early, which is
what the owner's order steers. LOADOUT ROWS (26 Dec, mock agreed — the greedy planner, its three modes
"What matters to you", the priority trio picker, the two flat chip lists and "Your levels now" are GONE;
owner: "order them in a more visual way", "no need for that"). SIXTEEN ROWS, ONE PER RACE (27 Dec, mock
agreed: "rows for the races as well" — the race strip is gone): `State.Loadouts` = 16 × (race, three class
slots, "" = the plan picks); `EnsureLoadouts` keeps them whole (every race once, no class twice in a row),
builds them from an older file's two orders (five trios, the 16th class, ten open rows) and lets `RaceOrder` /
`ClassOrder` FOLLOW the rows — nothing else may edit the orders. A class may stand in several rows; three
rows are its nine runs. `State.Walk`: "deep" (default — owner: three runs of the same trio in a row keep gear
and spell knowledge) = a row until its race has three ranks, "wide" = every row once, three times around.
`Build` replays the ticked runs, then walks the rows; a slot's own class stays in its slot whatever ranks it
holds; an open slot takes the class with the lowest `Due` (uses so far + what the rows it stands in still owe
it), the class order breaking ties, and deep keeps that pick for the row's three runs; a run's classes are in
SLOT order; a locked race KEEPS its place, flagged red; `PlanRun.Row` lets the left card print "runs 4–6" /
"runs 2 · 18 · 34". The card: a SOLID chip is yours, a DASHED one the plan's pick (the next undone run of
that row). Click a slot = the class strip opens under its row (`Picker`: 16 classes with n/3 = the rows YOU
put the class in, amber at three, "auto" hands the slot back; `SetSlot` — a class the row already holds
trades places). Drag: a solid chip on a filled slot = they trade places, on an open slot = COPIED there
(`DropClass`, refused when a row would hold a class twice); a race chip on a race chip = the rows trade races
(`SwapRaces`); the ⋮⋮ grip on another row = the whole loadout moves, any row (`MoveRow`). `State.Mode` is
kept unread for old files; `For` clears stored `Levels`, so every run reads 1→55 (the engine's head-start
code is still there, checked in the suite). The page: the walk switch + the rows · the
road, one row per run (race, trio with the rank each use earns, penalty pill, what sets it; the box
TICKS a run done — no log line for a finished reincarnation is known yet) · pips per class and race
(click = finished before the tracking began, `State.Base`). `reincarnation.json`, per character key.
LEVELLING, NOT "XP PENALTY" (owner, 27 Nov: "i have all the classes at lvl 50 … the line says 0%"): the FAQ
says you reincarnate AT THE LEVEL CAP (`Reincarnation.LevelCap` = 55 from the Kunark release; tokens — 5 of 8
dungeons per reincarnation — are left out on the owner's word), nothing is tracked per loadout, and the modifier
applies only to levels the class held before a reincarnation (not modelled: every run here is at 55). The owner:
levels are PER CLASS and a loadout stands at its LOWEST class. So `State.Levels` holds where each class stands
until a ticked run reincarnates it (then 1; unticking gives it back) — the page set them until 26 Dec, no
more. A run's `From` = the lowest of its trio; the plan's
row has ONE PILL and it is what the run LEAVES (owner, 27 Nov — a "+0%" before the reincarnation read as wrong,
"it still gives me 10% penalty right?"; two figures side by side were "too crowded"): the tick = reincarnated,
that loadout now levels at the pill's rate (`AfterOf`: the highest of its four after the run, a first run reads
+10%; SET BY = `AfterSetBy`, who of the four sets it — a third Ogre run reads +30%, set by OGR). A run READY as
it stands (all three classes at the cap) is a GREEN ROW; what a row asks first ("First: level 1 → 55 at +10%")
is its mouse-over and the NEXT RUN tile ("1→55 at +10%" / "Ready"), never a second column. `Plan.Average` is over the full levellings (From 1) only. The next
run's number is gold; its NEXT tag yields when the last column is under 40 px. The stat sheet opens with EVERY
REINCARNATION → "Stat soft caps +N · 11 per run" (the FAQ: a fifth of the levels given up; `RunsDone` = the races'
counts, or a third of the class ranks set by hand — per reincarnation is OUR reading, the FAQ leaves it open).
THE GAINS (owner, 26 Nov: "mouse over information for each class and race"): every class and race chip
on the page opens a card — the passive, its value at rank I / II / III with the earned ones gold, and
for a class the ACTIVATED ability its third rank grants (races have none); all activated abilities
share one 90 s timer. Data: embedded `data/reincarnation.json`, built by
`tools/data-sweeps/build-reincarnation.py` from eqlwiki's Alternate Advancement → Special AAs table
("Class Reincarnation: <name>" rows, the races too); cells kept as the wiki writes them; partly
datamined, re-run it after Kunark. The card is built on `ToolTipOpening`, not per chip per rebuild. It LEADS WITH WHO it is about (owner,
27 Nov: "highlight the race/class name more"): a teal band, the name at 15 bold, "CLASS · RNG" beside
it — on a stat line's card the bands of the stacked givers are the section heads.
WHAT YOU HAVE NOW (owner, 26 Nov: "the sum of bonus for the completed reincarnations") sits BESIDE the
progress, never on top of it (it grows to ~50 rows and pushed the pips out of sight — owner, same day):
a FOURTH COLUMN when the page is ≥ 1380 px wide (`ReincarnationView.WideAt`, a Tools window of about
1630), and below that the right card's second face behind a Progress | Have now switch, so the plan
keeps its width. IT IS A STAT SHEET (owner, 26 Nov: "list all the bonuses … highlight (gold) once
gained … remove the class pill, maybe replace with mouse over … more like a stat sheet than text"):
`Reincarnation.StatSheet` — 34 stats in six groups (offense · defense · resist chances · spells &
costs · regen & stats · utility), one line per STAT with every giver added up (hit point regeneration
= Froglok + Iksar + Troll; base stat caps = Human + Half Elf), "+6% of +9%" — gold once gained, a dash
until then, "max" at the top; then all 16 activated abilities ("yours" or how far the class is). The
labels are ours, the figures never typed: `RankNumbers(code, index)` reads the index-th number of each
of the wiki's rank values ("+4 HP Gen +10 AC" → 4, 10). No class pill — a line's mouse-over stacks the
gains card of each giver (`SourcesCard`). A LINE LIGHTS ITS GIVERS (owner, 27 Nov): every class and race
pill is registered as it is built (`Pill`: the order chip, the progress row's chip, each run's chips in the
plan, the left card's row chips); the mouse on a stat or ability line
turns the givers' pills teal-filled with white ink at once (`Light` / `Unlight`, Completionist = all 16
classes) and leaving puts back exactly what was there. Teal, never gold — gold says gained. The sheet's section heads
(OFFENSE, DEFENSE…) are teal 10.5 bold over a hairline (owner, 27 Nov: the faint ink was hard to read). The earlier sentence form still exists as
`Reincarnation.Summarize`: every finished line at its rank (`EffectAt`: the wiki words
a passive for rank I, so a bare figure takes the place of the sentence's ONE number — "by 3%" → "by
6%" — and a value that says what it is, "+4 HP Gen +10 AC", stands alone), the activated abilities of
classes at rank III, the two stats several races share ADDED UP (hit point regeneration: Froglok ·
Iksar · Troll; base stat caps: Human · Half Elf — only with two or more givers), and Completionist
at the rank every class has reached (our reading of "completing all Class Reincarnations").
TRAVEL (30 Dec, mock agreed — `TravelGuide` + `TravelView`, rail id `travel`; owner: "I don't need maps but a travel
guide … that takes translocators/ports into account"): FROM = the zone the log says you are in (`ZoneOf` folds
"… 3 (Fused)" / "… - Solo" onto the zone; a raid instance the map does not know asks for a start), TO = a search box
with its matches in a Popup under it (name · a word of it · player names "KC", "Sol B", "Lower Guk"; ↑ ↓ Enter).
THE GRAPH IS `data/travel.json`, built by `tools/data-sweeps/build-travel.py <game folder>` from the CLIENT'S OWN
FILES (the game is installed on the dev PC): every zone line is a map label "to_<Zone>" with its spot (map x, y are
the /loc negated; checked against the Feerrott's Fear portal and Cazic-Thule entrance), "(boat_or_translocator)" =
a dock, "(click)" / "portal_to_" = a click; a port's landing zone and X, Y, Z, class levels and cast time are its
row in spells_us.txt (field 4 = zone, effect 83 / 88; the level columns are found on Ring of Feerrott = DRU 22).
Corrections after the community Companion's seamFixes: Timorous Deep's docks go to Butcherblock, Oasis and the Field
of Bone only, every other label there is a FIREPOT (one way out); the Ocean of Tears has no labelled map (docks
added by hand); East Freeport's dock goes to the Ocean and Qeynos, not Butcherblock; Veeshan's Peak's click-out is
dropped. LEAF zones (planes, Veeshan's Peak, New Sebilis Expedition, the Hole, Chardok, Sebilis, Kedge) start or end
a route, never carry it. THE WALK: Dijkstra over (zone, the line you came in by); a leg = the run from where you
arrived to the exit's spot (straight line × 1.3 at 39 units/s, the zone's median leg when a spot is unknown), plus
12 s a zone line · 25 s a translocator · 15 s a click; dock to dock is 15 s. A port is cast where you stand, so it is
only ever the FIRST step: `Plan` = the walk + one route per port of your classes at your level (one spell per class
and landing zone, the earliest) + Gate to the bind zone, best first — Quickest by seconds, Fewest zones by crossings.
A port that walks you back through your own zone is dropped; the side card lists the next two within reach of the
best and always the walk. FOLLOWING: a 2 s poll of the zone — the route's next step reached = ticked (kept in
`_walked`), anything else = planned again from where you are; at the destination "You are there". BIND ZONE: live
lines "Bind Point: <zone>" and "You feel yourself bind to the area." (`TravelGuide.Memory.ProcessLine`, fed by the
main window); LEVELLED CLASSES KEEP THEIR PORTS (owner, 30 Dec: "once you leveled druid and or wizard the port spells are
available for all class combos"): `Memory.Leveled` = class → the highest level a /who showed it at (learned live and when the
page opens), or `ByHand` when the owner ticked the class's chip beside My ports (a chip per port class outside the combo);
`PortsFor` counts those ports up to that level in any combo — render `tools:travel:leveled`; `travel-view.json` keeps it with the last six destinations and the switches. Not in: port items,
keys and faction locks, the path through a dungeon to its zone line. Checks in the ENGINE suite (`TravelChecks`).
LEVELING (30 Dec, mock agreed — `LevelingBook` + `LevelingView`, rail id `level`; the idea is the community Companion's
Leveling guide, the reader is ours): WHERE TO FARM from your own log. The log is cut into STRETCHES — one zone (instances
and "- Solo" folded), one level range (1–10 … 41–50, 51–55), no pause over 30 minutes — each with its ACTIVE seconds (gaps
of ≤ 2 min between your own actions: a swing, an experience line, a kill, loot, coin), the levels gained ("You gain
experience! (N%)" is N percent of a level), coin (corpses, splits, sales), Major motes and fragments, party vs solo
experience lines, the trio. Only "You …" lines and /who rows are looked at (4.1 M lines in 2 s). REPLAY-SAFE BY TIME: a
stretch overlapping one on file replaces it when at least as long, is dropped when shorter; a reparse has its OWN reader
(`Replayer()`: the live feed goes on meanwhile) and `Flush()`es per file. LEVELS ARE STATEMENTS — a ding, your /who row,
and an experience line WITHOUT a percent (= the cap, `CapAt`: 50, 55 from 8 Dec 2026). Loadouts change levels with no
line, so a belief can be stale: a ding that does not follow it relabels the open stretch, a cap line walks this sitting's
visits to the SAME zone back from the cap (rig log, 18 Aug: three Plane of Hate trips had read level 16). A stretch at the
cap or with no experience never counts for levels per hour. The page: Show levels · gold · Major motes per hour; Rate best
visit (default) · typical (median) · every visit, a visit needing ten active minutes; Since all · 90 · 30 · 7 days; Solo ·
Group · Either (the better side, marked S / G); the best of each range framed gold, your range's column shaded, a cell's
mouse-over lists its visits; over 14 zones the list is the three best of every range behind "show all". Right: FASTEST
ROUTE TO 55 (hours left = whole levels to the next range ÷ the rate), REINCARNATION TOKEN (Dungeon Crawls in different
zones since the trio's climb began, of 5 — per trio is OUR reading), THIS CLIMB (the /who trio's stretches since its level
last fell). Not in: any correction for the reincarnation XP penalty, the wiki's recommended-levels table. `leveling.json`;
fed live, by the catch-up and by Reparse, cleared by Reset & rebuild. Checks in the ENGINE suite (`LevelingChecks`).
Race unlocks, resists (`ResistsView`, also in Fight history — LIGHT ON OPEN,
30 Sep: a head per mob, tables only for open heads (the newest 5 open by
themselves, a search opens its hits), 30 heads a page, search and live lines
debounced; THIS ZONE by default, every zone until the log names one) and the
tradeskill helper (its card is shown/hidden from Tools; the ladder is a page).
One `ItemStats` and one `FocusEffects` are shared lazily across the pages.
ONE ITEM LINE (`ItemChips`, 1 Oct): icon · name · green +N pill · tags (WORN
gold-filled, UPGRADE amber-filled, BiS / CLASSES UNKNOWN outlined) — the BiS
board, the slot finder and the focus planner's sockets all draw it; the NAME
opens the item's eqlwiki page (`ItemChips.Linkify` + `ItemStats.WikiUrl`:
the table's name, spaces as underscores — owner, 3 Oct).
ONE CLASS PICKER (`ClassPicker`, 30 Sep — owner: "only a class picker like
the BiS finder's, prepicked by /who, else the user picks"): the 16 chips,
≤3 lit, gold for you / teal for a compare combo; /who prefills when the game
has said, otherwise the page's last hand pick stands (`tools-prefs.json`).
Every dump-fed page (BiS, Slot finder, Focus planner) opens with the
`SourceStrip`: the /who line, the dump's age, and the character sheet's
storage pills (a pill per storage: in this dump · its age, or amber with its
last capture / "never") — amber = something to type in game. The
toolbar's hammer (it replaced the anvil) opens it and wears a gold pip
while the tradeskill card is up. FOCUS EFFECTS (the audit board) and
CHARMED PETS are Tools pages too (owner, 3 Oct): the board is the Character
window's own `InventoryPanel` attached to its focus tab alone (header and
tab row hidden — it reads and watches the dump itself; `Context.Character`
names the dump), the ledger is `CharmsView` on `Context.Charms`; the
sheet's "focus board" link opens the Tools page (`InventoryWindow.
FocusBoardRequested`). Live panels stay under ☰ → Panels, records (loot,
raids, fights) in their own windows; the Character window keeps the SHEET
only (`HostedTabs = { "sheet" }`); the trigger editor's Library shows
Durations only.

`Views/` — each overlay panel is its own window with a `PanelPlacement`
corner-anchor (`window-<key>.json`). `TriggerManagerWindow` is the Manager
(sidebar pages). `RaidGlyphs` holds the hand-drawn vector badges.

Storage: `%APPDATA%\EQL_Assistant\` — `config.json` (no triggers),
`loadouts\<slug>.json`, `respawns.json`, `raid-targets.json`,
`raid-kills.json`, `loot.json`, `fights.json` (★-kept), `seen-spells.json`,
`spell-durations.json`, `reincarnation.json`, `aliases.json`, `travel-view.json`, `leveling.json`, `window-*.json`, `merged-logs\` (timestamped copies
of merged-in log files — Reset & rebuild replays the followed log + all of
these, so merged cross-machine history survives a reset).

## Design rules that keep recurring

- **The update check comes before the panels** (owner, 2 Jan): `MainWindow.OnLoaded` awaits `PreflightUpdateAsync` and only then runs `StartUp` (the old OnLoaded body). GitHub gets 3 s (`UpdateService.Within`); an update taken there downloads, launches the finisher and `Environment.Exit`s — nothing was loaded, so no Close path. No answer in time = the panels load and the old startup-flow check asks once (`_preflightAnswered` false).

- **Types own colors** (`TriggerColors`): buffs blue, HoTs green, DoTs red,
  debuffs yellow, cooldowns purple. No per-trigger color picking. HoTs =
  SHORT rotational heals only (≤120s): the regen line ("You begin to
  regenerate." — Chloroplast & kin) and any heal effect running longer are
  Buffs (`SpellLibrary.TriggerCategory`; HealLibraryTriggers retypes old
  HoT-typed regen on load). HoT bars render 1.4× tall (`HeightScale`) — the
  stay-alive bars.
- **Alerts are two notices** (2.11+): *notify before it fades* (default 15s)
  and *notify when it faded* (doubles as cooldown "ready"), each a toggle +
  Phrase OR Sound (one channel, never both). Phrases prefill "<Name> is about
  to end" / "<Name> faded" ("… is ready" for Cooldowns) and follow renames
  until hand-edited. Pre-2.11 single-payload configs migrate in
  `ConfigService.NormalizeAlert` (idempotent, runs in `CompileOne`). The
  editor hides manual-only tooling (Show in, Type, cooldown reducer, live
  log) for library triggers.
- **Cast anchor**: several spells share landing sentences (all hastes print
  "You feel much faster."). Anchored triggers only fire within 15s of the
  player's own "You begin casting <name>." — an unanchored ambiguous landing
  starts NOTHING (a guessed bar lies). **Solo-first** (2.11+): auto anchors
  EVERY `lib-*` trigger, shared text or not — a groupmate's buff landing on
  you starts nothing by default; untick per trigger for group play. Manual
  triggers stay unanchored on auto (their names often aren't castable spell
  names). `CastAnchored` tri-state overrides. Exception: **Quick Buff** ("You
  activate Quick Buff.") lands the whole spellbar with no cast lines — an 8s
  activation window admits anchored landings when the spell is plausibly the
  player's own (cast this session / bar already running / known to the
  duration learner). Others' activations ("X activates …") open nothing.
- **Duration learning**: sample = cast-anchored landing→wear-off span;
  death/zoning/external re-land/own re-cast discard the cycle instead of
  minting a wrong number; estimate = MAX over recent 5 samples (early breaks
  read short and must never drag the bar down). Ranks pool ("Quickness II"
  teaches "Quickness"); ranks run base→X, `[IVX]{1,7}` covers them.
  PET CYCLES (22 Sep): a re-cast only discards your open cycle if it LANDS
  ON YOU — the same buff cast on your pet right after yourself (Puma) or
  an interrupted re-cast leaves it alone; the pet landing (castOnOther with
  the name free) opens its own cycle, closed by "Your pet's X spell has
  worn off." into the same pool — the landing is read through
  `SpellLibrary.PetLandingPattern`, every placeholder shape (27 Dec: only
  "Target …" was read, 46 spells of 1,900, so Primal Remedy's "Someone is
  infused…" never opened a cycle and its bar overran unlearned). 20 samples stored per spell = storage,
  the estimate is the MAX of the newest 5. ESTIMATE CHANGES (22 Sep) are
  announced (toast), remembered (`LastChange`: at/from/to on the editor's
  Duration line + a sample strip) and worn ONCE by the next bar (LEARNED
  tag, green clock via `ConsumeFresh`) — only when the move beats the
  log's whole-second jitter: max(3 s, 2 % of the old estimate).
- **Proc detection**: a spell damage/heal line of yours with no own begin-cast
  within 12s. Never DoT ticks, never thorns; a HEAL you've EVER cast this
  session is your spell (HoT ticks arrive outside any window). "You activate
  <X>." (AA/item, no begin-cast line — Leech Touch) opens the same window;
  known BENEFICIAL library spells never count at all (a buff's own component
  landing cast-less — Quick Buff bursts — is a buff, not a proc). Rates hide
  below sample floors instead of lying.
- **Enemy DoTs**: automatic per-mob bars ("a froglok 01/02") grouped per
  spell, driven by own tick lines. Instance identity = tick heartbeat: a tick
  belongs to the instance DUE one (≥4.5s since its last); a never-ticked
  instance (fresh landing) owns its first tick whenever it comes; nobody
  due = new mob = next free number. NON-ticking debuffs enter via your
  begin-cast + the spell's third-person landing suffix ("A froglok has been
  poisoned.", SpellLibrary.OtherLanding); anonymous landings without your
  cast are ignored. **Landings never grow a ghost bar** (Companion JOS-140
  bounded reading): a landing refreshes an instance that's overrun,
  tick-stale (>7.5s silent), or in its last stretch (≤max(6s, 20%)); it
  reads as a SECOND MOB (append) only when every instance runs comfortably
  on a KNOWN clock; unknown duration always refreshes the newest —
  under-counts self-correct via the heartbeat, over-counts never do.
  Refresh resets Ticks to 0 (awaiting first tick again). Censors: wear-off closes the OLDEST bar, mob death clears
  single-instance groups (twins wait for silence), zoning, own death; ticking
  bars die by 13s silence, landing-only ones by duration+60s (90s hygiene cap
  when no duration). Unknown durations count UP, never guess.
- **Damage shield warning** (30 Dec, mock agreed — `DamageShieldWatch`, badges in `ConditionsWindow`): a MOB's
  shield on you ("YOU are burned by a lava guardian's flames for 50 points of non-melee damage!") or, with
  `ShieldWarnPets`, on a pet ("Thorrak`s warder is burned by a kobold's flames for 6 points…" — `IsPet` =
  `CombatParser.IsPet`). A hit at or over the owner's trigger value (`ShieldWarnDamage`, default 20; rig log:
  10 … 50 a hit) opens a badge per mob NAME: the biggest hit as a big number over a faded shield (flames
  orange · thorns green · frost blue), the mob, and who takes it (you · pet · you + pet); hardest first, after
  the condition badges. Gone on the mob's death line, zoning, your death, or 10 s without a hit (`QuietSec`).
  ONE notice per mob (`Warned`), not again within 60 s for that name (`RenoticeSec`); sound or phrase from the
  Manager's Condition badges page. "YOUR flames" (your own shield) and a pet's shield open nothing. Live-only.
  Checks in the ENGINE suite; render `conditions` / `conditions:ds`.
- **Pet bars** (30 Dec): a pet bar's type is "Pet" (orange) or "Pet HoTs" when the spell is a short heal over
  time (`SpellLibrary.PetCategory` — Primal Remedy: green and 1.4× tall; old bars are retyped on load). ONE BAR
  PER PET BUFF however many pets wear it (owner: two pets, two bars, two voices — "tedious to listen to"):
  `TriggerEngine._petHolds` keeps each pet's own end, the one bar (key `<id>|*`) runs to the hold that ends
  first and reads "Burnout — Kabobtik" / "Burnout — 2 pets". The nameless wear-off drops the hold that ends
  first, a pet's death its own; a bar that moves on to the next pet within 30 s (`PetQuietSec`) of that says
  nothing (`TimerBarViewModel.Silenced`). Checks in the ENGINE suite.
- **Overrun state**: any bar with a fade line (trigger bars with EndPattern,
  enemy-DoT bars) that expires WITHOUT the fade being witnessed grays out and
  counts up ("+14s"; auto-learn bars say "learning +14s") instead of
  vanishing — removed by the real fade line, a re-cast (refresh in place), or
  an unwitnessed cull at max(60s, the bar's own estimate) (enemy DoTs keep
  the flat 60s). Own death strips all non-Cooldown bars + both matrices
  (buffs die with you — and death is the usual eater of fade lines, which is
  what makes the generous cap honest). Never delete on a mere estimate when
  the log can still contradict it.
- **88 library spells have junk landing text** ("You ."): their triggers
  anchor on `^You begin (?:casting|singing) <name>(?: [IVX]{1,7})?\.` instead.
  `SpellLibrary.MessageCorrections` overrides junk with sentences OBSERVED in
  real logs (never inferred — a guessed line silently never fires; the game's
  own typos like "You **being** to feel healed by the slug." are preserved).
  `SpellLibrary.HealLibraryTriggers` repairs old/broken library triggers on
  every load (types + patterns; corrected spells graduate from begin-cast to
  landing timing); hand-edited values are never touched.
- **Toolbar chrome** (21 Sep): one dark track, every button a KEY in its own
  hairline frame; STATE lives in the frame colour — a state key is NEUTRAL
  like every other key while things are as you play (sound on, panels
  shown, locked) and RED when they are not (muted, panels hidden, unlocked
  — owner, 25 Nov: neutral otherwise, no gold on SHOWN / LOCKED). Door colours are identities, not
  states. A gold BADGE on a door = news (quests ready to hand in — counted with the
  Quests window's inventory-dump cap, `ApplySkySnapshot`; drops /
  raid kills since that window was last opened — live lines only). The LOG
  DOT by the loadout name: green following, grey nothing read, gold during a
  catch-up (`OverlayViewModel.LogDot`). `ToolbarLabels` (General page) grows
  the keys to 34×32 with a word under each; state keys' words say the state.
- **Panels**: every panel window with a `DispatcherTimer` MUST stop it on
  `Closed`; prefer in-place `ApplySettings` over rebuild for stateful panels
  (rebuilding the repop watch once caused ghost beeps). Manager saves must
  never blank running bars/timers (preserve state across `UpdateConfig`).
- **Epics pack** (25 Nov, ahead of Kunark on 8 Dec 2026): the class epics are a second PACK in the same
  `QuestLines` engine (`Quest.Pack` "" = Notable quests / "epics"; `data/epic-quests.json`, built by
  `tools/data-sweeps/build-epics.py` — a step DSL, hand-transcribed from eqlwiki's `<Class> Epic Quest`
  checklists, which sit under the wiki's "Epics Era" banner and are UNVERIFIED in EQL until launch; the
  pack's `notice` says so). SECOND SOURCE (owner, 25 Nov: "a pretty stable proven information site"):
  eqprogression.com's 1.0 epic guides for original EverQuest — they name the items eqlwiki leaves
  unnamed (the shaman's three books, the enchanter's four sacks, the wizard's bag, the necromancer's
  head and boxes). The BEASTLORD epic was eqprogression's Luclin quest until 31 Dec, when eqlwiki's
  own "Beastlord Epic Quest" page (24 Dec) showed EQ Legends moved it into classic + Kunark zones — Elder
  Animist Dumu in the Field of Bone, new scout names, Kaesora for Draz Nurakk; `bst()` is that page now. Where
  the two disagree and our item table knows one spelling, the table's wins (Golem Sprocket).
  Transcription law: a name enters a matched list (kill / killAny / loot / handin / make / say) only
  when a source spells it; a step no source can name a taker or item for is a hand-ticked kind. What epics added to the
  model: `Part` (foldable headers with their own count; the part holding the next step opens),
  `Optional` (never counted — `RequiredCount`/`DoneCount`/`IsComplete`/`NextStep` skip them),
  `KillAny` (any one of), `Make` (a combine proven by "You have fashioned the items together to create
  something new: X." — an anchor like a hand-in), `Caution`, quest `Warning` + `Start`, and manual
  kinds (buy · forage · ground · pickpocket · talk). IMPLICATION in a parted quest follows the ITEMS:
  a proven step marks the steps that looted / were given / combined what it consumed, recursively —
  never "everything earlier" (parts run side by side); only the last step marks the whole quest. The
  view (`QuestLinesView.Pack`) opens epics on "Fits my combo" and folds the other classes to one line
  each. In: all 16 classes — 471 steps (the magician's Shovel of Ponz and Broom of Trilon are written out since 2 Jan: eqlwiki's two quest pages, Vira in the Temple of Solusek Ro, the parts' droppers from the item pages; Berserker from eqlwiki's narrative walkthrough plus
  eqprogression; Beastlord from eqlwiki's EQ Legends page, no reward stats — `NO_STATS_YET` in the script). Two more matching laws for unverified names: a mob's leading
  a/an/the is ignored (`KillSeen` — the wiki's "Spiroc Lord" is the game's "The Spiroc Lord") and a said
  keyword matches with or without "?". `Quest.Parallel` (the ranger's Swiftwind + Earthcaller): no step
  vouches for the whole quest. Hand-ticked kinds: buy · forage · ground · pickpocket · talk · cast ·
  quest · give (a hand-in whose taker the wiki does not name).
- **Class badges on every quest pack** (26 Dec, mock agreed): `QuestLinesView.BuildBadges` draws the Plane of Sky's
  overview header (`SkyWindow.ClassBadges` / `BuildArc` / `RankClasses`, `ClassGlyphs`) above the pills — ALL, the
  rest most complete first, then the finished classes behind a rule ("N done" — owner, 31 Dec: undone first, on the Sky tab too), a blue dot on your /who classes. Only classes the pack has a quest
  for get a badge. A class pack's ring counts that quest's STEPS, Notable quests counts quest LINES (any-class lines
  count under ALL and show under every class). A click = that class alone (`_class`; a class pack selects its quest),
  ALL = everything — the old "All N" pill is gone; Fits my combo / ★ Tracked stay, clear the badge, and a second
  click on a lit pill goes back to ALL.
- **Trials of Cabilis pack** (16 Dec): Kunark's six Cabilis class quest lines ("pseudo-epics" — the
  game's news post of 4 Dec 2026: WAR Pride of the Legion · SHD Greenmist · MNK Whistling Fists · SHM
  Skyiron Cudgel of the Ancients · NEC Demi-Lich Skullcap · BST Claw of the Spiritual Elder; by CLASS,
  not race, most starting with a penance) are a THIRD pack in the same engine: `Quest.Pack` "cabilis",
  `data/cabilis-quests.json` built by `tools/data-sweeps/build-cabilis.py` (the epics' step DSL, copied),
  its own "Trials of Cabilis" tab in the Quests window. `QuestLines.IsClassPack` (epics, cabilis) = one
  quest per class: the view opens on "Fits my combo" and folds the other classes. 268 steps, hand-
  transcribed from eqlwiki (Crusader's Tests, Warrior Pike Quests + Geozite Tool Quest, Monk Shackle
  Quests, Shaman Skull Quests, Necromancer Skullcap Quests, Claw of the Spiritual Elder Quest, The
  Penance), UNVERIFIED against the live game. Each tier is a part; The Penance is an optional first
  part (not the beastlord's). Only the SHD and BST pages reach the reward the game names — the other
  four end with ONE hand-ticked `quest` step (`not_written`: "The road from the X to the Y"), to be
  replaced by real steps when a source has them (owner: "add what we can for now"). Rewards the item
  table lacks are in the script's `STATS_BY_HAND` ("" = no stats line). Render pages `quests:cabilis`
  (a shadow knight two tests in) / `quests:cabilis:mnk`; the checks are in the ENGINE suite.
- **Prefarm** (31 Dec, mock agreed — `QuestPrefarm`, the section in `QuestLinesView.BuildPrefarm`): every epic and Trials of
  Cabilis card has a PREFARM section between UP NEXT and the parts — what the quest takes from the WORLD, read off its own
  steps: a kill's or loot step's drop, what a buy / forage / ground / pickpocket step gets, when a later hand-in or combine
  consumes it, plus a consumed item NO step yields ("bring": Bone Fragments, a Forging Hammer). Never what an NPC hands over,
  what a combine makes, or the reward. An item whose consuming steps are all done is spent and leaves. Grouped BY ZONE (owner's
  pick; "The Hole, the city bank" = zone + spot, a purchase is "Anywhere"); the optional parts' items fold behind the foot line.
  NO BUTTON (owner, 31 Dec: "one button for all quests … the Sky quests update whenever a new dump is done — can we do the same?"):
  every card is always checked against the newest inventory dump (the view's `DumpRows`; `FollowDump`, a 5 s look at its clock) — HAVE · place, "2 of 8", or COVERED — you hold
  what the item was for (the Decrepit Sheath its three pieces went into), followed through the chain; then the zones still to
  visit come first, IN HAND folds to the bottom, the quest's list card wears "Prefarm n / N", and a 5 s poll re-checks when a
  newer dump is written (stopped on Unloaded). A row whose source step the log proved but the dump does not hold is AMBER with the day: "LOOTED 27 Dec, 09:45 · after your dump" / "· not in your dump — it has no Dragon's Hoard" (a partial dump cannot say) /
  "· no dump to confirm you still hold it"; a FULL dump without the item drops the tag — the row is FARM again. THE LOOT HISTORY VOUCHES TOO (1 Jan: a Power of Earth looted before the quest was started read FARM — a kill/loot step marks nothing until then): `QuestPrefarm.WithLedger` + `QuestLines.LastLooted` make an item the loot history kept LOOTED with that day, unless a destroy or hand-in came after. LOOTED AFTER THE DUMP IS IN HAND (owner, 1 Jan: "why doesn't it check off stuff I loot?" — destroys and hand-ins are now seen, so the old doubt is small): `QuestLines.HeldSince(dump clock)` = kept loot − destroys − hand-ins per item, added to the dump's count in `QuestPrefarm.Check` — the row is ticked, green "LOOTED 1 Jan, 18:57 · after your dump", counted in "Prefarm n / N"; a dump copy destroyed since is no longer HAVE. Amber LOOTED is left for loot from BEFORE a partial dump. The note under
  PREFARM is the storage checklist ("5 of 7 storages: ✓ Worn … ✗ Dragon's Hoard", `InventoryStore.Coverage`), and a dump just
  written flashes `CoverageText` ("Inventory dump: 5 of 7 storages included — missing …") from the live "Outputfile Complete" line. THE AUDIT
  (31 Dec — all 22 lists read against fetched eqlwiki + eqprogression pages; owner: "keep what we learned from EQL over
  progression" — where eqlwiki's EQ Legends page differs from the 1.0 guide the STEPS follow EQL (Drusella Sathir's raid for the
  Pulsing Green Stone and the Gnarled Staff, Faydedar's raid in Lake of Ill Omen, the scales' Skyfire raid chest, Rottgrime's
  tower) and the 1.0 route is the step's note or an optional step; eqprogression fills what eqlwiki leaves out):
  `Step.Spawned` = what calls the mob (or "a temporary item") → the row goes to ONLY DURING THE QUEST, tagged LATER, never
  counted; `Step.Times` (grind 8 fragments seven times = 56); `Quest.Supply` item → `Source{How,From,Zone,Count,Later}` for what
  the steps cannot say — where a BRING item comes from (kill · buy · forage · make · quest, tags FARM/BUY/FORAGE/MAKE/QUEST),
  a count when several steps each eat one (three Raw Pike Heads), or the own zone of one item of a four-zone forage step; a
  copy an NPC gives or a combine makes is taken off the count (two of three Froglok Heads); one item from several kill steps
  names every mob; a hand-ticked "loot" step's `get` is a world item. Set them in the build scripts (`spawned=`, `times=`,
  `quest(supply={item: src(...)})`). Still open: eqlwiki now writes up later tiers the Cabilis data ends before. Render `quests:epics:prefarm`; checks in the
  ENGINE suite. LEFT-OVER ITEMS (31 Dec — the Sky tab's housekeeping for the class packs): the "Left-over items" pill beside
  Fits my combo / ★ Tracked turns the right side into `BuildLeftovers` — `QuestPrefarm.Leftovers`: quest items the DUMP holds
  beyond what open steps still consume (these packs keep no loot ledger). Only items a step yields AND a step consumes count
  (never a reward, never a Forging Hammer); a finished quest wants nothing, an open one everything its undone steps take —
  optional steps and other classes' quests too; wanted is summed over EVERY quest of the engine; worn copies never count. A
  block per quest, each item with every place and the reason. A click on a quest card leaves it. DESTROYED SINCE THE DUMP (1 Jan): "You successfully destroyed N X." lines the log printed after the dump's clock are taken off its count and so are the offers of a completed trade (`QuestLines.GoneSince`, read off the remembered destroy and offer lines) — the list follows a delete or a hand-in at once, no new dump needed; what a combine ate after the dump is not taken off. LOOTED SINCE THE DUMP counts the other way: the loot history's kept entries newer than the dump (`QuestLines.LootedSince`) add a "looted since the dump" place to the item — a row of its own when the dump has no copy — and a kept quest item raises `QuestLines.Changed` so the list redraws. Render `quests:epics:left`.
- **Minimized meter** (29 Dec, mock agreed): the header's fold key (chevron, gold while minimized,
  `MeterMinimized`, carried through the Manager's save) leaves the title, the clock line and ONE bar — your
  total in SOLO, your own row with its rank ("#2 Thorrak") in GROUP. `MeterWindow.ApplyMinimized` owns every
  section's visibility (damage taken, skills, procs, the incoming cap, enemies): setters and `Refresh` end
  there, never set those visibilities elsewhere. Hidden, not stopped — the fight is counted as before.
- **Session panel** (`SessionStats` + `SessionStatsWindow`): "this session"
  starts at the game's last "Welcome to EverQuest Legends!" — or at the
  owner's RESET when that is later (`SessionMark`, 25 Nov: NOT part of the
  record, so the catch-up's `Reset()` leaves it; persisted as
  `SessionStatsResetAt`; the next login supersedes it; the Manager's save
  carries it through). RESET asks once (red "RESET?" for 4 s, the second
  click does it). The panel is INTERACTIVE WHETHER LOCKED OR NOT (25 Nov,
  like the meter: never click-through, no-activate) — the lock only pins it. The footer's clock (`SessionClockSeconds`, h:mm:ss) ticks
  on its own 1 s timer; the rows keep their 5 s refresh. Zone and All
  slices never move on a reset. A.F.K. PAUSES IT (25 Nov, rig logs): "You
  are now A.F.K. (Away From Keyboard)." opens a pause, "You are no longer
  A.F.K. (Away From Keyboard)." closes it — but the game prints the end
  only about half the time (42 starts, 22 ends), so your own next action
  closes it too (experience, kill, loot, ding, zone, /who, login, begin
  casting/singing, a swing, your spell's hit, something you said; never a
  mob's hit on you, a pet's bite or a DoT tick). Pauses and logouts are
  merged (`PauseCuts`) and leave the clock and BOTH rate bases; the panel
  shows an amber "PAUSED · AFK since HH:mm" line and an amber clock.
- **Raid target packs** (15 Dec, Kunark): `raid-targets.json` is the owner's
  file from the first run, so new targets never reach it through
  `DefaultTargetsJson`. A new era is a PACK in `RaidKills.Packs`, appended
  ONCE and remembered in `raid-targets-packs.json` beside it — names already
  listed are skipped, a tier taken out afterwards stays out. Kill matching
  is exact against the death line but blind to a leading article and to
  apostrophe-vs-backtick (`ArticleBlind`: the game writes Di`zok, wikis
  Di'zok). In: tier "Kunark" (Faydedar, Gorenaire, Talendor, Severilous,
  Drusella Sathir, Trakanon — the owner's overview) and "Chardok" (Prince
  Selrach Di`zok, Overking Bathezid, Queen Velazul Di`zok — eqlwiki's page
  names). NONE confirmed by a death line yet; a different spelling goes in
  `TargetRenames`. VEESHAN'S PEAK (26 Dec) is its own pack, "veeshans-peak",
  tier "Veeshan's Peak": Commander Grimsnarl, Venril`s Left Hand, Venril
  Sathir, Drolvarg Scoundrel, Phara Dar, Hoshkar, Nexona — the owner's drop
  listing (eqlwiki's zone page had six of them; its raid list's Silverwing,
  Xygoz and Druushk are not in the zone). VENRIL SATHIR IS NOT SLAIN (rig log,
  25 Dec): he leaves with "Venril Sathir shouts, 'ENOUGH!  While this fight…" and
  no death line — that shout is his kill (`RaidKills.LeavingLines`), and his name
  counts only in Veeshan's Peak (`OnlyIn`: Karnor's Castle has a quest mob of the
  same name). The five-drolvarg pack (Brute, Shocktrooper, Mender, Tracker,
  Scoundrel — the community Companion's "Drolvarg Looters") is counted by its
  Scoundrel's death line. Every pack target needs a
  badge in `RaidGlyphs.ByTarget` (the meter suite checks; `crown` drawn for
  the royals). The raid checks live in the METER suite. ERAS AND WAYS IN
  (15 Dec, mock agreed): the Raid kills window has a Classic and a Kunark
  tab (`RaidKills.EraOf`: tiers Kunark / Chardok / Veeshan's Peak are
  Kunark, every other tier — the owner's own too — Classic; the title's
  count follows the tab; the window opens on Kunark once a Kunark target
  has died). `RaidKills.EntranceOf(target)` is the way in, drawn as ONE
  strip above each run of targets that share it (the three Skyfire
  dragons): VOIDLING teal / NO VOIDLING amber, zone, note, and a `/way`
  chip — click = clipboard, "copied ✓" for 2.5 s. The overview's numbers
  are /loc order (Y, X, Z — owner's word), `Stations.Way` swaps.
  Veeshan's Peak's seven share one strip ("click the wall", no chip).
  A never-killed row hides its pill column so its name has the room.
  LOOT FOR LATE KILLS: drops are pinned when the loot line is first
  recorded, so a kill a reparse records afterwards (a target added later)
  finds its loot already known — `BackfillLoot` gives the loot history to
  the kills WITHOUT drops, at startup and after every reparse.
  Entrances (owner's overview): a Voidling starts the raid — Faydedar's in
  Lake of Ill Omen at -366.99, -320.89, 37.92 under the water (his own /loc, 29 Dec); the three dragons' in
  Skyfire Mountains at 2714, 2889, -76; Drusella's in Karnor's Castle at
  485.11, -1853.40, 26.88; Trakanon's in Old Sebilis at Juggs, -1334, 110,
  -176; Chardok has none, click a door at the castle, -520, 824, -136;
  Veeshan's Peak has none, click the wall.
- **One character, several names** (26 Dec — the game added aliases: each name writes its own
  `eqlog_<name>_<server>.txt` and its own /outputfile dumps, /who shows the alias as a real character).
  `CharacterProfile` (`aliases.json`, the static `Current`): a MAIN name, its aliases, the names the owner
  said are another character — one server. THREE RULES: the LIVE self name stays the followed log's own
  (the lines say the alias: pet possessive, /who row, "slain by"); everything REMEMBERED per character goes
  through `Main(name)` (`MainWindow.ProfileOfLog` / `ProfileKey`: BiS prefs, tools prefs, reincarnation,
  last stance / classes, known pets — views get the main name and never know); the DUMP finders
  (`InventoryStore.FindDumpFile`, `FactionDumps.FindNewest`) take the newest dump of any of `Names(name)`.
  Reparse, Reset & rebuild, the Sky audit and the yield rebuild replay `OtherLogs(followed)` too, each file
  with its own name as `_stats.SelfName`. The main name is set ONCE, by the first followed log: the name
  with the biggest log on that server (the app may first start on an alias). A followed log under a name
  nobody has ruled on gets one question (`AliasPromptWindow`: alias / another character — remembered — /
  later = next start). Manager → General → Character (`AliasBlock`, mock agreed): gold main chip, alias
  chips with ✕, "Add a name" unfolds INLINE (a box + the log folder's names on the same server; other
  servers listed dim) — it applies at once, not on Save. THE LOG PROVES AN ALIAS (28 Dec — owner: "/who
  and the dumps do not take the alias into account"; everything above hangs on the log FILE's name, so a name
  nobody listed was nobody): "Outputfile Complete: <name>_<server>-Inventory|Achievements|XXX-Factions.txt"
  printed into the followed log under ANOTHER name on the same server is this character under an alias
  (`CharacterProfile.LearnFromDump`, live lines only, before the consumers run) — listed at once with a
  notice, over an earlier "another character". The /who row counts as yours under ANY of the profile's names
  (`CombatParser`, `SessionStats`), and a typed Character name that is the same character as the followed log
  yields to the log's own name. Whether an alias really gets its own log file is NOT confirmed by a rig log
  (the newest one, to 27 Dec, has only Thorrak's dumps). The checks are in the ENGINE suite.
- **Fragments of Potential** (28 Dec, eqlwiki Mote Guide + the rig log's 26 drops): the stronger mote —
  same ten ranks, same item tier limits, item XP 2·3·4·6·8·11·16·22·32·45 (`ItemUpgrade.Fragments`), double
  a mote for spells. `MoteFarm.GradeOf` reads "Fragment of X Potential" into its rank's column (`IsFragment`;
  `ZoneRow.Fragments` = how many of the column were fragments, a line in the unfolded row; `Points` counts a
  fragment twice); the session panel rows them as "MAJOR FRAG" (`SessionStats.MoteTier` / `MoteName`); the
  BiS bill has a "Fragments:" route beside "Motes:" (`RouteFragments`, Majors first like the motes'). THE
  CURRENCY LINE has a count and a chest: "You looted 3 Fragment of Major Potential from Reward Chest and
  stored it in your currency" — no "'s corpse", mob = "Reward Chest" (`LootTracker.CurrencyRx`, the session
  panel's too; 35 chest lines in the rig log had been unread).
- **+11 gear and Void-Touched Potential** (28 Dec — the owner wears three +11 items; rig log: "You have
  successfully merged two items together to create a new item: Jagged Blade of War +11"): `ItemUpgrade.MaxTier`
  = 11, `MoteCap` = 10. The step +10 → +11 costs 2^10 = 1,024 XP and NO mote, fragment or duplicate pays it
  (a mote's limit ends at +9, a +10 copy merges for nothing) — those routes stop at +10 and say "— that is
  +10"; a route with nothing to say is left off the bill. `RouteVoid` is the bill's fourth route: one
  Void-Touched Potential per tier up to +10 (straight to the next tier whatever the progress; three a week
  from raids, three held), and for +11 "1 Void-Touched Potential (fills 512 of 1,024) and 1 Void Fragment of
  the Beyond" (eqlwiki's tested sequence, Daybreak's 10 Dec notes). THE STAT RULES ARE ASSUMED to run on
  unchanged — +110% at +11 (30 AC → 63, regen +11) — no +11 figure has been checked against the game; the BiS
  board now projects to +11 as well. Held Void-Touched Potential is not counted ("You have been given:
  Void-Touched Potential" is the only line; a merge does not say what was used).
- **Inventory dump card** (31 Dec, mock agreed — `DumpCardWindow`, the Dungeon Crawl card's sibling: top-centre, never
  focused, fades after 45 s, a click pins): the live "Outputfile Complete: …-Inventory.txt" line opens it on the newest dump
  (`MainWindow.ShowDumpCard` → `InventoryStore.CardOf`): "5 of 7 storages updated", a row per storage — ✓ with its item count
  (Empty slots never counted) or amber ✗ "not in this dump · last seen 27 Dec, 21:10" / "never seen" (the Tools pages' own
  memory, `LoadSectionTimes`, which the card also updates) — and what to open, or "A full dump" in green. Checks in the MAIN suite.
- **Tracked quest cards** (1 Jan, mock agreed — owner: "tracked quests should have separate cards, a Prefarm card and a progress
  card"): a ★-tracked EPIC or TRIAL gets two cards of its own (`SkyHelperWindow` in cards mode, `CardsHost`, built in code);
  the quest droppers panel has NO standing HUNTING list any more, for any pack (owner, 2 Jan: "drop and rely on the con/hit card") — it
  speaks only about the mob in front of you (`BuildCard`, every pack). PREFARM: "17 / 22", a bar, then ONLY what is
  still to get, by zone, the zone you stand in first and tagged YOU ARE HERE (`ZoneHead` folds "The", a comma tail, a " - " tier
  tail), twelve rows at most, the dump's day and storage count as its foot — the Quests window's own check (`QuestPrefarm.Check`
  with `HeldSince`); everything in hand = one line. PROGRESS: steps done, the part you are in, UP NEXT with who and where and WHAT IT TAKES (2 Jan: a hand-in's or combine's items, a line each, ticked green when the dump and the loot since hold them), the two
  steps after. Rebuilt only when the tracked set, the dump's clock, the zone or the quest engine moved (`_cardsSig`). A PANEL OF THEIR OWN
  (owner, 1 Jan, a day after: the cards had replaced the epic's dropper list and hung on the Quest droppers switch): `SkyHelperWindow` runs in
  two modes — droppers (the IN FRONT OF YOU card) and `cards: true` (the cards alone, placement
  `trackedquests`, ☰ → Panels → "Tracked quest cards", `TrackedCardsVisible`, carried through the Manager's save). GATHERED AHEAD
  (owner, 2 Jan: "the progress tracker says to farm pages but those are already farmed"): `QuestPrefarm.Gathered` = the undone kill /
  loot / buy / forage steps whose every drop the prefarm check finds in hand (never a hand-in, a combine or a mob the quest calls). They
  are not DONE — the log has not proven them — but UP NEXT skips them, on the PROGRESS card and in the Quests window; the card says
  "N more gathered ahead" and draws them as a gold stretch of its bar. IN HAND COUNTS (owner, 2 Jan, later: "if the prefarm shows that I have it, it should imply that I killed the npc for the drop"): in the Quests window a gathered step draws as done with a gold "in hand" tag, its switch on, and counts in the ring, the part counts, the class badges and the folded lines (`QuestLinesView.Held` / `DoneOrHeld`, once per refresh); the PROGRESS card's figure is done + held, "N of them counted from what you hold". It is a VIEW count only: `QuestLines.DoneCount` / `Started` / `IsComplete` stay log-proven, held steps never make a quest a card, and a later dump without the item opens the step again. PARTLY on a kill step = evidence seen but the quest not started by a hand-in, a said keyword, a combine or a tick. Render `tracked` /
  `tracked:done`; checks in the MAIN suite.
- **No pack notices** (owner, 31 Dec: "remove the amber pre-Kunark warnings"): the epics' and the Trials' `notice` is ""
  in both build scripts, so the amber box above the badges is not drawn; a quest's own `Warning` stays.
- **No "Fits my combo" pill, and /who does not sort a class pack** (owner, 31 Dec + 2 Jan: he works a Magician epic as SHD/SHM/ENC and
  the combo's three still got the cards): a class pack under ALL shows the quests you ★ TRACKED or STARTED (a step done) as cards —
  undone first, tracked first among them, then the furthest along, finished last — and every other class folded to a line
  (`QuestLinesView.Grouped` / `Started`); the cards carry a plain class chip, never "in your combo". The badges' blue /who dot and the
  detail's "in your combo ✓" chip stay. Notable quests shows everything; ★ Tracked stays.
- **Dungeon Crawl reward card** (28 Dec, mock agreed — `DungeonCrawl` + `DungeonCrawlWindow`, the level-up
  card's sibling: top-centre, never focused, fades after 90 s, a click pins, "Got it" closes). "You have completed
  the Dungeon Crawl and earned reward loot!" opens a chest; for 5 log seconds it takes "You gained reward
  experience from the Dungeon Crawl!", "You earned a refund of your instance charge." / "The Dungeon Crawl
  opponents were too low-level to earn a refund…" and every "… from Reward Chest …" loot line (five forms:
  "to create X" · "and sold it for <coins>|free." · "and stored it in your currency" · "… your tradeskill depot" ·
  "--You have looted N X from Reward Chest.--"); other corpses' loot prints BETWEEN them in the same second and
  stays out. The main window takes the chest 2.5 s after the completion line (`OnCrawlCompleted`), live only.
  The card: zone · time · count, pills REWARD XP / INSTANCE CHARGE REFUNDED (amber NO REFUND), then UPGRADED
  (+N pills, old → new) · MOTES & CURRENCY (fragments first, tagged) · KEPT · TRADESKILL DEPOT · SOLD with the
  coin total — identical items folded; up to four sales are one wrapping line, more show the five best and fold
  the rest behind "▸ N more for …" (a click opens them). No history of its own: `LootTracker` now reads the
  chest's upgrades, sales and kept items as well (mob "Reward Chest", `(?:'s corpse)?`), so the loot history has
  them. The card's checks are in the MAIN suite, the reader's in the suite with the mote checks.
- Kept fights live in ONE shared list (`ConfigService.SavedFights`) — the
  history window and raid auto-keep write through the same instance.
- Every retroactive consumer (loot, kills, durations, sky) DEDUPES, so
  reparse/merge/catch-up can run any number of times.
- **Identical lines in one second are separate events** (3 Dec, `SecondRun`):
  the log's clock ticks in seconds, so a four-item hand-in prints four
  identical faction lines, a corpse gives two of the same item, a stack is
  bought twice. "Second + what the line says" as a dedupe key keeps ONE of
  them. A reader (the live feed and a replay are two, hence the `live` flag
  on `RaceBook` / `LootTracker` / `TradeskillWatch`) passes EVERY line to
  its `SecondRun` and asks which of the second's identical lines this is;
  the consumer records the n-th only when it has fewer than n on file. A
  replay adds nothing, a group one reader saw half of is completed by the
  other. New replay-safe counters use it; `SkyQuests`' offers and destroys
  still dedupe by the raw line (two identical quest items in one trade
  would count once).

## Confirmed EQL log line formats

Timestamps: `[ddd MMM d(d) HH:mm:ss yyyy] `. Key bodies (see
`CombatParser`/`SpellDurations` for the exact compiled regexes):
- Spell dmg: `<att> hit <tgt> for N points of <school> damage by <Spell>.`
- DoT tick: `<tgt> has taken N damage from <Spell> by <att>.` (+ short own
  form `... from your <Spell>.`)
- Melee: `<att> <verb(s)> <tgt> for N points of damage.` (misses: `tries to`).
  The verbs are a WHITELIST — `CombatParser.MeleeVerbPattern`, the one list
  (respawn learner, quest-dropper sightings and round stats read it too): a
  verb missing there is damage nobody sees. 25 Nov: the bow's "You shoot …"
  was missing, and the rig logs held slices, smashes, smites and "frenzies
  on" / "frenzy on" (the one verb with a preposition). When a class or mob
  type is new, scan a log for `for N points of damage.` lines MeleeRx misses.
- Heal: `<att> healed <tgt> for N hit points by <Spell>.` (spell optional)
- Damage shields (ONE regex, `ShieldRx`, 26 Nov — frost and fire shields and every pet/groupmate
  shield had been unread): `<tgt> is pierced|burned|tormented by YOUR|<att>'s thorns|flames|frost for
  N points of non-melee damage.` and `YOU are … by <att>'s … damage!`; the kind is the ability name.
- Experience: `You gain [party ]experience! (N%)`, percent-less at the level cap — and WHILE A BONUS
  RUNS `You gain experience (with a bonus)! (N%)` (27 Nov: unread by both the combat text and the
  session panel, so XP "stopped" when a bonus began). One opening for both readers,
  `CombatParser.XpHead`; any bracketed note before the "!" is let through.
- Con: `<mob> <regard verb> … (Lvl: N)` — and for some mobs the game puts a TAG between name and regard: `Gorgalosk - a rare creature - regards you indifferently -- … (Lvl: 60)` (2 Jan: the quest dropper card, the charm book and the resist book all read the tag as part of the name or not at all; the three con regexes now skip `(?: - [^-]+ -)?`).
- Casts: `You begin casting <Spell> <rank>.` · deaths: `You have slain <mob>!`
  / `<mob> has been slain by <who>!` · zone: `You have entered <zone>.` ·
  crits: ` (Critical)` suffix · loot: `You looted a <item> from <mob>'s corpse...`

## Environment gotchas

- **AI agent shells may run under an MSIX-packaged host**: `%APPDATA%` reads/
  writes can be VIRTUALIZED phantom copies that contradict reality. The app's
  own log (`bin\...\eql_assistant.log`) is ground truth; to read the real
  config use a UNC path (`\\localhost\C$\Users\<user>\AppData\Roaming\EQL_Assistant`).
- WPF: `VirtualizationMode="Recycling"` + `IsVirtualizingWhenGrouping` silently
  skips rows in grouped lists — use Standard. Custom TabControl templates need
  `PART_SelectedContentHost` or UIA loses the content. Owned windows appear
  UNDER their owner in the UIA tree. Overlay-spawned dialogs need
  `NativeMethods.ForceForeground`. `string.GetHashCode` is per-process
  randomized — never use it for cross-process names (mutexes).

## Data sweeps (new zones, new gear)

`tools/data-sweeps/` (not built): `refresh-items.py list` takes today's Category:Items titles and sets the old page cache aside, `refresh-items.py fetch` reads every page
under eqlwiki's Category:Items (about 230 API calls, resumable into
`%TEMP%\eqlwiki-focus\all-wikitext.json`), `refresh-items.py build` rebuilds
`data/item-stats.json` from them with `sweep-items.py`'s stats-block reader
and prints the drift against HEAD field by field (read it — a parser quirk
shows up as hundreds of same-shaped changes, a wiki edit as a few). Icons the
table points at but `data/item-icons` lacks are fetched from the wiki's
`File:Item NNN.png`. Focus effects: diff Category:Focus_Effects against
`data/focus-effects.json` with `sweep-focus.py fetch` + `diff` (new effects, new carriers, changed texts; only "Focus Effect:" carriers count), then merge with a dated update script (27 Dec, Kunark: `update-focus-2026-12-27.py` shows the merge rules —
exaltation-only effects and weapon procs the wiki files there stay out, Minor
Improved Damage stays off), then raise the family/tier counts in the engine
suite's "focus: N families / M tiers" check. Full ritual 29 Oct 2026; again 27 Dec 2026 for Kunark (11,976 pages; the wiki had by then rewritten "ALL except X" class lines as explicit lists, "Piercing" as "1H Piercing", "Lore Item / No Drop" as "Lore Equipped / No Trade").

Spells (27 Dec 2026): `sweep-spells.py fetch` + `diff` reads eqlwiki's Category:Spells (2,178 pages, one
`{{Spellpage}}` template) and prints what the library lacks and which landing / wear-off lines differ;
`update-spells-2026-12-27.py check` shows how well its rules re-derive the library's own effect / duration /
efficiency fields (92% / 97% / 92% — the scratch classifier of 25 Sep is gone), `apply` adds the missing
class spells. WHY 482 WERE MISSING: the Companion scrape kept only spells with a "cast on you" line, so pet
buffs (Burnout, Spirit of Vermin), pet heals (Primal Remedy), animal/undead charms, pet summons, ports and
item summons never came along. A buff with no "cast on you" line, a third-person landing and a duration is
`SpellLibrary.PetOnly` — the library offers its ＋ Pet bar alone. THE LOG OUTRANKS BOTH SOURCES: a landing
the rig log prints differently is fixed in the JSON by the script's `OBSERVED` table (Shield of Lava / Flame
"enveloped BY", Greater Healing "You feel much better.", Resist Magic "resistant TO magic") and listed in
`SpellLibrary.SupersededLandings`, so `HealLibraryTriggers` mends triggers made from the old line; a wear-off
with scrape junk after it is mended the same way. RENAMED BY THE GAME (15 Dec 2026): "Slugs Healing" →
"Slug's Healing", landing typo fixed ("You begin to feel healed by the slug.") — `SpellLibrary.Renamed`
keeps the old name findable and the trigger follows the new name (its cast anchor reads it); only renames a
log has shown go there (the wiki's Snail's / Sloth's Healing are entries of their own beside the old names).

## Data & design credits

Spell library, Plane of Sky quest data, and the duration-learning +
proc-detection designs come from
[jmoyers/everquest-companion](https://github.com/jmoyers/everquest-companion)
(FSL-1.1-MIT, © Josh Moyers) — keep the credit in README and release notes.

COMPANION MOVED (owner, 29 Dec 2026): Josh Moyers has stopped his project; it lives on as the
community fork [kaltinril/everquest-companion](https://github.com/kaltinril/everquest-companion)
("EQ Legends Companion CE", branch `main_community`, releases tagged `community-X.Y.Z` — 0.1.77
when he said so). FROM NOW ON that fork is the Companion we read — designs, data files, new
ideas; jmoyers' repo is history (last push 26 Oct 2026). What we already converted stays
credited to Josh Moyers; anything taken from the fork from here on is credited to the
community edition beside him.
