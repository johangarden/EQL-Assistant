using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using EQLOverlay.Models;

namespace EQLOverlay.Services;

/// <summary>
/// The prebaked spell library: ~1900 spells with their exact cast / wear-off
/// log messages, class levels and buff durations, used to generate ready-made
/// triggers with one click. Also tracks which spells have appeared in YOUR
/// log ("seen"), via exact-message lookup on every line.
/// Data: data\spell-library.json, converted from jmoyers/everquest-companion (FSL-1.1-MIT).
/// </summary>
public sealed class SpellLibrary
{
    public sealed class Spell
    {
        public string Name { get; set; } = "";
        public string Bucket { get; set; } = "Buff";   // "Buff" | "Debuff"
        public string Type { get; set; } = "";
        public string Classes { get; set; } = "";      // "RNG 28 · DRU 10"
        public List<string> ClassList { get; set; } = new();
        public string CastOnYou { get; set; } = "";
        public string CastOnOther { get; set; } = "";
        public string WearsOff { get; set; } = "";
        public double DurationSec { get; set; }
        public bool Illusion { get; set; }
        /// <summary>What the spell DOES, from its eqlwiki page's effect slots,
        /// target type and duration (owner, 25 Sep: "direct damage and damage
        /// over time are tagged as Debuff, healing as Buff"): "Direct damage",
        /// "AE damage", "Damage over time", "Lifetap", "Heal", "Heal over time",
        /// "Regen", "Mez", "Stun", "Root", "Snare", "Slow", "Charm", "Fear",
        /// "Calm", "Debuff", "Haste", "Damage shield", "Rune", "Proc buff",
        /// "Buff", "Travel", "Summon", "Pet", "Utility"… Empty when the wiki
        /// has no page — fall back to <see cref="Bucket"/>.</summary>
        public string Effect { get; set; } = "";
        /// <summary>The effect's label, or the bucket when the wiki is silent.</summary>
        public string EffectLabel => Effect.Length > 0 ? Effect : Bucket;

        // Efficiency numbers (owner, 25 Sep) — damage / heal spells that cost
        // mana, from their eqlwiki page at rank 0; see SpellEfficiency.
        public int Mana { get; set; }
        public double CastSec { get; set; }
        /// <summary>The instant amount (a nuke's damage, a heal's HP).</summary>
        public int Hit { get; set; }
        /// <summary>Per tick of a DoT / HoT, and how many ticks the full run holds.</summary>
        public int Tick { get; set; }
        public int Ticks { get; set; }
        /// <summary>"single" · "ae" · "group".</summary>
        public string Targets { get; set; } = "";
        /// <summary>Magic · Fire · Cold · Poison · Disease · Chromatic · Unresistable, and the modifier (−100 lands easier).</summary>
        public string Resist { get; set; } = "";
        public int ResistMod { get; set; }
        public double RecastSec { get; set; }
        public double DurSec { get; set; }
    }

    /// <summary>The trigger-type colour an effect belongs to: damage red,
    /// heals green, control and debuffs yellow, buffs blue, pets orange,
    /// travel / summons / utility slate.</summary>
    public static string EffectColor(string effect) => effect switch
    {
        "Direct damage" or "AE damage" or "Damage over time" or "Lifetap" => TriggerColors.Dot,
        "Heal" or "Heal over time" or "Regen" or "Resurrect" => TriggerColors.Heal,
        "Mez" or "Stun" or "Root" or "Snare" or "Slow" or "Charm" or "Fear" or "Calm" or "Debuff"
            or "Dispel" or "Mana drain" or "Jolt" or "Hate" => TriggerColors.Debuff,
        "Pet" => TriggerColors.Pet,
        "Travel" or "Summon" or "Invisibility" or "Illusion" or "Utility" or "Cure" => TriggerColors.Other,
        _ => TriggerColors.Buff,
    };

    private sealed class LibraryFile
    {
        public int Count { get; set; }
        public List<Spell> Spells { get; set; } = new();
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly Regex TimestampPrefix = new(@"^\[.+?\]\s?", RegexOptions.Compiled);

    private readonly string _seenPath;
    // Some spells share a message (e.g. Pack Spirit and Spirit of Wolf both cast
    // "You feel the spirit of wolf enter you.") — a hit marks all of them seen.
    private readonly Dictionary<string, List<Spell>> _byCastOnYou = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Spell>> _byWearsOff = new(StringComparer.Ordinal);
    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
    private bool _seenDirty;

    public IReadOnlyList<Spell> Spells { get; }

    private static readonly System.Text.RegularExpressions.Regex ClassLevelRx =
        new(@"(?<cls>[A-Z]{2,3}) (?<lvl>\d+)", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>The spells that unlock at exactly <paramref name="level"/>
    /// for any class in <paramref name="classes"/> (empty = every class),
    /// from the "RNG 28 · DRU 10" class strings. Owner pick, 8 Sep — the
    /// level-up card ("New at this level").</summary>
    public IReadOnlyList<(Spell Spell, string Cls)> UnlocksAt(int level, IReadOnlyCollection<string> classes)
    {
        var want = new HashSet<string>(classes, StringComparer.OrdinalIgnoreCase);
        var rows = new List<(Spell, string)>();
        foreach (var s in Spells)
        {
            if (s.Classes.Length == 0) continue;
            foreach (System.Text.RegularExpressions.Match m in ClassLevelRx.Matches(s.Classes))
            {
                if (int.Parse(m.Groups["lvl"].Value) != level) continue;
                string cls = m.Groups["cls"].Value;
                if (want.Count > 0 && !want.Contains(cls)) continue;
                if (rows.Any(r => r.Item2 == cls && r.Item1.Name.Equals(s.Name, StringComparison.OrdinalIgnoreCase))) continue; // the library lists a few spells twice (Wind of Tashani)
                rows.Add((s, cls));
            }
        }
        return rows;
    }

    /// <summary>The spells ABOVE <paramref name="level"/> a rank brings down to it (owner, 27 Dec: a
    /// spell's rank lowers its level, one every two ranks): the next five book levels, each with the
    /// rank it takes — II · IV · VI · VIII · X — never past the spell cap. Levels with nothing are left out.</summary>
    public IReadOnlyList<(int Level, int Rank, IReadOnlyList<(Spell Spell, string Cls)> Spells)> ReachAt(int level, IReadOnlyCollection<string> classes)
    {
        var rows = new List<(int, int, IReadOnlyList<(Spell, string)>)>();
        for (int gap = 1; gap <= 5 && level + gap <= SpellEfficiency.LevelCap; gap++)
            if (UnlocksAt(level + gap, classes) is { Count: > 0 } at) rows.Add((level + gap, gap * 2, at));
        return rows;
    }
    public int SeenCount => _seen.Count;

    // ---- library corrections ---------------------------------------------------
    // The wiki has no emotes for several EQL-added spells (the "You ." junk).
    // These sentences are OBSERVED in real logs — never inferred: a guessed
    // line that's wrong would silently never fire, which is worse than the
    // begin-cast fallback. The game's own typo ("being") is preserved, and the
    // scrape's own Tortoises Healing entry carries the identical template.
    // Durations are the wiki's stated base ("for 24s") — auto-learn refines.
    private static readonly (string Name, string CastOnYou, string WearsOff, double DurationSec)[]
        MessageCorrections =
    {
        ("Snails Healing", "You being to feel healed by the snail.", "You feel the snail spirit depart.", 24),
        ("Slugs Healing", "You being to feel healed by the slug.", "You feel the slug spirit depart.", 24),
    };

    // Ghost entries: the scrape carries spells the live wiki no longer lists
    // (eqlwiki Shaman Spells: the family is Snails 14 / Tortoises 28 /
    // Slugs 42 — there is no Sloths Healing). A trigger for one never fires.
    private static readonly string[] RemovedSpells = { "Sloths Healing", "Slugs Healing" };

    // RENAMED BY THE GAME (rig log, 15 Dec 2026): "Slugs Healing" became "Slug's Healing" — the cast
    // line, the heal line, and the landing lost its typo ("You being to…" -> "You begin to…"). The old
    // name stays findable (old logs, old triggers) and answers with the new spell. Only renames a log
    // has SHOWN go here: the wiki also lists Snail's and Sloth's Healing, unobserved, so those are
    // library entries of their own beside the old names.
    private static readonly Dictionary<string, string> Renamed = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Slugs Healing"] = "Slug's Healing",
    };

    /// <summary>Today's name of a spell the game renamed; the name itself otherwise.</summary>
    public static string CurrentName(string name) =>
        Renamed.TryGetValue(name.Trim(), out var now) ? now : name;

    // Landing lines the library USED to carry and a log has since contradicted (27 Dec sweep): a
    // library trigger still wearing one is ours to mend, not a hand edit.
    private static readonly Dictionary<string, string[]> SupersededLandings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Slug's Healing"] = new[] { "You being to feel healed by the slug." },
        ["Shield of Lava"] = new[] { "You are enveloped in lava." },
        ["Shield of Flame"] = new[] { "You are enveloped in flame." },
        ["Greater Healing"] = new[] { "Healing water flows over you." },
        ["Resist Magic"] = new[] { "You feel resistant from magic." },
    };

    public SpellLibrary(ConfigService config)
    {
        _seenPath = Path.Combine(config.ConfigDirectory, "seen-spells.json");
        Spells = LoadLibrary()
            .Where(s => !RemovedSpells.Contains(s.Name, StringComparer.OrdinalIgnoreCase))
            .ToList();

        foreach (var (name, castOnYou, wearsOff, durationSec) in MessageCorrections)
        {
            var s = Spells.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (s is null) continue;
            s.CastOnYou = castOnYou;
            s.WearsOff = wearsOff;
            if (durationSec > 0 && s.DurationSec <= 0) s.DurationSec = durationSec;
        }

        static void Index(Dictionary<string, List<Spell>> dict, string msg, Spell s)
        {
            if (msg.Length == 0) return;
            if (!dict.TryGetValue(msg, out var list)) dict[msg] = list = new List<Spell>();
            list.Add(s);
        }
        foreach (var s in Spells)
        {
            Index(_byCastOnYou, s.CastOnYou, s);
            Index(_byWearsOff, s.WearsOff, s);
        }

        try
        {
            if (File.Exists(_seenPath))
            {
                var names = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(_seenPath), JsonOpts);
                if (names is not null) foreach (var n in names) _seen.Add(n);
            }
        }
        catch { /* corrupt seen file — start fresh */ }
    }

    private static List<Spell> LoadLibrary()
    {
        try
        {
            // A data\spell-library.json next to the exe wins (user-tweakable);
            // otherwise fall back to the copy embedded in the assembly, so a
            // lone copied exe still has the full library.
            string path = Path.Combine(AppContext.BaseDirectory, "data", "spell-library.json");
            string json;
            if (File.Exists(path))
            {
                json = File.ReadAllText(path);
            }
            else
            {
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                string? resName = asm.GetManifestResourceNames()
                    .FirstOrDefault(n => n.EndsWith("spell-library.json", StringComparison.OrdinalIgnoreCase));
                if (resName is null) return new();
                using var stream = asm.GetManifestResourceStream(resName)!;
                using var reader = new StreamReader(stream);
                json = reader.ReadToEnd();
            }
            var file = JsonSerializer.Deserialize<LibraryFile>(json, JsonOpts);
            return file?.Spells ?? new();
        }
        catch (Exception ex)
        {
            Log.Warn("Spell library failed to load: " + ex.Message);
            return new();
        }
    }

    /// <summary>True when a trigger's start pattern is a landing sentence that
    /// SEVERAL different spells print (e.g. "You feel much faster." is
    /// Quickness, Alacrity, Celerity AND Swift Like The Wind) — the case where
    /// an unanchored bar would be a coin flip. Ranks of one spell don't count
    /// as different. Non-escaped custom regexes simply return false.</summary>
    public bool IsSharedLanding(string startPattern)
    {
        if (string.IsNullOrEmpty(startPattern)) return false;
        string body;
        try { body = Regex.Unescape(startPattern); } catch { return false; }
        return _byCastOnYou.TryGetValue(body, out var hits)
            && hits.Select(s => SpellDurations.BaseKey(s.Name)).Distinct().Count() > 1;
    }

    public bool IsSeen(Spell s) => _seen.Contains(s.Name);

    /// <summary>O(1) exact-message check on every log line to build the "seen in your log" set.</summary>
    public void MarkSeenFromLine(string rawLine)
    {
        string body = TimestampPrefix.Replace(rawLine, "", 1).Trim();
        if (!_byCastOnYou.TryGetValue(body, out var hits)
            && !_byWearsOff.TryGetValue(body, out hits))
            return;
        foreach (var s in hits!)
            if (_seen.Add(s.Name))
                _seenDirty = true;
    }

    /// <summary>Wipe the seen-spells set (Data page reset).</summary>
    public void ResetSeen()
    {
        _seen.Clear();
        _seenDirty = true;
        SaveSeenIfDirty();
    }

    public void SaveSeenIfDirty()
    {
        if (!_seenDirty) return;
        try
        {
            File.WriteAllText(_seenPath, JsonSerializer.Serialize(_seen.OrderBy(x => x).ToList(), JsonOpts));
            _seenDirty = false;
        }
        catch { /* best-effort */ }
    }

    // ---- search / filter ------------------------------------------------------

    /// <summary>Filter: "" = all, "seen", "Buff", "Debuff", "Illusion".</summary>
    public List<Spell> Search(string query, string filter = "", string cls = "")
    {
        query = query.Trim();
        IEnumerable<Spell> src = Spells;

        src = filter switch
        {
            "seen" => src.Where(IsSeen),
            "Buff" => src.Where(s => s.Bucket == "Buff" && !s.Illusion),
            "Debuff" => src.Where(s => s.Bucket == "Debuff"),
            "Illusion" => src.Where(s => s.Illusion),
            _ => src,
        };

        if (cls.Length > 0)
            src = src.Where(s => s.ClassList.Contains(cls));

        if (query.Length > 0)
            src = src.Where(s =>
                s.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || s.CastOnYou.Contains(query, StringComparison.OrdinalIgnoreCase)
                || s.WearsOff.Contains(query, StringComparison.OrdinalIgnoreCase)
                || s.Type.Contains(query, StringComparison.OrdinalIgnoreCase)
                || s.Effect.Contains(query, StringComparison.OrdinalIgnoreCase)
                || EffectAlias(query) is { } al && s.Effect.Equals(al, StringComparison.OrdinalIgnoreCase));

        return src.OrderByDescending(IsSeen).ThenBy(s => s.Name).ToList();
    }

    /// <summary>The words players type for an effect: "dd"/"nuke" → Direct
    /// damage, "dot" → Damage over time, "hot" → Heal over time, "ds" → Damage shield.</summary>
    public static string? EffectAlias(string query) => query.Trim().ToLowerInvariant() switch
    {
        "dd" or "nuke" or "nukes" => "Direct damage",
        "ae" or "aoe" or "pbae" => "AE damage",
        "dot" or "dots" => "Damage over time",
        "hot" or "hots" => "Heal over time",
        "ds" => "Damage shield",
        "tap" or "lifetaps" => "Lifetap",
        "mezz" or "mesmerize" => "Mez",
        "heals" or "healing" => "Heal",
        "slows" => "Slow",
        "snares" => "Snare",
        "roots" => "Root",
        "stuns" => "Stun",
        "port" or "ports" or "teleport" or "gate" => "Travel",
        _ => null,
    };

    // ---- trigger typing -------------------------------------------------------

    /// <summary>The trigger TYPE for a spell — drives list grouping and the
    /// type-owned color. The wiki's type field decides when it says something
    /// ("Heal Over Time", "Damage Over Time", …); classic landing-line wording
    /// fills the gaps (every poison/disease DoT says "You have been poisoned."
    /// -style lines but is typed just "Detrimental"); the bucket is the
    /// fallback.</summary>
    /// <summary>A heal effect running longer than this is maintenance regen —
    /// a BUFF — not a rotational HoT: Chloroplast holds 16 minutes, Slugs
    /// Healing 24 seconds. The regen landing family is buff territory outright.</summary>
    private const double HotMaxDurationSec = 120;

    public static string TriggerCategory(Spell s)
    {
        // What the spell DOES (eqlwiki effect slots, 25 Sep) decides first:
        // 130 DoTs were filed as Debuffs and 28 heal-over-time spells as Buffs
        // by the landing-word guesses below (owner: "use it for the spell
        // library and triggers too"). Heals, travel, summons and pets keep
        // the old rules — their bars were never about the effect.
        if (CategoryOfEffect(s) is { } byEffect) return byEffect;
        string t = s.Type;
        bool longRunning = s.DurationSec > HotMaxDurationSec;
        if (t.Contains("Heal Over Time", StringComparison.OrdinalIgnoreCase)
            || t.Equals("Regen", StringComparison.OrdinalIgnoreCase))
            return longRunning ? "Buffs" : "HoTs"; // "Regen"-typed Spiritual Light runs 45m
        if (t.Contains("Damage Over Time", StringComparison.OrdinalIgnoreCase)) return "DoTs";
        if (t.Equals("Heal", StringComparison.OrdinalIgnoreCase)) return "HoTs";

        string land = s.CastOnYou;
        bool debuff = s.Bucket == "Debuff";
        if (debuff && (land.Contains("poisoned", StringComparison.OrdinalIgnoreCase)
                       || land.Contains("diseased", StringComparison.OrdinalIgnoreCase)
                       || land.Contains("blood boils", StringComparison.OrdinalIgnoreCase)
                       || land.Contains("blood simmers", StringComparison.OrdinalIgnoreCase)
                       || land.Contains("plague", StringComparison.OrdinalIgnoreCase)
                       || land.Contains("withers", StringComparison.OrdinalIgnoreCase)))
            return "DoTs";
        // "You begin to regenerate." = the regen line (Chloroplast & kin): buffs.
        if (!debuff && land.Contains("regenerate", StringComparison.OrdinalIgnoreCase))
            return "Buffs";
        if (!debuff && land.Contains("healed", StringComparison.OrdinalIgnoreCase))
            return longRunning ? "Buffs" : "HoTs";

        return debuff ? "Debuffs" : "Buffs";
    }

    private static string? CategoryOfEffect(Spell s) => s.Effect switch
    {
        "Damage over time" => "DoTs",
        "Lifetap" => s.DurationSec > 0 ? "DoTs" : "Debuffs", // Auspice drains per tick
        "Heal over time" => s.DurationSec > HotMaxDurationSec ? "Buffs" : "HoTs",
        "Regen" => "Buffs",
        "Direct damage" or "AE damage" or "Mez" or "Stun" or "Root" or "Snare" or "Slow" or "Charm" or "Fear"
            or "Calm" or "Debuff" or "Dispel" or "Mana drain" or "Jolt" or "Hate" => "Debuffs",
        "Buff" or "Haste" or "Damage shield" or "Rune" or "Proc buff" or "Mana regen" or "Mana" or "Movement"
            or "Invisibility" or "Illusion" or "Utility" => "Buffs",
        _ => null, // Heal · Resurrect · Cure · Travel · Summon · Pet · none: the landing rules below
    };

    /// <summary>Case-insensitive spell lookup by exact name.</summary>
    public Spell? FindByName(string name)
    {
        string n = CurrentName(name.Trim());
        return Spells.FirstOrDefault(s => s.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Rank-tolerant lookup: "Envenomed Bolt V" finds "Envenomed Bolt".</summary>
    public Spell? FindByBaseName(string name) =>
        FindByName(name) ?? FindByName(SpellDurations.BaseName(name)) ?? Spells.FirstOrDefault(s =>
            SpellDurations.BaseKey(s.Name) == SpellDurations.BaseKey(name));

    /// <summary>A DETRIMENTAL spell's third-person landing suffix for the
    /// enemy-debuff detector: castOnOther "Someone has been poisoned." →
    /// "has been poisoned." — the actual line replaces "Someone" with the mob
    /// ("A froglok has been poisoned."). Null when the scrape has nothing
    /// usable. Possessive forms ("Someone 's blood boils.") work too: the
    /// suffix is "'s blood boils." and endswith-matching strips the name.</summary>
    public (string Suffix, bool Detrimental)? OtherLanding(string spellName)
    {
        if (FindByBaseName(spellName) is not { } s) return null;
        // A zero-duration detrimental is an instant nuke or lifetap (Siphon
        // Life: "Someone staggers.", dur 0) — nothing runs on the mob, so its
        // landing must never open an enemy-DoT bar. Real DoTs with unknown
        // durations still enter through their tick lines.
        if (s.DurationSec <= 0) return null;
        const string prefix = "Someone ";
        if (!s.CastOnOther.StartsWith(prefix, StringComparison.Ordinal)) return null;
        string suffix = s.CastOnOther[prefix.Length..].Trim();
        if (suffix.Length < 4 || JunkMessage(suffix)) return null;
        return (suffix, s.Bucket == "Debuff");
    }

    /// <summary>88 scraped spells carry junk landing text ("You .", empty) —
    /// ports, proc buffs, and the EQL-added heals the wiki has no emote for.</summary>
    public static bool JunkMessage(string message)
    {
        string t = Regex.Replace(message.Trim(), @"^(You|Someone)\b", "",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return t.Trim().TrimEnd('.').Trim().Length == 0;
    }

    /// <summary>The fallback start pattern when the landing text is junk: the
    /// begin-cast line always prints, is unique per spell, and needs no
    /// cast-anchor. The bar just starts at cast time instead of landing.
    /// Tolerates the RANK the game appends ("You begin casting Slugs Healing
    /// V.") and bard singing.</summary>
    public static string BeginCastPattern(string spellName) =>
        "^You begin (?:casting|singing) " + Regex.Escape(spellName.Trim()) + @"(?: [IVX]{1,7})?\.";

    /// <summary>Heal library-added triggers on load. Two repairs: (a) triggers
    /// still wearing the pre-2.9 two-bucket categories re-derive their type
    /// (Snails Healing becomes a HoT, Envenomed Bolt a DoT) — hand-typed ones
    /// are left alone; (b) triggers whose start pattern is a junk landing line
    /// ("You\ \.") switch to the begin-cast pattern. Returns how many changed.</summary>
    /// <summary>Is this start pattern one of OUR generated shapes — empty, an
    /// escaped junk landing ("You\ \."), or a begin-cast fallback (current or
    /// the 2.9.0 rank-less one)? Hand-written patterns never match.</summary>
    private static bool IsGeneratedPattern(string startPattern, string spellName)
    {
        if (startPattern.Length == 0) return true;
        if (startPattern == BeginCastPattern(spellName)) return true;
        if (startPattern == "^You begin casting " + Regex.Escape(spellName.Trim()) + @"\.") return true;
        try { if (JunkMessage(Regex.Unescape(startPattern))) return true; } catch { /* real regex */ }
        if (SupersededLandings.TryGetValue(spellName.Trim(), out var old)
            && old.Any(o => startPattern == Regex.Escape(o))) return true;
        // the old name's begin-cast fallback, for a spell the game renamed
        foreach (var (was, now) in Renamed)
            if (now.Equals(spellName.Trim(), StringComparison.OrdinalIgnoreCase)
                && (startPattern == BeginCastPattern(was)
                    || startPattern == "^You begin casting " + Regex.Escape(was) + @"\.")) return true;
        return false;
    }

    public int HealLibraryTriggers(IEnumerable<TriggerDefinition> triggers)
    {
        int changed = 0;
        foreach (var t in triggers)
        {
            if (!t.Id.StartsWith("lib-", StringComparison.Ordinal)) continue;
            if (t.OnPet)
            {
                // pet triggers own their third-person patterns — only the type is mended: a pet
                // bar made before 30 Dec is "Pet" even when the spell is a heal over time.
                if (t.Category is "Pet" or PetHots && FindByName(t.Name) is { } ps
                    && PetCategory(ps) is var pc && pc != t.Category)
                {
                    t.Category = pc;
                    changed++;
                }
                continue;
            }
            if (FindByName(t.Name) is not { } s) continue;
            bool touched = false;

            // The game renamed the spell: the trigger follows (the cast anchor reads its name).
            if (!t.Name.Equals(s.Name, StringComparison.OrdinalIgnoreCase)
                && CurrentName(t.Name).Equals(s.Name, StringComparison.OrdinalIgnoreCase))
            {
                t.Name = s.Name;
                touched = true;
            }
            // A wear-off the scrape left template junk on ("Your feet come free. Cleric Spell Vendors…")
            // could never match; the mended line replaces it.
            if (!string.IsNullOrEmpty(t.EndPattern) && s.WearsOff.Length > 0
                && t.EndPattern != Regex.Escape(s.WearsOff)
                && t.EndPattern.StartsWith(Regex.Escape(s.WearsOff), StringComparison.Ordinal))
            {
                t.EndPattern = Regex.Escape(s.WearsOff);
                touched = true;
            }

            // HoTs included since 2.12: the regen line (Chloroplast) was
            // mis-typed HoT and heals back to Buffs on load.
            if (t.Category is "Buffs" or "Debuffs" or "HoTs" && TriggerCategory(s) is var cat && cat != t.Category)
            {
                t.Category = cat;
                touched = true;
            }

            // Patterns WE generated may be upgraded (hand-written ones never):
            // a junk-landing spell gets the begin-cast fallback; a spell whose
            // real landing text we've since observed (MessageCorrections)
            // graduates from cast-time to landing-time, gaining the fade line.
            if (IsGeneratedPattern(t.StartPattern, s.Name))
            {
                string desired = JunkMessage(s.CastOnYou)
                    ? BeginCastPattern(s.Name)
                    : Regex.Escape(s.CastOnYou);
                if (t.StartPattern != desired)
                {
                    t.StartPattern = desired;
                    touched = true;
                }
                if (!JunkMessage(s.CastOnYou) && string.IsNullOrEmpty(t.EndPattern)
                    && s.WearsOff.Length > 0)
                {
                    t.EndPattern = Regex.Escape(s.WearsOff);
                    touched = true;
                }
            }
            if (touched)
                try { ConfigService.CompileOne(t); } catch { /* keep the text either way */ }

            if (touched) changed++;
        }
        return changed;
    }

    // ---- one-click trigger generation ----------------------------------------

    /// <summary>Countdown bar: starts on the cast message (or, when the scrape
    /// has no usable landing text, on the begin-cast line), cleared by the
    /// wear-off line.</summary>
    public static TriggerDefinition? BarTrigger(Spell s, bool spokenWarning)
    {
        if (s.Name.Length == 0) return null;
        var t = new TriggerDefinition
        {
            Id = "lib-" + Slug(s.Name),
            Name = s.Name,
            Category = TriggerCategory(s),
            Panel = Panels.Bars,
            StartPattern = JunkMessage(s.CastOnYou)
                ? BeginCastPattern(s.Name)
                : Regex.Escape(s.CastOnYou),
            EndPattern = s.WearsOff.Length > 0 ? Regex.Escape(s.WearsOff) : null,
            DurationSeconds = s.DurationSec > 0 ? s.DurationSec : 60,
            RefreshOnRetrigger = true,
            Alert = spokenWarning
                ? new AlertConfig
                {
                    WarnEnabled = true,
                    AtSeconds = 15,
                    WarnMode = AlertConfig.ModeSpeak,
                    Speak = AlertConfig.DefaultWarnPhrase(s.Name),
                    FadedEnabled = false,
                }
                : null,
        };
        ConfigService.CompileOne(t);
        return t;
    }

    /// <summary>Can this spell be tracked on the pet? Needs a usable
    /// third-person landing sentence — the only line that names the pet when
    /// the buff lands on it.</summary>
    public static bool HasPetLanding(Spell s) =>
        s.Bucket == "Buff" && !s.Illusion && PetLandingPattern(s) is not null;

    /// <summary>A buff that only ever lands on a pet (Burnout, Spirit of Vermin, Primal Remedy — 27 Dec
    /// sweep): no "cast on you" line, a third-person landing, and it runs. A bar on yourself would
    /// start at the cast and never hear a fade, so the library offers the pet bar alone.</summary>
    public static bool PetOnly(Spell s) =>
        s.DurationSec > 0 && JunkMessage(s.CastOnYou) && HasPetLanding(s);

    /// <summary>The third-person landing as a regex with the target captured,
    /// or null when the scrape has nothing usable. The scrape's placeholder
    /// subject varies — "Someone growls…", "Target growls…" (Spirit of the
    /// Puma), "Player…", possessives ("Someone's skin…"), and subjectless
    /// lines ("coats … in ice") where the game prints the name first.</summary>
    public static string? PetLandingPattern(Spell s)
    {
        string o = s.CastOnOther.Trim();
        if (o.Length < 4 || JunkMessage(o)) return null;
        foreach (var ph in new[] { "Someone's ", "Target's ", "Player's " })
            if (o.StartsWith(ph, StringComparison.Ordinal))
                return "^(?<target>.+?)" + Regex.Escape("'s " + o[ph.Length..]);
        foreach (var ph in new[] { "Someone ", "Target ", "Player " })
            if (o.StartsWith(ph, StringComparison.Ordinal))
                return "^(?<target>.+?) " + Regex.Escape(o[ph.Length..]);
        if (o.StartsWith("'s ", StringComparison.Ordinal))
            return "^(?<target>.+?)" + Regex.Escape(o);
        if (char.IsLower(o[0])) // subjectless scrape line — name leads in game
            return "^(?<target>.+?) " + Regex.Escape(o);
        return null; // an unrecognized full sentence — better no pill than a bar that never fires
    }

    /// <summary>The NAMED pet wear-off the game prints (confirmed in real
    /// logs, 1 Sep 2026): "Your pet's Spirit of the Puma spell has worn off."
    /// — unambiguous, and it prints even for spells whose own wear-off text
    /// is second-person or missing.</summary>
    public static string PetWornOffPattern(string spellName) =>
        @"^Your pet's " + Regex.Escape(spellName.Trim())
        + @"(?: [IVX]{1,7})? spell has worn off\.";

    public const string PetHots = "Pet HoTs";

    /// <summary>A pet bar's type: "Pet" (orange), or "Pet HoTs" when the spell is a rotational heal
    /// over time (Primal Remedy) — that one draws green and tall like your own HoTs.</summary>
    public static string PetCategory(Spell s) => TriggerCategory(s) == "HoTs" ? PetHots : "Pet";

    /// <summary>Pet countdown bar: starts on the spell's third-person landing
    /// with the target captured ("Vekn growls with the spirit of the puma." →
    /// bar "Spirit of the Puma — Vekn"), cleared by the named pet wear-off
    /// line. The engine gates the landing to known pet names and anchors it
    /// to your begin-cast or the pet's own.</summary>
    public static TriggerDefinition? PetBarTrigger(Spell s, bool spokenWarning)
    {
        if (s.Name.Length == 0 || !HasPetLanding(s)) return null;
        string pattern = PetLandingPattern(s)!;
        var t = new TriggerDefinition
        {
            Id = "lib-pet-" + Slug(s.Name),
            Name = s.Name,
            Category = PetCategory(s),
            OnPet = true,
            Panel = Panels.Bars,
            StartPattern = pattern,
            EndPattern = PetWornOffPattern(s.Name),
            DurationSeconds = s.DurationSec > 0 ? s.DurationSec : 60,
            RefreshOnRetrigger = true,
            Alert = spokenWarning
                ? new AlertConfig
                {
                    WarnEnabled = true,
                    AtSeconds = 15,
                    WarnMode = AlertConfig.ModeSpeak,
                    Speak = AlertConfig.DefaultWarnPhrase(s.Name, onPet: true),
                    FadedEnabled = false,
                }
                : null,
        };
        ConfigService.CompileOne(t);
        return t;
    }

    /// <summary>Screen flash the moment the wear-off line appears in the log.</summary>
    public static TriggerDefinition? FadeFlashTrigger(Spell s)
    {
        if (s.WearsOff.Length == 0) return null;
        var t = new TriggerDefinition
        {
            Id = "libfade-" + Slug(s.Name),
            Name = s.Name + " faded",
            Panel = Panels.Flash,
            StartPattern = Regex.Escape(s.WearsOff),
            DurationSeconds = 0,
            Alert = new AlertConfig { FlashText = s.Name + " FADED!" },
        };
        ConfigService.CompileOne(t);
        return t;
    }

    private static string Slug(string name)
    {
        string s = new string(name.ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        while (s.Contains("--")) s = s.Replace("--", "-");
        return s.Length == 0 ? "spell" : s;
    }
}
