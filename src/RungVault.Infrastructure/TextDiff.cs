using System.Text;

namespace RungVault.Infrastructure;

public sealed record DiffLine(char Op, string Text, int? A, int? B);
public sealed record DiffHunk(int AStart, int BStart, List<DiffLine> Lines);
public sealed record DiffResult(int Added, int Removed, int Unchanged, bool Identical, List<DiffHunk> Hunks);

public sealed class NotTextException : Exception;
public sealed class TooLargeException(string message) : Exception(message);

/// <summary>Line-by-line comparison of two text files (Myers). Line endings are ignored; binary content is refused.</summary>
public static class TextDiff
{
    public const long MaxBytes = 2 * 1024 * 1024;
    private const int MaxEdits = 2000; // memory grows with the square of this

    public static string[] ReadLines(Stream s)
    {
        if (s.Length > MaxBytes) throw new TooLargeException($"Files over {MaxBytes / 1024 / 1024} MB cannot be compared.");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        var bytes = ms.ToArray();
        if (Array.IndexOf(bytes, (byte)0) >= 0) throw new NotTextException();
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { text = Encoding.Latin1.GetString(bytes); } // legacy single-byte exports
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        return lines.Length > 0 && lines[^1].Length == 0 ? lines[..^1] : lines;
    }

    public static DiffResult Compare(string[] a, string[] b, int context = 3)
    {
        // Trim the common head and tail: most revisions change a small part of a large file.
        int head = 0;
        while (head < a.Length && head < b.Length && a[head] == b[head]) head++;
        int tail = 0;
        while (tail < a.Length - head && tail < b.Length - head && a[a.Length - 1 - tail] == b[b.Length - 1 - tail]) tail++;
        var ma = a[head..(a.Length - tail)];
        var mb = b[head..(b.Length - tail)];

        var ops = new List<DiffLine>();
        for (var i = 0; i < head; i++) ops.Add(new DiffLine('=', a[i], i + 1, i + 1));
        foreach (var (op, ia, ib) in Myers(ma, mb))
            ops.Add(op == '=' ? new DiffLine('=', ma[ia], head + ia + 1, head + ib + 1)
                  : op == '-' ? new DiffLine('-', ma[ia], head + ia + 1, null)
                  : new DiffLine('+', mb[ib], null, head + ib + 1));
        for (var i = 0; i < tail; i++)
            ops.Add(new DiffLine('=', a[a.Length - tail + i], a.Length - tail + i + 1, b.Length - tail + i + 1));

        int added = ops.Count(o => o.Op == '+'), removed = ops.Count(o => o.Op == '-');
        var hunks = new List<DiffHunk>();
        // Position (1-based) in each file of every operation, so hunks made only of additions or removals still know where they start.
        var aPos = new int[ops.Count]; var bPos = new int[ops.Count];
        int an = 1, bn = 1;
        for (var i = 0; i < ops.Count; i++) { aPos[i] = an; bPos[i] = bn; if (ops[i].Op != '+') an++; if (ops[i].Op != '-') bn++; }
        var keep = new bool[ops.Count];
        for (var i = 0; i < ops.Count; i++)
            if (ops[i].Op != '=') for (var j = Math.Max(0, i - context); j <= Math.Min(ops.Count - 1, i + context); j++) keep[j] = true;
        for (var i = 0; i < ops.Count; i++)
        {
            if (!keep[i]) continue;
            var start = i;
            while (i < ops.Count && keep[i]) i++;
            var lines = ops.GetRange(start, i - start);
            hunks.Add(new DiffHunk(aPos[start], bPos[start], lines));
        }
        return new DiffResult(added, removed, ops.Count - added - removed, added + removed == 0, hunks);
    }

    /// <summary>Shortest edit script; gives up past <see cref="MaxEdits"/> and reports the middle as fully replaced.</summary>
    private static List<(char Op, int A, int B)> Myers(string[] a, string[] b)
    {
        int n = a.Length, m = b.Length, max = Math.Min(n + m, MaxEdits);
        var res = new List<(char, int, int)>();
        if (n == 0 || m == 0)
        {
            for (var i = 0; i < n; i++) res.Add(('-', i, 0));
            for (var j = 0; j < m; j++) res.Add(('+', 0, j));
            return res;
        }
        var v = new int[2 * max + 2];
        var trace = new List<int[]>();
        var offset = max;
        for (var d = 0; d <= max; d++)
        {
            trace.Add((int[])v.Clone());
            for (var k = -d; k <= d; k += 2)
            {
                int x = (k == -d || (k != d && v[offset + k - 1] < v[offset + k + 1])) ? v[offset + k + 1] : v[offset + k - 1] + 1;
                int y = x - k;
                while (x < n && y < m && a[x] == b[y]) { x++; y++; }
                v[offset + k] = x;
                if (x >= n && y >= m) return Backtrack(trace, a, b, d, offset);
            }
        }
        for (var i = 0; i < n; i++) res.Add(('-', i, 0));
        for (var j = 0; j < m; j++) res.Add(('+', 0, j));
        return res;
    }

    private static List<(char, int, int)> Backtrack(List<int[]> trace, string[] a, string[] b, int dEnd, int offset)
    {
        var res = new List<(char, int, int)>();
        int x = a.Length, y = b.Length;
        for (var d = dEnd; d > 0; d--)
        {
            var v = trace[d];
            int k = x - y;
            int prevK = (k == -d || (k != d && v[offset + k - 1] < v[offset + k + 1])) ? k + 1 : k - 1;
            int prevX = v[offset + prevK], prevY = prevX - prevK;
            while (x > prevX && y > prevY) { x--; y--; res.Add(('=', x, y)); }
            if (x == prevX) { y--; res.Add(('+', x, y)); } else { x--; res.Add(('-', x, y)); }
        }
        while (x > 0 && y > 0) { x--; y--; res.Add(('=', x, y)); }
        res.Reverse();
        return res;
    }
}
