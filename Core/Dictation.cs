using System.Diagnostics;
namespace Voicekey;

/// The window being typed into.
public interface ITarget : IKeys
{
    long Id { get; }
    /// True once the user did something of their own, or moved to another window.
    bool Off { get; }
    void Release();
    /// Goes in front of the first text typed.
    string Lead { set; }
}

/// What the dictation needs from the computer it runs on.
public interface IDesk
{
    /// Starts sending sound to `Dictation.Heard`. False when the microphone did not open.
    bool OpenMic();
    void CloseMic();
    ITarget Target();
    bool CleanUp { get; }
    IReadOnlyList<string> Words { get; }
    void Log(string what);
}

/// Runs one dictation at a time, from the key going down to the last correction.
public sealed class Dictation
{
    public enum Mode { Setup, Loading, Ready, Listening, Finishing }
    public Mode Now { get; private set; } = Mode.Setup;
    public string Note { get; private set; } = "";
    public Gesture Gesture { get; } = new();
    public Model Model { get; }
    public float Level;
    public event Action? Changed;
    public event Action<string>? Failed;
    public event Action? Needed;

    readonly IDesk _desk; readonly Func<Cutter> _load; Cutter? _cutter;
    readonly object _gate = new(); readonly SemaphoreSlim _one = new(1);
    readonly List<float[]> _early = [];        // heard before it is clear whether the press means anything
    Session? _session; volatile Session? _live; volatile ITarget? _keys; volatile bool _mic; CancellationTokenSource? _stop; IDisposable? _hold;
    long _lastWindow; volatile bool _continues;

    public Dictation(IDesk desk, Func<Speech> speech, Func<Cutter> cutter)
    {
        _desk = desk; _load = cutter; Model = new(speech, desk.Log);
        Gesture.Begin = Begin; Gesture.Confirm = () => _ = Dictate(); Gesture.Cancel = Cancel; Gesture.End = End;
    }

    void To(Mode m, string note = "") { Now = m; Note = note; Changed?.Invoke(); }
    public void NeedsModel() => To(Mode.Setup);
    public void Pretend() { Now = Mode.Listening; Level = 0.2f; }

    /// `warmup` is a second or two of real speech, 16 kHz.
    public async Task Start(float[] warmup)
    {
        To(Mode.Loading);
        try
        {
            await Task.Run(() => { using var hold = Model.Use(); _cutter ??= _load(); _cutter.Clean("Move it to Thursday, no wait, Friday."); WarmUp(Model.Get(), warmup); });
            To(Mode.Ready);
        }
        catch (Exception e) { Fail(e); To(Mode.Setup, e.Message); }
    }

    /// The first run of each length compiles code for the graphics card, and only real speech
    /// reaches all of it. Do that before the first dictation, not during it.
    public static void WarmUp(Speech speech, float[] once)
    {
        var pcm = new float[32 * Session.Rate]; for (int i = 0; i < pcm.Length; i++) pcm[i] = once[i % once.Length];
        foreach (var s in new[] { 1, 2, 4, 8, 16, 32 }) speech.Run(pcm.AsMemory(0, s * Session.Rate), ["Voicekey"]);
    }

    void Fail(Exception e) { _desk.Log(e.ToString()); Failed?.Invoke(e.Message); }

    /// The user pressed another key or clicked.
    public void Touched() { _continues = false; _keys?.Release(); Gesture.Reset(); }

    public void Heard(float[] f)
    {
        if (f.Length == 0) return;
        float top = 0; foreach (var x in f) top = Math.Max(top, Math.Abs(x)); Level = Math.Max(Level * 0.7f, top);
        Session? s; lock (_gate) { s = _live; if (s is null) _early.Add(f); }
        s?.Feed(f); if (_keys is { Off: true }) s?.Stop();
    }
    public void MicLost(string why) { Failed?.Invoke("The microphone stopped: " + why); _live?.Stop(); }

    void Begin()
    {
        if (Now is Mode.Setup or Mode.Loading || _session is not null && Now != Mode.Finishing) return;
        lock (_gate) _early.Clear();
        _hold ??= Model.Use();
        _mic = _desk.OpenMic();
    }

    void CloseMic() { if (_mic) { _mic = false; _desk.CloseMic(); } Level = 0; }
    void LetGo() { _hold?.Dispose(); _hold = null; }

    void Cancel() { if (_live is not null) return; CloseMic(); if (_session is null) LetGo(); lock (_gate) _early.Clear(); }

    void End(bool held)
    {
        var s = _live; if (s is null) return;
        // People let go on the last syllable, so listen a moment longer.
        if (held) Task.Delay(150).ContinueWith(_ => s.Stop()); else s.Stop();
    }

    async Task Dictate()
    {
        if (Now == Mode.Setup) { Needed?.Invoke(); return; }
        if (Now == Mode.Loading || !_mic) return;
        var keys = _desk.Target();             // before any wait: this is the window the user means
        _stop?.Cancel();                       // still finishing the last one: this one matters more
        if (!await _one.WaitAsync(3000)) { CloseMic(); return; }
        try
        {
            using var stop = _stop = new CancellationTokenSource();
            _keys = keys;
            if (_continues && keys.Id == _lastWindow) keys.Lead = " ";
            _continues = false;
            var words = _desk.Words.ToArray(); bool tidy = _desk.CleanUp;
            var s = _session = new Session(p => Model.Get().Run(p, words), t => Text.Spell(tidy ? _cutter!.Clean(Text.Tidy(t)) : t, words), keys);
            lock (_gate) { foreach (var f in _early) s.Feed(f); _early.Clear(); _live = s; }
            To(Mode.Listening);
            if (!Model.Loaded) _ = Task.Run(Model.Get);
            var t = new Stopwatch();
            await s.Run(() => { t.Start(); lock (_gate) _live = null; CloseMic(); To(Mode.Finishing); }, stop.Token);
            _desk.Log($"Dictated {Text.Words(s.Shown).Length} words, finished {t.ElapsedMilliseconds} ms after stopping, {keys.KeyTime:0.00} ms a key{(s.Aborted ? ", ended by a key or click" : "")}");
            _lastWindow = keys.Id; _continues = !keys.Off && s.Shown.Length > 0;
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Fail(e); }
        finally
        {
            // A new press may already be listening for the next one. Leave its microphone alone.
            bool mine; lock (_gate) { mine = _live is not null; _live = null; }
            if (mine) CloseMic();
            if (!_mic) LetGo();
            _keys = null; _session = null; _stop = null; To(Mode.Ready); _one.Release();
        }
    }
}
