using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PagerScope.App;

// A small spectrum + waterfall for the SDR's whole band, SDR#-style: a tuning line marks the frequency
// being decoded; click anywhere or drag the line to tune (snapped to the FLEX 12.5 kHz grid). Dragging
// elsewhere pans, the mouse wheel zooms around the pointer, right-click adds or removes extra channels.
public sealed class WaterfallControl : Control
{
    public sealed record Marker(double FrequencyHz, bool Synced, bool Monitored);

    // One control can draw the spectrum, the waterfall, or both; two linked instances with a splitter
    // between them give the SDR#-style layout with a draggable divider.
    public bool ShowSpectrum { get; init; } = true;

    public bool ShowWaterfall { get; init; } = true;

    private int SpectrumHeight => !ShowSpectrum ? 0 : ShowWaterfall ? 44 : Math.Max(10, Height - AxisHeight);

    private int AxisHeight => ShowSpectrum ? 14 : 0;

    // Raised when this control's zoom or pan changes, so a linked control can follow.
    public event Action<double, double>? ViewChanged;

    public void FollowView(double low, double high)
    {
        if (Math.Abs(low - _viewLowHz) < 1 && Math.Abs(high - _viewHighHz) < 1)
        {
            return;
        }
        _viewLowHz = low;
        _viewHighHz = high;
        RedrawAll();
    }
    private const int HistoryRows = 160;
    private readonly List<float[]> _history = new();
    private Bitmap? _fall;
    private int[] _palette = DisplayColors.BuildPalette(DisplayColors.Palettes[0].Stops);
    private double _viewLowHz = -1.2e6;
    private double _viewHighHz = 1.2e6;
    private Point _dragStart;
    private double _dragLow, _dragHigh;
    private bool _dragging;
    private bool _draggingLine;
    private double _dragExcessHz;

    // Dragging past the edge of what the dongle can see asks for the dongle to be retuned by this much (SDR#-style).
    public event Action<double>? CentreShiftRequested;
    private bool _moved;
    private float[]? _last;
    private Theme _theme = Theme.Dark;

    public WaterfallControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Tag = "keep-colour";
        Height = 150;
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

    public double CenterHz { get; set; } = 930e6;

    public double SampleRate { get; set; } = 2.4e6;

    // Colour scale: the floor is the dB level drawn black, the range how many dB above it reach full colour.
    public float FloorDb { get; set; } = -95;

    public float RangeDb { get; set; } = 50;

    public IReadOnlyList<Marker> Markers { get; set; } = Array.Empty<Marker>();

    // PagerView-POCSAG: colours chosen in View > Spectrum and waterfall colours. Color.Empty means the theme's own colour.
    public Color SpectrumLineColor { get; set; } = Color.Empty;

    public Color SpectrumBackColor { get; set; } = Color.Empty;

    public bool SpectrumFill { get; set; }

    // The waterfall colour scale (see DisplayColors); redraws the history in the new colours.
    public void SetPalette((float T, Color C)[] stops)
    {
        _palette = DisplayColors.BuildPalette(stops);
        RedrawAll();
    }

    // Snap for new channels: FLEX channels sit on a 12.5 kHz grid.
    public double ChannelStepHz { get; set; } = 12_500;

    // Width of the shaded band drawn around each channel (the decoder's filter width).
    public double BandwidthHz { get; set; } = 25_000;

    // The tuning line (absolute Hz); NaN = none.
    public double TunedHz { get; set; } = double.NaN;

    // Raised when the user clicks or drags the tuning line to a new frequency (snapped).
    public event Action<double>? TuneRequested;

    public event Action<double>? ChannelAddRequested;

    public event Action<double>? ChannelRemoveRequested;

    public event Action<double>? ChannelMonitorRequested;

    public double ViewSpanHz => _viewHighHz - _viewLowHz;

    public double ViewCenterHz => (_viewHighHz + _viewLowHz) / 2;

    public void ResetView()
    {
        SetView(-SampleRate / 2, SampleRate / 2);
    }

    public void Zoom(double factor, double aroundOffsetHz = double.NaN)
    {
        double mid = double.IsNaN(aroundOffsetHz) ? (_viewLowHz + _viewHighHz) / 2 : aroundOffsetHz;
        double low = mid - (mid - _viewLowHz) / factor;
        double high = mid + (_viewHighHz - mid) / factor;
        SetView(low, high);
    }

    // Shows a span around a frequency (absolute Hz).
    public void ShowAround(double frequencyHz, double spanHz)
    {
        double mid = frequencyHz - CenterHz;
        SetView(mid - spanHz / 2, mid + spanHz / 2);
    }

    private void SetView(double low, double high)
    {
        double half = SampleRate / 2;
        double span = Math.Clamp(high - low, 20_000, SampleRate);
        double mid = (low + high) / 2;
        mid = Math.Clamp(mid, -half + span / 2, half - span / 2);
        _viewLowHz = mid - span / 2;
        _viewHighHz = mid + span / 2;
        RedrawAll();
        ViewChanged?.Invoke(_viewLowHz, _viewHighHz);
    }

    // One row of dB values across the full band (0 Hz in the middle). Call on the UI thread.
    public void AddRow(float[] db)
    {
        _last = db;
        _history.Add(db);
        if (_history.Count > HistoryRows)
        {
            _history.RemoveAt(0);
        }
        EnsureBitmap();
        if (_fall == null)
        {
            return;
        }
        ScrollAndDraw(db);
        Invalidate();
    }

    public void Clear()
    {
        _history.Clear();
        _last = null;
        RedrawAll();
    }

    public void RedrawAll()
    {
        _fall?.Dispose();
        _fall = null;
        EnsureBitmap();
        if (_fall != null)
        {
            foreach (float[] row in _history)
            {
                ScrollAndDraw(row);
            }
        }
        Invalidate();
    }

    private int FallHeight => Math.Max(1, Height - SpectrumHeight - AxisHeight);

    private void EnsureBitmap()
    {
        if (!ShowWaterfall || Width < 4 || Height < SpectrumHeight + AxisHeight + 4)
        {
            return;
        }
        if (_fall == null || _fall.Width != Width || _fall.Height != FallHeight)
        {
            _fall?.Dispose();
            _fall = new Bitmap(Width, FallHeight, PixelFormat.Format32bppRgb);
            using Graphics g = Graphics.FromImage(_fall);
            g.Clear(Color.Black);
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        RedrawAll();
    }

    private void ScrollAndDraw(float[] db)
    {
        Bitmap bmp = _fall!;
        int w = bmp.Width, h = bmp.Height;
        BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppRgb);
        try
        {
            int stride = data.Stride;
            var pixels = new int[stride / 4 * h];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            // Move everything down one row, then draw the new row at the top.
            Array.Copy(pixels, 0, pixels, stride / 4, pixels.Length - stride / 4);
            float[] line = Resample(db, w);
            for (int x = 0; x < w; x++)
            {
                pixels[x] = Colour(line[x]);
            }
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    // Maximum of the FFT bins under each pixel of the current view.
    private float[] Resample(float[] db, int width)
    {
        var line = new float[width];
        int n = db.Length;
        double binHz = SampleRate / n;
        for (int x = 0; x < width; x++)
        {
            double f0 = _viewLowHz + (_viewHighHz - _viewLowHz) * x / width;
            double f1 = _viewLowHz + (_viewHighHz - _viewLowHz) * (x + 1) / width;
            int b0 = (int)Math.Floor(f0 / binHz + n / 2.0);
            int b1 = Math.Max(b0, (int)Math.Floor(f1 / binHz + n / 2.0) - 1);
            float max = float.MinValue;
            for (int b = Math.Max(0, b0); b <= Math.Min(n - 1, b1); b++)
            {
                max = Math.Max(max, db[b]);
            }
            line[x] = max == float.MinValue ? -200 : max;
        }
        return line;
    }

    private int Colour(float db)
    {
        float t = (db - FloorDb) / Math.Max(1, RangeDb);
        int i = (int)Math.Clamp(t * 255, 0, 255);
        return _palette[i];
    }

    private double OffsetAt(int x) => _viewLowHz + (_viewHighHz - _viewLowHz) * x / Math.Max(1, Width);

    private float XOf(double frequencyHz) => (float)((frequencyHz - CenterHz - _viewLowHz) / (_viewHighHz - _viewLowHz) * Width);

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Color back = SpectrumBackColor.IsEmpty ? _theme.ChartBack : SpectrumBackColor;
        g.Clear(back);
        int w = Width;

        // dB grid (every 10 dB) when the spectrum has room for it.
        if (ShowSpectrum && SpectrumHeight > 60)
        {
            using var gridPen = new Pen(_theme.ChartGrid);
            Font gridFont = UiFonts.Mono(7.5f);
            for (int db = (int)Math.Ceiling(FloorDb / 10) * 10; db <= FloorDb + RangeDb; db += 10)
            {
                float y = SpectrumHeight - 2 - (db - FloorDb) / Math.Max(1, RangeDb) * (SpectrumHeight - 4);
                g.DrawLine(gridPen, 0, y, w, y);
                TextRenderer.DrawText(g, db.ToString(), gridFont, new Point(2, (int)y - 12), _theme.DimText);
            }
        }

        // Spectrum line.
        if (ShowSpectrum && _last != null && w > 2)
        {
            float[] line = Resample(_last, w);
            var pts = new PointF[w];
            for (int x = 0; x < w; x++)
            {
                float t = (line[x] - FloorDb) / Math.Max(1, RangeDb);
                pts[x] = new PointF(x, SpectrumHeight - 2 - Math.Clamp(t, 0, 1) * (SpectrumHeight - 4));
            }
            Color lineColour = !SpectrumLineColor.IsEmpty ? SpectrumLineColor : _theme.IsDark ? Color.FromArgb(120, 200, 255) : Color.FromArgb(0, 90, 170);
            if (SpectrumFill)
            {
                // A soft fill under the line (PagerView-POCSAG).
                var area = new PointF[w + 2];
                Array.Copy(pts, area, w);
                area[w] = new PointF(w - 1, SpectrumHeight);
                area[w + 1] = new PointF(0, SpectrumHeight);
                using var fill = new SolidBrush(Color.FromArgb(_theme.IsDark ? 46 : 40, lineColour));
                g.FillPolygon(fill, area);
            }
            using var pen = new Pen(lineColour);
            g.DrawLines(pen, pts);
        }

        // Frequency axis.
        double span = _viewHighHz - _viewLowHz;
        if (AxisHeight > 0)
        {
        using (var axisBrush = new SolidBrush(_theme.ChartAxis))
        {
            g.FillRectangle(axisBrush, 0, SpectrumHeight, w, AxisHeight);
        }
        double step = NiceStep(span / Math.Max(1, w / 90.0));
        double first = Math.Ceiling((CenterHz + _viewLowHz) / step) * step;
        Font font = UiFonts.Mono(7.5f);
        using (var tick = new Pen(_theme.DimText))
        {
            for (double f = first; f < CenterHz + _viewHighHz; f += step)
            {
                float x = XOf(f);
                g.DrawLine(tick, x, SpectrumHeight, x, SpectrumHeight + 3);
                string label = (f / 1e6).ToString(step < 10_000 ? "0.0000" : step < 100_000 ? "0.000" : "0.00");
                TextRenderer.DrawText(g, label, font, new Point((int)x + 2, SpectrumHeight), _theme.DimText);
            }
        }
        }

        if (_fall != null)
        {
            g.DrawImageUnscaled(_fall, 0, SpectrumHeight + AxisHeight);
        }

        // Channel markers: green while that channel has FLEX sync.
        Font markerFont = UiFonts.Mono(7.5f, FontStyle.Bold);
        foreach (Marker m in Markers)
        {
            if (!double.IsNaN(TunedHz) && Math.Abs(m.FrequencyHz - TunedHz) < 1000)
            {
                continue;
            }
            float x = XOf(m.FrequencyHz);
            if (x < -40 || x > w + 40)
            {
                continue;
            }
            Color c = m.Synced ? SyncedColour : WaitingColour;
            float bw = (float)(BandwidthHz / span * w);
            using (var band = new SolidBrush(Color.FromArgb(m.Monitored ? 60 : 35, c)))
            {
                g.FillRectangle(band, x - bw / 2, 0, Math.Max(2, bw), ShowSpectrum ? SpectrumHeight : Height);
            }
            using (var pen = new Pen(c, m.Monitored ? 2 : 1) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot })
            {
                g.DrawLine(pen, x, 0, x, Height);
            }
            TextRenderer.DrawText(g, (m.FrequencyHz / 1e6).ToString("0.0000"), markerFont, new Point((int)x + 3, 2), c);
        }
        if (!double.IsNaN(TunedHz))
        {
            float x = XOf(TunedHz);
            bool synced = Markers.Any(m => Math.Abs(m.FrequencyHz - TunedHz) < 1000 && m.Synced);
            Color c = synced ? SyncedColour : TunedColour;
            float bw = (float)(BandwidthHz / span * w);
            using (var band = new SolidBrush(Color.FromArgb(45, c)))
            {
                g.FillRectangle(band, x - bw / 2, 0, Math.Max(2, bw), Height);
            }
            using (var pen = new Pen(c, 2))
            {
                g.DrawLine(pen, x, 0, x, Height);
            }
            Font big = UiFonts.Mono(9f, FontStyle.Bold);
            string label = (TunedHz / 1e6).ToString("0.0000") + " MHz";
            Size size = TextRenderer.MeasureText(label, big);
            int lx = (int)x + 5;
            int ly = ShowWaterfall ? SpectrumHeight + AxisHeight + 2 : 16;
            if (lx + size.Width > w)
            {
                lx = (int)x - 5 - size.Width;
            }
            using (var labelBack = new SolidBrush(Color.FromArgb(170, 0, 0, 0)))
            {
                g.FillRectangle(labelBack, lx - 2, ly, size.Width + 4, size.Height);
            }
            TextRenderer.DrawText(g, label, big, new Point(lx, ly), c);
        }
        using (var border = new Pen(_theme.Border))
        {
            g.DrawRectangle(border, 0, 0, w - 1, Height - 1);
        }
    }

    // Channel markers: green with sync, amber while waiting, the tuning line red until it has sync.
    private static readonly Color SyncedColour = Color.FromArgb(76, 206, 122);
    private static readonly Color WaitingColour = Color.FromArgb(232, 168, 56);
    private static readonly Color TunedColour = Color.FromArgb(236, 84, 72);

    private static double NiceStep(double raw)
    {
        double p = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        foreach (double m in new[] { 1.0, 2.0, 2.5, 5.0, 10.0 })
        {
            if (m * p >= raw)
            {
                return m * p;
            }
        }
        return 10 * p;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        Zoom(e.Delta > 0 ? 1.4 : 1 / 1.4, OffsetAt(e.X));
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        Focus();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            _dragStart = e.Location;
            _dragLow = _viewLowHz;
            _dragHigh = _viewHighHz;
            _dragExcessHz = 0;
            _moved = false;
            // Grabbing the tuning line drags the tuning; anywhere else drags the view.
            _draggingLine = !double.IsNaN(TunedHz) && Math.Abs(e.X - XOf(TunedHz)) <= 6;
            _dragging = !_draggingLine;
        }
        else if (e.Button == MouseButtons.Right)
        {
            ShowMenu(e.Location);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool nearLine = !double.IsNaN(TunedHz) && Math.Abs(e.X - XOf(TunedHz)) <= 6;
        Cursor = _draggingLine || nearLine ? Cursors.SizeWE : Cursors.Default;
        if (_draggingLine && Math.Abs(e.X - _dragStart.X) > 1)
        {
            _moved = true;
            double hz = Snap(CenterHz + OffsetAt(e.X));
            if (Math.Abs(hz - TunedHz) > 1)
            {
                TunedHz = hz;
                Invalidate();
            }
            return;
        }
        if (_dragging && Math.Abs(e.X - _dragStart.X) > 3)
        {
            _moved = true;
            double hzPerPixel = (_dragHigh - _dragLow) / Math.Max(1, Width);
            double shift = -(e.X - _dragStart.X) * hzPerPixel;
            SetView(_dragLow + shift, _dragHigh + shift);
            // Whatever the view could not move (already at the edge, or zoomed all the way out) moves the dongle instead.
            _dragExcessHz = (_dragLow + shift) - _viewLowHz;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
        {
            if (_draggingLine && _moved)
            {
                TuneRequested?.Invoke(TunedHz);
            }
            else if (_dragging && _moved && Math.Abs(_dragExcessHz) >= 5_000)
            {
                CentreShiftRequested?.Invoke(Math.Round(_dragExcessHz / 5_000) * 5_000);
            }
            else if (!_moved)
            {
                // A plain click tunes there.
                double hz = Snap(CenterHz + OffsetAt(e.X));
                TunedHz = hz;
                Invalidate();
                TuneRequested?.Invoke(hz);
            }
        }
        _dragging = false;
        _draggingLine = false;
    }

    private double Snap(double hz) => Math.Round(hz / ChannelStepHz) * ChannelStepHz;

    private void ShowMenu(Point at)
    {
        double hz = CenterHz + OffsetAt(at.X);
        double tolerance = Math.Max(15_000, (_viewHighHz - _viewLowHz) / Math.Max(1, Width) * 8);
        Marker? near = Markers.OrderBy(m => Math.Abs(m.FrequencyHz - hz)).FirstOrDefault(m => Math.Abs(m.FrequencyHz - hz) < tolerance);
        var menu = new ContextMenuStrip();
        bool nearIsTuned = near != null && !double.IsNaN(TunedHz) && Math.Abs(near.FrequencyHz - TunedHz) < 1000;
        if (near != null && !nearIsTuned)
        {
            menu.Items.Add($"Tune to {near.FrequencyHz / 1e6:0.0000} MHz (signal monitor)", null, (_, _) => ChannelMonitorRequested?.Invoke(near.FrequencyHz));
            menu.Items.Add($"Stop decoding {near.FrequencyHz / 1e6:0.0000} MHz", null, (_, _) => ChannelRemoveRequested?.Invoke(near.FrequencyHz));
        }
        else if (near == null)
        {
            double snapped = Snap(hz);
            menu.Items.Add($"Also decode {snapped / 1e6:0.0000} MHz (extra channel)", null, (_, _) => ChannelAddRequested?.Invoke(snapped));
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Zoom in", null, (_, _) => Zoom(2, OffsetAt(at.X)));
        menu.Items.Add("Zoom out", null, (_, _) => Zoom(0.5, OffsetAt(at.X)));
        menu.Items.Add("Show the whole band", null, (_, _) => ResetView());
        _theme.ApplyMenu(menu);
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(this, at);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _fall?.Dispose();
        }
        base.Dispose(disposing);
    }
}
