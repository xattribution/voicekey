namespace Voicekey;

/// Something that turns audio into text.
public delegate string Hear(float[] pcm);

/// One dictation: audio comes in, the text field follows along, and a final pass fixes it.
public sealed class Session(Hear hear, Func<string, string> neat, IKeys keys)
{
    public const int Rate = 16000;
    const int Quiet = Rate * 6 / 10;      // a pause this long can end a stretch
    const int Shortest = Rate * 20;       // but only once the stretch is this long: context is accuracy
    const int Longest = Rate * 50;        // past this, cut at the quietest recent moment

    readonly object _gate = new();
    readonly List<float> _audio = [];
    readonly List<string> _done = [];
    readonly Typist _typist = new(keys);
    readonly SemaphoreSlim _news = new(0);
    volatile bool _stopping;
    float _floor = 0.004f;

    public bool Aborted => _typist.Broken;
    public string Shown => _typist.Shown;
    public string Result { get; private set; } = "";

    public void Feed(ReadOnlySpan<float> pcm)
    {
        lock (_gate) foreach (var x in pcm) _audio.Add(x);
        if (_news.CurrentCount == 0) _news.Release();
    }

    public void Stop() { _stopping = true; _news.Release(); }

    public async Task Run(Action? polishing = null, CancellationToken stop = default)
    {
        int heard = 0;
        while (!_stopping && !stop.IsCancellationRequested && !Aborted)
        {
            await _news.WaitAsync(stop);
            float[] now; lock (_gate) now = [.. _audio];
            if (_stopping || now.Length - heard < Rate / 12) continue;
            heard = now.Length;
            if (Loud(now) == 0)
            {
                // Nothing said yet: keep only the last second, so silence never piles up.
                if (now.Length > Rate * 3) { lock (_gate) _audio.RemoveRange(0, now.Length - Rate); heard = 0; }
                continue;
            }
            var began = System.Diagnostics.Stopwatch.GetTimestamp();
            var text = await Task.Run(() => hear(now), stop);
            // On a slow PC shorter stretches keep the text close behind the voice.
            bool slow = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds > 400;
            if (_stopping) break;
            _typist.Live(neat(Text.Join([.. _done, text])));
            int cut = CutPoint(now, slow);
            if (cut <= 0) continue;
            var closed = await Task.Run(() => hear(now[..cut]), stop);
            _done.Add(closed);
            lock (_gate) _audio.RemoveRange(0, cut);
            heard = 0;
        }
        if (Aborted) return;
        polishing?.Invoke();
        float[] rest; lock (_gate) rest = [.. _audio];
        if (Loud(rest) > 0) _done.Add(await Task.Run(() => hear(rest), stop));
        var accurate = neat(Text.Join(_done));
        Result = accurate.Length > 0 ? accurate : _typist.Shown;
        if (stop.IsCancellationRequested) return;
        _typist.Final(Result);
    }

    static float Level(float[] a, int from, int to)
    {
        double s = 0; for (int i = from; i < to; i++) s += a[i] * (double)a[i];
        return (float)Math.Sqrt(s / Math.Max(1, to - from));
    }

    const int Hop = Rate / 50;
    /// How many 20 ms frames hold speech-level sound. Also tracks the room's noise.
    int Loud(float[] a)
    {
        var levels = Levels(a); if (levels.Length < 5) return 0;
        var sorted = levels.Order().ToArray();
        _floor = Math.Clamp(sorted[levels.Length / 10] * 3f, 0.003f, 0.03f);
        int n = levels.Count(x => x > _floor);
        return n >= 6 ? n : 0;
    }
    static float[] Levels(float[] a)
    {
        var l = new float[a.Length / Hop];
        for (int i = 0; i < l.Length; i++) l[i] = Level(a, i * Hop, (i + 1) * Hop);
        return l;
    }

    int CutPoint(float[] a, bool slow)
    {
        if (a.Length < (slow ? Shortest / 3 : Shortest)) return 0;
        if (Level(a, a.Length - Quiet, a.Length) < _floor && Levels(a[^Quiet..]).Count(x => x > _floor) <= 2) return a.Length - Quiet / 2;
        if (a.Length < (slow ? Longest / 2 : Longest)) return 0;
        // No pause in sight: the quietest 200 ms of the last fifteen seconds, short of the very end.
        var l = Levels(a); int best = l.Length - 50; float low = float.MaxValue;
        for (int i = l.Length - 750; i < l.Length - 50; i++) { float s = 0; for (int k = 0; k < 10; k++) s += l[i + k]; if (s < low) { low = s; best = i + 5; } }
        return best * Hop;
    }
}
