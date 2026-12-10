using System.Drawing.Drawing2D;
using PagerScope.Core;

namespace PagerScope.App;

// PagerView-POCSAG: the on-screen alert for alert levels with "Pop-up alert window" ticked.
//
// A small window in the bottom-right corner of the screen PagerView is on. It stays on top of other programs
// without taking the keyboard away from them, flashes in the level's colour for a few seconds, and stays until
// Dismiss is pressed. A new alert of the same or a higher level replaces the one shown; a milder one does not
// cover it. Either way the window counts the other alerts ("+2 other alerts"), which are all in the list.
// Show in list brings PagerView to the front with the page selected.
public sealed class AlertPopup : Form
{
    private readonly Theme _theme;
    private readonly System.Windows.Forms.Timer _flash = new() { Interval = 250 };
    private int _flashes;
    private bool _lit;
    private Color _levelColour;
    private string _levelName = "";
    private string _header = "";
    private string _detail = "";
    private string _body = "";
    private int _level;
    private int _others;
    private readonly Button _show = new() { Text = "Show in list", AutoSize = true };
    private readonly Button _dismiss = new() { Text = "Dismiss", AutoSize = true, Tag = "primary" };

    // The page the window is showing (for Show in list).
    public PagerMessage? Message { get; private set; }

    public event Action<PagerMessage>? ShowRequested;

    public AlertPopup(Theme theme)
    {
        _theme = theme;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Text = "PagerView alert";
        Font = UiFonts.Sans(10f);
        BackColor = theme.Panel;
        DoubleBuffered = true;
        KeyPreview = true;
        Width = 440;
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 0, 10, 10), Tag = "keep-colour", BackColor = Color.Transparent };
        buttons.Controls.Add(_dismiss);
        buttons.Controls.Add(_show);
        Controls.Add(buttons);
        theme.ApplyButton(_show);
        theme.ApplyButton(_dismiss);
        _dismiss.Click += (_, _) => Dismiss();
        _show.Click += (_, _) =>
        {
            if (Message != null)
            {
                ShowRequested?.Invoke(Message);
            }
            Dismiss();
        };
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
            {
                Dismiss();
            }
        };
        _flash.Tick += (_, _) =>
        {
            _lit = !_lit;
            if (++_flashes >= 12)
            {
                _flash.Stop();
                _lit = true;
            }
            Invalidate();
        };
    }

    // Shown without taking the focus from whatever the user is typing in.
    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x00000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW (not in Alt+Tab)
            cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
            return cp;
        }
    }

    // test: from a Test button, always shown (even over a stronger alert).
    public void ShowAlert(PagerMessage m, int level, AlertLevelSettings settings, string rule, string channel, Form owner, bool test = false)
    {
        if (Visible && Message != null)
        {
            _others++;
            if (level < _level && !test)
            {
                Invalidate();
                return;
            }
        }
        Message = m;
        _level = level;
        _levelColour = DisplayColors.Parse(settings.Highlight) is { IsEmpty: false } h ? h
            : DisplayColors.Parse(settings.TextColor) is { IsEmpty: false } t ? t
            : _theme.Accent;
        _levelName = (settings.Name.Trim().Length > 0 ? settings.Name.Trim() : "Level " + level).ToUpperInvariant();
        _header = m.Time.ToString("HH:mm:ss") + (channel.Length > 0 ? "   " + channel : "");
        _detail = $"Capcode {m.CapcodeText}   {rule}";
        _body = m.Text.Replace("<CR><LF>", "\n").Replace("<LF>", "\n").Replace("<CR>", "\n").Trim('\n');
        if (m.HasErrors)
        {
            _body += "  [damaged]";
        }
        LayoutForText();
        Rectangle area = Screen.FromControl(owner).WorkingArea;
        Location = new Point(area.Right - Width - 16, area.Bottom - Height - 16);
        _flashes = 0;
        _lit = true;
        _flash.Start();
        if (!Visible)
        {
            Show();
        }
        Invalidate();
    }

    private const int Pad = 16;
    private const int Stripe = 6;
    private const int ChipTop = 14;

    // Rows from the top: the level chip with the time, the capcode and rule, then the page. Measured from the
    // fonts so nothing overlaps at larger Windows text sizes.
    private static Font ChipFont => UiFonts.Sans(9f, FontStyle.Bold);
    private static Font DetailFont => UiFonts.Sans(9.5f);
    private static Font BodyFont => UiFonts.Sans(11f);
    private static int ChipHeight => TextRenderer.MeasureText("Ag", ChipFont).Height + 4;
    private static int DetailTop => ChipTop + ChipHeight + 8;
    private static int BodyTop => DetailTop + DetailFont.Height + 10;

    private Rectangle BodyRect => new(Pad + Stripe, BodyTop, Width - 2 * Pad - Stripe, Math.Max(20, Height - BodyTop - _buttonsHeight - 8));

    private int _buttonsHeight = 48;

    private void LayoutForText()
    {
        _buttonsHeight = Controls.OfType<FlowLayoutPanel>().FirstOrDefault()?.PreferredSize.Height ?? 48;
        int width = Width - 2 * Pad - Stripe;
        int textHeight = TextRenderer.MeasureText(_body, BodyFont, new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height;
        int maxText = BodyFont.Height * 9;
        Height = BodyTop + Math.Min(textHeight, maxText) + 8 + _buttonsHeight;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Color back = _lit ? Blend(_theme.Panel, _levelColour, _theme.IsDark ? 0.28f : 0.18f) : _theme.Panel;
        g.Clear(back);
        foreach (Control c in Controls)
        {
            c.BackColor = back;
        }
        using (var stripe = new SolidBrush(_levelColour))
        {
            g.FillRectangle(stripe, 0, 0, Stripe, Height);
        }
        using (var border = new Pen(_theme.Border))
        {
            g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        }

        // Level chip, then the time and channel.
        Font chipFont = ChipFont;
        Size chip = TextRenderer.MeasureText(_levelName, chipFont);
        var chipRect = new Rectangle(Pad + Stripe, ChipTop, chip.Width + 12, ChipHeight);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath path = StatusBadge.Rounded(chipRect, 4))
        using (var brush = new SolidBrush(_levelColour))
        {
            g.FillPath(brush, path);
        }
        TextRenderer.DrawText(g, _levelName, chipFont, chipRect, Theme.TextOn(_levelColour), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        string more = _others == 0 ? "" : _others == 1 ? "   +1 other alert" : $"   +{_others} other alerts";
        TextRenderer.DrawText(g, _header + more, UiFonts.Mono(9.5f), new Rectangle(chipRect.Right + 10, chipRect.Top, Width - chipRect.Right - 10 - Pad, chipRect.Height), _theme.DimText,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, _detail, DetailFont, new Rectangle(Pad + Stripe, DetailTop, Width - 2 * Pad - Stripe, DetailFont.Height + 2), _theme.DimText, TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        TextRenderer.DrawText(g, _body, BodyFont, BodyRect, _theme.Text, TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.EndEllipsis);
    }

    private static Color Blend(Color a, Color b, float t)
    {
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    public void Dismiss()
    {
        _flash.Stop();
        _others = 0;
        _level = 0;
        Message = null;
        AlertSounds.Stop();
        Hide();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Closed with the main window only; otherwise just hidden, so it can be shown again.
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Dismiss();
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _flash.Dispose();
        }
        base.Dispose(disposing);
    }
}
