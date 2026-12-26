using System.Diagnostics;
using System.IO;
using System.Windows;
using Forms = System.Windows.Forms;
namespace Voicekey;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--selftest")) return SelfTest.Run(args);
        if (args.Contains("--typetest")) return SelfTest.Typing(args[^1]);
        if (args.Contains("--picture")) return SelfTest.Picture(args[^1]);
        using var one = new Mutex(true, "Voicekey.One", out var mine);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Voicekey.Show");
        if (!mine) { show.Set(); return 0; }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown, ThemeMode = ThemeMode.System };
        app.DispatcherUnhandledException += (_, e) => { Settings.Log(e.Exception.ToString()); e.Handled = true; };
        var engine = new Engine();
        var overlay = new Overlay(engine);
        SettingsWindow? window = null;
        void Open() => app.Dispatcher.Invoke(() => { if (window is null) { window = new SettingsWindow(engine); window.Closed += (_, _) => window = null; window.Show(); } window.WindowState = WindowState.Normal; window.Activate(); });
        new Thread(() => { while (show.WaitOne()) Open(); }) { IsBackground = true }.Start();

        using var icon = new System.Drawing.Icon(Application.GetResourceStream(new Uri("pack://application:,,,/voicekey.ico")).Stream);
        using var tray = new Forms.NotifyIcon { Icon = icon, Text = "Voicekey", Visible = true, ContextMenuStrip = new() };
        tray.ContextMenuStrip.Items.Add("Settings", null, (_, _) => Open());
        tray.ContextMenuStrip.Items.Add("Quit", null, (_, _) => app.Shutdown());
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Open(); };
        engine.Failed += m => app.Dispatcher.BeginInvoke(() => tray.ShowBalloonTip(5000, "Dictation stopped", m, Forms.ToolTipIcon.Warning));
        engine.Needed += Open;

        engine.Hooks.Start();
        _ = engine.Start();
        if (!args.Contains("--tray")) Open();
        app.Run();
        tray.Visible = false;
        return 0;
    }
}

/// Holds the models and runs one dictation at a time.
sealed class Engine
{
    public static readonly ModelFile File = new("parakeet-unified-en-0.6b-Q4_K_M.gguf", "https://huggingface.co/handy-computer/parakeet-unified-en-0.6b-gguf/resolve/7e948f21b7bdbac698d3318db9d350f1096f3b6c/parakeet-unified-en-0.6b-Q4_K_M.gguf", 477274496, "a8bf3de2b393bd14ead5a858c3748d5e3b07a20fdeabdd3b498fba4f463fa929");

    public enum Mode { Setup, Loading, Ready, Listening, Finishing }
    public Mode Now { get; private set; } = Mode.Setup;
    public Settings Set { get; } = Settings.Load();
    public Hooks Hooks { get; } = new();
    public event Action? Changed;
    public event Action<string>? Failed;
    public event Action? Needed;
    public float Level;
    public string Note { get; private set; } = "";

    /// With a graphics card the processor only prepares the sound, so two threads are plenty.
    internal static readonly int Threads = Math.Clamp(Environment.ProcessorCount / 4, 2, 6);
    readonly Model _model = new(() => new Speech(File.Path_, Threads), Settings.Log); Cutter? _cutter;
    Session? _session; volatile Session? _live; volatile Keyboard? _keys; Mic? _mic; CancellationTokenSource? _stop;
    readonly SemaphoreSlim _one = new(1);
    nint _lastWindow; volatile bool _continues;

    [System.Runtime.InteropServices.DllImport("kernel32")] static extern bool SetProcessWorkingSetSize(nint process, nint min, nint max);

    public Engine()
    {
        Hooks.Key = () => Set.Key;
        _model.Freed += () => SetProcessWorkingSetSize(-1, -1, -1);
        Hooks.Gesture.Begin = Begin; Hooks.Gesture.Confirm = () => _ = Dictate(); Hooks.Gesture.Cancel = Cancel; Hooks.Gesture.End = End;
        Hooks.Touched += () => { _continues = false; _keys?.Release(); Hooks.Gesture.Reset(); };
    }

    /// The first run of each length compiles code for the graphics card, and only real speech
    /// reaches all of it. Do that before the first dictation, not during it.
    public static void WarmUp(Speech speech)
    {
        var b = Packed("warmup.wav");
        var once = new float[(b.Length - 44) / 2];
        for (int i = 0; i < once.Length; i++) once[i] = BitConverter.ToInt16(b, 44 + i * 2) / 32768f;
        var pcm = new float[32 * Session.Rate]; for (int i = 0; i < pcm.Length; i++) pcm[i] = once[i % once.Length];
        foreach (var s in new[] { 1, 2, 4, 8, 16, 32 }) speech.Run(pcm[..(s * Session.Rate)], ["Voicekey"]);
    }

    /// Each version unpacks itself into its own temp folder. Remove those of older versions.
    static void CleanTemp()
    {
        var mine = new DirectoryInfo(AppContext.BaseDirectory);
        if (mine.Parent is not { Name: "Voicekey" } all || all.Parent?.Name != ".net") return;
        foreach (var d in all.GetDirectories()) if (d.Name != mine.Name) try { d.Delete(true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static byte[] Packed(string name)
    {
        using var f = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/" + name)).Stream;
        using var m = new MemoryStream(); f.CopyTo(m); return m.ToArray();
    }
    public static Cutter LoadCutter()
    {
        var c = new Cutter(Packed("cleanup.onnx"), System.Text.Encoding.UTF8.GetString(Packed("cleanup.txt")).Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Length > 0));
        c.Clean("Move it to Thursday, no wait, Friday."); return c;
    }

    internal void Pretend() { Now = Mode.Listening; Level = 0.2f; }
    void To(Mode m, string note = "") { Now = m; Note = note; Changed?.Invoke(); }

    public async Task Start()
    {
        if (!File.Here) { To(Mode.Setup); return; }
        To(Mode.Loading);
        try
        {
            await Task.Run(() =>
            {
                Speech.Init(Path.Combine(AppContext.BaseDirectory, "native"));
                CleanTemp();
                using var hold = _model.Use();
                _cutter ??= LoadCutter();
                WarmUp(_model.Get());
            });
            To(Mode.Ready);
        }
        catch (Exception e) { Settings.Log(e.ToString()); To(Mode.Setup, e.Message); Failed?.Invoke(e.Message); }
    }

    /// What was heard before it is clear whether the press means anything.
    readonly List<float[]> _early = [];
    readonly object _gate = new();

    IDisposable? _hold;

    void Begin()
    {
        if (Now is Mode.Setup or Mode.Loading || _session is not null && Now != Mode.Finishing) return;
        lock (_gate) _early.Clear();
        _hold ??= _model.Use();
        OpenMic();
    }

    void OpenMic()
    {
        try
        {
            _mic = new Mic(Set.Mic, f =>
            {
                Level = Math.Max(Level * 0.7f, f.Max(Math.Abs));
                Session? s; lock (_gate) { s = _live; if (s is null) _early.Add(f); }
                s?.Feed(f); if (_keys is { Off: true }) s?.Stop();
            }, e => { Failed?.Invoke("The microphone stopped: " + e.Message); _live?.Stop(); });
        }
        catch (Exception e) { Settings.Log(e.ToString()); Failed?.Invoke("The microphone did not open: " + e.Message); }
    }

    void Cancel() { if (_live is null) { if (_session is null) { _hold?.Dispose(); _hold = null; } CloseMic(); lock (_gate) _early.Clear(); } }

    void End(bool held)
    {
        var s = _live; if (s is null) return;
        // People let go on the last syllable, so listen a moment longer.
        if (held) Task.Delay(150).ContinueWith(_ => s.Stop()); else s.Stop();
    }

    async Task Dictate()
    {
        if (Now == Mode.Setup) { Needed?.Invoke(); return; }
        if (Now == Mode.Loading || _mic is null) return;
        var keys = new Keyboard();             // before any wait: this is the window the user means
        _stop?.Cancel();                       // still finishing the last one: this one matters more
        if (!await _one.WaitAsync(3000)) { CloseMic(); return; }
        try
        {
            using var stop = _stop = new CancellationTokenSource();
            _keys = keys;
            if (_continues && keys.Window == _lastWindow) keys.Lead = " ";
            _continues = false;
            var words = Set.Words.ToArray(); bool tidy = Set.CleanUp;
            var s = _session = new Session(p => _model.Get().Run(p, words), t => Text.Spell(tidy ? _cutter!.Clean(Text.Tidy(t)) : t, words), keys);
            lock (_gate) { foreach (var f in _early) s.Feed(f); _early.Clear(); _live = s; }
            To(Mode.Listening);
            if (!_model.Loaded) _ = Task.Run(_model.Get);
            var t = new Stopwatch();
            await s.Run(() => { t.Start(); lock (_gate) _live = null; CloseMic(); To(Mode.Finishing); }, stop.Token);
            Settings.Log($"Dictated {Text.Words(s.Shown).Length} words, finished {t.ElapsedMilliseconds} ms after stopping, {keys.KeyTime:0.00} ms a key{(s.Aborted ? ", ended by a key or click" : "")}");
            _lastWindow = keys.Window; _continues = !keys.Off && s.Shown.Length > 0;
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Settings.Log(e.ToString()); Failed?.Invoke(e.Message); }
        finally
        {
            // A new press may already be listening for the next one. Leave its microphone alone.
            bool mine; lock (_gate) { mine = _live is not null; _live = null; }
            if (mine) CloseMic();
            if (_mic is null) { _hold?.Dispose(); _hold = null; }
            _keys = null; _session = null; _stop = null; To(Mode.Ready); _one.Release();
        }
    }

    void CloseMic() { var m = _mic; _mic = null; Level = 0; try { m?.Dispose(); } catch (System.Runtime.InteropServices.COMException) { } }
}
