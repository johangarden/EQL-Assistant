using System.Text.RegularExpressions;

namespace EQLOverlay.Services;

/// <summary>
/// The damage shield warning (30 Dec, mock agreed): a MOB whose shield hurts you — or your pet — every
/// time it is hit. The game prints it per hit: "YOU are burned by a lava guardian's flames for 50 points
/// of non-melee damage!" and, for a pet, "Thorrak`s warder is burned by a kobold's flames for 6 points of
/// non-melee damage." (rig log: 65,590 lines on the owner, 4,419 on his pets, 10 … 50 a hit). A hit at or
/// over the owner's trigger value opens a badge for that mob — the number is the biggest hit seen, the
/// line under it says who takes it (you · pet · you + pet). The badge goes when the mob dies, on zoning,
/// on your death, or after <see cref="QuietSec"/> without the shield hitting anyone. ONE notice per mob:
/// never per swing, and not again within <see cref="RenoticeSec"/> of the last one for that name.
/// Live-only, like the condition badges it sits beside.
/// </summary>
public sealed class DamageShieldWatch
{
    public const double QuietSec = 10;
    public const double RenoticeSec = 60;
    public const int DefaultDamage = 20;

    /// <summary>One mob's shield as the badge shows it.</summary>
    public sealed record View(string Mob, int Damage, string Kind, bool You, bool Pet)
    {
        public string Who => You && Pet ? "you + pet" : Pet ? "pet" : "you";
    }

    private sealed class Entry
    {
        public string Mob = "";
        public int Max;
        public string Kind = "";
        public bool You, Pet;
        public DateTime Last;
    }

    public bool Enabled { get; set; } = true;
    /// <summary>The trigger value: a shield hit of this much or more warns.</summary>
    public int Threshold { get; set; } = DefaultDamage;
    /// <summary>Count the hits your pets take as well.</summary>
    public bool Pets { get; set; }
    public Func<string, bool>? IsPet { get; set; }

    /// <summary>A badge just opened for a mob not announced lately: the notice's cue.</summary>
    public event Action<View>? Warned;
    /// <summary>The set of badges changed — the panel repaints at once.</summary>
    public event Action? Changed;

    private readonly Dictionary<string, Entry> _mobs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _noticed = new(StringComparer.OrdinalIgnoreCase);

    // The meter's ShieldRx, with the shield's owner a NAME ("YOUR thorns" is your own shield on a mob).
    private static readonly Regex HitRx = new(
        @"^(?:(?<you>YOU) are|(?<tgt>.+?) is) (?:pierced|burned|tormented) by (?<att>.+?)'s (?<kind>thorns|flames|frost)"
        + @" for (?<dmg>\d+)(?: \(\d+\))? points? of non-melee damage[.!]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex SlainRx = new(
        @"^(?:You have slain (?<n1>.+?)!|(?<n2>.+?) has been slain by .+!|(?<n3>.+?) died\.)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public void ProcessLine(string rawLine)
    {
        if (rawLine.Length < 28 || rawLine[0] != '[') return;
        int close = rawLine.IndexOf("] ", StringComparison.Ordinal);
        if (close < 0) return;
        string body = rawLine[(close + 2)..];
        DateTime time = DateTime.TryParseExact(
            Regex.Replace(rawLine[1..close].Trim(), @"\s+", " "),
            new[] { "ddd MMM d HH:mm:ss yyyy", "ddd MMM dd HH:mm:ss yyyy" },
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var t) ? t : DateTime.Now;

        if (body.Contains(" points of non-melee damage", StringComparison.Ordinal)
            || body.Contains(" point of non-melee damage", StringComparison.Ordinal))
        {
            if (!Enabled) return;
            var m = HitRx.Match(body);
            if (!m.Success) return;
            bool you = m.Groups["you"].Success;
            string mob = m.Groups["att"].Value.Trim();
            if (mob.Length == 0 || mob.Equals("YOUR", StringComparison.Ordinal)) return;
            if (!you && !(Pets && IsPet is not null && IsPet(m.Groups["tgt"].Value.Trim()))) return;
            if (IsPet is not null && IsPet(mob)) return; // a pet's own shield is not a mob's
            if (!int.TryParse(m.Groups["dmg"].Value, out int dmg) || dmg < Math.Max(1, Threshold)) return;

            bool opened = false;
            // A badge quiet past its time is gone whether or not the panel has ticked since.
            if (!_mobs.TryGetValue(mob, out var e) || (time - e.Last).TotalSeconds > QuietSec)
            {
                _mobs[mob] = e = new Entry { Mob = mob };
                opened = true;
            }
            bool grew = dmg > e.Max, whoChanged = you ? !e.You : !e.Pet;
            if (grew) { e.Max = dmg; e.Kind = m.Groups["kind"].Value; }
            if (you) e.You = true; else e.Pet = true;
            e.Last = time;

            if (opened && (!_noticed.TryGetValue(mob, out var last) || (time - last).TotalSeconds >= RenoticeSec))
            {
                _noticed[mob] = time;
                Warned?.Invoke(ViewOf(e));
            }
            if (opened || grew || whoChanged) Changed?.Invoke();
            return;
        }

        if (_mobs.Count == 0) return;

        if (body.StartsWith("You died.", StringComparison.Ordinal)
            || body.StartsWith("You have been slain", StringComparison.Ordinal)
            || body.StartsWith("You have entered ", StringComparison.Ordinal))
        {
            _mobs.Clear();
            Changed?.Invoke();
            return;
        }
        if (body.Contains("slain", StringComparison.Ordinal) || body.EndsWith(" died.", StringComparison.Ordinal))
        {
            var sm = SlainRx.Match(body);
            if (!sm.Success) return;
            string dead = (sm.Groups["n1"].Success ? sm.Groups["n1"].Value
                : sm.Groups["n2"].Success ? sm.Groups["n2"].Value : sm.Groups["n3"].Value).Trim();
            if (_mobs.Remove(dead)) Changed?.Invoke();
        }
    }

    /// <summary>The open badges, the hardest shield first; a mob whose shield has been quiet for
    /// <see cref="QuietSec"/> is dropped (the fight moved on, or its death line never came).</summary>
    public IReadOnlyList<View> Active(DateTime now)
    {
        foreach (string gone in _mobs.Where(kv => (now - kv.Value.Last).TotalSeconds > QuietSec)
                     .Select(kv => kv.Key).ToList())
            _mobs.Remove(gone);
        return _mobs.Values
            .OrderByDescending(e => e.Max).ThenBy(e => e.Mob, StringComparer.OrdinalIgnoreCase)
            .Select(ViewOf).ToList();
    }

    public void Clear()
    {
        _mobs.Clear();
        _noticed.Clear();
    }

    /// <summary>Test hook / render page: two shielded mobs, one burning you and the pet.</summary>
    public void AddDemo(DateTime now)
    {
        _mobs["a lava guardian"] = new Entry { Mob = "a lava guardian", Max = 50, Kind = "flames", You = true, Pet = true, Last = now };
        _mobs["Lord of Ire"] = new Entry { Mob = "Lord of Ire", Max = 24, Kind = "thorns", You = true, Last = now };
        _mobs["an ice giant"] = new Entry { Mob = "an ice giant", Max = 21, Kind = "frost", Pet = true, Last = now };
    }

    private static View ViewOf(Entry e) => new(e.Mob, e.Max, e.Kind, e.You, e.Pet);
}
