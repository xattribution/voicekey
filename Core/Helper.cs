using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
namespace Voicekey;

public interface ISpeech : IDisposable
{
    string Backend { get; }
    string Run(ReadOnlyMemory<float> pcm, IReadOnlyList<string> words);
}

/// The speech engine in a program of its own. A graphics driver keeps memory and a busy thread
/// until the program that used it closes, so closing this one is what gives everything back.
public sealed class Helper : ISpeech
{
    readonly Process _p; readonly BinaryWriter _out; readonly BinaryReader _in; readonly object _gate = new(); bool _closed;
    public string Backend { get; }

    public Helper(string program, string option)
    {
        var to = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        var from = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        _out = new(to); _in = new(from);
        var start = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, ArgumentList = { option, to.GetClientHandleAsString(), from.GetClientHandleAsString() } };
        // This NVIDIA feature saves about 6 ms a reading and costs 2.6 GB of graphics memory.
        start.Environment["GGML_VK_DISABLE_COOPMAT2"] = "1";
        try { _p = Process.Start(start)!; } catch { to.Dispose(); from.Dispose(); throw; }
        to.DisposeLocalCopyOfClientHandle(); from.DisposeLocalCopyOfClientHandle();
        try { Backend = Answer(); } catch { Dispose(); throw; }
    }

    string Answer()
    {
        bool good; string s;
        try { good = _in.ReadBoolean(); s = _in.ReadString(); } catch (EndOfStreamException e) { throw new IOException("The speech engine stopped.", e); }
        return good ? s : throw new InvalidOperationException(s);
    }

    public string Run(ReadOnlyMemory<float> pcm, IReadOnlyList<string> words)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            _out.Write(string.Join('\n', words)); _out.Write(pcm.Length); _out.Write(MemoryMarshal.AsBytes(pcm.Span)); _out.Flush();
            return Answer();
        }
    }

    /// The other side: runs until the program that started it closes the pipe.
    public static int Serve(string from, string to, Func<Speech> open)
    {
        using var i = new BinaryReader(new AnonymousPipeClientStream(PipeDirection.In, from)); using var o = new BinaryWriter(new AnonymousPipeClientStream(PipeDirection.Out, to));
        void Say(bool good, string s) { o.Write(good); o.Write(s); o.Flush(); }
        Speech speech;
        try { speech = open(); Say(true, speech.Backend); } catch (Exception e) { Say(false, e.Message); return 1; }
        var tape = new float[Session.Rate * 40];
        while (true)
        {
            string words; int n;
            try { words = i.ReadString(); n = i.ReadInt32(); if (n > tape.Length) tape = new float[n]; i.BaseStream.ReadExactly(MemoryMarshal.AsBytes(tape.AsSpan(0, n))); }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { return 0; }
            try { Say(true, speech.Run(tape.AsMemory(0, n), words.Split('\n', StringSplitOptions.RemoveEmptyEntries))); }
            catch (IOException) { return 0; }
            catch (Exception e) { Say(false, e.Message); }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_closed) return; _closed = true;
            try { _out.Dispose(); } catch (IOException) { }
            _in.Dispose();
            try { if (!_p.WaitForExit(300)) _p.Kill(); } catch (InvalidOperationException) { }
            _p.Dispose();
        }
    }
}
