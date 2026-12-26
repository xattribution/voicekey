using System.Runtime.InteropServices;
using System.Windows.Threading;
namespace Voicekey;

/// Watches for the dictation key, and for anything else the user does while dictating.
sealed class Hooks
{
    public static readonly nint Mark = 0x564B4559; // tags our own keystrokes
    public Func<int> Key = () => 0;
    public readonly Gesture Gesture;
    public event Action? Touched;               // another key or a click
    public Action<int>? Capture;                // set while choosing a new key

    delegate nint Proc(int code, nint w, nint l);
    [StructLayout(LayoutKind.Sequential)] struct KB { public int Vk, Scan, Flags, Time; public nint Extra; }
    [DllImport("user32")] static extern nint SetWindowsHookExW(int id, Proc p, nint mod, int thread);
    [DllImport("user32")] static extern nint CallNextHookEx(nint h, int code, nint w, nint l);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern nint GetModuleHandleW(string? n);
    readonly Proc _key, _mouse;
    bool _down;

    public Hooks(Gesture gesture) { Gesture = gesture; _key = OnKey; _mouse = OnMouse; }
    public void Start()
    {
        // Their own thread, so a busy window can never slow the whole keyboard down.
        var t = new Thread(() => { var m = GetModuleHandleW(null); SetWindowsHookExW(13, _key, m, 0); SetWindowsHookExW(14, _mouse, m, 0); Dispatcher.Run(); }) { IsBackground = true, Priority = ThreadPriority.Highest };
        t.SetApartmentState(ApartmentState.STA); t.Start();
    }

    static bool Passive(int vk) => vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0x14 or (>= 0xA0 and <= 0xA5) or (>= 0xAD and <= 0xB3); // modifiers and media keys

    nint OnKey(int code, nint w, nint l)
    {
        if (code >= 0)
        {
            var k = Marshal.PtrToStructure<KB>(l); bool down = w is 0x100 or 0x104;
            if (k.Extra != Mark)
            {
                if (Capture is { } c) { if (!down) { Capture = null; ThreadPool.QueueUserWorkItem(_ => c(k.Vk)); } return 1; }
                if (k.Vk == Key())
                {
                    if (down != _down) { if (down) Gesture.Down(); else Gesture.Up(); }
                    _down = down; return 1;
                }
                if (down && !Passive(k.Vk)) Touched?.Invoke();
            }
        }
        return CallNextHookEx(0, code, w, l);
    }
    nint OnMouse(int code, nint w, nint l)
    {
        if (code >= 0 && w is 0x201 or 0x204 or 0x207) Touched?.Invoke();
        return CallNextHookEx(0, code, w, l);
    }
}

/// Types into one window, and stops the moment that is no longer what the user expects.
sealed class Keyboard : ITarget
{
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public int Type, Gap; public ushort Vk, Scan; public int Flags, Time; public nint Extra; public long Pad; } // 40 bytes on x64
    [DllImport("user32")] static extern uint SendInput(int n, INPUT[] i, int size);
    [DllImport("user32")] static extern nint GetForegroundWindow();
    [DllImport("user32")] static extern short GetAsyncKeyState(int vk);
    public nint Window { get; } = GetForegroundWindow();
    volatile bool _off;
    public bool Off => _off;
    public string Lead { get; set; } = "";
    public long Id => Window;
    public void Release() => _off = true;

    static INPUT K(ushort vk, ushort scan, int flags) => new() { Type = 1, Vk = vk, Scan = scan, Flags = flags, Extra = Hooks.Mark };

    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(nint h, char[] s, int n);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint h, out int pid);

    static double _keyTime = 0.5;
    public double KeyTime => _keyTime;
    bool? _arrows;
    /// In a spreadsheet an arrow key leaves the cell, so there corrections go the long way round.
    public bool Arrows => _arrows ??= !Sheet();
    bool Sheet()
    {
        var c = new char[512]; var title = new string(c, 0, GetWindowTextW(Window, c, c.Length));
        if (title.Contains("Google Sheets") || title.Contains("Excel")) return true;
        try { GetWindowThreadProcessId(Window, out var pid); using var p = System.Diagnostics.Process.GetProcessById(pid); return p.ProcessName.ToLowerInvariant() is "excel" or "soffice.bin" or "et"; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    public bool Do(IReadOnlyList<Step> steps)
    {
        // A held Ctrl would turn letters into shortcuts, so wait for it to come up.
        for (int i = 0; i < 100 && new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C }.Any(v => GetAsyncKeyState(v) < 0); i++) Thread.Sleep(10);
        foreach (var s in steps)
        {
            if (s.Move == Move.Rest) { Thread.Sleep(s.Count); continue; }
            var q = new List<INPUT>();
            if (s.Move == Move.Type)
            {
                foreach (var c in Lead + s.Text) { q.Add(K(0, c, 4)); q.Add(K(0, c, 6)); }
                Lead = "";
            }
            else
            {
                // Each press needs its own release: Windows merges presses that come without one.
                var (vk, scan, ext) = s.Move switch { Move.Left => ((ushort)0x25, (ushort)0x4B, 1), Move.Right => ((ushort)0x27, (ushort)0x4D, 1), _ => ((ushort)8, (ushort)0x0E, 0) };
                for (int i = 0; i < s.Count; i++) { q.Add(K(vk, scan, ext)); q.Add(K(vk, scan, ext | 2)); }
            }
            if (!Send(q)) return false;
        }
        return true;
    }

    bool Send(List<INPUT> q)
    {
        // Small batches, so a click or keypress half way through stops the rest.
        foreach (var part in q.Chunk(32))
        {
            if (_off || GetForegroundWindow() != Window) { _off = true; return false; }
            var began = System.Diagnostics.Stopwatch.GetTimestamp();
            if (SendInput(part.Length, part, Marshal.SizeOf<INPUT>()) == 0) { _off = true; return false; }
            if (part.Length >= 16) _keyTime = _keyTime * 0.8 + 0.2 * System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds / (part.Length / 2);
        }
        return true;
    }
}
