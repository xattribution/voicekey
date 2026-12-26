using System.Globalization;
namespace Voicekey;

public enum Move { Left, Right, Back, Type, Rest }
/// One thing to do at the keyboard: a key pressed `Count` times, a text to type, or a rest in ms.
public readonly record struct Step(Move Move, int Count = 0, string Text = "");

public interface IKeys
{
    /// Does these steps in order. False when the target is no longer safe to type into.
    bool Do(IReadOnlyList<Step> steps);
    /// Whether arrow keys only move the text cursor here. In a spreadsheet cell they leave the cell.
    bool Arrows { get; }
    /// How long one key press takes here, in ms. Other programs that watch the keyboard slow it down.
    double KeyTime { get; }
}

/// Keeps what is on screen equal to the latest text. It changes only the words that differ,
/// so a fix near the start never wipes what comes after it.
public sealed class Typist(IKeys keys)
{
    // How far back a correction can be made in the time given, there and back again.
    int Reach(double ms, int least, int most) => (int)Math.Clamp(ms / 2 / Math.Max(0.05, keys.KeyTime), least, most);
    /// While the user talks, corrections stay close. Older ones wait for the end.
    int LiveReach => Reach(200, 90, 300);
    /// At the end, a comma or capital that would take longer than this is left alone.
    int SmallReach => Reach(900, 150, 3000);

    public string Shown { get; private set; } = "";
    public bool Broken { get; private set; }

    public void Live(string target) => Apply(Text.KeepSettled(Shown, target, LiveReach), 0);
    public void Final(string target) => Apply(Text.KeepSmall(Shown, target, SmallReach), 12);

    void Apply(string target, int rest)
    {
        if (Broken || target == Shown) return;
        var steps = keys.Arrows ? InPlace(Shown, target, rest) : Tail(Shown, target);
        if (keys.Do(steps)) Shown = target; else Broken = true;
    }

    // One key press moves over one visible character, however many UTF-16 units it takes.
    static int Seen(ReadOnlySpan<char> s) { int n = 0; while (s.Length > 0) { s = s[StringInfo.GetNextTextElementLength(s)..]; n++; } return n; }

    static List<Step> Tail(string old, string now)
    {
        int same = Text.CommonPrefix(old, now); var steps = new List<Step>();
        if (same < old.Length) steps.Add(new(Move.Back, Seen(old.AsSpan(same))));
        if (same < now.Length) steps.Add(new(Move.Type, 0, now[same..]));
        return steps;
    }

    static List<Step> InPlace(string old, string now, int rest)
    {
        var edits = Text.Edits(old, now);
        if (edits.Count == 0) return [];
        var steps = new List<Step>(); int at = old.Length;
        // Last one first, so the places of the earlier ones stay true.
        for (int i = edits.Count - 1; i >= 0; i--)
        {
            var (from, to, text) = edits[i];
            if (to < at) steps.Add(new(Move.Left, Seen(old.AsSpan(to, at - to))));
            if (to > from) steps.Add(new(Move.Back, Seen(old.AsSpan(from, to - from))));
            if (text.Length > 0) steps.Add(new(Move.Type, 0, text));
            at = from;
            // The cursor now sits after the new text, which is where `from` was.
            if (text.Length > 0 && i > 0) steps.Add(new(Move.Left, Seen(text)));
            if (rest > 0 && i > 0) steps.Add(new(Move.Rest, rest));
        }
        // Back to the end of the text.
        var (f, t0, first) = edits[0];
        int back = Seen(now) - Seen(now.AsSpan(0, f)) - Seen(first);
        if (back > 0) steps.Add(new(Move.Right, back));
        return steps;
    }
}
