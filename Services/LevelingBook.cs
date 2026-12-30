using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EQLOverlay.Services;

/// <summary>
/// Where your own log says you level fastest (30 Dec 2026, mock agreed — the idea is the community
/// Companion's Leveling guide, the reader is ours). The log is cut into STRETCHES: one zone, one
/// level range, one trio, no pause over 30 minutes. A stretch holds its active seconds (the gaps of
/// up to two minutes between your own actions), the levels gained ("You gain experience! (N%)" is
/// N percent of a level), the coin from corpses and sales, the Major motes and fragments, and whether
/// the experience was party experience.
///
/// REPLAY-SAFE BY TIME: a stretch that overlaps one already on file replaces it when it is at least
/// as long, and is dropped when it is shorter — a reparse lands on the same stretches, a live session
/// that began mid-visit is replaced by the whole visit. Fed by the live pipeline, the catch-up and
/// Data → Reparse; reset on Reset &amp; rebuild. `leveling.json`.
///
/// LEVELS ARE STATEMENTS: a ding and your own /who row. Between them the level is believed; a
/// statement that contradicts the belief (another loadout was put on) relabels the open stretch.
/// A percent-less experience line is a statement too: you are at the cap (50, 55 from Kunark) — and
/// when the belief said otherwise, this sitting's visits to the same zone since the last statement are
/// walked back from the cap by the levels they gained. Play at the cap counts for coin and motes, never for
/// levels per hour; neither does a stretch that gained nothing.
/// </summary>
public sealed class LevelingBook
{
    public static readonly (int From, int To)[] Bands = { (1, 10), (11, 20), (21, 30), (31, 40), (41, 50), (51, 55) };
    public static int BandOf(int level) => level <= 0 ? -1 : Math.Min((level - 1) / 10, Bands.Length - 1);
    public static string BandText(int band) => $"{Bands[band].From}–{Bands[band].To}";

    public sealed class Stretch
    {
        public string Zone { get; set; } = "";
        public DateTime Start { get; set; }
        public DateTime End { get; set; }
        public double ActiveSec { get; set; }
        public int Level { get; set; }          // the level the stretch began at
        public double Levels { get; set; }      // levels gained
        public long Copper { get; set; }
        public int Majors { get; set; }
        public int PartyXp { get; set; }        // party / raid experience lines
        public int SoloXp { get; set; }
        public int CapXp { get; set; }          // percent-less lines: the cap
        public string Trio { get; set; } = "";

        public bool Group => PartyXp > SoloXp;
        public bool AtCap => CapXp > 0 && CapXp >= SoloXp + PartyXp - CapXp;
        public int Band => BandOf(Level);
        public double Hours => ActiveSec / 3600.0;
    }

    public sealed class Crawl { public DateTime At { get; set; } public string Zone { get; set; } = ""; }

    private sealed class Doc { public List<Stretch> Stretches { get; set; } = new(); public List<Crawl> Crawls { get; set; } = new(); }

    private readonly string? _path;
    private readonly List<Stretch> _done;
    private readonly List<Crawl> _crawls;
    private readonly LevelingBook? _owner;   // a replayer writes into its owner's lists
    private int _dirty;

    // the pass in progress
    private Stretch? _open;
    private string _zone = "";
    private int _level;
    private string _trio = "";
    private DateTime _last, _lastActive;
    private readonly List<Stretch> _sitting = new();   // closed since the last level statement, in this sitting

    /// <summary>The level cap on a day: 50, and 55 from the Kunark release (8 Dec 2026).</summary>
    public static int CapAt(DateTime t) => t < new DateTime(2026, 12, 8) ? 50 : 55;

    public string SelfName { get; set; } = "";

    public LevelingBook(string? path)
    {
        _path = path; _done = new(); _crawls = new();
        try
        {
            if (path is not null && File.Exists(path) && JsonSerializer.Deserialize<Doc>(File.ReadAllText(path)) is { } doc)
            { _done.AddRange(doc.Stretches ?? new()); _crawls.AddRange(doc.Crawls ?? new()); _done.Sort((a, b) => a.Start.CompareTo(b.Start)); }
        }
        catch (Exception ex) { Log.Warn("leveling.json unreadable: " + ex.Message); }
    }

    private LevelingBook(LevelingBook owner) { _owner = owner; _done = owner._done; _crawls = owner._crawls; SelfName = owner.SelfName; }

    /// <summary>
    /// A second reader over the same book, with its own place in its own file — a reparse runs while
    /// the live feed goes on, and two clocks in one reader would cut every stretch short.
    /// </summary>
    public LevelingBook Replayer() => new(this);

    /// <summary>Data → Reset &amp; rebuild.</summary>
    public void Reset() { _done.Clear(); _crawls.Clear(); _open = null; _sitting.Clear(); _zone = ""; _level = 0; _trio = ""; _last = default; Save(); }

    /// <summary>Every stretch on file plus the one in progress.</summary>
    public IReadOnlyList<Stretch> Stretches => _open is { ActiveSec: >= MinKeepSec } o ? _done.Append(o).ToList() : _done;
    public IReadOnlyList<Crawl> Crawls => _crawls;

    public const double MinKeepSec = 120;     // shorter stretches are noise (a zone you ran through)
    public const double MinRateSec = 600;     // a visit needs ten active minutes to set a rate
    private const double ActiveGapSec = 120, VisitGapSec = 1800;

    private static readonly Regex XpRx = new(CombatParser.XpHead + @"(?: \((?<pct>[\d.]+)%\))?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex DingRx = new(@"^You have gained a level! Welcome to level (?<l>\d+)!", RegexOptions.Compiled);
    private static readonly Regex WhoRx = new(@"^\[(?<lvl>\d+) (?<cls>[A-Z]{3}(?:/[A-Z]{3}){0,2})\] (?<name>\S+) \(", RegexOptions.Compiled);
    private static readonly Regex CorpseCoinRx = new(@"^You receive (?<money>.+?) from the corpse\.$", RegexOptions.Compiled);
    private static readonly Regex SplitCoinRx = new(@"^You receive (?<money>.+?) as your split\.$", RegexOptions.Compiled);
    private static readonly Regex SoldRx = new(@" and sold it for (?<money>.+?)\.$", RegexOptions.Compiled);
    private static readonly Regex CurrencyRx = new(@"^You looted (?:(?<n>\d+) |an? |the )?(?<item>.+?) from .+? and stored it in your currency\.?$", RegexOptions.Compiled);
    private static readonly Regex OwnHitRx = new(@"^You (?!were )[a-z]+ .+ for \d+ points? of (?:[a-z]+ )?damage", RegexOptions.Compiled);
    private static readonly Regex SoloGroupRx = new(@"\s*-\s*(Solo|Group)\b.*$", RegexOptions.Compiled);

    /// <summary>"The Ruins of Old Guk 1 (Awakened)" and "Permafrost Caverns - Solo" are their zone.</summary>
    public static string FoldZone(string zone) => Statistics.FoldZone(SoloGroupRx.Replace(zone.Trim(), ""));

    /// <param name="zoneHint">The zone the app already knows you are in, for a feed that starts mid-visit.</param>
    public void ProcessLine(string line, string? zoneHint = null)
    {
        // "[Fri Jul 31 13:18:31 2026] " is 27 characters; only your own lines and /who rows matter.
        if (line.Length < 32 || line[0] != '[') return;
        int close = line[25] == ']' ? 25 : line[24] == ']' ? 24 : -1;   // "Aug 01" or "Aug 1"
        if (close < 0 || line.Length < close + 6) return;
        char c0 = line[close + 2];
        if (c0 != 'Y' && c0 != '[') return;
        if (c0 == 'Y' && string.CompareOrdinal(line, close + 2, "You ", 0, 4) != 0) return;
        if (!DateTime.TryParseExact(line.AsSpan(1, close - 1), "ddd MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var t)) return;
        string b = line[(close + 2)..].TrimEnd();

        if (_last != default && (t < _last.AddSeconds(-5) || (t - _last).TotalSeconds > VisitGapSec)) { Close(); _sitting.Clear(); } // another file, or a long pause
        _last = t;
        if (_zone.Length == 0 && !string.IsNullOrWhiteSpace(zoneHint)) _zone = FoldZone(zoneHint);

        Match m;
        if (c0 == '[')
        {
            m = WhoRx.Match(b);
            if (m.Success && IsSelf(m.Groups["name"].Value)) State(int.Parse(m.Groups["lvl"].Value, CultureInfo.InvariantCulture), m.Groups["cls"].Value);
            return;
        }
        if (b.StartsWith("You have entered ", StringComparison.Ordinal))
        {
            string z = b["You have entered ".Length..].TrimEnd('.');
            if (z.StartsWith("an area where", StringComparison.OrdinalIgnoreCase)) return;
            z = FoldZone(z);
            if (!z.Equals(_zone, StringComparison.OrdinalIgnoreCase)) { Close(); _zone = z; }
            return;
        }
        if (b.StartsWith("You have gained a level!", StringComparison.Ordinal))
        {
            m = DingRx.Match(b);
            if (m.Success)
            {
                int now = int.Parse(m.Groups["l"].Value, CultureInfo.InvariantCulture);
                if (_level != now - 1 && _open is not null && _open.Level != now - 1) Relabel(now - 1); // another loadout had been put on
                _level = now; _sitting.Clear();
                if (_open is not null && BandOf(now) != _open.Band) Close();
                Touch(t, true);
            }
            return;
        }
        if (b.StartsWith("You have completed the Dungeon Crawl", StringComparison.Ordinal))
        {
            if (_zone.Length > 0 && !_crawls.Any(c => c.At == t)) { _crawls.Add(new Crawl { At = t, Zone = _zone }); _dirty++; }
            return;
        }
        if (b.StartsWith("You gain ", StringComparison.Ordinal))
        {
            m = XpRx.Match(b);
            if (!m.Success) return;
            var s = Touch(t, true);
            if (s is null) return;
            if (m.Groups["pct"].Success)
            {
                s.Levels += double.Parse(m.Groups["pct"].Value, CultureInfo.InvariantCulture) / 100.0;
                if (m.Groups["party"].Success) s.PartyXp++; else s.SoloXp++;
            }
            else
            {
                // No percent = the cap. A belief that says otherwise was another loadout's: this sitting's
                // stretches since the last statement were played on the way here.
                int cap = CapAt(t);
                if (_level != cap)
                {
                    double after = s.Levels;
                    s.Level = Math.Max(1, cap - (int)Math.Floor(after));
                    // Only the visits to THIS zone right before: a low loadout's trip elsewhere earlier in the sitting was what it said.
                    for (int i = _sitting.Count - 1; i >= 0 && _sitting[i].Zone.Equals(s.Zone, StringComparison.OrdinalIgnoreCase); i--)
                    { after += _sitting[i].Levels; _sitting[i].Level = Math.Max(1, cap - (int)Math.Floor(after)); }
                    _level = cap;
                }
                _sitting.Clear();
                s.CapXp++; if (m.Groups["party"].Success) s.PartyXp++; else s.SoloXp++;
            }
            return;
        }
        if (b.StartsWith("You receive ", StringComparison.Ordinal))
        {
            m = CorpseCoinRx.Match(b);
            if (!m.Success) m = SplitCoinRx.Match(b);
            if (m.Success && Touch(t, true) is { } s) s.Copper += LootTracker.ParseCoins(m.Groups["money"].Value);
            return;
        }
        if (b.StartsWith("You looted ", StringComparison.Ordinal))
        {
            var s = Touch(t, true);
            if (s is null) return;
            m = SoldRx.Match(b);
            if (m.Success) { s.Copper += LootTracker.ParseCoins(m.Groups["money"].Value); return; }
            m = CurrencyRx.Match(b);
            if (m.Success && MoteFarm.GradeOf(m.Groups["item"].Value) == MajorGrade)
                s.Majors += m.Groups["n"].Success ? int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture) : 1;
            return;
        }
        if (b.StartsWith("You have slain ", StringComparison.Ordinal) || OwnHitRx.IsMatch(b)) Touch(t, true);
    }

    private static readonly int MajorGrade = MoteFarm.GradeOf("Mote of Major Potential");

    private bool IsSelf(string name) => SelfName.Length > 0
        && (name.Equals(SelfName, StringComparison.OrdinalIgnoreCase) || CharacterProfile.Current.SameCharacter(name, SelfName));

    /// <summary>/who said who you are: the open stretch was this trio at this level all along.</summary>
    private void State(int level, string trio)
    {
        if (_open is not null)
        {
            if (_level != level) Relabel(level - (int)_open.Levels);   // another loadout had been put on
            _open.Trio = trio;
            if (BandOf(level) != _open.Band) Close();
        }
        _level = level; _trio = trio; _sitting.Clear();
    }

    private void Relabel(int level) { if (_open is not null) _open.Level = Math.Max(1, level); }

    /// <summary>One of your own actions at <paramref name="t"/>: the stretch it belongs to, its active time moved on.</summary>
    private Stretch? Touch(DateTime t, bool active)
    {
        if (_zone.Length == 0) return null;
        if (_open is null) { _open = new Stretch { Zone = _zone, Start = t, End = t, Level = _level, Trio = _trio }; _lastActive = t; return _open; }
        double gap = (t - _lastActive).TotalSeconds;
        if (active && gap > 0 && gap <= ActiveGapSec) _open.ActiveSec += gap;
        if (t > _lastActive) _lastActive = t;
        if (t > _open.End) _open.End = t;
        return _open;
    }

    /// <summary>The open stretch goes on file — unless a longer one already covers its time.</summary>
    private void Close()
    {
        var s = _open; _open = null;
        if (s is null || s.ActiveSec < MinKeepSec) return;
        _sitting.Add(s);
        Insert(s);
    }

    private void Insert(Stretch s)
    {
        double span = (s.End - s.Start).TotalSeconds;
        var hit = _done.Where(o => o.Start < s.End && s.Start < o.End).ToList();
        if (hit.Any(o => (o.End - o.Start).TotalSeconds > span + 1)) return;   // a longer reading is on file
        if (hit.Count == 1 && Same(hit[0], s)) return;                           // a replay
        foreach (var o in hit) _done.Remove(o);
        int at = _done.FindIndex(o => o.Start > s.Start);
        if (at < 0) _done.Add(s); else _done.Insert(at, s);
        _dirty++;
    }

    private static bool Same(Stretch a, Stretch b) => a.Start == b.Start && a.End == b.End && a.Zone == b.Zone && a.Level == b.Level
        && Math.Abs(a.Levels - b.Levels) < 1e-9 && a.Copper == b.Copper && a.Majors == b.Majors && a.Trio == b.Trio;

    /// <summary>The end of a pass (a file read to its end): what is open goes on file.</summary>
    public void Flush() { Close(); _sitting.Clear(); _last = default; _zone = ""; if (_dirty > 0) Save(); }

    public void Save()
    {
        if (_owner is not null) { _dirty = 0; _owner.Save(); return; }
        if (_path is null) { _dirty = 0; return; }
        try { File.WriteAllText(_path, JsonSerializer.Serialize(new Doc { Stretches = _done, Crawls = _crawls })); _dirty = 0; }
        catch (Exception ex) { Log.Warn("leveling.json not saved: " + ex.Message); }
    }

    // ---- reading ---------------------------------------------------------------------------------

    public enum Metric { Levels, Gold, Majors }
    public enum Mode { Best, Typical, Every }
    public enum Side { Solo, Group, Either }

    public sealed record Cell(double Rate, bool Group, List<Stretch> Visits);

    private static double Of(Stretch s, Metric m) => m switch { Metric.Levels => s.Levels, Metric.Gold => s.Copper / 1000.0, _ => s.Majors };

    private static double? RateOf(List<Stretch> v, Metric m, Mode mode)
    {
        var big = v.Where(s => s.ActiveSec >= MinRateSec).ToList();
        if (big.Count == 0) return null;
        switch (mode)
        {
            case Mode.Every: return big.Sum(s => Of(s, m)) / big.Sum(s => s.Hours);
            case Mode.Best: return big.Max(s => Of(s, m) / s.Hours);
            default:
                var r = big.Select(s => Of(s, m) / s.Hours).OrderBy(x => x).ToList();
                return r.Count % 2 == 1 ? r[r.Count / 2] : (r[r.Count / 2 - 1] + r[r.Count / 2]) / 2;
        }
    }

    /// <summary>Zone → one cell per level range (null = never played there at those levels), under the switches.</summary>
    public Dictionary<string, Cell?[]> Table(Metric metric, Mode mode, Side side, DateTime? since)
    {
        var table = new Dictionary<string, Cell?[]>(StringComparer.OrdinalIgnoreCase);
        var pool = Stretches.Where(s => s.Band >= 0 && (since is null || s.End >= since) && !(metric == Metric.Levels && (s.AtCap || s.Levels <= 0)));
        foreach (var zone in pool.GroupBy(s => s.Zone, StringComparer.OrdinalIgnoreCase))
        {
            var row = new Cell?[Bands.Length];
            foreach (var band in zone.GroupBy(s => s.Band))
            {
                var solo = band.Where(s => !s.Group).ToList(); var grp = band.Where(s => s.Group).ToList();
                double? rs = side == Side.Group ? null : RateOf(solo, metric, mode), rg = side == Side.Solo ? null : RateOf(grp, metric, mode);
                if (rs is null && rg is null) continue;
                bool g = rg is not null && (rs is null || rg > rs);
                row[band.Key] = new Cell(g ? rg!.Value : rs!.Value, g, (g ? grp : solo).Where(s => s.ActiveSec >= MinRateSec).OrderByDescending(s => s.Start).ToList());
            }
            if (row.Any(c => c is not null)) table[zone.Key] = row;
        }
        return table;
    }

    /// <summary>The best zone of each level range: (zone, its cell), null where nothing was played.</summary>
    public static (string Zone, Cell Cell)?[] Best(Dictionary<string, Cell?[]> table)
    {
        var best = new (string, Cell)?[Bands.Length];
        for (int i = 0; i < Bands.Length; i++)
        {
            var top = table.Where(r => r.Value[i] is not null).OrderByDescending(r => r.Value[i]!.Rate).FirstOrDefault();
            if (top.Key is not null && top.Value[i]!.Rate > 0) best[i] = (top.Key, top.Value[i]!);
        }
        return best;
    }

    /// <summary>Whole levels still to gain in a range from <paramref name="level"/>: to the next range's first level, to 55 in the last.</summary>
    public static int LevelsLeft(int band, int level)
    {
        int goal = band == Bands.Length - 1 ? Bands[band].To : Bands[band].To + 1;
        int from = Math.Max(level, band == 0 ? 1 : Bands[band].From);
        return Math.Max(0, goal - from);
    }

    public sealed record Climb(string Trio, DateTime Start, double[] BandSec, double TotalSec, int Level);

    /// <summary>
    /// The trio's current climb: its stretches since its level last fell (a reincarnation puts the
    /// class back at 1), active time per level range.
    /// </summary>
    public Climb? ClimbOf(string trio)
    {
        if (trio.Length == 0) return null;
        var mine = Stretches.Where(s => TrioKey(s.Trio) == TrioKey(trio) && s.Band >= 0).ToList();
        if (mine.Count == 0) return null;
        int from = 0;
        for (int i = 1; i < mine.Count; i++) if (mine[i].Level < mine[i - 1].Level - 1) from = i;
        var run = mine.Skip(from).ToList();
        var sec = new double[Bands.Length];
        foreach (var s in run) sec[s.Band] += s.ActiveSec;
        return new Climb(trio, run[0].Start, sec, sec.Sum(), run[^1].Level + (int)run[^1].Levels);
    }

    /// <summary>"SHM/SHD/ENC" and "ENC/SHD/SHM" are one trio.</summary>
    public static string TrioKey(string trio) => string.Join("/", trio.ToUpperInvariant().Split('/', StringSplitOptions.RemoveEmptyEntries).OrderBy(x => x, StringComparer.Ordinal));

    /// <summary>The Dungeon Crawls since <paramref name="since"/>, one per zone, oldest first — five different zones earn a reincarnation token.</summary>
    public List<Crawl> TokenCrawls(DateTime since) =>
        _crawls.Where(c => c.At >= since).OrderBy(c => c.At).GroupBy(c => c.Zone, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
    public const int TokenCrawlsNeeded = 5;

    public static string HoursText(double sec)
    {
        int min = (int)Math.Round(sec / 60.0);
        return min < 60 ? $"{min} min" : $"{min / 60} h {min % 60:00}";
    }
}
