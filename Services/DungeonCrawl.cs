using System.Globalization;
using System.Text.RegularExpressions;

namespace EQLOverlay.Services;

/// <summary>
/// THE DUNGEON CRAWL'S REWARD CHEST (owner, 28 Dec — mock agreed): a finished crawl prints
/// "You have completed the Dungeon Crawl and earned reward loot!" and then, in the same second or
/// two, every item of the chest as a loot line "… from Reward Chest …" — between other corpses'
/// loot. This collects one chest: the items by what became of them (upgraded · currency · kept ·
/// tradeskill depot · sold), whether reward experience came, and whether the instance charge was
/// refunded ("… opponents were too low-level to earn a refund …" says no).
/// Live only; the main window takes the chest a moment after <see cref="Opened"/> and shows the card.
/// Line forms from the rig log (28 crawls, 501 chest lines).
/// </summary>
public sealed class DungeonCrawl
{
    public enum Kind { Upgraded, Currency, Kept, Depot, Sold }

    /// <summary>One item of the chest. <paramref name="Result"/> = what an upgrade created;
    /// <paramref name="Copper"/> = what a sale paid (0 = "sold it for free").</summary>
    public sealed record Item(Kind Kind, string Name, int Count, string Result, long Copper);

    public sealed class Chest
    {
        public DateTime When { get; init; }
        public string Zone { get; set; } = "";
        public bool RewardXp { get; set; }
        /// <summary>true = refunded, false = the game said no, null = it said nothing.</summary>
        public bool? Refund { get; set; }
        public List<Item> Items { get; } = new();

        /// <summary>The items of one kind, identical ones folded (count and coins added up), best first.</summary>
        public List<Item> Of(Kind kind) => Items.Where(i => i.Kind == kind)
            .GroupBy(i => (i.Name.ToLowerInvariant(), i.Result.ToLowerInvariant()))
            .Select(g => new Item(kind, g.First().Name, g.Sum(i => i.Count), g.First().Result, g.Sum(i => i.Copper)))
            .OrderByDescending(i => i.Copper).ThenByDescending(i => i.Count).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        public int Pieces(Kind kind) => Items.Where(i => i.Kind == kind).Sum(i => i.Count);
        public int PieceCount => Items.Sum(i => i.Count);
        public long SoldCopper => Items.Where(i => i.Kind == Kind.Sold).Sum(i => i.Copper);
    }

    private const string Completed = "You have completed the Dungeon Crawl and earned reward loot!";
    private const string RewardXp = "You gained reward experience from the Dungeon Crawl!";
    private const string Refunded = "You earned a refund of your instance charge.";
    private const string NoRefund = "The Dungeon Crawl opponents were too low-level to earn a refund";
    private const string ZonePrefix = "You have entered ";
    /// <summary>The chest's lines come in the second of the completion line, or the next; five is generous.</summary>
    public const double WindowSec = 5;

    private const string Head = @"^You looted (?:(?<n>\d+) |an? |the )(?<item>.+?) from Reward Chest ";
    private static readonly Regex UpgradeRx = new(Head + @"to create (?:an? |the )(?<result>.+?)\.?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex SoldRx = new(Head + @"and sold it for (?<money>.+?)\.$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex CurrencyRx = new(Head + @"and stored it in your currency\.?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex DepotRx = new(Head + @"and stored it in your tradeskill depot\.?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex KeptRx = new(@"^--You have looted (?:(?<n>\d+) |an? |the )?(?<item>.+?) from Reward Chest\.--$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex LineRx = new(@"^\[(?<ts>[^\]]+)\]\s?(?<body>.*)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly string[] Stamps = { "ddd MMM d HH:mm:ss yyyy", "ddd MMM dd HH:mm:ss yyyy" };

    private Chest? _open;
    private string _zone = "";

    /// <summary>A crawl was completed — its chest is filling; take it a moment later.</summary>
    public event Action? Opened;

    public void ProcessLine(string rawLine)
    {
        var lm = LineRx.Match(rawLine);
        if (!lm.Success) return;
        string body = lm.Groups["body"].Value.TrimEnd();
        if (!DateTime.TryParseExact(lm.Groups["ts"].Value, Stamps, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var when))
            when = DateTime.Now;

        if (body.StartsWith(ZonePrefix, StringComparison.Ordinal) && body.EndsWith('.')) { _zone = body[ZonePrefix.Length..^1]; return; }

        if (body == Completed)
        {
            _open = new Chest { When = when, Zone = _zone };
            Opened?.Invoke();
            return;
        }
        if (_open is not { } chest) return;
        if ((when - chest.When).TotalSeconds > WindowSec) return; // the chest is long out; a later chest line belongs to nothing

        if (body == RewardXp) { chest.RewardXp = true; return; }
        if (body == Refunded) { chest.Refund = true; return; }
        if (body.StartsWith(NoRefund, StringComparison.Ordinal)) { chest.Refund = false; return; }
        if (body.IndexOf(" from Reward Chest", StringComparison.Ordinal) < 0) return;
        if (TryParse(body, out var item)) chest.Items.Add(item);
    }

    /// <summary>One "… from Reward Chest …" line → what it was and what became of it.</summary>
    public static bool TryParse(string body, out Item item)
    {
        item = new Item(Kind.Kept, "", 1, "", 0);
        static int N(Match m) => m.Groups["n"].Success ? int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture) : 1;
        var m = UpgradeRx.Match(body);
        if (m.Success) { item = new Item(Kind.Upgraded, m.Groups["item"].Value, N(m), m.Groups["result"].Value, 0); return true; }
        m = SoldRx.Match(body);
        if (m.Success) { item = new Item(Kind.Sold, m.Groups["item"].Value, N(m), "", LootTracker.ParseCoins(m.Groups["money"].Value)); return true; }
        m = CurrencyRx.Match(body);
        if (m.Success) { item = new Item(Kind.Currency, m.Groups["item"].Value, N(m), "", 0); return true; }
        m = DepotRx.Match(body);
        if (m.Success) { item = new Item(Kind.Depot, m.Groups["item"].Value, N(m), "", 0); return true; }
        m = KeptRx.Match(body);
        if (m.Success) { item = new Item(Kind.Kept, m.Groups["item"].Value, N(m), "", 0); return true; }
        return false;
    }

    /// <summary>Hand over the chest collected so far and forget it (null when none is open).</summary>
    public Chest? Take()
    {
        var c = _open;
        _open = null;
        return c;
    }

    /// <summary>"Cracked Femur +4" → ("Cracked Femur", 4); no tier → (name, -1).</summary>
    public static (string Name, int Tier) SplitTier(string name)
    {
        var m = Regex.Match(name, @"^(?<name>.+?) \+(?<t>\d+)$");
        return m.Success ? (m.Groups["name"].Value, int.Parse(m.Groups["t"].Value, CultureInfo.InvariantCulture)) : (name, -1);
    }
}
