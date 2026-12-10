using System.Drawing.Drawing2D;

namespace PagerScope.App;

// PagerView-POCSAG: small flat controls that draw themselves in the theme colours, for the reworked look.
// Windows' own TrackBar and Label cannot follow a dark theme, so these replace them where it shows.

// A slider: same members PagerView used from TrackBar (Minimum, Maximum, Value, Orientation, Scroll when the
// user moves it, ValueChanged on any change). Vertical sliders have their minimum at the bottom, like TrackBar.
// Click or drag anywhere on the track, turn the mouse wheel, or use the arrow, Page and Home/End keys.
public sealed class FlatSlider : Control, IThemed
{
    private int _min;
    private int _max = 10;
    private int _value;
    private bool _dragging;
    private bool _hover;
    private Theme _theme = Theme.Dark;

    public FlatSlider()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                 | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        TabStop = true;
        Size = new Size(28, 120);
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

    public Orientation Orientation { get; set; } = Orientation.Vertical;

    public int Minimum
    {
        get => _min;
        set
        {
            _min = value;
            _max = Math.Max(_max, _min);
            SetValue(_value, false);
            Invalidate();
        }
    }

    public int Maximum
    {
        get => _max;
        set
        {
            _max = Math.Max(value, _min);
            SetValue(_value, false);
            Invalidate();
        }
    }

    public int Value
    {
        get => _value;
        set => SetValue(value, false);
    }

    public int SmallChange { get; set; } = 1;

    public int LargeChange => Math.Max(1, (_max - _min) / 10);

    // Raised when the user moves the slider (not when Value is set in code), as TrackBar.Scroll.
    public event EventHandler? Scroll;

    public event EventHandler? ValueChanged;

    private void SetValue(int v, bool byUser)
    {
        v = Math.Clamp(v, _min, _max);
        if (v == _value)
        {
            return;
        }
        _value = v;
        Invalidate();
        ValueChanged?.Invoke(this, EventArgs.Empty);
        if (byUser)
        {
            Scroll?.Invoke(this, EventArgs.Empty);
        }
    }

    private const int Thumb = 14;

    private bool Vertical => Orientation == Orientation.Vertical;

    // Track ends, in pixels along the slider (for vertical sliders measured from the top).
    private (int Start, int End) Track => Vertical ? (Thumb / 2 + 2, Height - Thumb / 2 - 2) : (Thumb / 2 + 2, Width - Thumb / 2 - 2);

    private float Fraction => _max > _min ? (_value - _min) / (float)(_max - _min) : 0f;

    private float ThumbPos
    {
        get
        {
            var (a, b) = Track;
            return Vertical ? b - Fraction * (b - a) : a + Fraction * (b - a);
        }
    }

    private int ValueAt(Point p)
    {
        var (a, b) = Track;
        float f = Vertical ? (b - p.Y) / (float)Math.Max(1, b - a) : (p.X - a) / (float)Math.Max(1, b - a);
        return _min + (int)Math.Round(Math.Clamp(f, 0f, 1f) * (_max - _min));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Parent?.BackColor ?? _theme.Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var (a, b) = Track;
        float pos = ThumbPos;
        float mid = Vertical ? Width / 2f : Height / 2f;
        Color track = _theme.IsDark ? Color.FromArgb(64, 68, 75) : Color.FromArgb(210, 208, 202);
        Color fill = Enabled ? _theme.Accent : _theme.DimText;
        using (var pen = new Pen(track, 4) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            if (Vertical)
            {
                g.DrawLine(pen, mid, a, mid, b);
            }
            else
            {
                g.DrawLine(pen, a, mid, b, mid);
            }
        }
        using (var pen = new Pen(fill, 4) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            if (Vertical && b - pos > 0.5f)
            {
                g.DrawLine(pen, mid, b, mid, pos);
            }
            else if (!Vertical && pos - a > 0.5f)
            {
                g.DrawLine(pen, a, mid, pos, mid);
            }
        }
        RectangleF knob = Vertical ? new RectangleF(mid - Thumb / 2f, pos - Thumb / 2f, Thumb, Thumb) : new RectangleF(pos - Thumb / 2f, mid - Thumb / 2f, Thumb, Thumb);
        using (var brush = new SolidBrush(_theme.IsDark ? Color.FromArgb(226, 226, 222) : Color.White))
        {
            g.FillEllipse(brush, knob);
        }
        using (var ring = new Pen(Focused || _dragging || _hover ? _theme.Accent : _theme.IsDark ? Color.FromArgb(20, 20, 20) : _theme.Border, Focused || _dragging ? 2f : 1f))
        {
            g.DrawEllipse(ring, knob);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            Focus();
            _dragging = true;
            Capture = true;
            SetValue(ValueAt(e.Location), true);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging)
        {
            SetValue(ValueAt(e.Location), true);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _dragging = false;
        Capture = false;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int notches = e.Delta / 120;
        if (notches != 0)
        {
            SetValue(_value + notches * SmallChange, true);
        }
    }

    protected override bool IsInputKey(Keys keyData)
    {
        return keyData is Keys.Up or Keys.Down or Keys.Left or Keys.Right || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int v = e.KeyCode switch
        {
            Keys.Up or Keys.Right => _value + SmallChange,
            Keys.Down or Keys.Left => _value - SmallChange,
            Keys.PageUp => _value + LargeChange,
            Keys.PageDown => _value - LargeChange,
            Keys.Home => _min,
            Keys.End => _max,
            _ => _value
        };
        if (v != _value)
        {
            SetValue(v, true);
            e.Handled = true;
        }
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }
}

// The sync indicator next to the signal bar: a rounded badge with a coloured dot, e.g. "● FLEX sync".
public sealed class StatusBadge : Control, IThemed
{
    public enum Kinds
    {
        Idle,
        Good,
        Warn
    }

    private Theme _theme = Theme.Dark;
    private Kinds _kind;

    public StatusBadge()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Tag = "keep-colour";
        Height = 26;
        Font = UiFonts.Sans(9.5f, FontStyle.Bold);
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

    public Kinds Kind
    {
        get => _kind;
        set
        {
            if (_kind != value)
            {
                _kind = value;
                Invalidate();
            }
        }
    }

    private const float Dot = 8;

    // The dot sits in a circle as wide as the badge is tall; the text follows it.
    private float DotCentre => Height / 2f + 1;

    private int TextLeft => (int)(DotCentre + Dot / 2 + 7);

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Width = TextLeft + TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width + 12;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Parent?.BackColor ?? _theme.Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color fill = _kind switch { Kinds.Good => _theme.SyncBack, Kinds.Warn => _theme.WarnBack, _ => _theme.ButtonBack };
        Color dot = _kind switch { Kinds.Good => _theme.Good, Kinds.Warn => _theme.Warn, _ => _theme.DimText };
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (GraphicsPath path = Rounded(r, r.Height / 2))
        using (var brush = new SolidBrush(fill))
        using (var pen = new Pen(_kind == Kinds.Idle ? _theme.Border : Color.FromArgb(90, dot)))
        {
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
        }
        using (var brush = new SolidBrush(dot))
        {
            g.FillEllipse(brush, DotCentre - Dot / 2, Height / 2f - Dot / 2, Dot, Dot);
        }
        var text = new Rectangle(TextLeft, 0, Width - TextLeft, Height);
        TextRenderer.DrawText(g, Text, Font, text, _theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
    }

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 1)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

// A search field: a borderless text box inside a rounded frame, with a magnifier and a clear button.
// Esc clears it. QueryChanged is raised a moment after typing stops, so long lists are not refiltered
// on every key press.
public sealed class SearchBox : Control, IThemed
{
    private readonly TextBox _box = new() { BorderStyle = BorderStyle.None, Tag = "keep-colour" };
    private readonly System.Windows.Forms.Timer _settle = new() { Interval = 250 };
    private Theme _theme = Theme.Dark;
    private bool _clearHover;

    public SearchBox()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Tag = "keep-colour";
        Font = UiFonts.Sans(9.5f);
        _box.Font = Font;
        Controls.Add(_box);
        Width = 300;
        Height = _box.PreferredHeight + 10;
        _box.TextChanged += (_, _) =>
        {
            _settle.Stop();
            _settle.Start();
            Invalidate();
        };
        _box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
            {
                _box.Clear();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Enter)
            {
                // Apply at once.
                _settle.Stop();
                QueryChanged?.Invoke(this, EventArgs.Empty);
                e.SuppressKeyPress = true;
            }
        };
        _box.GotFocus += (_, _) => Invalidate();
        _box.LostFocus += (_, _) => Invalidate();
        _settle.Tick += (_, _) =>
        {
            _settle.Stop();
            QueryChanged?.Invoke(this, EventArgs.Empty);
        };
        Cursor = Cursors.IBeam;
    }

    public Theme Theme
    {
        get => _theme;
        set
        {
            _theme = value;
            _box.BackColor = value.InputBack;
            _box.ForeColor = value.Text;
            Invalidate();
        }
    }

    public string Placeholder
    {
        get => _box.PlaceholderText;
        set => _box.PlaceholderText = value;
    }

    public string Query => _box.Text;

    public event EventHandler? QueryChanged;

    public void FocusBox()
    {
        _box.Focus();
        _box.SelectAll();
    }

    public void Clear() => _box.Clear();

    private const int IconWidth = 26;
    private const int ClearWidth = 22;

    private Rectangle ClearRect => new(Width - ClearWidth - 2, 0, ClearWidth, Height);

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        Height = _box.PreferredHeight + 10;
        _box.SetBounds(IconWidth, (Height - _box.Height) / 2 + 1, Math.Max(20, Width - IconWidth - ClearWidth - 4), _box.Height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Parent?.BackColor ?? _theme.Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (GraphicsPath path = StatusBadge.Rounded(r, 6))
        using (var brush = new SolidBrush(_theme.InputBack))
        using (var pen = new Pen(_box.Focused ? _theme.Accent : _theme.Border))
        {
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
        }
        // Magnifier.
        float cx = 12, cy = Height / 2f - 1;
        using (var pen = new Pen(_theme.DimText, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawEllipse(pen, cx - 5, cy - 5, 9, 9);
            g.DrawLine(pen, cx + 2.6f, cy + 2.6f, cx + 6, cy + 6);
        }
        if (_box.TextLength > 0)
        {
            Rectangle c = ClearRect;
            float x = c.X + c.Width / 2f, y = c.Height / 2f;
            using var pen = new Pen(_clearHover ? _theme.Text : _theme.DimText, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(pen, x - 4, y - 4, x + 4, y + 4);
            g.DrawLine(pen, x - 4, y + 4, x + 4, y - 4);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool over = _box.TextLength > 0 && ClearRect.Contains(e.Location);
        Cursor = over ? Cursors.Hand : Cursors.IBeam;
        if (over != _clearHover)
        {
            _clearHover = over;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _clearHover = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_box.TextLength > 0 && ClearRect.Contains(e.Location))
        {
            _box.Clear();
            _settle.Stop();
            QueryChanged?.Invoke(this, EventArgs.Empty);
        }
        _box.Focus();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _settle.Dispose();
        }
        base.Dispose(disposing);
    }
}

// The title strip above each message list: a title, a dim detail (counts) and room on the right for more
// controls (the search box).
public sealed class PaneHeader : Panel, IThemed
{
    private Theme _theme = Theme.Dark;
    private string _title = "";
    private string _detail = "";

    public PaneHeader()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Dock = DockStyle.Top;
        Height = 36;
        Tag = "keep-colour";
        Tools.Dock = DockStyle.Right;
        Tools.AutoSize = true;
        Tools.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Tools.WrapContents = false;
        Tools.FlowDirection = FlowDirection.RightToLeft;
        Tools.Padding = new Padding(0, 4, 6, 0);
        Tools.Tag = "keep-colour";
        Controls.Add(Tools);
        Tools.ControlAdded += (_, _) => FitHeight();
        FitHeight();
    }

    // Tall enough for the title and for the controls on the right, which are centred vertically. Sizes come from
    // the fonts, so the header grows with the Windows text size.
    private void FitHeight()
    {
        int controls = Tools.Controls.Count == 0 ? 0 : Tools.Controls.Cast<Control>().Max(c => c.Height);
        int text = TextRenderer.MeasureText("Ag", UiFonts.Sans(10f, FontStyle.Bold)).Height;
        int height = Math.Max(text + 16, controls + 8);
        Height = height;
        Tools.Padding = new Padding(0, Math.Max(0, (height - 1 - controls) / 2), 6, 0);
        foreach (Control c in Tools.Controls)
        {
            c.Margin = new Padding(3, 0, 3, 0);
        }
    }

    // Controls added here sit at the right end, from right to left.
    public FlowLayoutPanel Tools { get; } = new();

    public Theme Theme
    {
        get => _theme;
        set
        {
            _theme = value;
            BackColor = value.PaneTitle;
            Tools.BackColor = value.PaneTitle;
            Invalidate();
        }
    }

    public string Title
    {
        get => _title;
        set
        {
            _title = value;
            Invalidate();
        }
    }

    public string Detail
    {
        get => _detail;
        set
        {
            if (_detail != value)
            {
                _detail = value;
                Invalidate();
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(_theme.PaneTitle);
        Font title = UiFonts.Sans(10f, FontStyle.Bold);
        Font detail = UiFonts.Sans(9.5f);
        int x = 10;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        Size t = TextRenderer.MeasureText(g, _title, title, Size.Empty, flags);
        TextRenderer.DrawText(g, _title, title, new Rectangle(x, 0, t.Width + 2, Height), _theme.Text, flags);
        int right = Tools.Visible ? Tools.Left - 8 : Width - 8;
        TextRenderer.DrawText(g, _detail, detail, new Rectangle(x + t.Width + 10, 0, Math.Max(0, right - x - t.Width - 10), Height), _theme.DimText, flags | TextFormatFlags.EndEllipsis);
        using var pen = new Pen(_theme.Border);
        g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
    }
}
