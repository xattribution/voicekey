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

    /// Puts the speaker's own terms in their spelling: "true NAS" becomes "TrueNAS", and
    /// "spaceback" becomes "SPACEPAC". A near miss counts only in long terms.
    public static string Spell(string s, IReadOnlyList<string> terms)
    {
        if (terms.Count == 0) return s;
        var words = Words(s).ToList();
        foreach (var term in terms.OrderByDescending(t => t.Length))
        {
            var want = Bare(term); if (want.Length < 2) continue;
            for (int i = 0; i < words.Count; i++)
            {
                for (int n = Math.Min(4, words.Count - i); n >= 1; n--)
                {
                    var span = words.GetRange(i, n);
                    // A comma or full stop inside means these are separate things.
                    if (span.Take(n - 1).Any(w => !char.IsLetterOrDigit(w[^1]))) continue;
                    var said = string.Concat(span.Select(Bare)); var tail = "";
                    if (said != want && said == want + "s" && span[^1].Contains('\'')) { tail = "'s"; said = want; }
                    if (said != want && !(want.Length >= 7 && said.Length >= 6 && said[0] == want[0] && Distance(said, want) <= (n == 1 && want.Length >= 8 ? 2 : 1))) continue;
                    var first = span[0]; var last = span[^1];
                    var before = first[..first.TakeWhile(c => !char.IsLetterOrDigit(c)).Count()];
                    var after = last[(last.Length - last.Reverse().TakeWhile(c => !char.IsLetterOrDigit(c)).Count())..];
                    words.RemoveRange(i, n); words.Insert(i, before + term + tail + after);
                    break;
                }
            }
        }
        return string.Join(" ", words);
    }

    static int Distance(string a, string b)
    {
        var d = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int diag = d[0]; d[0] = i;
            for (int j = 1; j <= b.Length; j++) { int t = d[j]; d[j] = Math.Min(diag + (a[i - 1] == b[j - 1] ? 0 : 1), Math.Min(d[j], d[j - 1]) + 1); diag = t; }
        }
        return d[b.Length];
    }

    static readonly HashSet<string> Small = [.. "a an and are as at be been but by can could did do does for from get go had has have he her here him his how if in is it its let make my not of on or our out put send set she should so some that the their them then there these they this those to too up us use was we were what when where which who why will with would you your".Split(' ')];

    /// The sentence without the marked words, with its commas, full stops and capitals mended.
    public static string Without(string[] words, bool[] gone)
    {
        var kept = new List<string>(); string dropped = ""; bool first = false; // first: the dropped words began a sentence
        static bool Ends(string w) => w.TrimEnd('"', '\'', ')') is { Length: > 0 } t && t[^1] is '.' or '!' or '?';
        for (int i = 0; i < words.Length; i++)
        {
            if (gone[i]) { if (dropped == "") first = kept.Count == 0 || Ends(kept[^1]); dropped = words[i]; continue; }
            var w = words[i];
            if (dropped != "")
            {
                if (first) { if (char.IsLower(w[0]) && !w.Contains('@')) w = char.ToUpper(w[0]) + w[1..]; }
                else
                {
                    // Mid-sentence: "at the, uh, at the" loses its comma, and so does a capital the slip caused.
                    if (kept[^1].EndsWith(',') && Small.Contains(Bare(kept[^1]))) kept[^1] = kept[^1].TrimEnd(',');
                    if (Ends(dropped) && Small.Contains(Bare(w))) w = char.ToLower(w[0]) + w[1..];
                }
                dropped = "";
            }
            kept.Add(w);
        }
        // Something dropped at the very end hands its full stop to what is left.
        if (dropped != "" && kept.Count > 0 && Ends(dropped) && !Ends(kept[^1])) kept[^1] = kept[^1].TrimEnd(',', ';', ':') + dropped.TrimEnd('"')[^1];
        return string.Join(" ", kept);
    }
}
