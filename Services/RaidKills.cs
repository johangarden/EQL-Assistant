using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EQLOverlay.Services;

/// <summary>
/// Tracks kills of known raid targets, grouped by zone tier. Targets live in a
/// user-editable raid-targets.json (a default EQ Legends list is written on
/// first run); kills are detected from death lines and persisted to
/// raid-kills.json so progression survives restarts. A new era's targets
/// reach a file that already exists as a PACK, appended once (see <see cref="Packs"/>).
/// </summary>
public sealed class RaidKills
{
    public sealed class Tier
    {
        public string Name { get; set; } = "";
        public List<string> Targets { get; set; } = new();
    }

    /// <summary>One item looted off a raid kill's corpse.</summary>
    public sealed class KillItem
    {
        public string Item { get; set; } = "";
        public int Count { get; set; } = 1;
        public string Kind { get; set; } = "";  // Upgrade / Kept / Sold
    }

    /// <summary>One recorded kill: when, at which zone difficulty (D0–D4), and
    /// what it dropped (attributed by mob name; old files load with it empty).
    /// Live kills also get the fight stamped on (time-to-kill + the key into
    /// the DPS history) — reparsed historical kills stay fight-less because
    /// the combat parser never replays ancient fights.</summary>
    public sealed record Kill(DateTime When, int D)
    {
        public List<KillItem> Items { get; init; } = new();
        public string Zone { get; set; } = "";
        public double FightSeconds { get; set; }      // time-to-kill (0 = not captured)
        public DateTime? FightEndedAt { get; set; }   // fight-history link key …
        public string? FightLabel { get; set; }       // … (EndedAt + Label identify a record)
    }

    public sealed record TargetView(string Name, int Count, DateTime? Last, IReadOnlySet<int> Tiers,
        IReadOnlyDictionary<int, int>? TierCounts = null)
    {
        /// <summary>Kills on one difficulty within the view's scope.</summary>
        public int CountOn(int d) => TierCounts is not null && TierCounts.TryGetValue(d, out int n) ? n : 0;
        /// <summary>The single tier with the most kills — null when tied or unkilled
        /// (owner, 22 Sep: a gold frame on the tier you farm most).</summary>
        public int? TopTier
        {
            get
            {
                if (TierCounts is null || TierCounts.Count == 0) return null;
                int max = TierCounts.Values.Max();
                var tops = TierCounts.Where(kv => kv.Value == max).Select(kv => kv.Key).ToList();
                return tops.Count == 1 ? tops[0] : null;
            }
        }
    }
    public sealed record TierView(string Name, List<TargetView> Targets)
    {
        public int Killed => Targets.Count(t => t.Count > 0);
        public bool Cleared => Targets.Count > 0 && Killed == Targets.Count;
    }

    private readonly string _targetsPath;
    private readonly string _killsPath;
    private readonly List<Tier> _tiers = new();
    // Article-blind: the game prints some named as common nouns — "You have
    // slain a thunder spirit princess!" (owner, 15 Sep: five kills, none
    // recorded against "Thunder Spirit Princess") and "the Hand of Veeshan"
    // for "The Hand of Veeshan". A leading a / an / the never decides a match.
    private readonly HashSet<string> _targetSet = new(ArticleBlind.Instance);
    private readonly Dictionary<string, List<Kill>> _kills = new(ArticleBlind.Instance);

    /// <summary>Case-insensitive, blind to a leading "a " / "an " / "the ", and to WHICH tick a name is
    /// written with: the game prints the Teir`Dal and Di`zok names with a backtick, wikis and people type an
    /// apostrophe (four Hate minis once recorded nothing for it — see <see cref="TargetRenames"/>).</summary>
    public sealed class ArticleBlind : IEqualityComparer<string>
    {
        public static readonly ArticleBlind Instance = new();
        public static string Key(string s)
        {
            s = s.Trim();
            if (s.IndexOfAny(Ticks) >= 0) s = s.Replace('\'', '`').Replace('\u2019', '`');
            foreach (var art in new[] { "a ", "an ", "the " })
                if (s.StartsWith(art, StringComparison.OrdinalIgnoreCase) && s.Length > art.Length)
                    return s[art.Length..].Trim();
            return s;
        }
        private static readonly char[] Ticks = { '\'', '\u2019' };
        public bool Equals(string? x, string? y) => string.Equals(Key(x ?? ""), Key(y ?? ""), StringComparison.OrdinalIgnoreCase);
        public int GetHashCode(string obj) => StringComparer.OrdinalIgnoreCase.GetHashCode(Key(obj));
    }

    // EQL zone difficulty rides in the zone name: "Befallen" = D0,
    // "Befallen 1 (Awakened)" = D1 … "Befallen 4 (Refined)" = D4.
    private static readonly Regex DifficultyRx = new(
        @"\s(?<d>[1-4]) \([^)]+\)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Difficulty tier (0–4) encoded in a zone name.</summary>
    public static int ParseDifficulty(string zone)
    {
        var m = DifficultyRx.Match(zone.Trim());
        return m.Success ? int.Parse(m.Groups["d"].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
    }

    /// <summary>Raised on the caller's thread when a listed raid target dies.</summary>
    public event Action<string, DateTime>? KillRecorded;

    /// <summary>The last few mob deaths of ANY kind — used as a picker when adding respawns.</summary>
    public sealed record RecentDeath(string Name, DateTime When, string Zone = "");

    private string _zone = "";
    private const string ZonePrefix = "You have entered ";

    private const int MaxRecentDeaths = 10;
    private readonly List<RecentDeath> _recentDeaths = new();
    public IReadOnlyList<RecentDeath> RecentDeaths => _recentDeaths;

    private static readonly Regex SlainRx = new(
        @"^(?<mob>.+?) has been slain by .+?!", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex YouSlewRx = new(
        @"^You have slain (?<mob>.+?)!", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex TimestampPrefix = new(@"^\[.+?\]\s?", RegexOptions.Compiled);

    private static readonly Regex LevelSuffix = new(@"\s*\(\d+\)$", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <param name="targetsPathOverride">Selftests bring their own target list — the real file is the owner's.</param>
    public RaidKills(ConfigService config, string? killsPathOverride = null, string? targetsPathOverride = null)
    {
        _targetsPath = targetsPathOverride ?? Path.Combine(config.ConfigDirectory, "raid-targets.json");
        _killsPath = killsPathOverride ?? Path.Combine(config.ConfigDirectory, "raid-kills.json");
        LoadTargets();
        LoadKills();
    }

    // ---- the weekly loot lockout ---------------------------------------------
    // The Companion's research (its lockout.ts, 2026-08-06): the weekly reset
    // is Tuesday 08:00 on the PACIFIC WALL CLOCK — the hour is double-sourced
    // (patch notes + community wiki), the TUESDAY single-sourced (verify in
    // game; a correction is a one-constant edit). Never a fixed UTC offset:
    // the same wall clock is UTC-7 under PDT and UTC-8 under PST.

    private static readonly TimeZoneInfo Pacific =
        TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");

    public const DayOfWeek ResetWeekday = DayOfWeek.Tuesday;
    public const int ResetHourPacific = 8;

    /// <summary>The current lockout week's [start, next-reset) in LOCAL time.</summary>
    public static (DateTime StartLocal, DateTime NextLocal) WeekBoundsLocal(DateTime nowLocal)
    {
        var pac = TimeZoneInfo.ConvertTime(
            DateTime.SpecifyKind(nowLocal, DateTimeKind.Unspecified), TimeZoneInfo.Local, Pacific);
        int back = ((int)pac.DayOfWeek - (int)ResetWeekday + 7) % 7;
        var start = pac.Date.AddDays(-back).AddHours(ResetHourPacific);
        if (start > pac) start = start.AddDays(-7); // it's Tuesday, before 08:00
        static DateTime ToLocal(DateTime p) =>
            TimeZoneInfo.ConvertTime(p, Pacific, TimeZoneInfo.Local);
        return (ToLocal(start), ToLocal(start.AddDays(7)));
    }

    public IReadOnlyList<TierView> GetView() => GetView(null);

    /// <summary><paramref name="since"/> filters to kills at/after that instant
    /// (the This-week view passes the lockout week's start); null = all time.</summary>
    public IReadOnlyList<TierView> GetView(DateTime? since) =>
        _tiers.Select(t => new TierView(t.Name, t.Targets.Select(name =>
        {
            _kills.TryGetValue(name, out var all);
            var kills = since is DateTime s ? all?.Where(k => k.When >= s).ToList() : all;
            return new TargetView(name, kills?.Count ?? 0,
                kills is { Count: > 0 } ? kills.Max(k => k.When) : null,
                kills is { Count: > 0 } ? kills.Select(k => k.D).ToHashSet() : new HashSet<int>(),
                kills is { Count: > 0 } ? kills.GroupBy(k => k.D).ToDictionary(g => g.Key, g => g.Count()) : null);
        }).ToList())).ToList();

    public int TotalTargets => _tiers.Sum(t => t.Targets.Count);
    public int TotalKilled => _tiers.Sum(t => t.Targets.Count(x => _kills.ContainsKey(x)));

    /// <summary><paramref name="when"/> lets catch-up replay use the LINE's time
    /// (with a dedupe window so re-running a catch-up never double-records).</summary>
    public void ProcessLine(string rawLine, DateTime? when = null)
    {
        string body = TimestampPrefix.Replace(rawLine, "", 1);

        if (body.StartsWith(ZonePrefix, StringComparison.Ordinal) && body.EndsWith('.'))
        {
            _zone = body[ZonePrefix.Length..^1];
            return;
        }

        if (!TryParseKill(body, out string mob))
        {
            // A boss that never dies: its parting line is the kill.
            string? left = null;
            foreach (var (head, target) in LeavingLines)
                if (body.StartsWith(head, StringComparison.Ordinal)) { left = target; break; }
            if (left is null) return;
            mob = left;
        }

        // A name two mobs share counts only in the raid's own zone (an unknown zone is let through).
        if (OnlyIn.TryGetValue(mob, out string? home) && _zone.Length > 0
            && !_zone.StartsWith(home, StringComparison.OrdinalIgnoreCase)) return;

        DateTime t = when ?? DateTime.Now;

        // Every death lands in the recent list (latest kill of a name wins).
        _recentDeaths.RemoveAll(d => d.Name.Equals(mob, StringComparison.OrdinalIgnoreCase));
        _recentDeaths.Insert(0, new RecentDeath(mob, t, _zone));
        if (_recentDeaths.Count > MaxRecentDeaths)
            _recentDeaths.RemoveAt(MaxRecentDeaths);

        if (!_targetSet.TryGetValue(mob, out string? canonical)) return;

        if (!_kills.TryGetValue(canonical, out var list))
            _kills[canonical] = list = new List<Kill>();
        // Replay dedupe — but only within the SAME difficulty: a replayed
        // line carries the same zone context, while a difficulty ladder
        // (D0→D4 back-to-back, ~5 min a clear) legitimately re-kills the
        // same boss inside the window and once cost three real kills.
        int d = ParseDifficulty(_zone);
        if (list.Any(k => k.D == d && Math.Abs((k.When - t).TotalMinutes) < 10)) return;
        list.Add(new Kill(t, d) { Zone = _zone });
        SaveKills();
        Log.Info($"Raid target down: {canonical} (D{ParseDifficulty(_zone)})");
        KillRecorded?.Invoke(canonical, t);
    }

    // ---- loot attribution ------------------------------------------------------
    // Loot lines name the corpse ("from Lady Vox's corpse"), so a loot entry is
    // pinned to the most recent kill of that raid target within a window — long
    // enough to loot at leisure, short enough not to bleed into the next clear.

    private const double LootWindowMinutes = 30;

    // Fight labels carry a "+N" suffix when adds joined the pull ("Lady Vox +2").
    private static readonly Regex MultiPullSuffix = new(@"\s\+\d+$", RegexOptions.Compiled);

    /// <summary>Does a fight label ("Lady Vox", "Lady Vox +2") name a raid target?</summary>
    public bool IsTarget(string fightLabel) =>
        _targetSet.Contains(MultiPullSuffix.Replace(fightLabel.Trim(), ""));

    /// <summary>Stamp a finished fight onto the kill that ended it: time-to-kill
    /// plus the history key, so the Raid Kills window can jump straight to the
    /// DPS breakdown. Idempotent — re-archiving the same fight re-stamps the
    /// same values.</summary>
    public bool AttachFight(string fightLabel, DateTime endedAt, double durationSeconds)
    {
        string name = MultiPullSuffix.Replace(fightLabel.Trim(), "");
        if (!_targetSet.TryGetValue(name, out string? canonical)) return false;
        if (!_kills.TryGetValue(canonical, out var list)) return false;

        var kill = list
            .Where(k => k.When >= endedAt.AddSeconds(-(durationSeconds + 120))
                     && k.When <= endedAt.AddMinutes(2))
            .OrderByDescending(k => k.When)
            .FirstOrDefault();
        if (kill is null) return false;

        kill.FightSeconds = durationSeconds;
        kill.FightEndedAt = endedAt;
        kill.FightLabel = fightLabel;
        SaveKills();
        return true;
    }

    /// <summary>Recorded kills of one target, newest first (empty if none);
    /// <paramref name="since"/> filters like <see cref="GetView(DateTime?)"/>.</summary>
    public IReadOnlyList<Kill> KillsFor(string target, DateTime? since = null) =>
        _kills.TryGetValue(target, out var list)
            ? list.Where(k => since is not DateTime s || k.When >= s)
                .OrderByDescending(k => k.When).ToList()
            : Array.Empty<Kill>();

    /// <summary>Attach a loot entry to the raid kill it came from (no-op for
    /// non-target mobs or loot outside the window). Returns true when attached.</summary>
    public bool AttributeLoot(LootTracker.LootEntry e) => AttributeLoot(e, save: true);

    private bool AttributeLoot(LootTracker.LootEntry e, bool save, HashSet<Kill>? only = null)
    {
        if (!_targetSet.TryGetValue(e.Mob, out string? canonical)) return false;
        if (!_kills.TryGetValue(canonical, out var list)) return false;

        var kill = list
            .Where(k => e.When >= k.When.AddMinutes(-1)          // clock skew tolerance
                     && e.When <= k.When.AddMinutes(LootWindowMinutes))
            .OrderByDescending(k => k.When)
            .FirstOrDefault();
        if (kill is null) return false;
        if (only is not null && !only.Contains(kill)) return false;

        string kind = e.Kind.ToString();
        var existing = kill.Items.FirstOrDefault(i =>
            i.Kind == kind && i.Item.Equals(e.Item, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) existing.Count += Math.Max(1, e.Count);
        else kill.Items.Add(new KillItem { Item = e.Item, Count = Math.Max(1, e.Count), Kind = kind });

        if (save) SaveKills();
        return true;
    }

    /// <summary>Backfill: attribute the existing loot history to the kills that have
    /// NO drops on file (both carry timestamps). A kill recorded after the fact — a
    /// target added later, then a reparse (Kunark, 15 Dec) — finds its loot already
    /// in the history, where the live pinning never sees it again. Only kills that
    /// are item-less when the pass starts take anything, so running it again can
    /// never double-count. Runs at startup and after every reparse.</summary>
    public void BackfillLoot(IEnumerable<LootTracker.LootEntry> history)
    {
        var empty = new HashSet<Kill>(_kills.Values.SelectMany(l => l).Where(k => k.Items.Count == 0),
            ReferenceEqualityComparer.Instance);
        if (empty.Count == 0) return;

        int attached = 0;
        foreach (var e in history.OrderBy(x => x.When))
            if (AttributeLoot(e, save: false, only: empty)) attached++;

        if (attached > 0)
        {
            SaveKills();
            Log.Info($"Raid loot backfill: attributed {attached} loot entries to past kills.");
        }
    }

    /// <summary>Wipe recorded kills + their loot (targets list stays; Data page reset).</summary>
    public void ResetKills()
    {
        _kills.Clear();
        SaveKills();
    }

    // Venril Sathir (Veeshan's Peak) is beaten, not slain — rig log, 25 Dec 2026, no death line:
    // "Venril Sathir shouts, 'ENOUGH!  While this fight, and indeed this whole expedition, has
    // been most elucidating, I believe it's time I take my leave.'" That shout is his kill.
    private static readonly (string Head, string Target)[] LeavingLines =
    {
        ("Venril Sathir shouts, 'ENOUGH!", "Venril Sathir"),
    };

    // Karnor's Castle has a quest mob of the same name; only the Veeshan's Peak one is the raid
    // target (the community Companion's rule, 0.1.74).
    private static readonly Dictionary<string, string> OnlyIn = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Venril Sathir"] = "Veeshan's Peak",
    };

    /// <summary>Extract the victim from a death line ("(17)" level suffixes stripped).</summary>
    public static bool TryParseKill(string body, out string mob)
    {
        var m = SlainRx.Match(body);
        if (!m.Success) m = YouSlewRx.Match(body);
        mob = m.Success ? LevelSuffix.Replace(m.Groups["mob"].Value.Trim(), "") : "";
        return mob.Length > 0;
    }

    // ---- persistence ---------------------------------------------------------

    // Kill matching is EXACT against the death line's mob name — a target
    // listed under a short community name never records. Renames observed in
    // real logs land here and migrate existing raid-targets.json files.
    private static readonly Dictionary<string, string> TargetRenames = new(StringComparer.OrdinalIgnoreCase)
    {
        // Observed 13 Aug 2026: "Innoruuk, the Prince of Hate has been slain by …"
        ["Innoruuk"] = "Innoruuk, the Prince of Hate",
        // Observed 17 Aug 2026: "You have slain Cazic-Thule!" — the game hyphenates.
        ["Cazic Thule"] = "Cazic-Thule",
        // Observed 18 Aug 2026 (Hate mini kill lines): the Teir`Dal names use
        // BACKTICKS, and R`tal runs a lowercase t.
        ["Coercer T'vala"] = "Coercer T`vala",
        ["Grandmaster R'Tal"] = "Grandmaster R`tal",
        ["Magi P'tasa"] = "Magi P`tasa",
        ["High Priest M'kari"] = "High Priest M`kari",
    };

    /// <summary>The current canonical name for a (possibly outdated) target name.</summary>
    public static string MigrateTargetName(string name) =>
        TargetRenames.TryGetValue(name.Trim(), out string? renamed) ? renamed : name;

    private void LoadTargets()
    {
        try
        {
            if (!File.Exists(_targetsPath))
                File.WriteAllText(_targetsPath, DefaultTargetsJson);
            var tiers = JsonSerializer.Deserialize<List<Tier>>(File.ReadAllText(_targetsPath), JsonOpts);
            if (tiers is not null) _tiers.AddRange(tiers);

            // Migrate outdated names in the user's file (it exists from first
            // run, so fixing the default alone would never reach them).
            bool renamed = false;
            foreach (var t in _tiers)
                for (int i = 0; i < t.Targets.Count; i++)
                {
                    string fixedName = MigrateTargetName(t.Targets[i]);
                    if (fixedName != t.Targets[i]) { t.Targets[i] = fixedName; renamed = true; }
                }
            bool grown = tiers is not null && ApplyPacks();
            if (renamed || grown)
                File.WriteAllText(_targetsPath, JsonSerializer.Serialize(_tiers, JsonOpts));
        }
        catch { /* corrupt/unreadable targets file -> empty tracker rather than crash */ }

        foreach (var t in _tiers)
            foreach (var name in t.Targets)
                _targetSet.Add(name);
    }

    // ---- target packs ---------------------------------------------------------
    // raid-targets.json is the owner's file from the first run on, so a new era's
    // targets can never reach it through the default list. A pack is appended ONCE
    // and remembered in raid-targets-packs.json beside it: a tier or a name the
    // owner takes out afterwards stays out, and a name already listed anywhere is
    // never listed twice.

    private sealed record Pack(string Id, Tier[] Tiers);

    /// <summary>Rulers of Kunark (released 8 Dec 2026). The bosses outside Veeshan's Peak, from the owner's
    /// raid overview (15 Dec): Faydedar (voidling in Lake of Ill Omen), Gorenaire / Talendor / Severilous
    /// (Skyfire Mountains), Drusella Sathir (Karnor's Castle), Trakanon (Old Sebilis), and the Chardok
    /// royals, whom the overview does not name — theirs are eqlwiki's page names. None is confirmed by a
    /// death line yet; a kill that prints another spelling gets a <see cref="TargetRenames"/> entry.
    /// Veeshan's Peak is its own pack (26 Dec): the seven names of the owner's drop listing — eqlwiki's
    /// zone page had six of them, Drolvarg Scoundrel is new; the old raid list's Silverwing, Xygoz and
    /// Druushk are not in the zone.</summary>
    private static readonly Pack[] Packs =
    {
        new("kunark", new[]
        {
            new Tier { Name = "Kunark", Targets = { "Faydedar", "Gorenaire", "Talendor", "Severilous", "Drusella Sathir", "Trakanon" } },
            new Tier { Name = "Chardok", Targets = { "Prince Selrach Di`zok", "Overking Bathezid", "Queen Velazul Di`zok" } },
        }),
        new("veeshans-peak", new[]
        {
            new Tier { Name = VeeshansPeakTier, Targets = { "Commander Grimsnarl", "Venril`s Left Hand", "Venril Sathir",
                "Drolvarg Scoundrel", "Phara Dar", "Hoshkar", "Nexona" } },
        }),
    };

    // ---- eras and the ways in ---------------------------------------------------
    // The owner's raid overview (15 Dec): a Kunark raid starts at a Voidling in a
    // public zone — or, with none, at a door or a wall you click. The numbers are
    // in /loc order (Y, X, Z — the owner's word); /way wants X Y Z (Stations.Way).

    /// <summary>How a raid is entered. <paramref name="Voidling"/> false = nothing to hail, click what the note says.</summary>
    public sealed record Entrance(bool Voidling, string Zone, string Note, double? Y = null, double? X = null, double? Z = null)
    {
        /// <summary>"/way X Y Z" to paste in game — null without a location.</summary>
        public string? Way => Y is { } y && X is { } x ? Stations.Way(y, x, Z) : null;
    }

    private static readonly Entrance SkyfireVoidling = new(true, "Skyfire Mountains", "", 2714, 2889, -76);
    private static readonly Entrance ChardokDoor = new(false, "Chardok", "click a door at the castle", -520, 824, -136);
    /// <summary>Veeshan's Peak: no Voidling, no /loc — one strip over its seven bosses.</summary>
    public static readonly Entrance VeeshansPeakEntrance = new(false, "Skyfire Mountains", "click the wall");
    public const string VeeshansPeakTier = "Veeshan's Peak";

    private static readonly Dictionary<string, Entrance> Entrances = new(ArticleBlind.Instance)
    {
        ["Faydedar"] = new(true, "Lake of Ill Omen", "under the water", -366.99, -320.89, 37.92),
        ["Gorenaire"] = SkyfireVoidling,
        ["Talendor"] = SkyfireVoidling,
        ["Severilous"] = SkyfireVoidling,
        ["Drusella Sathir"] = new(true, "Karnor's Castle", "", 485.11, -1853.40, 26.88),
        ["Trakanon"] = new(true, "Old Sebilis", "at Juggs", -1334, 110, -176),
        ["Prince Selrach Di`zok"] = ChardokDoor,
        ["Overking Bathezid"] = ChardokDoor,
        ["Queen Velazul Di`zok"] = ChardokDoor,
        ["Commander Grimsnarl"] = VeeshansPeakEntrance,
        ["Venril`s Left Hand"] = VeeshansPeakEntrance,
        ["Venril Sathir"] = VeeshansPeakEntrance,
        ["Drolvarg Scoundrel"] = VeeshansPeakEntrance,
        ["Phara Dar"] = VeeshansPeakEntrance,
        ["Hoshkar"] = VeeshansPeakEntrance,
        ["Nexona"] = VeeshansPeakEntrance,
    };

    /// <summary>The way in to a target's raid — null when we know none (every classic target, anything the owner added).</summary>
    public static Entrance? EntranceOf(string target) => Entrances.TryGetValue(target, out var e) ? e : null;

    private static readonly HashSet<string> KunarkTiers = new(StringComparer.OrdinalIgnoreCase) { "Kunark", "Chardok", VeeshansPeakTier };

    /// <summary>"kunark" for the Kunark pack's tiers, "classic" for everything else — the owner's own tiers too.</summary>
    public static string EraOf(string tierName) => KunarkTiers.Contains(tierName.Trim()) ? "kunark" : "classic";

    private string PacksPath => Path.Combine(Path.GetDirectoryName(_targetsPath) ?? "",
        Path.GetFileNameWithoutExtension(_targetsPath) + "-packs.json");

    /// <summary>Append the packs this file has not had yet. True when the target list grew.</summary>
    private bool ApplyPacks()
    {
        var applied = new List<string>();
        try
        {
            if (File.Exists(PacksPath))
                applied = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(PacksPath), JsonOpts) ?? applied;
        }
        catch { /* unreadable marker: the name check below still keeps a second run from doubling anything */ }

        bool grown = false, marked = false;
        foreach (var pack in Packs)
        {
            if (applied.Contains(pack.Id, StringComparer.OrdinalIgnoreCase)) continue;
            var listed = new HashSet<string>(_tiers.SelectMany(t => t.Targets), ArticleBlind.Instance);
            foreach (var add in pack.Tiers)
            {
                var fresh = add.Targets.Where(n => !listed.Contains(n)).ToList();
                if (fresh.Count == 0) continue;
                var tier = _tiers.FirstOrDefault(t => t.Name.Equals(add.Name, StringComparison.OrdinalIgnoreCase));
                if (tier is null) _tiers.Add(tier = new Tier { Name = add.Name });
                tier.Targets.AddRange(fresh);
                listed.UnionWith(fresh);
                grown = true;
            }
            applied.Add(pack.Id);
            marked = true;
            Log.Info($"Raid targets: the {pack.Id} pack joins the list ({pack.Tiers.Sum(t => t.Targets.Count)} targets).");
        }
        if (marked)
        {
            try { File.WriteAllText(PacksPath, JsonSerializer.Serialize(applied, JsonOpts)); }
            catch { /* best-effort */ }
        }
        return grown;
    }

    private void LoadKills()
    {
        try
        {
            if (!File.Exists(_killsPath)) return;
            string json = File.ReadAllText(_killsPath);
            try
            {
                var kills = JsonSerializer.Deserialize<Dictionary<string, List<Kill>>>(json, JsonOpts);
                if (kills is null) return;
                foreach (var (name, list) in kills)
                    _kills[MigrateTargetName(name)] = list.Where(k => k is not null).ToList();
            }
            catch (JsonException)
            {
                // Pre-2.3 shape: plain kill timestamps — migrate as D0 (tier unknown).
                var legacy = JsonSerializer.Deserialize<Dictionary<string, List<DateTime>>>(json, JsonOpts);
                if (legacy is null) return;
                foreach (var (name, list) in legacy)
                    _kills[name] = list.Select(t => new Kill(t, 0)).ToList();
            }
        }
        catch { /* ignore */ }
    }

    private void SaveKills()
    {
        try { File.WriteAllText(_killsPath, JsonSerializer.Serialize(_kills, JsonOpts)); }
        catch { /* best-effort */ }
    }

    // Default target list (zones + names as tracked by the EQ Legends community).
    // Edit raid-targets.json in the config folder to add/remove targets.
    private const string DefaultTargetsJson = """
    [
      {
        "name": "Open World",
        "targets": [ "Lord Nagafen", "Lady Vox", "Master Yael" ]
      },
      {
        "name": "Plane of Fear",
        "targets": [ "Cazic-Thule", "Dread", "Fright", "Terror", "A dracoliche" ]
      },
      {
        "name": "Plane of Hate",
        "targets": [
          "Innoruuk, the Prince of Hate", "Maestro of Rancor", "Lord of Loathing", "Lord of Ire",
          "Master of Spite", "Mistress of Scorn", "High Priest M`kari", "Magi P`tasa",
          "Coercer T`vala", "Grandmaster R`tal", "Ashenbone Broodmaster", "Avatar of Abhorrence"
        ]
      },
      {
        "name": "Plane of Sky",
        "targets": [
          "Noble Dojorn", "Thunder Spirit Princess", "Protector of Sky", "Gorgalosk",
          "Keeper of Souls", "The Spiroc Lord", "Bazzt Zzzt", "Sister of the Spire",
          "Eye of Veeshan", "Overseer of Air", "The Hand of Veeshan"
        ]
      }
    ]
    """;
}
