using System.Collections.Concurrent;
using System.Diagnostics;
namespace Voicekey;

/// Turns presses of one key into dictation: hold it to talk, or tap twice to stay on until
/// the next tap. A single tap does nothing.
///
/// Begin comes the moment the key goes down, so no first word is lost. It is followed by
/// Confirm once the press means something, or by Cancel when it was only a tap.
public sealed class Gesture
{
    public const int Hold = 250, Gap = 350;   // ms: a longer press is a hold; a second tap comes within the gap
    public Action Begin = () => { }, Confirm = () => { }, Cancel = () => { };
    public Action<bool> End = _ => { };       // true when a held key was let go

    enum What { Down, Up, Reset }
    enum State { Idle, Pressed, Tapped, Holding, Locked, Leaving }
    readonly BlockingCollection<(What What, long At)> _in = [];

    public Gesture() => new Thread(Loop) { IsBackground = true, Name = "Dictation key" }.Start();
    public void Down() => _in.Add((What.Down, Stopwatch.GetTimestamp()));
    public void Up() => _in.Add((What.Up, Stopwatch.GetTimestamp()));
    /// Dictation ended some other way, or the user did something else with the key down.
    public void Reset() => _in.Add((What.Reset, Stopwatch.GetTimestamp()));

    static double Ms(long from, long to) => Stopwatch.GetElapsedTime(from, to).TotalMilliseconds;

    void Loop()
    {
        var s = State.Idle; long since = 0;
        while (true)
        {
            int limit = s switch { State.Pressed => Hold, State.Tapped => Gap, _ => -1 };
            int wait = limit < 0 ? -1 : (int)Math.Max(0, Math.Ceiling(limit - Ms(since, Stopwatch.GetTimestamp())));
            bool any = _in.TryTake(out var e, wait);
            // Go by when the key moved, not by when this got round to it.
            if (limit >= 0 && (!any || Ms(since, e.At) >= limit))
            {
                if (s == State.Pressed) { s = State.Holding; Confirm(); } else { s = State.Idle; Cancel(); }
                if (!any) continue;
            }
            switch (e.What)
            {
                case What.Down when s == State.Idle: s = State.Pressed; since = e.At; Begin(); break;
                case What.Down when s == State.Tapped: s = State.Locked; Confirm(); break;
                case What.Down when s == State.Locked: s = State.Leaving; End(false); break;
                case What.Up when s == State.Pressed: s = State.Tapped; since = e.At; break;
                case What.Up when s == State.Holding: s = State.Idle; End(true); break;
                case What.Up when s == State.Leaving: s = State.Idle; break;
                case What.Reset when s is State.Pressed or State.Tapped: Cancel(); s = s == State.Pressed ? State.Leaving : State.Idle; break;
                case What.Reset when s == State.Holding: s = State.Leaving; break;
                case What.Reset when s == State.Locked: s = State.Idle; break;
            }
        }
    }
}
