namespace Voicekey;

/// The speech model, in memory only while it is being used. It takes about a second to come
/// back, and what is said meanwhile is recorded, so nothing is lost.
public sealed class Model(Func<ISpeech> open, Action<string> log)
{
    public static readonly TimeSpan Idle = TimeSpan.FromMinutes(3);
    readonly object _gate = new();
    ISpeech? _speech; int _users; Timer? _timer; Action? _freed;

    /// Called after the memory was given back.
    public event Action? Freed { add => _freed += value; remove => _freed -= value; }
    public bool Loaded { get { lock (_gate) return _speech is not null; } }

    /// Holds the model in memory until the returned handle is disposed.
    public IDisposable Use() { lock (_gate) { _users++; _timer?.Dispose(); _timer = null; } return new Handle(this); }

    public ISpeech Get()
    {
        lock (_gate)
        {
            if (_speech is not null) return _speech;
            var began = System.Diagnostics.Stopwatch.GetTimestamp(); _speech = open();
            log($"Speech model loaded on {_speech.Backend} in {System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms");
            return _speech;
        }
    }

    /// Transcribes, and starts the engine again once if it had stopped.
    public string Run(ReadOnlyMemory<float> pcm, IReadOnlyList<string> words)
    {
        var s = Get();
        try { return s.Run(pcm, words); }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            log("The speech engine stopped and is starting again: " + e.Message);
            lock (_gate) if (ReferenceEquals(_speech, s)) { s.Dispose(); _speech = null; }
            return Get().Run(pcm, words);
        }
    }

    void Done() { lock (_gate) if (--_users == 0) _timer = new Timer(_ => Free(), null, Idle, Timeout.InfiniteTimeSpan); }

    public void Free()
    {
        lock (_gate) { if (_users > 0 || _speech is null) return; _speech.Dispose(); _speech = null; }
        GC.Collect(2, GCCollectionMode.Aggressive, true, true);
        log("Speech model unloaded"); _freed?.Invoke();
    }

    sealed class Handle(Model m) : IDisposable { int _once; public void Dispose() { if (Interlocked.Exchange(ref _once, 1) == 0) m.Done(); } }
}
