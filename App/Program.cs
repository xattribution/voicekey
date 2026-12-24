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
    public static readonly ModelFile Fast = new("parakeet-unified-en-0.6b-Q8_0.gguf", "https://huggingface.co/handy-computer/parakeet-unified-en-0.6b-gguf/resolve/7e948f21b7bdbac698d3318db9d350f1096f3b6c/parakeet-unified-en-0.6b-Q8_0.gguf", 731357568, "4b50b6dd862bf6e346929aaf4f5eaacec003bfa3f56462d6c874b41ef2f38795");
    public static readonly ModelFile Careful = new("Qwen3-ASR-1.7B-Q8_0.gguf", "https://huggingface.co/handy-computer/Qwen3-ASR-1.7B-gguf/resolve/92282af1610a2db19d66f2bef1e260f5deca782d/Qwen3-ASR-1.7B-Q8_0.gguf", 2185030624, "9a0d81792dfea2d5f278b8a63deb3ea6e02139ce42c2301f32ea19c4f77526b7");
    public const string CleanModel = "gemma4:e4b";

    public enum Mode { Setup, Loading, Ready, Listening, Finishing }
    public Mode Now { get; private set; } = Mode.Setup;
    public Settings Set { get; } = Settings.Load();
    public Hooks Hooks { get; } = new();
    public Cleaner Cleaner { get; }
    public event Action? Changed;
    public event Action<string>? Failed;
    public event Action? Needed;
    public float Level;
    public string Note { get; private set; } = "";

    Speech? _fast, _careful;
    Session? _session; Keyboard? _keys; Mic? _mic; CancellationTokenSource? _stop;
    readonly SemaphoreSlim _one = new(1);
    nint _lastWindow; volatile bool _continues;

    public Engine()
    {
        Cleaner = new Cleaner(CleanModel, () => Set.Words);
        Hooks.Key = () => Set.Key;
        Hooks.Toggle += () => _ = Press();
        Hooks.Touched += () => { _continues = false; _keys?.Release(); };
    }

    void To(Mode m, string note = "") { Now = m; Note = note; Changed?.Invoke(); }

    public async Task Start()
    {
        if (!Fast.Here || !Careful.Here) { To(Mode.Setup); return; }
        To(Mode.Loading);
        try
        {
            await Task.Run(() =>
            {
                Speech.Init(Path.Combine(AppContext.BaseDirectory, "native"));
                _fast ??= new Speech(Fast.Path_); _careful ??= new Speech(Careful.Path_);
                // The first run on a graphics card compiles its shaders. Do that now.
                foreach (var s in new[] { 1, 4, 12, 24 }) _fast.Run(new float[s * Session.Rate], []);
                _careful.Run(new float[4 * Session.Rate], []);
                Settings.Log($"Speech ready on {_fast.Backend}");
            });
            if (Set.CleanUp) _ = Cleaner.Warm();
            To(Mode.Ready);
        }
        catch (Exception e) { Settings.Log(e.ToString()); To(Mode.Setup, e.Message); Failed?.Invoke(e.Message); }
    }

    async Task Press()
    {
        if (Now == Mode.Listening) { _session?.Stop(); return; }
        if (Now == Mode.Setup) { Needed?.Invoke(); return; }
        if (Now == Mode.Loading) return;
        _stop?.Cancel();                       // still tidying the last one: this one matters more
        if (!await _one.WaitAsync(3000)) return;
        try
        {
            using var stop = _stop = new CancellationTokenSource();
            var keys = _keys = new Keyboard();
            if (_continues && keys.Window == _lastWindow) keys.Lead = " ";
            _continues = false;
            var words = Set.Words.ToArray();
            var s = _session = new Session(p => _fast!.Run(p, words), p => _careful!.Run(p, words), Set.CleanUp ? Cleaner.Clean : null, keys);
            _mic = new Mic(Set.Mic, f => { Level = Math.Max(Level * 0.7f, f.Max(Math.Abs)); s.Feed(f); if (keys.Off) s.Stop(); }, e => { Failed?.Invoke("The microphone stopped: " + e.Message); s.Stop(); });
            To(Mode.Listening);
            if (Set.CleanUp) _ = Cleaner.Warm();
            var t = new Stopwatch();
            await s.Run(() => { t.Start(); CloseMic(); To(Mode.Finishing); }, stop.Token);
            Settings.Log($"Dictated {Text.Words(s.Shown).Length} words, finished {t.ElapsedMilliseconds} ms after stopping{(s.Aborted ? ", ended by a key or click" : "")}");
            _lastWindow = keys.Window; _continues = !keys.Off && s.Shown.Length > 0;
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Settings.Log(e.ToString()); Failed?.Invoke(e.Message); }
        finally { CloseMic(); _keys = null; _session = null; _stop = null; To(Mode.Ready); _one.Release(); }
    }

    void CloseMic() { var m = _mic; _mic = null; Level = 0; try { m?.Dispose(); } catch (System.Runtime.InteropServices.COMException) { } }
}
