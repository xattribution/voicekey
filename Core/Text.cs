using System.Text;
using System.Text.RegularExpressions;
namespace Voicekey;

public static partial class Text
{
    public static int CommonPrefix(string a, string b)
    {
        int n = Math.Min(a.Length, b.Length), i = 0;
        while (i < n && a[i] == b[i]) i++;
        if (i > 0 && i < Math.Max(a.Length, b.Length) && char.IsHighSurrogate(a[i - 1])) i--;
        return i;
    }

    public static string Join(IEnumerable<string> parts) => string.Join(" ", parts.Select(p => p.Trim()).Where(p => p.Length > 0));

    public static string[] Words(string s) => s.Split((char[])[' ', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries);
    public static string Bare(string w) => new(w.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// The new text, but with words shown more than `reach` characters ago left as they are.
    public static string KeepSettled(string shown, string next, int reach)
    {
        if (shown.Length <= reach || CommonPrefix(shown, next) >= shown.Length - reach) return next;
        int cut = shown.LastIndexOf(' ', shown.Length - reach);
        if (cut <= 0) return next;
        var old = Words(shown[..cut]); var now = Words(next);
        // Align the settled words with a prefix of the new ones: the cheapest prefix wins.
        var row = Enumerable.Range(0, now.Length + 1).ToArray();
        for (int i = 1; i <= old.Length; i++)
        {
            int diag = row[0]; row[0] = i; var o = Bare(old[i - 1]);
            for (int j = 1; j <= now.Length; j++)
            {
                int cost = diag + (o == Bare(now[j - 1]) ? 0 : 1);
                diag = row[j];
                row[j] = Math.Min(cost, Math.Min(row[j], row[j - 1]) + 1);
            }
        }
        int best = 0;
        for (int j = 1; j <= now.Length; j++) if (row[j] < row[best] || row[j] == row[best] && Math.Abs(j - old.Length) < Math.Abs(best - old.Length)) best = j;
        return Join([shown[..cut], string.Join(" ", now[best..])]);
    }

    /// True when a cleanup kept to its job: nothing invented, and not much missing.
    public static bool SameMessage(string heard, string cleaned)
    {
        if (string.IsNullOrWhiteSpace(cleaned)) return false;
        var h = Words(heard).Select(Bare).Where(w => w.Length > 0).ToList();
        var c = Words(cleaned).Select(Bare).Where(w => w.Length > 0).ToList();
        if (h.Count == 0 || c.Count == 0 || cleaned.Length > heard.Length * 1.3 + 12) return false;
        var pool = h.GroupBy(w => w).ToDictionary(g => g.Key, g => g.Count());
        int strange = 0;
        foreach (var w in c)
        {
            if (pool.TryGetValue(w, out var n) && n > 0) { pool[w] = n - 1; continue; }
            // Numbers and joined forms (8443, jared@example.com) are written differently on purpose.
            if (w.Any(char.IsDigit) || h.Count(x => x.Length > 2 && w.Contains(x)) >= 2) continue;
            // So is a small spelling fix.
            if (h.Any(x => Close(x, w))) continue;
            strange++;
        }
        bool digits = c.Any(w => w.Any(char.IsDigit));
        return strange <= Math.Max(1, h.Count / 12) && (digits || h.Count < 8 || c.Count >= h.Count * 0.4);
    }

    static bool Close(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 2 || a.Length < 4) return false;
        var d = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int diag = d[0]; d[0] = i;
            for (int j = 1; j <= b.Length; j++) { int t = d[j]; d[j] = Math.Min(diag + (a[i - 1] == b[j - 1] ? 0 : 1), Math.Min(d[j], d[j - 1]) + 1); diag = t; }
        }
        return d[b.Length] <= Math.Max(1, a.Length / 3);
    }

    [GeneratedRegex(@"</?t>")] private static partial Regex Tags();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    /// Model output made safe to type: one line, no wrapper tags or quotes the speaker never said.
    public static string OneLine(string s) => Spaces().Replace(Tags().Replace(s, ""), " ").Trim();
}
