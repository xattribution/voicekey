using System.Runtime.InteropServices;
namespace Voicekey;

/// What the Mac app calls, and what it is called back with. Text goes across as UTF-8.
static unsafe class Bridge
{
    [StructLayout(LayoutKind.Sequential)]
    struct Calls
    {
        public delegate* unmanaged<int> OpenMic; public delegate* unmanaged<void> CloseMic;
        public delegate* unmanaged<long> Target; public delegate* unmanaged<int> Arrows;
        public delegate* unmanaged<long, int, int, byte*, int> Step;    // window, move, count, text: 1 when done
        public delegate* unmanaged<void> Changed; public delegate* unmanaged<byte*, void> Failed; public delegate* unmanaged<void> Needed; public delegate* unmanaged<byte*, void> Log;
    }
    static Calls _c; static Desk _desk = null!; static Dictation _talk = null!; static string _home = "", _app = "";

    static void Text8(delegate* unmanaged<byte*, void> f, string s) { fixed (byte* p = System.Text.Encoding.UTF8.GetBytes(s + "\0")) f(p); }
    static string Str(byte* p) => Marshal.PtrToStringUTF8((nint)p) ?? "";

    sealed class Desk : IDesk
    {
        public bool CleanUp { get; set; } = true; public IReadOnlyList<string> Words { get; set; } = [];
        public bool OpenMic() => _c.OpenMic() != 0;
        public void CloseMic() => _c.CloseMic();
        public ITarget Target() => new Window(_c.Target(), _c.Arrows() != 0);
        public void Log(string what) => Text8(_c.Log, what);
    }

    sealed class Window(long id, bool arrows) : ITarget
    {
        volatile bool _off; static double _time = 0.1;
        public long Id => id; public bool Off => _off; public bool Arrows => arrows; public double KeyTime => _time; public string Lead { private get; set; } = "";
        public void Release() => _off = true;
        public bool Do(IReadOnlyList<Step> steps)
        {
            foreach (var s in steps)
            {
                if (_off) return false;
                var text = s.Move == Move.Type ? Lead + s.Text : ""; if (s.Move == Move.Type) Lead = "";
                var began = System.Diagnostics.Stopwatch.GetTimestamp(); int ok;
                fixed (byte* p = System.Text.Encoding.UTF8.GetBytes(text + "\0")) ok = _c.Step(id, (int)s.Move, s.Count, p);
                if (s.Move is Move.Left or Move.Right or Move.Back && s.Count >= 16) _time = _time * 0.8 + 0.2 * System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds / s.Count;
                if (ok == 0) { _off = true; return false; }
            }
            return true;
        }
    }

    static ISpeech Open() { Speech.Init(Path.Combine(_app, "Frameworks")); return new Speech(ModelFile.Parakeet(_home).Path_, 2); }
    static Cutter Load() => new(File.ReadAllBytes(Path.Combine(_app, "Resources", "cleanup.onnx")), Cutter.Lines(File.ReadAllBytes(Path.Combine(_app, "Resources", "cleanup.txt"))));
    static float[] Wav(string f) { var b = File.ReadAllBytes(f); var r = new float[(b.Length - 44) / 2]; for (int i = 0; i < r.Length; i++) r[i] = BitConverter.ToInt16(b, 44 + i * 2) / 32768f; return r; }

    [UnmanagedCallersOnly(EntryPoint = "vk_init")]
    static void Init(byte* home, byte* contents, Calls* calls)
    {
        _home = Str(home); _app = Str(contents); _c = *calls; _desk = new(); _talk = new(_desk, Open, Load);
        _talk.Changed += () => _c.Changed(); _talk.Needed += () => _c.Needed(); _talk.Failed += m => Text8(_c.Failed, m);
    }
    [UnmanagedCallersOnly(EntryPoint = "vk_start")] static void Start() { if (ModelFile.Parakeet(_home).Here) _ = _talk.Start(Wav(Path.Combine(_app, "Resources", "warmup.wav"))); else _talk.NeedsModel(); }
    [UnmanagedCallersOnly(EntryPoint = "vk_settings")] static void Settings(int cleanUp, byte* words) { _desk.CleanUp = cleanUp != 0; _desk.Words = Str(words).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries); }
    [UnmanagedCallersOnly(EntryPoint = "vk_key")] static void Key(int down) { if (down != 0) _talk.Gesture.Down(); else _talk.Gesture.Up(); }
    [UnmanagedCallersOnly(EntryPoint = "vk_touched")] static void Touched() => _talk.Touched();
    [UnmanagedCallersOnly(EntryPoint = "vk_heard")] static void Heard(float* p, int n) => _talk.Heard(new ReadOnlySpan<float>(p, n).ToArray());
    [UnmanagedCallersOnly(EntryPoint = "vk_mode")] static int Mode() => (int)_talk.Now;
    [UnmanagedCallersOnly(EntryPoint = "vk_level")] static float Level() => _talk.Level;
    [UnmanagedCallersOnly(EntryPoint = "vk_model_size")] static long ModelSize() => ModelFile.Parakeet(_home).Size;
    [UnmanagedCallersOnly(EntryPoint = "vk_model_here")] static int ModelHere() => ModelFile.Parakeet(_home).Here ? 1 : 0;

    /// Calls `at` with the share done, then `end` with an empty text or what went wrong.
    [UnmanagedCallersOnly(EntryPoint = "vk_fetch")]
    static void Fetch(delegate* unmanaged<double, void> at, delegate* unmanaged<byte*, void> end)
    {
        nint a = (nint)at, e = (nint)end;
        var m = ModelFile.Parakeet(_home);
        Download.Run(m, n => At(a, n / (double)m.Size), _desk.Log).ContinueWith(t => End(e, t.Result));
        static void At(nint f, double x) => ((delegate* unmanaged<double, void>)f)(x);
        static void End(nint f, string s) => Text8((delegate* unmanaged<byte*, void>)f, s);
    }

    /// Runs a recording through everything but the keyboard, at the speed it was spoken. For checking a build.
    [UnmanagedCallersOnly(EntryPoint = "vk_selftest")]
    static int SelfTest(byte* wav)
    {
        try
        {
            var cpu = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime; var sw = System.Diagnostics.Stopwatch.StartNew();
            var model = new Model(Open, x => Console.WriteLine("  " + x)); var hold = model.Use(); using var cut = Load();
            Dictation.WarmUp(model.Get(), Wav(Path.Combine(_app, "Resources", "warmup.wav"))); Console.WriteLine($"ready in {sw.ElapsedMilliseconds} ms on {model.Get().Backend}");
            var page = new Page(); var live = new List<double>(); var pcm = Wav(Str(wav));
            var s = new Session(p => { var t = System.Diagnostics.Stopwatch.GetTimestamp(); var r = model.Get().Run(p, ["TrueNAS"]); live.Add(System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds); return r; }, t => Text.Spell(cut.Clean(Text.Tidy(t)), ["TrueNAS"]), page);
            var run = Task.Run(() => s.Run()); for (int i = 0; i < pcm.Length; i += 480) { s.Feed(pcm.AsSpan(i, Math.Min(480, pcm.Length - i))); Thread.Sleep(30); }
            sw.Restart(); s.Stop(); run.Wait();
            Console.WriteLine($"{live.Order().ElementAt(live.Count / 2):0} ms a reading, {live.Count} readings, done {sw.ElapsedMilliseconds} ms after stopping\n{page.Text}");
            hold.Dispose(); model.Free(); Thread.Sleep(1500);
            Console.WriteLine($"processor time {(System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalSeconds:0.0} s, memory after unloading {System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 >> 20} MB");
            using (model.Use()) { sw.Restart(); model.Get().Run(pcm.AsMemory(0, 48000), []); Console.WriteLine($"back and answering in {sw.ElapsedMilliseconds} ms"); }
            return page.Text.Length > 0 ? 0 : 1;
        }
        catch (Exception e) { Console.WriteLine(e); return 1; }
    }
    sealed class Page : IKeys
    {
        public string Text = ""; int _at; public bool Arrows => true; public double KeyTime => 0.1;
        public bool Do(IReadOnlyList<Step> steps)
        {
            foreach (var s in steps) switch (s.Move) { case Move.Left: _at -= s.Count; break; case Move.Right: _at += s.Count; break; case Move.Back: Text = Text.Remove(_at - s.Count, s.Count); _at -= s.Count; break; case Move.Type: Text = Text.Insert(_at, s.Text); _at += s.Text.Length; break; }
            return true;
        }
    }
}

static class Download
{
    public static async Task<string> Run(ModelFile m, Action<long> at, Action<string> log)
    {
        try { await m.Fetch(at, default); return ""; } catch (Exception x) { log(x.ToString()); return x.Message; }
    }
}
