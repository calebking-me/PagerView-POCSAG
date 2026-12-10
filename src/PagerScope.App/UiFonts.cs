using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace PagerScope.App;

// PagerView-POCSAG: the typefaces PagerView uses.
//
// Two open-licensed fonts are built into PagerView.dll and loaded for this program only; nothing is installed
// in Windows and nothing is downloaded:
//  - Atkinson Hyperlegible (Braille Institute, SIL Open Font License): menus, buttons and page text. It was
//    designed so that easily confused characters look different (0 and O, 1, l and I, 5 and S, 8 and B), which
//    helps with capcodes, addresses and garbled pages.
//  - Go Mono (Bigelow & Holmes, BSD licence): times, frequencies and capcodes, where digits must line up.
// Their licences are in assets/fonts and are copied next to PagerView.exe.
//
// WinForms draws most text with GDI (TextRenderer and the Windows controls), which only knows fonts registered
// with AddFontMemResourceEx, while Font objects come from GDI+, which only knows a PrivateFontCollection.
// So each font file is given to both. A Font for a private family must be made from that FontFamily object
// (a family name alone would fall back to another font). If loading fails for any reason, Segoe UI and
// Consolas are used, as in PagerView before this change.
internal static class UiFonts
{
    private const string SansName = "Atkinson Hyperlegible";
    private const string MonoName = "Go Mono";

    private static readonly string[] Files =
    {
        "AtkinsonHyperlegible-Regular.ttf", "AtkinsonHyperlegible-Bold.ttf", "AtkinsonHyperlegible-Italic.ttf",
        "Go-Mono.ttf", "Go-Mono-Bold.ttf"
    };

    private static readonly PrivateFontCollection Collection = new();

    // The font data must stay in memory for as long as the program runs (GDI+ reads it from there).
    private static readonly List<IntPtr> Memory = new();
    private static readonly Dictionary<(bool Mono, float Size, FontStyle Style), Font> Cache = new();
    private static FontFamily? _sans;
    private static FontFamily? _mono;
    private static bool _loaded;

    // Call once at start-up, before any window is made.
    public static void Load()
    {
        if (_loaded)
        {
            return;
        }
        _loaded = true;
        try
        {
            foreach (string file in Files)
            {
                using Stream? s = typeof(UiFonts).Assembly.GetManifestResourceStream("fonts." + file);
                if (s == null)
                {
                    continue;
                }
                byte[] data = new byte[s.Length];
                s.ReadExactly(data);
                IntPtr p = Marshal.AllocCoTaskMem(data.Length);
                Marshal.Copy(data, 0, p, data.Length);
                Memory.Add(p);
                Collection.AddMemoryFont(p, data.Length);
                uint count = 0;
                AddFontMemResourceEx(p, (uint)data.Length, IntPtr.Zero, ref count);
            }
            _sans = Collection.Families.FirstOrDefault(f => f.Name == SansName);
            _mono = Collection.Families.FirstOrDefault(f => f.Name == MonoName);
        }
        catch (Exception)
        {
            // Keep the Windows fonts.
            _sans = null;
            _mono = null;
        }
    }

    // UI and page text.
    public static Font Sans(float size, FontStyle style = FontStyle.Regular) => Get(false, size, style);

    // Times, frequencies, capcodes.
    public static Font Mono(float size, FontStyle style = FontStyle.Regular) => Get(true, size, style);

    // Fonts are shared and never disposed, so asking for the same one twice costs nothing.
    private static Font Get(bool mono, float size, FontStyle style)
    {
        lock (Cache)
        {
            if (!Cache.TryGetValue((mono, size, style), out Font? font))
            {
                font = Create(mono ? _mono : _sans, mono ? "Consolas" : "Segoe UI", size, style);
                Cache[(mono, size, style)] = font;
            }
            return font;
        }
    }

    private static Font Create(FontFamily? family, string fallback, float size, FontStyle style)
    {
        if (family != null)
        {
            // A private family only has the styles that were loaded (GDI+ will not make up bold or italic
            // for it), so drop what is missing rather than fail.
            foreach (FontStyle s in new[] { style, style & ~FontStyle.Italic, style & ~FontStyle.Bold, FontStyle.Regular })
            {
                if (family.IsStyleAvailable(s))
                {
                    try
                    {
                        return new Font(family, size, s);
                    }
                    catch (ArgumentException)
                    {
                    }
                }
            }
        }
        return new Font(fallback, size, style);
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr AddFontMemResourceEx(IntPtr pbFont, uint cbFont, IntPtr pdv, ref uint pcFonts);
}
