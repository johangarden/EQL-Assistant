using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EQLOverlay.Services;

/// <summary>
/// The travel guide (30 Dec 2026 — owner: "a search window for finding destination zone and the
/// shortest/quickest zone to zone way", ports and translocators counted). The graph is
/// data\travel.json, built by tools/data-sweeps/build-travel.py from the game's own map files (every
/// zone line is a "to_Zone" label with its spot) and spells_us.txt (where a port lands). A route is a
/// Dijkstra walk over (zone, where you came in): the time in a zone is the run from the spot you
/// arrived at to the spot you leave by, so two exits of one zone cost what they really cost.
/// TIMES ARE ESTIMATES: straight lines stretched by <see cref="Detour"/>, at run speed.
/// </summary>
public sealed class TravelGuide
{
    public sealed class Zone
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Era { get; set; } = "";
        public List<string> Aliases { get; set; } = new();
        /// <summary>Raid and instance zones: a route may start or end here, never pass through.</summary>
        public bool Leaf { get; set; }
    }

    public sealed class Link
    {
        public string From { get; set; } = "";
        public string To { get; set; } = "";
        /// <summary>walk · dock (a translocator) · portal (a click or a firepot).</summary>
        public string Kind { get; set; } = "walk";
        public double? X { get; set; }
        public double? Y { get; set; }
        public double? Z { get; set; }
        public string Label { get; set; } = "";
        public bool OneWay { get; set; }
    }

    public sealed class Port
    {
        public string Spell { get; set; } = "";
        public string Cls { get; set; } = "";
        public int Level { get; set; }
        public string Zone { get; set; } = "";
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
        public double CastSec { get; set; }
    }

    private sealed class Doc
    {
        public List<Zone> Zones { get; set; } = new();
        public List<Link> Links { get; set; } = new();
        public List<Port> Ports { get; set; } = new();
    }

    /// <summary>One step of a route. <see cref="Kind"/>: walk · dock · portal · port · gate.</summary>
    public sealed record Step(string Kind, Zone From, Zone To, string How, string? Way, double Seconds);

    public sealed record Route(IReadOnlyList<Step> Steps, double Seconds)
    {
        public int Hops => Steps.Count;
        public int Ports => Steps.Count(s => s.Kind is "port" or "gate");
        public int Docks => Steps.Count(s => s.Kind == "dock");
        /// <summary>What sets this route apart in a list: its port, else "No ports".</summary>
        public string Title => Steps.FirstOrDefault(s => s.Kind is "port" or "gate") is { } p ? (p.Kind == "gate" ? "Gate to " + p.To.Name : p.How.Replace("cast ", "")) : "No ports";
    }

    public sealed class Options
    {
        /// <summary>Your classes ("DRU", "WIZ"…) — empty = no ports.</summary>
        public IReadOnlyCollection<string> Classes { get; init; } = Array.Empty<string>();
        /// <summary>Your level, 0 = unknown (every port of your classes counts).</summary>
        public int Level { get; init; }
        /// <summary>
        /// Port classes you levelled EARLIER, with the level each reached — their port spells stay
        /// yours in every combo (owner, 30 Dec 2026).
        /// </summary>
        public IReadOnlyDictionary<string, int>? Leveled { get; init; }
        public bool UsePorts { get; init; } = true;
        public bool UseDocks { get; init; } = true;
        /// <summary>Your bind zone's id when Gate is on, else "".</summary>
        public string GateZone { get; init; } = "";
        /// <summary>false = fewest zone crossings first, the time only breaking ties.</summary>
        public bool Quickest { get; init; } = true;
    }

    /// <summary>Units a second at run speed, and how much longer than a straight line a run is.</summary>
    public const double RunSpeed = 39, Detour = 1.3;
    /// <summary>What a crossing costs beyond the run: the loading screen, a translocator's hail, a click.</summary>
    public const double ZoneSec = 12, DockSec = 25, ClickSec = 15;
    /// <summary>A zone we know no spots in.</summary>
    public const double UnknownLegSec = 150;

    private readonly Dictionary<string, Zone> _byId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<Zone>> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<Link>> _out = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string, string), Link> _link = new();
    private readonly Dictionary<string, double> _typical = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<Zone> Zones { get; }
    public IReadOnlyList<Port> Ports { get; }
    public IReadOnlyList<Link> Links { get; }

    public TravelGuide() : this(LoadJson()) { }

    public TravelGuide(string json)
    {
        var doc = json.Length == 0 ? new Doc() : JsonSerializer.Deserialize<Doc>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new Doc();
        Zones = doc.Zones; Ports = doc.Ports; Links = doc.Links;
        foreach (var z in doc.Zones)
        {
            _byId[z.Id] = z;
            foreach (string n in z.Aliases.Prepend(z.Name))
            {
                string k = Key(n);
                if (!_byName.TryGetValue(k, out var l)) _byName[k] = l = new List<Zone>();
                if (!l.Contains(z)) l.Add(z);
            }
        }
        foreach (var l in doc.Links)
        {
            if (!_byId.ContainsKey(l.From) || !_byId.ContainsKey(l.To)) continue;
            if (!_out.TryGetValue(l.From, out var list)) _out[l.From] = list = new List<Link>();
            list.Add(l);
            _link[(l.From.ToLowerInvariant(), l.To.ToLowerInvariant())] = l;
        }
        // A zone's typical leg: the median run between two of its known spots.
        foreach (var (id, list) in _out)
        {
            var pts = list.Where(l => l.X is not null && l.Y is not null).Select(l => (l.X!.Value, l.Y!.Value)).Distinct().ToList();
            var d = new List<double>();
            for (int i = 0; i < pts.Count; i++)
                for (int j = i + 1; j < pts.Count; j++)
                    d.Add(Run(pts[i], pts[j]));
            if (d.Count > 0) { d.Sort(); _typical[id] = d[d.Count / 2]; }
        }
    }

    private static string LoadJson()
    {
        try
        {
            string disk = Path.Combine(AppContext.BaseDirectory, "data", "travel.json");
            if (File.Exists(disk)) return File.ReadAllText(disk);
            var asm = Assembly.GetExecutingAssembly();
            string? res = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("travel.json", StringComparison.OrdinalIgnoreCase));
            if (res is null) return "";
            using var stream = asm.GetManifestResourceStream(res)!;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception ex) { Log.Warn("travel.json unreadable: " + ex.Message); return ""; }
    }

    // ---- names ---------------------------------------------------------------------------------

    private static readonly Regex NotWord = new(@"[^a-z0-9 ]", RegexOptions.Compiled);
    private static readonly Regex InstanceTail = new(@"\s+-\s+Solo\b.*$|\s+\d+\s*\([A-Za-z]+\)$|\s*\([A-Za-z]+\)$", RegexOptions.Compiled);

    /// <summary>A name as we compare it: lower case, no punctuation, no leading "the".</summary>
    public static string Key(string name)
    {
        string s = NotWord.Replace((name ?? "").ToLowerInvariant().Replace('`', '\''), "").Trim();
        if (s.StartsWith("the ", StringComparison.Ordinal)) s = s[4..];
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    public Zone? ById(string id) => _byId.TryGetValue(id ?? "", out var z) ? z : null;

    /// <summary>The zone the log names — "The Ruins of Old Guk 3 (Fused)" and "Veeshan's Peak - Solo" lose their instance tail.</summary>
    public Zone? ZoneOf(string logName)
    {
        string n = (logName ?? "").Trim();
        if (n.Length == 0) return null;
        if (_byName.TryGetValue(Key(n), out var l)) return l[0];
        return _byName.TryGetValue(Key(InstanceTail.Replace(n, "")), out l) ? l[0] : null;
    }

    /// <summary>Zones matching what was typed, best first: a name that starts with it, a word that does, an alias, anything that holds it.</summary>
    public List<Zone> Search(string typed, int max = 8)
    {
        string q = Key(typed);
        if (q.Length == 0) return new List<Zone>();
        var hits = new List<(int Rank, Zone Z)>();
        foreach (var z in Zones)
        {
            string name = Key(z.Name);
            int rank = name == q ? 0
                : z.Aliases.Any(a => Key(a) == q) ? 1
                : name.StartsWith(q, StringComparison.Ordinal) ? 2
                : name.Split(' ').Any(w => w.StartsWith(q, StringComparison.Ordinal)) ? 3
                : z.Aliases.Any(a => Key(a).StartsWith(q, StringComparison.Ordinal)) ? 4
                : name.Contains(q, StringComparison.Ordinal) || z.Aliases.Any(a => Key(a).Contains(q, StringComparison.Ordinal)) ? 5 : -1;
            if (rank >= 0) hits.Add((rank, z));
        }
        return hits.OrderBy(h => h.Rank).ThenBy(h => h.Z.Name.StartsWith("The ", StringComparison.Ordinal) ? h.Z.Name[4..] : h.Z.Name, StringComparer.OrdinalIgnoreCase)
            .Take(max).Select(h => h.Z).ToList();
    }

    /// <summary>The port spells these classes cast at this level, one per landing zone (the earliest of each).</summary>
    public List<Port> PortsFor(IReadOnlyCollection<string> classes, int level, IReadOnlyDictionary<string, int>? leveled = null) =>
        Ports.Where(p => (classes.Contains(p.Cls, StringComparer.OrdinalIgnoreCase) && (level <= 0 || p.Level <= level))
                || (leveled is not null && leveled.TryGetValue(p.Cls, out int was) && p.Level <= was))
            .GroupBy(p => p.Zone, StringComparer.OrdinalIgnoreCase).Select(g => g.OrderBy(p => p.CastSec).ThenBy(p => p.Level).First()).ToList();

    // ---- the walk -------------------------------------------------------------------------------

    private static double Run((double X, double Y) a, (double X, double Y) b) =>
        Math.Max(8, Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)) * Detour / RunSpeed);

    private double Typical(string zone) => _typical.TryGetValue(zone, out double t) ? t : UnknownLegSec;

    /// <summary>Seconds from where you came in to this exit; an unknown end costs the zone's typical leg.</summary>
    private double Leg(string zone, (double X, double Y)? at, Link exit) =>
        at is { } a && exit.X is { } x && exit.Y is { } y ? Run(a, (x, y)) : Typical(zone);

    /// <summary>Where you stand in <paramref name="to"/> after crossing from <paramref name="from"/>: its own line back, when its map has one.</summary>
    private (double X, double Y)? Arrival(string from, string to) =>
        _link.TryGetValue((to.ToLowerInvariant(), from.ToLowerInvariant()), out var back) && back.X is { } x && back.Y is { } y ? (x, y) : null;

    private static double Crossing(string kind) => kind switch { "dock" => DockSec, "portal" => ClickSec, _ => ZoneSec };

    private sealed record Node(string Zone, (double X, double Y)? At, Node? Prev, Step? By, double Seconds, int Hops);

    /// <summary>The best way on foot, docks and clicks from a zone (and a spot in it) to another — null when there is none.</summary>
    private (List<Step> Steps, double Seconds)? Ground(string from, (double X, double Y)? at, string to, Options o)
    {
        if (!_byId.ContainsKey(from) || !_byId.ContainsKey(to)) return null;
        var start = new Node(from, at, null, null, 0, 0);
        if (from.Equals(to, StringComparison.OrdinalIgnoreCase)) return (new List<Step>(), 0);
        double Cost(Node n) => o.Quickest ? n.Seconds : n.Hops * 1e6 + n.Seconds;
        var open = new PriorityQueue<Node, double>();
        var best = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        open.Enqueue(start, 0);
        while (open.TryDequeue(out var n, out double cost))
        {
            if (n.Zone.Equals(to, StringComparison.OrdinalIgnoreCase))
            {
                var steps = new List<Step>();
                for (var c = n; c?.By is not null; c = c.Prev) steps.Add(c.By);
                steps.Reverse();
                return (steps, n.Seconds);
            }
            // A state is the zone and the line you came in by — the same zone entered elsewhere is another state.
            string key = n.Zone + "|" + (n.Prev?.Zone ?? "") + "|" + (n.By?.Kind ?? "");
            if (best.TryGetValue(key, out double seen) && seen <= cost) continue;
            best[key] = cost;
            if (n.Prev is not null && _byId[n.Zone].Leaf) continue; // never through a raid zone
            if (!_out.TryGetValue(n.Zone, out var exits)) continue;
            foreach (var e in exits)
            {
                if (e.Kind == "dock" && !o.UseDocks) continue;
                // Dock to dock (the Ocean of Tears, Timorous Deep): you land beside the next translocator.
                bool dockToDock = n.By?.Kind == "dock" && e.Kind == "dock" && (n.At is null || e.X is null);
                double secs = (dockToDock ? 15 : Leg(n.Zone, n.At, e)) + Crossing(e.Kind);
                var step = new Step(e.Kind, _byId[n.Zone], _byId[e.To], HowOf(e), e.X is { } x && e.Y is { } y ? Stations.Way(y, x, e.Z) : null, secs);
                var next = new Node(e.To, Arrival(n.Zone, e.To), n, step, n.Seconds + secs, n.Hops + 1);
                open.Enqueue(next, Cost(next));
            }
        }
        return null;
    }

    private string HowOf(Link e)
    {
        string from = _byId[e.From].Name;
        if (e.Kind == "dock") return $"the translocator at the dock in {from}";
        if (e.Kind == "portal")
            return e.From.Equals("timorous", StringComparison.OrdinalIgnoreCase) ? "a firepot in Timorous Deep's portal room — one way"
                : e.Label.Contains("(click)", StringComparison.OrdinalIgnoreCase) ? $"click the way in, in {from}" : $"the portal in {from}";
        return e.X is null ? $"the zone line in {from} — its spot is not on the map" : $"the zone line in {from}";
    }

    /// <summary>
    /// Every way worth showing, best first: the walk, and one route per port that could open it (a
    /// port is cast where you stand, so it is always the first step). Same zone = an empty route.
    /// </summary>
    public List<Route> Plan(Zone from, Zone to, Options o)
    {
        var routes = new List<Route>();
        if (Ground(from.Id, null, to.Id, o) is { } g) routes.Add(new Route(g.Steps, g.Seconds));
        if (from.Id.Equals(to.Id, StringComparison.OrdinalIgnoreCase)) return routes;

        void Jump(string kind, Zone land, (double X, double Y)? at, string how, double castSec)
        {
            if (land.Id.Equals(from.Id, StringComparison.OrdinalIgnoreCase)) return;
            if (Ground(land.Id, at, to.Id, o) is not { } rest) return;
            if (land.Leaf && rest.Steps.Count > 0) return;
            if (rest.Steps.Any(s => s.To.Id.Equals(from.Id, StringComparison.OrdinalIgnoreCase))) return; // a port that walks you back here is no way
            var steps = new List<Step> { new(kind, from, land, how, null, castSec + ZoneSec) };
            steps.AddRange(rest.Steps);
            routes.Add(new Route(steps, castSec + ZoneSec + rest.Seconds));
        }
        if (o.UsePorts)
            foreach (var p in PortsFor(o.Classes, o.Level, o.Leveled))
                if (ById(p.Zone) is { } land) Jump("port", land, (p.X, p.Y), $"cast {p.Spell} · {p.Cls} {p.Level}", p.CastSec);
        if (o.GateZone.Length > 0 && ById(o.GateZone) is { } bind) Jump("gate", bind, null, "cast Gate — your bind point", 5);

        double Cost(Route r) => o.Quickest ? r.Seconds : r.Hops * 1e6 + r.Seconds;
        return routes.OrderBy(Cost).ToList();
    }

    /// <summary>Zone crossings on foot and by dock between two zones, -1 = no way — the search list's "4 zones away".</summary>
    public int HopsBetween(Zone from, Zone to) =>
        Ground(from.Id, null, to.Id, new Options { Quickest = false }) is { } g ? g.Steps.Count : -1;

    /// <summary>"≈ 8 min" / "≈ 40 s".</summary>
    public static string TimeText(double seconds) =>
        seconds < 55 ? $"≈ {Math.Max(5, Math.Round(seconds / 5) * 5):0} s" : $"≈ {Math.Max(1, Math.Round(seconds / 60)):0} min";

    // ---- what the page remembers ----------------------------------------------------------------

    /// <summary>travel-view.json: the bind zone the log last named, the last destinations, the switches.</summary>
    public sealed class Memory
    {
        public string BindZone { get; set; } = "";
        public List<string> Recent { get; set; } = new();
        public bool UsePorts { get; set; } = true;
        public bool UseDocks { get; set; } = true;
        public bool UseGate { get; set; }
        public bool Quickest { get; set; } = true;
        /// <summary>
        /// Class → the highest level it was seen at (a /who in that combo), or <see cref="ByHand"/> when
        /// the owner ticked it on the page. A levelled druid's or wizard's ports are cast in every combo.
        /// </summary>
        public Dictionary<string, int> Leveled { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>A class ticked by hand: every port of it counts.</summary>
        public const int ByHand = 99;

        private string? _path;

        /// <summary>What /who says you are now: each class is remembered at its highest level. True when something was new.</summary>
        public bool Learn(IEnumerable<string> classes, int level)
        {
            if (level <= 0) return false;
            bool changed = false;
            foreach (string c in classes)
                if (c.Length == 3 && (!Leveled.TryGetValue(c, out int was) || was < level)) { Leveled[c.ToUpperInvariant()] = level; changed = true; }
            if (changed) Save();
            return changed;
        }

        public static Memory Load(string? path)
        {
            Memory m = new();
            try { if (path is not null && File.Exists(path)) m = JsonSerializer.Deserialize<Memory>(File.ReadAllText(path)) ?? new Memory(); }
            catch (Exception ex) { Log.Warn("travel-view.json unreadable: " + ex.Message); }
            m._path = path;
            m.Leveled = new Dictionary<string, int>(m.Leveled ?? new(), StringComparer.OrdinalIgnoreCase);
            return m;
        }

        public void Save()
        {
            if (_path is null) return;
            try { File.WriteAllText(_path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })); }
            catch (Exception ex) { Log.Warn("travel-view.json not saved: " + ex.Message); }
        }

        public void Visit(string zoneId)
        {
            Recent.RemoveAll(r => r.Equals(zoneId, StringComparison.OrdinalIgnoreCase));
            Recent.Insert(0, zoneId);
            if (Recent.Count > 6) Recent.RemoveRange(6, Recent.Count - 6);
            Save();
        }

        private static readonly Regex Stamp = new(@"^\[.+?\]\s?", RegexOptions.Compiled);

        /// <summary>
        /// The log on your bind point: "Bind Point: East Freeport" names it, "You feel yourself bind to
        /// the area." binds you where you stand. True when the bind zone changed.
        /// </summary>
        public bool ProcessLine(string rawLine, string currentZone)
        {
            string body = Stamp.Replace(rawLine, "", 1).TrimEnd();
            string? zone = body.StartsWith("Bind Point: ", StringComparison.Ordinal) ? body["Bind Point: ".Length..].Trim()
                : body == "You feel yourself bind to the area." ? currentZone : null;
            if (string.IsNullOrWhiteSpace(zone) || zone.Equals(BindZone, StringComparison.OrdinalIgnoreCase)) return false;
            BindZone = zone;
            Save();
            return true;
        }
    }
}
