using System.Globalization;
using System.Text;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
namespace Voicekey;

/// A tiny model that marks the words the speaker took back: "Thursday, no wait, Friday" keeps
/// only "Friday". It can only leave words out, so it never adds or answers anything.
public sealed class Cutter : IDisposable
{
    const int Room = 190, Overlap = 40;       // word pieces per pass, and words shared between passes
    public const float Sure = 0.8f;
    readonly InferenceSession _net;
    readonly Dictionary<string, int> _vocab;
    readonly int _cls, _sep, _unk;

    public Cutter(byte[] model, IEnumerable<string> vocab)
    {
        using var o = new SessionOptions { IntraOpNumThreads = Math.Min(4, Environment.ProcessorCount), GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL };
        o.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        _net = new InferenceSession(model, o);
        _vocab = vocab.Select((w, i) => (w, i)).ToDictionary(x => x.w, x => x.i);
        _cls = _vocab["[CLS]"]; _sep = _vocab["[SEP]"]; _unk = _vocab["[UNK]"];
    }

    public static IEnumerable<string> Lines(byte[] vocab) => Encoding.UTF8.GetString(vocab).Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Length > 0);

    public string Clean(string text)
    {
        var words = Text.Words(text);
        if (words.Length < 2) return text;
        var p = Odds(words);
        var gone = p.Select(x => x > Sure).ToArray();
        Doubt(words, gone);
        return gone.Contains(true) && gone.Contains(false) ? Text.Without(words, gone) : text;
    }

    static readonly HashSet<string> Cues = ["no", "wait", "sorry", "actually", "mean", "meant", "scratch", "forget", "never", "correction", "rather", "oops", "delete", "strike", "ignore", "make", "well", "nope"];

    /// Dropping four words or more takes proof: the speaker said something like "no wait" or
    /// "scratch that", or began the same words again. Without it, everything stays.
    static void Doubt(string[] words, bool[] gone)
    {
        for (int i = 0; i < words.Length; i++)
        {
            if (!gone[i]) continue;
            int end = i; while (end < words.Length && gone[end]) end++;
            var run = words[i..end].Select(Text.Bare).Where(w => w.Length > 0).ToArray();
            if (run.Length >= 4 && !run.TakeLast(6).Any(Cues.Contains))
            {
                var next = words[end..Math.Min(words.Length, end + run.Length + 3)].Select(Text.Bare).ToHashSet();
                if (run.Count(next.Contains) * 2 < run.Length) for (int k = i; k < end; k++) gone[k] = false;
            }
            i = end;
        }
    }

    public float[] Odds(string[] words)
    {
        var pieces = words.Select(Pieces).ToArray(); var odds = new float[words.Length];
        for (int from = 0; from < words.Length;)
        {
            int to = from, n = 0;
            while (to < words.Length && n + pieces[to].Count <= Room) n += pieces[to++].Count;
            if (to == from) { from++; continue; }       // one endless "word": leave it alone
            var part = Pass(pieces[from..to]);
            // In the shared words, the pass that sees more on both sides wins.
            for (int i = from; i < to; i++) if (from == 0 || i >= from + Overlap / 2) odds[i] = part[i - from];
            if (to == words.Length) break;
            from = Math.Max(from + 1, to - Overlap);
        }
        return odds;
    }

    float[] Pass(List<int>[] words)
    {
        var ids = new List<long> { _cls }; var at = new int[words.Length];
        for (int i = 0; i < words.Length; i++) { at[i] = ids.Count; foreach (var x in words[i]) ids.Add(x); }
        ids.Add(_sep);
        int[] shape = [1, ids.Count];
        using var r = _net.Run([
            NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(ids.ToArray(), shape)),
            NamedOnnxValue.CreateFromTensor("attention_mask", new DenseTensor<long>(Enumerable.Repeat(1L, ids.Count).ToArray(), shape))]);
        var y = r[0].AsTensor<float>();
        return [.. at.Select(t => { var d = y[0, t, 0] - y[0, t, 1]; return 1 / (1 + MathF.Exp(d)); })];
    }

    /// The same splitting the model was trained with (uncased BERT WordPiece).
    internal List<int> Pieces(string word)
    {
        var ids = new List<int>(); var cur = new StringBuilder();
        void Flush() { if (cur.Length > 0) { Split(cur.ToString(), ids); cur.Clear(); } }
        foreach (var c in word.ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || char.IsControl(c)) continue;
            if (char.IsPunctuation(c) || c is '$' or '+' or '<' or '=' or '>' or '^' or '`' or '|' or '~') { Flush(); Split(c.ToString(), ids); }
            else cur.Append(c);
        }
        Flush();
        if (ids.Count == 0) ids.Add(_unk);
        return ids;
    }

    void Split(string s, List<int> ids)
    {
        int start = ids.Count;
        if (s.Length > 100) { ids.Add(_unk); return; }
        for (int i = 0; i < s.Length;)
        {
            int j = s.Length, id = -1;
            for (; j > i; j--) if (_vocab.TryGetValue(i == 0 ? s[..j] : "##" + s[i..j], out id)) break;
            if (j == i) { ids.RemoveRange(start, ids.Count - start); ids.Add(_unk); return; }
            ids.Add(id); i = j;
        }
    }

    public void Dispose() => _net.Dispose();
}
