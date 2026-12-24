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

    [GeneratedRegex(@"(?<=^|[.?!]\s)(?:u+m+|u+h+|e+r+m+|h+m+)(?:[,.]\s*|\s+|$)", RegexOptions.IgnoreCase)] private static partial Regex Opening();
    [GeneratedRegex(@",?\s+(?:u+m+|u+h+|e+r+m+|h+m+)\b(?!-),?(?=\s|$|[.?!])", RegexOptions.IgnoreCase)] private static partial Regex Middle();
    // The same one to four words twice in a row. "that that" and "had had" are often meant.
    [GeneratedRegex(@"\b((?:[\w']+[, ]+){0,3}?[\w']+)(?:,? +\1\b)+", RegexOptions.IgnoreCase)] private static partial Regex Repeats();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();

    /// Drops ums, uhs and stutters, and nothing else.
    public static string Tidy(string s)
    {
        s = Middle().Replace(Opening().Replace(s, ""), "");
        s = Repeats().Replace(s, m => Meant(m.Groups[1].Value) || m.Groups[1].Value.Any(char.IsDigit) ? m.Value : m.Groups[1].Value);
        s = Spaces().Replace(s, " ").Trim().TrimStart(',', ' ');
        // If the first word went, the next one takes its capital.
        return s.Length > 0 && char.IsLower(s[0]) ? char.ToUpper(s[0]) + s[1..] : s;
    }
    static readonly HashSet<string> Doubles = ["that", "had", "very", "really", "so", "no", "yes", "bye", "ha", "knock", "many", "much", "long", "far", "way", "never", "again", "more", "please", "go", "night", "there", "ok", "okay"];
    static bool Meant(string w) => Doubles.Contains(w.ToLowerInvariant());
}
