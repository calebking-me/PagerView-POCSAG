namespace PagerScope.App;

// Signal monitor: the last few milliseconds of SDR# audio as a waveform, plus a level histogram.
// Clean FLEX shows flat-topped steps with 2 (or 4) clear peaks in the histogram; clipping, a weak
// signal or SDR#'s audio filter shows up as cut-off tops, a squashed trace or smeared peaks.
public sealed class SignalScope : Control
{
    private const int HistogramWidth = 90;
    private const int Bins = 48;
    private readonly float[] _ring = new float[16384];
    private readonly object _lock = new();
    private int _write;
    private int _sampleRate = 48000;
    private Theme _theme = Theme.Dark;

    public SignalScope()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = 120;
        Tag = "keep-colour";
    }

    public Theme Theme
    {
        get => _theme;
        set
        {
            _theme = value;
            Invalidate();
        }
    }

    // PagerView-POCSAG: the waveform colour chosen in View > Spectrum and waterfall colours (Color.Empty = the theme's own).
    public Color TraceColor { get; set; } = Color.Empty;

    public int SampleRate
    {
        get => _sampleRate;
        set => _sampleRate = Math.Max(8000, value);
    }

    // Called from the audio thread.
    public void Push(ReadOnlySpan<float> samples)
    {
        lock (_lock)
        {
            foreach (float s in samples)
            {
                _ring[_write] = s;
                _write = (_write + 1) & (_ring.Length - 1);
            }
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            Array.Clear(_ring);
        }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Color back = _theme.ChartBack;
        Color trace = !TraceColor.IsEmpty ? TraceColor : _theme.IsDark ? Color.FromArgb(80, 230, 110) : Color.FromArgb(0, 140, 60);
        Color grid = _theme.ChartGrid;
        g.Clear(back);

        int scopeWidth = Math.Max(10, Width - HistogramWidth - 1);
        int h = Height;

        // About 40 ms on screen: 64 symbols at 1600 baud.
        int window = Math.Min(_ring.Length / 2, (int)(_sampleRate * 0.04));
        int histWindow = Math.Min(_ring.Length - 1, (int)(_sampleRate * 0.25));
        float[] view = new float[window];
        float[] hist = new float[histWindow];
        lock (_lock)
        {
            for (int i = 0; i < histWindow; i++)
            {
                hist[i] = _ring[(_write - histWindow + i) & (_ring.Length - 1)];
            }
        }
        Array.Copy(hist, histWindow - window, view, 0, window);

        float peak = 0;
        foreach (float v in hist)
        {
            peak = Math.Max(peak, Math.Abs(v));
        }
        // Zoom in on quiet audio (up to 4x) so the shape is still visible; full scale is the red line.
        float scale = Math.Max(peak * 1.1f, 0.25f);
        float Y(float v) => h / 2f - v / scale * (h / 2f - 4);

        using (var gridPen = new Pen(grid))
        {
            g.DrawLine(gridPen, 0, h / 2, scopeWidth, h / 2);
            for (int i = 1; i < 8; i++)
            {
                int x = scopeWidth * i / 8;
                g.DrawLine(gridPen, x, 0, x, h);
            }
        }
        using (var clipPen = new Pen(Color.FromArgb(170, 220, 60, 50)) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash })
        {
            if (scale >= 0.98f)
            {
                g.DrawLine(clipPen, 0, Y(1), scopeWidth, Y(1));
                g.DrawLine(clipPen, 0, Y(-1), scopeWidth, Y(-1));
            }
        }

        // Min/max per pixel column keeps fast edges visible at any width.
        using (var pen = new Pen(trace))
        {
            for (int x = 0; x < scopeWidth; x++)
            {
                int a = x * window / scopeWidth;
                int b = Math.Max(a + 1, (x + 1) * window / scopeWidth);
                float lo = float.MaxValue, hi = float.MinValue;
                for (int i = a; i < b && i < window; i++)
                {
                    lo = Math.Min(lo, view[i]);
                    hi = Math.Max(hi, view[i]);
                }
                if (lo <= hi)
                {
                    float y1 = Y(hi), y2 = Y(lo);
                    g.DrawLine(pen, x, y1, x, Math.Max(y2, y1 + 1));
                }
            }
        }

        // Histogram of levels over the last quarter second, drawn sideways on the right.
        int[] counts = new int[Bins];
        foreach (float v in hist)
        {
            int bin = (int)((1 - (v / scale + 1) / 2) * Bins);
            counts[Math.Clamp(bin, 0, Bins - 1)]++;
        }
        int max = Math.Max(1, counts.Max());
        int hx = scopeWidth + 1;
        using (var sep = new Pen(_theme.Border))
        {
            g.DrawLine(sep, scopeWidth, 0, scopeWidth, h);
        }
        using (var bar = new SolidBrush(Color.FromArgb(_theme.IsDark ? 200 : 255, trace)))
        {
            float binHeight = (h - 8) / (float)Bins;
            for (int i = 0; i < Bins; i++)
            {
                int len = counts[i] * (HistogramWidth - 6) / max;
                if (len > 0)
                {
                    g.FillRectangle(bar, hx + 2, 4 + i * binHeight, len, Math.Max(1, binHeight - 0.5f));
                }
            }
        }

        string note;
        Color noteColour = _theme.Text;
        if (peak >= 0.98f)
        {
            note = "Clipping: turn SDR# volume down";
            noteColour = Color.FromArgb(240, 90, 80);
        }
        else if (peak < 0.02f)
        {
            note = "No audio";
            noteColour = Color.FromArgb(230, 180, 60);
        }
        else if (peak < 0.15f)
        {
            note = $"Quiet ({peak * 100:0}% peak): turn SDR# volume up a little";
            noteColour = Color.FromArgb(230, 180, 60);
        }
        else
        {
            note = $"Peak {peak * 100:0}%";
        }
        TextRenderer.DrawText(g, note, Font, new Point(6, 4), noteColour);
        TextRenderer.DrawText(g, "levels", Font, new Rectangle(hx, h - 18, HistogramWidth - 2, 16), _theme.DimText, TextFormatFlags.HorizontalCenter);
    }
}
