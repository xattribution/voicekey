using NAudio.CoreAudioApi;
using NAudio.Wave;
namespace Voicekey;

sealed class Mic : IDisposable
{
    readonly WasapiCapture _in;
    public static List<(string Id, string Name)> All()
    {
        using var e = new MMDeviceEnumerator();
        return [.. e.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).Select(d => (d.ID, d.FriendlyName))];
    }
    static MMDevice Pick(string id)
    {
        using var e = new MMDeviceEnumerator();
        if (id != "") try { var d = e.GetDevice(id); if (d.State == DeviceState.Active) return d; } catch (System.Runtime.InteropServices.COMException) { }
        return e.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
    }
    public Mic(string id, Action<float[]> heard, Action<Exception> lost)
    {
        _in = new WasapiCapture(Pick(id), true, 30) { WaveFormat = new WaveFormat(Session.Rate, 16, 1) };
        _in.DataAvailable += (_, e) =>
        {
            var f = new float[e.BytesRecorded / 2];
            for (int i = 0; i < f.Length; i++) f[i] = BitConverter.ToInt16(e.Buffer, i * 2) / 32768f;
            if (f.Length > 0) heard(f);
        };
        _in.RecordingStopped += (_, e) => { if (e.Exception is { } x) lost(x); };
        _in.StartRecording();
    }
    public void Dispose() => _in.Dispose();
}
