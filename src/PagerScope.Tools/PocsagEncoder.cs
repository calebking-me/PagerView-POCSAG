using PagerScope.Core;

namespace PagerScope.Tools;

// Builds POCSAG transmissions for the self-test and the "gen pocsag512|pocsag1200|pocsag2400" command
// (added by the PagerView-POCSAG fork). See PocsagDecoder for the format.
public static class PocsagEncoder
{
    // One transmission: preamble, then batches (sync codeword + 16 codewords) carrying the pages in order.
    // Returns the bits as sent (first bit first); logic 1 is the lower frequency.
    public static List<int> Transmission(IEnumerable<(TestPage Page, int Function)> pages)
    {
        var slots = new List<uint>();
        foreach (var (page, function) in pages)
        {
            // The address codeword must sit in the frame given by the capcode's low 3 bits (2 codewords per frame).
            int frame = (int)(page.Capcode & 7);
            while ((slots.Count % 16) / 2 != frame)
            {
                slots.Add(PocsagDecoder.IdleCodeword);
            }
            uint address = (uint)((page.Capcode >> 3) << 2) | (uint)(function & 3);
            slots.Add(Bch3121.Encode(address)); // flag bit (bit 20 of the 21 data bits) = 0: address
            foreach (uint data in MessageData(page))
            {
                slots.Add(Bch3121.Encode((1u << 20) | data)); // flag bit = 1: message
            }
        }
        // The page's end is marked by the idle codewords that fill the rest of the last batch.
        do
        {
            slots.Add(PocsagDecoder.IdleCodeword);
        }
        while (slots.Count % 16 != 0);

        var bits = new List<int>();
        for (int i = 0; i < 576; i++)
        {
            bits.Add((i & 1) == 0 ? 1 : 0);
        }
        for (int i = 0; i < slots.Count; i++)
        {
            if (i % 16 == 0)
            {
                AddWord(bits, PocsagDecoder.SyncCodeword);
            }
            AddWord(bits, slots[i]);
        }
        return bits;
    }

    // FSK levels for the modulator: logic 1 = lower frequency.
    public static IEnumerable<double> Levels(IEnumerable<int> bits)
    {
        return bits.Select(b => b == 1 ? -1.0 : 1.0);
    }

    private static void AddWord(List<int> bits, uint word)
    {
        for (int k = 31; k >= 0; k--)
        {
            bits.Add((int)((word >> k) & 1));
        }
    }

    // The 20-bit message codeword contents for a page: none for tone-only.
    private static IEnumerable<uint> MessageData(TestPage page)
    {
        var bits = new List<int>();
        if (page.Type == PageType.Numeric)
        {
            foreach (char c in page.Text)
            {
                int v = c switch
                {
                    >= '0' and <= '9' => c - '0',
                    'U' => 0xB,
                    ' ' => 0xC,
                    '-' => 0xD,
                    ']' => 0xE,
                    '[' => 0xF,
                    _ => throw new ArgumentException("not a numeric pager character: " + c)
                };
                AddLsbFirst(bits, v, 4);
            }
            while (bits.Count % 20 != 0)
            {
                AddLsbFirst(bits, 0xC, 4); // fill with spaces
            }
        }
        else if (page.Type == PageType.Alpha)
        {
            foreach (char c in page.Text)
            {
                AddLsbFirst(bits, c & 0x7F, 7);
            }
            AddLsbFirst(bits, 0x04, 7); // EOT after the text, as many paging terminals send
            while (bits.Count % 20 != 0)
            {
                bits.Add(0);
            }
        }
        for (int i = 0; i < bits.Count; i += 20)
        {
            uint data = 0;
            for (int k = 0; k < 20; k++)
            {
                data = (data << 1) | (uint)bits[i + k];
            }
            yield return data;
        }
    }

    private static void AddLsbFirst(List<int> bits, int value, int count)
    {
        for (int b = 0; b < count; b++)
        {
            bits.Add((value >> b) & 1);
        }
    }
}
