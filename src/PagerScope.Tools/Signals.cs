using PagerScope.Core;

namespace PagerScope.Tools;

public static class Signals
{
    public static readonly TestPage[] FlexPagesA =
    {
        new(1100100, PageType.Alpha, "FLEX alpha test: Medic 12 to County General, ETA 5 min"),
        new(123456, PageType.Numeric, "3035551212"),
        new(1933000, PageType.Tone, ""),
    };

    public static readonly TestPage[] FlexPagesB =
    {
        new(500000, PageType.Alpha, "Second phase message"),
    };

    // PagerView-POCSAG: two transmissions. The first has a page in frame 0, a tone-only page, and two alpha pages
    // in frame 7 whose text runs on into later batches (the second over several); the second has a numeric page
    // with every common numeric character and the highest capcode.
    public static readonly (TestPage Page, int Function)[] PocsagPagesA =
    {
        (new(123456, PageType.Numeric, "3035551212"), 0),
        (new(1933001, PageType.Tone, ""), 1),
        (new(1234567, PageType.Alpha, "POCSAG alpha test: Medic 12 to County General, ETA 5 min"), 3),
        (new(311327, PageType.Alpha, "Building alarm: AHU-2 supply fan failed at 18:13, zone temperature 81F and rising. " +
            "Maintenance on call please check the roof unit and reply with ETA. (Long enough to span several batches.)"), 2),
    };

    public static readonly (TestPage Page, int Function)[] PocsagPagesB =
    {
        (new(8045, PageType.Numeric, "911 555-0123 U [42]"), 0),
        (new(2097151, PageType.Alpha, "Highest capcode"), 3),
    };

    public static void Generate(string kind, Modulator mod)
    {
        mod.Silence(0.3);
        if (kind.StartsWith("pocsag"))
        {
            int speed = int.Parse(kind.Substring(6));
            mod.Symbols(PocsagEncoder.Levels(PocsagEncoder.Transmission(PocsagPagesA)), speed);
            mod.Silence(0.5);
            mod.Symbols(PocsagEncoder.Levels(PocsagEncoder.Transmission(PocsagPagesB)), speed);
            mod.Silence(0.3);
            return;
        }
        {
            string[] parts = kind.Substring(4).Split('-');
            int baud = int.Parse(parts[0]);
            int levels = int.Parse(parts[1]);
            // Dotting so a receiver can lock before the first frame.
            mod.Symbols(Enumerable.Range(0, 200).Select(i => (i & 1) == 0 ? 1.0 : -1.0), 1600);
            for (int f = 0; f < 3; f++)
            {
                var phases = new uint[4][];
                phases[0] = FlexEncoder.BuildPhase(f == 1 ? Array.Empty<TestPage>() : FlexPagesA);
                phases[1] = FlexEncoder.BuildPhase(levels == 4 ? FlexPagesB : Array.Empty<TestPage>());
                phases[2] = FlexEncoder.BuildPhase(baud == 3200 ? FlexPagesB : Array.Empty<TestPage>());
                phases[3] = FlexEncoder.BuildPhase(Array.Empty<TestPage>());
                foreach (var run in FlexEncoder.Frame(3, 40 + f, baud, levels, phases).GroupBy(_ => 0))
                {
                    foreach (var (level, b) in run)
                    {
                        mod.Symbols(new[] { level }, b);
                    }
                }
            }
        }
        mod.Silence(0.3);
    }
}
