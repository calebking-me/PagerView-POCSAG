namespace PagerScope.App;

/// <summary>Logo, icon and the start-up splash screen.</summary>
internal static class Branding
{
    public const string Version = "0.10.0";

    private static Icon? _icon;

    public static Icon? AppIcon
    {
        get
        {
            if (_icon == null)
            {
                using var s = typeof(Branding).Assembly.GetManifestResourceStream("PagerView.ico");
                if (s != null) _icon = new Icon(s);
            }
            return _icon;
        }
    }

    public static Image? Logo()
    {
        var s = typeof(Branding).Assembly.GetManifestResourceStream("logo.png");
        return s == null ? null : Image.FromStream(s);
    }
}

/// <summary>Borderless window shown while the main window is being built.</summary>
internal sealed class SplashForm : Form
{
    private readonly Image? _logo = Branding.Logo();
    private string _status = "Starting...";

    public SplashForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        TopMost = true;
        Size = new Size(520, 260);
        BackColor = Color.FromArgb(28, 30, 33); // PagerView-POCSAG: the dark theme's background (was dark green)
        DoubleBuffered = true;
        Text = "PagerView";
        Icon = Branding.AppIcon;
    }

    public void SetStatus(string text)
    {
        _status = text;
        Invalidate();
        Update();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        // PagerView-POCSAG: the bundled fonts and the dark theme's colours, to match the main window.
        using (var border = new Pen(Color.FromArgb(56, 60, 66)))
        {
            g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        }
        if (_logo != null) g.DrawImage(_logo, 28, 40, 180, 180);
        using var text = new SolidBrush(Color.FromArgb(230, 229, 225));
        using var dim = new SolidBrush(Color.FromArgb(151, 155, 162));
        g.DrawString("PagerView", UiFonts.Sans(30f, FontStyle.Bold), text, 232, 60);
        g.DrawString("FLEX and POCSAG pager decoder", UiFonts.Sans(11f), dim, 238, 116);
        g.DrawString("Version " + Branding.Version, UiFonts.Mono(9.5f), dim, 238, 142);
        g.DrawString(_status, UiFonts.Mono(9f), dim, 238, 204);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _logo?.Dispose();
        base.Dispose(disposing);
    }
}
