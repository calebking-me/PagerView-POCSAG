using System.Globalization;
using PagerScope.Core;
using PagerScope.Tools;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;

if (args.Length == 0)
{
    Console.WriteLine("pagerscope-cli decode <file.wav>");
    Console.WriteLine("pagerscope-cli gen <flex1600-2|flex1600-4|flex3200-2|flex3200-4|pocsag512|pocsag1200|pocsag2400> <out.wav> [--rate N] [--noise X] [--invert] [--ppm N]");
    Console.WriteLine("pagerscope-cli selftest");
    Console.WriteLine("pagerscope-cli alerttest");
    return 1;
}

string Opt(string name, string fallback)
{
    int i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
}

bool Flag(string name) => Array.IndexOf(args, name) >= 0;

switch (args[0])
{
    case "decode":
    {
        float[] samples = WavFile.Read(args[1], out int rate);
        var hub = new DecoderHub(rate, fromIq: Flag("--iq"));
        int count = 0;
        if (Flag("--frames"))
        {
            hub.FrameInfo += s => Console.WriteLine("  " + s);
        }
        hub.MessageDecoded += m =>
        {
            count++;
            Console.WriteLine($"{m.Protocol,-12} {m.CapcodeText,10} {m.Type,-7} {m.Detail,-22} {m.Text}{(m.HasErrors ? " [ERR]" : "")}{(m.RepairedWords > 0 ? $" [SOFT {m.RepairedWords}]" : "")}");
        };
        int chunk = int.Parse(Opt("--chunk", "0"));
        if (chunk > 0)
        {
            for (int i = 0; i < samples.Length; i += chunk)
            {
                hub.Process(samples.AsSpan(i, Math.Min(chunk, samples.Length - i)));
            }
        }
        else
        {
            hub.Process(samples);
        }
        Console.Error.WriteLine($"{count} messages before flush");
        hub.Flush();
        Console.Error.WriteLine($"{count} messages from {samples.Length / (double)rate:F1} s at {rate} Hz");
        return 0;
    }
    case "filtertest":
    {
        // filtertest <filters.ini> <wav>: which decoded pages a rule set would ignore, and which rule did it.
        FilterSet set = FilterSet.Load(args[1]);
        float[] samples = WavFile.Read(args[2], out int rate);
        var hub = new DecoderHub(rate);
        var got = new List<PagerMessage>();
        hub.MessageDecoded += got.Add;
        hub.Process(samples);
        hub.Flush();
        foreach (PagerMessage m in got)
        {
            FilterResult r = set.Evaluate(m);
            int idx = -1;
            for (int i = 0; i < set.Rules.Count; i++)
            {
                if (set.Rules[i].Reject && set.Rules[i].Matches(m)) { idx = i; break; }
            }
            string rule = idx >= 0 ? $"rule #{idx} kind {set.Rules[idx].Kind} capcode '{set.Rules[idx].Capcode}' textlen {set.Rules[idx].Text.Length}" : "";
            Console.WriteLine($"{m.CapcodeText} {m.Type} rejected={r.Rejected} fav={r.Favorite} unreadable={Readability.LooksUnreadable(m.Text)} test={Housekeeping.LooksLikeTest(m.Text)} {rule}");
        }
        return 0;
    }
    case "radio":
    {
        // radio <file.cs8|.cu8> <centreHz> <rate> <channelHz>...: same as iq, through RadioEngine (as the app does).
        bool signed = !args[1].EndsWith(".cu8", StringComparison.OrdinalIgnoreCase);
        using var engine = new RadioEngine(double.Parse(args[3]), signed) { CenterHz = double.Parse(args[2]), BandwidthHz = double.Parse(Opt("--bw", "25000")) };
        foreach (string a in args.Skip(4).TakeWhile(a => !a.StartsWith("--")))
        {
            engine.AddChannel(double.Parse(a));
        }
        engine.MessageDecoded += m => Console.WriteLine($"{m.FrequencyHz / 1e6:F4} {m.CapcodeText,10} {m.Type,-7} {m.Text}{(m.HasErrors ? " [ERR]" : "")}");
        if (Flag("--frames"))
        {
            foreach (var ch in engine.Channels) ch.Hub.FrameInfo += f => Console.WriteLine("  " + f);
        }
        int rows = 0;
        float[]? sum = null;
        engine.SpectrumRow += r =>
        {
            rows++;
            sum ??= new float[r.Length];
            for (int i = 0; i < r.Length; i++) sum[i] = Math.Max(sum[i] == 0 ? -999 : sum[i], r[i]);
        };
        using var stream = File.OpenRead(args[1]);
        byte[] raw = new byte[1 << 18];
        int got;
        while ((got = stream.Read(raw, 0, raw.Length)) > 0)
        {
            var copy = raw.AsSpan(0, got).ToArray();
            // A file reads far faster than real time; wait for the queue rather than dropping.
            int before = engine.Dropped;
            engine.Enqueue(copy, got);
            while (engine.Dropped > before)
            {
                Thread.Sleep(5);
                before = engine.Dropped;
                engine.Enqueue(copy, got);
            }
        }
        Thread.Sleep(500);
        engine.Dispose();
        engine.Flush();
        Console.Error.WriteLine($"{rows} spectrum rows");
        if (sum != null)
        {
            // Strongest bins (peak hold) as frequencies.
            double rate = double.Parse(args[3]);
            foreach (int i in Enumerable.Range(0, sum.Length).OrderByDescending(i => sum[i]).Take(8))
                Console.Error.WriteLine($"  peak {(double.Parse(args[2]) + (i - sum.Length / 2) * rate / sum.Length) / 1e6:F4} MHz {sum[i]:F1} dB");
        }
        return 0;
    }
    case "iq":
    {
        // iq <file.cs8|.cu8> <centreHz> <rate> <channelHz>...: decode FLEX channels straight from an IQ recording.
        string path = args[1];
        double centre = double.Parse(args[2]);
        double rate = double.Parse(args[3]);
        bool unsigned = path.EndsWith(".cu8", StringComparison.OrdinalIgnoreCase);
        var channels = new List<(double Freq, IqChannel Chan, DecoderHub Hub)>();
        foreach (string a in args.Skip(4).Where(a => !a.StartsWith("--")))
        {
            double f = double.Parse(a);
            var chan = new IqChannel(rate, f - centre);
            var hub = new DecoderHub(chan.OutputRate, fromIq: true);
            double freq = f;
            hub.MessageDecoded += m => Console.WriteLine($"{freq / 1e6:F4} {m.Protocol,-12} {m.CapcodeText,10} {m.Type,-7} {m.Detail,-22} {m.Text}{(m.HasErrors ? " [ERR]" : "")}");
            if (Flag("--frames"))
            {
                hub.FrameInfo += s => Console.WriteLine($"  {freq / 1e6:F4} {s}");
            }
            channels.Add((f, chan, hub));
        }
        using var stream = File.OpenRead(path);
        byte[] raw = new byte[1 << 20];
        float[] iq = new float[raw.Length];
        int got;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        long total = 0;
        while ((got = stream.Read(raw, 0, raw.Length)) > 0)
        {
            got &= ~1;
            for (int k = 0; k < got; k++)
            {
                iq[k] = unsigned ? (raw[k] - 127.5f) / 128f : (sbyte)raw[k] / 128f;
            }
            total += got / 2;
            foreach (var c in channels)
            {
                c.Chan.Process(iq.AsSpan(0, got), a => c.Hub.Process(a));
            }
        }
        foreach (var c in channels)
        {
            c.Hub.Flush();
        }
        Console.Error.WriteLine($"{total / rate:F1} s of IQ in {sw.Elapsed.TotalSeconds:F1} s, {channels.Count} channels, audio at {channels[0].Chan.OutputRate} Hz");
        return 0;
    }
    case "gen":
    {
        int rate = int.Parse(Opt("--rate", "22050"));
        var mod = new Modulator(rate, int.Parse(Opt("--seed", "1")))
        {
            DcOffset = double.Parse(Opt("--dc", "0")),
            HighPassHz = double.Parse(Opt("--hp", "0")),
            LowPassHz = double.Parse(Opt("--lp", "0")),
            Clip = double.Parse(Opt("--clip", "0")),
            Noise = double.Parse(Opt("--noise", "0")),
            Invert = Flag("--invert"),
            ClockPpm = double.Parse(Opt("--ppm", "0"))
        };
        Signals.Generate(args[1], mod);
        WavFile.Write16(args[2], mod.Samples, rate);
        return 0;
    }
    case "symtest":
        SymTest.Run(int.Parse(args[1]), double.Parse(args[2]), int.Parse(args[3]), double.Parse(args[4]), args.Length > 5 ? double.Parse(args[5]) : 0);
        return 0;
    case "filters":
    {
        // Round-trips a filters.ini and reports what was read (no message content is printed).
        FilterSet set = FilterSet.Load(args[1]);
        Console.WriteLine($"{set.Rules.Count} rules: {set.Rules.Count(r => r.Reject)} ignore, {set.Rules.Count(r => !r.Reject)} favorite, {set.Rules.Count(r => r.Kind == FilterKind.Capcode)} capcode, {set.Rules.Count(r => r.Kind == FilterKind.Text)} text");
        set.Save(args[2]);
        return 0;
    }
    case "readable":
    {
        // Reports which lines of a text file look unreadable (prints only counts unless --show).
        int flagged = 0;
        int total = 0;
        foreach (string line in File.ReadAllLines(args[1]))
        {
            if (line.Trim().Length == 0)
            {
                continue;
            }
            total++;
            if (Readability.LooksUnreadable(line))
            {
                flagged++;
                if (Flag("--show"))
                {
                    Console.WriteLine("FLAG " + line);
                }
            }
        }
        Console.WriteLine($"{flagged} of {total} flagged");
        return 0;
    }
    case "selftest":
        return SelfTest.Run();
    case "alerttest":
        // PagerView-POCSAG: only the quick alert, CSV and search checks (they also run as part of selftest).
        return SelfTest.AlertChecks() == 0 ? 0 : 1;
    default:
        Console.Error.WriteLine("unknown command");
        return 1;
}
