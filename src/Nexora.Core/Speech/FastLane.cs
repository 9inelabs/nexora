using System.Diagnostics;

namespace Nexora.Core.Speech;

/// <summary>
/// Finds references and commands in the fast recogniser's words while the pastor is still speaking.
/// The fast recogniser sends the words of the current sentence again each time they grow (every few hundred ms).
/// Anything heard in the middle of the words is reported at once; something at the very end might still grow
/// ("John chapter three" → "… verse sixteen"), so it waits until the words stop changing for a moment
/// (<see cref="SettleExact"/> for a full reference, <see cref="SettleOther"/> for the rest) or the sentence ends.
/// Each thing is reported once per sentence. Not thread-safe: call from one thread.
/// </summary>
public sealed class FastLane
{
    private readonly Func<long> _now;
    private long _sentence = 1;
    private string _text = "";
    private readonly Dictionary<string, int> _reported = [];
    private readonly Dictionary<string, (Heard H, long Since)> _waiting = [];

    /// <param name="now">The clock in milliseconds (tests pass their own).</param>
    public FastLane(Func<long>? now = null) => _now = now ?? (() => Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency);

    /// <summary>How long a full reference at the end of the words waits for more numbers.</summary>
    public TimeSpan SettleExact { get; set; } = TimeSpan.FromMilliseconds(400);
    /// <summary>How long a chapter, a book or a command at the end of the words waits.</summary>
    public TimeSpan SettleOther { get; set; } = TimeSpan.FromMilliseconds(800);

    /// <summary>A reference or command, with the sentence it came from.</summary>
    public event Action<Heard, long>? Heard;

    /// <summary>The sentence the words belong to (changes after each pause).</summary>
    public long Sentence => _sentence;
    /// <summary>How long the last thing reported waited at the end of the words before it was sure (ms; 0 when at once).</summary>
    public long LastWaitMs { get; private set; }
    public string Text => _text;

    /// <summary>The words of the sentence so far.</summary>
    public void Partial(string text) => Take(text, final: false);

    /// <summary>The sentence ended: report whatever was still waiting, then start a new sentence.</summary>
    public void Final(string text)
    {
        Take(text, final: true);
        _sentence++;
        _text = "";
        _reported.Clear();
        _waiting.Clear();
    }

    /// <summary>Call often (about every 100 ms): reports what has waited long enough at the end of the words.</summary>
    public void Tick()
    {
        var now = _now();
        foreach (var (key, w) in _waiting.ToList())
        {
            var settle = w.H.Exact ? SettleExact : SettleOther;
            if (now - w.Since < settle.TotalMilliseconds) continue;
            _waiting.Remove(key);
            LastWaitMs = now - w.Since;
            Report(key, w.H, 1);
        }
    }

    /// <summary>Last words that mean more numbers are coming ("… chapter three verse", "… eight twenty").</summary>
    private static readonly HashSet<string> MoreComing =
    [
        "verse", "vers", "verses", "versus", "chapter", "chapters", "and", "to", "through", "till", "until", "from", "colon",
        "twenty", "thirty", "forty", "fourty", "fifty", "sixty", "seventy", "eighty", "ninety", "hundred", "first", "second", "third",
    ];

    private void Take(string text, bool final)
    {
        _text = text;
        var now = _now();
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var more = !final && words.Length > 0 && MoreComing.Contains(words[^1].ToLowerInvariant().Trim(',', '.', ':'));
        var counts = new Dictionary<string, int>();
        var stillWaiting = new HashSet<string>();
        foreach (var h in SpokenReferences.Find(text))
        {
            var key = h.Kind + "|" + h.Label;
            var n = counts.GetValueOrDefault(key) + 1;
            counts[key] = n;
            if (_reported.GetValueOrDefault(key) >= n) continue;
            // At the end of the words, or the speaker is plainly not finished ("John chapter three verse"):
            // a chapter or a command waits; a full reference waits only when its last number could still grow.
            if (!final && (h.AtEnd || more && (!h.Exact || IsNumberWord(words[^1]))))
            {
                stillWaiting.Add(key);
                // Keep the time it was first seen at the end, so a steady stream of the same words still settles.
                _waiting[key] = _waiting.TryGetValue(key, out var w) ? (h, w.Since) : (h, now);
                continue;
            }
            LastWaitMs = _waiting.TryGetValue(key, out var was) ? now - was.Since : 0;
            _waiting.Remove(key);
            Report(key, h, n);
        }
        // Something that was waiting at the end but grew into something else ("John 3" → "John 3:16") is dropped.
        foreach (var key in _waiting.Keys.Where(k => !stillWaiting.Contains(k)).ToList()) _waiting.Remove(key);
    }

    private static bool IsNumberWord(string w) => w.ToLowerInvariant() is "twenty" or "thirty" or "forty" or "fourty" or "fifty" or "sixty" or "seventy" or "eighty" or "ninety" or "hundred";

    private void Report(string key, Heard h, int n)
    {
        _reported[key] = Math.Max(n, _reported.GetValueOrDefault(key) + 1);
        Heard?.Invoke(h, _sentence);
    }
}
