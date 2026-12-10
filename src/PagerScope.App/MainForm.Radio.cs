using System.Collections.Concurrent;
using System.Globalization;
using PagerScope.Core;

namespace PagerScope.App;

// The RTL-SDR side of the main window: the radio strip (gain, Bias-T, PPM, waterfall floor and range),
// the waterfall, and running the dongle with one FLEX decoder per channel.
public sealed partial class MainForm
{
    private readonly List<string> _sdrNames = new();
    private RtlSdr? _sdr;
    private RadioEngine? _engine;
    private readonly ConcurrentQueue<float[]> _spectrumRows = new();
    private double _snrHold;
    private DateTime _snrHoldAt;
    private readonly WaterfallControl _waterfall = new() { Dock = DockStyle.Fill, ShowSpectrum = false };
    private readonly WaterfallControl _spectrumView = new() { Dock = DockStyle.Top, ShowWaterfall = false, Height = 80 };
    private readonly Splitter _spectrumSplitter = new() { Dock = DockStyle.Top, Height = 5 };
    private readonly FrequencyDisplay _freqDisplay = new() { Margin = new Padding(3, 2, 3, 4) };
    private readonly ComboBox _savedFreqs = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 118, Margin = new Padding(3, 2, 2, 2) };

    private WaterfallControl[] Views => new[] { _spectrumView, _waterfall };
    private readonly Panel _radioPanel = new() { Dock = DockStyle.Top };
    private readonly Splitter _radioSplitter = new() { Dock = DockStyle.Top, Height = 5 };
    private readonly CheckBox _showRadio = new() { Text = "Radio panel (waterfall)" };
    private readonly CheckBox _showFrequency = new() { Text = "Show frequency column" };
    private readonly CheckBox _showFreqName = new() { Text = "Show frequency name instead of MHz" };
    private readonly TrackBar _gainBar = new() { Width = 84, Minimum = 0, Maximum = 28, TickStyle = TickStyle.None, AutoSize = false, Height = 22, Margin = new Padding(0, 2, 0, 0) };
    private readonly Label _gainText = new() { AutoSize = true, Text = "Auto", Padding = new Padding(0, 5, 0, 0), MinimumSize = new Size(40, 0) };
    private readonly LevelMeter _adc = new() { Width = 170, Height = 14, Margin = new Padding(3, 2, 3, 2), Caption = "ADC" };
    private readonly CheckBox _autoGain = new() { Text = "Auto gain", AutoSize = true, Padding = new Padding(0, 2, 0, 0), Margin = new Padding(3, 1, 0, 1) };
    private readonly CheckBox _biasTee = new() { Text = "Bias-T power (for LNAs / active antennas)", AutoSize = true, Padding = new Padding(0, 2, 0, 0), Margin = new Padding(4, 1, 0, 1) };
    private readonly NumericUpDown _ppm = new() { Width = 44, Minimum = -200, Maximum = 200, Margin = new Padding(2, 2, 2, 2) };
    private readonly TrackBar _floorBar = new() { Width = 120, Minimum = -140, Maximum = -20, TickStyle = TickStyle.None, AutoSize = false, Height = 22, Margin = new Padding(0, 2, 0, 0) };
    private readonly TrackBar _rangeBar = new() { Width = 120, Minimum = 10, Maximum = 100, TickStyle = TickStyle.None, AutoSize = false, Height = 22, Margin = new Padding(0, 2, 0, 0) };
    private readonly ToolStripStatusLabel _radioInfo = new() { TextAlign = ContentAlignment.MiddleRight };
    private readonly TrackBar _zoomBar = new() { Minimum = 0, Maximum = 100, TickStyle = TickStyle.None };
    private readonly Label _zoomText = new() { AutoSize = true };
    private bool _syncingZoom;
    private int[] _gains = Array.Empty<int>();
    private float[]? _lastRow;

    private bool UsingSdr => _settings.Source == "sdr";

    // SDR#-style layout: a narrow control column on the left (Source, Frequency, Display), then the spectrum
    // and the waterfall on the right with a draggable divider between them.
    private void BuildRadioPanel()
    {
        // SDR#-style: the frequency readout sits in the strip along the top of the window (see BuildFrequencyStrip);
        // the radio panel is the spectrum + waterfall, with a slim column of vertical sliders on the right.
        var sliders = new TableLayoutPanel
        {
            Dock = DockStyle.Right,
            Width = Math.Clamp(_settings.SliderWidth, 150, 500),
            ColumnCount = 4,
            RowCount = 4,
            Padding = new Padding(2, 2, 4, 2),
            Font = new Font("Segoe UI", 7.5f)
        };
        for (int i = 0; i < 4; i++)
        {
            sliders.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        }
        sliders.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));
        sliders.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        sliders.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));
        sliders.RowStyles.Add(new RowStyle(SizeType.Absolute, 29));
        var tips = new ToolTip();
        (string name, TrackBar bar, string tip)[] cols =
        {
            ("Gain", _gainBar, "RF gain. Click the value below to switch Auto gain on or off."),
            ("Zoom", _zoomBar, "Zoom the spectrum and waterfall around the tuned frequency."),
            ("Floor", _floorBar, "Waterfall floor (dB): raise it to hide more of the noise."),
            ("Range", _rangeBar, "Waterfall range (dB): lower it for more contrast.")
        };
        for (int i = 0; i < cols.Length; i++)
        {
            var title = new Label { Text = cols[i].name, AutoSize = false, Dock = DockStyle.Fill, Height = 16, TextAlign = ContentAlignment.MiddleCenter, AutoEllipsis = false, Margin = new Padding(0, 0, 0, 1) };
            TrackBar bar = cols[i].bar;
            bar.Orientation = Orientation.Vertical;
            bar.AutoSize = false;
            bar.Width = 28;
            bar.Dock = DockStyle.Fill;
            bar.Margin = new Padding(4, 0, 4, 0);
            tips.SetToolTip(title, cols[i].tip);
            tips.SetToolTip(bar, cols[i].tip);
            sliders.Controls.Add(title, i, 0);
            sliders.Controls.Add(bar, i, 1);
        }
        _gainText.AutoSize = false;
        _gainText.Dock = DockStyle.Fill;
        _gainText.TextAlign = ContentAlignment.MiddleCenter;
        _gainText.Margin = new Padding(0);
        _gainText.Cursor = Cursors.Hand;
        _gainText.Padding = new Padding(0);
        _gainText.MinimumSize = Size.Empty;
        _gainText.Click += (_, _) => _autoGain.Checked = !_autoGain.Checked;
        tips.SetToolTip(_gainText, "Click to switch Auto gain on or off");
        sliders.Controls.Add(_gainText, 0, 2);
        sliders.SetColumnSpan(_gainText, 1);
        _zoomText.AutoSize = false;
        _zoomText.Dock = DockStyle.Fill;
        _zoomText.TextAlign = ContentAlignment.MiddleCenter;
        _zoomText.Margin = new Padding(0);
        sliders.Controls.Add(_zoomText, 1, 2);
        _adc.Dock = DockStyle.Fill;
        _adc.Margin = new Padding(2, 4, 2, 5);
        sliders.Controls.Add(_adc, 0, 3);
        sliders.SetColumnSpan(_adc, 4);
        // ValueChanged (not Scroll) so dragging, clicking the track, arrow keys and the wheel all zoom both ways.
        _zoomBar.ValueChanged += (_, _) =>
        {
            if (!_settingZoomBar)
            {
                ApplyZoomBar();
            }
        };
        _waterfall.ViewChanged += (_, _) => SyncZoomBar();

        var display = new Panel { Dock = DockStyle.Fill };
        _spectrumView.Height = Math.Clamp(_settings.SpectrumHeight, 30, 400);
        display.Controls.Add(_waterfall);
        display.Controls.Add(_spectrumSplitter);
        display.Controls.Add(_spectrumView);
        _spectrumView.Resize += (_, _) => _settings.SpectrumHeight = _spectrumView.Height;
        _spectrumView.ViewChanged += _waterfall.FollowView;
        _waterfall.ViewChanged += _spectrumView.FollowView;

        _radioPanel.Height = Math.Clamp(_settings.RadioHeight, 120, 700);
        // Drag the divider to make the slider column wider or narrower.
        var sliderSplitter = new Splitter { Dock = DockStyle.Right, Width = 5, MinSize = 150, MinExtra = 200 };
        sliderSplitter.SplitterMoved += (_, _) => _settings.SliderWidth = sliders.Width;
        _radioPanel.Controls.Add(display);
        _radioPanel.Controls.Add(sliderSplitter);
        _radioPanel.Controls.Add(sliders);
        _radioPanel.Visible = _showRadio.Checked && UsingSdr;
        _radioSplitter.Visible = _radioPanel.Visible;
        _radioPanel.Resize += (_, _) =>
        {
            if (_radioPanel.Visible)
            {
                _settings.RadioHeight = _radioPanel.Height;
            }
        };
        RefreshSavedFrequencies();

        _autoGain.Checked = _settings.GainTenths < 0;
        _biasTee.Checked = _settings.BiasTee;
        _ppm.Value = Math.Clamp(_settings.Ppm, -200, 200);
        _floorBar.Value = (int)Math.Clamp(_settings.FloorDb, -140, -20);
        _rangeBar.Value = (int)Math.Clamp(_settings.RangeDb, 10, 100);
        foreach (WaterfallControl v in Views)
        {
            v.FloorDb = _floorBar.Value;
            v.RangeDb = _rangeBar.Value;
            v.SampleRate = _settings.SdrSampleRate;
            v.CenterHz = _settings.CenterHz;
            v.BandwidthHz = _settings.BandwidthHz;
        }
        _waterfall.ResetView();
        UpdateGainText();

        _gainBar.Scroll += (_, _) =>
        {
            _autoGain.Checked = false;
            ApplyGain();
        };
        _autoGain.CheckedChanged += (_, _) => ApplyGain();
        _biasTee.CheckedChanged += (_, _) =>
        {
            _settings.BiasTee = _biasTee.Checked;
            if (_sdr != null && !_sdr.SetBiasTee(_biasTee.Checked))
            {
                _statusText.Text = "This dongle did not accept the Bias-T setting.";
            }
        };
        _ppm.ValueChanged += (_, _) =>
        {
            _settings.Ppm = (int)_ppm.Value;
            _sdr?.SetPpm(_settings.Ppm);
        };
        _floorBar.Scroll += (_, _) =>
        {
            _settings.FloorDb = _floorBar.Value;
            foreach (WaterfallControl v in Views)
            {
                v.FloorDb = _floorBar.Value;
                v.RedrawAll();
            }
        };
        _rangeBar.Scroll += (_, _) =>
        {
            _settings.RangeDb = _rangeBar.Value;
            foreach (WaterfallControl v in Views)
            {
                v.RangeDb = _rangeBar.Value;
                v.RedrawAll();
            }
        };
        foreach (WaterfallControl v in Views)
        {
            v.ChannelAddRequested += AddChannel;
            v.CentreShiftRequested += delta => SetCentre(_settings.CenterHz + delta);
            v.ChannelRemoveRequested += RemoveChannel;
            v.ChannelMonitorRequested += SetMonitor;
            v.TuneRequested += Tune;
        }
        _showRadio.CheckedChanged += (_, _) => UpdateRadioVisibility();
        UpdateMarkers();
    }

    private void ResetRadioView()
    {
        _floorBar.Value = -95;
        _rangeBar.Value = 50;
        _settings.FloorDb = -95;
        _settings.RangeDb = 50;
        foreach (WaterfallControl v in Views)
        {
            v.FloorDb = -95;
            v.RangeDb = 50;
        }
        _waterfall.ResetView();
    }

    private void GoToFrequency()
    {
        string? text = Prompt("Go to frequency", "Frequency in MHz, for example 929.6625:", (_freqDisplay.Hz / 1e6).ToString("0.0000", CultureInfo.InvariantCulture));
        if (text == null)
        {
            return;
        }
        text = text.Trim().Replace(',', '.');
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double mhz) || mhz < 24 || mhz > 1766)
        {
            MessageBox.Show(this, "Type a frequency in MHz, for example 929.6625 (RTL-SDR range 24-1766 MHz).", Text);
            return;
        }
        double hz = Math.Round(mhz * 1e6 / 6250) * 6250;
        Tune(hz);
        _waterfall.ShowAround(hz, 300_000);
    }

    private void SetPpm()
    {
        string? text = Prompt("Frequency correction", "PPM correction for this dongle (RTL-SDR V4 is usually 0):", _ppm.Value.ToString(CultureInfo.InvariantCulture));
        if (text != null && int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ppm))
        {
            _ppm.Value = Math.Clamp(ppm, -200, 200);
        }
    }

    // Zoom slider: bottom = whole band, top = 20 kHz, on a log scale, centred on the tuned frequency.
    private double ZoomSpan(int value) => _waterfall.SampleRate * Math.Pow(20_000 / _waterfall.SampleRate, value / 100.0);

    private void ApplyZoomBar()
    {
        double span = ZoomSpan(_zoomBar.Value);
        double centre = double.IsNaN(_waterfall.TunedHz) ? _waterfall.CenterHz + _waterfall.ViewCenterHz : _waterfall.TunedHz;
        _syncingZoom = true;
        try
        {
            _waterfall.ShowAround(centre, span);
        }
        finally
        {
            _syncingZoom = false;
        }
        UpdateZoomText();
    }

    private bool _settingZoomBar;

    private void SyncZoomBar()
    {
        if (!_syncingZoom)
        {
            double ratio = Math.Log(_waterfall.ViewSpanHz / _waterfall.SampleRate) / Math.Log(20_000 / _waterfall.SampleRate);
            int value = double.IsFinite(ratio) ? Math.Clamp((int)Math.Round(ratio * 100), 0, 100) : 0;
            _settingZoomBar = true;
            try
            {
                _zoomBar.Value = value;
            }
            finally
            {
                _settingZoomBar = false;
            }
        }
        UpdateZoomText();
    }

    private void UpdateZoomText()
    {
        double span = _waterfall.ViewSpanHz;
        _zoomText.Text = span >= 1e6 ? (span / 1e6).ToString("0.0", CultureInfo.CurrentCulture) + "M" : (span / 1e3).ToString("0", CultureInfo.CurrentCulture) + "k";
    }

    // The strip along the top of the window: big frequency readout and the saved frequencies, as in SDR#.
    private FlowLayoutPanel BuildFrequencyStrip()
    {
        var strip = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(8, 0, 0, 0), Padding = new Padding(0) };
        _freqDisplay.Margin = new Padding(0, 0, 4, 0);
        _freqDisplay.FrequencyEntered += hz => Tune(hz);
        strip.Controls.Add(_freqDisplay);
        var save = new Button { Text = "+", Width = 26, Height = 24, Margin = new Padding(2, 8, 0, 0), Padding = new Padding(0) };
        var delete = new Button { Text = "\u00d7", Width = 26, Height = 24, Margin = new Padding(2, 8, 0, 0), Padding = new Padding(0) };
        var tips = new ToolTip();
        tips.SetToolTip(_freqDisplay, "Mouse wheel over a digit to step it, or click and type a frequency then Enter");
        tips.SetToolTip(save, "Save this frequency");
        tips.SetToolTip(delete, "Delete the selected saved frequency");
        save.Click += (_, _) => SaveFrequency();
        delete.Click += (_, _) => DeleteSavedFrequency();
        _savedFreqs.Margin = new Padding(2, 9, 0, 0);
        _savedFreqs.Width = 170;
        strip.Controls.Add(_savedFreqs);
        strip.Controls.Add(save);
        strip.Controls.Add(delete);
        var channels = new Button { Text = "Channels...", AutoSize = true, Height = 24, Margin = new Padding(8, 8, 0, 0) };
        tips.SetToolTip(channels, "Pick which saved frequencies to decode at the same time (Ctrl+K)");
        channels.Click += (_, _) => PickChannels();
        strip.Controls.Add(channels);
        _freqStrip = strip;
        return strip;
    }

    private FlowLayoutPanel? _freqStrip;

    // Radio menu: the settings that used to crowd the left-hand box.
    private ToolStripMenuItem BuildRadioMenu()
    {
        var radio = new ToolStripMenuItem("&Radio");
        radio.DropDownItems.Add(new ToolStripMenuItem("Channels to decode...", null, (_, _) => PickChannels(), Keys.Control | Keys.K) { Font = new Font(SystemFonts.MenuFont ?? Font, FontStyle.Bold) });
        var autoStart = new ToolStripMenuItem("Start decoding when PagerView opens")
        {
            CheckOnClick = true,
            Checked = _settings.AutoStart,
            AutoToolTip = false,
            ToolTipText = "Starts listening on your channels as soon as PagerView opens, as if you clicked Start.",
        };
        autoStart.CheckedChanged += (_, _) => { _settings.AutoStart = autoStart.Checked; _settings.Save(); };
        radio.DropDownItems.Add(autoStart);
        radio.DropDown.ShowItemToolTips = true;
        radio.DropDownItems.Add(new ToolStripMenuItem("Go to frequency...", null, (_, _) => GoToFrequency(), Keys.Control | Keys.G));
        radio.DropDownItems.Add("Save this frequency...", null, (_, _) => SaveFrequency());
        radio.DropDownItems.Add("Rename the selected saved frequency...", null, (_, _) => RenameSavedFrequency());
        radio.DropDownItems.Add("Delete the selected saved frequency", null, (_, _) => DeleteSavedFrequency());
        radio.DropDownItems.Add(new ToolStripSeparator());
        radio.DropDownItems.Add(MenuToggle(_autoGain));
        radio.DropDownItems.Add(MenuToggle(_biasTee));
        var ppm = new ToolStripMenuItem("Frequency correction (PPM)...", null, (_, _) => SetPpm());
        radio.DropDownOpening += (_, _) => ppm.Text = $"Frequency correction (PPM: {_ppm.Value})...";
        radio.DropDownItems.Add(ppm);
        radio.DropDownItems.Add(new ToolStripSeparator());
        radio.DropDownItems.Add(new ToolStripMenuItem("Zoom in", null, (_, _) => _waterfall.Zoom(2), Keys.Control | Keys.Oemplus));
        radio.DropDownItems.Add(new ToolStripMenuItem("Zoom out", null, (_, _) => _waterfall.Zoom(0.5), Keys.Control | Keys.OemMinus));
        radio.DropDownItems.Add("Show the whole band", null, (_, _) => _waterfall.ResetView());
        radio.DropDownItems.Add("Reset waterfall view", null, (_, _) => ResetRadioView());
        return radio;
    }

    private void RefreshSavedFrequencies()
    {
        _savedFreqs.SelectedIndexChanged -= OnSavedFrequencyPicked;
        _savedFreqs.Items.Clear();
        _savedFreqs.Items.Add("Saved frequencies...");
        foreach (SavedFrequency f in _settings.SavedFrequencies.OrderBy(f => f.Hz))
        {
            _savedFreqs.Items.Add(f);
        }
        _savedFreqs.SelectedIndex = 0;
        _savedFreqs.SelectedIndexChanged += OnSavedFrequencyPicked;
    }

    private void OnSavedFrequencyPicked(object? sender, EventArgs e)
    {
        if (_savedFreqs.SelectedItem is SavedFrequency f)
        {
            Tune(f.Hz);
            _waterfall.ShowAround(f.Hz, 300_000);
        }
    }

    private void SaveFrequency()
    {
        double hz = _settings.MonitorHz > 0 ? _settings.MonitorHz : Math.Round(_freqDisplay.Hz / 6250) * 6250;
        if (hz <= 0)
        {
            return;
        }
        string? name = Prompt("Save frequency", $"Name for {hz / 1e6:0.0000} MHz (optional):", _settings.SavedFrequencies.FirstOrDefault(f => Math.Abs(f.Hz - hz) < 1)?.Name ?? "");
        if (name == null)
        {
            return;
        }
        _settings.SavedFrequencies.RemoveAll(f => Math.Abs(f.Hz - hz) < 1);
        _settings.SavedFrequencies.Add(new SavedFrequency { Hz = hz, Name = name.Trim() });
        _settings.Save();
        RefreshSavedFrequencies();
        RefreshFreqCells();
        _statusText.Text = $"Saved {hz / 1e6:0.0000} MHz";
    }

    private void SetSavedName(double hz, string name)
    {
        SavedFrequency? f = _settings.SavedFrequencies.FirstOrDefault(x => Math.Abs(x.Hz - hz) < 1000);
        if (f != null)
        {
            f.Name = name;
        }
        else
        {
            _settings.SavedFrequencies.Add(new SavedFrequency { Hz = hz, Name = name });
        }
    }

    // Rename the frequency picked in the Saved frequencies box (or the tuned one if it is saved).
    private void RenameSavedFrequency()
    {
        SavedFrequency? f = _savedFreqs.SelectedItem as SavedFrequency
            ?? _settings.SavedFrequencies.FirstOrDefault(x => Math.Abs(x.Hz - (_settings.MonitorHz > 0 ? _settings.MonitorHz : _freqDisplay.Hz)) < 1000);
        if (f == null)
        {
            MessageBox.Show(this, "Pick a frequency in the Saved frequencies box first (or use Channels... > Rename).", Text);
            return;
        }
        string? name = ChannelsForm.AskName(f, this);
        if (name == null)
        {
            return;
        }
        SetSavedName(f.Hz, name);
        _settings.Save();
        RefreshSavedFrequencies();
        RefreshFreqCells();
        _statusText.Text = $"Renamed {f.Hz / 1e6:0.0000} MHz";
    }

    private void DeleteSavedFrequency()
    {
        if (_savedFreqs.SelectedItem is SavedFrequency f)
        {
            _settings.SavedFrequencies.RemoveAll(x => Math.Abs(x.Hz - f.Hz) < 1);
            _settings.Save();
            RefreshSavedFrequencies();
        }
        else
        {
            _statusText.Text = "Pick a saved frequency first, then Delete.";
        }
    }

    // A one-line text question; null when cancelled.
    private string? Prompt(string title, string question, string initial)
    {
        using var form = new Form { Text = title, Width = 340, Height = 150, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false };
        var label = new Label { Text = question, AutoSize = true, Left = 12, Top = 14 };
        var box = new TextBox { Left = 12, Top = 38, Width = 300, Text = initial };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 156, Top = 72, Width = 75 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 237, Top = 72, Width = 75 };
        form.Controls.AddRange(new Control[] { label, box, ok, cancel });
        form.AcceptButton = ok;
        form.CancelButton = cancel;
        _theme.Apply(form);
        return form.ShowDialog(this) == DialogResult.OK ? box.Text : null;
    }

    private void UpdateRadioVisibility()
    {
        _radioPanel.Visible = _showRadio.Checked && UsingSdr;
        _radioSplitter.Visible = _radioPanel.Visible;
        if (_freqStrip != null)
        {
            _freqStrip.Visible = UsingSdr;
        }
    }

    private void RefreshSdrDevices()
    {
        _sdrNames.Clear();
        try
        {
            _sdrNames.AddRange(RtlSdr.DeviceNames());
        }
        catch (Exception ex)
        {
            _statusText.Text = "Could not list RTL-SDR dongles: " + ex.Message;
        }
    }

    private void UpdateGainText()
    {
        if (_autoGain.Checked || _settings.GainTenths < 0)
        {
            _gainText.Text = "Auto";
        }
        else
        {
            _gainText.Text = (_settings.GainTenths / 10.0).ToString("0.0", CultureInfo.CurrentCulture) + " dB";
        }
    }

    private void ApplyGain()
    {
        if (_autoGain.Checked)
        {
            _settings.GainTenths = -1;
        }
        else if (_gains.Length > 0)
        {
            _settings.GainTenths = _gains[Math.Clamp(_gainBar.Value, 0, _gains.Length - 1)];
        }
        else
        {
            // Before the dongle has reported its gain steps: the R820T/R828D table runs 0..49.6 dB in 29 steps.
            _settings.GainTenths = (int)Math.Round(_gainBar.Value * 496.0 / 28);
        }
        _sdr?.SetGain(_settings.GainTenths);
        UpdateGainText();
    }

    // Moves the tuning line: the tuned channel follows it; extra channels stay where they are.
    private void Tune(double hz)
    {
        double old = _settings.MonitorHz;
        if (Math.Abs(old - hz) < 1000 && _settings.Channels.Any(c => Math.Abs(c - hz) < 1000))
        {
            return;
        }
        if (_settings.Channels.Any(c => Math.Abs(c - old) < 1000))
        {
            _settings.Channels.RemoveAll(c => Math.Abs(c - old) < 1000);
            _engine?.RemoveChannel(old);
        }
        if (!_settings.Channels.Any(c => Math.Abs(c - hz) < 1000))
        {
            _settings.Channels.Add(hz);
            _settings.Channels.Sort();
            EnsureCoverage();
            _engine?.AddChannel(hz);
        }
        SetMonitor(hz);
        _statusText.Text = $"Tuned to {hz / 1e6:0.0000} MHz";
    }

    private void SetMonitor(double hz)
    {
        _settings.MonitorHz = hz;
        if (_engine != null)
        {
            _engine.MonitorFrequencyHz = hz;
        }
        _scope.Clear();
        UpdateMarkers();
    }

    private void AddChannel(double hz)
    {
        if (_settings.Channels.Any(c => Math.Abs(c - hz) < 1000))
        {
            return;
        }
        _settings.Channels.Add(hz);
        _settings.Channels.Sort();
        if (_settings.Channels.Count == 1)
        {
            _settings.MonitorHz = hz;
        }
        EnsureCoverage();
        _engine?.AddChannel(hz);
        if (_engine != null && _settings.Channels.Count == 1)
        {
            _engine.MonitorFrequencyHz = hz;
        }
        UpdateMarkers();
        _statusText.Text = $"Decoding pages on {hz / 1e6:0.0000} MHz ({_settings.Channels.Count} channels)";
    }

    private void RemoveChannel(double hz)
    {
        _settings.Channels.RemoveAll(c => Math.Abs(c - hz) < 1000);
        _engine?.RemoveChannel(hz);
        if (Math.Abs(_settings.MonitorHz - hz) < 1000 && _settings.Channels.Count > 0)
        {
            _settings.MonitorHz = _settings.Channels[0];
            if (_engine != null)
            {
                _engine.MonitorFrequencyHz = _settings.MonitorHz;
            }
        }
        UpdateMarkers();
    }

    private void SetBandwidth(double hz)
    {
        _settings.BandwidthHz = hz;
        foreach (WaterfallControl v in Views)
        {
            v.BandwidthHz = hz;
            v.Invalidate();
        }
        if (_engine != null)
        {
            // Rebuild the channels with the new filter.
            _engine.BandwidthHz = hz;
            foreach (double c in _settings.Channels)
            {
                _engine.RemoveChannel(c);
                _engine.AddChannel(c);
            }
        }
        _statusText.Text = $"Channel bandwidth {hz / 1000:0.#} kHz";
    }

    private void AskForChannel()
    {
        using var form = new Form { Text = "Add a channel", Width = 320, Height = 150, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false };
        var label = new Label { Text = "Frequency in MHz (for example 929.6625):", AutoSize = true, Left = 12, Top = 14 };
        var box = new TextBox { Left = 12, Top = 38, Width = 280 };
        var ok = new Button { Text = "Add", DialogResult = DialogResult.OK, Left = 136, Top = 72, Width = 75 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 217, Top = 72, Width = 75 };
        form.Controls.AddRange(new Control[] { label, box, ok, cancel });
        form.AcceptButton = ok;
        form.CancelButton = cancel;
        _theme.Apply(form);
        if (form.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }
        string text = box.Text.Trim().Replace(',', '.');
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double mhz) || mhz < 24 || mhz > 1766)
        {
            MessageBox.Show(this, "That is not a frequency an RTL-SDR can receive (24-1766 MHz).", Text);
            return;
        }
        AddChannel(Math.Round(mhz * 1e6 / 6250) * 6250);
    }

    // Keeps every channel inside the dongle's band, away from the centre spike the RTL-SDR has at 0 Hz.
    // Tick saved frequencies to decode them all at once (one dongle, about 2 MHz wide).
    private void PickChannels()
    {
        using var form = new ChannelsForm(_settings.SavedFrequencies, _settings.Channels, _settings.SdrSampleRate * 0.84, _theme);
        DialogResult answer = form.ShowDialog(this);
        if (form.Renamed.Count > 0)
        {
            foreach (var (hz, name) in form.Renamed)
            {
                SetSavedName(hz, name);
            }
            _settings.Save();
            RefreshSavedFrequencies();
            RefreshFreqCells();
        }
        if (answer != DialogResult.OK)
        {
            return;
        }
        foreach (SavedFrequency f in form.Added)
        {
            _settings.SavedFrequencies.RemoveAll(x => Math.Abs(x.Hz - f.Hz) < 1);
            _settings.SavedFrequencies.Add(f);
        }
        if (form.Added.Count > 0)
        {
            RefreshSavedFrequencies();
        }
        List<double> wanted = form.Selected;
        foreach (double hz in _settings.Channels.ToList())
        {
            if (!wanted.Any(w => Math.Abs(w - hz) < 1000))
            {
                RemoveChannel(hz);
            }
        }
        foreach (double hz in wanted)
        {
            if (!_settings.Channels.Any(c => Math.Abs(c - hz) < 1000))
            {
                _settings.Channels.Add(hz);
                _engine?.AddChannel(hz);
            }
        }
        _settings.Channels.Sort();
        if (_settings.Channels.Count > 0 && !_settings.Channels.Any(c => Math.Abs(c - _settings.MonitorHz) < 1000))
        {
            _settings.MonitorHz = _settings.Channels[0];
            if (_engine != null)
            {
                _engine.MonitorFrequencyHz = _settings.MonitorHz;
            }
        }
        EnsureCoverage();
        UpdateMarkers();
        _statusText.Text = _settings.Channels.Count == 0 ? "No channels ticked." : $"Decoding {_settings.Channels.Count} channel(s): " + string.Join(", ", _settings.Channels.Select(c => ChannelName(c)));
    }

    private void EnsureCoverage()
    {
        if (_settings.Channels.Count == 0)
        {
            return;
        }
        double half = _settings.SdrSampleRate * 0.42;
        double lo = _settings.Channels.Min();
        double hi = _settings.Channels.Max();
        bool covered = _settings.Channels.All(c => Math.Abs(c - _settings.CenterHz) < half && Math.Abs(c - _settings.CenterHz) > 30_000);
        if (covered)
        {
            return;
        }
        if (hi - lo > 2 * half)
        {
            _statusText.Text = $"Channels span {(hi - lo) / 1e6:0.00} MHz, more than one dongle covers ({2 * half / 1e6:0.0} MHz). The outer ones will not decode.";
        }
        double centre = (lo + hi) / 2;
        // Step off any channel that would sit on the centre spike.
        for (int i = 0; i < 20 && _settings.Channels.Any(c => Math.Abs(c - centre) <= 30_000); i++)
        {
            centre += (i % 2 == 0 ? 1 : -1) * 40_000 * (i / 2 + 1);
        }
        SetCentre(centre);
    }

    private void SetCentre(double hz)
    {
        _settings.CenterHz = hz;
        foreach (WaterfallControl v in Views)
        {
            v.CenterHz = hz;
            v.Clear();
        }
        if (_engine != null)
        {
            _engine.CenterHz = hz;
        }
        try
        {
            _sdr?.SetFrequency(hz);
        }
        catch (Exception ex)
        {
            _statusText.Text = ex.Message;
        }
    }

    private void UpdateMarkers()
    {
        var synced = new HashSet<double>();
        if (_engine != null)
        {
            foreach (RadioEngine.Channel c in _engine.Channels)
            {
                if (c.Synced)
                {
                    synced.Add(c.FrequencyHz);
                }
            }
        }
        double tuned = _settings.Channels.Any(c => Math.Abs(c - _settings.MonitorHz) < 1000) ? _settings.MonitorHz : double.NaN;
        var markers = _settings.Channels
            .Select(c => new WaterfallControl.Marker(c, synced.Contains(c), Math.Abs(c - _settings.MonitorHz) < 1000))
            .ToList();
        foreach (WaterfallControl v in Views)
        {
            v.TunedHz = tuned;
            v.Markers = markers;
            v.Invalidate();
        }
        if (!double.IsNaN(tuned) && !_freqDisplay.Focused)
        {
            _freqDisplay.Hz = tuned;
        }
        _radioInfo.Text = _settings.Channels.Count == 0
            ? "Click the waterfall on a FLEX or POCSAG signal to tune and decode it"
            : $"{_settings.Channels.Count} channel{(_settings.Channels.Count == 1 ? "" : "s")} decoding. Dongle centre {_settings.CenterHz / 1e6:0.000} MHz.";
    }

    private bool StartSdr()
    {
        RefreshSdrDevices();
        if (_sdrNames.Count == 0)
        {
            MessageBox.Show(this,
                "No RTL-SDR dongle was found.\n\nPlug it in and close SDR# (only one program can use a dongle at a time). " +
                "If SDR# can use it, PagerView can too: it uses the same USB driver.",
                Text);
            return false;
        }
        int index = Math.Clamp(_settings.SdrIndex, 0, _sdrNames.Count - 1);
        var sdr = new RtlSdr();
        try
        {
            sdr.Open(index, (uint)_settings.SdrSampleRate);
            sdr.SetPpm(_settings.Ppm);
            _gains = sdr.Gains;
            if (_gains.Length > 0)
            {
                _gainBar.Maximum = _gains.Length - 1;
                if (_settings.GainTenths >= 0)
                {
                    int nearest = Array.IndexOf(_gains, _gains.OrderBy(g => Math.Abs(g - _settings.GainTenths)).First());
                    _gainBar.Value = Math.Max(0, nearest);
                }
            }
            sdr.SetGain(_settings.GainTenths);
            if (_settings.BiasTee && !sdr.SetBiasTee(true))
            {
                _statusText.Text = "This dongle did not accept the Bias-T setting.";
            }
            EnsureCoverage();
            sdr.SetFrequency(_settings.CenterHz);
        }
        catch (Exception ex)
        {
            sdr.Dispose();
            MessageBox.Show(this, ex.Message, Text);
            return false;
        }

        var engine = new RadioEngine(_settings.SdrSampleRate) { CenterHz = _settings.CenterHz, BandwidthHz = _settings.BandwidthHz };
        foreach (double hz in _settings.Channels)
        {
            engine.AddChannel(hz);
        }
        if (!_settings.Channels.Any(c => Math.Abs(c - _settings.MonitorHz) < 1000) && _settings.Channels.Count > 0)
        {
            _settings.MonitorHz = _settings.Channels[0];
        }
        engine.MonitorFrequencyHz = _settings.MonitorHz;
        engine.MessageDecoded += m => _incoming.Enqueue(m);
        engine.SpectrumRow += row =>
        {
            if (_spectrumRows.Count < 50)
            {
                _spectrumRows.Enqueue(row);
            }
        };
        engine.MonitorAudio += audio =>
        {
            _scope.Push(audio);
            _recorder.Write(audio);
        };
        if (engine.Channels.Count > 0)
        {
            _rate = (int)Math.Round(new IqChannel(_settings.SdrSampleRate, 0, _settings.BandwidthHz).OutputRate);
        }
        _scope.SampleRate = _rate;
        _scope.Clear();
        foreach (WaterfallControl v in Views)
        {
            v.SampleRate = _settings.SdrSampleRate;
            v.CenterHz = _settings.CenterHz;
            v.Clear();
        }

        sdr.DataAvailable += engine.Enqueue;
        sdr.Stopped += reason =>
        {
            if (reason.Length > 0 && IsHandleCreated && !IsDisposed)
            {
                BeginInvoke(() => OnAudioStopped(reason));
            }
        };
        _engine = engine;
        _sdr = sdr;
        sdr.Start();
        _statusText.Text = $"Listening on {_sdrNames[index]}, {_settings.Channels.Count} channel(s)";
        UpdateMarkers();
        return true;
    }

    private void StopSdr()
    {
        RtlSdr? sdr = _sdr;
        RadioEngine? engine = _engine;
        _sdr = null;
        _engine = null;
        sdr?.Dispose();
        if (engine != null)
        {
            engine.Dispose();
            engine.Flush();
        }
        while (_spectrumRows.TryDequeue(out _))
        {
        }
        UpdateMarkers();
    }

    // Called from the 100 ms UI timer.
    private void RadioTick()
    {
        bool any = false;
        while (_spectrumRows.TryDequeue(out float[]? row))
        {
            _waterfall.AddRow(row);
            _spectrumView.AddRow(row);
            _lastRow = row;
            any = true;
        }
        RadioEngine? engine = _engine;
        if (engine == null)
        {
            return;
        }
        if (any)
        {
            UpdateMarkers();
        }
        // ADC bar: RMS level of the raw samples; red with "overload" when samples hit the ends of the range.
        _adc.Value = (float)Math.Min(1, engine.AdcRms * 2.5);
        bool overload = engine.AdcClipped > 0.0005;
        _adc.Caption = overload ? "ADC overload" : $"ADC {engine.AdcPeak * 100:0}%";
        _adc.Alert = overload;

        // Signal bar: the monitored channel's signal-to-noise ratio, 0-40 dB across the bar. Uses the strongest
        // ~5 ms of each reading (pages are bursts) and holds the peak for about a second, then falls back.
        RadioEngine.Channel? monitored = engine.Channels.FirstOrDefault(c => Math.Abs(c.FrequencyHz - _settings.MonitorHz) < 1000);
        if (monitored != null && _lastRow != null)
        {
            double noise = SignalMeter.NoiseInChannelDb(_lastRow, engine.SampleRate, monitored.NoiseBandwidthHz, engine.SpectrumBlocksPerRow);
            double snr = SignalMeter.SnrDb(monitored.PeakPowerDb, noise);
            DateTime now = DateTime.Now;
            if (snr >= _snrHold || (now - _snrHoldAt).TotalSeconds > 1.0)
            {
                _snrHold = (now - _snrHoldAt).TotalSeconds > 1.0 && snr < _snrHold ? Math.Max(snr, _snrHold - 3) : snr;
                _snrHoldAt = snr >= _snrHold ? now : _snrHoldAt;
            }
            _level.Value = (float)(_snrHold / 40);
            _level.Caption = $"{_snrHold:0} dB  {monitored.FrequencyHz / 1e6:0.0000}";
        }
        else
        {
            _level.Value = 0;
            _level.Caption = "no channel";
        }
        if (engine.Dropped > 0)
        {
            _statusText.Text = $"Warning: the computer fell behind and {engine.Dropped} blocks of radio data were skipped. Fewer channels will help.";
        }
    }

    private bool RadioSynced => _engine?.Channels.Any(c => c.Synced) ?? false;

    // What the first channel with sync is receiving, e.g. "FLEX" or "POCSAG 1200" (PagerView-POCSAG).
    private string RadioSyncName => _engine?.Channels.FirstOrDefault(c => c.Synced)?.Hub.SyncName ?? "FLEX";
}
