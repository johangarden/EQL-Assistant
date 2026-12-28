using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EQLOverlay.Services;

/// <summary>
/// ONE CHARACTER, SEVERAL NAMES (26 Dec — the game added aliases): each name writes its own
/// <c>eqlog_&lt;name&gt;_&lt;server&gt;.txt</c> and its own /outputfile dumps, and /who shows the alias as a
/// real character. The profile is the owner's list of names that are one character: a MAIN name
/// (where the per-character settings live) and its aliases, all on one server. A name the owner
/// said is another character is remembered so the question is asked once.
///
/// What a listed name shares: per-character keys (BiS priorities, reincarnation plan, tool picks,
/// last stance / classes, known pets) go through <see cref="Main"/>; the dump finders take the
/// newest dump of any of <see cref="Names"/>; a reparse replays <see cref="OtherLogs"/> too. The
/// LIVE self name stays the followed log's own — the lines inside say the alias.
/// <c>aliases.json</c> in the config folder; <see cref="Current"/> is the app's one instance (an
/// empty profile until the main window loads it — every name is then only itself).
/// </summary>
public sealed class CharacterProfile
{
    public static CharacterProfile Current { get; set; } = new(null);

    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly Regex LogNameRx = new(@"^eqlog_(?<name>[A-Za-z]+)_(?<server>[A-Za-z0-9]+)\.txt$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex NameRx = new(@"^[A-Za-z]{2,30}$", RegexOptions.Compiled);

    private readonly string? _path;
    private readonly List<string> _aliases = new();
    private readonly HashSet<string> _declined = new(Cmp);

    public string MainName { get; private set; } = "";
    public string Server { get; private set; } = "";
    public IReadOnlyList<string> Aliases => _aliases;
    public IReadOnlyCollection<string> Declined => _declined;

    /// <summary>The list of names changed (an alias added or removed).</summary>
    public event Action? Changed;

    private sealed class FileModel
    {
        public string Main { get; set; } = "";
        public string Server { get; set; } = "";
        public List<string> Aliases { get; set; } = new();
        public List<string> NotAliases { get; set; } = new();
    }

    public CharacterProfile(string? path)
    {
        _path = path;
        try
        {
            if (path is null || !File.Exists(path)) return;
            var m = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(path), JsonOpts);
            if (m is null) return;
            MainName = (m.Main ?? "").Trim();
            Server = (m.Server ?? "").Trim();
            foreach (string a in m.Aliases ?? new())
                if (NameRx.IsMatch(a.Trim()) && !Cmp.Equals(a.Trim(), MainName) && !_aliases.Contains(a.Trim(), Cmp)) _aliases.Add(a.Trim());
            foreach (string d in m.NotAliases ?? new())
                if (d.Trim().Length > 0) _declined.Add(d.Trim());
        }
        catch { /* unreadable file: an empty profile, every name is itself */ }
    }

    private void Save()
    {
        if (_path is null) return;
        try
        {
            File.WriteAllText(_path, JsonSerializer.Serialize(new FileModel
            {
                Main = MainName, Server = Server, Aliases = _aliases.ToList(),
                NotAliases = _declined.OrderBy(x => x, Cmp).ToList(),
            }, JsonOpts));
        }
        catch { /* best-effort */ }
    }

    /// <summary>Is this one of the profile's names — the main one or an alias?</summary>
    public bool IsMine(string name) =>
        MainName.Length > 0 && name.Length > 0 && (Cmp.Equals(name, MainName) || _aliases.Contains(name, Cmp));

    /// <summary>The name the per-character settings live under: the main name for an alias, else the name itself.</summary>
    public string Main(string name) => IsMine(name) ? MainName : name;

    /// <summary>Every name of the character <paramref name="name"/> belongs to — main first.</summary>
    public IReadOnlyList<string> Names(string name)
    {
        if (IsMine(name)) return new[] { MainName }.Concat(_aliases).ToList();
        return name.Length > 0 ? new[] { name } : Array.Empty<string>();
    }

    public bool SameCharacter(string a, string b) => a.Length > 0 && Cmp.Equals(Main(a), Main(b));

    public bool IsDeclined(string name) => _declined.Contains(name);

    /// <summary>A followed log under a name nobody has ruled on yet, on the main name's server: worth one question.</summary>
    public bool ShouldAsk(string name, string server) =>
        MainName.Length > 0 && name.Length > 0 && !IsMine(name) && !_declined.Contains(name)
        && Server.Length > 0 && Cmp.Equals(server, Server);

    /// <summary>The first followed log names the main character: the name with the LARGEST log on that
    /// server (the app may first start while an alias is being played — its log is the young one).</summary>
    public bool EnsureMain(string followedLog)
    {
        if (MainName.Length > 0) return false;
        var (name, server) = Parse(followedLog);
        if (name.Length == 0) return false;
        var biggest = Candidates(Path.GetDirectoryName(followedLog) ?? "")
            .Where(c => Cmp.Equals(c.Server, server)).OrderByDescending(c => c.Bytes).FirstOrDefault();
        MainName = biggest?.Name ?? name;
        Server = server;
        Save();
        return true;
    }

    /// <summary>List a name as an alias. False for the main name, a name already listed, or one that is no name.</summary>
    public bool Add(string name)
    {
        name = (name ?? "").Trim();
        if (MainName.Length == 0 || !NameRx.IsMatch(name) || IsMine(name)) return false;
        _declined.Remove(name);
        _aliases.Add(name);
        Save();
        Changed?.Invoke();
        return true;
    }

    public bool Remove(string name)
    {
        int ix = _aliases.FindIndex(a => Cmp.Equals(a, name));
        if (ix < 0) return false;
        _aliases.RemoveAt(ix);
        Save();
        Changed?.Invoke();
        return true;
    }

    /// <summary>"No, another character": never ask about this name again.</summary>
    public void Decline(string name)
    {
        if (name.Trim().Length > 0 && _declined.Add(name.Trim())) Save();
    }

    // "Outputfile Complete: Thorrak_paineel-Inventory.txt" — the game's own word for the name being
    // played, printed into the log the /outputfile was typed in (147 of them in the rig log).
    private static readonly Regex DumpDoneRx = new(
        @"\] Outputfile Complete: (?<name>[A-Za-z]+)_(?<server>[A-Za-z0-9]+)-(?:Inventory|Achievements|[A-Z]{2,3}-Factions)\.txt\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>THE LOG PROVES AN ALIAS (owner, 28 Dec: "/who and the dumps do not take the alias into
    /// account"): a dump written from the followed character's own log under ANOTHER name, same server,
    /// is that character under an alias — nobody else can type /outputfile into your log. The name is
    /// listed at once (a "no, another character" yields to the log). Returns the name added, else null.</summary>
    public string? LearnFromDump(string line, string followedName, string followedServer)
    {
        if (MainName.Length == 0 || !IsMine(followedName) || line.IndexOf("] Outputfile Complete: ", StringComparison.Ordinal) < 0) return null;
        var m = DumpDoneRx.Match(line);
        if (!m.Success || !Cmp.Equals(m.Groups["server"].Value, followedServer) || !Cmp.Equals(followedServer, Server)) return null;
        string name = m.Groups["name"].Value;
        return !IsMine(name) && Add(name) ? name : null;
    }

    /// <summary>The logs of the followed character's OTHER names, next to the followed log.</summary>
    public List<string> OtherLogs(string followedLog)
    {
        var (name, server) = Parse(followedLog);
        string dir = Path.GetDirectoryName(followedLog) ?? "";
        var list = new List<string>();
        if (name.Length == 0 || dir.Length == 0) return list;
        foreach (string n in Names(name))
        {
            if (Cmp.Equals(n, name)) continue;
            string p = Path.Combine(dir, $"eqlog_{n}_{server}.txt");
            if (File.Exists(p)) list.Add(p);
        }
        return list;
    }

    /// <summary>"eqlog_Thorrak_paineel.txt" → ("Thorrak", "paineel"); ("", "") for anything else (a merged copy's stamp included).</summary>
    public static (string Name, string Server) Parse(string logPath)
    {
        var m = LogNameRx.Match(Path.GetFileName(logPath ?? ""));
        return m.Success ? (m.Groups["name"].Value, m.Groups["server"].Value) : ("", "");
    }

    public sealed record Candidate(string Name, string Server, string Path, long Bytes, DateTime LastWrite);

    /// <summary>Every character name the log folder holds a log for, newest first.</summary>
    public static List<Candidate> Candidates(string logDir)
    {
        var list = new List<Candidate>();
        try
        {
            if (logDir.Length == 0 || !Directory.Exists(logDir)) return list;
            foreach (string p in Directory.EnumerateFiles(logDir, "eqlog_*.txt"))
            {
                var (n, s) = Parse(p);
                if (n.Length == 0) continue;
                var fi = new FileInfo(p);
                list.Add(new Candidate(n, s, p, fi.Length, fi.LastWriteTime));
            }
        }
        catch { /* an unreadable folder lists nothing */ }
        return list.OrderByDescending(c => c.LastWrite).ToList();
    }
}
