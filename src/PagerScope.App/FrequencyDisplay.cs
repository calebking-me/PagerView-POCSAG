namespace PagerScope.App;

// Big SDR#-style frequency readout ("929.937.500"). Turn the mouse wheel over a digit to step that digit;
// click a digit and use the Up/Down arrow keys to do the same; type digits on the keyboard (Enter to tune).
public sealed class FrequencyDisplay : Control
{
    private const int Digits = 10; // up to 9,999.999.999 Hz
    private double _hz = 929_662_500;
    private int _hover = -1;
    private string _typed = "";
    private Theme _theme = Theme.Dark;
    // PagerView-POCSAG: the mono font from UiFonts (shared, so it is not disposed here).
    private readonly Font _font = UiFonts.Mono(20f, FontStyle.Bold);

    public FrequencyDisplay()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        Tag = "keep-colour";
        _settle.Tick += OnSettled;
        Height = 40;
        Width = 232;
        TabStop = true;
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

    public double Hz
    {
        get => _hz;
        set
        {
            if (!_changing && Math.Abs(value - _hz) >= 1)
            {
                _hz = value;
                Invalidate();
            }
        }
    }

    // Raised when the user changes the frequency here.
    public event Action<double>? FrequencyEntered;

    private string Text10 => ((long)Math.Round(_hz)).ToString().PadLeft(Digits, ' ');

    // Character layout: digits with a dot after every third from the right, e.g. " 929.937.500".
    private List<(char C, int Digit)> Layout()
    {
        var list = new List<(char, int)>();
        string t = _typed.Length > 0 ? _typed.PadLeft(Digits, ' ') : Text10;
        for (int i = 0; i < Digits; i++)
        {
            int power = Digits - 1 - i;
            list.Add((t[i], power));
            if (power > 0 && power % 3 == 0)
            {
                list.Add(('.', -1));
            }
        }
        // Drop leading blanks (and dots between them) so the number sits at the left.
        while (list.Count > 0 && (list[0].Item1 == ' ' || list[0].Item1 == '.'))
        {
            list.RemoveAt(0);
        }
        return list;
    }

    private int CharWidth => TextRenderer.MeasureText("0", _font, Size.Empty, TextFormatFlags.NoPadding).Width;

    private int DotWidth => Math.Max(6, CharWidth / 2);

    private int DigitAt(int x)
    {
        int pos = 6;
        foreach (var (c, digit) in Layout())
        {
            int w = c == '.' ? DotWidth : CharWidth;
            if (x >= pos && x < pos + w)
            {
                return digit;
            }
            pos += w;
        }
        return -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Color back = _theme.InputBack;
        Color fore = _typed.Length > 0 ? _theme.Warn : _theme.Text;
        Color dim = _theme.DimText;
        g.Clear(back);
        int pos = 6;
        int y = (Height - _font.Height) / 2;
        bool leading = true;
        foreach (var (c, digit) in Layout())
        {
            int w = c == '.' ? DotWidth : CharWidth;
            if (digit == _hover && digit >= 0)
            {
                // SDR#-style: the half under the mouse lights up; click the top half to go up, the bottom half to go down.
                using var hl = new SolidBrush(Color.FromArgb(_theme.IsDark ? 50 : 40, _theme.Accent));
                using var hl2 = new SolidBrush(Color.FromArgb(_theme.IsDark ? 110 : 90, _theme.Accent));
                int half = (Height - 6) / 2;
                g.FillRectangle(hl, pos, 3, w, Height - 6);
                g.FillRectangle(hl2, pos, _hoverTop ? 3 : 3 + half, w, half);
            }
            // The last three digits (Hz) are drawn dimmer, as SDR# does.
            Color col = digit >= 0 && digit < 3 ? dim : fore;
            if (c != ' ')
            {
                leading = false;
            }
            string s = c.ToString();
            TextRenderer.DrawText(g, s, _font, new Rectangle(pos, y, w, _font.Height), leading ? dim : col, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            pos += w;
        }
        using var border = new Pen(Focused ? _theme.Accent : _theme.Border);
        g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
    }

    private bool _hoverTop = true;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int d = DigitAt(e.X);
        bool top = e.Y < Height / 2;
        if (d != _hover || top != _hoverTop)
        {
            _hover = d;
            _hoverTop = top;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        _hover = DigitAt(e.X);
        _hoverTop = e.Y < Height / 2;
        if (e.Button == MouseButtons.Left && _hover >= 0)
        {
            Step(_hover, _hoverTop ? 1 : -1);
        }
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int d = DigitAt(e.X);
        if (d < 0)
        {
            return;
        }
        Step(d, e.Delta > 0 ? 1 : -1);
    }

    // Clicks and wheel steps change the digits at once; the radio retunes when they stop for a moment,
    // so clicking through several numbers does not restart the decoder each time.
    private readonly System.Windows.Forms.Timer _settle = new() { Interval = 350 };

    private void Step(int digit, int direction)
    {
        double step = Math.Pow(10, digit);
        _typed = "";
        _hz = Math.Clamp(_hz + direction * step, 24e6, 1766e6);
        _changing = true;
        Invalidate();
        _settle.Stop();
        _settle.Start();
    }

    private bool _changing;

    private void OnSettled(object? sender, EventArgs e)
    {
        _settle.Stop();
        _changing = false;
        FrequencyEntered?.Invoke(_hz);
    }

    protected override bool IsInputKey(Keys keyData)
    {
        return keyData is Keys.Up or Keys.Down or Keys.Left or Keys.Right || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Up or Keys.Down && _hover >= 0)
        {
            Step(_hover, e.KeyCode == Keys.Up ? 1 : -1);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Left && _hover < Digits - 1)
        {
            _hover++;
            Invalidate();
        }
        else if (e.KeyCode == Keys.Right && _hover > 0)
        {
            _hover--;
            Invalidate();
        }
        else if (e.KeyCode == Keys.Enter && _typed.Length > 0)
        {
            // Typed as MHz if short (e.g. 929.6625 typed as 9296625 is ambiguous), so use whole Hz digits:
            // up to 4 digits = MHz, otherwise Hz with the decimal point implied after the MHz part.
            double value = ParseTyped(_typed);
            _typed = "";
            if (value >= 24e6 && value <= 1766e6)
            {
                _hz = value;
                FrequencyEntered?.Invoke(_hz);
            }
            Invalidate();
            e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.Escape)
        {
            _typed = "";
            Invalidate();
        }
        else if (e.KeyCode == Keys.Back && _typed.Length > 0)
        {
            _typed = _typed[..^1];
            Invalidate();
        }
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        if (char.IsDigit(e.KeyChar) && _typed.Length < Digits)
        {
            _typed += e.KeyChar;
            Invalidate();
        }
    }

    // Digits typed into the display: the first three are MHz for 900 MHz-band numbers like 9296625.
    private static double ParseTyped(string digits)
    {
        if (!long.TryParse(digits, out long n))
        {
            return 0;
        }
        if (n >= 24_000_000)
        {
            return n; // already Hz
        }
        // Scale up until it lands in the RTL-SDR range, e.g. 9296625 -> 929,662,500 Hz.
        double v = n;
        while (v < 24e6)
        {
            v *= 10;
        }
        return v > 1766e6 ? v / 10 : v;
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        _typed = "";
        Invalidate();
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
