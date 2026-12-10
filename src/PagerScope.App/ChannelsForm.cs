using System.Globalization;

namespace PagerScope.App;

// Pick which saved frequencies to decode at the same time. One dongle covers about 2 MHz, so the form
// shows the span of the ticked channels and warns when they will not all fit.
public sealed class ChannelsForm : Form
{
    private readonly CheckedListBox _list = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false, Font = UiFonts.Mono(11f) }; // PagerView-POCSAG: bundled font (was Consolas 11)
    private readonly Label _span = new() { Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(8, 4, 8, 0), UseMnemonic = false };
    private readonly double _maxSpanHz;

    public ChannelsForm(IEnumerable<SavedFrequency> saved, IEnumerable<double> decoding, double maxSpanHz, Theme theme)
    {
        _maxSpanHz = maxSpanHz;
        Text = "Channels to decode";
        Icon = Branding.AppIcon;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(460, 460);
        MinimumSize = new Size(360, 300);
        Font = UiFonts.Sans(9f); // PagerView-POCSAG: bundled font (was Segoe UI 9)

        var help = new Label
        {
            Dock = DockStyle.Top,
            Height = 40,
            Padding = new Padding(8, 6, 8, 0),
            UseMnemonic = false,
            Text = "Tick the frequencies to decode together. They all come from one dongle, so keep them within about " +
                   $"{maxSpanHz / 1e6:0.0} MHz of each other."
        };

        var all = saved.Select(s => new SavedFrequency { Hz = s.Hz, Name = s.Name }).ToList();
        foreach (double hz in decoding)
        {
            if (!all.Any(s => Math.Abs(s.Hz - hz) < 1000))
            {
                all.Add(new SavedFrequency { Hz = hz });
            }
        }
        foreach (SavedFrequency f in all.OrderBy(f => f.Hz))
        {
            _list.Items.Add(f, decoding.Any(hz => Math.Abs(hz - f.Hz) < 1000));
        }
        _list.ItemCheck += (_, _) => BeginInvoke(UpdateSpan);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        var ok = new Button { Text = "Decode these", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var add = new Button { Text = "Add frequency...", AutoSize = true };
        var none = new Button { Text = "Untick all", AutoSize = true };
        var rename = new Button { Text = "Rename...", AutoSize = true };
        add.Click += (_, _) => AddFrequency();
        rename.Click += (_, _) => RenameSelected();
        none.Click += (_, _) =>
        {
            for (int i = 0; i < _list.Items.Count; i++)
            {
                _list.SetItemChecked(i, false);
            }
            UpdateSpan();
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        buttons.Controls.Add(none);
        buttons.Controls.Add(add);
        buttons.Controls.Add(rename);
        AcceptButton = ok;
        CancelButton = cancel;

        Controls.Add(_list);
        Controls.Add(_span);
        Controls.Add(buttons);
        Controls.Add(help);
        theme.Apply(this);
        _list.BackColor = theme.GridBack;
        _list.ForeColor = theme.Text;
        UpdateSpan();
    }

    public List<double> Selected => _list.CheckedItems.Cast<SavedFrequency>().Select(f => f.Hz).ToList();

    // Frequencies typed in here that were not saved yet (they are saved as well when OK is pressed).
    public List<SavedFrequency> Added { get; } = new();

    private void UpdateSpan()
    {
        List<double> hz = Selected;
        if (hz.Count == 0)
        {
            _span.Text = "Nothing ticked: no channel will be decoded.";
            _span.ForeColor = Color.Orange;
            return;
        }
        double span = hz.Max() - hz.Min();
        bool fits = span <= _maxSpanHz;
        _span.Text = $"{hz.Count} channel{(hz.Count == 1 ? "" : "s")}, spanning {span / 1e6:0.000} MHz. " +
                     (fits ? "Fits in one dongle." : $"Too wide for one dongle ({_maxSpanHz / 1e6:0.0} MHz): the outer ones will not decode.");
        _span.ForeColor = fits ? Color.FromArgb(60, 200, 110) : Color.OrangeRed;
    }

    // New names given with Rename... (applied even if the window is cancelled).
    public Dictionary<double, string> Renamed { get; } = new();

    private void RenameSelected()
    {
        if (_list.SelectedItem is not SavedFrequency sf)
        {
            MessageBox.Show(this, "Click a frequency in the list first, then Rename.", Text);
            return;
        }
        string? name = AskName(sf);
        if (name == null)
        {
            return;
        }
        sf.Name = name;
        Renamed[sf.Hz] = name;
        int i = _list.SelectedIndex;
        bool ticked = _list.GetItemChecked(i);
        _list.Items[i] = sf; // redraw with the new name
        _list.SetItemChecked(i, ticked);
    }

    public static string? AskName(SavedFrequency sf, IWin32Window? owner = null)
    {
        using var f = new Form { Text = "Rename frequency", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(340, 104), MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false };
        var l = new Label { Text = $"Name for {sf.Hz / 1e6:0.0000} MHz:", Left = 10, Top = 12, AutoSize = true };
        var box = new TextBox { Left = 10, Top = 34, Width = 320, Text = sf.Name };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 174, Top = 66, Width = 75 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 255, Top = 66, Width = 75 };
        f.Controls.AddRange(new Control[] { l, box, ok, cancel });
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        f.Shown += (_, _) => box.SelectAll();
        return f.ShowDialog(owner) == DialogResult.OK ? box.Text.Trim() : null;
    }

    private void AddFrequency()
    {
        using var f = new Form { Text = "Add frequency", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(320, 120), MinimizeBox = false, MaximizeBox = false };
        var l1 = new Label { Text = "MHz:", Left = 10, Top = 14, Width = 60 };
        var mhz = new TextBox { Left = 80, Top = 10, Width = 220 };
        var l2 = new Label { Text = "Name:", Left = 10, Top = 46, Width = 60 };
        var name = new TextBox { Left = 80, Top = 42, Width = 220 };
        var ok = new Button { Text = "Add", DialogResult = DialogResult.OK, Left = 144, Top = 78, Width = 75 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 225, Top = 78, Width = 75 };
        f.Controls.AddRange(new Control[] { l1, mhz, l2, name, ok, cancel });
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        if (f.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }
        string t = mhz.Text.Trim().Replace(',', '.');
        if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || v < 24 || v > 1766)
        {
            MessageBox.Show(this, "Type the frequency in MHz, for example 929.6625.", Text);
            return;
        }
        double hz = Math.Round(v * 1e6 / 100) * 100;
        if (_list.Items.Cast<SavedFrequency>().Any(s => Math.Abs(s.Hz - hz) < 1000))
        {
            return;
        }
        var sf = new SavedFrequency { Hz = hz, Name = name.Text.Trim() };
        Added.Add(sf);
        int at = 0;
        while (at < _list.Items.Count && ((SavedFrequency)_list.Items[at]).Hz < hz)
        {
            at++;
        }
        _list.Items.Insert(at, sf);
        _list.SetItemChecked(at, true);
        UpdateSpan();
    }
}
