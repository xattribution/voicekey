namespace Voicekey;

/// Something that turns audio into text.
public delegate string Hear(ReadOnlyMemory<float> pcm);

/// One dictation: audio comes in, the text field follows along, and a final pass fixes it.
public sealed class Session(Hear hear, Func<string, string> neat, IKeys keys)
{
    public const int Rate = 16000;
    const int Quiet = Rate * 6 / 10;      // a pause this long can end a stretch
    const int Shortest = Rate * 16;       // but only once the stretch is this long: context is accuracy
    const int Longest = Rate * 32;        // past this, cut at the quietest recent moment

    const int Pace = Rate * 16 / 100;     // new speech between two readings

    readonly object _gate = new();
    float[] _tape = new float[Rate * 8]; int _length;
    readonly List<string> _done = [];
    readonly Typist _typist = new(keys);
    readonly SemaphoreSlim _news = new(0);
    volatile bool _stopping;
    float _floor = 0.004f;
    string[] _before = [];

    public bool Aborted => _typist.Broken;
    public string Shown => _typist.Shown;
    public string Result { get; private set; } = "";

    public void Feed(ReadOnlySpan<float> pcm)
    {
        lock (_gate)
        {
            // A reader may still hold the old array, so grow into a new one and never move what is there.
            if (_length + pcm.Length > _tape.Length) { var bigger = new float[Math.Max(_tape.Length * 2, _length + pcm.Length)]; _tape.AsSpan(0, _length).CopyTo(bigger); _tape = bigger; }
            pcm.CopyTo(_tape.AsSpan(_length)); _length += pcm.Length;
        }
        if (_news.CurrentCount == 0) _news.Release();
    }

    ReadOnlyMemory<float> Heard() { lock (_gate) return _tape.AsMemory(0, _length); }
    void Forget(int first)
    {
        lock (_gate) { var rest = new float[Math.Max(Rate * 8, _length - first)]; _tape.AsSpan(first, _length - first).CopyTo(rest); _tape = rest; _length -= first; }
    }

    public void Stop() { _stopping = true; _news.Release(); }

    public async Task Run(Action? polishing = null, CancellationToken stop = default)
    {
        int heard = 0, wait = Pace; bool rested = false;
        while (!_stopping && !stop.IsCancellationRequested && !Aborted)
        {
            await _news.WaitAsync(stop);
            var now = Heard();
            if (_stopping || now.Length - heard < wait) continue;
            if (Loud(now.Span) == 0)
            {
                // Nothing said yet: keep only the last second, so silence never piles up.
                heard = now.Length; if (now.Length > Rate * 3) { Forget(now.Length - Rate); heard = 0; }
                continue;
            }
            bool quiet = Silent(now.Span, Quiet);
            if (quiet && rested)
            {
                // Nothing new since the last reading, so let the graphics card rest too.
                heard = now.Length;
                if (Silent(now.Span, Rate * 2)) { await Close(now, now.Length - Quiet, stop); heard = 0; rested = false; }
                continue;
            }
            heard = now.Length;
            var began = System.Diagnostics.Stopwatch.GetTimestamp();
            var text = await Task.Run(() => hear(now), stop);
            var took = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds;
            // Work about a quarter of the time, and leave the rest to other programs.
            wait = Math.Max(Pace, (int)(Math.Min(took * 4, Math.Max(took * 1.2, 0.6)) * Rate));
            rested = quiet;
            if (_stopping) break;
            Show(neat(Text.Join([.. _done, text])), quiet);
            // On a slow PC shorter stretches keep the text close behind the voice.
            int cut = CutPoint(now.Span, took > 0.4);
            if (cut > 0) { await Close(now, cut, stop); heard = 0; rested = false; }
        }
        if (Aborted) return;
        polishing?.Invoke();
        var rest = Heard();
        if (Loud(rest.Span) > 0) _done.Add(await Task.Run(() => hear(rest), stop));
        var accurate = Text.KeepStop(_typist.Shown, neat(Text.Join(_done)));
        Result = accurate.Length > 0 ? accurate : _typist.Shown;
        if (stop.IsCancellationRequested) return;
        _typist.Final(Result);
    }

    async Task Close(ReadOnlyMemory<float> now, int cut, CancellationToken stop)
    {
        _done.Add(await Task.Run(() => hear(now[..cut]), stop));
        Forget(cut);
    }

    /// Shows only words that two readings in a row agree on. A guess that lasts a fifth of a
    /// second never reaches the screen, so the text grows instead of flickering.
    void Show(string text, bool quiet)
    {
        var words = Text.Words(text); int sure = quiet ? words.Length : Text.Agreed(_before, words);
        _before = words;
        if (sure == 0 || sure < words.Length && sure < Text.Words(_typist.Shown).Length) return;
        var shown = words[..sure];
        // The speech model ends every reading with a full stop. Mid-sentence that is only a guess.
        if (!quiet && sure == words.Length) shown[^1] = shown[^1].TrimEnd('.', ',', '?', '!') is { Length: > 0 } w ? w : shown[^1];
        _typist.Live(string.Join(" ", shown));
    }

    static float Level(ReadOnlySpan<float> a, int from, int to)
    {
        double s = 0; for (int i = from; i < to; i++) s += a[i] * (double)a[i];
        return (float)Math.Sqrt(s / Math.Max(1, to - from));
    }

    const int Hop = Rate / 50;
    /// How many 20 ms frames hold speech-level sound. Also tracks the room's noise.
    int Loud(ReadOnlySpan<float> a)
    {
        var levels = Levels(a); if (levels.Length < 5) return 0;
        var sorted = levels.Order().ToArray();
        _floor = Math.Clamp(sorted[levels.Length / 10] * 3f, 0.003f, 0.03f);
        int n = levels.Count(x => x > _floor);
        return n >= 6 ? n : 0;
    }
    static float[] Levels(ReadOnlySpan<float> a)
    {
        var l = new float[a.Length / Hop];
        for (int i = 0; i < l.Length; i++) l[i] = Level(a, i * Hop, (i + 1) * Hop);
        return l;
    }

    /// Whether the last `span` samples hold no speech.
    bool Silent(ReadOnlySpan<float> a, int span) => a.Length > span && Level(a, a.Length - span, a.Length) < _floor && Levels(a[^span..]).Count(x => x > _floor) <= 2;

    int CutPoint(ReadOnlySpan<float> a, bool slow)
    {
        if (a.Length < (slow ? Shortest / 2 : Shortest)) return 0;
        if (Silent(a, Quiet)) return a.Length - Quiet / 2;
        if (a.Length < (slow ? Longest / 2 : Longest)) return 0;
        // No pause in sight: the quietest 200 ms of the last fifteen seconds, short of the very end.
        var l = Levels(a); int best = l.Length - 50; float low = float.MaxValue;
        for (int i = l.Length - 750; i < l.Length - 50; i++) { float s = 0; for (int k = 0; k < 10; k++) s += l[i + k]; if (s < low) { low = s; best = i + 5; } }
        return best * Hop;
    }
}
