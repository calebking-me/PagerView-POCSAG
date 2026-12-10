namespace PagerScope.Core;

// Runs several FLEX decoders side by side on the same audio and keeps, for each frame, the copy
// with the most valid codewords. The decoders differ in how much low-frequency loss they undo:
// sound-card and SDR audio paths often contain a DC-blocking high-pass, which makes long runs of
// equal symbols sag toward zero and ruins 4-level data. The corner of that filter is not known,
// so a small bank of corrections is tried and the frame decides which one worked.
// PagerView-POCSAG: the hub also runs one PocsagDecoder on the same audio (see the _pocsag field), so every
// channel and the sound-card input decode FLEX and POCSAG at the same time with no setting to choose.
public sealed class DecoderHub
{
    // Each chain: the high-pass corner it undoes, and whether it also runs decision feedback for whatever
    // low-frequency loss the simple correction does not cover (sharper filters).
    private static readonly (double CornerHz, bool Feedback, bool Adaptive, double Baseline)[] AudioChains = BuildChains();

    // Audio demodulated here from IQ has no unknown filtering, only possible slow drift from tuning error.
    private static readonly (double CornerHz, bool Feedback, bool Adaptive, double Baseline)[] IqChains =
    {
        (0, false, false, 0), (-30, false, false, 0), (0, false, false, 0.1)
    };

    private readonly (double CornerHz, bool Feedback, bool Adaptive, double Baseline)[] Chains;

    private static (double, bool, bool, double)[] BuildChains()
    {
        string? spec = Environment.GetEnvironmentVariable("PAGERSCOPE_CHAINSET");
        if (!string.IsNullOrEmpty(spec))
        {
            // e.g. "0,150,a0,a200,f150": plain corner, a = adaptive from that corner, f = feedback.
            double bg = double.Parse(Environment.GetEnvironmentVariable("PAGERSCOPE_BG") ?? "0.3", System.Globalization.CultureInfo.InvariantCulture);
            return spec.Split(',').Select(t => t[0] switch
            {
                'a' => (double.Parse(t[1..]), false, true, 0.0),
                'f' => (double.Parse(t[1..]), true, false, 0.0),
                'b' => (double.Parse(t[1..]), false, false, bg),
                _ => (double.Parse(t, System.Globalization.CultureInfo.InvariantCulture), false, false, 0.0)
            }).ToArray();
        }
        // Plain decoding, then a spread of high-pass corrections, each with baseline restoration to absorb
        // the mismatch between the guessed corner and the real one (about +/-30 Hz is tolerated).
        return new (double, bool, bool, double)[]
        {
            (0, false, false, 0), (-80, false, false, 0), (-160, false, false, 0),
            (0, false, false, 0.2), (60, false, false, 0.2), (120, false, false, 0.2), (180, false, false, 0.2),
            (250, false, false, 0.2), (330, false, false, 0.2), (420, false, false, 0.2), (520, false, false, 0.2)
        };
    }

    private readonly (HighPassCompensator Compensator, FlexDecoder Decoder)[] _chains;
    private readonly Dictionary<(int, int), Pending> _pending = new();
    private long _samples;

    // PagerView-POCSAG: POCSAG decoding (all three speeds) next to the FLEX chains. It gets the gain-adjusted audio
    // and does its own high-pass correction (see PocsagDecoder's constructor), and its pages go straight out:
    // POCSAG has no frames to pick a best copy of and no fragments to join. Null when turned off with PAGERSCOPE_POCSAG=0.
    private readonly PocsagDecoder? _pocsag;

    private sealed class Pending
    {
        public long FirstSample;
        public FlexFrame Best = null!;
        public int Chain;
    }

    // fromIq: the audio comes from PagerScope's own demodulator rather than from another program's audio output.
    public DecoderHub(double sampleRate, bool fromIq = false)
    {
        Chains = fromIq && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PAGERSCOPE_CHAINSET")) ? IqChains : AudioChains;
        SampleRate = sampleRate;
        _joiner.MessageReady += m => MessageDecoded?.Invoke(m);
        _chains = new (HighPassCompensator, FlexDecoder)[Chains.Length];
        for (int i = 0; i < Chains.Length; i++)
        {
            var decoder = new FlexDecoder(sampleRate, Chains[i].Feedback, Chains[i].Adaptive ? Chains[i].CornerHz : null, Chains[i].Baseline);
            int chain = i;
            decoder.FrameDecoded = f => OnFrame(chain, f);
            _chains[i] = (new HighPassCompensator(sampleRate, Chains[i].Adaptive ? 0 : Chains[i].CornerHz), decoder);
        }
        if (PocsagDecoder.Enabled)
        {
            _pocsag = new PocsagDecoder(sampleRate, adaptHighPass: !fromIq)
            {
                MessageDecoded = m => MessageDecoded?.Invoke(m),
                BatchInfo = s => FrameInfo?.Invoke(s)
            };
        }
    }

    public double SampleRate { get; }

    public float Gain { get; set; } = 1f;

    public event Action<PagerMessage>? MessageDecoded;

    private readonly FragmentJoiner _joiner = new();

    public event Action<string>? FrameInfo;

    public double InputLevel { get; private set; }

    public bool Synced => _chains.Any(c => c.Decoder.Synced) || _pocsag?.Synced == true;

    // What has sync, for the status display: "FLEX", or e.g. "POCSAG 1200" (PagerView-POCSAG).
    public string SyncName => _pocsag?.Synced == true && !_chains.Any(c => c.Decoder.Synced) ? _pocsag.SyncName : "FLEX";

    // POCSAG batches received (PagerView-POCSAG); FramesDecoded counts FLEX frames only.
    public int PocsagBatches => _pocsag?.BatchesDecoded ?? 0;

    public int FramesDecoded { get; private set; }

    // Which high-pass correction won the last frame, in Hz (0 = none needed).
    public double LastCorrectionHz { get; private set; }

    public void Process(ReadOnlySpan<float> samples)
    {
        float gain = Gain;
        double peak = 0;
        for (int n = 0; n < samples.Length; n++)
        {
            float s = samples[n] * gain;
            double a = Math.Abs(s);
            if (a > peak)
            {
                peak = a;
            }
            for (int i = 0; i < _chains.Length; i++)
            {
                _chains[i].Decoder.Process(_chains[i].Compensator.Process(s));
            }
            _pocsag?.Process(s);
        }
        _samples += samples.Length;
        InputLevel = peak;
        FlushPending(false);
    }

    // Emits frames still waiting for slower decoders; call at the end of a recording.
    public void Flush()
    {
        FlushPending(true);
        _joiner.Flush();
        _pocsag?.Flush();
    }

    private void OnFrame(int chain, FlexFrame frame)
    {
        var key = (frame.Cycle, frame.Frame);
        if (Environment.GetEnvironmentVariable("PAGERSCOPE_CHAINS") == "1")
        {
            Console.Error.WriteLine($"   chain {(Chains[chain].Adaptive ? "a" : Chains[chain].Baseline > 0 ? "b" : "")}{Chains[chain].CornerHz}{(Chains[chain].Feedback ? "+fb" : "")} learnt {_chains[chain].Decoder.LearntCornerHz:0} {frame.Cycle}.{frame.Frame} valid {frame.ValidWords} errs {frame.Messages.Count(m => m.HasErrors)}/{frame.Messages.Count}");
        }
        if (!_pending.TryGetValue(key, out Pending? p))
        {
            _pending[key] = new Pending { FirstSample = _samples, Best = frame, Chain = chain };
            return;
        }
        if (Score(frame) > Score(p.Best))
        {
            p.Best = frame;
            p.Chain = chain;
        }
    }

    private static int Score(FlexFrame f)
    {
        // Clean pages count most: idle and fill words are easy to receive and can outnumber the page words,
        // so a chain that gets more of them right is not necessarily the one that got the pages.
        // Clean alphanumeric pages are the strongest sign: their text is checked word by word. Numeric and
        // tone pages are short and appear easily out of a misread phase, so they count for little.
        int score = f.ValidWords;
        foreach (PagerMessage m in f.Messages)
        {
            if (!m.HasErrors)
            {
                score += m.Type == PageType.Alpha ? 60 : 5;
            }
        }
        return score;
    }

    // All decoders finish the same frame within a few symbols of each other; 0.3 s is ample.
    private void FlushPending(bool all)
    {
        _joiner.Poll(_samples / SampleRate);
        if (_pending.Count == 0)
        {
            return;
        }
        long wait = (long)(0.3 * SampleRate);
        foreach (var key in _pending.Where(p => all || _samples - p.Value.FirstSample > wait).Select(p => p.Key).ToList())
        {
            Pending p = _pending[key];
            _pending.Remove(key);
            FramesDecoded++;
            LastCorrectionHz = Chains[p.Chain].CornerHz;
            FrameInfo?.Invoke($"FLEX {p.Best.Mode} {p.Best.Cycle:D2}.{p.Best.Frame:D3}: {p.Best.ValidWords} valid words, correction {Chains[p.Chain].CornerHz} Hz{(Chains[p.Chain].Feedback ? " + feedback" : "")}");
            foreach (PagerMessage m in p.Best.Messages)
            {
                _joiner.Add(m, _samples / SampleRate);
            }
        }
    }
}
