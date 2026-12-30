using System.IO;
using System.Text;

namespace EQLOverlay.Services;

/// <summary>Where a day begins in a log file (30 Dec). The startup catch-up replays
/// TODAY's lines; reading a 400 MB log from its first line to find them took the
/// time. A log is written in time order, so the day's start is found by halving.
/// The answer is a place AT OR BEFORE the day's first line — never after it — and
/// may be in the middle of a line: the reader drops the first line it reads there
/// (unless the place is 0) and still checks every line's date.</summary>
public static class LogDay
{
    public delegate bool LineTime(string line, out DateTime time);

    /// <summary>How close the search goes before it stops halving.</summary>
    public const int Window = 64 * 1024;

    public static long StartOf(Stream fs, DateTime day, LineTime parse)
    {
        long lo = 0, hi = fs.Length;
        var buf = new byte[16 * 1024];
        while (hi - lo > Window)
        {
            long mid = lo + (hi - lo) / 2;
            fs.Seek(mid, SeekOrigin.Begin);
            int n = fs.Read(buf, 0, buf.Length);
            bool? before = null;
            int at = Array.IndexOf(buf, (byte)10, 0, n);          // the rest of a line we landed in
            while (at >= 0 && at + 1 < n)
            {
                int end = Array.IndexOf(buf, (byte)10, at + 1, n - at - 1);
                if (end < 0) break;
                string line = Encoding.UTF8.GetString(buf, at + 1, end - at - 1).TrimEnd((char)13);
                if (parse(line, out var t)) { before = t.Date < day.Date; break; }
                at = end;
            }
            // A stretch with no readable clock says nothing: look earlier, never later.
            if (before == true) lo = mid; else hi = mid;
        }
        return lo;
    }
}
