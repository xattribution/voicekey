using System.Runtime.InteropServices;
using System.Text;
namespace Voicekey;

/// Speech models, through transcribe.cpp 0.6.0. The params struct is filled in by
/// the library, then edited at the offsets of its x64 layout.
public sealed unsafe class Speech : IDisposable
{
    const string L = "transcribe";
    [DllImport(L)] static extern int transcribe_init_backends([MarshalAs(UnmanagedType.LPUTF8Str)] string dir);
    [DllImport(L)] static extern nuint transcribe_abi_struct_size(int which);
    [DllImport(L)] static extern int transcribe_open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, IntPtr load, byte* session, out IntPtr s);
    [DllImport(L)] static extern void transcribe_session_params_init(byte* p);
    [DllImport(L)] static extern void transcribe_close(IntPtr s);
    [DllImport(L)] static extern int transcribe_run(IntPtr s, float* pcm, int n, byte* p);
    [DllImport(L)] static extern void transcribe_run_params_init(byte* p);
    [DllImport(L)] static extern IntPtr transcribe_full_text(IntPtr s);
    [DllImport(L)] static extern IntPtr transcribe_get_model(IntPtr s);
    [DllImport(L)] static extern IntPtr transcribe_model_backend(IntPtr m);
    [DllImport(L)] static extern IntPtr transcribe_status_string(int s);
    [DllImport(L)] static extern void transcribe_log_set(IntPtr cb, IntPtr user);

    [StructLayout(LayoutKind.Sequential)]
    struct RunParams
    {
        public ulong Size; public int Task, Timestamps, Pnc, Itn, Diarize;
        public IntPtr Language, Target; public byte KeepTags; public IntPtr Family; public int Drafts;
        public IntPtr Vocabulary; public int VocabularyCount; public IntPtr Prompt, Prefix; public int Style;
    }

    static bool _ready;
    readonly object _gate = new();
    IntPtr _s;
    public string Backend { get; }

    public static void Init(string nativeDir)
    {
        if (_ready) return;
        NativeLibrary.SetDllImportResolver(typeof(Speech).Assembly, (name, asm, path) =>
        {
            if (name != L) return IntPtr.Zero;
            var file = Path.Combine(nativeDir, OperatingSystem.IsWindows() ? "transcribe.dll" : OperatingSystem.IsMacOS() ? "libtranscribe.dylib" : "libtranscribe.so");
            return NativeLibrary.Load(file, asm, DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.SafeDirectories);
        });
        Check(transcribe_init_backends(nativeDir), "starting the speech engine");
        _ready = true;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SessionParams { public ulong Size; public int Threads, Kv, Context; }

    /// A few threads are enough: with a graphics card they mostly wait for it.
    public Speech(string model, int threads = 0)
    {
        byte* raw = stackalloc byte[256];
        transcribe_session_params_init(raw);
        ((SessionParams*)raw)->Threads = threads;
        Check(transcribe_open(model, IntPtr.Zero, raw, out _s), "loading " + Path.GetFileName(model));
        Backend = Marshal.PtrToStringUTF8(transcribe_model_backend(transcribe_get_model(_s))) ?? "";
    }

    public string Run(ReadOnlyMemory<float> pcm, IReadOnlyList<string> words)
    {
        if (pcm.Length < 1600) return "";
        lock (_gate)
        {
            if (_s == IntPtr.Zero) return "";
            // Room to spare, so a larger struct from the library cannot run past the end.
            byte* raw = stackalloc byte[512];
            transcribe_run_params_init(raw);
            var p = (RunParams*)raw;
            if (p->Size != (ulong)sizeof(RunParams)) throw new InvalidOperationException($"Speech engine mismatch ({p->Size} vs {sizeof(RunParams)}).");
            var en = Marshal.StringToCoTaskMemUTF8("en");
            var terms = words.Select(Marshal.StringToCoTaskMemUTF8).ToArray();
            try
            {
                p->Language = en;
                fixed (IntPtr* t = terms)
                fixed (float* a = pcm.Span)
                {
                    if (terms.Length > 0) { p->Vocabulary = (IntPtr)t; p->VocabularyCount = terms.Length; }
                    Check(transcribe_run(_s, a, pcm.Length, raw), "transcribing");
                }
                return (Marshal.PtrToStringUTF8(transcribe_full_text(_s)) ?? "").Trim();
            }
            finally { Marshal.FreeCoTaskMem(en); foreach (var t in terms) Marshal.FreeCoTaskMem(t); }
        }
    }

    static void Check(int status, string doing)
    {
        if (status != 0) throw new InvalidOperationException($"Problem {doing}: {Marshal.PtrToStringUTF8(transcribe_status_string(status))}");
    }

    public void Dispose() { lock (_gate) { if (_s != IntPtr.Zero) transcribe_close(_s); _s = IntPtr.Zero; } }
}
