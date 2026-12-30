using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EQLOverlay.Services;

/// <summary>
/// Observed-duration learner (design borrowed from jmoyers/everquest-companion,
/// FSL-1.1-MIT): a sample is the span from a CAST-ANCHORED landing to its wear-off line,
/// so only your own spells teach — landing lines are broadcasts and never name
/// a caster, but only you get a "You begin casting X." line. The estimate used
/// by the bars is max(configured floor, max over the recent samples): early
/// terminations read SHORT and must never drag the bar down, while AA/focus
/// extensions read LONG and win. Ranks pool ("Quickness II" teaches
/// "Quickness III"). Samples persist to spell-durations.json.
/// </summary>
public sealed class SpellDurations
{
    private sealed record Sample(DateTime Ts, double Seconds);

    private sealed class SpellRec
    {
        public string Name { get; set; } = "";
        public List<Sample> Samples { get; set; } = new();
        // The last time the ESTIMATE moved (22 Sep): when, from what, to what.
        public DateTime? ChangeAt { get; set; }
        public double? ChangeFrom { get; set; }
        public double ChangeTo { get; set; }
        // Not persisted: the next bar started on the new estimate wears LEARNED once.
        [System.Text.Json.Serialization.JsonIgnore] public bool Fresh { get; set; }
    }

    /// <summary>The estimate moved: when, from (null = first learned), to.</summary>
    public sealed record Change(DateTime At, double? From, double To);

    /// <summary>Raised when a sample MOVES the estimate by more than the game's
    /// whole-second jitter (owner, 22 Sep: two casts reading 191 s and 192 s
    /// must not announce anything): max(3 s, 2 % of the old estimate).</summary>
    public event Action<string, double?, double, DateTime>? EstimateChanged;

    public static double ChangeTolerance(double from) => Math.Max(3, from * 0.02);

    private const double PendingCastWindowSec = 15;   // begin-cast -> landing
    private const double MaxSaneSeconds = 4 * 3600;   // beyond this a "cycle" is a gap, not a buff
    private const int MaxSamplesStored = 20;
    private const int RecentWindow = 5;               // the estimator's window

    private readonly string _path;
    private readonly SpellLibrary _library;
    private readonly Dictionary<string, SpellRec> _byKey = new();          // rank-stripped key
    private readonly Dictionary<string, List<SpellLibrary.Spell>> _byFadeMsg;

    private (SpellLibrary.Spell Spell, DateTime At)? _pending;             // begin-cast seen, landing awaited
    private readonly Dictionary<string, (SpellLibrary.Spell Spell, DateTime Start)> _open = new();
    // Cycles on your pet (or another target) — closed by the pet's wear-off line.
    private readonly Dictionary<string, (SpellLibrary.Spell Spell, DateTime Start)> _openOther = new(StringComparer.Ordinal);

    /// <summary>Raised when a new sample is recorded: (spell, observedSeconds, sampleCount).</summary>
    public event Action<string, double, int>? SampleLearned;

    // "Your pet's Spirit of the Puma spell has worn off." — the pet's fade line
    // (owner, 22 Sep: Puma goes on him AND the pet; the pet cast 6 s after his
    // own used to read as a re-cast and discard his cycle).
    private static readonly Regex PetWornOffRx = new(
        @"^Your pet's (?<s>.+?) spell has worn off\.$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex BeginCastRx = new(
        @"^You begin (?:casting|singing) (?<s>.+?)\.",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex RankSuffixRx = new(
        @"\s+(?:[IVX]{1,7})$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex TimestampPrefix = new(@"^\[(?<ts>.+?)\]\s?", RegexOptions.Compiled);

    private static readonly string[] TimestampFormats =
    {
        "ddd MMM d HH:mm:ss yyyy",
        "ddd MMM dd HH:mm:ss yyyy",
    };

    public SpellDurations(ConfigService config, SpellLibrary library, string? pathOverride = null)
    {
        _path = pathOverride ?? Path.Combine(config.ConfigDirectory, "spell-durations.json");
        _library = library;

        _byFadeMsg = new Dictionary<string, List<SpellLibrary.Spell>>(StringComparer.Ordinal);
        foreach (var s in library.Spells)
        {
            if (s.WearsOff.Length > 0)
            {
                if (!_byFadeMsg.TryGetValue(s.WearsOff, out var list))
                    _byFadeMsg[s.WearsOff] = list = new List<SpellLibrary.Spell>();
                list.Add(s);
            }
        }

        Load();
    }

    /// <summary>Rank-stripped pooling key: "Mesmerization VII" -> "mesmerization".</summary>
    public static string BaseKey(string spellName) =>
        RankSuffixRx.Replace(spellName.Trim(), "").ToLowerInvariant();

    /// <summary>Rank-stripped DISPLAY name: "Envenomed Bolt VI" -> "Envenomed
    /// Bolt". The log itself is inconsistent — the cast and DD lines carry the
    /// rank, DoT ticks drop it — so ability lanes pool on the base name.</summary>
    public static string BaseName(string spellName) =>
        RankSuffixRx.Replace(spellName.Trim(), "");

    /// <summary>The learner's contribution for a trigger/spell name: the max over
    /// the most recent samples of its base key, or null when nothing observed —
    /// or when the observation sits BELOW the library's stated duration (owner
    /// ruling, Chloroplast 21 Aug 2026: the regen family shares its landing and
    /// wear-off sentences, so a lesser regen crossing a Chloroplast closes its
    /// cycle short — 4m16s "learned" against the library's 16m. Everything that
    /// pollutes a cycle reads SHORT; genuine AA/focus extensions read LONG. So
    /// learning may only EXTEND a library duration, never shrink it). The
    /// caller still applies its own floor (max with the configured duration).</summary>
    public double? LearnedMaxSeconds(string spellOrTriggerName)
    {
        if (ObservedMaxSeconds(spellOrTriggerName) is not { } learned) return null;
        if (LibraryFloorSeconds(spellOrTriggerName) is { } floor && learned < floor) return null;
        return learned;
    }

    /// <summary>The raw window max with no library floor (Manager diagnostics —
    /// the UI says "ignored, below the library" rather than hiding the evidence).</summary>
    public double? ObservedMaxSeconds(string spellOrTriggerName)
    {
        if (!_byKey.TryGetValue(BaseKey(spellOrTriggerName), out var rec) || rec.Samples.Count == 0)
            return null;
        return rec.Samples.TakeLast(RecentWindow).Max(s => s.Seconds);
    }

    /// <summary>The library's stated duration for this name (null = the library
    /// doesn't know one — manual triggers, junk entries).</summary>
    public double? LibraryFloorSeconds(string spellOrTriggerName) =>
        _library.FindByBaseName(BaseName(spellOrTriggerName))?.DurationSec is > 0 and var d
            ? d : null;

    /// <summary>Forget everything learned for ONE spell (owner ruling: a polluted
    /// number needs a way back). The next cast-anchored cycle starts fresh.</summary>
    public void Forget(string spellOrTriggerName)
    {
        string key = BaseKey(spellOrTriggerName);
        bool had = _byKey.Remove(key);
        _open.Remove(key);
        if (had) Save();
    }

    /// <summary>Sample count for a name (diagnostics/UI).</summary>
    public int SampleCount(string spellOrTriggerName) =>
        _byKey.TryGetValue(BaseKey(spellOrTriggerName), out var rec) ? rec.Samples.Count : 0;

    // ---- insights (the Manager's Durations page) ------------------------------

    /// <summary>One sampled spell's duration story: the estimate the bars use
    /// (and whether it came from the log or the library), plus the spread of
    /// everything observed. Median/IQR run over ALL stored samples (up to 20);
    /// the estimate stays the recent-window max — spread is diagnosis, the
    /// max is policy (early breaks read short and must never drag bars down).</summary>
    public sealed record DurationInsight(string Spell, string Category,
        double? Estimate, bool FromLog, int N,
        double Median, double P25, double P75, double Min, double Max,
        double? LibrarySec);

    public IReadOnlyList<DurationInsight> Insights() =>
        _byKey.Values.Where(r => r.Samples.Count > 0).Select(BuildInsight)
            .OrderBy(r => r.Category, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Spell, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The insight for ONE spell (the library browser's learned
    /// line), or null when nothing was ever sampled.</summary>
    public DurationInsight? InsightFor(string spellName) =>
        _byKey.TryGetValue(BaseKey(spellName), out var rec) && rec.Samples.Count > 0
            ? BuildInsight(rec) : null;

    private DurationInsight BuildInsight(SpellRec rec)
    {
        var xs = rec.Samples.Select(s => s.Seconds).OrderBy(x => x).ToList();
        double? lib = LibraryFloorSeconds(rec.Name);
        double? learned = LearnedMaxSeconds(rec.Name);
        string cat = _library.FindByBaseName(BaseName(rec.Name)) is { } sp
            ? SpellLibrary.TriggerCategory(sp) : "Other";
        return new DurationInsight(rec.Name, cat,
            learned ?? lib, FromLog: learned is not null, xs.Count,
            Percentile(xs, 0.50), Percentile(xs, 0.25), Percentile(xs, 0.75),
            xs[0], xs[^1], lib);
    }

    /// <summary>Linear-interpolated percentile over a sorted list.</summary>
    internal static double Percentile(IReadOnlyList<double> sorted, double p)
    {
        if (sorted.Count == 1) return sorted[0];
        double rank = p * (sorted.Count - 1);
        int lo = (int)Math.Floor(rank);
        int hi = (int)Math.Ceiling(rank);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
    }

    public void ProcessLine(string rawLine)
    {
        DateTime time = ExtractTimestamp(rawLine, out string body);

        // Contamination boundaries (the Companion's rule): death strips buffs
        // with no per-spell wear-off lines, and ZONING pauses buff timers — a
        // cycle spanning a zone crossing reads LONGER than the true duration
        // (measured on the real log: a 9m Quickness read 15m48 across a zone).
        // Both discard every open cycle instead of minting a wrong sample.
        if (body.StartsWith("You died.", StringComparison.Ordinal)
            || body.StartsWith("You have been slain", StringComparison.Ordinal)
            || body.StartsWith("LOADING, PLEASE WAIT", StringComparison.Ordinal)
            || body.StartsWith("You have entered ", StringComparison.Ordinal))
        {
            _open.Clear();
            _openOther.Clear();
            _pending = null;
            return;
        }

        var begin = BeginCastRx.Match(body);
        if (begin.Success)
        {
            string name = begin.Groups["s"].Value.Trim();
            // The cast line carries the RANK ("Slugs Healing V") but the
            // library holds the base name — fall back to a rank-stripped match.
            var spell = _library.Spells.FirstOrDefault(s =>
                    s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                ?? _library.Spells.FirstOrDefault(s => BaseKey(s.Name) == BaseKey(name));
            // A re-cast is only a refresh if it LANDS ON YOU — the landing decides
            // (below). Casting the same buff on your pet right after yourself
            // (Puma, 22 Sep) or an interrupted re-cast leaves your cycle alone.
            if (spell is not null) _pending = (spell, time);
            return;
        }

        // Landing: only when the pending cast's own landing line appears —
        // that anchor is what keeps strangers' identical broadcasts out.
        if (_pending is { } p)
        {
            if ((time - p.At).TotalSeconds > PendingCastWindowSec)
            {
                _pending = null; // interrupted / resisted / fizzled
            }
            else if (body == p.Spell.CastOnYou)
            {
                _open[BaseKey(p.Spell.Name)] = (p.Spell, time); // a refresh replaces the old cycle
                _pending = null;
                return;
            }
            else if (OtherLandingRx(p.Spell) is { } orx && orx.IsMatch(body))
            {
                // Your cast landed on someone else — your pet, most often. Its
                // own cycle: closed by "Your pet's X spell has worn off."; the
                // same spell runs the same clock, so it feeds the same pool.
                _openOther[BaseKey(p.Spell.Name)] = (p.Spell, time);
                _pending = null;
                return;
            }
        }

        var petOff = PetWornOffRx.Match(body);
        if (petOff.Success)
        {
            string key = BaseKey(petOff.Groups["s"].Value);
            if (_openOther.Remove(key, out var cycle)) Mint(cycle.Spell, cycle.Start, time, "pet");
            return;
        }

        // An UNANCHORED landing of a spell we're timing: an external caster
        // refreshed the buff, so the eventual wear-off spans two applications
        // (measured on the real log: an external re-haste stretched a 9m
        // Quickness cycle to 15m48). Landing sentences are shared across
        // spells, so compare against each open cycle's OWN landing line.
        if (_open.Count > 0)
        {
            var contaminated = _open.Where(kv => kv.Value.Spell.CastOnYou == body)
                .Select(kv => kv.Key).ToList();
            if (contaminated.Count > 0)
            {
                foreach (var k in contaminated) _open.Remove(k);
                return;
            }
        }
        if (_openOther.Count > 0)
        {
            var refreshed = _openOther.Where(kv => OtherLandingRx(kv.Value.Spell) is { } rx && rx.IsMatch(body))
                .Select(kv => kv.Key).ToList();
            if (refreshed.Count > 0)
            {
                foreach (var k in refreshed) _openOther.Remove(k); // someone else re-buffed the pet
                return;
            }
        }

        // Wear-off: closes the matching open cycle and mints a sample.
        if (_byFadeMsg.TryGetValue(body, out var candidates))
        {
            foreach (var spell in candidates)
            {
                string key = BaseKey(spell.Name);
                if (!_open.Remove(key, out var cycle)) continue;
                Mint(spell, cycle.Start, time, "you");
                return;
            }
        }
    }

    /// <summary>Close a cycle into a sample: landing → wear-off seconds, same
    /// pool whether the buff sat on you or on your pet.</summary>
    private void Mint(SpellLibrary.Spell spell, DateTime start, DateTime time, string on)
    {
        string key = BaseKey(spell.Name);
        double seconds = (time - start).TotalSeconds;
        if (seconds <= 1 || seconds > MaxSaneSeconds) return;

        if (!_byKey.TryGetValue(key, out var rec))
            _byKey[key] = rec = new SpellRec { Name = spell.Name };
        if (rec.Samples.Any(s => s.Ts == time)) return; // replayed line (full reparse)
        rec.Name = spell.Name; // latest rank's display name wins
        double? before = LearnedMaxSeconds(spell.Name);
        rec.Samples.Add(new Sample(time, seconds));
        if (rec.Samples.Count > MaxSamplesStored) rec.Samples.RemoveAt(0);
        double? after = LearnedMaxSeconds(spell.Name);
        if (after is double a && (before is null || Math.Abs(a - before.Value) >= ChangeTolerance(before.Value)))
        {
            rec.ChangeAt = time; rec.ChangeFrom = before; rec.ChangeTo = a; rec.Fresh = true;
            Log.Info($"Duration estimate moved: {spell.Name} {(before is double b ? DurationTextOf(b) : "—")} → {DurationTextOf(a)}");
            EstimateChanged?.Invoke(spell.Name, before, a, time);
        }
        Save();
        Log.Info($"Duration learned: {spell.Name} ran {seconds:0}s on {on} " +
                 $"(sample {rec.Samples.Count}, window max {rec.Samples.TakeLast(RecentWindow).Max(s => s.Seconds):0}s)");
        SampleLearned?.Invoke(spell.Name, seconds, rec.Samples.Count);
    }

    private readonly Dictionary<string, Regex?> _otherRx = new(StringComparer.Ordinal);

    /// <summary>The spell's third-person landing with the name free:
    /// "Target growls with the spirit of the puma." → ^(.+?) growls with the
    /// spirit of the puma\.$ — null when the library has no such line.</summary>
    private Regex? OtherLandingRx(SpellLibrary.Spell spell)
    {
        string key = spell.Name;
        if (_otherRx.TryGetValue(key, out var cached)) return cached;
        Regex? rx = null;
        string other = spell.CastOnOther;
        int at = other.IndexOf("Target", StringComparison.Ordinal);
        if (other.Length > 8 && at >= 0)
        {
            string pattern = "^" + Regex.Escape(other[..at]) + @"(?<who>[^\s].*?)" + Regex.Escape(other[(at + 6)..]) + "$";
            rx = new Regex(pattern, RegexOptions.Compiled | RegexOptions.CultureInvariant);
        }
        // Most landings name nobody as "Someone …" / "Player …" or lead with nothing at all — the pet
        // bar's own pattern reads every shape. Only "Target" was read here, so Primal Remedy ("Someone
        // is infused with the primal elements.") opened no cycle and never learned (owner, 27 Dec).
        else if (SpellLibrary.PetLandingPattern(spell) is { } pet)
            rx = new Regex(pet + "$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        _otherRx[key] = rx;
        return rx;
    }

    /// <summary>The last time this spell's estimate moved — null when it never has.</summary>
    public Change? LastChange(string spellOrTriggerName) =>
        _byKey.TryGetValue(BaseKey(spellOrTriggerName), out var rec) && rec.ChangeAt is { } at
            ? new Change(at, rec.ChangeFrom, rec.ChangeTo) : null;

    /// <summary>True ONCE after the estimate moved — the next bar started on
    /// it wears the LEARNED tag; consumed here.</summary>
    public bool ConsumeFresh(string spellOrTriggerName)
    {
        if (!_byKey.TryGetValue(BaseKey(spellOrTriggerName), out var rec) || !rec.Fresh) return false;
        rec.Fresh = false;
        return true;
    }

    /// <summary>The stored samples, oldest first (the Manager's strip).</summary>
    public IReadOnlyList<(DateTime At, double Seconds)> SamplesFor(string spellOrTriggerName) =>
        _byKey.TryGetValue(BaseKey(spellOrTriggerName), out var rec)
            ? rec.Samples.Select(x => (x.Ts, x.Seconds)).ToList() : new List<(DateTime, double)>();

    private static string DurationTextOf(double sec) =>
        sec >= 3600 ? $"{(int)(sec / 3600)}h{(int)(sec % 3600 / 60):00}m" : sec >= 60 ? $"{(int)(sec / 60)}m{(int)(sec % 60):00}s" : $"{sec:0}s";

    /// <summary>Wipe all learned samples (Data page reset).</summary>
    public void ResetAll()
    {
        _byKey.Clear();
        _open.Clear();
        _pending = null;
        Save();
    }

    // ---- persistence ---------------------------------------------------------

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var doc = JsonSerializer.Deserialize<Dictionary<string, SpellRec>>(
                File.ReadAllText(_path), JsonOpts);
            if (doc is null) return;
            foreach (var (k, v) in doc)
                if (v is { Samples.Count: > 0 }) _byKey[k] = v;
        }
        catch { /* corrupt -> start empty */ }
    }

    private void Save()
    {
        try { File.WriteAllText(_path, JsonSerializer.Serialize(_byKey, JsonOpts)); }
        catch { /* best-effort */ }
    }

    private static DateTime ExtractTimestamp(string line, out string body)
    {
        var m = TimestampPrefix.Match(line);
        if (m.Success)
        {
            body = line[m.Length..];
            if (DateTime.TryParseExact(m.Groups["ts"].Value, TimestampFormats,
                    CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var t))
                return t;
        }
        else
        {
            body = line;
        }
        return DateTime.Now;
    }
}
