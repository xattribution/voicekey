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
    public static readonly ModelFile Model = new("parakeet-unified-en-0.6b-Q4_K_M.gguf", "https://huggingface.co/handy-computer/parakeet-unified-en-0.6b-gguf/resolve/7e948f21b7bdbac698d3318db9d350f1096f3b6c/parakeet-unified-en-0.6b-Q4_K_M.gguf", 477274496, "a8bf3de2b393bd14ead5a858c3748d5e3b07a20fdeabdd3b498fba4f463fa929");

    public enum Mode { Setup, Loading, Ready, Listening, Finishing }
    public Mode Now { get; private set; } = Mode.Setup;
    public Settings Set { get; } = Settings.Load();
    public Hooks Hooks { get; } = new();
    public event Action? Changed;
    public event Action<string>? Failed;
    public event Action? Needed;
    public float Level;
    public string Note { get; private set; } = "";

    Speech? _speech;
    Session? _session; Keyboard? _keys; Mic? _mic; CancellationTokenSource? _stop;
    readonly SemaphoreSlim _one = new(1);
    nint _lastWindow; volatile bool _continues;

    public Engine()
    {
        Hooks.Key = () => Set.Key;
        Hooks.Toggle += () => _ = Press();
        Hooks.Touched += () => { _continues = false; _keys?.Release(); };
    }

    /// The first run of each length compiles code for the graphics card, and only real speech
    /// reaches all of it. Do that before the first dictation, not during it.
    public static void WarmUp(Speech speech)
    {
        using var f = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/warmup.wav")).Stream;
        using var m = new MemoryStream(); f.CopyTo(m); var b = m.ToArray();
        var once = new float[(b.Length - 44) / 2];
        for (int i = 0; i < once.Length; i++) once[i] = BitConverter.ToInt16(b, 44 + i * 2) / 32768f;
        var pcm = new float[52 * Session.Rate]; for (int i = 0; i < pcm.Length; i++) pcm[i] = once[i % once.Length];
        for (int s = 1; s <= 52; s += s < 8 ? 1 : 4) speech.Run(pcm[..(s * Session.Rate)], ["Voicekey"]);
    }

    internal void Pretend() { Now = Mode.Listening; Level = 0.2f; }
    void To(Mode m, string note = "") { Now = m; Note = note; Changed?.Invoke(); }

    public async Task Start()
    {
        if (!Model.Here) { To(Mode.Setup); return; }
        To(Mode.Loading);
        try
        {
            await Task.Run(() =>
            {
                Speech.Init(Path.Combine(AppContext.BaseDirectory, "native"));
                _speech ??= new Speech(Model.Path_);
                WarmUp(_speech);
                Settings.Log($"Speech ready on {_speech.Backend}");
            });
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
            var words = Set.Words.ToArray(); bool tidy = Set.CleanUp;
            var s = _session = new Session(p => _speech!.Run(p, words), t => Text.Spell(tidy ? Text.Tidy(t) : t, words), keys);
            _mic = new Mic(Set.Mic, f => { Level = Math.Max(Level * 0.7f, f.Max(Math.Abs)); s.Feed(f); if (keys.Off) s.Stop(); }, e => { Failed?.Invoke("The microphone stopped: " + e.Message); s.Stop(); });
            To(Mode.Listening);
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
