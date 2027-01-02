namespace EQLOverlay.Services;

/// <summary>What a class quest lets you gather BEFORE you talk to anyone (31 Dec, mock agreed —
/// owner: "a prefarm section for each of the epic quests and the trial quests and a button to check
/// for what i already have"). Read off the quest's own steps, nothing typed:
/// an item is PREFARM when a step takes it from the world — a kill's or a loot step's drop, or what a
/// buy / forage / ground / pickpocket step gets — and a later hand-in or combine consumes it; and so
/// is a consumed item NO step yields (Bone Fragments, a Forging Hammer: "bring"). What an NPC hands
/// you, what a combine makes and the reward itself are not. An item whose consuming steps are all
/// done is spent and leaves the list. The check is against the inventory dump's rows: HAVE (with the
/// place), n of N, or COVERED — you hold what the item was for (the Decrepit Sheath its three pieces
/// went into), followed through the chain. The data cannot tell a mob that only spawns after a
/// hand-in from one that is always up; such a drop is listed like any other.</summary>
public static class QuestPrefarm
{
    /// <summary>How: kill · loot · buy · forage · ground · pickpocket · make · quest · bring.</summary>
    /// <param name="Later">Not "" = the drop of a mob the quest itself calls (the step's Spawned):
    /// listed, never counted — it cannot be gathered ahead.</param>
    public sealed record Item(string Name, int Need, string How, string From, string Zone, string Detail,
        string Part, bool Optional, bool Looted, string Later = "", DateTime? LootedAt = null);

    public sealed record Row(Item Item, int Have, string Where, string CoveredBy)
    {
        public bool InHand => Have >= Item.Need || CoveredBy.Length > 0;
    }

    private static readonly HashSet<string> WorldKinds = new(StringComparer.OrdinalIgnoreCase) { "buy", "forage", "ground", "pickpocket", "loot" };

    private static IEnumerable<QuestLines.Need> Consumed(QuestLines.Step s) => s.Handin.Concat(s.Bring);
    private static IEnumerable<string> Products(QuestLines.Step s) => s.Make.Concat(s.Get);

    /// <param name="when">When the log (or a tick) marked a step — a LOOTED row says the day, so it can be
    /// held against the dump's own (owner, 31 Dec: "i could have deleted it").</param>
    public static List<Item> Items(QuestLines.Quest q, Func<QuestLines.Step, bool> done, Func<QuestLines.Step, DateTime?>? when = null)
    {
        var consumers = new Dictionary<string, List<(QuestLines.Step Step, int Count)>>(StringComparer.Ordinal);
        var yielded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in q.Steps)
        {
            foreach (var n in Consumed(s))
            {
                string k = QuestLines.Key(n.Name);
                if (!consumers.TryGetValue(k, out var l)) consumers[k] = l = new();
                l.Add((s, Math.Max(1, n.Count) * Math.Max(1, s.Times)));
            }
            foreach (var p in s.Loot.Concat(Products(s))) yielded.Add(QuestLines.Key(p));
        }

        var items = new List<Item>();
        var at = new Dictionary<string, int>(StringComparer.Ordinal);
        Item? Make(string name, string how, string from, string zone, string detail, bool looted, string later = "")
        {
            if (!consumers.TryGetValue(QuestLines.Key(name), out var uses)) return null;   // nothing in the quest asks for it
            var open = uses.Where(u => !done(u.Step)).ToList();
            if (open.Count == 0) return null;                                              // spent
            // One hand-in of three heads where a footman gives the first: two to farm. A copy an NPC
            // hands over or a combine makes is not the world's. Several steps that each EAT one (three
            // pike heads) are a count the guide gives (Supply), never more than the open steps take.
            string key = QuestLines.Key(name);
            int given = q.Steps.Count(s => !WorldKinds.Contains(s.Kind) && Products(s).Any(p => QuestLines.Key(p) == key));
            int count = Sup(key)?.Count ?? 0;
            int need = count > 0 ? Math.Min(count, open.Sum(u => u.Count)) : Math.Max(1, open.Max(u => u.Count) - given);
            return new Item(name, need, how, from, zone, detail, open[0].Step.Part, open.All(u => u.Step.Optional), looted, later);
        }
        QuestLines.Source? Sup(string key) => q.Supply.FirstOrDefault(kv => QuestLines.Key(kv.Key) == key).Value;

        foreach (var s in q.Steps)
        {
            bool world = WorldKinds.Contains(s.Kind);
            var names = world ? s.Loot.Concat(s.Get) : s.Loot;
            foreach (string name in names)
            {
                string k = QuestLines.Key(name);
                string how = world && !s.KillNames.Any() ? s.Kind.ToLowerInvariant() : s.KillNames.Any() ? "kill" : "loot";
                if (at.TryGetValue(k, out int first))
                {
                    // A second step with the same drop (the six Illegible Scrolls come from four mobs):
                    // the row names them all, under the first one's zone.
                    if (how == "kill" && items[first].How == "kill")
                    {
                        string more = (s.KillAny.Count > 0 ? JoinOr(s.KillAny) : string.Join(", ", s.Kill)) + (s.Zone.Length > 0 ? " (" + s.Zone + ")" : "");
                        if (!items[first].From.Contains(more, StringComparison.OrdinalIgnoreCase)) items[first] = items[first] with { From = items[first].From + " · " + more };
                    }
                    continue;
                }
                string from = how switch
                {
                    "kill" => "drops from " + (s.KillAny.Count > 0 ? JoinOr(s.KillAny) : string.Join(", ", s.Kill)),
                    "loot" => s.Npc.Length > 0 ? "loot from " + s.Npc : "loot",
                    "buy" => "buy",
                    "forage" => "forage",
                    "ground" => "pick up",
                    _ => s.Npc.Length > 0 ? "pickpocket from " + s.Npc : "pickpocket",
                };
                // "The Hole, the city bank" = a zone and where in it; a buy step's "zone" is a remark.
                string zone = s.Zone, detail = "";
                int comma = zone.IndexOf(',');
                if (how == "buy") { detail = zone; zone = ""; }
                else if (comma > 0) { detail = zone[(comma + 1)..].Trim(); zone = zone[..comma].Trim(); }
                string later = s.Spawned;
                if (Sup(k) is { From.Length: > 0 } placed)      // one forage step, four zones: the guide places each
                {
                    how = placed.How; from = placed.From; zone = placed.Zone; detail = "";
                    if (placed.Later.Length > 0) later = placed.Later;
                }
                var item = Make(name, how, from, zone, detail, done(s), later);
                if (item is null) continue;
                if (item.Looted && when is not null) item = item with { LootedAt = when(s) };
                at[k] = items.Count;
                items.Add(item);
            }
        }
        // Consumed, and no step of the quest yields it: yours to bring.
        foreach (var s in q.Steps)
            foreach (var n in Consumed(s))
            {
                string k = QuestLines.Key(n.Name);
                if (yielded.Contains(k) || at.ContainsKey(k)) continue;
                var sup = Sup(k);
                string zone = sup?.Zone ?? "", detail = "";
                int comma = zone.IndexOf(',');
                if (comma > 0) { detail = zone[(comma + 1)..].Trim(); zone = zone[..comma].Trim(); }
                var item = sup is null || sup.From.Length == 0
                    ? Make(n.Name, "bring", "bring it — the quest names no source", "", "", false)
                    : Make(n.Name, sup.How, sup.From, zone, detail, false, sup.Later);
                if (item is null) continue;
                at[k] = items.Count;
                items.Add(item);
            }
        return items;
    }

    /// <summary>The items against the dump's rows. Socketed "(Exaltation)" copies are not items.</summary>
    /// <summary>The loot history's word on items no step has vouched for: an item the log saw you keep is
    /// LOOTED with that day, whether or not its kill or loot step is marked (an unstarted quest marks none).</summary>
    public static List<Item> WithLedger(IEnumerable<Item> items, Func<string, DateTime?> lastLooted) =>
        items.Select(i => i.LootedAt is null && lastLooted(i.Name) is { } at ? i with { Looted = true, LootedAt = at } : i).ToList();

    /// <summary>How a row's place starts when the copy is known from the log alone.</summary>
    public const string LootedPrefix = "looted ";

    public static List<Row> Check(QuestLines.Quest q, IReadOnlyList<Item> items, IEnumerable<InventoryStore.CarryRow> rows,
        Func<QuestLines.Step, bool> done, IReadOnlyDictionary<string, (int N, DateTime At)>? since = null)
    {
        var have = new Dictionary<string, (int N, string Where)>(StringComparer.Ordinal);
        foreach (var r in rows)
        {
            if (InventoryStore.IsExaltation(r.Name)) continue;
            string k = QuestLines.Key(r.Name);
            have[k] = have.TryGetValue(k, out var h) ? (h.N + r.Count, h.Where) : (r.Count, r.Location);
        }
        // The dump is a snapshot: what the log saw looted since counts as held, what it saw destroyed
        // or handed in since does not. A copy the dump never saw says when it was looted.
        if (since is not null)
            foreach (var (k, m) in since)
            {
                var cur = have.GetValueOrDefault(k);
                int n = Math.Max(0, cur.N + m.N);
                if (n == 0) { have.Remove(k); continue; }
                have[k] = (n, cur.N > 0 ? cur.Where : LootedPrefix + m.At.ToString("d MMM, HH:mm", System.Globalization.CultureInfo.InvariantCulture));
            }

        string Covered(string key, HashSet<string> seen)
        {
            if (!seen.Add(key)) return "";
            foreach (var s in q.Steps)
            {
                if (!Consumed(s).Any(n => QuestLines.Key(n.Name) == key)) continue;
                foreach (string p in Products(s))
                {
                    string pk = QuestLines.Key(p);
                    if (pk == key) continue;
                    if (have.ContainsKey(pk)) return p;
                    string further = Covered(pk, seen);
                    if (further.Length > 0) return further;
                }
            }
            return "";
        }

        var result = new List<Row>();
        foreach (var it in items)
        {
            string k = QuestLines.Key(it.Name);
            var h = have.GetValueOrDefault(k);
            result.Add(new Row(it, h.N, h.Where ?? "", h.N >= it.Need ? "" : Covered(k, new HashSet<string>(StringComparer.Ordinal))));
        }
        return result;
    }

    /// <summary>The steps you have gathered AHEAD (owner, 2 Jan: "the progress tracker says to farm pages but those
    /// are already farmed"): an undone kill / loot / buy / forage step whose every drop is in hand by the
    /// prefarm check. Never a hand-in or a combine, never a mob the quest itself calls. Such a step is not
    /// DONE — the log has not proven it — but it is not what comes next either.</summary>
    /// <summary>What a world step puts in your bags: its drops, and what a buy / forage / ground step gets.</summary>
    public static List<string> Yields(QuestLines.Step s) => (WorldKinds.Contains(s.Kind) ? s.Loot.Concat(s.Get) : s.Loot).ToList();

    public static HashSet<QuestLines.Step> Gathered(QuestLines.Quest q, IEnumerable<Row> rows, Func<QuestLines.Step, bool> done)
    {
        var inHand = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var r in rows) inHand[QuestLines.Key(r.Item.Name)] = r.InHand;
        var result = new HashSet<QuestLines.Step>();
        foreach (var s in q.Steps)
        {
            if (done(s) || s.Spawned.Length > 0 || Consumed(s).Any()) continue;
            var names = (WorldKinds.Contains(s.Kind) ? s.Loot.Concat(s.Get) : s.Loot).Select(QuestLines.Key).ToList();
            if (names.Count > 0 && names.All(k => inHand.TryGetValue(k, out bool have) && have)) result.Add(s);
        }
        return result;
    }

    /// <summary>A quest item lying around that no open step wants any more (31 Dec — owner: "we have a
    /// duplicate / left over feature for the sky quests, let's have that for epics / trials as well").
    /// Held = the dump's copies outside what you wear; Wanted = what the open steps of every quest
    /// still consume.</summary>
    public sealed record Leftover(string Item, int Spare, int Held, int Wanted, string Quest, string Why,
        List<InventoryStore.CarryRow> Rows);

    /// <summary>The pack's quest items the dump holds beyond what any open step still asks for.
    /// Only items a quest step YIELDS and a step CONSUMES count: a reward is yours to keep, and a
    /// Forging Hammer or a Bone Fragment is no quest item. A finished quest wants nothing; an open
    /// quest wants everything its undone steps consume — its optional steps too, and whether or not
    /// it is your class (the careful reading: nothing is called spare that a quest could still take).
    /// Wanted is counted over EVERY quest the engine knows, so an item two packs share is not spare
    /// while either wants it. Worn copies are in use and never counted.</summary>
    public static List<Leftover> Leftovers(IReadOnlyList<QuestLines.Quest> all, IReadOnlyList<QuestLines.Quest> pack,
        Func<QuestLines.Quest, QuestLines.Step, bool> done, Func<QuestLines.Quest, bool> complete,
        IEnumerable<InventoryStore.CarryRow> rows, IReadOnlyDictionary<string, int>? gone = null,
        IReadOnlyDictionary<string, int>? gained = null)
    {
        var wanted = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var q in all)
        {
            if (complete(q)) continue;
            foreach (var s in q.Steps)
                if (!done(q, s))
                    foreach (var n in Consumed(s))
                    {
                        string k = QuestLines.Key(n.Name);
                        wanted[k] = wanted.GetValueOrDefault(k) + Math.Max(1, n.Count) * Math.Max(1, s.Times);
                    }
        }
        var held = new Dictionary<string, List<InventoryStore.CarryRow>>(StringComparer.Ordinal);
        foreach (var r in rows)
        {
            if (InventoryStore.IsExaltation(r.Name) || r.Lane == "worn") continue;
            string k = QuestLines.Key(r.Name);
            if (!held.TryGetValue(k, out var l)) held[k] = l = new();
            l.Add(r);
        }

        var result = new List<Leftover>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var q in pack)
        {
            var consumed = new HashSet<string>(q.Steps.SelectMany(Consumed).Select(n => QuestLines.Key(n.Name)), StringComparer.Ordinal);
            foreach (var s in q.Steps)
                foreach (string name in s.Loot.Concat(Products(s)))
                {
                    string k = QuestLines.Key(name);
                    if (!consumed.Contains(k) || !seen.Add(k)) continue;
                    // The dump is a snapshot: what the log saw looted since is there as well, what it saw
                    // destroyed or handed in since is no longer there.
                    int fresh = gained is not null && gained.TryGetValue(k, out int gn) ? gn : 0;
                    if (!held.TryGetValue(k, out var at)) { if (fresh == 0) continue; at = new(); }
                    if (fresh > 0) at = at.Append(new InventoryStore.CarryRow(name, "", "looted since the dump", fresh, "loot", 0)).ToList();
                    int lost = gone is not null && gone.TryGetValue(k, out int g) ? g : 0;
                    int have = Math.Max(0, at.Sum(r => Math.Max(1, r.Count)) - lost), want = wanted.GetValueOrDefault(k);
                    if (have <= want) continue;
                    string why = want > 0 ? $"you hold {have}, the open steps still want {want}"
                        : complete(q) ? "the quest is done"
                        : "every step that takes it is done";
                    if (lost > 0) why += $" · {lost} destroyed or handed in since the dump";
                    result.Add(new Leftover(name, have - want, have, want, q.Name, why, at));
                }
        }
        return result;
    }

    /// <summary>The tag of a row still to get.</summary>
    public static string Verb(string how) => how switch
    {
        "buy" => "BUY", "forage" => "FORAGE", "ground" => "PICK UP", "pickpocket" => "STEAL", "bring" => "BRING", "make" => "MAKE", "quest" => "QUEST", _ => "FARM",
    };

    private static string JoinOr(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " or " + names[^1],
    };
}
