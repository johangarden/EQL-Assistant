using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EQLOverlay.Services;

/// <summary>
/// The focus-effect families and their tiered members, with the items that
/// carry each tier — the data behind the Inventory window's Focus effects
/// audit ("do I own the best tier of each effect, and where is it?").
/// Data: data\focus-effects.json, built from eqlwiki.com Category:Focus_Effects
/// pages plus jmoyers/everquest-companion items.json (FSL-1.1-MIT). Tier ORDER inside
/// a family is the observed decay-clause level cap (the percent is identical
/// across a family's tiers); Jedah's states no caps and rides the
/// Lesser &lt; base &lt; Greater &lt; Superior convention its three sibling
/// families all follow.
/// </summary>
public sealed class FocusEffects
{
    /// <summary>One carrier item, with the wiki's slot/class info when it has
    /// any (Companion-only items arrive name-only).</summary>
    public sealed class ItemRef
    {
        public string Name { get; set; } = "";
        public string Slot { get; set; } = "";
        public string Classes { get; set; } = "";
    }

    public sealed class Tier
    {
        public string Effect { get; set; } = "";
        // The JSON spells it "tier" — an unmapped rename here once made every
        // tier deserialize as 0 and the audit read "none owned" forever.
        [System.Text.Json.Serialization.JsonPropertyName("tier")]
        public int TierNum { get; set; }
        public string Description { get; set; } = "";
        public int? LevelCap { get; set; }
        public List<ItemRef> Items { get; set; } = new();
        /// <summary>Every carrier is a conjured "Summoned:" temporary — the
        /// tier exists but can't be hunted as permanent gear.</summary>
        public bool SummonedOnly { get; set; }
    }

    public sealed class Family
    {
        [System.Text.Json.Serialization.JsonPropertyName("family")]
        public string Name { get; set; } = "";
        /// <summary>"spell" or "song" (the bard instrument resonances).</summary>
        public string Group { get; set; } = "spell";
        /// <summary>Short what-it-does label ("cast speed", "DoT damage").</summary>
        public string Kind { get; set; } = "";
        public List<Tier> Tiers { get; set; } = new();
    }

    /// <summary>One family's audit row: the best tier among the items you
    /// hold, the item + place granting it, and the best tier you actually
    /// WEAR. BestTier is 0 when you own none. Status answers "am I wearing
    /// the best there is": 2 = wearing the top tier (green), 1 = owning
    /// something — worn lower, or best sitting in storage (orange),
    /// 0 = nothing (red). TierLanes carries WHERE each owned tier sits
    /// (null = not owned).</summary>
    /// <summary>The ladder's own spelling of a tier — "III" for spells,
    /// a plain "14" for instruments; "T3" when the tier has no name.</summary>
    public static string TierShort(Family fam, int tierNum)
    {
        var tier = fam.Tiers.FirstOrDefault(t => t.TierNum == tierNum);
        if (tier is null) return "T" + tierNum;
        return tier.Effect.StartsWith(fam.Name + " ", StringComparison.Ordinal)
            ? tier.Effect[(fam.Name.Length + 1)..]
            : tier.Effect;
    }

    /// <summary>The audit's one-line verdict, shared by the character sheet's
    /// compact list and the Inventory focus board: green "II — worn best",
    /// amber "II worn → III huntable" / "III stored", red "none owned".</summary>
    public static string VerdictText(AuditRow a)
    {
        if (a.Status == 2) return $"{TierShort(a.Family, a.WornTier)} — worn best";
        if (a.BestTier == 0) return "none owned";
        bool stored = a.BestTier > a.WornTier;
        bool huntable = a.HuntableMax > a.BestTier;
        var parts = new List<string>();
        if (stored) parts.Add($"{TierShort(a.Family, a.BestTier)} stored");
        if (huntable) parts.Add($"{TierShort(a.Family, a.HuntableMax)} huntable");
        string prefix = a.WornTier > 0 ? $"{TierShort(a.Family, a.WornTier)} worn → " : "";
        return prefix + string.Join(" · ", parts);
    }

    public sealed record AuditRow(Family Family, int BestTier, string BestEffect,
        string BestItem, string BestPlace, IReadOnlyList<string?> TierLanes, int WornTier)
    {
        public IReadOnlyList<bool> OwnedTiers => TierLanes.Select(l => l is not null).ToList();

        /// <summary>The green line: the highest tier obtainable as PERMANENT
        /// gear (summoned-only tiers can't be hunted); a family that is all
        /// summoned judges against its own ladder.</summary>
        public int HuntableMax => Family.Tiers.Where(t => !t.SummonedOnly)
            .Select(t => t.TierNum).DefaultIfEmpty(Family.Tiers.Count).Max();

        public int Status => BestTier == 0 ? 0 : WornTier >= HuntableMax ? 2 : 1;
    }

    public IReadOnlyList<Family> Families { get; }

    // normalized item name -> every (family, tier) it grants. A few items
    // carry two focus effects; a list keeps both.
    private readonly Dictionary<string, List<(Family Fam, Tier Tier)>> _byItem = new(StringComparer.Ordinal);

    private sealed class FileShape
    {
        public List<Family>? Families { get; set; }
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public FocusEffects() : this(Load()) { }

    public FocusEffects(IReadOnlyList<Family> families)
    {
        Families = families;
        foreach (var fam in families)
            foreach (var tier in fam.Tiers)
                foreach (var item in tier.Items)
                {
                    string key = ItemKey(item.Name);
                    if (!_byItem.TryGetValue(key, out var list))
                        _byItem[key] = list = new List<(Family, Tier)>();
                    list.Add((fam, tier));
                }
    }

    private static IReadOnlyList<Family> Load()
    {
        try
        {
            // A data\focus-effects.json next to the exe wins (user-tweakable);
            // otherwise the copy embedded in the assembly.
            string path = Path.Combine(AppContext.BaseDirectory, "data", "focus-effects.json");
            string json;
            if (File.Exists(path))
            {
                json = File.ReadAllText(path);
            }
            else
            {
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                string? resName = asm.GetManifestResourceNames()
                    .FirstOrDefault(n => n.EndsWith("focus-effects.json", StringComparison.OrdinalIgnoreCase));
                if (resName is null) return Array.Empty<Family>();
                using var stream = asm.GetManifestResourceStream(resName)!;
                using var reader = new StreamReader(stream);
                json = reader.ReadToEnd();
            }
            var file = JsonSerializer.Deserialize<FileShape>(json, JsonOpts);
            return file?.Families ?? new List<Family>();
        }
        catch (Exception ex)
        {
            Log.Warn("Focus effects failed to load: " + ex.Message);
            return Array.Empty<Family>();
        }
    }

    private static readonly Regex TierSuffixRx = new(@" \+\d+$", RegexOptions.Compiled);

    /// <summary>The join key for an item name: the dump's spelling folded to
    /// the wiki's — " (Exaltation)" and " +N" and the trailing "*" stripped,
    /// apostrophes and backticks REMOVED (the game says "Djarn's Amethyst
    /// Ring", the wiki page says "Djarns" — the audit missed a worn Spell
    /// Haste II over that apostrophe), lowercased. The exaltation suffix
    /// folds because in EQ Legends the exaltation IS the focus carrier.</summary>
    public static string ItemKey(string name)
    {
        string s = name.Trim();
        const string exalt = " (Exaltation)";
        if (s.EndsWith(exalt, StringComparison.Ordinal)) s = s[..^exalt.Length];
        if (s.EndsWith("*", StringComparison.Ordinal)) s = s[..^1];
        s = TierSuffixRx.Replace(s, "");
        return s.Replace("`", "").Replace("'", "").ToLowerInvariant();
    }

    /// <summary>Every focus effect a named item is known to carry (empty for
    /// items the table has never heard of).</summary>
    public IReadOnlyList<(Family Fam, Tier Tier)> EffectsOf(string itemName) =>
        _byItem.TryGetValue(ItemKey(itemName), out var hits)
            ? hits
            : Array.Empty<(Family, Tier)>();

    /// <summary>Audit the dump's rows: for every family, the best tier among
    /// the items owned anywhere (worn, bags, bank, depot, key ring), and
    /// where the granting item sits. Preference among equal tiers: worn
    /// first, then the key ring, then storage — the "and are you WEARING
    /// it" half of the question.</summary>
    public List<AuditRow> Audit(IEnumerable<InventoryStore.CarryRow> rows)
    {
        // place preference: lower sorts first (worn = active; the keyring
        // collections are owned-but-not-worn, like any other storage)
        static int PlaceRank(string lane) => lane switch
        {
            "worn" => 0,
            "activated" => 1,
            "storage" or "keyring" => 2,
            _ => 3,
        };
        // (see also TierShort/VerdictText below — the shared audit language)
        // In-game vocabulary ("keyring" is the dump's legacy word): the
        // Augmentation table is the Exaltations collection, Equipment is
        // Storage, and the hoard names itself so storage can't be misread.
        static string PlaceLabel(string lane) => lane switch
        {
            "worn" => "worn",
            "activated" => "activated items",
            "storage" => "in storage",
            "keyring" => "exaltations",
            "bags" => "in bags",
            "bank" => "in bank",
            "depot" => "in depot",
            "hoard" => "dragon hoard",
            _ => lane,
        };

        // family -> tierNum -> best-ranked (item, lane)
        var owned = new Dictionary<Family, Dictionary<int, (string Item, string Lane)>>();
        foreach (var row in rows)
        {
            // "(Exaltation)" rows COUNT: EQ Legends delivers the classic
            // focus items as exaltations — the socketed copy in your worn
            // gear IS the active focus (measured on Thorrak's 2026-08-18
            // dump: Reagent Conservation III lives in a Wrist-Slot7 socket),
            // and the key ring's Augmentation category is the collected
            // pool. ItemKey folds the suffix, and a socket row inherits its
            // host's lane, so places read right on their own.
            if (!_byItem.TryGetValue(ItemKey(row.Name), out var hits)) continue;
            foreach (var (fam, tier) in hits)
            {
                if (!owned.TryGetValue(fam, out var tiers))
                    owned[fam] = tiers = new Dictionary<int, (string, string)>();
                if (!tiers.TryGetValue(tier.TierNum, out var cur)
                    || PlaceRank(row.Lane) < PlaceRank(cur.Lane))
                    tiers[tier.TierNum] = (row.Name, row.Lane);
            }
        }

        var result = new List<AuditRow>();
        foreach (var fam in Families)
        {
            owned.TryGetValue(fam, out var tiers);
            var lanes = fam.Tiers
                .Select(t => tiers is not null && tiers.TryGetValue(t.TierNum, out var hit)
                    ? hit.Lane : null)
                .ToList();
            int best = 0, worn = 0;
            for (int i = fam.Tiers.Count - 1; i >= 0; i--)
            {
                if (best == 0 && lanes[i] is not null) best = fam.Tiers[i].TierNum;
                if (worn == 0 && lanes[i] == "worn") worn = fam.Tiers[i].TierNum;
            }
            string effect = "", item = "", place = "";
            if (best > 0 && tiers is not null)
            {
                var hit = tiers[best];
                effect = fam.Tiers.First(t => t.TierNum == best).Effect;
                item = hit.Item;
                place = PlaceLabel(hit.Lane);
            }
            result.Add(new AuditRow(fam, best, effect, item, place, lanes, worn));
        }
        return result;
    }
}
