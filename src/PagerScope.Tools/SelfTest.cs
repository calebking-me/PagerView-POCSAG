using PagerScope.Core;

namespace PagerScope.Tools;

public static class SelfTest
{
    public static int Run()
    {
        if (Environment.GetEnvironmentVariable("PAGERSCOPE_SNRS") != null)
        {
            return IqChecks();
        }
        string[] kinds = { "flex1600-2", "flex1600-4", "flex3200-2", "flex3200-4", "pocsag512", "pocsag1200", "pocsag2400" };
        int[] rates = { 22050, 44100, 48000 };
        double[] noises = { 0, 0.08, 0.15 };
        double[] highPasses = { 0, 150, 300 };
        int failures = 0;
        foreach (string kind in kinds)
        {
            foreach (int rate in rates)
            {
                foreach (double noise in noises)
                foreach (double hp in highPasses)
                {
                    foreach (bool invert in new[] { false, true })
                    {
                        var mod = new Modulator(rate, seed: rate + (int)(noise * 1000))
                        {
                            Noise = noise,
                            Invert = invert,
                            DcOffset = 0.07,
                            ClockPpm = 150,
                            HighPassHz = hp
                        };
                        Signals.Generate(kind, mod);
                        var hub = new DecoderHub(rate);
                        var got = new List<PagerMessage>();
                        hub.MessageDecoded += got.Add;
                        hub.Process(mod.Samples);
                        hub.Flush();
                        var expected = Expected(kind);
                        var missing = expected.Where(e => !got.Any(g => Matches(e, g))).ToList();
                        var extra = got.Where(g => !expected.Any(e => Matches(e, g))).ToList();
                        // Every page must arrive intact; any other output must be flagged as damaged.
                        bool pass = missing.Count == 0 && extra.All(g => g.HasErrors);
                        if (!pass)
                        {
                            failures++;
                        }
                        Console.WriteLine($"{(pass ? "PASS" : "FAIL")} {kind,-11} {rate,6} Hz noise {noise:F2} hp {hp,3} {(invert ? "inv" : "   ")}  got {got.Count,2}, missing {missing.Count}, extra {extra.Count}, corrected bits {got.Sum(g => g.CorrectedBits)}");
                        foreach (var m in missing)
                        {
                            Console.WriteLine($"     missing {m.Capcode} {m.Type} '{m.Text}'");
                        }
                        foreach (var g in extra)
                        {
                            Console.WriteLine($"     extra   {g.Capcode} {g.Type} '{g.Text}' {g.Detail}{(g.HasErrors ? " ERR" : "")}");
                        }
                    }
                }
            }
        }
        failures += IqChecks();
        failures += FilterChecks();
        failures += ReleaseChecks();
        failures += SamePageChecks();
        failures += MeterChecks();
        failures += SoftChecks();
        failures += AlertChecks();
        Console.WriteLine(failures == 0 ? "ALL PASS" : $"{failures} FAILED");
        return failures == 0 ? 0 : 1;
    }

    // PagerView-POCSAG: keyword and capcode alerts, the CSV log and the search box (see docs/UI-AND-ALERTS.md).
    public static int AlertChecks()
    {
        var page = new PagerMessage { Capcode = 1234567, Text = "MEDIC 12 RESPOND<LF>CHEST  PAIN, 45 YO MALE. CPRS UNIT #100" };
        var checks = new (string Name, bool Got, bool Want)[]
        {
            ("keyword, any case", AlertRule.TextMatches("chest pain", page.Text, false, false), true),
            ("phrase across a line break and double space", AlertRule.TextMatches("RESPOND CHEST PAIN", page.Text, false, false), true),
            ("match case: different case", AlertRule.TextMatches("Medic", page.Text, true, false), false),
            ("match case: same case", AlertRule.TextMatches("MEDIC", page.Text, true, false), true),
            ("whole word: part of a longer word", AlertRule.TextMatches("CPR", page.Text, false, true), false),
            ("whole word: not whole word, part matches", AlertRule.TextMatches("CPR", page.Text, false, false), true),
            ("whole word: real word", AlertRule.TextMatches("unit", page.Text, false, true), true),
            ("whole word: keyword starting with #", AlertRule.TextMatches("#100", page.Text, false, true), true),
            ("whole word: number inside a number", AlertRule.TextMatches("10", page.Text, false, true), false),
            ("whole word: later copy is whole", AlertRule.TextMatches("AB", "ABC AB", false, true), true),
            ("empty keyword never matches", AlertRule.TextMatches("  ", page.Text, false, false), false),
            ("capcode list", AlertRule.CapcodeListMatches("1000000, 1234567", 1234567), true),
            ("capcode list with wildcard", AlertRule.CapcodeListMatches("7654321 123????", 1234567), true),
            ("capcode list, none match", AlertRule.CapcodeListMatches("1234568;1234569", 1234567), false),
            ("capcode list check: digits and ?", AlertRule.IsValidCapcodeList("1234567, 12?????"), true),
            ("capcode list check: letters refused", AlertRule.IsValidCapcodeList("12345a7"), false),
            ("search: all words, any order, any case", MessageSearch.Matches(MessageSearch.Words("pain medic"), page, ""), true),
            ("search: quoted phrase in order", MessageSearch.Matches(MessageSearch.Words("\"chest pain\""), page, ""), true),
            ("search: quoted phrase out of order", MessageSearch.Matches(MessageSearch.Words("\"pain chest\""), page, ""), false),
            ("search: capcode", MessageSearch.Matches(MessageSearch.Words("234567"), page, ""), true),
            ("search: grouped capcode", MessageSearch.Matches(MessageSearch.Words("7777777"), page, "", new[] { "7777777" }), true),
            ("search: label", MessageSearch.Matches(MessageSearch.Words("station"), page, "Station 4"), true),
            ("search: missing word", MessageSearch.Matches(MessageSearch.Words("medic fire"), page, ""), false),
            ("search: empty query shows everything", MessageSearch.Matches(MessageSearch.Words("   "), page, ""), true),
            ("csv: plain field", Csv.Quote("ENGINE 7") == "ENGINE 7", true),
            ("csv: comma and quotes", Csv.Quote("Say \"hi\", then go") == "\"Say \"\"hi\"\", then go\"", true),
            ("csv: formula is neutralised", Csv.Text("=HYPERLINK(\"x\")") == "'=HYPERLINK(\"x\")" && Csv.Text("+1 555") == "'+1 555" && Csv.Text("@SUM(A1)") == "'@SUM(A1)", true),
            ("csv: normal text untouched", Csv.Text("CALL 555-1234") == "CALL 555-1234", true),
            ("csv: line breaks kept on one line", Csv.OneLine("A<CR><LF>B<LF>C") == "A | B | C", true),
        };
        int failures = 0;
        foreach (var c in checks)
        {
            bool pass = c.Got == c.Want;
            failures += pass ? 0 : 1;
            Console.WriteLine($"{(pass ? "PASS" : "FAIL")} alerts: {c.Name}");
        }

        // Highest level wins (order does not matter), levels above the number switched on count as the top one,
        // and switched-off or empty rules never fire.
        var rules = new List<AlertRule>
        {
            new() { Kind = AlertMatchKind.Text, Pattern = "medic", Level = 1 },
            new() { Kind = AlertMatchKind.Capcode, Pattern = "1234567", Level = 5, Label = "Station 4" },
            new() { Kind = AlertMatchKind.Text, Pattern = "chest pain", Level = 2 },
            new() { Kind = AlertMatchKind.Text, Pattern = "MALE", Level = 4, Enabled = false },
            new() { Kind = AlertMatchKind.Text, Pattern = "", Level = 3 },
        };
        AlertRule? best = AlertRules.Evaluate(rules, page, maxLevel: 3);
        bool bestOk = best == rules[1] && AlertRules.EffectiveLevel(best, 3) == 3
            && rules[0].Hits == 1 && rules[2].Hits == 1 && rules[3].Hits == 0 && rules[4].Hits == 0;
        Console.WriteLine($"{(bestOk ? "PASS" : "FAIL")} alerts: highest level wins and is capped at the levels in use");
        AlertRule? none = AlertRules.Evaluate(rules, new PagerMessage { Capcode = 42, Text = "Nothing to see" }, 3);
        Console.WriteLine($"{(none == null ? "PASS" : "FAIL")} alerts: no rule, no alert");
        bool describe = rules[1].Describe() == "Station 4 (capcode 1234567)" && rules[2].Describe() == "keyword \"chest pain\"";
        Console.WriteLine($"{(describe ? "PASS" : "FAIL")} alerts: rule description");

        var csvPage = new PagerMessage { Time = new DateTime(2026, 12, 10, 7, 5, 9), Protocol = "POCSAG 1200", Capcode = 1234567, Type = PageType.Alpha, Text = "-Call me, \"now\"<LF>ok", FrequencyHz = 152_007_500, HasErrors = true };
        string line = Csv.PageLine(csvPage, "Hospital", "", "3 Urgent", new[] { "0000123", "0000456" });
        bool csvOk = line == "2026-12-10,07:05:09,152.0075,Hospital,POCSAG 1200,1234567,Alpha,,3 Urgent,yes,\"'-Call me, \"\"now\"\" | ok\",0000123 0000456"
            && Csv.HeaderLine.Split(',').Length == line.Split(',').Length - 1;
        Console.WriteLine($"{(csvOk ? "PASS" : "FAIL")} alerts: CSV line for a page");
        if (!csvOk)
        {
            Console.WriteLine("     got " + line);
        }
        return failures + (bestOk ? 0 : 1) + (none == null ? 0 : 1) + (describe ? 0 : 1) + (csvOk ? 0 : 1);
    }

    // FLEX sent as FM over the air and received as 8-bit IQ (as from an RTL-SDR), through RadioEngine.
    private static int IqChecks()
    {
        int failures = 0;
        const double IqRate = 2_400_000;
        const double Offset = 312_500;
        foreach (string kind in new[] { "flex1600-2", "flex1600-4", "flex3200-2", "flex3200-4", "pocsag512", "pocsag1200", "pocsag2400" })
        foreach ((double snrDb, bool neighbour) in Environment.GetEnvironmentVariable("PAGERSCOPE_SNRS") is string snrs
            ? snrs.Split(',').Select(v => (double.Parse(v), false)).ToArray()
            : new[] { (30.0, false), (14.0, false), (25.0, true) })
        {
            var mod = new Modulator(48000, seed: 7) { ClockPpm = 40 };
            Signals.Generate(kind, mod);
            float[] audio = mod.Samples;
            float peak = audio.Max(Math.Abs);
            var rng = new Random(11);
            double noiseAmp = Math.Pow(10, -snrDb / 20) * Math.Sqrt(IqRate / 20_000) * 0.25;
            int n = (int)(audio.Length * IqRate / 48000);
            var bytes = new byte[n * 2];
            double phase = 0, phase2 = 0;
            for (int k = 0; k < n; k++)
            {
                double t = k * 48000.0 / IqRate;
                int i0 = Math.Min(audio.Length - 1, (int)t);
                double dev = audio[i0] / peak * 4800;
                phase += 2 * Math.PI * (Offset + dev) / IqRate;
                double re = 0.25 * Math.Cos(phase), im = 0.25 * Math.Sin(phase);
                if (neighbour)
                {
                    // A strong carrier with its own FSK one channel (25 kHz) up.
                    phase2 += 2 * Math.PI * (Offset + 25_000 + ((k / 1500) % 2 == 0 ? 4800 : -4800)) / IqRate;
                    re += 0.5 * Math.Cos(phase2);
                    im += 0.5 * Math.Sin(phase2);
                }
                re += noiseAmp * Gauss(rng);
                im += noiseAmp * Gauss(rng);
                bytes[2 * k] = (byte)Math.Clamp(Math.Round(re * 127 + 127.4), 0, 255);
                bytes[2 * k + 1] = (byte)Math.Clamp(Math.Round(im * 127 + 127.4), 0, 255);
            }
            var engine = new RadioEngine(IqRate) { CenterHz = 0, BandwidthHz = double.Parse(Environment.GetEnvironmentVariable("PAGERSCOPE_BW") ?? "25000") };
            engine.AddChannel(Offset);
            var got = new List<PagerMessage>();
            engine.MessageDecoded += got.Add;
            var iq = new float[bytes.Length];
            for (int k = 0; k < bytes.Length; k++)
            {
                iq[k] = (bytes[k] - 127.4f) / 128f;
            }
            for (int start = 0; start < iq.Length; start += 1 << 18)
            {
                engine.ProcessIq(iq.AsSpan(start, Math.Min(1 << 18, iq.Length - start)));
            }
            engine.Flush();
            engine.Dispose();
            var expected = Expected(kind);
            var missing = expected.Where(e => !got.Any(g => Matches(e, g))).ToList();
            var extra = got.Where(g => !expected.Any(e => Matches(e, g))).ToList();
            bool pass = missing.Count == 0 && extra.All(g => g.HasErrors);
            if (!pass)
            {
                failures++;
            }
            Console.WriteLine($"{(pass ? "PASS" : "FAIL")} IQ {kind,-11} SNR {snrDb,2} dB{(neighbour ? " + strong neighbour" : "")}  got {got.Count,2}, missing {missing.Count}, extra {extra.Count}, damaged {got.Count(g => g.HasErrors)}");
        }
        return failures;
    }

    private static double Gauss(Random rng)
    {
        double u1 = 1.0 - rng.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * rng.NextDouble());
    }

    private static int FilterChecks()
    {
        var checks = new (string Name, bool Got, bool Want)[]
        {
            ("7-digit padded capcode", FilterRule.CapcodeMatches("0007630", 7630), true),
            ("9-digit padded capcode", FilterRule.CapcodeMatches("002152340", 2152340), true),
            ("unpadded capcode", FilterRule.CapcodeMatches("1025940", 1025940), true),
            ("different capcode", FilterRule.CapcodeMatches("1025940", 1025941), false),
            ("wildcard capcode", FilterRule.CapcodeMatches("12?????", 1234567), true),
            ("wildcard too short", FilterRule.CapcodeMatches("12?????", 12345678), false),
            ("padded wildcard", FilterRule.CapcodeMatches("0021927??", 2192751), true),
            ("text contains, any case", FilterRule.TextMatches("niagara alarm", "XX Niagara Alarm From 4"), true),
            ("text missing", FilterRule.TextMatches("Boeing", "Airbus"), false),
            ("text all words", FilterRule.TextMatches("Call&Jones", "please call mr jones"), true),
            ("text one word missing", FilterRule.TextMatches("Call&Jones", "please call mr smith"), false),
            ("text ? wildcard", FilterRule.TextMatches("G1?", "Room G12 now"), true),
            ("unreadable: random alpha", Readability.LooksUnreadable("mECn@QmH<4:anPYEYeK76<0RB"), true),
            ("test page: TEST", Housekeeping.LooksLikeTest("TEST"), true),
            ("test page: This is a test page", Housekeeping.LooksLikeTest("This is a test page."), true),
            ("test page: KEEP ALIVE 0042", Housekeeping.LooksLikeTest("KEEP ALIVE 0042"), true),
            ("test page: keepalive", Housekeeping.LooksLikeTest("**KEEPALIVE**"), true),
            ("test page: real page mentioning a test", Housekeeping.LooksLikeTest("Test results back for room 12, call Dr Lee"), false),
            ("test page: fire alarm test", Housekeeping.LooksLikeTest("FIRE ALARM TEST AT 1400 BLDG 4"), false),
            ("test page: timed repeat", TimedRepeat(), true),
            ("readable: sentence", Readability.LooksUnreadable("Engine 7 respond to 123 Main St, structure fire"), false),
            ("readable: e-mail", Readability.LooksUnreadable("From: alerts@noreply.example.org Message: Bed 12 cleaned"), false),
            ("readable: URL", Readability.LooksUnreadable("https://voice.google.com/u/0/voicemail"), false),
            ("readable: tracking number", Readability.LooksUnreadable("Order 12345678 shipped via UPS 1Z999AA10123456784"), false),
            ("unreadable: bracket soup", Readability.LooksUnreadable("4>[hOI?<EGbh9G9g>5?C;<ET98Qh1:RRJ3J80hREL:9EEVDGT]<LF>ZBeRXBin=Z]4[c"), true),
            ("unreadable: mixed token", Readability.LooksUnreadable("2IQSGXNWihO:?WZ^\\=ecZ9n56WY8a@IQ38iNFOAJbl?"), true),
            ("unreadable: hex-ish token", Readability.LooksUnreadable("uC000F7038F08015D5C64v"), true),
            ("readable: rapid response", Readability.LooksUnreadable("ACTUAL EVENT | SITE: MAIN | Code Blue | Location: ROOM 101 | | Event Specifics:"), false),
            ("readable: status line", Readability.LooksUnreadable("UNIT 7 STATUS #100200 [AB1/12345]"), false),
            ("readable: hospital page", Readability.LooksUnreadable("ED-CCMED26 / ED26 Priority: Normal Occupancy Details: Protocols: Standard"), false),
            ("readable: google voice link", Readability.LooksUnreadable("New voicemail from (801) 555-1212 <https://voice.google.com> Listen"), false),
            ("readable: mixed case names", Readability.LooksUnreadable("iPhone McDonald's DeWitt MacBook"), false),
        };
        int failures = 0;
        foreach (var c in checks)
        {
            bool pass = c.Got == c.Want;
            if (!pass)
            {
                failures++;
            }
            Console.WriteLine($"{(pass ? "PASS" : "FAIL")} filter: {c.Name}");
        }
        var set = new FilterSet();
        set.Rules.Add(new FilterRule { Kind = FilterKind.Capcode, Capcode = "1100100", Label = "Medic" });
        set.Rules.Add(new FilterRule { Kind = FilterKind.Text, Text = "ETA", Reject = true });
        var m = new PagerMessage { Capcode = 1100100, Text = "Medic 12, ETA 5" };
        var r = set.Evaluate(m);
        bool favWins = !r.Rejected && r.Favorite;
        Console.WriteLine($"{(favWins ? "PASS" : "FAIL")} filter: first matching rule wins (favorite above ignore)");
        var set2 = new FilterSet();
        set2.Rules.Add(new FilterRule { Kind = FilterKind.Text, Text = "ETA", Reject = true });
        set2.Rules.Add(new FilterRule { Kind = FilterKind.Capcode, Capcode = "1100100", Label = "Medic" });
        bool ignWins = set2.Evaluate(m).Rejected;
        Console.WriteLine($"{(ignWins ? "PASS" : "FAIL")} filter: first matching rule wins (ignore above favorite)");
        failures += ignWins ? 0 : 1;
        var lenRule = new FilterRule { Kind = FilterKind.Capcode, Capcode = "002152340" };
        bool lenOk = lenRule.Matches(new PagerMessage { Capcode = 2152340, LongAddress = true }) && !lenRule.Matches(new PagerMessage { Capcode = 2152340 })
            && !new FilterRule { Kind = FilterKind.Capcode, Capcode = "1234567" }.Matches(new PagerMessage { Capcode = 1234567, LongAddress = true });
        Console.WriteLine($"{(lenOk ? "PASS" : "FAIL")} filter: PDW 7/9-digit capcode length");
        failures += lenOk ? 0 : 1;
        bool andOrder = FilterRule.TextMatches("CODE&ROOM", "Code Rapid Response Location ROOM 427") && !FilterRule.TextMatches("ROOM&CODE", "Code Rapid Response Location ROOM 427");
        Console.WriteLine($"{(andOrder ? "PASS" : "FAIL")} filter: & parts in order");
        failures += andOrder ? 0 : 1;
        var g = new FilterSet();
        g.Rules.Add(new FilterRule { Kind = FilterKind.Text, Text = " <https://accounts.google.com/", Label = "Google" });
        var gm = new PagerMessage { Capcode = 5, Text = "Sign in<LF><https://accounts.google.com/x" };
        bool lfOk = g.Evaluate(gm).Favorite;
        Console.WriteLine($"{(lfOk ? "PASS" : "FAIL")} filter: line break counts as space");
        var ex = new FilterRule { Kind = FilterKind.Text, Text = "NOT FOR PUBLIC RELEASE", MatchExact = true };
        bool exOk = ex.Matches(new PagerMessage { Text = "not for public release" }) && !ex.Matches(new PagerMessage { Text = "NOT FOR PUBLIC RELEASE today" });
        var st = new FilterRule { Kind = FilterKind.Text, Text = "^SPAM ALERT" };
        bool stOk = st.Matches(new PagerMessage { Text = "SPAM ALERT 2 #1" }) && !st.Matches(new PagerMessage { Text = "Call SPAM ALERT" });
        var ct = new FilterRule { Kind = FilterKind.Capcode, Capcode = "0357266", Text = "E.R.T Unknown" };
        bool ctOk = ct.Matches(new PagerMessage { Capcode = 357266, Text = "E.R.T Unknown test" }) && !ct.Matches(new PagerMessage { Capcode = 357266, Text = "hello" });
        Console.WriteLine($"{(exOk ? "PASS" : "FAIL")} filter: PDW match exact");
        Console.WriteLine($"{(stOk ? "PASS" : "FAIL")} filter: ^ starts with");
        Console.WriteLine($"{(ctOk ? "PASS" : "FAIL")} filter: capcode + text needs both");
        failures += (exOk ? 0 : 1) + (stOk ? 0 : 1) + (ctOk ? 0 : 1);
        var k = new FilterSet();
        k.Rules.Add(new FilterRule { Kind = FilterKind.Text, Text = "SPAM ALERT 2", Reject = true });
        bool spOk = k.Evaluate(new PagerMessage { Capcode = 7, Text = "spam  alert<LF>2 call" }).Rejected;
        Console.WriteLine($"{(spOk ? "PASS" : "FAIL")} filter: extra spaces still match");
        return failures + (favWins ? 0 : 1) + (lfOk ? 0 : 1) + (spOk ? 0 : 1);
    }

    private static int SamePageChecks()
    {
        string a = "SECURITY CALLS  NEEDS: Patient Standby  LOCATION: Emergency Dept  PROBLEM:  Standby in ED 47.     CALLER: Brian  CALLBACK #: Radio";
        string b = "SECURITY CALLS  NEEDS: Patient Standby  LOCATION: Emergency DeptROBLEM:  Standby irt7D 47.     CALLER: Bri7P\" CALLBACK #: RadioR:";
        string c = "SECURITY CALLS  NEEDS: Patient Standby  LOCATION: Emergency Dept  PROBLEM:  Standby in ED 47.     CALLE07Pan  CALLBACK #: Radio!y4";
        string d = "SECURITY CALLS  NEEDS: Wheelchair  LOCATION: Main Lobby  PROBLEM:  Visitor needs help at front desk.  CALLER: Sam  CALLBACK #: 5551234";
        bool ok = SamePage.Similar(a, b) && SamePage.Similar(a, c) && SamePage.Similar(b, c) && !SamePage.Similar(a, d)
            && !SamePage.Similar("CODE BLUE RM 12", "CODE BLUE RM 14") && SamePage.Similar("CODE BLUE RM 12", "CODE BLUE  RM 12");
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")} group: same page with a few garbled characters");
        return ok ? 0 : 1;
    }

    // Feeds a FLEX-like FM burst of known strength in white noise and checks the signal bar reads it within 1.5 dB.
    private static int MeterChecks()
    {
        const double fs = 2_048_000, offset = 200_000, noiseVar = 0.01;
        int fails = 0;
        foreach (double bw in new[] { 16_000.0, 25_000.0 })
        foreach (double wantSnr in new[] { 10.0, 20.0, 30.0 })
        {
            var rng = new Random(7);
            var iqc = new IqChannel(fs, offset, bw);
            var spec = new Spectrum(4096) { BlocksPerRow = 3 };
            float[]? row = null;
            double nebw = iqc.NoiseBandwidthHz;
            double amp = Math.Sqrt(Math.Pow(10, wantSnr / 10) * noiseVar * nebw / fs);
            int total = (int)(fs * 0.4);
            var iq = new float[total * 2];
            double ph = 0;
            for (int k = 0; k < total; k++)
            {
                double u1 = 1 - rng.NextDouble(), u2 = rng.NextDouble();
                double g = Math.Sqrt(-2 * Math.Log(u1)), a = 2 * Math.PI * u2;
                double nr = g * Math.Cos(a) * Math.Sqrt(noiseVar / 2), ni = g * Math.Sin(a) * Math.Sqrt(noiseVar / 2);
                // Burst only in the middle 50 ms: the meter must not be diluted by the silence around it.
                bool on = k > fs * 0.2 && k < fs * 0.25;
                double dev = ((k / 640) % 2 == 0 ? 4800 : -4800);
                ph += 2 * Math.PI * (offset + dev) / fs;
                iq[2 * k] = (float)(nr + (on ? amp * Math.Cos(ph) : 0));
                iq[2 * k + 1] = (float)(ni + (on ? amp * Math.Sin(ph) : 0));
            }
            iqc.ReadPeakPowerDb();
            iqc.Process(iq, _ => { });
            double peak = iqc.ReadPeakPowerDb();
            // Noise row from the first (quiet) part, like the live meter between bursts.
            spec.Process(iq.AsSpan(0, (int)(fs * 0.1) * 2), r => row = r);
            double noise = SignalMeter.NoiseInChannelDb(row!, fs, nebw, 3);
            double got = SignalMeter.SnrDb(peak, noise);
            bool ok = Math.Abs(got - wantSnr) <= 1.5;
            fails += ok ? 0 : 1;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")} meter: {bw / 1000:0} kHz channel, {wantSnr:0} dB burst reads {got:0.0} dB");
        }
        return fails;
    }

    // Words through noise with known content: how many words the hard decoder gives up on does Chase repair,
    // and how many of its repairs are wrong. Wrong repairs must stay rare.
    private static int SoftChecks()
    {
        int fails = 0;
        foreach (double sigma in new[] { 0.40, 0.50, 0.60 })
        {
            var rng = new Random(3);
            int hardFail = 0, fixedOk = 0, fixedWrong = 0, hardWrong = 0;
            var rel = new float[32];
            for (int t = 0; t < 200_000; t++)
            {
                uint word = Bch3121.Encode((uint)rng.Next(1 << 21));
                uint rx = 0;
                for (int k = 0; k < 32; k++)
                {
                    double v = (((word >> k) & 1) == 1 ? 1 : -1) + sigma * Gauss(rng);
                    if (v > 0)
                    {
                        rx |= 1u << k;
                    }
                    rel[k] = (float)Math.Abs(v);
                }
                if (Bch3121.TryCorrect(rx, out uint hard, out _))
                {
                    hardWrong += hard != word ? 1 : 0;
                    continue;
                }
                hardFail++;
                if (SoftBch.TryChase(rx, rel, out uint soft, out _))
                {
                    if (soft == word) fixedOk++; else fixedWrong++;
                }
            }
            double wrongShare = fixedOk + fixedWrong > 0 ? fixedWrong / (double)(fixedOk + fixedWrong) : 0;
            bool ok = wrongShare < 0.02;
            fails += ok ? 0 : 1;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")} soft: noise {sigma:0.00}: hard decoder gave up on {hardFail}, Chase repaired {fixedOk} correctly, {fixedWrong} wrongly ({wrongShare:P1}); hard miscorrections {hardWrong}");
        }
        return fails;
    }

    private static int ReleaseChecks()
    {
        string json = "{\"tag_name\":\"Version0.8.6\",\"draft\":false,\"prerelease\":false,\"html_url\":\"https://github.com/x/y/releases/tag/Version0.8.6\",\"body\":\"notes\","
            + "\"assets\":[{\"name\":\"PagerView-0.8.6-update.zip\",\"browser_download_url\":\"u1\",\"size\":5},"
            + "{\"name\":\"PagerView-0.8.6-win-x64.zip\",\"browser_download_url\":\"u2\",\"size\":65000000}]}";
        ReleaseInfo? r = ReleaseInfo.Parse(json);
        bool ok = r != null && r.VersionText == "0.8.6" && r.ZipUrl == "u2" && r.ZipSize == 65000000
            && r.IsNewerThan("0.8.5") && !r.IsNewerThan("0.8.6") && !r.IsNewerThan("0.9")
            && ReleaseInfo.ParseVersion("Version0.8.10")! > ReleaseInfo.ParseVersion("0.8.9")!
            && ReleaseInfo.Parse("{\"tag_name\":\"v1.0\",\"prerelease\":true}") == null;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")} update: read GitHub release and compare versions");
        return ok ? 0 : 1;
    }

    private static List<TestPage> Expected(string kind)
    {
        if (kind.StartsWith("pocsag"))
        {
            return Signals.PocsagPagesA.Concat(Signals.PocsagPagesB).Select(p => p.Page).ToList();
        }
        bool four = kind.EndsWith("-4");
        bool fast = kind.Contains("3200");
        var list = new List<TestPage>(Signals.FlexPagesA);
        if (four || fast)
        {
            list.AddRange(Signals.FlexPagesB);
        }
        return list;
    }

    private static bool Matches(TestPage e, PagerMessage g)
    {
        return e.Capcode == g.Capcode && e.Type == g.Type && e.Text == g.Text && !g.HasErrors;
    }

    private static bool TimedRepeat()
    {
        var h = new Housekeeping();
        var t0 = new DateTime(2026, 12, 6, 22, 0, 0);
        bool last = false;
        for (int i = 0; i < 4; i++)
        {
            last = h.IsTimedRepeat(new PagerMessage { Time = t0.AddSeconds(300 * i + (i == 2 ? 7 : 0)), Capcode = 1234567, Text = "SYS OK" });
        }
        return last;
    }
}
