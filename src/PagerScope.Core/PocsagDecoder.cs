using System.Text;

namespace PagerScope.Core;

// POCSAG paging (ITU-R M.584, "CCIR Radiopaging Code No. 1") at 512, 1200 and 2400 bits/s.
//
// Added by the PagerView-POCSAG fork. This file holds the whole POCSAG decoder; the rest of PagerView only
// sees it through DecoderHub, which runs one PocsagDecoder next to its FLEX decoders on the same audio.
// It reuses SymbolSlicer (clock and level recovery for FSK), Bch3121 and SoftBch (POCSAG uses exactly the
// same BCH(31,21) + even parity codeword as FLEX) and TextUtil (how control characters are shown).
//
// What is sent (all three speeds are 2-level FSK, about +/-4.5 kHz deviation):
//   preamble  at least 576 bits of 1010...
//   batch     the sync codeword 0x7CD215D8, then 16 codewords = 8 frames of 2 codewords each
//   batch     ... batches follow back to back until the transmission ends.
// Every codeword is 32 bits, sent most significant bit first:
//   bit 31 = 0  address codeword: bits 30..13 are the top 18 bits of the 21-bit capcode and bits 12..11 the
//               function (0-3, also called A-D). The low 3 bits of the capcode are not sent: they are the
//               number of the frame (0-7) the address codeword sits in.
//   bit 31 = 1  message codeword: bits 30..11 are 20 message bits.
//   bits 10..1  BCH check bits; bit 0 even parity.
//   0x7A89C197 is the idle codeword, sent wherever there is nothing else to send.
// A message is every message codeword after an address codeword, up to the next address or idle codeword;
// it carries on into the next batch when it does not fit. Numeric messages are 4-bit characters and
// alphanumeric messages 7-bit ASCII, both sent least significant bit first. Nothing in the code says which of
// the two a message is: see ChooseType. The standard sends logic 1 as the lower frequency; both polarities are
// accepted, because receivers and recording paths often invert the audio.
public sealed class PocsagDecoder
{
    public const uint SyncCodeword = 0x7CD215D8;
    public const uint IdleCodeword = 0x7A89C197;

    // The speeds listened for, all at once: each has its own slicer and state, and whichever finds sync decodes.
    public static readonly int[] Speeds = { 512, 1200, 2400 };

    // PAGERSCOPE_POCSAG=0 turns POCSAG off (FLEX only, as before the fork), for comparing test results.
    public static bool Enabled = Environment.GetEnvironmentVariable("PAGERSCOPE_POCSAG") != "0";

    // Numeric characters 0x0-0xF, the same table the FLEX decoder uses (0xA is "spare" and shown as a space,
    // 0xB = U for urgent, 0xC = space, which is also the fill after the last digit, 0xD = hyphen, 0xE/0xF = brackets).
    private const string NumericChars = "0123456789 U -][";

    // Bit errors accepted in the sync codeword when searching for a transmission, and at the place where the
    // next batch's sync codeword is expected once a transmission has been found.
    private const int AcquireTolerance = 2;
    private const int TrackTolerance = 4;

    // A batch is only believed when enough of its 16 codewords are clean (no more than one bad bit, which a random
    // 32-bit word is only 1.6 % of the time). Noise that happens to look like a sync codeword then never turns into
    // pages, while a real batch passes easily. The first batch after a sync search has to be very convincing;
    // later batches of a transmission that is already being decoded need less.
    private const int CleanWordsToStart = 6;
    private const int CleanWordsToContinue = 3;

    // A message longer than this many codewords (about 5,700 characters) is cut off, so a fault can never
    // make one grow without end.
    private const int MaxMessageWords = 2000;

    private readonly Receiver[] _receivers;

    // adaptHighPass: the audio may have been through a DC-blocking high-pass of unknown corner (a sound card, or
    // SDR software with audio filtering on). Long runs of equal bits then sag toward zero and are misread. The
    // slicers then learn that filter from their own decisions and undo it (SymbolSlicer.AdaptHighPass, the same
    // correction the FLEX decoder can use). In the self-test this takes 512-2400 bps through a 150 or 300 Hz
    // high-pass from almost nothing decoded to almost everything, and changes nothing on clean audio. Audio that
    // PagerView demodulates itself from IQ has no such filter, so it is left off there.
    public PocsagDecoder(double sampleRate, bool adaptHighPass = false)
    {
        _receivers = Speeds.Select(baud => new Receiver(this, sampleRate, baud, adaptHighPass)).ToArray();
    }

    // Called with every page as soon as it is complete.
    public Action<PagerMessage>? MessageDecoded { get; set; }

    // One line per batch received, for diagnostics (DecoderHub passes it on as FrameInfo).
    public Action<string>? BatchInfo { get; set; }

    // True while a transmission is being decoded at any speed.
    public bool Synced => _receivers.Any(r => r.Synced);

    // What is being decoded right now, e.g. "POCSAG 1200" (empty when nothing is).
    public string SyncName => _receivers.FirstOrDefault(r => r.Synced)?.Name ?? "";

    public int BatchesDecoded { get; private set; }

    public void Process(float sample)
    {
        foreach (Receiver r in _receivers)
        {
            r.Process(sample);
        }
    }

    // Ends any transmission in progress and sends out its last page; call at the end of a recording.
    public void Flush()
    {
        foreach (Receiver r in _receivers)
        {
            r.EndTransmission();
        }
    }

    // One speed: a slicer turning audio into bits, and the batch and message state for that speed.
    private sealed class Receiver
    {
        private enum State
        {
            Hunt,  // looking for a sync codeword
            Words, // reading the 16 codewords of a batch
            Sync   // reading where the next batch's sync codeword should be
        }

        private readonly PocsagDecoder _owner;
        private readonly SymbolSlicer _slicer;
        private State _state = State.Hunt;

        // The last 64 bits received, as sent (logic 1 = lower frequency), whatever the state.
        private ulong _history;
        private float _lastReliability;
        private bool _inverted;
        // False until a batch of this transmission has passed the clean-word check (see CleanWordsToStart).
        private bool _confirmed;
        private int _missedSyncs;
        private int _bitCount;
        private bool _lateSyncCheck;

        // The batch being read: codewords as received, and for each bit how sure the slicer was of it
        // (index = bit number in the codeword, bit 31 sent first), for soft-decision repair.
        private readonly uint[] _words = new uint[16];
        private readonly float[][] _reliability = Enumerable.Range(0, 16).Select(_ => new float[32]).ToArray();
        private int _wordIndex;
        private uint _current;

        // The page being received.
        private bool _open;
        private long _capcode;
        private int _function;
        private readonly List<(uint Data, bool Bad)> _message = new();
        private int _fixedBits;
        private int _repairedWords;
        private bool _errors;

        public Receiver(PocsagDecoder owner, double sampleRate, int baud, bool adaptHighPass)
        {
            _owner = owner;
            Name = "POCSAG " + baud;
            _slicer = new SymbolSlicer(sampleRate, baud) { SymbolReceived = OnSymbol };
            if (adaptHighPass)
            {
                _slicer.AdaptHighPass = true;
                _slicer.InitialCornerHz = 0;
            }
        }

        public string Name { get; }

        public bool Synced => _state != State.Hunt && _confirmed;

        public void Process(float sample)
        {
            _slicer.Process(sample);
        }

        // The slicer reports 0..3 from the lowest level to the highest; POCSAG is 2-level, so 0-1 is low and 2-3 high.
        private void OnSymbol(int symbol)
        {
            uint sent = symbol < 2 ? 1u : 0u;
            _history = (_history << 1) | sent;
            _lastReliability = (float)Math.Abs(_slicer.LastSoft);
            uint bit = _inverted ? sent ^ 1 : sent;
            switch (_state)
            {
                case State.Hunt:
                    Hunt();
                    break;
                case State.Words:
                    AddBit(bit);
                    break;
                case State.Sync:
                    _bitCount++;
                    if (_lateSyncCheck)
                    {
                        // The sync codeword may have come one bit late (the slicer gained a bit).
                        _lateSyncCheck = false;
                        if (IsSync(Recent(0), TrackTolerance))
                        {
                            SyncFound();
                        }
                        else
                        {
                            SyncMissed(); // this bit is the first of the batch if timing did not slip
                        }
                    }
                    else if (_bitCount == 32)
                    {
                        if (IsSync(Recent(0), TrackTolerance))
                        {
                            SyncFound();
                        }
                        else if (IsSync(Recent(1), TrackTolerance))
                        {
                            // One bit early (the slicer lost a bit): the newest bit is already the batch's first.
                            SyncFound();
                            AddBit(bit);
                        }
                        else
                        {
                            _lateSyncCheck = true;
                        }
                    }
                    break;
            }
        }

        private void Hunt()
        {
            uint last = (uint)_history;
            bool normal = Bch3121.PopCount(last ^ SyncCodeword) <= AcquireTolerance;
            bool inverted = !normal && Bch3121.PopCount(~last ^ SyncCodeword) <= AcquireTolerance;
            if (!normal && !inverted)
            {
                return;
            }
            _inverted = inverted;
            _confirmed = false;
            _missedSyncs = 0;
            BeginBatch();
        }

        // The 32 bits that ended 'back' bits ago, with the transmission's polarity undone.
        private uint Recent(int back)
        {
            uint w = (uint)(_history >> back);
            return _inverted ? ~w : w;
        }

        private static bool IsSync(uint word, int tolerance)
        {
            return Bch3121.PopCount(word ^ SyncCodeword) <= tolerance;
        }

        private void SyncFound()
        {
            _missedSyncs = 0;
            BeginBatch();
        }

        // No sync codeword where one should be. A single miss is ridden over (the batch after it then has to pass
        // the stricter check again, so noise after the end of a transmission is not read as pages); two in a row
        // end the transmission.
        private void SyncMissed()
        {
            if (++_missedSyncs >= 2)
            {
                EndTransmission();
                return;
            }
            _confirmed = false;
            BeginBatch();
            AddBit((uint)(_history & 1) ^ (_inverted ? 1u : 0u));
        }

        private void BeginBatch()
        {
            _state = State.Words;
            _wordIndex = 0;
            _bitCount = 0;
            _current = 0;
        }

        private void AddBit(uint bit)
        {
            _current = (_current << 1) | bit;
            _reliability[_wordIndex][31 - _bitCount] = _lastReliability;
            if (++_bitCount < 32)
            {
                return;
            }
            _words[_wordIndex] = _current;
            _current = 0;
            _bitCount = 0;
            if (++_wordIndex == 16)
            {
                _state = State.Sync;
                _lateSyncCheck = false;
                DecodeBatch();
            }
        }

        private void DecodeBatch()
        {
            int clean = 0, valid = 0;
            foreach (uint w in _words)
            {
                if (TryCorrect(w, out _, out int bits))
                {
                    valid++;
                    clean += bits <= 1 ? 1 : 0;
                }
            }
            if (clean < (_confirmed ? CleanWordsToContinue : CleanWordsToStart))
            {
                EndTransmission();
                return;
            }
            _confirmed = true;
            _owner.BatchesDecoded++;
            _owner.BatchInfo?.Invoke($"{Name} batch: {valid} of 16 codewords valid{(_inverted ? ", inverted" : "")}");
            for (int i = 0; i < 16; i++)
            {
                DecodeWord(_words[i], _reliability[i], i / 2);
            }
        }

        private void DecodeWord(uint received, float[] reliability, int frame)
        {
            bool ok = TryCorrect(received, out uint word, out int fixedBits);
            if (ok && fixedBits >= 2 && !Plausible(received ^ word, reliability))
            {
                ok = false;
            }
            bool repaired = false;
            if (!ok && _open && FlexDecoder.SoftDecision /* PAGERSCOPE_SOFT=0 turns it off for both */ && SoftBch.TryChase(received, reliability, out uint chased, out int flips) && (chased >> 31) == 1)
            {
                // Soft-decision repair is only trusted for message codewords inside a page, as in the FLEX decoder:
                // address codewords decide whether a page exists at all, so they must decode on their own.
                ok = true;
                repaired = true;
                word = chased;
                fixedBits = flips;
            }
            if (!ok)
            {
                // A damaged codeword that is still close to the idle codeword is far more likely to be a damaged
                // idle (the end of the page) than a damaged message codeword.
                if (Bch3121.PopCount(received ^ IdleCodeword) <= 4)
                {
                    FinishMessage();
                }
                else if (_open)
                {
                    AddMessageWord((received >> 11) & 0xFFFFF, bad: true, 0, false);
                }
                return;
            }
            if (word == IdleCodeword)
            {
                FinishMessage();
            }
            else if ((word >> 31) == 0)
            {
                FinishMessage();
                _open = true;
                _capcode = (((word >> 13) & 0x3FFFF) << 3) | (uint)frame;
                _function = (int)((word >> 11) & 3);
                _fixedBits = fixedBits;
                _repairedWords = 0;
                _errors = false;
                _message.Clear();
            }
            else if (_open)
            {
                AddMessageWord((word >> 11) & 0xFFFFF, bad: false, fixedBits, repaired);
            }
            // A message codeword with no address before it belongs to a page whose start was missed: dropped.
        }

        private void AddMessageWord(uint data, bool bad, int fixedBits, bool repaired)
        {
            _message.Add((data, bad));
            _errors |= bad;
            _fixedBits += fixedBits;
            _repairedWords += repaired ? 1 : 0;
            if (_message.Count >= MaxMessageWords)
            {
                FinishMessage(complete: false);
            }
        }

        // Ends the transmission being decoded: sync was lost, or the recording ended. A page still open then never
        // got the idle or address codeword that ends a complete page, so it is shown as incomplete, the way the FLEX
        // side (FragmentJoiner) shows a page whose last fragment never came: " [...]" after the text and
        // "incomplete" in the detail.
        public void EndTransmission()
        {
            FinishMessage(complete: false);
            _state = State.Hunt;
            _confirmed = false;
            _lateSyncCheck = false;
        }

        private void FinishMessage(bool complete = true)
        {
            if (!_open)
            {
                return;
            }
            _open = false;
            PageType type = PageType.Tone;
            string text = "";
            if (_message.Count > 0)
            {
                string numeric = DecodeNumeric(_message, out double numericScore);
                string alpha = DecodeAlpha(_message, out double alphaScore);
                type = ChooseType(_function, numericScore, alphaScore);
                text = type == PageType.Numeric ? numeric : alpha;
            }
            if (!complete)
            {
                text = (text + " [...]").TrimStart();
            }
            _owner.MessageDecoded?.Invoke(new PagerMessage
            {
                Time = DateTime.Now,
                Protocol = Name,
                Capcode = _capcode,
                Type = type,
                Function = _function,
                Text = text,
                HasErrors = _errors,
                CorrectedBits = _fixedBits,
                RepairedWords = _repairedWords,
                Detail = "func " + _function + (complete ? "" : " incomplete")
            });
            _message.Clear();
        }
    }

    // Hard-decision BCH correction (up to two bad bits), except that the all-zero and all-one codewords are refused.
    // Both are valid BCH codewords, but they are also exactly what a slicer gives on silence, on an unmodulated
    // carrier, or when listening at the wrong speed (before this check, a 2400 bps test signal came out of the
    // 1200 bps receiver as batches full of tone pages to capcodes 0-7).
    // A real network practically never sends them: they would be capcodes 0-7 with function 0, or a message
    // codeword of all ones.
    private static bool TryCorrect(uint received, out uint word, out int fixedBits)
    {
        return Bch3121.TryCorrect(received, out word, out fixedBits) && word != 0 && word != 0xFFFFFFFF;
    }

    // A two-bit hard correction is only believed when the bits it changes were among the ones the slicer was
    // least sure of. A codeword with four or more bad bits can be "corrected" into a different, valid codeword,
    // always by changing two bits; those two are then bits that were received correctly, usually with
    // confidence. Turning such words into damaged ones ('?' and the page marked damaged) removed every wrong but
    // unmarked page from the weak-signal over-the-air self-tests (5 SNRs x 3 speeds), at the cost of one page
    // that would have come out right.
    private const double MaxCorrectedReliability = 0.6; // average of the changed bits, relative to the word's average

    private static bool Plausible(uint changed, float[] reliability)
    {
        double mean = 0;
        foreach (float r in reliability)
        {
            mean += r;
        }
        mean /= reliability.Length;
        double sum = 0;
        int n = 0;
        for (uint d = changed; d != 0; d &= d - 1)
        {
            sum += reliability[System.Numerics.BitOperations.TrailingZeroCount(d)];
            n++;
        }
        return n == 0 || sum / n <= MaxCorrectedReliability * mean;
    }

    // Numeric or alphanumeric? POCSAG does not say. Many networks send numeric pages with function 0 and
    // alphanumeric pages with function 2 or 3 (the recording this was developed with has numeric on 0 and alpha
    // on 2), but this is only a convention. So both readings are made and the one that looks more like real
    // content wins; the function bits only tip the balance when the two are close.
    private const double FunctionBias = 0.1;

    private static PageType ChooseType(int function, double numericScore, double alphaScore)
    {
        double bias = function == 0 ? FunctionBias : -FunctionBias;
        return numericScore + bias >= alphaScore ? PageType.Numeric : PageType.Alpha;
    }

    // Bit k of a message (in the order sent): message codewords carry 20 bits each, first bit sent highest.
    private static uint BitAt(List<(uint Data, bool Bad)> words, int k)
    {
        return (words[k / 20].Data >> (19 - k % 20)) & 1;
    }

    // 4-bit characters, least significant bit first. Characters touching a damaged codeword show as '?'.
    // score: the share of characters that are digits, spaces or hyphens, which is what real numeric pages hold.
    private static string DecodeNumeric(List<(uint Data, bool Bad)> words, out double score)
    {
        var sb = new StringBuilder();
        int total = words.Count * 20;
        int likely = 0, counted = 0;
        for (int k = 0; k + 4 <= total; k += 4)
        {
            int value = 0;
            bool bad = false;
            for (int b = 0; b < 4; b++)
            {
                value |= (int)BitAt(words, k + b) << b;
                bad |= words[(k + b) / 20].Bad;
            }
            if (bad)
            {
                sb.Append('?');
                continue;
            }
            char c = NumericChars[value];
            sb.Append(c);
            counted++;
            likely += char.IsDigit(c) || c == ' ' || c == '-' ? 1 : 0;
        }
        score = counted > 0 ? (double)likely / counted : 0;
        return sb.ToString().Trim();
    }

    // 7-bit ASCII, least significant bit first. Leftover bits at the end (fewer than 7) are padding.
    // The fill after the text (NUL, ETX, EOT or ETB) is dropped. Characters touching a damaged codeword show as '?'.
    // score: the share of characters that are letters, digits or common punctuation and spacing.
    private static string DecodeAlpha(List<(uint Data, bool Bad)> words, out double score)
    {
        var chars = new List<(int Code, bool Bad)>();
        int total = words.Count * 20;
        for (int k = 0; k + 7 <= total; k += 7)
        {
            int code = 0;
            bool bad = false;
            for (int b = 0; b < 7; b++)
            {
                code |= (int)BitAt(words, k + b) << b;
                bad |= words[(k + b) / 20].Bad;
            }
            chars.Add((code, bad));
        }
        while (chars.Count > 0 && !chars[^1].Bad && chars[^1].Code is 0x00 or 0x03 or 0x04 or 0x17)
        {
            chars.RemoveAt(chars.Count - 1);
        }
        var sb = new StringBuilder();
        int likely = 0, counted = 0;
        foreach (var (code, bad) in chars)
        {
            if (bad)
            {
                sb.Append('?');
                continue;
            }
            char c = (char)code;
            TextUtil.AppendPagerChar(sb, c);
            counted++;
            likely += char.IsLetterOrDigit(c) || " \r\n.,:;!?'\"-/()@#&*+=%$<>_".IndexOf(c) >= 0 ? 1 : 0;
        }
        score = counted > 0 ? (double)likely / counted : 0;
        // As FLEX pages are shown: a line break at the very start only wastes the start of the line.
        string text = sb.ToString();
        while (text.StartsWith("<LF>", StringComparison.Ordinal) || text.StartsWith("<CR>", StringComparison.Ordinal))
        {
            text = text.Substring(4);
        }
        return TextUtil.TrimTrailingControl(text.TrimStart());
    }
}
