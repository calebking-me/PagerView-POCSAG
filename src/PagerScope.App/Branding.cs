namespace PagerScope.App;

/// <summary>Logo, icon and the start-up splash screen.</summary>
internal static class Branding
{
    public const string Version = "0.9.1";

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
        BackColor = Color.FromArgb(12, 20, 18);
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
        using (var border = new Pen(Color.FromArgb(60, 200, 140), 2))
        {
            g.DrawRectangle(border, 1, 1, Width - 3, Height - 3);
        }
        if (_logo != null) g.DrawImage(_logo, 24, 30, 200, 200);
        using var title = new Font("Segoe UI", 30f, FontStyle.Bold);
        using var sub = new Font("Segoe UI", 11f);
        using var small = new Font("Consolas", 9.5f);
        using var green = new SolidBrush(Color.FromArgb(190, 255, 220));
        using var dim = new SolidBrush(Color.FromArgb(90, 170, 130));
        g.DrawString("PagerView", title, green, 240, 60);
        g.DrawString("FLEX and POCSAG pager decoder", sub, dim, 246, 115);
        g.DrawString("v" + Branding.Version, sub, dim, 246, 140);
        g.DrawString(_status, small, dim, 246, 200);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _logo?.Dispose();
        base.Dispose(disposing);
    }
}
