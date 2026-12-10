using System.Drawing.Drawing2D;
using System.Globalization;

namespace PagerScope.App;

// PagerView-POCSAG: the colours of the spectrum, the waterfall and the signal monitor (View > Spectrum and waterfall colours).
// Stored in settings.json as hex colours ("#RRGGBB"); an empty string means "the theme's own colour".
public sealed class DisplayColorSettings
{
    public string WaterfallPalette { get; set; } = "Classic";

    // Colours of the "Custom" waterfall, from the noise floor (first) to the strongest signal (last).
    public List<string> WaterfallCustom { get; set; } = new() { "#000000", "#000078", "#00AADC", "#F0E600", "#F02800", "#FFFFFF" };

    public string SpectrumLine { get; set; } = "";

    // A soft fill under the spectrum line, in the line's colour.
    public bool SpectrumFill { get; set; } = true;

    public string SpectrumBack { get; set; } = "";

    // The waveform in the signal monitor (View > Signal monitor).
    public string ScopeTrace { get; set; } = "";

    public DisplayColorSettings Clone()
    {
        var c = (DisplayColorSettings)MemberwiseClone();
        c.WaterfallCustom = new List<string>(WaterfallCustom);
        return c;
    }
}

public static class DisplayColors
{
    // Waterfall colour scales, from the noise floor (0) to the strongest signal (1). "Classic" is PagerView's
    // original (black, deep blue, cyan, yellow, red, white: the usual SDR look), with its original stop positions.
    // Viridis and Inferno are the perceptually even scales from matplotlib, easy on colour-blind eyes.
    public static readonly (string Name, (float T, Color C)[] Stops)[] Palettes =
    {
        ("Classic", At((0f, "#000000"), (0.2f, "#000078"), (0.45f, "#00AADC"), (0.65f, "#F0E600"), (0.85f, "#F02800"), (1f, "#FFFFFF"))),
        ("Ocean", Even("#03070D", "#0B2A4A", "#1F6FA8", "#7CC6E8", "#F2FBFF")),
        ("Viridis", Even("#440154", "#3B528B", "#21918C", "#5EC962", "#FDE725")),
        ("Inferno", Even("#000004", "#420A68", "#932667", "#DD513A", "#FCA50A", "#FCFFA4")),
        ("Amber", Even("#000000", "#3A1F00", "#D98A12", "#FFF1C4")),
        ("Grayscale", Even("#000000", "#FFFFFF")),
    };

    public const string Custom = "Custom";

    public static (float T, Color C)[] Stops(DisplayColorSettings s)
    {
        if (s.WaterfallPalette == Custom)
        {
            string[] custom = s.WaterfallCustom.Where(h => !Parse(h).IsEmpty).ToArray();
            if (custom.Length >= 2)
            {
                return Even(custom);
            }
        }
        foreach (var (name, stops) in Palettes)
        {
            if (name == s.WaterfallPalette)
            {
                return stops;
            }
        }
        return Palettes[0].Stops;
    }

    // 256 colours (as ARGB ints, for the waterfall bitmap), blended between the stops. Same method as the
    // original WaterfallControl.BuildPalette, which this replaces.
    public static int[] BuildPalette((float T, Color C)[] stops)
    {
        var p = new int[256];
        for (int i = 0; i < 256; i++)
        {
            float t = i / 255f;
            int k = 0;
            while (k < stops.Length - 2 && t > stops[k + 1].T)
            {
                k++;
            }
            float u = Math.Clamp((t - stops[k].T) / Math.Max(1e-6f, stops[k + 1].T - stops[k].T), 0f, 1f);
            Color a = stops[k].C, b = stops[k + 1].C;
            p[i] = Color.FromArgb((int)(a.R + (b.R - a.R) * u), (int)(a.G + (b.G - a.G) * u), (int)(a.B + (b.B - a.B) * u)).ToArgb();
        }
        return p;
    }

    public static Color Parse(string hex)
    {
        string h = (hex ?? "").Trim().TrimStart('#');
        return h.Length == 6 && int.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb)
            ? Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255)
            : Color.Empty;
    }

    public static string ToHex(Color c) => c == Color.Empty ? "" : $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static (float T, Color C)[] At(params (float T, string Hex)[] stops) => stops.Select(x => (x.T, Parse(x.Hex))).ToArray();

    private static (float T, Color C)[] Even(params string[] hex) => hex.Select((h, i) => (i / (float)Math.Max(1, hex.Length - 1), Parse(h))).ToArray();

    // Draws a colour scale left to right (for the palette preview).
    public static void PaintScale(Graphics g, Rectangle r, (float T, Color C)[] stops)
    {
        if (r.Width < 2 || r.Height < 1)
        {
            return;
        }
        int[] p = BuildPalette(stops);
        for (int x = 0; x < r.Width; x++)
        {
            using var pen = new Pen(Color.FromArgb(p[x * 255 / Math.Max(1, r.Width - 1)]));
            g.DrawLine(pen, r.X + x, r.Y, r.X + x, r.Bottom - 1);
        }
    }
}

// View > Spectrum and waterfall colours: pick the waterfall colours and the spectrum and signal monitor colours.
// Changes show at once; Cancel puts the old colours back.
public sealed class DisplayColorsForm : Form
{
    private readonly DisplayColorSettings _work;
    private readonly Action<DisplayColorSettings> _preview;
    private readonly Theme _theme;
    private readonly ComboBox _palette = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
    private readonly Panel _scale = new() { Height = 22, Width = 440, Margin = new Padding(3, 6, 3, 6), Tag = "keep-colour" };
    private readonly FlowLayoutPanel _customRow = new() { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
    private readonly Button _lineSwatch = Swatch();
    private readonly Button _backSwatch = Swatch();
    private readonly Button _traceSwatch = Swatch();
    private readonly CheckBox _fill = new() { Text = "Fill under the spectrum line", AutoSize = true, Margin = new Padding(3, 6, 3, 3) };

    public DisplayColorSettings Result => _work;

    public DisplayColorsForm(DisplayColorSettings current, Theme theme, Action<DisplayColorSettings> preview)
    {
        _work = current.Clone();
        _preview = preview;
        _theme = theme;
        Text = "Spectrum and waterfall colours";
        Icon = Branding.AppIcon;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Font = Theme.UiFont;
        Padding = new Padding(12);

        var body = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Dock = DockStyle.Fill };

        body.Controls.Add(Heading("Waterfall"));
        foreach (var (name, _) in DisplayColors.Palettes)
        {
            _palette.Items.Add(name);
        }
        _palette.Items.Add(DisplayColors.Custom);
        _palette.SelectedItem = _palette.Items.Contains(_work.WaterfallPalette) ? _work.WaterfallPalette : "Classic";
        _palette.SelectedIndexChanged += (_, _) =>
        {
            _work.WaterfallPalette = (string)_palette.SelectedItem!;
            RefreshAll();
        };
        body.Controls.Add(Row(Label("Colours"), _palette));
        _scale.Paint += (_, e) =>
        {
            DisplayColors.PaintScale(e.Graphics, new Rectangle(0, 0, _scale.Width, _scale.Height), DisplayColors.Stops(_work));
            using var pen = new Pen(_theme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, _scale.Width - 1, _scale.Height - 1);
        };
        body.Controls.Add(_scale);
        body.Controls.Add(Row(Label("Custom, weakest to strongest"), _customRow));

        body.Controls.Add(Heading("Spectrum"));
        _lineSwatch.Click += (_, _) => Pick(_work.SpectrumLine, c => _work.SpectrumLine = c);
        _backSwatch.Click += (_, _) => Pick(_work.SpectrumBack, c => _work.SpectrumBack = c);
        body.Controls.Add(Row(Label("Line"), _lineSwatch, DefaultButton(() => _work.SpectrumLine = "")));
        _fill.Checked = _work.SpectrumFill;
        _fill.CheckedChanged += (_, _) =>
        {
            _work.SpectrumFill = _fill.Checked;
            RefreshAll();
        };
        body.Controls.Add(_fill);
        body.Controls.Add(Row(Label("Background"), _backSwatch, DefaultButton(() => _work.SpectrumBack = "")));

        body.Controls.Add(Heading("Signal monitor"));
        _traceSwatch.Click += (_, _) => Pick(_work.ScopeTrace, c => _work.ScopeTrace = c);
        body.Controls.Add(Row(Label("Waveform"), _traceSwatch, DefaultButton(() => _work.ScopeTrace = "")));

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Bottom, Padding = new Padding(0, 12, 0, 0) };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(90, 0), Tag = "primary" };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(90, 0) };
        var reset = new Button { Text = "Reset to the original colours", AutoSize = true };
        reset.Click += (_, _) =>
        {
            DisplayColorSettings d = new();
            _work.WaterfallPalette = d.WaterfallPalette;
            _work.WaterfallCustom = d.WaterfallCustom;
            _work.SpectrumLine = d.SpectrumLine;
            _work.SpectrumFill = d.SpectrumFill;
            _work.SpectrumBack = d.SpectrumBack;
            _work.ScopeTrace = d.ScopeTrace;
            _palette.SelectedItem = d.WaterfallPalette;
            _fill.Checked = d.SpectrumFill;
            RefreshAll();
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        buttons.Controls.Add(reset);
        AcceptButton = ok;
        CancelButton = cancel;

        var outer = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill };
        outer.Controls.Add(body, 0, 0);
        outer.Controls.Add(buttons, 0, 1);
        Controls.Add(outer);
        theme.Apply(this);
        RefreshAll();
    }

    private void RefreshAll()
    {
        BuildCustomRow();
        ShowSwatch(_lineSwatch, _work.SpectrumLine);
        ShowSwatch(_backSwatch, _work.SpectrumBack);
        ShowSwatch(_traceSwatch, _work.ScopeTrace);
        _scale.Invalidate();
        _preview(_work);
    }

    // One swatch per custom colour, plus buttons to add or remove one (2 to 6 colours).
    private void BuildCustomRow()
    {
        _customRow.SuspendLayout();
        foreach (Control c in _customRow.Controls.Cast<Control>().ToList())
        {
            c.Dispose();
        }
        bool custom = _work.WaterfallPalette == DisplayColors.Custom;
        for (int i = 0; i < _work.WaterfallCustom.Count; i++)
        {
            int index = i;
            Button b = Swatch();
            b.Width = 34;
            b.Enabled = custom;
            ShowSwatch(b, _work.WaterfallCustom[i]);
            b.Click += (_, _) => Pick(_work.WaterfallCustom[index], c => _work.WaterfallCustom[index] = c == "" ? "#000000" : c);
            _customRow.Controls.Add(b);
        }
        var add = new Button { Text = "+", Width = 30, Enabled = custom && _work.WaterfallCustom.Count < 6 };
        add.Click += (_, _) =>
        {
            _work.WaterfallCustom.Add("#FFFFFF");
            RefreshAll();
        };
        var remove = new Button { Text = "−", Width = 30, Enabled = custom && _work.WaterfallCustom.Count > 2 };
        remove.Click += (_, _) =>
        {
            _work.WaterfallCustom.RemoveAt(_work.WaterfallCustom.Count - 1);
            RefreshAll();
        };
        _customRow.Controls.Add(add);
        _customRow.Controls.Add(remove);
        _theme.ApplyButton(add);
        _theme.ApplyButton(remove);
        _customRow.ResumeLayout();
    }

    private void Pick(string current, Action<string> set)
    {
        using var dialog = new ColorDialog { FullOpen = true, AnyColor = true, Color = DisplayColors.Parse(current) is { IsEmpty: false } c ? c : Color.White };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            set(DisplayColors.ToHex(dialog.Color));
            RefreshAll();
        }
    }

    private void ShowSwatch(Button b, string hex)
    {
        Color c = DisplayColors.Parse(hex);
        b.Text = c.IsEmpty ? "Theme" : "";
        b.BackColor = c.IsEmpty ? _theme.ButtonBack : c;
        b.ForeColor = _theme.Text;
        b.FlatAppearance.MouseOverBackColor = b.BackColor;
        b.FlatAppearance.BorderColor = _theme.Border;
    }

    private Button DefaultButton(Action reset)
    {
        var b = new Button { Text = "Use the theme's colour", AutoSize = true };
        b.Click += (_, _) =>
        {
            reset();
            RefreshAll();
        };
        return b;
    }

    private static Button Swatch()
    {
        return new Button { Width = 70, Height = 26, FlatStyle = FlatStyle.Flat, Margin = new Padding(3, 3, 6, 3), Tag = "keep-colour" };
    }

    private static Label Heading(string text)
    {
        return new Label { Text = text, AutoSize = true, Font = UiFonts.Sans(10.5f, FontStyle.Bold), Margin = new Padding(0, 10, 0, 4) };
    }

    private static Label Label(string text)
    {
        return new Label { Text = text, AutoSize = false, Width = 190, Height = 28, TextAlign = ContentAlignment.MiddleLeft, Tag = "dim" };
    }

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        row.Controls.AddRange(controls);
        return row;
    }
}
