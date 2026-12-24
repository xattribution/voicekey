using System.Globalization;
namespace Voicekey;

public interface IKeys
{
    /// Removes this many characters behind the cursor, then types the text.
    /// Returns false when the target is no longer safe to type into.
    bool Edit(int backspaces, string text);
}

/// Keeps what is on screen equal to the latest text, with the fewest keystrokes.
public sealed class Typist(IKeys keys)
{
    /// Live corrections reach back this far. Older words wait for the final pass,
    /// so a changed comma at the start never retypes a whole paragraph mid-sentence.
    public const int LiveReach = 90;

    public string Shown { get; private set; } = "";
    public bool Broken { get; private set; }

    public void Live(string target) => Apply(Text.KeepSettled(Shown, target, LiveReach));
    public void Final(string target) => Apply(target);

    void Apply(string target)
    {
        if (Broken || target == Shown) return;
        int same = Text.CommonPrefix(Shown, target);
        // One backspace removes one visible character, however many UTF-16 units it takes.
        int back = new StringInfo(Shown[same..]).LengthInTextElements;
        if (keys.Edit(back, target[same..])) Shown = target; else Broken = true;
    }
}
