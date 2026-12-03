namespace EQLOverlay.Services;

/// <summary>
/// Identical lines in one second (owner, 3 Dec: "when turning in 4 items at a time … it only catches 1 of 4
/// faction hits"). The log's clock ticks in whole seconds, so a four-item hand-in prints four lines nothing
/// tells apart — and neither do two of the same item off one corpse, or a stack bought twice. Every replay-safe
/// reader used to dedupe by "second + what the line says" and kept one of them.
///
/// The n-th identical line of a second IS a line of its own. A reader of the log (the live feed, or a replay —
/// two readers of the same file, each in the file's order) keeps one of these and asks <see cref="Next"/> which
/// of the second's identical lines it holds; the consumer records it only when it has fewer than that many on
/// file. A replay then adds nothing the live feed counted, and a group one reader saw half of is made whole by
/// the other. <see cref="Pass"/> takes every line the reader sees, whatever it says: a new second ends the
/// count, so a second pass over the same lines starts from one again.
/// </summary>
internal sealed class SecondRun
{
    private DateTime _at;
    private readonly Dictionary<string, int> _seen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The reader stands on a line of this second.</summary>
    public void Pass(DateTime at)
    {
        if (at == _at) return;
        _at = at;
        if (_seen.Count > 0) _seen.Clear();
    }

    /// <summary>1 for the first line saying <paramref name="what"/> in this second, 2 for the next…</summary>
    public int Next(DateTime at, string what)
    {
        Pass(at);
        return _seen[what] = _seen.GetValueOrDefault(what) + 1;
    }
}
