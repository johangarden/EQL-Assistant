using System.Text.RegularExpressions;

namespace EQLOverlay.Services;

/// <summary>
/// The best-in-slot finder: every equippable item you OWN (per the
/// inventory dump — worn, bags, bank, depot, hoard), joined to the wiki
/// item table, stats scaled to the item's +N tier, kept when the chosen
/// class combo can wear it, and ranked per slot by three weighted
/// priorities (3·p1 + 2·p2 + 1·p3). Pure computation; no persistence.
/// </summary>
public static class BisFinder
{
    public static readonly string[] AllClasses =
    {
        "WAR", "CLR", "PAL", "RNG", "SHD", "DRU", "MNK", "BRD",
        "ROG", "SHM", "NEC", "WIZ", "MAG", "ENC", "BST", "BER",
    };

    /// <summary>Slots in paper-doll order; Count = how many you wear.</summary>
    public static readonly (string Key, string Label, int Count)[] Slots =
    {
        ("HEAD", "Head", 1), ("FACE", "Face", 1), ("EAR", "Ear", 2), ("NECK", "Neck", 1),
        ("SHOULDERS", "Shoulders", 1), ("ARMS", "Arms", 1), ("BACK", "Back", 1),
        ("WRIST", "Wrist", 2), ("HANDS", "Hands", 1), ("CHEST", "Chest", 1),
        ("LEGS", "Legs", 1), ("FEET", "Feet", 1), ("WAIST", "Waist", 1), ("FINGER", "Finger", 2),
        ("PRIMARY", "Primary", 1), ("SECONDARY", "Secondary", 1), ("RANGE", "Range", 1),
        ("AMMO", "Ammo", 1),
        // The two Any slots (owner, 7 Oct): whatever armor or jewelry is left once the named slots have picked.
        ("ANY", "Any", 2),
    };

    /// <summary>The Any slots take armor and jewelry — not weapons, shields, range or ammo (assumed; widen if the game allows).</summary>
    public const string AnyKey = "ANY";

    /// <summary>What a priority can be: normalized stat keys, plus two
    /// synthetics — RESISTS (every SV summed) and DMG_DLY (weapon ratio ×100).</summary>
    public static readonly (string Key, string Label)[] Priorities =
    {
        ("AC", "AC"), ("HP", "HP"), ("MP", "Mana"), ("STR", "STR"), ("STA", "STA"),
        ("AGI", "AGI"), ("DEX", "DEX"), ("WIS", "WIS"), ("INT", "INT"), ("CHA", "CHA"),
        ("SV_FIRE", "SV Fire"), ("SV_COLD", "SV Cold"), ("SV_MAGIC", "SV Magic"),
        ("SV_POISON", "SV Poison"), ("SV_DISEASE", "SV Disease"), ("RESISTS", "Resists (sum)"),
        ("HASTE", "Haste"), ("DMG_DLY", "DMG/DLY (weapons)"), ("BACKSTAB", "Backstab DMG (weapons)"),
    };

    /// <summary>Priorities that only mean something on a weapon.</summary>
    public static readonly string[] WeaponOnlyPriorities = { "DMG_DLY", "BACKSTAB" };

    /// <summary>What the three picks weigh unless the player says otherwise — 2 · 1.5 · 1
    /// (owner, 3 Oct: 3 · 2 · 1 buried the third pick). Each pick's ×N pill cycles WeightSteps.</summary>
    public static readonly double[] DefaultWeights = { 2, 1.5, 1 };
    public static readonly double[] WeightSteps = { 1, 1.5, 2, 3 };

    /// <summary>The next step round: 1 → 1.5 → 2 → 3 → 1.</summary>
    public static double NextWeight(double w)
    {
        int i = Array.FindIndex(WeightSteps, x => Math.Abs(x - w) < 0.001);
        return WeightSteps[(i + 1) % WeightSteps.Length];
    }

    public static string WeightText(double w) => w.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Lanes the finder searches — what you carry, what you stash, and the
    /// key ring's Storage (owner, 1 Oct: "anywhere we browse items, include all
    /// storage sources" — the same lanes as the slot finder).</summary>
    public static readonly string[] SearchLanes = { "worn", "bags", "bank", "depot", "hoard", "storage" };

    private static readonly Regex TierRx = new(@" \+(\d+)$", RegexOptions.Compiled);

    /// <summary>The +N tier stated by a dump name (0 when bare).</summary>
    public static int TierOf(string name) =>
        TierRx.Match(name.Trim()) is { Success: true } m ? int.Parse(m.Groups[1].Value) : 0;

    /// <summary>Can this combo wear it? The wiki spells classes as "ALL",
    /// "NONE", "ALL except NEC WIZ MAG ENC" or an explicit list. Owner's
    /// default rule: ANY class in the combo being allowed is enough. An
    /// empty field (the wiki didn't say) is allowed but flagged by caller.</summary>
    /// <summary>The wiki's class field as a set of the 16 codes: "" / ALL = everyone,
    /// NONE = nobody, "ALL except X Y" = everyone but those, else the codes listed.</summary>
    public static HashSet<string> ClassSet(string classesField)
    {
        string f = (classesField ?? "").Trim();
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (f.Equals("NONE", StringComparison.OrdinalIgnoreCase)) return set;
        if (f.Length == 0 || f.Equals("ALL", StringComparison.OrdinalIgnoreCase)) { set.UnionWith(AllClasses); return set; }
        const string except = "ALL except ";
        if (f.StartsWith(except, StringComparison.OrdinalIgnoreCase))
        {
            var banned = f[except.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
            set.UnionWith(AllClasses.Where(c => !banned.Contains(c)));
            return set;
        }
        set.UnionWith(f.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return set;
    }

    public static bool ClassAllowed(string classesField, IReadOnlyCollection<string> combo)
    {
        string f = (classesField ?? "").Trim();
        if (f.Length == 0 || f.Equals("ALL", StringComparison.OrdinalIgnoreCase)) return true;
        if (f.Equals("NONE", StringComparison.OrdinalIgnoreCase)) return false;
        if (combo.Count == 0) return true;
        const string except = "ALL except ";
        if (f.StartsWith(except, StringComparison.OrdinalIgnoreCase))
        {
            var banned = f[except.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            return combo.Any(c => !banned.Contains(c));
        }
        var allowed = f.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return combo.Any(allowed.Contains);
    }

    /// <summary>Every integer stat the item grants at its tier, by
    /// normalized key — AC included, saves included, the synthetics added.</summary>
    public static Dictionary<string, int> ScaledStats(ItemStats.Record rec, int tier)
    {
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        if (rec.Ac is { } ac && ac != 0) d["AC"] = ItemUpgrade.ScalePrimary(ac, tier);
        foreach (var p in rec.Stats.Concat(rec.Saves))
        {
            if (p.Length < 2 || ItemUpgrade.StatInteger(p[1]) is not { } n) continue;
            string key = ItemUpgrade.NormalizeKey(p[0]);
            int scaled = ItemUpgrade.ClassOf(p[0]) switch
            {
                ItemUpgrade.StatClass.Primary => ItemUpgrade.ScalePrimary(n, tier),
                ItemUpgrade.StatClass.Flat => ItemUpgrade.ScaleFlat(n, tier),
                _ => n,
            };
            d[key] = d.GetValueOrDefault(key) + scaled;
        }
        int resists = d.Where(kv => kv.Key.StartsWith("SV_", StringComparison.Ordinal)).Sum(kv => kv.Value);
        if (resists != 0) d["RESISTS"] = resists;
        if (rec.Dmg is { } dmg && rec.Delay is { } dly && dmg > 0 && dly > 0)
        {
            d["DMG"] = ItemUpgrade.ScaleDamage(dmg, tier);
            d["DELAY"] = dly;
            d["DMG_DLY"] = (int)Math.Round(100.0 * d["DMG"] / dly);
        }
        // The wiki's own backstab number (a handful of piercers carry one),
        // tier-scaled like damage — the rogue's question.
        if (rec.Backstab is { } bs && bs > 0) d["BACKSTAB"] = ItemUpgrade.ScaleDamage(bs, tier);
        return d;
    }

    /// <summary>What a pool point is worth in stat points (owner, 28 Sep: "HP /
    /// mana / end counting as 1 point equal to main stats makes it uneven").
    /// HP per STA from eqlwiki's Game Mechanics tables (level 50 and 60, per
    /// class; a multiclass takes its best HP class), mana per INT/WIS from the
    /// Statistics page (~11.3 at level 60 under 200). Both scale with level:
    /// linear to 50, then 50 → 60 between the two tables. Endurance has no
    /// published rate — it keeps the old guess, a fifth of a point.</summary>
    public sealed record PoolRates(double HpPerSta, double ManaPerPoint, string ManaStats, int Level, string HpClass)
    {
        /// <summary>A pool stat as stat points; other stats unchanged.</summary>
        public double Points(string key, int v) => key switch
        {
            "HP" => HpPerSta > 0 ? v / HpPerSta : v * 0.2,
            "MP" => ManaPerPoint > 0 ? v / ManaPerPoint : 0, // no mana class: mana buys nothing
            "END" => v * 0.2,
            _ => v,
        };
    }

    // (level 50, level 60) HP per STA — eqlwiki Game Mechanics#Hitpoint Calculation.
    // BST rides with RNG and BER with WAR: the tables don't list them (assumed).
    private static readonly Dictionary<string, (double L50, double L60)> HpPerSta = new(StringComparer.OrdinalIgnoreCase)
    {
        ["WAR"] = (4.5, 6.0), ["BER"] = (4.5, 6.0),
        ["SHD"] = (3.8, 5.2), ["PAL"] = (3.8, 5.2),
        ["RNG"] = (3.3, 4.2), ["BST"] = (3.3, 4.2),
        ["BRD"] = (3.0, 4.0), ["MNK"] = (3.0, 4.0), ["ROG"] = (3.0, 4.0),
        ["CLR"] = (2.5, 3.0), ["DRU"] = (2.5, 3.0), ["SHM"] = (2.5, 3.0),
        ["ENC"] = (2.0, 2.4), ["MAG"] = (2.0, 2.4), ["NEC"] = (2.0, 2.4), ["WIZ"] = (2.0, 2.4),
    };
    private static readonly HashSet<string> IntCasters = new(StringComparer.OrdinalIgnoreCase) { "NEC", "MAG", "ENC", "WIZ", "SHD", "BRD" };
    private static readonly HashSet<string> WisCasters = new(StringComparer.OrdinalIgnoreCase) { "CLR", "PAL", "DRU", "SHM", "RNG", "BST" };
    private const double ManaPerPointAt60 = 11.3;

    private static double AtLevel((double L50, double L60) r, int level) =>
        level <= 50 ? r.L50 * level / 50.0 : r.L50 + (r.L60 - r.L50) * Math.Min(10, level - 50) / 10.0;

    /// <summary>The rates for a combo at a level (0 = unknown → level 50; no combo → a middle class).</summary>
    public static PoolRates RatesFor(IReadOnlyCollection<string> combo, int level)
    {
        int lv = level > 0 ? Math.Min(level, 60) : 50;
        string hpClass = "";
        double hp = 0;
        foreach (var c in combo)
            if (HpPerSta.TryGetValue(c, out var r) && AtLevel(r, lv) > hp) { hp = AtLevel(r, lv); hpClass = c.ToUpperInvariant(); }
        if (hp <= 0) { hp = AtLevel((3.0, 4.0), lv); hpClass = ""; }
        bool intc = combo.Count == 0 || combo.Any(IntCasters.Contains), wisc = combo.Count == 0 || combo.Any(WisCasters.Contains);
        string manaStats = intc && wisc ? "INT/WIS" : intc ? "INT" : wisc ? "WIS" : "";
        double mana = manaStats.Length > 0 ? ManaPerPointAt60 * lv / 60.0 : 0;
        return new PoolRates(Math.Round(hp, 2), Math.Round(mana, 2), manaStats, lv, hpClass);
    }

    /// <summary>3·p1 + 2·p2 + 1·p3, plus (owner request, 4 Sep) a TAIL: every
    /// other integer stat at tailWeight (0 = off), so a well-rounded "+7 of
    /// everything" piece isn't scored as nothing. Pools (HP/Mana/End) count
    /// at a fifth — 5 HP ≈ 1 stat point; weapon numbers and the Resists sum
    /// never ride the tail (they'd double-count).</summary>
    /// <param name="rates">Pools as stat points (28 Sep); null = the old raw scoring.</param>
    public static double Score(IReadOnlyDictionary<string, int> stats, IReadOnlyList<string> prio,
        double tailWeight = 0, PoolRates? rates = null, IReadOnlyList<double>? weights = null)
    {
        var ws = weights ?? DefaultWeights;
        double s = 0;
        for (int i = 0; i < prio.Count && i < ws.Count; i++)
            if (prio[i].Length > 0)
                s += ws[i] * (rates is null ? stats.GetValueOrDefault(prio[i]) : rates.Points(prio[i], stats.GetValueOrDefault(prio[i])));
        if (tailWeight <= 0) return s;
        bool resistsPicked = prio.Contains("RESISTS");
        foreach (var (key, v) in stats)
        {
            if (v == 0 || prio.Contains(key)) continue;
            if (key is "DMG" or "DELAY" or "DMG_DLY" or "BACKSTAB" or "RESISTS") continue;
            if (resistsPicked && key.StartsWith("SV_", StringComparison.Ordinal)) continue;
            s += tailWeight * (rates is null ? v * (key is "HP" or "MP" or "END" ? 0.2 : 1) : rates.Points(key, v));
        }
        return s;
    }

    /// <summary>ScoreByTier[t] = what this item would score at +t (0..MaxTier) under the same
    /// priorities — the "would be BiS if upgraded" question (owner, 5 Oct).</summary>
    public sealed record Candidate(string Name, int Tier, string Location, string Lane,
        bool Worn, bool Allowed, bool ClassesUnknown, bool TwoHanded, int Copies,
        double Score, IReadOnlyDictionary<string, int> Stats, ItemStats.Record Rec, IReadOnlyList<double>? ScoreByTier = null)
    {
        public string BaseName => TierRx.Replace(Name, "");
    }

    /// <summary>An item that isn't a pick today but would be at <see cref="Tier"/> — the lowest
    /// tier that beats the slot's weakest pick — scoring <see cref="Score"/> there.</summary>
    public sealed record Projection(Candidate Item, int Tier, double Score)
    {
        /// <summary>What the climb costs in item XP (eqlwiki: 2^to − 2^from) — the fair order for "cheapest first".</summary>
        public int Xp => ItemUpgrade.XpBetween(Item.Tier, Tier);
        public string Climb => ItemUpgrade.ClimbText(Item.Tier, Tier);
        public string MoteRoute => ItemUpgrade.RouteMotes(Item.Tier, Tier);
        public string FragmentRoute => ItemUpgrade.RouteFragments(Item.Tier, Tier);
        public string CopyRoute => ItemUpgrade.RouteCopies(Item.Tier, Tier);
        public string VoidRoute => ItemUpgrade.RouteVoid(Item.Tier, Tier);
    }

    public sealed record SlotResult(string Key, string Label, int Count,
        List<Candidate> Ranked, List<Candidate> Foreign)
    {
        /// <summary>The Count best allowed items — the picks.</summary>
        public IEnumerable<Candidate> Picks => Ranked.Take(Count);

        /// <summary>A pick that isn't on you, outscoring what is (or filling
        /// an empty slot) = an upgrade sitting in storage.</summary>
        public IEnumerable<Candidate> Upgrades
        {
            get
            {
                var wornScores = Ranked.Where(c => c.Worn).Select(c => c.Score)
                    .OrderByDescending(s => s).ToList();
                int wornCount = wornScores.Count;
                foreach (var p in Picks)
                {
                    if (p.Worn) continue;
                    // It displaces the weakest worn item, or fills a vacancy.
                    if (wornCount < Count || p.Score > wornScores[^1]) yield return p;
                }
            }
        }

        /// <summary>Owned items that would BEAT the weakest pick at a higher tier: a +0 Sky piece
        /// that overtakes a +5 from a low zone at +4 (owner, 5 Oct). Nothing when the slot has a
        /// vacancy (everything ranked is a pick already) or when even +10 wouldn't do it.</summary>
        public IEnumerable<Projection> Projected
        {
            get
            {
                if (Ranked.Count <= Count) yield break;
                double bar = Picks.Min(c => c.Score);
                foreach (var c in Ranked.Skip(Count))
                {
                    if (c.ScoreByTier is null || c.Tier >= ItemUpgrade.MaxTier) continue;
                    for (int t = c.Tier + 1; t <= ItemUpgrade.MaxTier && t < c.ScoreByTier.Count; t++)
                        if (c.ScoreByTier[t] > bar) { yield return new Projection(c, t, c.ScoreByTier[t]); break; }
                }
            }
        }
    }

    public sealed record Result(List<SlotResult> Slots, List<string> Unknown, int Considered);

    // ---- the two views: armor, and weapons by fighting style ------------------

    public enum WeaponStyle { DualWield, ShieldAndOne, TwoHanded }

    public static readonly string[] WeaponSlotKeys = { "PRIMARY", "SECONDARY", "RANGE", "AMMO" };

    /// <summary>A weapon is anything with damage; an off-hand is a
    /// SECONDARY-only item without it (shields, orbs, tomes).</summary>
    public static bool IsWeapon(Candidate c) => c.Stats.ContainsKey("DMG");
    public static bool IsOffhand(Candidate c) =>
        !IsWeapon(c) && c.Rec.Slot.Trim().Equals("SECONDARY", StringComparison.OrdinalIgnoreCase);

    /// <summary>The armor question: every non-weapon slot. Range lives in the
    /// weapons view (owner ruling, 2 Sep) with its own DPS/stat toggle.</summary>
    public static Result ArmorView(Result r) =>
        r with { Slots = r.Slots.Where(s => !WeaponSlotKeys.Contains(s.Key)).ToList() };

    /// <summary>What the range slot is FOR: a bow build ranks bows/thrown,
    /// a stat build ranks brooches and idols.</summary>
    public enum RangeMode { Dps, Stat }

    /// <summary>Primary/Secondary filtered by fighting style; Range by its
    /// mode (DPS = bows/thrown, stat = everything else) and Ammo always ride along.</summary>
    public static bool HasBackstab(Candidate c) => c.Stats.GetValueOrDefault("BACKSTAB") > 0;

    public static Result WeaponView(Result r, WeaponStyle style, RangeMode range = RangeMode.Dps,
        bool backstabOnly = false)
    {
        var prim = r.Slots.First(s => s.Key == "PRIMARY");
        var sec = r.Slots.First(s => s.Key == "SECONDARY");
        List<Candidate> p, s;
        switch (style)
        {
            case WeaponStyle.TwoHanded:
                p = prim.Ranked.Where(c => IsWeapon(c) && c.TwoHanded).ToList();
                s = new List<Candidate>();
                break;
            case WeaponStyle.ShieldAndOne:
                p = prim.Ranked.Where(c => IsWeapon(c) && !c.TwoHanded).ToList();
                s = sec.Ranked.Where(IsOffhand).ToList();
                break;
            default: // dual wield — the same physical weapon can't fill both hands
                p = prim.Ranked.Where(c => IsWeapon(c) && !c.TwoHanded).ToList();
                var main = p.FirstOrDefault();
                // Identity = name + where it sits (the worn flag differs per
                // slot: a blade worn in Primary is Worn there, not under Secondary).
                s = sec.Ranked.Where(c => IsWeapon(c) && !c.TwoHanded
                                          && (main is null || c.Copies >= 2
                                              || !(c.Name == main.Name && c.Location == main.Location)))
                    .ToList();
                break;
        }
        // Backstab lives in the main hand: the filter narrows Primary only.
        if (backstabOnly) p = p.Where(HasBackstab).ToList();
        var slots = new List<SlotResult> { prim with { Ranked = p } };
        if (style != WeaponStyle.TwoHanded) slots.Add(sec with { Ranked = s });
        var rangeSlot = r.Slots.First(x => x.Key == "RANGE");
        slots.Add(range == RangeMode.Dps
            ? rangeSlot with { Label = "Range (DPS)", Ranked = rangeSlot.Ranked.Where(IsWeapon).ToList() }
            : rangeSlot with { Label = "Range (stat)", Ranked = rangeSlot.Ranked.Where(c => !IsWeapon(c)).ToList() });
        slots.AddRange(r.Slots.Where(x => x.Key == "AMMO"));
        return r with { Slots = slots };
    }

    /// <summary>Worn dump locations → slot key ("Fingers" → FINGER, "Wrist 2" → WRIST).</summary>
    private static string WornSlotKey(string location)
    {
        string b = InventoryStore.SplitBase(location).Trim();
        b = Regex.Replace(b, @"\s*\d+$", "");
        return b.ToUpperInvariant() switch
        {
            "FINGERS" => "FINGER",
            "EARS" => "EAR",
            "WRISTS" => "WRIST",
            "ANY SLOT" => AnyKey,
            var x => x,
        };
    }

    /// <summary>The board for one combo + priority set over the dump's rows.</summary>
    public static Result Build(IEnumerable<InventoryStore.CarryRow> rows, ItemStats stats,
        IReadOnlyCollection<string> combo, IReadOnlyList<string> prio,
        IReadOnlyCollection<string>? lanes = null, double tailWeight = 0, PoolRates? rates = null, IReadOnlyList<double>? weights = null)
    {
        var laneSet = new HashSet<string>(lanes ?? SearchLanes, StringComparer.Ordinal);
        var unknown = new List<string>();
        int considered = 0;
        // (slot key) → candidates; a physical copy per row, folded by name+tier.
        var bySlot = Slots.Where(s => s.Key != AnyKey).ToDictionary(s => s.Key, _ => new Dictionary<string, Candidate>(StringComparer.Ordinal));
        var anyPool = new List<Candidate>(); // one entry per physical armor / jewelry row — the Any slots' field

        int storageIdx = 0; // the key ring's Storage list has no slots — its place in the list stands in
        foreach (var r in rows.OrderBy(r => r.Line))
        {
            if (r.Lane == "storage") storageIdx++;
            if (!laneSet.Contains(r.Lane)) continue;
            if (r.IsContainer || r.Name.EndsWith("(Exaltation)", StringComparison.Ordinal)) continue;
            if (r.Name.Equals("Empty", StringComparison.OrdinalIgnoreCase)) continue;
            var rec = stats.Lookup(r.Name);
            if (rec is null)
            {
                if (!unknown.Contains(r.Name)) unknown.Add(r.Name);
                continue;
            }
            if (stats.IsContainer(r.Name)) continue;
            var slotKeys = rec.Slot.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.ToUpperInvariant()).Where(bySlot.ContainsKey).ToList();
            if (slotKeys.Count == 0) continue; // not wearable
            considered++;

            int tier = TierOf(r.Name);
            var scaled = ScaledStats(rec, tier);
            bool allowed = ClassAllowed(rec.Classes, combo);
            bool worn = r.Lane == "worn";
            string wornKey = worn ? WornSlotKey(r.Location) : "";
            bool twoHanded = rec.Skill.StartsWith("2H", StringComparison.OrdinalIgnoreCase);
            double score = Score(scaled, prio, tailWeight, rates, weights);
            var byTier = new double[ItemUpgrade.MaxTier + 1];
            for (int t = 0; t <= ItemUpgrade.MaxTier; t++) byTier[t] = t == tier ? score : Score(ScaledStats(rec, t), prio, tailWeight, rates, weights);
            string place = r.Lane == "storage" ? $"#{storageIdx}" : r.Location;
            // Armor and jewelry may sit in an Any slot: every such row is a candidate there, worn when it IS there.
            if (!slotKeys.Any(k => WeaponSlotKeys.Contains(k)))
                anyPool.Add(new Candidate(r.Name, tier, place, r.Lane, wornKey == AnyKey, allowed,
                    string.IsNullOrWhiteSpace(rec.Classes), twoHanded, Math.Max(1, r.Count), score, scaled, rec, byTier));

            foreach (var key in slotKeys)
            {
                // A worn item only claims the slot it's IN (a 1H weapon worn
                // in Secondary shouldn't read as worn under Primary too).
                bool wornHere = worn && (wornKey == key
                    || (wornKey == "" && slotKeys.Count == 1));
                string fold = FocusEffects.ItemKey(r.Name) + "|" + tier + "|" + (wornHere ? "w" : "s");
                var dict = bySlot[key];
                if (dict.TryGetValue(fold, out var have))
                {
                    dict[fold] = have with { Copies = have.Copies + Math.Max(1, r.Count) };
                    continue;
                }
                dict[fold] = new Candidate(r.Name, tier, r.Lane == "storage" ? $"#{storageIdx}" : r.Location, r.Lane, wornHere, allowed,
                    string.IsNullOrWhiteSpace(rec.Classes), twoHanded, Math.Max(1, r.Count),
                    score, scaled, rec, byTier);
            }
        }

        var slots = new List<SlotResult>();
        foreach (var (key, label, count) in Slots)
        {
            if (key == AnyKey) continue; // built from the leftovers below
            var all = bySlot[key].Values.ToList();
            var ranked = all.Where(c => c.Allowed)
                .OrderByDescending(c => c.Score)
                .ThenByDescending(c => c.Stats.GetValueOrDefault("AC"))
                .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var foreign = all.Where(c => !c.Allowed)
                .OrderByDescending(c => c.Score).ToList();
            slots.Add(new SlotResult(key, label, count, ranked, foreign));
        }
        // The Any slots: the best allowed armor / jewelry NOT taken by a named slot's picks (a second copy
        // stays available). An item worn in Any that its own slot wants moves there; Any shows what's left.
        var used = new HashSet<(string, string)>();
        foreach (var sl in slots)
            foreach (var pk in sl.Picks) used.Add((pk.Name, pk.Location));
        var (anyKey, anyLabel, anyCount) = Slots.First(x => x.Key == AnyKey);
        var anyRanked = anyPool.Where(c => c.Allowed && !used.Contains((c.Name, c.Location)))
            .OrderByDescending(c => c.Score).ThenByDescending(c => c.Stats.GetValueOrDefault("AC")).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var anyForeign = anyPool.Where(c => !c.Allowed).OrderByDescending(c => c.Score).ToList();
        slots.Add(new SlotResult(anyKey, anyLabel, anyCount, anyRanked, anyForeign));
        return new Result(slots, unknown, considered);
    }
}
