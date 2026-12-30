namespace EQLOverlay.Services;

/// <summary>
/// What an item's stat block reads at a ` +N` upgrade tier. Ported verbatim
/// from Companion's shared/itemUpgrade.ts (FSL-1.1-MIT, © Josh Moyers), which is
/// itself the exact extraction of eqlwiki.com's own ItemLevelSlider module —
/// the script driving the item-level slider on every item page. Nothing here
/// is invented arithmetic; where the reference disagrees with clean decimal
/// math (the weight curve's IEEE754 artifact) the reference wins, because the
/// number a player reads on the wiki page is the number this has to show.
///
/// The state the reference models is (full tier, banked merge-exp fraction).
/// An inventory dump only states the full tier (the name's +N), so callers
/// here pass fraction 0 — a mid-tier item can read a touch higher in game.
///
/// Rules ("effective" = full + fraction/2^full; the +N% headline is ×10):
///  - PRIMARY (AC, STR/STA/AGI/DEX/WIS/INT/CHA, HP/Mana/End, every SV *):
///      base ≤ 10 → base + full (fraction ignored);
///      base > 10 → floor(base + round(base × effective / 10)) with the
///      increment rounded half-away-from-zero BEFORE the add;
///      negatives shrink toward zero (base + full, capped at 0).
///  - WEAPON DMG: base + floor(base × effective / 10). Delay NEVER scales —
///    that is why the ratio improves.
///  - FLAT (Haste, HP/Mana/End Regen): base + full.
///  - WEIGHT: base × (1 − 0.09 × log2(2^full + fraction)), ceiled away from
///    zero at one decimal, clamped at 0; feather-light bases (≤ 0.1) untouched.
///  - SV VOID: an upgraded item carrying ≥ 2 distinct attribute/save fields
///    gains a synthetic "SV VOID: +full" line (AC/HP/Mana never trigger it).
/// </summary>
public static class ItemUpgrade
{
    /// <summary>+11 since Kunark (patch notes 10 Dec 2026; the owner wears three +11 items — rig log,
    /// "…to create a new item: Jagged Blade of War +11"). The step past +10 costs 2^10 = 1,024 XP and
    /// only the Void items pay it (<see cref="RouteVoid"/>); the stat rules are ASSUMED to run on
    /// unchanged — +110% at +11 — no figure of a +11 item has been checked against the game yet.</summary>
    public const int MaxTier = 11;

    /// <summary>The highest tier motes, fragments and merged duplicates reach: their routes stop here.</summary>
    public const int MoteCap = 10;

    // ---- the XP economy (eqlwiki Item Upgrade System + Mote Guide, read 5 Oct) ----
    // Tier t → t+1 costs 2^t XP (1, 2, 4 … 512; 1023 in all). A merged duplicate of tier
    // t adds 2^t. A mote adds a fixed item XP and works only on items up to its tier limit.

    /// <summary>(name, item XP it adds, the highest item tier it may be used on), rank 1..10.</summary>
    public static readonly (string Name, int Points, int Limit)[] Motes =
    {
        ("Infinitesimal", 1, 0), ("Minor", 1, 1), ("Lesser", 2, 2), ("Potential", 4, 3), ("Major", 5, 4),
        ("Greater", 6, 5), ("Superior", 7, 6), ("Grand", 8, 7), ("Ascendant", 9, 8), ("Infinite", 10, 9),
    };

    /// <summary>FRAGMENTS (eqlwiki Mote Guide, 28 Dec): the stronger mote — same ranks, same item
    /// tier limits, more item XP. They drop in place of motes from mobs over 35; raid bosses always.</summary>
    public static readonly (string Name, int Points, int Limit)[] Fragments =
    {
        ("Infinitesimal", 2, 0), ("Minor", 3, 1), ("Lesser", 4, 2), ("Potential", 6, 3), ("Major", 8, 4),
        ("Greater", 11, 5), ("Superior", 16, 6), ("Grand", 22, 7), ("Ascendant", 32, 8), ("Infinite", 45, 9),
    };

    /// <summary>XP from tier <paramref name="from"/> to tier <paramref name="to"/>: 2^to − 2^from.</summary>
    public static int XpBetween(int from, int to) => from >= to ? 0 : (1 << Math.Clamp(to, 0, MaxTier)) - (1 << Math.Clamp(from, 0, MaxTier));

    /// <summary>Duplicates of the item AT ITS CURRENT TIER that would carry it to <paramref name="to"/>: 2^(to−from) − 1.</summary>
    public static int CopiesBetween(int from, int to) => from >= to ? 0 : (1 << (Math.Clamp(to, 0, MaxTier) - Math.Clamp(from, 0, MaxTier))) - 1;

    /// <summary>The one mote kind that works for every step of the climb (the last step, from
    /// to−1, needs a limit of to−1 or more) and how many of it the climb takes.</summary>
    public static (string Name, int Count) MotesBetween(int from, int to)
    {
        to = Math.Min(to, MoteCap);
        if (from >= to) return ("", 0);
        var mote = Motes.First(m => m.Limit >= Math.Clamp(to, 1, MoteCap) - 1);
        return (mote.Name, (int)Math.Ceiling(XpBetween(from, to) / (double)mote.Points));
    }

    /// <summary>"+2 → +8 costs 252 XP".</summary>
    public static string ClimbText(int from, int to) => $"+{from} → +{to} costs {XpBetween(from, to)} XP";

    private const int MajorRank = 5; // the D4 drop (owner, 5 Oct): the common currency, good on items up to +4

    /// <summary>The mote route, Majors first (owner, 5 Oct: "tier 5 motes are the most common"):
    /// every step a Major may pay (the item at +0..+4) in Majors, then each higher step in the
    /// lowest mote kind allowed there — "6 Major to +5, then 6 Greater, 10 Superior, 16 Grand".</summary>
    public static string RouteMotes(int from, int to) => Route(Motes, from, to);

    /// <summary>The same route paid in fragments — "4 Major to +5, then 3 Greater, 4 Superior, 6 Grand".</summary>
    public static string RouteFragments(int from, int to) => Route(Fragments, from, to);

    /// <summary>VOID-TOUCHED POTENTIAL (eqlwiki Mote Guide, 28 Dec): raises an item straight to its
    /// next tier whatever its progress — one per tier up to +10, three earned a week from raids, three
    /// held at most. Past +10 it only fills half (512 of 1,024); a Void Fragment of the Beyond then
    /// crosses to +11 (the wiki's tested sequence, Daybreak's 10 Dec notes).</summary>
    public static string RouteVoid(int from, int to)
    {
        if (from >= to) return "";
        int n = Math.Min(to, MoteCap) - from;
        string last = "1 Void-Touched Potential (fills 512 of 1,024) and 1 Void Fragment of the Beyond";
        if (to <= MoteCap) return $"{n} Void-Touched Potential" + (n > 1 ? ", one per tier" : "");
        return n > 0 ? $"{n} Void-Touched Potential to +{MoteCap}, then {last} for +{MaxTier}" : last;
    }

    private static string Route((string Name, int Points, int Limit)[] kinds, int from, int to)
    {
        bool past = to > MoteCap;
        to = Math.Min(to, MoteCap); // no mote works on a +10 item: the Void route pays the last step
        if (from >= to) return "";
        string s = RouteTo(kinds, from, to);
        return past ? s + $" — that is +{MoteCap}" : s;
    }

    private static string RouteTo((string Name, int Points, int Limit)[] kinds, int from, int to)
    {
        var major = kinds[MajorRank - 1];
        var parts = new List<string>();
        int majorTo = Math.Min(to, major.Limit + 1);
        if (majorTo > from)
        {
            int n = (int)Math.Ceiling(XpBetween(from, majorTo) / (double)major.Points);
            parts.Add($"{n} {major.Name}" + (majorTo < to ? $" to +{majorTo}" : ""));
        }
        for (int t = Math.Max(from, majorTo); t < to; t++)
        {
            var m = kinds.First(x => x.Limit >= t);
            parts.Add($"{(int)Math.Ceiling((1 << t) / (double)m.Points)} {m.Name}");
        }
        return parts.Count > 1 && majorTo > from ? parts[0] + ", then " + string.Join(", ", parts.Skip(1)) : string.Join(", ", parts);
    }

    /// <summary>The duplicate route: copies merged as they drop, and — the blog's trick — copies
    /// FILLED to +4 with Majors first (3 each from +0) so the common mote pays a climb its ceiling
    /// forbids: "63 more +2 copies, or 16 copies filled to +4 (3 Majors each)".</summary>
    public static string RouteCopies(int from, int to)
    {
        bool past = to > MoteCap;
        to = Math.Min(to, MoteCap); // a +10 copy merges for nothing (eqlwiki's table ends at +9 → 512)
        if (from >= to) return "";
        string s = CopiesTo(from, to);
        return past ? s + $" — that is +{MoteCap}" : s;
    }

    private static string CopiesTo(int from, int to)
    {
        int copies = CopiesBetween(from, to);
        string s = $"{copies} more +{from} cop{(copies == 1 ? "y" : "ies")}";
        var major = Motes[MajorRank - 1];
        int fillTier = major.Limit; // +4: the highest a Major may push a copy
        int perCopy = 1 << fillTier; // a +4 copy merges for 16
        int xp = XpBetween(from, to);
        if (xp >= perCopy && from < fillTier)
        {
            int n = (int)Math.Ceiling(xp / (double)perCopy);
            int majors = (int)Math.Ceiling(XpBetween(0, fillTier) / (double)major.Points);
            s += $", or {n} cop{(n == 1 ? "y" : "ies")} filled to +{fillTier} ({majors} Majors each from +0)";
        }
        return s;
    }

    /// <summary>full + fraction / 2^full — the multiplier every stat reads.</summary>
    public static double EffectiveLevel(int full, int fraction = 0)
    {
        full = Math.Clamp(full, 0, MaxTier);
        if (full == 0 || full == MaxTier) fraction = 0;
        fraction = Math.Clamp(fraction, 0, (1 << full) - 1);
        return full + fraction / (double)(1 << full);
    }

    /// <summary>Round half AWAY FROM ZERO (Excel ROUND, not banker's).</summary>
    public static double ExcelRound(double value, int digits = 0)
    {
        double f = Math.Pow(10, digits);
        double x = value * f;
        return (x < 0 ? -Math.Round(-x, MidpointRounding.AwayFromZero)
                      : Math.Round(x, MidpointRounding.AwayFromZero)) / f;
    }

    /// <summary>Ceil AWAY FROM ZERO at `digits` decimals (Excel ROUNDUP).</summary>
    public static double ExcelRoundUp(double value, int digits = 0)
    {
        double f = Math.Pow(10, digits);
        return (value < 0 ? -Math.Ceiling(-value * f) : Math.Ceiling(value * f)) / f;
    }

    // Key aliases, longest-first so a compound key can never be swallowed by
    // one of its own words (MANA REGEN before MANA). Whole-key matches only.
    private static readonly (string From, string To)[] KeyAliases =
        new (string, string)[]
        {
            ("MANA_REGEN", "MANA_REGEN"),
            ("ENDURANCE", "END"),
            ("HP_REGEN", "HP_REGEN"),
            ("END_REGEN", "END_REGEN"),
            ("DISEASE", "SV_DISEASE"),
            ("POISON", "SV_POISON"),
            ("DAMAGE", "DMG"),
            ("ATK_DELAY", "DELAY"),
            ("REGEN", "HP_REGEN"),
            ("ENDUR", "END"),
            ("MAGIC", "SV_MAGIC"),
            ("MANA", "MP"),
            ("FIRE", "SV_FIRE"),
            ("COLD", "SV_COLD"),
            ("WT", "WEIGHT"),
        }.OrderByDescending(a => a.Item1.Length).ToArray();

    /// <summary>"sv magic" / "Mana Regen" → "SV_MAGIC" / "MANA_REGEN".</summary>
    public static string NormalizeKey(string key)
    {
        string k = System.Text.RegularExpressions.Regex
            .Replace(key.Trim().ToUpperInvariant(), @"[\s-]+", "_").TrimEnd(':');
        foreach (var (from, to) in KeyAliases)
            if (from == k) return to;
        return k;
    }

    private static readonly HashSet<string> PrimaryKeys = new(StringComparer.Ordinal)
        { "AC", "STR", "STA", "AGI", "DEX", "WIS", "INT", "CHA", "HP", "MP", "END" };
    private static readonly HashSet<string> FlatKeys = new(StringComparer.Ordinal)
        { "HP_REGEN", "MANA_REGEN", "END_REGEN", "HASTE" };

    public enum StatClass { Primary, Flat, Damage, Delay, Weight, Unchanged }

    /// <summary>Which scaling rule a raw stat key follows.</summary>
    public static StatClass ClassOf(string key)
    {
        string k = NormalizeKey(key);
        if (k == "DMG") return StatClass.Damage;
        if (k == "DELAY") return StatClass.Delay;
        if (k == "WEIGHT") return StatClass.Weight;
        if (FlatKeys.Contains(k)) return StatClass.Flat;
        if (PrimaryKeys.Contains(k) || k.StartsWith("SV_", StringComparison.Ordinal))
            return StatClass.Primary;
        return StatClass.Unchanged;
    }

    public static int ScalePrimary(int baseVal, int full, int fraction = 0)
    {
        full = Math.Clamp(full, 0, MaxTier);
        if (baseVal == 0) return 0;
        if (baseVal < 0) return Math.Min(0, baseVal + full);
        if (baseVal <= 10) return baseVal + full;
        return (int)Math.Floor(baseVal + ExcelRound(baseVal * EffectiveLevel(full, fraction) / 10.0));
    }

    public static int ScaleDamage(int baseVal, int full, int fraction = 0)
    {
        if (baseVal <= 0) return baseVal;
        return baseVal + (int)Math.Floor(baseVal * EffectiveLevel(full, fraction) / 10.0);
    }

    public static int ScaleFlat(int baseVal, int full)
    {
        if (baseVal <= 0) return baseVal;
        return baseVal + Math.Clamp(full, 0, MaxTier);
    }

    public static double ScaleWeight(double baseVal, int full, int fraction = 0)
    {
        full = Math.Clamp(full, 0, MaxTier);
        if (full == 0 || baseVal <= 0.1) return baseVal;
        if (full == MaxTier) fraction = 0;
        fraction = Math.Clamp(fraction, 0, (1 << full) - 1);
        double totalProgression = (1 << full) + fraction;
        return Math.Max(0, ExcelRoundUp(baseVal * (1 - 0.09 * Math.Log2(totalProgression)), 1));
    }

    // The SV VOID grant triggers on ≥ 2 distinct fields from this set —
    // AC, HP and Mana are deliberately NOT in it (the reference excludes them).
    private static readonly HashSet<string> VoidTriggerKeys = new(StringComparer.Ordinal)
    {
        "STR", "STA", "INT", "AGI", "DEX", "CHA", "WIS",
        "SV_FIRE", "SV_COLD", "SV_POISON", "SV_MAGIC", "SV_DISEASE",
    };

    /// <summary>Whether an upgraded item with these stat/save keys gains the
    /// synthetic "SV VOID: +full" line (never when it already states SV VOID).</summary>
    public static bool SynthesizesVoid(IEnumerable<string> statAndSaveKeys, int full)
    {
        if (full <= 0) return false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in statAndSaveKeys)
        {
            string k = NormalizeKey(key);
            if (k == "SV_VOID") return false;
            if (VoidTriggerKeys.Contains(k)) seen.Add(k);
        }
        return seen.Count >= 2;
    }

    /// <summary>"+15" → 15, "-5" → -5; null for anything non-integer — a "36%"
    /// must never fall into integer scaling or an integer sum.</summary>
    public static int? StatInteger(string value)
    {
        var m = System.Text.RegularExpressions.Regex.Match(value.Trim(), @"^([+-]?\d+)$");
        return m.Success ? int.Parse(m.Groups[1].Value) : null;
    }

    /// <summary>A percent value's number ("36%" → 36), or null.</summary>
    public static int? PercentInteger(string value)
    {
        var m = System.Text.RegularExpressions.Regex.Match(value.Trim(), @"^([+-]?\d+)\s*%$");
        return m.Success ? int.Parse(m.Groups[1].Value) : null;
    }

    /// <summary>Scale one "KEY: value" stat pair's value text to a tier,
    /// keeping the source's own spelling (leading +, trailing %). Values that
    /// state no scalable number pass through verbatim.</summary>
    public static string ScaleValueText(string key, string value, int full)
    {
        var cls = ClassOf(key);
        if (cls != StatClass.Primary && cls != StatClass.Flat) return value;
        int? n = StatInteger(value) ?? PercentInteger(value);
        if (n is not { } baseVal) return value;
        int scaled = cls == StatClass.Primary
            ? ScalePrimary(baseVal, full)
            : ScaleFlat(baseVal, full);
        if (scaled == baseVal) return value;
        bool hadPlus = value.TrimStart().StartsWith('+');
        string suffix = value.TrimEnd().EndsWith('%') ? "%" : "";
        return (scaled > 0 && hadPlus ? "+" + scaled : scaled.ToString()) + suffix;
    }
}
