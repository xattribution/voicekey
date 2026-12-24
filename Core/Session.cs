namespace Voicekey;

/// Something that turns audio into text.
public delegate string Hear(float[] pcm);
/// Rewrites a transcript the way the speaker meant to type it. Null when it could not.
public delegate Task<string?> Clean(string text, CancellationToken stop);

/// One dictation: audio comes in, the text field follows along, and a final pass fixes it.
public sealed class Session(Hear fast, Hear careful, Clean? clean, IKeys keys)
{
    public const int Rate = 16000;
    const int Quiet = Rate * 6 / 10;      // a pause this long can end a stretch
    const int Shortest = Rate * 6;        // but only once the stretch is this long
    const int Longest = Rate * 24;        // past this, cut at the quietest recent moment

    readonly object _gate = new();
    readonly List<float> _audio = [];
    readonly List<Task<string>> _done = [];
    readonly List<string> _doneLive = [];
    readonly Typist _typist = new(keys);
    readonly SemaphoreSlim _news = new(0);
    readonly SemaphoreSlim _carefulTurn = new(1);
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
            var text = await Task.Run(() => fast(now), stop);
            if (_stopping) break;
            _typist.Live(Text.Join([.. _doneLive, text]));
            int cut = CutPoint(now);
            if (cut <= 0) continue;
            Close(now[..cut], cut == now.Length ? text : await Task.Run(() => fast(now[..cut]), stop));
            lock (_gate) _audio.RemoveRange(0, cut);
            heard = 0;
        }
        if (Aborted) return;
        polishing?.Invoke();
        float[] rest; lock (_gate) rest = [.. _audio];
        if (Loud(rest) > 0) Close(rest, "");
        var parts = await Task.WhenAll(_done);
        var accurate = Text.Join(parts);
        Result = accurate.Length > 0 ? accurate : _typist.Shown;
        if (stop.IsCancellationRequested) return;
        // The careful transcript goes in at once; the cleanup follows when it is ready.
        _typist.Final(Result);
        if (clean is null || Aborted || Text.Words(Result).Length < 3) return;
        var tidy = await clean(Result, stop);
        if (tidy is null || stop.IsCancellationRequested) return;
        tidy = Text.OneLine(tidy);
        if (!Text.SameMessage(Result, tidy)) return;
        Result = tidy;
        _typist.Final(tidy);
    }

    /// A finished stretch gets its careful transcript in the background, while the next one is spoken.
    void Close(float[] pcm, string live)
    {
        _doneLive.Add(live);
        _done.Add(Task.Run(async () =>
        {
            await _carefulTurn.WaitAsync();
            try { return careful(pcm); } finally { _carefulTurn.Release(); }
        }));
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

    int CutPoint(float[] a)
    {
        if (a.Length < Shortest) return 0;
        if (Level(a, a.Length - Quiet, a.Length) < _floor && Levels(a[^Quiet..]).Count(x => x > _floor) <= 2) return a.Length - Quiet / 2;
        if (a.Length < Longest) return 0;
        // No pause in sight: the quietest 200 ms of the last ten seconds, short of the very end.
        var l = Levels(a); int best = l.Length - 50; float low = float.MaxValue;
        for (int i = l.Length - 500; i < l.Length - 50; i++) { float s = 0; for (int k = 0; k < 10; k++) s += l[i + k]; if (s < low) { low = s; best = i + 5; } }
        return best * Hop;
    }
}
