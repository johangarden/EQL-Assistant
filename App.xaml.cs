using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EQLOverlay.Services;
using EQLOverlay.Views;

namespace EQLOverlay;

public partial class App : Application
{
    private Mutex? _instanceMutex; // held for the app's lifetime (single-instance guard)

    protected override void OnStartup(StartupEventArgs e)
    {
        EnsureStandardMenuAlignment();

        // Self-update finisher: this process IS the freshly downloaded exe in
        // %TEMP%. Overwrite the real exe once the old app exits, relaunch it, die.
        int fu = Array.IndexOf(e.Args, "--finish-update");
        if (fu >= 0 && fu + 2 < e.Args.Length)
        {
            string? err = Services.UpdateService.FinishUpdate(e.Args[fu + 1], e.Args[fu + 2]);
            if (err is not null)
                MessageBox.Show(
                    $"Update failed:\n{err}\n\nGrab the new version manually from\n" +
                    $"github.com/{Services.UpdateService.Repo}/releases",
                    "EQL Assistant updater", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown();
            return;
        }

        // Every headless mode runs gagged: no TTS, no wav — a background
        // selftest must never speak into the owner's meeting (8 Sep).
        if (e.Args.Any(a => a.StartsWith("--selftest", StringComparison.Ordinal)
                            || a.StartsWith("--render", StringComparison.Ordinal)
                            || a == "--replay"))
            AlertService.Silenced = true;

        // Gated smoke test: construct the manager window (forces XAML parse) and
        // exit. Used to verify the build without a human clicking. Not user-facing.
        int rg = Array.IndexOf(e.Args, "--render-glyphs");
        if (rg >= 0)
        {
            try
            {
                RenderGlyphSheet(rg + 1 < e.Args.Length
                    ? e.Args[rg + 1]
                    : Path.Combine(Path.GetTempPath(), "eql_glyphs.png"));
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "eql_glyphs_error.txt"), ex.ToString());
            }
            Shutdown();
            return;
        }

        // Gated: `--sky-audit <log> [item filter]` — replay a log through the
        // loot ledger and the Sky tracker on scratch files and print every quest
        // item's looted / offered / destroyed / held with the lines behind them.
        // The owner's "it says I still have it" reports start here.
        int sa = Array.IndexOf(e.Args, "--sky-audit");
        if (sa >= 0 && sa + 1 < e.Args.Length)
        {
            try { RunSkyAudit(e.Args[sa + 1], sa + 2 < e.Args.Length ? e.Args[sa + 2] : ""); }
            catch (Exception ex) { File.WriteAllText(Path.Combine(Path.GetTempPath(), "eql_sky_audit.txt"), ex.ToString()); }
            Shutdown();
            return;
        }

        // Gated: `--leveling-audit <log> [more logs…]` — the logs cut into leveling stretches on a scratch
        // book, reported to %TEMP%\eql_leveling.txt: the table per metric, the route, every stretch.
        int la = Array.IndexOf(e.Args, "--leveling-audit");
        if (la >= 0 && la + 1 < e.Args.Length)
        {
            try { RunLevelingAudit(e.Args.Skip(la + 1).ToArray()); }
            catch (Exception ex) { File.WriteAllText(Path.Combine(Path.GetTempPath(), "eql_leveling.txt"), ex.ToString()); }
            Shutdown();
            return;
        }

        // Gated: render one Manager page to a PNG (`--render-manager <page> <out.png>`)
        // — lets a build be eyeballed against a design mock without a human.
        int rm = Array.IndexOf(e.Args, "--render-manager");
        if (rm >= 0)
        {
            try
            {
                RenderManagerPage(rm + 1 < e.Args.Length ? e.Args[rm + 1] : "General",
                    rm + 2 < e.Args.Length ? e.Args[rm + 2] : Path.Combine(Path.GetTempPath(), "eql_manager.png"),
                    e.Args.Contains("--bottom"));
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "eql_manager_error.txt"), ex.ToString());
            }
            Shutdown();
            return;
        }

        if (e.Args.Contains("--selftest"))
        {
            RunSelfTest();
            return; // skip base.OnStartup so the normal overlay isn't created
        }

        if (e.Args.Contains("--selftest-engine"))
        {
            RunEngineSelfTest();
            return;
        }

        if (e.Args.Contains("--selftest-loadout"))
        {
            RunLoadoutSelfTest();
            return;
        }

        if (e.Args.Contains("--selftest-overlay"))
        {
            RunOverlaySelfTest();
            return;
        }

        if (e.Args.Contains("--selftest-meter"))
        {
            RunMeterSelfTest();
            return;
        }

        if (e.Args.Contains("--selftest-repop"))
        {
            RunRepopSelfTest();
            return;
        }

        // Gated: replay a whole log file through the combat parser and dump a
        // coverage report — used to validate parsing against real gameplay.
        // Gated: time every live-line consumer on a real log with the real
        // loadout (`--bench <log>`): the answer to "is the pipeline keeping up".
        int benchIdx = Array.IndexOf(e.Args, "--bench");
        if (benchIdx >= 0 && benchIdx + 1 < e.Args.Length)
        {
            try { RunBench(e.Args[benchIdx + 1]); }
            catch (Exception ex) { File.WriteAllText(Path.Combine(Path.GetTempPath(), "eql_bench.txt"), "FAIL\n" + ex); }
            Shutdown();
            return;
        }

        int replayIdx = Array.IndexOf(e.Args, "--replay");
        if (replayIdx >= 0 && replayIdx + 1 < e.Args.Length)
        {
            RunReplay(e.Args[replayIdx + 1]);
            return;
        }

        // Single instance per exe path — a double-click race otherwise gives two
        // overlays fighting over the same config files. (Keyed on the path so a
        // dev build and a separate copied exe can still run side by side.)
        // NB: not string.GetHashCode — that's randomized per process in .NET.
        string mutexKey = "EQL_Assistant_" + (Environment.ProcessPath ?? "unknown")
            .ToLowerInvariant().Replace('\\', '_').Replace(':', '_').Replace('/', '_');
        _instanceMutex = new Mutex(true, mutexKey, out bool firstInstance);
        if (!firstInstance)
        {
            MessageBox.Show(
                "EQL Assistant is already running — look for it in the system tray.",
                "EQL Assistant", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        Log.Init();
        var ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        Log.Info($"===== EQL Assistant v{ver} starting =====");
        Log.Info($"exe: {Environment.ProcessPath}");
        Log.Info($"log: {Log.Path}");
        UpdateService.CleanupTempUpdaters();

        base.OnStartup(e);

        // Don't let a stray exception (e.g. a bad regex in a user-edited config)
        // silently kill the overlay. Show it and keep running where possible.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
    }

    /// <summary>Touch/pen-capable machines often report LEFT-HANDED menu
    /// alignment ("show menus to the left of the hand"), and WPF is nearly
    /// the only UI stack that honors it — every popup and submenu then opens
    /// leftward while the rest of the desktop opens right. The standard
    /// workaround: flip WPF's cached flag so menus behave like every other
    /// app on the machine. (Near the screen's right edge menus still flip
    /// left to stay on screen — that part is correct everywhere.)</summary>
    private static void EnsureStandardMenuAlignment()
    {
        try
        {
            if (!SystemParameters.MenuDropAlignment) return;
            typeof(SystemParameters)
                .GetField("_menuDropAlignment",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                ?.SetValue(null, false);
        }
        catch { /* cosmetic only — never block startup over it */ }
    }

    private void RunSelfTest()
    {
        try
        {
            var cs = new ConfigService();
            var cfg = cs.LoadSettings();
            cs.EnsureDefaultLoadout();
            var mgr = new TriggerManagerWindow(cs, cfg, new LogBus(), new AlertService(),
                new RaidKills(cs), new SpellLibrary(cs), new CombatParser(), _ => { });
            mgr.Show();
            mgr.Close();

            // Death recap window builds from a real-log-shaped death.
            var cp = new CombatParser();
            CombatParser.DeathEvent? death = null;
            cp.PlayerDied += d => death = d;
            cp.ProcessLine("[Sat Aug 08 23:21:35 2026] A bok ghoul knight hits YOU for 16 points of damage.");
            cp.ProcessLine("[Sat Aug 08 23:21:37 2026] A zol ghoul knight hits YOU for 49 points of damage.");
            cp.ProcessLine("[Sat Aug 08 23:21:37 2026] You have been slain by a bok ghoul knight!");
            if (death is null) throw new InvalidOperationException("death recap event did not fire");
            var recap = new Views.DeathRecapWindow(death);
            recap.Show();
            recap.Close();

            // Sky window builds its class-badge strip (arcs included).
            var skyWin = new Views.SkyWindow(new SkyQuests(cs, new LootTracker(cs)));
            // Class badges (22 Sep): no MINE, ALL first, then the classes most-complete first.
            {
                var order = skyWin.BadgeOrderForTest;
                if (order.Count != 17 || order[0] != "ALL" || order.Contains("MINE"))
                    throw new Exception("sky badges: ALL + 16 classes, no MINE — got " + string.Join(",", order));
                var ranked = Views.SkyWindow.RankClasses(new[] { ("PAL", 2, 4), ("MNK", 6, 6), ("SHD", 5, 7), ("WAR", 5, 6), ("RNG", 3, 6), ("SHM", 6, 6) }, x => (x.Item2, x.Item3))
                    .Select(x => x.Item1).ToList();
                if (string.Join(",", ranked) != "WAR,SHD,PAL,RNG,MNK,SHM")
                    throw new Exception("sky badges: the unfinished first — by share, then fewest left, then class order — and the finished last; got " + string.Join(",", ranked));
            }
            skyWin.Show();
            skyWin.Close();

            // Session stats panel renders a demo evening (rows + pills + caption).
            var demoStats = new SessionStats();
            demoStats.AddDemo(DateTime.Now);
            var statsWin = new Views.SessionStatsWindow(demoStats, cs, 1.0,
                SessionStats.Slice.ZoneSession, exactTier: true, SessionStats.Basis.Elapsed);
            statsWin.Show();
            statsWin.Refresh();
            // The running clock + RESET (25 Nov): the demo evening began 42 minutes ago; the first click only
            // arms the key, the second starts a fresh session and the clock is back at zero.
            {
                DateTime? resetAt = null;
                statsWin.SessionResetRequested += at => resetAt = at;
                statsWin.SetLocked(true); // locked is how it is played: RESET answers all the same (25 Nov)
                if (!statsWin.ClockForTest.StartsWith("0:42:", StringComparison.Ordinal) || statsWin.ResetKeyForTest != "RESET")
                    throw new Exception($"session panel: the clock should read the demo's 42 minutes (got {statsWin.ClockForTest})");
                statsWin.ClickResetForTest();
                if (statsWin.ResetKeyForTest != "RESET?" || resetAt is not null || demoStats.SessionMark is not null)
                    throw new Exception("session panel: the first RESET click only arms the key");
                statsWin.ClickResetForTest();
                if (resetAt is null || demoStats.SessionMark != resetAt || !demoStats.SessionIsManual
                    || !statsWin.ClockForTest.StartsWith("0:00:0", StringComparison.Ordinal) || statsWin.ResetKeyForTest != "RESET")
                    throw new Exception($"session panel: the second RESET click starts a fresh session (clock {statsWin.ClockForTest})");
                // A.F.K. pauses the panel: the amber line shows, and your next cast takes it away again.
                string AfkTs(int sec) => DateTime.Now.AddSeconds(sec).ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture);
                demoStats.ProcessLine($"[{AfkTs(-2)}] You are now A.F.K. (Away From Keyboard).");
                statsWin.Refresh();
                if (!statsWin.PausedForTest.StartsWith("PAUSED · AFK since ", StringComparison.Ordinal))
                    throw new Exception("session panel: an A.F.K. line should show the paused note");
                demoStats.ProcessLine($"[{AfkTs(-1)}] You begin casting Spirit of Wolf.");
                statsWin.Refresh();
                if (statsWin.PausedForTest.Length > 0)
                    throw new Exception("session panel: your own cast should end the pause");
            }
            statsWin.Close();

            // Inventory window renders the ledger from a real-format dump —
            // and the empty-state instructions when no dump exists.
            string invDir = Path.Combine(Path.GetTempPath(), "eql_selftest_inv");
            Directory.CreateDirectory(invDir);
            File.WriteAllText(Path.Combine(invDir, "Testchar_paineel-Inventory.txt"),
                "Location\tName\tID\tCount\tSlots\r\nHead\tValorium Helmet +1\t4851\t1\t10\r\n");
            string hbPath = Path.Combine(Path.GetTempPath(), "eql_selftest_char_charms.json");
            try { File.Delete(hbPath); } catch { /* fresh */ }
            var hb = new CharmBook(null, hbPath);
            hb.Add(new CharmBook.Episode("a greater ice bones", "Beguile Undead", "Permafrost Caverns", DateTime.Now.AddMinutes(-10), DateTime.Now.AddMinutes(-4), "broke", 1240, 9, 212, 2, 44, "Beguile Undead", 380, 47));
            hb.AddAttempt(new CharmBook.Attempt("a greater ice bones", "Beguile Undead", "resisted", DateTime.Now.AddMinutes(-12), "Permafrost Caverns"));
            var invWin = new Views.InventoryWindow(invDir, "Testchar", "paineel", null, hb);
            invWin.Show();
            invWin.ShowTab("sheet"); // the sheet is the Character window's only tab now (3 Oct) — the rest is in Tools
            invWin.UpdateLayout();
            if (Views.InventoryWindow.HostedTabs is not ["sheet"]) throw new Exception("character: the Character window should host the sheet alone");
            invWin.Close();
            try { File.Delete(hbPath); } catch { /* temp */ }

            // The Loot window hosts the browser tabs of the same panel: the
            // ledger list, exaltations and the armor-set board (owns a
            // Valorium piece) must all render from the dump.
            var lootItems = new Views.LootWindow(new LootTracker(new ConfigService()),
                invDir, "Testchar", "paineel");
            lootItems.Show();
            foreach (var view in new[] { "items", "exalt", "sets" })
            {
                lootItems.ShowView(view);
                lootItems.UpdateLayout();
            }
            lootItems.Close();

            // Notable quests view renders inside the Quests window.
            {
                string qlPath2 = Path.Combine(Path.GetTempPath(), "eql_test_questlines_view.json");
                try { File.Delete(qlPath2); } catch { /* fresh */ }
                var qlv = new QuestLines(new ConfigService(), null, qlPath2);
                var skyLines = new Views.SkyWindow(new SkyQuests(new ConfigService(), new LootTracker(new ConfigService())), null, () => "SHD/SHM/NEC", qlv);
                skyLines.Show();
                skyLines.ShowPack("lines");
                skyLines.UpdateLayout();
                if (skyLines.Pack != "lines") throw new Exception("quest lines: pack did not switch");
                qlv.ProcessLine("[Tue Sep 01 22:40:00 2026] You have slain Brother Hayle!");
                skyLines.UpdateLayout();
                skyLines.ShowPack("sky");
                skyLines.Close();
                try { File.Delete(qlPath2); } catch { /* temp */ }
            }

            // DPS meter, SOLO, folded with a pet (8 Sep): the header keeps the
            // combined number and two total bars beneath it split you / pet.
            {
                var mp = new CombatParser { SelfName = "Thorrak", PetName = "Jobaner" };
                mp.ProcessLine("[Tue Sep 08 20:00:00 2026] Thorrak slashes a rat for 300 points of damage.");
                mp.ProcessLine("[Tue Sep 08 20:00:01 2026] Jobaner bites a rat for 100 points of damage.");
                mp.ProcessLine("[Tue Sep 08 20:00:02 2026] Thorrak slashes a rat for 300 points of damage.");
                var meter = new Views.MeterWindow(new ConfigService(), mp, new LootTracker(new ConfigService()), 1.0,
                    Array.Empty<string>(), false, false, soloMode: true);
                meter.Show();
                // Minimized (29 Dec): the title, the clock and the one total bar — everything else hidden, and back again.
                meter.SetMinimizedForTest(true);
                if (meter.RowsForTest.Count != 0 || meter.TakenShownForTest || meter.EnemiesShownForTest || !meter.HeaderBarShownForTest
                    || meter.SelfHeaderForTest != "Thorrak + pet | 350  (700)" || new Models.AppConfig().Overlay.MeterMinimized)
                    throw new Exception("meter minimized: only the header bar should show, got " + meter.SelfHeaderForTest + " with " + meter.RowsForTest.Count + " rows");
                meter.SetMinimizedForTest(false);
                if (meter.RowsForTest.Count == 0 || !meter.TakenShownForTest) throw new Exception("meter minimized: opening it again should bring the rows and damage taken back");
                var miniGroup = new Views.MeterWindow(new ConfigService(), mp, new LootTracker(new ConfigService()), 1.0, Array.Empty<string>(), false, false, soloMode: false, minimized: true);
                miniGroup.Show();
                if (!miniGroup.MinimizedForTest) throw new Exception("meter minimized: minimized: true should open it minimized");
                miniGroup.SetMinimizedForTest(true); // paints now, not on Loaded
                if (!miniGroup.MinimizedForTest || miniGroup.RowsForTest.Count != 1 || miniGroup.RowsForTest[0].Name != "#1 Thorrak" || miniGroup.HeaderBarShownForTest)
                    throw new Exception("meter minimized: GROUP should keep your own ranked row alone, got " + string.Join(", ", miniGroup.RowsForTest.Select(r => r.Name)));
                miniGroup.Close();
                // Folded by default (16 Oct) and remembered: the config says so, the window opens that way.
                if (!meter.SelfFoldedForTest || !new Models.AppConfig().Overlay.MeterSelfFolded) throw new Exception("meter: the split should open folded by default");
                var openMeter = new Views.MeterWindow(new ConfigService(), mp, new LootTracker(new ConfigService()), 1.0, Array.Empty<string>(), false, false, soloMode: true, selfFolded: false);
                if (openMeter.SelfFoldedForTest) throw new Exception("meter: selfFolded: false should open the split");
                openMeter.Close();
                meter.SetSelfExpandedForTest(false);
                var folded = meter.RowsForTest;
                if (folded.Count != 2 || folded[0].Name != "Thorrak" || folded[1].Name != "▶ Jobaner (pet)" || !folded[1].IsFold
                    || !folded[0].ValueText.Contains("86%") || !folded[1].ValueText.Contains("14%") || folded[0].IsFold
                    || Math.Abs(folded[0].Fraction - 6.0 / 7) > 0.01 || Math.Abs(folded[1].Fraction - 1.0 / 7) > 0.01) // shares of the header
                    throw new Exception("meter solo folded: expected [Thorrak, ▶ Jobaner (pet)] total bars, got "
                        + string.Join(" | ", folded.Select(r => $"{r.Name} {r.ValueText}")));
                // The pet's bar folds its split out even while your own stays folded (16 Oct).
                meter.SetPetExpandedForTest(true);
                var petOpen = meter.RowsForTest;
                if (petOpen.Count != 3 || petOpen[1].Name != "▼ Jobaner (pet)" || petOpen[2].Name != "bite" || !petOpen[2].ValueText.Contains("100%"))
                    throw new Exception("meter solo folded + pet open: expected [Thorrak, ▼ Jobaner (pet), bite], got "
                        + string.Join(" | ", petOpen.Select(r => $"{r.Name} {r.ValueText}")));
                meter.SetPetExpandedForTest(false);
                meter.SetSelfExpandedForTest(true);
                if (meter.RowsForTest.All(r => !r.IsFold)) throw new Exception("meter solo expanded: the pet fold row is gone");
                meter.Close();
            }

            // Two pets at once (27 Dec, the rig log's Cazel fight under the bifurcation invocation): the
            // warder and a summoned pet both answer the order, both count, each has its own bar and fold.
            {
                var tp = new CombatParser { SelfName = "Thorrak", PetName = "Lareker" };
                var binds = new List<string>();
                tp.PetDetected += n => binds.Add(n);
                tp.ProcessLine("[Sun Dec 27 01:28:21 2026] Thorrak`s warder told you, 'Attacking Cazel Master.'");
                tp.ProcessLine("[Sun Dec 27 01:28:21 2026] Jentik told you, 'Attacking Cazel Master.'");
                tp.ProcessLine("[Sun Dec 27 01:28:22 2026] You slash Cazel for 300 points of damage.");
                tp.ProcessLine("[Sun Dec 27 01:28:22 2026] Thorrak`s warder punches Cazel for 500 points of damage.");
                tp.ProcessLine("[Sun Dec 27 01:28:23 2026] Jentik punches Cazel for 120 points of damage.");
                tp.ProcessLine("[Sun Dec 27 01:28:23 2026] Jentik kicks Cazel for 80 points of damage.");
                tp.ProcessLine("[Sun Dec 27 01:28:24 2026] Cazel slashes Thorrak`s warder for 90 points of damage.");
                tp.ProcessLine("[Sun Dec 27 01:28:24 2026] Cazel slashes Jentik for 40 points of damage.");
                // They answer again, the other way round: nobody is "the newer pet".
                tp.ProcessLine("[Sun Dec 27 01:28:25 2026] Jentik says, 'As you wish, oh great one.'");
                tp.ProcessLine("[Sun Dec 27 01:28:25 2026] Thorrak`s warder says, 'As you wish, oh great one.'");
                tp.ProcessLine("[Sun Dec 27 01:28:26 2026] Jentik says, 'As you wish, oh great one.'");
                if (string.Join(";", binds) != "Thorrak`s warder;Jentik" || tp.PetName != "Jentik")
                    throw new Exception("two pets: each should bind once and the name stop flipping, got " + string.Join(";", binds) + " / " + tp.PetName);
                if (!tp.FightPets().SequenceEqual(new[] { "Thorrak`s warder", "Jentik" })
                    || tp.IncomingPetTotal != 130 || tp.IncomingByPet["Jentik"] != 40 || tp.IncomingByPet["Thorrak`s warder"] != 90)
                    throw new Exception("two pets: fight pets / incoming split wrong: " + string.Join(",", tp.FightPets()));
                var tm = new Views.MeterWindow(new ConfigService(), tp, new LootTracker(new ConfigService()), 1.0,
                    Array.Empty<string>(), false, false, soloMode: true);
                tm.Show();
                tm.SetSelfExpandedForTest(false);
                var two = tm.RowsForTest;
                if (!tm.SelfHeaderForTest.StartsWith("Thorrak + 2 pets | ") || !tm.SelfHeaderForTest.Contains("(1.000)") && !tm.SelfHeaderForTest.Contains("1,000") && !tm.SelfHeaderForTest.Contains("1.0K") && !tm.SelfHeaderForTest.Contains("1,0K")
                    || two.Count != 3 || two[0].Name != "▶ Thorrak`s warder (pet)" || two[1].Name != "Thorrak" || two[2].Name != "▶ Jentik (pet)"
                    || !two[0].ValueText.Contains("50%") || !two[1].ValueText.Contains("30%") || !two[2].ValueText.Contains("20%")
                    || two[0].FoldKey != "Thorrak`s warder" || two[2].FoldKey != "Jentik" || two[1].IsFold
                    || ReferenceEquals(two[0].Fill, two[2].Fill)
                    || Math.Abs(two[0].Fraction - 0.5) > 0.01 || Math.Abs(two[2].Fraction - 0.2) > 0.01)
                    throw new Exception("two pets folded: expected [warder 50%, Thorrak 30%, Jentik 20%] under 'Thorrak + 2 pets', got "
                        + tm.SelfHeaderForTest + " :: " + string.Join(" | ", two.Select(r => $"{r.Name} {r.ValueText}")));
                // One pet unfolds, the other stays shut.
                tm.SetPetExpandedForTest("Jentik", true);
                var one = tm.RowsForTest;
                if (one.Count != 5 || one[0].Name != "▶ Thorrak`s warder (pet)" || one[2].Name != "▼ Jentik (pet)" || one[3].Name != "punch" || one[4].Name != "kick"
                    || !one[3].ValueText.Contains("60%"))
                    throw new Exception("two pets, Jentik open: got " + string.Join(" | ", one.Select(r => $"{r.Name} {r.ValueText}")));
                tm.SetPetExpandedForTest(false);
                tm.SetSelfExpandedForTest(true);
                var open = tm.RowsForTest;
                if (open.Count(r => r.IsFold) != 2 || open[0].Name != "▶ Thorrak`s warder (pet)" || open[1].Name != "slash" || open[2].Name != "▶ Jentik (pet)")
                    throw new Exception("two pets unfolded: got " + string.Join(" | ", open.Select(r => $"{r.Name} {r.ValueText}")));
                if (!tm.IncomingPetForTest.StartsWith("2 pets | ") || !tm.IncomingPetForTest.Contains("130")
                    || !tm.IncomingPetForTest.Contains("Thorrak`s warder · 90") || !tm.IncomingPetForTest.Contains("Jentik · 40"))
                    throw new Exception("two pets: the damage-taken line should add both and split them on its mouse-over, got " + tm.IncomingPetForTest);
                tm.Close();
                // The kept fight names the bigger pet and lists both.
                tp.ProcessLine("[Sun Dec 27 01:29:26 2026] Cazel has been slain by Thorrak`s warder!");
                tp.ProcessLine("[Sun Dec 27 01:31:00 2026] You have entered Kaesora.");
            }

            // The Resists view renders inside Fight history.
            {
                string rbPath2 = Path.Combine(Path.GetTempPath(), "eql_test_resists_view.json");
                try { File.Delete(rbPath2); } catch { /* fresh */ }
                var rpv = new CombatParser { SelfName = "Thorrak" };
                var rbv = new ResistBook(new ConfigService(), rpv, rbPath2);
                rpv.ProcessLine("[Tue Sep 08 20:00:02 2026] A greater sphinx resisted your Envenomed Breath!");
                var hw = new Views.HistoryWindow(rpv, new ConfigService(), new LootTracker(new ConfigService()), null, rbv);
                hw.Show();
                hw.ShowView("resists");
                hw.UpdateLayout();
                hw.ShowView("fights");
                hw.Close();
                try { File.Delete(rbPath2); } catch { /* temp */ }
            }

            // The incoming-damage panel renders both states.
            {
                var iwv = new IncomingWatch();
                var win = new Views.IncomingWindow(iwv, () => "defensive", new ConfigService(), 1.0, 15) { Left = -9000, Top = -9000 };
                win.SetLocked(false);
                win.Show();
                win.Refresh();
                if (win.LastKind != "") throw new Exception("incoming panel: quiet state should carry no verdict");
                iwv.Add(DateTime.Now.AddSeconds(-2), 400, spell: true);
                iwv.Add(DateTime.Now.AddSeconds(-1), 100, spell: false);
                win.Refresh();
                if (win.LastKind != "switch") throw new Exception("incoming panel: spell-heavy in defensive should read switch, got " + win.LastKind);
                if (win.LastChip != "DEFENSIVE ▸ MAGE HUNTER") throw new Exception("incoming panel: the pill should name the stance to switch to, got " + win.LastChip);
                win.Close();
            }

            // The same chart as the DPS meter's cap (21 Sep): collapsed until
            // hosted, folded to its header while quiet, unfolds and reads the
            // verdict on the first hits, and comes off again.
            {
                var iwv = new IncomingWatch();
                var mp2 = new CombatParser { SelfName = "Thorrak" };
                var meter = new Views.MeterWindow(new ConfigService(), mp2, new LootTracker(new ConfigService()), 1.0,
                    Array.Empty<string>(), false, false, soloMode: true) { Left = -9000, Top = -9000 };
                meter.Show();
                if (meter.IncomingCapShown) throw new Exception("meter cap: shown before the chart was hosted");
                meter.SetIncoming(iwv, () => "defensive", 15, foldQuiet: true);
                if (!meter.IncomingCapShown) throw new Exception("meter cap: hosting should show the cap");
                if (meter.IncomingCapBodyShown) throw new Exception("meter cap: quiet should fold to the header");
                if (meter.IncomingCapKind != "") throw new Exception("meter cap: quiet state should carry no verdict");
                iwv.Add(DateTime.Now.AddSeconds(-2), 400, spell: true);
                iwv.Add(DateTime.Now.AddSeconds(-1), 100, spell: false);
                meter.SetIncoming(iwv, () => "defensive", 15, foldQuiet: true);
                if (!meter.IncomingCapBodyShown) throw new Exception("meter cap: hits should unfold the chart");
                if (meter.IncomingCapKind != "switch") throw new Exception("meter cap: spell-heavy in defensive should read switch, got " + meter.IncomingCapKind);
                if (meter.IncomingCapChip != "DEFENSIVE ▸ MAGE HUNTER") throw new Exception("meter cap: the pill should name the stance, got " + meter.IncomingCapChip);
                meter.SetIncoming(null, () => "defensive", 15, foldQuiet: true);
                if (meter.IncomingCapShown) throw new Exception("meter cap: un-hosting should collapse the cap");
                meter.Close();
            }

            // The toolbar in its card chrome (21 Sep): keys grow with labels, the
            // badges show counts, the log dot follows the status and the catch-up.
            {
                var cfgT = new ConfigService().LoadSettings();
                var vmT = new ViewModels.OverlayViewModel(new TriggerEngine(cfgT, new AlertService()), cfgT) { QuestBadge = 2 };
                var tb = new Views.ToolbarWindow(new ConfigService()) { DataContext = vmT, Left = -9000, Top = -9000 };
                tb.Show();
                tb.UpdateLayout();
                // Bindings and Style DataTriggers resolve on the dispatcher, which
                // the synchronous selftest never pumps — the toolbar:working and
                // toolbar:labels renders cover the badges, colours and key sizes.
                var vmL = new ViewModels.OverlayViewModel(new TriggerEngine(cfgT, new AlertService()), cfgT) { ToolbarLabels = true, Muted = true, Locked = true };
                var tbL = new Views.ToolbarWindow(new ConfigService()) { DataContext = vmL, Left = -9000, Top = -9000 };
                tbL.Show();
                tbL.Close();
                if (vmT.LogDot != "off") throw new Exception("toolbar: the log dot starts off, got " + vmT.LogDot);
                vmT.LogStatus = "Following eqlog_Thorrak_paineel.txt";
                if (vmT.LogDot != "on") throw new Exception("toolbar: following → the dot is on");
                vmT.Progress = new ReparseProgress("x", 1, 1, 1, 2, 10, Verb: "Catching up");
                if (vmT.LogDot != "catch") throw new Exception("toolbar: a catch-up → the dot is gold");
                vmT.Progress = null;
                if (vmT.LogDot != "on" || ViewModels.OverlayViewModel.BadgeText(120) != "99+") throw new Exception("toolbar: the dot returns to on; badges cap at 99+");
                tb.Close();
            }

            // The Races tab and the faction helper card (22 Sep).
            {
                var rb = RaceDemo(DateTime.Now.AddHours(-2));
                var inv = new Views.InventoryWindow(Path.Combine(Path.GetTempPath(), "eql_selftest_inv"), "Testchar", "paineel", null, null, rb) { Left = -9000, Top = -9000 };
                inv.Show();
                inv.ShowTab("races");
                if (inv.RaceRowsForTest != 6) throw new Exception("races tab: six badges expected, got " + inv.RaceRowsForTest);
                if (inv.RacesTabForTest.BadgeOrderForTest[0] is not ("Barbarian" or "Half Elf" or "Ogre")) throw new Exception("races tab: done races lead");
                inv.Close();
                rb.SetTracked("Human (Qeynos)", true);
                var fw = new Views.FactionHelperWindow(rb, new ConfigService(), 1.0) { Left = -9000, Top = -9000 };
                fw.Show();
                fw.Refresh();
                if (!fw.LineTexts.Contains("FACTION · HUMAN (QEYNOS)") || !fw.LineTexts.Contains("Corrupt Qeynos Guard")) throw new Exception("faction card: between hits it shows the tracked race's open factions");
                fw.ShowDemo("hit", "Human (Qeynos)", "Guards of Qeynos", 5, "a gnoll elite");
                if (!fw.LineTexts.Contains("Guards of Qeynos") || !fw.LineTexts.Contains("+5")) throw new Exception("faction card: names the faction and the hit");
                fw.Close();
            }

            // The tradeskill helper card renders the step and the ladder (21 Sep).
            {
                var tsd = new TradeskillData();
                var tsw = new TradeskillWatch(tsd, null);
                tsw.SetValue("Brewing", 87);
                tsw.StartSession("Brewing");
                var tsWin = new Views.TradeskillWindow(tsw, new ConfigService(), 1.0, ladder: false, bagCounts: false) { Left = -9000, Top = -9000 };
                tsWin.Show();
                tsWin.Refresh();
                if (tsWin.LastStep != "Skull Ale") throw new Exception("tradeskill card: Brewing 87 should sit on Skull Ale, got " + tsWin.LastStep);
                if (tsWin.ShowsLadder) throw new Exception("tradeskill card: opens on the step view");
                tsWin.ApplySettings(1.0, ladder: true, bagCounts: false);
                if (!tsWin.LineTexts.Contains("FARM 1") || !tsWin.LineTexts.Contains("ALL BOUGHT")) throw new Exception("tradeskill card: the ladder carries the sourcing tags");
                // A header click landing on a text Run (the "/250") must not crash the drag hit-test (owner, 21 Sep).
                var run = new System.Windows.Documents.Run("x");
                var tbHost = new TextBlock(); tbHost.Inlines.Add(run);
                var btnHost = new Button { Content = tbHost };
                if (Views.TradeskillWindow.FindAncestorButton(run) != btnHost) throw new Exception("tradeskill card: a Run inside a button should find its button");
                if (Views.TradeskillWindow.FindAncestorButton(new System.Windows.Documents.Run("loose")) is not null) throw new Exception("tradeskill card: a loose Run has no button");
                tsWin.Close();
            }

            // The crowd-control panels render the demo state.
            {
                var ccv = new CrowdControl(null, null);
                ccv.SeedDemo(DateTime.Now, broke: true);
                var cw = new Views.CharmWindow(ccv, new ConfigService(), 1.0) { Left = -9000, Top = -9000 };
                cw.SetLocked(false); cw.Show(); cw.Refresh();
                if (cw.LastState != "broke") throw new Exception("charm card: the demo should read broke, got " + cw.LastState);
                cw.Close();
                var mw = new Views.MezWindow(ccv, new ConfigService(), 1.0) { Left = -9000, Top = -9000 };
                mw.SetLocked(false); mw.Show(); mw.Refresh();
                if (mw.Rows.Count != 4 || !mw.Rows[0].Broke) throw new Exception("mez panel: the demo should list four rows, the broken one first");
                mw.Close();
            }

            // The con card renders verdicts and the honest empty line.
            {
                var cc = new Views.ConCardWindow { Left = -9000, Top = -9000 };
                cc.Show("a greater sphinx", 52, 21, new[]
                {
                    new ResistBook.Verdict("a greater sphinx", "Envenomed Breath", "poison", 0.62, 21, "immune"),
                    new ResistBook.Verdict("a greater sphinx", "Ignite", "fire", 0.35, 8, "resistant"),
                });
                cc.UpdateLayout();
                if (cc.RowCount != 2 || cc.Mob != "a greater sphinx") throw new Exception("con card: expected 2 verdict rows");
                cc.Show("a rat", 1, 6, Array.Empty<ResistBook.Verdict>());
                if (cc.RowCount != 0) throw new Exception("con card: the empty state renders no verdict rows");
                cc.Close();
            }

            // The inventory dump card (31 Dec): which storages the dump just written holds, with counts and last captures.
            {
                string TBc = ((char)9).ToString();
                string Rw(params string[] c) => string.Join(TBc, c);
                var dcDump = InventoryStore.Parse(string.Join("\r\n", new[]
                {
                    Rw("Location", "Name", "ID", "Count", "Slots"),
                    Rw("Charm", "Empty", "0", "0", "0"),
                    Rw("Primary", "Jagged Blade of War", "10908", "1", "3"),
                    Rw("General 1", "Backpack", "17005", "1", "8"),
                    Rw("General 1-Slot1", "Ghoulbane", "5403", "1", "0"),
                    Rw("General 1-Slot2", "Empty", "0", "0", "0"),
                    Rw("Bank1", "Cell Key", "20511", "1", "0"),
                }));
                var dcSeen = new Dictionary<string, DateTime> { ["depot"] = new DateTime(2026, 12, 27, 21, 10, 0), ["bank"] = new DateTime(2026, 12, 1) };
                var dc = InventoryStore.CardOf(dcDump, "Thorrak", new DateTime(2026, 12, 31, 16, 42, 0), dcSeen);
                if (dc.Rows.Count != 7 || dc.Rows.Single(r => r.Label == "Worn") is not { In: true, Items: 1 } || dc.Rows.Single(r => r.Label == "Bags") is not { In: true, Items: 2 }
                    || dc.Rows.Single(r => r.Label == "Bank") is not { In: true, Items: 1, LastSeen: null }
                    || dc.Rows.Single(r => r.Label == "Depot") is not { In: false, Items: 0, LastSeen: { } }
                    || dc.Rows.Single(r => r.Label == "Dragon's Hoard") is not { In: false, LastSeen: null })
                    throw new Exception("dump card: worn 1, bags 2 (the bag and the blade in it, never an Empty slot), bank 1; the depot missing with its last capture, the hoard never seen — got "
                        + string.Join(" · ", dc.Rows.Select(r => $"{r.Label} {r.In} {r.Items} {r.LastSeen:d MMM}")));
                var dcWin = new Views.DumpCardWindow { Left = -9000, Top = -9000 };
                dcWin.Show(dc);
                dcWin.UpdateLayout();
                var dcLines = dcWin.LinesForTest;
                dcWin.Close();
                if (dcLines[0] != "3 of 7 storages updated|4 items" || !dcLines.Contains("✓ Bags|2 items") || !dcLines.Contains("✗ Depot|not in this dump · last seen 27 Dec, 21:10")
                    || !dcLines.Contains("✗ Dragon's Hoard|not in this dump · never seen") || !dcLines[^1].Contains("/outputfile inventory", StringComparison.Ordinal))
                    throw new Exception("dump card: the painted lines — got " + string.Join(" ¦ ", dcLines));
                var dcFull = new Views.DumpCardWindow { Left = -9000, Top = -9000 };
                dcFull.Show(EQLOverlay.MainWindow.DumpCardDemo(full: true));
                var fullLines = dcFull.LinesForTest.ToList();
                dcFull.Close();
                if (fullLines[0] != "7 of 7 storages updated|655 items" || !fullLines[^1].StartsWith("A full dump", StringComparison.Ordinal))
                    throw new Exception("dump card: a full dump says so — got " + string.Join(" ¦ ", fullLines));
            }

            // The Dungeon Crawl reward card (28 Dec): the chest by what became of it; a long sold list folds.
            {
                var crawlCard = new Views.DungeonCrawlWindow { Left = -9000, Top = -9000 };
                crawlCard.Show(CrawlDemo(big: false));
                crawlCard.UpdateLayout();
                string[] wantSmall =
                {
                    "UPGRADED|1 item", "Cracked Femur +4 → Cracked Femur +9",
                    "MOTES & CURRENCY|6 pieces", "4× Fragment of Major Potential [FRAGMENT]", "2× Mote of Lesser Potential",
                    "KEPT|to your bags", "2× Bone Chips",
                    "TRADESKILL DEPOT|2 items", "1× Iron Oxide", "1× Spiderling Silk",
                    "SOLD|3 items · 6c", "Spiderling Legs 6c · Control Circlet +4 free · Frayed Silk Slippers +4 free",
                };
                if (!crawlCard.LinesForTest.SequenceEqual(wantSmall) || !crawlCard.FactsForTest.SequenceEqual(new[] { "REWARD XP", "INSTANCE CHARGE REFUNDED" })
                    || crawlCard.SubForTest != "The City of Guk 4 (Refined) · 21:05 · 14 items from the Reward Chest")
                    throw new Exception("crawl card: the owner's chest must read as the mock: " + crawlCard.SubForTest + " / " + string.Join(" | ", crawlCard.LinesForTest));
                crawlCard.Show(CrawlDemo(big: true));
                var bigLines = crawlCard.LinesForTest.ToList();
                if (!bigLines.Contains("SOLD|24 items · 25p 4g 4s 6c") || !bigLines.Contains("Fine Steel Two Handed Sword +4 ×2 10p") || bigLines[^1] != "▸ 8 more for 8g 3c"
                    || bigLines.Contains("UPGRADED|1 item") || !crawlCard.FactsForTest.SequenceEqual(new[] { "REWARD XP", "NO REFUND — OPPONENTS TOO LOW" }))
                    throw new Exception("crawl card: a big chest shows its five best sales and folds the rest: " + string.Join(" | ", bigLines));
                crawlCard.OpenSold();
                if (crawlCard.LinesForTest.Count != bigLines.Count + 7 || crawlCard.LinesForTest.Any(l => l.StartsWith("▸", StringComparison.Ordinal)))
                    throw new Exception("crawl card: the fold line opens every sale: " + string.Join(" | ", crawlCard.LinesForTest));
                crawlCard.Close();
            }

            // The level-up card renders and reports its rows.
            {
                var libC = new SpellLibrary(new ConfigService());
                var card = new Views.LevelUpWindow { Left = -9000, Top = -9000 };
                card.Show(46, new[] { "SHD", "SHM", "NEC" }, libC.UnlocksAt(46, new[] { "SHD", "SHM", "NEC" }));
                card.UpdateLayout();
                if (card.RowCount != 7) throw new Exception($"level-up card: expected 7 rows, got {card.RowCount}");
                card.Show(15, new[] { "DRU", "BRD", "WIZ" }, libC.UnlocksAt(15, new[] { "DRU", "BRD", "WIZ" }));
                if (!card.KindTexts.Contains("DIRECT DAMAGE") || !card.KindTexts.Contains("MEZ") || card.KindTexts.Contains("DEBUFF"))
                    throw new Exception("level-up card: level 15 DRU/BRD/WIZ must read DIRECT DAMAGE / MEZ, not DEBUFF: " + string.Join(",", card.KindTexts));
                card.Show(46, Array.Empty<string>(), Array.Empty<(SpellLibrary.Spell, string)>());
                if (card.RowCount != 0) throw new Exception("level-up card: the empty state must render zero rows");
                // The rank rule (27 Dec): a spell's rank lowers its level, one every two ranks.
                var shm = new[] { "SHM" };
                var reach55 = libC.ReachAt(55, shm);
                if (!reach55.Select(r => (r.Level, r.Rank)).SequenceEqual(new[] { (56, 2), (57, 4), (58, 6), (59, 8), (60, 10) })
                    || !reach55[^1].Spells.Any(u => u.Spell.Name == "Torpor"))
                    throw new Exception("level-up card: at 55 the next five book levels are within reach at ranks II · IV · VI · VIII · X, Torpor at X");
                if (libC.ReachAt(58, shm).Any(r => r.Level > 60) || libC.ReachAt(58, shm).Count > 2 || libC.ReachAt(60, shm).Count != 0)
                    throw new Exception("level-up card: reach never passes the spell cap of 60");
                card.Show(55, shm, libC.UnlocksAt(55, shm), reach55);
                if (card.ReachTexts.Count != 5 || !card.ReachTexts[0].StartsWith("RANK II · 56 · ", StringComparison.Ordinal)
                    || !card.ReachTexts[4].StartsWith("RANK X · 60 · ", StringComparison.Ordinal) || !card.ReachTexts[4].Contains("Torpor (SHM)", StringComparison.Ordinal))
                    throw new Exception("level-up card: the reach lines read RANK II · 56 … RANK X · 60 with Torpor: " + string.Join(" | ", card.ReachTexts));
                card.Show(55, Array.Empty<string>(), libC.UnlocksAt(55, Array.Empty<string>()), libC.ReachAt(55, Array.Empty<string>()));
                if (card.ReachTexts.Count != 0) throw new Exception("level-up card: no reach section while the combo is unknown");
                card.Close();
            }

            // Pin above game (7 Sep): the title-row pin flips Topmost and
            // BringToFront's bump must not knock it off again.
            var pinHost = new Window { Width = 300, Height = 200, ShowInTaskbar = false, ShowActivated = false };
            int pinSaves = 0;
            var pin = new PagePin(pinHost, () => pinSaves++);
            if (pin.IsPinned || pinHost.Topmost) throw new Exception("pin: a fresh window is unpinned");
            pin.Toggle();
            if (!pin.IsPinned || !pinHost.Topmost || pinSaves != 1) throw new Exception("pin: toggle on");
            pin.Toggle();
            if (pin.IsPinned || pinHost.Topmost || pinSaves != 2) throw new Exception("pin: toggle off");
            pinHost.Close();
            // A bounds file written before the pin existed reads as unpinned;
            // one written since carries it.
            var oldBounds = System.Text.Json.JsonSerializer.Deserialize<ConfigService.DialogBounds>(
                "{\"Left\":10,\"Top\":20,\"Width\":800,\"Height\":600,\"Maximized\":false}");
            if (oldBounds is null || oldBounds.Pinned) throw new Exception("pin: legacy bounds read pinned");
            var newBounds = System.Text.Json.JsonSerializer.Deserialize<ConfigService.DialogBounds>(
                System.Text.Json.JsonSerializer.Serialize(oldBounds with { Pinned = true }));
            if (newBounds is null || !newBounds.Pinned) throw new Exception("pin: pinned bounds lost the pin");

            // The Sky helper panel renders its line list (temp progress file).
            string helperProg = Path.Combine(Path.GetTempPath(), "eql_test_helper_prog.json");
            try { File.Delete(helperProg); } catch { /* fresh */ }
            var helperSky = new SkyQuests(new ConfigService(), new LootTracker(new ConfigService()), helperProg);
            helperSky.SetTracked(helperSky.Quests[0], true);
            var helperWin = new Views.SkyHelperWindow(
                new SkyHelper(helperSky), helperSky, new ConfigService(), 1.0);
            helperWin.Show();
            helperWin.UpdateLayout();
            // No standing hunt list any more: a tracked quest alone says nothing, a sighted dropper opens the card.
            if (helperWin.LineTexts.Count != 0)
                throw new Exception("quest droppers panel: a tracked quest still draws a standing list");
            helperWin.SightForTest(helperSky.Quests.SelectMany(q => q.Items).First(i => i.Mobs.Count > 0).Mobs[0]);
            if (!helperWin.LineTexts.Contains("IN FRONT OF YOU"))
                throw new Exception("quest droppers panel: a sighted dropper opens no card");
            helperWin.Close();

            // A ★-tracked class quest gets two cards of its own: PREFARM (only what is left) and PROGRESS.
            {
                var tw = TrackedDemo();
                tw.Show();
                tw.UpdateLayout();
                var ct = tw.CardTexts;
                if (!ct.Contains("PREFARM Shadow Knight Epic") || !ct.Contains("PROGRESS Shadow Knight Epic") || !ct.Contains("UP NEXT") || !ct.Contains("YOU ARE HERE"))
                    throw new Exception("tracked cards: a tracked epic shows no PREFARM + PROGRESS card, or no zone marked as yours: " + string.Join(" | ", ct));
                if (ct.Any(t => t == "Drake Spine") || !ct.Any(t => t.Contains(" to get in ")) || tw.LineTexts.Any(t => t.Contains("Shadow Knight Epic")))
                    throw new Exception("tracked cards: a spent item is listed, the count is missing, or the cards panel lists droppers: " + string.Join(" | ", ct));
                tw.Close();
                // The droppers panel is its own window: no list, no tracked card — only the mob in front of you.
                // Gathered ahead: a farm step whose drop is in hand is skipped by UP NEXT, a hand-in never is.
                {
                    string gPath = Path.Combine(Path.GetTempPath(), "eql_test_gathered.json");
                    try { File.Delete(gPath); } catch { /* fresh */ }
                    var gl = new QuestLines(new ConfigService(), null, gPath);
                    var gq = gl.Quests.First(q => q.Key == "epic-mag");
                    bool GDone(QuestLines.Step s) => gl.IsDone(gq, s);
                    var gItems = QuestPrefarm.Items(gq, GDone);
                    var page = gItems.First(i => i.Name.Contains("pg. 1"));
                    var gRows = new List<InventoryStore.CarryRow> { new(page.Name, "", "General 6-Slot1", 1, "bag", 0) };
                    var got = QuestPrefarm.Gathered(gq, QuestPrefarm.Check(gq, gItems, gRows, GDone), GDone);
                    if (got.Count != 1 || !got.Single().Loot.Contains(page.Name) || got.Any(s => s.Handin.Count > 0))
                        throw new Exception("gathered ahead: a held page does not mark its one farm step: " + string.Join(" | ", got.Select(s => s.Title)));
                    if (QuestPrefarm.Gathered(gq, QuestPrefarm.Check(gq, gItems, new List<InventoryStore.CarryRow>(), GDone), GDone).Count != 0)
                        throw new Exception("gathered ahead: an empty inventory marks a step");
                    // the two Temple of Solusek Ro sub-quests are steps of their own, and their parts are prefarm rows
                    var vira = gq.Steps.Where(s => s.Npc == "Vira" && s.Handin.Count == 4).ToList();
                    if (vira.Count != 2 || vira.Any(s => s.Kind != "handin")
                        || !vira.Any(s => s.Get.Contains("Shovel of Ponz")) || !vira.Any(s => s.Get.Contains("Broom of Trilon")))
                        throw new Exception("magician epic: Vira's two hand-ins are missing");
                    foreach (string part in new[] { "A Shovel", "Gargoyle Eye", "Hill Giant Toes", "Ruby", "A Broom", "Griffon Feathers", "Cyclops Toes", "Star Ruby" })
                        if (!gItems.Any(i => i.Name == part)) throw new Exception("magician epic: no prefarm row for " + part);
                    if (gItems.Any(i => i.Name == "Shovel of Ponz" || i.Name == "Broom of Trilon"))
                        throw new Exception("magician epic: Vira's rewards read as prefarm rows");
                    // the owner's hand-in of 2 Jan, as the game printed it: the NPC is "Jahsohn Ak`sot" — and a name
                    // written without the apostrophe is the same taker
                    string JL(int sec, string body) => $"[{new DateTime(2027, 1, 2, 15, 47, 0).AddSeconds(sec).ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)}] {body}";
                    foreach (int pg in new[] { 3, 1, 2 }) gl.ProcessLine(JL(pg, $"You offered 1 Torn Page of Magi`kot pg. {pg} to Jahsohn Ak`sot."));
                    gl.ProcessLine(JL(4, "You complete the trade with Jahsohn Ak`sot."));
                    var wordsStep = gq.Steps.First(s => s.Id == "words");
                    if (!gl.IsDone(gq, wordsStep) || !gl.Started(gq) || gq.Steps.Where(s => s.Part == wordsStep.Part).Any(s => !gl.IsDone(gq, s)))
                        throw new Exception("magician epic: the three pages handed to Jahsohn Ak`sot do not prove the hand-in and its page steps");
                    if (QuestLines.Who("Jahsohn Aksot") != QuestLines.Who("Jahsohn Ak`sot") || QuestLines.Who("*Sir Lucan D'Lere") != QuestLines.Who("Sir Lucan D`Lere"))
                        throw new Exception("quest names: an apostrophe the wiki left out makes another NPC");
                    // and the next hand-in, as the game printed it at 16:09 the same day
                    gl.ProcessLine(JL(1317, "You offered 1 Words of Magi`kot to Rykas."));
                    gl.ProcessLine(JL(1319, "You offered 1 Words of Mastery to Rykas."));
                    gl.ProcessLine(JL(1321, "You offered 1 Power of the Elements to Rykas."));
                    gl.ProcessLine(JL(1322, "You complete the trade with Rykas."));
                    if (!gl.IsDone(gq, gq.Steps.First(s => s.Id == "orb-power")))
                        throw new Exception("magician epic: the two Words and the Power of the Elements handed to Rykas do not prove the hand-in: "
                            + string.Join(" | ", gl.PartialOf(gq, gq.Steps.First(s => s.Id == "orb-power"))));
                }
                var th = TrackedDemo(cards: false);
                th.Show();
                th.UpdateLayout();
                if (th.LineTexts.Count > 0 || th.CardTexts.Count > 0)
                    throw new Exception("tracked cards: the droppers panel lists a tracked epic, or draws cards: " + string.Join(" | ", th.LineTexts));
                th.SightForTest("Cazic-Thule");
                if (!th.LineTexts.Contains("IN FRONT OF YOU") || !th.LineTexts.Any(t => t.Contains("Shadow Knight Epic")))
                    throw new Exception("tracked cards: an epic's dropper in front of you opens no card: " + string.Join(" | ", th.LineTexts));
                th.Close();
                if (!new Models.AppConfig().Overlay.TrackedCardsVisible)
                    throw new Exception("tracked cards: the panel is off by default");
                var td = TrackedDemo(allInHand: true);
                td.Show();
                td.UpdateLayout();
                // UP NEXT is the hand-in to Duriek: its items are listed, the ones in hand ticked
                if (!td.CardTexts.Any(t => t.StartsWith("✓ ", StringComparison.Ordinal)) || td.CardTexts.Count(t => t.StartsWith("✓ ", StringComparison.Ordinal) || t.StartsWith("☐ ", StringComparison.Ordinal)) < 2)
                    throw new Exception("tracked cards: UP NEXT does not list what the hand-in takes: " + string.Join(" | ", td.CardTexts));
                if (!td.CardTexts.Any(t => t.EndsWith("of them counted from what you hold")))
                    throw new Exception("tracked cards: everything in hand, yet PROGRESS names nothing gathered ahead: " + string.Join(" | ", td.CardTexts));
                if (!td.CardTexts.Contains("Everything in hand · nothing left to gather") || td.CardTexts.Contains("YOU ARE HERE"))
                    throw new Exception("tracked cards: everything in hand is not one line: " + string.Join(" | ", td.CardTexts));
                td.Close();
                if (Views.SkyHelperWindow.ZoneHead("The Hole, the city bank") != "Hole" || Views.SkyHelperWindow.ZoneHead("The Plane of Hate - Solo 4 (Refined)") != "Plane of Hate")
                    throw new Exception("tracked cards: a zone's tail or article is not folded away");
            }

            // Fight History embeds the timeline view — constructing it proves
            // the UserControl resolves its theme resources on its own (a
            // parse-time StaticResource crash once hid exactly here).
            var histWin = new Views.HistoryWindow(cp, cs, new LootTracker(cs));
            histWin.Show();
            histWin.UpdateLayout();
            histWin.Close();

            // The cursor ring follows the mouse — construction + one frame.
            var ring = new Views.CursorRingWindow();
            ring.Show();
            ring.UpdateLayout();
            ring.Close();

            // The mote ticker's stint ends the moment you zone (16 Sep): a tier
            // 4 stint must not keep showing in tier 3 before the first drop there.
            {
                var t0 = DateTime.Now;
                var motes = new List<LootTracker.LootEntry>
                {
                    new(t0.AddMinutes(-2), "Mote of Major Potential", "a scorn banshee", "The Plane of Hate - Solo 4 (Refined)", LootTracker.LootKind.Kept),
                    new(t0.AddMinutes(-9), "Mote of Potential", "a scorn banshee", "The Plane of Hate - Solo 4 (Refined)", LootTracker.LootKind.Kept),
                    new(t0.AddMinutes(-40), "Mote of Potential", "a scorn banshee", "The Plane of Hate - Solo 4 (Refined)", LootTracker.LootKind.Kept),
                };
                var same = Views.MoteTickerWindow.LiveStint(motes, "The Plane of Hate - Solo 4 (Refined)", t0);
                var moved = Views.MoteTickerWindow.LiveStint(motes, "The Plane of Hate - Solo 3 (Ascended)", t0);
                var unknown = Views.MoteTickerWindow.LiveStint(motes, "", t0);
                if (same is not { ByGrade: var bg } || bg.Sum() != 2 || same.Value.Zone != "The Plane of Hate - Solo 4 (Refined)")
                    throw new Exception("mote ticker: the same-zone stint should chain the two recent motes and stop at the 31-minute gap");
                if (moved is not null) throw new Exception("mote ticker: zoning to another tier must end the stint");
                if (unknown is null) throw new Exception("mote ticker: an unknown current zone (fresh start) keeps the stint");
            }

            // The mote ticker builds and stays hidden with no live stint.
            var ticker = new Views.MoteTickerWindow(new LootTracker(cs), cs, 1.0);
            ticker.Show();
            ticker.UpdateLayout();
            ticker.Close();
            try { File.Delete(helperProg); } catch { /* temp */ }

            // The Sheet tab renders the doll + detail pane from a real-format
            // dump (worn item with a socket) inside the same window.
            File.WriteAllText(Path.Combine(invDir, "Sheetchar_paineel-Inventory.txt"),
                "Location\tName\tID\tCount\tSlots\r\n"
                + "Head\tWicked Sallet +5\t4301\t1\t10\r\n"
                + "Head-Slot7\tWicked Sallet (Exaltation)\t4301\t1\t10\r\n"
                + "Primary\tThe Baron's Blade +5\t5407\t1\t10\r\n"
                + "Ear\tEmpty\t0\t0\t0\r\n");
            var sheetWin = new Views.InventoryWindow(invDir, "Sheetchar", "paineel");
            sheetWin.Show();
            sheetWin.ShowTab("sheet"); // instantiate the doll + pane
            sheetWin.UpdateLayout();
            sheetWin.Close();
            var invEmpty = new Views.InventoryWindow(Path.Combine(invDir, "no_such_dir"), "X", "y");
            invEmpty.Show();
            invEmpty.ShowTab("sheet"); // the empty state must hold on every tab
            invEmpty.Close();

            // Segmented control (7 Sep): a click moves the pick and fires once;
            // Select() moves it silently; the thumb lands on the picked cell.
            var seg = new Segmented(new[]
            {
                new Segmented.Option("a", "This week"),
                new Segmented.Option("b", "All time"),
            }, "a");
            var segHost = new Window { Content = seg, Width = 300, Height = 100, Left = -9000, Top = -9000, ShowInTaskbar = false, ShowActivated = false };
            segHost.Show();
            segHost.UpdateLayout();
            int fired = 0;
            seg.Changed += _ => fired++;
            seg.Select("b");
            if (seg.Selected != "b" || fired != 0) throw new Exception("segmented: Select must be silent");
            seg.Select("a");
            segHost.UpdateLayout();
            segHost.Close();

            // Cursor ring card (7 Sep): settings reach the ring window in place.
            var ringDefaults = new Models.AppConfig().Overlay;
            if (ringDefaults.CursorRingSize != 44 || ringDefaults.CursorRingThickness != 3 || ringDefaults.CursorRingColor != "#E8C15A")
                throw new Exception("ring: defaults drifted");
            var ringWin = new CursorRingWindow();
            ringWin.ApplySettings(60, 4, "#4FD1FF", null);
            if (ringWin.RingSize != 60 || ringWin.RingThickness != 4 || ringWin.RingColor.B != 0xFF || ringWin.RingColor.R != 0x4F)
                throw new Exception("ring: ApplySettings did not reach the ellipses");
            if (ringWin.Width <= 60 + 8) throw new Exception("ring: the window must have room for the halo");
            ringWin.ApplySettings(30, 2, "not a color", null); // junk color falls back to gold, never throws
            if (ringWin.RingColor.R != 0xE8) throw new Exception("ring: junk color should fall back to gold");
            ringWin.Close();
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "eql_selftest.txt"), "OK");
            Environment.ExitCode = 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "eql_selftest.txt"), "FAIL\n" + ex);
            Environment.ExitCode = 1;
        }
        finally
        {
            Shutdown();
        }
    }

    private void RunEngineSelfTest()
    {
        var report = new System.Text.StringBuilder();
        int failures = 0;
        void Check(string label, bool ok)
        {
            report.AppendLine($"{(ok ? "PASS" : "FAIL")}  {label}");
            if (!ok) failures++;
        }

        try
        {
            string now = DateTime.Now.ToString("ddd MMM dd HH:mm:ss yyyy",
                System.Globalization.CultureInfo.InvariantCulture);

            var cfg = new Models.AppConfig();
            cfg.Triggers.Add(new Models.TriggerDefinition
            {
                Id = "sow", Name = "Spirit of Wolf", Category = "Buffs",
                StartPattern = @"You feel the spirit of wolf enter you\.",
                EndPattern = @"Your Spirit of Wolf spell has worn off\.",
                DurationSeconds = 1800,
            });
            cfg.Triggers.Add(new Models.TriggerDefinition
            {
                Id = "hot", Name = "HoT", Category = "HoTs",
                StartPattern = @"(?<target>\w+) begins to regenerate\.",
                DurationSeconds = 60,
            });
            foreach (var t in cfg.Triggers) ConfigService.CompileOne(t);

            var engine = new TriggerEngine(cfg, new AlertService());

            engine.ProcessLine($"[{now}] You feel the spirit of wolf enter you.");
            Check("SoW land -> 1 bar", engine.Bars.Count == 1);
            Check("SoW bar name", engine.Bars.Count == 1 && engine.Bars[0].Name == "Spirit of Wolf");
            Check("SoW remaining ~1800", engine.Bars.Count == 1 && engine.Bars[0].RemainingSeconds > 1700);

            engine.ProcessLine($"[{now}] Your Spirit of Wolf spell has worn off.");
            Check("SoW worn off -> 0 bars", engine.Bars.Count == 0);

            // ---- pet buffs: third-person landings gated to YOUR pet, anchored
            // to your begin-cast or the pet's own; the anonymous wear-off obeys
            // self-first then oldest; your death spares them, the pet's doesn't.
            var alacSpell = new SpellLibrary.Spell
            {
                Name = "Alacrity", Bucket = "Buff",
                CastOnYou = "You feel much faster.",
                CastOnOther = "Someone feels much faster.",
                WearsOff = "You feel yourself slow down.",
                DurationSec = 900,
            };
            var vortexSpell = new SpellLibrary.Spell
            {
                Name = "Shadow Vortex", Bucket = "Buff",
                CastOnOther = "Someone is protected by a vortex of shadows.",
                WearsOff = "The vortex of shadows fades.",
                DurationSec = 90,
            };
            // The scrape's placeholder subject varies — Spirit of the Puma
            // says "Target growls…" (the bug Johan caught 1 Sep 2026).
            var pumaSpell = new SpellLibrary.Spell
            {
                Name = "Spirit of the Puma", Bucket = "Buff",
                CastOnYou = "You begin to snarl as your features become feline.",
                CastOnOther = "Target growls with the spirit of the puma.",
                WearsOff = "The spirit of the puma departs.",
                DurationSec = 0,
            };
            var petAlac = SpellLibrary.PetBarTrigger(alacSpell, spokenWarning: true);
            var petVortex = SpellLibrary.PetBarTrigger(vortexSpell, spokenWarning: false);
            var petPuma = SpellLibrary.PetBarTrigger(pumaSpell, spokenWarning: false);
            Check("pet trigger: generated with OnPet, Pet category and the pet phrase",
                petAlac is { OnPet: true, Category: "Pet" }
                && petAlac.Alert?.Speak == "Your pet's Alacrity is about to fall");
            Check("pet trigger: every pet bar fades on the NAMED pet wear-off line",
                petAlac!.EndPattern == @"^Your pet's Alacrity(?: [IVX]{1,7})? spell has worn off\."
                && petVortex!.EndPattern is not null);
            Check("pet trigger: a 'Target …' scrape placeholder works too (Spirit of the Puma)",
                petPuma is not null
                && petPuma.StartRegex!.IsMatch("Vekn growls with the spirit of the puma."));

            var pcfg = new Models.AppConfig();
            pcfg.Triggers.Add(petAlac);
            pcfg.Triggers.Add(petVortex!);
            pcfg.Triggers.Add(new Models.TriggerDefinition
            {
                Id = "selfvortex", Name = "Shadow Vortex", Category = "Buffs",
                StartPattern = @"You are protected by a vortex of shadows\.",
                EndPattern = @"The\ vortex\ of\ shadows\ fades\.",
                DurationSeconds = 90,
            });
            foreach (var t in pcfg.Triggers) ConfigService.CompileOne(t);
            var pe = new TriggerEngine(pcfg, new AlertService());
            pe.IsPetName = n => n is "Lonaner" or "Kibarn";

            pe.ProcessLine($"[{now}] Lonaner feels much faster.");
            Check("pet buff: an unanchored landing starts nothing", pe.Bars.Count == 0);
            pe.ProcessLine($"[{now}] You begin casting Alacrity.");
            pe.ProcessLine($"[{now}] Caladar feels much faster.");
            Check("pet buff: a groupmate's pet landing starts nothing", pe.Bars.Count == 0);
            pe.ProcessLine($"[{now}] Lonaner feels much faster.");
            Check("pet buff: your cast + the pet's landing = a named bar",
                pe.Bars.Count == 1 && pe.Bars[0].Name == "Alacrity — Lonaner"
                && pe.Bars[0].Category == "Pet");
            pe.ProcessLine($"[{now}] Lonaner begins casting Shadow Vortex.");
            pe.ProcessLine($"[{now}] Lonaner is protected by a vortex of shadows.");
            Check("pet buff: the pet's own cast anchors its self-buff",
                pe.Bars.Any(b => b.Name == "Shadow Vortex — Lonaner"));
            pe.ProcessLine($"[{now}] You are protected by a vortex of shadows.");
            Check("pet buff: your own vortex bar runs beside the pet's",
                pe.Bars.Count(b => b.Name.StartsWith("Shadow Vortex", StringComparison.Ordinal)) == 2);
            pe.ProcessLine($"[{now}] The vortex of shadows fades.");
            Check("pet buff: the impersonal fade takes YOUR bar only, the pet's stays",
                pe.Bars.Any(b => b.Name == "Shadow Vortex — Lonaner")
                && !pe.Bars.Any(b => b.Name == "Shadow Vortex"));
            pe.ProcessLine($"[{now}] Your pet's Shadow Vortex spell has worn off.");
            Check("pet buff: the NAMED pet wear-off closes the pet's bar",
                !pe.Bars.Any(b => b.Name.StartsWith("Shadow Vortex", StringComparison.Ordinal)));
            pe.ProcessLine($"[{now}] You are protected by a vortex of shadows.");
            pe.ProcessLine($"[{now}] You have been slain by a gnoll!");
            Check("pet buff: your death strips your bars but spares the pet's",
                pe.Bars.Count == 1 && pe.Bars[0].Name == "Alacrity — Lonaner");
            pe.ProcessLine($"[{now}] Lonaner has been slain by a gnoll!");
            Check("pet buff: the pet's death takes its buffs with it", pe.Bars.Count == 0);
            // Reminders: a pet trigger's REBUFF row says "Pet ·" (never a twin
            // of yours), and a dead pet has nothing to rebuff.
            petAlac.RemindWhenMissing = true;
            pe.CheckMissing(DateTime.Now);
            Check("pet buff: a dead pet raises no rebuff reminder", pe.Reminders.Count == 0);
            pe.ProcessLine($"[{now}] Kibarn begins casting Shadow Vortex.");
            pe.CheckMissing(DateTime.Now);
            Check("pet buff: the next summon's first cast wakes the reminder, labeled as the pet's",
                pe.Reminders.Count == 1 && pe.Reminders[0].Name == "Pet · Alacrity");

            // Several pets, one buff (owner, 30 Dec): one bar, one voice.
            {
                var petT0 = DateTime.Now;
                string PT(double sec) => petT0.AddSeconds(sec).ToString("ddd MMM dd HH:mm:ss yyyy",
                    System.Globalization.CultureInfo.InvariantCulture);
                var twoPets = new TriggerEngine(pcfg, new AlertService());
                twoPets.IsPetName = n => n is "Lonaner" or "Kibarn";
                twoPets.ProcessLine($"[{PT(0)}] You begin casting Alacrity.");
                twoPets.ProcessLine($"[{PT(0)}] Lonaner feels much faster.");
                twoPets.ProcessLine($"[{PT(5)}] You begin casting Alacrity.");
                twoPets.ProcessLine($"[{PT(5)}] Kibarn feels much faster.");
                var both = twoPets.Bars.Count == 1 ? twoPets.Bars[0] : null;
                Check("pet buff: the same buff on two pets is ONE bar — \"Alacrity — 2 pets\", running to the pet that fades first",
                    both is { Name: "Alacrity — 2 pets", Silenced: false, FadeAlertFired: false }
                    && Math.Abs((both.EndTimeLocal - petT0.AddSeconds(900)).TotalSeconds) < 1.5);
                twoPets.ProcessLine($"[{PT(900)}] Your pet's Alacrity spell has worn off.");
                var left = twoPets.Bars.Count == 1 ? twoPets.Bars[0] : null;
                Check("pet buff: the first pet's fade leaves the bar to the other pet, quiet — its end is 5 s away and the fade was just announced",
                    left is { Name: "Alacrity — Kibarn", Silenced: true, FadeAlertFired: true }
                    && Math.Abs((left.EndTimeLocal - petT0.AddSeconds(905)).TotalSeconds) < 1.5);
                twoPets.ProcessLine($"[{PT(905)}] Your pet's Alacrity spell has worn off.");
                Check("pet buff: the second fade closes the bar", twoPets.Bars.Count == 0);

                twoPets.ProcessLine($"[{PT(1000)}] You begin casting Alacrity.");
                twoPets.ProcessLine($"[{PT(1000)}] Lonaner feels much faster.");
                twoPets.ProcessLine($"[{PT(1000)}] Kibarn feels much faster.");
                twoPets.ProcessLine($"[{PT(1300)}] You begin casting Alacrity.");
                twoPets.ProcessLine($"[{PT(1300)}] Lonaner feels much faster.");
                Check("pet buff: a re-cast on one pet keeps the one bar on the other pet's older clock, alerts armed",
                    twoPets.Bars.Count == 1 && twoPets.Bars[0] is { Name: "Alacrity — 2 pets", Silenced: false, FadeAlertFired: false } recast
                    && Math.Abs((recast.EndTimeLocal - petT0.AddSeconds(1900)).TotalSeconds) < 1.5);
                twoPets.ProcessLine($"[{PT(1400)}] Kibarn has been slain by a gnoll!");
                Check("pet buff: one pet's death leaves the bar to the other, on its own clock and loud — the end is minutes away",
                    twoPets.Bars.Count == 1 && twoPets.Bars[0] is { Name: "Alacrity — Lonaner", Silenced: false, FadeAlertFired: false } alone
                    && Math.Abs((alone.EndTimeLocal - petT0.AddSeconds(2200)).TotalSeconds) < 1.5);
                twoPets.ProcessLine($"[{PT(1401)}] Lonaner has been slain by a gnoll!");
                Check("pet buff: the last pet's death takes the bar", twoPets.Bars.Count == 0);
            }

            // ---- fight details capture: damage schools from the log's own
            // words, debuff landings as timeline spans, and the analysis rules.
            var fd = new CombatParser { SelfName = "Johan", PetName = "Gobber" };
            fd.OtherLandingLookup = s => s.StartsWith("Drowsy", StringComparison.OrdinalIgnoreCase)
                ? (" looks drowsy.", true) : null;
            fd.DotDurationLookup = s => s == "Drowsy" ? 48 : null;
            fd.LoadoutLookup = () => "Raid SHD";
            fd.ActiveBuffsLookup = () => new[] { "Spirit of Wolf", "Vampiric Embrace" };
            fd.CurrentStance = "defensive"; // the persisted seed
            var fb = new DateTime(2026, 8, 20, 21, 0, 0);
            string FT(int s) => fb.AddSeconds(s).ToString("ddd MMM dd HH:mm:ss yyyy",
                System.Globalization.CultureInfo.InvariantCulture);
            fd.Replay($"[{FT(-40)}] [50 SHD/NEC] Johan (Ogre) <The Chosen Alliance> ZONE: Permafrost Keep (permafrost)  ");
            fd.Replay($"[{FT(-30)}] Lady Vox scowls at you, ready to attack -- looks like it would wipe the floor with you! (Lvl: 55)");
            fd.Replay($"[{FT(0)}] Lady Vox hit Johan for 250 points of cold damage by Frost Breath.");
            fd.NoteCondition("STUNNED", true, fb.AddSeconds(2));
            fd.Replay($"[{FT(3)}] You begin casting Drowsy.");
            fd.Replay($"[{FT(5)}] A dragon looks drowsy.");
            fd.Replay($"[{FT(6)}] You assume an offensive stance.");
            fd.NoteCondition("STUNNED", false, fb.AddSeconds(7));
            fd.Replay($"[{FT(4)}] Gobber hits Lady Vox for 50 points of damage.");
            fd.Replay($"[{FT(6)}] Lady Vox has taken 30 damage from Envenomed Bolt by Johan.");
            fd.Replay($"[{FT(9)}] Gobber has been slain by Lady Vox!");
            fd.Replay($"[{FT(7)}] Your Siphon Life spell is interrupted.");
            fd.Replay($"[{FT(8)}] You resist Lady Vox's Frost Breath!");
            fd.Replay($"[{FT(10)}] Lady Vox hit Johan for 250 points of cold damage by Frost Breath.");
            fd.Tick(fb.AddSeconds(60)); // idle -> archive
            var fdRec = fd.History[0];
            Check("fight: character, loadout, stance and buffs frozen at the pull",
                fdRec.Character == "Johan" && fdRec.Loadout == "Raid SHD"
                && fdRec.StanceAtStart == "defensive"
                && fdRec.BuffsAtStart.Contains("Spirit of Wolf"));
            Check("fight: the earlier /con stamps the enemy's level",
                fdRec.EnemyLevels.TryGetValue("Lady Vox", out int lvVox) && lvVox == 55);
            Check("fight: the /who line stamps YOUR level and class combo at the pull",
                fdRec.Classes == "SHD/NEC" && fdRec.Level == 50);

            // ---- class-combo capture: /who teaches, level-ups track, a
            // loadout swap (grant burst, no level line) honestly forgets.
            var wc = new CombatParser { SelfName = "Thorrak" };
            int swaps = 0;
            wc.SwapDetected += () => swaps++;
            wc.Replay($"[{FT(600)}] [26 SHD/ROG/SHM] Thorrak (Ogre) <The Chosen Alliance> ZONE: Najena (najena)  ");
            Check("classes: your own /who line teaches level + combo",
                wc.CurrentClasses == "SHD/ROG/SHM" && wc.CurrentLevel == 26);
            wc.Replay($"[{FT(601)}] [50 CLR/DRU/MAG] Retlon (Gnome)  ZONE: Najena (najena)  ");
            Check("classes: someone else's /who line changes nothing",
                wc.CurrentClasses == "SHD/ROG/SHM" && wc.CurrentLevel == 26);
            for (int i = 0; i < 5; i++)
                wc.Replay($"[{FT(620)}] You have been granted the following spell: Spell {i}.");
            wc.Replay($"[{FT(620)}] Your spellbook has been updated!");
            wc.Replay($"[{FT(620)}] You have gained a level! Welcome to level 27!");
            wc.Replay($"[{FT(640)}] You are as quiet as a cat stalking its prey.");
            Check("classes: a level-up's grant burst tracks the level, keeps the combo",
                wc.CurrentClasses == "SHD/ROG/SHM" && wc.CurrentLevel == 27);
            for (int i = 0; i < 5; i++)
                wc.Replay($"[{FT(700)}] You have been granted the following spell: Other {i}.");
            wc.Replay($"[{FT(710)}] You are as quiet as a cat stalking its prey.");
            Check("classes: a grant burst with no level line = a swap = honestly unknown",
                wc.CurrentClasses == "" && wc.CurrentLevel == 0);
            wc.Replay($"[{FT(800)}] [27 SHD/ROG/SHM] Thorrak (Ogre)  ZONE: Najena (najena)  ");
            Check("classes: the next /who relabels after a swap",
                wc.CurrentClasses == "SHD/ROG/SHM" && wc.CurrentLevel == 27);
            wc.Replay($"[{FT(900)}] Your spellbook has been updated!");
            wc.Replay($"[{FT(910)}] You are as quiet as a cat stalking its prey.");
            Check("classes: a lone spellbook refresh (pure-melee swap) also forgets",
                wc.CurrentClasses == "" && wc.CurrentLevel == 0);
            wc.Replay($"[{FT(1000)}] Your spellbook has been updated!");
            wc.Replay($"[{FT(1002)}] [30 SHD/BER] Thorrak (Ogre)  ZONE: Najena (najena)  ");
            wc.Replay($"[{FT(1010)}] You are as quiet as a cat stalking its prey.");
            Check("classes: a /who inside the suspicion window is not wiped by it",
                wc.CurrentClasses == "SHD/BER" && wc.CurrentLevel == 30);
            Check("classes: the /who nag fired once per convicted swap", swaps == 2);
            // A spell upgrade rewrites the spellbook too (21 Sep): the merge line
            // explains the refresh that follows; an item merge does not.
            wc.Replay($"[{FT(1100)}] You have successfully merged two items together to create a new item: Drain Spirit V");
            wc.Replay($"[{FT(1102)}] Your spellbook has been updated!");
            wc.Replay($"[{FT(1103)}] You have successfully merged two items together to create a new item: Drain Spirit VI");
            wc.Replay($"[{FT(1104)}] Your spellbook has been updated!");
            wc.Replay($"[{FT(1112)}] You are as quiet as a cat stalking its prey.");
            Check("classes: spell upgrades never read as a swap — the combo stays",
                wc.CurrentClasses == "SHD/BER" && wc.CurrentLevel == 30 && swaps == 2);
            wc.Replay($"[{FT(1200)}] You have finished scribing Lich.");
            wc.Replay($"[{FT(1201)}] Your spellbook has been updated!");
            wc.Replay($"[{FT(1210)}] You are as quiet as a cat stalking its prey.");
            Check("classes: a fresh scribe explains its refresh too", wc.CurrentClasses == "SHD/BER" && swaps == 2);
            wc.Replay($"[{FT(1300)}] You have successfully merged two items together to create a new item: Efreeti War Maul +2");
            wc.Replay($"[{FT(1301)}] Your spellbook has been updated!");
            wc.Replay($"[{FT(1310)}] You are as quiet as a cat stalking its prey.");
            Check("classes: an ITEM merge explains nothing — a refresh after it is still a swap", wc.CurrentClasses == "" && swaps == 3);

            // ---- instance tiers ride the zone name (Johan, 1 Sep 2026):
            // "Nagafen's Lair - Solo 4 (Refined)" = tier 4; no suffix = base.
            Check("tiers: the zone name's digit+mode is the tier",
                CombatParser.ZoneTier("Nagafen's Lair - Solo 4 (Refined)") == 4
                && CombatParser.ZoneTier("Befallen 3 (Fused)") == 3
                && CombatParser.ZoneTierLabel("The Ruins of Old Guk 1 (Awakened)") == "T1");
            Check("tiers: base zones, solo instances and blanks are tier 0",
                CombatParser.ZoneTier("Nagafen's Lair") == 0
                && CombatParser.ZoneTier("Nagafen's Lair - Solo") == 0
                && CombatParser.ZoneTierLabel("") == "");

            // ---- mote farm board: stints, floors, the grade lens and the
            // tier-lever verdict, over synthetic ledger entries.
            Check("motes: the ladder is the wiki's — Major BELOW Greater, ten ranks",
                MoteFarm.GradeOf("Mote of Minor Potential") == 1
                && MoteFarm.GradeOf("Mote of Potential") == 3
                && MoteFarm.GradeOf("Mote of Major Potential") == 4
                && MoteFarm.GradeOf("Mote of Greater Potential") == 5
                && MoteFarm.GradeOf("Mote of Ascendant Potential") == 8
                && MoteFarm.GradeOf("Mote of Infinite Potential") == 9
                && MoteFarm.GradeOf("Wind Rune Meda") == -1
                && MoteFarm.GradeOf("Fragment of Major Potential") == 4 && MoteFarm.GradeOf("Fragment of Potential") == 3
                && MoteFarm.IsFragment("Fragment of Infinitesimal Potential") && !MoteFarm.IsFragment("Mote of Major Potential") && !MoteFarm.IsFragment("Fragment of Bone")
                && LootTracker.TryParseLoot("You looted 3 Fragment of Major Potential from Reward Chest and stored it in your currency", out var chestKind, out var chestItem, out var chestMob, out _, out _, out int chestCount)
                && chestKind == LootTracker.LootKind.Currency && chestItem == "Fragment of Major Potential" && chestMob == "Reward Chest" && chestCount == 3
                && LootTracker.TryParseLoot("You looted a Mote of Minor Potential from a shin ghoul knight's corpse and stored it in your currency", out _, out var corpseItem, out var corpseMob, out _, out _, out int corpseCount)
                && corpseItem == "Mote of Minor Potential" && corpseMob == "a shin ghoul knight" && corpseCount == 1
                && new MoteFarm.ZoneRow("z", 0, new[] { 0, 0, 0, 0, 3, 0, 0, 0, 0, 0 }, 60, DateTime.Now, new(), new()) { Fragments = new[] { 0, 0, 0, 0, 1, 0, 0, 0, 0, 0 } } is { Points: 64, FragmentTotal: 1 }
                && MoteFarm.SpellPoints[9] == 512);
            // The Dungeon Crawl's Reward Chest (28 Dec): one chest from the completion line and the loot lines after it.
            {
                var ownChest = CrawlDemo(big: false);
                bool forms = DungeonCrawl.TryParse("You looted a Cracked Femur +4 from Reward Chest to create a Cracked Femur +9", out var cu) && cu is { Kind: DungeonCrawl.Kind.Upgraded, Name: "Cracked Femur +4", Result: "Cracked Femur +9", Count: 1 }
                    && DungeonCrawl.TryParse("You looted 6 Froglok Meat from Reward Chest and sold it for 4 silver and 2 copper.", out var cs) && cs is { Kind: DungeonCrawl.Kind.Sold, Name: "Froglok Meat", Count: 6, Copper: 42 }
                    && DungeonCrawl.TryParse("You looted a Control Circlet +4 from Reward Chest and sold it for free.", out var cf) && cf is { Kind: DungeonCrawl.Kind.Sold, Copper: 0 }
                    && DungeonCrawl.TryParse("You looted an Iron Oxide from Reward Chest and stored it in your tradeskill depot", out var cd) && cd is { Kind: DungeonCrawl.Kind.Depot, Name: "Iron Oxide" }
                    && DungeonCrawl.TryParse("--You have looted 2 Bone Chips from Reward Chest.--", out var ck) && ck is { Kind: DungeonCrawl.Kind.Kept, Name: "Bone Chips", Count: 2 }
                    && !DungeonCrawl.TryParse("You looted 2 Spiderling Eye from a spiderling's corpse and sold it for 1 silver and 4 copper.", out _)
                    && DungeonCrawl.SplitTier("Cracked Femur +4") == ("Cracked Femur", 4) && DungeonCrawl.SplitTier("Bone Chips") == ("Bone Chips", -1);
                Check("crawl: the Reward Chest's five line forms — upgraded, sold (for coins or free), currency, tradeskill depot, kept — and never another corpse's loot",
                    forms);
                Check("crawl: the owner's chest — 14 items, reward XP, the charge refunded, the zone; another corpse's loot in the same second stays out",
                    ownChest is { RewardXp: true, Refund: true, Zone: "The City of Guk 4 (Refined)", PieceCount: 14, SoldCopper: 6 }
                    && ownChest.Pieces(DungeonCrawl.Kind.Currency) == 6 && ownChest.Pieces(DungeonCrawl.Kind.Depot) == 2 && ownChest.Pieces(DungeonCrawl.Kind.Sold) == 3
                    && ownChest.Of(DungeonCrawl.Kind.Upgraded).Single() is { Name: "Cracked Femur +4", Result: "Cracked Femur +9" }
                    && !ownChest.Items.Any(i => i.Name.Contains("Spiderling Eye", StringComparison.Ordinal)));
                var bigChest = CrawlDemo(big: true);
                var twoHanders = bigChest.Of(DungeonCrawl.Kind.Sold)[0];
                Check("crawl: a big chest folds identical sales (two swords, 10p) and adds the coins up; 'too low-level' reads as no refund",
                    bigChest is { Refund: false, RewardXp: true, SoldCopper: 25446 } && twoHanders is { Name: "Fine Steel Two Handed Sword +4", Count: 2, Copper: 10000 }
                    && bigChest.Of(DungeonCrawl.Kind.Sold).Count == 13 && bigChest.Pieces(DungeonCrawl.Kind.Sold) == 24 && bigChest.Pieces(DungeonCrawl.Kind.Depot) == 7);
                var late = new DungeonCrawl();
                int opened = 0;
                late.Opened += () => opened++;
                late.ProcessLine("[Mon Dec 28 21:05:00 2026] You looted a Rusty Mace +4 from Reward Chest and sold it for 7 silver and 1 copper."); // no crawl completed: nothing
                bool none = late.Take() is null;
                late.ProcessLine("[Mon Dec 28 21:05:25 2026] You have completed the Dungeon Crawl and earned reward loot!");
                late.ProcessLine("[Mon Dec 28 21:05:26 2026] You looted a Rusty Mace +4 from Reward Chest and sold it for 7 silver and 1 copper.");
                late.ProcessLine("[Mon Dec 28 21:05:40 2026] You looted a Rusty Spear +4 from Reward Chest and sold it for 7 silver and 1 copper."); // 15 s later: not this chest
                var lateChest = late.Take();
                Check("crawl: a chest opens on the completion line only, takes lines for five seconds, and is handed over once",
                    none && opened == 1 && lateChest is { PieceCount: 1, Refund: null, RewardXp: false } && late.Take() is null);
                Check("loot: the loot history reads a Reward Chest's upgrades, sales and kept items too — the chest is the 'mob', a sold stack keeps its count",
                    LootTracker.TryParseLoot("You looted a Cracked Femur +4 from Reward Chest to create a Cracked Femur +9", out var lk1, out var li1, out var lm1, out var lr1, out _, out _)
                    && lk1 == LootTracker.LootKind.Upgrade && li1 == "Cracked Femur +4" && lm1 == "Reward Chest" && lr1 == "Cracked Femur +9"
                    && LootTracker.TryParseLoot("You looted 6 Froglok Meat from Reward Chest and sold it for 4 silver and 2 copper.", out var lk2, out var li2, out var lm2, out _, out long lc2, out int ln2)
                    && lk2 == LootTracker.LootKind.Sold && li2 == "Froglok Meat" && lm2 == "Reward Chest" && lc2 == 42 && ln2 == 6
                    && LootTracker.TryParseLoot("--You have looted 2 Bone Chips from Reward Chest.--", out var lk3, out var li3, out var lm3, out _, out _, out int ln3)
                    && lk3 == LootTracker.LootKind.Kept && li3 == "Bone Chips" && lm3 == "Reward Chest" && ln3 == 2
                    && LootTracker.TryParseLoot("You looted a Rusty Mace from a froglok's corpse and sold it for 7 silver and 1 copper.", out _, out var li4, out var lm4, out _, out long lc4, out int ln4)
                    && li4 == "Rusty Mace" && lm4 == "a froglok" && lc4 == 71 && ln4 == 1);
            }
            var mb = new DateTime(2026, 9, 1, 20, 0, 0);
            var mEntries = new List<LootTracker.LootEntry>();
            // Old Paineel T4: 10 Greaters over 54 minutes — a PROVEN farm.
            for (int i = 0; i < 10; i++)
                mEntries.Add(new LootTracker.LootEntry(mb.AddMinutes(i * 6),
                    "Mote of Greater Potential", "Master Yael",
                    "The Ruins of Old Paineel - Solo 4 (Refined)", LootTracker.LootKind.Currency));
            // Plane of Hate: 8 motes in a hot ~32 minutes — rated, but too
            // young for the crown (Johan's 12-minute-wonder objection).
            for (int i = 0; i < 8; i++)
                mEntries.Add(new LootTracker.LootEntry(mb.AddMinutes(500 + i * 4.5),
                    "Mote of Greater Potential", "an ashenbone drake",
                    "The Plane of Hate - Solo 4 (Refined)", LootTracker.LootKind.Currency));
            // Old Paineel T3: 4 Greaters over 30 minutes — under the mote
            // floor but over the minutes floor.
            for (int i = 0; i < 4; i++)
                mEntries.Add(new LootTracker.LootEntry(mb.AddMinutes(120 + i * 10),
                    "Mote of Major Potential", "a burynai cleric",
                    "The Ruins of Old Paineel - Solo 3 (Fused)", LootTracker.LootKind.Currency));
            // Najena: two drops 40 minutes apart = TWO stints, 0 minutes on
            // the clock — small sample, no rate.
            mEntries.Add(new LootTracker.LootEntry(mb.AddMinutes(300), "Mote of Potential", "a ghoul",
                "Najena 2 (Adaptive)", LootTracker.LootKind.Currency));
            mEntries.Add(new LootTracker.LootEntry(mb.AddMinutes(340), "Mote of Potential", "a ghoul",
                "Najena 2 (Adaptive)", LootTracker.LootKind.Currency));
            var board = MoteFarm.Build(mEntries);
            var t4 = board.First(r => r.Zone.Contains("4 (Refined)"));
            var naj = board.First(r => r.Zone.StartsWith("Najena", StringComparison.Ordinal));
            Check("motes: a farmed zone rates in motes/hour",
                t4.RateFor() is { } t4r && Math.Abs(t4r - 11.1) < 0.6 && t4.Tier == 4);
            Check("motes: a gap over 15 minutes splits the stint and the clock stays honest",
                naj.Stints.Count == 2 && naj.RateFor() is null);
            Check("motes: the grade lens ranks by that grade alone",
                MoteFarm.Ranked(board, 4).All(r => r.ByGrade[4] > 0)
                && MoteFarm.Ranked(board, 4)[0].Zone.Contains("3 (Fused)"));
            Check("motes: droppers name who actually paid",
                t4.Droppers.Count == 1 && t4.Droppers[0] == ("Master Yael", 10));
            var mv = MoteFarm.Verdicts(board);
            Check("motes: the crown goes to the proven farm, and the tier lever speaks",
                mv.Any(x => x.Text.StartsWith("Your best farm", StringComparison.Ordinal)
                    && x.Text.Contains("The Ruins of Old Paineel - Solo 4"))
                && mv.Any(x => x.Text.Contains("Tier is the lever")
                    && x.Text.Contains("Greater") && x.Text.Contains("Major")));
            Check("motes: a hotter but younger zone gets the lucky-window caveat, not the crown",
                mv.Any(x => x.Caveat && x.Text.Contains("The Plane of Hate")
                    && x.Text.Contains("lucky window")));
            Check("motes: value/h weighs each mote by the wiki's spell points",
                t4.Points == 10 * 32 // ten Greaters
                && t4.ValueRate() is { } t4v && Math.Abs(t4v - 320 * 60.0 / 54) < 2
                && naj.ValueRate() is null); // floors gate value like rate
            // ---- best-in-slot finder: class rule, tier-scaled scoring, slots.
            Check("bis: the wiki's class spellings all parse (ANY class in the combo)",
                BisFinder.ClassAllowed("ALL", new[] { "SHD" })
                && !BisFinder.ClassAllowed("NONE", new[] { "SHD" })
                && BisFinder.ClassAllowed("ALL except NEC WIZ MAG ENC", new[] { "SHD", "NEC" })
                && !BisFinder.ClassAllowed("ALL except NEC WIZ MAG ENC", new[] { "NEC", "WIZ" })
                && BisFinder.ClassAllowed("WAR CLR PAL SHD BRD", new[] { "ROG", "SHD" })
                && !BisFinder.ClassAllowed("NEC WIZ MAG ENC", new[] { "SHD", "ROG", "SHM" }));
            var bisStats = new ItemStats();
            var bisRows = new List<InventoryStore.CarryRow>
            {
                new("Wicked Sallet +5", "wicked sallet +5", "Head", 1, "worn", 1),
                new("Woven Skull Cap", "woven skull cap", "General 3-Slot2", 1, "bags", 2),
                new("Golden Efreeti Boots +3", "golden efreeti boots +3", "Bank5-Slot8", 1, "bank", 3),
                new("Lustrous Russet Boots", "lustrous russet boots", "Bank5-Slot9", 1, "bank", 6), // +0 — the "would it be BiS upgraded?" case
                new("Serpentine Bracer +2", "serpentine bracer +2", "Any Slot", 1, "worn", 7), // worn in an Any slot (7 Oct)
                new("Grimy Black Silk Robe +5", "grimy black silk robe +5", "Bank5-Slot6", 1, "bank", 4),
                new("Coin Purse of Nowhere", "coin purse of nowhere", "General 1-Slot1", 1, "bags", 5),
            };
            var bis = BisFinder.Build(bisRows, bisStats, new[] { "SHD", "ROG", "SHM" },
                new[] { "AC", "STA", "INT" });
            var head = bis.Slots.First(s => s.Key == "HEAD");
            var chest = bis.Slots.First(s => s.Key == "CHEST");
            var feet = bis.Slots.First(s => s.Key == "FEET");
            // Wicked Sallet +5: AC 10→15, STA 3→8, INT 2→7 ⇒ 2·15 + 1.5·8 + 7 = 49 by default.
            Check("bis: stats scale by the item's +N tier and score 2 · 1.5 · 1 by default",
                head.Ranked.Count > 0 && head.Ranked[0].BaseName == "Wicked Sallet"
                && Math.Abs(head.Ranked[0].Score - 49) < 0.01 && head.Ranked[0].Worn);
            // The weights are the player's (3 Oct): the old 3 · 2 · 1 gives 45 + 16 + 7; the pills cycle 1 → 1.5 → 2 → 3.
            var steep = BisFinder.Build(bisRows, bisStats, new[] { "SHD" }, new[] { "AC", "STA", "INT" }, weights: new double[] { 3, 2, 1 });
            Check("bis: the three weights are the player's — 3 · 2 · 1 scores the sallet 68; a pill cycles 1 → 1.5 → 2 → 3 → 1",
                Math.Abs(steep.Slots.First(s => s.Key == "HEAD").Ranked[0].Score - 68) < 0.01
                && BisFinder.NextWeight(2) == 3 && BisFinder.NextWeight(3) == 1 && BisFinder.NextWeight(1) == 1.5 && BisFinder.NextWeight(1.5) == 2
                && BisFinder.WeightText(1.5) == "1.5" && BisFinder.WeightText(2) == "2");
            // The tail: Wicked Sallet +5 also carries STR 3→8 — at ×0.5 the score
            // grows by exactly 4; the three picks never count twice.
            var tailed = BisFinder.Build(bisRows, bisStats, new[] { "SHD" }, new[] { "AC", "STA", "INT" },
                tailWeight: 0.5);
            Check("bis: the other-stats tail rewards the well-rounded piece without double-counting",
                Math.Abs(tailed.Slots.First(s => s.Key == "HEAD").Ranked[0].Score - 53) < 0.01);
            Check("bis: the worn winner is no upgrade; a foreign-class robe stays visible but unranked",
                !head.Upgrades.Any()
                && chest.Ranked.Count == 0 && chest.Foreign.Count == 1
                && chest.Foreign[0].BaseName == "Grimy Black Silk Robe");
            Check("bis: an ALL-class item in the bank is an upgrade for an empty slot",
                feet.Upgrades.Any(u => u.Lane == "bank") && feet.Ranked.Count == 2);
            // Would be BiS if upgraded (5 Oct): the feet runner-up catches the pick at the LOWEST tier that beats it —
            // one tier under, it still loses; the head has one allowed item, so nothing to project.
            {
                var pick = feet.Picks.First(); var other = feet.Ranked[1];
                var pj = feet.Projected.ToList();
                Check("bis: the runner-up is projected at the lowest tier that beats the pick, with the score it would have there",
                    pj.Count == 1 && pj[0].Item.Name == other.Name && pj[0].Tier > other.Tier && pj[0].Tier <= ItemUpgrade.MaxTier
                    && pj[0].Score > pick.Score && other.ScoreByTier![pj[0].Tier - 1] <= pick.Score
                    && Math.Abs(pj[0].Score - BisFinder.Score(BisFinder.ScaledStats(other.Rec, pj[0].Tier), new[] { "AC", "STA", "INT" })) < 0.01
                    && Math.Abs(other.ScoreByTier[other.Tier] - other.Score) < 0.01
                    && !head.Projected.Any());
            }
            Check("bis: items the wiki doesn't know are named, never silently dropped",
                bis.Unknown.Contains("Coin Purse of Nowhere"));
            // The Any slots (7 Oct): a bracer worn in Any Slot is NOT worn in Wrist — Wrist wants it (a move, WHERE says
            // worn · Any Slot) — and Any lists the armor / jewelry the named slots left: the feet runner-up, never a weapon.
            {
                var wrist = bis.Slots.First(s => s.Key == "WRIST"); var any = bis.Slots.First(s => s.Key == BisFinder.AnyKey);
                var wristPick = wrist.Picks.First();
                Check("bis: the two Any slots take the leftovers — a bracer worn in Any moves to Wrist, the second pair of boots fills Any 1, nothing twice",
                    any is { Label: "Any", Count: 2 } && wristPick.BaseName == "Serpentine Bracer" && !wristPick.Worn && wristPick.Location == "Any Slot" && wristPick.Lane == "worn"
                    && wrist.Upgrades.Any(u => u.BaseName == "Serpentine Bracer")
                    && !any.Ranked.Any(c => c.BaseName == "Serpentine Bracer") && any.Ranked.Count == 1 && any.Ranked[0].Name == feet.Ranked[1].Name
                    && any.Picks.Count() == 1 && BisFinder.ArmorView(bis).Slots.Any(s => s.Key == BisFinder.AnyKey) && !BisFinder.WeaponView(bis, BisFinder.WeaponStyle.DualWield).Slots.Any(s => s.Key == BisFinder.AnyKey));
            }
            // Weapons by fighting style: a 1H stick, a 2H reaver, a shield.
            var wRows = new List<InventoryStore.CarryRow>
            {
                new("Carved Walking Stick", "carved walking stick", "Primary", 1, "worn", 10), // WORN in Primary
                new("A Dark Reaver +2", "a dark reaver +2", "Bank1-Slot1", 1, "bank", 11),
                new("Buckler of Doom", "buckler of doom", "Bank1-Slot2", 1, "bank", 12),
                new("Soldier's Brooch of the Spirited +2", "soldier's brooch", "Range", 1, "worn", 13), // stat range item
                new("Rib-bone Stiletto +1", "rib-bone stiletto +1", "General 3-Slot4", 1, "bags", 14), // backstab piercer
            };
            var wAll = BisFinder.Build(wRows, bisStats, new[] { "SHD", "SHM" }, new[] { "DMG_DLY", "STR", "STA" });
            var twoH = BisFinder.WeaponView(wAll, BisFinder.WeaponStyle.TwoHanded);
            var shield = BisFinder.WeaponView(wAll, BisFinder.WeaponStyle.ShieldAndOne);
            var dual = BisFinder.WeaponView(wAll, BisFinder.WeaponStyle.DualWield);
            Check("bis: two-handed style keeps only 2H weapons and drops the secondary slot",
                twoH.Slots.First(s => s.Key == "PRIMARY").Ranked.Select(c => c.BaseName).SequenceEqual(new[] { "A Dark Reaver" })
                && twoH.Slots.All(s => s.Key != "SECONDARY"));
            Check("bis: 1H + shield pairs a one-hander with an off-hand",
                shield.Slots.First(s => s.Key == "PRIMARY").Ranked[0].BaseName == "Carved Walking Stick"
                && shield.Slots.First(s => s.Key == "SECONDARY").Ranked.Single().BaseName == "Buckler of Doom");
            Check("bis: dual wield never offers the weapon worn in Primary for the off-hand",
                dual.Slots.First(s => s.Key == "SECONDARY").Ranked.All(c => c.BaseName != "Carved Walking Stick")
                && dual.Slots.First(s => s.Key == "SECONDARY").Ranked.Any(c => c.BaseName == "Rib-bone Stiletto"));
            var bsOnly = BisFinder.WeaponView(wAll, BisFinder.WeaponStyle.DualWield, backstabOnly: true);
            Check("bis: the backstab filter keeps only main-hand weapons with a backstab number, tier-scaled",
                bsOnly.Slots.First(s => s.Key == "PRIMARY").Ranked.Select(c => c.BaseName).SequenceEqual(new[] { "Rib-bone Stiletto" })
                && bsOnly.Slots.First(s => s.Key == "PRIMARY").Ranked[0].Stats["BACKSTAB"] == 7);
            var rangeStat = BisFinder.WeaponView(wAll, BisFinder.WeaponStyle.DualWield, BisFinder.RangeMode.Stat);
            Check("bis: Range lives in the weapons view, toggling DPS (bows) or stat (brooches)",
                BisFinder.ArmorView(wAll).Slots.All(s => !BisFinder.WeaponSlotKeys.Contains(s.Key))
                && dual.Slots.First(s => s.Key == "RANGE").Ranked.Count == 0
                && rangeStat.Slots.First(s => s.Key == "RANGE").Ranked.Any(c => c.BaseName.StartsWith("Soldier's Brooch")));
            var bisBank = BisFinder.Build(bisRows, bisStats, new[] { "SHD" }, new[] { "AC", "STA", "INT" },
                new[] { "bank" });
            Check("bis: the search-in lanes narrow the field",
                bisBank.Slots.First(s => s.Key == "HEAD").Ranked.Count == 0
                && bisBank.Slots.First(s => s.Key == "FEET").Ranked.Count == 2); // both pairs of boots sit in the bank

            var (msShown, msThin) = MoteFarm.SplitByFarmed(board, 45);
            Check("motes: the strictness dial splits farms from hints",
                msShown.Count == 1 && msShown[0].Zone.Contains("Old Paineel")
                && msThin.Count == 3 // Hate (32m), Old Paineel T3 (30m), Najena (0m)
                && MoteFarm.SplitByFarmed(board, 0).Thin.Count == 0);
            Check("fight: stance change, cast and interrupt ride the timeline",
                fdRec.Events.Any(e => e is { Stream: CombatParser.FightStream.Stance, Ability: "offensive" })
                && fdRec.Events.Any(e => e is { Stream: CombatParser.FightStream.Cast, Ability: "Drowsy", Miss: false })
                && fdRec.Events.Any(e => e is { Stream: CombatParser.FightStream.Cast, Miss: true }));
            Check("fight: the stun becomes a condition span (landing -> release)",
                fdRec.Events.Any(e => e.Stream == CombatParser.FightStream.Condition
                    && e.Ability == "Stunned" && Math.Abs(e.Amount - 5) < 0.01));
            Check("fight: a tick-shaped damage line flags its spell as a DoT",
                fdRec.Events.Any(e => e is { Stream: CombatParser.FightStream.SelfOut, Ability: "Envenomed Bolt", Dot: true }));
            Check("fight: the pet's name and its death ride the record",
                fdRec.Pet == "Gobber"
                && fdRec.Events.Any(e => e is { Stream: CombatParser.FightStream.PetDeath, Ability: "Gobber died" }));
            Check("fight: the pet lands in the record's pet list, not as a stranger",
                fdRec.Pets.Contains("Gobber") && fd.IsKnownPet("Gobber"));
            Check("fight: the DD line's school is kept, verbatim from the log",
                fdRec.Schools.TryGetValue("Frost Breath", out string? fs) && fs == "cold");
            Check("fight: a debuff landing becomes a timeline span with its duration",
                fdRec.Events.Any(e => e is { Stream: CombatParser.FightStream.Debuff, Ability: "Drowsy", Amount: 48 }));
            Check("fight: the incoming resist rides the timeline",
                fdRec.Events.Any(e => e is { Stream: CombatParser.FightStream.SelfIn, Resist: true }));
            // Bystander filter: history is YOUR story, the meter shows the rest.
            var by = new CombatParser { SelfName = "Johan" };
            by.Replay($"[{FT(100)}] A fire giant warrior hits Vana for 468 points of damage.");
            by.Tick(fb.AddSeconds(160));
            Check("fight: a mob beating on a passer-by never archives", by.History.Count == 0);
            by.Replay($"[{FT(200)}] Johan healed Johan for 300 hit points by Chloroplast.");
            by.Tick(fb.AddSeconds(260));
            Check("fight: your regen ticking between pulls never archives", by.History.Count == 0);
            by.Replay($"[{FT(300)}] A fire giant warrior hits Bruvos for 100 points of damage.");
            by.Replay($"[{FT(301)}] Johan healed Bruvos for 300 hit points by Superior Heal.");
            by.Tick(fb.AddSeconds(400));
            Check("fight: pure healing with a real enemy present still archives",
                by.History.Count == 1);
            Check("fight: your heal spells get their own drill-down rows",
                by.History[0].SelfHealAbilities.Any(a => a.Name == "Superior Heal"));
            // Heals never hold a fight open (owner, 25 Nov): a heal over time cast at the end ticks every 6 s
            // for 42 s. The fight still ends 10 s after the last HIT; the ticks inside it count, the later ones
            // only float; a heal before the pull opens nothing; the next hit starts a fresh fight.
            {
                var hot = new CombatParser { SelfName = "Johan" };
                var hotSct = new List<CombatParser.SctHit>();
                hot.SctEvent += h => hotSct.Add(h);
                hot.Replay($"[{FT(700)}] Johan healed Johan for 50 hit points by Chloroplast.");
                bool quiet = !hot.HasData;
                hot.Replay($"[{FT(702)}] Johan slashes a fire giant warrior for 100 points of damage.");
                hot.Replay($"[{FT(708)}] Johan slashes a fire giant warrior for 100 points of damage.");
                for (int t = 706; t <= 748; t += 6)
                    hot.Replay($"[{FT(t)}] Johan healed Johan for 30 hit points by Sprouting Heal.");
                bool closed = hot.History.Count == 1; // frozen by the tick at 718, not at 758
                hot.Replay($"[{FT(760)}] Johan slashes a fire giant warrior for 100 points of damage.");
                hot.Tick(fb.AddSeconds(800));
                Check("fight: heals never start a fight or hold it open — it ends 10 s after the last hit, the ticks inside count, the rest only float",
                    quiet && closed && hot.History.Count == 2
                    && hot.History[1].DurationSeconds == 6
                    && hot.History[1].SelfHealAbilities.Sum(a => a.Total) == 60
                    && hot.History[0].SelfHealAbilities.Count == 0
                    && hotSct.Count(h => h.Kind == CombatParser.SctKind.HealOut) == 9);
            }
            // The fight's end is a setting — 5 · 10 · 15 (owner, 25 Nov) — and the meter counts it down.
            {
                var quickP = new CombatParser { SelfName = "Johan", IdleSeconds = 5 };
                quickP.Replay($"[{FT(900)}] Johan slashes a fire giant warrior for 100 points of damage.");
                double quiet3 = quickP.QuietSeconds(fb.AddSeconds(903));
                quickP.Tick(fb.AddSeconds(904));
                bool open = quickP.InCombat;
                quickP.Tick(fb.AddSeconds(905));
                var lull = new CombatParser { SelfName = "Johan", IdleSeconds = 15 };
                lull.Replay($"[{FT(900)}] Johan slashes a fire giant warrior for 100 points of damage.");
                lull.Replay($"[{FT(912)}] Johan slashes a fire giant warrior for 100 points of damage.");
                lull.Tick(fb.AddSeconds(926));
                bool lullOpen = lull.InCombat;
                lull.Tick(fb.AddSeconds(927));
                Check("fight: the end is a setting — at 5 s the fight freezes five quiet seconds after the hit, at 15 s a twelve-second lull stays one fight",
                    quiet3 == 3 && open && !quickP.InCombat && quickP.History.Count == 1
                    && lullOpen && !lull.InCombat && lull.History.Count == 1 && lull.History[0].DurationSeconds == 12
                    && new CombatParser().IdleSeconds == 10 && new Models.AppConfig().Overlay.MeterIdleSeconds == 10
                    && CombatParser.NormalizeIdle(5) == 5 && CombatParser.NormalizeIdle(10) == 10 && CombatParser.NormalizeIdle(15) == 15
                    && CombatParser.NormalizeIdle(0) == 5 && CombatParser.NormalizeIdle(12) == 10 && CombatParser.NormalizeIdle(60) == 15);
                Check("meter: the subline counts the end down once the fight has been quiet two seconds — never mid-hit, never past zero",
                    Views.MeterWindow.EndsInText(0, 10) == "" && Views.MeterWindow.EndsInText(1.9, 10) == ""
                    && Views.MeterWindow.EndsInText(2, 10) == " · ends in 8s" && Views.MeterWindow.EndsInText(3.4, 10) == " · ends in 7s"
                    && Views.MeterWindow.EndsInText(9.6, 10) == " · ends in 1s" && Views.MeterWindow.EndsInText(10, 10) == ""
                    && Views.MeterWindow.EndsInText(2, 5) == " · ends in 3s" && Views.MeterWindow.EndsInText(4, 15) == " · ends in 11s"
                    && Views.MeterWindow.EndsInText(400, 10) == "");
            }
            // The bow (owner, 25 Nov: "You shoot …" reached neither the meter nor the combat text) — and the four
            // verbs the rig logs held that the list never knew: slices, smashes, smites, frenzy on.
            {
                var bow = new CombatParser { SelfName = "Johan", PetName = "Jabber" };
                var bowSct = new List<CombatParser.SctHit>();
                bow.SctEvent += h => bowSct.Add(h);
                bow.Replay($"[{FT(1000)}] You shoot a gnoll elite for 120 points of damage.");
                bow.Replay($"[{FT(1001)}] You shoot a gnoll elite for 80 points of damage. (Double Bow Shot)");
                bow.Replay($"[{FT(1002)}] You try to shoot a gnoll elite, but miss!");
                bow.Replay($"[{FT(1003)}] A gnoll elite slices YOU for 103 points of damage.");
                bow.Replay($"[{FT(1004)}] A gnoll elite smashes YOU for 29 points of damage.");
                bow.Replay($"[{FT(1005)}] A gnoll elite frenzies on YOU for 3 points of damage.");
                bow.Replay($"[{FT(1006)}] A gnoll elite tries to frenzy on YOU, but misses!");
                bow.Replay($"[{FT(1007)}] You frenzy on a gnoll elite for 20 points of damage.");
                bow.Replay($"[{FT(1008)}] Jabber smites a gnoll elite for 24 points of damage.");
                bow.Replay($"[{FT(1009)}] A gnoll elite shoots YOU for 7 points of damage.");
                var mine = bow.GetAbilityRows("Johan");
                var pets = bow.GetAbilityRows("Jabber");
                int swings = bow.SessionSwings;
                bow.Tick(fb.AddSeconds(1100));
                var bowRec = bow.History[0];
                Check("fight: the bow's \"You shoot\" is your damage — 200 on the meter, floated as combat text, the miss a swing; the double-shot tag rides along",
                    mine.First(r => r.Name == "shoot").Total == 200 && mine.First(r => r.Name == "frenzy").Total == 20
                    && bowSct.Any(h => h is { Kind: CombatParser.SctKind.OutgoingSelf, Ability: "shoot", Amount: 120 })
                    && swings == 4 && bowRec.Events.Any(e => e is { Ability: "shoot", Stream: CombatParser.FightStream.SelfOut, Tag: "double bow shot" }));
                Check("fight: slices, smashes, frenzies on and a mob's own arrow all land on you — 142 taken; the pet's smite is the pet's; a missed frenzy is a miss ON you",
                    bowRec.IncomingSelfTotal == 142 && pets.First(r => r.Name == "smite").Total == 24
                    && bowRec.Events.Any(e => e is { Ability: "frenzy", Stream: CombatParser.FightStream.SelfIn, Miss: true })
                    && CombatParser.IsMeleeAbility("shoot") && CombatParser.IsMeleeAbility("slice") && CombatParser.IsMeleeAbility("smash")
                    && CombatParser.IsMeleeAbility("smite") && CombatParser.IsMeleeAbility("frenzy") && !CombatParser.IsMeleeAbility("Flame Shock"));
            }

            // Damage shields of every kind and direction (owner, 26 Nov: "damage shield is gone" — a frost
            // shield's "tormented by YOUR frost" and a fire shield's "burned by YOUR flames" were never read,
            // nor any shield of the pet's): the kind is the ability, each side gets its own.
            {
                var ds = new CombatParser { SelfName = "Johan", PetName = "Jabber" };
                var dsSct = new List<CombatParser.SctHit>();
                ds.SctEvent += h => dsSct.Add(h);
                ds.Replay($"[{FT(1200)}] You slash a gnoll elite for 30 points of damage.");
                ds.Replay($"[{FT(1201)}] A gnoll elite is tormented by YOUR frost for 11 points of non-melee damage.");
                ds.Replay($"[{FT(1202)}] A gnoll elite is burned by YOUR flames for 5 points of non-melee damage.");
                ds.Replay($"[{FT(1202)}] A gnoll elite is burned by YOUR flames for 1 point of non-melee damage.");
                ds.Replay($"[{FT(1203)}] A gnoll elite is pierced by YOUR thorns for 8 points of non-melee damage.");
                ds.Replay($"[{FT(1204)}] A gnoll elite is burned by Jabber's flames for 7 points of non-melee damage.");
                ds.Replay($"[{FT(1205)}] YOU are tormented by a gnoll elite's frost for 9 points of non-melee damage!");
                ds.Replay($"[{FT(1206)}] YOU are burned by a gnoll elite's flames for 6 points of non-melee damage!");
                ds.Replay($"[{FT(1207)}] Jabber is pierced by a gnoll elite's thorns for 4 points of non-melee damage.");
                var mineDs = ds.GetAbilityRows("Johan");
                var petDs = ds.GetAbilityRows("Jabber");
                var onMe = ds.GetIncomingAbilityRows(pet: false);
                var onPet = ds.GetIncomingAbilityRows(pet: true);
                Check("fight: your frost and fire shields count like thorns — 11 + 6 + 8 on the meter, each floated as combat text under its own name",
                    mineDs.First(r => r.Name == "frost") is { Total: 11, Hits: 1 } && mineDs.First(r => r.Name == "flames") is { Total: 6, Hits: 2 }
                    && mineDs.First(r => r.Name == "thorns") is { Total: 8 }
                    && dsSct.Any(h => h is { Kind: CombatParser.SctKind.OutgoingSelf, Ability: "frost", Amount: 11, Flavor: CombatParser.SctFlavor.Proc })
                    && dsSct.Any(h => h is { Kind: CombatParser.SctKind.OutgoingSelf, Ability: "flames", Amount: 5, Flavor: CombatParser.SctFlavor.Proc }));
                Check("fight: the pet's shield is the pet's (7); a mob's frost and flames land on you (15), its thorns on the pet (4)",
                    petDs.First(r => r.Name == "flames") is { Total: 7 }
                    && onMe.First(r => r.Name == "frost") is { Total: 9 } && onMe.First(r => r.Name == "flames") is { Total: 6 }
                    && onPet.First(r => r.Name == "thorns") is { Total: 4 });
            }

            // Bonus experience (owner, 27 Nov: "xp gain are no longer recorded — not in combat text nor the session
            // panel; AA point gains are showing up"): while a bonus runs the game words it "You gain experience
            // (with a bonus)!" — a shape the rig logs already held, and neither reader knew.
            {
                var xp = new CombatParser { SelfName = "Johan" };
                var xpSct = new List<CombatParser.SctHit>();
                xp.SctEvent += h => xpSct.Add(h);
                xp.Replay($"[{FT(3000)}] You gain experience (with a bonus)! (2.250%)");
                xp.Replay($"[{FT(3001)}] You gain party experience (with a bonus)! (1.000%)");
                xp.Replay($"[{FT(3002)}] You gain experience (with a bonus)!");   // the level cap states no figure: nothing to float
                xp.Replay($"[{FT(3003)}] You gain experience! (0.500%)");
                xp.Replay($"[{FT(3004)}] You gain experience (with a penalty)! (0.250%)"); // a wording not seen yet reads the same way
                xp.Replay($"[{FT(3005)}] Tolo says, 'You gain experience (with a bonus)! (9.000%)'"); // chat is no gain
                var floats = xpSct.Where(h => h is { Kind: CombatParser.SctKind.Progress, Ability: "xp" }).Select(h => h.Amount).ToList();
                Check($"xp: a bonus gain floats as combat text like any other — 2.25, 1, 0.5 and 0.25 ({string.Join(" · ", floats)})",
                    floats.SequenceEqual(new[] { 2.25, 1.0, 0.5, 0.25 }) && xpSct.First(h => h.Ability == "xp").Text!.StartsWith('+'));
                var xs = new SessionStats();
                xs.ProcessLine($"[{FT(4000)}] Welcome to EverQuest Legends!");
                xs.ProcessLine($"[{FT(4005)}] You have entered Befallen 3 (Fused).");
                for (int i = 0; i < 18; i++)   // 30 min of bonus kills, 1.5% each, solo and grouped by turns = 27%
                    xs.ProcessLine($"[{FT(4060 + i * 100)}] You gain {(i % 2 == 0 ? "" : "party ")}experience (with a bonus)! (1.500%)");
                xs.ProcessLine($"[{FT(4700)}] this is a retro experience (with a bonus)!"); // chat must not count
                var xv = xs.Snapshot(fb.AddSeconds(4000 + 1800), SessionStats.Slice.ZoneSession, exactTier: true, SessionStats.Basis.Elapsed);
                Check("xp: the session panel counts bonus gains — 27% over half an hour reads 0.54 lvl/hr",
                    xv.Rows.FirstOrDefault(r => r.Label == "XP") is { Value: "0.54", Unit: "lvl/hr" });
            }

            // Allies vs bystanders: "group" means someone joined YOUR fight —
            // a neighbour farming their own camp in logging range is scenery.
            var al = new CombatParser { SelfName = "Johan" };
            al.Replay($"[{FT(500)}] Tolo hit Lady Vox for 40 points of magic damage by Odium."); // tags her FIRST
            al.Replay($"[{FT(501)}] Lady Vox hit Johan for 100 points of cold damage by Frost Breath.");
            al.Replay($"[{FT(503)}] Kettel hit a haunted chest for 90 points of magic damage by Blaze.");
            // Johan damages the chest too — but it never HIT him, and mob
            // instances share names, so Kettel stays a neighbour (owner's rule).
            al.Replay($"[{FT(505)}] Johan hit a haunted chest for 10 points of magic damage by Odium.");
            // A mob "healing" you (mitigated drains print 0-heals) is no friend.
            al.Replay($"[{FT(506)}] Lady Vox healed Johan for 0 hit points by Drain Essence.");
            al.Tick(fb.AddSeconds(560));
            Check("fight: an ally hit a mob that was ON me; a same-named neighbour never counts",
                al.History[0].Allies.Contains("Tolo") && !al.History[0].Allies.Contains("Kettel")
                && !al.History[0].Allies.Contains("Lady Vox"));
            Check("fight: an old pet's speech is harvested retroactively",
                al.TryParsePetSpeech($"[{FT(0)}] Lonaner told you, 'Attacking a will sapper Master.'",
                    out string oldPet) && oldPet == "Lonaner" && al.IsKnownPet("Lonaner"));

            Check("durations: percentile math (median + quartiles, interpolated)",
                Math.Abs(SpellDurations.Percentile(new[] { 1.0, 2, 3, 4 }, 0.50) - 2.5) < 0.001
                && Math.Abs(SpellDurations.Percentile(new[] { 1.0, 2, 3, 4 }, 0.25) - 1.75) < 0.001
                && Math.Abs(SpellDurations.Percentile(new[] { 7.0 }, 0.75) - 7) < 0.001);

            string fdTxt = Views.TimelineView.BuildAnalysis(fdRec);
            Check("analysis: names the dominant school and the resist advice",
                fdTxt.Contains("COLD") && fdTxt.Contains("More Cold resist")
                && fdTxt.Contains("resisted 1 of 3"));
            Check("analysis: reports the debuff coverage",
                fdTxt.Contains("Drowsy was up"));
            Check("analysis: CC, interrupted cast and stance each get a line",
                fdTxt.Contains("CC held you for 0:05")
                && fdTxt.Contains("Siphon Life was interrupted")
                && fdTxt.Contains("Mostly defensive stance") && fdTxt.Contains("switched 1×"));
            Check("analysis: the pet death speaks, the tile-covered share stays quiet",
                fdTxt.Contains("Gobber died at 0:09") && !fdTxt.Contains("Gobber dealt")
                && !fdTxt.Contains("Biggest hit on you:"));

            // The playbook rules (eql-fight-analyst): clipping, refresh nudge,
            // melee hit rate vs con level, and the danger window — on a
            // synthetic record built to trip each threshold.
            var ar = new CombatParser.FightRecord
            {
                Label = "audit fight",
                DurationSeconds = 100,
                IncomingSelfTotal = 1000,
                Damage = { new CombatParser.Row("A test mob", 1000, 10, 100, true) },
                SelfAbilities =
                {
                    new CombatParser.Row("slash", 500, 5, 50, false, Hits: 8, Misses: 12),
                    new CombatParser.Row("kick", 100, 1, 10, false, Hits: 2, Misses: 3),
                },
                EnemyLevels = { ["A test mob"] = 56 },
            };
            ar.Events.AddRange(new[]
            {
                new CombatParser.FightEvent(0, "Venom", 40, CombatParser.FightStream.Debuff),
                new CombatParser.FightEvent(20, "Venom", 40, CombatParser.FightStream.Debuff),
                new CombatParser.FightEvent(5, "Venom", 30, CombatParser.FightStream.SelfOut, Dot: true),
                new CombatParser.FightEvent(50, "smash", 400, CombatParser.FightStream.SelfIn),
                new CombatParser.FightEvent(55, "smash", 350, CombatParser.FightStream.SelfIn),
                new CombatParser.FightEvent(10, "Heal", 200, CombatParser.FightStream.HealOut),
            });
            string aud = Views.TimelineView.BuildAnalysis(ar);
            Check("analysis: clipping, melee hit rate and the danger window fire",
                aud.Contains("clipped Venom 1×") && aud.Contains("~20s")
                && aud.Contains("melee landed only 40%") && aud.Contains("Lvl 56")
                && aud.Contains("Danger window"));
            Check("analysis: a sloppy DoT gets the refresh nudge",
                aud.Contains("Refresh sooner"));
            Check("analysis: coverage math merges overlaps and clips",
                Math.Abs(Views.TimelineView.CoverageSeconds(
                    new[] { (0.0, 10.0), (5.0, 10.0) }, 30) - 15) < 0.01
                && Math.Abs(Views.TimelineView.CoverageSeconds(
                    new[] { (25.0, 10.0) }, 30) - 5) < 0.01);

            // ---- permanent buffs (Vampiric Embrace): ∞ until death, a
            // wear-off line, or a loadout switch — never a countdown.
            var permCfg = new Models.AppConfig();
            permCfg.Triggers.Add(new Models.TriggerDefinition
            {
                Id = "ve", Name = "Vampiric Embrace", Category = "Buffs",
                StartPattern = @"Your hand begins to glow\.",
                Permanent = true, RemindWhenMissing = true, DurationSeconds = 0,
            });
            foreach (var t in permCfg.Triggers) ConfigService.CompileOne(t);
            var perm = new TriggerEngine(permCfg, new AlertService { Muted = true });
            perm.ProcessLine($"[{now}] Your hand begins to glow.");
            Check("permanent: the bar lands as ∞, never expiring",
                perm.Bars.Count == 1
                && perm.Bars[0] is { IsPermanent: true, RemainingText: "∞", IsExpired: false });
            perm.CheckMissing(DateTime.Now.AddHours(6));
            Check("permanent: hours later it is still not 'missing'",
                perm.Reminders.Count == 0 && perm.Bars.Count == 1);
            perm.ProcessLine($"[{now}] You have been slain by a gnoll reaver!");
            perm.CheckMissing(DateTime.Now.AddSeconds(1));
            Check("permanent: death strips it and the rebuff reminder takes over",
                perm.Bars.Count == 0 && perm.Reminders.Count == 1);

            // ---- rebuff reminders: repeat at the interval; after 5 spoken
            // warnings the interval DOUBLES (ignored nagging earns quieter
            // nagging), snapping back when the buff is reapplied.
            var remCfg = new Models.AppConfig { Overlay = { RemindIntervalSeconds = 10 } };
            remCfg.Triggers.Add(new Models.TriggerDefinition
            {
                Id = "sow", Name = "Spirit of Wolf", Category = "Buffs",
                StartPattern = @"You feel the spirit of wolf enter you\.",
                EndPattern = @"Your Spirit of Wolf spell has worn off\.",
                DurationSeconds = 1800, RemindWhenMissing = true,
            });
            foreach (var t in remCfg.Triggers) ConfigService.CompileOne(t);
            var rem = new TriggerEngine(remCfg, new AlertService { Muted = true });
            var t0 = DateTime.Now;
            string RT(double s) => t0.AddSeconds(s).ToString("ddd MMM dd HH:mm:ss yyyy",
                System.Globalization.CultureInfo.InvariantCulture);
            rem.ProcessLine($"[{RT(0)}] You feel the spirit of wolf enter you.");
            rem.ProcessLine($"[{RT(5)}] Your Spirit of Wolf spell has worn off.");
            rem.CheckMissing(t0.AddSeconds(6)); // missing appears: warning #1
            for (int i = 1; i <= 4; i++) rem.CheckMissing(t0.AddSeconds(6 + i * 10));
            Check("reminders: five warnings at the configured cadence",
                rem.RemindCountFor("sow") == 5 && rem.Reminders.Count == 1);
            rem.CheckMissing(t0.AddSeconds(6 + 5 * 10)); // +10s: inside the doubled interval
            Check("reminders: after five, the interval doubles",
                rem.RemindCountFor("sow") == 5);
            rem.CheckMissing(t0.AddSeconds(6 + 6 * 10)); // +20s since #5: speaks
            Check("reminders: the doubled cadence still speaks",
                rem.RemindCountFor("sow") == 6);
            rem.ProcessLine($"[{RT(70)}] You feel the spirit of wolf enter you.");
            rem.CheckMissing(t0.AddSeconds(71));
            Check("reminders: rebuffing clears the bar and resets the backoff",
                rem.RemindCountFor("sow") == 0 && rem.Reminders.Count == 0);
            rem.ProcessLine($"[{RT(80)}] Your Spirit of Wolf spell has worn off.");
            rem.CheckMissing(t0.AddSeconds(81));
            rem.CheckMissing(t0.AddSeconds(91)); // 10s again — the configured interval rules
            Check("reminders: the next outage starts at the configured interval",
                rem.RemindCountFor("sow") == 2);

            engine.ProcessLine($"[{now}] Bob begins to regenerate.");
            Check("HoT target capture -> 1 bar", engine.Bars.Count == 1);
            Check("HoT bar labelled with target", engine.Bars.Count == 1 && engine.Bars[0].Name == "HoT — Bob");

            engine.ProcessLine("a line matching nothing at all");
            Check("non-matching line ignored", engine.Bars.Count == 1);

            // Cooldown reducer: SK Reave shaving time off the Harm Touch cooldown.
            var ht = new Models.TriggerDefinition
            {
                Id = "ht", Name = "Harm Touch", Category = "Cooldowns",
                StartPattern = @"^You begin casting Harm Touch",
                DurationSeconds = 1200,
                ReducePattern = @"^You reave ", ReduceSeconds = 60,
            };
            ConfigService.CompileOne(ht);
            cfg.Triggers.Add(ht); // engine holds the same list
            double reducedTotal = 0; string? reducedName = null;
            engine.BarReduced += (n, s) => { reducedName = n; reducedTotal += s; };

            engine.ProcessLine($"[{now}] You reave a gnoll for 9 points of damage.");
            Check("reducer: no running bar -> nothing to cut", reducedTotal == 0);

            engine.ProcessLine($"[{now}] You begin casting Harm Touch II.");
            var htBar = engine.Bars.First(b => b.Name == "Harm Touch");
            var endBefore = htBar.EndTimeLocal;
            engine.ProcessLine($"[{now}] You reave a gnoll for 24 points of damage.");
            engine.ProcessLine($"[{now}] You reave a gnoll elite for 11 points of damage.");
            Check("reducer: two reaves cut 120s off Harm Touch",
                Math.Abs((endBefore - htBar.EndTimeLocal).TotalSeconds - 120) < 0.01
                && reducedName == "Harm Touch" && reducedTotal == 120);
            engine.ProcessLine($"[{now}] You slash a gnoll for 5 points of damage.");
            Check("reducer: unrelated line cuts nothing",
                Math.Abs((endBefore - htBar.EndTimeLocal).TotalSeconds - 120) < 0.01);

            // Saving in the Manager re-applies config WITHOUT Reset: running
            // bars and active matrix timers must survive; only triggers the
            // new config dropped get pruned.
            var buff = new Models.TriggerDefinition
            {
                Id = "aego", Name = "Aegolism", Panel = Models.Panels.SelfBuffs,
                StartPattern = @"You feel the aura of the faithful\.",
                DurationSeconds = 3600,
            };
            ConfigService.CompileOne(buff);
            cfg.Triggers.Add(buff);
            engine.UpdateConfig(cfg); // pick up the new matrix trigger
            engine.ProcessLine($"[{now}] You feel the aura of the faithful.");
            var aego = engine.SelfCells.First(c => c.Key == "aego");
            Check("save-preserve: matrix cell active before save", aego.IsActive);
            int barsBefore = engine.Bars.Count;

            engine.UpdateConfig(cfg); // what a Manager save now does
            Check("save-preserve: running bars survive a settings save",
                engine.Bars.Count == barsBefore
                && engine.Bars.Any(b => b.Name == "Harm Touch")
                && engine.Bars.Any(b => b.Name == "HoT — Bob"));
            var aego2 = engine.SelfCells.First(c => c.Key == "aego");
            Check("save-preserve: matrix timer survives a settings save",
                aego2.IsActive
                && Math.Abs((aego2.EndTimeLocal - aego.EndTimeLocal).TotalSeconds) < 0.01);

            cfg.Triggers.Remove(ht);
            engine.UpdateConfig(cfg);
            Check("save-preserve: deleted trigger's bar is pruned",
                engine.Bars.All(b => b.Name != "Harm Touch")
                && engine.Bars.Any(b => b.Name == "HoT — Bob"));
            cfg.Triggers.Add(ht);

            // Loot line parsing (all three real forms from the log).
            Check("loot: upgrade form", LootTracker.TryParseLoot(
                "You looted a Platinum Ring +1 from Gynok Moltor's corpse to create a Platinum Ring +4",
                out var lk, out var li, out var lm, out var lr, out _, out _)
                && lk == LootTracker.LootKind.Upgrade && li == "Platinum Ring +1"
                && lm == "Gynok Moltor" && lr == "Platinum Ring +4");
            Check("loot: kept form strips article", LootTracker.TryParseLoot(
                "--You have looted a Raw-Hide Gorget +2 from a ghoul's corpse.--",
                out lk, out li, out lm, out lr, out _, out _)
                && lk == LootTracker.LootKind.Kept && li == "Raw-Hide Gorget +2" && lm == "a ghoul");
            Check("loot: kept stack splits its count", LootTracker.TryParseLoot(
                "--You have looted 2 Bone Chips from an elf skeleton's corpse.--",
                out lk, out li, out lm, out lr, out _, out int lcount)
                && li == "Bone Chips" && lcount == 2 && lm == "an elf skeleton");
            Check("loot: sold form + coin math", LootTracker.TryParseLoot(
                "You looted a Bronze Spear +1 from Priest Amiaz's corpse and sold it for 2 platinum, 2 gold, 1 silver and 4 copper.",
                out lk, out li, out lm, out lr, out long lc, out _)
                && lk == LootTracker.LootKind.Sold && li == "Bronze Spear +1" && lc == 2214);
            Check("loot: coin formatting", LootTracker.FormatCoins(2214) == "2p 2g 1s 4c");
            Check("loot: currency form (motes, wind runes)", LootTracker.TryParseLoot(
                "You looted a Mote of Minor Potential from a shin ghoul knight's corpse and stored it in your currency",
                out lk, out li, out lm, out lr, out _, out _)
                && lk == LootTracker.LootKind.Currency && li == "Mote of Minor Potential"
                && lm == "a shin ghoul knight");
            Check("loot: combat line is not loot", !LootTracker.TryParseLoot(
                "You slash a rat for 5 points of damage.", out lk, out li, out lm, out lr, out _, out _));
            Check("loot: item key strips +N", LootTracker.ItemKey("Sphinx Claw +2") == "sphinx claw"
                && LootTracker.ItemKey("Bone Chips") == "bone chips");
            // Two of a kind off one corpse in one second (3 Dec — the rig log, 31 Jul 23:19:56: two Bronze Spear +1
            // from a royal guard, sold): two entries, and no replay makes a third.
            {
                string twinLootPath = Path.Combine(Path.GetTempPath(), "eql_selftest_loot_twins.json");
                try { File.Delete(twinLootPath); } catch { /* fresh */ }
                var twinLoot = new LootTracker(new ConfigService(), twinLootPath);
                const string spear = "[Fri Jul 31 23:19:56 2026] You looted a Bronze Spear +1 from royal guard's corpse and sold it for 2 platinum, 2 gold, 1 silver and 4 copper.";
                const string before = "[Fri Jul 31 23:19:50 2026] You have slain royal guard!";
                twinLoot.ProcessLine(spear); twinLoot.ProcessLine(spear);
                Check("loot: two identical drops in one second are two entries, both sold",
                    twinLoot.Entries.Count == 2 && twinLoot.TotalVendorCopper == 2 * 2214);
                twinLoot.ProcessLine(before, live: false); twinLoot.ProcessLine(spear, live: false); twinLoot.ProcessLine(spear, live: false);
                twinLoot.ProcessLine(before, live: false); twinLoot.ProcessLine(spear, live: false); twinLoot.ProcessLine(spear, live: false);
                Check("loot: …and a replay of them, run twice, adds nothing", twinLoot.Entries.Count == 2);
                var twinLoot2 = new LootTracker(new ConfigService(), twinLootPath);
                twinLoot2.ProcessLine(before, live: false); twinLoot2.ProcessLine(spear, live: false); twinLoot2.ProcessLine(spear, live: false);
                Check("loot: …nor after a restart — the file's two entries answer for both lines", twinLoot2.Entries.Count == 2);
                const string chips = "[Fri Jul 31 23:25:00 2026] --You have looted a Bone Chips from an elf skeleton's corpse.--";
                twinLoot2.ProcessLine(chips, live: false);
                twinLoot2.ProcessLine(chips); twinLoot2.ProcessLine(chips);
                Check("loot: a pair the replay read one of is made whole by the live feed", twinLoot2.Entries.Count == 4);
                try { File.Delete(twinLootPath); } catch { /* temp */ }
            }

            // (Catch-up prompt/mode checks removed in 2.7 — catch-up always runs.)

            // Death recap: incoming hits/misses/heals buffer up; a death line
            // snapshots them, fires once, and the twin death lines dedupe.
            var cp = new CombatParser();
            var deaths = new List<CombatParser.DeathEvent>();
            cp.PlayerDied += d => deaths.Add(d);
            cp.ProcessLine("[Sat Aug 08 23:21:30 2026] You assume a defensive stance.");
            cp.ProcessLine("[Sat Aug 08 23:21:34 2026] A zol ghoul knight hits YOU for 42 points of damage.");
            cp.ProcessLine("[Sat Aug 08 23:21:34 2026] A zol ghoul knight tries to hit YOU, but misses!");
            cp.ProcessLine("[Sat Aug 08 23:21:35 2026] Nurse heals you for 50 hit points by Minor Healing.");
            cp.ProcessLine("[Sat Aug 08 23:21:37 2026] A bok ghoul knight hits YOU for 24 points of damage.");
            cp.ProcessLine("[Sat Aug 08 23:21:37 2026] You have been slain by a bok ghoul knight!");
            Check("recap: slain line fires with killer",
                deaths.Count == 1 && deaths[0].Killer == "a bok ghoul knight");
            Check("recap: the stance rides the death (8 Sep) and melee hits carry the Melee flavor",
                deaths.Count == 1 && deaths[0].Stance == "defensive" && cp.CurrentStance == "defensive"
                && deaths[0].Events[0].Flavor == CombatParser.SctFlavor.Melee
                && deaths[0].Events[2].Flavor == CombatParser.SctFlavor.Heal);
            cp.ProcessLine("[Sat Aug 08 23:21:37 2026] You assume a mage hunter stance.");
            Check("recap: a two-word stance parses", cp.CurrentStance == "mage hunter");
            Check("recap: events captured in order",
                deaths.Count == 1 && deaths[0].Events.Count == 4
                && deaths[0].Events[0] is { Amount: 42, Heal: false, Source: "A zol ghoul knight" }
                && deaths[0].Events[1].Miss
                && deaths[0].Events[2] is { Heal: true, Amount: 50 }
                && deaths[0].Events[3].Amount == 24);
            cp.ProcessLine("[Sat Aug 08 23:21:38 2026] You died.");
            Check("recap: twin death line within 5s is ignored", deaths.Count == 1);
            cp.ProcessLine("[Sat Aug 08 23:25:00 2026] You died.");
            Check("recap: later plain death fires fresh and empty",
                deaths.Count == 2 && deaths[1].Killer == "" && deaths[1].Events.Count == 0);

            // Recap presentation (the C+A rebuild): repeats merge into ×N
            // rows, misses never make rows, and the story names the burst.
            DateTime RD(int s) => new DateTime(2026, 8, 15, 22, 0, 0).AddSeconds(s);
            var rev = new List<CombatParser.RecapEntry>
            {
                new(RD(-14), "A spite golem", "hit", 87, Heal: false, Crit: false),
                new(RD(-12), "a loathling lich", "Specter Lifetap", 49, Heal: false, Crit: false),
                new(RD(-10), "a loathling lich", "Specter Lifetap", 49, Heal: false, Crit: false),
                new(RD(-9), "Thorrak", "Siphon Life", 163, Heal: true, Crit: false),
                new(RD(-8), "a loathling lich", "slice", 0, Heal: false, Crit: false, Miss: true),
                new(RD(-1), "an ire ghast", "Harm Touch", 453, Heal: false, Crit: false),
                new(RD(0), "A spite golem", "hit", 142, Heal: false, Crit: false),
            };
            var dev2 = new CombatParser.DeathEvent(RD(0), "a loathling lich", rev);
            var biggestHit = rev.Where(e => !e.Heal && !e.Miss).MaxBy(e => e.Amount);
            var grp = Views.DeathRecapWindow.GroupEvents(rev, biggestHit);
            Check("recap: repeats merge into ×N rows and misses are excluded",
                grp.Count == 4
                && grp.First(x => x.Ability == "Specter Lifetap") is { Count: 2, Total: 98 }
                && grp.First(x => x.Ability == "hit") is { Count: 2, Total: 229 }
                && grp.All(x => x.Ability != "slice"));
            Check("recap: the killing-blow group is flagged",
                grp.Single(x => x.HasBiggestHit).Ability == "Harm Touch");
            string story = Views.DeathRecapWindow.BuildStory(dev2, rev,
                taken: 780, healed: 163, span: 14);
            Check("recap: the story names the killing burst",
                story.Contains("595") && story.Contains("Harm Touch"));
            // Melee vs spell + the stance verdict (owner, 8 Sep).
            Check("recap: the split line carries both numbers and shares",
                Views.DeathRecapWindow.SplitLine(1200, 2800) is { } sl && sl.StartsWith("Melee −") && sl.Contains("(30%)") && sl.Contains("Spells −") && sl.Contains("(70%)"));
            Check("recap: defensive stance under spell damage points at mage hunter",
                Views.DeathRecapWindow.StanceVerdict("defensive", 1235, 2685).Contains("mage hunter stance would have halved"));
            Check("recap: mage hunter under melee damage points at defensive",
                Views.DeathRecapWindow.StanceVerdict("mage hunter", 3000, 500).Contains("defensive stance would have halved"));
            Check("recap: the right stance reads as a numbers problem",
                Views.DeathRecapWindow.StanceVerdict("defensive", 3000, 500).Contains("numbers problem")
                && Views.DeathRecapWindow.StanceVerdict("mage hunter", 100, 900).Contains("numbers problem"));
            Check("recap: an unknown stance still names the halving stance",
                Views.DeathRecapWindow.StanceVerdict("", 100, 900).Contains("No stance change seen")
                && Views.DeathRecapWindow.StanceVerdict("", 100, 900).Contains("mage hunter"));
            Check("recap: mixed damage says no stance halves both",
                Views.DeathRecapWindow.StanceVerdict("striker", 1000, 1100).Contains("no stance halves both"));
            var slow = rev.Where(e => (RD(0) - e.When).TotalSeconds > 2).ToList();
            Check("recap: no burst reads as worn down",
                Views.DeathRecapWindow.BuildStory(new CombatParser.DeathEvent(RD(0), "x", slow),
                    slow, taken: 185, healed: 163, span: 14).StartsWith("Worn down"));
            // The raid puzzle: +304 healing over −285 taken and dead anyway —
            // the window doesn't explain it, and the story must say so instead
            // of claiming "worn down".
            Check("recap: healing that covered the damage admits it doesn't add up",
                Views.DeathRecapWindow.BuildStory(new CombatParser.DeathEvent(RD(0), "x", slow),
                    slow, taken: 285, healed: 304, span: 15).Contains("don't add up"));

            // Trigger duration modes: auto-learn follows the estimate in EITHER
            // direction; manual enforces the configured value exactly.
            var modeCfg = new Models.AppConfig();
            modeCfg.Triggers.Add(new Models.TriggerDefinition
            {
                Id = "qk4", Name = "Quickness", StartPattern = @"^Your step quickens\.",
                DurationSeconds = 660, DurationAuto = true,
            });
            modeCfg.Triggers.Add(new Models.TriggerDefinition
            {
                Id = "qk5", Name = "Ironwill", StartPattern = @"^Your will hardens\.",
                DurationSeconds = 60, DurationAuto = false,
            });
            foreach (var t in modeCfg.Triggers) ConfigService.CompileOne(t);
            string ModeTs() => DateTime.Now.ToString("ddd MMM dd HH:mm:ss yyyy",
                System.Globalization.CultureInfo.InvariantCulture);
            var modeEngine = new TriggerEngine(modeCfg, new AlertService())
            {
                LearnedDuration = name => name switch
                {
                    "Quickness" => 590,  // learned BELOW the configured 660
                    "Ironwill" => 300,   // learned above the configured 60
                    _ => null,
                },
            };
            modeEngine.ProcessLine($"[{ModeTs()}] Your step quickens.");
            Check("auto-learn trigger follows the estimate down",
                modeEngine.Bars.Count == 1 && modeEngine.Bars[0].RemainingSeconds is > 580 and < 595);
            modeEngine.ProcessLine($"[{ModeTs()}] Your will hardens.");
            Check("manual trigger enforces its configured time",
                modeEngine.Bars.Count == 2
                && modeEngine.Bars.First(b => b.Name == "Ironwill").RemainingSeconds is > 55 and <= 61);
            Check("triggers default to auto-learn",
                new Models.TriggerDefinition().DurationAuto);

            // Cast-anchored triggers (the Companion's landing gate): four hastes
            // all print "You feel much faster.", so a shared landing only starts
            // the bar whose own begin-cast line it follows — and an unanchored
            // ambiguous landing starts NOTHING (a guessed bar lies about the
            // duration). Auto anchors EVERY library (lib-*) trigger: EQL is
            // solo-first, so a groupmate's buff landing on you starts nothing
            // by default; untick per trigger to opt into group play.
            static string Esc(string s) => System.Text.RegularExpressions.Regex.Escape(s);
            string AT(int s) => new DateTime(2026, 8, 10, 23, 0, 0).AddSeconds(s)
                .ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture);
            var ancCfg = new Models.AppConfig();
            ancCfg.Triggers.Add(new Models.TriggerDefinition
            {
                Id = "lib-quickness", Name = "Quickness", DurationAuto = false,
                StartPattern = Esc("You feel much faster."),
                EndPattern = Esc("Your speed returns to normal."), DurationSeconds = 660,
            });
            ancCfg.Triggers.Add(new Models.TriggerDefinition
            {
                Id = "lib-alacrity", Name = "Alacrity", DurationAuto = false,
                StartPattern = Esc("You feel much faster."),
                EndPattern = Esc("Your speed returns to normal."), DurationSeconds = 660,
            });
            foreach (var t in ancCfg.Triggers) ConfigService.CompileOne(t);
            var anc = new TriggerEngine(ancCfg, new AlertService());
            anc.ProcessLine($"[{AT(0)}] You feel much faster.");
            Check("anchor: unanchored shared landing draws nothing", anc.Bars.Count == 0);
            anc.ProcessLine($"[{AT(10)}] You begin casting Quickness.");
            anc.ProcessLine($"[{AT(13)}] You feel much faster.");
            Check("anchor: own cast resolves the shared landing",
                anc.Bars.Count == 1 && anc.Bars[0].Name == "Quickness");
            anc.ProcessLine($"[{AT(100)}] You begin casting Alacrity.");
            anc.ProcessLine($"[{AT(103)}] Your speed returns to normal.");
            anc.ProcessLine($"[{AT(103)}] You feel much faster.");
            Check("anchor: overwriting haste starts the NEW spell's bar only",
                anc.Bars.Count == 1 && anc.Bars[0].Name == "Alacrity");
            anc.ProcessLine($"[{AT(200)}] You begin casting Quickness II.");
            anc.ProcessLine($"[{AT(203)}] You feel much faster.");
            Check("anchor: cast rank pools onto the base-named trigger",
                anc.Bars.Any(b => b.Name == "Quickness"));
            anc.ProcessLine($"[{AT(300)}] You begin casting Celerity.");
            anc.ProcessLine($"[{AT(340)}] You feel much faster."); // wrong spell AND stale (>15s)
            Check("anchor: stale or foreign cast starts nothing", anc.Bars.Count == 2);

            // Solo-first: even a UNIQUE landing sentence anchors on auto for a
            // library trigger — a groupmate's buff landing on you would
            // otherwise start a bar for a spell you never cast.
            var soloCfg = new Models.AppConfig();
            soloCfg.Triggers.Add(new Models.TriggerDefinition
            {
                Id = "lib-strengthen", Name = "Strengthen", DurationAuto = false,
                StartPattern = Esc("You feel stronger."), DurationSeconds = 1620,
            });
            ConfigService.CompileOne(soloCfg.Triggers[0]);
            var solo = new TriggerEngine(soloCfg, new AlertService());
            solo.ProcessLine($"[{AT(0)}] You feel stronger.");
            Check("anchor: solo-first — an unshared library landing still needs your cast",
                solo.Bars.Count == 0);
            solo.ProcessLine($"[{AT(10)}] You begin casting Strengthen.");
            solo.ProcessLine($"[{AT(12)}] You feel stronger.");
            Check("anchor: solo-first — your own cast starts it", solo.Bars.Count == 1);

            // Quick Buff (the Companion's case 3): the AA lands the whole
            // spellbar at once with no cast lines. During the window an
            // anchored landing is admitted only when the spell is plausibly
            // yours — never-cast spells stay silent, ever-cast ones start,
            // learner knowledge counts as proof, others' activations don't.
            var qbCfg = new Models.AppConfig();
            qbCfg.Triggers.Add(new Models.TriggerDefinition
            {
                Id = "lib-quickness", Name = "Quickness", DurationAuto = false,
                StartPattern = Esc("You feel much faster."), DurationSeconds = 660,
            });
            ConfigService.CompileOne(qbCfg.Triggers[0]);
            var qb = new TriggerEngine(qbCfg, new AlertService());
            qb.ProcessLine($"[{AT(0)}] You activate Quick Buff.");
            qb.ProcessLine($"[{AT(3)}] You feel much faster.");
            Check("quick buff: a never-cast spell stays silent", qb.Bars.Count == 0);
            qb.ProcessLine($"[{AT(100)}] You begin casting Quickness II.");
            qb.ProcessLine($"[{AT(103)}] You feel much faster.");
            qb.ProcessLine($"[{AT(200)}] You activate Quick Buff.");
            qb.ProcessLine($"[{AT(203)}] You feel much faster.");
            Check("quick buff: an ever-cast spell refreshes from the burst",
                qb.Bars.Count == 1
                && qb.Bars[0].EndTimeLocal > new DateTime(2026, 8, 10, 23, 0, 0).AddSeconds(850));
            qb.ProcessLine($"[{AT(300)}] You feel much faster.");
            double afterStray = (qb.Bars[0].EndTimeLocal
                - new DateTime(2026, 8, 10, 23, 0, 0)).TotalSeconds;
            Check("quick buff: outside the window the anchor still guards",
                Math.Abs(afterStray - 863) < 0.01); // unchanged since the 203 burst
            var qb2 = new TriggerEngine(qbCfg, new AlertService())
            {
                LearnedDuration = n => n == "Quickness" ? 555 : null,
            };
            qb2.ProcessLine($"[{AT(0)}] Caladar activates Quick Buff.");
            qb2.ProcessLine($"[{AT(3)}] You feel much faster.");
            Check("quick buff: someone else's activation opens no window", qb2.Bars.Count == 0);
            qb2.ProcessLine($"[{AT(50)}] You activate Quick Buff.");
            qb2.ProcessLine($"[{AT(53)}] You feel much faster.");
            Check("quick buff: learner knowledge admits a cold-start burst",
                qb2.Bars.Count == 1 && qb2.Bars[0].Name == "Quickness");

            var offCfg = new Models.AppConfig();
            offCfg.Triggers.Add(new Models.TriggerDefinition
            {
                Id = "lib-quickness", Name = "Quickness", DurationSeconds = 660,
                StartPattern = Esc("You feel much faster."), CastAnchored = false,
            });
            ConfigService.CompileOne(offCfg.Triggers[0]);
            var offEng = new TriggerEngine(offCfg, new AlertService());
            offEng.ProcessLine($"[{AT(0)}] You feel much faster.");
            Check("anchor: explicit untick beats auto", offEng.Bars.Count == 1);

            var freeCfg = new Models.AppConfig();
            freeCfg.Triggers.Add(new Models.TriggerDefinition
            {
                Id = "custom-haste", Name = "AnyHaste", DurationSeconds = 60,
                StartPattern = Esc("You feel much faster."),
            });
            ConfigService.CompileOne(freeCfg.Triggers[0]);
            var freeEng = new TriggerEngine(freeCfg, new AlertService());
            freeEng.ProcessLine($"[{AT(0)}] You feel much faster.");
            Check("anchor: custom triggers stay unanchored on auto", freeEng.Bars.Count == 1);
            freeCfg.Triggers[0].CastAnchored = true;
            var freeEng2 = new TriggerEngine(freeCfg, new AlertService());
            freeEng2.ProcessLine($"[{AT(0)}] You feel much faster.");
            Check("anchor: explicit tick anchors a custom trigger", freeEng2.Bars.Count == 0);
            freeEng2.ProcessLine($"[{AT(10)}] You begin casting AnyHaste.");
            freeEng2.ProcessLine($"[{AT(12)}] You feel much faster.");
            Check("anchor: anchored custom trigger fires after its own named cast",
                freeEng2.Bars.Count == 1);

            // Duration learning: cast-anchored landing -> wear-off mints a sample;
            // unanchored broadcasts don't; early breaks never lower the estimate;
            // death contaminates; ranks pool; samples persist across restarts.
            string durPath = Path.Combine(Path.GetTempPath(), "eql_dur_test.json");
            File.Delete(durPath);
            var lib2 = new SpellLibrary(new ConfigService());

            // Trigger typing: the wiki type wins, classic landing lines fill
            // the gaps, the bucket is the fallback — HoTs are not just buffs.
            string CatOf(string name) => lib2.FindByName(name) is { } sp
                ? SpellLibrary.TriggerCategory(sp) : "?";
            Check("typing: Snails Healing is a HoT (wiki type)", CatOf("Snails Healing") == "HoTs");
            Check("typing: Envenomed Bolt is a DoT (poison landing)", CatOf("Envenomed Bolt") == "DoTs");
            Check("typing: Boil Blood is a DoT (blood boils)", CatOf("Boil Blood") == "DoTs");
            // The regen line is maintenance, not rotational healing (2.12).
            Check("typing: Regeneration/Chloroplast are regen BUFFS, not HoTs",
                CatOf("Regeneration") == "Buffs" && CatOf("Chloroplast") == "Buffs");
            Check("typing: a long 'Regen'-typed spell is a buff too",
                CatOf("Spiritual Light") == "Buffs");
            Check("typing: Quickness stays a buff", CatOf("Quickness") == "Buffs");
            // Effect-first (25 Sep): the wiki's effect slots over landing-word guesses.
            Check("typing: effects decide — Vampiric Curse and Stinging Swarm are DoTs, Celestial Healing a HoT",
                CatOf("Vampiric Curse") == "DoTs" && CatOf("Stinging Swarm") == "DoTs" && CatOf("Celestial Healing") == "HoTs");
            Check("typing: effects decide — Calm is a debuff, Voice of Shadows your own buff, Tashani a debuff, Auspice a DoT",
                CatOf("Calm") == "Debuffs" && CatOf("Voice of Shadows") == "Buffs" && CatOf("Tashani") == "Debuffs" && CatOf("Auspice") == "DoTs");
            Check("typing: heals / travel keep the old rules (Minor Healing HoT, a detrimental port a debuff)",
                CatOf("Minor Healing") == "HoTs" && CatOf("Trakanon's Touch") == "Debuffs");
            var vc = new[] { new Models.TriggerDefinition { Id = "lib-vampiric-curse", Name = "Vampiric Curse", Category = "Debuffs" } };
            lib2.HealLibraryTriggers(vc);
            Check("typing: an old library trigger heals to its effect's type on load (Vampiric Curse Debuffs → DoTs)",
                vc[0].Category == "DoTs");
            Check("typing: the library search reaches effects and the words players type",
                lib2.Search("dot").Any(x => x.Name == "Vampiric Curse") && lib2.Search("mez").Any(x => x.Name == "Kelin's Lucid Lullaby")
                && lib2.Search("nuke").Any(x => x.Name == "Flame Shock") && !lib2.Search("nuke").Any(x => x.Name == "Vampiric Curse"));
            var retype = new[]
            {
                new Models.TriggerDefinition { Id = "lib-envenomed-bolt", Name = "Envenomed Bolt", Category = "Debuffs" },
                new Models.TriggerDefinition { Id = "lib-quickness", Name = "Quickness", Category = "Buffs" },
                // Custom type AND custom pattern — the heal must not touch either.
                new Models.TriggerDefinition { Id = "lib-snails-healing", Name = "Snails Healing", Category = "MyOwn", StartPattern = "my custom pattern" },
                new Models.TriggerDefinition { Id = "custom-1", Name = "Envenomed Bolt", Category = "Debuffs" },
            };
            Check("typing: heal fixes lib defaults, spares custom types and ids",
                lib2.HealLibraryTriggers(retype) == 2 // bolt retyped; both empty patterns filled
                && retype[0].Category == "DoTs" && retype[1].Category == "Buffs"
                && retype[2].Category == "MyOwn" && retype[2].StartPattern == "my custom pattern"
                && retype[3].Category == "Debuffs" && retype[3].StartPattern.Length == 0
                && retype[1].StartPattern == System.Text.RegularExpressions.Regex
                    .Escape("You feel much faster."));
            // Pre-2.12 files carry the regen line as HoTs — heals back to Buffs.
            var regen = new Models.TriggerDefinition
                { Id = "lib-chloroplast", Name = "Chloroplast", Category = "HoTs" };
            lib2.HealLibraryTriggers(new[] { regen });
            Check("typing: an existing HoT-typed Chloroplast heals to Buffs",
                regen.Category == "Buffs");

            // HoT bars carry extra height (the stay-alive bars).
            Check("bars: HoT bars render 1.4x tall, others 1x",
                ViewModels.TimerBarViewModel.CreateTimer("h1", "Slugs Healing", "HoTs", 24,
                    DateTime.Now.AddSeconds(24), Brushes.Green, 0, false, null, null)
                    .HeightScale == 1.4
                && ViewModels.TimerBarViewModel.CreateTimer("h2", "Quickness", "Buffs", 660,
                    DateTime.Now.AddSeconds(660), Brushes.Blue, 0, false, null, null)
                    .HeightScale == 1.0);

            // Junk landing text ("You .") falls back to the begin-cast line —
            // and already-added broken triggers heal to it on load.
            Check("junk: detector accepts real text, rejects the stubs",
                SpellLibrary.JunkMessage("You .") && SpellLibrary.JunkMessage("")
                && SpellLibrary.JunkMessage("Someone .")
                && !SpellLibrary.JunkMessage("You feel much faster."));
            Check("junk: a junk-text spell's bar anchors on its begin-cast line, rank-tolerant",
                lib2.FindByName("Befriend Animal") is { } befriend
                && SpellLibrary.BarTrigger(befriend, spokenWarning: true) is { } befriendBar
                && new System.Text.RegularExpressions.Regex(befriendBar.StartPattern)
                    .IsMatch("You begin casting Befriend Animal.")
                && new System.Text.RegularExpressions.Regex(befriendBar.StartPattern)
                    .IsMatch("You begin casting Befriend Animal V.")
                && new System.Text.RegularExpressions.Regex(befriendBar.StartPattern)
                    .IsMatch("You begin casting Befriend Animal VIII.")
                && new System.Text.RegularExpressions.Regex(befriendBar.StartPattern)
                    .IsMatch("You begin casting Befriend Animal X.")
                && !new System.Text.RegularExpressions.Regex(befriendBar.StartPattern)
                    .IsMatch("You begin casting Befriend Animal Ward."));
            // Ghost entries are gone; the scrape's own Tortoises entry carries
            // the family template and types as a HoT via its landing text.
            Check("junk: Sloths Healing is a ghost (not on the wiki) and is removed",
                lib2.FindByName("Sloths Healing") is null
                && lib2.FindByName("Tortoises Healing") is { } tortoise
                && SpellLibrary.TriggerCategory(tortoise) == "HoTs");
            Check("junk: rank pooling covers base through X",
                SpellDurations.BaseKey("Sloths Healing") == SpellDurations.BaseKey("Sloths Healing X")
                && SpellDurations.BaseKey("Sloths Healing VIII") == "sloths healing"
                && SpellDurations.BaseKey("Sloths Healing IX") == "sloths healing");
            var broken = new Models.TriggerDefinition
            {
                Id = "lib-befriend-animal", Name = "Befriend Animal", Category = "MyOwn",
                StartPattern = System.Text.RegularExpressions.Regex.Escape("You ."),
            };
            var legacy = new Models.TriggerDefinition
            {
                Id = "lib-slugs-healing", Name = "Slugs Healing", Category = "HoTs",
                StartPattern = @"^You begin casting Slugs\ Healing\.", // 2.9.0 fallback, no rank
            };
            Check("junk: heal repairs broken patterns; corrected spells graduate to landing text",
                lib2.HealLibraryTriggers(new[] { broken, legacy }) == 2
                && broken.StartRegex is not null
                && new System.Text.RegularExpressions.Regex(broken.StartPattern)
                    .IsMatch("You begin casting Befriend Animal II.")
                && new System.Text.RegularExpressions.Regex(legacy.StartPattern)
                    .IsMatch("You begin to feel healed by the slug.")
                && legacy.Name == "Slug's Healing" // the game renamed it on 15 Dec; the trigger follows
                && legacy.EndPattern is not null
                && new System.Text.RegularExpressions.Regex(legacy.EndPattern)
                    .IsMatch("You feel the slug spirit depart."));

            // Observed message corrections (real-log sentences, game typo intact).
            Check("corrections: Slug's Healing carries its observed landing + fade, and the old name still finds it",
                lib2.FindByName("Slugs Healing") is
                {
                    Name: "Slug's Healing",
                    CastOnYou: "You begin to feel healed by the slug.",
                    WearsOff: "You feel the slug spirit depart.",
                }
                && lib2.FindByBaseName("Slugs Healing X") is { Name: "Slug's Healing" }
                && lib2.Spells.All(x => x.Name != "Slugs Healing")
                && SpellLibrary.BarTrigger(lib2.FindByName("Slugs Healing")!, spokenWarning: false) is
                { } slugsBar
                && slugsBar.StartPattern == System.Text.RegularExpressions.Regex
                    .Escape("You begin to feel healed by the slug.")
                && SpellLibrary.TriggerCategory(lib2.FindByName("Slugs Healing")!) == "HoTs");

            // The 27 Dec sweep: the spells the Companion scrape never carried (no "cast on you" line).
            {
                var primal = lib2.FindByName("Primal Remedy");
                var burn = lib2.FindByName("Burnout III");
                var petBar = primal is null ? null : SpellLibrary.PetBarTrigger(primal, spokenWarning: false);
                // Frenzied Burnout (28 Dec — the magician's AA pet buff; rig log: 203 casts, "Kabobtik enters an accelerated frenzy.",
                // "Your pet's Frenzied Burnout I spell has worn off."; 66 s is the game's own tooltip, the learner stretches it).
                var frenzied = lib2.FindByName("Frenzied Burnout");
                var frenziedBar = frenzied is null ? null : SpellLibrary.PetBarTrigger(frenzied, spokenWarning: false);
                Check("library: Frenzied Burnout is a pet-only 66 s haste — its bar starts on the pet's \"enters an accelerated frenzy\" and ends on the pet's wear-off at any rank",
                    frenzied is { Effect: "Haste", DurationSec: 66 } && SpellLibrary.PetOnly(frenzied)
                    && frenziedBar is { OnPet: true, DurationSeconds: 66, EndPattern: not null }
                    && new System.Text.RegularExpressions.Regex(frenziedBar.StartPattern).Match("Kabobtik enters an accelerated frenzy.").Groups["target"].Value == "Kabobtik"
                    && new System.Text.RegularExpressions.Regex(frenziedBar.EndPattern).IsMatch("Your pet's Frenzied Burnout I spell has worn off.")
                    && new System.Text.RegularExpressions.Regex(frenziedBar.EndPattern).IsMatch("Your pet's Frenzied Burnout spell has worn off."));
                Check("sweep: 1,919 spells — Primal Remedy is a 30 s pet heal over time whose bar starts on the pet's landing, Burnout III a pet-only haste, Gate travel; a pet-only buff offers no bar on yourself",
                    lib2.Spells.Count == 1919
                    && primal is { Effect: "Heal over time", DurationSec: 30, Tick: 120, Ticks: 5, Mana: 200, Classes: "MAG 44" }
                    && SpellLibrary.PetOnly(primal) && petBar is { OnPet: true, DurationSeconds: 30 }
                    && new System.Text.RegularExpressions.Regex(petBar.StartPattern).Match("Jentik is infused with the primal elements.") is { Success: true } pm && pm.Groups["target"].Value == "Jentik"
                    && new System.Text.RegularExpressions.Regex(petBar.StartPattern).Match("Thorrak`s warder is infused with the primal elements.").Groups["target"].Value == "Thorrak`s warder"
                    && burn is { Effect: "Haste", DurationSec: 3600 } && SpellLibrary.PetOnly(burn)
                    && lib2.FindByName("Gate") is { Effect: "Travel" } gate && !SpellLibrary.PetOnly(gate)
                    && lib2.FindByName("Beguile Undead") is { Effect: "Charm", Bucket: "Debuff", CastOnOther: "Someone moans." }
                    && lib2.FindByName("Spirit of Wolf") is { } sow && !SpellLibrary.PetOnly(sow));
                // Owner, 30 Dec: "primal remedy (pet hot) should be green bar as a healing spell".
                var oldPrimal = new Models.TriggerDefinition { Id = "lib-pet-primal-remedy", Name = "Primal Remedy", Category = "Pet", OnPet = true, StartPattern = petBar?.StartPattern ?? "", EndPattern = petBar?.EndPattern };
                var oldBurn = new Models.TriggerDefinition { Id = "lib-pet-burnout-iii", Name = "Burnout III", Category = "Pet", OnPet = true, StartPattern = "x" };
                int petMended = lib2.HealLibraryTriggers(new[] { oldPrimal, oldBurn });
                Check("pet HoT: Primal Remedy's pet bar is a healing bar — green and 1.4× tall — a haste on the pet stays orange, and a bar made before is mended on load",
                    petBar is { Category: "Pet HoTs", OnPet: true }
                    && TriggerColors.For(petBar) == TriggerColors.Heal
                    && TriggerColors.ForCategory("Pet") == TriggerColors.Pet
                    && burn is not null && SpellLibrary.PetBarTrigger(burn, spokenWarning: false) is { Category: "Pet" }
                    && petMended == 1 && oldPrimal.Category == "Pet HoTs" && oldBurn.Category == "Pet"
                    && lib2.HealLibraryTriggers(new[] { oldPrimal, oldBurn }) == 0
                    && ViewModels.TimerBarViewModel.CreateTimer("k", "Primal Remedy — Jentik", "Pet HoTs", 30, DateTime.Now.AddSeconds(30),
                        new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.Green), 0, false, null, null).HeightScale == 1.4);
                var lava = new Models.TriggerDefinition { Id = "lib-shield-of-lava", Name = "Shield of Lava", Category = "Buffs", StartPattern = Esc("You are enveloped in lava."), EndPattern = Esc("The flames die down.") };
                var harm = new Models.TriggerDefinition { Id = "lib-harmshield", Name = "Harmshield", Category = "Buffs", StartPattern = Esc("You no longer feel pain."), EndPattern = Esc("Your invulnerability fades. || where_to_obtain = Necromancer Spell Vendors Shadow Knight Spell Vendors") };
                var mine = new Models.TriggerDefinition { Id = "lib-shield-of-flame", Name = "Shield of Flame", Category = "Buffs", StartPattern = "my own pattern" };
                int healed = lib2.HealLibraryTriggers(new[] { lava, harm, mine });
                Check("sweep: lines the rig log contradicts are mended in the library and in triggers made from it — Shield of Lava lands BY lava, Harmshield's fade loses its scrape junk, a hand-written pattern is left alone",
                    lib2.FindByName("Shield of Lava") is { CastOnYou: "You are enveloped by lava." }
                    && lib2.FindByName("Shield of Flame") is { CastOnYou: "You are enveloped by flame." }
                    && lib2.FindByName("Resist Magic") is { CastOnYou: "You feel resistant to magic." }
                    && healed == 2 && lava.StartPattern == Esc("You are enveloped by lava.") && lava.StartRegex is not null && lava.StartRegex.IsMatch("You are enveloped by lava.")
                    && harm.EndPattern == Esc("Your invulnerability fades.")
                    && mine.StartPattern == "my own pattern");
            }

            Check("anchor: library flags the shared haste landing as ambiguous",
                lib2.IsSharedLanding(Esc("You feel much faster."))
                && !lib2.IsSharedLanding("not a spell line at all"));

            // A zero-duration detrimental is an instant nuke/lifetap — its
            // landing must never open an enemy-DoT bar (Siphon Life field
            // report); real duration-carrying debuffs still arm.
            Check("dots: a zero-duration detrimental (Siphon Life) never arms a bar",
                lib2.OtherLanding("Siphon Life") is null
                && lib2.OtherLanding("Togor's Insects") is { Detrimental: true });

            // Condition badges: fear/charm/mez landings derive from the
            // library's wear-off families; STUN rides the game's own state
            // pair alone — "You are stunned!" / "You are no longer stunned."
            // (measured 488/488 across the real logs; spell-flavor landings
            // like "sudden force" also fire for stunless knockbacks).
            var cw = new ConditionWatcher(lib2);
            Check("conditions: stun is the state pair alone, the rest derive from the library",
                cw.LandingCount(ConditionWatcher.Stunned) == 1
                && cw.LandingCount(ConditionWatcher.Feared) > 3
                && cw.LandingCount(ConditionWatcher.Charmed) > 0
                && cw.LandingCount(ConditionWatcher.Mezzed) > 3);
            cw.ProcessLine($"[{AT(0)}] You are struck by a sudden force.");
            Check("conditions: a stunless knockback raises NOTHING",
                cw.Active(new DateTime(2026, 8, 10, 23, 0, 5)).Count == 0);
            cw.ProcessLine($"[{AT(3)}] You are stunned!"); // the state line, spell and melee alike
            Check("conditions: the stun state line raises the badge",
                cw.Active(new DateTime(2026, 8, 10, 23, 0, 4)) is [{ Kind: ConditionWatcher.Stunned }]);
            cw.ProcessLine($"[{AT(6)}] You are no longer stunned.");
            Check("conditions: the wear-off line clears it",
                cw.Active(new DateTime(2026, 8, 10, 23, 0, 7)).Count == 0);
            cw.ProcessLine($"[{AT(10)}] You freeze in terror.");
            cw.ProcessLine($"[{AT(11)}] You have been charmed.");
            Check("conditions: fear + charm stack, oldest first",
                cw.Active(new DateTime(2026, 8, 10, 23, 0, 12)) is
                    [{ Kind: ConditionWatcher.Feared }, { Kind: ConditionWatcher.Charmed }]);
            cw.ProcessLine($"[{AT(20)}] You have been slain by a gnoll reaver!");
            Check("conditions: death clears everything",
                cw.Active(new DateTime(2026, 8, 10, 23, 0, 21)).Count == 0);
            cw.ProcessLine($"[{AT(30)}] Your muscles scream with strength.");
            cw.ProcessLine($"[{AT(30)}] Your body screams with the power of an Avatar.");
            Check("conditions: scream-flavored BUFFS never raise a badge",
                cw.Active(new DateTime(2026, 8, 10, 23, 0, 31)).Count == 0);
            cw.ProcessLine($"[{AT(40)}] You are stunned!");
            Check("conditions: hygiene cap culls an eaten stun wear-off (30s)",
                cw.Active(new DateTime(2026, 8, 10, 23, 0, 45)).Count == 1
                && cw.Active(new DateTime(2026, 8, 10, 23, 1, 20)).Count == 0);
            cw.ProcessLine($"[{AT(90)}] Your mind fills with fear.");
            cw.ProcessLine($"[{AT(95)}] You have entered The Plane of Hate.");
            Check("conditions: zoning clears the badges",
                cw.Active(new DateTime(2026, 8, 10, 23, 1, 36)).Count == 0);
            // Moment flashes: YOUR broken/bounced casts only — pets' and
            // groupmates' spells ("Xarer's", "Gonartik's") stay silent.
            cw.ProcessLine($"[{AT(100)}] Your Siphon Life spell is interrupted.");
            cw.ProcessLine($"[{AT(100)}] Xarer's Frost Dagger spell is interrupted.");
            Check("conditions: YOUR interrupt flashes, then expires (a pet's never shows)",
                cw.Active(new DateTime(2026, 8, 10, 23, 1, 41)) is
                    [{ Kind: ConditionWatcher.Interrupted, Detail: "Siphon Life" }]
                && cw.Active(new DateTime(2026, 8, 10, 23, 1, 45)).Count == 0);
            cw.ProcessLine($"[{AT(110)}] A froglok shin knight resisted your Ignite!");
            cw.ProcessLine($"[{AT(110)}] A ghoul assassin resisted Gonartik's Drowsy!");
            Check("conditions: YOUR resist flashes with the spell (a pet's never)",
                cw.Active(new DateTime(2026, 8, 10, 23, 1, 51)) is
                    [{ Kind: ConditionWatcher.Resisted, Detail: "Ignite" }]
                && cw.Active(new DateTime(2026, 8, 10, 23, 1, 55)).Count == 0);
            // Damage shield warning (30 Dec): a mob's shield on you — and, when asked, on your pets.
            {
                var ds = new DamageShieldWatch { Threshold = 20, IsPet = n => n == "Thorrak`s warder" };
                var said = new List<string>();
                ds.Warned += v => said.Add($"{v.Mob} {v.Damage} {v.Who}");
                DateTime DT(int s) => new DateTime(2026, 8, 10, 23, 0, 0).AddSeconds(s);
                ds.ProcessLine($"[{AT(200)}] YOU are pierced by a Teir`Dal ranger's thorns for 10 points of non-melee damage!");
                ds.ProcessLine($"[{AT(200)}] a lava guardian is burned by YOUR flames for 60 points of non-melee damage.");
                ds.ProcessLine($"[{AT(200)}] Thorrak`s warder is burned by a kobold's flames for 30 points of non-melee damage.");
                ds.ProcessLine($"[{AT(200)}] a lava guardian is burned by Thorrak`s warder's flames for 44 points of non-melee damage.");
                Check("damage shield: a hit under the trigger value, your own shield on a mob, a pet's hit while pets are off and a pet's shield open nothing",
                    ds.Active(DT(200)).Count == 0 && said.Count == 0);
                ds.ProcessLine($"[{AT(201)}] YOU are burned by a lava guardian's flames for 36 points of non-melee damage!");
                ds.ProcessLine($"[{AT(202)}] YOU are burned by a lava guardian's flames for 50 points of non-melee damage!");
                ds.ProcessLine($"[{AT(203)}] YOU are burned by a lava guardian's flames for 41 points of non-melee damage!");
                Check("damage shield: a mob's shield at the trigger value or more is a badge with its biggest hit — and ONE notice, not one per swing",
                    ds.Active(DT(203)) is [{ Mob: "a lava guardian", Damage: 50, Kind: "flames", Who: "you" }]
                    && said is ["a lava guardian 36 you"]);
                ds.Pets = true;
                ds.ProcessLine($"[{AT(204)}] Thorrak`s warder is burned by a lava guardian's flames for 50 points of non-melee damage.");
                ds.ProcessLine($"[{AT(204)}] Thorrak`s warder is pierced by Lord of Ire's thorns for 24 points of non-melee damage.");
                ds.ProcessLine($"[{AT(204)}] Kibarn is pierced by Lord of Ire's thorns for 99 points of non-melee damage.");
                Check("damage shield: with pets on the badge says who — you + pet on one mob, pet on another, the hardest shield first; someone else's pet counts for nothing",
                    ds.Active(DT(205)) is [{ Mob: "a lava guardian", Who: "you + pet" }, { Mob: "Lord of Ire", Damage: 24, Kind: "thorns", Who: "pet" }]
                    && said.Count == 2 && said[1] == "Lord of Ire 24 pet");
                ds.ProcessLine($"[{AT(206)}] You have slain a lava guardian!");
                Check("damage shield: the mob's death takes its badge, 10 quiet seconds take the other",
                    ds.Active(DT(206)) is [{ Mob: "Lord of Ire" }] && ds.Active(DT(215)).Count == 0);
                ds.ProcessLine($"[{AT(220)}] YOU are pierced by Lord of Ire's thorns for 24 points of non-melee damage!");
                ds.ProcessLine($"[{AT(290)}] YOU are pierced by Lord of Ire's thorns for 24 points of non-melee damage!");
                Check("damage shield: the same mob back within a minute shows its badge without a second notice, a minute later it speaks again; zoning clears",
                    said.Count == 3 && ds.Active(DT(290)).Count == 1);
                ds.ProcessLine($"[{AT(291)}] You have entered Nagafen's Lair.");
                ds.Enabled = false;
                ds.ProcessLine($"[{AT(292)}] YOU are burned by a lava guardian's flames for 50 points of non-melee damage!");
                Check("damage shield: switched off it reads nothing", ds.Active(DT(292)).Count == 0 && said.Count == 3);
            }

            // Catch-up starts at today's first line (30 Dec): found by halving, never past it.
            {
                string dayLog = Path.Combine(Path.GetTempPath(), "eql_logday_" + Guid.NewGuid().ToString("N") + ".txt");
                try
                {
                    var sbDay = new System.Text.StringBuilder();
                    long trueStart = 0;
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    for (int d = 0; d < 3; d++)
                    {
                        var day0 = new DateTime(2026, 12, 28 + d, 18, 0, 0);
                        if (d == 2) trueStart = System.Text.Encoding.UTF8.GetByteCount(sbDay.ToString());
                        for (int i = 0; i < 4000; i++)
                        {
                            sbDay.Append('[').Append(day0.AddSeconds(i).ToString("ddd MMM dd HH:mm:ss yyyy", inv))
                                 .Append("] You slash a kobold for ").Append(i).Append(" points of damage.\n");
                            if (i % 500 == 0) sbDay.Append("a line with no clock at all\n");
                        }
                    }
                    File.WriteAllText(dayLog, sbDay.ToString());
                    int CountFrom(long from, DateTime day)
                    {
                        using var f = new FileStream(dayLog, FileMode.Open, FileAccess.Read);
                        f.Seek(from, SeekOrigin.Begin);
                        using var r = new StreamReader(f);
                        if (from > 0) r.ReadLine();
                        int c = 0; string? l;
                        while ((l = r.ReadLine()) is not null)
                            if (EQLOverlay.MainWindow.TryParseLineTime(l, out var lt) && lt.Date == day) c++;
                        return c;
                    }
                    long found, early, never;
                    using (var f = new FileStream(dayLog, FileMode.Open, FileAccess.Read))
                    {
                        found = LogDay.StartOf(f, new DateTime(2026, 12, 30), EQLOverlay.MainWindow.TryParseLineTime);
                        early = LogDay.StartOf(f, new DateTime(2026, 12, 28), EQLOverlay.MainWindow.TryParseLineTime);
                        never = LogDay.StartOf(f, new DateTime(2026, 12, 31), EQLOverlay.MainWindow.TryParseLineTime);
                    }
                    Check("catch-up: today's first line is found by halving — at or just before it, never past it, and every line of the day is read from there",
                        found > 0 && found < trueStart && trueStart - found <= LogDay.Window + 1
                        && CountFrom(found, new DateTime(2026, 12, 30)) == 4000);
                    Check("catch-up: a log that begins on the day is read from its top; a day the log has not reached leaves only its tail to read",
                        early == 0 && CountFrom(early, new DateTime(2026, 12, 28)) == 4000
                        && new FileInfo(dayLog).Length - never <= LogDay.Window + 1);
                }
                finally { try { File.Delete(dayLog); } catch { } }
            }

            var dur = new SpellDurations(new ConfigService(), lib2, durPath);
            Check("durations: rank suffix pools",
                SpellDurations.BaseKey("Mesmerization VII") == "mesmerization"
                && SpellDurations.BaseKey("Quickness II") == SpellDurations.BaseKey("Quickness"));
            string T(int s) => new DateTime(2026, 8, 9, 20, 0, 0).AddSeconds(s)
                .ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture);
            dur.ProcessLine($"[{T(0)}] You begin casting Spirit of Wolf.");
            dur.ProcessLine($"[{T(3)}] You feel the spirit of wolf enter you.");
            dur.ProcessLine($"[{T(2403)}] The spirit of wolf leaves you.");
            Check("durations: full cycle mints a 2400s sample",
                dur.LearnedMaxSeconds("Spirit of Wolf") is double d1 && Math.Abs(d1 - 2400) < 0.01);
            // Ranked cast of a corrected spell: "Slugs Healing V" resolves to
            // the library's base entry, so the observed landing/fade pair mints.
            dur.ProcessLine($"[{T(9000)}] You begin casting Slug's Healing V.");
            dur.ProcessLine($"[{T(9006)}] You begin to feel healed by the slug.");
            dur.ProcessLine($"[{T(9047)}] You feel the slug spirit depart.");
            Check("durations: ranked cast of a corrected spell mints a sample",
                dur.LearnedMaxSeconds("Slug's Healing") is double slugSec && Math.Abs(slugSec - 41) < 0.01);
            dur.ProcessLine($"[{T(3000)}] You begin casting Spirit of Wolf.");
            dur.ProcessLine($"[{T(3003)}] You feel the spirit of wolf enter you.");
            dur.ProcessLine($"[{T(3100)}] The spirit of wolf leaves you.");
            Check("durations: an early break never lowers the estimate",
                dur.LearnedMaxSeconds("Spirit of Wolf") is double d2 && Math.Abs(d2 - 2400) < 0.01);
            dur.ProcessLine($"[{T(4000)}] You feel the spirit of wolf enter you."); // no cast anchor
            dur.ProcessLine($"[{T(4100)}] The spirit of wolf leaves you.");
            Check("durations: unanchored broadcast teaches nothing",
                dur.SampleCount("Spirit of Wolf") == 2);
            dur.ProcessLine($"[{T(5000)}] You begin casting Spirit of Wolf.");
            dur.ProcessLine($"[{T(5003)}] You feel the spirit of wolf enter you.");
            dur.ProcessLine($"[{T(5050)}] You died.");
            dur.ProcessLine($"[{T(5100)}] The spirit of wolf leaves you.");
            Check("durations: death contaminates the open cycle",
                dur.SampleCount("Spirit of Wolf") == 2);
            dur.ProcessLine($"[{T(6000)}] You begin casting Spirit of Wolf.");
            dur.ProcessLine($"[{T(6003)}] You feel the spirit of wolf enter you.");
            dur.ProcessLine($"[{T(6050)}] LOADING, PLEASE WAIT...");
            dur.ProcessLine($"[{T(9000)}] The spirit of wolf leaves you.");
            Check("durations: zoning contaminates (buff timers pause while zoning)",
                dur.SampleCount("Spirit of Wolf") == 2);
            dur.ProcessLine($"[{T(10000)}] You begin casting Spirit of Wolf.");
            dur.ProcessLine($"[{T(10003)}] You feel the spirit of wolf enter you.");
            dur.ProcessLine($"[{T(10500)}] You feel the spirit of wolf enter you."); // external re-haste
            dur.ProcessLine($"[{T(12403)}] The spirit of wolf leaves you.");
            Check("durations: an external re-land contaminates the cycle",
                dur.SampleCount("Spirit of Wolf") == 2);
            // Owner's Puma (22 Sep): Spirit of the Puma on himself, then on the
            // pet 6 s later — the second cast of the same spell used to read as
            // a re-cast and discard his own cycle, so Puma never learned.
            dur.ProcessLine($"[{T(13000)}] You begin casting Spirit of the Puma X.");
            dur.ProcessLine($"[{T(13002)}] You begin to snarl as your features become feline.");
            dur.ProcessLine($"[{T(13006)}] You begin casting Spirit of the Puma X.");
            dur.ProcessLine($"[{T(13008)}] Jobtik growls with the spirit of the puma.");
            dur.ProcessLine($"[{T(13212)}] The spirit of the puma departs.");
            Check("durations: the pet cast right after your own leaves your cycle alone (210 s learned)",
                dur.LearnedMaxSeconds("Spirit of the Puma") is double pumaSec && Math.Abs(pumaSec - 210) < 0.01);
            dur.ProcessLine($"[{T(13218)}] Your pet's Spirit of the Puma spell has worn off.");
            Check("durations: the pet's own wear-off mints a sample into the same pool",
                dur.SampleCount("Spirit of the Puma") == 2);
            dur.ProcessLine($"[{T(14000)}] You begin casting Spirit of the Puma X.");
            dur.ProcessLine($"[{T(14002)}] You begin to snarl as your features become feline.");
            dur.ProcessLine($"[{T(14100)}] You begin casting Spirit of the Puma X.");
            dur.ProcessLine($"[{T(14102)}] You begin to snarl as your features become feline.");
            dur.ProcessLine($"[{T(14302)}] The spirit of the puma departs.");
            Check("durations: a re-cast that LANDS on you still refreshes — one 200 s sample, never a 300 s one",
                dur.SampleCount("Spirit of the Puma") == 3
                && dur.ObservedMaxSeconds("Spirit of the Puma") is double pumaMax && Math.Abs(pumaMax - 210) < 0.01);
            dur.ProcessLine($"[{T(15000)}] You begin casting Spirit of the Puma X.");
            dur.ProcessLine($"[{T(15002)}] Jobtik growls with the spirit of the puma.");
            dur.ProcessLine($"[{T(15100)}] Jobtik growls with the spirit of the puma."); // a groupmate re-buffed the pet
            dur.ProcessLine($"[{T(15400)}] Your pet's Spirit of the Puma spell has worn off.");
            Check("durations: another caster refreshing the pet contaminates the pet cycle",
                dur.SampleCount("Spirit of the Puma") == 3);
            // Owner's Primal Remedy (27 Dec): its landing names nobody as "Someone …", the learner read
            // only "Target …" — so the pet bar overran its 30 s and nothing was ever learned.
            dur.ProcessLine($"[{T(15500)}] You begin casting Primal Remedy X.");
            dur.ProcessLine($"[{T(15504)}] Jobtik is infused with the primal elements.");
            dur.ProcessLine($"[{T(15549)}] Your pet's Primal Remedy X spell has worn off.");
            Check("durations: a pet-only spell with a 'Someone …' landing learns from the pet's wear-off (Primal Remedy X ran 45 s)",
                dur.SampleCount("Primal Remedy") == 1 && dur.LearnedMaxSeconds("Primal Remedy") is double remedy && Math.Abs(remedy - 45) < 0.01);
            dur.ProcessLine($"[{T(16000)}] You begin casting Spirit of the Puma X.");
            dur.ProcessLine($"[{T(16002)}] You begin to snarl as your features become feline.");
            dur.ProcessLine($"[{T(16010)}] You begin casting Spirit of the Puma X."); // interrupted — nothing lands
            dur.ProcessLine($"[{T(16212)}] The spirit of the puma departs.");
            Check("durations: an interrupted re-cast leaves your cycle alone too",
                dur.SampleCount("Spirit of the Puma") == 4);

            // The estimate CHANGE (22 Sep): announced once, remembered, worn once
            // by the next bar — and never for whole-second jitter.
            var pumaChange = dur.LastChange("Spirit of the Puma");
            Check("durations: the first Puma sample is remembered as a change from nothing",
                pumaChange is { From: null, To: 210 } && dur.ConsumeFresh("Spirit of the Puma") && !dur.ConsumeFresh("Spirit of the Puma"));
            int moves = 0;
            dur.EstimateChanged += (_, _, _, _) => moves++;
            dur.ProcessLine($"[{T(17000)}] You begin casting Spirit of the Puma X.");
            dur.ProcessLine($"[{T(17002)}] You begin to snarl as your features become feline.");
            dur.ProcessLine($"[{T(17213)}] The spirit of the puma departs.");   // 211 s
            dur.ProcessLine($"[{T(18000)}] You begin casting Spirit of the Puma X.");
            dur.ProcessLine($"[{T(18002)}] You begin to snarl as your features become feline.");
            dur.ProcessLine($"[{T(18211)}] The spirit of the puma departs.");   // 209 s
            Check("durations: ±1–2 s of log jitter moves nothing (tolerance max(3 s, 2 %))",
                moves == 0 && dur.LastChange("Spirit of the Puma") is { To: 210 } && !dur.ConsumeFresh("Spirit of the Puma")
                && Math.Abs(SpellDurations.ChangeTolerance(210) - 4.2) < 0.01 && SpellDurations.ChangeTolerance(60) == 3);
            dur.ProcessLine($"[{T(19000)}] You begin casting Spirit of the Puma X.");
            dur.ProcessLine($"[{T(19002)}] You begin to snarl as your features become feline.");
            dur.ProcessLine($"[{T(19262)}] The spirit of the puma departs.");   // 260 s — the rank X duration
            Check("durations: a real jump announces once, remembers from→to, and the next bar is fresh once",
                moves == 1 && dur.LastChange("Spirit of the Puma") is { From: 211, To: 260 }
                && dur.ConsumeFresh("Spirit of the Puma") && !dur.ConsumeFresh("Spirit of the Puma")
                && dur.SamplesFor("Spirit of the Puma").Count == 7);
            Check("durations: the bar carries the fresh flag",
                ViewModels.TimerBarViewModel.CreateTimer("k", "n", "Buff", 10, DateTime.Now.AddSeconds(10), System.Windows.Media.Brushes.SteelBlue, 0, false, null, null, learnedFresh: true).IsFresh
                && !ViewModels.TimerBarViewModel.CreateTimer("k", "n", "Buff", 10, DateTime.Now.AddSeconds(10), System.Windows.Media.Brushes.SteelBlue, 0, false, null, null).IsFresh);

            // The library floor (owner ruling, Chloroplast): the regen family
            // shares its landing/wear-off sentences, so cycles can close SHORT
            // — a learned figure below the library's stated duration is
            // pollution and stays silent. The evidence remains visible.
            dur.ProcessLine($"[{T(20000)}] You begin casting Chloroplast.");
            dur.ProcessLine($"[{T(20005)}] You begin to regenerate.");
            dur.ProcessLine($"[{T(20261)}] You have stopped regenerating.");
            Check("durations: a sample below the library's duration is ignored",
                dur.LearnedMaxSeconds("Chloroplast") is null
                && dur.ObservedMaxSeconds("Chloroplast") is double chloroRaw
                && Math.Abs(chloroRaw - 256) < 0.01
                && dur.LibraryFloorSeconds("Chloroplast") == 960);
            dur.ProcessLine($"[{T(30000)}] You begin casting Chloroplast.");
            dur.ProcessLine($"[{T(30005)}] You begin to regenerate.");
            dur.ProcessLine($"[{T(31085)}] You have stopped regenerating.");
            Check("durations: a genuine extension past the library still teaches",
                dur.LearnedMaxSeconds("Chloroplast") is double chloroSec
                && Math.Abs(chloroSec - 1080) < 0.01);
            dur.Forget("Chloroplast");
            Check("durations: Forget wipes one spell and only that spell",
                dur.ObservedMaxSeconds("Chloroplast") is null
                && dur.SampleCount("Spirit of Wolf") == 2);

            var dur2 = new SpellDurations(new ConfigService(), lib2, durPath);
            Check("durations: samples persist across restarts",
                dur2.LearnedMaxSeconds("Spirit of Wolf") is double d3 && Math.Abs(d3 - 2400) < 0.01);
            dur2.ProcessLine($"[{T(0)}] You begin casting Spirit of Wolf.");
            dur2.ProcessLine($"[{T(3)}] You feel the spirit of wolf enter you.");
            dur2.ProcessLine($"[{T(2403)}] The spirit of wolf leaves you.");
            Check("durations: a replayed line never double-counts (reparse-safe)",
                dur2.SampleCount("Spirit of Wolf") == 2);
            File.Delete(durPath);

            // Engine: a learned duration EXTENDS a bar; the configured value is a floor.
            var learnCfg = new Models.AppConfig();
            learnCfg.Triggers.Add(new Models.TriggerDefinition
            {
                Id = "qk3", Name = "Quickness", Category = "Buffs",
                StartPattern = @"^Your feet move faster\.", DurationSeconds = 60,
            });
            foreach (var t in learnCfg.Triggers) ConfigService.CompileOne(t);
            var learnEngine = new TriggerEngine(learnCfg, new AlertService())
            {
                LearnedDuration = name => name == "Quickness" ? 90 : null,
            };
            string NowTs() => DateTime.Now.ToString("ddd MMM dd HH:mm:ss yyyy",
                System.Globalization.CultureInfo.InvariantCulture);
            learnEngine.ProcessLine($"[{NowTs()}] Your feet move faster.");
            Check("engine: learned duration extends the bar",
                learnEngine.Bars.Count == 1 && learnEngine.Bars[0].RemainingSeconds > 80);
            learnEngine.LearnedDuration = _ => 30; // estimate corrected downward
            learnEngine.ProcessLine($"[{NowTs()}] Your feet move faster.");
            double restartRemaining = (learnEngine.Bars[0].EndTimeLocal - DateTime.Now).TotalSeconds;
            Check("engine: auto-learn refresh follows a corrected estimate",
                restartRemaining is > 25 and <= 31);

            // Loot-per-kill: drops pin to the most recent kill of their mob
            // within the window; strangers/late loot don't; backfill is guarded.
            string rkPath = Path.Combine(Path.GetTempPath(), "eql_rk_test.json");
            File.Delete(rkPath);
            var rk2 = new RaidKills(new ConfigService(), rkPath);
            var killAt = new DateTime(2026, 8, 9, 21, 0, 0);
            rk2.ProcessLine("[x] Lady Vox has been slain by Johan!", killAt);
            Check("kill loot: kept drop attaches to the kill",
                rk2.AttributeLoot(new LootTracker.LootEntry(killAt.AddMinutes(2),
                    "Mystic Cloak", "Lady Vox", "Permafrost", LootTracker.LootKind.Kept))
                && rk2.KillsFor("Lady Vox")[0].Items is [{ Item: "Mystic Cloak", Count: 1 }]);
            Check("kill loot: same item aggregates its count",
                rk2.AttributeLoot(new LootTracker.LootEntry(killAt.AddMinutes(3),
                    "Mystic Cloak", "Lady Vox", "Permafrost", LootTracker.LootKind.Kept))
                && rk2.KillsFor("Lady Vox")[0].Items is [{ Count: 2 }]);
            Check("kill loot: unlisted mob is ignored",
                !rk2.AttributeLoot(new LootTracker.LootEntry(killAt.AddMinutes(2),
                    "Bone Chips", "a rat", "Permafrost", LootTracker.LootKind.Kept)));
            Check("kill loot: loot outside the window is ignored",
                !rk2.AttributeLoot(new LootTracker.LootEntry(killAt.AddHours(2),
                    "Late Item", "Lady Vox", "Permafrost", LootTracker.LootKind.Kept)));
            rk2.BackfillLoot(new[] { new LootTracker.LootEntry(killAt.AddMinutes(4),
                "Backfill Item", "Lady Vox", "Permafrost", LootTracker.LootKind.Kept) });
            Check("kill loot: backfill skips once items exist",
                rk2.KillsFor("Lady Vox")[0].Items.All(i => i.Item != "Backfill Item"));

            // Fight link: an archived raid fight stamps its kill with the
            // time-to-kill + the history key; "+N" multi-pull labels resolve.
            Check("fight link: labels resolve raid targets",
                rk2.IsTarget("Lady Vox") && rk2.IsTarget("Lady Vox +2") && !rk2.IsTarget("a rat"));
            Check("fight link: fight stamps TTK onto the kill",
                rk2.AttachFight("Lady Vox +1", killAt.AddSeconds(20), 185)
                && rk2.KillsFor("Lady Vox")[0] is { FightSeconds: 185, FightLabel: "Lady Vox +1" }
                && rk2.KillsFor("Lady Vox")[0].FightEndedAt == killAt.AddSeconds(20));
            Check("fight link: unknown label attaches nothing",
                !rk2.AttachFight("a rat +1", killAt, 30));
            Check("fight link: far-away fight attaches nothing",
                !rk2.AttachFight("Lady Vox", killAt.AddHours(3), 60));
            File.Delete(rkPath);

            // Type-owned colors (2.9): the category keyword decides — and the
            // order traps matter ("Debuffs" contains "buff", "HoTs" ≠ "DoTs").
            Check("colors: buffs blue / hots green / dots red / debuffs yellow",
                TriggerColors.ForCategory("Buffs") == TriggerColors.Buff
                && TriggerColors.ForCategory("HoTs") == TriggerColors.Heal
                && TriggerColors.ForCategory("Heals over time") == TriggerColors.Heal
                && TriggerColors.ForCategory("DoTs") == TriggerColors.Dot
                && TriggerColors.ForCategory("Debuffs") == TriggerColors.Debuff
                && TriggerColors.ForCategory("Cooldowns") == TriggerColors.Cooldown
                && TriggerColors.ForCategory("Whatever") == TriggerColors.Other);
            Check("colors: panels override — flash amber, repop teal, matrices typed",
                TriggerColors.For(Models.Panels.Flash, "Buffs") == TriggerColors.Flash
                && TriggerColors.For(Models.Panels.TimerAuto, "") == TriggerColors.Repop
                && TriggerColors.For(Models.Panels.SelfBuffs, "") == TriggerColors.Buff
                && TriggerColors.For(Models.Panels.TargetDebuffs, "") == TriggerColors.Debuff);

            // Alert migration: pre-2.11 configs carried ONE speak/sound payload
            // gated by SpeakEnabled + AtSeconds/OnExpire — they map onto the
            // two-notice model (warn before fade / notify at fade).
            var vt = new Models.AppConfig();
            vt.Triggers.Add(new Models.TriggerDefinition
            {
                Id = "v1", Name = "Voiced", StartPattern = @"^A voice\.", DurationSeconds = 30,
                Alert = new Models.AlertConfig { Speak = "hello", AtSeconds = 5 },
            });
            vt.Triggers.Add(new Models.TriggerDefinition
            {
                Id = "v2", Name = "Muted", StartPattern = @"^A silence\.", DurationSeconds = 30,
                Alert = new Models.AlertConfig { Speak = "hello", AtSeconds = 5, SpeakEnabled = false },
            });
            vt.Triggers.Add(new Models.TriggerDefinition
            {
                Id = "v3", Name = "Chimed", StartPattern = @"^A chime\.", DurationSeconds = 30,
                Alert = new Models.AlertConfig
                    { Sound = @"C:\Windows\Media\chimes.wav", AtSeconds = 5, SpeakEnabled = false },
            });
            foreach (var t in vt.Triggers) ConfigService.CompileOne(t);
            var vtEng = new TriggerEngine(vt, new AlertService());
            vtEng.ProcessLine($"[{AT(0)}] A voice.");
            vtEng.ProcessLine($"[{AT(0)}] A silence.");
            vtEng.ProcessLine($"[{AT(0)}] A chime.");
            Check("alerts: legacy timed speak migrates to the pre-fade notice",
                vtEng.Bars.First(b => b.Name == "Voiced").AlertSpeak == "hello"
                && vtEng.Bars.First(b => b.Name == "Voiced").AlertAtSeconds == 5);
            Check("alerts: legacy voice-off keeps the phrase but disables the notice",
                vtEng.Bars.First(b => b.Name == "Muted").AlertSpeak is null
                && vtEng.Bars.First(b => b.Name == "Muted").AlertAtSeconds == 0
                && vt.Triggers[1].Alert!.Speak == "hello");
            Check("alerts: legacy sound-only migrates to a sound-mode notice",
                vt.Triggers[2].Alert is { WarnEnabled: true, WarnMode: Models.AlertConfig.ModeSound }
                && vtEng.Bars.First(b => b.Name == "Chimed").AlertSound == @"C:\Windows\Media\chimes.wav"
                && vtEng.Bars.First(b => b.Name == "Chimed").AlertSpeak is null);

            // The two notices carry independent payloads to the bar.
            var two = new Models.AppConfig();
            two.Triggers.Add(new Models.TriggerDefinition
            {
                Id = "t2", Name = "Twofold", StartPattern = @"^Twofold lands\.", DurationSeconds = 30,
                Alert = new Models.AlertConfig
                {
                    WarnEnabled = true, AtSeconds = 10,
                    WarnMode = Models.AlertConfig.ModeSpeak, Speak = "twofold ending",
                    FadedEnabled = true,
                    FadedMode = Models.AlertConfig.ModeSpeak, FadedSpeak = "twofold gone",
                },
            });
            foreach (var t in two.Triggers) ConfigService.CompileOne(t);
            var twoEng = new TriggerEngine(two, new AlertService());
            twoEng.ProcessLine($"[{AT(0)}] Twofold lands.");
            var twoBar = twoEng.Bars.First(b => b.Name == "Twofold");
            Check("alerts: warn and faded notices carry separate payloads",
                twoBar.AlertSpeak == "twofold ending" && twoBar.AlertAtSeconds == 10
                && twoBar.AlertOnExpire && twoBar.AlertFadedSpeak == "twofold gone");
            Check("voice: library adds arrive with a default pre-fade phrase at 15s",
                SpellLibrary.BarTrigger(lib2.FindByName("Quickness")!, spokenWarning: true) is
                    { Alert: { Speak: "Quickness is about to end", WarnEnabled: true, AtSeconds: 15,
                               WarnMode: Models.AlertConfig.ModeSpeak, FadedEnabled: false } });

            // Merged-log copies: timestamped name keeps base + extension.
            Check("merge copies: timestamped copy name",
                ConfigService.MergedCopyName("eqlog_Thorrak_paineel.txt",
                    new DateTime(2026, 8, 12, 20, 30, 15))
                    == "eqlog_Thorrak_paineel-20260812-203015.txt");

            // Overrun state: a bar with an end pattern grays out at 0 and
            // counts UP until the fade line — "still there, still learning".
            var ov = ViewModels.TimerBarViewModel.CreateTimer("k", "n", "Buffs", 10,
                new DateTime(2026, 8, 11, 12, 0, 10), Brushes.Blue, 0, false, null, null,
                waitsForFade: true);
            ov.Refresh(new DateTime(2026, 8, 11, 12, 0, 11), 5);
            Check("overrun: expired-but-waiting bar reports expired once", ov.IsExpired);
            ov.EnterOverrun();
            ov.Refresh(new DateTime(2026, 8, 11, 12, 0, 24), 5);
            Check("overrun: gray bar counts up and is no longer 'expired'",
                ov.IsOverrun && !ov.IsExpired && ov.RemainingText == "+14s"
                && Math.Abs(ov.OverrunSeconds - 14) < 0.01 && !ov.IsWarning);
            ov.Restart(10, new DateTime(2026, 8, 11, 12, 0, 40));
            Check("overrun: a retrigger returns the bar to a live countdown", !ov.IsOverrun);
            var nf = ViewModels.TimerBarViewModel.CreateTimer("k2", "n2", "Buffs", 10,
                new DateTime(2026, 8, 11, 12, 0, 10), Brushes.Blue, 0, false, null, null);
            nf.Refresh(new DateTime(2026, 8, 11, 12, 0, 11), 5);
            Check("overrun: bars without an end pattern still just expire",
                nf.IsExpired && !nf.WaitsForFade);

            // Learning mode: the gray bar SAYS it's learning, and the cull cap
            // scales with the estimate (a short library value must not vanish
            // the bar while the buff is demonstrably still up).
            var lv = ViewModels.TimerBarViewModel.CreateTimer("k3", "Learner", "Buffs", 600,
                new DateTime(2026, 8, 11, 12, 0, 0), Brushes.Blue, 0, false, null, null,
                waitsForFade: true, learnsDuration: true);
            lv.EnterOverrun();
            lv.Refresh(new DateTime(2026, 8, 11, 12, 1, 30), 5);
            Check("overrun: learning bar labels the count-up",
                lv.RemainingText == "learning +90s");
            Check("overrun: cull cap scales to the bar's own duration",
                Math.Abs(TriggerEngine.OverrunCapFor(lv) - 600) < 0.01
                && Math.Abs(TriggerEngine.OverrunCapFor(ov) - 60) < 0.01);

            // Own death strips buffs (that's also what eats fade lines) — but
            // cooldown bars keep ticking through it.
            var dth = new Models.AppConfig();
            dth.Triggers.Add(new Models.TriggerDefinition
            {
                Id = "b1", Name = "Skin", Category = "Buffs", DurationSeconds = 600,
                StartPattern = @"^Your skin hardens\.",
            });
            dth.Triggers.Add(new Models.TriggerDefinition
            {
                Id = "c1", Name = "Harm Touch", Category = "Cooldowns", DurationSeconds = 1200,
                StartPattern = @"^You begin casting Harm Touch\.", CastAnchored = false,
            });
            foreach (var t in dth.Triggers) ConfigService.CompileOne(t);
            var dthEng = new TriggerEngine(dth, new AlertService());
            dthEng.ProcessLine($"[{AT(0)}] Your skin hardens.");
            dthEng.ProcessLine($"[{AT(1)}] You begin casting Harm Touch.");
            dthEng.ProcessLine($"[{AT(20)}] You have been slain by a gnoll reaver!");
            Check("death: buff bars strip, cooldown bars survive",
                dthEng.Bars.Count == 1 && dthEng.Bars[0].Name == "Harm Touch");

            // A legacy speak phrase with no timing meant "say it when the bar
            // runs out" — it migrates to the faded notice, phrase intact.
            var mute = new Models.TriggerDefinition
            {
                Id = "qk", Name = "Quickness", StartPattern = "x",
                Alert = new Models.AlertConfig { Speak = "Quickness faded" },
            };
            ConfigService.CompileOne(mute);
            Check("alert: legacy speak with no timing becomes the faded notice",
                mute.Alert is { FadedEnabled: true, FadedSpeak: "Quickness faded", WarnEnabled: false });
            var timed = new Models.TriggerDefinition
            {
                Id = "qk2", Name = "Quickness", StartPattern = "x",
                Alert = new Models.AlertConfig { Speak = "fading", AtSeconds = 20 },
            };
            ConfigService.CompileOne(timed);
            Check("alert: legacy timed speak stays a pre-fade notice only",
                timed.Alert is { WarnEnabled: true, AtSeconds: 20, FadedEnabled: false });
            ConfigService.CompileOne(timed); // normalize must be idempotent
            ConfigService.CompileOne(timed);
            Check("alert: normalization is idempotent across recompiles",
                timed.Alert is { WarnEnabled: true, AtSeconds: 20, FadedEnabled: false, Speak: "fading" });

            // Self-update: tag parsing, release-JSON asset picking, compare, copy-swap.
            Check("update: tags parse normalized",
                UpdateService.TryParseVersion("v2.4.0", out var uv) && uv == new Version(2, 4, 0, 0)
                && UpdateService.TryParseVersion("2.10", out var uv2) && uv2 == new Version(2, 10, 0, 0)
                && !UpdateService.TryParseVersion("beta", out _)
                && !UpdateService.TryParseVersion("", out _));
            var rel = UpdateService.ParseRelease(
                """{"tag_name":"v9.9.0","html_url":"https://x/rel","assets":[{"name":"notes.txt","size":5,"browser_download_url":"https://x/n"},{"name":"EQL_Assistant-v9.9.exe","size":123,"browser_download_url":"https://x/e"}]}""");
            Check("update: release json picks the exe asset",
                rel is { AssetName: "EQL_Assistant-v9.9.exe", AssetSize: 123, Tag: "v9.9.0" }
                && rel.Version == new Version(9, 9, 0, 0));
            Check("update: exe-less release is rejected",
                UpdateService.ParseRelease("""{"tag_name":"v9.9.0","assets":[{"name":"a.zip","size":1,"browser_download_url":"u"}]}""") is null);
            Check("update: the startup check waits for an answer only so long — a ready answer is taken, a silent one lets the panels load",
                UpdateService.Within(Task.FromResult("v"), 50).GetAwaiter().GetResult() is { Answered: true, Value: "v" }
                && UpdateService.Within(new TaskCompletionSource<string>().Task, 50).GetAwaiter().GetResult() is { Answered: false, Value: null });
            Check("update: newer/equal compare",
                UpdateService.IsNewer(new Version(99, 0, 0, 0))
                && !UpdateService.IsNewer(UpdateService.CurrentVersion));
            string swapSrc = Path.Combine(Path.GetTempPath(), "eql_swap_src.txt");
            string swapDst = Path.Combine(Path.GetTempPath(), "eql_swap_dst.txt");
            File.WriteAllText(swapSrc, "NEW");
            File.WriteAllText(swapDst, "OLD");
            Check("update: copy-swap overwrites in place",
                UpdateService.CopyWithRetry(swapSrc, swapDst) is null
                && File.ReadAllText(swapDst) == "NEW");
            File.Delete(swapSrc);
            File.Delete(swapDst);

            // Friendly durations (trigger/respawn fields + repop prompts).
            Check("duration: parses all the friendly forms",
                DurationText.Parse("660") == 660
                && DurationText.Parse("11m") == 660
                && DurationText.Parse("9m12s") == 552
                && DurationText.Parse("9:12") == 552
                && DurationText.Parse("1h20m5s") == 4805
                && DurationText.Parse("1:20:05") == 4805
                && DurationText.Parse("90s") == 90);
            Check("duration: junk is rejected",
                DurationText.Parse("") is null
                && DurationText.Parse("banana") is null
                && DurationText.Parse("9:75") is null
                && DurationText.Parse("0") is null);
            Check("duration: compact round-trip",
                DurationText.Compact(660) == "11m"
                && DurationText.Compact(552) == "9m12s"
                && DurationText.Compact(45) == "45s"
                && DurationText.Compact(4805) == "1h20m5s"
                && DurationText.Parse(DurationText.Compact(1200)) == 1200);

            // ---- session stats (XP/AA/motes per hour, Companion design) -------
            {
                var ss = new SessionStats { SelfName = "Thorrak" };
                var s0 = new DateTime(2026, 8, 14, 20, 0, 0);
                string S(int sec) => s0.AddSeconds(sec)
                    .ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture);
                DateTime N(int sec) => s0.AddSeconds(sec);

                Check("stats: mote tier extraction (incl. the tierless member)",
                    SessionStats.MoteTier("Mote of Minor Potential") == "Minor"
                    && SessionStats.MoteTier("Mote of Potential") == "Potential"
                    && SessionStats.MoteTier("Mote of Infinite Potential") == "Infinite"
                    && SessionStats.MoteTier("Fragment of Major Potential") == "Major frag" && SessionStats.MoteTier("Fragment of Potential") == "Potential frag"
                    && SessionStats.MoteName("Major frag") == "Fragment of Major Potential" && SessionStats.MoteName("Potential frag") == "Fragment of Potential"
                    && SessionStats.MoteName("Minor") == "Mote of Minor Potential" && SessionStats.MoteName("Potential") == "Mote of Potential");
                Check("stats: zone name folds place, tier + instance away",
                    SessionStats.ZoneKey("Befallen 3 (Fused)") == "befallen"
                    && SessionStats.ZoneKey("Nagafen's Lair - Solo 4 (Refined)") == "nagafen's lair"
                    && SessionStats.ZoneKey("The Ruins of Old Guk") == "ruins of old guk");

                ss.ProcessLine($"[{S(0)}] Welcome to EverQuest Legends!");
                ss.ProcessLine($"[{S(5)}] You have entered Befallen 3 (Fused).");
                // 30 min of steady killing: 1.5%/kill, one every 100s = 18 kills = 27%.
                for (int i = 0; i < 18; i++)
                    ss.ProcessLine($"[{S(60 + i * 100)}] You gain experience! (1.500%)");
                ss.ProcessLine($"[{S(200)}] You have gained an ability point!  You now have 1 ability point.");
                ss.ProcessLine($"[{S(900)}] You have gained 2 ability point(s)!  You now have 3 ability point(s).");
                ss.ProcessLine($"[{S(300)}] You looted a Mote of Minor Potential from a zol ghoul knight's corpse and stored it in your currency");
                ss.ProcessLine($"[{S(600)}] You looted a Mote of Minor Potential from a wan ghoul knight's corpse and stored it in your currency");
                ss.ProcessLine($"[{S(650)}] You looted a Mote of Lesser Potential from a ghoul cavalier's corpse and stored it in your currency");
                ss.ProcessLine($"[{S(700)}] this is a retro experience"); // chat must not count
                ss.ProcessLine($"[{S(710)}] You gain experience?");       // near-miss must not count

                var v = ss.Snapshot(N(1800), SessionStats.Slice.ZoneSession, exactTier: true,
                    SessionStats.Basis.Elapsed);
                // 27% over 30 min elapsed = 0.54 lvl/hr.
                Check("stats: lvl/hr = Σ stated % / 100 per elapsed hour",
                    v.Rows.FirstOrDefault(r => r.Label == "XP") is { Value: "0.54", Unit: "lvl/hr" });
                // 2 gain lines (1 + 2 points) over 1795s elapsed ≈ 4.01 AA/hr, 6.02 pts/hr.
                Check("stats: AA counts gain lines, points ride as the detail",
                    v.Rows.FirstOrDefault(r => r.Label == "AA") is { Value: "4.01" } aa
                    && aa.Detail == "6.02 pts/hr");
                Check("stats: mote rows per tier, most drops first, N× counts",
                    v.Rows.Where(r => r.Unit == "drops/hr").Select(r => (r.Label, r.Detail)).SequenceEqual(
                        new[] { ("MINOR", "2×"), ("LESSER", "1×") }));
                // The zone was entered 5s into the session, so 1795s ≈ 29m.
                Check("stats: caption carries zone, session and tier scoping",
                    v.Caption == "Befallen 3 (Fused) this session, this tier only"
                    && v.Span == "over 29m elapsed");
                Check("stats: no ding yet -> the ETA refuses, never guesses",
                    v.Rows.First(r => r.Label == "NEXT LEVEL").Value == "–");

                // A ding resets the bar; later percentages feed the ETA.
                ss.ProcessLine($"[{S(1810)}] You have gained a level! Welcome to level 35!");
                for (int i = 0; i < 6; i++)
                    ss.ProcessLine($"[{S(1900 + i * 100)}] You gain experience! (1.500%)");
                var v2 = ss.Snapshot(N(2700), SessionStats.Slice.ZoneSession, true, SessionStats.Basis.Elapsed);
                var eta = v2.Rows.First(r => r.Label == "NEXT LEVEL");
                // 9% into the bar; 36% over 45m elapsed = 0.48 lvl/hr -> 91%/0.48 ≈ 1h53m.
                Check("stats: ETA = bar remainder over the elapsed pace, no target claim",
                    eta.Value == "~1h 53m" && eta.Detail == "");
                Check("stats: the header level follows the ding",
                    v2.LevelText == "lvl 35");

                // /who states the level between dings — and must be YOUR row.
                ss.ProcessLine($"[{S(2800)}] [47 WAR/SHM/NEC] Humlesnurr (Gnome) <Petrichor> ZONE: Befallen (befallen)  ");
                ss.ProcessLine($"[{S(2810)}] [36 SHD/ROG/SHM] Thorrak (Ogre) <The Chosen Alliance> ZONE: Befallen (befallen)  ");
                Check("stats: own /who row updates the level, a stranger's never",
                    ss.Snapshot(N(2820), SessionStats.Slice.All, true, SessionStats.Basis.Elapsed)
                        .LevelText == "lvl 36 /who");
                // A /who that CONTRADICTS the last ding = a loadout swap the
                // log never announces — the ETA refuses instead of asserting
                // another loadout's bar.
                Check("stats: a contradicting /who blocks the ETA (loadout swap)",
                    ss.Snapshot(N(2820), SessionStats.Slice.All, true, SessionStats.Basis.Elapsed)
                        .Rows.First(r => r.Label == "NEXT LEVEL") is { Value: "–" } swapEta
                    && swapEta.Tip.Contains("loadout swap"));

                // Percent-less exp (the cap) is UNKNOWN, never zero.
                var capSs = new SessionStats();
                capSs.ProcessLine($"[{S(0)}] You have entered Befallen 3 (Fused).");
                for (int i = 0; i < 5; i++)
                    capSs.ProcessLine($"[{S(60 + i * 100)}] You gain experience!");
                var capV = capSs.Snapshot(N(600), SessionStats.Slice.All, true, SessionStats.Basis.Elapsed);
                Check("stats: all-unstated exp -> no XP rate, not 0.00",
                    capV.Rows.First(r => r.Label == "XP").Value == "–");

                // Tier scoping: only the exact spelling counts under THIS TIER —
                // and the admitted time is the denominator too.
                var tz = new SessionStats();
                tz.ProcessLine($"[{S(0)}] You have entered Befallen 2 (Adaptive).");
                for (int i = 0; i < 6; i++)
                    tz.ProcessLine($"[{S(10 + i * 100)}] You gain experience! (1.000%)");
                tz.ProcessLine($"[{S(600)}] You have entered Befallen 3 (Fused).");
                for (int i = 0; i < 6; i++)
                    tz.ProcessLine($"[{S(610 + i * 100)}] You gain experience! (2.000%)");
                var exact = tz.Snapshot(N(1200), SessionStats.Slice.Zone, true, SessionStats.Basis.Elapsed);
                var folded = tz.Snapshot(N(1200), SessionStats.Slice.Zone, false, SessionStats.Basis.Elapsed);
                Check("stats: exact tier narrows both the events and the clock",
                    exact.Rows.First(r => r.Label == "XP").Value == "0.72"   // 12% / 10min
                    && exact.Span == "over 10m elapsed"
                    && folded.Rows.First(r => r.Label == "XP").Value == "0.54" // 18% / 20min
                    && folded.Span == "over 20m elapsed");

                // Offline: a ≥60s silence ending in a Welcome is absence, and a
                // second Welcome restarts the session slice.
                var off = new SessionStats();
                off.ProcessLine($"[{S(0)}] Welcome to EverQuest Legends!");
                for (int i = 0; i < 6; i++)
                    off.ProcessLine($"[{S(10 + i * 100)}] You gain experience! (1.000%)");
                off.ProcessLine($"[{S(4000)}] Welcome to EverQuest Legends!");
                for (int i = 0; i < 6; i++)
                    off.ProcessLine($"[{S(4010 + i * 100)}] You gain experience! (1.000%)");
                var offAll = off.Snapshot(N(4610), SessionStats.Slice.All, true, SessionStats.Basis.Elapsed);
                var offSes = off.Snapshot(N(4610), SessionStats.Slice.Session, true, SessionStats.Basis.Elapsed);
                // All: the 4610s span minus the 3490s logout = 1120s ≈ 18m.
                Check("stats: the logout gap leaves the elapsed denominator",
                    offAll.Span == "over 18m elapsed"
                    && offSes.Caption == "this session" && offSes.Span == "over 10m elapsed");

                // Active basis: a mid-camp 10-minute silence is idle — it leaves
                // ACTIVE but stays in ELAPSED (medding is time you spent).
                var idle = new SessionStats();
                idle.ProcessLine($"[{S(0)}] You have entered Befallen 3 (Fused).");
                for (int i = 0; i < 6; i++)
                    idle.ProcessLine($"[{S(i * 60)}] You gain experience! (1.000%)");
                for (int i = 0; i < 6; i++)
                    idle.ProcessLine($"[{S(900 + i * 60)}] You gain experience! (1.000%)");
                var idleEl = idle.Snapshot(N(1260), SessionStats.Slice.All, true, SessionStats.Basis.Elapsed);
                var idleAc = idle.Snapshot(N(1260), SessionStats.Slice.All, true, SessionStats.Basis.Active);
                Check("stats: idle leaves ACTIVE but stays in ELAPSED",
                    idleEl.Span == "over 21m elapsed" && idleAc.Span == "over 11m active");

                // Under 5 minutes nothing is stated as a rate — but counts stay.
                var young = new SessionStats();
                young.ProcessLine($"[{S(0)}] You gain experience! (1.000%)");
                young.ProcessLine($"[{S(30)}] You looted a Mote of Minor Potential from a ghoul's corpse and stored it in your currency");
                var youngV = young.Snapshot(N(90), SessionStats.Slice.All, true, SessionStats.Basis.Elapsed);
                Check("stats: under 5 minutes rates refuse, the mote count stays",
                    !youngV.Measurable
                    && youngV.Rows.First(r => r.Label == "XP").Value == "–"
                    && youngV.Rows.First(r => r.Unit == "drops/hr") is { Value: "–", Detail: "1×" });

                // The RESET key (25 Nov): a session started by hand counts from the mark; All keeps everything;
                // the catch-up rebuild leaves the mark alone; the game's next login supersedes it.
                {
                    var rs = new SessionStats();
                    void Feed()
                    {
                        rs.ProcessLine($"[{S(0)}] Welcome to EverQuest Legends!");
                        for (int i = 0; i < 12; i++) rs.ProcessLine($"[{S(10 + i * 100)}] You gain experience! (1.000%)");
                    }
                    Feed();
                    double fromLogin = rs.SessionClockSeconds(N(1210));
                    bool loginRun = !rs.SessionIsManual && rs.SessionStart == N(0);
                    rs.SessionMark = N(600);
                    var marked = rs.Snapshot(N(1210), SessionStats.Slice.Session, true, SessionStats.Basis.Elapsed);
                    var whole = rs.Snapshot(N(1210), SessionStats.Slice.All, true, SessionStats.Basis.Elapsed);
                    bool manual = rs.SessionIsManual && rs.SessionClockSeconds(N(1210)) == 610;
                    rs.Reset(); Feed(); // the catch-up rebuild
                    bool kept = rs.SessionMark == N(600) && rs.SessionIsManual;
                    rs.ProcessLine($"[{S(2000)}] Welcome to EverQuest Legends!");
                    Check("stats: RESET starts the session at the mark — 10 of the 20 minutes; All keeps the evening; a rebuild keeps the mark; the next login supersedes it",
                        fromLogin == 1210 && loginRun && manual
                        && marked.Span == "over 10m elapsed" && whole.Span == "over 20m elapsed"
                        && kept && !rs.SessionIsManual && rs.SessionStart == N(2000));
                    Check("stats: the running clock reads h:mm:ss, and a dash before any session",
                        SessionStats.FmtClock(610) == "0:10:10" && SessionStats.FmtClock(3725.9) == "1:02:05"
                        && SessionStats.FmtClock(0) == "0:00:00" && SessionStats.FmtClock(-1) == "–"
                        && new SessionStats().SessionClockSeconds(N(0)) == -1 && new SessionStats().SessionStart is null
                        && new SessionStats { SessionMark = N(5) }.SessionClockSeconds(N(65)) == 60);
                }

                // A.F.K. (25 Nov): the game's own line pauses the session — clock and rates — until its end line,
                // or, since the rig logs print that only half the time, until your own next action.
                {
                    var af = new SessionStats { SelfName = "Thorrak" };
                    af.ProcessLine($"[{S(0)}] Welcome to EverQuest Legends!");
                    for (int i = 0; i < 6; i++) af.ProcessLine($"[{S(10 + i * 100)}] You gain experience! (1.000%)");
                    af.ProcessLine($"[{S(600)}] You are now A.F.K. (Away From Keyboard).");
                    bool paused = af.AfkSince == N(600) && af.SessionClockSeconds(N(900)) == 600; // the clock stands at 10:00
                    af.ProcessLine($"[{S(1200)}] You are no longer A.F.K. (Away From Keyboard).");
                    for (int i = 0; i < 6; i++) af.ProcessLine($"[{S(1210 + i * 100)}] You gain experience! (1.000%)");
                    var afSes = af.Snapshot(N(1800), SessionStats.Slice.Session, true, SessionStats.Basis.Elapsed);
                    Check("stats: an A.F.K. stretch pauses the session — the clock stands still, ten of the thirty minutes leave the elapsed rate",
                        paused && af.AfkSince is null && af.SessionClockSeconds(N(1800)) == 1200 && afSes.Span == "over 20m elapsed");

                    // No end line: a mob hitting you ends nothing, your own cast does.
                    af.ProcessLine($"[{S(1800)}] You are now A.F.K. (Away From Keyboard).");
                    af.ProcessLine($"[{S(1850)}] You are now A.F.K. (Away From Keyboard)."); // the same stretch
                    af.ProcessLine($"[{S(1900)}] A gnoll pup hits YOU for 5 points of damage.");
                    af.ProcessLine($"[{S(1950)}] You were hit by non-melee for 5 points of damage.");
                    bool still = af.AfkSince == N(1800);
                    af.ProcessLine($"[{S(2100)}] You begin casting Spirit of Wolf.");
                    bool castEnds = af.AfkSince is null && af.SessionClockSeconds(N(2100)) == 1200;
                    // …and so do a swing, your spell's hit, something you said, and experience (a pet kill pays you).
                    bool Ends(string line)
                    {
                        var x = new SessionStats { SelfName = "Thorrak" };
                        x.ProcessLine($"[{S(0)}] You are now A.F.K. (Away From Keyboard).");
                        x.ProcessLine($"[{S(50)}] {line}");
                        return x.AfkSince is null;
                    }
                    Check("stats: with no end line, your own next action ends the pause — a cast, a swing, a spell hit, a word, experience — and a mob's hit on you never does",
                        still && castEnds
                        && Ends("You slash a gnoll pup for 15 points of damage.") && Ends("Thorrak hit a gnoll pup for 55 points of magic damage by Sanity Warp.")
                        && Ends("You say, 'back'") && Ends("You gain experience! (1.000%)") && Ends("You have entered Befallen.")
                        && !Ends("A gnoll pup hits YOU for 5 points of damage.") && !Ends("Garn bites a gnoll pup for 9 points of damage.")
                        && !Ends("A gnoll pup has taken 40 damage from Ignite by Thorrak.") && !Ends("Yungtung tells General:1, 'ya'"));

                    // Logged out while A.F.K.: the logout and the pause are ONE cut. 4000 s of evening minus
                    // 600 (the first pause), 300 (the second) and 1800 (2200 → the login) = 1300 s.
                    af.ProcessLine($"[{S(2200)}] You are now A.F.K. (Away From Keyboard).");
                    af.ProcessLine($"[{S(4000)}] Welcome to EverQuest Legends!");
                    var afAll = af.Snapshot(N(4000), SessionStats.Slice.All, true, SessionStats.Basis.Elapsed);
                    af.Reset();
                    Check("stats: an A.F.K. you logged out of is cut once, the login ends it, and a rebuild forgets the pauses",
                        afAll.Span == "over 21m elapsed" && af.AfkSince is null && !af.HasData);
                }

                // Reset + refeed (the catch-up path) lands on the same numbers.
                var again = new SessionStats { SelfName = "Thorrak" };
                foreach (var line in new[]
                {
                    $"[{S(0)}] Welcome to EverQuest Legends!",
                    $"[{S(5)}] You have entered Befallen 3 (Fused).",
                    $"[{S(60)}] You gain experience! (1.500%)",
                })
                    again.ProcessLine(line);
                again.Reset();
                Check("stats: reset wipes the record", !again.HasData);
            }

            // ---- inventory dump parser (Companion's measured grammar) ---------
            {
                // A verbatim slice of the real fixture dump (tab-separated;
                // the KeyRing header really ends in a bare tab).
                string dumpText = string.Join("\r\n", new[]
                {
                    "Location\tName\tID\tCount\tSlots",
                    "Ear\tDrop of Crystallized Flame +7\t177839\t1\t10",
                    "Ear-Slot7\tEmpty\t0\t0\t0",
                    "Ear\tEarring of Disease Reflection +4\t10302\t1\t10",
                    "Wrist\tValorium Bracers +2\t4854\t1\t10",
                    "Wrist\tLustrous Russet Bracer +1\t4834\t1\t10",
                    "Primary\tThelvorn, Blade of Light +5\t27709\t1\t10",
                    "Primary-Slot10\tThelvorn, Blade of Light (Exaltation)\t27709\t1\t10",
                    "Ammo\tEmpty\t0\t0\t0",
                    "General 1\tSpacious Rucksack\t177751\t1\t24",
                    "General 1-Slot1\tTiny Dagger\t13080\t86\t10",
                    "General 1-Slot5\tBandages*\t21779\t20\t10",
                    "General 1-Slot9\tKelin`s Seven Stringed Lute +1\t11573\t1\t10",
                    "General 1-Slot9-Slot7\tKelin`s Seven Stringed Lute (Exaltation)\t11573\t1\t10",
                    "General 1-Slot24\tEmpty\t0\t0\t0",
                    "Bank1\tEmpty\t0\t0\t0",
                    "SharedBank1\tEmpty\t0\t0\t0",
                    "Personal-Depot1\tGriffenne Blood\t22526\t2\t10",
                    // The Dragon's Hoard rides the primary table, spaced like
                    // General and nestable (observed: Thorrak 2026-08-18).
                    "Hoard 1\tFine Steel Scimitar\t5353\t1\t10",
                    "Hoard 1-Slot2\tEmpty\t0\t0\t0",
                    "Held\tEmpty\t0\t0\t0",
                    "",
                    "KeyRing\tName\tID\t",
                    "Activated\tGuise of the Deceiver\t2469",
                    // Collected exaltations live on the key ring too (observed).
                    "Augmentation\tDamask Robe (Exaltation)\t1334",
                    "Equipment\tBoots of the Long Road\t177708",
                    "Equipment\tBoots of the Long Road +1\t177708",
                });
                var dump = InventoryStore.Parse(dumpText);

                Check("inventory: the -Slot chain nests, Personal-Depot1 keeps its hyphen",
                    InventoryStore.SplitBase("General 1-Slot9-Slot7") == "General 1"
                    && InventoryStore.SplitBase("Personal-Depot1") == "Personal-Depot1"
                    && InventoryStore.SplitBase("Any Slot-Slot2") == "Any Slot");
                Check("inventory: duplicate slots are real, children attach to the LAST seen",
                    dump.Items.Count(e => e.Base == "Ear") == 2
                    // Ear-Slot7 sits under the FIRST Ear (it came before the second).
                    && dump.Items.First(e => e.Base == "Ear").Children is [{ Empty: true }]);
                Check("inventory: nesting reaches the exaltation socket in the bag",
                    dump.Items.First(e => e.Location == "General 1").Children
                        .First(c => c.Location == "General 1-Slot9").Children
                        is [{ Name: "Kelin`s Seven Stringed Lute (Exaltation)" }]);
                Check("inventory: the keyring table parses through its bare-tab header",
                    dump.KeyRing.Count == 4 && dump.Sections.SequenceEqual(new[] { "Location", "KeyRing" })
                    && dump.MalformedCount == 0);

                var (rows, lanes) = InventoryStore.CarryAll(dump);
                Check("inventory: empty rows leave the ledger, real ones keep file order",
                    rows.All(r => r.Name != "Empty")
                    && rows.Select(r => r.Line).SequenceEqual(rows.Select(r => r.Line).OrderBy(n => n)));
                // The keyring is several in-game things: Equipment = Storage,
                // Activated = Activated items, the rest (Augmentation) stays
                // generic. Chips order carry-group first, stash-group after.
                Check("inventory: lanes split the keyring and order carry before stash",
                    lanes.Select(l => l.Id).SequenceEqual(new[]
                        { "worn", "bags", "storage", "activated", "keyring", "depot", "hoard" }));
                Check("inventory: stack counts survive, keyring categories land in their lanes",
                    rows.First(r => r.Name == "Tiny Dagger").Count == 86
                    && rows.First(r => r.Name == "Griffenne Blood") is { Count: 2, Lane: "depot" }
                    && rows.First(r => r.Name == "Fine Steel Scimitar").Lane == "hoard"
                    && rows.Count(r => r.Lane == "storage") == 2      // Equipment rows
                    && rows.Count(r => r.Lane == "activated") == 1    // Guise of the Deceiver
                    && rows.Count(r => r.Lane == "keyring") == 1);    // the Augmentation exaltation
                Check("inventory: lane groups tell carry from stash",
                    InventoryStore.LaneGroup("storage") == "carry"
                    && InventoryStore.LaneGroup("hoard") == "stash"
                    && InventoryStore.LaneGroup("elsewhere") == "");

                var held = InventoryStore.HeldCounts(dump);
                Check("inventory: held counts sum stacks; Activated is a look, not an item",
                    held["tiny dagger"] == 86
                    && held["boots of the long road"] == 1 && held["boots of the long road +1"] == 1
                    && !held.ContainsKey("guise of the deceiver"));

                // Tabs partition the rows: "(Exaltation)" copies get their own
                // tab, everything else (keyring included) is an item, and an
                // exaltation knows the item wearing it. The Focus effects tab
                // is not row-backed — it audits the dump (checked below).
                Check("inventory: tabs split items / exaltations (keyring Augmentation included)",
                    rows.Count(r => InventoryStore.TabOf(r) == "exalt") == 3
                    && rows.Count(r => InventoryStore.TabOf(r) == "items") == rows.Count - 3);
                Check("inventory: an exaltation names its host item",
                    rows.First(r => r.Name == "Thelvorn, Blade of Light (Exaltation)").Host
                        == "Thelvorn, Blade of Light +5"
                    && rows.First(r => r.Name == "Kelin`s Seven Stringed Lute (Exaltation)").Host
                        == "Kelin`s Seven Stringed Lute +1"
                    && rows.First(r => r.Name == "Spacious Rucksack").Host == "");

                // Coverage: the row is the evidence (an Empty bank slot still
                // proves the bank was dumped); missing = "the dump does not
                // say". Hoard rows are hoard evidence.
                Check("inventory: full coverage leaves nothing unsaid",
                    dump.Covered.SetEquals(new[] { "worn", "bags", "bank", "sharedBank", "depot", "hoard", "keyring" })
                    && InventoryStore.MissingStorages(dump).Count == 0);
                var partial = InventoryStore.Parse(string.Join("\r\n", new[]
                {
                    "Location\tName\tID\tCount\tSlots",
                    "Head\tValorium Helmet +1\t4851\t1\t10",
                    "General 1\tBackpack\t17005\t1\t8",
                }));
                // Slot types correlated from the in-game item window against
                // observed ladders (Aldryn's five typed rows = 1|2,7,8,9,10).
                Check("inventory: worn display order runs armor, jewelry, weapons",
                    InventoryStore.WornRank("Head") < InventoryStore.WornRank("Feet")
                    && InventoryStore.WornRank("Feet") < InventoryStore.WornRank("Ear")
                    && InventoryStore.WornRank("Fingers") < InventoryStore.WornRank("Primary")
                    && InventoryStore.WornRank("Primary") < InventoryStore.WornRank("Any Slot")
                    && InventoryStore.WornRank("SomethingNew") > InventoryStore.WornRank("Any Slot"));
                Check("inventory: slot numbers speak their game types",
                    InventoryStore.SlotType(7) == ("F", "Focus Exaltation")
                    && InventoryStore.SlotType(8) == ("C", "Click Exaltation")
                    && InventoryStore.SlotType(9) == ("W", "Worn Exaltation")
                    && InventoryStore.SlotType(10) == ("P", "Proc Exaltation")
                    && InventoryStore.SlotType(1) == ("O", "Ornamentation")
                    && InventoryStore.SlotType(2) == ("O", "Ornamentation")
                    && InventoryStore.SlotType(3) == ("3", "Slot 3"));
                Check("inventory: bags are containers, socketed items are not",
                    InventoryStore.IsContainer(dump.Items.First(e => e.Name == "Spacious Rucksack"))
                    && !InventoryStore.IsContainer(dump.Items.First(e => e.Base == "Ear" && e.Children.Count > 0))
                    && !InventoryStore.IsContainer(dump.Items.First(e => e.Location == "Hoard 1")));
                Check("inventory: an old dump names everything it left unsaid",
                    InventoryStore.MissingStorages(partial).SequenceEqual(
                        new[] { "bank", "tradeskill depot", "Dragon's Hoard", "exaltations & storage" }));
                var hoardish = InventoryStore.Parse(string.Join("\r\n", new[]
                {
                    "Location\tName\tID\tCount\tSlots",
                    "Head\tValorium Helmet +1\t4851\t1\t10",
                    "",
                    "Hoard\tName\tID\tCount\tSlots",
                    "Hoard1\tShiny Thing\t99\t1\t10",
                }));
                Check("inventory: an extra item table reads as the hoard, own lane chip",
                    !InventoryStore.MissingStorages(hoardish).Contains("Dragon's Hoard")
                    && InventoryStore.CarryAll(hoardish).Rows
                        .Any(r => r.Lane == "section:Hoard" && r.Name == "Shiny Thing"));

                // The duplicate finder: ≥2 physical rows per tier-stripped
                // name; a lone stack is one place and never counts.
                var dupRows = new List<InventoryStore.CarryRow>
                {
                    new("Pearl", "pearl", "General 1-Slot 1", 3, "bags", 1),
                    new("Pearl", "pearl", "Bank 2", 1, "bank", 2),
                    new("Barons Blade +3", "barons blade +3", "Primary", 1, "worn", 3),
                    new("Barons Blade", "barons blade", "Bank 4", 1, "bank", 4),
                    new("One Of A Kind", "one of a kind", "General 2", 5, "bags", 5),
                    new("Backpack", "backpack", "General 3", 1, "bags", 6, IsContainer: true),
                    new("Backpack", "backpack", "Bank 5", 1, "bank", 7, IsContainer: true),
                };
                var dk = InventoryStore.DuplicateKeys(dupRows);
                Check("inventory: duplicates fold +N tiers; stacks and bags never count",
                    dk.Count == 2 && dk.Contains(FocusEffects.ItemKey("Pearl"))
                    && dk.Contains(FocusEffects.ItemKey("Barons Blade"))
                    && !dk.Contains(FocusEffects.ItemKey("One Of A Kind"))
                    && !dk.Contains(FocusEffects.ItemKey("Backpack")));

                // ---- planar armor sets (data\armor-sets.json, eqlwiki scrape).
                var asets = new ArmorSets();
                Check("armor sets: the library loads — classic + Iksar + multiclass",
                    asets.Sets.Count >= 20
                    && asets.Sets.FirstOrDefault(s => s.Name == "Umbral Platemail")
                        is { Pieces.Count: 7, Multiclass: false, Classes: ["SHD"] }
                    && asets.Sets.FirstOrDefault(s => s.Name == "Greenmist Armor")
                        is { RaceNote: "Iksar only" });
                var lrset = asets.Sets.FirstOrDefault(s => s.Name == "Lustrous Russet Armor");
                Check("armor sets: multiclass sets carry per-piece class lists",
                    lrset is { Multiclass: true, Pieces.Count: 7 }
                    && lrset.Classes.Contains("SHD") && lrset.Classes.Contains("BER")
                    && lrset.Pieces.First(p => p.Slot == "CHEST").Classes.Contains("BER")
                    && !lrset.Pieces.First(p => p.Slot == "HEAD").Classes.Contains("BER"));
                var thorrak = new[] { "SHD", "ROG", "SHM" };
                Check("armor sets: relevance follows /who classes (unknown = all)",
                    ArmorSets.Relevant(asets.Sets.First(s => s.Name == "Umbral Platemail"), thorrak)
                    && ArmorSets.Relevant(lrset!, thorrak)
                    && !ArmorSets.Relevant(asets.Sets.First(s => s.Name == "Indicolite Armor"), thorrak)
                    && ArmorSets.Relevant(asets.Sets.First(s => s.Name == "Indicolite Armor"),
                        Array.Empty<string>()));
                Check("armor sets: pieces-unknown pages load as note-only sets",
                    asets.Sets.FirstOrDefault(s => s.Name == "Righteous Armor")
                        is { Pieces.Count: 0 } ra && ra.Note.Length > 0);

                // ---- Sky quest helper: full dropper names + sighting matcher.
                string skyProg = Path.Combine(Path.GetTempPath(),
                    $"eql_test_skyprog_{Guid.NewGuid():N}.json");
                var skyCfg = new ConfigService();
                var skyLoot = new LootTracker(skyCfg, Path.Combine(Path.GetTempPath(),
                    $"eql_test_loot_{Guid.NewGuid():N}.json"));
                var sq = new SkyQuests(skyCfg, skyLoot, skyProg);
                var voice = sq.Quests.First(q => q.Name == "Bard Test of Voice");
                Check("sky helper: the library carries FULL dropper names",
                    voice.Items.First(i => i.Name == "Light Woolen Mantle").Mobs
                        .Contains("Keeper of Souls")
                    && voice.Items.First(i => i.Name.StartsWith("Wind Rune")).Mobs.Count == 0
                    && sq.Quests.All(q => q.Items.Count > 0));

                // Wind runes are CURRENCIES in EQL — their pickup line (real
                // form, 29 Aug log: word order is "Wind Rune Jaka", whatever
                // the currency TAB displays) must count toward the quest.
                // Delta-based: the tracker rides the REAL loot history here,
                // so absolute counts belong to Johan, not the test. The
                // synthetic line's mob/date never collide with real entries.
                var jaka = sq.Quests.First(q => q.Name == "Magician Test of Gesticulation")
                    .Items.First(i => i.Name == "Wind Rune Jaka");
                int jakaBefore = sq.HeldCount(jaka);
                skyLoot.ProcessLine("[Mon Jan 06 12:00:00 2020] You looted a Wind Rune Jaka from a selftest zephyr's corpse and stored it in your currency");
                Check("sky: a currency rune pickup ticks the quest's have-count",
                    sq.HeldCount(jaka) == jakaBefore + 1);

                // Runes recorded BEFORE their quest key matched reconcile in
                // on the next start — counts lift from history, never drop.
                var sqAgain = new SkyQuests(skyCfg, skyLoot, skyProg);
                Check("sky: startup reconciles missed loot into the counts",
                    sqAgain.HeldCount(sqAgain.Quests.First(q => q.Name == "Magician Test of Gesticulation")
                        .Items.First(i => i.Name == "Wind Rune Jaka")) >= jakaBefore + 1);

                // Turn-ins ARE logged even though rewards aren't: offering all
                // of a quest's items to ITS OWN NPC completes it, drops the
                // held counts — and a catch-up replay of the same lines never
                // double-counts.
                var cleric = sqAgain.Quests.First(q => q.Name == "Cleric Test of Skill");
                var shaman = sqAgain.Quests.First(q => q.Name == "Shaman Test of Might");
                var clericMeda = cleric.Items.First(i => i.Name == "Wind Rune Meda");
                var shamanMeda = shaman.Items.First(i => i.Name == "Wind Rune Meda");

                // Every rune serves 6-7 quests: ONE looted Meda lights them
                // all up (you hold one, any could spend it)…
                skyLoot.ProcessLine("[Sat Aug 29 00:29:00 2026] You looted a Wind Rune Meda from a selftest zephyr's corpse and stored it in your currency");
                Check("sky: one looted rune counts for every quest that wants it",
                    sqAgain.HeldCount(clericMeda) == 1 && sqAgain.HeldCount(shamanMeda) == 1);
                // One rune, two quests: it is CREDITED to one of them only.
                // (Meda serves 6-7 quests; whichever comes first in the order
                // gets the rune, everyone else reads 0 - the total credit is ONE.)
                int medaCredited = sqAgain.Quests.Where(q => !sqAgain.IsCompleted(q))
                    .Sum(q => q.Items.Where(i => i.Name == "Wind Rune Meda").Sum(i => sqAgain.AllocatedHeld(q, i)));
                Check("sky: a shared item is allocated to one quest, never counted twice",
                    medaCredited == 1
                    && sqAgain.AllocatedHeld(cleric, clericMeda) + sqAgain.AllocatedHeld(shaman, shamanMeda) <= 1);

                // Game-focus watch (7 Sep): the game is any exe under the log's
                // install root; our own pid keeps the overlay; every doubt keeps it.
                const string eqRoot = @"C:\Users\Public\Daybreak Game Company\Installed Games\EverQuest Legends";
                Check("game focus: the game's exe under the install root keeps the overlay",
                    GameFocus.Keep(eqRoot + @"\eqgame.exe", 4242, 100, eqRoot)
                    && GameFocus.Keep(eqRoot.ToUpperInvariant() + @"\EQGAME.EXE", 4242, 100, eqRoot));
                Check("game focus: a browser in front hides it",
                    !GameFocus.Keep(@"C:\Program Files\Mozilla Firefox\firefox.exe", 777, 100, eqRoot));
                Check("game focus: a sibling folder with the root as a prefix is NOT the game",
                    !GameFocus.Keep(eqRoot + @" Beta\eqgame.exe", 777, 100, eqRoot));
                Check("game focus: our own windows keep the overlay",
                    GameFocus.Keep(@"C:\Tools\EQL_Assistant.exe", 100, 100, eqRoot));
                Check("game focus: no install root or an unreadable process never hides",
                    GameFocus.Keep(@"C:\Program Files\Mozilla Firefox\firefox.exe", 777, 100, "")
                    && GameFocus.Keep(null, 777, 100, eqRoot));
                var awayTracker = new GameAwayTracker();
                var ga0 = new DateTime(2026, 9, 7, 20, 0, 0);
                Check("game focus: a blink of the alt-tab switcher does not hide the overlay",
                    !awayTracker.Update(false, ga0) && !awayTracker.Update(false, ga0.AddMilliseconds(500))
                    && !awayTracker.Update(true, ga0.AddMilliseconds(1000)));
                Check("game focus: away past the grace hides, the game's return unhides at once",
                    !awayTracker.Update(false, ga0.AddSeconds(5)) && awayTracker.Update(false, ga0.AddSeconds(6.5))
                    && awayTracker.Away && !awayTracker.Update(true, ga0.AddSeconds(7)));

                Check("alerts: headless runs are gagged — nothing speaks from a selftest", AlertService.Silenced);
            Check("log: the tailer's default poll is 100 ms", new Models.AppConfig().Log.PollIntervalMs == 100);

            // Reparse progress card (14 Sep): bytes done over total, culture-proof percent, file N of M.
            {
                var rp = new ReparseProgress("eqlog_Thorrak_paineel.txt", 2, 3, 61_300_000, 142_000_000, 213_400);
                Check("reparse: progress is bytes done over total, percent rounded, title says file N of M",
                    Math.Abs(rp.Fraction - 0.4317) < 0.001 && rp.Percent == "43%"
                    && rp.Title == "Replaying eqlog_Thorrak_paineel.txt — file 2 of 3");
                var one = new ReparseProgress("a.txt", 1, 1, 0, 0, 0);
                Check("reparse: an empty file reads 0% until done, then 100%; one file has no 'of'",
                    one.Fraction == 0 && one.Percent == "0%" && (one with { Done = true }).Fraction == 1
                    && one.Title == "Replaying a.txt" && new ReparseProgress("a", 1, 1, 9, 4, 1).Fraction == 1);
                CrowdControlChecks(Check);
                TradeskillChecks(Check);
                RaceChecks(Check);
                EfficiencyChecks(Check);
                BisPoolChecks(Check);
                InvocationChecks(Check);
                ToolsChecks(Check);
                Check("reparse: the catch-up card says so, and the toolbar fill is the track times the fraction",
                    new ReparseProgress("a.txt", 1, 1, 0, 0, 0, Verb: "Catching up").Title == "Catching up a.txt"
                    && Math.Abs(new ViewModels.OverlayViewModel(new TriggerEngine(new Models.AppConfig(), new AlertService()), new Models.AppConfig())
                        { Progress = new ReparseProgress("a", 1, 1, 1, 2, 0) }.ProgressFill - ViewModels.OverlayViewModel.ProgressTrack / 2) < 0.01);
            }

            // Quest chips say where a held copy sits (11 Sep).
            {
                var chipRows = new List<InventoryStore.CarryRow>
                {
                    new("Gorgon Head", "gorgon head", "General 11-Slot 9", 1, "bags", 1),
                    new("Golden Coffer +1", "golden coffer", "Bank 3-Slot 2", 2, "bank", 2),
                    new("Golden Coffer", "golden coffer", "General 2-Slot 1", 1, "bags", 3),
                    new("Golden Coffer", "golden coffer", "General 2-Slot 4", 1, "bags", 4),
                    new("Golden Coffer (Exaltation)", "golden coffer", "General 2-Slot 4", 1, "bags", 5),
                };
                Check("chips: a held item names its slot; tiers fold; two spots then +N; exaltation rows skipped",
                    Views.SkyWindow.WhereText(chipRows, "Gorgon Head", 1) == "in General 11-Slot 9"
                    && Views.SkyWindow.WhereText(chipRows, "Golden Coffer", 3) == "in Bank 3-Slot 2 ×2, General 2-Slot 1 +1 more");
                Check("chips: nothing held, no dump, or not in the dump reads empty",
                    Views.SkyWindow.WhereText(chipRows, "Gorgon Head", 0) == ""
                    && Views.SkyWindow.WhereText(null, "Gorgon Head", 1) == ""
                    && Views.SkyWindow.WhereText(chipRows, "Wind Rune Meda", 1) == "");
            }

            // Incoming damage watch (11 Sep): per-second buckets and the in-fight verdict.
            {
                var iw = new IncomingWatch { WindowSec = 15 };
                var iw0 = new DateTime(2026, 9, 11, 21, 0, 0);
                iw.Add(iw0.AddSeconds(-14), 300, spell: false);
                iw.Add(iw0.AddSeconds(-14), 100, spell: true);
                iw.Add(iw0.AddSeconds(-3), 900, spell: true);
                iw.Add(iw0.AddSeconds(-20), 5000, spell: true); // outside the window
                var snap = iw.Take(iw0, "defensive");
                Check("incoming: buckets land in their second, the window drops older hits",
                    snap.WindowSec == 15 && snap.MeleeCols[0] == 300 && snap.SpellCols[0] == 100 && snap.SpellCols[11] == 900
                    && Math.Abs(snap.Total - 1300) < 0.01 && Math.Abs(snap.SpellShare - 1000.0 / 1300) < 0.001);
                Check("incoming: spells dominant in defensive says switch to mage hunter",
                    snap.VerdictKind == "switch" && snap.VerdictText.Contains("Mage hunter would halve"));
                Check("incoming: the right stance reads ok, a mix reads mixed, nothing reads nothing",
                    IncomingWatch.Verdict("mage hunter", 100, 900).Kind == "ok"
                    && IncomingWatch.Verdict("defensive", 900, 100).Kind == "ok"
                    && IncomingWatch.Verdict("mage hunter", 900, 100).Kind == "switch"
                    && IncomingWatch.Verdict("striker", 500, 500).Kind == "mixed"
                    && IncomingWatch.Verdict("", 900, 100).Text.Contains("defensive would halve")
                    && IncomingWatch.Verdict("defensive", 0, 0).Kind == "");
                Check("incoming: the config defaults — shown, 15 s window",
                    new Models.AppConfig().Overlay.IncomingVisible && new Models.AppConfig().Overlay.IncomingWindowSec == 15);

                // The wrong-stance notice (14 Sep): share over a short window, the
                // other stance as the target, quiet when already there or too few hits.
                var sw = new IncomingWatch();
                var sw0 = new DateTime(2026, 9, 14, 21, 0, 0);
                sw.Add(sw0.AddSeconds(-8), 300, spell: true);
                sw.Add(sw0.AddSeconds(-4), 300, spell: true);
                Check("incoming: two hits are not a pattern — no advice yet", sw.SwitchAdvice(sw0, "defensive", 10, 0.75).Target == "");
                sw.Add(sw0.AddSeconds(-2), 200, spell: true);
                sw.Add(sw0.AddSeconds(-1), 100, spell: false);
                var a1 = sw.SwitchAdvice(sw0, "defensive", 10, 0.75);
                Check("incoming: spells at 89% in defensive says mage hunter, with the share and the hit count",
                    a1.Target == "mage hunter" && Math.Abs(a1.Share - 800.0 / 900) < 0.001 && a1.Hits == 4);
                Check("incoming: already in mage hunter stays quiet; a 90% bar is not met; a 5 s window drops the oldest hit and still advises on three",
                    sw.SwitchAdvice(sw0, "mage hunter", 10, 0.75).Target == ""
                    && sw.SwitchAdvice(sw0, "defensive", 10, 0.90).Target == ""
                    && sw.SwitchAdvice(sw0, "defensive", 5, 0.75) is { Hits: 3, Target: "mage hunter" });
                sw.Add(sw0.AddSeconds(-1), 2000, spell: false);
                Check("incoming: melee taking over says defensive from an unknown stance",
                    sw.SwitchAdvice(sw0, "", 10, 0.6).Target == "defensive");
                Check("incoming: the notice phrase fills the target, empty falls back",
                    EQLOverlay.MainWindow.StancePhrase("Go {stance} now", "defensive") == "Go defensive now"
                    && EQLOverlay.MainWindow.StancePhrase("", "mage hunter") == "Switch to mage hunter");
                Check("incoming: the notice defaults — on, 75% over 10 s, spoken",
                    new Models.AppConfig().Overlay is { StanceNoticeEnabled: true, StanceNoticeShare: 75, StanceNoticeWindowSec: 10, StanceNoticeMode: "speak" });
            }

            // Attack rounds (8 Sep): the annotation rides every melee event; the
            // avoid word rides every miss; RoundStats reads them honestly.
            {
                var ap = new CombatParser { SelfName = "Thorrak" };
                string RoundTs(int s) => $"[Tue Sep 08 22:00:{s:00} 2026]";
                ap.ProcessLine($"{RoundTs(0)} Thorrak slashes a wan ghoul knight for 120 points of damage.");
                ap.ProcessLine($"{RoundTs(0)} Thorrak slashes a wan ghoul knight for 130 points of damage. (Critical)");
                ap.ProcessLine($"{RoundTs(1)} Thorrak slashes a wan ghoul knight for 110 points of damage. (Riposte)");
                ap.ProcessLine($"{RoundTs(2)} Thorrak slashes a wan ghoul knight for 115 points of damage. (Flurry)");
                ap.ProcessLine($"{RoundTs(2)} Thorrak slashes a wan ghoul knight for 100 points of damage.");
                ap.ProcessLine($"{RoundTs(3)} A wan ghoul knight tries to hit YOU, but YOU riposte!");
                ap.ProcessLine($"{RoundTs(3)} A wan ghoul knight tries to hit YOU, but YOU dodge!");
                ap.ProcessLine($"{RoundTs(4)} A wan ghoul knight tries to hit YOU, but misses!");
                ap.ProcessLine($"{RoundTs(4)} A wan ghoul knight hits YOU for 90 points of damage. (Riposte)");
                ap.ProcessLine($"{RoundTs(5)} A wan ghoul knight hits YOU for 70 points of damage. (Rampage)");
                for (int i = 6; i < 14; i++) ap.ProcessLine($"{RoundTs(i)} Thorrak slashes a wan ghoul knight for 100 points of damage.");
                ap.ProcessLine($"{RoundTs(14)} Thorrak slashes a wan ghoul knight for 300 points of damage. (Slay Undead)");
                ap.ProcessLine($"{RoundTs(15)} You have slain a wan ghoul knight!");
                ap.Tick(new DateTime(2026, 9, 8, 22, 5, 0));
                var arec = ap.History.FirstOrDefault();
                Check("rounds: the fight recorded with tagged events",
                    arec is not null && arec.Events.Any(e => e.Tag == "riposte" && e.Stream == CombatParser.FightStream.SelfOut)
                    && arec.Events.Any(e => e.Tag == "riposte" && e.Miss && e.Stream == CombatParser.FightStream.SelfIn)
                    && arec.Events.Any(e => e.Tag == "dodge" && e.Miss)
                    && arec.Events.Any(e => e.Tag == "miss" && e.Miss)
                    && arec.Events.Any(e => e.Tag == "rampage" && !e.Miss && e.Stream == CombatParser.FightStream.SelfIn)
                    && arec.Events.Any(e => e.Tag == "slay undead")
                    && arec.Events.First(e => e.Crit && e.Stream == CombatParser.FightStream.SelfOut).Tag == "");
                if (arec is not null)
                {
                    var rs = RoundStats.Compute(arec);
                    Check("rounds: defence counts — 5 swings at you: 1 riposted, 1 dodged, 1 missed, 1 mob riposte, 1 rampage",
                        rs.SwingsOnYou == 5 && rs.YouRiposted == 1 && rs.YouDodged == 1 && rs.MissedYou == 1
                        && rs.MobRipostesTaken == 1 && rs.MobRiposteDamage == 90 && rs.RampagesTaken == 1);
                    Check("rounds: offence counts — 1 riposte swing for 110, 1 flurry, 1 Slay Undead",
                        rs.YourRipostes == 1 && rs.YourRiposteHits == 1 && rs.YourRiposteDamage == 110 && rs.Flurries == 1 && rs.SlayUndead == 1);
                    var slash = rs.Skills.FirstOrDefault(s => s.Ability == "slash");
                    Check("rounds: multi-swing rounds — plain slashes cluster by second; ripostes and flurries don't count",
                        slash is not null && slash.Rounds == 11 && slash.Swings == 12 && slash.Multi2 == 1 && slash.Multi3 == 0);
                    Check("rounds: the card's rows carry denominators and the dual-wield caveat",
                        Views.TimelineView.RoundsOffenceRows(rs).Any(r => r.Tail.Contains("11 rounds"))
                        && Views.TimelineView.RoundsOffenceRows(rs).Any(r => r.Tail.Contains("dual wield"))
                        && Views.TimelineView.RoundsDefenceRows(rs).First().Val == "5");
                }
                // A kept fight from before the tag reads as untagged, never as a crash.
                var legacyEv = System.Text.Json.JsonSerializer.Deserialize<CombatParser.FightEvent>("{\"t\":1,\"a\":\"slash\",\"v\":10,\"s\":0}");
                Check("rounds: pre-tag fight events load with an empty tag", legacyEv is not null && legacyEv.Tag == "");
            }

            // Per-mob resist table (8 Sep): landings and resists from the parser's
            // own lines, keyed so replay never double-counts; verdicts past 5 casts.
            {
                string rbPath = Path.Combine(Path.GetTempPath(), "eql_test_resists.json");
                try { File.Delete(rbPath); } catch { /* fresh */ }
                var rp = new CombatParser { SelfName = "Thorrak" };
                var rb = new ResistBook(new ConfigService(), rp, rbPath);
                rp.ProcessLine("[Tue Sep 08 20:00:00 2026] You have entered Eye of Veeshan.");
                rp.ProcessLine("[Tue Sep 08 20:00:01 2026] A greater sphinx scowls at you, ready to attack -- it appears to be quite formidable. (Lvl: 52)");
                rb.ProcessLine("[Tue Sep 08 20:00:01 2026] A greater sphinx scowls at you, ready to attack -- it appears to be quite formidable. (Lvl: 52)");
                rp.ProcessLine("[Tue Sep 08 20:00:02 2026] A greater sphinx resisted your Envenomed Breath!");
                rp.ProcessLine("[Tue Sep 08 20:00:05 2026] A greater sphinx resisted your Envenomed Breath!");
                rp.ProcessLine("[Tue Sep 08 20:00:08 2026] Thorrak hit a greater sphinx for 178 points of poison damage by Envenomed Breath.");
                rp.ProcessLine("[Tue Sep 08 20:00:12 2026] A greater sphinx resisted your Envenomed Breath!");
                rp.ProcessLine("[Tue Sep 08 20:00:15 2026] A greater sphinx resisted your Envenomed Breath!");
                rp.ProcessLine("[Tue Sep 08 20:00:20 2026] Thorrak hit a greater sphinx for 310 points of magic damage by Siphon Life.");
                var sphinx = rb.ForMob("a greater sphinx");
                var breath = sphinx.FirstOrDefault(c => c.Spell == "Envenomed Breath");
                Check("resists: resists and a landing count per mob per spell, article-insensitive",
                    breath is { Resisted: 4, Landed: 1 } && breath.School == "poison" && breath.Level == 52 && breath.Zone == "Eye of Veeshan");
                Check("resists: past 5 casts, 80% resisted reads nearly immune; 1 cast is no verdict",
                    rb.Notable("A greater sphinx") is { Count: 1 } nv && nv[0].Spell == "Envenomed Breath" && nv[0].Severity == "immune"
                    && ResistBook.Severity(0, 1) == "" && ResistBook.Severity(0.4, 5) == "resistant" && ResistBook.Severity(0.1, 5) == "fine");
                // Replay of the same lines changes nothing.
                rp.ProcessLine("[Tue Sep 08 20:00:12 2026] A greater sphinx resisted your Envenomed Breath!");
                rp.ProcessLine("[Tue Sep 08 20:00:08 2026] Thorrak hit a greater sphinx for 178 points of poison damage by Envenomed Breath.");
                Check("resists: replay is a no-op", rb.ForMob("a greater sphinx").First(c => c.Spell == "Envenomed Breath") is { Resisted: 4, Landed: 1 });
                // Your own damage on yourself or your pet never counts; a stranger's spell never counts.
                rp.PetName = "Jobaner";
                rp.ProcessLine("[Tue Sep 08 20:01:00 2026] Cognitive hit a greater sphinx for 90 points of fire damage by Ignite.");
                rp.ProcessLine("[Tue Sep 08 20:01:01 2026] Thorrak hit Jobaner for 5 points of magic damage by Siphon Life.");
                Check("resists: only YOUR casts on mobs are counted",
                    rb.ForMob("a greater sphinx").All(c => c.Spell != "Ignite") && rb.ForMob("Jobaner").Count == 0);
                string connedMob = ""; int connedLvl = 0;
                rb.Conned += (mm, ll) => { connedMob = mm; connedLvl = ll; };
                rb.ProcessLine("[Tue Sep 08 20:02:00 2026] A greater sphinx scowls at you, ready to attack -- it appears to be quite formidable. (Lvl: 52)");
                Check("con card: every /con announces the mob and level, even one already known",
                    connedMob == "a greater sphinx" && connedLvl == 52 && rb.CastsOn("A greater sphinx") == 6);
                var rb2 = new ResistBook(new ConfigService(), null, rbPath);
                Check("resists: the book survives a reload", rb2.ForMob("a greater sphinx").First(c => c.Spell == "Envenomed Breath").Resisted == 4);
                try { File.Delete(rbPath); } catch { /* temp */ }
            }

            // New at this level (8 Sep): unlocks by combo from the library's class levels.
            {
                var libL = new SpellLibrary(new ConfigService());
                var shd46 = libL.UnlocksAt(46, new[] { "SHD" });
                var combo46 = libL.UnlocksAt(46, new[] { "SHD", "SHM", "NEC" });
                var all46 = libL.UnlocksAt(46, Array.Empty<string>());
                Check("levelup: SHD unlocks Voice of Shadows and Summon Dead at 46 and nothing at 47 reads as 46",
                    shd46.Count == 2 && shd46.Any(u => u.Spell.Name == "Voice of Shadows" && u.Cls == "SHD") && shd46.Any(u => u.Spell.Name == "Summon Dead")
                    && libL.UnlocksAt(47, new[] { "SHD" }).All(u => u.Spell.Name != "Voice of Shadows"));
                Check("levelup: a three-class combo pools every class's unlocks",
                    combo46.Count == 7 && combo46.Any(u => u.Spell.Name == "Paralyzing Earth" && u.Cls == "NEC")
                    && combo46.Any(u => u.Spell.Name == "Strength" && u.Cls == "SHM"));
                Check("levelup: no combo = every class, never nothing", all46.Count > combo46.Count);
                // Effects (owner, 25 Sep): the card said DEBUFF for a nuke and BUFF for a heal.
                SpellLibrary.Spell? Sp(string n) => libL.Spells.FirstOrDefault(x => x.Name == n);
                Check("levelup: effects from eqlwiki — nuke, AE nuke, DoT, mez, heal, lifetap, calm, snare",
                    Sp("Flame Shock")?.Effect == "Direct damage" && Sp("Pillar of Fire")?.Effect == "AE damage"
                    && Sp("Stinging Swarm")?.Effect == "Damage over time" && Sp("Kelin's Lucid Lullaby")?.Effect == "Mez"
                    && Sp("Minor Healing")?.Effect == "Heal" && Sp("Drain Spirit")?.Effect == "Lifetap"
                    && Sp("Calm Animal")?.Effect == "Calm" && Sp("Ensnare")?.Effect == "Snare");
                Check("levelup: HP buffs stay buffs, per-tick heals are HoT / regen by length",
                    Sp("Courage")?.Effect == "Buff" && Sp("Aegolism")?.Effect == "Buff"
                    && Sp("Celestial Healing")?.Effect == "Heal over time" && Sp("Chloroplast")?.Effect == "Regen"
                    && Sp("Stoicism")?.Effect == "Heal over time");
                Check("levelup: effect colours follow the trigger types",
                    SpellLibrary.EffectColor("Damage over time") == TriggerColors.Dot && SpellLibrary.EffectColor("Heal") == TriggerColors.Heal
                    && SpellLibrary.EffectColor("Mez") == TriggerColors.Debuff && SpellLibrary.EffectColor("Haste") == TriggerColors.Buff);
                int withEffect = libL.Spells.Count(x => x.Effect.Length > 0);
                Check($"levelup: nearly every library spell carries an effect ({withEffect})", withEffect > 1380);
                var lp = new CombatParser();
                int dinged = 0;
                lp.LeveledUp += l => dinged = l;
                lp.ProcessLine("[Tue Sep 08 21:00:00 2026] You have gained a level! Welcome to level 46!");
                Check("levelup: the ding fires its own event even with the combo unknown", dinged == 46 && lp.CurrentClasses.Length == 0);
            }

            // Diagnostics bundle (8 Sep): chat and tells go, everything the
            // parser reads stays; the slice is the last N minutes of the FILE.
            Check("diag: tells, channels, says and shouts between players are chat",
                Diagnostics.IsChat("[Tue Sep 08 20:00:00 2026] Gorby tells General:1, 'why when i swapp loadout'")
                && Diagnostics.IsChat("[Tue Sep 08 20:00:00 2026] Cognitive tells you, 'inc'")
                && Diagnostics.IsChat("[Tue Sep 08 20:00:00 2026] You told Cognitive, 'ok'")
                && Diagnostics.IsChat("[Tue Sep 08 20:00:00 2026] You tell General:1, 'hi'")
                && Diagnostics.IsChat("[Tue Sep 08 20:00:00 2026] Sycopata tells the group, 'pull'")
                && Diagnostics.IsChat("[Tue Sep 08 20:00:00 2026] You say, 'I still seek guidance'")
                && Diagnostics.IsChat("[Tue Sep 08 20:00:00 2026] Bob says, 'lol'")
                && Diagnostics.IsChat("[Tue Sep 08 20:00:00 2026] Bob shouts, 'train'"));
            Check("diag: NPC speech, combat, loot and casts are not chat",
                !Diagnostics.IsChat("[Tue Sep 08 20:00:00 2026] Klok Lagnoz says, 'Welcome to my shop, Baskit.'")
                && !Diagnostics.IsChat("[Tue Sep 08 20:00:00 2026] The Kerran Sha`rr says, 'Something is wrrrong.'")
                && !Diagnostics.IsChat("[Tue Sep 08 20:00:00 2026] a rat says, 'squeak'")
                && !Diagnostics.IsChat("[Tue Sep 08 20:00:00 2026] A zol ghoul knight hits YOU for 42 points of damage.")
                && !Diagnostics.IsChat("[Tue Sep 08 20:00:00 2026] --You have looted Dark Reaver from a ghoul cavalier's corpse.--")
                && !Diagnostics.IsChat("[Tue Sep 08 20:00:00 2026] You begin casting Drain Soul VI.")
                && !Diagnostics.IsChat("[Tue Sep 08 20:00:00 2026] You assume a defensive stance."));
            {
                var diagLines = new List<string>
                {
                    "[Tue Sep 08 19:00:00 2026] You have entered Lower Guk.",
                    "[Tue Sep 08 19:40:00 2026] Bob tells you, 'old chat'",
                    "[Tue Sep 08 19:50:00 2026] A froglok hits YOU for 10 points of damage.",
                    "[Tue Sep 08 19:55:00 2026] Bob tells you, 'recent chat'",
                    "[Tue Sep 08 20:00:00 2026] You have slain a froglok!",
                };
                var slice = Diagnostics.Slice(diagLines, 15);
                Check("diag: the slice keeps the last 15 minutes of the file minus chat, and says so",
                    slice.Count == 3 && slice[0].StartsWith("# last 15 min") && slice[0].Contains("1 chat lines removed")
                    && slice[1].Contains("hits YOU") && slice[2].Contains("slain"));
                string zipPath = Path.Combine(Path.GetTempPath(), "eql_test_diag.zip");
                string fakeLog = Path.Combine(Path.GetTempPath(), "eqlog_Test_paineel.txt");
                File.WriteAllLines(fakeLog, diagLines);
                var dcs = new ConfigService();
                string summary = Diagnostics.BuildBundle(zipPath, dcs, fakeLog, 15, Diagnostics.About(dcs, new Models.AppConfig(), fakeLog, "selftest"));
                using (var z = System.IO.Compression.ZipFile.OpenRead(zipPath))
                {
                    var names = z.Entries.Select(x => x.FullName).ToList();
                    Check("diag: the bundle carries about.txt and the scrubbed game-log slice",
                        names.Contains("about.txt") && names.Contains("game-log-last-15min.txt") && summary.Contains("chat removed"));
                }
                try { File.Delete(zipPath); File.Delete(fakeLog); } catch { /* temp */ }
            }
            // Offline voice packs (9 Sep): catalog, unzip, and the adapter pointer.
            {
                Check("voice packs: the catalog names distinct https packs with distinct folders",
                    VoicePacks.Catalog.Count >= 4
                    && VoicePacks.Catalog.All(p => p.Url.StartsWith("https://", StringComparison.Ordinal) && p.Url.EndsWith(".Msix", StringComparison.Ordinal))
                    && VoicePacks.Catalog.Select(p => p.Folder).Distinct().Count() == VoicePacks.Catalog.Count);
                Check("voice packs: the expected picker name drops 'Online'",
                    VoicePacks.ExpectedVoiceName(VoicePacks.Catalog[0]) == "Microsoft Sonia (Natural) - English (United Kingdom)");
                string vpTmp = Path.Combine(Path.GetTempPath(), "eql_test_voicepack");
                try { Directory.Delete(vpTmp, true); } catch { /* fresh */ }
                Directory.CreateDirectory(vpTmp);
                string fakeMsix = Path.Combine(vpTmp, "fake.Msix");
                using (var z = System.IO.Compression.ZipFile.Open(fakeMsix, System.IO.Compression.ZipArchiveMode.Create))
                {
                    var en = z.CreateEntry("AppxManifest.xml");
                    using var w = new StreamWriter(en.Open()); w.Write("<Package/>");
                }
                string outDir = Path.Combine(vpTmp, "MicrosoftWindows.Voice.en-GB.Sonia.1");
                VoicePacks.Extract(fakeMsix, outDir);
                Check("voice packs: an MSIX unzips like a zip into the pack folder", File.Exists(Path.Combine(outDir, "AppxManifest.xml")));
                string realKey = VoicePacks.EnumeratorKey;
                VoicePacks.EnumeratorKey = @"Software\EQL_Assistant_Selftest\Enumerator";
                try
                {
                    VoicePacks.PointAdapterAt(vpTmp);
                    Check("voice packs: the adapter pointer lands in the user hive with local voices enabled",
                        VoicePacks.CurrentPath() == vpTmp);
                }
                finally
                {
                    VoicePacks.EnumeratorKey = realKey;
                    try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\EQL_Assistant_Selftest", false); } catch { /* test key */ }
                }
                try { Directory.Delete(vpTmp, true); } catch { /* temp */ }
            }
            Check("voices: an Online natural voice is flagged, an offline one is not",
                TriggerManagerWindow.IsOnlineVoice("Microsoft Jenny Online (Natural) - English (United States)")
                && !TriggerManagerWindow.IsOnlineVoice("Microsoft Jenny (Natural) - English (United States)")
                && !TriggerManagerWindow.IsOnlineVoice(""));

            // The class epics (25 Nov, ahead of Kunark): a second pack in the same engine — parts, optional
            // steps, any-one-of kills, combines, unnamed hand-ins, and a hand-in that vouches only for
            // the steps that made its items.
                {
                    string epPath = Path.Combine(Path.GetTempPath(), "eql_test_epics.json");
                    try { File.Delete(epPath); } catch { /* fresh */ }
                    var eq = new QuestLines(new ConfigService(), null, epPath);
                    var shd = eq.Quests.First(q => q.Key == "epic-shd");
                    var shm = eq.Quests.First(q => q.Key == "epic-shm");
                    var enc = eq.Quests.First(q => q.Key == "epic-enc");
                    QuestLines.Step St(QuestLines.Quest q, string id) => q.Steps.First(x => x.Id == id);
                    var e0 = new DateTime(2026, 12, 9, 20, 0, 0);
                    string EL(int sec, string body) => $"[{e0.AddSeconds(sec).ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)}] {body}";
                    Check("epics: the epics load as their own pack beside the three notable lines; the shadow knight's 33 steps count 20 — 13 are optional",
                        eq.QuestsIn("epics").Count == 16 && eq.QuestsIn("epics").Select(q => q.Classes[0]).Distinct().Count() == 16
                        && eq.QuestsIn("epics").Sum(q => q.Steps.Count) == 471
                        && eq.QuestsIn("epics").All(q => q.Classes.Count == 1 && q.Reward.Length > 0 && q.Wiki.StartsWith("https://", StringComparison.Ordinal)
                            && (q.RewardStats.Contains("Slot:", StringComparison.Ordinal) || q.Key == "epic-bst") && q.Steps.All(x => x.Part.Length > 0 && x.Title.Length > 0))
                        && eq.QuestsIn("").Count == 3 && shd.Pack == "epics" && shd.Steps.Count == 33
                        && eq.RequiredCount(shd) == 20 && eq.NextStep(shd) == St(shd, "ghoulbane")
                        && eq.NoticeOf("epics") == "" && eq.NoticeOf("") == ""
                        && eq.FooterOf("epics").Contains("Beastlord", StringComparison.Ordinal)
                        && shd.Steps.Select(x => x.Part).Distinct().Count() == 5 && shd.Warning.Length > 0 && shd.Start == "Kurron Ni · The Overthere");

                    // Any one of the three golems, and the sword — but a kill and a drop start nothing.
                    eq.ProcessLine(EL(0, "You have slain Dread!"));
                    eq.ProcessLine(EL(1, "--You have looted a Soul Leech, Dark Sword of Blood from Dread's corpse.--"));
                    bool waits = !eq.IsDone(shd, St(shd, "soul-leech")) && eq.PartialOf(shd, St(shd, "soul-leech")).Contains("kill:dread") && !eq.Started(shd);
                    // The Teydar hand-in is intent. It vouches for the three steps that made its items —
                    // not for the Ghoulbane or the Blade of Abrogation, which merely stand earlier in the part.
                    eq.ProcessLine(EL(10, "You offered 1 Drake Spine to Teydar."));
                    eq.ProcessLine(EL(10, "You offered 1 Decrepit Hide to Teydar."));
                    eq.ProcessLine(EL(10, "You offered 1 Enchanted Platinum Bar to Teydar."));
                    eq.ProcessLine(EL(12, "You complete the trade with Teydar."));
                    Check("epics: any one of Fright, Dread or Terror serves; the hand-in starts the quest, proves the waiting kill and vouches only for the steps that made its items",
                        waits && eq.IsDone(shd, St(shd, "sheath")) && eq.MarkOf(shd, St(shd, "soul-leech"))!.How == "auto"
                        && eq.MarkOf(shd, St(shd, "drake-spine"))!.How == "implied" && eq.MarkOf(shd, St(shd, "hide"))!.How == "implied" && eq.MarkOf(shd, St(shd, "bar"))!.How == "implied"
                        && !eq.IsDone(shd, St(shd, "ghoulbane")) && !eq.IsDone(shd, St(shd, "abrogation")) && !eq.IsDone(shd, St(shd, "soulcase"))
                        && !eq.IsDone(shd, St(shd, "kurron-hail")) && eq.DoneCount(shd) == 5 && eq.NextStep(shd) == St(shd, "ghoulbane"));

                    // A combine that names its product proves itself on the game's line — and vouches for the kill and the talk behind its two inputs.
                    eq.ProcessLine(EL(20, "You have fashioned the items together to create something new: Heart of the Innocent."));
                    Check("epics: the combine line proves a combine that names what it makes, and the steps behind its inputs",
                        eq.MarkOf(shd, St(shd, "heart"))!.How == "auto" && eq.IsDone(shd, St(shd, "kyrenna")) && eq.IsDone(shd, St(shd, "soulcase"))
                        && !eq.IsDone(shd, St(shd, "caradon")) && !eq.IsDone(shd, St(shd, "will")) && eq.DoneCount(shd) == 8);

                    // An optional step can be ticked; it never moves the count.
                    eq.Tick(shd, St(shd, "kurron-hail"));
                    Check("epics: an optional step ticks without counting", eq.IsDone(shd, St(shd, "kurron-hail")) && eq.DoneCount(shd) == 8 && !eq.IsComplete(shd));

                    // One NPC, six hand-ins (the shaman's Spirit Sentinel): each trade proves the step whose item it carried and no other —
                    // the three books are named after eqprogression.com's guide, eqlwiki's page leaving them out.
                    eq.ProcessLine(EL(30, "You say, 'I wish to know more'"));
                    bool started = eq.IsDone(shm, St(shm, "tiny-gem")) && eq.Started(shm);
                    eq.ProcessLine(EL(40, "You offered 1 Sparkling Gem to Spirit Sentinel."));
                    eq.ProcessLine(EL(41, "You complete the trade with Spirit Sentinel."));
                    bool gem = eq.IsDone(shm, St(shm, "sentinel")) && !eq.IsDone(shm, St(shm, "report")) && !eq.IsDone(shm, St(shm, "books"));
                    eq.ProcessLine(EL(50, "You complete the trade with Spirit Sentinel.")); // a trade with nothing of the quest's in it
                    bool empty = !eq.IsDone(shm, St(shm, "report")) && !eq.IsDone(shm, St(shm, "books")) && !eq.IsDone(shm, St(shm, "diary"));
                    foreach (var book in new[] { "Crusades of the High Scale", "Head Housekeeper's Log", "Historic Article" })
                        eq.ProcessLine(EL(60, $"You offered 1 {book} to Spirit Sentinel."));
                    eq.ProcessLine(EL(61, "You complete the trade with Spirit Sentinel."));
                    Check("epics: one NPC, many hand-ins — a trade proves the step whose items it carried, an empty trade proves nothing",
                        started && gem && empty && eq.IsDone(shm, St(shm, "books")) && eq.IsDone(shm, St(shm, "ghiosk"))
                        && !eq.IsDone(shm, St(shm, "report")) && !eq.IsDone(shm, St(shm, "diary")) && !eq.IsDone(shm, St(shm, "spear")));

                    // The last step vouches for the whole quest; an unstarted quest ignores a stray trade.
                    Check("epics: a trade proves nothing on a quest never started", !eq.IsDone(enc, St(enc, "piece3")) && !eq.Started(enc));
                    eq.ProcessLine(EL(70, "You offered 1 Bundle of Staves to a sarnak imitator."));
                    eq.ProcessLine(EL(71, "You complete the trade with a sarnak imitator."));
                    var eq2 = new QuestLines(new ConfigService(), null, epPath);
                    var enc2 = eq2.Quests.First(q => q.Key == "epic-enc");
                    Check("epics: the final hand-in completes the quest — every one of its 41 steps — and the progress survives a reload",
                        eq.IsComplete(enc) && eq.DoneCount(enc) == 41 && eq.NextStep(enc) is null && eq2.IsComplete(enc2)
                        && eq2.DoneCount(eq2.Quests.First(q => q.Key == "epic-shd")) == 8);
                    // Prefarm (31 Dec): what a quest takes from the world, read off its own steps, against the dump.
                    {
                        string pfPath = Path.Combine(Path.GetTempPath(), "eql_test_prefarm.json");
                        try { File.Delete(pfPath); } catch { /* fresh */ }
                        var pq = new QuestLines(new ConfigService(), null, pfPath);
                        var pShd = pq.Quests.First(q => q.Key == "epic-shd");
                        bool PDone(QuestLines.Step s) => pq.IsDone(pShd, s);
                        var fresh = QuestPrefarm.Items(pShd, PDone);
                        var req = fresh.Where(i => !i.Optional).ToList();
                        Check("prefarm: the shadow knight's list is what its steps take from the world — drops, a purchase — never what an NPC hands over, a combine makes or the reward itself",
                            req.Select(i => i.Name).SequenceEqual(new[] { "Ghoulbane", "Soul Leech, Dark Sword of Blood", "Blade of Abrogation", "Drake Spine", "Decrepit Hide",
                                "Enchanted Platinum Bar", "Cell Key", "Blood of Kyrenna", "Heart of Kyrenna", "Head of Glohnor", "Glohnor wrappings" })
                            && fresh.All(i => i.Name != "Innoruuk's Curse" && i.Name != "Decrepit Sheath" && i.Name != "Heart of the Innocent"));
                        var key = req.First(i => i.Name == "Cell Key");
                        var leech = req.First(i => i.Name == "Soul Leech, Dark Sword of Blood");
                        var bar = req.First(i => i.Name == "Enchanted Platinum Bar");
                        Check("prefarm: a row says where — \"The Hole, the city bank\" is the zone and the spot, any one of four mobs, a purchase is no zone; the optional parts' items are marked",
                            key is { Zone: "The Hole", Detail: "the city bank", From: "drops from a mimic", How: "kill" }
                            && leech.From == "drops from Cazic-Thule, Fright, Dread or Terror" && leech.Zone == "Plane of Fear"
                            && bar is { How: "buy", Zone: "" } && QuestPrefarm.Verb(bar.How) == "BUY"
                            && fresh.Where(i => i.Optional).Select(i => i.Name).Contains("Dusty Tome"));
                        var pRows = InventoryStore.CarryAll(InventoryStore.Parse(PrefarmDemoDump())).Rows;
                        var chk = QuestPrefarm.Check(pShd, req, pRows, PDone);
                        QuestPrefarm.Row RowOf(string n) => chk.First(r => r.Item.Name == n);
                        Check("prefarm: the dump says HAVE with the place, and holding the sheath covers the three pieces that went into it — five of eleven in hand",
                            RowOf("Ghoulbane") is { Have: 1, Where: "General 1-Slot1", InHand: true } && RowOf("Cell Key").Where == "Bank3"
                            && RowOf("Drake Spine") is { Have: 0, CoveredBy: "Decrepit Sheath", InHand: true } && RowOf("Enchanted Platinum Bar").CoveredBy == "Decrepit Sheath"
                            && RowOf("Blood of Kyrenna") is { InHand: false, CoveredBy: "" } && chk.Count(r => r.InHand) == 5);
                        var p0 = new DateTime(2026, 12, 30, 20, 0, 0);
                        string PL(int sec, string body) => $"[{p0.AddSeconds(sec).ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)}] {body}";
                        foreach (var it in new[] { "Drake Spine", "Decrepit Hide", "Enchanted Platinum Bar" }) pq.ProcessLine(PL(0, $"You offered 1 {it} to Teydar."));
                        pq.ProcessLine(PL(2, "You complete the trade with Teydar."));
                        var after = QuestPrefarm.Items(pShd, PDone).Where(i => !i.Optional).ToList();
                        pq.ProcessLine(PL(5, "You have slain a mimic!"));
                        pq.ProcessLine(PL(6, "--You have looted a Cell Key from a mimic's corpse.--"));
                        Check("prefarm: a looted row carries the day the log saw it — it is a claim to hold against the dump, not a HAVE",
                            QuestPrefarm.Items(pShd, PDone, s => pq.MarkOf(pShd, s)?.When).First(i => i.Name == "Cell Key") is { Looted: true, LootedAt: { } la } && la == p0.AddSeconds(6)
                            && QuestPrefarm.Items(pShd, PDone).First(i => i.Name == "Cell Key").LootedAt is null);
                        {
                            string TB = ((char)9).ToString();
                            var part = InventoryStore.Parse("Location" + TB + "Name" + TB + "ID" + TB + "Count" + TB + "Slots\r\nGeneral 1" + TB + "Cell Key" + TB + "1" + TB + "1" + TB + "0\r\nBank1" + TB + "Rusty Dagger" + TB + "2" + TB + "1" + TB + "0\r\n");
                            var cov = InventoryStore.Coverage(part);
                            Check("dump coverage: a dump says which storages it holds — bags and bank in, the hoard and the depot not — and the one-line word counts them",
                                cov.Count == 7 && cov.First(c => c.Label == "Bags").In && cov.First(c => c.Label == "Bank").In && !cov.First(c => c.Label == "Dragon's Hoard").In
                                && !cov.First(c => c.Label == "Depot").In
                                && InventoryStore.CoverageText(part).StartsWith($"Inventory dump: {cov.Count(c => c.In)} of 7 storages included — missing ", StringComparison.Ordinal)
                                && InventoryStore.CoverageText(part).Contains("Dragon's Hoard"));
                        }
                        Check("prefarm: an item whose hand-in is done is spent and leaves the list",
                            after.Count == 8 && after.All(i => i.Name != "Drake Spine" && i.Name != "Enchanted Platinum Bar"));
                        // Left-over quest items: the dump against what the open steps still consume (the sheath pieces are handed in).
                        var lRows = InventoryStore.CarryAll(InventoryStore.Parse(LeftoverDemoDump())).Rows;
                        var left = QuestPrefarm.Leftovers(pq.Quests, pq.QuestsIn("epics"), (q, s) => pq.IsDone(q, s), q => pq.IsComplete(q), lRows);
                        Check("left-over: an item whose hand-in is done is spare, a second copy where one is wanted is one spare — a wanted sword, a worn one and a plain hammer are not",
                            left.Select(l => (l.Item, l.Spare)).OrderBy(x => x.Item).SequenceEqual(new[] { ("Cell Key", 1), ("Decrepit Hide", 2), ("Drake Spine", 1) })
                            && left.First(l => l.Item == "Cell Key") is { Held: 2, Wanted: 1, Quest: "Shadow Knight Epic" } gb && gb.Rows.Select(r => r.Location).SequenceEqual(new[] { "Bank2", "Bank3" })
                            && left.First(l => l.Item == "Drake Spine").Why == "every step that takes it is done");
                        {
                            var goneNow = new Dictionary<string, int> { [QuestLines.Key("Drake Spine")] = 1, [QuestLines.Key("Decrepit Hide")] = 1 };
                            var leftGone = QuestPrefarm.Leftovers(pq.Quests, pq.QuestsIn("epics"), (q, s) => pq.IsDone(q, s), q => pq.IsComplete(q), lRows, goneNow);
                            Check("left-over: an item destroyed since the dump leaves the list, one of several destroyed is one spare less and says so",
                                leftGone.Select(l => (l.Item, l.Spare)).OrderBy(x => x.Item).SequenceEqual(new[] { ("Cell Key", 1), ("Decrepit Hide", 1) })
                                && leftGone.First(l => l.Item == "Decrepit Hide").Why.EndsWith("1 destroyed or handed in since the dump", StringComparison.Ordinal));
                            var gotNow = new Dictionary<string, int> { [QuestLines.Key("Cell Key")] = 1, [QuestLines.Key("Drake Spine")] = 1 };
                            var leftGot = QuestPrefarm.Leftovers(pq.Quests, pq.QuestsIn("epics"), (q, s) => pq.IsDone(q, s), q => pq.IsComplete(q), lRows.Where(r => r.Name != "Drake Spine").ToList(), null, gotNow);
                            Check("left-over: an item looted since the dump counts — one more spare beside the dump's copies, and a row of its own when the dump has none",
                                leftGot.First(l => l.Item == "Cell Key") is { Held: 3, Spare: 2 } gk && gk.Rows[^1] is { Location: "looted since the dump", Count: 1 }
                                && leftGot.First(l => l.Item == "Drake Spine") is { Held: 1, Spare: 1 } gs && gs.Rows.Count == 1);
                            {
                                var day = new DateTime(2027, 1, 1, 18, 2, 9);
                                var fromLedger = QuestPrefarm.WithLedger(QuestPrefarm.Items(pShd, s => false), n => n == "Cell Key" ? day : null);
                                Check("prefarm: an item the loot history kept is LOOTED with its day though no step is marked — the others stay to farm",
                                    fromLedger.First(i => i.Name == "Cell Key") is { Looted: true, LootedAt: { } ld } && ld == day
                                    && fromLedger.Count(i => i.Looted) == 1);
                                string ltPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "eql-lastloot-" + Guid.NewGuid().ToString("N"));
                                var lt = new LootTracker(new ConfigService(), ltPath + "-loot.json");
                                var lq = new QuestLines(new ConfigService(), lt, ltPath + "-quests.json");
                                lt.ProcessLine("[Fri Jan 01 18:02:09 2027] --You have looted a Power of Earth from a faerie guard's corpse.--");
                                bool keptSeen = lq.LastLooted("Power of Earth") == day && lq.LastLooted("Power of Fire") is null;
                                lq.ProcessLine("[Fri Jan 01 18:05:00 2027] You successfully destroyed 1 Power of Earth.");
                                Check("prefarm: the loot history names the day an item was kept, and a destroy after it takes the word back",
                                    keptSeen && lq.LastLooted("Power of Earth") is null);
                                try { System.IO.File.Delete(ltPath + "-loot.json"); System.IO.File.Delete(ltPath + "-quests.json"); } catch { }
                            }
                            {
                                var day2 = new DateTime(2027, 1, 1, 18, 57, 0);
                                var pfItems = QuestPrefarm.Items(pShd, s => false).Where(i => !i.Optional && i.Later.Length == 0).ToList();
                                var noRows = new List<InventoryStore.CarryRow>();
                                var moved = new Dictionary<string, (int N, DateTime At)> { [QuestLines.Key("Cell Key")] = (1, day2) };
                                var ticked = QuestPrefarm.Check(pShd, pfItems, noRows, s => false, moved).First(r => r.Item.Name == "Cell Key");
                                var dumpOnly = QuestPrefarm.Check(pShd, pfItems, lRows, s => false).First(r => r.Item.Name == "Cell Key");
                                var lostAll = QuestPrefarm.Check(pShd, pfItems, lRows, s => false, new Dictionary<string, (int N, DateTime At)> { [QuestLines.Key("Cell Key")] = (-dumpOnly.Have, default) }).First(r => r.Item.Name == "Cell Key");
                                Check("prefarm: an item looted after the dump is in hand with its day, and a dump copy destroyed since is not",
                                    ticked is { InHand: true, Where: "looted 1 Jan, 18:57" } && dumpOnly.InHand && lostAll is { Have: 0, InHand: false });
                            }
                            string dqPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "eql-destroyed-" + Guid.NewGuid().ToString("N") + ".json");
                            var dq = new QuestLines(new ConfigService(), null, dqPath);
                            dq.ProcessLine("[Fri Jan 01 15:29:20 2027] You successfully destroyed 1 Cell Key.");
                            Check("left-over: the destroy lines the log printed after the dump are counted, the ones before it are not",
                                dq.GoneSince(new DateTime(2027, 1, 1, 15, 0, 0)).GetValueOrDefault(QuestLines.Key("Cell Key")) == 1
                                && dq.GoneSince(new DateTime(2027, 1, 1, 16, 0, 0)).Count == 0);
                            dq.ProcessLine("[Fri Jan 01 15:40:01 2027] You offered 1 Cell Key to Caradon.");
                            bool notYet = dq.GoneSince(new DateTime(2027, 1, 1, 15, 30, 0)).Count == 0;
                            dq.ProcessLine("[Fri Jan 01 15:40:03 2027] You complete the trade with Caradon.");
                            Check("left-over: an item handed in after the dump is gone too — once the trade completes, not on the offer alone",
                                notYet && dq.GoneSince(new DateTime(2027, 1, 1, 15, 30, 0)).GetValueOrDefault(QuestLines.Key("Cell Key")) == 1);
                            try { System.IO.File.Delete(dqPath); } catch { }
                        }
                        // Counts and things no step yields — the Trials of Cabilis.
                        var cab = pq.Quests.First(q => q.Key == "cab-war");
                        var cItems = QuestPrefarm.Items(cab, s => pq.IsDone(cab, s));
                        var bones = cItems.FirstOrDefault(i => i.Name == "Bone Fragment");
                        string T9 = ((char)9).ToString();
                        var twoBones = InventoryStore.CarryAll(InventoryStore.Parse("Location" + T9 + "Name" + T9 + "ID" + T9 + "Count" + T9 + "Slots\r\nGeneral2" + T9 + "Bone Fragment" + T9 + "13073" + T9 + "2" + T9 + "0\r\n")).Rows;
                        var short2 = QuestPrefarm.Check(cab, cItems, twoBones, s => pq.IsDone(cab, s)).First(r => r.Item.Name == "Bone Fragment");
                        Check("prefarm: a consumed item no step yields takes its count from the combine times how often it is done (8 × 7), and its source from the guide — two of 56 is not in hand",
                            bones is { How: "make", Need: 56, Later.Length: > 0 } && short2 is { Have: 2, InHand: false }
                            && cItems.First(i => i.Name == "Flask of Bloodwater") is { How: "bring", From: "bring it — the quest names no source" }
                            && pq.Quests.Where(q => QuestLines.IsClassPack(q.Pack)).All(q => QuestPrefarm.Items(q, _ => false).Count > 0));
                        // The audit against the guides (31 Dec): called mobs, given copies, per-quest counts, placed sources.
                        QuestPrefarm.Item Pf(string quest, string item) { var aq = pq.Quests.First(q => q.Key == quest); return QuestPrefarm.Items(aq, _ => false).First(i => i.Name == item); }
                        Check("prefarm: the drop of a mob the quest itself calls is marked — Kyrenna comes for the Cell Key, the key itself is farmed ahead; a temporary skull likewise",
                            Pf("epic-shd", "Blood of Kyrenna").Later.Contains("Cell Key") && Pf("epic-shd", "Cell Key").Later == ""
                            && Pf("epic-bst", "Totem of the Wolf").Later.Contains("Scout Rauntiq") && Pf("cab-shd", "Glowing Skull").Later.Contains("temporary")
                            && Pf("epic-dru", "Pulsing Green Stone") is { Later: "", Zone: "Karnor's Castle" } pg && pg.From.StartsWith("drops from Drusella Sathir", StringComparison.Ordinal)
                            && Pf("epic-dru", "Pod of Seawater") is { Later: "", Zone: "Lake of Ill Omen" } && Pf("epic-clr", "Pearlescent Fragment") is { Need: 4, Later: "", Zone: "Skyfire Mountains" });
                        Check("prefarm: a copy an NPC gives or a combine makes is not farmed — two of the three heads, nine of the ten pages, one hand, one totem",
                            Pf("cab-war", "Froglok Head").Need == 2 && Pf("cab-shd", "Page of a Tome").Need == 9
                            && Pf("cab-mnk", "Iksar Left Hand").Need == 1 && Pf("cab-shm", "Ton Warrior Totem").Need == 1 && Pf("cab-bst", "Battle Plans").Need == 8);
                        Check("prefarm: the guide's count and place — three pike heads from Grugl, two clays, a forage item under its own zone, a bead under its zone with FARM",
                            Pf("cab-war", "Raw Pike Head") is { Need: 3, How: "buy", Zone: "Cabilis" } && Pf("cab-shm", "Mendglow Clay") is { Need: 2, Zone: "Burning Woods" }
                            && Pf("epic-dru", "Ripened Heartfruit") is { How: "forage", Zone: "Greater Faydark" } && Pf("epic-rng", "Sweetened Mudroot").Zone == "Misty Thicket"
                            && Pf("cab-mnk", "Goblin Scout Beads") is { How: "kill", Zone: "Lake of Ill Omen" } bd && QuestPrefarm.Verb(bd.How) == "FARM"
                            && QuestPrefarm.Verb(Pf("cab-bst", "Noodles").How) == "MAKE" && Pf("epic-shm", "Marr's Promise").From == "drops from Tabien the Goodly");
                        Check("prefarm: one item from several steps names every mob — the six scrolls, the two pipes",
                            Pf("cab-shd", "Illegible Scroll") is { Need: 6 } sc && sc.From.Contains("failed crypt raider") && sc.From.Contains("Spectral Courier (City of Mist)") && sc.From.Contains("a dark ass`t librarian")
                            && Pf("epic-mnk", "A Metal Pipe") is { Need: 2 } mp && mp.From.Contains("a drolvarg pawbuster (Karnor's Castle)"));
                    }
                    // Names the game may spell its own way: a mob's leading article and a question mark never matter.
                    var war = eq.Quests.First(q => q.Key == "epic-war");
                    var brd = eq.Quests.First(q => q.Key == "epic-brd");
                    var wiz = eq.Quests.First(q => q.Key == "epic-wiz");
                    eq.ProcessLine(EL(80, "You say, 'What favor?'"));
                    eq.ProcessLine(EL(81, "You have slain The Spiroc Lord!"));
                    eq.ProcessLine(EL(82, "--You have looted a Spiroc Wingblade from The Spiroc Lord's corpse.--"));
                    eq.ProcessLine(EL(83, "An amygdalan warrior has been slain by Thorrak!"));
                    Check("epics: the wiki's \"Spiroc Lord\" is the game's \"The Spiroc Lord\", and \"What favor\" is said with or without its question mark",
                        eq.IsDone(war, St(war, "favor")) && eq.IsDone(war, St(war, "wingblade"))
                        && QuestLines.KillSeen(eq.PartialOf(brd, St(brd, "tendril")), "Amygdalan warrior") && !eq.IsDone(brd, St(brd, "tendril")));
                    // The ranger's epic ends in two swords that finish apart: Earthcaller's hand-in vouches for the chain
                    // behind the Refined Mithril Blade and the emerald — never for Swiftwind, though it is the last step.
                    var rng = eq.Quests.First(q => q.Key == "epic-rng");
                    eq.ProcessLine(EL(84, "You offered 1 Shattered Emerald of Corruption to Xanuusus."));
                    eq.ProcessLine(EL(84, "You offered 1 Refined Mithril Blade to Xanuusus."));
                    eq.ProcessLine(EL(85, "You complete the trade with Xanuusus."));
                    Check("epics: the ranger's two swords finish apart — Earthcaller's hand-in marks its own chain and leaves Swiftwind's alone",
                        rng.Parallel && eq.IsDone(rng, St(rng, "earthcaller")) && eq.IsDone(rng, St(rng, "blade")) && eq.IsDone(rng, St(rng, "ancients"))
                        && eq.IsDone(rng, St(rng, "jaeil")) && eq.IsDone(rng, St(rng, "sphere")) && eq.IsDone(rng, St(rng, "emerald"))
                        && !eq.IsDone(rng, St(rng, "swiftwind")) && !eq.IsDone(rng, St(rng, "stone")) && !eq.IsDone(rng, St(rng, "telin")) && !eq.IsComplete(rng)
                        && !eq.IsDone(eq.Quests.First(q => q.Key == "epic-dru"), St(eq.Quests.First(q => q.Key == "epic-dru"), "xanuusus")));
                    // An epic's last step vouches for the whole quest — the wizard's is the Magically Sealed Bag (named after
                    // eqprogression.com), the shadow knight's a kill and a drop, which on a started quest counts just the same.
                    eq.ProcessLine(EL(90, "You offered 1 Magically Sealed Bag to Solomen."));
                    eq.ProcessLine(EL(91, "You complete the trade with Solomen."));
                    bool wizDone = eq.IsComplete(wiz) && eq.DoneCount(wiz) == eq.RequiredCount(wiz) && eq.MarkOf(wiz, St(wiz, "staff"))!.How == "auto";
                    eq.ProcessLine(EL(95, "You have slain Lhranc!"));
                    eq.ProcessLine(EL(96, "--You have looted a Innoruuk's Curse from Lhranc's corpse.--"));
                    var bst = eq.Quests.First(q => q.Key == "epic-bst");
                    Check("epics: an epic's last step vouches for the whole quest — a hand-in, or the shadow knight's final kill and drop; the marks survive a reload",
                        wizDone && eq.IsComplete(shd) && eq.MarkOf(shd, St(shd, "curse"))!.How == "auto" && eq.MarkOf(shd, St(shd, "lhranc"))!.How == "implied"
                        && !eq.IsDone(shd, St(shd, "kurron-kill"))
                        && new QuestLines(new ConfigService(), null, epPath) is var eq3 && eq3.IsComplete(eq3.Quests.First(q => q.Key == "epic-wiz"))
                        && eq3.IsComplete(eq3.Quests.First(q => q.Key == "epic-shd")));
                    Check("epics: the Beastlord epic is EQ Legends' own (eqlwiki) — Dumu in the Field of Bone, no Luclin zone left, six scouts make twelve totem steps, its prefarm is the commendation, two gems, the padding and the skyiron",
                        bst.Wiki == "https://eqlwiki.com/Beastlord_Epic_Quest" && bst.Start.StartsWith("Elder Animist Dumu ·", StringComparison.Ordinal)
                        && !bst.Steps.Any(x => new[] { "Shar Vahl", "Grimling", "Fungus Grove", "Maiden's Eye", "The Deep", "The Grey" }.Any(zn => x.Zone.Contains(zn, StringComparison.Ordinal)))
                        && QuestPrefarm.Items(bst, _ => false).Where(i => i.Later.Length == 0).Select(i => (i.Name, i.Need, i.Zone)).SequenceEqual(new[] {
                            ("Ancient War Commendation", 1, "Karnor's Castle"), ("Gem of the Void", 2, "Trakanon's Teeth"), ("Chunk of Dense Fungal Padding", 1, "Old Sebilis"), ("Shard of Skyiron", 1, "City of Mist") })
                        && QuestPrefarm.Items(eq.Quests.First(q => q.Key == "epic-ber"), _ => false).First(i => i.Name == "Gate Potion").How == "make"
                        && bst.RewardStats == "" && bst.Steps.Count(x => x.Part == "The Six Spirit Totems") == 14
                        && bst.Steps.Count(x => x.Id.EndsWith("-spirit", StringComparison.Ordinal)) == 6 && eq.RequiredCount(bst) == bst.Steps.Count);
                    try { File.Delete(epPath); } catch { /* temp */ }

                    // The Quests window: the Epics tab is real, opens on your combo's epics and folds the rest.
                    // The Trials of Cabilis (16 Dec): Kunark's six class quest lines, a third pack in the same engine.
                    {
                        var cab = eq.QuestsIn("cabilis");
                        var cshd = cab.First(q => q.Key == "cab-shd");
                        var cmnk = cab.First(q => q.Key == "cab-mnk");
                        Check("cabilis: six class trials load as their own pack — 268 steps, every one in a part, the penance optional, the unwritten roads closed by a hand-ticked step",
                            cab.Count == 6 && cab.Select(q => q.Classes[0]).OrderBy(c => c).SequenceEqual(new[] { "BST", "MNK", "NEC", "SHD", "SHM", "WAR" })
                            && cab.Sum(q => q.Steps.Count) == 268 && cab.All(q => q.Steps.All(x => x.Part.Length > 0 && x.Title.Length > 0) && q.Wiki.StartsWith("https://eqlwiki.com/", StringComparison.Ordinal))
                            && cshd.Reward == "Greenmist" && cshd.RewardStats.Contains("Slot:", StringComparison.Ordinal) && cshd.Steps.Count == 62 && eq.RequiredCount(cshd) == 53
                            && cshd.Steps.Take(8).All(x => x.Optional && x.Part.StartsWith("The Penance", StringComparison.Ordinal))
                            && eq.NextStep(cshd) == St(cshd, "pawn-ask") && St(cshd, "gm-forge2").Make.Contains("Greenmist")
                            && cmnk.Reward == "Whistling Fists" && cmnk.Steps[^1] is { Id: "fists", Kind: "quest" } && cab.First(q => q.Key == "cab-bst").Steps.All(x => !x.Part.StartsWith("The Penance", StringComparison.Ordinal))
                            && eq.NoticeOf("cabilis") == "" && eq.QuestsIn("epics").Count == 16 && eq.QuestsIn("").Count == 3
                            && QuestLines.IsClassPack("cabilis") && QuestLines.IsClassPack("epics") && !QuestLines.IsClassPack(""));

                        string cbPath = Path.Combine(Path.GetTempPath(), "eql_test_cabilis.json");
                        try { File.Delete(cbPath); } catch { /* fresh */ }
                        var cq = new QuestLines(new ConfigService(), null, cbPath);
                        var qshd = cq.Quests.First(q => q.Key == "cab-shd");
                        cq.ProcessLine(EL(0, "You say, 'I wish to perform the test of a pawn'"));
                        cq.ProcessLine(EL(900, "You have fashioned the items together to create something new: Full Pack of Sarnak Heads."));
                        Check("cabilis: the shadow knight's first test ticks from the log — the said phrase and the pack's combine line; the penance never counts",
                            cq.IsDone(qshd, St(qshd, "pawn-ask")) && cq.IsDone(qshd, St(qshd, "pawn-pack")) && !cq.IsDone(qshd, St(qshd, "pen-start"))
                            && cq.DoneCount(qshd) >= 2 && !cq.IsComplete(qshd));
                        try { File.Delete(cbPath); } catch { /* temp */ }
                    }

                    string vwPath = Path.Combine(Path.GetTempPath(), "eql_test_epics_view.json");
                    try { File.Delete(vwPath); } catch { /* fresh */ }
                    var csE = new ConfigService();
                    var qlE = new QuestLines(csE, null, vwPath);
                    // cards are what you tracked or started, whatever /who says: the necromancer is in the combo and untouched
                    qlE.SetTracked(qlE.Quests.First(q => q.Key == "epic-shd"), true);
                    { var q1 = qlE.Quests.First(q => q.Key == "epic-shm"); qlE.Tick(q1, q1.Steps.First(x => !x.Optional)); }
                    qlE.SetTracked(qlE.Quests.First(q => q.Key == "cab-shm"), true);
                    { var q2 = qlE.Quests.First(q => q.Key == "cab-shd"); qlE.Tick(q2, q2.Steps.First(x => !x.Optional)); }
                    var skyE = new Views.SkyWindow(new SkyQuests(csE, new LootTracker(csE)), null, () => "SHD/SHM/NEC", qlE)
                    {
                        WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
                    };
                    skyE.Show();
                    skyE.ShowPack("cabilis");
                    var cabTexts = skyE.LinesViewForTest.ListTextsForTest.ToList();
                    Check("cabilis view: its own tab — the tracked and the started trial are cards, the necromancer of the /who combo folded with the rest, no notice, no combo chip",
                        skyE.Pack == "cabilis" && skyE.LinesViewForTest.Pack == "cabilis" && skyE.LinesViewForTest.NoticeForTest == ""
                        && cabTexts.Contains("Trial of the Shadow Knight") && cabTexts.Contains("Trial of the Shaman") && !cabTexts.Contains("Trial of the Necromancer")
                        && cabTexts.IndexOf("Trial of the Shaman") < cabTexts.IndexOf("Trial of the Shadow Knight")
                        && !cabTexts.Any(t => t.Contains("in your combo", StringComparison.Ordinal))
                        && !cabTexts.Contains("Trial of the Monk") && cabTexts.Any(t => t.Contains("4 other classes", StringComparison.Ordinal)));
                    skyE.ShowPack("epics");
                    var epicView = skyE.LinesViewForTest;
                    var listTexts = epicView.ListTextsForTest.ToList();
                    var detail = epicView.DetailTextsForTest.ToList();
                    Check("epics view: the tab shows the pack — the tracked and the started epic as cards, the rest folded under \"N other classes\", the tracked shadow knight selected",
                        skyE.Pack == "epics" && epicView.Pack == "epics" && epicView.NoticeForTest == ""
                        && listTexts.Contains("Shadow Knight Epic") && listTexts.Contains("Shaman Epic") && !listTexts.Contains("Enchanter Epic")
                        && !listTexts.Contains("Druid Epic") && !listTexts.Contains("Necromancer Epic")
                        && listTexts.Any(t => t.Contains("14 other classes", StringComparison.Ordinal)) && epicView.SelectedKey == "epic-shd");
                    Check("epics view: parts head the steps — five of them, the two optional ones tagged, only the part holding the next step open; the whole-quest warning shows",
                        detail.Count(t => t.StartsWith("PART ", StringComparison.Ordinal)) == 5 && detail.Count(t => t == "OPTIONAL") == 2
                        && detail.Any(t => t.StartsWith("Whole quest: Con INDIFFERENT", StringComparison.Ordinal))
                        && detail.Contains("Kill the froglok shin lord for the Ghoulbane") && detail.Contains("Any one of".ToUpperInvariant())
                        && !detail.Contains("Hail Kurron Ni") && !detail.Contains("Combine the Heart of Kyrenna in the Soulcase"));
                    epicView.FlipPartForTest("epic-shd", "Lhranc's Coin");
                    epicView.OpenOthersForTest();
                    var allTexts = epicView.ListTextsForTest.ToList();
                    Check("epics view: a click opens a folded part (the combine card and its MAKES chip); the other classes unfold to one line each — and there is no \"Fits my combo\" pill",
                        epicView.DetailTextsForTest.Contains("Combine the Heart of Kyrenna in the Soulcase") && epicView.DetailTextsForTest.Contains("MAKES")
                        && allTexts.Any(t => t.StartsWith("Enchanter · ", StringComparison.Ordinal)) && !allTexts.Contains("Enchanter Epic")
                        && string.Join(",", epicView.PillsForTest) == "★ Tracked,Left-over items");
                    // The Plane of Sky's badge header on every pack (owner, 26 Dec).
                    {
                        var all16 = epicView.BadgeLinesForTest.ToList();
                        epicView.ClickBadgeForTest("ENC");
                        var encList = epicView.ListTextsForTest.ToList();
                        var encBadges = epicView.BadgeLinesForTest.ToList();
                        string encKey = epicView.SelectedKey ?? "";
                        epicView.ClickBadgeForTest("");
                        var backList = epicView.ListTextsForTest.ToList();
                        epicView.SetLensForTest("mine");
                        var mineBadges = epicView.BadgeLinesForTest.ToList();
                        skyE.ShowPack("cabilis");
                        var cabBadges = epicView.BadgeLinesForTest.ToList();
                        skyE.ShowPack("lines");
                        var lineBadges = epicView.BadgeLinesForTest.ToList();
                        epicView.ClickBadgeForTest("PAL");
                        var palList = epicView.ListTextsForTest.ToList();
                        epicView.ClickBadgeForTest("");
                        skyE.ShowPack("epics");
                        Check($"quest badges: every pack opens with the class badges — epics 16 counted in steps ({string.Join(" · ", all16.Take(3))}), Cabilis its six, Notable quests the classes with a line ({string.Join(" · ", lineBadges)}); a click shows that class alone and selects its epic, ALL brings everything back, a lens pill lets the badge go",
                            all16.Count == 17 && all16[0].StartsWith("ALL ", StringComparison.Ordinal) && all16[0].EndsWith("/16 *", StringComparison.Ordinal)
                            && all16.Count(l => l.Contains(" mine", StringComparison.Ordinal)) >= 2
                            && all16.Skip(1).All(l => l.Contains('/') || l.Contains("DONE", StringComparison.Ordinal))
                            && encList.Contains("Enchanter Epic") && !encList.Contains("Shaman Epic") && !encList.Contains("Shadow Knight Epic") && encKey == "epic-enc"
                            && encBadges.Count(l => l.EndsWith(" *", StringComparison.Ordinal)) == 1 && encBadges.Single(l => l.EndsWith(" *", StringComparison.Ordinal)).StartsWith("ENC ", StringComparison.Ordinal)
                            && backList.Contains("Shaman Epic") && backList.Any(t => t.StartsWith("Enchanter · ", StringComparison.Ordinal))
                            && mineBadges.All(l => !l.EndsWith(" *", StringComparison.Ordinal))
                            && cabBadges.Count == 7 && cabBadges[0].StartsWith("ALL 0/6", StringComparison.Ordinal) && cabBadges.Skip(1).Select(l => l.Split(' ')[0]).OrderBy(x => x).SequenceEqual(new[] { "BST", "MNK", "NEC", "SHD", "SHM", "WAR" })
                            && lineBadges.Count == 3 && lineBadges[0].StartsWith("ALL ", StringComparison.Ordinal) && lineBadges[0].Contains("/3", StringComparison.Ordinal)
                            && lineBadges.Skip(1).Select(l => l.Split(' ')[0]).OrderBy(x => x).SequenceEqual(new[] { "PAL", "SHD" }) && lineBadges.Any(l => l.StartsWith("PAL ", StringComparison.Ordinal) && l.Contains("/2", StringComparison.Ordinal))
                            && palList.Count > 0 && !palList.Contains("Shadow Knight Epic"));
                    }
                    skyE.ShowPack("lines");
                    Check("epics view: the Notable quests tab still shows its three lines and no notice",
                        epicView.Pack == "" && epicView.NoticeForTest == "" && epicView.ListTextsForTest.Contains("Zimel's Blades") && !epicView.ListTextsForTest.Contains("Shadow Knight Epic"));
                    skyE.Close();
                    try { File.Delete(vwPath); } catch { /* temp */ }
                }

            // Notable quest lines (7 Sep): the Torrid Corruptor walked
                // through the log — kills, loot, hand-ins, a said keyword;
                // right-clicks are ticks; later steps imply earlier ones;
                // replay never double-counts.
                {
                    string qlPath = Path.Combine(Path.GetTempPath(), "eql_test_questlines.json");
                    try { File.Delete(qlPath); } catch { /* fresh */ }
                    var ql = new QuestLines(new ConfigService(), null, qlPath);
                    var torrid = ql.Quests.First(q => q.Key == "torrid-corruptor");
                    var hayle = torrid.Steps[0]; var reaver = torrid.Steps[1]; var grimIn = torrid.Steps[2];
                    var grimKill = torrid.Steps[3]; var dason = torrid.Steps[4]; var luxio = torrid.Steps[6];
                    Check("lines: three lines load, Torrid Corruptor has seven steps",
                        ql.QuestsIn("").Count == 3 && torrid.Steps.Count == 7 && ql.NextStep(torrid) == hayle);
                    int fired = 0;
                    ql.StepDone += (_, _) => fired++;
                    ql.ProcessLine("[Tue Sep 01 22:40:00 2026] You have slain Brother Hayle!");
                    ql.ProcessLine("[Tue Sep 01 22:40:10 2026] --You have looted Burning Soul of the Pious from Brother Hayle's corpse.--");
                    Check("lines: kill + loot proven, the right-click still waits on the tick",
                        !ql.IsDone(torrid, hayle) && ql.AwaitsClick(torrid, hayle) && fired == 0);
                    ql.Tick(torrid, hayle, new DateTime(2026, 9, 1, 22, 41, 0));
                    Check("lines: the tick finishes a click step (how = you)",
                        ql.IsDone(torrid, hayle) && ql.MarkOf(torrid, hayle)!.How == "you" && ql.NextStep(torrid) == reaver);
                    ql.ProcessLine("[Wed Sep 02 23:05:00 2026] --You have looted Dark Reaver from a ghoul cavalier's corpse.--");
                    Check("lines: a plain loot step proves itself from the log", ql.IsDone(torrid, reaver) && ql.MarkOf(torrid, reaver)!.How == "auto" && fired == 1);
                    ql.ProcessLine("[Thu Sep 03 21:13:50 2026] You offered 1 Burning Soul of the Pious to Lord Grimrot.");
                    Check("lines: an offer alone proves nothing", !ql.IsDone(torrid, grimIn));
                    ql.ProcessLine("[Thu Sep 03 21:13:55 2026] You offered 1 Dark Reaver to Lord Grimrot.");
                    ql.ProcessLine("[Thu Sep 03 21:14:00 2026] You complete the trade with Lord Grimrot.");
                    Check("lines: the completed trade seals the hand-in", ql.IsDone(torrid, grimIn) && ql.NextStep(torrid) == grimKill);
                    // Replay of the same lines: nothing changes, nothing re-fires.
                    int before = fired;
                    ql.ProcessLine("[Thu Sep 03 21:14:00 2026] You complete the trade with Lord Grimrot.");
                    ql.ProcessLine("[Wed Sep 02 23:05:00 2026] --You have looted Dark Reaver from a ghoul cavalier's corpse.--");
                    Check("lines: replay is a no-op", fired == before && ql.DoneCount(torrid) == 3);
                    // Coins-only step: the trade itself is the proof.
                    ql.ProcessLine("[Fri Sep 04 20:00:00 2026] You complete the trade with Dason Goldblade.");
                    Check("lines: a coins-only hand-in proves on the trade line of a STARTED line, and vouches for nothing before it",
                        ql.IsDone(torrid, dason) && !ql.IsDone(torrid, grimKill) && ql.NextStep(torrid) == grimKill);
                    // The keyword + the final hand-in.
                    ql.ProcessLine("[Sat Sep 05 21:00:00 2026] You say, 'I still seek guidance'");
                    Check("lines: the said keyword is a partial proof", !ql.IsDone(torrid, luxio) && ql.PartialOf(torrid, luxio).Contains("say"));
                    foreach (var it in new[] { "Burning Soul of the Pious", "Burning Soul of the Pestilent", "Burning Soul of the Virtuous", "SoulFire" })
                        ql.ProcessLine($"[Sat Sep 05 21:01:00 2026] You offered 1 {it} to Luxio Nulsis.");
                    ql.ProcessLine("[Sat Sep 05 21:01:30 2026] You complete the trade with Luxio Nulsis.");
                    Check("lines: the line completes; every step done", ql.IsComplete(torrid) && ql.NextStep(torrid) is null);
                    // Persistence round-trip.
                    var ql2 = new QuestLines(new ConfigService(), null, qlPath);
                    var torrid2 = ql2.Quests.First(q => q.Key == "torrid-corruptor");
                    Check("lines: progress survives a reload", ql2.IsComplete(torrid2) && ql2.MarkOf(torrid2, torrid2.Steps[0])!.How == "you");
                    // Untick: only the owner's marks come back off.
                    Check("lines: the log's own marks can't be unticked, the owner's can",
                        !ql2.Untick(torrid2, torrid2.Steps[1]) && ql2.Untick(torrid2, torrid2.Steps[0]) && !ql2.IsDone(torrid2, torrid2.Steps[0]));
                    // Fiery Avenger: either NPC seals the books step; "has been slain by" counts a group kill.
                    var fiery = ql.Quests.First(q => q.Key == "fiery-avenger");
                    ql.ProcessLine("[Sun Sep 06 20:00:00 2026] You offered 1 Torn, burnt book to Rineval Talyas.");
                    ql.ProcessLine("[Sun Sep 06 20:00:01 2026] You offered 1 Torn, Frost covered book to Rineval Talyas.");
                    ql.ProcessLine("[Sun Sep 06 20:00:05 2026] You complete the trade with Rineval Talyas.");
                    Check("lines: an alternative NPC seals the step", ql.IsDone(fiery, fiery.Steps[1]));
                    ql.ProcessLine("[Sun Sep 06 21:00:00 2026] Miragul has been slain by Thorrak!");
                    Check("lines: a group kill line counts", ql.PartialOf(fiery, fiery.Steps[3]).Contains("kill:miragul"));
                    // The Torrid line's Dason trade (Sep 4) came before this line had any
                    // progress — a coin hand-in never proves a quest you haven't started.
                    Check("lines: a shared coins-only NPC can't prove an unstarted line", !ql.IsDone(fiery, fiery.Steps[4]));
                    try { File.Delete(qlPath); } catch { /* temp */ }

                    // Kills and drops alone never start a line (17 Sep: Xicotl + the
                    // hilt in Hate, Dark Reavers in Guk had two lines "in progress"
                    // the owner never began). The evidence waits; a sealed hand-in
                    // starts the line and the waiting step lights up — nothing implied.
                    string qlPath2 = Path.Combine(Path.GetTempPath(), "eql_test_questlines2.json");
                    try { File.Delete(qlPath2); } catch { /* fresh */ }
                    var qi = new QuestLines(new ConfigService(), null, qlPath2);
                    var zimel = qi.Quests.First(q => q.Key == "zimels-blades");
                    var xicotl = zimel.Steps.First(s => s.Id == "xicotl");
                    qi.ProcessLine("[Sun Sep 13 22:40:00 2026] You have slain Xicotl!");
                    qi.ProcessLine("[Sun Sep 13 22:40:20 2026] --You have looted a Glowing Sword Hilt from Xicotl's corpse.--");
                    qi.ProcessLine("[Sun Sep 13 23:00:00 2026] --You have looted a Dark Reaver +2 from a ghoul cavalier's corpse.--");
                    Check("lines: a kill and a drop on an unstarted line mark nothing, the evidence waits",
                        qi.DoneCount(zimel) == 0 && !qi.Started(zimel) && qi.PartialOf(zimel, xicotl).Contains("kill:xicotl")
                        && qi.Quests.All(q => qi.DoneCount(q) == 0));
                    for (int i = 0; i < 4; i++) qi.ProcessLine("[Mon Sep 14 20:00:00 2026] You offered 1 Drom's Champagne to Tykar Renlin.");
                    qi.ProcessLine("[Mon Sep 14 20:00:05 2026] You complete the trade with Tykar Renlin.");
                    Check("lines: the sealed hand-in starts the line and the hilt already in hand counts — steps between stay open",
                        qi.Started(zimel) && qi.IsDone(zimel, zimel.Steps[0]) && qi.IsDone(zimel, xicotl) && qi.MarkOf(zimel, xicotl)!.How == "auto"
                        && qi.DoneCount(zimel) == 2 && qi.NextStep(zimel) == zimel.Steps[1]);
                    // Old progress is re-judged on load: the chain a Hate evening implied is withdrawn.
                    string bad = Path.Combine(Path.GetTempPath(), "eql_test_questlines_bad.json");
                    File.WriteAllText(bad, "{\"Steps\":{"
                        + "\"zimels-blades/xicotl\":{\"When\":\"2026-09-13T22:40:00\",\"How\":\"auto\",\"Evidence\":\"You have slain Xicotl!\"},"
                        + "\"zimels-blades/champagne\":{\"When\":\"2026-09-13T22:40:00\",\"How\":\"implied\",\"Evidence\":\"implied by step 8: Kill Xicotl for the Glowing Sword Hilt\"},"
                        + "\"zimels-blades/prisoner\":{\"When\":\"2026-09-13T22:40:00\",\"How\":\"implied\",\"Evidence\":\"implied by step 8: Kill Xicotl for the Glowing Sword Hilt\"}}}");
                    var qs = new QuestLines(new ConfigService(), null, bad);
                    var zimelS = qs.Quests.First(q => q.Key == "zimels-blades");
                    Check("lines: on load, marks a kill-and-drop step implied are withdrawn, and so is that step on a never-started line",
                        qs.DoneCount(zimelS) == 0 && !qs.Started(zimelS));
                    try { File.Delete(qlPath2); File.Delete(bad); } catch { /* temp */ }

                    // Johan's night (6 Oct 2026): a second SoulFire and the Fiery Avenger, every line as the
                    // game printed it — starred quest NPCs, backtick apostrophes, no articles, "+4" tiers,
                    // "1,000 Platinum" — the tracker lost most of it. Both lines must read complete.
                    string qlPath3 = Path.Combine(Path.GetTempPath(), "eql_test_questlines3.json");
                    try { File.Delete(qlPath3); } catch { /* fresh */ }
                    var qj = new QuestLines(new ConfigService(), null, qlPath3);
                    var zb = qj.Quests.First(q => q.Key == "zimels-blades"); var fa = qj.Quests.First(q => q.Key == "fiery-avenger");
                    string[] night =
                    {
                        "[Tue Oct 06 15:42:42 2026] You have slain Xicotl!",
                        "[Tue Oct 06 15:42:44 2026] --You have looted a Glowing Sword Hilt from Xicotl's corpse.--",
                        "[Tue Oct 06 16:52:23 2026] You offered 4 Drom's Champagne to Tykar Renlin.",
                        "[Tue Oct 06 16:52:25 2026] You complete the trade with Tykar Renlin.",
                        "[Tue Oct 06 17:13:34 2026] You offered 1 Bunker Cell #1 to a prisoner.",
                        "[Tue Oct 06 17:13:36 2026] You offered 1 Edible Goo to a prisoner.",
                        "[Tue Oct 06 17:13:37 2026] You offered 1 Bog Juice to a prisoner.",
                        "[Tue Oct 06 17:13:38 2026] You complete the trade with a prisoner.",
                        "[Tue Oct 06 17:43:29 2026] You offered 1 Cloth Shirt to Altunic Jartin.",
                        "[Tue Oct 06 17:43:31 2026] You complete the trade with Altunic Jartin.",
                        "[Tue Oct 06 19:28:40 2026] --You have looted a Spider Venom Sac from a giant spider's corpse.--",
                        "[Tue Oct 06 19:33:48 2026] You offered 1 H. K. 102 to Assistant Kiolna.",
                        "[Tue Oct 06 19:33:50 2026] You complete the trade with Assistant Kiolna.",
                        "[Tue Oct 06 19:40:26 2026] You offered 1 Spider Venom Sac to Merko Quetalis.",
                        "[Tue Oct 06 19:40:28 2026] You complete the trade with Merko Quetalis.",
                        "[Tue Oct 06 19:40:37 2026] You offered 1 Token of Generosity to Merko Quetalis.",
                        "[Tue Oct 06 19:40:38 2026] You offered 1 Token of Bravery to Merko Quetalis.",
                        "[Tue Oct 06 19:40:40 2026] You complete the trade with Merko Quetalis.",
                        "[Tue Oct 06 19:40:52 2026] You have slain *Guard Willia!",
                        "[Tue Oct 06 19:40:53 2026] --You have looted a Token of Truth from *Guard Willia's corpse.--",
                        "[Tue Oct 06 19:42:13 2026] You offered 1 Token of Truth to Merko Quetalis.",
                        "[Tue Oct 06 19:42:14 2026] You complete the trade with Merko Quetalis.",
                        "[Tue Oct 06 19:49:13 2026] You have slain Sir Lucan D`Lere!",
                        "[Tue Oct 06 19:49:22 2026] You have slain Sir Lucan D`Lere!",
                        "[Tue Oct 06 19:49:25 2026] --You have looted a Testimony of Truth from Sir Lucan D`Lere's corpse.--",
                        "[Tue Oct 06 19:55:50 2026] You offered 1 Testimony of Truth to Valeron Dushire.",
                        "[Tue Oct 06 19:55:52 2026] You complete the trade with Valeron Dushire.",
                        "[Tue Oct 06 20:04:46 2026] You offered 1 Sealed Note to Brother Hayle.",
                        "[Tue Oct 06 20:04:49 2026] You complete the trade with Brother Hayle.",
                        "[Tue Oct 06 20:04:53 2026] You offered 1 Note to Brother Hayle.",
                        "[Tue Oct 06 20:04:55 2026] You offered 1 Testimony to Brother Hayle.",
                        "[Tue Oct 06 20:04:58 2026] You offered 1 Glowing Sword Hilt to Brother Hayle.",
                        "[Tue Oct 06 20:05:02 2026] You offered 1 Brilliant Sword of Faith to Brother Hayle.",
                        "[Tue Oct 06 20:05:03 2026] You complete the trade with Brother Hayle.",
                        "[Tue Oct 06 20:37:15 2026] --You have looted a Torn, Frost-Covered Book from Lady Vox's corpse.--",
                        "[Tue Oct 06 22:15:56 2026] --You have looted a Ghoulbane +4 from the froglok shin lord's corpse.--",
                        "[Tue Oct 06 22:21:29 2026] You offered 1 Torn, Frost-Covered Book to Rysva To`Biath.",
                        "[Tue Oct 06 22:21:31 2026] You offered 1 Torn, Burnt Book to Rysva To`Biath.",
                        "[Tue Oct 06 22:21:37 2026] You offered 1,000 Platinum to Rysva To`Biath.",
                        "[Tue Oct 06 22:21:43 2026] You complete the trade with Rysva To`Biath.",
                        "[Tue Oct 06 22:25:52 2026] You offered 1 Book of Scale to Oracle of K`Arnon.",
                        "[Tue Oct 06 22:25:54 2026] You complete the trade with Oracle of K`Arnon.",
                        "[Tue Oct 06 22:37:09 2026] You offered 1 Miragul's Phylactery to Lich of Miragul.",
                        "[Tue Oct 06 22:37:10 2026] You complete the trade with Lich of Miragul.",
                        "[Tue Oct 06 22:37:45 2026] You have slain Miragul pet!",
                        "[Tue Oct 06 22:44:27 2026] You have slain *Miragul!",
                        "[Tue Oct 06 22:44:33 2026] --You have looted a Miragul's Head from *Miragul's corpse.--",
                        "[Tue Oct 06 22:44:34 2026] --You have looted a Miragul's Robe +1 from *Miragul's corpse.--",
                        "[Tue Oct 06 23:07:17 2026] You offered 500 Platinum to Dason Goldblade.",
                        "[Tue Oct 06 23:07:21 2026] You complete the trade with Dason Goldblade.",
                        "[Tue Oct 06 23:08:28 2026] You offered 1 SoulFire to *Inte Akera.",
                        "[Tue Oct 06 23:08:33 2026] You complete the trade with *Inte Akera.",
                        "[Tue Oct 06 23:08:35 2026] You offered 1 Ghoulbane +4 to *Inte Akera.",
                        "[Tue Oct 06 23:08:42 2026] You complete the trade with *Inte Akera.",
                        "[Tue Oct 06 23:08:55 2026] You offered 1 Inte's First Blessing to *Inte Akera.",
                        "[Tue Oct 06 23:08:56 2026] You offered 1 Inte's Second Blessing to *Inte Akera.",
                        "[Tue Oct 06 23:08:58 2026] You offered 1 Miragul's Head to *Inte Akera.",
                        "[Tue Oct 06 23:08:59 2026] You offered 1 Miragul's Robe +1 to *Inte Akera.",
                        "[Tue Oct 06 23:09:01 2026] You complete the trade with *Inte Akera.",
                    };
                    foreach (var ln in night) qj.ProcessLine(ln);
                    QuestLines.Step S(QuestLines.Quest q, string id) => q.Steps.First(x => x.Id == id);
                    Check("lines: Johan's night — the names fold: no article, backtick as apostrophe, hyphen as space, the quest NPC's * and the +N tier",
                        QuestLines.Key("A Spider Venom Sac") == "spider venom sac" && QuestLines.Key("Torn, Frost covered book") == QuestLines.Key("Torn, Frost-Covered Book")
                        && QuestLines.Key("Ghoulbane +4") == "ghoulbane" && QuestLines.Key("Miragul's Robe +1") == QuestLines.Key("Miragul\u2019s Robe")
                        && QuestLines.Who("*Inte Akera") == "inte akera" && QuestLines.Who("Sir Lucan D`Lere") == QuestLines.Who("Sir Lucan D'Lere") && QuestLines.Who("Rysva To`Biath") == QuestLines.Who("Rysva To'Biath"));
                    Check("lines: Johan's night — the second SoulFire reads complete: the venom sac, the sealed note, *Guard Willia and Sir Lucan D`Lere all proven from the log",
                        qj.IsComplete(zb) && qj.MarkOf(zb, S(zb, "venom"))!.How == "auto" && qj.MarkOf(zb, S(zb, "note"))!.How == "auto"
                        && qj.MarkOf(zb, S(zb, "willia"))!.How == "auto" && qj.MarkOf(zb, S(zb, "lucan"))!.How == "auto" && qj.MarkOf(zb, S(zb, "xicotl"))!.How == "auto");
                    Check("lines: Johan's night — the Fiery Avenger reads complete: the books and 1,000 platinum to Rysva To`Biath, *Miragul's head and robe, both blessings to *Inte Akera",
                        qj.IsComplete(fa) && qj.MarkOf(fa, S(fa, "books"))!.How == "auto" && qj.MarkOf(fa, S(fa, "miragul"))!.How == "auto"
                        && qj.MarkOf(fa, S(fa, "blessings"))!.How == "auto" && qj.MarkOf(fa, S(fa, "avenger"))!.How == "auto");
                    try { File.Delete(qlPath3); } catch { /* temp */ }

                    // The reparse after the fix (7 Oct): the old pass had already marked the offers to *Inte Akera
                    // as seen while failing to match the NPC — the replay must still seal them, and count them once.
                    string qlPath4 = Path.Combine(Path.GetTempPath(), "eql_test_questlines4.json");
                    var seenBefore = night.Where(l => l.Contains(" to *Inte Akera.") && (l.Contains("SoulFire") || l.Contains("Ghoulbane") || l.Contains("Miragul's"))).ToList();
                    File.WriteAllText(qlPath4, System.Text.Json.JsonSerializer.Serialize(new { offerSeen = seenBefore, offered = new Dictionary<string, int> { ["soulfire"] = 1, ["ghoulbane"] = 1, ["miragul's head"] = 1, ["miragul's robe"] = 1 } }));
                    var qk = new QuestLines(new ConfigService(), null, qlPath4);
                    var fa2 = qk.Quests.First(q => q.Key == "fiery-avenger");
                    foreach (var ln in night) qk.ProcessLine(ln);
                    foreach (var ln in night) qk.ProcessLine(ln); // and once more — the ledger must not grow
                    Check("lines: a reparse seals offers the old pass had seen but could not match — the Fiery Avenger completes, and the ledger counts each offer once",
                        qk.IsComplete(fa2) && qk.MarkOf(fa2, S(fa2, "blessings"))!.How == "auto" && qk.MarkOf(fa2, S(fa2, "avenger"))!.How == "auto"
                        && qk.LedgerHeld("SoulFire") == 0 && seenBefore.Count == 4);
                    try { File.Delete(qlPath4); } catch { /* temp */ }

                    // The right-click prints a line after all (7 Oct, Johan's screenshot): the soul's own words prove the
                    // click step without the switch — and only the soul whose words they are.
                    string qlPath5 = Path.Combine(Path.GetTempPath(), "eql_test_questlines5.json");
                    try { File.Delete(qlPath5); } catch { /* fresh */ }
                    var qc = new QuestLines(new ConfigService(), null, qlPath5);
                    var tc = qc.Quests.First(q => q.Key == "torrid-corruptor");
                    qc.ProcessLine("[Wed Oct 07 19:41:20 2026] Brother Hayle has been slain by Kobekab!");
                    qc.ProcessLine("[Wed Oct 07 19:41:34 2026] --You have looted a Burning Soul of the Pious from Brother Hayle's corpse.--");
                    bool awaited = qc.AwaitsClick(tc, S(tc, "hayle")) && !qc.IsDone(tc, S(tc, "hayle"));
                    qc.ProcessLine("[Wed Oct 07 19:41:50 2026] As you stare into the fading embers within your palm, you are haunted by the visage of Brother Hayle and your decision to slay him. What temptation drove you to this madness?");
                    Check("lines: the soul's own right-click line checks the click step off — no switch — and leaves the other souls' steps alone",
                        awaited && qc.IsDone(tc, S(tc, "hayle")) && qc.MarkOf(tc, S(tc, "hayle"))!.How == "auto"
                        && !qc.PartialOf(tc, S(tc, "grimrot-kill")).Contains("click") && !qc.PartialOf(tc, S(tc, "inte")).Contains("click")
                        && S(tc, "grimrot-kill").ClickText.StartsWith("As you stare into the fading embers within your palm, the feeling of redemption", StringComparison.Ordinal));
                    try { File.Delete(qlPath5); } catch { /* temp */ }
                }

                // Destroyed copies leave the ledger (11 Sep); the snapshot caps it.
                {
                    string dPath = Path.Combine(Path.GetTempPath(), "eql_test_sky_destroy.json");
                    try { File.Delete(dPath); } catch { /* fresh */ }
                    string dLoot = Path.Combine(Path.GetTempPath(), "eql_test_sky_destroy_loot.json");
                    try { File.Delete(dLoot); } catch { /* fresh */ }
                    var dl = new LootTracker(new ConfigService(), dLoot);
                    var ds = new SkyQuests(new ConfigService(), dl, dPath);
                    var coffer = ds.Quests.SelectMany(q => q.Items).First(i => i.Name == "Golden Coffer");
                    for (int i = 0; i < 4; i++)
                        dl.ProcessLine($"[Thu Sep 10 22:0{i}:00 2026] --You have looted Golden Coffer from a windrider drake's corpse.--");
                    int before = ds.HeldCount(coffer);
                    ds.ProcessLine("[Thu Sep 10 22:10:00 2026] You successfully destroyed 3 Golden Coffer.");
                    Check("sky: destroyed copies leave the ledger", before == 4 && ds.HeldCount(coffer) == 1);
                    ds.ProcessLine("[Thu Sep 10 22:10:00 2026] You successfully destroyed 3 Golden Coffer.");
                    Check("sky: a replayed destroy line counts once", ds.HeldCount(coffer) == 1);
                    var ds2 = new SkyQuests(new ConfigService(), dl, dPath);
                    Check("sky: destroyed copies survive a reload", ds2.HeldCount(coffer) == 1);
                    // The snapshot caps the ledger: ledger 1 held, dump says 0 -> ledger's word; dump says 5 -> ledger's word.
                    var dsAll = new SkyQuests(new ConfigService(), dl, dPath);
                    foreach (var q in dsAll.Quests) dsAll.SetCompleted(q, true); // nothing needs a coffer -> all held are spare
                    int ledgerSpare = dsAll.Surplus().First(s => s.Item == "Golden Coffer").Surplus;
                    int dumpNone = dsAll.Surplus(_ => -1).First(s => s.Item == "Golden Coffer").Surplus;
                    int dumpMore = dsAll.Surplus(_ => 5).First(s => s.Item == "Golden Coffer").Surplus;
                    for (int i = 0; i < 6; i++)
                        dl.ProcessLine($"[Thu Sep 10 22:2{i}:00 2026] --You have looted Golden Coffer from a windrider drake's corpse.--");
                    int dumpFewer = dsAll.Surplus(name => name == "Golden Coffer" ? 2 : -1).First(s => s.Item == "Golden Coffer").Surplus;
                    Check("sky: the snapshot caps the spare count when it holds fewer than the ledger, never raises it",
                        ledgerSpare == 1 && dumpNone == 1 && dumpMore == 1 && dumpFewer == 2);
                    // A destroy AFTER the dump comes off the dump's count too (owner,
                    // 25 Sep: PoS clean-out, the panel stuck on a stale "×1 spare").
                    // Ledger 7 (1 + 6 looted), bags 2 at 22:30 → held 2; destroying
                    // one at 22:31 must read 1, not stay pinned at the dump's 2.
                    dsAll.SnapshotCopies = name => name == "Golden Coffer" ? 2 : -1;
                    dsAll.SnapshotAt = new DateTime(2026, 9, 10, 22, 30, 0);
                    int cappedHeld = dsAll.HeldCount(coffer);
                    dsAll.ProcessLine("[Thu Sep 10 22:31:00 2026] You successfully destroyed 1 Golden Coffer.");
                    int afterDestroy = dsAll.HeldCount(coffer);
                    var dsReload = new SkyQuests(new ConfigService(), dl, dPath)
                    { SnapshotCopies = name => name == "Golden Coffer" ? 2 : -1, SnapshotAt = new DateTime(2026, 9, 10, 22, 30, 0) };
                    Check("sky: a destroy after the dump lowers the capped count, and still does after a restart",
                        cappedHeld == 2 && afterDestroy == 1 && dsReload.HeldCount(coffer) == 1);
                    dsAll.SnapshotAt = new DateTime(2026, 9, 10, 22, 32, 0); // a fresh dump already lists the loss
                    Check("sky: a dump written after the destroy is not docked twice", dsAll.HeldCount(coffer) == 2);
                    // Housekeeping icons (25 Sep): the turn-in items carry their own icon.
                    var skyItems = dsAll.Quests.SelectMany(q => q.Items.Select(i => i.Name)).Where(n => !n.StartsWith("Wind Rune", StringComparison.OrdinalIgnoreCase))
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    int withIcon = skyItems.Count(n => Views.SkyWindow.IconFor(n) is not null);
                    Check($"sky: housekeeping rows find an icon for nearly every turn-in item ({withIcon}/{skyItems.Count})",
                        skyItems.Count > 0 && withIcon >= skyItems.Count * 0.9 && Views.SkyWindow.IconFor("Silken Strands") is not null && Views.SkyWindow.IconFor("Woven Skull Cap") is not null);
                    dsAll.SnapshotCopies = null; dsAll.SnapshotAt = null;
                    try { File.Delete(dPath); File.Delete(dLoot); } catch { /* temp */ }
                }

                string offer1 = "[Sat Aug 29 00:30:00 2026] You offered 1 Small Shield to Josin Faithbringer.";
                string offer2 = "[Sat Aug 29 00:30:01 2026] You offered 1 Wind Rune Meda to Josin Faithbringer.";
                string trade = "[Sat Aug 29 00:30:05 2026] You complete the trade with Josin Faithbringer.";
                sqAgain.ProcessLine(offer1);
                sqAgain.ProcessLine(offer2);
                // A trade can be CANCELLED (window closed, death) — offers
                // alone must neither complete the quest nor spend the rune.
                Check("sky: offers alone seal nothing — the trade can still cancel",
                    !sqAgain.IsCompleted(cleric) && sqAgain.HeldCount(clericMeda) == 1);
                sqAgain.ProcessLine(trade);
                Check("sky: the completed trade seals the turn-in",
                    sqAgain.IsCompleted(cleric) && sqAgain.HeldCount(clericMeda) == 0);

                // …and spending it on the Cleric leaves the Shaman honestly
                // short again — the rune left your bags.
                Check("sky: a turned-in rune stops counting for the OTHER quests",
                    sqAgain.HeldCount(shamanMeda) == 0 && !sqAgain.IsCompleted(shaman));

                sqAgain.ProcessLine(offer2); // catch-up replays the whole trade —
                sqAgain.ProcessLine(trade);  // committed lines must dedupe
                Check("sky: a replayed trade never double-counts",
                    sqAgain.HeldCount(clericMeda) == 0
                    && sqAgain.MissingByIsle().First(r => r.Item == "Wind Rune Meda").Missing == 5);
                // The bags win (15 Sep): a dump newer than the pickup that lacks a
                // PHYSICAL item counts it as gone; an older dump doesn't; currency
                // is never capped; the ledger's own number stays readable.
                {
                    var gorgon = sqAgain.Quests.SelectMany(q => q.Items).First(i => i.Name == "Gorgon Head");
                    int gorgonBefore = sqAgain.HeldCount(gorgon);
                    skyLoot.ProcessLine("[Mon Jan 06 12:05:00 2020] --You have looted a Gorgon Head from a selftest gorgon's corpse.--");
                    Check("sky: a kept quest item ticks the ledger", sqAgain.HeldCount(gorgon) == gorgonBefore + 1);
                    var jakaItem = sqAgain.Quests.First(q => q.Name == "Magician Test of Gesticulation").Items.First(i => i.Name == "Wind Rune Jaka");
                    int jakaHeld = sqAgain.HeldCount(jakaItem);
                    sqAgain.SnapshotCopies = _ => 0;
                    sqAgain.SnapshotAt = new DateTime(2026, 9, 15, 8, 0, 0);
                    Check("sky: a fresh dump that lacks the item counts it as gone; the ledger still says what it said; currency is untouched",
                        sqAgain.HeldCount(gorgon) == 0 && sqAgain.LedgerHeld("Gorgon Head") == gorgonBefore + 1
                        && sqAgain.DumpDecided("Gorgon Head") && sqAgain.HeldCount(jakaItem) == jakaHeld && !sqAgain.DumpDecided("Wind Rune Jaka"));
                    sqAgain.SnapshotAt = new DateTime(2019, 1, 1);
                    Check("sky: a dump older than the pickup is stale for that item — no cap",
                        sqAgain.HeldCount(gorgon) == gorgonBefore + 1 && !sqAgain.DumpDecided("Gorgon Head"));
                    sqAgain.SnapshotCopies = null; sqAgain.SnapshotAt = null;

                    // Housekeeping spreads one spare count over the lanes that hold
                    // copies (16 Sep: a belt in the bags and one in the bank read
                    // "x2 spare" in BOTH sections) — bags first, never twice.
                    var split = Views.SkyWindow.AllocateSpares(2, new[] { ("bank", 1), ("bags", 1) });
                    var one = Views.SkyWindow.AllocateSpares(1, new[] { ("bank", 1), ("bags", 1) });
                    var many = Views.SkyWindow.AllocateSpares(3, new[] { ("bank", 2), ("bags", 1) });
                    Check("housekeeping: spares are split across lanes, bags first, each lane at most its own copies",
                        split.SequenceEqual(new[] { ("bags", 1), ("bank", 1) })
                        && one.SequenceEqual(new[] { ("bags", 1) })
                        && many.SequenceEqual(new[] { ("bags", 1), ("bank", 2) })
                        && Views.SkyWindow.AllocateSpares(5, new[] { ("bank", 2), ("bags", 1) }).Sum(x => x.Spare) == 3);

                    // The audit (15 Sep): a fresh replay of a log file, the drift
                    // against the live ledger, and the realign that adopts it.
                    string auditLog = Path.Combine(Path.GetTempPath(), "eql_selftest_audit_log.txt");
                    File.WriteAllLines(auditLog, new[]
                    {
                        "[Mon Jan 06 12:05:00 2020] --You have looted a Gorgon Head from a selftest gorgon's corpse.--",
                        "[Mon Jan 06 12:06:00 2020] You offered 1 Gorgon Head to Selftest Keeper.",
                        "[Mon Jan 06 12:06:02 2020] You complete the trade with Selftest Keeper.",
                    });
                    var skyAuditRes = SkyAudit.ReplayAsync(skyCfg, new[] { auditLog }, "", null, null).GetAwaiter().GetResult();
                    Check("audit: the replay reads the file alone — looted 1, offered 1, held 0, in the report",
                        skyAuditRes.Lines == 3 && skyAuditRes.Sky.Audit("Gorgon Head") is { Looted: 1, Offered: 1, Held: 0 }
                        && skyAuditRes.Report.Contains("Gorgon Head: looted 1 · offered 1 · destroyed 0 → held 0"));
                    // A separate "live" ledger (same loot history, its own progress
                    // file) takes the realign — the shared one keeps its state for the
                    // checks that follow.
                    string liveProg = Path.Combine(Path.GetTempPath(), "eql_selftest_sky_live.json");
                    try { File.Delete(liveProg); } catch { /* fresh */ }
                    var sqLive = new SkyQuests(skyCfg, skyLoot, liveProg);
                    var drift = sqLive.DriftAgainst(skyAuditRes.Sky);
                    Check("audit: the live ledger's extra Gorgon Head shows as drift, live → log",
                        drift.Any(d => d.StartsWith("Gorgon Head: live ") && d.EndsWith(" → log 0")));
                    var gorgonQuest = sqLive.Quests.First(q => q.Items.Any(i => i.Name == "Gorgon Head"));
                    sqLive.SetTracked(gorgonQuest, true);
                    sqLive.AdoptFrom(skyAuditRes.Sky);
                    Check("audit: realigning adopts the log's ledger and keeps tracking",
                        sqLive.HeldCount(gorgon) == 0 && sqLive.DriftAgainst(skyAuditRes.Sky).Count == 0 && sqLive.IsTracked(gorgonQuest));
                    try { File.Delete(auditLog); File.Delete(liveProg); } catch { /* temp */ }
                }
                // The isle CHECKLIST carries held items at Missing 0 (with the held
                // count); the plain shopping list still hides them.
                Check("sky: a class filter may name several classes (the MINE badge)",
                    SkyQuests.ClassMatches("Shaman", "Shadow Knight|Shaman|Necromancer")
                    && !SkyQuests.ClassMatches("Wizard", "Shadow Knight|Shaman|Necromancer")
                    && SkyQuests.ClassMatches("Wizard", "")
                    && sqAgain.MissingByIsle("Cleric|Shaman").All(r =>
                        r.Quests.Any(q => q.StartsWith("Cleric") || q.StartsWith("Shaman"))));
                var checklist = sqAgain.MissingByIsle(includeHeld: true);
                Check("sky: the isle checklist keeps held items at zero missing, the shopping list hides them",
                    checklist.Count >= sqAgain.MissingByIsle().Count
                    && checklist.All(r => r.Missing == Math.Max(0, r.Needed - r.Held))
                    && sqAgain.MissingByIsle().All(r => r.Missing > 0));

                // The shopping list: Meda is spent, five quests still want one
                // each — "need 5", aggregated, filed under the random-drop isle.
                var medaNeed = sqAgain.MissingByIsle()
                    .FirstOrDefault(r => r.Item == "Wind Rune Meda");
                Check("sky: the isle list aggregates a shared rune across its open quests",
                    medaNeed is { Missing: 5, Quests.Count: 5 });

                // Housekeeping: complete every Ozah quest, then loot an Ozah —
                // nothing wants it, yet it is CURRENCY (stacks in the tab, no
                // bag space), so housekeeping never lists it (owner ruling, 3 Sep).
                foreach (var q in sqAgain.Quests.Where(q =>
                             q.Items.Any(i => i.Name == "Wind Rune Ozah")))
                    sqAgain.SetCompleted(q, true);
                skyLoot.ProcessLine("[Sat Aug 29 00:40:00 2026] You looted a Wind Rune Ozah from a selftest zephyr's corpse and stored it in your currency");
                Check("sky: a spare rune is tracked but never listed as housekeeping (currency takes no space)",
                    sqAgain.Surplus().All(s => s.Item != "Wind Rune Ozah")
                    && sqAgain.MissingByIsle().All(r => r.Item != "Wind Rune Ozah"));
                // Group headers say what the group IS (14 Sep): wind runes are the
                // any-isle random drops, the Efreeti weapons come from the named.
                var isleRows = sqAgain.MissingByIsle(includeHeld: true);
                Check("sky: wind runes file under the any-isle random-drop header, Efreeti weapons under the named bosses",
                    isleRows.First(r => r.Item == "Wind Rune Meda").Isle == SkyQuests.AnyIsleLabel
                    && isleRows.Where(r => r.Item.StartsWith("Efreeti ")).All(r => r.Isle.StartsWith(SkyQuests.NamedLabelPrefix) && r.Isle.Contains("Noble Dojorn") && !r.Isle.Contains("Unknown"))
                    && isleRows.All(r => r.Isle != "Plane of Sky")
                    && isleRows.Select(r => r.Isle).Distinct().ToList() is var order
                    && order.IndexOf(SkyQuests.AnyIsleLabel) < order.FindIndex(i => i.StartsWith(SkyQuests.NamedLabelPrefix))
                    && order.IndexOf("Island 8") < order.IndexOf(SkyQuests.AnyIsleLabel));

                var helper = new SkyHelper(sq); // never class-locked (owner ruling, 6 Sep)
                var sighted = new List<string>();
                helper.Sighted += m => sighted.Add(m);
                helper.ProcessLine("[x] Keeper of Souls glowers at you dubiously -- it appears to be quite formidable. (Lvl: 60)");
                Check("sky helper: a /con line sights the dropper, for EVERY class's quest",
                    sighted is ["Keeper of Souls"]
                    && helper.ItemsFor("Keeper of Souls") is { Count: > 1 } keeperItems
                    && keeperItems.Any(i => i is { Item: "Light Woolen Mantle", Class: "BRD", Held: 0, Need: 1 })
                    && keeperItems.Any(i => i.Class == "NEC"));
                helper.ProcessLine("[x] You slash Gorgalosk for 50 points of damage.");
                Check("sky helper: a damage line sights the dropper",
                    sighted.Count == 2 && sighted[1] == "Gorgalosk");
                helper.ProcessLine("[x] You have slain a bixie drone!");
                Check("sky helper: an unrelated mob sights nothing", sighted.Count == 2);
                {
                    var tagged = new SkyHelper(sq);   // a helper of its own: a mob is sighted once in two seconds
                    var seen = new List<string>();
                    tagged.Sighted += m => seen.Add(m);
                    tagged.ProcessLine("[x] Gorgalosk - a rare creature - regards you indifferently -- looks like it would wipe the floor with you! (Lvl: 60)");
                    Check("sky helper: a con with the game's tag between name and regard (- a rare creature -) sights the dropper",
                        seen is ["Gorgalosk"]);
                }
                sq.SetCompleted(voice, true);
                sighted.Clear();
                helper.ProcessLine("[x] Keeper of Souls hits YOU for 120 points of damage.");
                Check("sky helper: a completed quest's drop leaves the card by default",
                    helper.ItemsFor("Keeper of Souls").All(i => i.Class != "BRD"));
                helper.ShowCompleted = true;
                Check("sky helper: ...and returns, marked done, when configured to",
                    helper.ItemsFor("Keeper of Souls").Any(i => i is { Class: "BRD", QuestDone: true }));

                // The notable quest lines' droppers ride the same helper (17 Sep):
                // Xicotl carries the Glowing Sword Hilt for Zimel's Blades; the drop
                // and the destroy of a wanted item both shout, started line or not.
                string qlHelperPath = Path.Combine(Path.GetTempPath(), "eql_test_ql_helper.json");
                try { File.Delete(qlHelperPath); } catch { /* fresh */ }
                var qlh = new QuestLines(new ConfigService(), null, qlHelperPath);
                var helper2 = new SkyHelper(sq, qlh);
                var sighted2 = new List<string>();
                helper2.Sighted += m => sighted2.Add(m);
                helper2.ProcessLine("[x] Xicotl hits YOU for 88 points of damage.");
                Check("quest droppers: a quest line's kill-and-loot mob sights, and the card names the item, the line and the step",
                    sighted2 is ["Xicotl"]
                    && helper2.ItemsFor("Xicotl") is [{ Item: "Glowing Sword Hilt", Quest: "Zimel's Blades · step 8", Class: "any", Held: 0, Need: 1, QuestDone: false }]
                    && helper2.ItemsFor("Lord Grimrot").Any(i => i.Item == "Burning Soul of the Pestilent" && i.Class == "PAL/SHD"));
                var shouts = new List<string>();
                qlh.ItemLooted += (q, s, item) => shouts.Add($"loot:{item}:{q.Key}:{q.Steps.IndexOf(s) + 1}");
                qlh.ItemDestroyed += (q, s, item) => shouts.Add($"gone:{item}:{q.Key}");
                qlh.ProcessLine("[Sun Sep 13 22:40:20 2026] --You have looted a Glowing Sword Hilt from Xicotl's corpse.--");
                qlh.ProcessLine("[Sun Sep 13 22:50:00 2026] You successfully destroyed 1 Glowing Sword Hilt.");
                qlh.ProcessLine("[Sun Sep 13 22:50:00 2026] You successfully destroyed 1 Glowing Sword Hilt.");
                qlh.ProcessLine("[Sun Sep 13 22:51:00 2026] You successfully destroyed 3 Bone Chips.");
                Check("quest droppers: the drop and the destroy of a wanted item shout once each, junk stays quiet",
                    shouts.SequenceEqual(new[] { "loot:Glowing Sword Hilt:zimels-blades:8", "gone:Glowing Sword Hilt:zimels-blades" }));
                // A finished quest is quiet (26 Dec): the rogue's epic has optional loot steps nothing ever
                // marks — their drops shouted on after the epic was done.
                {
                    var rog = qlh.Quests.First(q => q.Key == "epic-rog");
                    shouts.Clear();
                    qlh.ProcessLine("[Sun Sep 13 23:00:00 2026] --You have looted a Robe of the Kedge from Phinigel Autropos's corpse.--");
                    bool before = shouts.Count == 1 && shouts[0].StartsWith("loot:Robe of the Kedge:epic-rog:", StringComparison.Ordinal);
                    qlh.Tick(rog, rog.Steps.Last(x => !x.Optional));
                    shouts.Clear();
                    qlh.ProcessLine("[Sun Sep 13 23:10:00 2026] --You have looted a Robe of the Kedge from Phinigel Autropos's corpse.--");
                    qlh.ProcessLine("[Sun Sep 13 23:11:00 2026] You successfully destroyed 1 Robe of the Kedge.");
                    Check("quest droppers: a finished quest's items stay quiet — its optional steps no longer shout on a drop or a destroy",
                        before && qlh.IsComplete(rog) && shouts.Count == 0 && qlh.StepWanting("Robe of the Kedge") is null);
                }
                try { File.Delete(qlHelperPath); } catch { /* temp */ }

                // One character, several names (26 Dec): the game's aliases write their own log and
                // their own dumps. The owner's list makes them one profile.
                {
                    string alDir = Path.Combine(Path.GetTempPath(), "eql_selftest_aliases");
                    try { if (Directory.Exists(alDir)) Directory.Delete(alDir, true); } catch { /* fresh */ }
                    string alLogs = Path.Combine(alDir, "Logs");
                    Directory.CreateDirectory(alLogs);
                    void AFile(string dir, string file, int bytes, int daysAgo) { string p = Path.Combine(dir, file); File.WriteAllText(p, new string('x', bytes)); File.SetLastWriteTime(p, DateTime.Now.AddDays(-daysAgo)); }
                    AFile(alLogs, "eqlog_Thorrak_paineel.txt", 9000, 3);
                    AFile(alLogs, "eqlog_Grubnok_paineel.txt", 500, 0);
                    AFile(alLogs, "eqlog_Morvik_paineel.txt", 700, 7);
                    AFile(alLogs, "eqlog_Thorrak_test.txt", 20000, 30);
                    AFile(alLogs, "eqlog_Thorrak_paineel-20260812-203015.txt", 50000, 100); // a merged copy's name: no character
                    string grubLog = Path.Combine(alLogs, "eqlog_Grubnok_paineel.txt"), thorLog = Path.Combine(alLogs, "eqlog_Thorrak_paineel.txt");
                    string alFile = Path.Combine(alDir, "aliases.json");
                    var prof = new CharacterProfile(alFile);
                    bool emptyIsItself = prof.Main("Grubnok") == "Grubnok" && prof.Names("Grubnok").SequenceEqual(new[] { "Grubnok" }) && !prof.ShouldAsk("Grubnok", "paineel");
                    bool named = prof.EnsureMain(grubLog) && !prof.EnsureMain(thorLog);
                    Check("aliases: the first followed log names the main character — the name with the biggest log on that server, even when an alias is being played",
                        emptyIsItself && named && prof.MainName == "Thorrak" && prof.Server == "paineel"
                        && CharacterProfile.Candidates(alLogs).Select(c => c.Name + "@" + c.Server).OrderBy(x => x).SequenceEqual(new[] { "Grubnok@paineel", "Morvik@paineel", "Thorrak@paineel", "Thorrak@test" }));
                    int changes = 0;
                    prof.Changed += () => changes++;
                    bool ask = prof.ShouldAsk("Grubnok", "paineel") && !prof.ShouldAsk("Grubnok", "test") && !prof.ShouldAsk("Thorrak", "paineel");
                    bool added = prof.Add("Grubnok") && !prof.Add("grubnok") && !prof.Add("Thorrak") && !prof.Add("Two Words") && !prof.Add("");
                    Check("aliases: a listed name reads as the main one — settings key, every name, the other names' logs; an unlisted name stays itself",
                        ask && added && changes == 1 && !prof.ShouldAsk("Grubnok", "paineel")
                        && prof.Main("grubnok") == "Thorrak" && prof.Main("Kektik") == "Kektik" && prof.SameCharacter("Grubnok", "Thorrak") && !prof.SameCharacter("Kektik", "Thorrak")
                        && prof.Names("Grubnok").SequenceEqual(new[] { "Thorrak", "Grubnok" }) && prof.Names("Kektik").SequenceEqual(new[] { "Kektik" })
                        && prof.OtherLogs(grubLog).SequenceEqual(new[] { thorLog }) && prof.OtherLogs(thorLog).SequenceEqual(new[] { grubLog })
                        && prof.OtherLogs(Path.Combine(alLogs, "eqlog_Kektik_paineel.txt")).Count == 0);
                    prof.Decline("Morvik");
                    var prof2 = new CharacterProfile(alFile);
                    bool kept = prof2.MainName == "Thorrak" && prof2.Aliases.SequenceEqual(new[] { "Grubnok" }) && prof2.IsDeclined("morvik") && !prof2.ShouldAsk("Morvik", "paineel");
                    bool back = prof2.Add("Morvik") && !prof2.IsDeclined("Morvik") && prof2.Remove("Morvik") && !prof2.Remove("Morvik") && prof2.ShouldAsk("Morvik", "paineel");
                    Check("aliases: the list and a 'no, another character' survive a restart — the name is asked about once; listing it by hand lifts the no",
                        kept && back);

                    // The dumps: /outputfile writes under the name being played — the newest of any name wins.
                    AFile(alDir, "Thorrak_paineel-Inventory.txt", 10, 5);
                    AFile(alDir, "Grubnok_paineel-Inventory.txt", 10, 1);
                    AFile(alDir, "Kektik_paineel-Inventory.txt", 10, 0);
                    AFile(alDir, "Thorrak_paineel-SHD-Factions.txt", 10, 5);
                    AFile(alDir, "Grubnok_paineel-PAL-Factions.txt", 10, 1);
                    AFile(alDir, "Thorrak_paineel-Achievements.txt", 10, 2);
                    AFile(alDir, "Grubnok_paineel-Achievements.txt", 10, 4);
                    var before = CharacterProfile.Current;
                    try
                    {
                        CharacterProfile.Current = prof;
                        bool shared = Path.GetFileName(InventoryStore.FindDumpFile(alDir, "Thorrak", "paineel")) == "Grubnok_paineel-Inventory.txt"
                            && Path.GetFileName(InventoryStore.FindDumpFile(alDir, "Grubnok", "paineel")) == "Grubnok_paineel-Inventory.txt"
                            && Path.GetFileName(FactionDumps.FindFactionsFile(alDir, "Thorrak", "paineel")) == "Grubnok_paineel-PAL-Factions.txt"
                            && Path.GetFileName(FactionDumps.FindAchievementsFile(alDir, "Grubnok", "paineel")) == "Thorrak_paineel-Achievements.txt";
                        prof.Remove("Grubnok");
                        bool apart = Path.GetFileName(InventoryStore.FindDumpFile(alDir, "Thorrak", "paineel")) == "Thorrak_paineel-Inventory.txt"
                            && Path.GetFileName(FactionDumps.FindFactionsFile(alDir, "Thorrak", "paineel")) == "Thorrak_paineel-SHD-Factions.txt";
                        Check("aliases: the newest inventory, faction and achievements dump of ANY listed name is the character's — and only its own once the alias is taken off",
                            shared && apart);

                        // 28 Dec: the log proves an alias — a dump written from your own log under another name.
                        const string dl = "[Mon Dec 28 10:00:00 2026] Outputfile Complete: ";
                        prof.Decline("Grubnok");
                        bool notYet = prof.LearnFromDump(dl + "Grubnok_test-Inventory.txt", "Thorrak", "paineel") is null       // another server
                            && prof.LearnFromDump(dl + "mybags.txt", "Thorrak", "paineel") is null                              // a filename you typed
                            && prof.LearnFromDump(dl + "Thorrak_paineel-Inventory.txt", "Thorrak", "paineel") is null           // your own name
                            && prof.LearnFromDump(dl + "Grubnok_paineel-Inventory.txt", "Kektik", "paineel") is null            // somebody else's log
                            && prof.LearnFromDump("[Mon Dec 28 10:00:00 2026] Bob says, 'Outputfile Complete: Grubnok_paineel-Inventory.txt'", "Thorrak", "paineel") is null
                            && !prof.IsMine("Grubnok");
                        bool learned = prof.LearnFromDump(dl + "Grubnok_paineel-SHM-Factions.txt", "Thorrak", "paineel") == "Grubnok"
                            && prof.IsMine("Grubnok") && !prof.IsDeclined("Grubnok")
                            && prof.LearnFromDump(dl + "Grubnok_paineel-Achievements.txt", "Thorrak", "paineel") is null       // already listed
                            && Path.GetFileName(InventoryStore.FindDumpFile(alDir, "Thorrak", "paineel")) == "Grubnok_paineel-Inventory.txt";
                        var whoP = new CombatParser { SelfName = "Thorrak" };
                        whoP.Replay("[Mon Dec 28 10:00:05 2026] [55 SHD/SHM/ENC] Grubnok (Ogre) <The Chosen Alliance> ZONE: Najena (najena)  ");
                        bool whoAlias = whoP.CurrentClasses == "SHD/SHM/ENC" && whoP.CurrentLevel == 55;
                        whoP.Replay("[Mon Dec 28 10:00:06 2026] [50 CLR/DRU/MAG] Kektik (Gnome)  ZONE: Najena (najena)  ");
                        Check("aliases: a dump written from your log under another name lists that name by itself (same server, the game's own filename) — and the /who row under the alias is your row, a stranger's never",
                            notYet && learned && whoAlias && whoP.CurrentClasses == "SHD/SHM/ENC");
                        prof.Remove("Grubnok");

                        prof.Add("Grubnok");
                        var block = new Views.AliasBlock(() => grubLog);
                        block.Rebuild();
                        var chips = block.ChipsForTest.ToList();
                        block.OpenAdd();
                        var ask2 = new Views.AliasPromptWindow("Morvik", prof.MainName, "eqlog_Morvik_paineel.txt", _ => { });
                        Check("aliases view: main and alias chips; 'Add a name' offers the folder's other names on the same server only; the question names both",
                            chips.SequenceEqual(new[] { "Thorrak", "Grubnok" }) && block.OffersForTest.SequenceEqual(new[] { "Morvik" })
                            && ask2.TitleForTest == "New name: Morvik" && ask2.BodyForTest == "The game is now writing eqlog_Morvik_paineel.txt. Is Morvik the same character as Thorrak?");
                    }
                    finally { CharacterProfile.Current = before; }
                    try { Directory.Delete(alDir, true); } catch { /* temp */ }
                }

                // Tracking: ★ persists, completion un-tracks.
                sq.SetCompleted(voice, false);
                sq.SetTracked(voice, true);
                var sq2 = new SkyQuests(skyCfg, skyLoot, skyProg);
                Check("sky helper: a tracked hunt survives a relaunch",
                    sq2.IsTracked(sq2.Quests.First(q => q.Name == "Bard Test of Voice")));
                sq.SetCompleted(voice, true);
                Check("sky helper: a finished hunt un-tracks itself",
                    !sq.IsTracked(voice) && sq.TrackedQuests().Count == 0);
                try { File.Delete(skyProg); } catch { /* temp */ }

                // A malformed row is counted, never thrown on; an unknown-shaped
                // section is carried as uninterpreted rows.
                var odd = InventoryStore.Parse("Location\tName\tID\tCount\tSlots\r\nJunkRowWithoutTabs\r\n"
                    + "Hoard\tName\tMystery\t\r\nHoardSlot1\tShiny Thing\t1\t1");
                Check("inventory: malformed and unknown rows are counted, not fatal",
                    odd.MalformedCount == 1 && odd.UnknownSectionRows == 1);

                Check("inventory: log name yields char + server for the preferred dump name",
                    InventoryStore.ParseLogName(@"C:\x\Logs\eqlog_Thorrak_paineel.txt") == ("Thorrak", "paineel"));

                // ---- focus-effect audit --------------------------------------
                var focus = new FocusEffects();
                // 29 Oct 2026: the new zones' gear — Improved Vampirism (II, III), Mana Preservation III,
                // Brass Resonance 15, Wind Resonance 8 and 11, two more Improved Damage III carriers.
                Check("focus: 25 families / 76 tiers load from the embedded table",
                    focus.Families.Count == 25
                    && focus.Families.Sum(f => f.Tiers.Count) == 76);
                Check("focus: the Kunark sweep (27 Dec) — Affliction Haste and Enhancement Haste gain a third tier (cap 60), Kunark gear carries the old ones (Shroud of Veeshan, Thurible of Efficacy twice), tiers the wiki now caps are capped; Corruption of Life stays out",
                    focus.Families.First(f => f.Name == "Affliction Haste").Tiers is { Count: 3 } ah && ah[2] is { Effect: "Affliction Haste III", TierNum: 3, LevelCap: 60 } && ah[2].Items.Any(i => i.Name == "Siren Scale Robe" && i.Classes == "ENC")
                    && ah[1].LevelCap == 44
                    && focus.Families.First(f => f.Name == "Enhancement Haste").Tiers is { Count: 3 } eh && eh[2].Items.Any(i => i.Name == "Yunnb's Earring" && i.Slot == "EAR")
                    && focus.EffectsOf("Shroud of Veeshan").Any(e => e.Tier.Effect == "Improved Healing III")
                    && focus.EffectsOf("Thurible of Efficacy +1").Select(e => e.Tier.Effect).OrderBy(x => x).SequenceEqual(new[] { "Improved Damage III", "Mana Preservation III" })
                    && focus.EffectsOf("Ring of Unholy Conquest").Any(e => e.Tier.Effect == "Burning Affliction III" && e.Tier.Items.Any(i => i.Name == "Ring of Unholy Conquest" && i.Slot == "FINGER"))
                    && focus.EffectsOf("Mask of Efficiency").Count() == 2 && focus.EffectsOf("Mask of Efficiency").All(e => e.Tier.Items.Any(i => i.Name == "Mask of Efficiency" && i.Classes == "CLR DRU SHM NEC WIZ MAG ENC"))
                    && focus.EffectsOf("Djarn's Amethyst Ring +2").Count() == 1
                    && focus.Families.First(f => f.Name == "Jedah's Conservation").Tiers.Select(x => x.LevelCap).SequenceEqual(new int?[] { 12, 44, 60, 65 })
                    && focus.Families.All(f => f.Name != "Corruption of Life" && f.Tiers.All(x => x.Effect != "Minor Improved Damage I")));
                Check("focus: the new-zone sweep — Mana Preservation III on the Signet Ring, Improved Vampirism a lifetap family of two tiers, Wind Resonance ordered 8 < 10 < 11 < 14",
                    focus.EffectsOf("Signet Ring of Lord Everling +2").Any(e => e.Tier.Effect == "Mana Preservation III" && e.Tier.LevelCap == 60)
                    && focus.Families.First(f => f.Name == "Improved Vampirism") is { Group: "spell", Tiers.Count: 2 } iv
                    && iv.Tiers[1].Effect == "Improved Vampirism III" && iv.Tiers[1].TierNum == 2 && iv.Tiers[1].Items.Any(i => i.Name == "Bloodmoon" && i.Classes == "SHD")
                    && focus.Families.First(f => f.Name == "Wind Resonance").Tiers.Select(t => t.Effect).SequenceEqual(new[] { "Wind Resonance 8", "Wind Resonance 10", "Wind Resonance 11", "Wind Resonance 14" })
                    && focus.Families.First(f => f.Name == "Improved Damage").Tiers[2].Items.Any(i => i.Name == "Checkmate" && i.Slot == "EAR")
                    && focus.Families.All(f => f.Name != "Heritage of Mistmoore" && f.Name != "Lifebite"));
                // Minor Improved Damage (10% ≤20, one robe) is dropped by
                // Johan's call — a twink curiosity that broke the columns.
                Check("focus: Minor Improved Damage stays off the board",
                    focus.Families.First(f => f.Name == "Improved Damage").Tiers
                        .Select(t => t.Effect).SequenceEqual(new[]
                        {
                            "Improved Damage I", "Improved Damage II", "Improved Damage III",
                        })
                    && focus.Families.All(f => f.Name != "Minor Improved Damage"));
                var jolum = focus.Families.First(f => f.Name == "Jolum's Abatement");
                Check("focus: named tiers order by the observed level caps",
                    jolum.Tiers.Select(t => t.Effect).SequenceEqual(new[]
                    {
                        "Jolum's Minor Abatement", "Jolum's Abatement",
                        "Jolum's Major Abatement", "Jolum's Superior Abatement",
                    }));
                // The JSON's field names must actually reach the model — an
                // unmapped "tier" once deserialized as 0 everywhere and the
                // audit read "none owned" forever (0/25 in the field).
                Check("focus: tier numbers, groups and kinds survive the JSON round trip",
                    focus.Families.All(f => f.Tiers.Select(t => t.TierNum)
                        .SequenceEqual(Enumerable.Range(1, f.Tiers.Count)))
                    && focus.Families.Count(f => f.Group == "song") == 4
                    && focus.Families.Count(f => f.Group == "summoned") == 5
                    && focus.Families.All(f => f.Kind.Length > 0));
                // Burning Affliction has summoned CARRIERS but real items too —
                // only all-summoned families leave the main sections.
                Check("focus: mixed families stay spells; all-summoned families fold away",
                    focus.Families.First(f => f.Name == "Burning Affliction").Group == "spell"
                    && focus.Families.First(f => f.Name == "Jolum's Abatement").Group == "summoned");
                var realAudit = focus.Audit(new[]
                {
                    new InventoryStore.CarryRow("White Dragonscale Cloak", "white dragonscale cloak", "Back", 1, "worn", 1),
                });
                Check("focus: a real carrier joins the loaded table end to end",
                    realAudit.First(a => a.Family.Name == "Improved Damage")
                        is { BestTier: 3, Status: 2, BestPlace: "worn" });
                Check("focus: the once-empty Improved Healing II page has its first carrier since Kunark (Medicine Totem), Reanimation Efficiency keeps three tiers",
                    focus.Families.First(f => f.Name == "Reanimation Efficiency").Tiers.Count == 3
                    && focus.Families.First(f => f.Name == "Improved Healing")
                        .Tiers.First(t => t.Effect == "Improved Healing II").Items.Select(i => i.Name).SequenceEqual(new[] { "Medicine Totem" }));
                Check("focus: item join folds +N, the star, and drops the apostrophes",
                    FocusEffects.ItemKey("Kelin`s Seven Stringed Lute +3") == "kelins seven stringed lute"
                    && FocusEffects.ItemKey("Bandages*") == "bandages"
                    // The game says "Djarn's", the wiki page says "Djarns" —
                    // the audit once missed a WORN Spell Haste II over it.
                    && FocusEffects.ItemKey("Djarn's Amethyst Ring +2") == FocusEffects.ItemKey("Djarns Amethyst Ring"));
                Check("focus: EffectsOf answers per item for the socket fold-outs",
                    focus.EffectsOf("Wicked Sallet +5").Any(e => e.Tier.Effect == "Mana Preservation I")
                    && focus.EffectsOf("Wicked Sallet (Exaltation)").Any(e => e.Tier.Effect == "Mana Preservation I")
                    && focus.EffectsOf("A Perfectly Ordinary Rock").Count == 0);
                // ---- item stats (the character sheet's wiki table) ----------
                var istats = new ItemStats();
                Check("item stats: ~11k wiki items load with pairs + icon ids",
                    istats.Count > 11000
                    && istats.Lookup("Wicked Sallet +5") is { Ac: 10, Classes: "SHD", Icon: 628 } ws
                    && ws.Stats.Any(p => p is ["STR", "+3"])
                    && istats.Lookup("Djarn's Amethyst Ring +2") is { Name: "Djarn's Amethyst Ring", Icon: 612 }
                    && istats.Lookup("The Baron's Blade +5") is { Dmg: 10, Delay: 30, Skill: "1H Slashing" }
                    && istats.Lookup("A Perfectly Ordinary Rock") is null);
                // The wiki's "HP Regen: 2 Mana Regen: 2 End Regen: 2" line once
                // shattered in the scrape (stray "HP", a "2 End" value) — the
                // build repairs it from the raw block: 2/2/2 base, 7/7/7 at +5.
                Check("item stats: droppers ride the record (mob + zone)",
                    istats.Lookup("Wicked Sallet +5") is { } wsd
                    && wsd.Drops.Any(d => d is ["Lord Elgnub", "Blackburrow"]));
                // The all-empty 10-slot bag the dump can't tell from sockets —
                // the wiki's Capacity flag names it a container anyway.
                Check("item stats: the wiki knows a bag when the dump cannot",
                    istats.IsContainer("Kavruul`s Mystic Pouch")
                    && !istats.IsContainer("Wicked Sallet +5"));
                Check("item stats: the three-regen line is whole (7/7/7 at +5)",
                    istats.Lookup("Talisman of Kejaar Kerrath +5") is { } tkk
                    && tkk.Stats.Any(p => p is ["HP Regen", "2"])
                    && tkk.Stats.Any(p => p is ["Mana Regen", "2"])
                    && tkk.Stats.Any(p => p is ["End Regen", "2"])
                    && tkk.Extras.Length == 0
                    && ItemUpgrade.ScaleValueText("End Regen", "2", 5) == "7"
                    && ItemUpgrade.ScaleValueText("HP Regen", "2", 5) == "7");
                // ---- the tier math (eqlwiki's own slider rules, via Companion) ----
                // Fixtures pinned by Companion's port: rounding spelling and the
                // IEEE754 weight artifact are load-bearing.
                Check("item upgrade: primary >10 rounds the increment BEFORE the add",
                    ItemUpgrade.ScalePrimary(15, 2, 3) == 19       // NOT 20 (one-step spelling)
                    && ItemUpgrade.ScalePrimary(10, 5) == 15       // ≤10: +1 per tier
                    && ItemUpgrade.ScalePrimary(0, 7) == 0         // absent stays absent
                    && ItemUpgrade.ScalePrimary(-5, 3) == -2       // penalties shrink toward 0
                    && ItemUpgrade.ScalePrimary(-5, 7) == 0);      // and never cross it
                Check("item upgrade: weapon DMG reads the fraction, flat + weight curves hold",
                    ItemUpgrade.ScaleDamage(30, 2, 3) == 38        // eff 2.75 → +floor(8.25)
                    && ItemUpgrade.ScaleFlat(36, 5) == 41          // Haste 36% +1/tier
                    && Math.Abs(ItemUpgrade.ScaleWeight(3.0, 2, 3) - 2.3) < 1e-9   // ceil, not round
                    && Math.Abs(ItemUpgrade.ScaleWeight(3.0, 10) - 0.4) < 1e-9     // the float artifact
                    && Math.Abs(ItemUpgrade.ScaleWeight(0.1, 10) - 0.1) < 1e-9);   // feather guard
                Check("item upgrade: SV VOID grant + key aliases",
                    ItemUpgrade.SynthesizesVoid(new[] { "STR", "STA" }, 3)
                    && !ItemUpgrade.SynthesizesVoid(new[] { "AC", "HP" }, 3)
                    && !ItemUpgrade.SynthesizesVoid(new[] { "STR", "STA", "SV VOID" }, 3)
                    && ItemUpgrade.NormalizeKey("Mana Regen") == "MANA_REGEN"
                    && ItemUpgrade.NormalizeKey("MANA") == "MP"
                    && ItemUpgrade.ClassOf("SV FIRE") == ItemUpgrade.StatClass.Primary
                    && ItemUpgrade.ClassOf("Haste") == ItemUpgrade.StatClass.Flat
                    && ItemUpgrade.ScaleValueText("STR", "+3", 5) == "+8"
                    && ItemUpgrade.ScaleValueText("Haste", "36%", 5) == "41%");

                var djarns = focus.Audit(new[]
                {
                    new InventoryStore.CarryRow("Djarn's Amethyst Ring +2", "djarn's amethyst ring +2", "Fingers", 1, "worn", 1),
                });
                Check("focus: the apostrophe never hides a worn focus again",
                    djarns.First(a => a.Family.Name == "Spell Haste") is { BestTier: 2, Status: 2, BestPlace: "worn" });

                var fams = new List<FocusEffects.Family>
                {
                    new()
                    {
                        Name = "Testing", Tiers = new List<FocusEffects.Tier>
                        {
                            new() { Effect = "Testing I", TierNum = 1, Items = new() { new() { Name = "Item A" } } },
                            new() { Effect = "Testing II", TierNum = 2, Items = new() { new() { Name = "Item B" } } },
                            new() { Effect = "Testing III", TierNum = 3, Items = new() { new() { Name = "Item C" } } },
                        },
                    },
                    new()
                    {
                        Name = "Empty", Tiers = new List<FocusEffects.Tier>
                        {
                            new() { Effect = "Empty I", TierNum = 1, Items = new() { new() { Name = "Item D" } } },
                        },
                    },
                };
                var mini = new FocusEffects(fams);
                // EQL delivers foci AS exaltations — the socketed copy in
                // worn gear counts, wearing its host's lane.
                var audit = mini.Audit(new[]
                {
                    new InventoryStore.CarryRow("Item A +2", "item a +2", "Head", 1, "worn", 1),
                    new InventoryStore.CarryRow("Item B", "item b", "Bank3", 1, "bank", 2),
                    new InventoryStore.CarryRow("Item C (Exaltation)", "item c (exaltation)", "Head-Slot7", 1, "worn", 3),
                });
                Check("focus: audit reads best owned tier; a worn exaltation socket counts",
                    audit[0] is { BestTier: 3, BestItem: "Item C (Exaltation)", BestPlace: "worn", Status: 2 }
                    && audit[0].OwnedTiers.SequenceEqual(new[] { true, true, true })
                    && audit[1] is { BestTier: 0, Status: 0 });
                var worn = mini.Audit(new[]
                {
                    new InventoryStore.CarryRow("Item C", "item c", "Bank1", 1, "bank", 1),
                    new InventoryStore.CarryRow("Item C", "item c", "Head", 1, "worn", 2),
                });
                Check("focus: top tier reads green and worn beats banked at the same tier",
                    worn[0] is { BestTier: 3, Status: 2, BestPlace: "worn" });
                // Green means WEARING the best — the top tier sitting in the
                // bank is an orange, not a trophy.
                var banked = mini.Audit(new[]
                {
                    new InventoryStore.CarryRow("Item C", "item c", "Bank1", 1, "bank", 1),
                });
                Check("focus: best tier in the bank reads orange, never green",
                    banked[0] is { BestTier: 3, WornTier: 0, Status: 1, BestPlace: "in bank" });

                // A summoned-only top tier can't be hunted — wearing the best
                // PERMANENT tier is green (Burning Affliction IV is only a
                // conjured Rallican bracelet).
                var capped = new FocusEffects(new List<FocusEffects.Family>
                {
                    new()
                    {
                        Name = "Capped", Tiers = new List<FocusEffects.Tier>
                        {
                            new() { Effect = "Capped I", TierNum = 1, Items = new() { new() { Name = "Item D" } } },
                            new() { Effect = "Capped II", TierNum = 2, Items = new() { new() { Name = "Item E" } } },
                            new() { Effect = "Capped III", TierNum = 3, SummonedOnly = true,
                                Items = new() { new() { Name = "Summoned: Item F" } } },
                        },
                    },
                });
                Check("focus: the green line stops at the best huntable tier",
                    capped.Audit(new[]
                    {
                        new InventoryStore.CarryRow("Item E", "item e", "Head", 1, "worn", 1),
                    })[0] is { WornTier: 2, HuntableMax: 2, Status: 2 }
                    && new FocusEffects().Families.First(f => f.Name == "Burning Affliction")
                        .Tiers.Single(t => t.Effect == "Burning Affliction IV").SummonedOnly);
            }
        }
        catch (Exception ex)
        {
            report.AppendLine("EXCEPTION: " + ex);
            failures++;
        }

        string result = (failures == 0 ? "ALL PASS\n" : $"{failures} FAILURE(S)\n") + report;
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "eql_selftest_engine.txt"), result);
        Environment.ExitCode = failures == 0 ? 0 : 1;
        Shutdown();
    }

    /// <summary>The owner's two dumps, trimmed (22 Sep): three races and the factions they name.</summary>
    internal static RaceBook RaceDemo(DateTime dumpAt, string? path = null)
    {
        const string achievements = "Untapped Potential: Races\n"
            + "C\tRace Unlock - Barbarian\nC\t\tGet maximum faction with Rogues of the White Rose.\nC\t\tGet maximum faction with Wolves of the North.\nC\t\tGet maximum faction with Merchants of Halas.\nI\t\tThis achievement will autocomplete if your character was created as a Barbarian.\nI\t\tThis achievement can be bypassed using a Race Unlock Token.\n"
            + "I\tRace Unlock - High Elf\nC\t\tGet maximum faction with Clerics of Tunare.\nI\t\tGet maximum faction with Keepers of the Art.\nC\t\tGet maximum faction with Merchants of Felwithe.\nI\t\tThis achievement will autocomplete if your character was created as a High Elf.\n"
            + "I\tRace Unlock - Human (Qeynos)\nI\t\tGet maximum faction with Corrupt Qeynos Guard.\nC\t\tGet maximum faction with Guards of Qeynos.\nC\t\tGet maximum faction with Merchants of Qeynos.\nI\t\tThis achievement will autocomplete if your character was created as a Human.\n"
            + "C\tRace Unlock - Half Elf\nC\t\tThis achievement will autocomplete when you unlock Human or Wood Elf as a race.\nI\t\tThis achievement will autocomplete if your character was created as a Half Elf.\n"
            + "C\tRace Unlock - Ogre\nC\t\tGet maximum faction with Clurg.\nC\t\tGet maximum faction with Oggok Guards.\nC\t\tGet maximum faction with Merchants of Oggok.\nC\t\tThis achievement will autocomplete if your character was created as a Ogre.\n"
            + "I\tRace Unlock - Kerran\nI\t\tComplete the 'Aid the Kerrans of Kerra Isle' Task.\nI\t\tThis achievement will autocomplete if your character was created as a Kerran.\n"
            + "Untapped Potential: Classes\nI\tClass Unlock - Bard\nI\t\tGet maximum faction with League of Antonican Bards.\n";
        const string factions = "ID\tName\tStandingValue\tPointsToMax\n305\tRogues of the White Rose\t2000\t0\n320\tWolves of the North\t2000\t0\n328\tMerchants of Halas\t2000\t0\n"
            + "226\tClerics of Tunare\t2000\t0\n275\tKeepers of the Art\t-380\t2380\n325\tMerchants of Felwithe\t2000\t0\n"
            + "262\tGuards of Qeynos\t1994\t6\n291\tMerchants of Qeynos\t1970\t30\n228\tClurg\t2000\t0\n337\tOggok Guards\t2000\t0\n338\tMerchants of Oggok\t2000\t0\n";
        var book = new RaceBook(null, path);
        book.LoadDumpText(factions, achievements, dumpAt, dumpAt);
        return book;
    }

    /// <summary>A demo yield for the Efficiency tab's render and tests: real-log shapes.</summary>
    /// <summary>A Reward Chest fed through the real reader — the owner's screenshot of 28 Dec, or
    /// (big) the 19-item chest of the rig log, 24 Nov 17:35, with the "no refund" line instead.</summary>
    internal static DungeonCrawl.Chest CrawlDemo(bool big)
    {
        var dc = new DungeonCrawl();
        string stamp = big ? "[Tue Nov 24 17:35:14 2026] " : "[Mon Dec 28 21:05:26 2026] ";
        dc.ProcessLine(stamp + "You have entered The City of Guk 4 (Refined).");
        dc.ProcessLine(stamp + "You have completed the Dungeon Crawl and earned reward loot!");
        dc.ProcessLine(stamp + "You gained reward experience from the Dungeon Crawl!");
        string[] lines = big
            ? new[]
            {
                "The Dungeon Crawl opponents were too low-level to earn a refund of your instance charge.",
                "You looted a Rusty Spear +4 from Reward Chest and sold it for 1 gold, 4 silver and 3 copper.",
                "You looted 2 Spider Silk from Reward Chest and stored it in your tradeskill depot",
                "You looted 6 Froglok Meat from Reward Chest and sold it for 4 silver and 2 copper.",
                "You looted a Cracked Staff +4 from Reward Chest and sold it for 8 gold, 5 silver and 7 copper.",
                "You looted a Dark Elf Parts from Reward Chest and sold it for 7 copper.",
                "You looted a Rusty Long Sword +4 from Reward Chest and sold it for 1 gold, 4 silver and 3 copper.",
                "You looted a Rusty Mace +4 from Reward Chest and sold it for 7 silver and 1 copper.",
                "You looted 5 Froglok Leg from Reward Chest and sold it for 9 silver.",
                "You looted a Mesh Mask +4 from Reward Chest and sold it for 7 gold, 1 silver and 4 copper.",
                "You looted a Fine Steel Morning Star +4 from Reward Chest and sold it for 4 platinum, 4 gold, 2 silver and 9 copper.",
                "You looted an Ice of Velious from Reward Chest and sold it for 2 gold, 8 silver and 6 copper.",
                "You looted a Mote of Major Potential from Reward Chest and stored it in your currency",
                "You looted a Fine Steel Two Handed Sword +4 from Reward Chest and sold it for 5 platinum.",
                "You looted a Fine Steel Rapier +4 from Reward Chest and sold it for 4 platinum, 2 gold, 1 silver and 4 copper.",
                "You looted a Rusty Short Sword +4 from Reward Chest and sold it for 2 silver and 1 copper.",
                "You looted a Fine Steel Morning Star +4 from Reward Chest and sold it for 4 platinum, 4 gold, 2 silver and 9 copper.",
                "You looted a Fine Steel Two Handed Sword +4 from Reward Chest and sold it for 5 platinum.",
                "You looted 5 Froglok Poison Gland from Reward Chest and stored it in your tradeskill depot",
            }
            : new[]
            {
                "You earned a refund of your instance charge.",
                "You looted 2 Spiderling Eye from a spiderling's corpse and sold it for 1 silver and 4 copper.", // another corpse, same second: not the chest's
                "You looted a Spiderling Legs from Reward Chest and sold it for 6 copper.",
                "You looted a Spiderling Silk from Reward Chest and stored it in your tradeskill depot",
                "You looted a Cracked Femur +4 from Reward Chest to create a Cracked Femur +9",
                "You looted 2 Mote of Lesser Potential from Reward Chest and stored it in your currency",
                "You looted a Control Circlet +4 from Reward Chest and sold it for free.",
                "--You have looted 2 Bone Chips from Reward Chest.--",
                "You looted a Frayed Silk Slippers +4 from Reward Chest and sold it for free.",
                "You looted 4 Fragment of Major Potential from Reward Chest and stored it in your currency",
                "You looted an Iron Oxide from Reward Chest and stored it in your tradeskill depot",
            };
        foreach (string l in lines) dc.ProcessLine(stamp + l);
        return dc.Take()!;
    }

    internal static SpellYield EfficiencyDemo()
    {
        var y = new SpellYield(null, null) { SelfName = "Thorrak" };
        var t0 = new DateTime(2026, 9, 24, 20, 0, 0);
        int sec = 0;
        string L(string body) => $"[{t0.AddSeconds(sec++).ToString("ddd MMM d HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)}] {body}";
        for (int i = 0; i < 12; i++)
        {
            y.ProcessLine(L("You begin casting Boil Blood VI."));
            for (int k = 0; k < 4; k++) y.ProcessLine(L("A windrider drake has taken 81 damage from your Boil Blood."));
            y.ProcessLine(L("You begin casting Spear of Disease IX."));
            y.ProcessLine(L("You hit a windrider drake for 396 points of disease damage by Spear of Disease IX." + (i % 5 == 0 ? " (Critical)" : "")));
            y.ProcessLine(L("You begin casting Envenomed Bolt X."));
            for (int k = 0; k < 5; k++) y.ProcessLine(L("A windrider drake has taken 470 damage from your Envenomed Bolt."));
            y.ProcessLine(L("You begin casting Superior Healing IV."));
            y.ProcessLine(L("You healed Thorrak for 640 (702) hit points by Superior Healing IV."));
        }
        return y;
    }

    /// <summary>A synthetic stretch for the Invocations tab (render + tests): a short
    /// cheap fight, a long spam, an Over Channel stretch with fewer resists.</summary>
    internal static List<string> InvocationDemo(DateTime t0)
    {
        var lines = new List<string>();
        string L(double sec, string body) => $"[{t0.AddSeconds(sec).ToString("ddd MMM d HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)}] {body}";
        lines.Add(L(-120, "You begin reciting the recovery invocation."));
        // Fight 1 — short: 6 bolts in a minute.
        for (int i = 0; i < 6; i++)
        {
            lines.Add(L(i * 10, "You begin casting Envenomed Bolt X."));
            lines.Add(L(i * 10 + 3, "A gnoll has taken 470 damage from your Envenomed Bolt."));
            lines.Add(L(i * 10 + 4, "A gnoll hits YOU for 40 points of damage."));
        }
        // Fight 2 — long: a 5-minute spam, a cast every 5 s, one interrupted.
        for (int i = 0; i < 60; i++)
        {
            double t = 300 + i * 5;
            lines.Add(L(t, i % 2 == 0 ? "You begin casting Drain Soul VI." : "You begin casting Envenomed Bolt X."));
            if (i == 7) { lines.Add(L(t + 1, "Your Drain Soul spell is interrupted.")); continue; }
            lines.Add(L(t + 3, "You hit a windrider drake for 380 points of magic damage by Drain Soul VI."));
            lines.Add(L(t + 4, "A windrider drake hits YOU for 120 points of damage."));
            if (i % 12 == 5) lines.Add(L(t + 3, "A windrider drake resisted your Envenomed Bolt!"));
        }
        // Fight 3 — Over Channel: fewer resists.
        lines.Add(L(700, "You begin reciting the overchannel invocation."));
        for (int i = 0; i < 30; i++)
        {
            double t = 720 + i * 5;
            lines.Add(L(t, "You begin casting Envenomed Bolt X."));
            lines.Add(L(t + 3, "A sphinx has taken 470 damage from your Envenomed Bolt."));
            lines.Add(L(t + 4, "A sphinx hits YOU for 60 points of damage."));
            if (i % 30 == 7) lines.Add(L(t + 3, "A sphinx resisted your Envenomed Bolt!"));
        }
        return lines;
    }

    /// <summary>Invocations (29 Sep): the rules per combo, the stretch reader, the replay, the log's tail.</summary>
    private static void InvocationChecks(Action<string, bool> Check)
    {
        var sk = InvocationPlanner.RulesFor(new[] { "SHD", "SHM", "ENC" });
        var wiz = InvocationPlanner.RulesFor(new[] { "WIZ", "ENC", "NEC" });
        Check("inv: the rules follow the combo — SHD/SHM/ENC 20% faster / −10%, Empower +30%, resist −180; WIZ/ENC/NEC 40% / −20%, +40%, −195",
            sk is { IntCount: 1, PureCount: 2, AmSpeed: 0.2, AmSave: 0.1, OcAdjust: 180 } && Math.Abs(sk.EmpDamage - 0.3) < 1e-9
            && Math.Abs(wiz.AmSpeed - 0.4) < 1e-9 && Math.Abs(wiz.AmSave - 0.2) < 1e-9 && Math.Abs(wiz.EmpDamage - 0.4) < 1e-9 && wiz.OcAdjust == 195);
        Check("inv: who recites what — a SHD alone has no Empower, a WAR none at all, SHD/SHM/ENC all five",
            !InvocationPlanner.Available(new[] { "SHD" }).Contains("Empower") && InvocationPlanner.Available(new[] { "SHD" }).Contains("Arcane Mastery")
            && InvocationPlanner.Available(new[] { "WAR" }).Count == 0 && InvocationPlanner.Available(new[] { "SHD", "SHM", "ENC" }).Count == 5);

        var lib = new SpellLibrary(new ConfigService());
        var t0 = new DateTime(2026, 9, 21, 22, 30, 0);
        var lines = InvocationDemo(t0);
        var st = InvocationPlanner.Parse(lines, t0.AddMinutes(-1), t0.AddMinutes(20), lib);
        Check("inv: the stretch — 96 casts (one interrupted), three fights, the damage, resists by the invocation that was up",
            st.Casts.Count == 96 && st.Casts.Count(c => !c.Landed) == 1 && st.Fights.Count == 3
            && st.Damage.Sum(d => d.Amount) == 6 * 470 + 59 * 380 + 30 * 470
            && st.Casts.First().Rank == 10 && st.Casts.First().Invocation == "Recovery"
            && st.Casts.Last().Invocation == "Over Channel" && st.ResistsBy["Recovery"].Resists == 5 && st.ResistsBy["Over Channel"].Resists == 1
            && lib.FindByName("Odium")?.Mana > 0);
        // Resists (30 Sep, rig log): per mob a damage cast reached; songs and snares stay out.
        {
            string L(double sec, string body) => $"[{t0.AddSeconds(sec).ToString("ddd MMM d HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)}] {body}";
            var rl = new List<string> { L(-60, "You begin reciting the recovery invocation.") };
            rl.Add(L(0, "You begin casting Frost Storm."));
            rl.Add(L(3, "You hit a zol ghoul knight for 522 points of cold damage by Frost Storm."));
            rl.Add(L(3, "You hit a zol ghoul knight for 522 points of cold damage by Frost Storm."));
            rl.Add(L(3, "You hit a dar ghoul knight for 522 points of cold damage by Frost Storm."));
            rl.Add(L(3, "A wan ghoul knight resisted your Frost Storm!"));
            rl.Add(L(4, "You begin singing Largo's Melodic Binding."));
            for (int i = 0; i < 6; i++) rl.Add(L(5 + i * 6, "A zol ghoul knight resisted your Largo's Melodic Binding!"));
            rl.Add(L(40, "A dar ghoul knight resisted your Frost Storm!")); // no cast of it this close: not a try
            var rs = InvocationPlanner.Parse(rl, t0.AddMinutes(-1), t0.AddMinutes(5), lib);
            Check("inv: resists count per mob a damage cast reached — an AE's four lines are four tries, one resisted; song pulses stay out",
                rs.ResistsBy.GetValueOrDefault("Recovery") == (4, 1));
        }
        var poor = InvocationPlanner.Replay(st, lib, new[] { "SHD", "SHM", "ENC" }, 0, 2600);
        var rich = InvocationPlanner.Replay(st, lib, new[] { "SHD", "SHM", "ENC" }, 400, 20000);
        Check("inv: the log proves a regen floor when none is typed, and uses it",
            poor.ProvenRegen > 0 && poor.RegenUsed == poor.ProvenRegen && rich.RegenUsed == 400);
        Check("inv: a deep pool affords Empower everywhere, full into every fight; the long spam on a small pool runs dry",
            rich.Fights.All(f => f.Pick == "Empower" && f.Affordable) && rich.Fights[0].ManaIn == 20000
            && !poor.Fights[1].Affordable && poor.Fights[1].ManaIn <= 2600);

        // Carry-over (30 Sep): two pulls back to back on a pool that pays for one
        // Empower fight — the second starts on what the first left; ten minutes
        // apart, rested regen fills you up again.
        {
            string L(double sec, string body) => $"[{t0.AddSeconds(sec).ToString("ddd MMM d HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)}] {body}";
            List<string> Pulls(double gap, bool oom)
            {
                var pl = new List<string> { L(-60, "You begin reciting the empowering invocation.") };
                foreach (double at in new[] { 0.0, 50 + gap })
                    for (int i = 0; i < 10; i++)
                    {
                        pl.Add(L(at + i * 5, "You begin casting Envenomed Bolt X."));
                        pl.Add(L(at + i * 5 + 3, "A gnoll has taken 470 damage from your Envenomed Bolt."));
                        if (oom && at > 0 && i == 8) pl.Add(L(at + i * 5 + 4, "Insufficient Mana to cast this spell!"));
                    }
                return pl;
            }
            double m = (lib.FindByBaseName("Envenomed Bolt")?.Mana ?? 0) * 0.8;
            int cpool = (int)(10 * m * 1.3);
            var chain = InvocationPlanner.Replay(InvocationPlanner.Parse(Pulls(20, oom: true), t0.AddMinutes(-1), t0.AddMinutes(20), lib),
                lib, new[] { "SHD", "SHM", "ENC" }, 1, cpool);
            var emp = chain.Ledgers.First(l => l.Name == "Empower");
            Check("inv: chained, the second pull starts on what the first left; staying in Empower runs dry, the plan does no worse than any single invocation",
                m > 0 && chain.Fights.Count == 2 && chain.Fights[0].ManaIn == cpool && chain.Fights[1].ManaIn < 0.5 * cpool
                && emp.Dry >= 1 && chain.Fights.Sum(f => f.Damage) >= chain.Ledgers.Max(l => l.Damage) - 1);
            Check("inv: as you played (Empower both) the replay runs you dry once — and so does the log's Insufficient Mana",
                chain.PlayedDry == 1 && chain.LogDry == 1 && Views.SpellLibraryPanel.PlayedCheck(chain).Contains("shows 1 fight", StringComparison.Ordinal));
            var rested = InvocationPlanner.Replay(InvocationPlanner.Parse(Pulls(600, oom: false), t0.AddMinutes(-1), t0.AddMinutes(30), lib),
                lib, new[] { "SHD", "SHM", "ENC" }, 30, cpool);
            Check("inv: ten minutes between pulls, rested regen (Recovery's, whatever is up) fills the pool — Empower both times",
                rested.Fights.Count == 2 && rested.Fights[1].ManaIn == cpool && rested.Fights.All(f => f.Pick == "Empower" && f.Affordable));
        }
        Check("inv: Inversion keeps more mana than Recovery on a spam at a low regen; Empower costs the most",
            poor.Ledgers.First(l => l.Name == "Inversion").VsRecovery > poor.Ledgers.First(l => l.Name == "Empower").VsRecovery
            && poor.Ledgers.First(l => l.Name == "Empower").Damage > poor.Ledgers.First(l => l.Name == "Recovery").Damage);
        Check("inv: Over Channel measured from your resists here (5 of 66 → 1 of 30 in the demo), else scored as no change",
            poor.OcFactor > 1 && poor.ResistNote.Contains("Over Channel", StringComparison.Ordinal)
            && InvocationPlanner.Replay(InvocationPlanner.Parse(lines, t0.AddMinutes(-1), t0.AddMinutes(9), lib), lib, new[] { "SHD", "SHM", "ENC" }, 0, 2600).OcFactor == 1);

        // The tail of a big log: exactly the lines since the cutoff (plus 20 min for the invocation up).
        string tail = Path.Combine(Path.GetTempPath(), "eql_selftest_inv_tail.txt");
        using (var w = new StreamWriter(tail))
            for (int i = 0; i < 20000; i++) w.WriteLine($"[{t0.AddSeconds(i).ToString("ddd MMM d HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)}] You feel a line {i}.");
        var got = InvocationPlanner.ReadSince(tail, t0.AddSeconds(19000));
        Check("inv: the log's tail reads backwards — the last 1,000 lines plus the 20 minutes before",
            got.Count == 1000 + 1200 && got[0].Contains("line 17800", StringComparison.Ordinal) && got[^1].Contains("line 19999", StringComparison.Ordinal));
        try { File.Delete(tail); } catch { /* temp */ }

        var wv = new Views.SpellLibraryWindow(lib, _ => { }, null, null, () => "SHD/SHM/ENC", () => 50, null, () => "Level 50 SHD/SHM/ENC · stated by /who at 22:31")
        { Left = -9000, Top = -9000, ShowActivated = false, ShowInTaskbar = false };
        wv.Show();
        wv.ShowTab("invocations");
        wv.InvUseLinesForTest(lines, t0.AddMinutes(20), 0, 2600);
        Check("inv: the tab paints the replay — three fights, a pick each, the ledger for all five",
            wv.InvResultForTest is { Fights.Count: 3, Ledgers.Count: 5 } r && r.Fights.All(f => f.Pick.Length > 0));
        var box = wv.InvRegenBoxForTest!;
        box.Text = "900";
        box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
        Check("inv: a typed regen redraws the results at once and the box stays the same box (keeps focus)",
            wv.InvResultForTest is { RegenUsed: 900 } && ReferenceEquals(box, wv.InvRegenBoxForTest));
        wv.Close();
    }

    /// <summary>The Tools window on demo data (render + tests): races, a Brewing
    /// value, a resist book with one notable mob, no inventory dump.</summary>
    internal static Views.ToolsWindow ToolsDemo(out bool[] tsShown)
    {
        var lib = new SpellLibrary(new ConfigService());
        var tsData = new TradeskillData();
        string tsPath = Path.Combine(Path.GetTempPath(), "eql_selftest_tools_ts.json");
        try { File.Delete(tsPath); } catch { /* fresh */ }
        var ts = new TradeskillWatch(tsData, null, tsPath);
        ts.SetValue("Brewing", 87);
        string rbPath = Path.Combine(Path.GetTempPath(), "eql_selftest_tools_resists.json");
        try { File.Delete(rbPath); } catch { /* fresh */ }
        // The resist book learns from the parser's own lines (as live).
        var rp = new CombatParser { SelfName = "Thorrak" };
        var resists = new ResistBook(new ConfigService(), rp, rbPath);
        for (int i = 0; i < 6; i++)
            rp.ProcessLine(i < 5
                ? $"[Tue Sep 29 20:00:{i * 5:00} 2026] A greater sphinx resisted your Envenomed Bolt!"
                : "[Tue Sep 29 20:00:30 2026] Thorrak hit a greater sphinx for 410 points of poison damage by Envenomed Bolt.");
        var shown = new[] { false };
        tsShown = shown;
        string skill = "Brewing";
        var races = RaceDemo(DateTime.Now.AddHours(-2));
        races.SetTracked("High Elf", true);
        // A dump shaped like Thorrak's (17 Aug): worn items with focus sockets,
        // exaltations socketed and loose on the key ring, wrist items for five classes.
        // A real dump in env EQL_TOOLS_DUMP stands in for the demo one (renders against your own gear).
        string dumpText = Environment.GetEnvironmentVariable("EQL_TOOLS_DUMP") is { Length: > 0 } dumpFile && File.Exists(dumpFile) ? File.ReadAllText(dumpFile) : ToolsDemoDump();
        var demoDump = InventoryStore.Parse(dumpText);
        var dumpRows = InventoryStore.CarryAll(demoDump).Rows;
        string prefsPath = Path.Combine(Path.GetTempPath(), "eql_selftest_tools_prefs.json");
        try { File.Delete(prefsPath); } catch { /* fresh */ }
        var prefs = new ToolPrefs(prefsPath);
        prefs.Set("slot:demo_paineel", "WRIST");
        // Statistics on a synthetic fortnight (or a real log in env EQL_STATS_LOG).
        string statsPath = Path.Combine(Path.GetTempPath(), "eql_selftest_tools_stats.json");
        try { File.Delete(statsPath); } catch { /* fresh */ }
        var stats = new Statistics(statsPath) { SelfName = "Thorrak" };
        if (Environment.GetEnvironmentVariable("EQL_STATS_LOG") is { Length: > 0 } statsLog && File.Exists(statsLog))
            foreach (var l in File.ReadLines(statsLog)) stats.ProcessLine(l);
        else foreach (var l in StatsDemoLines()) stats.ProcessLine(l);
        var raidsDemo = new RaidKills(new ConfigService(), Path.Combine(Path.GetTempPath(), "eql_selftest_tools_raidkills.json"));
        // Charmed pets and Focus effects (moved from the Character window, 3 Oct): a small
        // ledger, and the demo dump written where the audit board's panel looks for it.
        var charmsDemo = new CharmBook(null, null);
        {
            var t = DateTime.Now;
            charmsDemo.Add(new CharmBook.Episode("a wan ghoul knight", "Beguile", "The Plane of Hate", t.AddMinutes(-52), t.AddMinutes(-36), "broke", 9473, 41, 612, 4, 48, "Beguile", 3400, 50));
            charmsDemo.Add(new CharmBook.Episode("a wan ghoul knight", "Beguile", "The Plane of Hate", t.AddMinutes(-30), t.AddMinutes(-24), "died", 2210, 12, 380, 1, 48, "Beguile", 5100, 50));
            charmsDemo.Add(new CharmBook.Episode("a greater ice bones", "Beguile Undead", "Permafrost Caverns", t.AddDays(-3), t.AddDays(-3).AddSeconds(6), "broke", 40, 1, 40, 1, 44, "Beguile Undead", 0, 47));
            charmsDemo.AddAttempt(new CharmBook.Attempt("a greater ice bones", "Beguile Undead", "resisted", t.AddDays(-3).AddMinutes(-1), "Permafrost Caverns"));
        }
        string invDir = Path.Combine(Path.GetTempPath(), "eql_selftest_tools_inv");
        Directory.CreateDirectory(invDir);
        File.WriteAllText(Path.Combine(invDir, "Demo_paineel-Inventory.txt"), dumpText);
        // The reincarnation planner on a scratch file: an Ogre SHD/SHM/ENC two runs in.
        string reincPath = Path.Combine(Path.GetTempPath(), "eql_selftest_tools_reinc.json");
        try { File.Delete(reincPath); } catch { /* fresh */ }
        {
            var seed = new Reincarnation(reincPath);
            var st = seed.For("demo_paineel", new[] { "SHD", "SHM", "ENC" });
            Reincarnation.SwapRaces(st, "OGR", st.RaceOrder[0]);
            for (int i = 0; i < 2; i++) st.Done.Add(new Reincarnation.DoneRun { Race = "OGR", Classes = new List<string> { "SHD", "SHM", "ENC" }, At = DateTime.Now.AddDays(i - 9) });
            seed.Save();
        }
        return new Views.ToolsWindow(new Views.ToolsWindow.Context
        {
            ReincarnationPath = reincPath,
            Stats = stats,
            Leveling = LevelingDemo(),
            Raids = raidsDemo,
            Charms = charmsDemo,
            Character = () => (invDir, "Demo", "paineel"),
            Dump = () => (dumpRows, new DateTime(2026, 8, 17, 21, 36, 0), demoDump),
            CharKey = () => "demo_paineel",
            ToolPrefsPath = prefsPath,
            Library = lib,
            Yield = EfficiencyDemo(),
            Classes = () => "SHD/SHM/ENC",
            Level = () => 44,
            Snapshot = () => "Level 44 SHD/SHM/ENC · stated by /who at 22:31",
            Races = races,
            Resists = resists,
            TsData = tsData,
            Ts = ts,
            TsVisible = () => shown[0],
            TsSkill = () => skill,
            ToggleTs = () => shown[0] = !shown[0],
            PickTs = sk => skill = sk,
        });
    }

    /// <summary>A fortnight of play for the Statistics demo: two zones, kills, casts,
    /// loot, a death, a ding, a raid boss, a 5-day-old day and a 20-day-old day.</summary>
    internal static List<string> StatsDemoLines()
    {
        var lines = new List<string>();
        string L(DateTime t, string body) => $"[{t.ToString("ddd MMM d HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)}] {body}";
        foreach (int back in new[] { 20, 5, 0 })
        {
            var t0 = DateTime.Today.AddDays(-back).AddHours(20);
            lines.Add(L(t0, "You have entered The Ruins of Old Guk 1 (Awakened)."));
            for (int i = 0; i < 30; i++)
            {
                var t = t0.AddSeconds(i * 40);
                lines.Add(L(t, "You begin casting Envenomed Bolt X."));
                lines.Add(L(t.AddSeconds(3), $"You hit a zol ghoul knight for {400 + i * 7} points of poison damage by Envenomed Bolt X.{(i % 9 == 0 ? " (Critical)" : "")}"));
                lines.Add(L(t.AddSeconds(5), "You slash a zol ghoul knight for 60 points of damage."));
                if (i % 3 == 0) lines.Add(L(t.AddSeconds(8), "You have slain a zol ghoul knight!"));
                if (i % 5 == 0) lines.Add(L(t.AddSeconds(9), i % 15 == 0 ? "You looted a Mote of Minor Potential from a zol ghoul knight's corpse and stored it in your currency" : "--You have looted a Undead Froglok Tongue from a zol ghoul knight's corpse.--"));
                if (i % 10 == 1) lines.Add(L(t.AddSeconds(10), "A zol ghoul knight resisted your Envenomed Bolt!"));
            }
            lines.Add(L(t0.AddMinutes(21), "You have been slain by a zol ghoul knight!"));
            lines.Add(L(t0.AddMinutes(25), "You have entered The Plane of Fear."));
            lines.Add(L(t0.AddMinutes(26), "You begin casting Lifedraw III."));
            lines.Add(L(t0.AddMinutes(26).AddSeconds(2), "You hit Dread for 900 points of magic damage by Lifedraw III."));
            lines.Add(L(t0.AddMinutes(27), "Dread has been slain by Genantik!"));
            lines.Add(L(t0.AddMinutes(28), "You have gained a level! Welcome to level 45!"));
            lines.Add(L(t0.AddMinutes(29), "You say, 'Hail, Genantik'"));
            lines.Add(L(t0.AddMinutes(30), "You have become better at Specialize Alteration! (120)"));
        }
        return lines;
    }

    /// <summary>The tab-separated inventory dump behind the Tools demo (real item names, so the wiki table knows them).</summary>
    /// <summary>A shadow knight's bags for the prefarm render and checks: the Ghoulbane, the Cell Key in the
    /// bank, the Decrepit Sheath (its three pieces are behind it) and the optional part's Dusty Tome.</summary>
    /// <summary>The tracked-quest cards on a scratch progress file (render page "tracked", and the suite):
    /// a shadow knight's epic ★-tracked, three pieces handed in, the prefarm demo dump, standing in the
    /// zone of the last item still to get.</summary>
    internal static Views.SkyHelperWindow TrackedDemo(bool allInHand = false, bool cards = true)
    {
        string tPath = Path.Combine(Path.GetTempPath(), "eql_render_tracked.json");
        try { File.Delete(tPath); } catch { /* fresh */ }
        var cst = new ConfigService();
        var tl = new QuestLines(cst, null, tPath);
        var t0 = DateTime.Now.AddHours(-5);
        string RL(int sec, string body) => $"[{t0.AddSeconds(sec).ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)}] {body}";
        foreach (var it in new[] { "Drake Spine", "Decrepit Hide", "Enchanted Platinum Bar" }) tl.ProcessLine(RL(1200, $"You offered 1 {it} to Teydar."));
        tl.ProcessLine(RL(1202, "You complete the trade with Teydar."));
        var shd = tl.Quests.First(q => q.Key == "epic-shd");
        tl.SetTracked(shd, true);
        string tDump = Path.Combine(Path.GetTempPath(), "eql_render_tracked-Inventory.txt");
        var need = QuestPrefarm.Items(shd, s => tl.IsDone(shd, s)).Where(i => !i.Optional && i.Later.Length == 0).ToList();
        string T = ((char)9).ToString();
        File.WriteAllText(tDump, allInHand
            ? "Location" + T + "Name" + T + "ID" + T + "Count" + T + "Slots\r\n" + string.Join("\r\n", need.Select((i, n) => $"Bank{n + 1}" + T + i.Name + T + "1" + T + i.Need + T + "0")) + "\r\n"
            : PrefarmDemoDump());
        File.SetLastWriteTime(tDump, DateTime.Now.AddHours(-3));
        var rows = InventoryStore.CarryAll(InventoryStore.Parse(File.ReadAllText(tDump))).Rows;
        string zone = QuestPrefarm.Check(shd, need, rows, s => tl.IsDone(shd, s)).LastOrDefault(r => !r.InHand && r.Item.Zone.Length > 0)?.Item.Zone ?? "";
        string skyProg = Path.Combine(Path.GetTempPath(), "eql_render_tracked_sky.json");
        try { File.Delete(skyProg); } catch { /* fresh */ }
        var sky = new SkyQuests(cst, new LootTracker(cst), skyProg);
        var win = new Views.SkyHelperWindow(new SkyHelper(sky, tl), sky, cst, 1.0, tl, () => tDump, () => zone, cards);
        win.SetLocked(true);
        return win;
    }

    internal static string PrefarmDemoDump()
    {
        string T = ((char)9).ToString();
        return string.Join("\r\n", new[]
        {
            "Location" + T + "Name" + T + "ID" + T + "Count" + T + "Slots",
            "General 1" + T + "Backpack" + T + "17005" + T + "1" + T + "8",
            "General 1-Slot1" + T + "Ghoulbane" + T + "5403" + T + "1" + T + "0",
            "General 1-Slot2" + T + "Decrepit Sheath" + T + "14381" + T + "1" + T + "0",
            "Bank3" + T + "Cell Key" + T + "20650" + T + "1" + T + "0",
            "SharedBank1" + T + "Dusty Tome" + T + "18088" + T + "1" + T + "0",
            "Held" + T + "Empty" + T + "0" + T + "0" + T + "0",
        }) + "\r\n";
    }

    /// <summary>Bags for the left-over render and checks, on the render's progress (sheath pieces handed in):
    /// a second Drake Spine and a Decrepit Hide nobody wants any more, two Cell Keys where one is wanted,
    /// a Ghoulbane still wanted, and a worn Soul Leech.</summary>
    internal static string LeftoverDemoDump()
    {
        string T = ((char)9).ToString();
        return string.Join("\r\n", new[]
        {
            "Location" + T + "Name" + T + "ID" + T + "Count" + T + "Slots",
            "Primary" + T + "Soul Leech, Dark Sword of Blood" + T + "5404" + T + "1" + T + "0",
            "General 1" + T + "Backpack" + T + "17005" + T + "1" + T + "8",
            "General 1-Slot1" + T + "Ghoulbane" + T + "5403" + T + "1" + T + "0",
            "General 1-Slot3" + T + "Drake Spine" + T + "14380" + T + "1" + T + "0",
            "General 1-Slot4" + T + "Forging Hammer" + T + "6980" + T + "1" + T + "0",
            "Bank2" + T + "Cell Key" + T + "20650" + T + "1" + T + "0",
            "Bank3" + T + "Cell Key" + T + "20650" + T + "1" + T + "0",
            "Bank4" + T + "Decrepit Hide" + T + "14382" + T + "2" + T + "0",
            "Held" + T + "Empty" + T + "0" + T + "0" + T + "0",
        }) + "\r\n";
    }

    internal static string ToolsDemoDump() => string.Join("\r\n", new[]
    {
        "Location\tName\tID\tCount\tSlots",
        "Head\tWicked Sallet +5\t177814\t1\t10",
        "Head-Slot7\tWicked Sallet (Exaltation)\t177814\t1\t10",
        "Face\tPolished Mithril Mask +1\t1\t1\t10",
        "Face-Slot7\tPolished Mithril Mask (Exaltation)\t1\t1\t10",
        "Neck\tTalisman of Kejaar Kerrath +5\t2\t1\t10",
        "Neck-Slot7\tWhite Gold Necklace (Exaltation)\t3\t1\t10",
        "Shoulders\tPauldrons of Power +1\t4\t1\t10",
        "Shoulders-Slot7\tEmpty\t0\t0\t0",
        "Wrist\tPristine Studded Leather Bracer +5\t5\t1\t10",
        "Wrist-Slot7\tSerpentine Bracer (Exaltation)\t6\t1\t10",
        "Wrist\tLustrous Russet Bracer +1\t7\t1\t10",
        "Wrist-Slot7\tRuned Mithril Bracer (Exaltation)\t8\t1\t10",
        "Secondary\tNisch Mas Ilkvel +4\t9\t1\t10",
        "Secondary-Slot7\tNisch Mas Ilkvel (Exaltation)\t9\t1\t10",
        "Feet\tLustrous Russet Boots +1\t10\t1\t10",
        "Feet-Slot7\tEmpty\t0\t0\t0",
        "Chest\tPristine Studded Leather Tunic +6\t11\t1\t10",
        "Chest-Slot7\tEmpty\t0\t0\t0",
        "Primary\tThe Baron's Blade +5\t12\t1\t10",
        "Primary-Slot7\tEmpty\t0\t0\t0",
        "Hands\tSlime Blood of Cazic-Thule +7\t19\t1\t10",
        "Hands-Slot7\tEmpty\t0\t0\t0",
        "Any Slot\tTalisman of Kejaar Kerrath +5\t2\t1\t10",
        "Any Slot-Slot7\tEmpty\t0\t0\t0",
        "General 1\tBackpack\t13\t1\t8",
        "General 1-Slot1\tRing of Pureblood +2\t14\t1\t10",
        "Bank1\tInsidious Manacle +2\t15\t1\t10",
        "Bank2\tVermiculated Bracelet +1\t16\t1\t10",
        "Bank3\tIndicolite Bracer +3\t17\t1\t10",
        "Bank4\tGilded Cloth +3\t18\t1\t10",
        "Bank4-Slot7\tGilded Cloth (Exaltation)\t18\t1\t10",
        "Bank5\tKelin`s Seven Stringed Lute +2\t11573\t1\t10",
        "Bank5-Slot7\tKelin`s Seven Stringed Lute (Exaltation)\t11573\t1\t10",
        "Held\tEmpty\t0\t0\t0",
        "",
        "KeyRing\tName\tID\t",
        "Augmentation\tGreen Silken Drape (Exaltation)\t1412",
        "Augmentation\tGolden Efreeti Boots (Exaltation)\t4407",
        "Augmentation\tDamask Robe (Exaltation)\t1334",
        "Augmentation\tEmissary Mask (Exaltation)\t177834",
        "Augmentation\tElven Charm Necklace (Exaltation)\t10701",
        "Equipment\tBoots of the Long Road +1\t177708",
    });

    private static void RunLevelingAudit(string[] logs)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var sb = new System.Text.StringBuilder();
        var book = new LevelingBook(null);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        long lines = 0;
        foreach (string log in logs)
        {
            var m = System.Text.RegularExpressions.Regex.Match(Path.GetFileName(log), @"^eqlog_([^_]+)_");
            var pass = book.Replayer();
            pass.SelfName = m.Success ? m.Groups[1].Value : "";
            using var fs = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs, System.Text.Encoding.UTF8, true, 1 << 16);
            string? line;
            while ((line = reader.ReadLine()) is not null) { pass.ProcessLine(line); lines++; }
            pass.Flush();
        }
        sw.Stop();
        var all = book.Stretches;
        sb.AppendLine(string.Format(inv, "{0:N0} lines in {1:0.0} s · {2} stretches · {3:0} active hours · {4} Dungeon Crawls", lines, sw.Elapsed.TotalSeconds, all.Count, all.Sum(s => s.ActiveSec) / 3600, book.Crawls.Count));
        sb.AppendLine(string.Format(inv, "level unknown: {0} stretches, {1:0} h · at the cap: {2} stretches, {3:0} h", all.Count(s => s.Band < 0), all.Where(s => s.Band < 0).Sum(s => s.ActiveSec) / 3600, all.Count(s => s.AtCap), all.Where(s => s.AtCap).Sum(s => s.ActiveSec) / 3600));
        foreach (var metric in new[] { LevelingBook.Metric.Levels, LevelingBook.Metric.Gold, LevelingBook.Metric.Majors })
            foreach (var mode in new[] { LevelingBook.Mode.Best, LevelingBook.Mode.Typical, LevelingBook.Mode.Every })
            {
                var table = book.Table(metric, mode, LevelingBook.Side.Either, null);
                sb.AppendLine().AppendLine($"== {metric} / hour · {mode} · {table.Count} zones");
                foreach (var row in table.OrderBy(r => Array.FindIndex(r.Value, c => c is not null)).ThenByDescending(r => r.Value.First(c => c is not null)!.Rate))
                    sb.AppendLine(row.Key.PadRight(34) + string.Join(" ", row.Value.Select(c => (c is null ? "." : c.Rate.ToString("0.00", inv) + (c.Group ? "G" : "S")).PadLeft(9))));
                sb.AppendLine("best: " + string.Join(" · ", LevelingBook.Best(table).Select((x, i) => LevelingBook.BandText(i) + " " + (x is { } v ? v.Zone : "-"))));
            }
        sb.AppendLine().AppendLine("== trios");
        foreach (var trio in all.Where(s => s.Trio.Length > 0).Select(s => LevelingBook.TrioKey(s.Trio)).Distinct())
            if (book.ClimbOf(trio) is { } c) sb.AppendLine(string.Format(inv, "{0}: climb since {1:yyyy-MM-dd}, {2}, level {3}, token crawls {4}", trio, c.Start, LevelingBook.HoursText(c.TotalSec), c.Level, book.TokenCrawls(c.Start).Count));
        sb.AppendLine().AppendLine("== stretches");
        foreach (var s in all)
            sb.AppendLine(string.Format(inv, "{0:yyyy-MM-dd HH:mm} {1,-30} L{2,-2} {3,7} {4,6:0.00} lv {5,6:0} pp {6,3} maj {7}{8} {9}", s.Start, s.Zone, s.Level, LevelingBook.HoursText(s.ActiveSec), s.Levels, s.Copper / 1000.0, s.Majors, s.Group ? "G" : "S", s.AtCap ? " CAP" : "", s.Trio));
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "eql_leveling.txt"), sb.ToString());
    }

    private static string LevelingStamp(DateTime t) => "[" + t.ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture) + "] ";

    /// <summary>
    /// A stretch of play written as log lines: your /who row, the zone, then a kill a minute — a swing, the
    /// experience line, coin — with dings as the percent runs over, and now and then a Major mote.
    /// </summary>
    private static DateTime LevelingFarm(LevelingBook b, DateTime at, string zone, string trio, int level, int minutes, double pct, bool party = false, int majorEvery = 0, bool enter = true)
    {
        var t = at;
        b.ProcessLine(LevelingStamp(t) + $"[{level} {trio}] Thorrak (Ogre) <The Chosen Alliance> ZONE: somewhere");
        if (enter) b.ProcessLine(LevelingStamp(t) + $"You have entered {zone}.");
        double into = 0;
        for (int i = 0; i < minutes; i++)
        {
            t = t.AddSeconds(60);
            b.ProcessLine(LevelingStamp(t) + "You slash a froglok for 41 points of damage.");
            b.ProcessLine(LevelingStamp(t) + (pct > 0 ? $"You gain {(party ? "party " : "")}experience! ({pct.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)}%)" : "You gain experience!"));
            b.ProcessLine(LevelingStamp(t) + "You receive 2 platinum and 5 gold from the corpse.");
            if (majorEvery > 0 && i % majorEvery == 0) b.ProcessLine(LevelingStamp(t) + "You looted a Mote of Major Potential from a froglok's corpse and stored it in your currency");
            into += pct;
            if (into >= 100) { into -= 100; level++; b.ProcessLine(LevelingStamp(t) + $"You have gained a level! Welcome to level {level}!"); }
        }
        return t;
    }

    /// <summary>The Leveling page's demo: one trio's climb through nine zones, a second trio, three Dungeon Crawls.</summary>
    private static LevelingBook LevelingDemo()
    {
        var b = new LevelingBook(null) { SelfName = "Thorrak" };
        var d = new DateTime(2026, 12, 21, 18, 0, 0);
        const string trio = "SHD/SHM/ENC";
        LevelingFarm(b, d, "The Field of Bone", trio, 3, 60, 6.8);
        LevelingFarm(b, d.AddHours(3), "Blackburrow", trio, 7, 50, 6.0);
        LevelingFarm(b, d.AddDays(1), "The Field of Bone", trio, 12, 60, 3.6);
        LevelingFarm(b, d.AddDays(1).AddHours(3), "Blackburrow", trio, 14, 70, 4.3);
        LevelingFarm(b, d.AddDays(1).AddHours(6), "Lake of Ill Omen", trio, 17, 45, 3.5);
        LevelingFarm(b, d.AddDays(2), "The City of Guk", trio, 18, 40, 2.3);
        LevelingFarm(b, d.AddDays(2).AddHours(2), "Lake of Ill Omen", trio, 22, 120, 2.6);
        LevelingFarm(b, d.AddDays(2).AddHours(6), "The City of Guk", trio, 25, 60, 2.1, party: true);
        LevelingFarm(b, d.AddDays(3), "The Overthere", trio, 27, 60, 1.8);
        LevelingFarm(b, d.AddDays(3).AddHours(3), "The Overthere", trio, 32, 150, 2.0);
        LevelingFarm(b, d.AddDays(3).AddHours(8), "Lake of Ill Omen", trio, 34, 40, 1.0);
        LevelingFarm(b, d.AddDays(4), "The Ruins of Old Guk 2 (Awakened)", trio, 36, 90, 1.6, party: true, majorEvery: 9);
        b.ProcessLine(LevelingStamp(d.AddDays(4).AddMinutes(91)) + "You have completed the Dungeon Crawl and earned reward loot!");
        LevelingFarm(b, d.AddDays(4).AddHours(4), "The Dreadlands", trio, 38, 80, 1.3, majorEvery: 20);
        LevelingFarm(b, d.AddDays(5), "The Overthere", trio, 41, 60, 0.7);
        LevelingFarm(b, d.AddDays(5).AddHours(3), "The Ruins of Old Guk", trio, 41, 70, 1.1, party: true, majorEvery: 7);
        LevelingFarm(b, d.AddDays(5).AddHours(6), "The Dreadlands", trio, 42, 140, 1.5, majorEvery: 14);
        LevelingFarm(b, d.AddDays(6), "Karnor's Castle - Solo", trio, 43, 90, 1.3, party: true, majorEvery: 6);
        b.ProcessLine(LevelingStamp(d.AddDays(6).AddMinutes(91)) + "You have completed the Dungeon Crawl and earned reward loot!");
        LevelingFarm(b, d.AddDays(6).AddHours(4), "Nagafen's Lair", trio, 44, 45, 0.9, majorEvery: 5);
        b.ProcessLine(LevelingStamp(d.AddDays(6).AddHours(4).AddMinutes(46)) + "You have completed the Dungeon Crawl and earned reward loot!");
        // an older trio, at the cap and past 50
        LevelingFarm(b, d.AddDays(-12), "The Dreadlands", "DRU/BRD/WIZ", 52, 80, 0.5);
        LevelingFarm(b, d.AddDays(-11), "Karnor's Castle", "DRU/BRD/WIZ", 52, 100, 0.8, party: true, majorEvery: 8);
        LevelingFarm(b, d.AddDays(-10), "Old Sebilis", "DRU/BRD/WIZ", 53, 60, 0.7, party: true, majorEvery: 4);
        LevelingFarm(b, d.AddDays(-9), "Old Sebilis", "DRU/BRD/WIZ", 55, 60, 0, party: false, majorEvery: 3);
        b.Flush();
        return b;
    }

    /// <summary>Leveling (30 Dec): the log cut into stretches per zone and level range, replay-safe, and the page over them.</summary>
    private static void LevelingChecks(Action<string, bool> Check, Views.ToolsWindow tw)
    {
        var b = new LevelingBook(null) { SelfName = "Thorrak" };
        var d = new DateTime(2026, 12, 1, 18, 0, 0);
        LevelingFarm(b, d, "Lake of Ill Omen", "SHD/SHM/ENC", 29, 90, 2.5);         // dings 30, then 31 → a new range
        b.Flush();
        var st = b.Stretches;
        Check("leveling: an hour and a half in one zone is one stretch per level range — active time, levels, coin (" + string.Join(" | ", st.Select(s => $"{s.Zone} {s.Level} {s.ActiveSec:0}s {s.Levels:0.00}")) + ")",
            st.Count == 2 && st[0].Zone == "Lake of Ill Omen" && st[0].Level == 29 && st[0].Band == 2 && st[1].Level == 31 && st[1].Band == 3
            && Math.Abs(st.Sum(s => s.Levels) - 2.25) < 1e-6 && st.Sum(s => s.ActiveSec) is > 5200 and <= 5400 && st.Sum(s => s.Copper) == 90 * 2500 && st.All(s => s.Trio == "SHD/SHM/ENC" && !s.Group));

        // A replay lands on the same stretches; a second reader does not disturb the first; a visit seen from its middle is replaced by the whole one.
        int before = st.Count;
        var again = b.Replayer();
        LevelingFarm(again, d, "Lake of Ill Omen", "SHD/SHM/ENC", 29, 90, 2.5);
        again.Flush();
        var half = new LevelingBook(null) { SelfName = "Thorrak" };
        half.ProcessLine(LevelingStamp(d.AddDays(1).AddMinutes(30)) + "You slash a rat for 3 points of damage.", "The Overthere"); // the app starts mid-visit: the zone is a hint
        LevelingFarm(half, d.AddDays(1).AddMinutes(30), "The Overthere", "SHD/SHM/ENC", 31, 30, 1.0, enter: false);
        half.Flush();
        int halfCount = half.Stretches.Count; double halfSec = half.Stretches.Sum(s => s.ActiveSec);
        var whole = half.Replayer();
        LevelingFarm(whole, d.AddDays(1), "The Overthere", "SHD/SHM/ENC", 31, 61, 1.0);
        whole.Flush();
        Check("leveling: a replay adds nothing, and a visit first seen from its middle is replaced by the whole visit (" + before + "/" + b.Stretches.Count + " · " + halfCount + " " + halfSec.ToString("0") + "s → " + half.Stretches.Count + " " + half.Stretches.Sum(s => s.ActiveSec).ToString("0") + "s)",
            b.Stretches.Count == before && halfCount == 1 && half.Stretches.Count == 1 && half.Stretches[0].ActiveSec > halfSec + 1500 && half.Stretches[0].Zone == "The Overthere");

        // Levels are statements: a ding that does not follow the believed level relabels the stretch; the cap counts for coin, not for levels.
        var sw = new LevelingBook(null) { SelfName = "Thorrak" };
        LevelingFarm(sw, d, "The Overthere", "SHD/SHM/ENC", 44, 20, 1.0);
        sw.ProcessLine(LevelingStamp(d.AddMinutes(40)) + "You have entered Blackburrow.");
        for (int i = 0; i < 20; i++)
        {
            sw.ProcessLine(LevelingStamp(d.AddMinutes(41 + i)) + "You slash a gnoll for 9 points of damage.");
            sw.ProcessLine(LevelingStamp(d.AddMinutes(41 + i)) + "You gain experience! (5.000%)");
        }
        sw.ProcessLine(LevelingStamp(d.AddMinutes(61)) + "You have gained a level! Welcome to level 13!");
        LevelingFarm(sw, d.AddDays(10), "Old Sebilis", "SHD/SHM/ENC", 55, 30, 0);
        sw.Flush();
        var bb = sw.Stretches.First(s => s.Zone == "Blackburrow"); var cap = sw.Stretches.First(s => s.Zone == "Old Sebilis");
        var capLevels = sw.Table(LevelingBook.Metric.Levels, LevelingBook.Mode.Best, LevelingBook.Side.Either, null);
        var capGold = sw.Table(LevelingBook.Metric.Gold, LevelingBook.Mode.Best, LevelingBook.Side.Either, null);
        Check("leveling: a ding to 13 says the stretch was level 12 whatever the last /who said; play at the cap counts for gold, never for levels per hour",
            bb.Level == 12 && bb.Band == 1 && cap.AtCap && !capLevels.ContainsKey("Old Sebilis") && capGold.ContainsKey("Old Sebilis") && Math.Abs(capGold["Old Sebilis"][5]!.Rate - 150) < 6);

        // A stale /who (another loadout was on) is corrected by the cap: the sitting's stretches are walked back from 50.
        var stale = new LevelingBook(null) { SelfName = "Thorrak" };
        var sd = new DateTime(2026, 8, 18, 20, 0, 0);
        stale.ProcessLine(LevelingStamp(sd) + "[16 SHD/SHM/NEC] Thorrak (Ogre) <The Chosen Alliance> ZONE: somewhere");
        stale.ProcessLine(LevelingStamp(sd) + "You have entered The Plane of Hate - Solo.");
        for (int i = 1; i <= 30; i++) { stale.ProcessLine(LevelingStamp(sd.AddMinutes(i)) + "You slash a rat for 3 points of damage."); stale.ProcessLine(LevelingStamp(sd.AddMinutes(i)) + "You gain experience! (2.000%)"); }
        stale.ProcessLine(LevelingStamp(sd.AddMinutes(31)) + "You have entered The Oasis of Marr.");
        stale.ProcessLine(LevelingStamp(sd.AddMinutes(32)) + "You have entered The Plane of Hate - Solo 1 (Awakened).");
        for (int i = 33; i <= 60; i++) { stale.ProcessLine(LevelingStamp(sd.AddMinutes(i)) + "You slash a rat for 3 points of damage."); stale.ProcessLine(LevelingStamp(sd.AddMinutes(i)) + (i < 55 ? "You gain experience! (2.500%)" : "You gain experience!")); }
        stale.Flush();
        Check("leveling: experience without a percent is the cap — a stale level from another loadout is walked back from 50 over the sitting (" + string.Join(" | ", stale.Stretches.Select(x => x.Zone + " " + x.Level + (x.AtCap ? " cap" : ""))) + ")",
            stale.Stretches.Count == 2 && stale.Stretches.All(x => x.Zone == "The Plane of Hate" && x.Level is 49 or 50) && stale.Stretches[0].Level == 49
            && LevelingBook.CapAt(new DateTime(2026, 12, 7)) == 50 && LevelingBook.CapAt(new DateTime(2026, 12, 8)) == 55);

        var demo = LevelingDemo();
        var levels = demo.Table(LevelingBook.Metric.Levels, LevelingBook.Mode.Best, LevelingBook.Side.Either, null);
        var best = LevelingBook.Best(levels);
        var solo = LevelingBook.Best(demo.Table(LevelingBook.Metric.Levels, LevelingBook.Mode.Best, LevelingBook.Side.Solo, null));
        var every = demo.Table(LevelingBook.Metric.Levels, LevelingBook.Mode.Every, LevelingBook.Side.Either, null);
        Check("leveling: the table folds instances onto their zone, marks group visits, and names the best zone of each level range (" + string.Join(" · ", best.Select(x => x is { } v ? v.Zone + " " + v.Cell.Rate.ToString("0.0") + (v.Cell.Group ? "G" : "S") : "-")) + ")",
            levels.ContainsKey("The Ruins of Old Guk") && !levels.Keys.Any(k => k.Contains("Awakened") || k.Contains("Solo")) && levels.ContainsKey("Karnor's Castle")
            && best[0]!.Value.Zone == "The Field of Bone" && best[1]!.Value.Zone == "Blackburrow" && best[2]!.Value.Zone == "Lake of Ill Omen" && best[3]!.Value.Zone == "The Overthere"
            && best[4]!.Value.Zone == "The Dreadlands" && !best[4]!.Value.Cell.Group && best[5]!.Value.Zone == "Karnor's Castle" && best[5]!.Value.Cell.Group
            && solo[5]!.Value.Zone == "The Dreadlands" && levels["The Ruins of Old Guk"][3]!.Group
            && every["Lake of Ill Omen"][1]!.Rate <= levels["Lake of Ill Omen"][1]!.Rate + 1e-9
            && LevelingBook.LevelsLeft(4, 44) == 7 && LevelingBook.LevelsLeft(5, 0) == 4 && LevelingBook.LevelsLeft(5, 55) == 0);

        var climb = demo.ClimbOf("ENC/SHD/SHM");
        var crawls = demo.TokenCrawls(climb?.Start ?? DateTime.MaxValue);
        Check("leveling: the trio's climb adds its active time per level range, and Dungeon Crawls count once per zone toward the token (" + (climb is null ? "none" : LevelingBook.HoursText(climb.TotalSec)) + " · " + string.Join(",", crawls.Select(c => c.Zone)) + ")",
            climb is not null && climb.Start == new DateTime(2026, 12, 21, 18, 1, 0) && climb.BandSec[0] > 3000 && climb.BandSec[5] == 0 && climb.TotalSec > 20 * 3600
            && crawls.Select(c => c.Zone).SequenceEqual(new[] { "The Ruins of Old Guk", "Karnor's Castle", "Nagafen's Lair" })
            && demo.ClimbOf("WAR/CLR/ROG") is null && LevelingBook.HoursText(6 * 3600 + 40 * 60) == "6 h 40" && LevelingBook.HoursText(1500) == "25 min");

        tw.ShowPage("level");
        var lv = tw.LevelingForTest!;
        var zones = lv.ZonesForTest.ToList(); var route = lv.RouteForTest.ToList();
        lv.PickForTest(LevelingBook.Metric.Majors, LevelingBook.Mode.Every, LevelingBook.Side.Either);
        var majorRoute = lv.RouteForTest.ToList();
        bool none = demo.Table(LevelingBook.Metric.Levels, LevelingBook.Mode.Best, LevelingBook.Side.Either, new DateTime(2027, 6, 1)).Count == 0;
        lv.PickForTest(LevelingBook.Metric.Levels, LevelingBook.Mode.Best, LevelingBook.Side.Either);
        Check("leveling: the page lists the zones, the route with hours to go from your level, the token and the climb (" + zones.Count + " zones · " + string.Join(" / ", route) + " · " + lv.TokenForTest + " · " + lv.ClimbForTest + ")",
            zones.Count >= 9 && zones[0] == "The Field of Bone" && route.Count == 6 && route[4].StartsWith("41–50 The Dreadlands", StringComparison.Ordinal) && route[4].Contains(" h ", StringComparison.Ordinal)
            && !route[0].Contains(" h ", StringComparison.Ordinal) && route[5].StartsWith("51–55 Karnor's Castle", StringComparison.Ordinal)
            && lv.TokenForTest.StartsWith("3/5 ", StringComparison.Ordinal) && lv.ClimbForTest.StartsWith("SHD/SHM/ENC ", StringComparison.Ordinal) && lv.ClimbForTest.Contains("41–50", StringComparison.Ordinal)
            && majorRoute[5].StartsWith("51–55 Old Sebilis", StringComparison.Ordinal) && none && lv.MessageForTest == "");
        tw.ShowPage("home");
    }

    /// <summary>The Tools window (29 Sep): every page builds, the home says something per tool.</summary>
    /// <summary>The travel guide: the graph read off the game's maps, the ports, the routes, the page that follows you.</summary>
    private static void TravelChecks(Action<string, bool> Check, Views.ToolsWindow tw)
    {
        var g = new TravelGuide();
        Check("travel: the graph has every classic and Kunark zone, and the log's instance names fold onto them (" + g.Zones.Count + " zones, " + g.Links.Count + " links, " + g.Ports.Count + " ports)",
            g.Zones.Count >= 100 && g.Links.Count >= 240 && g.Ports.Count >= 20
            && g.ZoneOf("The Ruins of Old Guk 3 (Fused)")?.Id == "gukbottom" && g.ZoneOf("Veeshan's Peak - Solo")?.Id == "veeshan"
            && g.ZoneOf("The Ruins of Sebilis - Solo 2 (Adaptive)")?.Id == "sebilis" && g.ZoneOf("Tomar's Terrorfields")?.Id == "firiona" && g.ZoneOf("an area where Bind Affinity is allowed") is null);
        Check("travel: the search finds a zone by its name, a word of it, or what players call it",
            g.Search("guk").Take(2).Select(z => z.Id).OrderBy(x => x).SequenceEqual(new[] { "gukbottom", "guktop" })
            && g.Search("KC").FirstOrDefault()?.Id == "karnor" && g.Search("sol b").FirstOrDefault()?.Id == "soldungb"
            && g.Search("lower guk").FirstOrDefault()?.Id == "gukbottom" && g.Search("firiona").FirstOrDefault()?.Id == "firiona" && g.Search("zzz").Count == 0);

        TravelGuide.Zone Z(string id) => g.ById(id)!;
        var walk = g.Plan(Z("innothule"), Z("gukbottom"), new TravelGuide.Options());
        Check("travel: Innothule Swamp to Lower Guk is two zone lines, each with its /way (" + (walk.Count > 0 ? string.Join(" > ", walk[0].Steps.Select(s => s.To.Id + " " + s.Way)) : "none") + ")",
            walk.Count == 1 && walk[0].Steps.Select(s => s.To.Id).SequenceEqual(new[] { "guktop", "gukbottom" })
            && walk[0].Steps.All(s => s.Kind == "walk" && s.Way is { } w && w.StartsWith("/way ", StringComparison.Ordinal)) && walk[0].Seconds is > 30 and < 1200);

        var dru = new TravelGuide.Options { Classes = new[] { "DRU", "BRD", "WIZ" }, Level = 50 };
        var ported = g.Plan(Z("lakeofillomen"), Z("gukbottom"), dru);
        var noPorts = ported.FirstOrDefault(r => r.Ports == 0);
        Check("travel: a druid ports to The Feerrott first; the walk from Kunark is listed too, by translocator (" + (ported.Count > 0 ? ported[0].Title + " " + TravelGuide.TimeText(ported[0].Seconds) : "none") + " / " + (noPorts is null ? "none" : noPorts.Hops + " hops, " + noPorts.Docks + " docks") + ")",
            ported.Count >= 2 && ported[0].Steps[0].Kind == "port" && ported[0].Steps[0].To.Id == "feerrott" && ported[0].Steps[0].How.Contains("Ring of Feerrott · DRU 22", StringComparison.Ordinal)
            && ported[0].Steps.Skip(1).Select(s => s.To.Id).SequenceEqual(new[] { "innothule", "guktop", "gukbottom" })
            && noPorts is not null && noPorts.Docks >= 1 && noPorts.Seconds > ported[0].Seconds && noPorts.Title == "No ports"
            && ported.Select(r => r.Seconds).SequenceEqual(ported.Select(r => r.Seconds).OrderBy(x => x)));
        Check("travel: a port above your level is not yours, and with no port class there is only the walk",
            g.PortsFor(new[] { "DRU" }, 16).All(p => p.Level <= 16) && g.PortsFor(new[] { "DRU" }, 16).Count is > 0 and < 6
            && g.Plan(Z("lakeofillomen"), Z("gukbottom"), new TravelGuide.Options { Classes = new[] { "SHD", "SHM", "ENC" }, Level = 50 }).All(r => r.Ports == 0));

        // A levelled druid's ports are cast in every combo (owner, 30 Dec): /who teaches the class at its highest level.
        var lm = TravelGuide.Memory.Load(null);
        bool l1 = lm.Learn(new[] { "DRU", "BRD", "WIZ" }, 30), l2 = lm.Learn(new[] { "DRU", "BRD", "WIZ" }, 24), l3 = lm.Learn(new[] { "SHD", "SHM", "ENC" }, 55);
        var asKnight = g.Plan(Z("lakeofillomen"), Z("gukbottom"), new TravelGuide.Options { Classes = new[] { "SHD", "SHM", "ENC" }, Level = 55, Leveled = lm.Leveled });
        Check("travel: a class you levelled keeps its ports in another combo, up to the level it reached (" + (asKnight.Count > 0 ? asKnight[0].Title : "none") + ")",
            l1 && !l2 && l3 && lm.Leveled["DRU"] == 30 && lm.Leveled["wiz"] == 30
            && asKnight.Count >= 2 && asKnight[0].Steps[0].Kind == "port" && asKnight[0].Steps[0].To.Id == "feerrott"
            && g.PortsFor(new[] { "SHD" }, 55, lm.Leveled).All(p => p.Level <= 30) && g.PortsFor(new[] { "SHD" }, 55, lm.Leveled).Count > 0
            && g.PortsFor(new[] { "SHD" }, 55, new Dictionary<string, int> { ["DRU"] = TravelGuide.Memory.ByHand }).Count >= g.PortsFor(new[] { "DRU" }, 0).Count);
        Check("travel: without translocators and ports there is no way off Kunark — and with them Freeport reaches Karnor's Castle over Timorous Deep",
            g.Plan(Z("lakeofillomen"), Z("gukbottom"), new TravelGuide.Options { UseDocks = false }).Count == 0
            && g.Plan(Z("freporte"), Z("karnor"), new TravelGuide.Options()) is [{ } kc] && kc.Steps.Any(s => s.To.Id == "timorous") && kc.Steps.Count(s => s.Kind == "dock") >= 2
            && kc.Steps[^1].To.Id == "karnor");
        var out1 = g.Plan(Z("skyfire"), Z("freporte"), new TravelGuide.Options());
        var fire = g.Plan(Z("timorous"), Z("halas"), new TravelGuide.Options());
        Check("travel: a raid zone is never a shortcut, a firepot is one way out of Timorous Deep",
            out1.Count == 1 && out1[0].Steps.All(s => s.To.Id != "veeshan")
            && fire.Count == 1 && fire[0].Steps is [{ Kind: "portal", To.Id: "halas" }] && fire[0].Steps[0].How.Contains("firepot", StringComparison.Ordinal)
            && g.Plan(Z("halas"), Z("timorous"), new TravelGuide.Options())[0].Hops > 3);
        var quick = g.Plan(Z("qeynos"), Z("soldungb"), new TravelGuide.Options())[0];
        var few = g.Plan(Z("qeynos"), Z("soldungb"), new TravelGuide.Options { Quickest = false })[0];
        var gate = g.Plan(Z("lakeofillomen"), Z("freportw"), new TravelGuide.Options { GateZone = "freporte" });
        Check("travel: fewest zones never takes more crossings than quickest, and Gate is a jump to your bind zone (" + quick.Hops + "/" + few.Hops + ")",
            few.Hops <= quick.Hops && quick.Seconds <= few.Seconds + 0.5
            && gate[0].Steps[0] is { Kind: "gate", To.Id: "freporte" } && gate[0].Steps.Count == 2 && gate[0].Title == "Gate to East Freeport");
        Check("travel: times read as minutes, short ones as seconds",
            TravelGuide.TimeText(480) == "≈ 8 min" && TravelGuide.TimeText(38) == "≈ 40 s" && TravelGuide.TimeText(70) == "≈ 1 min");

        var mem = new TravelGuide.Memory();
        bool b1 = mem.ProcessLine("[Mon Dec 14 22:19:51 2026] Bind Point: East Freeport", "Paineel");
        bool b2 = mem.ProcessLine("[Mon Dec 14 22:19:52 2026] Bind Point: East Freeport", "Paineel");
        bool b3 = mem.ProcessLine("[Mon Dec 14 22:25:00 2026] You feel yourself bind to the area.", "Paineel");
        mem.Visit("karnor"); mem.Visit("gukbottom"); mem.Visit("karnor");
        Check("travel: the log names your bind point, and the last destinations are remembered once each, newest first",
            b1 && !b2 && b3 && mem.BindZone == "Paineel" && mem.Recent.SequenceEqual(new[] { "karnor", "gukbottom" }));

        // The page: it follows the log — a step done, then the destination.
        tw.ShowPage("travel");
        var tv = tw.TravelForTest!;
        string at = "Innothule Swamp";
        tv.DemoForTest(() => at, "DRU/BRD/WIZ", 50);
        string empty = tv.MessageForTest;
        tv.GoForTest("lower guk");
        int steps0 = tv.RouteForTest?.Steps.Count ?? -1;
        at = "The City of Guk"; tv.FollowForTest();
        int walked1 = tv.WalkedForTest, steps1 = tv.RouteForTest?.Steps.Count ?? -1;
        at = "The Ruins of Old Guk 1 (Awakened)"; tv.FollowForTest();
        string there = tv.MessageForTest; int walked2 = tv.WalkedForTest;
        at = "East Commonlands"; tv.FollowForTest();
        Check("travel: the page asks where to, then ticks the steps off as you zone and says when you are there; off the route it starts over (" + steps0 + "/" + walked1 + "/" + steps1 + "/" + there + "/" + tv.WalkedForTest + ")",
            empty == "Where to?" && steps0 == 2 && walked1 == 1 && steps1 == 1 && there == "You are there" && walked2 == 2
            && tv.WalkedForTest == 0 && tv.RouteForTest is { } back && back.Steps[^1].To.Id == "gukbottom" && tv.OtherWaysForTest.Count >= 2);
        // The search box: typing opens the list under it, Enter takes the first, an emptied box clears the route.
        at = "East Freeport"; tv.FollowForTest();
        var typed = tv.TypeToForTest("karn");
        tv.EnterToForTest();
        var picked = tv.RouteForTest;
        var cleared = tv.TypeToForTest("");
        Check("travel: typing in TO opens the matches, Enter plans the first, emptying the box clears it (" + typed.Open + " " + string.Join(",", typed.Names) + ")",
            typed.Open && typed.Names.Count >= 1 && typed.Names[0] == "Karnor's Castle" && picked is not null && picked.Steps[^1].To.Id == "karnor"
            && !cleared.Open && tv.RouteForTest is null && tv.MessageForTest == "Where to?");
        // Outside the combo a port class is a chip: ticked by hand, its ports count.
        tv.DemoForTest(() => at, "SHD/SHM/ENC", 55);
        var none = tv.PortClassesForTest;
        tv.TickLeveledForTest("DRU"); tv.GoForTest("lower guk");
        var ticked = tv.PortClassesForTest; bool byPort = tv.RouteForTest is { Ports: > 0 } || tv.OtherWaysForTest.Any(t => t.Contains("DRU", StringComparison.Ordinal));
        tv.TickLeveledForTest("DRU");
        Check("travel: a shadow knight ticks DRU as levelled and gets the druid's ports; a second click takes them back",
            none.Count == 0 && ticked.SequenceEqual(new[] { "DRU" }) && byPort && tv.PortClassesForTest.Count == 0);
        tv.DemoForTest(() => at, "DRU/BRD/WIZ", 50);
        tv.GoForTest("lower guk");
        at = "The Permafrost Caverns - Solo"; tv.FollowForTest();
        Check("travel: in a raid instance the page asks for a start instead of guessing", tv.MessageForTest == "Where from?" && tv.RouteForTest is null);
        tw.ShowPage("home");
    }

    private static void ToolsChecks(Action<string, bool> Check)
    {
        var tw = ToolsDemo(out var shown);
        tw.Left = -9000; tw.Top = -9000; tw.ShowActivated = false; tw.ShowInTaskbar = false;
        tw.Show();
        TravelChecks(Check, tw);
        LevelingChecks(Check, tw);
        tw.ShowPage("home");
        Check("tools: home opens first, with a live line for each of the thirteen tools (" + tw.HomeLines.Count + ")",
            tw.PageShown == "home" && tw.HomeLines.Count == 13
            && tw.HomeLines[11] == "Levels 41–50: The Dreadlands is your fastest, 0.9 levels an hour" && tw.HomeLines.All(l => l.Length > 0)
            && tw.HomeLines[10] == "Your zone is not read yet · no ports in your combo"
            && tw.HomeLines[0].StartsWith("Best per mana at 41–50", StringComparison.Ordinal)
            && tw.HomeLines[3].StartsWith("Wrist is the fullest: 5 items, 3 your combo can wear", StringComparison.Ordinal)
            && tw.HomeLines[4].StartsWith("2 moves would socket 3 of 4 needs", StringComparison.Ordinal)
            && tw.HomeLines[5].Contains("★ High Elf", StringComparison.Ordinal)
            && tw.HomeLines[6] == "2 of 48 runs done · next: OGR · SHD / SHM / ENC at +20% XP"
            && tw.HomeLines[7].Contains("focus families worn at their best", StringComparison.Ordinal)
            && tw.HomeLines[8] == "3 charms on 2 mobs · last: a wan ghoul knight (Beguile)"
            && tw.HomeLines[9].Contains("sphinx", StringComparison.Ordinal)
            // Statistics sits last on the rail and the home grid (4 Oct).
            && tw.HomeLines[12].StartsWith("30 kills · 93 casts", StringComparison.Ordinal) && tw.HomeLines[12].Contains("most killed: a zol ghoul knight", StringComparison.Ordinal)
            && Views.ToolsWindow.Pages[^1].Id == "stats" && tw.HasPinForTest);
        // Focus effects and Charmed pets (3 Oct): the Character window's audit board hosted on its own, the charm ledger as a page.
        tw.ShowPage("charms");
        Check("tools: Charmed pets lists the ledger's mobs (moved from the Character window)", tw.CharmsForTest is { RowCount: 2 } && tw.PageShown == "charms");
        tw.ShowPage("fx");
        tw.UpdateLayout();
        Check("tools: Focus effects hosts the audit board on the demo dump — rows on the board, no header, no tab row",
            tw.FocusEffectsForTest is { } fxp && fxp.FocusRowsForTest > 0 && fxp.HeaderRow.Visibility == Visibility.Collapsed && fxp.TabPanel.Visibility == Visibility.Collapsed);

        // Statistics (1 Oct): counted per day, deduped per minute, folded zones, the ranges.
        {
            string sp2 = Path.Combine(Path.GetTempPath(), "eql_selftest_stats2.json");
            try { File.Delete(sp2); } catch { /* fresh */ }
            var st2 = new Statistics(sp2) { SelfName = "Thorrak" };
            var demo = StatsDemoLines();
            foreach (var l in demo) st2.ProcessLine(l);
            var all = st2.Summarize(null);
            Check("stats: three days of play — 30 kills, 93 casts, 18 loot (kept + currency), 3 deaths, 3 dings, the zone folded, Dread credited to a groupmate",
                all.DaysWithPlay == 3 && all.Kills == 30 && all.Casts == 93 && all.Loot == 18 && all.Deaths == 3 && all.Dings == 3
                && all.TopKills[0].Name == "a zol ghoul knight" && all.TopKills[0].Note == "The Ruins of Old Guk" && all.TopZones[0].Name == "The Ruins of Old Guk" && all.TopLoot[0].Name == "Undead Froglok Tongue" && all.TopLoot[0].N == 12
                && all.AllKills.GetValueOrDefault("Dread") == 3 && all.Resisted == 9 && all.Hails == 3 && all.TopSkills[0].Name == "Specialize Alteration"
                && all.BigHit is { Value: 900, What: "Lifedraw III", Target: "Dread" } && all.Crits == 12 && all.Hits == 183);
            foreach (var l in demo) st2.ProcessLine(l); // the same lines again: a reparse, a merged copy
            var again = st2.Summarize(null);
            Check("stats: the same lines fed again count nothing twice (the minute bitmap)", again.Kills == 30 && again.Casts == 93 && again.Deaths == 3);
            st2.Save();
            var reloaded = new Statistics(sp2) { SelfName = "Thorrak" };
            foreach (var l in demo) reloaded.ProcessLine(l);
            Check("stats: after a reload the bitmap still holds — a catch-up of known minutes adds nothing", reloaded.Summarize(null).Kills == 30 && reloaded.Days.Count == 3);
            Check("stats: the ranges — 7 days holds two of the three days, today one, 30 days all",
                st2.Summarize(DateTime.Today.AddDays(-6)).DaysWithPlay == 2 && st2.Summarize(DateTime.Today).DaysWithPlay == 1 && st2.Summarize(DateTime.Today.AddDays(-29)).DaysWithPlay == 3
                && Statistics.FoldZone("The Ruins of Old Guk 1 (Awakened)") == "The Ruins of Old Guk" && Statistics.FoldZone("Befallen 3 (Fused)") == "Befallen" && Statistics.FoldZone("The Plane of Fear") == "The Plane of Fear");
            tw.ShowPage("stats");
            var sv = tw.StatsForTest!;
            Check("stats: the page paints six tiles and ten cards, with Dread under raid targets",
                sv.TileLines.Count == 6 && sv.CardCountForTest == 10 && sv.TileLines[1].StartsWith("KILLS: 30", StringComparison.Ordinal) && sv.SummaryForTest!.AllKills.ContainsKey("Dread"));
        }

        // The slot finder (30 Sep): Wrist, worn + bank, three combos' worth of bracers.
        tw.ShowPage("slots");
        var sf = tw.SlotsForTest!;
        Check("slot finder: Wrist remembered; 3 wearable by SHD/SHM/ENC (2 worn + the Manacle), 2 for other classes folded away; socketed exaltations stay out",
            sf.SlotShown == "WRIST" && sf.GroupCountsForTest[SlotFinder.Fit.You] == 3 && sf.GroupCountsForTest[SlotFinder.Fit.Neither] == 2
            && !sf.RowNamesForTest.Any(n => n.Contains("Serpentine")) && sf.RowNamesForTest.Count == 3);
        sf.YouPickerForTest.ClickForTest("DRU"); // SHD/SHM/ENC + DRU → SHM/ENC/DRU: the druid bracelet joins your side
        Check("slot finder: a pick in the picker redraws the board and is remembered for the days /who hasn't said",
            sf.YouPickerForTest.Combo.SequenceEqual(new[] { "SHM", "ENC", "DRU" }) && sf.GroupCountsForTest[SlotFinder.Fit.You] == 4
            && new ToolPrefs(Path.Combine(Path.GetTempPath(), "eql_selftest_tools_prefs.json")).Get("you:demo_paineel") == "SHM/ENC/DRU");
        // Two +0 copies (2 Oct): no +N pill, and the "2 copies" note still has a place to sit.
        {
            string T = ((char)9).ToString(), NL = ((char)13).ToString() + (char)10; // no escapes: the heredoc ate them once
            string twoDump = string.Join(NL, new[] { "Location" + T + "Name" + T + "ID" + T + "Count" + T + "Slots", "Bank1" + T + "Serpentine Bracer" + T + "6" + T + "1" + T + "10", "Bank2" + T + "Serpentine Bracer" + T + "6" + T + "1" + T + "10", "Held" + T + "Empty" + T + "0" + T + "0" + T + "0" });
            var sv2 = new Views.SlotFinderView();
            sv2.Init(new ItemStats(), null, "two");
            string err = "";
            try { sv2.Update(InventoryStore.CarryAll(InventoryStore.Parse(twoDump)).Rows, "SHD/SHM/ENC", "now"); } catch (Exception ex) { err = ex.Message; }
            Check("slot finder: two +0 copies of one item draw as one row with a copies note, no pill, no crash",
                err.Length == 0 && sv2.RowNamesForTest.Count == 1 && sv2.GroupCountsForTest[SlotFinder.Fit.You] == 2);
        }
        // Storage (1 Oct): the key ring's Equipment rows are items you hold — the BiS finder searches them like the slot finder does.
        var bisAll = BisFinder.Build(InventoryStore.CarryAll(InventoryStore.Parse(ToolsDemoDump())).Rows, new ItemStats(), new[] { "SHD", "SHM", "ENC" }, new[] { "AC", "STA", "INT" });
        {
            // The demo's Talisman worn in Any Slot scores nothing under AC/STA/INT (regen only): both Any picks are upgrades over it.
            var anyDemo = bisAll.Slots.First(s => s.Key == BisFinder.AnyKey);
            Check("bis: on the demo dump the Any board shows the Talisman worn there and two better leftovers as upgrades",
                anyDemo.Ranked.Any(c => c.Worn && c.BaseName.StartsWith("Talisman")) && anyDemo.Picks.Count() == 2 && anyDemo.Upgrades.Count() == 2
                && !anyDemo.Ranked.Any(c => c.Rec.Slot.Contains("PRIMARY") || c.Rec.Slot.Contains("SECONDARY")));
        }
        Check("bis: an item in the key ring's Storage is a candidate (Boots of the Long Road +1 under Feet, lane storage), placed by its spot in the list",
            bisAll.Slots.First(s => s.Key == "FEET").Ranked.Concat(bisAll.Slots.First(s => s.Key == "FEET").Foreign).Any(c => c.Name.StartsWith("Boots of the Long Road") && c.Lane == "storage" && c.Location == "#1")
            && SlotFinder.PrettyLocation("#1", "storage") == "Storage · #1");
        // The hyphen (1 Oct): the game's "Cazic-Thule" finds the wiki's "Cazic Thule" page, and the Fear gauntlets stand under Hands.
        var allSlots = SlotFinder.Build(InventoryStore.CarryAll(InventoryStore.Parse(ToolsDemoDump())).Rows, new ItemStats());
        Check("slot finder: a hyphen in the dump's name finds the wiki's hyphen-less page — Slime Blood of Cazic-Thule stands worn under Hands",
            new ItemStats().Lookup("Slime Blood of Cazic-Thule +7") is { Slot: "HANDS", Ac: 16 }
            && allSlots.First(s => s.Key == "HANDS").Items.Any(i => i.Name.StartsWith("Slime Blood") && i.WornIn("HANDS")));
        var wristItems = SlotFinder.Build(tw.SlotsForTest is not null ? InventoryStore.CarryAll(InventoryStore.Parse(ToolsDemoDump())).Rows : new(), new ItemStats()).First(s => s.Key == "WRIST").Items;
        Check("slot finder: the worn bracer reads worn in Wrist, the bank one reads 'Bank 1', the tally of the rest names WAR",
            wristItems.First(i => i.Name.StartsWith("Pristine")).WornIn("WRIST") && !wristItems.First(i => i.Name.StartsWith("Insidious")).Worn
            && SlotFinder.PrettyLocation("Bank1", "bank") == "Bank 1" && SlotFinder.PrettyLocation("SharedBank1-Slot3", "bank") == "Shared bank 1 · slot 3"
            && SlotFinder.PrettyLocation("General 8-Slot6", "bags") == "Bag 8 · slot 6"
            && SlotFinder.Tally(wristItems.Where(i => SlotFinder.FitOf(i, new[] { "SHD", "SHM", "ENC" }, new[] { "DRU", "BRD", "WIZ" }) == SlotFinder.Fit.Neither)) is [("WAR", 1)]);

        // The focus planner (30 Sep): the exact plan on the demo dump.
        tw.ShowPage("focus");
        var fp = tw.FocusForTest!;
        fp.OpenWantsForTest(); // the marks fold to a line by default; the checks below read the open rows too
        var plan = fp.PlanForTest!;
        string PlanIn(string sock) => plan.Sockets.First(p => p.Socket.Label == sock).Plan?.Name ?? "";
        Check("focus: 12 open sockets; Face keeps Improved Damage II over Emissary Mask's decayed Healing I; Secondary keeps Mana Preservation II; Shoulders and Feet get filled — 2 moves",
            plan.Exact && plan.Sockets.Count(p => !p.Socket.Fixed) == 12 && plan.Moves == 2
            && PlanIn("Face").StartsWith("Polished Mithril Mask") && PlanIn("Secondary").StartsWith("Nisch Mas Ilkvel")
            && PlanIn("Shoulders").StartsWith("Gilded Cloth") && PlanIn("Feet").StartsWith("Golden Efreeti Boots")
            && PlanIn("Primary") == "");
        // The class rule (2 Oct): the Green Silken Drape (NEC WIZ MAG ENC) fits the Chest slot, but inside the
        // Pristine Studded Leather Tunic (no caster but SHM) the tunic would be for nobody — so Chest stays empty.
        Check("focus: an exaltation whose classes don't overlap the item's for your combo is never planned — Chest stays empty, and the pair is named",
            PlanIn("Chest") == "" && plan.ClassBlocked.Any(b => b.E.Name.StartsWith("Green Silken Drape") && b.S.Label == "Chest" && b.Left == "")
            && !plan.ClassBlocked.Any(b => b.S.Label == "Shoulders"));
        Check("focus: the move reads as a sentence — what to take out, where it is, what it goes into",
            FocusPlanner.MoveText(plan.Sockets.First(p => p.Socket.Label == "Shoulders")) == "Pull the Gilded Cloth exaltation out of Gilded Cloth +3 (Bank 4) and socket it into Pauldrons of Power +1 (Shoulders)."
            && FocusPlanner.MoveText(plan.Sockets.First(p => p.Socket.Label == "Feet")) == "Take the Golden Efreeti Boots exaltation from the key ring and socket it into Lustrous Russet Boots +1 (Feet).");
        Check("focus: the head's Mana Preservation I is shadowed by the II in Secondary; Improved Healing (a Need) goes without and Face is the conflict; Spell Haste II is worth hunting",
            fp.MoveLinesForTest.Any(l => l.StartsWith("Head: shadowed by Mana Preservation II in Secondary", StringComparison.Ordinal))
            && plan.NeedsPlaced == 3 && plan.Needs == 4 && plan.Conflicts.Any(c => c.Socket.Label == "Face" && c.Wanting.Any(e => e.Family.Name == "Improved Healing"))
            && plan.Hunts.Any(h => h.Tier.Effect == "Spell Haste II") && plan.Hunts.Any(h => h.Tier.Effect == "Improved Damage III" && h.OpenSocket.Length == 0)
            // Every carrier the combo can wear, not the table's first three (29 Dec): Kunark's, at the end of their tiers, are in.
            && plan.Hunts.Count(h => h.Tier.Effect == "Spell Haste II") > 3 && plan.Hunts.Any(h => h.Item == "Mask of Efficiency") && plan.Hunts.Any(h => h.Item == "Thurible of Efficacy")
            && !plan.Families.First(f => f.Family.Name == "String Resonance").Shown);
        // An Any Slot item takes only its OWN slot's exaltations (2 Oct, the game's refusal): the
        // Talisman (Neck) in Any slot takes the Elven Charm Necklace, never the Face-only Emissary Mask.
        fp.SetWantForTest("Extended Range", FocusPlanner.Want.Need);
        var anyPlan = fp.PlanForTest!;
        var anySock = anyPlan.Sockets.First(p => p.Socket.Label == "Any slot");
        Check("focus: a Neck item worn in Any Slot takes a Neck exaltation and nothing else",
            anySock.Socket.Accepts.SequenceEqual(new[] { "NECK" }) && anySock.Plan is { } ap && ap.Name.StartsWith("Elven Charm Necklace")
            && !anyPlan.Sockets.Any(p => p.Socket.Label == "Any slot" && p.Plan?.Name.StartsWith("Emissary") == true));
        fp.SetWantForTest("Extended Range", FocusPlanner.Want.Off);
        fp.SetComboForTest("DRU", "BRD", "WIZ");
        var wi = fp.PlanForTest!;
        Check("focus: with a bard, String Resonance shows (Nice by default) and Mana Preservation II still holds Secondary",
            wi.Families.First(f => f.Family.Name == "String Resonance").Shown && wi.Families.First(f => f.Family.Name == "String Resonance").Want == FocusPlanner.Want.Nice
            && wi.Sockets.First(p => p.Socket.Label == "Secondary").Plan!.Name.StartsWith("Nisch"));
        fp.SetWantForTest("String Resonance", FocusPlanner.Want.Need);
        var wi2 = fp.PlanForTest!;
        Check("focus: two Needs that both fit Secondary — Mana Preservation stays, and the lute finds the other Secondary-capable item, the 1H in Primary",
            wi2.Sockets.First(p => p.Socket.Label == "Secondary").Plan!.Name.StartsWith("Nisch")
            && wi2.Sockets.First(p => p.Socket.Label == "Primary").Plan!.Name.StartsWith("Kelin") && wi2.Moves == 3);
        fp.SetWantForTest("Mana Preservation", FocusPlanner.Want.Nice);
        var wi3 = fp.PlanForTest!;
        Check("focus: Mana Preservation marked Nice still keeps Secondary (nothing else wants it); the SHD-only sallet is foreign to DRU/BRD/WIZ, so the head stays empty",
            wi3.Sockets.First(p => p.Socket.Label == "Secondary").Plan!.Name.StartsWith("Nisch") && wi3.Sockets.First(p => p.Socket.Label == "Head").Plan is null
            && wi3.Foreign.Any(e => e.Name.StartsWith("Wicked Sallet")) && wi3.Moves == 3);
        // Johan's own case (2 Oct): Rokyl's Channelling Crystal (BRD NEC WIZ MAG ENC) in a Bladestopper
        // (WAR CLR PAL RNG SHD BRD ROG SHM) leaves the shield BRD-only — fine for a bard, useless for SHD/SHM/ENC.
        {
            string tb = ((char)9).ToString(), nl = ((char)13).ToString() + (char)10;
            var rokDump = InventoryStore.Parse("Location" + tb + "Name" + tb + "ID" + tb + "Count" + tb + "Slots" + nl
                + "Secondary" + tb + "Bladestopper +6" + tb + "1" + tb + "1" + tb + "10" + nl
                + "Secondary-Slot7" + tb + "Empty" + tb + "0" + tb + "0" + tb + "0" + nl + nl
                + "KeyRing" + tb + "Name" + tb + "ID" + tb + nl
                + "Augmentation" + tb + "Rokyls Channelling Crystal (Exaltation)" + tb + "2" + nl);
            var rokRows = InventoryStore.CarryAll(rokDump).Rows;
            var fx = new FocusEffects(); var ist = new ItemStats();
            var shd = new[] { "SHD", "SHM", "ENC" }; var brd = new[] { "DRU", "BRD", "WIZ" };
            var rokShd = FocusPlanner.Build(rokRows, fx, ist, shd, 50, FocusPlanner.DefaultWants(shd));
            var rokBrd = FocusPlanner.Build(rokRows, fx, ist, brd, 50, FocusPlanner.DefaultWants(brd));
            Check("focus: Rokyl's Crystal fits the Bladestopper's slot but not its classes for SHD/SHM/ENC — left out and named as BRD-only; with a bard it goes in",
                FocusPlanner.ClassesWith("WAR CLR PAL RNG SHD BRD ROG SHM", "BRD NEC WIZ MAG ENC") is ["BRD"]
                && !FocusPlanner.Wearable("WAR CLR PAL RNG SHD BRD ROG SHM", "BRD NEC WIZ MAG ENC", shd) && FocusPlanner.Wearable("WAR CLR PAL RNG SHD BRD ROG SHM", "BRD NEC WIZ MAG ENC", brd)
                && FocusPlanner.Wearable("ALL", "", shd) && !FocusPlanner.Wearable("NONE", "ALL", shd) && FocusPlanner.Wearable("ALL except WAR", "ALL except SHM", shd)
                && rokShd.Sockets.Single().Plan is null && rokShd.ClassBlocked is [{ Left: "BRD" } rb] && rb.E.Name.StartsWith("Rokyls") && rb.S.Item == "Bladestopper +6"
                && rokBrd.Sockets.Single().Plan is { } rp && rp.Name.StartsWith("Rokyls") && rokBrd.ClassBlocked.Count == 0 && rokBrd.Moves == 1);
        }
        tw.ShowPage("eff");
        var libA = tw.LibraryForTest;
        tw.ShowPage("inv");
        Check("tools: Spell efficiency and Invocations share one spell library panel, no tab row of its own",
            libA is not null && ReferenceEquals(libA, tw.LibraryForTest) && !libA.TabRowShown);
        tw.ShowPage("races");
        Check("tools: Race unlocks shows the races (moved from the Character window)", tw.RacesForTest is { RowCount: 6 });
        tw.ShowPage("ts");
        Check("tools: the Tradeskills page lays out the whole ladder and marks where 87 Brewing stands (Skull Ale, 31–151)",
            tw.LadderLines.Count >= 5 && tw.LadderLines.Any(l => l.StartsWith("31-151 Skull Ale", StringComparison.Ordinal) && l.EndsWith(" NOW", StringComparison.Ordinal)) && tw.LadderLines.Count(l => l.EndsWith(" NOW", StringComparison.Ordinal)) == 1);
        bool before = shown[0];
        tw.ShowPage("res");
        tw.ShowPage("bis");
        Check("tools: Resists and BiS pages build on the demo dump", tw.BisForTest is { HasBoard: true } && tw.PageShown == "bis" && shown[0] == before);
        // Wiki links (3 Oct): the name in an item line opens its eqlwiki page; the +N and the tags don't.
        {
            var linked = ItemChips.Linkify(ItemChips.Name("Kelin`s Seven Stringed Lute", 2, null), "Kelin`s Seven Stringed Lute");
            var plain = ItemChips.Linkify(ItemChips.Name("Coin Purse of Nowhere", 0, null), null);
            Check("items: the name links to eqlwiki — spaces as underscores, the rest escaped; an item the wiki doesn't know stays plain",
                ItemStats.WikiUrl("Woven Shadow Bracer") == "https://eqlwiki.com/Woven_Shadow_Bracer"
                && ItemStats.WikiUrl("Kelin`s Seven Stringed Lute") == "https://eqlwiki.com/Kelin%60s_Seven_Stringed_Lute"
                && linked.Children[1] is TextBlock lt && lt.Cursor == System.Windows.Input.Cursors.Hand && lt.ToolTip is string ltt && ltt.Contains("eqlwiki.com/Kelin")
                && plain.Children[1] is TextBlock pt && pt.Cursor is null && pt.ToolTip is null
                && tw.BisForTest!.BoardForTest.Children.OfType<Border>().Select(b => b.Child).OfType<StackPanel>().Any(sp => sp.Children.Count > 1 && sp.Children[1] is TextBlock t && t.Cursor == System.Windows.Input.Cursors.Hand));
        }
        // Sticky column titles (3 Oct): the title row is its own grid above the scroller, eight cells over eight
        // columns, and the board's first row is a slot header, not the titles.
        {
            var bv = tw.BisForTest!;
            bv.UpdateLayout();
            Check("bis: the column titles sit above the scroller — eight titles over eight mirrored columns, pinned to the board's widths",
                bv.BoardHeadForTest.Children.Count == 8 && bv.BoardHeadForTest.ColumnDefinitions.Count == 8
                && bv.BoardHeadForTest.Children.OfType<Border>().Select(b => (b.Child as TextBlock)?.Text).SequenceEqual(new[] { "ITEM", "SCORE", "AC", "STA", "INT", "OTHER", "WHERE", "CLASSES" })
                && !bv.BoardForTest.Children.OfType<Border>().Any(b => Grid.GetRow(b) == 0 && (b.Child as TextBlock)?.Text == "ITEM")
                && (bv.BoardForTest.ActualWidth < 1 || bv.BoardHeadForTest.ColumnDefinitions.All(c => c.Width.IsAbsolute))
                && bv.BoardForTest.ColumnDefinitions[1].MinWidth > 30 && bv.BoardForTest.ColumnDefinitions[0].MinWidth == 320);
        }
        // Would be BiS if upgraded (5 Oct): the demo's Insidious Manacle +2 in the bank would take Wrist at +8 —
        // the folded header says so, the verdict counts it, and the unfolded slot draws the row with its chip.
        {
            var bv = tw.BisForTest!;
            // The header's badges are Borders inside InlineUIContainers — a TextRange skips them, so look at the badge texts.
            bool named = bv.WouldBeCount >= 1 && bv.BoardForTest.Children.OfType<TextBlock>().Any(t => t.Inlines.OfType<InlineUIContainer>().Any(c => ((c.Child as Border)?.Child as TextBlock)?.Text == "INSIDIOUS MANACLE WOULD BEAT IT AT +8"));
            bv.OpenForTest("WRIST2");
            bool chip = bv.BoardForTest.Children.OfType<Border>().Select(b => b.Child).OfType<StackPanel>().SelectMany(sp => sp.Children.OfType<Border>()).Any(b => (b.Child as TextBlock)?.Text == "BiS AT +8");
            bool bill = bv.BoardForTest.Children.OfType<TextBlock>().Any(t => string.Concat(t.Inlines.OfType<Run>().Select(r => r.Text)) == "+2 → +8 costs 252 XP.  Motes: 6 Major to +5, then 6 Greater, 10 Superior, 16 Grand.  Fragments: 4 Major to +5, then 3 Greater, 4 Superior, 6 Grand.  Duplicates: 63 more +2 copies, or 16 copies filled to +4 (3 Majors each from +0).  Void: 6 Void-Touched Potential, one per tier.  ");
            Check("bis: an owned item that would be BiS upgraded — the folded header names it with its tier, the verdict counts it, the open slot draws it with a BiS AT +N chip and the bill",
                named && chip && bill);
            // The XP economy (eqlwiki Item Upgrade System + Mote Guide, 5 Oct): tier t → t+1 costs 2^t; a mote works up to its limit.
            Check("upgrade: the climb's bill — 2^to − 2^from XP, duplicates at the current tier, the one mote kind good for every step",
                ItemUpgrade.XpBetween(0, 10) == 1023 && ItemUpgrade.XpBetween(2, 8) == 252 && ItemUpgrade.XpBetween(6, 7) == 64 && ItemUpgrade.XpBetween(0, 4) == 15 && ItemUpgrade.XpBetween(5, 5) == 0
                && ItemUpgrade.CopiesBetween(2, 8) == 63 && ItemUpgrade.CopiesBetween(0, 4) == 15 && ItemUpgrade.CopiesBetween(9, 10) == 1
                && ItemUpgrade.MotesBetween(2, 8) == ("Grand", 32) && ItemUpgrade.MotesBetween(0, 4) == ("Potential", 4) && ItemUpgrade.MotesBetween(5, 6) == ("Greater", 6) && ItemUpgrade.MotesBetween(9, 10) == ("Infinite", 52)
                && ItemUpgrade.ClimbText(9, 10) == "+9 → +10 costs 512 XP");
            // The routes (owner, 5 Oct): Majors first — they pay every step up to +5 — then the lowest mote each higher
            // step allows; duplicates as they drop, or filled to +4 with three Majors each so the common mote dodges its ceiling.
            Check("upgrade: the mote route is Majors to +5 then step by step; the duplicate route names the +4 fill trick when the climb is worth a copy",
                ItemUpgrade.RouteMotes(2, 8) == "6 Major to +5, then 6 Greater, 10 Superior, 16 Grand" && ItemUpgrade.RouteMotes(0, 4) == "3 Major"
                && ItemUpgrade.RouteMotes(0, 5) == "7 Major" && ItemUpgrade.RouteMotes(6, 8) == "10 Superior, 16 Grand" && ItemUpgrade.RouteMotes(9, 10) == "52 Infinite"
                && ItemUpgrade.RouteCopies(2, 8) == "63 more +2 copies, or 16 copies filled to +4 (3 Majors each from +0)"
                // Fragments (28 Dec, eqlwiki): 2·3·4·6·8·11·16·22·32·45 under the motes' limits — the same route, fewer pieces.
                && ItemUpgrade.Fragments.Select(f => f.Points).SequenceEqual(new[] { 2, 3, 4, 6, 8, 11, 16, 22, 32, 45 })
                && ItemUpgrade.Fragments.Select(f => f.Limit).SequenceEqual(ItemUpgrade.Motes.Select(m => m.Limit))
                && ItemUpgrade.RouteFragments(2, 8) == "4 Major to +5, then 3 Greater, 4 Superior, 6 Grand" && ItemUpgrade.RouteFragments(0, 5) == "4 Major"
                && ItemUpgrade.RouteFragments(9, 10) == "12 Infinite" && ItemUpgrade.RouteFragments(5, 5) == ""
                // +11 (Kunark, 28 Dec): the step past +10 costs 1,024 and only the Void items pay it — motes, fragments and copies stop at +10.
                && ItemUpgrade.MaxTier == 11 && ItemUpgrade.MoteCap == 10 && ItemUpgrade.XpBetween(10, 11) == 1024 && ItemUpgrade.XpBetween(0, 11) == 2047
                && ItemUpgrade.ClimbText(9, 11) == "+9 → +11 costs 1536 XP"
                && ItemUpgrade.RouteMotes(9, 11) == "52 Infinite — that is +10" && ItemUpgrade.RouteMotes(10, 11) == "" && ItemUpgrade.RouteFragments(10, 11) == ""
                && ItemUpgrade.RouteCopies(9, 11) == "1 more +9 copy — that is +10" && ItemUpgrade.RouteCopies(10, 11) == "" && ItemUpgrade.MotesBetween(10, 11) == ("", 0)
                && ItemUpgrade.RouteVoid(2, 8) == "6 Void-Touched Potential, one per tier" && ItemUpgrade.RouteVoid(9, 10) == "1 Void-Touched Potential" && ItemUpgrade.RouteVoid(5, 5) == ""
                && ItemUpgrade.RouteVoid(10, 11) == "1 Void-Touched Potential (fills 512 of 1,024) and 1 Void Fragment of the Beyond"
                && ItemUpgrade.RouteVoid(8, 11) == "2 Void-Touched Potential to +10, then 1 Void-Touched Potential (fills 512 of 1,024) and 1 Void Fragment of the Beyond for +11"
                // The stat rules run on unchanged (assumed): +110% at +11 — 30 AC → 63, 5 → 16, a 20-damage weapon → 42, regen +11.
                && ItemUpgrade.EffectiveLevel(11) == 11 && ItemUpgrade.EffectiveLevel(10, 512) == 10.5 && ItemUpgrade.EffectiveLevel(12) == 11
                && ItemUpgrade.ScalePrimary(30, 10) == 60 && ItemUpgrade.ScalePrimary(30, 11) == 63 && ItemUpgrade.ScalePrimary(5, 11) == 16
                && ItemUpgrade.ScaleDamage(20, 10) == 40 && ItemUpgrade.ScaleDamage(20, 11) == 42 && ItemUpgrade.ScaleFlat(3, 11) == 14
                && ItemUpgrade.RouteCopies(0, 3) == "7 more +0 copies" && ItemUpgrade.RouteCopies(6, 7) == "1 more +6 copy" && ItemUpgrade.RouteCopies(0, 10) == "1023 more +0 copies, or 64 copies filled to +4 (3 Majors each from +0)");
        }
        // SHOW ALL (17 Oct: Dagas sat fourth under the weapon picks and never showed): the slot header's badge lists
        // the whole ranking past the three shown, and turns into TOP 3. Five helmets a SHD can wear, all in the bank.
        {
            var hv = new Views.BisFinderView();
            hv.Init(new ItemStats(), null, "showall");
            var helms = new[] { "Blood Lord's Crown", "Blood Ember Helm", "Banded Helm", "Bamboo Splint Coif", "Batfang Headband" };
            var helmRows = helms.Select((n, i) => new InventoryStore.CarryRow(n, n.ToLowerInvariant(), $"Bank{i + 1}", 1, "bank", i + 1)).ToList();
            hv.Update(helmRows, "SHD/SHM/ENC", "now");
            var helmSet = new HashSet<string>(helms);
            int HelmRows() => hv.BoardForTest.Children.OfType<Border>().Select(b => b.Child).OfType<StackPanel>().Count(sp => sp.Children.OfType<TextBlock>().Any(t => helmSet.Contains(t.Text)));
            string? BadgeText(string prefix) => hv.BoardForTest.Children.OfType<TextBlock>().SelectMany(t => t.Inlines.OfType<InlineUIContainer>()).Select(c => ((c.Child as Border)?.Child as TextBlock)?.Text).FirstOrDefault(x => x is not null && x.StartsWith(prefix, StringComparison.Ordinal));
            hv.OpenForTest("HEAD");
            string? offer = BadgeText("SHOW ALL"); int shown3 = HelmRows();
            hv.ShowAllForTest("HEAD");
            string? back = BadgeText("TOP 3"); int shownAll = HelmRows();
            // The helmet names also appear under the Any slots and in the would-be-BiS rows, so the proof is the DELTA: exactly the two hidden rows.
            Check("bis: a slot header offers SHOW ALL · N MORE when the ranking runs past the three shown; it lists them all and turns into TOP 3",
                offer == "SHOW ALL · 2 MORE" && back == "TOP 3" && shownAll == shown3 + 2);
        }
        // The ×N pills (3 Oct): a click cycles the pick's weight, the title and the score line follow, four clicks come round.
        {
            var bv = tw.BisForTest!;
            bool start = bv.WeightsForTest.SequenceEqual(new double[] { 2, 1.5, 1 }) && bv.PrioTitleForTest == "PRIORITIES · WEIGHTED 2 · 1.5 · 1";
            bv.CycleWeightForTest(0);
            bool one = bv.WeightsForTest[0] == 3 && bv.ScoreNoteForTest.StartsWith("Score = 3·p1 + 1.5·p2 + 1·p3", StringComparison.Ordinal) && bv.PrioTitleForTest == "PRIORITIES · WEIGHTED 3 · 1.5 · 1";
            bv.CycleWeightForTest(0);
            bool two = bv.WeightsForTest[0] == 1;
            bv.CycleWeightForTest(0); bv.CycleWeightForTest(0);
            Check("bis: the ×N pill beside a pick cycles its weight 2 → 3 → 1 → 1.5 → 2, and the title and score line say so",
                start && one && two && bv.WeightsForTest[0] == 2 && bv.ScoreNoteForTest.StartsWith("Score = 2·p1", StringComparison.Ordinal));
        }

        // Resists, light on open (30 Sep): 60 mobs → one page of 30 heads, the newest 5 with their tables.
        {
            string rbPath2 = Path.Combine(Path.GetTempPath(), "eql_selftest_resists_light.json");
            try { File.Delete(rbPath2); } catch { /* fresh */ }
            var rp2 = new CombatParser { SelfName = "Thorrak" }; // the book learns resists through the parser's lines
            var big = new ResistBook(new ConfigService(), rp2, rbPath2);
            var r1 = new DateTime(2026, 9, 29, 20, 0, 0);
            for (int i = 0; i < 60; i++)
            {
                string at(int sec) => r1.AddSeconds(i * 30 + sec).ToString("ddd MMM d HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture);
                rp2.ProcessLine($"[{at(0)}] You begin casting Envenomed Bolt X.");
                rp2.ProcessLine($"[{at(3)}] A test mob {i:00} resisted your Envenomed Bolt!");
            }
            var rv = new Views.ResistsView();
            rv.Init(big, () => "");
            rv.Build();
            Check("resists: 60 mobs paint one page of 30 heads, the newest 5 open with their tables; This zone is the default and falls back to all zones until one is known",
                rv.MobCountForTest == Views.ResistsView.PageSize && rv.TableCountForTest == Views.ResistsView.AutoOpen);
        }
        // The reincarnation planner (26 Nov, ahead of Kunark): the rule, the road, the priorities, the page.
        {
            string[] trio = { "SHD", "SHM", "ENC" };
            Check("reincarnation: the rule — ten per finished reincarnation of the most-used of the four, never the sum, capped at +300%",
                Reincarnation.Penalty(0, 0, 0, 0) == 0 && Reincarnation.Penalty(3, 2, 1, 0) == 30 && Reincarnation.Penalty(1, 1, 1, 4) == 40 && Reincarnation.Penalty(40, 0, 0, 0) == 300);
            var fresh = new Reincarnation(null).For("t", trio);
            var bal = Reincarnation.Build(fresh); // deep, the default
            var sheet = Reincarnation.SheetOrder();
            var frows = Reincarnation.Rows(fresh);
            bool Whole(Reincarnation.Plan p) => p.Runs.Count == 48 && Reincarnation.Races.All(r => p.Runs.Count(x => x.Race == r) == 3)
                && Reincarnation.Classes.All(c => p.Runs.Count(x => x.Classes.Contains(c)) == 9);
            Check($"reincarnation: the rows are the two orders — five trios, the sixteenth class, ten races alone; walked deep the road is 48 runs, a row three times in a row (+0 +10 +20), every race three times, every class nine, peak +80% (avg {bal.Average:0.0}, the community sheet {sheet.Average:0.0})",
                fresh.Walk == "deep" && frows.Count == 16 && frows[0].Slots.SequenceEqual(trio) && frows[0].Race == fresh.RaceOrder[0]
                && frows.All(r => r.Slots.Count == 3) && frows.Take(5).All(r => r.Slots.All(c => c.Length > 0)) && frows[5].Slots.SequenceEqual(new[] { fresh.ClassOrder[15], "", "" }) && frows.Skip(6).All(r => r.Slots.All(c => c.Length == 0))
                && fresh.Loadouts.Count == 16 && fresh.Loadouts.Select(l => l.Race).SequenceEqual(fresh.RaceOrder)
                && Whole(bal) && bal.Peak == 80 && sheet.Peak == 80 && bal.RankThreeAt.Count == 32 && bal.AllClassesAt == 18 && bal.TrioAt == 3
                && bal.Runs.Take(3).All(r => r.Classes.SequenceEqual(trio) && r.Race == fresh.RaceOrder[0] && r.Row == 0)
                && bal.Runs.Take(3).Select(r => r.Penalty).SequenceEqual(new[] { 0, 10, 20 }) && bal.Runs[3] is { Row: 1, Penalty: 0 }
                // the sixth row: its one class, the two open slots on the classes used least — your order breaks the tie
                && bal.Runs.Skip(15).Take(3).All(r => r.Row == 5 && r.Classes.SequenceEqual(new[] { fresh.ClassOrder[15], "SHD", "SHM" }))
                // a race alone keeps one trio for its three runs too
                && bal.Runs.Skip(18).Chunk(3).All(ch => ch.All(r => r.Race == ch[0].Race && r.Classes.SequenceEqual(ch[0].Classes) && r.Row == ch[0].Row))
                && bal.Runs.All(r => r.From == 1 && !r.Locked));
            fresh.Walk = "wide";
            var wide = Reincarnation.Build(fresh);
            fresh.Walk = "deep";
            Check($"reincarnation: walked wide every row runs once, then around again — rank 1 for everything first, a row's own trio every time (the first row's third rank in run {wide.TrioAt}); the bill is the same nine uses a class (peak +{wide.Peak}%)",
                Whole(wide) && wide.Runs.Take(16).Select(r => r.Race).SequenceEqual(fresh.RaceOrder) && wide.Runs.Skip(16).Take(16).Select(r => r.Race).SequenceEqual(fresh.RaceOrder)
                && wide.Runs.Take(5).All(r => r.Penalty == 0) && wide.Runs[16].Classes.SequenceEqual(trio) && wide.Runs[16].Row == 0
                && wide.Runs[32].Classes.SequenceEqual(trio) && wide.TrioAt <= 33 && wide.Peak == 80
                && Views.ReincarnationView.RunsOf(wide, 0, fresh.RaceOrder[0], fresh) == "runs 1 · 17 · 33" && Views.ReincarnationView.RunsOf(bal, 1, fresh.RaceOrder[1], fresh) == "runs 4–6");
            {
                var sw = new Reincarnation(null).For("s", trio);
                string r0 = sw.RaceOrder[0], r1 = sw.RaceOrder[1], r9 = sw.RaceOrder[9];
                var second = sw.Loadouts[1].Slots.ToList();
                // a class chip on a filled slot of another row: the two trade places; within a row too
                bool swapped = Reincarnation.DropClass(sw, 0, 2, 1, 0) && sw.Loadouts[0].Slots.SequenceEqual(new[] { "SHD", "SHM", second[0] }) && sw.Loadouts[1].Slots[0] == "ENC"
                    && Reincarnation.DropClass(sw, 1, 0, 0, 2) && sw.Loadouts[0].Slots.SequenceEqual(trio) && sw.Loadouts[1].Slots.SequenceEqual(second)
                    && Reincarnation.DropClass(sw, 0, 0, 0, 2) && sw.Loadouts[0].Slots.SequenceEqual(new[] { "ENC", "SHM", "SHD" }) && Reincarnation.DropClass(sw, 0, 2, 0, 0)
                    && !Reincarnation.DropClass(sw, 0, 0, 0, 0) && !Reincarnation.DropClass(sw, 9, 0, 0, 0); // nothing to drag from an open slot
                // … on an OPEN slot it is copied: the class stands in both rows; never twice in one row
                bool copied = Reincarnation.DropClass(sw, 0, 0, 9, 1) && sw.Loadouts[9].Slots.SequenceEqual(new[] { "", "SHD", "" }) && sw.Loadouts[0].Slots.SequenceEqual(trio)
                    && !Reincarnation.DropClass(sw, 0, 0, 9, 2) && !Reincarnation.DropClass(sw, 9, 1, 0, 1);
                // a slot picked by hand, a class the row already holds trading places, and "auto" giving it back
                bool picked = Reincarnation.SetSlot(sw, 9, 0, "war") && Reincarnation.SetSlot(sw, 9, 2, "SHD") && sw.Loadouts[9].Slots.SequenceEqual(new[] { "WAR", "", "SHD" })
                    && !Reincarnation.SetSlot(sw, 9, 0, "WAR") && !Reincarnation.SetSlot(sw, 9, 0, "XXX") && !Reincarnation.SetSlot(sw, 16, 0, "WAR")
                    && Reincarnation.SetSlot(sw, 9, 2, "") && sw.Loadouts[9].Slots.SequenceEqual(new[] { "WAR", "", "" });
                var pinned = Reincarnation.Build(sw);
                bool planned = pinned.Runs.Count == 48 && pinned.Runs.Where(r => r.Row == 9).All(r => r.Race == r9 && r.Classes[0] == "WAR" && r.Classes.Distinct().Count() == 3)
                    && Reincarnation.Races.All(r => pinned.Runs.Count(x => x.Race == r) == 3) && Reincarnation.Classes.All(c => pinned.Runs.Count(x => x.Classes.Contains(c)) >= 3)
                    && pinned.Runs.Count(x => x.Classes.Contains("WAR")) == 9; // the plan gives WAR one auto row fewer
                // any row moves whole, the last too; two rows trade races and keep their classes
                bool moved = Reincarnation.MoveRow(sw, 9, 0) && sw.Loadouts[0].Race == r9 && sw.Loadouts[0].Slots[0] == "WAR" && sw.Loadouts[1].Slots.SequenceEqual(trio) && sw.RaceOrder[0] == r9
                    && Reincarnation.MoveRow(sw, 0, 15) && sw.Loadouts[15].Race == r9 && sw.Loadouts[0].Slots.SequenceEqual(trio) && !Reincarnation.MoveRow(sw, 2, 2) && !Reincarnation.MoveRow(sw, 16, 0)
                    && Reincarnation.SwapRaces(sw, r0, r1) && sw.Loadouts[0].Race == r1 && sw.Loadouts[1].Race == r0 && sw.Loadouts[0].Slots.SequenceEqual(trio) && !Reincarnation.SwapRaces(sw, r0, r0)
                    && sw.RaceOrder.Distinct().Count() == 16 && sw.ClassOrder.Count == 16 && sw.ClassOrder.Distinct().Count() == 16 && sw.ClassOrder.Take(3).SequenceEqual(trio);
                // an older file (two orders, no rows) gets its rows from them; a broken row list is rebuilt
                var old = new Reincarnation.State { ClassOrder = Reincarnation.Classes.Reverse().ToList(), RaceOrder = Reincarnation.Races.Reverse().ToList() };
                var orows = Reincarnation.Rows(old);
                sw.Loadouts.RemoveAt(3);
                bool migrated = orows.Count == 16 && orows[0].Race == Reincarnation.Races[^1] && orows[0].Slots.SequenceEqual(Reincarnation.Classes.Reverse().Take(3))
                    && orows[5].Slots[1] == "" && Reincarnation.Rows(sw).Count == 16 && sw.Loadouts.Select(l => l.Race).Distinct().Count() == 16;
                Check("reincarnation: sixteen rows, one per race — a class chip on a filled slot trades places, on an open slot is copied there (never twice in a row); a slot is picked or handed back to the plan, whose runs keep the pick; any row moves whole, two rows trade races; an older file gets its rows from its two orders",
                    swapped && copied && picked && planned && moved && migrated);
            }
            // Rulers of Kunark (the official FAQ + owner, 27 Nov): you reincarnate at 55, levels are per class and a
            // loadout stands at its LOWEST class — classes never reincarnated keep a head start, but only together.
            {
                Reincarnation.DoneRun Did(string race, params string[] cls) => new() { Race = race, Classes = cls.ToList() };
                var fifty = new Reincarnation(null).For("f", trio);
                foreach (string c in Reincarnation.Classes) fifty.Levels[c] = 50;
                var kfp = Reincarnation.Build(fifty);
                foreach (string c in Reincarnation.Classes) fifty.Levels[c] = 55;
                var atCap = Reincarnation.Build(fifty);
                var kmix = new Reincarnation(null).For("m", trio);
                foreach (var (c, l) in new[] { ("MNK", 50), ("ROG", 50), ("BRD", 37), ("WAR", 50), ("BER", 50), ("PAL", 50), ("CLR", 99) }) kmix.Levels[c] = l;
                kmix.Done.Add(Did("HUM", "MNK", "ROG", "BRD"));   // the lowest of the three counts: 37
                kmix.Done.Add(Did("OGR", "SHM", "WAR", "BER"));   // SHM stands at 1: a level-1 loadout, the two 50s are wasted
                kmix.Done.Add(Did("TRL", "WAR", "PAL", "CLR"));   // WAR is back at 1 after its run
                var mp = Reincarnation.Build(kmix);
                var pips = new Reincarnation(null).For("p", trio);
                pips.SetCount("WAR", 2);
                Check($"reincarnation: Kunark rules — the cap is 55; a class never reincarnated keeps its level, so 16 classes at 50 make the first run of each full row a 50→55 (+0%), then {kfp.Runs.Count(r => r.From == 1)} full levellings (avg +{kfp.Average:0.0}%, peak +{kfp.Peak}%); at 55 those five are ready; a loadout stands at its lowest class",
                    Reincarnation.LevelCap == 55 && Reincarnation.SoftcapPerRun == 11
                    && kfp.Runs.Count == 48 && kfp.Runs.Where(r => r.From == 50).Select(r => r.Number).SequenceEqual(new[] { 1, 4, 7, 10, 13 })
                    && kfp.Runs.Where(r => r.From == 50).All(r => r is { Penalty: 0, Ready: false }) && kfp.Runs.Where(r => r.From != 50).All(r => r.From == 1)
                    && kfp.Runs[0].Classes.SequenceEqual(trio)
                    && Math.Abs(kfp.Average - kfp.Runs.Where(r => r.From == 1).Average(r => (double)r.Penalty)) < 0.001 && kfp.Peak is >= 70 and <= 90
                    && Reincarnation.Classes.All(c => kfp.Runs.Count(x => x.Classes.Contains(c)) == 9)
                    && atCap.Runs.Count(r => r.Ready) == 5 && atCap.Runs.Where(r => r.Ready).All(r => r is { Penalty: 0, SetBy.Count: 0 }) && atCap.Runs.Where(r => !r.Ready).All(r => r.From == 1)
                    && kmix.LevelOf("CLR") == 55 && kmix.LevelOf("SHM") == 1
                    && mp.Runs[0] is { Done: true, From: 37 } && mp.Runs[1] is { Done: true, From: 1 } && mp.Runs[2] is { Done: true, From: 1, Penalty: 10 }
                    && Reincarnation.RunsDone(kmix) == 3 && Reincarnation.RunsDone(fifty) == 0 && Reincarnation.RunsDone(pips) == 1
                    && bal.Runs.All(r => r.From == 1));
            }
            // History: two ticked runs and a class finished before tracking; locked races wait for the others.
            var hist = new Reincarnation(null).For("h", trio);
            hist.Done.Add(new Reincarnation.DoneRun { Race = "OGR", Classes = trio.ToList() });
            hist.Done.Add(new Reincarnation.DoneRun { Race = "OGR", Classes = trio.ToList() });
            hist.SetCount("WAR", 2); // two finished before the tracking began
            var locked = new HashSet<string> { "FRG", "HDE" };
            var hp = Reincarnation.Build(hist, locked);
            var todo = hp.Runs.Where(r => !r.Done).ToList();
            Check("reincarnation: ticked runs lead the road with the penalties they had (+0%, +10%), hand-set counts move the rest, and a locked race keeps the place its row has — flagged",
                hp.Runs[0] is { Done: true, Penalty: 0, Row: -1 } && hp.Runs[1] is { Done: true, Penalty: 10 } && hp.Runs[1].SetBy.Count == 4
                && hist.Count("WAR") == 2 && hist.Base["WAR"] == 2 && hist.Count("SHD") == 2 && !hist.Base.ContainsKey("SHD") && hp.Runs.Count == 48
                && todo.Count(r => r.Locked) == 6 && todo.All(r => r.Locked == locked.Contains(r.Race))
                && todo.Where(r => r.Locked).Min(r => r.Number) < todo.Where(r => !r.Locked).Max(r => r.Number)
                && todo.Count(r => r.Race == "OGR") == 1 // two of its three are ticked
                && todo.Count(r => r.Classes.Contains("WAR") && r.ClassUse[r.Classes.ToList().IndexOf("WAR")] <= 3) == 1);
            var order = new List<string> { "A", "B", "C", "D" };
            Reincarnation.Move(order, "D", 1);
            Reincarnation.LeadWith(fresh.ClassOrder, new[] { "WIZ", "MAG", "NEC" });
            string rtPath = Path.Combine(Path.GetTempPath(), "eql_selftest_reinc_roundtrip.json");
            try { File.Delete(rtPath); } catch { /* fresh */ }
            var w1 = new Reincarnation(rtPath);
            var ws = w1.For("thorrak_paineel", trio);
            ws.Walk = "wide"; ws.Levels["WAR"] = 50; ws.Done.Add(new Reincarnation.DoneRun { Race = "TRL", Classes = trio.ToList() }); ws.SetCount("BRD", 1);
            ws.Done.Add(new Reincarnation.DoneRun { Race = "TRL", Classes = new List<string> { "SHD", "SHD", "ENC" } }); // never happened
            w1.Save();
            var back = new Reincarnation(rtPath).For("thorrak_paineel");
            Check("reincarnation: a strip drag takes the target's place, and the plan survives a restart — the walk kept, a run that is not three classes dropped, levels an older file held let go",
                string.Join("", order) == "ADBC" && fresh.ClassOrder.Take(3).SequenceEqual(new[] { "WIZ", "MAG", "NEC" }) && fresh.ClassOrder.Count == 16
                && back.Walk == "wide" && back.Levels.Count == 0 && back.Done.Count == 1 && back.Done[0].Race == "TRL" && back.Count("BRD") == 1 && back.ClassOrder.Take(3).SequenceEqual(trio));

            tw.ShowPage("reinc");
            var rv = tw.ReincForTest!;
            var p0 = rv.PlanForTest!;
            bool page = tw.PageShown == "reinc" && p0.Runs.Count == 48 && rv.RowCountForTest == 48 && p0.Runs.Count(r => r.Done) == 2
                && rv.TileLines.Count == 5 && rv.TileLines[0].StartsWith("RUNS DONE: 2 / 48", StringComparison.Ordinal) && rv.TileLines[1].StartsWith("CLASS RANKS: 6 / 48", StringComparison.Ordinal)
                && rv.TileLines[3].StartsWith("NEXT RUN: 1→55 at +20%", StringComparison.Ordinal) // the Ogre trio's third run: deep stays on the row
                && rv.RowLinesForTest.Count == 16 && rv.RowLinesForTest[0] == "1 SHD SHM ENC + OGR · run 3" && rv.RowLinesForTest[1].EndsWith(" · runs 4–6", StringComparison.Ordinal)
                && rv.RowLinesForTest[5].Split(' ').Count(w => w.StartsWith('~')) == 2 && rv.RowLinesForTest[5].EndsWith(" · runs 16–18", StringComparison.Ordinal)
                && rv.RowLinesForTest.Skip(6).All(l => l.Split(' ').Count(w => w.StartsWith('~')) == 3) && rv.RowLinesForTest[15].StartsWith("16 ~", StringComparison.Ordinal) && rv.RowLinesForTest[15].EndsWith(" · runs 46–48", StringComparison.Ordinal)
                && rv.PickerForTest.Count == 0;
            var lockedRuns = p0.Runs.Where(r => r.Locked).ToList();
            bool waits = lockedRuns.Count > 0 && lockedRuns.All(r => r.Row >= 0);
            rv.ClickRunForTest(p0.Next!.Number);
            bool ticked = rv.PlanForTest!.Runs.Count(r => r.Done) == 3 && rv.TileLines[0].StartsWith("RUNS DONE: 3 / 48", StringComparison.Ordinal);
            rv.ClickRunForTest(3);
            bool unticked = rv.PlanForTest!.Runs.Count(r => r.Done) == 2;
            rv.SetWalkForTest("wide");
            bool mineNext = rv.RowLinesForTest[0] == "1 SHD SHM ENC + OGR · run 33" && rv.PlanForTest!.Next!.Row == 1; // its third run waits for the last pass
            rv.SetWalkForTest("deep");
            mineNext &= rv.PlanForTest!.Next!.Classes.SequenceEqual(trio) && rv.PlanForTest.TrioAt == 3;
            rv.ClickPipForTest("WAR", 2);
            bool pip = rv.TileLines[1].StartsWith("CLASS RANKS: 8 / 48", StringComparison.Ordinal);
            rv.ClickPipForTest("WAR", 2); // the same pip again takes it back
            pip &= rv.TileLines[1].StartsWith("CLASS RANKS: 7 / 48", StringComparison.Ordinal);
            int wizRow = rv.RowLinesForTest.FindIndex(l => l.Split(' ').Contains("WIZ")), wizSlot = Array.IndexOf(rv.RowLinesForTest[wizRow].Split(' '), "WIZ") - 1;
            rv.DropClassForTest(wizRow, wizSlot, 0, 0);   // a class chip on a class chip: they trade places
            bool led = rv.PlanForTest!.Next!.Classes.SequenceEqual(new[] { "WIZ", "SHM", "ENC" }) && rv.RowLinesForTest[0].StartsWith("1 WIZ SHM ENC + OGR", StringComparison.Ordinal)
                && rv.RowLinesForTest[wizRow].Split(' ')[wizSlot + 1] == "SHD";
            string secondRow = rv.RowLinesForTest[1][2..rv.RowLinesForTest[1].IndexOf(" · ", StringComparison.Ordinal)];
            rv.MoveRowForTest(1, 0);        // the grip: the whole loadout goes first
            led &= rv.RowLinesForTest[0].StartsWith("1 " + secondRow + " · runs 3–5", StringComparison.Ordinal) && rv.RowLinesForTest[1].StartsWith("2 WIZ SHM ENC + OGR · run 6", StringComparison.Ordinal);
            string Race(int i) => rv.RowLinesForTest[i].Split(' ')[5];
            string race3 = Race(2), race10 = Race(9);
            rv.SwapRaceForTest(race10, race3);   // a race chip on a race chip: the rows trade races
            led &= Race(2) == race10 && Race(9) == race3;
            // a click on a slot opens the class strip under the row; a pick makes the slot yours, "auto" hands it back
            rv.OpenPickerForTest(8, 1);
            var strip = rv.PickerForTest.ToList();
            string row9Was = rv.RowLinesForTest[8];
            rv.PickSlotForTest(8, 1, "MAG");
            string row9Now = rv.RowLinesForTest[8];
            bool pickedMag = strip.Count == 16 && strip.All(l => l.Contains("/3", StringComparison.Ordinal)) && strip.Count(l => l.EndsWith(" *", StringComparison.Ordinal)) == 0
                && row9Was.Split(' ')[2].StartsWith('~') && row9Now.Split(' ')[2] == "MAG" && rv.PickerForTest.Count == 0
                && rv.PlanForTest!.Runs.Where(r => r.Row == 8).All(r => r.Classes[1] == "MAG") && rv.PlanForTest.Runs.Count == 48;
            rv.OpenPickerForTest(8, 1);
            pickedMag &= rv.PickerForTest.Count(l => l.StartsWith("MAG ", StringComparison.Ordinal) && l.EndsWith(" *", StringComparison.Ordinal)) == 1;
            rv.PickSlotForTest(8, 1, "");
            pickedMag &= rv.RowLinesForTest[8].Split(' ')[2].StartsWith('~');
            led &= pickedMag;
            Check("reincarnation: the page lays out the 48 runs on the demo (two ticked), its left card the loadout rows with their runs; ticks and unticks a run, follows deep / wide, the pips, a chip swap, a row move, a race swap and a slot picked from the class strip — a locked race stays in its row",
                page && waits && ticked && unticked && mineNext && pip && led);
            // What the ranks are worth (owner, 26 Nov: "mouse over information for each class and race"): eqlwiki's Special AAs.
            var gains = Reincarnation.Abilities;
            Check("reincarnation: the gains table knows all 16 classes (a passive per rank + the third rank's activated ability) and all 16 races (a passive only), on one shared 90 s timer",
                gains.ByCode.Count == 32 && Reincarnation.Classes.All(c => Reincarnation.AbilityOf(c) is { IsClass: true, Ranks.Count: 3, Active.Length: > 0, Passive.Length: > 0 })
                && Reincarnation.Races.All(r => Reincarnation.AbilityOf(r) is { IsClass: false, Ranks.Count: 3, Active.Length: 0, Passive.Length: > 0 })
                && Reincarnation.AbilityOf("SHD") is { Name: "Shadow Knight", Active: "Drain Touch" } shdGain && string.Join("/", shdGain.Ranks) == "3/6/9"
                && Reincarnation.AbilityOf("OGR") is { Name: "Ogre" } ogrGain && ogrGain.Ranks[2] == "30%" && ogrGain.Passive.Contains("resist any stun", StringComparison.Ordinal)
                && gains.SharedCooldownSec == 90 && gains.Completionist.Length > 0 && gains.CompletionistRanks.Count == 3);
            string shdTip = rv.TipTextForTest("SHD", "Run 6 earns its rank 3 — the activated ability."), ogrTip = rv.TipTextForTest("OGR"), hieTip = rv.TipTextForTest("HIE");
            Check("reincarnation: a chip's mouse-over says what the class or race gains — the passive, its three ranks with the earned ones marked, the activated ability and the shared timer; a locked race says so",
                shdTip.StartsWith("Shadow Knight", StringComparison.Ordinal) && shdTip.Contains("Run 6 earns its rank 3", StringComparison.Ordinal)
                && shdTip.Contains("lifetap", StringComparison.Ordinal) && shdTip.Contains("Rank I: 3 (earned)", StringComparison.Ordinal) && shdTip.Contains("Rank III: 9", StringComparison.Ordinal) && !shdTip.Contains("Rank III: 9 (earned)", StringComparison.Ordinal)
                && shdTip.Contains("★ Drain Touch", StringComparison.Ordinal) && shdTip.Contains("share one 90 s timer", StringComparison.Ordinal) && shdTip.Contains("You have 2 of its 3 ranks.", StringComparison.Ordinal)
                && ogrTip.StartsWith("Ogre", StringComparison.Ordinal) && ogrTip.Contains("Rank II: 20% (earned)", StringComparison.Ordinal) && ogrTip.Contains("no activated ability", StringComparison.Ordinal) && !ogrTip.Contains("★", StringComparison.Ordinal)
                && hieTip.Contains("Not unlocked yet", StringComparison.Ordinal) && hieTip.Contains("magic damage", StringComparison.Ordinal));
            Check($"reincarnation: a gains card leads with WHO it is about — a band with the name at 15 and class or race + code ({rv.NameBandForTest("RNG")} · {rv.NameBandForTest("ERU")})",
                rv.NameBandForTest("RNG") == "CLASS · RNG 9.5 | Ranger 15" && rv.NameBandForTest("ERU") == "RACE · ERU 9.5 | Erudite 15");
            // What you have now (owner, 26 Nov: "the sum of bonus for the completed reincarnations").
            string At(string code, int rank) => Reincarnation.EffectAt(Reincarnation.AbilityOf(code)!, rank);
            Check($"reincarnation: a passive at its rank reads as one sentence — the wiki's rank-I figure swapped for yours; a value that says what it is stands alone (WEF II: {At("WEF", 2)})",
                At("SHD", 2) == "Increases the damage of your casted instant duration lifetap spells by 6%" && At("SHD", 1).EndsWith("by 3%", StringComparison.Ordinal)
                && At("OGR", 3) == "Increases your chance to resist any stun by 30%" && At("DEF", 2) == "Reduces incoming fire damage by 6%" && At("BAR", 2) == "Reduces incoming cold damage by 6%"
                && At("GNM", 2) == "Grants you an additional 20% chance to resist charm and mesmerization spells"
                && At("WEF", 2) == "Increases the range of your spells and ranged attacks by 20 units" && At("HFL", 3).EndsWith("by 45%", StringComparison.Ordinal)
                && At("IKS", 2) == "+4 HP Gen +10 AC" && At("ERU", 3) == "+6 Mana gen" && At("FRG", 1) == "+1 HP gen + 10% Jump Power"
                && At("ROG", 1) == "Increases the damage of activated skill abilities by 3%" && At("HUM", 2) == "Increases your base stat caps by 10"
                && Reincarnation.Classes.Concat(Reincarnation.Races).All(c => Enumerable.Range(1, 3).All(r => At(c, r).Length > 0 && !At(c, r).Contains("This passive", StringComparison.Ordinal))));
            var nowState = new Reincarnation(null).For("n", trio);
            var none = Reincarnation.Summarize(nowState);
            nowState.SetCount("SHD", 3); nowState.SetCount("WAR", 1); nowState.SetCount("IKS", 2); nowState.SetCount("TRL", 1); nowState.SetCount("FRG", 3); nowState.SetCount("HUM", 1); nowState.SetCount("HEF", 2);
            var some = Reincarnation.Summarize(nowState);
            foreach (string c in Reincarnation.Classes) if (nowState.Count(c) == 0) nowState.SetCount(c, 1);
            nowState.SetCount("WAR", 5); // a fourth and fifth run earn no fourth rank
            var all = Reincarnation.Summarize(nowState);
            Check($"reincarnation: what you have now — nothing at first; then each finished line at its rank, the third rank's activated ability, HP regen and stat caps added up over the races that give them; Completionist once every class has a rank ({string.Join(" | ", some.Totals)})",
                none.Passives.Count == 0 && none.Activated.Count == 0 && none.Totals.Count == 0 && none.CompletionistRank == 0
                && some.Passives.Count == 7 && some.Passives[0] is { Code: "SHD", Rank: 3 } && some.Activated.Count == 1 && some.Activated[0].Active == "Drain Touch"
                && some.Totals.Count == 2 && some.Totals[0].StartsWith("Hit point regeneration +10 in all", StringComparison.Ordinal) && some.Totals[0].Contains("Iksar +4", StringComparison.Ordinal)
                && some.Totals[1].StartsWith("Base stat caps +11 in all", StringComparison.Ordinal) && some.CompletionistRank == 0
                && all.CompletionistRank == 1 && all.Completionist == "Increases the damage of your melee by 1%"
                && all.Passives.First(x => x.Code == "WAR") is { Rank: 3, Effect: "Reduces incoming melee damage by 6%" } && all.Activated.Count == 2);
            // The stat sheet (owner, 26 Nov: "list all the bonuses … highlight (gold) once gained … more like a stat sheet").
            var sheetDefs = Reincarnation.StatSheet;
            var givers = sheetDefs.SelectMany(d => d.Sources.Select(x => x.Code)).ToHashSet();
            var blank = Reincarnation.Sheet(new Reincarnation(null).For("blank", trio));
            var mixed = Reincarnation.Sheet(nowState); // every class a rank, SHD 3, WAR 5, IKS 2, TRL 1, FRG 3, HUM 1, HEF 2
            Reincarnation.StatRow Row(IReadOnlyList<Reincarnation.StatRow> rows, string label) => rows.First(r => r.Def.Label == label);
            Check($"reincarnation: the stat sheet has a line for every bonus — {sheetDefs.Count} stats from all 16 classes, all 16 races and Completionist, each with a figure at every rank; nothing gained reads as nothing",
                sheetDefs.Count == 34 && Reincarnation.Classes.All(givers.Contains) && Reincarnation.Races.All(givers.Contains) && givers.Contains(Reincarnation.EveryClass) && givers.Count == 33
                && sheetDefs.All(d => d.Sources.All(x => Reincarnation.RankNumbers(x.Code, x.Index) is { Length: 3 } f && f[0] > 0 && f[1] > f[0] && f[2] > f[1]))
                && blank.Count == 34 && blank.All(r => r.Have == 0 && r.Max > 0) && string.Join("/", Reincarnation.RankNumbers("IKS", 1)) == "5/10/15" && string.Join("/", Reincarnation.RankNumbers("KRN", 1)) == "10/20/30");
            Check($"reincarnation: a stat adds up its givers — HP regen {Row(mixed, "Hit point regeneration").HaveText} of {Row(mixed, "Hit point regeneration").MaxText}, stat caps {Row(mixed, "Base stat caps").HaveText} of {Row(mixed, "Base stat caps").MaxText}; what goes down wears a minus",
                Row(mixed, "Hit point regeneration") is { Have: 10, Max: 18, Parts.Count: 3 } && Row(mixed, "Base stat caps") is { Have: 11, Max: 24 }
                && Row(mixed, "Lifetap spell damage") is { HaveText: "+9%", MaxText: "+9%" } && Row(mixed, "Melee damage taken") is { HaveText: "−6%", MaxText: "−6%" }
                && Row(mixed, "Armor class") is { HaveText: "+10", MaxText: "+15" } && Row(mixed, "Jump power") is { HaveText: "+30%" } && Row(mixed, "All resists") is { Have: 6, Max: 9 }
                && Row(mixed, "Melee damage") is { HaveText: "+1%", MaxText: "+3%" } && Row(mixed, "Dodge chance") is { Have: 2, Max: 6 } && Row(mixed, "Spell & ranged range") is { Have: 0, MaxText: "+30 units" });
            string regenTip = rv.SourcesTextForTest("Hit point regeneration"), stunTip = rv.SourcesTextForTest("Stun resist chance"), compTip = rv.SourcesTextForTest("Melee damage");
            Check($"reincarnation: the page shows the whole sheet — every stat and all 16 abilities, the gained ones with their figure — and a line's mouse-over names its givers ({rv.NowLines.Count} lines)",
                rv.NowLines.Count == 51 && rv.NowLines.Contains("Lifetap spell damage: +6% of +9%") && rv.NowLines.Contains("Stun resist chance: +20% of +30%")
                && rv.NowLines.Contains("Melee damage taken: −2% of −6%") && rv.NowLines.Contains("Dodge chance: — of +6%") && rv.NowLines.Contains("Hit point regeneration: — of +18")
                && rv.NowLines.Contains("★ Drain Touch: 2 / 3") && rv.NowLines.Contains("★ Thrash: 1 / 3") && rv.NowLines.Count(l => l.StartsWith("★", StringComparison.Ordinal)) == 16
                && regenTip.StartsWith("Hit point regeneration: nothing yet of +18", StringComparison.Ordinal) && regenTip.Contains("Froglok", StringComparison.Ordinal) && regenTip.Contains("Iksar", StringComparison.Ordinal) && regenTip.Contains("Troll", StringComparison.Ordinal)
                && regenTip.Contains("Gives +0 of its +9 to this line.", StringComparison.Ordinal)
                && stunTip.StartsWith("Stun resist chance: +20% of +30%", StringComparison.Ordinal) && stunTip.Contains("Ogre", StringComparison.Ordinal) && !stunTip.Contains("to this line", StringComparison.Ordinal)
                && compTip.Contains("Completionist — not yet", StringComparison.Ordinal) && compTip.Contains("+1% / +2% / +3%", StringComparison.Ordinal));
            // Where it sits (owner, 26 Nov: on top of the progress it would push the pips down): a fourth column when
            // the page is wide, the right card's second face when it is not.
            bool narrow = rv.LayoutForTest == "tabs" && rv.RightShownForTest == "progress";
            rv.ShowRightForTest("now");
            narrow &= rv.RightShownForTest == "now" && rv.NowLines.Count == 51 && rv.RowCountForTest == 48;
            rv.ShowRightForTest("progress");
            rv.SetWideForTest(true);
            bool four = rv.LayoutForTest == "four" && rv.RightShownForTest == "both" && rv.NowLines.Count == 51 && rv.RowCountForTest == 48;
            rv.SetWideForTest(false);
            Check("reincarnation: what you have now sits beside the progress — a fourth column from 1380 px of page, a Progress | Have now switch in the right card below that",
                narrow && four && rv.LayoutForTest == "tabs" && !Views.ReincarnationView.IsWide(1379) && Views.ReincarnationView.IsWide(1380));
            Check($"reincarnation: the sheet's eight sections are headed in teal, not the card's faintest ink ({string.Join(" · ", rv.GroupHeadsForTest.Select(h => h.Split(' ')[0]))})",
                rv.GroupHeadsForTest.Count == 8 && rv.GroupHeadsForTest[0] == "EVERY REINCARNATION #FF4FC3F7" && rv.GroupHeadsForTest[1] == "OFFENSE #FF4FC3F7"
                && rv.GroupHeadsForTest.All(h => h.EndsWith("#FF4FC3F7", StringComparison.Ordinal)) && rv.GroupHeadsForTest[7].StartsWith("ACTIVATED ABILITIES", StringComparison.Ordinal));
            // The page asks for no levels any more (owner, 26 Dec): every run reads as a full levelling, the pill is
            // what the run LEAVES (27 Nov), no row is green.
            {
                var rp = rv.PlanForTest!;
                bool plain = rv.PlanCellsForTest.Count == 48 && rv.PlanCellsForTest.All(c => c.StartsWith("1→55 +", StringComparison.Ordinal)) && rv.GreenRowsForTest == 0;
                bool afterPills = rv.PlanAfterForTest.Count == 48 && rv.PlanAfterForTest[0] == "+10%" && rv.PlanAfterForTest[1] == "+20%"
                    && rp.Runs.Select(r => "+" + Views.ReincarnationView.AfterOf(r) + "%").SequenceEqual(rv.PlanAfterForTest)
                    && rp.Runs.All(r => Views.ReincarnationView.AfterOf(r) == r.Penalty + 10)
                    && Views.ReincarnationView.AfterSetBy(rp.Runs[0]).SequenceEqual(new[] { "SHD", "SHM", "ENC", "OGR" })
                    && rp.Runs.All(r => Views.ReincarnationView.AfterSetBy(r).Count >= 1);
                string tip = rv.PlanRowTipForTest(1), tile = rv.TileLines[4], soft = rv.NowLines[0];
                Check($"reincarnation: with no levels asked every run is a 1→55, the pill what it leaves, and a row's mouse-over what the four carry afterwards ({tile} · {soft})",
                    plain && afterPills
                    && tip.Contains("First: level 1 → 55 at +0% XP", StringComparison.Ordinal) && tip.Contains("Then (the pill): ", StringComparison.Ordinal) && tip.Contains("OGR +10%", StringComparison.Ordinal)
                    && tile.Contains("the community sheet", StringComparison.Ordinal) && soft.StartsWith("Stat soft caps: +", StringComparison.Ordinal) && soft.EndsWith("11 per run", StringComparison.Ordinal));
            }
            // A stat line lights its givers (owner, 27 Nov: "when i mouse over a stat in the side panel it highlights
            // the class/race pill related to it"): the order chip, the progress row and every run of the road.
            {
                int Runs(string code) => rv.PlanForTest!.Runs.Count(r => r.Race == code || r.Classes.Contains(code));
                rv.SetWideForTest(true);
                string rest = rv.PillLookForTest("RNG");
                rv.HoverStatForTest("Chance to hit");
                var one = rv.LitForTest; string hot = rv.PillLookForTest("RNG");
                rv.HoverStatForTest("Hit point regeneration");   // the next line takes over without a leave
                var three = rv.LitForTest;
                rv.HoverStatForTest("Melee damage");             // Completionist stands for every class
                var litAll = rv.LitForTest;
                rv.HoverStatForTest("★ Drain Touch");
                var ability = rv.LitForTest;
                rv.LeaveStatForTest();
                bool litBack = rv.LitForTest.Count == 0 && rv.PillLookForTest("RNG") == rest;
                rv.SetWideForTest(false); rv.ShowRightForTest("now");   // the narrow page's Have now face: no progress rows to light
                rv.HoverStatForTest("Chance to hit");
                var narrowLit = rv.LitForTest;
                rv.LeaveStatForTest(); rv.ShowRightForTest("progress");
                Check($"reincarnation: a stat line lights its givers' pills — order chip, progress row and every run ({string.Join(" ", one.Select(kv => kv.Key + "×" + kv.Value))} · {string.Join(" ", three.Select(kv => kv.Key + "×" + kv.Value))} · {litAll.Count} classes · {rest} → {hot}); leaving puts them back",
                    Runs("RNG") >= 3 && one.Count == 1 && one["RNG"] == Runs("RNG") + 1 + rv.LeftChipsForTest("RNG") && rv.LeftChipsForTest("RNG") >= 2 && hot != rest && hot.EndsWith("#FFFFFFFF", StringComparison.Ordinal)
                    && three.Count == 3 && new[] { "FRG", "IKS", "TRL" }.All(c => three.TryGetValue(c, out int n) && n == Runs(c) + 1 + rv.LeftChipsForTest(c))
                    && litAll.Count == 16 && Reincarnation.Classes.All(c => litAll.TryGetValue(c, out int n) && n == Runs(c) + 1 + rv.LeftChipsForTest(c))
                    && ability.Count == 1 && ability["SHD"] == Runs("SHD") + 1 + rv.LeftChipsForTest("SHD")
                    && litBack && narrowLit.Count == 1 && narrowLit["RNG"] == Runs("RNG") + rv.LeftChipsForTest("RNG") && rv.LitForTest.Count == 0);
            }
            var spill = Reincarnation.Classes.Concat(Reincarnation.Races).Where(c => !rv.GainsFitForTest(c)).ToList();
            Check($"reincarnation: no mouse-over runs off its card — long rank values (Iksar, Kerran, Froglok) wrap onto rows of their own{(spill.Count > 0 ? " — spilling: " + string.Join(", ", spill) : "")}",
                spill.Count == 0);
        }
        // Every page twice, in and out of order (owner, 29 Sep: the second Resists visit threw
        // "Specified element is already the logical child of another element").
        bool twice = true;
        try { foreach (var pg in new[] { "res", "races", "res", "eff", "races", "inv", "eff", "home", "res", "ts", "races", "fx", "charms", "fx", "home", "charms", "fx", "reinc", "races", "reinc" }) tw.ShowPage(pg); }
        catch (Exception ex) { twice = false; Log.Warn("tools revisit: " + ex.Message); }
        Check("tools: every page opens again after another — the cached tools move between frames", twice && tw.RacesForTest is { RowCount: 6 });
        tw.Close();
    }

    /// <summary>BiS finder pools (28 Sep): HP and mana scored as the stat points they equal.</summary>
    private static void BisPoolChecks(Action<string, bool> Check)
    {
        var sk = BisFinder.RatesFor(new[] { "SHD", "SHM", "ENC" }, 50);
        var war60 = BisFinder.RatesFor(new[] { "WAR" }, 60);
        var wiz25 = BisFinder.RatesFor(new[] { "WIZ" }, 25);
        var war = BisFinder.RatesFor(new[] { "WAR" }, 50);
        Check("bis: pool rates from eqlwiki — SHD/SHM/ENC at 50: 1 STA = 3.8 HP (SHD), 1 INT/WIS ≈ 9.4 mana; WAR at 60 = 6 HP; a level-25 WIZ = 1 HP",
            sk is { HpPerSta: 3.8, HpClass: "SHD", ManaStats: "INT/WIS" } && Math.Abs(sk.ManaPerPoint - 9.42) < 0.01
            && war60.HpPerSta == 6.0 && wiz25.HpPerSta == 1.0 && Math.Abs(BisFinder.RatesFor(new[] { "SHD" }, 55).HpPerSta - 4.5) < 0.01);
        Check("bis: a warrior has no mana class — mana scores nothing", war is { ManaStats: "", ManaPerPoint: 0 } && war.Points("MP", 100) == 0);
        var hpItem = new Dictionary<string, int> { ["HP"] = 50 };
        var staItem = new Dictionary<string, int> { ["STA"] = 10 };
        var prio = new[] { "HP", "STA", "INT" };
        double hp = BisFinder.Score(hpItem, prio, 0, sk), sta = BisFinder.Score(staItem, prio, 0, sk);
        Check("bis: +50 HP is ~13 STA points for a SHD at 50, not 50 — it no longer buries +10 STA five to one",
            Math.Abs(hp - 2 * 50 / 3.8) < 0.01 && sta == 15 && BisFinder.Score(hpItem, prio) == 100);
        Check("bis: the other-stats tail uses the same rates",
            Math.Abs(BisFinder.Score(new Dictionary<string, int> { ["MP"] = 94 }, new[] { "AC", "", "" }, 1, sk) - 94 / 9.42) < 0.01);
    }

    /// <summary>Spell efficiency (25 Sep): the rank rules, the chained cycle, the
    /// log learner's dedupe, the rows the tab ranks.</summary>
    private static void EfficiencyChecks(Action<string, bool> Check)
    {
        var lib = new SpellLibrary(new ConfigService());
        SpellLibrary.Spell S(string n) => lib.Spells.First(x => x.Name == n);
        var flame = S("Flame Shock"); var boil = S("Boil Blood"); var spear = S("Spear of Pain"); var light = S("Light Healing");
        Check("eff: the wiki numbers ride the library — Flame Shock 175 fire for 65 mana, 2.5 s; Boil Blood 67 × 7 ticks, fire −100",
            flame is { Mana: 65, Hit: 175, Resist: "Fire", CastSec: 2.5 } && boil is { Tick: 67, Ticks: 7, Resist: "Fire", ResistMod: -100 }
            && lib.Spells.Count(SpellEfficiency.Rankable) > 300);
        var fx = SpellEfficiency.AtRank(flame, 10);
        var bx = SpellEfficiency.AtRank(boil, 10);
        Check("eff: rank X — a nuke +60 % damage for −20 % mana (2× per mana); a DoT +30 % a tick over +50 % ticks (≈2.4×)",
            Math.Abs(fx.Total - 280) < 0.01 && Math.Abs(fx.Mana - 52) < 0.01 && Math.Abs(fx.Cast - 2.0) < 0.01
            && Math.Abs(bx.Total - 67 * 1.3 * 7 * 1.5) < 0.01 && Math.Abs(bx.Total / bx.Mana / (469.0 / 136) - 2.4375) < 0.01
            && Math.Abs(SpellEfficiency.AtRank(light, 5).Total - 65 * 1.15) < 0.01 && SpellEfficiency.AtRank(flame, 0).Total == 175);
        Check("eff: chained, a 45 s reuse sinks Spear of Pain to ~7 a second; a DoT is never re-cast inside its own run",
            Math.Abs(SpellEfficiency.CycleSec(spear) - 45.5) < 0.01 && SpellEfficiency.CycleSec(boil) >= 42);

        var y = EfficiencyDemo();
        Check("eff: the learner — casts and their rank, DoT ticks, a nuke's crit, the heal as landed (640 of 702)",
            y.Of("Boil Blood") is { Casts: 12, Damage: 12 * 4 * 81, Rank: 6 } && y.Of("Spear of Disease IX") is { Casts: 12, Crits: 3, Rank: 9 }
            && y.Of("Superior Healing") is { Healing: 12 * 640, Rank: 4 } && SpellYield.RankOf("Envenomed Bolt X") == 10 && SpellYield.RankOf("Harm Touch VIII") == 8);
        y.ProcessLine("[Thu Sep 24 20:00:05 2026] You begin casting Boil Blood VI.");
        y.ProcessLine("[Thu Sep 24 19:00:00 2026] You hit a gnoll for 999 points of fire damage by Boil Blood VI.");
        Check("eff: a replayed or older line counts nothing", y.Of("Boil Blood") is { Casts: 12, Damage: 12 * 4 * 81 });
        y.ProcessLine("[Thu Sep 24 21:00:00 2026] You begin casting Boil Blood VI.");
        y.ProcessLine("[Thu Sep 24 21:00:01 2026] Your Boil Blood spell is interrupted.");
        Check("eff: an interrupted cast is taken back", y.Of("Boil Blood")!.Casts == 12);

        var dmg = SpellEfficiency.Rows(lib, y, new[] { "NEC", "SHM" }, 21, 30, healing: false, targets: 1);
        var bb = dmg.First(r => r.Spell.Name == "Boil Blood");
        var at6 = SpellEfficiency.AtRank(boil, 6);
        Check("eff: a row carries the wiki, your rank and yours — Boil Blood VI: 324 a cast of its 666 at VI",
            bb.Rank == 6 && Math.Abs(bb.RankTotal!.Value - at6.Total) < 0.01 && Math.Abs(bb.Observed!.Value - 324) < 0.01
            && Math.Abs(bb.ObservedPct!.Value - 324 / at6.Total) < 0.001 && Math.Abs(bb.ObservedPerMana!.Value - 324 / at6.Mana) < 0.001
            && !dmg.Any(r => r.Spell.Name == "Flame Shock") && dmg.All(r => r.Level is >= 21 and <= 30) && bb.Level == 28);
        var cap = SpellEfficiency.Rows(lib, y, new[] { "SHD", "SHM", "NEC" }, 1, 60, healing: false, targets: 1);
        var torpor = SpellEfficiency.Rows(lib, y, new[] { "SHM" }, 1, 60, healing: true, targets: 1).First(r => r.Spell.Name == "Torpor");
        Check("eff: a spell's rank lowers its level, one every two ranks — Torpor (60) needs rank X at 55, IV at 58, is out of reach at 54, and reads yours at 55 with rank X",
            SpellEfficiency.LevelDrop(0) == 0 && SpellEfficiency.LevelDrop(1) == 0 && SpellEfficiency.LevelDrop(2) == 1 && SpellEfficiency.LevelDrop(9) == 4 && SpellEfficiency.LevelDrop(10) == 5
            && SpellEfficiency.RankNeeded(60, 55) == 10 && SpellEfficiency.RankNeeded(58, 55) == 6 && SpellEfficiency.RankNeeded(50, 55) == 0 && SpellEfficiency.RankNeeded(60, 54) is null
            && SpellEfficiency.Reach(torpor, 55) == ("needs rank X at 55", "need") && SpellEfficiency.Reach(torpor, 58) == ("needs rank IV at 58", "need")
            && SpellEfficiency.Reach(torpor, 54) == ("out of reach at 54", "far") && SpellEfficiency.Reach(torpor, 60) == ("", "") && SpellEfficiency.Reach(torpor, 0) == ("", "")
            && SpellEfficiency.Reach(torpor with { Rank = 10 }, 55) == ("yours at 55 — rank X lowers it to 55", "ok")
            && SpellEfficiency.Reach(torpor with { Rank = 4 }, 55) == ("needs rank X at 55, yours is IV", "need"));
        Check("eff: spells run to 60 with Kunark (you stop at 55, rank lowers a spell's level) — Asystole sorts at NEC 40 and names SHD 60 too, Torpor (SHM 60) is in, level 55 opens 51–60",
            cap.All(r => r.Level <= SpellEfficiency.LevelCap) && cap.First(r => r.Spell.Name == "Asystole") is { Level: 40, ClassText: "NEC 40 · SHD 60" }
            && SpellEfficiency.Rows(lib, y, new[] { "SHM" }, 1, 60, healing: true, targets: 1).Any(r => r.Spell.Name == "Torpor" && r.Level == 60)
            && SpellEfficiency.LevelCap == 60 && SpellEfficiency.Bands.Length == 6 && SpellEfficiency.Bands[5] is { Lo: 51, Hi: 60, Label: "51–60" }
            && SpellEfficiency.BandFor(55) == 5 && SpellEfficiency.BandFor(51) == 5 && SpellEfficiency.BandFor(50) == 4 && SpellEfficiency.BandFor(28) == 2 && SpellEfficiency.BandFor(0) == 0);
        var fire = SpellEfficiency.Rows(lib, y, Array.Empty<string>(), 1, 50, false, 1, resist: "Fire");
        var aoe3 = SpellEfficiency.Rows(lib, y, Array.Empty<string>(), 1, 50, false, 3).First(r => r.Spell.Name == "Pillar of Fire");
        Check("eff: the resist filter keeps one school; 3 targets triple an AE, never a single-target nuke",
            fire.Any(r => r.Spell.Name == "Flame Shock") && fire.All(r => r.Spell.Resist == "Fire") && !fire.Any(r => r.Spell.Name == "Envenomed Bolt")
            && Math.Abs(aoe3.Total - SpellEfficiency.BaseTotal(S("Pillar of Fire")) * 3) < 0.01
            && SpellEfficiency.Rows(lib, y, Array.Empty<string>(), 1, 50, false, 3).First(r => r.Spell.Name == "Flame Shock").Total == 175);
        var heals = SpellEfficiency.Rows(lib, y, new[] { "SHM" }, 1, 50, healing: true, targets: 1);
        Check("eff: the healing list holds heals and HoTs only, Superior Healing with yours",
            heals.Count > 5 && heals.All(r => SpellEfficiency.IsHealing(r.Spell.Effect)) && heals.First(r => r.Spell.Name == "Superior Healing").Observed == 640);

        // Sub-filters (owner, 25 Sep): DD / DoT / AE; Direct / HoT / Group.
        var all50 = SpellEfficiency.Rows(lib, y, Array.Empty<string>(), 1, 50, false, 1);
        var dd = SpellEfficiency.Rows(lib, y, Array.Empty<string>(), 1, 50, false, 1, sub: "dd");
        var dot = SpellEfficiency.Rows(lib, y, Array.Empty<string>(), 1, 50, false, 1, sub: "dot");
        var ae = SpellEfficiency.Rows(lib, y, Array.Empty<string>(), 1, 50, false, 1, sub: "ae");
        Check("eff: DD / DoT / AE split the damage list — Flame Shock a DD, Boil Blood a DoT, Pillar of Fire an AE, a ticking drain a DoT",
            dd.Any(r => r.Spell.Name == "Flame Shock") && !dd.Any(r => r.Spell.Name == "Boil Blood") && dot.Any(r => r.Spell.Name == "Boil Blood")
            && ae.Any(r => r.Spell.Name == "Pillar of Fire") && !dd.Any(r => r.Spell.Name == "Pillar of Fire")
            && dot.Any(r => r.Spell.Name == "Auspice") && dd.Count + dot.Count + ae.Count == all50.Count);
        Check("eff: Direct / HoT / Group split the heals", SpellEfficiency.Rows(lib, y, Array.Empty<string>(), 1, 50, true, 1, sub: "hot").All(r => r.Spell.Effect == "Heal over time")
            && SpellEfficiency.Rows(lib, y, Array.Empty<string>(), 1, 50, true, 1, sub: "direct").Any(r => r.Spell.Name == "Light Healing"));
        Check("eff: the loadout name reads as your classes until a /who does",
            SpellEfficiency.ClassesFromName("Enc-Shm-SK") == "ENC/SHM/SHD" && SpellEfficiency.ClassesFromName("Default") == ""
            && SpellEfficiency.ClassesFromName("wiz mage cleric") == "WIZ/MAG/CLR");

        // A fresh /who beats a remembered band (owner, 28 Sep: level 21 and still 1–20).
        string whoPath = Path.Combine(Path.GetTempPath(), "eql_selftest_library_who.json");
        try { File.Delete(whoPath); } catch { /* fresh */ }
        int lvNow = 16; string combo = "DRU/BRD/WIZ";
        var ww = new Views.SpellLibraryWindow(lib, _ => { }, null, y, () => combo, () => lvNow, whoPath, () => $"Level {lvNow} {combo} · stated by /who at 14:37")
        { Left = -9000, Top = -9000, ShowActivated = false, ShowInTaskbar = false };
        ww.Show();
        ww.ShowTab("efficiency");
        int bandAt16 = ww.BandForTest;
        ww.Close();
        lvNow = 21;
        var ww2 = new Views.SpellLibraryWindow(lib, _ => { }, null, y, () => combo, () => lvNow, whoPath, () => $"Level {lvNow} {combo} · stated by /who at 14:37")
        { Left = -9000, Top = -9000, ShowActivated = false, ShowInTaskbar = false };
        ww2.Show();
        Check("eff: a new level moves the remembered band (16 → 1–20, 21 → 21–30) and the USING line names the /who",
            bandAt16 == 1 && ww2.BandForTest == 2 && ww2.WhoLine.Contains("Level 21 DRU/BRD/WIZ · stated by /who at 14:37", StringComparison.Ordinal));
        combo = "SHD/SHM/ENC";
        ww2.ShowTab("efficiency");
        Check("eff: a new combo relights the class chips", ww2.EffRowsForTest.All(r => r.ClassText.Split(" · ").All(p => p.StartsWith("SHD") || p.StartsWith("SHM") || p.StartsWith("ENC"))));
        ww2.Close();
        try { File.Delete(whoPath); } catch { /* temp */ }

        string viewPath = Path.Combine(Path.GetTempPath(), "eql_selftest_library_view.json");
        try { File.Delete(viewPath); } catch { /* fresh */ }
        var wv = new Views.SpellLibraryWindow(lib, _ => { }, null, y, () => "", () => 0, viewPath) { Left = -9000, Top = -9000, ShowActivated = false, ShowInTaskbar = false };
        wv.Show();
        wv.ShowTab("efficiency");
        Check("eff: no /who and no level opens on the top band (51–60), never the heavy All",
            wv.EffRowsForTest.Count > 0 && wv.EffRowsForTest.All(r => r.Level is >= 51 and <= 60));
        wv.EffSetForTest(healing: true);
        wv.Close();
        var wv2 = new Views.SpellLibraryWindow(lib, _ => { }, null, y, () => "", () => 0, viewPath) { Left = -9000, Top = -9000, ShowActivated = false, ShowInTaskbar = false };
        wv2.Show();
        Check("eff: the tab remembers itself — reopens on Efficiency, Healing",
            wv2.EffRowsForTest.Count > 0 && wv2.EffRowsForTest.All(r => SpellEfficiency.IsHealing(r.Spell.Effect)));
        wv2.Close();
        try { File.Delete(viewPath); } catch { /* temp */ }

        var w = new Views.SpellLibraryWindow(lib, _ => { }, null, y, () => "SHD/SHM/ENC", () => 50) { Left = -9000, Top = -9000, ShowActivated = false, ShowInTaskbar = false };
        w.Show();
        w.ShowTab("efficiency");
        var painted = w.EffRowsForTest;
        Check("eff: the tab paints your combo in your level's band (41–50 at level 50), best per mana first",
            painted.Count > 5 && painted.All(r => r.Level is >= 41 and <= 50)
            && painted.Zip(painted.Skip(1)).All(p => p.First.BestPerMana >= p.Second.BestPerMana)
            && painted.Any(r => r.Spell.Name == "Envenomed Bolt" && r.Observed is not null));
        Check("eff: the verdict cards name who gets the spell and when",
            w.VerdictTexts.Count == 3 && w.VerdictTexts[0].StartsWith("MOST PER MANA  ·  " + painted.OrderByDescending(r => r.BestPerMana).First().ClassText, StringComparison.Ordinal)
            && w.VerdictTexts.Take(2).All(t => System.Text.RegularExpressions.Regex.IsMatch(t, @"·\s+[A-Z]{3} \d+")));
        Check("eff: rank 0 reads as the base spell, never a bare 0 (owner, 28 Sep)",
            SpellEfficiency.Roman(0) == "base" && SpellEfficiency.Roman(10) == "X" && !w.VerdictTexts.Any(t => t.Contains(" at 0", StringComparison.Ordinal)));
        w.Close();
    }

    /// <summary>Race unlocks (22 Sep): the dump parsers, the live standing math, the
    /// mob → faction learning, the tracked-race gate for the helper card.</summary>
    private static void RaceChecks(Action<string, bool> Check)
    {
        var d0 = new DateTime(2026, 9, 22, 22, 14, 0);
        string L(int sec, string body) => $"[{d0.AddSeconds(sec).ToString("ddd MMM d HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)}] {body}";
        var book = RaceDemo(d0);
        var races = book.Views();
        Check("races: six races parse — done first, then progress; classes stay out",
            races.Count == 6 && races.Take(3).All(r => r.Done) && races[3].Name == "Human (Qeynos)" && races[4].Name == "High Elf" && races[5].Name == "Kerran"
            && !races.Any(r => r.Name == "Bard"));
        var ogre = races.First(r => r.Name == "Ogre"); var half = races.First(r => r.Name == "Half Elf"); var kerran = races.First(r => r.Name == "Kerran");
        Check("races: notes — YOU for the born race, AUTO for Half Elf, TASK for Kerran",
            ogre.Note == "YOU" && ogre.CountText == "YOU" && half.Note == "AUTO" && half.DependsOn == "Human or Wood Elf" && kerran.Task == "Aid the Kerrans of Kerra Isle" && kerran.CountText == "TASK");
        var qey = races.First(r => r.Name == "Human (Qeynos)");
        Check("races: standings from the dump — 1,994/2,000 with 6 to go, done flags from the achievement, an unknown faction reads unknown",
            qey.DoneCount == 2 && qey.Factions.First(f => f.Name == "Guards of Qeynos") is { Standing: 1994, Max: 2000, ToGo: 6, Done: true }
            && qey.Factions.First(f => f.Name == "Corrupt Qeynos Guard") is { Known: false, Standing: 0, Max: 2000 });
        var hie = races.First(r => r.Name == "High Elf");
        Check("races: a negative standing — −380 with 2,380 to max, the bar reads negative",
            hie.Factions.First(f => f.Name == "Keepers of the Art") is { Standing: -380, ToGo: 2380, Negative: true, Done: false } && Math.Abs(hie.Progress - 2.0 / 3) < 0.01);

        // The log: a line BEFORE the dump is already inside it; lines after move the standing.
        book.ProcessLine(L(-3600, "You have slain a gnoll!"), live: false);
        book.ProcessLine(L(-3600, "Your faction standing with Guards of Qeynos has been adjusted by 5."), live: false);
        Check("races: a faction line older than the dump moves nothing but teaches the mob",
            book.Standing("Guards of Qeynos") == 1994 && book.SourcesOf("Guards of Qeynos") is [{ Mob: "a gnoll", Hit: 5, Count: 1 }]);
        string hits = ""; book.FactionHit += (f, n, m) => hits += $"{f}:{n}:{m};";
        string maxed = ""; book.FactionMaxed += f => maxed += f + ";";
        book.SetTracked("Human (Qeynos)", true);
        book.ProcessLine(L(60, "You have slain a gnoll elite!"));
        book.ProcessLine(L(60, "Your faction standing with Guards of Qeynos has been adjusted by 5."));
        book.ProcessLine(L(60, "Your faction standing with Sabertooths of Blackburrow has been adjusted by -5."));
        Check("races: a live hit after the dump moves the standing, names the mob, and only the race's factions reach the tracked gate",
            book.Standing("Guards of Qeynos") == 1999 && hits.StartsWith("Guards of Qeynos:5:a gnoll elite;") && book.TrackedRaceOf("Guards of Qeynos") == "Human (Qeynos)"
            && book.TrackedRaceOf("Sabertooths of Blackburrow") is null && book.TrackedRaceOf("Keepers of the Art") is null
            && book.EstimateKills("Guards of Qeynos") == 1);
        book.ProcessLine(L(60, "You have slain a gnoll elite!"), live: false);
        book.ProcessLine(L(60, "Your faction standing with Guards of Qeynos has been adjusted by 5."), live: false);
        book.ProcessLine(L(60, "Your faction standing with Sabertooths of Blackburrow has been adjusted by -5."), live: false);
        Check("races: the same line replayed is deduped", book.Standing("Guards of Qeynos") == 1999 && book.Standing("Sabertooths of Blackburrow") == -5);
        book.ProcessLine(L(120, "You have slain a gnoll elite!"));
        book.ProcessLine(L(120, "Your faction standing with Guards of Qeynos has been adjusted by 5."));
        book.ProcessLine(L(180, "You have slain a gnoll elite!"));
        book.ProcessLine(L(180, "Your faction standing with Guards of Qeynos could not possibly get any better."));
        Check("races: the cap line marks MAXED once, and the standing never exceeds the max",
            maxed == "Guards of Qeynos;" && book.IsMaxed("Guards of Qeynos") && book.ViewOf("Guards of Qeynos").Done && book.ViewOf("Guards of Qeynos").ToGo == 0);
        book.ProcessLine(L(200, "Your faction standing with Guards of Qeynos could not possibly get any better."));
        Check("races: …once", maxed == "Guards of Qeynos;");
        book.SetTracked("Human (Qeynos)", false);
        Check("races: untracking silences the gate", book.TrackedRaceOf("Guards of Qeynos") is null && book.RaceOf("Guards of Qeynos") == "Human (Qeynos)");
        // Johan's Dwarf night (5 Oct): hand-ins to an NPC moved three factions by +5 a time, then the game printed
        // "You have completed achievement: <faction>" ×3 and "… Race Unlock - Dwarf" — the panel still read 1/3.
        {
            string said = ""; book.FactionMaxed += f => said += f + ";";
            book.ProcessLine(L(300, "Trantor Everhot says, 'Great! I did not have the time to get down to Irontoe's today. Here. Like I said.'"));
            book.ProcessLine(L(300, "Your faction standing with Corrupt Qeynos Guard has been adjusted by 5."));
            Check("races: a hand-in's faction hit names the NPC who spoke as its source",
                book.SourcesOf("Corrupt Qeynos Guard") is [{ Mob: "Trantor Everhot (hand-in)", Hit: 5, Count: 1 }] && book.Standing("Corrupt Qeynos Guard") == 5);
            book.ProcessLine(L(301, "You have completed achievement: Corrupt Qeynos Guard"));
            book.ProcessLine(L(301, "You have completed achievement: Level 25"));
            Check("races: the faction achievement line maxes the faction — whatever the dump's 2,000 said — and says so once",
                book.IsMaxed("Corrupt Qeynos Guard") && book.ViewOf("Corrupt Qeynos Guard") is { Done: true, CappedBelowMax: true } && said == "Corrupt Qeynos Guard;" && !book.IsMaxed("Level 25"));
            book.ProcessLine(L(301, "You have completed achievement: Corrupt Qeynos Guard"));
            Check("races: …once", said == "Corrupt Qeynos Guard;");
            // (Its third faction just got achieved, so the race reads DONE by its factions already — the unlock line is the game's own word for it.)
            book.ProcessLine(L(302, "You have completed achievement: Race Unlock - Human (Qeynos)"));
            Check("races: the Race Unlock line marks the race DONE ahead of the next achievements dump, and it persists",
                book.View("Human (Qeynos)")!.Done && book.IsUnlocked("Human (Qeynos)") && !book.IsUnlocked("High Elf") && book.View("Human (Qeynos)")!.CountText == "DONE");
            string rbPath = Path.Combine(Path.GetTempPath(), "eql_selftest_races_ach.json");
            try { File.Delete(rbPath); } catch { /* fresh */ }
            var b2 = new RaceBook(null, rbPath);
            b2.ProcessLine(L(400, "You have completed achievement: Race Unlock - Dwarf"), live: false);
            b2.ProcessLine(L(400, "You have completed achievement: Kazon Stormhammer"), live: false); // no dump loaded: not a known race's faction yet — ignored, honestly
            var b3 = new RaceBook(null, rbPath);
            Check("races: an unlock learned on a replay survives a restart", b3.IsUnlocked("Dwarf") && !b3.IsMaxed("Kazon Stormhammer"));
            try { File.Delete(rbPath); } catch { /* temp */ }
        }
        var parsed = FactionDumps.ParseClasses("Untapped Potential: Classes\nI\tClass Unlock - Bard\nI\t\tGet maximum faction with League of Antonican Bards.\n");
        Check("races: the classes section parses with the same reader", parsed is [{ Name: "Bard", Factions: [{ Faction: "League of Antonican Bards" }] }]);
        Check("races: config default — the helper card on", new Models.AppConfig().Overlay.FactionHelperVisible);

        // Owner, 25 Sep (Dark Elf on an Ogre): the game caps Dark Bargainers at
        // −220, far under the dump's 2,000 — MAXED is YOUR ceiling, remembered.
        string capPath = Path.Combine(Path.GetTempPath(), "eql_selftest_races_caps.json");
        try { File.Delete(capPath); } catch { /* fresh */ }
        const string delAch = "Untapped Potential: Races\nI\tRace Unlock - Dark Elf\nI\t\tGet maximum faction with Dark Bargainers.\nI\t\tGet maximum faction with Dreadguard Outer.\nI\t\tGet maximum faction with Dreadguard Inner.\n";
        const string delFac = "ID\tName\tStandingValue\tPointsToMax\n236\tDark Bargainers\t-240\t2240\n334\tDreadguard Outer\t-1590\t3590\n370\tDreadguard Inner\t-400\t2400\n";
        var del = new RaceBook(null, capPath);
        del.LoadDumpText(delFac, delAch, d0, d0);
        del.SetTracked("Dark Elf", true);
        string delHits = ""; del.FactionHit += (f, n, m) => delHits += $"{f}:{n}:{m};";
        for (int i = 0; i < 4; i++)
        {
            del.ProcessLine(L(100 + i * 30, "A Dreadguard has been slain by Jobtik!"));
            del.ProcessLine(L(100 + i * 30, "Your faction standing with Dark Bargainers has been adjusted by 5."));
            del.ProcessLine(L(100 + i * 30, "Your faction standing with Dreadguard Outer has been adjusted by 5."));
        }
        del.ProcessLine(L(300, "a Dreadguard has been slain by Jobtik!"));
        del.ProcessLine(L(300, "Your faction standing with Dark Bargainers could not possibly get any better."));
        del.ProcessLine(L(300, "Your faction standing with Dreadguard Outer has been adjusted by 5."));
        var db = del.ViewOf("Dark Bargainers");
        Check("races: a pet's kill teaches the mob, the live hits move the standing and reach the card's gate",
            del.Standing("Dreadguard Outer") == -1565 && del.SourcesOf("Dreadguard Outer") is [{ Mob: "a Dreadguard", Hit: 5, Count: 5 }]
            && delHits.Contains("Dreadguard Outer:5:a Dreadguard;") && del.TrackedRaceOf("Dreadguard Outer") == "Dark Elf");
        Check("races: the cap line makes −220 YOUR ceiling — MAXED, capped under the dump's max",
            db is { Done: true, Standing: -220, Max: 2000, CappedBelowMax: true, Cap: -220 } && !del.ViewOf("Dreadguard Outer").Done);
        var del2 = new RaceBook(null, capPath);
        del2.LoadDumpText(delFac.Replace("-240\t2240", "-220\t2220"), delAch, d0.AddHours(1), d0.AddHours(1));
        Check("races: the learned cap survives a restart and a fresh dump — still MAXED",
            del2.ViewOf("Dark Bargainers") is { Done: true, CappedBelowMax: true } && del2.CapOf("Dark Bargainers") == -220);
        try { File.Delete(capPath); } catch { /* temp */ }

        // Owner, 3 Dec: "when turning in 4 items at a time (each item gives a faction hit) it only catches 1 of 4".
        // The rig log, 2 Sep 23:13: four Lion Meat Shipments to Teria O`Danos — four identical faction lines in one second.
        var twins = new RaceBook(null);
        twins.LoadDumpText(delFac, delAch, d0, d0);
        const string twinHit = "Your faction standing with Dreadguard Inner has been adjusted by 5.";
        twins.ProcessLine(L(500, "Teria O`Danos says, 'Thank you, friend.'"));
        for (int i = 0; i < 4; i++) twins.ProcessLine(L(500, twinHit));
        Check("races: four identical hits in one second are four hits — a four-item hand-in moves the standing by all of them",
            twins.Standing("Dreadguard Inner") == -380 && twins.SourcesOf("Dreadguard Inner") is [{ Mob: "Teria O`Danos (hand-in)", Hit: 5, Count: 4 }]);
        for (int i = 0; i < 4; i++) twins.ProcessLine(L(500, twinHit), live: false);
        Check("races: …and a replay of that second adds nothing", twins.Standing("Dreadguard Inner") == -380);
        for (int i = 0; i < 2; i++) twins.ProcessLine(L(510, twinHit), live: false);
        for (int i = 0; i < 4; i++) twins.ProcessLine(L(510, twinHit));
        Check("races: a hand-in the replay read half of is made whole by the live feed", twins.Standing("Dreadguard Inner") == -360);
        for (int i = 0; i < 2; i++) twins.ProcessLine(L(520, twinHit));
        for (int i = 0; i < 4; i++) twins.ProcessLine(L(520, twinHit), live: false);
        for (int i = 0; i < 2; i++) twins.ProcessLine(L(520, twinHit));
        Check("races: …and one the live feed is in the middle of, by the replay — the feed's last two are not counted again",
            twins.Standing("Dreadguard Inner") == -340);
        twins.ProcessLine(L(530, twinHit)); twins.ProcessLine(L(530, twinHit));
        twins.ProcessLine(L(530, twinHit.Replace("by 5.", "by 10.")));
        Check("races: different amounts in one second each count", twins.Standing("Dreadguard Inner") == -320);
        twins.LoadDumpText(delFac.Replace("-400\t2400", "-340\t2340"), null, d0.AddSeconds(525));
        Check("races: a fresh dump absorbs the hits up to its stamp and keeps the ones after it on top",
            twins.Standing("Dreadguard Inner") == -320 && twins.Standing("Dreadguard Outer") == -1590);
        for (int i = 0; i < 4; i++) twins.ProcessLine(L(500, twinHit), live: false);
        Check("races: …and a replay of what the dump already holds stays out", twins.Standing("Dreadguard Inner") == -320);
        // Catch-up pressed twice on a day whose only faction lines are one hand-in: the lines between end the count.
        for (int pass = 0; pass < 2; pass++)
        {
            twins.ProcessLine(L(529, "You say, 'Hail, Teria O`Danos'"), live: false);
            twins.ProcessLine(L(530, twinHit), live: false); twins.ProcessLine(L(530, twinHit), live: false);
        }
        Check("races: two replays in a row over one hand-in — any other line between them starts the count over", twins.Standing("Dreadguard Inner") == -320);
    }

    /// <summary>Tradeskill helper (21 Sep): the wiki data, the combine engine
    /// on the 13 Aug Blacksmithing lines, the sourcing verdicts.</summary>
    private static void TradeskillChecks(Action<string, bool> Check)
    {
        var data = new TradeskillData();
        Check("ts: nine skills load, each with a ladder, and a hundred-odd recipes",
            data.Skills.Count == 9 && data.Skills.All(s => s.Steps.Any()) && data.RecipeCount > 100);
        var skull = data.RecipeFor("Skull Ale");
        Check("ts: Skull Ale — trivial 151, a dropped skull that returns, bought spices",
            skull is { Trivial: 151 }
            && skull.Ingredients.Any(i => i.Item.Equals("Cyclops skull", StringComparison.OrdinalIgnoreCase) && i.Source == "drop" && i.Returned)
            && skull.Ingredients.Any(i => i.Item == "Spices" && i.Source == "vendor"));
        Check("ts: sourcing — Skull Ale is FARM 1, Short Beer is ALL BOUGHT",
            data.SourcingOf(skull!).Tag == "FARM 1" && data.SourcingOf(data.RecipeFor("Short Beer")!).AllBought);
        Check("ts: a made ingredient inherits its chain — Batwing Pie's dough needs an egg",
            !data.SourcingOf(data.RecipeFor("Batwing Pie")!).AllBought);
        Check("ts: Jewelry Making is the game's name for Jewelcrafting", data.Find("Jewelry Making")?.Name == "Jewelcrafting");
        var fl = data.Find("Fletching")!;
        Check("ts: the arrow steps share a product but keep their own recipes",
            data.StepFor(fl, "CLASS 1 Wood Point Arrow", 40) is { To: 56 } && data.StepFor(fl, "CLASS 1 Wood Point Arrow", 5) is { To: 16 }
            && data.RecipeFor(data.StepFor(fl, "CLASS 1 Wood Point Arrow", 5)!.Recipe)!.Ingredients.Any(i => i.Item == "Large Groove Nocks"));
        Check("ts: where a drop comes from", data.WhereLine("Cyclops skull").Contains("undead cyclops"));

        var t0 = new DateTime(2026, 8, 13, 9, 12, 0);
        string L(int sec, string body) => $"[{t0.AddSeconds(sec).ToString("ddd MMM d HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)}] {body}";
        var w = new TradeskillWatch(data, null);
        w.ProcessLine(L(0, "You have entered Paineel."), live: false);
        w.ProcessLine(L(1, "You have become better at Blacksmithing! (2)"), live: false);
        w.ProcessLine(L(2, "You have become better at Bash! (120)"), live: false);
        w.ProcessLine(L(3, "You purchased 40 Small Piece of Ore from Klok Lagnoz for  21 platinum 2 gold."), live: false);
        Check("ts: a replay learns the skill, ignores Bash, remembers the vendor and its zone",
            w.ValueOf("Blacksmithing") == 2 && w.ValueOf("Bash") is null && w.Skills.Count == 1
            && w.VendorFor("Small Piece of Ore") is { Npc: "Klok Lagnoz", Zone: "Paineel" });
        Check("ts: no session until a skill is opened", w.Take(t0) is null);
        w.StartSession("Blacksmithing", t0);
        const string trivialLine = "You can no longer advance your skill from making this item.";
        string said = "";
        w.WentTrivial += prod => said += prod + ";";
        for (int i = 0; i < 4; i++)
        {
            w.ProcessLine(L(10 + i * 3, "You have fashioned the items together to create something new: Metal Bits."));
            w.ProcessLine(L(11 + i * 3, $"You have become better at Blacksmithing! ({3 + i})"));
        }
        w.ProcessLine(L(30, "You lacked the skills to fashion Metal Bits."));
        var s1 = w.Take(t0.AddSeconds(31))!;
        Check("ts: the session counts combines, ok, fails and skill-ups", s1 is { Combines: 5, Ok: 4, Fail: 1, SkillUps: 4 } && w.ValueOf("Blacksmithing") == 6);
        Check("ts: the step you are on is the product you combined, in its tier, with the next lined up",
            s1.Current is { Recipe: "Metal Bits", To: 21 } && s1.CurrentTier?.Name.StartsWith("Getting Started") == true
            && s1.Next is { Recipe: "Sheet Metal" } && !s1.Trivial && s1.TierIndex == 1 && s1.TierCount == 3);
        Check("ts: pace — 5 combines for 4 points, ~19 more to 21", s1.CombinesPerPoint is > 1.2 and < 1.3 && s1.EstimateCombines == 19);
        w.ProcessLine(L(40, "You purchased 10 Water Flask from Klok Lagnoz for  1 gold 5 silver."));
        Check("ts: session purchases add up in copper; coins print as the two big denominations",
            w.Take(t0.AddSeconds(41))!.SpentCopper == 150 && TradeskillWatch.Coins(21200) == "21p 2g" && TradeskillWatch.Coins(150) == "1g 5s" && TradeskillWatch.Coins(0) == "—");
        w.ProcessLine(L(50, trivialLine));
        w.ProcessLine(L(50, "You have fashioned the items together to create something new: Metal Bits."));
        var s2 = w.Take(t0.AddSeconds(51))!;
        Check("ts: the game's trivial line turns the step amber and says so", s2.Trivial && said == "Metal Bits;");
        w.ProcessLine(L(53, trivialLine));
        w.ProcessLine(L(53, "You have fashioned the items together to create something new: Metal Bits."));
        Check("ts: …once per recipe", said == "Metal Bits;" && w.Take(t0.AddSeconds(54))!.Trivial);
        w.ProcessLine(L(60, "You have fashioned the items together to create an alternate product: Sheet Metal."));
        var s3 = w.Take(t0.AddSeconds(61))!;
        Check("ts: a different recipe moves the step and ends the amber state", s3.Current is { Recipe: "Sheet Metal" } && !s3.Trivial && s3.Ok == 7);
        w.ProcessLine(L(70, "Sorry, but you don't have everything you need for this recipe in your general inventory."));
        Check("ts: the missing-ingredient line flags for 30 s", w.Take(t0.AddSeconds(71))!.Missing && !w.Take(t0.AddSeconds(120))!.Missing);
        // Bought and used since (4 Oct): the ledgers behind the ingredient counts, live and replayed alike.
        var mbRecipe = data.RecipeFor("Metal Bits")!;
        var oreIng = mbRecipe.Ingredients.FirstOrDefault(i => !i.Returned && i.Item.Contains("Ore", StringComparison.OrdinalIgnoreCase));
        Check("ts: bought-since counts the vendor lines after a moment — the replayed ore and the live flasks",
            w.BoughtSince("Small Piece of Ore", t0.AddSeconds(-1)) == 40 && w.BoughtSince("Small Piece of Ore", t0.AddSeconds(5)) == 0
            && w.BoughtSince("Water Flask", t0) == 10 && w.BoughtSince("water flask", t0.AddSeconds(45)) == 0);
        Check("ts: used-since charges every combine, ok or fail, by the recipe's ingredient counts — 7 Metal Bits so far",
            oreIng is null || w.UsedSince(oreIng.Item, t0) == 7 * Math.Max(1, oreIng.Count));
        // The station: a /loc within three minutes before a combine in a stationary container places it.
        w.ProcessLine(L(80, "Your Location is 100.50, -200.25, 3.10"));
        w.ProcessLine(L(85, "You have fashioned the items together to create something new: Metal Bits."));
        Check("ts: a /loc before a forge combine teaches where the forge is, per kind and zone",
            w.StationFor("Forge", "Paineel") is { Y: 100.5, X: -200.25, Z: 3.1 } st0 && st0.Way == "/way -200 101 3" && w.StationFor("Oven", "Paineel") is null && w.StationFor("Forge", "Erudin") is null
            && w.Zone == "Paineel");
        Check("ts: the stations data — a recipe's container wording maps to a station kind or to nothing you carry; Erudin's forge at /loc -1223, -249; Paineel's kiln named without a /loc",
            Stations.KindOf("Brewing Barrel") == "Brew Barrel" && Stations.KindOf("Oven or Spit") == "Oven" && Stations.KindOf("Feir`Dal Forge") == "Forge" && Stations.KindOf("Loom or Large Sewing Kit") == "Loom"
            && Stations.KindOf("Jeweler's Kit") is null && Stations.KindOf("Fletching Table") is null && Stations.KindOf("") is null
            && Stations.In("Forge", "Erudin").Any(st => st is { Y: -1223, X: -249, Note: "53" }) && Stations.In("Kiln", "Paineel").Any(st => st is { Y: null, Note: "False Idols" })
            && Stations.In("Forge", "Nowhere").Count == 0 && Stations.FoldZone("The Ruins of Old Guk 1 (Awakened)") == "The Ruins of Old Guk"
            && Stations.Way(-1223, -249) == "/way -249 -1223" && Stations.Way(-960, 36, 5) == "/way 36 -960 5"
            && Stations.In("Kiln", "East Freeport").Any(st => st is { Y: -960, X: 36, Z: 5 }) && Stations.AllStations.Count > 150);
        {
            string tsPath2 = Path.Combine(Path.GetTempPath(), "eql_selftest_ts_ledger.json");
            try { File.Delete(tsPath2); } catch { /* fresh */ }
            var w5 = new TradeskillWatch(data, null, tsPath2);
            w5.ProcessLine(L(0, "You have entered Erudin."), live: false);
            w5.ProcessLine(L(1, "You purchased 100 Frosting from Innkeep Seke for  5 platinum."), live: false);
            w5.ProcessLine(L(0, "You have entered Erudin."), live: false); // the same lines again (a merged log)
            w5.ProcessLine(L(1, "You purchased 100 Frosting from Innkeep Seke for  5 platinum."), live: false);
            w5.ProcessLine(L(2, "Your Location is -1223.4, -249.1, 53.0"), live: false);
            w5.ProcessLine(L(4, "You lacked the skills to fashion Metal Bits."), live: false);
            w5.SaveLearned();
            var w6 = new TradeskillWatch(data, null, tsPath2);
            Check("ts: the bought / used / station ledgers persist and a replayed line counts once",
                w6.BoughtSince("Frosting", t0.AddSeconds(-5)) == 100 && w6.StationFor("Forge", "Erudin") is { Y: -1223.4 } && w6.UsedSince(oreIng?.Item ?? "Small Piece of Ore", t0.AddSeconds(-5)) == (oreIng is null ? 0 : Math.Max(1, oreIng.Count)));
            // The same stack bought twice and two combines within one second (3 Dec — 65 and 10 such lines in the rig log).
            const string twoPacks = "You purchased 1 Backpack from Klok Koglin for  7 gold 1 silver 7 copper.";
            w6.ProcessLine(L(200, twoPacks)); w6.ProcessLine(L(200, twoPacks));
            w6.ProcessLine(L(210, "You lacked the skills to fashion Metal Bits.")); w6.ProcessLine(L(210, "You lacked the skills to fashion Metal Bits."));
            int usedTwins = w6.UsedSince(oreIng?.Item ?? "Small Piece of Ore", t0.AddSeconds(205));
            Check("ts: the same stack bought twice in one second is two purchases, two combines in one second are two",
                w6.BoughtSince("Backpack", t0.AddSeconds(199)) == 2 && usedTwins == (oreIng is null ? 0 : 2 * Math.Max(1, oreIng.Count)));
            w6.ProcessLine(L(199, "You have entered Erudin."), live: false);
            w6.ProcessLine(L(200, twoPacks), live: false); w6.ProcessLine(L(200, twoPacks), live: false);
            w6.ProcessLine(L(210, "You lacked the skills to fashion Metal Bits."), live: false); w6.ProcessLine(L(210, "You lacked the skills to fashion Metal Bits."), live: false);
            Check("ts: …and a replay of them adds nothing",
                w6.BoughtSince("Backpack", t0.AddSeconds(199)) == 2 && w6.UsedSince(oreIng?.Item ?? "Small Piece of Ore", t0.AddSeconds(205)) == usedTwins);
            try { File.Delete(tsPath2); } catch { /* temp */ }
        }

        var w2 = new TradeskillWatch(data, null);
        w2.SetValue("Brewing", 160);
        w2.StartSession("Brewing", t0);
        var b = w2.Take(t0)!;
        Check("ts: with no combine yet the step is the first your skill has not passed", b.Current is { Recipe: "Ginesh" } && !b.Trivial && b.Value == 160 && b.Remaining == 8);
        w2.SetValue("Brewing", 170);
        Check("ts: with no combine the step moves past what the skill has passed", w2.Take(t0)!.Current is { Recipe: "Faydwer Shaker" });
        w2.ProcessLine(L(5, "You have fashioned the items together to create something new: Ginesh."));
        Check("ts: the recipe you are combining reads trivial by skill value alone", w2.Take(t0.AddSeconds(6))! is { Current.Recipe: "Ginesh", Trivial: true });
        var w3 = new TradeskillWatch(data, null);
        w3.SetValue("Pottery", 40);
        bool set = w3.ValueOf("Pottery") == 40;
        w3.SetValue("Pottery", 0);
        Check("ts: the manual value can be set and cleared", set && w3.ValueOf("Pottery") is null);
        var w4 = new TradeskillWatch(data, null);
        w4.StartSession("Baking", t0);
        Check("ts: an unknown skill opens on the ladder's first step", w4.Take(t0) is { Value: null, Current: { Recipe: "Batwing Crunchies" } });
        Check("ts: config defaults — closed, step view, bag counts, notice spoken",
            new Models.AppConfig().Overlay is { TradeskillOpen: "", TradeskillVisible: false, TradeskillLadder: false, TradeskillBagCounts: true, TradeskillNoticeEnabled: true, TradeskillNoticeMode: "speak", TradeskillToolbarBtn: true });
        Check("ts: the phrase template", EQLOverlay.MainWindow.TradeskillPhrase("", "Metal Bits") == "Metal Bits is trivial" && EQLOverlay.MainWindow.TradeskillPhrase("Move on from {item}", "Skull Ale") == "Move on from Skull Ale");
        Check("sct: a pet lane's float says (pet) after the number; your own says only the ability",
            EQLOverlay.MainWindow.SctLabel(new CombatParser.SctHit(CombatParser.SctKind.OutgoingPet, "slash", 60, CombatParser.SctFlavor.Melee, false)) == "slash (pet)"
            && EQLOverlay.MainWindow.SctLabel(new CombatParser.SctHit(CombatParser.SctKind.IncomingPet, "", 60, CombatParser.SctFlavor.Melee, false)) == "(pet)"
            && EQLOverlay.MainWindow.SctLabel(new CombatParser.SctHit(CombatParser.SctKind.OutgoingSelf, "slash", 60, CombatParser.SctFlavor.Melee, false)) == "slash");
        // The beastlord's warder (27 Oct, the 26 Oct diag): "Thorrak`s warder" is two words, so it read as a mob and its
        // damage left the meter. Your possessive is your pet by construction; its tell names it too.
        {
            var wp = new CombatParser { SelfName = "Thorrak" };
            string told = "";
            wp.PetDetected += n => told += n + ";";
            wp.ProcessLine("[Mon Oct 26 22:31:45 2026] Thorrak`s warder told you, 'Attacking Arisen Thaumaturgist Master.'");
            Check("pet: the warder's tell names it — the possessive form passes the pet-speech pattern",
                wp.PetName == "Thorrak`s warder" && told == "Thorrak`s warder;" && wp.IsPet("Thorrak`s warder") && !wp.IsEnemyName("Thorrak`s warder"));
            var wq = new CombatParser { SelfName = "Thorrak" };
            wq.ProcessLine("[Mon Oct 26 22:31:50 2026] Thorrak`s warder slashes a Teir`Dal ranger for 60 points of damage.");
            wq.ProcessLine("[Mon Oct 26 22:31:52 2026] Thorrak`s warder begins casting Blast of Frost.");
            wq.ProcessLine("[Mon Oct 26 22:31:53 2026] Thorrak`s warder hit a Teir`Dal ranger for 90 points of cold damage by Blast of Frost.");
            Check("pet: with no tell at all, the possessive still reads as the pet — its hits land under the pet, a Teir`Dal ranger is the mob",
                wq.PetName == "Thorrak`s warder" && wq.ActivePet == "Thorrak`s warder" && wq.IsPet("Thorrak`s warder") && !wq.IsEnemyName("Thorrak`s warder")
                && wq.IsEnemyName("a Teir`Dal ranger") && wq.GetAbilityRows("Thorrak`s warder").Sum(r => r.Total) == 150
                && !wq.IsPet("Thorrak") && !wq.IsPet("Thorraks warder") && !wq.IsPet("Thorrak`s"));
        }
    }

    /// <summary>Crowd control (14 Sep): the charm card and mez panel engine,
    /// replayed on the 24 Aug Beguile Undead lines and a synthetic mez chain.</summary>
    private static void CrowdControlChecks(Action<string, bool> Check)
    {
        var c0 = new DateTime(2026, 8, 24, 8, 42, 0);
        string L(int sec, string body) => $"[{c0.AddSeconds(sec).ToString("ddd MMM d HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)}] {body}";

        // Charm, on the lines the log actually printed.
        var cc = new CrowdControl(null, null) { IsSelf = n => n == "Thorrak" };
        var episodes = new List<CharmBook.Episode>();
        cc.CharmEnded += episodes.Add;
        Check("cc: the hand-added necro charms exist, Beguile Undead with its observed landing",
            cc.Find("Beguile Undead") is { Kind: CrowdControl.Kind.Charm, LandingSuffix: "moans." }
            && cc.Find("Dominate Undead") is { Kind: CrowdControl.Kind.Charm, LandingSuffix: "" } && cc.Find("Boil Blood") is null);
        cc.ProcessLine(L(15, "You begin casting Beguile Undead."));
        Check("cc: an armed charm shows nothing until the landing", cc.Charm is null);
        cc.ProcessLine(L(20, "a greater ice bones moans."));
        Check("cc: the observed landing opens the card on the mob",
            cc.Charm is { Pet: "a greater ice bones", Spell: "Beguile Undead", Assumed: false });
        cc.NoteDamage("A greater ice bones", "a greater ice bones", 40, c0.AddSeconds(21));
        cc.NoteDamage("A greater ice bones", "Thorrak", 8, c0.AddSeconds(21));
        cc.ProcessLine(L(23, "A greater ice bones has been slain by a greater ice bones!"));
        Check("cc: same-name pet vs mob — the pet's hits and kill count, hits on you don't",
            cc.Charm is { PetDamage: 40, PetKills: 1 });
        int broke = 0; string brokePet = "";
        cc.CharmBroke += p => { broke++; brokePet = p; };
        cc.ProcessLine(L(26, "Your Beguile Undead spell has worn off of a greater ice bones."));
        cc.ProcessLine(L(26, "Your Beguile Undead spell has worn off of a greater ice bones."));
        Check("cc: the wear-off line breaks the charm once, naming the pet", broke == 1 && brokePet == "a greater ice bones");
        Check("cc: the episode went to the ledger — pet, spell, six seconds held, broke, 40 damage in 1 hit, 1 kill",
            episodes is [{ Mob: "a greater ice bones", Spell: "Beguile Undead", How: "broke", PetDamage: 40, PetHits: 1, MaxHit: 40, PetKills: 1 }]
            && Math.Abs(episodes[0].HeldSec - 6) < 0.01);
        var s1 = cc.Take(c0.AddSeconds(30));
        Check("cc: the card reads broke with the time it held — frozen at the break, not still counting", s1.Charm is { Broke: true, Held: 6, SinceBreak: 4 } && s1.Attempt is null);
        cc.ProcessLine(L(45, "You begin casting Beguile Undead."));
        cc.ProcessLine(L(50, "Your Beguile Undead spell is interrupted."));
        Check("cc: a failed recast waits behind the red card", cc.Take(c0.AddSeconds(51)).Charm is { Broke: true });
        var s2 = cc.Take(c0.AddSeconds(100));
        Check("cc: the red card leaves after a minute", s2.Charm is null && s2.Attempt is null);
        cc.ProcessLine(L(101, "You begin casting Beguile Undead."));
        cc.ProcessLine(L(106, "a greater ice bones resisted your Beguile Undead!"));
        Check("cc: a resist is the amber attempt, naming the mob, gone after 30 s",
            cc.Take(c0.AddSeconds(110)).Attempt is { How: "resisted", Target: "a greater ice bones", Spell: "Beguile Undead" }
            && cc.Take(c0.AddSeconds(140)).Attempt is null);
        cc.ProcessLine(L(150, "You begin casting Beguile Undead."));
        cc.ProcessLine(L(155, "a greater ice bones moans."));
        cc.ProcessLine(L(160, "You have entered Permafrost Caverns."));
        Check("cc: zoning clears the card", cc.Charm is null && !cc.Take(c0.AddSeconds(161)).Any);
        Check("cc: zoning closes the episode as 'zoned', five seconds held, and the break earlier was recorded once",
            episodes.Count == 2 && episodes[1] is { How: "zoned", PetHits: 0 } && Math.Abs(episodes[1].HeldSec - 5) < 0.01);

        // The charm ledger (21 Sep): per-mob averages, the card's countdown.
        string bookPath = Path.Combine(Path.GetTempPath(), "eql_selftest_charms.json");
        try { File.Delete(bookPath); } catch { /* fresh */ }
        var book = new CharmBook(null, bookPath);
        foreach (var ep in episodes) book.Add(ep);
        book.Add(episodes[0]); // replay dedupe
        book.Add(new CharmBook.Episode("a skeleton", "Dominate Undead", "Befallen", c0, c0.AddSeconds(120), "died", 2400, 20, 300, 3));
        var stats = book.Stats("a greater ice bones");
        Check("ledger: per mob — two charms, avg 5.5 s, longest 6 s, one broke, 40/hit, kills carry, replay dedupes",
            stats is { Charms: 2, Breaks: 1, Deaths: 0, Kills: 1, DamagePerHit: 40, MaxHit: 40 } && Math.Abs(stats.AvgHeldSec - 5.5) < 0.01 && stats.LongestSec == 6
            && book.ByMob()[0].Mob == "a greater ice bones" && book.ByMob("Dominate") is [{ Mob: "a skeleton", Dps: 20, Deaths: 1 }]);
        book.AddAttempt(new CharmBook.Attempt("a skeleton", "Dominate Undead", "resisted", c0.AddSeconds(-30), "Befallen"));
        book.AddAttempt(new CharmBook.Attempt("a skeleton", "Dominate Undead", "resisted", c0.AddSeconds(-30), "Befallen")); // replay
        book.AddAttempt(new CharmBook.Attempt("", "Dominate Undead", "interrupted", c0.AddSeconds(-20), "Befallen")); // no mob — nothing to learn
        var book2 = new CharmBook(null, bookPath);
        Check("ledger: episodes and attempts survive a restart; a resist counts once per mob, a nameless interrupt not at all",
            book2.Episodes.Count == 3 && book2.Stats("a skeleton") is { Zone: "Befallen", Resisted: 1 } && book2.Attempts.Count == 1
            && book2.Stats("a greater ice bones")!.Resisted == 0);
        // The five fields (21 Sep): mob level from /con, the cast's rank, damage the pet took, your level, resists.
        var cf5 = new CrowdControl(null, null) { IsSelf = n => n == "Thorrak", LevelLookup = m => m == "a greater ice bones" ? 44 : 0, OwnLevel = () => 47 };
        var eps5 = new List<CharmBook.Episode>(); var att5 = new List<CharmBook.Attempt>();
        cf5.CharmEnded += eps5.Add; cf5.CharmAttemptFailed += att5.Add;
        cf5.ProcessLine(L(0, "You have entered Permafrost Caverns."));
        cf5.ProcessLine(L(10, "You begin casting Beguile Undead."));
        cf5.ProcessLine(L(14, "a greater ice bones resisted your Beguile Undead!"));
        cf5.ProcessLine(L(20, "You begin casting Beguile Undead."));
        cf5.ProcessLine(L(25, "a greater ice bones moans."));
        cf5.NoteDamage("A greater ice bones", "an ice bones", 40, c0.AddSeconds(26));
        cf5.NoteDamage("an ice bones", "a greater ice bones", 15, c0.AddSeconds(27));
        cf5.NoteDamage("A greater ice bones", "a greater ice bones", 9, c0.AddSeconds(28)); // same-name twin: the pet's hit
        cf5.ProcessLine(L(40, "Your Beguile Undead spell has worn off of a greater ice bones."));
        Check("cc: the episode carries the /con level, the cast as printed, what the pet took and your level; the resist is an attempt",
            eps5 is [{ MobLevel: 44, Rank: "Beguile Undead", PetTaken: 15, YourLevel: 47, Zone: "Permafrost Caverns", PetHits: 2, PetDamage: 49 }]
            && att5 is [{ Mob: "a greater ice bones", How: "resisted", Zone: "Permafrost Caverns" }]);
        try { File.Delete(bookPath); } catch { /* temp */ }
        var holding = new CrowdControl.CharmView("a wan ghoul knight", "Beguile", 506, 960, false, false, 0, 9473, 4, 3, 41, 612);
        var past = holding with { Held = 1000 };
        var noCeil = holding with { Ceiling = 0 };
        Check("card: a known ceiling counts down and depletes; past it reads +m:ss grey; none counts up",
            Views.CharmWindow.ClockFor(holding, false) is { Clock: "7:34", Overrun: false } h && Math.Abs(h.Fill - 454.0 / 960) < 0.001
            && Views.CharmWindow.ClockFor(past, false) is { Clock: "+0:40", Overrun: true, Fill: 1 }
            && Views.CharmWindow.ClockFor(noCeil, false) is { Clock: "8:26↑", Overrun: false }
            && Views.CharmWindow.ClockFor(holding, true).Spell.EndsWith("· learned")
            && Views.CharmWindow.PaceLine(holding) == "19 DPS · 231/hit · max 612 · 41 hits"
            && Views.CharmWindow.HistoryLine(stats).StartsWith("before: 2× · avg 0:05 · best 0:06"));

        // An unknown landing: assumed on the cast, named by the wear-off, learned from the emote.
        string learnPath = Path.Combine(Path.GetTempPath(), "eql_selftest_cc_landings.json");
        try { File.Delete(learnPath); } catch { /* fresh */ }
        var cl = new CrowdControl(null, learnPath) { IsSelf = n => n == "Thorrak" };
        cl.ProcessLine(L(0, "You begin casting Dominate Undead."));
        Check("cc: an unknown landing opens an assumed card at once", cl.Charm is { Assumed: true, Pet: "your target" });
        cl.ProcessLine(L(3, "A skeleton hits Thorrak for 5 points of damage."));
        cl.ProcessLine(L(4, "a skeleton cackles."));
        cl.ProcessLine(L(5, "A skeleton tries to hit Thorrak, but misses!"));
        cl.ProcessLine(L(40, "Your Dominate Undead spell has worn off of a skeleton."));
        Check("cc: the wear-off names the assumed pet, breaks it, and the emote after the cast is learned",
            cl.Charm is { Pet: "a skeleton", BrokeAt: not null } && cl.Landing("Dominate Undead") == "cackles." && File.Exists(learnPath));
        var cl2 = new CrowdControl(null, learnPath);
        Check("cc: the learned landing survives a restart", cl2.Landing("Dominate Undead") == "cackles.");
        var cf = new CrowdControl(null, null);
        cf.ProcessLine(L(0, "You begin casting Cajole Undead."));
        cf.ProcessLine(L(4, "a ghoul resisted your Cajole Undead!"));
        Check("cc: an assumed card dies with the resist of its own cast", cf.Charm is null && cf.LastAttempt is { How: "resisted" });
        try { File.Delete(learnPath); } catch { /* temp */ }

        // Mez, from the library's own text.
        var lib = new SpellLibrary(new ConfigService());
        var mz = new CrowdControl(lib, null) { IsSelf = n => n == "Thorrak" };
        Check("cc: the library yields the mez family — Mesmerization lands as 'has been mesmerized.' for 24 s",
            mz.Find("Mesmerization") is { Kind: CrowdControl.Kind.Mez, LandingSuffix: "has been mesmerized.", DurationSec: 24 }
            && mz.Find("Beguile") is { Kind: CrowdControl.Kind.Charm } && mz.Find("Enthrall") is { Kind: CrowdControl.Kind.Mez });
        mz.ProcessLine(L(0, "You begin casting Mesmerization."));
        mz.ProcessLine(L(3, "a greater ice bones has been mesmerized."));
        mz.ProcessLine(L(4, "a greater ice bones has been mesmerized.")); // the same cast: an AE twin
        Check("cc: two landings on one name within the same cast are twins, numbered",
            mz.MezRows.Count == 2 && mz.MezRows[0].Label == "a greater ice bones 01" && mz.MezRows[1].Label == "a greater ice bones 02");
        string brokeLabel = "", brokeBy = "";
        mz.MezBroke += (l, w) => { brokeLabel = l; brokeBy = w; };
        mz.NoteDamage("Garn", "a greater ice bones", 58, c0.AddSeconds(10));
        var m1 = mz.Take(c0.AddSeconds(11));
        Check("cc: damage on a mezzed name breaks the OLDEST row and says who",
            brokeLabel == "a greater ice bones 01" && brokeBy == "Garn" && m1.Mez[0] is { Broke: true, BrokeBy: "Garn", BrokeAmount: 58 }
            && m1.Held == 1 && m1.Broken == 1 && m1.Next is { Label: "a greater ice bones 02", Left: 17 });
        var due = new List<string>();
        mz.MezDue += due.Add;
        var m2 = mz.Take(c0.AddSeconds(27));
        mz.Take(c0.AddSeconds(28));
        Check("cc: the last stretch (max 6 s, 20%) flags the row due once and drops the broken row after 8 s",
            due.Count == 1 && due[0] == "a greater ice bones 02" && m2.Mez.Count == 1 && m2.Mez[0].Due);
        mz.ProcessLine(L(29, "Your Mesmerization spell has worn off of a greater ice bones."));
        Check("cc: the wear-off closes the row", mz.MezRows.Count == 0);

        // AE mez (owner, 15 Sep: "when I AE mez only one mob is shown"): every
        // landing within a breath of the first opens a row; a landing later in
        // the window is a stranger's; a resist mid-AE keeps the cast armed.
        var ae = new CrowdControl(lib, null);
        ae.ProcessLine(L(100, "You begin casting Mesmerization VIII."));
        ae.ProcessLine(L(103, "a will sapper resisted your Mesmerization VIII!"));
        ae.ProcessLine(L(103, "a thought spoiler has been mesmerized."));
        ae.ProcessLine(L(103, "a will sapper has been mesmerized."));
        ae.ProcessLine(L(104, "a will sapper has been mesmerized."));
        ae.ProcessLine(L(109, "a mind eater has been mesmerized."));
        Check("cc: an AE opens a row per landing — twins numbered — and ignores a landing outside the spread",
            ae.MezRows.Count == 3 && ae.MezRows.Count(r => r.Mob == "a will sapper") == 2
            && ae.MezRows.Where(r => r.Mob == "a will sapper").Select(r => r.Label).OrderBy(x => x).SequenceEqual(new[] { "a will sapper 01", "a will sapper 02" })
            && ae.MezRows.All(r => r.Mob != "a mind eater"));
        // A re-mez mid-clock REFRESHES (the common case); rows past the clock
        // overrun instead of vanishing; the wear-off teaches the real clock.
        ae.ProcessLine(L(115, "You begin casting Mesmerization VIII."));
        ae.ProcessLine(L(118, "a thought spoiler has been mesmerized."));
        Check("cc: a re-mez on a name mid-clock refreshes its row instead of minting a twin",
            ae.MezRows.Count == 3 && ae.MezRows.First(r => r.Mob == "a thought spoiler").Since == c0.AddSeconds(118)
            && ae.MezRows.First(r => r.Mob == "a thought spoiler").Refreshed);
        var ov = ae.Take(c0.AddSeconds(135)); // will sappers landed at 103/104 on a 24 s clock: past it
        Check("cc: a row past its clock overruns — grey, counting up, still listed",
            ov.Mez.Count == 3 && ov.Mez.Where(v => v.Label.StartsWith("a will sapper")).All(v => v.Overrun && v.Left < 0 && !v.Due)
            && Views.MezWindow.Row(ov.Mez.First(v => v.Overrun), true) is { Overrun: true } orow && orow.TimeText.StartsWith("+0:0"));
        ae.ProcessLine(L(143, "Your Mesmerization spell has worn off of a will sapper.")); // 40 s after the 103 landing
        Check("cc: the wear-off of an unbroken row teaches the clock — 40 s now, not the library's 24",
            ae.LearnedDuration("Mesmerization VIII") == 40 && ae.MezRows.Count == 2
            && ae.DurationFor(ae.Find("Mesmerization")!) == 40);
        ae.ProcessLine(L(150, "You begin casting Mesmerization VIII."));
        ae.ProcessLine(L(153, "an ice bones has been mesmerized."));
        Check("cc: the next landing runs on the learned clock and says so",
            ae.MezRows.First(r => r.Mob == "an ice bones").Duration == 40
            && Views.MezWindow.Row(ae.Take(c0.AddSeconds(154)).Mez.First(v => v.Label == "an ice bones"), true).RightText == "of 0:40 · learned");
        ae.NoteDamage("Garn", "an ice bones", 10, c0.AddSeconds(160));
        ae.ProcessLine(L(161, "Your Mesmerization spell has worn off of an ice bones."));
        Check("cc: a broken row's wear-off teaches nothing (its span is a break, not a clock)",
            ae.LearnedDuration("Mesmerization VIII") == 40);
        // A loose add (owner, 15 Sep): a mezzed mob never acts, so a held name
        // attacking or casting proves an unmezzed one — no false break on it,
        // the next landing appends, its death spares the rows.
        var la = new CrowdControl(lib, null) { IsSelf = n => n == "Thorrak" };
        la.ProcessLine(L(300, "You begin casting Mesmerization."));
        la.ProcessLine(L(303, "a will sapper has been mesmerized."));
        la.ProcessLine(L(303, "a thought spoiler has been mesmerized."));
        var looseSeen = new List<string>();
        la.MezLoose += looseSeen.Add;
        la.NoteDamage("a will sapper", "Thorrak", 12, c0.AddSeconds(310), dot: true); // its DoT still ticks — not an act
        Check("cc: a held mob's DoT tick is not an act", la.LooseNames.Count == 0);
        la.NoteDamage("A will sapper", "Thorrak", 12, c0.AddSeconds(311));
        la.NoteDamage("A will sapper", "Thorrak", 9, c0.AddSeconds(312));
        Check("cc: a held name hitting you proves a loose add — flagged once, spoken once",
            la.LooseNames.Contains("a will sapper") && looseSeen.Count == 1 && la.Take(c0.AddSeconds(312)).Loose.SequenceEqual(new[] { "a will sapper" }));
        la.NoteDamage("Garn", "a will sapper", 58, c0.AddSeconds(313));
        Check("cc: damage on a name with a loose add is the add's — the held row is not broken",
            la.MezRows.All(r => r.BrokeAt is null));
        la.ProcessLine(L(314, "A thought spoiler begins casting Instill."));
        Check("cc: a held name casting is an act too", la.LooseNames.Contains("a thought spoiler"));
        la.ProcessLine(L(315, "A thought spoiler has been slain by Garn!"));
        Check("cc: the loose one dying spares the held row and clears the flag",
            la.MezRows.Count(r => r.Mob == "a thought spoiler") == 1 && !la.LooseNames.Contains("a thought spoiler"));
        la.ProcessLine(L(320, "You begin casting Mesmerization."));
        la.ProcessLine(L(323, "a will sapper has been mesmerized."));
        Check("cc: the next landing on a loose name is the add's own row, never a refresh, and the flag clears",
            la.MezRows.Count(r => r.Mob == "a will sapper") == 2 && la.LooseNames.Count == 0);

        // One break, one row (owner, 21 Sep): three twins held, the group beats
        // on the one that broke — the other two stay mezzed.
        var tw = new CrowdControl(lib, null) { IsSelf = n => n == "Thorrak" };
        tw.ProcessLine(L(400, "You begin casting Mesmerization."));
        tw.ProcessLine(L(403, "an ice bones has been mesmerized."));
        tw.ProcessLine(L(403, "an ice bones has been mesmerized."));
        tw.ProcessLine(L(404, "an ice bones has been mesmerized."));
        int breaks = 0; tw.MezBroke += (_, _) => breaks++;
        tw.NoteDamage("Garn", "an ice bones", 58, c0.AddSeconds(406));
        tw.NoteDamage("Thorrak", "an ice bones", 120, c0.AddSeconds(407));
        tw.NoteDamage("Garn", "an ice bones", 61, c0.AddSeconds(408));
        var tws = tw.Take(c0.AddSeconds(409));
        Check("cc: hits on a name with a broken twin land on the broken one — one break, two still held",
            breaks == 1 && tws.Broken == 1 && tws.Held == 2 && tws.Loose.SequenceEqual(new[] { "an ice bones" }));
        tw.ProcessLine(L(410, "You begin casting Mesmerization."));
        tw.ProcessLine(L(413, "an ice bones has been mesmerized."));
        Check("cc: the re-mez takes the broken row back, no fourth twin, the name is no longer loose",
            tw.MezRows.Count == 3 && tw.MezRows.All(r => r.BrokeAt is null) && tw.LooseNames.Count == 0);
        tw.NoteDamage("Garn", "an ice bones", 58, c0.AddSeconds(420));
        tw.ProcessLine(L(425, "An ice bones has been slain by Garn!"));
        Check("cc: the broken one dying clears the loose name and leaves the held twins",
            tw.MezRows.Count(r => r.BrokeAt is null) == 2 && tw.LooseNames.Count == 0);

        // One break, three lines (rig log, 21 Sep 22:36:04): the wear-off, then
        // "Bazzzazzt has been awakened by Thorrak.", then the reave — the app
        // spent the wear-off on one twin and the hit on another (owner, 23 Sep:
        // "same name mobs breaking at the same time").
        var bk = new CrowdControl(lib, null) { IsSelf = n => n == "Thorrak" };
        bk.ProcessLine(L(500, "You begin casting Mesmerization VIII."));
        bk.ProcessLine(L(502, "Bazzzazzt has been mesmerized."));
        bk.ProcessLine(L(502, "Bazzzazzt has been mesmerized."));
        bk.ProcessLine(L(502, "Bazzzazzt has been mesmerized."));
        string bkLabel = ""; int bkBreaks = 0;
        bk.MezBroke += (l, _) => { bkLabel = l; bkBreaks++; };
        bk.ProcessLine(L(510, "Your Mesmerization VIII spell has worn off of Bazzzazzt."));
        bk.ProcessLine(L(510, "Bazzzazzt has been awakened by Thorrak."));
        bk.NoteDamage("Thorrak", "Bazzzazzt", 51, c0.AddSeconds(510));
        var bks = bk.Take(c0.AddSeconds(511));
        Check("cc: wear-off → awakened-by → the hit is ONE break: one red row naming the hitter, two twins still held",
            bkBreaks == 1 && bks.Held == 2 && bks.Broken == 1 && bkLabel == "Bazzzazzt 01"
            && bks.Mez[0] is { Broke: true, BrokeBy: "Thorrak", BrokeAmount: 51 } && bks.Loose.SequenceEqual(new[] { "Bazzzazzt" }));
        // The other order: the hit first, the wear-off a second later.
        var bk2 = new CrowdControl(lib, null) { IsSelf = n => n == "Thorrak" };
        bk2.ProcessLine(L(600, "You begin casting Mesmerization VIII."));
        bk2.ProcessLine(L(602, "Bzzazzt has been mesmerized."));
        bk2.ProcessLine(L(602, "Bzzazzt has been mesmerized."));
        bk2.ProcessLine(L(602, "Bzzazzt has been mesmerized."));
        int bk2Breaks = 0; bk2.MezBroke += (_, _) => bk2Breaks++;
        bk2.NoteDamage("Jobtik", "Bzzazzt", 58, c0.AddSeconds(606));
        bk2.ProcessLine(L(607, "Your Mesmerization VIII spell has worn off of Bzzazzt."));
        bk2.ProcessLine(L(607, "Bzzazzt has been awakened by Jobtik."));
        var bk2s = bk2.Take(c0.AddSeconds(608));
        Check("cc: the hit first, then the wear-off and awakened-by — still one break, two held",
            bk2Breaks == 1 && bk2s.Held == 2 && bk2s.Broken == 1);
        // A wear-off with no hit after it is an expiry: one row leaves quietly.
        bk2.ProcessLine(L(640, "Your Mesmerization VIII spell has worn off of Bzzazzt."));
        var bk2e = bk2.Take(c0.AddSeconds(645));
        Check("cc: a wear-off nobody hits after is an expiry — one row leaves, no break, the broken one long culled",
            bk2Breaks == 1 && bk2e.Held == 1 && bk2e.Broken == 0 && bk2.MezRows.Count == 1);

        // The learned clock persists with the landings.
        string ccPath = Path.Combine(Path.GetTempPath(), "eql_selftest_cc_durations.json");
        try { File.Delete(ccPath); } catch { /* fresh */ }
        var pl = new CrowdControl(lib, ccPath);
        pl.ProcessLine(L(200, "You begin casting Mesmerization."));
        pl.ProcessLine(L(203, "an ice bones has been mesmerized."));
        pl.ProcessLine(L(238, "Your Mesmerization spell has worn off of an ice bones."));
        var pl2 = new CrowdControl(lib, ccPath);
        Check("cc: learned clocks survive a restart alongside learned landings",
            pl2.LearnedDuration("Mesmerization") == 35 && pl2.Find("Beguile Undead")!.LandingSuffix == "moans.");
        try { File.Delete(ccPath); } catch { /* temp */ }
        var row = Views.MezWindow.Row(new CrowdControl.MezView("an ice bones", "Mesmerization", 4, 24, 20, false, false, "", 0, 0, true), true);
        var rowB = Views.MezWindow.Row(new CrowdControl.MezView("a greater ice bones 02", "Mesmerization", 0, 24, 11, false, true, "Garn", 58, 2, false), false);
        Check("cc: the mez row texts — due reads re-mez now, broke names the hitter",
            row is { TimeText: "0:04", SubText: "re-mez now", RightText: "of 0:24", FillWidth: 49 }
            && rowB is { TimeText: "BROKE", RightText: "held 0:11" } && rowB.SubText.StartsWith("Garn hit it for 58"));
        Check("cc: the config defaults — both panels on, notices spoken",
            new Models.AppConfig().Overlay is { CharmCardVisible: true, MezPanelVisible: true, CcSpeak: true });
    }

    private void RunLoadoutSelfTest()
    {
        var report = new System.Text.StringBuilder();
        int failures = 0;
        void Check(string label, bool ok)
        {
            report.AppendLine($"{(ok ? "PASS" : "FAIL")}  {label}");
            if (!ok) failures++;
        }

        var cs = new ConfigService();
        string? testPath = null;
        try
        {
            string now = DateTime.Now.ToString("ddd MMM dd HH:mm:ss yyyy",
                System.Globalization.CultureInfo.InvariantCulture);

            cs.EnsureDefaultLoadout();

            // Create a distinct throwaway loadout on disk.
            var testLo = new Models.Loadout
            {
                Name = "SelfTestLO",
                Triggers =
                {
                    new Models.TriggerDefinition
                    {
                        Id = "sttest", Name = "Test Buff", Category = "Buffs",
                        StartPattern = @"ZZTESTBUFF lands on you\.", DurationSeconds = 30,
                    }
                }
            };
            cs.SaveLoadout(testLo);
            testPath = testLo.FilePath;

            var loaded = cs.LoadLoadout("SelfTestLO");
            Check("test loadout loads from disk", loaded is { Triggers.Count: 1 });

            var cfg = new Models.AppConfig { ActiveLoadout = "SelfTestLO", Triggers = loaded!.Triggers };
            var engine = new TriggerEngine(cfg, new AlertService());

            engine.ProcessLine($"[{now}] ZZTESTBUFF lands on you.");
            Check("test-loadout trigger fires", engine.Bars.Count == 1);

            // Switch to Default: the test trigger must no longer match.
            var def = cs.LoadLoadout("Default");
            Check("Default loadout loads", def is not null);
            cfg.Triggers = def!.Triggers;
            engine.Reset();
            engine.UpdateConfig(cfg);
            Check("Reset clears bars on switch", engine.Bars.Count == 0);

            engine.ProcessLine($"[{now}] ZZTESTBUFF lands on you.");
            Check("test trigger inactive under Default", engine.Bars.Count == 0);

            engine.ProcessLine($"[{now}] You feel the spirit of wolf enter you.");
            Check("Default's SoW trigger fires", engine.Bars.Count == 1);
        }
        catch (Exception ex)
        {
            report.AppendLine("EXCEPTION: " + ex);
            failures++;
        }
        finally
        {
            // Clean up the throwaway loadout so we don't pollute the user's list.
            try { if (testPath != null && File.Exists(testPath)) File.Delete(testPath); } catch { }
        }

        string result = (failures == 0 ? "ALL PASS\n" : $"{failures} FAILURE(S)\n") + report;
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "eql_selftest_loadout.txt"), result);
        Environment.ExitCode = failures == 0 ? 0 : 1;
        Shutdown();
    }

    private void RunOverlaySelfTest()
    {
        bool failed = false;
        string err = "";

        // Capture any dispatcher exception (e.g. a bad value in a data template)
        // instead of popping a message box, so we can report it and exit.
        DispatcherUnhandledException += (_, ev) => { failed = true; err = ev.Exception.Message; ev.Handled = true; };

        try
        {
            var mw = new MainWindow();
            mw.SuppressStatePersistence = true; // never write window-state.json from a test
            mw.Show();
            // Let Loaded run (engine/vm get created there) before we poke it.
            Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
            mw.Left = -20000; // shove off-screen so it doesn't flash
            mw.AddDemoForTest();  // create a bar -> instantiates the bar template
            mw.UpdateLayout();    // force measure/arrange (where the bad Margin threw)
            mw.Close();
        }
        catch (Exception ex)
        {
            failed = true;
            err = ex.ToString();
        }

        File.WriteAllText(Path.Combine(Path.GetTempPath(), "eql_selftest_overlay.txt"),
            failed ? "FAIL\n" + err : "OK");
        Environment.ExitCode = failed ? 1 : 0;
        Shutdown();
    }

    private void RunMeterSelfTest()
    {
        var report = new System.Text.StringBuilder();
        int failures = 0;
        void Check(string label, bool ok)
        {
            report.AppendLine($"{(ok ? "PASS" : "FAIL")}  {label}");
            if (!ok) failures++;
        }
        void CheckNear(string label, double actual, double expected)
        {
            bool ok = Math.Abs(actual - expected) < 0.01;
            report.AppendLine($"{(ok ? "PASS" : "FAIL")}  {label} (got {actual}, want {expected})");
            if (!ok) failures++;
        }

        try
        {
            var p = new CombatParser { SelfName = "Johan", PetName = "Jabber" };
            var sct = new List<CombatParser.SctHit>();
            p.SctEvent += hit => sct.Add(hit);

            p.ProcessLine($"[{Ts(0)}] You have entered Clan Crushbone.");
            Check("zone tracked from entry line", p.CurrentZone == "Clan Crushbone");
            string Ts(int sec) => new DateTime(2026, 8, 3, 12, 0, sec)
                .ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture);

            p.ProcessLine($"[{Ts(0)}] You slash a gnoll pup for 12 points of damage.");
            p.ProcessLine($"[{Ts(2)}] Johan hit a gnoll pup for 30 points of fire damage by Burst of Flame.");
            p.ProcessLine($"[{Ts(4)}] A gnoll pup has taken 10 damage from Flame Lick by Johan.");
            p.ProcessLine($"[{Ts(6)}] Snik kicks a gnoll pup for 8 points of damage.");
            p.ProcessLine($"[{Ts(8)}] A gnoll pup hits YOU for 20 points of damage.");
            p.ProcessLine($"[{Ts(8)}] A gnoll pup bites Jabber for 15 points of damage.");
            p.ProcessLine($"[{Ts(10)}] Malahoja healed Snik for 65 hit points by Light Healing.");
            p.ProcessLine($"[{Ts(10)}] Snik healed himself for 6 hit points by Lifetap.");
            p.ProcessLine($"[{Ts(12)}] You crush a gnoll pup for 0 (65) points of damage.");
            p.ProcessLine($"[{Ts(12)}] A gnoll pup tries to bite YOU, but misses!");

            var dmg = p.GetRows(healing: false);
            var heal = p.GetRows(healing: true);
            double Total(string name) => dmg.FirstOrDefault(r => r.Name == name).Total;

            Check("in combat", p.InCombat);
            CheckNear("duration = activity window", p.DurationSeconds, 12);
            CheckNear("Johan dmg (You+named+DoT, '0 (65)' counts 0)", Total("Johan"), 52);
            CheckNear("Snik melee dmg", Total("Snik"), 8);
            CheckNear("mob's own dmg ranked too", Total("A gnoll pup"), 35);
            Check("target label is the mob", p.TargetLabel == "a gnoll pup");
            CheckNear("incoming self (YOU) total", p.IncomingSelfTotal, 20);
            CheckNear("incoming pet total", p.IncomingPetTotal, 15);
            CheckNear("heal: Malahoja", heal.FirstOrDefault(r => r.Name == "Malahoja").Total, 65);
            CheckNear("heal: himself -> healer", heal.FirstOrDefault(r => r.Name == "Snik").Total, 6);
            CheckNear("Johan dps = 52/12", dmg.FirstOrDefault(r => r.Name == "Johan").Dps, 52.0 / 12);

            // Enemy classification (single word = player-like; spaces = mob).
            Check("mob classified as enemy", p.IsEnemyName("a gnoll pup") && p.IsEnemyName("Lady Vox"));
            Check("players/pet classified friendly",
                !p.IsEnemyName("Johan") && !p.IsEnemyName("Snik") && !p.IsEnemyName("Jabber"));
            Check("enemy flagged in rows", dmg.First(r => r.Name == "A gnoll pup").Enemy
                && !dmg.First(r => r.Name == "Johan").Enemy);
            CheckNear("raid total excludes enemies", p.TotalPerSecond(false) * p.DurationSeconds, 60);

            // Ability drill-down: per-source split + incoming-by-ability
            // (checked before the idle finalize wipes the live fight).
            var selfAb = p.GetAbilityRows("Johan");
            double Ab(string name) => selfAb.FirstOrDefault(r => r.Name == name).Total;
            Check("self abilities: slash 12 / spell 30 / DoT 10 / crush 0",
                Ab("slash") == 12 && Ab("Burst of Flame") == 30 && Ab("Flame Lick") == 10
                && selfAb.Any(r => r.Name == "crush"));
            Check("melee verb normalized (hits -> hit)",
                p.GetIncomingAbilityRows(pet: false).First(r => r.Name == "hit") is { Total: 20, Hits: 1 });
            Check("pet incoming ability (bites -> bite)",
                p.GetIncomingAbilityRows(pet: true) is [{ Name: "bite", Total: 15 }]);

            // SCT events: one per own/pet-relevant combat line, routed by kind.
            Check("SCT: 4 outgoing-self events (incl. the 0 hit)",
                sct.Count(e => e.Kind == CombatParser.SctKind.OutgoingSelf) == 4);
            Check("SCT: incoming-self (hit, 20, melee flavor)",
                sct.Count(e => e.Kind == CombatParser.SctKind.IncomingSelf) == 1
                && sct.Any(e => e is { Kind: CombatParser.SctKind.IncomingSelf, Ability: "hit", Amount: 20, Flavor: CombatParser.SctFlavor.Melee }));
            Check("SCT: incoming-pet (bite, 15)",
                sct.Any(e => e is { Kind: CombatParser.SctKind.IncomingPet, Ability: "bite", Amount: 15 }));
            Check("SCT: no heal-out events (others healed)",
                sct.All(e => e.Kind != CombatParser.SctKind.HealOut));

            // ---- formats confirmed from the real Thorrak log --------------------
            p.ProcessLine($"[{Ts(15)}] Orc legionnaire is pierced by YOUR thorns for 8 points of non-melee damage.");
            p.ProcessLine($"[{Ts(15)}] Ice boned skeleton is pierced by YOUR thorns for 1 point of non-melee damage.");
            p.ProcessLine($"[{Ts(15)}] YOU are pierced by a Teir`Dal ranger's thorns for 6 points of non-melee damage!");
            p.ProcessLine($"[{Ts(16)}] Orc legionnaire has taken 12 damage from your Tainted Breath.");
            p.ProcessLine($"[{Ts(16)}] You healed Johan for 25 hit points.");
            p.ProcessLine($"[{Ts(16)}] You healed Johan over time for 30 hit points by Sprouting Heal.");
            p.ProcessLine($"[{Ts(17)}] Malahoja healed Johan for 40 hit points by Light Healing.");
            p.ProcessLine($"[{Ts(17)}] You bash a willowisp for 1 point of damage.");
            p.ProcessLine($"[{Ts(17)}] You crush a gnoll pup for 44 points of damage. (Critical)");
            p.ProcessLine($"[{Ts(18)}] You were hit by non-melee for 100 damage.");

            var ab3 = p.GetAbilityRows("Johan");
            Check("thorns DS out tracked (8 + singular-point 1)",
                ab3.First(r => r.Name == "thorns") is { Total: 9, Hits: 2 });
            Check("your-DoT form tracked (Tainted Breath 12)",
                ab3.First(r => r.Name == "Tainted Breath") is { Total: 12 });
            Check("singular-point melee tracked (bash 1)",
                ab3.First(r => r.Name == "bash") is { Total: 1 });
            Check("crit flagged on crush",
                ab3.First(r => r.Name == "crush") is { Crits: 1 });
            var inc3 = p.GetIncomingAbilityRows(pet: false);
            Check("thorns DS in tracked (6)",
                inc3.First(r => r.Name == "thorns") is { Total: 6 });
            Check("unattributed non-melee incoming (100)",
                inc3.First(r => r.Name == "non-melee") is { Total: 100 });
            // Solo HPS view: heals split per spell, bare heals under "heal",
            // other healers' spells never bleed into your lanes.
            var heals = p.GetHealAbilityRows("Johan");
            Check("solo heals: per-spell split with bare-heal fallback",
                heals.First(r => r.Name == "heal") is { Total: 25 }
                && heals.First(r => r.Name == "Sprouting Heal") is { Total: 30 }
                && heals.All(r => r.Name != "Light Healing"));
            Check("solo heals: the other healer keeps their own lane",
                // 65 on Snik (Ts10) + 40 on Johan (Ts17), same fight
                p.GetHealAbilityRows("Malahoja").First(r => r.Name == "Light Healing") is { Total: 105 });
            Check("SCT: bare heal fires HealOut with 'heal' label",
                sct.Any(e => e is { Kind: CombatParser.SctKind.HealOut, Ability: "heal", Amount: 25 }));
            Check("SCT: HoT tick fires HealOut with spell label",
                sct.Any(e => e is { Kind: CombatParser.SctKind.HealOut, Ability: "Sprouting Heal", Amount: 30 }));
            Check("SCT: heal from another fires HealIn",
                sct.Any(e => e is { Kind: CombatParser.SctKind.HealIn, Ability: "Light Healing", Amount: 40 }));
            Check("SCT: thorns events carry Proc flavor",
                sct.Any(e => e is { Kind: CombatParser.SctKind.OutgoingSelf, Ability: "thorns", Flavor: CombatParser.SctFlavor.Proc }));
            Check("SCT: crit flag carried",
                sct.Any(e => e is { Ability: "crush", Amount: 44, Crit: true }));

            // Misses, resists, hit% and damage ranges.
            p.ProcessLine($"[{Ts(13)}] You try to slash a gnoll pup, but miss!");
            p.ProcessLine($"[{Ts(13)}] A gnoll pup tries to bite Johan, but Johan dodges!");
            p.ProcessLine($"[{Ts(14)}] Your target resisted the Burst of Flame spell.");
            p.ProcessLine($"[{Ts(14)}] You resisted the Frost Breath spell!");
            p.ProcessLine($"[{Ts(14)}] You resist ice boned skeleton's Ice Bone Frost Burst!");

            var ab2 = p.GetAbilityRows("Johan");
            var slash = ab2.First(r => r.Name == "slash");
            Check("miss tracked: slash 1/2 hit, range 12-12",
                slash is { Hits: 1, Misses: 1, Min: 12, Max: 12, Total: 12 });
            Check("outgoing spell resist tracked",
                ab2.First(r => r.Name == "Burst of Flame") is { Hits: 1, Resists: 1, Total: 30 });
            var inc2 = p.GetIncomingAbilityRows(pet: false);
            Check("incoming: mob melee hit range 20-20",
                inc2.First(r => r.Name == "hit") is { Hits: 1, Min: 20, Max: 20 });
            Check("incoming: avoided bites count as misses on you (missed + dodged)",
                inc2.First(r => r.Name == "bite") is { Hits: 0, Misses: 2, Total: 0 });
            Check("incoming: your spell resist tracked",
                inc2.First(r => r.Name == "Frost Breath") is { Resists: 1, Total: 0 });
            Check("incoming: possessive resist form strips the attacker",
                inc2.First(r => r.Name == "Ice Bone Frost Burst") is { Resists: 1 });

            Check("melee ability classification for proc rates",
                CombatParser.IsMeleeAbility("backstab") && CombatParser.IsMeleeAbility("slash")
                && !CombatParser.IsMeleeAbility("thorns") && !CombatParser.IsMeleeAbility("Tainted Breath"));

            // ---- forms observed at the 2026-08-16 Gynok Moltor death ------------
            // The killing blow was a second-person DoT tick that no regex
            // caught; the raid also swung "strikes" and burned with a flame
            // damage shield.
            var pg = new CombatParser();
            var deaths = new List<CombatParser.DeathEvent>();
            pg.PlayerDied += d => deaths.Add(d);
            pg.ProcessLine("[Sun Aug 16 23:09:58 2026] A hardened skeleton strikes YOU for 8 points of damage.");
            pg.ProcessLine("[Sun Aug 16 23:09:58 2026] YOU are burned by a hardened skeleton's flames for 6 points of non-melee damage!");
            pg.ProcessLine("[Sun Aug 16 23:10:02 2026] You have taken 1 damage from Rabies by a greater mummy.");
            pg.ProcessLine("[Sun Aug 16 23:10:02 2026] You have taken 29 damage from Searing Arrow by Gynok Moltor pet.");
            pg.ProcessLine("[Sun Aug 16 23:10:02 2026] You died.");
            var ginc = pg.GetIncomingAbilityRows(pet: false);
            Check("incoming: 'strikes' melee verb tracked",
                ginc.First(r => r.Name == "strike") is { Total: 8 });
            Check("incoming: flame damage shield tracked",
                ginc.First(r => r.Name == "flames") is { Total: 6 });
            Check("incoming: second-person DoT tick attributed to its caster",
                ginc.First(r => r.Name == "Searing Arrow") is { Total: 29 }
                && ginc.First(r => r.Name == "Rabies") is { Total: 1 });
            Check("recap: the killing tick reaches the death event",
                deaths is [{ } gd]
                && gd.Events.Any(e => e.Ability == "Searing Arrow" && (int)e.Amount == 29));

            // Rank pooling: the DD line says "by Envenomed Bolt VI", the tick
            // says "from Envenomed Bolt" — one lane, pooled math, labeled
            // with the highest rank observed.
            var pr = new CombatParser();
            pr.ProcessLine("[Sun Aug 16 23:11:00 2026] Johan hit a shiverback grizzly for 100 points of poison damage by Envenomed Bolt VI.");
            pr.ProcessLine("[Sun Aug 16 23:11:06 2026] A shiverback grizzly has taken 40 damage from Envenomed Bolt by Johan.");
            var ranked = pr.GetAbilityRows("Johan");
            Check("spell lanes pool ranks and wear the highest rank as the label",
                ranked.Count(r => r.Name.StartsWith("Envenomed Bolt", StringComparison.Ordinal)) == 1
                && ranked.First(r => r.Name == "Envenomed Bolt VI") is { Total: 140 });

            // Plane of Sky quest tracker: data loads, completion watcher works
            // (temp progress path so tests never touch real progress).
            string skyProgress = Path.Combine(Path.GetTempPath(), "eql_sky_test.json");
            if (File.Exists(skyProgress)) File.Delete(skyProgress);
            var skyCs = new ConfigService();
            var sky = new SkyQuests(skyCs, new LootTracker(skyCs), skyProgress);
            Check("sky: quest data loads", sky.Quests.Count >= 90
                && sky.Quests.Select(q => q.Class).Distinct().Count() == 16);
            var bard = sky.Quests.FirstOrDefault(q => q.Name == "Bard Test of Tone");
            Check("sky: known quest parsed fully", bard is not null
                && bard.Giver == "Cilin Spellsinger" && bard.Reward == "Mask of Song"
                && bard.Items.Count == 2 && sky.Progress(bard).Need == 2);
            Check("sky: reward slot parsed from stats", bard is not null && bard.Slot == "FACE");
            sky.ProcessLine("[x] You receive 5 gold and 2 copper from the corpse.");
            Check("sky: coin receive completes nothing", sky.CompletedCount == 0);
            sky.ProcessLine("[x] You receive a Mask of Song!");
            Check("sky: reward receipt completes the quest",
                bard is not null && sky.IsCompleted(bard) && sky.CompletedCount == 1);
            sky.ProcessLine("[x] You receive a Mask of Song!");
            Check("sky: replayed reward line is a no-op", sky.CompletedCount == 1);
            if (bard is not null) sky.SetCompleted(bard, false);
            Check("sky: manual un-complete works", sky.CompletedCount == 0);
            File.Delete(skyProgress);

            // Zone difficulty parse for D0–D4 kill tiers.
            Check("zone difficulty: D0 for plain zones",
                RaidKills.ParseDifficulty("Befallen") == 0
                && RaidKills.ParseDifficulty("The Northern Desert of Ro") == 0);
            Check("zone difficulty: numbered variants map D1–D4",
                RaidKills.ParseDifficulty("Befallen 1 (Awakened)") == 1
                && RaidKills.ParseDifficulty("Blackburrow 1 (Awakened)") == 1
                && RaidKills.ParseDifficulty("Clan Crushbone 4 (Refined)") == 4);

            // A charmed mob is the meter's pet while the charm holds (21 Sep).
            {
                var cpp = new CombatParser { SelfName = "Thorrak", PetName = "Garn" };
                var cpSct = new List<CombatParser.SctHit>();
                cpp.SctEvent += cpSct.Add;
                cpp.CharmedPet = "a wan ghoul knight";
                cpp.ProcessLine("[Mon Sep 21 20:00:00 2026] A wan ghoul knight slashes a scorn banshee for 210 points of damage.");
                cpp.ProcessLine("[Mon Sep 21 20:00:01 2026] A scorn banshee hits a wan ghoul knight for 90 points of damage.");
                Check("charmed pet: the meter follows the charmed mob, its hits are pet damage, hits on it are pet incoming",
                    cpp.ActivePet == "a wan ghoul knight" && cpp.IsPet("A wan ghoul knight")
                    && cpSct.Any(h => h is { Kind: CombatParser.SctKind.OutgoingPet, Amount: 210 })
                    && cpSct.Any(h => h is { Kind: CombatParser.SctKind.IncomingPet, Amount: 90 })
                    && cpp.GetAbilityRows("a wan ghoul knight").Any(r => r.Total == 210));
                cpp.CharmedPet = "";
                Check("charmed pet: the charm gone, the summoned pet is the pet again", cpp.ActivePet == "Garn" && !cpp.IsPet("a wan ghoul knight"));
            }

            // Raid-kill death-line parsing (level suffixes stripped).
            Check("raid kill: slain-by line",
                RaidKills.TryParseKill("Lady Vox has been slain by Johan!", out var mob1) && mob1 == "Lady Vox");
            Check("raid kill: you-have-slain line strips level",
                RaidKills.TryParseKill("You have slain a Sage of Innoruuk (17)!", out var mob2)
                && mob2 == "a Sage of Innoruuk");
            Check("raid kill: normal line no match",
                !RaidKills.TryParseKill("You slash a rat for 5 points of damage.", out _));
            // Per-tier counts on the row (22 Sep): "D2 ×7", and the single tier
            // with the most kills wears gold — ties and week-scope ×1s wear none.
            {
                var tv = new RaidKills.TargetView("Maestro of Rancor", 14, DateTime.Now, new HashSet<int> { 0, 2, 3 },
                    new Dictionary<int, int> { [0] = 4, [2] = 7, [3] = 3 });
                var tie = new RaidKills.TargetView("Lord of Ire", 3, DateTime.Now, new HashSet<int> { 0, 2, 3 },
                    new Dictionary<int, int> { [0] = 1, [2] = 1, [3] = 1 });
                Check("raid tiers: per-tier counts and the top tier",
                    tv.CountOn(2) == 7 && tv.CountOn(1) == 0 && tv.TopTier == 2 && tie.TopTier is null
                    && new RaidKills.TargetView("x", 0, null, new HashSet<int>()).TopTier is null);
            }

            // Target renames observed in real logs migrate old target files —
            // Innoruuk's actual death line names him in full.
            Check("raid targets: short Innoruuk migrates to the observed full name",
                RaidKills.MigrateTargetName("Innoruuk") == "Innoruuk, the Prince of Hate"
                && RaidKills.MigrateTargetName("Lady Vox") == "Lady Vox");
            // "You have slain Cazic-Thule!" (17 Aug) — the game hyphenates.
            Check("raid targets: Cazic Thule migrates to the hyphenated log spelling",
                RaidKills.MigrateTargetName("Cazic Thule") == "Cazic-Thule");
            // The Hate minis' Teir`Dal names use backticks (observed 18 Aug),
            // and R`tal runs a lowercase t.
            Check("raid targets: the Hate minis migrate to their backtick spellings",
                RaidKills.MigrateTargetName("Coercer T'vala") == "Coercer T`vala"
                && RaidKills.MigrateTargetName("Grandmaster R'Tal") == "Grandmaster R`tal"
                && RaidKills.MigrateTargetName("Magi P'tasa") == "Magi P`tasa"
                && RaidKills.MigrateTargetName("High Priest M'kari") == "High Priest M`kari");

            // The weekly loot lockout (the Companion's research): the window
            // starts on the most recent Tuesday 08:00 PACIFIC and runs 7 days.
            var (wkStart, wkNext) = RaidKills.WeekBoundsLocal(DateTime.Now);
            var startPac = TimeZoneInfo.ConvertTime(
                DateTime.SpecifyKind(wkStart, DateTimeKind.Unspecified),
                TimeZoneInfo.Local, TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time"));
            Check("lockout: week starts Tuesday 08:00 Pacific and contains now",
                startPac.DayOfWeek == DayOfWeek.Tuesday && startPac.Hour == 8
                && wkStart <= DateTime.Now && DateTime.Now < wkNext
                && Math.Abs((wkNext - wkStart).TotalDays - 7) < 0.05); // DST edge ±1h
            string rkwPath = Path.Combine(Path.GetTempPath(), "eql_rkw_test.json");
            File.Delete(rkwPath);
            var rkw = new RaidKills(new ConfigService(), rkwPath);
            rkw.ProcessLine("[x] Lady Vox has been slain by Johan!", wkStart.AddDays(-1)); // last week
            rkw.ProcessLine("[x] Lady Vox has been slain by Johan!", wkStart.AddHours(5)); // this week
            Check("lockout: the This-week view counts only this week's kills",
                rkw.GetView(wkStart).Single(t => t.Name == "Open World")
                    .Targets.Single(x => x.Name == "Lady Vox").Count == 1
                && rkw.GetView().Single(t => t.Name == "Open World")
                    .Targets.Single(x => x.Name == "Lady Vox").Count == 2
                && rkw.KillsFor("Lady Vox", wkStart).Count == 1);
            File.Delete(rkwPath);

            // A difficulty ladder (D0→D4, ~5 min a clear) re-kills the same
            // boss inside the replay-dedupe window — every TIER must record,
            // and only a same-difficulty replay dedupes. Master Yael, 19 Aug:
            // the old any-difficulty window silently ate the D1 and D3 kills.
            string rkdPath = Path.Combine(Path.GetTempPath(), "eql_rkd_test.json");
            File.Delete(rkdPath);
            var rkd = new RaidKills(new ConfigService(), rkdPath);
            var lad = new DateTime(2026, 8, 19, 23, 9, 0);
            rkd.ProcessLine("[x] You have entered The Ruins of Old Paineel - Solo.", lad);
            rkd.ProcessLine("[x] Lady Vox has been slain by Johan!", lad.AddMinutes(5));
            rkd.ProcessLine("[x] You have entered The Ruins of Old Paineel - Solo 1 (Awakened).", lad.AddMinutes(6));
            rkd.ProcessLine("[x] Lady Vox has been slain by Johan!", lad.AddMinutes(10));
            rkd.ProcessLine("[x] Lady Vox has been slain by Johan!", lad.AddMinutes(10)); // replayed line
            Check("kills: a D0→D1 ladder keeps both, a same-D replay dedupes",
                rkd.KillsFor("Lady Vox").Count == 2
                && rkd.KillsFor("Lady Vox").Select(k => k.D).OrderBy(x => x).SequenceEqual(new[] { 0, 1 }));
            File.Delete(rkdPath);

            // Article-blind targets (15 Sep): "You have slain a thunder spirit
            // princess!" is Thunder Spirit Princess; "the Hand of Veeshan" is The
            // Hand of Veeshan. Five princess kills had recorded nothing.
            string rkaPath = Path.Combine(Path.GetTempPath(), "eql_rka_test.json");
            File.Delete(rkaPath);
            var rka = new RaidKills(new ConfigService(), rkaPath);
            var art = new DateTime(2026, 9, 10, 21, 0, 0);
            rka.ProcessLine("[x] You have entered The Plane of Sky.", art);
            rka.ProcessLine("[x] You have slain a thunder spirit princess!", art.AddMinutes(1));
            rka.ProcessLine("[x] A thunder spirit princess has been slain by Puggaard!", art.AddMinutes(20));
            rka.ProcessLine("[x] You have slain the Hand of Veeshan!", art.AddMinutes(30));
            Check("kills: a leading article never hides a named — princess and Hand of Veeshan record under their listed names",
                rka.KillsFor("Thunder Spirit Princess").Count == 2 && rka.KillsFor("The Hand of Veeshan").Count == 1
                && rka.IsTarget("a thunder spirit princess +1") && !rka.IsTarget("a rat")
                && RaidKills.ArticleBlind.Key("The Hand of Veeshan") == "Hand of Veeshan" && RaidKills.ArticleBlind.Key("Anashti Sul") == "Anashti Sul");
            File.Delete(rkaPath);

            // Kunark (15 Dec): a target list written before the release gets the Kunark pack ONCE — the
            // owner's own edits stay, what they take out afterwards stays out, a fresh list has it from the start.
            {
                string kDir = Path.Combine(Path.GetTempPath(), "eql_selftest_raidpacks");
                try { if (Directory.Exists(kDir)) Directory.Delete(kDir, true); } catch { /* fresh */ }
                Directory.CreateDirectory(kDir);
                string kTargets = Path.Combine(kDir, "raid-targets.json"), kKills = Path.Combine(kDir, "raid-kills.json");
                File.WriteAllText(kTargets, "[ { \"name\": \"Open World\", \"targets\": [ \"Lord Nagafen\", \"Trakanon\" ] }, { \"name\": \"My own\", \"targets\": [ \"Some Custom Boss\" ] } ]");
                var kun = new RaidKills(new ConfigService(), kKills, kTargets);
                var kv = kun.GetView();
                Check("raid packs: an existing list gains Kunark, Chardok and Veeshan's Peak after its own tiers — a name it already has is not listed twice",
                    kv.Select(t => t.Name).SequenceEqual(new[] { "Open World", "My own", "Kunark", "Chardok", "Veeshan's Peak" })
                    && kv[4].Targets.Select(x => x.Name).SequenceEqual(new[] { "Commander Grimsnarl", "Venril`s Left Hand", "Venril Sathir", "Drolvarg Scoundrel", "Phara Dar", "Hoshkar", "Nexona" })
                    && kv[0].Targets.Select(x => x.Name).SequenceEqual(new[] { "Lord Nagafen", "Trakanon" })
                    && kv[2].Targets.Select(x => x.Name).SequenceEqual(new[] { "Faydedar", "Gorenaire", "Talendor", "Severilous", "Drusella Sathir" })
                    && kv[3].Targets.Select(x => x.Name).SequenceEqual(new[] { "Prince Selrach Di`zok", "Overking Bathezid", "Queen Velazul Di`zok" })
                    && kun.TotalTargets == 18 && File.Exists(Path.Combine(kDir, "raid-targets-packs.json")));
                var kAt = new DateTime(2026, 12, 15, 21, 0, 0);
                kun.ProcessLine("[x] You have entered Skyfire Mountains - Solo 2 (Empowered).", kAt);
                kun.ProcessLine("[x] Gorenaire has been slain by Thorrak`s warder!", kAt.AddMinutes(4));
                kun.ProcessLine("[x] You have slain Queen Velazul Di'zok!", kAt.AddMinutes(30));
                kun.ProcessLine("[x] Venril's Left Hand has been slain by Thorrak!", kAt.AddMinutes(50));
                kun.ProcessLine("[x] You have slain Phara Dar!", kAt.AddMinutes(70));
                Check("raid packs: a Kunark dragon records with its difficulty, and a Di`zok matches with either tick",
                    kun.KillsFor("Gorenaire") is [{ D: 2 }] && kun.KillsFor("Queen Velazul Di`zok").Count == 1
                    && kun.KillsFor("Venril`s Left Hand").Count == 1 && kun.KillsFor("Phara Dar").Count == 1 && kun.IsTarget("Drolvarg Scoundrel")
                    && kun.IsTarget("Trakanon +2") && kun.IsTarget("Prince Selrach Di'zok") && !kun.IsTarget("a sarnak imperial guard"));
                // Venril Sathir leaves with a shout instead of dying, and only the Veeshan's Peak one is the raid target.
                {
                    Directory.CreateDirectory(Path.Combine(kDir, "venril"));
                    var vs = new RaidKills(new ConfigService(), Path.Combine(kDir, "venril", "raid-kills.json"), Path.Combine(kDir, "venril", "raid-targets.json"));
                    var vAt = new DateTime(2026, 12, 25, 19, 0, 0);
                    vs.ProcessLine("[x] You have entered Karnor's Castle.", vAt);
                    vs.ProcessLine("[x] You have slain Venril Sathir!", vAt.AddMinutes(1));
                    int inKarnor = vs.KillsFor("Venril Sathir").Count;
                    vs.ProcessLine("[x] You have entered Veeshan's Peak - Solo.", vAt.AddMinutes(20));
                    vs.ProcessLine("[x] Venril Sathir shouts, 'Pathetic!'", vAt.AddMinutes(30));
                    int afterTaunt = vs.KillsFor("Venril Sathir").Count;
                    string bye = "[x] Venril Sathir shouts, 'ENOUGH!  While this fight, and indeed this whole expedition, has been most elucidating, I believe it's time I take my leave.'";
                    vs.ProcessLine(bye, vAt.AddMinutes(34));
                    vs.ProcessLine(bye, vAt.AddMinutes(34));
                    Check("raid kills: Venril Sathir's parting shout in Veeshan's Peak is his kill, once — the Karnor's Castle quest mob and other shouts are not (" + inKarnor + "/" + afterTaunt + "/" + vs.KillsFor("Venril Sathir").Count + ")",
                        inKarnor == 0 && afterTaunt == 0 && vs.KillsFor("Venril Sathir") is [{ Zone: "Veeshan's Peak - Solo" }]);
                }
                // The owner takes the royals out again: the next start leaves them out.
                string edited = File.ReadAllText(kTargets);
                var doc = System.Text.Json.Nodes.JsonNode.Parse(edited)!.AsArray();
                doc.RemoveAt(3);
                File.WriteAllText(kTargets, doc.ToJsonString());
                var kun2 = new RaidKills(new ConfigService(), kKills, kTargets);
                Check("raid packs: a tier removed after the pack stays removed — the pack is applied once",
                    kun2.GetView().Select(t => t.Name).SequenceEqual(new[] { "Open World", "My own", "Kunark", "Veeshan's Peak" }) && kun2.KillsFor("Gorenaire").Count == 1);
                // No file at all: the default list plus the pack.
                string kFresh = Path.Combine(kDir, "fresh", "raid-targets.json");
                Directory.CreateDirectory(Path.GetDirectoryName(kFresh)!);
                var kun3 = new RaidKills(new ConfigService(), Path.Combine(kDir, "fresh", "raid-kills.json"), kFresh);
                var fv = kun3.GetView();
                Check("raid packs: a first run writes the classic tiers and Kunark after them, every target with a drawn badge",
                    fv.Select(t => t.Name).SequenceEqual(new[] { "Open World", "Plane of Fear", "Plane of Hate", "Plane of Sky", "Kunark", "Chardok", "Veeshan's Peak" })
                    && fv[4].Targets.Count == 6 && fv[5].Targets.Count == 3 && fv[6].Targets.Count == 7
                    && fv.SelectMany(t => t.Targets).All(x => Views.RaidGlyphs.HasGlyph(x.Name))
                    && Views.RaidGlyphs.For("Overking Bathezid").Glyph is not null && Views.RaidGlyphs.GlyphKeys.Contains("crown"));

                // A kill recorded after the fact (the target joined later, then a reparse): its loot is already
                // in the history — the backfill gives it to the kills without drops, and only to them.
                {
                    var bAt = new DateTime(2026, 12, 12, 20, 0, 0);
                    var bf = new RaidKills(new ConfigService(), Path.Combine(kDir, "fresh", "raid-kills-bf.json"), kFresh);
                    bf.ProcessLine("[x] You have slain Lady Vox!", bAt);
                    var voxLoot = new LootTracker.LootEntry(bAt.AddMinutes(1), "Runed Bolster Belt", "Lady Vox", "Permafrost Caverns", LootTracker.LootKind.Kept);
                    bf.AttributeLoot(voxLoot);
                    bf.ProcessLine("[x] You have slain Trakanon!", bAt.AddHours(1));
                    var history = new[]
                    {
                        voxLoot,
                        new LootTracker.LootEntry(bAt.AddHours(1).AddMinutes(2), "Trakanon Tooth", "Trakanon", "Old Sebilis", LootTracker.LootKind.Kept),
                        new LootTracker.LootEntry(bAt.AddHours(1).AddMinutes(2), "Trakanon Tooth", "Trakanon", "Old Sebilis", LootTracker.LootKind.Kept),
                        new LootTracker.LootEntry(bAt.AddHours(3), "Trakanon Tooth", "Trakanon", "Old Sebilis", LootTracker.LootKind.Kept), // outside the window
                    };
                    bf.BackfillLoot(history);
                    bf.BackfillLoot(history);
                    Check("raid loot: a kill recorded after the fact gets its drops from the loot history — once, and a kill that has drops is left alone",
                        bf.KillsFor("Trakanon") is [{ Items: [{ Item: "Trakanon Tooth", Count: 2 }] }]
                        && bf.KillsFor("Lady Vox") is [{ Items: [{ Item: "Runed Bolster Belt", Count: 1 }] }]);
                }

                // The ways in (15 Dec): the owner's overview in /loc order, drawn as a strip over the bosses it leads to.
                Check("raid ways: /loc order becomes /way X Y Z; a classic target has no way in and Veeshan's Peak no chip",
                    RaidKills.EntranceOf("Faydedar") is { Voidling: true, Zone: "Lake of Ill Omen", Note: "under the water", Way: "/way -321 -367 38" }
                    && RaidKills.EntranceOf("Drusella Sathir")!.Way == "/way -1853 485 27" && RaidKills.EntranceOf("Trakanon")!.Way == "/way 110 -1334 -176"
                    && RaidKills.EntranceOf("Queen Velazul Di'zok") is { Voidling: false, Way: "/way 824 -520 -136" }
                    && RaidKills.EntranceOf("Lady Vox") is null && RaidKills.VeeshansPeakEntrance.Way is null
                    && RaidKills.EntranceOf("Venril's Left Hand") is { Voidling: false, Note: "click the wall", Way: null }
                    && RaidKills.EraOf("Chardok") == "kunark" && RaidKills.EraOf("Plane of Sky") == "classic" && RaidKills.EraOf("My own") == "classic");
                var rwin = new Views.RaidKillsWindow(kun3) { Left = -9000, Top = -9000, ShowActivated = false, ShowInTaskbar = false };
                rwin.Show();
                var classicCards = rwin.TiersForTest;
                Check("raid ways: the window opens on Classic while no Kunark target has died — its four tiers, no strips, its own count",
                    rwin.EraForTest == "classic" && classicCards.Count == 4 && classicCards.All(c => c.Way is null && c.Rows.All(r => r.Way is null))
                    && rwin.SummaryForTest == "0 / 31 this week");
                rwin.ShowEra("kunark");
                var kc = rwin.TiersForTest;
                Check("raid ways: the Kunark tab — one strip per way in (the three Skyfire dragons share theirs), the royals' door, and Veeshan's Peak's seven under one wall to click",
                    kc.Count == 3 && rwin.SummaryForTest == "0 / 16 this week"
                    && kc[0].Rows.Select(r => r.Way?.Zone ?? "-").SequenceEqual(new[] { "Lake of Ill Omen", "Skyfire Mountains", "-", "-", "Karnor's Castle", "Old Sebilis" })
                    && kc[0].Rows[1].Way is { Tag: "VOIDLING", ChipText: "/way 2889 2714 -76" } && kc[0].Rows[5].Way!.Note == "at Juggs"
                    && kc[1].Rows.Select(r => r.Way?.Tag ?? "-").SequenceEqual(new[] { "NO VOIDLING", "-", "-" }) && kc[1].Rows[0].Way!.Note == "click a door at the castle"
                    && kc[2] is { Rows.Count: 7, Way: null } && kc[2].Rows.Skip(1).All(r => r.Way is null)
                    && kc[2].Rows[0].Way is { Tag: "NO VOIDLING", Zone: "Skyfire Mountains", Note: "click the wall", ChipVisibility: Visibility.Collapsed }
                    && kc[2].Rows[3].Name == "Drolvarg Scoundrel" && kc[2].Title.StartsWith("Veeshan's Peak  (0/7)", StringComparison.Ordinal));
                rwin.MarkCopiedForTest("/way 2889 2714 -76");
                Check("raid ways: a clicked chip reads copied — that one only",
                    rwin.TiersForTest[0].Rows[1].Way!.ChipText.StartsWith("copied", StringComparison.Ordinal) && rwin.TiersForTest[0].Rows[0].Way!.ChipText == "/way -321 -367 38");
                rwin.Close();
                kun3.ProcessLine("[x] Talendor has been slain by Thorrak!", DateTime.Now.AddMinutes(-5));
                var rwin2 = new Views.RaidKillsWindow(kun3) { Left = -9000, Top = -9000, ShowActivated = false, ShowInTaskbar = false };
                rwin2.Show();
                string openedOn = rwin2.EraForTest;
                rwin2.ShowEra(openedOn); // draw now — a second window's Loaded may not have run yet
                Check("raid ways: once a Kunark target has died the window opens on Kunark",
                    openedOn == "kunark" && rwin2.SummaryForTest.StartsWith("1 / 16", StringComparison.Ordinal));
                rwin2.Close();
                try { Directory.Delete(kDir, true); } catch { /* temp */ }
            }

            // Global respawns: the auto-generated death pattern matches both
            // forms; the duration is the learned minimum (typed times retired).
            var respEntry = new Models.RespawnEntry { Name = "Lady Vox" };
            respEntry.AddGap(400, DateTime.Now);
            var resp = ConfigService.BuildRespawnTrigger(respEntry);
            Check("respawn trigger compiles with derived pattern",
                resp is { Panel: Models.Panels.TimerAuto, DurationSeconds: 400 }
                && resp.StartRegex!.IsMatch("Lady Vox has been slain by Johan!")
                && resp.StartRegex!.IsMatch("You have slain Lady Vox!")
                && !resp.StartRegex!.IsMatch("Lady Vox hits YOU for 10 points of damage."));
            Check("disabled respawn builds no trigger",
                ConfigService.BuildRespawnTrigger(new Models.RespawnEntry { Name = "X", Enabled = false }) is null);

            // Spell library: loads, searches, generates working triggers,
            // and tracks seen spells via exact-message lookup.
            var lib = new SpellLibrary(new ConfigService());
            Check("library loads 1000+ spells", lib.Spells.Count > 1000);
            var sow = lib.Spells.FirstOrDefault(x => x.Name == "Spirit of Wolf");
            Check("SoW record has messages + duration", sow is not null
                && sow.CastOnYou == "You feel the spirit of wolf enter you."
                && sow.WearsOff == "The spirit of wolf leaves you."
                && Math.Abs(sow.DurationSec - 2160) < 1);
            var bar = SpellLibrary.BarTrigger(sow!, spokenWarning: true);
            Check("library bar trigger compiles with duration + fade voice", bar is not null
                && bar.StartRegex!.IsMatch("You feel the spirit of wolf enter you.")
                && bar.EndRegex!.IsMatch("The spirit of wolf leaves you.")
                && bar.DurationSeconds == 2160
                && bar.Alert is { WarnEnabled: true, AtSeconds: 15 });
            var fade = SpellLibrary.FadeFlashTrigger(sow!);
            Check("library fade-flash trigger", fade is not null
                && fade.Panel == Models.Panels.Flash
                && fade.StartRegex!.IsMatch("The spirit of wolf leaves you."));
            Check("library search finds Clarity",
                lib.Search("clarity").Any(x => x.Name == "Clarity"));
            lib.MarkSeenFromLine($"[{Ts(50)}] You feel the spirit of wolf enter you.");
            Check("cast message marks spell as seen", lib.IsSeen(sow!));

            // Recent-deaths picker: every parsed death lands in the list, newest
            // first, re-kills dedupe (unlisted mobs are never persisted).
            var rk = new RaidKills(new ConfigService());
            rk.ProcessLine("[x] a rat has been slain by Johan!");
            rk.ProcessLine("[x] a bat has been slain by Johan!");
            rk.ProcessLine("[x] a rat has been slain by Johan!");
            Check("recent deaths: newest first, deduped",
                rk.RecentDeaths.Count == 2
                && rk.RecentDeaths[0].Name == "a rat" && rk.RecentDeaths[1].Name == "a bat");
            rk.ProcessLine("[x] You have entered Blackburrow.");
            rk.ProcessLine("[x] a gnoll pup has been slain by Johan!");
            Check("recent deaths carry the zone they happened in",
                rk.RecentDeaths[0] is { Name: "a gnoll pup", Zone: "Blackburrow" }
                && rk.RecentDeaths[1].Zone == ""); // killed before any zone line

            // Idle finalize archives the fight; a new line starts fresh.
            CombatParser.FightRecord? archived = null;
            p.FightArchived += r => archived = r;
            p.Tick(new DateTime(2026, 8, 3, 12, 0, 30));
            Check("fight ends after 10s idle", !p.InCombat);
            Check("FightArchived fires with the frozen record",
                archived is not null && ReferenceEquals(archived, p.History[0]));
            Check("ended fight archived to history", p.History.Count == 1
                && p.History[0].Label.StartsWith("a gnoll pup") // multi-enemy pull -> "+N" suffix
                && Math.Abs(p.History[0].DurationSeconds - 18) < 0.01 // last activity = the Ts(18) line
                && p.History[0].IncomingSelfTotal == 126 // 20 melee + 6 thorns + 100 non-melee
                && p.History[0].Zone == "Clan Crushbone");

            // Timeline events captured alongside the stats.
            var ev = p.History[0].Events;
            Check("timeline: events recorded across streams", ev.Count > 10
                && ev.Any(x => x is { Stream: CombatParser.FightStream.SelfOut, Amount: > 0 })
                && ev.Any(x => x is { Stream: CombatParser.FightStream.SelfIn, Amount: > 0 })
                && ev.Any(x => x.Stream == CombatParser.FightStream.HealOut)
                && ev.Any(x => x.Stream == CombatParser.FightStream.HealIn));
            Check("timeline: miss/resist/crit flags captured",
                ev.Any(x => x is { Ability: "slash", Miss: true, Stream: CombatParser.FightStream.SelfOut })
                && ev.Any(x => x is { Ability: "Frost Breath", Resist: true, Stream: CombatParser.FightStream.SelfIn })
                && ev.Any(x => x is { Ability: "crush", Crit: true }));
            Check("timeline: offsets inside the fight window",
                ev.All(x => x.T >= 0 && x.T <= p.History[0].DurationSeconds + 0.01)
                && !p.History[0].EventsTruncated);
            p.ProcessLine($"[{Ts(40)}] You slash a rat for 5 points of damage.");
            Check("next combat line starts a fresh fight",
                p.InCombat && p.GetRows(false).Count == 1 && p.IncomingSelfTotal == 0);
            Check("history survives the reset", p.History.Count == 1);

            // Multi-mob pull label: "biggest +N".
            p.ProcessLine($"[{Ts(42)}] You slash a royal guard for 9 points of damage.");
            Check("multi-pull label gets +N", p.TargetLabel is "a rat +1" or "a royal guard +1");

            // One-word named mobs (30 Sep, rig log — Plane of Fear: Dread's
            // fights read "a thought bleeder +3"): it hits you / takes your
            // hits, so it is a mob; the groupmate beside it stays a player.
            {
                var q = new CombatParser { SelfName = "Thorrak" };
                q.ProcessLine($"[{Ts(0)}] You have entered Plane of Fear.");
                q.ProcessLine($"[{Ts(1)}] You slash Dread for 46 points of damage.");
                q.ProcessLine($"[{Ts(2)}] Genantik slashes Dread for 135 points of damage.");
                q.ProcessLine($"[{Ts(3)}] Dread hits YOU for 86 points of damage.");
                q.ProcessLine($"[{Ts(4)}] A thought bleeder bashes YOU for 9 points of damage.");
                q.ProcessLine($"[{Ts(5)}] You slash a thought bleeder for 30 points of damage.");
                Check("named mob: a one-word boss that fights you is an enemy, the groupmate is not",
                    q.IsEnemyName("Dread") && !q.IsEnemyName("Genantik") && q.TargetLabel == "Dread +1"
                    && q.GetRows(false).First(r => r.Name == "Dread").Enemy);
                q.ProcessLine($"[{Ts(6)}] You have entered Plane of Hate.");
                Check("named mob: the learned name stays in its zone", !q.IsEnemyName("Dread"));
                double mine = q.GetRows(false).FirstOrDefault(r => r.Name == "Thorrak").Total, inBefore = q.IncomingSelfTotal;
                q.ProcessLine($"[{Ts(7)}] You hit yourself for 1540 points of unresistable damage by Cannibalization I.");
                Check("cannibalize: hitting yourself is not your damage, nor incoming",
                    q.GetRows(false).FirstOrDefault(r => r.Name == "Thorrak").Total == mine && q.IncomingSelfTotal == inBefore);
                var solo = new CombatParser { SelfName = "Thorrak" };
                solo.ProcessLine($"[{Ts(10)}] You hit yourself for 1540 points of unresistable damage by Cannibalization I.");
                solo.Tick(DateTime.MaxValue);
                Check("cannibalize: alone it opens no fight (the 1 s \"fight\" stubs)", !solo.HasData && solo.History.Count == 0);

                // A raid target is a mob even when it never touches you, and names the pull over its adds.
                var fq = new CombatParser { SelfName = "Thorrak", KnownEnemy = n => n.Equals("Fright", StringComparison.OrdinalIgnoreCase) };
                fq.ProcessLine($"[{Ts(1)}] Genantik slashes Fright for 135 points of damage.");
                fq.ProcessLine($"[{Ts(2)}] Fright hits Genantik for 80 points of damage.");
                fq.ProcessLine($"[{Ts(3)}] You slash a thought bleeder for 400 points of damage.");
                Check("named mob: a raid target names the fight over a harder-hit add",
                    fq.TargetLabel == "Fright +1" && !fq.IsEnemyName("Genantik"));
            }

            // Session skill tracker: accumulates ACROSS fights (1 hit + 1 miss in
            // the first fight, 2 more hits in this one) and ignores fight resets.
            Check("session skills accumulate across fights",
                p.GetSessionSkill("slash") is { Hits: 3, Misses: 1 });
            Check("session skills count spell resists as attempts",
                p.GetSessionSkill("Burst of Flame") is { Hits: 1, Resists: 1, Attempts: 2 });
            Check("session skill hit rate", p.GetSessionSkill("slash") is { } sk
                && Math.Abs(sk.HitRate - 0.75) < 0.001);
            Check("unattempted skill is null", p.GetSessionSkill("Kick of Doom") is null);

            // Reave: the real EQL melee form + skill-up lines carry the level.
            p.ProcessLine($"[{Ts(44)}] You reave a royal guard for 24 points of damage.");
            p.ProcessLine($"[{Ts(44)}] You try to reave a royal guard, but miss!");
            p.ProcessLine($"[{Ts(44)}] You have become better at Reave! (3)");
            p.ProcessLine($"[{Ts(45)}] You have become better at Reave! (4)");
            Check("reave parses as a melee hit", p.GetSessionSkill("reave") is { Hits: 1, Misses: 1 }
                && CombatParser.IsMeleeAbility("reave"));
            Check("SCT: reave melee hit fires the outgoing lane",
                sct.Any(e => e is { Kind: CombatParser.SctKind.OutgoingSelf, Ability: "reave",
                    Amount: 24, Flavor: CombatParser.SctFlavor.Melee }));
            Check("skill-ups tracked with level (case-insensitive name)",
                p.GetSessionSkill("REAVE") is { Level: 4, Ups: 2 });

            // Progress lane events: xp / faction (sign colors) / AA — never combat.
            bool wasActive = p.InCombat;
            double durBefore = p.DurationSeconds;
            p.ProcessLine($"[{Ts(46)}] You gain experience! (3.552%)");
            p.ProcessLine($"[{Ts(46)}] Your faction standing with Burning Dead has been adjusted by -2.");
            p.ProcessLine($"[{Ts(46)}] Your faction standing with Steel Warriors has been adjusted by 5.");
            p.ProcessLine($"[{Ts(46)}] You have gained an ability point!  You now have 2 ability points.");
            Check("SCT: xp gain floats with percent text",
                sct.Any(e => e is { Kind: CombatParser.SctKind.Progress, Ability: "xp" }
                    && e.Amount > 3.5 && e.Amount < 3.6 && e.Text is not null && e.Text.StartsWith('+')));
            Check("SCT: faction down uses the proc color slot",
                sct.Any(e => e is { Kind: CombatParser.SctKind.Progress, Ability: "Burning Dead",
                    Amount: -2, Flavor: CombatParser.SctFlavor.Proc, Text: "-2" }));
            Check("SCT: faction up uses the spell color slot",
                sct.Any(e => e is { Kind: CombatParser.SctKind.Progress, Ability: "Steel Warriors",
                    Amount: 5, Flavor: CombatParser.SctFlavor.Spell, Text: "+5" }));
            Check("SCT: AA point floats big",
                sct.Any(e => e is { Kind: CombatParser.SctKind.Progress, Crit: true, Text: "AA point!" }));
            p.ProcessLine($"[{Ts(46)}] You have gained an ability point!  You now have 1 ability point.");
            Check("SCT: singular '1 ability point' still floats",
                sct.Any(e => e is { Kind: CombatParser.SctKind.Progress, Text: "AA point!", Ability: "1 total" }));
            p.ProcessLine($"[{Ts(46)}] You have improved Mastery of the Past 2 at a cost of 4 ability points.");
            Check("SCT: AA spend floats with the improved ability",
                sct.Any(e => e is { Kind: CombatParser.SctKind.Progress, Text: "-4 AA",
                    Ability: "Mastery of the Past 2", Amount: -4 }));
            Check("progress lines never touch the fight model",
                p.InCombat == wasActive && Math.Abs(p.DurationSeconds - durBefore) < 0.001);

            // Proc watcher: a spell effect with no own cast behind it is a proc;
            // a begin-cast within 12s claims it; DoTs and melee never count.
            var pw = new CombatParser { SelfName = "Johan" };
            string PTs(int s) => new DateTime(2026, 8, 10, 21, 0, 0).AddSeconds(s)
                .ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture);
            pw.ProcessLine($"[{PTs(0)}] Johan hit a gnoll pup for 120 points of fire damage by Smiting Strike.");
            pw.ProcessLine($"[{PTs(2)}] Johan hit a gnoll pup for 130 points of fire damage by Smiting Strike. (Critical)");
            Check("procs: cast-less spell damage counts as a proc",
                pw.SessionProcs.TryGetValue("Smiting Strike", out var lane)
                && lane.Count == 2 && Math.Abs(lane.Damage - 250) < 0.01
                && lane.Crits == 1 && Math.Abs(lane.Max - 130) < 0.01);
            pw.ProcessLine($"[{PTs(4)}] You begin casting Sanity Warp.");
            pw.ProcessLine($"[{PTs(6)}] Johan hit a gnoll pup for 55 points of magic damage by Sanity Warp.");
            Check("procs: a hand-cast spell is not a proc", !pw.SessionProcs.ContainsKey("Sanity Warp"));
            pw.ProcessLine($"[{PTs(30)}] Johan hit a gnoll pup for 55 points of magic damage by Sanity Warp.");
            Check("procs: the same spell cast-less later IS one (the Spellblade case)",
                pw.SessionProcs.TryGetValue("Sanity Warp", out var mixed) && mixed.Count == 1);
            pw.ProcessLine($"[{PTs(32)}] A gnoll pup has taken 40 damage from Ignite by Johan.");
            Check("procs: DoT ticks never count", !pw.SessionProcs.ContainsKey("Ignite"));
            pw.ProcessLine($"[{PTs(34)}] You slash a gnoll pup for 15 points of damage.");
            Check("procs: melee never counts", !pw.SessionProcs.ContainsKey("slash"));
            pw.ProcessLine($"[{PTs(36)}] Johan healed himself for 60 hit points by Lifetap Strike.");
            Check("procs: a cast-less heal is a heal proc",
                pw.SessionProcs.TryGetValue("Lifetap Strike", out var lt)
                && lt.Count == 1 && Math.Abs(lt.Heal - 60) < 0.01);
            // HoT ticks: the spell was cast ONCE, ticks trickle in far outside
            // the 12s window — a heal you've ever cast is never a proc.
            pw.ProcessLine($"[{PTs(40)}] You begin casting Slugs Healing V.");
            pw.ProcessLine($"[{PTs(60)}] Johan healed himself for 12 hit points by Slugs Healing.");
            pw.ProcessLine($"[{PTs(75)}] Johan healed himself for 12 hit points by Slugs Healing.");
            Check("procs: HoT ticks of a cast heal never count",
                !pw.SessionProcs.ContainsKey("Slugs Healing"));

            Check("procs: swings = your melee hits + misses", pw.SessionSwings == 1);
            double liveActive = pw.SessionActiveSeconds;
            // The last HIT is the slash at +34 s; the heal ticks at +60 s and +75 s no longer stretch the
            // fight (25 Nov), so the proc rates' active time stops with the fighting.
            Check("procs: active time accrues while fighting — to the last hit, not the last heal tick", liveActive is > 30 and < 40);
            pw.Tick(new DateTime(2026, 8, 10, 21, 2, 0)); // idle out -> Archive
            Check("procs: an archived fight keeps its active time exactly once",
                Math.Abs(pw.SessionActiveSeconds - liveActive) < 0.5);
            pw.ResetSessionSkills();
            Check("procs: the session reset clears lanes and active time",
                pw.SessionProcs.Count == 0 && pw.SessionActiveSeconds == 0 && pw.SessionSwings == 0);

            // The raid report: Leech Touch (an activated AA) and Harnessing of
            // Spirit (a buff) are not procs. Activations open the cast window;
            // known beneficial spells never count at all.
            pw.ProcessLine($"[{PTs(90)}] You activate Leech Touch.");
            pw.ProcessLine($"[{PTs(91)}] Johan hit a gnoll pup for 300 points of magic damage by Leech Touch I.");
            pw.ProcessLine($"[{PTs(92)}] Johan healed himself for 300 hit points by Leech Touch I.");
            Check("procs: an activated AA's damage and heal are not procs",
                !pw.SessionProcs.ContainsKey("Leech Touch I"));
            pw.BeneficialLookup = n => SpellDurations.BaseKey(n) == "harnessing of spirit";
            pw.ProcessLine($"[{PTs(95)}] Johan healed himself for 20 hit points by Harnessing of Spirit.");
            Check("procs: a known beneficial spell landing cast-less is a buff, not a proc",
                !pw.SessionProcs.ContainsKey("Harnessing of Spirit"));

            // Pet auto-detect: the summon prints nothing, but the pet names
            // itself on any order (lines observed 15 Aug 2026).
            var pd = new CombatParser { SelfName = "Thorrak" };
            var petBinds = new List<string>();
            pd.PetDetected += n => petBinds.Add(n);
            pd.ProcessLine($"[{PTs(0)}] Venarab says, 'Following you, Master.'");
            Check("pet: the follow response binds the pet", pd.PetName == "Venarab");
            pd.ProcessLine($"[{PTs(1)}] Venarab says, 'Following you, Master.'");
            Check("pet: re-ordering the same pet fires no rebind", petBinds.Count == 1);
            pd.ProcessLine($"[{PTs(2)}] Lober says, 'As you wish, oh great one.'");
            Check("pet: the dismiss response rebinds the newer name", pd.PetName == "Lober");
            pd.ProcessLine($"[{PTs(3)}] Guard says, 'Hail, Thorrak'");
            pd.ProcessLine($"[{PTs(3)}] Tindel says, 'so run a parser, and check the ppm'");
            Check("pet: ordinary NPC/player chatter never binds", pd.PetName == "Lober");
            pd.ProcessLine($"[{PTs(4)}] Xanuusaz told you, 'Attacking a gnoll reaver, Master.'");
            Check("pet: the private Master-tell binds (the unforgeable route)", pd.PetName == "Xanuusaz");
            pd.ProcessLine($"[{PTs(5)}] Jabantik says, 'My leader is Thorrak.'");
            Check("pet: the /pet leader answer binds by your own name", pd.PetName == "Jabantik");

            // Raid badges: every default target resolves to a drawn silhouette;
            // unknown (user-added) names get a stable monogram fallback.
            var allTargets = new RaidKills(new ConfigService()).GetView()
                .SelectMany(t => t.Targets.Select(x => x.Name)).ToList();
            Check("badges: every default raid target has a silhouette",
                allTargets.Count > 0 && allTargets.All(Views.RaidGlyphs.HasGlyph));
            var fb = Views.RaidGlyphs.For("Some Custom Boss");
            var fb2 = Views.RaidGlyphs.For("a strange mob");
            Check("badges: unknown targets fall back to a monogram",
                fb.Glyph is null && fb.Monogram == "S" && fb2.Monogram == "S"
                && Views.RaidGlyphs.For("Some Custom Boss").Tint == fb.Tint); // stable color

            // Enemy DoT tracker: one bar per same-named mob. A tick belongs to
            // the instance DUE one (its own 6s heartbeat); nobody due = a new
            // mob = the next bar. Wear-off closes the oldest; death, zoning
            // and tick silence censor.
            var ep = new CombatParser { SelfName = "Johan" };
            ep.DotDurationLookup = s => s == "Curse" ? 30.0 : null;
            string ETs(int s) => new DateTime(2026, 8, 11, 22, 0, 0).AddSeconds(s)
                .ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture);
            DateTime ET(int s) => new DateTime(2026, 8, 11, 22, 0, 0).AddSeconds(s);
            ep.ProcessLine($"[{ETs(0)}] A froglok has taken 100 damage from your Curse.");
            var dots = ep.EnemyDots(ET(1));
            Check("dots: first tick opens bar 01 with the countdown",
                dots is [{ Spell: "Curse", Target: "A froglok", Ordinal: 1, RemainingSeconds: not null }]
                && Math.Abs(dots[0].RemainingSeconds!.Value - 29) < 0.01);
            ep.ProcessLine($"[{ETs(2)}] A froglok has taken 100 damage from your Curse.");
            Check("dots: a tick when nobody is due = a second mob = bar 02",
                ep.EnemyDots(ET(3)).Select(d => d.Ordinal).OrderBy(x => x).SequenceEqual(new[] { 1, 2 }));
            ep.ProcessLine($"[{ETs(6)}] A froglok has taken 100 damage from your Curse.");
            Check("dots: a due instance owns its heartbeat tick (no third bar)",
                ep.EnemyDots(ET(7)).Count == 2);
            ep.ProcessLine($"[{ETs(8)}] Your Curse spell has worn off of a froglok.");
            Check("dots: the wear-off closes the OLDEST bar (01 fades, 02 stays)",
                ep.EnemyDots(ET(9)) is [{ Ordinal: 2 }]);
            ep.ProcessLine($"[{ETs(10)}] A froglok has taken 100 damage from your Curse.");
            ep.ProcessLine($"[{ETs(11)}] A froglok has taken 100 damage from your Curse.");
            Check("dots: a freed number is reused (new mob becomes 01 again)",
                ep.EnemyDots(ET(12)).Select(d => d.Ordinal).OrderBy(x => x).SequenceEqual(new[] { 1, 2 }));
            ep.ProcessLine($"[{ETs(12)}] Zibantik has taken 50 damage from your Curse.");
            Check("dots: single-word (player-like) targets never get bars",
                ep.EnemyDots(ET(13)).Count == 2);
            ep.ProcessLine($"[{ETs(13)}] A froglok has taken 40 damage from your Venom of the Snake.");
            Check("dots: unknown duration counts UP instead of guessing",
                ep.EnemyDots(ET(14)).First(d => d.Spell == "Venom of the Snake").RemainingSeconds is null);
            ep.ProcessLine($"[{ETs(14)}] You have slain a froglok!");
            Check("dots: death clears single-instance groups, twins wait for silence",
                ep.EnemyDots(ET(15)).All(d => d.Spell == "Curse")
                && ep.EnemyDots(ET(15)).Count == 2);
            Check("dots: tick silence culls the leftovers", ep.EnemyDots(ET(30)).Count == 0);
            ep.ProcessLine($"[{ETs(40)}] A froglok has taken 100 damage from your Curse.");
            ep.ProcessLine($"[{ETs(41)}] You have entered The Feerrott.");
            Check("dots: zoning leaves hostiles behind", ep.EnemyDots(ET(42)).Count == 0);
            ep.ProcessLine($"[{ETs(50)}] A froglok has taken 100 damage from your Curse.");
            ep.ProcessLine($"[{ETs(85)}] A froglok has taken 100 damage from your Curse.");
            Check("dots: a tick past the duration goes gray-OVERRUN, never a guessed restart",
                ep.EnemyDots(ET(86)) is [{ Overrun: true } r2]
                && Math.Abs(r2.OverrunSeconds - 6) < 0.01);

            // Landing-based debuff bars: your cast arms the detector, the
            // third-person landing names the mob — one bar per mob, closed by
            // wear-off/death, culled by the unwitnessed-overrun cap (they
            // never tick, so silence proves nothing).
            var eb = new CombatParser { SelfName = "Johan" };
            eb.DotDurationLookup = s => SpellDurations.BaseKey(s) == "envenomed bolt" ? 36.0 : null;
            eb.OtherLandingLookup = s => SpellDurations.BaseKey(s) == "envenomed bolt"
                ? ("has been poisoned.", true) : ((string, bool)?)null;
            string BTs(int s) => new DateTime(2026, 8, 11, 23, 0, 0).AddSeconds(s)
                .ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture);
            DateTime BT(int s) => new DateTime(2026, 8, 11, 23, 0, 0).AddSeconds(s);
            eb.ProcessLine($"[{BTs(0)}] You begin casting Envenomed Bolt V.");
            eb.ProcessLine($"[{BTs(3)}] A froglok has been poisoned.");
            var dbars = eb.EnemyDots(BT(4));
            Check("debuffs: your cast's landing opens bar 01 with the countdown",
                dbars is [{ Ordinal: 1, RemainingSeconds: not null }]
                && Math.Abs(dbars[0].RemainingSeconds!.Value - 35) < 0.01); // clock starts at LANDING
            eb.ProcessLine($"[{BTs(5)}] A froglok has been poisoned.");
            Check("debuffs: a landing with no cast of yours is someone else's",
                eb.EnemyDots(BT(6)).Count == 1);
            eb.ProcessLine($"[{BTs(8)}] You begin casting Envenomed Bolt V.");
            eb.ProcessLine($"[{BTs(11)}] A froglok has been poisoned.");
            Check("debuffs: second cast+landing = bar 02", eb.EnemyDots(BT(12)).Count == 2);
            Check("debuffs: non-ticking bars are exempt from the silence cull",
                eb.EnemyDots(BT(30)).Count == 2);
            eb.ProcessLine($"[{BTs(31)}] Your Envenomed Bolt spell has worn off of a froglok.");
            Check("debuffs: the wear-off closes the oldest bar",
                eb.EnemyDots(BT(32)) is [{ Ordinal: 2 }]);
            Check("debuffs: the unwitnessed-overrun cap culls the leftovers",
                eb.EnemyDots(BT(11 + 36 + 61)).Count == 0);
            eb.ProcessLine($"[{BTs(120)}] You begin casting Envenomed Bolt V.");
            eb.ProcessLine($"[{BTs(123)}] A froglok has been poisoned.");
            eb.ProcessLine($"[{BTs(130)}] You begin casting Envenomed Bolt V.");
            eb.ProcessLine($"[{BTs(133)}] A froglok has been poisoned.");
            eb.ProcessLine($"[{BTs(161)}] You begin casting Envenomed Bolt V.");
            eb.ProcessLine($"[{BTs(164)}] A froglok has been poisoned.");
            var refreshed = eb.EnemyDots(BT(165));
            Check("debuffs: a re-cast refreshes the overrun bar, no phantom third",
                refreshed.Count == 2 && refreshed.All(r => !r.Overrun));
            eb.ProcessLine($"[{BTs(170)}] You begin casting Envenomed Bolt V.");
            eb.ProcessLine($"[{BTs(181)}] A froglok has been poisoned.");
            Check("debuffs: a landing outside the cast window is ignored",
                eb.EnemyDots(BT(182)).Count == 2);

            // Ghost-bar defence (the Companion's bounded reading, JOS-140):
            // one mob, re-dot around expiry — the bar refreshes in place, it
            // never grows a phantom "02".
            var rd = new CombatParser { SelfName = "Johan" };
            rd.OtherLandingLookup = s => SpellDurations.BaseKey(s) == "venom of the snake"
                ? ("has been poisoned.", true) : ((string, bool)?)null;
            string RTs(int s) => new DateTime(2026, 8, 12, 23, 0, 0).AddSeconds(s)
                .ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture);
            DateTime RT(int s) => new DateTime(2026, 8, 12, 23, 0, 0).AddSeconds(s);
            rd.ProcessLine($"[{RTs(0)}] You begin casting Venom of the Snake.");
            rd.ProcessLine($"[{RTs(2)}] A froglok has been poisoned.");
            rd.ProcessLine($"[{RTs(4)}] A froglok has taken 40 damage from your Venom of the Snake.");
            Check("dots: the first tick joins the fresh landing — no ghost 02",
                rd.EnemyDots(RT(5)) is [{ Ordinal: 1 }]);
            rd.ProcessLine($"[{RTs(10)}] A froglok has taken 40 damage from your Venom of the Snake.");
            rd.ProcessLine($"[{RTs(16)}] A froglok has taken 40 damage from your Venom of the Snake.");
            // The dot ends (ticks stop); the re-cast lands inside the cull window.
            rd.ProcessLine($"[{RTs(26)}] You begin casting Venom of the Snake.");
            rd.ProcessLine($"[{RTs(29)}] A froglok has been poisoned.");
            Check("dots: a re-dot after the ticks stop refreshes the SAME bar",
                rd.EnemyDots(RT(30)) is [{ Ordinal: 1 }]);
            rd.ProcessLine($"[{RTs(33)}] A froglok has taken 40 damage from your Venom of the Snake.");
            rd.ProcessLine($"[{RTs(36)}] You begin casting Venom of the Snake.");
            rd.ProcessLine($"[{RTs(39)}] A froglok has been poisoned.");
            Check("dots: unknown duration always refreshes — a bar never grows a ghost",
                rd.EnemyDots(RT(40)) is [{ Ordinal: 1 }]);

            // Known duration: a re-dot in the last stretch refreshes; a landing
            // while the clock runs comfortably is a SECOND MOB (tab spread).
            var tl = new CombatParser { SelfName = "Johan" };
            tl.DotDurationLookup = s => SpellDurations.BaseKey(s) == "envenomed bolt" ? 36.0 : null;
            tl.OtherLandingLookup = s => SpellDurations.BaseKey(s) == "envenomed bolt"
                ? ("has been poisoned.", true) : ((string, bool)?)null;
            tl.ProcessLine($"[{RTs(100)}] You begin casting Envenomed Bolt V.");
            tl.ProcessLine($"[{RTs(103)}] A froglok has been poisoned.");
            tl.ProcessLine($"[{RTs(130)}] You begin casting Envenomed Bolt V.");
            tl.ProcessLine($"[{RTs(133)}] A froglok has been poisoned."); // 6s left = tail
            var tail = tl.EnemyDots(RT(134));
            Check("debuffs: a re-dot in the last stretch refreshes in place",
                tail is [{ Ordinal: 1, RemainingSeconds: not null }]
                && Math.Abs(tail[0].RemainingSeconds!.Value - 35) < 0.01);

            // Orange vs red: a landing-only known debuff flags Debuff; a bar
            // that has TICKED is damage regardless of what the library says.
            var od = new CombatParser { SelfName = "Johan" };
            od.OtherLandingLookup = s => SpellDurations.BaseKey(s) == "malosini"
                ? ("looks very uncomfortable.", true) : ((string, bool)?)null;
            od.DebuffLookup = s => SpellDurations.BaseKey(s) == "malosini";
            od.ProcessLine($"[{RTs(200)}] You begin casting Malosini.");
            od.ProcessLine($"[{RTs(203)}] A froglok looks very uncomfortable.");
            od.ProcessLine($"[{RTs(205)}] A froglok has taken 50 damage from your Curse.");
            var tinted = od.EnemyDots(RT(206));
            Check("dots: landing-only debuffs flag orange, ticked bars stay red",
                tinted.First(r => r.Spell == "Malosini").Debuff
                && !tinted.First(r => r.Spell == "Curse").Debuff);

            // Kept-fights persistence: FightRecord must survive a JSON round trip.
            var jsonOpts = new System.Text.Json.JsonSerializerOptions
            {
                PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true,
            };
            string json = System.Text.Json.JsonSerializer.Serialize(p.History.ToList(), jsonOpts);
            var back = System.Text.Json.JsonSerializer
                .Deserialize<List<CombatParser.FightRecord>>(json, jsonOpts);
            Check("fight record JSON round trip", back is { Count: 1 }
                && back[0].Label.StartsWith("a gnoll pup")
                && back[0].IncomingSelfTotal == 126
                && back[0].Damage.Any(r => r.Name == "Johan" && Math.Abs(r.Total - 118) < 0.01 && !r.Enemy)
                && back[0].Damage.Any(r => r.Enemy)
                && back[0].SelfAbilities.Any(r => r.Name == "Burst of Flame" && r.Total == 30)
                && back[0].SelfAbilities.Any(r => r.Name == "crush" && r.Crits == 1)
                && back[0].Events.Count == p.History[0].Events.Count
                && back[0].Events.Any(x => x.Miss)
                && back[0].IncomingSelfAbilities.Any(r => r.Name == "hit" && r.Total == 20));
        }
        catch (Exception ex)
        {
            report.AppendLine("EXCEPTION: " + ex);
            failures++;
        }

        string result = (failures == 0 ? "ALL PASS\n" : $"{failures} FAILURE(S)\n") + report;
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "eql_selftest_meter.txt"), result);
        Environment.ExitCode = failures == 0 ? 0 : 1;
        Shutdown();
    }

    /// <summary>Feed the log's last 60k lines through each live consumer on
    /// its own, timing per line; then all of them in the live order. Reports
    /// µs/line, the worst single line, and lines/s headroom against the log's
    /// own peak rate (65/s observed). Alerts are gagged.</summary>
    private static void RunSkyAudit(string path, string filter)
    {
        var r = SkyAudit.ReplayAsync(new ConfigService(), new[] { path }, filter, null, null).GetAwaiter().GetResult();
        File.WriteAllText(SkyAudit.ReportPath, r.Report);
    }

    private void RunBench(string path)
    {
        AlertService.Silenced = true;
        var report = new System.Text.StringBuilder();
        var all = File.ReadLines(path).ToList();
        var lines = all.Count > 60000 ? all.Skip(all.Count - 60000).ToList() : all;
        report.AppendLine($"bench: {Path.GetFileName(path)} — {lines.Count} lines (of {all.Count})");

        var cs = new ConfigService();
        var cfg = cs.LoadSettings();
        Models.Loadout? lo = null;
        try { lo = cs.LoadLoadout(cfg.ActiveLoadout); } catch { /* broken loadout */ }
        if (lo is not null) { cfg.Triggers = lo.Triggers; cfg.ActiveLoadout = lo.Name; }
        cfg.Triggers.RemoveAll(t => t.Panel == Models.Panels.TimerAuto);
        cfg.Triggers.AddRange(cs.BuildRespawnTriggers());
        report.AppendLine($"loadout: {cfg.ActiveLoadout} — {cfg.Triggers.Count} triggers ({cfg.Triggers.Count(t => t.Enabled)} enabled)");

        var alerts = new AlertService();
        var engine = new TriggerEngine(cfg, alerts);
        var combat = new CombatParser { SelfName = "Thorrak", PetName = "Jobaner" };
        var raids = new RaidKills(cs, Path.Combine(Path.GetTempPath(), "eql_bench_raids.json"));
        var loot = new LootTracker(cs, Path.Combine(Path.GetTempPath(), "eql_bench_loot.json"));
        var sky = new SkyQuests(cs, loot, Path.Combine(Path.GetTempPath(), "eql_bench_sky.json"));
        var quests = new QuestLines(cs, loot, Path.Combine(Path.GetTempPath(), "eql_bench_lines.json"));
        var lib = new SpellLibrary(cs);
        var dur = new SpellDurations(cs, lib, Path.Combine(Path.GetTempPath(), "eql_bench_dur.json"));
        var cond = new ConditionWatcher(lib);
        var learner = new Services.RespawnLearner();
        var helper = new SkyHelper(sky);
        var session = new SessionStats();

        var consumers = new (string Name, Action<string> Feed)[]
        {
            ("TriggerEngine", engine.ProcessLine),
            ("CombatParser", combat.ProcessLine),
            ("RaidKills", l => raids.ProcessLine(l)),
            ("LootTracker", l => loot.ProcessLine(l)),
            ("SkyQuests", sky.ProcessLine),
            ("QuestLines", quests.ProcessLine),
            ("SpellLibrary.MarkSeen", lib.MarkSeenFromLine),
            ("SpellDurations", dur.ProcessLine),
            ("ConditionWatcher", cond.ProcessLine),
            ("RespawnLearner", learner.ProcessLine),
            ("SkyHelper", helper.ProcessLine),
            ("SessionStats", session.ProcessLine),
        };

        report.AppendLine();
        report.AppendLine($"{"consumer",-24} {"µs/line",10} {"worst ms",10} {"total ms",10}   worst line");
        double totalUs = 0;
        var sw = new System.Diagnostics.Stopwatch();
        foreach (var (name, feed) in consumers)
        {
            long worstTicks = 0; string worstLine = "";
            long sum = 0;
            foreach (var line in lines)
            {
                sw.Restart();
                try { feed(line); } catch (Exception ex) { report.AppendLine($"  !! {name} threw on: {line}\n     {ex.Message}"); }
                sw.Stop();
                sum += sw.ElapsedTicks;
                if (sw.ElapsedTicks > worstTicks) { worstTicks = sw.ElapsedTicks; worstLine = line; }
            }
            double us = sum * 1e6 / System.Diagnostics.Stopwatch.Frequency / lines.Count;
            double worstMs = worstTicks * 1e3 / System.Diagnostics.Stopwatch.Frequency;
            double totalMs = sum * 1e3 / System.Diagnostics.Stopwatch.Frequency;
            totalUs += us;
            report.AppendLine($"{name,-24} {us,10:0.0} {worstMs,10:0.00} {totalMs,10:0}   {Trunc(worstLine, 90)}");
        }
        report.AppendLine($"{"ALL (sum)",-24} {totalUs,10:0.0}");
        report.AppendLine();
        report.AppendLine($"per-line budget at the log's peak (65 lines/s): {1e6 / 65:0} µs — headroom ×{1e6 / 65 / Math.Max(1, totalUs):0}");
        report.AppendLine($"at p99 (26 lines/s): {1e6 / 26:0} µs — headroom ×{1e6 / 26 / Math.Max(1, totalUs):0}");

        // The engine's bar tick — what the UI thread pays 15× a second.
        sw.Restart();
        for (int i = 0; i < 200; i++) engine.TickForBench();
        sw.Stop();
        report.AppendLine($"TriggerEngine.Tick: {sw.Elapsed.TotalMilliseconds / 200:0.000} ms per tick with {engine.Bars.Count} bars live");

        foreach (var f in new[] { "eql_bench_raids.json", "eql_bench_loot.json", "eql_bench_sky.json", "eql_bench_lines.json", "eql_bench_dur.json" })
            try { File.Delete(Path.Combine(Path.GetTempPath(), f)); } catch { /* temp */ }
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "eql_bench.txt"), report.ToString());
    }

    private static string Trunc(string s, int n) => s.Length <= n ? s : s[..n] + "…";

    private void RunReplay(string path)
    {
        var report = new System.Text.StringBuilder();
        try
        {
            var m = System.Text.RegularExpressions.Regex.Match(
                Path.GetFileName(path), @"^eqlog_(?<name>[A-Za-z]+)[_.]");
            var p = new CombatParser { SelfName = m.Success ? m.Groups["name"].Value : "You" };
            var sctCounts = new Dictionary<CombatParser.SctKind, int>();
            p.SctEvent += hit => sctCounts[hit.Kind] = 1 + sctCounts.GetValueOrDefault(hit.Kind);

            // Duration learner dry-run against the real log (throwaway store).
            string durReplayPath = Path.Combine(Path.GetTempPath(), "eql_replay_durations.json");
            File.Delete(durReplayPath);
            var replayCs = new ConfigService();
            var replayDur = new SpellDurations(replayCs, new SpellLibrary(replayCs), durReplayPath);
            var learned = new List<string>();
            replayDur.SampleLearned += (spell, sec, n) => learned.Add($"{spell}: {sec:0}s (sample {n})");

            int lines = 0;
            int lootUp = 0, lootKept = 0, lootSold = 0;
            long lootCopper = 0;
            var tsRx = new System.Text.RegularExpressions.Regex(@"^\[.+?\]\s?");
            foreach (var line in File.ReadLines(path))
            {
                p.Replay(line);
                replayDur.ProcessLine(line);
                lines++;
                if (LootTracker.TryParseLoot(tsRx.Replace(line, "", 1), out var lk, out _, out _, out _, out long lc, out _))
                {
                    if (lk == LootTracker.LootKind.Upgrade) lootUp++;
                    else if (lk == LootTracker.LootKind.Kept) lootKept++;
                    else { lootSold++; lootCopper += lc; }
                }
            }
            p.Tick(DateTime.MaxValue);

            report.AppendLine($"lines: {lines}   fights: {p.History.Count}   self: {p.SelfName}");
            report.AppendLine($"--- learned durations ({learned.Count} samples) ---");
            foreach (var l in learned) report.AppendLine("  " + l);
            File.Delete(durReplayPath);
            report.AppendLine("SCT events: " + string.Join("  ",
                sctCounts.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value}")));

            var dmg = new Dictionary<string, double>();
            var abil = new Dictionary<string, (double Total, int Hits, int Misses, int Resists, int Crits)>();
            foreach (var f in p.History)
            {
                foreach (var r in f.Damage.Where(r => !r.Enemy))
                    dmg[r.Name] = dmg.GetValueOrDefault(r.Name) + r.Total;
                foreach (var a in f.SelfAbilities)
                {
                    var cur = abil.GetValueOrDefault(a.Name);
                    abil[a.Name] = (cur.Total + a.Total, cur.Hits + a.Hits, cur.Misses + a.Misses,
                        cur.Resists + a.Resists, cur.Crits + a.Crits);
                }
            }
            report.AppendLine("--- player damage across all fights ---");
            foreach (var kv in dmg.OrderByDescending(kv => kv.Value).Take(8))
                report.AppendLine($"  {kv.Key}: {kv.Value:N0}");
            report.AppendLine("--- your abilities (total / hits / misses / resists / crits) ---");
            foreach (var kv in abil.OrderByDescending(kv => kv.Value.Total).Take(14))
                report.AppendLine($"  {kv.Key}: {kv.Value.Total:N0} / {kv.Value.Hits} / {kv.Value.Misses} / {kv.Value.Resists} / {kv.Value.Crits}");
            double incoming = p.History.Sum(f => f.IncomingSelfTotal);
            report.AppendLine($"--- incoming on you across all fights: {incoming:N0} ---");
            var incAb = new Dictionary<string, double>();
            foreach (var f in p.History)
                foreach (var a in f.IncomingSelfAbilities)
                    incAb[a.Name] = incAb.GetValueOrDefault(a.Name) + a.Total;
            foreach (var kv in incAb.OrderByDescending(kv => kv.Value).Take(8))
                report.AppendLine($"  {kv.Key}: {kv.Value:N0}");
            report.AppendLine($"--- loot: {lootUp} upgrades, {lootKept} kept, {lootSold} vendored for {LootTracker.FormatCoins(lootCopper)} ---");
            report.AppendLine("--- last fights (newest first) ---");
            foreach (var f in p.History.Take(20))
                report.AppendLine($"  {f.EndedAt:dd MMM HH:mm:ss}  {f.Label}  {f.DurationSeconds:0}s");

            // Proc watcher probe (the Companion's table, on OUR log): lanes with
            // counts, damage/heal, and both rates over the session denominators.
            double activeSec = p.SessionActiveSeconds;
            int swings = p.SessionSwings;
            report.AppendLine($"--- procs: active {activeSec / 60:0.0} min · {swings:N0} swings ---");
            foreach (var kv in p.SessionProcs.OrderByDescending(kv => kv.Value.Count).Take(12))
            {
                var v = kv.Value;
                string amounts = v.Damage > 0 ? $"{v.Damage:N0} dmg" : $"{v.Heal:N0} healed";
                report.AppendLine($"  {kv.Key}: x{v.Count} · {amounts} · " +
                    $"{(activeSec >= 10 ? $"{v.Count * 60 / activeSec:0.00}/min" : "-")} · " +
                    $"{(swings >= 20 ? $"{100.0 * v.Count / swings:0.00}/100 swings" : "-")}");
            }
            Environment.ExitCode = 0;
        }
        catch (Exception ex)
        {
            report.AppendLine("EXCEPTION: " + ex);
            Environment.ExitCode = 1;
        }
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "eql_replay.txt"), report.ToString());
        Shutdown();
    }

    /// <summary>Dev tool: render every raid-badge silhouette plus the whole
    /// default target list to a PNG contact sheet, for eyeballing the vectors
    /// without launching the app (`--render-glyphs [out.png]`).</summary>
    private void RenderGlyphSheet(string outPath)
    {
        const int cols = 5, cellW = 130, cellH = 128, stripCell = 150, stripRowH = 44;
        var keys = RaidGlyphs.GlyphKeys.ToList();
        var targets = new RaidKills(new ConfigService()).GetView()
            .SelectMany(t => t.Targets.Select(x => x.Name)).ToList();

        int glyphRows = (keys.Count + cols - 1) / cols;
        int stripCols = 4, stripRows = (targets.Count + stripCols - 1) / stripCols;
        int clsCount = Views.ClassGlyphs.ClassNames.Count();
        int clsRows = (clsCount + cols - 1) / cols;
        int width = Math.Max(cols * cellW, stripCols * stripCell);
        int height = glyphRows * cellH + 40 + stripRows * stripRowH + 30 + 26 + clsRows * cellH + 20;

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x12, 0x17, 0x22)), null,
                new Rect(0, 0, width, height));
            var face = new Typeface("Segoe UI");

            for (int i = 0; i < keys.Count; i++)
            {
                double cx = i % cols * cellW + cellW / 2.0;
                double cy = i / cols * cellH + 52;
                DrawBadge(dc, RaidGlyphs.GlyphFor(keys[i]), Color.FromRgb(0x9F, 0xB6, 0xD4), null, cx, cy, 84);
                var ft = new FormattedText(keys[i], System.Globalization.CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, face, 13, Brushes.LightGray, 1.0);
                dc.DrawText(ft, new Point(cx - ft.Width / 2, cy + 50));
            }

            double stripTop = glyphRows * cellH + 40;
            for (int i = 0; i < targets.Count; i++)
            {
                double x = i % stripCols * stripCell + 24;
                double y = stripTop + i / stripCols * stripRowH + 16;
                var b = RaidGlyphs.For(targets[i]);
                DrawBadge(dc, b.Glyph, b.Tint, b.Monogram, x, y, 26);
                var ft = new FormattedText(targets[i], System.Globalization.CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, face, 10, Brushes.Gray, 1.0);
                dc.DrawText(ft, new Point(x + 18, y - ft.Height / 2));
            }

            // Class glyphs (Plane of Sky badge strip) — big for detail work,
            // small for the at-size read.
            var classes = Views.ClassGlyphs.ClassNames.ToList();
            double clsTop = stripTop + stripRows * stripRowH + 26;
            for (int i = 0; i < classes.Count; i++)
            {
                double cx = i % cols * cellW + cellW / 2.0;
                double cy = clsTop + i / cols * cellH + 52;
                DrawBadge(dc, Views.ClassGlyphs.For(classes[i]), Color.FromRgb(0x9F, 0xB6, 0xD4), null, cx, cy, 84);
                DrawBadge(dc, Views.ClassGlyphs.For(classes[i]), Color.FromRgb(0x9F, 0xB6, 0xD4), null,
                    cx + cellW / 2.0 - 22, cy - 30, 30);
                var ft = new FormattedText(classes[i], System.Globalization.CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, face, 12, Brushes.LightGray, 1.0);
                dc.DrawText(ft, new Point(cx - ft.Width / 2, cy + 50));
            }
        }

        var bmp = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(outPath);
        enc.Save(fs);
    }

    /// <summary>Open the Manager on <paramref name="page"/> off-screen and
    /// save its client area as a PNG.</summary>
    private static void RenderManagerPage(string page, string outPath, bool bottom)
    {
        Window mgr;
        // "character:<tab>" renders the Character window on a tab instead
        // (the selftest's inventory fixture in %TEMP% feeds it when present).
        if (page.Equals("toolbar", StringComparison.OrdinalIgnoreCase)
            || page.StartsWith("toolbar:", StringComparison.OrdinalIgnoreCase))
        {
            // The toolbar with a live view-model: "toolbar:hidden" shows the
            // eye in its panels-hidden state, "toolbar:catchup" the progress
            // card of a catch-up mid-run, "toolbar:working" locked + muted +
            // the tradeskill card open + badges, "toolbar:labels" the same
            // with a label under every key.
            var cs0 = new ConfigService();
            var cfg0 = cs0.LoadSettings();
            bool working = page.EndsWith(":working", StringComparison.OrdinalIgnoreCase) || page.EndsWith(":labels", StringComparison.OrdinalIgnoreCase);
            bool playing = page.EndsWith(":playing", StringComparison.OrdinalIgnoreCase); // sound on, shown, locked: every state key neutral
            bool open = page.EndsWith(":open", StringComparison.OrdinalIgnoreCase);       // muted, hidden, unlocked: all three red
            var vm = new ViewModels.OverlayViewModel(new TriggerEngine(cfg0, new AlertService()), cfg0)
            {
                PanelsHidden = page.EndsWith(":hidden", StringComparison.OrdinalIgnoreCase) || open,
                Progress = page.EndsWith(":catchup", StringComparison.OrdinalIgnoreCase)
                    ? new ReparseProgress("eqlog_Thorrak_paineel.txt", 1, 1, 61_300_000, 142_000_000, 41_200, Verb: "Catching up")
                    : null,
                LogStatus = "Following eqlog_Thorrak_paineel.txt",
                LoadoutName = working ? "Charm ENC" : "Default",
                ToolbarLabels = page.EndsWith(":labels", StringComparison.OrdinalIgnoreCase) || playing || open,
                Locked = working || playing,
                Muted = working || open,
                TradeskillOpen = working,
                QuestBadge = working ? 2 : 0,
                LootBadge = working ? 5 : 0,
            };
            var tb = new Views.ToolbarWindow(cs0)
            {
                DataContext = vm,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            tb.Show();
            mgr = tb;
        }
        else if (page.Equals("raids", StringComparison.OrdinalIgnoreCase) || page.Equals("raids:classic", StringComparison.OrdinalIgnoreCase))
        {
            // The Raid kills window on scratch files: a first-run target list with a few Kunark kills (page "raids"
            // opens on the Kunark tab, "raids:classic" on Classic).
            string rdir = Path.Combine(Path.GetTempPath(), "eql_render_raids");
            try { if (Directory.Exists(rdir)) Directory.Delete(rdir, true); } catch { /* fresh */ }
            Directory.CreateDirectory(rdir);
            var rdemo = new RaidKills(new ConfigService(), Path.Combine(rdir, "raid-kills.json"), Path.Combine(rdir, "raid-targets.json"));
            var rnow = DateTime.Now;
            rdemo.ProcessLine("[x] You have entered Lake of Ill Omen - Solo.", rnow.AddHours(-30));
            rdemo.ProcessLine("[x] Faydedar has been slain by Thorrak!", rnow.AddHours(-30));
            rdemo.ProcessLine("[x] You have entered Lake of Ill Omen - Solo 1 (Awakened).", rnow.AddHours(-29));
            rdemo.ProcessLine("[x] Faydedar has been slain by Thorrak!", rnow.AddHours(-29));
            rdemo.ProcessLine("[x] You have entered Skyfire Mountains - Solo.", rnow.AddHours(-5));
            rdemo.ProcessLine("[x] Gorenaire has been slain by Thorrak!", rnow.AddHours(-5));
            rdemo.ProcessLine("[x] Talendor has been slain by Thorrak!", rnow.AddHours(-4));
            rdemo.ProcessLine("[x] You have entered Permafrost Caverns - Solo.", rnow.AddHours(-3));
            rdemo.ProcessLine("[x] Lady Vox has been slain by Thorrak!", rnow.AddHours(-3));
            var rk = new Views.RaidKillsWindow(rdemo)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false, Height = 660,
            };
            rk.Show();
            rk.ShowEra(page.EndsWith(":classic", StringComparison.OrdinalIgnoreCase) ? "classic" : "kunark");
            rk.MarkCopiedForTest("/way 2889 2714 -76");
            mgr = rk;
        }
        else if (page.Equals("recap", StringComparison.OrdinalIgnoreCase))
        {
            // A synthetic death in a defensive stance, killed mostly by spells.
            DateTime at = new(2026, 9, 8, 16, 35, 5);
            var ev = new List<CombatParser.RecapEntry>
            {
                new(at.AddSeconds(-15), "a windrider drake", "flames", 77, false, false, Flavor: CombatParser.SctFlavor.Spell),
                new(at.AddSeconds(-15), "Sister of the Spire", "hit", 344, false, false),
                new(at.AddSeconds(-14), "A greater sphinx", "claw", 744, false, false),
                new(at.AddSeconds(-13), "a windrider drake", "Thunderbolt", 480, false, false, Flavor: CombatParser.SctFlavor.Spell),
                new(at.AddSeconds(-11), "Thorrak", "Slugs Healing", 518, true, false),
                new(at.AddSeconds(-10), "Sister of the Spire", "bash", 69, false, false),
                new(at.AddSeconds(-9), "a windrider drake", "Draught of Fire", 498, false, false, Flavor: CombatParser.SctFlavor.Spell),
                new(at.AddSeconds(-7), "Thorrak", "Drain Soul", 699, true, false),
                new(at.AddSeconds(-6), "A windrider drake", "bite", 228, false, false),
                new(at.AddSeconds(-5), "a windrider drake", "Whirlwind", 80, false, false, Flavor: CombatParser.SctFlavor.Spell),
                new(at.AddSeconds(-4), "Sister of the Spire", "kick", 0, false, false, Miss: true),
                new(at.AddSeconds(-2), "a windrider drake", "Mana Detonation", 640, false, false, Flavor: CombatParser.SctFlavor.Spell),
                new(at.AddSeconds(-1), "a windrider drake", "Mana Detonation", 640, false, false, Flavor: CombatParser.SctFlavor.Spell),
            };
            var recap = new Views.DeathRecapWindow(new CombatParser.DeathEvent(at, "a windrider drake", ev, "defensive"))
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            recap.Show();
            mgr = recap;
        }
        else if (page.Equals("meter:pets", StringComparison.OrdinalIgnoreCase) || page.Equals("meter:pets:open", StringComparison.OrdinalIgnoreCase))
        {
            // Two pets at once (27 Dec): the rig log's Cazel fight in miniature — the warder, the air
            // pet and you; folded, or (":open") everything ranked together with the warder unfolded.
            var mp = new CombatParser { SelfName = "Thorrak" };
            var b0 = new DateTime(2026, 12, 27, 1, 28, 21);
            string MT(int sec) => b0.AddSeconds(sec).ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture);
            mp.ProcessLine($"[{MT(0)}] Thorrak`s warder told you, 'Attacking Cazel Master.'");
            mp.ProcessLine($"[{MT(0)}] Jentik told you, 'Attacking Cazel Master.'");
            for (int i = 0; i < 16; i++)
            {
                mp.ProcessLine($"[{MT(i * 4)}] You slash Cazel for {140 + i % 3 * 10} points of damage.");
                mp.ProcessLine($"[{MT(i * 4)}] You pierce Cazel for {30 + i % 2 * 5} points of damage.");
                mp.ProcessLine($"[{MT(i * 4 + 1)}] Thorrak`s warder punches Cazel for {230 + i % 4 * 6} points of damage.");
                mp.ProcessLine($"[{MT(i * 4 + 1)}] Thorrak`s warder hit Cazel for {70} points of disease damage by Spirit of Vermin Strike.");
                mp.ProcessLine($"[{MT(i * 4 + 2)}] Cazel has taken {46} damage from Envenomed Breath by Thorrak`s warder.");
                mp.ProcessLine($"[{MT(i * 4 + 2)}] Thorrak`s warder cleaves Cazel for {43} points of damage.");
                mp.ProcessLine($"[{MT(i * 4 + 2)}] Jentik punches Cazel for {170 + i % 3 * 4} points of damage.");
                mp.ProcessLine($"[{MT(i * 4 + 3)}] Jentik kicks Cazel for {38} points of damage.");
                mp.ProcessLine($"[{MT(i * 4 + 3)}] Jentik strikes Cazel for {37} points of damage.");
                mp.ProcessLine($"[{MT(i * 4 + 3)}] Cazel slashes Thorrak`s warder for {120 + i * 3} points of damage.");
                if (i % 3 == 0) mp.ProcessLine($"[{MT(i * 4 + 3)}] Cazel slashes Jentik for {95} points of damage.");
            }
            var meter = new Views.MeterWindow(new ConfigService(), mp, new LootTracker(new ConfigService()), 1.0,
                Array.Empty<string>(), false, false, soloMode: true)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            meter.Show();
            bool open = page.EndsWith(":open", StringComparison.OrdinalIgnoreCase);
            meter.SetSelfExpandedForTest(open);
            if (open) meter.SetPetExpandedForTest("Thorrak`s warder", true);
            mgr = meter;
        }
        else if (page.Equals("meter:incoming", StringComparison.OrdinalIgnoreCase)
                 || page.Equals("meter:incoming:quiet", StringComparison.OrdinalIgnoreCase)
                 || page.Equals("meter:ending", StringComparison.OrdinalIgnoreCase)
                 || page.Equals("meter:mini", StringComparison.OrdinalIgnoreCase))
        {
            // The DPS meter with the incoming chart docked as its cap: a
            // spell-heavy window mid-fight, or folded to the header while quiet.
            // meter:ending — the same fight gone quiet three seconds ago, so the
            // subline counts its end down ("· ends in 7s").
            var mp = new CombatParser { SelfName = "Thorrak", PetName = "Garn" };
            bool ending = page.Equals("meter:ending", StringComparison.OrdinalIgnoreCase);
            var mBase = ending ? DateTime.Now.AddSeconds(-14) : new DateTime(2026, 9, 8, 20, 0, 0);
            string MT(int sec) => mBase.AddSeconds(sec).ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture);
            for (int i = 0; i < 6; i++)
            {
                mp.ProcessLine($"[{MT(i * 2)}] Thorrak slashes a thunder spirit princess for {280 + i * 15} points of damage.");
                mp.ProcessLine($"[{MT(i * 2 + 1)}] Garn bites a thunder spirit princess for {90 + i * 5} points of damage.");
                mp.ProcessLine($"[{MT(i * 2 + 1)}] Thorrak hit a thunder spirit princess for {160 + i * 10} points of disease damage by Spear of Disease.");
                mp.ProcessLine($"[{MT(i * 2 + 1)}] a thunder spirit princess hit YOU for {300 + i * 20} points of cold damage by Frost Spear.");
            }
            var iw = new IncomingWatch();
            if (!page.EndsWith(":quiet", StringComparison.OrdinalIgnoreCase))
            {
                var now = DateTime.Now;
                double[] m = { 80, 300, 500, 0, 0, 60, 0, 40, 180, 0, 0, 0, 0, 0, 100 };
                double[] sp = { 100, 0, 0, 400, 0, 0, 420, 0, 0, 80, 0, 0, 550, 550, 0 };
                for (int i = 0; i < 15; i++)
                {
                    if (m[i] > 0) iw.Add(now.AddSeconds(-(14 - i)), m[i], spell: false);
                    if (sp[i] > 0) iw.Add(now.AddSeconds(-(14 - i)), sp[i], spell: true);
                }
            }
            var meter = new Views.MeterWindow(new ConfigService(), mp, new LootTracker(new ConfigService()), 1.0,
                Array.Empty<string>(), false, false, soloMode: true)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            meter.Show();
            meter.SetIncoming(iw, () => "defensive", 15, foldQuiet: true);
            if (page.Equals("meter:mini", StringComparison.OrdinalIgnoreCase)) meter.SetMinimizedForTest(true); // the cap goes too
            mgr = meter;
        }
        else if (page.Equals("tradeskill", StringComparison.OrdinalIgnoreCase) || page.StartsWith("tradeskill:", StringComparison.OrdinalIgnoreCase))
        {
            // The tradeskill helper: Brewing mid-session on Skull Ale
            // (tradeskill), the whole ladder (tradeskill:ladder), or
            // Blacksmithing the moment Metal Bits went trivial (tradeskill:trivial).
            var tsd = new TradeskillData();
            var tsw = new TradeskillWatch(tsd, null);
            var t0 = DateTime.Now.AddMinutes(-25);
            string L(int sec, string body) => $"[{t0.AddSeconds(sec).ToString("ddd MMM d HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)}] {body}";
            bool trivial = page.EndsWith(":trivial", StringComparison.OrdinalIgnoreCase);
            tsw.ProcessLine(L(0, "You have entered Paineel."), live: false);
            if (trivial)
            {
                tsw.SetValue("Blacksmithing", 38);
                tsw.StartSession("Blacksmithing");
                tsw.ProcessLine(L(1, "You purchased 40 Small Piece of Ore from Klok Lagnoz for  21 platinum 2 gold."));
                int sk = 38;
                for (int i = 0; i < 14; i++)
                {
                    tsw.ProcessLine(L(5 + i * 3, i % 4 == 3 ? "You lacked the skills to fashion Metal Bits." : "You have fashioned the items together to create something new: Metal Bits."));
                    if (i % 5 == 2) tsw.ProcessLine(L(6 + i * 3, $"You have become better at Blacksmithing! ({++sk})"));
                }
                tsw.ProcessLine(L(60, "You can no longer advance your skill from making this item."));
                tsw.ProcessLine(L(60, "You have fashioned the items together to create something new: Metal Bits."));
            }
            else
            {
                tsw.SetValue("Brewing", 68);
                tsw.StartSession("Brewing");
                tsw.ProcessLine(L(1, "You purchased 20 Vinegar from Innkeep Seke for  12 platinum 4 gold."));
                tsw.ProcessLine(L(2, "Your Location is 955.20, 788.70, -65.00")); // at Paineel's brew barrel — the card says so
                int sk = 68;
                for (int i = 0; i < 42; i++)
                {
                    tsw.ProcessLine(L(5 + i * 3, i % 4 == 1 ? "You lacked the skills to fashion Skull Ale." : "You have fashioned the items together to create something new: Skull Ale."));
                    if (sk < 87 && i % 2 == 0) tsw.ProcessLine(L(6 + i * 3, $"You have become better at Brewing! ({++sk})"));
                }
            }
            var win = new Views.TradeskillWindow(tsw, new ConfigService(), 1.0, ladder: page.EndsWith(":ladder", StringComparison.OrdinalIgnoreCase), bagCounts: false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
                BagCount = item => item switch { "Short Beer" => 18, "Spices" => 21, "Vinegar" => 3, "Cyclops skull" => 1, "Small Piece of Ore" => 26, "Water Flask" => 12, _ => -1 },
            };
            win.ApplySettings(1.0, win.ShowsLadder, bagCounts: true);
            win.Show();
            win.Refresh();
            mgr = win;
        }
        else if (page.Equals("faction", StringComparison.OrdinalIgnoreCase) || page.StartsWith("faction:", StringComparison.OrdinalIgnoreCase))
        {
            // The faction helper card: a hit (faction), the cap (faction:maxed), the wrong way (faction:bad).
            var rb = RaceDemo(DateTime.Now.AddHours(-2));
            rb.SetTracked("Human (Qeynos)", true); rb.SetTracked("High Elf", true);
            var f0 = DateTime.Now.AddMinutes(-30);
            string FL(int i, string body) => $"[{f0.AddSeconds(i).ToString("ddd MMM d HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)}] {body}";
            rb.ProcessLine(FL(0, "You have slain a gnoll elite!"), live: false); rb.ProcessLine(FL(0, "Your faction standing with Guards of Qeynos has been adjusted by 5."), live: false);
            var win = new Views.FactionHelperWindow(rb, new ConfigService(), 1.0)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            win.SetLocked(true);
            win.Show();
            if (page.EndsWith(":standing", StringComparison.OrdinalIgnoreCase)) win.Refresh(); // no hit yet: the tracked races' open factions
            else if (page.EndsWith(":maxed", StringComparison.OrdinalIgnoreCase)) win.ShowDemo("maxed", "Human (Qeynos)", "Merchants of Qeynos", 0, null);
            else if (page.EndsWith(":bad", StringComparison.OrdinalIgnoreCase)) win.ShowDemo("hit", "High Elf", "Keepers of the Art", -190, "an ogre guard");
            else win.ShowDemo("hit", "Human (Qeynos)", "Guards of Qeynos", 5, "a gnoll elite");
            mgr = win;
        }
        else if (page.Equals("incoming", StringComparison.OrdinalIgnoreCase))
        {
            // A synthetic spell-heavy window in a defensive stance.
            var iw = new IncomingWatch();
            var now = DateTime.Now;
            double[] m = { 80, 300, 500, 0, 0, 60, 0, 40, 180, 0, 0, 0, 0, 0, 100 };
            double[] sp = { 100, 0, 0, 400, 0, 0, 420, 0, 0, 80, 0, 0, 550, 550, 0 };
            for (int i = 0; i < 15; i++)
            {
                if (m[i] > 0) iw.Add(now.AddSeconds(-(14 - i)), m[i], spell: false);
                if (sp[i] > 0) iw.Add(now.AddSeconds(-(14 - i)), sp[i], spell: true);
            }
            var win = new Views.IncomingWindow(iw, () => "defensive", new ConfigService(), 1.0, 15)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            win.SetLocked(true);
            win.Show();
            win.Refresh();
            mgr = win;
        }
        else if (page.Equals("conditions", StringComparison.OrdinalIgnoreCase)
                 || page.Equals("conditions:ds", StringComparison.OrdinalIgnoreCase))
        {
            // The condition badges: every badge with three damage shields beside them / the shields alone
            // (flames on you and the pet, thorns on you, frost on the pet).
            var watcher = new ConditionWatcher(new SpellLibrary(new ConfigService()));
            if (page.Equals("conditions", StringComparison.OrdinalIgnoreCase)) watcher.AddDemo();
            var shields = new DamageShieldWatch();
            shields.AddDemo(DateTime.Now);
            var win = new Views.ConditionsWindow(watcher, new ConfigService(), 1.0, shields)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            win.SetLocked(true);
            win.Show();
            win.RefreshNow();
            mgr = win;
        }
        else if (page.Equals("charm", StringComparison.OrdinalIgnoreCase)
                 || page.Equals("charm:broke", StringComparison.OrdinalIgnoreCase)
                 || page.Equals("mez", StringComparison.OrdinalIgnoreCase))
        {
            // The crowd-control panels on the demo state: the charm card
            // holding / broken, the mez panel with a due, a broken and an
            // assumed row.
            var cc = new CrowdControl(null, null);
            cc.SeedDemo(DateTime.Now, broke: !page.Equals("charm", StringComparison.OrdinalIgnoreCase));
            Window win = page.StartsWith("charm", StringComparison.OrdinalIgnoreCase)
                ? new Views.CharmWindow(cc, new ConfigService(), 1.0)
                : new Views.MezWindow(cc, new ConfigService(), 1.0);
            win.WindowStartupLocation = WindowStartupLocation.Manual;
            win.Left = -10000; win.Top = -10000; win.ShowInTaskbar = false; win.ShowActivated = false;
            if (win is Views.CharmWindow cw) { cw.SetLocked(true); cw.Show(); cw.Refresh(); }
            else if (win is Views.MezWindow mw) { mw.SetLocked(true); mw.Show(); mw.Refresh(); }
            mgr = win;
        }
        else if (page.Equals("session", StringComparison.OrdinalIgnoreCase) || page.Equals("session:armed", StringComparison.OrdinalIgnoreCase)
                 || page.Equals("session:afk", StringComparison.OrdinalIgnoreCase))
        {
            // The session stats panel on its demo evening: the running clock and the RESET key
            // (session:armed — after the first click, "RESET?" in red; session:afk — paused six minutes ago).
            var demo = new SessionStats();
            demo.AddDemo(DateTime.Now.AddMinutes(page.EndsWith(":afk", StringComparison.OrdinalIgnoreCase) ? -6 : 0));
            if (page.EndsWith(":afk", StringComparison.OrdinalIgnoreCase))
                demo.ProcessLine($"[{DateTime.Now.AddMinutes(-6).AddSeconds(5).ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)}] You are now A.F.K. (Away From Keyboard).");
            var sw = new Views.SessionStatsWindow(demo, new ConfigService(), 1.0,
                SessionStats.Slice.ZoneSession, exactTier: false, SessionStats.Basis.Active)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            sw.Show();
            sw.Refresh();
            if (page.EndsWith(":armed", StringComparison.OrdinalIgnoreCase)) sw.ClickResetForTest();
            mgr = sw;
        }
        else if (page.Equals("sct", StringComparison.OrdinalIgnoreCase))
        {
            // One combat-text lane, unlocked, with a crit, a spell and a proc frozen mid-flight.
            var lane = new Views.SctLaneWindow(new ConfigService(), "sctRender", "Outgoing",
                new SolidColorBrush(Color.FromRgb(0xFF, 0xD5, 0x4F)), new SolidColorBrush(Color.FromRgb(0x9F, 0xA8, 0xDA)), new SolidColorBrush(Color.FromRgb(0x80, 0xCB, 0xC4)),
                1.0, 22, 500, 260, 220, -10000, -10000)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            lane.Show();
            lane.SetLocked(false);
            lane.FreezeForRender();
            mgr = lane;
        }
        else if (page.Equals("quests:house", StringComparison.OrdinalIgnoreCase))
        {
            // Quest item housekeeping on a scratch ledger: a few looted turn-in
            // items, every quest done so all of them read spare, the rows unfolded.
            string hp = Path.Combine(Path.GetTempPath(), "eql_render_house");
            Directory.CreateDirectory(hp);
            foreach (var f in Directory.GetFiles(hp)) try { File.Delete(f); } catch { /* scratch */ }
            var cs = new ConfigService();
            var loot = new LootTracker(cs, Path.Combine(hp, "loot.json"));
            var sky = new SkyQuests(cs, loot, Path.Combine(hp, "sky.json"));
            int sec = 0;
            foreach (var item in new[] { "Silken Strands", "Silvery Ring", "Silvery Ring", "Small Shield", "Sphinxian Ring", "Woven Skull Cap", "Woven Skull Cap" })
                loot.ProcessLine($"[Thu Sep 10 22:{sec / 60:00}:{sec++ % 60:00} 2026] --You have looted a {item} from a sphinx's corpse.--");
            foreach (var q in sky.Quests) sky.SetCompleted(q, true);
            var sw = new Views.SkyWindow(sky, null, () => "SHD/SHM/NEC")
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            sw.Show();
            sw.ShowHousekeepingForTest(openAll: true);
            mgr = sw;
        }
        else if (page.Equals("library:eff", StringComparison.OrdinalIgnoreCase) || page.Equals("library:eff:heal", StringComparison.OrdinalIgnoreCase)
                 || page.Equals("library:eff:fire", StringComparison.OrdinalIgnoreCase) || page.Equals("library:eff:55", StringComparison.OrdinalIgnoreCase))
        {
            // The Efficiency tab on the demo yield — SHD/SHM/ENC at level 50 (":55" = at Kunark's cap, the 51–60 band).
            int demoLevel = page.EndsWith(":55", StringComparison.OrdinalIgnoreCase) ? 55 : 50;
            var lw = new Views.SpellLibraryWindow(new SpellLibrary(new ConfigService()), _ => { }, null, EfficiencyDemo(), () => "SHD/SHM/ENC", () => demoLevel,
                null, () => $"Level {demoLevel} SHD/SHM/ENC · stated by /who at 14:37")
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            lw.Show();
            lw.ShowTab("efficiency");
            if (page.EndsWith(":heal", StringComparison.OrdinalIgnoreCase)) lw.EffSetForTest(healing: true);
            if (page.EndsWith(":fire", StringComparison.OrdinalIgnoreCase)) lw.EffSetForTest(resist: "Fire", classes: "WIZ");
            mgr = lw;
        }
        else if (page.Equals("tools:reinc:tip", StringComparison.OrdinalIgnoreCase))
        {
            // The reincarnation page's mouse-over cards, laid side by side: a class two ranks in, then the three races with the longest rank values (they wrap).
            var twT = ToolsDemo(out _);
            twT.WindowStartupLocation = WindowStartupLocation.Manual;
            twT.Left = -10000; twT.Top = -10000; twT.ShowInTaskbar = false; twT.ShowActivated = false;
            twT.Show();
            twT.ShowPage("reinc");
            static System.Windows.Media.Brush B(string hex) => new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));
            var cards = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            foreach (var (code, lead) in new[] { ("SHD", "Run 6 earns its rank 3 — the activated ability."), ("IKS", "Priority 10 of 16 — drag onto another to take its place."), ("KRN", ""), ("FRG", "") })
                cards.Children.Add(new System.Windows.Controls.Border
                {
                    Background = B("#232B3D"), BorderBrush = B("#3A4560"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(9, 7, 9, 8), Margin = new Thickness(6),
                    VerticalAlignment = VerticalAlignment.Top, Child = twT.ReincForTest!.GainsCardForTest(code, lead),
                });
            // … and a stat line's card: three givers stacked, each under its own name band
            cards.Children.Add(new System.Windows.Controls.Border
            {
                Background = B("#232B3D"), BorderBrush = B("#3A4560"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(9, 7, 9, 8), Margin = new Thickness(6),
                VerticalAlignment = VerticalAlignment.Top, Child = twT.ReincForTest!.SourcesCardForTest("Hit point regeneration"),
            });
            var tipWin = new Window
            {
                Content = new System.Windows.Controls.Border { Background = B("#10151E"), Padding = new Thickness(10), Child = cards },
                SizeToContent = SizeToContent.WidthAndHeight, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            tipWin.Show();
            mgr = tipWin;
        }
        else if (page.Equals("tools", StringComparison.OrdinalIgnoreCase) || page.StartsWith("tools:", StringComparison.OrdinalIgnoreCase))
        {
            // The Tools window on demo data: "tools" = home, "tools:<page>" = eff · inv · bis · slots · focus · stats · races · reinc · fx · charms · res · ts.
            var tw = ToolsDemo(out _);
            tw.WindowStartupLocation = WindowStartupLocation.Manual;
            tw.Left = -10000; tw.Top = -10000; tw.ShowInTaskbar = false; tw.ShowActivated = false;
            tw.Show();
            string sub = page.Contains(':') ? page[(page.IndexOf(':') + 1)..] : "";
            if (sub.Equals("reinc:wide", StringComparison.OrdinalIgnoreCase)) { tw.Width = 1720; tw.ShowPage("reinc"); }          // four columns
            else if (sub.Equals("reinc:hover", StringComparison.OrdinalIgnoreCase)) { tw.Width = 1720; tw.ShowPage("reinc"); tw.ReincForTest?.SetWideForTest(true); tw.ReincForTest?.HoverStatForTest("Chance to hit"); } // a stat line lighting its giver
            else if (sub.Equals("reinc:pick", StringComparison.OrdinalIgnoreCase)) { tw.ShowPage("reinc"); tw.ReincForTest?.PickSlotForTest(5, 1, "MAG"); tw.ReincForTest?.OpenPickerForTest(2, 1); } // a slot of row 6 pinned, the class strip open under row 3
            else if (sub.Equals("reinc:walkwide", StringComparison.OrdinalIgnoreCase)) { tw.ShowPage("reinc"); tw.ReincForTest?.SetWalkForTest("wide"); } // the rows walked wide
            else if (sub.Equals("reinc:now", StringComparison.OrdinalIgnoreCase)) { tw.ShowPage("reinc"); tw.ReincForTest?.ShowRightForTest("now"); } // the right card's other face
            else if (sub.StartsWith("level", StringComparison.OrdinalIgnoreCase))
            {
                // "tools:level" the demo climb at level 44 · ":gold" platinum per hour · ":majors" Major motes per hour, every visit.
                tw.ShowPage("level");
                if (sub.EndsWith(":gold", StringComparison.OrdinalIgnoreCase)) tw.LevelingForTest!.PickForTest(LevelingBook.Metric.Gold, LevelingBook.Mode.Best, LevelingBook.Side.Either);
                else if (sub.EndsWith(":majors", StringComparison.OrdinalIgnoreCase)) tw.LevelingForTest!.PickForTest(LevelingBook.Metric.Majors, LevelingBook.Mode.Every, LevelingBook.Side.Either);
            }
            else if (sub.StartsWith("travel", StringComparison.OrdinalIgnoreCase))
            {
                // "tools:travel" a DRU/BRD/WIZ one step into Lake of Ill Omen → Lower Guk · ":walk" the same with ports off ·
                // ":kunark" a shadow knight from East Freeport to Karnor's Castle · ":empty" before a destination is typed.
                tw.ShowPage("travel");
                var tv = tw.TravelForTest!;
                if (sub.EndsWith(":kunark", StringComparison.OrdinalIgnoreCase)) { tv.DemoForTest(() => "East Freeport", "SHD/SHM/ENC", 55, "Paineel"); tv.GoForTest("Karnor's Castle"); }
                else if (sub.EndsWith(":leveled", StringComparison.OrdinalIgnoreCase)) { tv.DemoForTest(() => "East Freeport", "SHD/SHM/ENC", 55, "Paineel", leveled: "DRU:50"); tv.GoForTest("Karnor's Castle"); }
                else if (sub.EndsWith(":empty", StringComparison.OrdinalIgnoreCase)) tv.DemoForTest(() => "Lake of Ill Omen", "DRU/BRD/WIZ", 50, "Paineel");
                else if (sub.EndsWith(":walk", StringComparison.OrdinalIgnoreCase)) { tv.DemoForTest(() => "Lake of Ill Omen", "DRU/BRD/WIZ", 50, "", ports: false); tv.GoForTest("Lower Guk"); }
                else
                {
                    string at = "Lake of Ill Omen";
                    tv.DemoForTest(() => at, "DRU/BRD/WIZ", 50);
                    tv.GoForTest("Lower Guk");
                    at = "The Feerrott"; tv.FollowForTest();
                }
            }
            else if (sub.Length > 0) tw.ShowPage(sub);
            if (Environment.GetEnvironmentVariable("EQL_FOCUS_OPEN") is { Length: > 0 }) tw.FocusForTest?.OpenWantsForTest(); // the marks unfolded
            if (Environment.GetEnvironmentVariable("EQL_BIS_OPEN") is { Length: > 0 } bisOpen) tw.BisForTest?.OpenForTest(bisOpen); // a BiS slot unfolded ("WRIST2")
            mgr = tw;
        }
        else if (page.Equals("library:inv", StringComparison.OrdinalIgnoreCase) || page.Equals("library:invfile", StringComparison.OrdinalIgnoreCase))
        {
            // The Invocations tab: on the synthetic stretch, or (invfile) on the log
            // file in EQL_INV_LOG ending at EQL_INV_END ("yyyy-MM-dd HH:mm"), 60 min.
            string invClasses = Environment.GetEnvironmentVariable("EQL_INV_CLASSES") is { Length: > 0 } ic ? ic : "SHD/SHM/ENC";
            var lw = new Views.SpellLibraryWindow(new SpellLibrary(new ConfigService()), _ => { }, null, null, () => invClasses, () => 50,
                null, () => $"Level 50 {invClasses} · stated by /who at 22:31")
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            lw.Show();
            lw.ShowTab("invocations");
            if (page.EndsWith("invfile", StringComparison.OrdinalIgnoreCase) && Environment.GetEnvironmentVariable("EQL_INV_LOG") is { Length: > 0 } invLog)
            {
                var end = DateTime.ParseExact(Environment.GetEnvironmentVariable("EQL_INV_END") ?? "", "yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
                lw.InvUseLinesForTest(File.ReadAllLines(invLog).ToList(), end, int.TryParse(Environment.GetEnvironmentVariable("EQL_INV_REGEN"), out int rg) ? rg : 14,
                    int.TryParse(Environment.GetEnvironmentVariable("EQL_INV_POOL"), out int pl) ? pl : 2600);
            }
            else lw.InvUseLinesForTest(InvocationDemo(new DateTime(2026, 9, 21, 22, 30, 0)), new DateTime(2026, 9, 21, 22, 50, 0), 14, 2600);
            mgr = lw;
        }
        else if (page.StartsWith("library:", StringComparison.OrdinalIgnoreCase))
        {
            // The spell library window searched as typed ("library:dot") — the EFFECT column.
            var lw = new Views.SpellLibraryWindow(new SpellLibrary(new ConfigService()), _ => { })
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            lw.Show();
            lw.SearchForTest(page["library:".Length..]);
            mgr = lw;
        }
        else if (page.Equals("loot:motes", StringComparison.OrdinalIgnoreCase) || page.Equals("loot:motes:open", StringComparison.OrdinalIgnoreCase))
        {
            // The mote farming board on a scratch ledger: two proven farms with fragments among the
            // motes ("38 ◆9"), one zone under the dial; ":open" unfolds the first farm.
            string lp = Path.Combine(Path.GetTempPath(), "eql_render_motes.json");
            try { File.Delete(lp); } catch { /* fresh */ }
            var lt = new LootTracker(new ConfigService(), lp);
            var at = new DateTime(2026, 12, 28, 19, 0, 0);
            string Stamp(DateTime d) => "[" + d.ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture) + "] ";
            void Farm(string zone, DateTime from, double everyMin, string mob, params string[] drops)
            {
                lt.ProcessLine(Stamp(from.AddMinutes(-1)) + "You have entered " + zone + ".", live: false);
                for (int i = 0; i < drops.Length; i++)
                    lt.ProcessLine(Stamp(from.AddMinutes(i * everyMin)) + "You looted a " + drops[i] + " from " + mob + "'s corpse and stored it in your currency", live: false);
            }
            string[] Mix(int n, params string[] kinds) => Enumerable.Range(0, n).Select(i => kinds[i % kinds.Length]).ToArray();
            Farm("New Sebilis Expedition 4 (Refined)", at, 1.5, "a froglok ilis knight", Mix(54,
                "Mote of Major Potential", "Mote of Lesser Potential", "Mote of Major Potential", "Mote of Minor Potential", "Fragment of Major Potential",
                "Mote of Lesser Potential", "Mote of Potential", "Mote of Major Potential", "Mote of Infinitesimal Potential"));
            Farm("The Crypt of Dalnir 4 (Refined)", at.AddHours(3), 2.6, "a coerced crusader", Mix(41,
                "Mote of Major Potential", "Mote of Major Potential", "Fragment of Major Potential", "Mote of Major Potential", "Mote of Major Potential",
                "Mote of Major Potential", "Mote of Greater Potential", "Mote of Major Potential", "Fragment of Superior Potential", "Mote of Major Potential", "Mote of Major Potential",
                "Fragment of Major Potential", "Mote of Major Potential", "Mote of Major Potential", "Mote of Major Potential", "Mote of Major Potential", "Mote of Major Potential", "Mote of Major Potential", "Mote of Major Potential", "Mote of Major Potential", "Mote of Major Potential"));
            Farm("Kaesora 3 (Fused)", at.AddHours(6), 5, "a spectral librarian", Mix(4, "Mote of Potential", "Fragment of Potential"));
            var win = new Views.LootWindow(lt)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            win.Show();
            win.ShowMotesForTest(page.EndsWith(":open", StringComparison.OrdinalIgnoreCase) ? "New Sebilis Expedition 4 (Refined)" : "");
            try { File.Delete(lp); } catch { /* temp */ }
            mgr = win;
        }
        else if (page.Equals("tracked", StringComparison.OrdinalIgnoreCase) || page.Equals("tracked:done", StringComparison.OrdinalIgnoreCase))
        {
            // The tracked-quest cards: PREFARM (what is left, by zone) + PROGRESS / everything in hand.
            var win = TrackedDemo(page.EndsWith(":done", StringComparison.OrdinalIgnoreCase));
            win.Show();
            mgr = win;
        }
        else if (page.Equals("dumpcard", StringComparison.OrdinalIgnoreCase) || page.Equals("dumpcard:full", StringComparison.OrdinalIgnoreCase))
        {
            // The inventory dump card: two storages closed / a full dump.
            var win = new Views.DumpCardWindow
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            win.Show(EQLOverlay.MainWindow.DumpCardDemo(page.EndsWith(":full", StringComparison.OrdinalIgnoreCase)));
            mgr = win;
        }
        else if (page.Equals("crawl", StringComparison.OrdinalIgnoreCase) || page.Equals("crawl:big", StringComparison.OrdinalIgnoreCase))
        {
            // The Dungeon Crawl reward card: the owner's chest of 28 Dec / a 19-line chest with its sold list folded.
            var win = new Views.DungeonCrawlWindow
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            win.Show(CrawlDemo(page.EndsWith(":big", StringComparison.OrdinalIgnoreCase)));
            mgr = win;
        }
        else if (page.Equals("levelup", StringComparison.OrdinalIgnoreCase) || page.Equals("levelup:15", StringComparison.OrdinalIgnoreCase) || page.Equals("levelup:55", StringComparison.OrdinalIgnoreCase))
        {
            // The level-up card for a three-class combo at 44 (dividers between
            // classes); "levelup:15" is the owner's DRU/BRD/WIZ ding (effects).
            var lib = new SpellLibrary(new ConfigService());
            bool at15 = page.EndsWith(":15", StringComparison.Ordinal);
            var classes = at15 ? new[] { "DRU", "BRD", "WIZ" } : new[] { "SHD", "SHM", "ENC" };
            var win = new Views.LevelUpWindow
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            int cardLevel = at15 ? 15 : page.EndsWith(":55", StringComparison.Ordinal) ? 55 : 44; // ":55" = Kunark's cap, the reach section at its fullest
            win.Show(cardLevel, classes, lib.UnlocksAt(cardLevel, classes), lib.ReachAt(cardLevel, classes));
            mgr = win;
        }
        else if (page.Equals("quests:cabilis", StringComparison.OrdinalIgnoreCase) || page.Equals("quests:cabilis:mnk", StringComparison.OrdinalIgnoreCase))
        {
            // The Trials of Cabilis on a scratch progress file: a shadow knight two tests in (quests:cabilis:mnk — a monk's card instead).
            string cPath = Path.Combine(Path.GetTempPath(), "eql_render_cabilis.json");
            try { File.Delete(cPath); } catch { /* fresh */ }
            var csc = new ConfigService();
            var cl = new QuestLines(csc, null, cPath);
            var c0 = DateTime.Now.AddHours(-3);
            string CL(int sec, string body) => $"[{c0.AddSeconds(sec).ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)}] {body}";
            bool monk = page.EndsWith(":mnk", StringComparison.OrdinalIgnoreCase);
            if (!monk)
            {
                cl.ProcessLine(CL(0, "You say, 'I wish to perform the test of a pawn'"));
                cl.ProcessLine(CL(600, "You have fashioned the items together to create something new: Full Pack of Sarnak Heads."));
                foreach (var it in new[] { "Full Pack of Sarnak Heads", "Pawn's Khukri" }) cl.ProcessLine(CL(700, $"You offered 1 {it} to Lord Gikzic."));
                cl.ProcessLine(CL(702, "You complete the trade with Lord Gikzic."));
                cl.ProcessLine(CL(800, "You say, 'I will retrieve the tome'"));
            }
            var swC = new Views.SkyWindow(new SkyQuests(csc, new LootTracker(csc)), null, () => monk ? "MNK/BST/WAR" : "SHD/SHM/NEC", cl)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            swC.Show();
            swC.ShowPack("cabilis");
            swC.LinesViewForTest.Select(monk ? "cab-mnk" : "cab-shd");
            mgr = swC;
        }
        else if (page.Equals("quests:epics", StringComparison.OrdinalIgnoreCase) || page.Equals("quests:epics:open", StringComparison.OrdinalIgnoreCase)
                 || page.Equals("quests:epics:bst", StringComparison.OrdinalIgnoreCase) || page.Equals("quests:epics:prefarm", StringComparison.OrdinalIgnoreCase)
                 || page.Equals("quests:epics:left", StringComparison.OrdinalIgnoreCase))
        {
            // The Epics pack mid-quest on a scratch progress file: a shadow knight who has handed Teydar the
            // sheath's three pieces and killed Dread for the sword (quests:epics:open unfolds two more parts).
            string ePath = Path.Combine(Path.GetTempPath(), "eql_render_epics.json");
            try { File.Delete(ePath); } catch { /* fresh */ }
            var cse = new ConfigService();
            var el = new QuestLines(cse, null, ePath);
            var t0 = DateTime.Now.AddHours(-3);
            string RL(int sec, string body) => $"[{t0.AddSeconds(sec).ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)}] {body}";
            el.ProcessLine(RL(0, "You have slain Dread!"));
            el.ProcessLine(RL(1, "--You have looted a Soul Leech, Dark Sword of Blood from Dread's corpse.--"));
            el.ProcessLine(RL(600, "You have slain The froglok shin lord!"));
            el.ProcessLine(RL(601, "--You have looted a Ghoulbane from The froglok shin lord's corpse.--"));
            foreach (var it in new[] { "Drake Spine", "Decrepit Hide", "Enchanted Platinum Bar" }) el.ProcessLine(RL(1200, $"You offered 1 {it} to Teydar."));
            el.ProcessLine(RL(1202, "You complete the trade with Teydar."));
            // quests:epics:prefarm — the prefarm section after "Check what I have", on a scratch dump.
            string? eDump = null;
            bool eLeft = page.EndsWith(":left", StringComparison.OrdinalIgnoreCase); // the left-over items on the same progress, a dump with spares
            if (page.EndsWith(":prefarm", StringComparison.OrdinalIgnoreCase) || eLeft)
            {
                eDump = Path.Combine(Path.GetTempPath(), "eql_render_prefarm-Inventory.txt");
                File.WriteAllText(eDump, eLeft ? LeftoverDemoDump() : PrefarmDemoDump());
                File.SetLastWriteTime(eDump, DateTime.Now.AddHours(-3));
            }
            var swE = new Views.SkyWindow(new SkyQuests(cse, new LootTracker(cse)), eDump is null ? null : () => eDump, () => page.EndsWith(":bst", StringComparison.OrdinalIgnoreCase) ? "WAR/BST" : "SHD/SHM/ENC", el)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            swE.Show();
            swE.ShowPack("epics");
            if (page.EndsWith(":bst", StringComparison.OrdinalIgnoreCase)) swE.LinesViewForTest.Select("epic-bst"); // a WAR/BST: the Beastlord epic from the second source
            if (eDump is not null) { swE.Width = 1240; swE.Height = eLeft ? 900 : 1250; swE.LinesViewForTest.CheckPrefarmForTest(); } // tall enough for the whole section
            if (eLeft) swE.LinesViewForTest.ShowLeftoversForTest();
            if (page.EndsWith(":open", StringComparison.OrdinalIgnoreCase))
            {
                swE.LinesViewForTest.FlipPartForTest("epic-shd", "The Corrupted Ghoulbane"); // fold the current part…
                swE.LinesViewForTest.FlipPartForTest("epic-shd", "The Dark Shroud");          // …to show the next two
                swE.LinesViewForTest.FlipPartForTest("epic-shd", "Lhranc's Coin");
            }
            mgr = swE;
        }
        else if (page.Equals("quests:lines", StringComparison.OrdinalIgnoreCase) || page.Equals("quests:sky", StringComparison.OrdinalIgnoreCase)
                 || page.Equals("quests:sky:all", StringComparison.OrdinalIgnoreCase))
        {
            var csq = new ConfigService();
            var sw = new Views.SkyWindow(new SkyQuests(csq, new LootTracker(csq)), null, () => "SHD/SHM/NEC", new QuestLines(csq, new LootTracker(csq)))
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            sw.Show();
            sw.ShowPack(page.Contains(":sky", StringComparison.OrdinalIgnoreCase) ? "sky" : "lines");
            if (page.EndsWith(":all", StringComparison.OrdinalIgnoreCase)) sw.ShowStatusForTest("all"); // every card, reward links visible
            mgr = sw;
        }
        else if (page.StartsWith("character:", StringComparison.OrdinalIgnoreCase))
        {
            // "character:charms" shows the ledger on demo rows.
            CharmBook? demoBook = null;
            if (page.Equals("character:charms", StringComparison.OrdinalIgnoreCase))
            {
                demoBook = new CharmBook(null, null);
                var t = DateTime.Now;
                demoBook.Add(new CharmBook.Episode("a wan ghoul knight", "Beguile", "The Plane of Hate", t.AddMinutes(-52), t.AddMinutes(-36), "broke", 9473, 41, 612, 4, 48, "Beguile", 3400, 50));
                demoBook.Add(new CharmBook.Episode("a wan ghoul knight", "Beguile", "The Plane of Hate", t.AddMinutes(-30), t.AddMinutes(-24), "died", 2210, 12, 380, 1, 48, "Beguile", 5100, 50));
                demoBook.Add(new CharmBook.Episode("a greater ice bones", "Beguile Undead", "Permafrost Caverns", t.AddDays(-3), t.AddDays(-3).AddSeconds(6), "broke", 40, 1, 40, 1, 44, "Beguile Undead", 0, 47));
                demoBook.AddAttempt(new CharmBook.Attempt("a greater ice bones", "Beguile Undead", "resisted", t.AddDays(-3).AddMinutes(-1), "Permafrost Caverns"));
            }
            RaceBook? demoRaces = page.Equals("character:races", StringComparison.OrdinalIgnoreCase) ? RaceDemo(DateTime.Now.AddHours(-2)) : null;
            if (demoRaces is not null)
            {
                var r0 = DateTime.Now.AddMinutes(-30);
                string RL(int i, string body) => $"[{r0.AddSeconds(i).ToString("ddd MMM d HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)}] {body}";
                for (int i = 0; i < 4; i++) { demoRaces.ProcessLine(RL(i * 60, "You have slain a gnoll elite!"), live: false); demoRaces.ProcessLine(RL(i * 60, "Your faction standing with Guards of Qeynos has been adjusted by 5."), live: false); }
                demoRaces.ProcessLine(RL(300, "You have slain an ogre guard!"), live: false);
                demoRaces.ProcessLine(RL(300, "Your faction standing with Keepers of the Art has been adjusted by -190."), live: false);
                demoRaces.SetTracked("High Elf", true);
            }
            var inv = new Views.InventoryWindow(Path.Combine(Path.GetTempPath(), "eql_selftest_inv"), "Testchar", "paineel", null, demoBook, demoRaces)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            };
            inv.Show();
            inv.ShowTab(page.Substring("character:".Length));
            mgr = inv;
        }
        else if (page.Equals("aliasprompt", StringComparison.OrdinalIgnoreCase))
        {
            // The one question a new name gets (26 Dec).
            var ask = new Views.AliasPromptWindow("Grubnok", "Thorrak", "eqlog_Grubnok_paineel.txt", _ => { })
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000,
            };
            ask.Show();
            mgr = ask;
        }
        else
        {
            var cs = new ConfigService();
            var cfg = cs.LoadSettings();
            // "General:alias" / "General:alias:open": the Character block on a scratch log folder —
            // Thorrak with two aliases, Grubnok being followed; ":open" unfolds "Add a name".
            bool aliasDemo = page.StartsWith("General:alias", StringComparison.OrdinalIgnoreCase);
            string? demoLog = null;
            if (aliasDemo)
            {
                string aDir = Path.Combine(Path.GetTempPath(), "eql_render_aliases", "Logs");
                try { if (Directory.Exists(aDir)) Directory.Delete(aDir, true); } catch { /* fresh */ }
                Directory.CreateDirectory(aDir);
                void Fake(string file, int kb, DateTime at) { string p = Path.Combine(aDir, file); File.WriteAllText(p, new string(' ', kb * 1000)); File.SetLastWriteTime(p, at); }
                Fake("eqlog_Thorrak_paineel.txt", 4200, DateTime.Now.AddDays(-2));
                Fake("eqlog_Grubnok_paineel.txt", 900, DateTime.Now);
                Fake("eqlog_Morvik_paineel.txt", 1200, new DateTime(2026, 12, 19, 22, 10, 0));
                Fake("eqlog_Zundar_paineel.txt", 300, new DateTime(2026, 12, 11, 20, 0, 0));
                Fake("eqlog_Thorrak_test.txt", 100, new DateTime(2026, 11, 2, 20, 0, 0));
                demoLog = Path.Combine(aDir, "eqlog_Grubnok_paineel.txt");
                var prof = new CharacterProfile(null);
                prof.EnsureMain(demoLog);
                prof.Add("Grubnok");
                if (!page.EndsWith(":open", StringComparison.OrdinalIgnoreCase)) prof.Add("Morvik");
                CharacterProfile.Current = prof;
            }
            var m = new TriggerManagerWindow(cs, cfg, new LogBus(), new AlertService(),
                new RaidKills(cs), new SpellLibrary(cs), new CombatParser(), _ => { })
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
                LogPath = () => demoLog,
            };
            m.Show();
            if (aliasDemo)
            {
                page = "General";
                if (m.Aliases is { } ab) { ab.Rebuild(); if (CharacterProfile.Current.Aliases.Count == 1) ab.OpenAdd(); }
            }
            // "Data:reparse" shows the Data page with the progress card mid-run.
            bool reparseDemo = page.Equals("Data:reparse", StringComparison.OrdinalIgnoreCase);
            m.SelectPage(reparseDemo ? "Data" : page);
            if (reparseDemo)
                m.ShowReparseProgress(new ReparseProgress("eqlog_Thorrak_paineel.txt", 1, 1, 61_300_000, 142_000_000, 213_400));
            mgr = m;
        }
        mgr.UpdateLayout();
        if (mgr.Content is not FrameworkElement root) throw new Exception("window has no content");
        if (bottom)
        {
            foreach (var sv in Descendants(root).OfType<ScrollViewer>().Where(v => v.IsVisible))
                sv.ScrollToBottom();
            mgr.UpdateLayout();
        }
        int w = (int)Math.Ceiling(root.ActualWidth), h = (int)Math.Ceiling(root.ActualHeight);
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(((SolidColorBrush)mgr.Background).Color), null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, w, h));
        }
        bmp.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using (var fs = File.Create(outPath)) enc.Save(fs);
        mgr.Close();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject d)
    {
        int n = VisualTreeHelper.GetChildrenCount(d);
        for (int i = 0; i < n; i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            yield return c;
            foreach (var g in Descendants(c)) yield return g;
        }
    }

    /// <summary>The badge exactly as the Raid Kills window draws it: tinted
    /// ring + translucent fill, silhouette (or monogram) in full tint.</summary>
    internal static void DrawBadge(DrawingContext dc, Geometry? glyph, Color tint, string? monogram,
        double cx, double cy, double d)
    {
        var bg = new SolidColorBrush(Color.FromArgb(52, tint.R, tint.G, tint.B));
        var ring = new Pen(new SolidColorBrush(Color.FromArgb(96, tint.R, tint.G, tint.B)),
            Math.Max(1, d / 26));
        dc.DrawEllipse(bg, ring, new Point(cx, cy), d / 2, d / 2);

        if (glyph is not null)
        {
            double s = d * 0.72 / 24.0;
            dc.PushTransform(new TranslateTransform(cx - 12 * s, cy - 12 * s));
            dc.PushTransform(new ScaleTransform(s, s));
            dc.DrawGeometry(new SolidColorBrush(tint), null, glyph);
            dc.Pop();
            dc.Pop();
        }
        else if (monogram is not null)
        {
            var ft = new FormattedText(monogram, System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"),
                    FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                d * 0.5, new SolidColorBrush(tint), 1.0);
            dc.DrawText(ft, new Point(cx - ft.Width / 2, cy - ft.Height / 2));
        }
    }

    private void RunRepopSelfTest()
    {
        var report = new System.Text.StringBuilder();
        int failures = 0;
        void Check(string label, bool ok)
        {
            report.AppendLine($"{(ok ? "PASS" : "FAIL")}  {label}");
            if (!ok) failures++;
        }

        try
        {
            var tw = new TimerWindow(new ConfigService(), new AlertService(), 400, 1.0, null);

            tw.StartWith(200, "Kurven");
            Check("first kill takes the pie",
                tw.BigState is { Mode: "Kurven", Running: true } && tw.SecondaryNames.Count == 0);

            tw.StartWith(400, "Baron"); // longer respawn -> must NOT displace the sooner one
            Check("longer repop stays secondary",
                tw.BigState.Mode == "Kurven" && tw.SecondaryNames is ["Baron"]);

            tw.StartWith(50, "Vox"); // soonest -> takes the pie
            Check("soonest repop claims the pie",
                tw.BigState is { Mode: "Vox", Remaining: <= 50 and > 45 }
                && tw.SecondaryNames is ["Kurven", "Baron"]);

            tw.StartWith(30, "Kurven"); // re-kill of a secondary, now soonest
            Check("re-killed secondary promotes when soonest",
                tw.BigState.Mode == "Kurven" && tw.SecondaryNames is ["Vox", "Baron"]);

            tw.Close();

            // ---- voices: enumeration + switching never throw, and a real
            // Windows box always carries at least one SAPI voice.
            var voiceSvc = new AlertService { Muted = true };
            var voices = voiceSvc.InstalledVoices();
            Check("voices: at least one installed SAPI voice enumerates",
                voices.Count >= 1);
            voiceSvc.ApplyVoice(voices[0], 2);
            voiceSvc.ApplyVoice("No Such Voice", 0); // unknown name keeps default
            voiceSvc.ApplyVoice("", 0);
            Check("voices: switching (and an unknown name) never throws", true);

            // ---- the GLOBAL notices: one config for every mob, {mob} in a
            // phrase becomes the name, empty phrase = the default.
            Check("alerts: empty phrase speaks the default with the mob's name",
                Models.RespawnNotice.Payload(true, "speak", "", "", "Vox",
                    Models.RespawnNotice.DefaultSpawnPhrase) is { Speak: "Vox respawn", Sound: null });
            Check("alerts: {mob} substitutes into a custom phrase",
                Models.RespawnNotice.Payload(true, "speak", "{mob} is up, move!", "", "Vox",
                    Models.RespawnNotice.DefaultSpawnPhrase) is { Speak: "Vox is up, move!", Sound: null });
            Check("alerts: a disabled notice fires nothing",
                Models.RespawnNotice.Payload(false, "speak", "x", "", "Vox",
                    Models.RespawnNotice.DefaultSpawnPhrase) is null);
            Check("alerts: a sound notice with no file stays silent",
                Models.RespawnNotice.Payload(true, "sound", "", "", "Vox",
                    Models.RespawnNotice.DefaultWarnPhrase) is null);
            Check("alerts: sound mode carries the file, never a phrase",
                Models.RespawnNotice.Payload(true, "sound", "ignored", @"C:\Windows\Media\tada.wav",
                    "Vox", Models.RespawnNotice.DefaultWarnPhrase)
                    is { Speak: null, Sound: @"C:\Windows\Media\tada.wav" });

            // ---- the estimate: learned minimum only (typed times retired).
            var le = new Models.RespawnEntry { Name = "x" };
            Check("estimate: nothing before evidence", le.EffectiveSeconds is null);
            le.AddGap(400, DateTime.Now);
            le.AddGap(380, DateTime.Now);
            Check("estimate: the MINIMUM gap (upper bounds converge down)",
                le.EffectiveSeconds == 380 && le.LearnedSeconds == 380);
            for (int i = 0; i < 12; i++) le.AddGap(600 + i, DateTime.Now);
            Check("estimate: gap list capped at 8, newest first",
                le.Gaps.Count == Models.RespawnEntry.MaxGaps && le.Gaps[0].Seconds == 611);

            // A legacy typed time migrates into the FIRST gap sample and
            // clears; entries that already learned keep their evidence.
            var mig = new Models.RespawnEntry { Name = "y", Seconds = 600 };
            mig.MigrateTypedTime(DateTime.Now);
            Check("migration: a typed time becomes the seed gap",
                mig is { Seconds: 0, EffectiveSeconds: 600, Gaps.Count: 1 });
            mig.MigrateTypedTime(DateTime.Now);
            Check("migration: idempotent", mig.Gaps.Count == 1);
            var mig2 = new Models.RespawnEntry { Name = "z", Seconds = 900 };
            mig2.AddGap(300, DateTime.Now);
            mig2.MigrateTypedTime(DateTime.Now);
            Check("migration: learned evidence outlives the typed number",
                mig2 is { Seconds: 0, EffectiveSeconds: 300, Gaps.Count: 1 });

            Check("trigger: auto entry compiles with duration 0 (learning row)",
                ConfigService.BuildRespawnTrigger(new Models.RespawnEntry { Name = "Ghoul", Seconds = 0 })
                    is { DurationSeconds: 0 });
            var lrn = new Models.RespawnEntry { Name = "Ghoul", Seconds = 0 };
            lrn.AddGap(380, DateTime.Now);
            Check("trigger: learned minimum becomes the trigger duration",
                ConfigService.BuildRespawnTrigger(lrn) is { DurationSeconds: 380 });

            // ---- the learner: death → next-appearance, same zone stay only.
            var rl = new RespawnLearner();
            rl.UpdateEntries(new[] { new Models.RespawnEntry { Name = "Kurven the Cruel", Seconds = 0 } });
            var gaps = new List<(string Name, double Gap)>();
            int sightings = 0;
            rl.GapLearned += (n, g, _) => gaps.Add((n, g));
            rl.Sighted += _ => sightings++;
            var b0 = new DateTime(2026, 8, 20, 20, 0, 0);
            string L(int s, string body) => $"[{b0.AddSeconds(s).ToString("ddd MMM d HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)}] {body}";

            rl.ProcessLine(L(0, "You have entered Befallen 3 (Fused)."));
            rl.ProcessLine(L(10, "You have slain Kurven the Cruel!"));
            rl.ProcessLine(L(20, "Kurven the Cruel hits YOU for 30 points of damage."));
            Check("learner: the fight's tail is not a spawn", gaps.Count == 0 && sightings == 0);
            rl.ProcessLine(L(410, "Kurven the Cruel hits YOU for 30 points of damage."));
            Check("learner: reappearance closes the gap and marks a sighting",
                gaps is [("Kurven the Cruel", 400.0)] && sightings == 1);
            rl.ProcessLine(L(500, "You have slain Kurven the Cruel!"));
            rl.ProcessLine(L(520, "You have entered East Commonlands."));
            rl.ProcessLine(L(560, "You have entered Befallen 3 (Fused)."));
            rl.ProcessLine(L(900, "Kurven the Cruel begins casting a spell."));
            Check("learner: zoning between death and reappearance discards the sample",
                gaps.Count == 1 && sightings == 2);
            rl.ProcessLine(L(1000, "You have slain Kurven the Cruel!"));
            rl.ProcessLine(L(1500, "Kurven the Cruel has been slain by Caladar!"));
            Check("learner: death→death closes a gap too",
                gaps.Count == 2 && Math.Abs(gaps[1].Gap - 500) < 0.1);
            rl.ProcessLine(L(1600, "You looted a Rusty Sword from Kurven the Cruel's corpse."));
            Check("learner: a corpse is not a sighting", sightings == 2);

            // ---- the watch's row states: learning, UP, due machinery.
            var mutedAlerts = new AlertService { Muted = true };
            var tw2 = new TimerWindow(new ConfigService(), mutedAlerts, 400, 1.0, null);
            tw2.StartWith(0, "Ghost"); // no estimate: a learning row, never the pie
            Check("watch: learning kill takes a row, not the pie",
                tw2.BigState.Mode is null && tw2.RowStates is [("Ghost", "learning")]);
            tw2.NotifySighted("Ghost");
            Check("watch: a sighting flips the learning row UP",
                tw2.RowStates is [("Ghost", "up")]);
            tw2.StartWith(200, "Kurven");
            Check("watch: a countdown claims the pie past the UP row",
                tw2.BigState.Mode == "Kurven" && tw2.RowStates is [("Ghost", "up")]);
            tw2.NotifySighted("Kurven"); // named mid-countdown → alert now, row UP
            Check("watch: sighting the pie mob demotes it to an UP row",
                tw2.BigState.Mode is null && tw2.RowStates.Count(r => r.State == "up") == 2);
            tw2.Close();

            // ---- the auto/manual toggle: manual = the pie is YOUR egg timer.
            var tw3 = new TimerWindow(new ConfigService(), mutedAlerts, 300, 1.0, null);
            tw3.StartWith(200, "Kurven");
            tw3.SetManualMode(true);
            Check("manual: the pie's repop parks in the rows",
                tw3.BigState.Mode is null && tw3.RowStates is [("Kurven", "countdown")]);
            tw3.StartWith(100, "Vox");
            Check("manual: a death never steals the pie",
                tw3.BigState.Mode is null && tw3.SecondaryNames.Count == 2);
            tw3.SetManualMode(false);
            Check("auto again: the soonest respawn claims the pie back",
                tw3.BigState.Mode == "Vox" && tw3.SecondaryNames is ["Kurven"]);
            tw3.Close();

            // ---- watching rows + zone scoping: an added mob shows before its
            // first death, and zoning HIDES other zones' clocks (world state —
            // the mob keeps cooking while you bank; nothing is deleted).
            var zEntries = new List<Models.RespawnEntry>
            {
                new() { Name = "Kurven", Zone = "Befallen 3 (Fused)", Seconds = 200 },
                new() { Name = "Vox", Zone = "Permafrost", Seconds = 400 },
                new() { Name = "Wanderer", Seconds = 100 }, // zoneless: shows everywhere
            };
            var tw4 = new TimerWindow(new ConfigService(), mutedAlerts, 300, 1.0, null)
            {
                RespawnsProvider = () => zEntries,
                RespawnLookup = n => zEntries.FirstOrDefault(
                    r => r.Name.Equals(n, StringComparison.OrdinalIgnoreCase)),
            };
            tw4.RefreshWatching();
            Check("watching: every enabled respawn takes a quiet row",
                tw4.BigState.Mode is null
                && tw4.RowStates.Count(r => r.State == "watching") == 3);
            tw4.SetZone("Befallen 3 (Fused)");
            Check("watching: rows follow the zone (zoneless shows everywhere)",
                tw4.HiddenNames is ["Vox"]);
            tw4.StartWith(200, "Kurven");
            Check("watching: a death turns the watcher into the clock",
                tw4.BigState.Mode == "Kurven"
                && tw4.RowStates.Count(r => r.State == "watching") == 2);
            tw4.SetZone("Permafrost");
            Check("zoning parks the other zone's clock, still counting",
                tw4.BigState.Mode is null
                && tw4.RowStates.Any(r => r is { Name: "Kurven", State: "countdown" })
                && tw4.HiddenNames.Contains("Kurven") && !tw4.HiddenNames.Contains("Vox"));
            tw4.SetZone("Befallen 3 (Fused)");
            Check("zoning back promotes the intact clock to the pie",
                tw4.BigState is { Mode: "Kurven", Remaining: > 150 and <= 200 });
            // Tiers are the same zone (21 Sep): a Befallen 3 mob shows in Befallen
            // and in Befallen 1 (Awakened) alike, and keeps the pie across tiers.
            tw4.SetZone("Befallen");
            Check("zones compare tier-blind: the clock stays on the pie in another tier of the same zone",
                tw4.BigState.Mode == "Kurven" && !tw4.HiddenNames.Contains("Kurven") && tw4.HiddenNames.Contains("Vox")
                && TimerWindow.SameZone("The Ruins of Old Guk 4 (Refined)", "The Ruins of Old Guk")
                && TimerWindow.SameZone("Nagafen's Lair - Solo 2 (Ascended)", "Nagafen's Lair")
                && !TimerWindow.SameZone("Befallen", "Permafrost"));
            tw4.Close();
        }
        catch (Exception ex)
        {
            report.AppendLine("EXCEPTION: " + ex);
            failures++;
        }

        string result = (failures == 0 ? "ALL PASS\n" : $"{failures} FAILURE(S)\n") + report;
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "eql_selftest_repop.txt"), result);
        Environment.ExitCode = failures == 0 ? 0 : 1;
        Shutdown();
    }

    private string _lastFault = "";
    private DateTime _lastFaultAt = DateTime.MinValue;
    private int _faultRepeats;

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Unhandled dispatcher exception", e.Exception);
        e.Handled = true;
        // A fault on a timer re-fires while its dialog is still open, and
        // each firing stacked another dialog until the owner killed the
        // process (8 Sep). The same message within a minute is logged, not
        // shown — the first dialog already said it.
        string msg = e.Exception.Message;
        var now = DateTime.Now;
        if (msg == _lastFault && (now - _lastFaultAt).TotalSeconds < 60)
        {
            _faultRepeats++;
            if (_faultRepeats is 1 or 10 or 100 or 1000)
                Log.Warn($"Same fault repeated {_faultRepeats}x - dialog suppressed: {msg}");
            _lastFaultAt = now;
            return;
        }
        _lastFault = msg;
        _lastFaultAt = now;
        _faultRepeats = 0;
        MessageBox.Show(
            "EQL Assistant hit an unexpected error:\n\n" + e.Exception.Message +
            "\n\n(The overlay will keep running. Check your config.json if this repeats.)",
            "EQL Assistant",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }
}
