using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace PagerScope.App;

// Light and dark colour schemes.
// PagerView-POCSAG: reworked for a calmer, flatter look. Dark is a neutral graphite (no blue tint, no neon),
// light is a warm off-white. Both have one accent colour, used sparingly (Start button, check marks, slider
// fill, focus). Menus, buttons, scroll bars and, on Windows 11, the title bar follow the theme.
public sealed class Theme
{
    public bool IsDark { get; private init; }
    public Color Back { get; private init; }
    public Color Panel { get; private init; }
    public Color Text { get; private init; }
    public Color DimText { get; private init; }
    public Color Border { get; private init; }
    public Color InputBack { get; private init; }
    public Color GridBack { get; private init; }
    public Color GridLine { get; private init; }
    public Color HeaderBack { get; private init; }
    public Color Selection { get; private init; }
    public Color SelectionText { get; private init; }
    public Color MenuHover { get; private init; }
    public Color DamagedBack { get; private init; }
    public Color NumericText { get; private init; }
    public Color ToneText { get; private init; }
    public Color SyncBack { get; private init; }
    public Color WarnBack { get; private init; }
    public Color Splitter { get; private init; }
    public Color PaneTitle { get; private init; }

    // PagerView-POCSAG: new colours for the flat controls.
    public Color Accent { get; private init; }
    public Color AccentText { get; private init; }
    public Color ButtonBack { get; private init; }
    public Color ButtonHover { get; private init; }
    public Color Good { get; private init; }
    public Color Warn { get; private init; }
    public Color Bad { get; private init; }
    public Color ChartBack { get; private init; }
    public Color ChartGrid { get; private init; }
    public Color ChartAxis { get; private init; }

    public static readonly Theme Light = new()
    {
        IsDark = false,
        Back = Color.FromArgb(243, 242, 239),
        Panel = Color.FromArgb(234, 233, 229),
        Text = Color.FromArgb(30, 34, 38),
        DimText = Color.FromArgb(102, 107, 114),
        Border = Color.FromArgb(207, 205, 199),
        InputBack = Color.White,
        GridBack = Color.White,
        GridLine = Color.FromArgb(236, 234, 230),
        HeaderBack = Color.FromArgb(243, 242, 239),
        Selection = Color.FromArgb(211, 227, 247),
        SelectionText = Color.FromArgb(17, 20, 24),
        MenuHover = Color.FromArgb(220, 227, 236),
        DamagedBack = Color.FromArgb(251, 228, 224),
        NumericText = Color.FromArgb(29, 93, 168),
        ToneText = Color.FromArgb(128, 133, 140),
        SyncBack = Color.FromArgb(213, 238, 221),
        WarnBack = Color.FromArgb(250, 235, 195),
        Splitter = Color.FromArgb(221, 219, 214),
        PaneTitle = Color.FromArgb(234, 233, 229),
        Accent = Color.FromArgb(47, 109, 181),
        AccentText = Color.White,
        ButtonBack = Color.White,
        ButtonHover = Color.FromArgb(238, 237, 233),
        Good = Color.FromArgb(46, 139, 87),
        Warn = Color.FromArgb(183, 121, 31),
        Bad = Color.FromArgb(194, 65, 45),
        ChartBack = Color.FromArgb(251, 251, 250),
        ChartGrid = Color.FromArgb(230, 228, 224),
        ChartAxis = Color.FromArgb(239, 238, 234),
    };

    public static readonly Theme Dark = new()
    {
        IsDark = true,
        Back = Color.FromArgb(28, 30, 33),
        Panel = Color.FromArgb(36, 39, 43),
        Text = Color.FromArgb(230, 229, 225),
        DimText = Color.FromArgb(151, 155, 162),
        Border = Color.FromArgb(56, 60, 66),
        InputBack = Color.FromArgb(22, 24, 27),
        GridBack = Color.FromArgb(25, 27, 30),
        GridLine = Color.FromArgb(42, 45, 50),
        HeaderBack = Color.FromArgb(28, 30, 33),
        Selection = Color.FromArgb(46, 74, 107),
        SelectionText = Color.White,
        MenuHover = Color.FromArgb(51, 55, 61),
        DamagedBack = Color.FromArgb(58, 35, 36),
        NumericText = Color.FromArgb(143, 184, 240),
        ToneText = Color.FromArgb(128, 133, 140),
        SyncBack = Color.FromArgb(31, 58, 42),
        WarnBack = Color.FromArgb(61, 50, 25),
        Splitter = Color.FromArgb(42, 45, 50),
        PaneTitle = Color.FromArgb(36, 39, 43),
        Accent = Color.FromArgb(90, 147, 214),
        AccentText = Color.White,
        ButtonBack = Color.FromArgb(44, 48, 53),
        ButtonHover = Color.FromArgb(54, 59, 65),
        Good = Color.FromArgb(76, 176, 122),
        Warn = Color.FromArgb(217, 164, 65),
        Bad = Color.FromArgb(224, 97, 79),
        ChartBack = Color.FromArgb(18, 20, 22),
        ChartGrid = Color.FromArgb(36, 39, 43),
        ChartAxis = Color.FromArgb(26, 28, 31),
    };

    // PagerView-POCSAG: the fonts of the menus and of the rest of the window (see UiFonts).
    public static Font UiFont => UiFonts.Sans(9.5f);

    // The classic 16-colour Windows palette that PDW labels use, indexed 1..16; 0 means "no colour set".
    private static readonly Color[] LabelColours =
    {
        Color.Empty,
        Color.FromArgb(0, 0, 0), Color.FromArgb(128, 0, 0), Color.FromArgb(0, 128, 0), Color.FromArgb(128, 128, 0),
        Color.FromArgb(0, 0, 128), Color.FromArgb(128, 0, 128), Color.FromArgb(0, 128, 128), Color.FromArgb(128, 128, 128),
        Color.FromArgb(192, 192, 192), Color.FromArgb(255, 0, 0), Color.FromArgb(0, 160, 0), Color.FromArgb(160, 140, 0),
        Color.FromArgb(0, 0, 255), Color.FromArgb(200, 0, 200), Color.FromArgb(0, 150, 170), Color.FromArgb(60, 60, 60)
    };

    // A label colour that stays readable on this theme's background.
    public Color LabelColour(int index)
    {
        if (index <= 0 || index >= LabelColours.Length)
        {
            return Color.Empty;
        }
        Color c = LabelColours[index];
        float brightness = c.GetBrightness();
        if (IsDark && brightness < 0.55f)
        {
            // Mix towards white so dark blues and reds show on the charcoal background.
            return Color.FromArgb((c.R + 2 * 235) / 3, (c.G + 2 * 235) / 3, (c.B + 2 * 235) / 3);
        }
        if (!IsDark && brightness > 0.7f)
        {
            return Color.FromArgb(c.R * 2 / 3, c.G * 2 / 3, c.B * 2 / 3);
        }
        return c;
    }

    // PagerView-POCSAG: an alert's text colour on the list, mixed towards the theme's text colour until it stands
    // out from the list background (contrast ratio 3:1 or more). So amber chosen on the dark theme turns a darker
    // amber on the white list of the light theme, instead of fading into it.
    public Color OnList(Color c)
    {
        for (int i = 0; i < 10 && Contrast(c, GridBack) < 3.0; i++)
        {
            c = Color.FromArgb((c.R * 4 + Text.R) / 5, (c.G * 4 + Text.G) / 5, (c.B * 4 + Text.B) / 5);
        }
        return c;
    }

    // WCAG relative luminance and contrast ratio.
    private static double Luminance(Color c)
    {
        static double Channel(int v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    private static double Contrast(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    // PagerView-POCSAG: black or white, whichever reads better on the given background.
    public static Color TextOn(Color back)
    {
        double luma = 0.299 * back.R + 0.587 * back.G + 0.114 * back.B;
        return luma > 150 ? Color.FromArgb(20, 20, 20) : Color.White;
    }

    public void Apply(Control root)
    {
        ApplyOne(root);
        foreach (Control child in root.Controls)
        {
            Apply(child);
        }
        if (root is Form form)
        {
            SetTitleBar(form, this);
        }
    }

    private void ApplyOne(Control c)
    {
        switch (c)
        {
            case DataGridView grid:
                ApplyGrid(grid);
                break;
            case MenuStrip or StatusStrip or ToolStrip:
                var strip = (ToolStrip)c;
                strip.Renderer = new ThemeRenderer(this);
                strip.BackColor = Panel;
                strip.ForeColor = Text;
                strip.Font = UiFont;
                ApplyItems(strip.Items);
                break;
            case TextBox box:
                box.BackColor = InputBack;
                box.ForeColor = Text;
                if (box.Tag as string != "keep-colour")
                {
                    box.BorderStyle = BorderStyle.FixedSingle;
                }
                ThemeScrollBars(box);
                break;
            case RichTextBox rich:
                rich.BackColor = GridBack;
                rich.ForeColor = Text;
                ThemeScrollBars(rich);
                break;
            case ListBox list:
                list.BackColor = GridBack;
                list.ForeColor = Text;
                list.BorderStyle = BorderStyle.FixedSingle;
                ThemeScrollBars(list);
                break;
            case NumericUpDown num:
                num.BackColor = InputBack;
                num.ForeColor = Text;
                num.BorderStyle = BorderStyle.FixedSingle;
                break;
            case TrackBar bar:
                bar.BackColor = Back;
                break;
            case ComboBox combo:
                combo.BackColor = InputBack;
                combo.ForeColor = Text;
                combo.FlatStyle = FlatStyle.Flat;
                break;
            case Button { Tag: "keep-colour" } swatch:
                // Colour swatches show their own colour; only the frame follows the theme.
                swatch.FlatAppearance.BorderColor = Border;
                break;
            case Button button:
                ApplyButton(button);
                break;
            case RadioButton { Appearance: Appearance.Button } segment:
                // A row of these makes a segmented switch (for example Rules | Levels in the alert window).
                segment.FlatStyle = FlatStyle.Flat;
                segment.FlatAppearance.BorderColor = Border;
                segment.FlatAppearance.CheckedBackColor = Selection;
                segment.FlatAppearance.MouseOverBackColor = ButtonHover;
                segment.BackColor = ButtonBack;
                segment.ForeColor = Text;
                break;
            case CheckBox or RadioButton:
                var box2 = (ButtonBase)c;
                box2.ForeColor = Text;
                box2.BackColor = c.Parent?.BackColor ?? Back;
                if (IsDark)
                {
                    // The standard Windows check box is white; the flat one takes the theme colours.
                    box2.FlatStyle = FlatStyle.Flat;
                    box2.FlatAppearance.BorderColor = Border;
                    box2.FlatAppearance.CheckedBackColor = InputBack;
                }
                else
                {
                    box2.FlatStyle = FlatStyle.Standard;
                }
                break;
            case SplitContainer split:
                split.BackColor = Splitter;
                split.Panel1.BackColor = Back;
                split.Panel2.BackColor = Back;
                break;
            case LevelMeter meter:
                meter.Theme = this;
                break;
            case IThemed themed:
                themed.Theme = this;
                break;
            default:
                if (c.Tag as string == "pane-title")
                {
                    c.BackColor = PaneTitle;
                    c.ForeColor = Text;
                }
                else if (c.Tag as string == "dim")
                {
                    c.BackColor = c.Parent?.BackColor ?? Back;
                    c.ForeColor = DimText;
                }
                else if (c.Tag as string != "keep-colour")
                {
                    c.BackColor = Back;
                    c.ForeColor = Text;
                }
                break;
        }
    }

    // Flat buttons. A button tagged "primary" is filled with the accent colour (Start, Save, OK...).
    public void ApplyButton(Button button)
    {
        bool primary = button.Tag as string == "primary";
        button.FlatStyle = FlatStyle.Flat;
        button.UseVisualStyleBackColor = false;
        button.BackColor = primary ? Accent : ButtonBack;
        button.ForeColor = primary ? AccentText : Text;
        button.FlatAppearance.BorderColor = primary ? Accent : Border;
        button.FlatAppearance.MouseOverBackColor = primary ? ControlPaint.Light(Accent, 0.15f) : ButtonHover;
        button.FlatAppearance.MouseDownBackColor = primary ? ControlPaint.Dark(Accent, 0.05f) : Selection;
        button.Cursor = Cursors.Hand;
        // Tall enough for the text at any Windows scaling, so captions are not clipped at the bottom.
        int need = TextRenderer.MeasureText("Ag", button.Font).Height + 10;
        if (button.Height < need)
        {
            button.MinimumSize = new Size(button.MinimumSize.Width, need);
            button.Height = need;
        }
        button.Padding = new Padding(6, 0, 6, 0);
    }

    public void ApplyItems(ToolStripItemCollection items)
    {
        foreach (ToolStripItem item in items)
        {
            item.ForeColor = Text;
            if (item is ToolStripDropDownItem drop)
            {
                drop.DropDown.BackColor = Panel;
                drop.DropDown.ForeColor = Text;
                drop.DropDown.Renderer = new ThemeRenderer(this);
                ApplyItems(drop.DropDownItems);
            }
        }
    }

    public void ApplyMenu(ContextMenuStrip menu)
    {
        menu.Renderer = new ThemeRenderer(this);
        menu.BackColor = Panel;
        menu.ForeColor = Text;
        menu.Font = UiFont;
        ApplyItems(menu.Items);
    }

    public void ApplyGrid(DataGridView grid)
    {
        grid.EnableHeadersVisualStyles = false;
        grid.BackgroundColor = GridBack;
        grid.GridColor = GridLine;
        grid.BorderStyle = BorderStyle.None;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.DefaultCellStyle.BackColor = GridBack;
        grid.DefaultCellStyle.ForeColor = Text;
        grid.DefaultCellStyle.SelectionBackColor = Selection;
        grid.DefaultCellStyle.SelectionForeColor = SelectionText;
        grid.ColumnHeadersDefaultCellStyle.BackColor = HeaderBack;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = DimText;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = HeaderBack;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = DimText;
        // A single line under the headers, none between them.
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.RowHeadersDefaultCellStyle.BackColor = HeaderBack;
        grid.RowHeadersDefaultCellStyle.ForeColor = Text;
        grid.RowHeadersDefaultCellStyle.SelectionBackColor = Selection;
        if (grid.ContextMenuStrip != null)
        {
            ApplyMenu(grid.ContextMenuStrip);
        }
        ThemeScrollBars(grid);
    }

    // PagerView-POCSAG: dark scroll bars in the dark theme (Windows 10 1809 and later; older Windows keeps
    // the light ones). A DataGridView's scroll bars are child controls; other controls draw their own.
    public void ThemeScrollBars(Control c)
    {
        string name = IsDark ? "DarkMode_Explorer" : "Explorer";
        void Set(Control target)
        {
            if (!target.IsHandleCreated)
            {
                target.HandleCreated += (_, _) => Set(target);
                return;
            }
            try
            {
                SetWindowTheme(target.Handle, name, null);
            }
            catch (Exception)
            {
                // uxtheme is missing or too old: keep the standard scroll bars.
            }
        }
        if (c is DataGridView)
        {
            foreach (Control bar in c.Controls.OfType<ScrollBar>())
            {
                Set(bar);
            }
        }
        else
        {
            Set(c);
        }
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string pszSubAppName, string? pszSubIdList);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    // Windows 10 1809+ can draw a dark title bar; Windows 11 can also colour it to match the window
    // (PagerView-POCSAG). Older systems ignore the requests.
    private static void SetTitleBar(Form form, Theme theme)
    {
        if (!form.IsHandleCreated)
        {
            form.HandleCreated += (_, _) => SetTitleBar(form, theme);
            return;
        }
        try
        {
            int value = theme.IsDark ? 1 : 0;
            if (DwmSetWindowAttribute(form.Handle, 20, ref value, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(form.Handle, 19, ref value, sizeof(int));
            }
            // DWMWA_CAPTION_COLOR (35) and DWMWA_TEXT_COLOR (36) take a COLORREF (0x00BBGGRR).
            int caption = ColorTranslator.ToWin32(theme.Panel);
            int text = ColorTranslator.ToWin32(theme.Text);
            DwmSetWindowAttribute(form.Handle, 35, ref caption, sizeof(int));
            DwmSetWindowAttribute(form.Handle, 36, ref text, sizeof(int));
        }
        catch (Exception)
        {
            // Not available on this version of Windows.
        }
    }

    // Flat menus: a soft highlight under the pointer, a plain check mark in the accent colour, thin separators.
    private sealed class ThemeRenderer : ToolStripProfessionalRenderer
    {
        private readonly Theme _t;

        public ThemeRenderer(Theme t) : base(new ThemeColours(t))
        {
            _t = t;
            RoundedEdges = false;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? _t.Text : _t.DimText;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = _t.DimText;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            ToolStripItem item = e.Item;
            bool open = item is ToolStripMenuItem { DropDown.Visible: true } && item.IsOnDropDown == false;
            if (!(item.Selected || open) || !item.Enabled && item.IsOnDropDown)
            {
                return;
            }
            Rectangle r = item.IsOnDropDown ? new Rectangle(3, 1, item.Width - 6, item.Height - 2) : new Rectangle(0, 0, item.Width, item.Height);
            using var brush = new SolidBrush(_t.MenuHover);
            e.Graphics.FillRectangle(brush, r);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle r = e.ImageRectangle;
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = Math.Min(r.Width, r.Height);
            float x = r.Left + (r.Width - s) / 2f, y = r.Top + (r.Height - s) / 2f;
            using var pen = new Pen(_t.Accent, Math.Max(1.6f, s / 8f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(pen, new[] { new PointF(x + s * 0.2f, y + s * 0.52f), new PointF(x + s * 0.42f, y + s * 0.74f), new PointF(x + s * 0.82f, y + s * 0.28f) });
            g.SmoothingMode = old;
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using var pen = new Pen(_t.Border);
            int y = e.Item.Height / 2;
            e.Graphics.DrawLine(pen, 28, y, e.Item.Width - 4, y);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(_t.Border);
            if (e.ToolStrip is ToolStripDropDown)
            {
                e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            }
            else if (e.ToolStrip is StatusStrip)
            {
                e.Graphics.DrawLine(pen, 0, 0, e.ToolStrip.Width, 0);
            }
        }

        protected override void OnRenderStatusStripSizingGrip(ToolStripRenderEventArgs e)
        {
            // No grip dots: the window edge resizes as usual.
        }
    }

    private sealed class ThemeColours : ProfessionalColorTable
    {
        private readonly Theme _t;

        public ThemeColours(Theme t)
        {
            _t = t;
            UseSystemColors = false;
        }

        public override Color MenuStripGradientBegin => _t.Panel;
        public override Color MenuStripGradientEnd => _t.Panel;
        public override Color ToolStripDropDownBackground => _t.Panel;
        public override Color ImageMarginGradientBegin => _t.Panel;
        public override Color ImageMarginGradientMiddle => _t.Panel;
        public override Color ImageMarginGradientEnd => _t.Panel;
        public override Color MenuItemSelected => _t.MenuHover;
        public override Color MenuItemSelectedGradientBegin => _t.MenuHover;
        public override Color MenuItemSelectedGradientEnd => _t.MenuHover;
        public override Color MenuItemPressedGradientBegin => _t.MenuHover;
        public override Color MenuItemPressedGradientMiddle => _t.MenuHover;
        public override Color MenuItemPressedGradientEnd => _t.MenuHover;
        public override Color MenuItemBorder => _t.MenuHover;
        public override Color MenuBorder => _t.Border;
        public override Color SeparatorDark => _t.Border;
        public override Color SeparatorLight => _t.Border;
        public override Color CheckBackground => Color.Transparent;
        public override Color CheckSelectedBackground => Color.Transparent;
        public override Color CheckPressedBackground => Color.Transparent;
        public override Color StatusStripGradientBegin => _t.Panel;
        public override Color StatusStripGradientEnd => _t.Panel;
        public override Color ToolStripBorder => _t.Panel;
        public override Color ToolStripGradientBegin => _t.Panel;
        public override Color ToolStripGradientMiddle => _t.Panel;
        public override Color ToolStripGradientEnd => _t.Panel;
    }
}

// PagerView-POCSAG: a control that draws itself in the theme colours (see Theme.Apply).
public interface IThemed
{
    Theme Theme { get; set; }
}

// A wide signal-level bar with a peak marker, a target zone and a readout.
// PagerView-POCSAG: flat (no gradient), with the readout in the mono font.
public sealed class LevelMeter : Control
{
    private float _value;
    private float _peak;
    private DateTime _peakTime;
    private Theme _theme = Theme.Light;

    public LevelMeter()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = 22;
        Width = 360;
        Font = UiFonts.Mono(8.5f);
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

    // Draws the bar red (for example on overload).
    public bool Alert { get; set; }

    // Text drawn on the bar instead of the percentage (for example "18 dB SNR").
    public string? Caption { get; set; }

    // 0..1 of full scale.
    public float Value
    {
        get => _value;
        set
        {
            float v = Math.Clamp(value, 0f, 1f);
            DateTime now = DateTime.UtcNow;
            if (v >= _peak || now - _peakTime > TimeSpan.FromSeconds(2))
            {
                _peak = v;
                _peakTime = now;
            }
            if (Math.Abs(v - _value) > 0.002f)
            {
                _value = v;
                Invalidate();
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.None;
        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var back = new SolidBrush(_theme.InputBack))
        {
            g.FillRectangle(back, bounds);
        }

        // The 20%..90% zone is where the decoder is happiest.
        int zoneStart = (int)(bounds.Width * 0.2f);
        int zoneEnd = (int)(bounds.Width * 0.9f);
        using (var zone = new SolidBrush(Color.FromArgb(_theme.IsDark ? 22 : 28, _theme.Good)))
        {
            g.FillRectangle(zone, zoneStart, 1, zoneEnd - zoneStart, bounds.Height - 1);
        }

        int fill = (int)(bounds.Width * _value);
        if (fill > 0)
        {
            Color c = Alert || _value > 0.95f ? _theme.Bad : _value < 0.2f ? _theme.Warn : _theme.Good;
            using var bar = new SolidBrush(Color.FromArgb(_theme.IsDark ? 200 : 220, c));
            g.FillRectangle(bar, 1, 3, fill - 1, bounds.Height - 5);
        }

        using (var tick = new Pen(_theme.Border))
        {
            for (int i = 1; i < 10; i++)
            {
                int x = bounds.Width * i / 10;
                g.DrawLine(tick, x, bounds.Height - 3, x, bounds.Height - 1);
            }
        }
        int px = (int)(bounds.Width * _peak);
        if (px > 1)
        {
            using var peak = new Pen(_theme.Text, 2);
            g.DrawLine(peak, px, 3, px, bounds.Height - 3);
        }
        using (var border = new Pen(_theme.Border))
        {
            g.DrawRectangle(border, bounds);
        }
        string text = Caption ?? $"{_value * 100:0}%";
        TextRenderer.DrawText(g, text, Font, new Rectangle(bounds.X, bounds.Y, bounds.Width - 6, bounds.Height), _theme.Text, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}
