using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using PagerScope.Core;

namespace PagerScope.App;

public sealed partial class MainForm : Form
{
    private const int MaxRows = 20000;

    private readonly AppSettings _settings = AppSettings.Load();
    private readonly AudioInput _audio = new();
    private readonly AudioRecorder _recorder = new();
    private readonly ToolStripMenuItem _recordItem = new("Record what PagerView hears");
    private int _rate = 48000;
    private readonly MessageLog _log = new();
    private readonly ConcurrentQueue<PagerMessage> _incoming = new();
    private readonly List<Entry> _all = new();
    private FilterSet _filters = new();
    private int _ignoredCount;
    private bool _filtersDirty;
    private readonly List<(long Capcode, string Text, DateTime Time)> _recent = new();
    private TimeSpan SamePageWindow => TimeSpan.FromMinutes(Math.Clamp(_settings.SamePageMinutes, 1, 60));
    private readonly object _hubLock = new();
    private DecoderHub? _hub;
    private bool _running;
    private int _shownCount;
    private int _favoriteCount;
    private int _duplicateCount;
    private int _unreadableCount;
    private Theme _theme = Theme.Dark;

    private readonly List<string> _deviceNames = new();
    private int _deviceIndex = -1;
    private readonly ToolStripMenuItem _inputMenu = new("&Input");
    private readonly ToolStripMenuItem _rateMenu = new("Sample rate");
    private readonly ToolStripMenuItem _startItem = new("Start listening");
    private readonly Button _startButton = new() { Text = "Start", Width = 80, Height = 26 };
    private readonly LevelMeter _level = new() { Width = 420, Height = 22, Margin = new Padding(3, 5, 3, 3) };
    private readonly Label _syncLabel = new() { AutoSize = true, Text = "Stopped", Padding = new Padding(6, 4, 6, 4), Margin = new Padding(6, 4, 3, 3), Tag = "pane-title" };
    private readonly CheckBox _hideTone = new() { Text = "Hide tone-only pages" };
    private readonly CheckBox _hideNumeric = new() { Text = "Hide numeric pages" };
    private readonly CheckBox _groupSame = new() { Text = "Group the same page sent to many pagers" };
    private readonly CheckBox _hideUnreadable = new() { Text = "Hide unreadable pages (encrypted or data)" };
    private readonly CheckBox _hideErrors = new() { Text = "Hide damaged pages" };
    private readonly CheckBox _hideTests = new() { Text = "Hide test and keep-alive pages" };
    private readonly CheckBox _showHidden = new() { Text = "Show hidden pages too (greyed, with the reason)" };
    private readonly Housekeeping _housekeeping = new();
    private int _testCount;
    private readonly CheckBox _dropDuplicates = new() { Text = "Drop repeats of a page to the same pager" };
    private readonly CheckBox _autoScroll = new() { Text = "Auto-scroll to new pages" };
    private readonly CheckBox _newestFirst = new() { Text = "Newest pages at the top" };
    private readonly CheckBox _logToFile = new() { Text = "Save to log" };
    private readonly CheckBox _darkTheme = new() { Text = "Dark theme" };
    private readonly CheckBox _showCapcode = new() { Text = "Show capcode column" };
    private readonly CheckBox _showType = new() { Text = "Show type column" };
    private readonly CheckBox _showLabel = new() { Text = "Show label column" };
    private readonly CheckBox _showScope = new() { Text = "Signal monitor" };
    private readonly SignalScope _scope = new() { Dock = DockStyle.Top, Height = 120 };
    private readonly SplitContainer _split = new() { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 6, FixedPanel = FixedPanel.None };
    private readonly DataGridView _grid = new();
    private readonly DataGridView _favGrid = new();
    private readonly Label _favTitle = new() { Text = "  Favorites", Dock = DockStyle.Top, Height = 22, TextAlign = ContentAlignment.MiddleLeft, Tag = "pane-title" };
    private readonly Font _boldFont = new("Consolas", 9.5f, FontStyle.Bold);
    private readonly MenuStrip _menu = new();
    private readonly StatusStrip _status = new();
    private readonly ToolStripStatusLabel _statusText = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripStatusLabel _countText = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };
    private bool _splitReady;

    // Hidden: why the page would normally be hidden (null = shown). Kept only while "Show hidden pages" is on.
    private sealed record Entry(PagerMessage Message, FilterRule? Favorite, string? Hidden = null)
    {
        // A matched rule puts the page in the favorites pane, except PDW "monitor only" rules (upper list, with label).
        public bool InFavPane => Favorite != null && !Favorite.MonitorOnly;

        // Other capcodes that got this same page within a couple of minutes (shown as "+N" on one row).
        public List<string> Others { get; } = new();

        public string CapcodeCell => Others.Count == 0 ? Message.CapcodeText : $"{Message.CapcodeText} +{Others.Count}";
    }

    private const string PdwFiltersPath = @"C:\pdw3.12-full\filters.ini";
    private const int ColTime = 0, ColFreq = 1, ColCapcode = 2, ColType = 3, ColLabel = 4, ColMessage = 5;

    public MainForm()
    {
        Text = "PagerView " + Branding.Version + " - FLEX and POCSAG pager decoder";
        Icon = Branding.AppIcon;
        Width = 1200;
        Height = 860;
        StartPosition = FormStartPosition.CenterScreen;
        RestoreWindow();
        Font = new Font("Segoe UI", 9f);

        LoadSettingsIntoControls();
        RefreshSdrDevices();
        BuildLayout();
        RefreshDevices();
        ApplyTheme();
        ApplyColumns();
        Shown += (_, _) =>
        {
            RestoreSplit();
            LoadFilters();
            AskUsageCount();
            Updater.CleanUpAfterUpdate();
            if (Program.JustUpdated)
            {
                _statusText.Text = $"Updated to PagerView {Branding.Version}";
            }
            if (_settings.AutoStart && !_running)
            {
                var go = new System.Windows.Forms.Timer { Interval = 500 };
                go.Tick += (_, _) => { go.Stop(); go.Dispose(); if (!_running) { ToggleRunning(); } };
                go.Start();
            }
            if (_settings.CheckUpdatesAtStart)
            {
                var t = new System.Windows.Forms.Timer { Interval = 4000 };
                t.Tick += (_, _) => { t.Stop(); t.Dispose(); CheckForUpdates(false); };
                t.Start();
            }
        };

        _startButton.Click += (_, _) => ToggleRunning();
        _hideTone.CheckedChanged += (_, _) => RebuildGrid();
        _hideNumeric.CheckedChanged += (_, _) => RebuildGrid();
        _hideErrors.CheckedChanged += (_, _) => RebuildGrid();
        _darkTheme.CheckedChanged += (_, _) =>
        {
            ApplyTheme();
            RebuildGrid();
        };
        _showCapcode.CheckedChanged += (_, _) => ApplyColumns();
        _showType.CheckedChanged += (_, _) => ApplyColumns();
        _showLabel.CheckedChanged += (_, _) => ApplyColumns();
        _showFrequency.CheckedChanged += (_, _) => ApplyColumns();
        _showFreqName.CheckedChanged += (_, _) => { if (_showFreqName.Checked && !_showFrequency.Checked) { _showFrequency.Checked = true; } RefreshFreqCells(); };
        _newestFirst.CheckedChanged += (_, _) => RebuildGrid();
        _showHidden.CheckedChanged += (_, _) => RebuildGrid();
        _showScope.CheckedChanged += (_, _) => _scope.Visible = _showScope.Checked;
        _split.SplitterMoved += (_, _) =>
        {
            if (_splitReady && _split.Height > 0)
            {
                _settings.SplitRatio = (double)_split.SplitterDistance / _split.Height;
            }
        };
        _timer.Tick += (_, _) => OnTimer();
        _audio.SamplesAvailable += OnSamples;
        _audio.Stopped += reason =>
        {
            if (IsHandleCreated && !IsDisposed)
            {
                BeginInvoke(() => OnAudioStopped(reason));
            }
        };
        FormClosing += (_, _) => OnClosing();
        _timer.Start();
    }

    private void BuildLayout()
    {
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 4, 6, 4), WrapContents = false };
        top.Controls.Add(_startButton);
        top.Controls.Add(BuildFrequencyStrip());
        top.Controls.Add(Caption("Signal"));
        top.Controls.Add(_level);
        top.Controls.Add(_syncLabel);

        SetUpGrid(_grid);
        SetUpGrid(_favGrid);
        RestoreColumnWidths(_grid, "main");
        RestoreColumnWidths(_favGrid, "fav");
        _split.Panel1.Controls.Add(_grid);
        _split.Panel2.Controls.Add(_favGrid);
        _split.Panel2.Controls.Add(_favTitle);

        _status.Items.Add(_statusText);
        _status.Items.Add(_radioInfo);
        _status.Items.Add(_countText);

        _scope.Visible = _showScope.Checked;
        _scope.Height = 90;
        BuildRadioPanel();

        BuildMenu();
        Controls.Add(_split);
        Controls.Add(_scope);
        Controls.Add(_radioSplitter);
        Controls.Add(_radioPanel);
        Controls.Add(top);
        Controls.Add(_menu);
        Controls.Add(_status);
        MainMenuStrip = _menu;
    }

    // Column widths are kept in the settings per list ("main" / "fav") and column name.
    private void RestoreColumnWidths(DataGridView grid, string key)
    {
        foreach (DataGridViewColumn c in grid.Columns)
        {
            if (c.AutoSizeMode != DataGridViewAutoSizeColumnMode.Fill && _settings.ColumnWidths.TryGetValue(key + ":" + c.HeaderText, out int w) && w >= 20)
            {
                c.Width = w;
            }
        }
        grid.ColumnWidthChanged += (_, e) =>
        {
            if (e.Column.AutoSizeMode != DataGridViewAutoSizeColumnMode.Fill)
            {
                _settings.ColumnWidths[key + ":" + e.Column.HeaderText] = e.Column.Width;
            }
        };
    }

    private void RestoreWindow()
    {
        int[] w = _settings.Window;
        Rectangle b = w.Length == 4 ? new Rectangle(w[0], w[1], w[2], w[3]) : Rectangle.Empty;
        if (b.Width >= 400 && b.Height >= 300 && Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(b)))
        {
            StartPosition = FormStartPosition.Manual;
            Bounds = b;
        }
        if (_settings.WindowMaximized)
        {
            WindowState = FormWindowState.Maximized;
        }
    }

    private void SetUpGrid(DataGridView grid)
    {
        grid.Dock = DockStyle.Fill;
        grid.ReadOnly = true;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.RowHeadersVisible = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None;
        grid.DefaultCellStyle.Font = new Font("Consolas", 9.5f);
        grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
        grid.Columns.Add(Column("Date / time", 160));
        grid.Columns.Add(Column("MHz", 85));
        grid.Columns.Add(Column("Capcode", 100));
        grid.Columns.Add(Column("Type", 70));
        grid.Columns.Add(Column("Label", 160));
        var messageColumn = Column("Message", 400);
        messageColumn.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        messageColumn.MinimumWidth = 250;
        grid.Columns.Add(messageColumn);
        grid.ContextMenuStrip = BuildContextMenu(grid);
        grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) ShowWholePage(grid); };
        grid.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = true; ShowWholePage(grid); } };
    }

    private void ShowWholePage(DataGridView grid)
    {
        if (SelectedMessage(grid) is PagerMessage m)
        {
            string? label = grid.SelectedRows[0].Cells[ColLabel].Value as string;
            Entry? entry = _all.FirstOrDefault(x => ReferenceEquals(x.Message, m));
            using var view = new MessageViewForm(m, label, _theme, entry?.Others);
            view.ShowDialog(this);
        }
    }

    private void ApplyColumns()
    {
        foreach (DataGridView grid in new[] { _grid, _favGrid })
        {
            grid.Columns[ColFreq].Visible = _showFrequency.Checked;
            grid.Columns[ColFreq].HeaderText = _showFreqName.Checked ? "Frequency" : "MHz";
            grid.Columns[ColCapcode].Visible = _showCapcode.Checked;
            grid.Columns[ColType].Visible = _showType.Checked;
            grid.Columns[ColLabel].Visible = _showLabel.Checked;
        }
    }

    private void ApplyTheme()
    {
        _theme = _darkTheme.Checked ? Theme.Dark : Theme.Light;
        _theme.Apply(this);
        _scope.Theme = _theme;
        _waterfall.Theme = _theme;
        _spectrumView.Theme = _theme;
        _freqDisplay.Theme = _theme;
        UpdateSyncLabel();
    }

    private void RestoreSplit()
    {
        int h = _split.Height;
        if (h > 140)
        {
            // Set here, once the window has its real size: WinForms rejects minimum sizes that do not fit.
            _split.Panel1MinSize = 50;
            _split.Panel2MinSize = 50;
            double ratio = Math.Clamp(_settings.SplitRatio, 0.15, 0.9);
            int distance = (int)(h * ratio);
            _split.SplitterDistance = Math.Clamp(distance, _split.Panel1MinSize, Math.Max(_split.Panel1MinSize, h - _split.Panel2MinSize - _split.SplitterWidth));
        }
        _splitReady = true;
    }

    private void BuildMenu()
    {
        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.Add("Decode a recording...", null, async (_, _) => await DecodeFileAsync());
        _recordItem.Click += (_, _) => ToggleRecording();
        file.DropDownItems.Add(_recordItem);
        var diag = new ToolStripMenuItem("Write a troubleshooting log") { CheckOnClick = true };
        diag.CheckedChanged += (_, _) =>
        {
            _diagPath = diag.Checked ? Path.Combine(_log.Folder, $"troubleshooting-{DateTime.Now:yyyy-MM-dd-HHmmss}.txt") : null;
            _statusText.Text = diag.Checked ? "Writing every decoded page, shown or not, to " + _diagPath : "Troubleshooting log stopped";
        };
        file.DropDownItems.Add(diag);
        file.DropDownItems.Add(new ToolStripMenuItem("Screenshot to desktop", null, (_, _) => TakeScreenshot(), Keys.F12));
        file.DropDownItems.Add("Open log folder", null, (_, _) => OpenLogFolder());
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add("Exit", null, (_, _) => Close());

        _startItem.ShortcutKeys = Keys.F5;
        _startItem.Click += (_, _) => ToggleRunning();

        var view = new ToolStripMenuItem("&View");
        view.DropDownItems.Add(MenuToggle(_darkTheme));
        view.DropDownItems.Add(MenuToggle(_showRadio));
        view.DropDownItems.Add(MenuToggle(_showScope));
        view.DropDownItems.Add("Reset waterfall view", null, (_, _) => ResetRadioView());
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(MenuToggle(_hideErrors));
        view.DropDownItems.Add(MenuToggle(_hideUnreadable));
        view.DropDownItems.Add(MenuToggle(_hideTests));
        view.DropDownItems.Add(MenuToggle(_showHidden));
        view.DropDownItems.Add(MenuToggle(_hideNumeric));
        view.DropDownItems.Add(MenuToggle(_groupSame));
        view.DropDownItems.Add(MenuToggle(_hideTone));
        view.DropDownItems.Add(MenuToggle(_dropDuplicates));
        var window = new ToolStripMenuItem("Same page if repeated within");
        foreach (int min in new[] { 2, 5, 10, 15, 30 })
        {
            var item = new ToolStripMenuItem($"{min} minutes") { Tag = min };
            item.Click += (_, _) => { _settings.SamePageMinutes = min; _settings.Save(); };
            window.DropDownItems.Add(item);
        }
        window.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripMenuItem i in window.DropDownItems.OfType<ToolStripMenuItem>())
            {
                i.Checked = (int)i.Tag! == _settings.SamePageMinutes;
            }
        };
        view.DropDownItems.Add(window);
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(MenuToggle(_showFrequency));
        view.DropDownItems.Add(MenuToggle(_showFreqName));
        view.DropDownItems.Add(MenuToggle(_showCapcode));
        view.DropDownItems.Add(MenuToggle(_showType));
        view.DropDownItems.Add(MenuToggle(_showLabel));
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(MenuToggle(_newestFirst));
        view.DropDownItems.Add(MenuToggle(_autoScroll));
        view.DropDownItems.Add(MenuToggle(_logToFile));
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(new ToolStripMenuItem("Clear the messages list (top)", null, (_, _) => ClearList(favorites: false), Keys.Control | Keys.Delete));
        view.DropDownItems.Add("Clear the favorites list (bottom)", null, (_, _) => ClearList(favorites: true));
        view.DropDownItems.Add(new ToolStripMenuItem("Clear both lists", null, (_, _) => ClearMessages(), Keys.Control | Keys.Shift | Keys.Delete));

        var filters = new ToolStripMenuItem("F&avorites");
        filters.DropDownItems.Add("Edit favorites and ignore rules...", null, (_, _) => EditFilters(null));
        filters.DropDownItems.Add("Import PDW filters.ini...", null, (_, _) => ImportFilters(null));
        filters.DropDownItems.Add("Start a new empty rule list...", null, (_, _) => StartFreshFilters());
        filters.DropDownItems.Add(new ToolStripSeparator());
        var beep = new ToolStripMenuItem("Beep on a favorite") { CheckOnClick = true, Checked = _settings.BeepOnFavorite };
        beep.CheckedChanged += (_, _) => _settings.BeepOnFavorite = beep.Checked;
        filters.DropDownItems.Add(beep);
        var useIgnore = new ToolStripMenuItem("Use ignore rules") { CheckOnClick = true, Checked = _settings.UseIgnoreRules };
        useIgnore.CheckedChanged += (_, _) => _settings.UseIgnoreRules = useIgnore.Checked;
        filters.DropDownOpening += (_, _) => useIgnore.Checked = _settings.UseIgnoreRules;
        filters.DropDownItems.Add(useIgnore);
        filters.DropDownItems.Add("Clear the favorites list", null, (_, _) =>
        {
            _all.RemoveAll(e => e.InFavPane);
            RebuildGrid();
        });

        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add("Getting started...", null, (_, _) => MessageBox.Show(this, SetupHelp, "Getting started with PagerView"));
        var usage = new ToolStripMenuItem("Developer Logging")
        {
            CheckOnClick = true,
            Checked = _settings.UsageCountAllowed,
            Visible = PagerView.Usage.UsageCounter.Configured,
            AutoToolTip = false,
            ToolTipText = "Helps the developer see how many people use PagerView.\n" +
                          "Each time PagerView starts it sends one anonymous count: \"PagerView " + Branding.Version + " started\".\n" +
                          "No names, frequencies, settings, filters or pages are ever sent.\n" +
                          "Untick to turn it off.",
        };
        help.DropDown.ShowItemToolTips = true;
        usage.CheckedChanged += (_, _) => { _settings.UsageCountAllowed = usage.Checked; _settings.UsageCountAsked = true; };
        help.DropDownOpening += (_, _) => usage.Checked = _settings.UsageCountAllowed;
        help.DropDownItems.Add(usage);
        help.DropDownItems.Add(new ToolStripSeparator());
        help.DropDownItems.Add("Check for updates...", null, (_, _) => CheckForUpdates(true));
        var autoUpdate = new ToolStripMenuItem("Check for updates when PagerView starts")
        {
            CheckOnClick = true,
            Checked = _settings.CheckUpdatesAtStart,
            AutoToolTip = false,
            ToolTipText = "Asks GitHub whether a newer PagerView has been released. Nothing about you is sent.\n" +
                          "If there is one, you choose: Update now, Skip this version, or Later.",
        };
        autoUpdate.CheckedChanged += (_, _) => _settings.CheckUpdatesAtStart = autoUpdate.Checked;
        help.DropDownItems.Add(autoUpdate);

        _menu.Items.Add(file);
        _menu.Items.Add(_inputMenu);
        _menu.Items.Add(BuildRadioMenu());
        _menu.Items.Add(view);
        _menu.Items.Add(filters);
        _menu.Items.Add(help);
        StickyMenus.Attach(_menu);
    }

    // The Input menu lists the recording devices as a pick-one list, then the sample rate and Start.
    private void BuildInputMenu()
    {
        _inputMenu.DropDownItems.Clear();
        _inputMenu.DropDownItems.Add(_startItem);
        _inputMenu.DropDownItems.Add(new ToolStripSeparator());
        _inputMenu.DropDownItems.Add(new ToolStripMenuItem("Radio (RTL-SDR dongle)") { Enabled = false, Font = new Font(Font, FontStyle.Bold) });
        if (_sdrNames.Count == 0)
        {
            _inputMenu.DropDownItems.Add(new ToolStripMenuItem("   (no RTL-SDR found: plug it in, close SDR#, then Refresh)") { Enabled = false });
        }
        for (int i = 0; i < _sdrNames.Count; i++)
        {
            int index = i;
            var item = new ToolStripMenuItem("   " + _sdrNames[i]) { Checked = UsingSdr && i == _settings.SdrIndex, Enabled = !_running };
            item.Click += (_, _) =>
            {
                _settings.Source = "sdr";
                _settings.SdrIndex = index;
                UpdateRadioVisibility();
                BuildInputMenu();
                _statusText.Text = "Input: " + _sdrNames[index];
            };
            _inputMenu.DropDownItems.Add(item);
        }
        _inputMenu.DropDownItems.Add(new ToolStripMenuItem("   Add a channel by frequency...", null, (_, _) => AskForChannel()) { Enabled = UsingSdr });
        var bandwidth = new ToolStripMenuItem("   Bandwidth");
        foreach (double bw in new[] { 12_500.0, 16_000, 20_000, 25_000, 30_000 })
        {
            double value = bw;
            bandwidth.DropDownItems.Add(new ToolStripMenuItem($"{bw / 1000:0.#} kHz", null, (_, _) =>
            {
                SetBandwidth(value);
                BuildInputMenu();
            }) { Checked = Math.Abs(_settings.BandwidthHz - bw) < 1 });
        }
        _inputMenu.DropDownItems.Add(bandwidth);
        _inputMenu.DropDownItems.Add(new ToolStripSeparator());
        _inputMenu.DropDownItems.Add(new ToolStripMenuItem("Sound card (audio from SDR# or a scanner)") { Enabled = false, Font = new Font(Font, FontStyle.Bold) });
        if (_deviceNames.Count == 0)
        {
            _inputMenu.DropDownItems.Add(new ToolStripMenuItem("   (no recording devices found)") { Enabled = false });
        }
        for (int i = 0; i < _deviceNames.Count; i++)
        {
            int index = i;
            var item = new ToolStripMenuItem("   " + _deviceNames[i]) { Checked = !UsingSdr && i == _deviceIndex, Enabled = !_running };
            item.Click += (_, _) =>
            {
                _settings.Source = "audio";
                _deviceIndex = index;
                _settings.DeviceName = _deviceNames[index];
                UpdateRadioVisibility();
                BuildInputMenu();
                _statusText.Text = "Input: " + _deviceNames[index];
            };
            _inputMenu.DropDownItems.Add(item);
        }
        _inputMenu.DropDownItems.Add(new ToolStripSeparator());
        _rateMenu.Text = "   Sound card sample rate";
        _rateMenu.DropDownItems.Clear();
        foreach (int rate in new[] { 22050, 44100, 48000 })
        {
            int r = rate;
            var item = new ToolStripMenuItem(r + " Hz") { Checked = _settings.SampleRate == r, Enabled = !_running };
            item.Click += (_, _) =>
            {
                _settings.SampleRate = r;
                BuildInputMenu();
            };
            _rateMenu.DropDownItems.Add(item);
        }
        _inputMenu.DropDownItems.Add(_rateMenu);
        _inputMenu.DropDownItems.Add(new ToolStripSeparator());
        _inputMenu.DropDownItems.Add(new ToolStripMenuItem("Refresh the device list", null, (_, _) =>
        {
            RefreshSdrDevices();
            RefreshDevices();
        }) { Enabled = !_running });
        _theme.ApplyItems(_inputMenu.DropDownItems);
    }

    private const string SetupHelp =
        "WITH AN RTL-SDR DONGLE (no SDR# or audio cable needed)\n" +
        "1. Close SDR# (only one program can use a dongle at a time). The USB driver SDR# uses (Zadig / WinUSB) is all PagerView needs.\n" +
        "2. Input menu > pick the dongle, then Start (or F5).\n" +
        "3. Click a FLEX or POCSAG signal on the waterfall to tune it (or drag the red tuning line). It turns green when FLEX or POCSAG is received.\n" +
        "   Right-click the waterfall to decode extra channels at the same time. Mouse wheel zooms, dragging pans.\n" +
        "4. Gain: start with Auto. If the ADC bar says overload, lower the gain. Bias-T powers an LNA or active antenna.\n" +
        "5. Floor and Range set the waterfall colours. The Signal bar shows the tuned channel's signal-to-noise ratio.\n\n" +
        "WITH SDR# AUDIO (sound card input)\n" +
        "1. Send SDR# audio to a virtual cable (for example VB-Audio). NFM, bandwidth 16-25 kHz, squelch off, UNTICK \"Filter Audio\".\n" +
        "2. Input menu > the cable (\"CABLE Output\"), then Start. Aim for 50-80% on the Signal bar; no Clipping on the monitor.\n\n" +
        "If pages are being missed: File > Record what PagerView hears, let it run through some traffic, and send the file.";

    private void LoadFilters()
    {
        try
        {
            if (File.Exists(_settings.FiltersPath))
            {
                _filters = FilterSet.Load(_settings.FiltersPath);
            }
            else if (!_settings.FiltersImportOffered && File.Exists(PdwFiltersPath))
            {
                _settings.FiltersImportOffered = true;
                var answer = MessageBox.Show(this,
                    "Found PDW filters at " + PdwFiltersPath + ".\n\nCopy them into PagerView? PDW's own file is only read, never changed.",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (answer == DialogResult.Yes)
                {
                    ImportFilters(PdwFiltersPath);
                }
            }
        }
        catch (Exception ex)
        {
            _statusText.Text = "Could not read filters: " + ex.Message;
        }
    }

    // Saves the current rules as a dated backup next to filters.ini, then starts over with no rules.
    private void StartFreshFilters()
    {
        int count = _filters.Rules.Count;
        var answer = MessageBox.Show(this,
            $"Start over with an empty rule list?\n\nYour {count} current rules are saved first as a backup file in the same folder, " +
            "so nothing is lost (Favorites > Import PDW filters.ini... can bring them back). PDW's own file is not touched.",
            Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (answer != DialogResult.OK)
        {
            return;
        }
        try
        {
            if (count > 0)
            {
                string dir = Path.GetDirectoryName(_settings.FiltersPath) ?? ".";
                Directory.CreateDirectory(dir);
                string backup = Path.Combine(dir, $"filters-backup-{DateTime.Now:yyyy-MM-dd-HHmmss}.ini");
                _filters.Save(backup);
            }
            _filters = new FilterSet();
            SaveFilters();
            _settings.UseIgnoreRules = true;
            _statusText.Text = count > 0 ? $"Started a new empty rule list ({count} old rules backed up)." : "Started a new empty rule list.";
            EditFilters(null);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not start a new rule list: " + ex.Message, Text);
        }
    }

    private void ImportFilters(string? path)
    {
        if (path == null)
        {
            using var dialog = new OpenFileDialog { Filter = "PDW filters (filters.ini)|*.ini|All files (*.*)|*.*", Title = "Import PDW filters" };
            if (File.Exists(PdwFiltersPath))
            {
                dialog.InitialDirectory = Path.GetDirectoryName(PdwFiltersPath);
            }
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }
            path = dialog.FileName;
        }
        try
        {
            FilterSet imported = FilterSet.Load(path);
            if (_filters.Rules.Count > 0)
            {
                var answer = MessageBox.Show(this,
                    $"Replace your {_filters.Rules.Count} current rules with the {imported.Rules.Count} rules in this file?\n\nYes replaces them, No adds the imported rules to the current ones.",
                    Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (answer == DialogResult.Cancel)
                {
                    return;
                }
                if (answer == DialogResult.No)
                {
                    imported.Rules.InsertRange(0, _filters.Rules);
                }
            }
            _filters = imported;
            SaveFilters();
            _statusText.Text = $"Imported {imported.Rules.Count} rules: {imported.Rules.Count(r => !r.Reject)} favorites, {imported.Rules.Count(r => r.Reject)} ignore";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not import " + path + "\n" + ex.Message, Text);
        }
    }

    private void SaveFilters()
    {
        try
        {
            _filters.Save(_settings.FiltersPath);
            _filtersDirty = false;
        }
        catch (Exception ex)
        {
            _statusText.Text = "Could not save filters: " + ex.Message;
        }
    }

    private void EditFilters(FilterRule? newRule)
    {
        using var editor = new FilterEditorForm(_filters, newRule);
        _theme.Apply(editor);
        if (editor.ShowDialog(this) == DialogResult.OK)
        {
            SaveFilters();
            // Adding an ignore rule while the rules are switched off would look like it does nothing.
            if (!_settings.UseIgnoreRules && (newRule?.Reject == true || editor.AddedIgnoreRule))
            {
                _settings.UseIgnoreRules = true;
                _statusText.Text = "Ignore rules switched back on (Favorites > Use ignore rules).";
            }
        }
        else
        {
            LoadFiltersQuietly();
        }
    }

    // Cancel in the editor may have changed rule objects in place; reload the saved file to undo that.
    private void LoadFiltersQuietly()
    {
        try
        {
            _filters = File.Exists(_settings.FiltersPath) ? FilterSet.Load(_settings.FiltersPath) : new FilterSet();
        }
        catch (Exception)
        {
            // Keep the rules in memory if the file cannot be read back.
        }
    }

    // The less-used options live in the menus; each menu item mirrors an off-screen check box that holds the state.
    private static ToolStripMenuItem MenuToggle(CheckBox box)
    {
        var item = new ToolStripMenuItem(box.Text) { CheckOnClick = true, Checked = box.Checked };
        item.CheckedChanged += (_, _) => box.Checked = item.Checked;
        box.CheckedChanged += (_, _) => item.Checked = box.Checked;
        return item;
    }

    private static Label Caption(string text)
    {
        return new Label { Text = text, AutoSize = true, Padding = new Padding(0, 6, 0, 0), Margin = new Padding(10, 3, 3, 3) };
    }

    private static DataGridViewTextBoxColumn Column(string name, int width)
    {
        return new DataGridViewTextBoxColumn { HeaderText = name, Width = width, SortMode = DataGridViewColumnSortMode.NotSortable };
    }

    // Help > Developer Logging: on by default, untick to stop. A "No" given to the 0.8.3 pop-up is kept.
    private void AskUsageCount()
    {
        if (!_settings.UsageCountAsked)
        {
            _settings.UsageCountAsked = true;
            _settings.UsageCountAllowed = true;
        }
        if (PagerView.Usage.UsageCounter.Configured && _settings.UsageCountAllowed)
        {
            PagerView.Usage.UsageCounter.SendStart(Branding.Version);
        }
    }

    private bool _updateDialogOpen;

    // Help > Check for updates (manual) or the quiet check a few seconds after start.
    private async void CheckForUpdates(bool manual)
    {
        if (_updateDialogOpen)
        {
            return;
        }
        ReleaseInfo? r;
        try
        {
            r = await Updater.GetLatestAsync();
        }
        catch (Exception ex)
        {
            if (manual && MessageBox.Show(this, $"Couldn't reach GitHub to check for updates.\n\n{ex.Message}\n\nOpen the releases page instead?",
                    "PagerView", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
            {
                Updater.OpenPage("");
            }
            return;
        }
        if (r == null || !r.IsNewerThan(Branding.Version))
        {
            if (manual)
            {
                MessageBox.Show(this, $"You have the latest version (PagerView {Branding.Version}).", "PagerView");
            }
            return;
        }
        if (!manual && r.VersionText == _settings.SkippedUpdateVersion)
        {
            return;
        }

        _updateDialogOpen = true;
        string? zip;
        using (var form = new UpdateForm(r, _theme))
        {
            DialogResult res = form.ShowDialog(this);
            _updateDialogOpen = false;
            if (form.SkipThisVersion)
            {
                _settings.SkippedUpdateVersion = r.VersionText;
                _settings.Save();
                return;
            }
            zip = res == DialogResult.OK ? form.ZipPath : null;
        }
        if (zip == null)
        {
            return;
        }

        string exe;
        try
        {
            exe = Updater.Install(zip, r.VersionText);
        }
        catch (Exception ex)
        {
            if (MessageBox.Show(this, "The update couldn't be installed, so nothing was changed.\n\n" + ex.Message +
                    "\n\nOpen the release page to download it yourself?", "PagerView", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            {
                Updater.OpenPage(r.PageUrl);
            }
            return;
        }
        try
        {
            Updater.Restart(exe);
        }
        catch (Exception)
        {
            MessageBox.Show(this, $"PagerView {r.VersionText} is installed. Close PagerView and start it again to use it.", "PagerView");
            return;
        }
        Close();
    }

    private ContextMenuStrip BuildContextMenu(DataGridView grid)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("Show the whole page (double-click)", null, (_, _) => ShowWholePage(grid)) { Font = new Font(menu.Font, FontStyle.Bold) });
        menu.Items.Add("Copy message", null, (_, _) => CopySelected(grid, m => m.Text));
        menu.Items.Add("Copy capcode", null, (_, _) => CopySelected(grid, m => m.CapcodeText));
        menu.Items.Add("Copy whole row", null, (_, _) => CopySelected(grid, FormatLine));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Delete this page", null, (_, _) =>
        {
            if (SelectedMessage(grid) is PagerMessage m)
            {
                _all.RemoveAll(e => ReferenceEquals(e.Message, m));
                RebuildGrid();
            }
        });
        menu.Items.Add("Clear this list", null, (_, _) => ClearList(favorites: grid == _favGrid));
        menu.Items.Add("Clear both lists", null, (_, _) => ClearMessages());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Add this capcode to favorites...", null, (_, _) =>
        {
            if (SelectedMessage(grid) is PagerMessage m)
            {
                EditFilters(new FilterRule { Kind = FilterKind.Capcode, Capcode = m.CapcodeText });
            }
        });
        menu.Items.Add("Ignore this capcode", null, (_, _) =>
        {
            if (SelectedMessage(grid) is PagerMessage m)
            {
                EditFilters(new FilterRule { Kind = FilterKind.Capcode, Capcode = m.CapcodeText, Reject = true });
            }
        });
        menu.Items.Add("Add pages with this text to favorites...", null, (_, _) =>
        {
            if (SelectedMessage(grid) is PagerMessage m)
            {
                EditFilters(new FilterRule { Kind = FilterKind.Text, Text = m.Text.Length > 60 ? m.Text.Substring(0, 60) : m.Text });
            }
        });
        menu.Items.Add("Ignore pages with this text...", null, (_, _) =>
        {
            if (SelectedMessage(grid) is PagerMessage m)
            {
                EditFilters(new FilterRule { Kind = FilterKind.Text, Text = m.Text.Length > 60 ? m.Text.Substring(0, 60) : m.Text, Reject = true });
            }
        });
        return menu;
    }

    private void LoadSettingsIntoControls()
    {
        _hideTone.Checked = _settings.HideTone;
        _hideNumeric.Checked = _settings.HideNumeric;
        _groupSame.Checked = _settings.GroupSamePage;
        _hideUnreadable.Checked = _settings.HideUnreadable;
        _hideErrors.Checked = _settings.HideErrors;
        _hideTests.Checked = _settings.HideTests;
        _dropDuplicates.Checked = _settings.DropDuplicates;
        _autoScroll.Checked = _settings.AutoScroll;
        _newestFirst.Checked = _settings.NewestFirst;
        _logToFile.Checked = _settings.LogToFile;
        _darkTheme.Checked = _settings.DarkTheme;
        _showCapcode.Checked = _settings.ShowCapcode;
        _showType.Checked = _settings.ShowType;
        _showLabel.Checked = _settings.ShowLabel;
        _showScope.Checked = _settings.ShowScope;
        _showRadio.Checked = _settings.ShowRadio;
        _showFrequency.Checked = _settings.ShowFrequency;
        _showFreqName.Checked = _settings.ShowFrequencyName;
        _log.Folder = _settings.LogFolder;
    }

    private void SaveSettingsFromControls()
    {
        if (_deviceIndex >= 0 && _deviceIndex < _deviceNames.Count)
        {
            _settings.DeviceName = _deviceNames[_deviceIndex];
        }
        _settings.HideTone = _hideTone.Checked;
        _settings.HideNumeric = _hideNumeric.Checked;
        _settings.GroupSamePage = _groupSame.Checked;
        _settings.HideUnreadable = _hideUnreadable.Checked;
        _settings.HideErrors = _hideErrors.Checked;
        _settings.HideTests = _hideTests.Checked;
        _settings.DropDuplicates = _dropDuplicates.Checked;
        _settings.AutoScroll = _autoScroll.Checked;
        _settings.NewestFirst = _newestFirst.Checked;
        _settings.WindowMaximized = WindowState == FormWindowState.Maximized;
        Rectangle bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        _settings.Window = new[] { bounds.X, bounds.Y, bounds.Width, bounds.Height };
        _settings.LogToFile = _logToFile.Checked;
        _settings.DarkTheme = _darkTheme.Checked;
        _settings.ShowCapcode = _showCapcode.Checked;
        _settings.ShowType = _showType.Checked;
        _settings.ShowLabel = _showLabel.Checked;
        _settings.ShowScope = _showScope.Checked;
        _settings.ShowRadio = _showRadio.Checked;
        _settings.ShowFrequency = _showFrequency.Checked;
        _settings.ShowFrequencyName = _showFreqName.Checked;
        _settings.Save();
    }

    private void RefreshDevices()
    {
        _deviceNames.Clear();
        _deviceIndex = -1;
        try
        {
            _deviceNames.AddRange(AudioInput.DeviceNames());
        }
        catch (Exception ex)
        {
            _statusText.Text = "Could not list recording devices: " + ex.Message;
        }
        if (_deviceNames.Count == 0)
        {
            _statusText.Text = "No recording devices found. Install a virtual audio cable and send SDR# audio to it.";
        }
        else
        {
            int index = _deviceNames.IndexOf(_settings.DeviceName);
            if (index < 0)
            {
                // Prefer a virtual cable if one is present: that is where SDR# audio usually goes.
                index = _deviceNames.FindIndex(n => n.Contains("CABLE", StringComparison.OrdinalIgnoreCase) || n.Contains("Virtual", StringComparison.OrdinalIgnoreCase));
            }
            _deviceIndex = Math.Max(0, index);
            _statusText.Text = "Input: " + _deviceNames[_deviceIndex] + "   (change it in the Input menu)";
        }
        BuildInputMenu();
    }

    private void ToggleRunning()
    {
        if (_running)
        {
            StopAudio();
            return;
        }
        if (UsingSdr)
        {
            lock (_hubLock)
            {
                _hub = null;
            }
            if (!StartSdr())
            {
                return;
            }
            _running = true;
            _startButton.Text = "Stop";
            _startItem.Text = "Stop listening";
            BuildInputMenu();
            return;
        }
        if (_deviceIndex < 0 || _deviceIndex >= _deviceNames.Count)
        {
            MessageBox.Show(this, "Choose a recording device in the Input menu first.", Text);
            return;
        }
        int rate = _settings.SampleRate is 22050 or 44100 or 48000 ? _settings.SampleRate : 48000;
        lock (_hubLock)
        {
            _hub = CreateHub(rate);
        }
        _scope.SampleRate = rate;
        _rate = rate;
        _scope.Clear();
        try
        {
            _audio.Start(_deviceIndex, rate);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not open the recording device:\n" + ex.Message, Text);
            return;
        }
        _running = true;
        _startButton.Text = "Stop";
        _startItem.Text = "Stop listening";
        BuildInputMenu();
        _statusText.Text = "Listening on " + _deviceNames[_deviceIndex] + " at " + rate + " Hz";
    }

    private void ToggleRecording()
    {
        if (_recorder.IsRecording)
        {
            StopRecording();
            return;
        }
        if (!_running)
        {
            MessageBox.Show(this, "Press Start first: the recording is of the audio PagerView is listening to.", Text);
            return;
        }
        string folder = Path.Combine(_log.Folder, "recordings");
        string path = Path.Combine(folder, $"pagerview-{DateTime.Now:yyyy-MM-dd-HHmmss}.wav");
        try
        {
            _recorder.Start(path, _rate);
            _recordItem.Text = "Stop recording";
            _recordItem.Checked = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not start recording:\n" + ex.Message, Text);
        }
    }

    private void StopRecording()
    {
        if (!_recorder.IsRecording)
        {
            return;
        }
        _recorder.Stop();
        _recordItem.Text = "Record what PagerView hears";
        _recordItem.Checked = false;
        _statusText.Text = $"Saved {_recorder.Length:mm\\:ss} of audio to {_recorder.Path}";
    }

    private void StopAudio()
    {
        StopRecording();
        _audio.Stop();
        StopSdr();
        _running = false;
        _startButton.Text = "Start";
        _startItem.Text = "Start listening";
        BuildInputMenu();
        _level.Value = 0;
        _level.Caption = null;
        UpdateSyncLabel();
        _statusText.Text = "Stopped";
    }

    private void UpdateSyncLabel()
    {
        DecoderHub? hub = _hub;
        if (_running && _engine != null)
        {
            _syncLabel.Text = RadioSynced ? RadioSyncName + " sync" : _engine.Channels.Count == 0 ? "No channel" : "Searching";
            _syncLabel.BackColor = RadioSynced ? _theme.SyncBack : _theme.PaneTitle;
        }
        else if (!_running || hub == null)
        {
            _syncLabel.Text = "Stopped";
            _syncLabel.BackColor = _theme.PaneTitle;
        }
        else if (hub.Synced)
        {
            _syncLabel.Text = hub.SyncName + " sync";
            _syncLabel.BackColor = _theme.SyncBack;
        }
        else if (hub.InputLevel < 0.01)
        {
            _syncLabel.Text = "No audio";
            _syncLabel.BackColor = _theme.WarnBack;
        }
        else
        {
            _syncLabel.Text = "Searching";
            _syncLabel.BackColor = _theme.PaneTitle;
        }
        _syncLabel.ForeColor = _theme.Text;
    }

    private void OnAudioStopped(string reason)
    {
        if (_running)
        {
            StopAudio();
            if (reason.Length > 0)
            {
                _statusText.Text = "Input stopped: " + reason;
            }
        }
    }

    private DecoderHub CreateHub(int rate)
    {
        var hub = new DecoderHub(rate);
        hub.MessageDecoded += m => _incoming.Enqueue(m);
        return hub;
    }

    // Runs on the audio thread.
    private void OnSamples(float[] samples, int count)
    {
        _scope.Push(samples.AsSpan(0, count));
        _recorder.Write(samples.AsSpan(0, count));
        lock (_hubLock)
        {
            _hub?.Process(samples.AsSpan(0, count));
        }
    }

    private async Task DecodeFileAsync()
    {
        using var dialog = new OpenFileDialog { Filter = "WAV recordings (*.wav)|*.wav|All files (*.*)|*.*", Title = "Decode a recording of SDR# audio" };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }
        _startButton.Enabled = false;
        _statusText.Text = "Decoding " + Path.GetFileName(dialog.FileName) + "...";
        try
        {
            (int frames, int batches) = await Task.Run(() =>
            {
                float[] samples = WavFile.Read(dialog.FileName, out int rate);
                var hub = CreateHub(rate);
                hub.Process(samples);
                hub.Flush();
                return (hub.FramesDecoded, hub.PocsagBatches);
            });
            _statusText.Text = $"Decoded {Path.GetFileName(dialog.FileName)}: {frames} FLEX frames and {batches} POCSAG batches found";
        }
        catch (Exception ex)
        {
            _statusText.Text = "Could not decode the file: " + ex.Message;
        }
        finally
        {
                _startButton.Enabled = true;
        }
    }

    // Title bar status, e.g. "PagerView 0.7.3 - Decoding 3 of 4 channels - 58 pages - Recording".
    private string _lastTitle = "";
    private string _lastRejected = "";
    private DateTime _lastRejectedAt;

    // The title bar shows the last page that was hidden (ignore rule or unreadable) for a few seconds.
    // Same wording as PDW's title bar ("Rejected Message : capcode text").
    private void NoteRejected(string what, PagerMessage m)
    {
        string t = DisplayText(m.Text).Trim();
        _lastRejected = $"{what} : {m.CapcodeText} " + (t.Length > 60 ? t.Substring(0, 60) + "..." : t);
        _lastRejectedAt = DateTime.Now;
    }

    // Frequency column: MHz, or the saved-frequency name (falls back to MHz when it has no name).
    private string FreqCell(double hz)
    {
        if (hz <= 0)
        {
            return "";
        }
        if (_showFreqName.Checked)
        {
            SavedFrequency? saved = _settings.SavedFrequencies.FirstOrDefault(f => Math.Abs(f.Hz - hz) < 1000 && !string.IsNullOrWhiteSpace(f.Name));
            if (saved != null)
            {
                return saved.Name;
            }
        }
        return (hz / 1e6).ToString("0.0000");
    }

    // Widens (never narrows) a short column so names like "American Messaging" and "420012345 +3" are not cut off.
    private static void FitColumn(DataGridView grid, int col, string text)
    {
        DataGridViewColumn c = grid.Columns[col];
        if (string.IsNullOrEmpty(text) || !c.Visible || c.AutoSizeMode == DataGridViewAutoSizeColumnMode.Fill)
        {
            return;
        }
        Font font = grid.DefaultCellStyle.Font ?? grid.Font;
        int need = TextRenderer.MeasureText(text, font).Width + 14;
        if (need > c.Width && need < 400)
        {
            c.Width = need;
        }
    }

    private void RefreshFreqCells()
    {
        foreach (DataGridView grid in new[] { _grid, _favGrid })
        {
            grid.Columns[ColFreq].HeaderText = _showFreqName.Checked ? "Frequency" : "MHz";
            if (_showFreqName.Checked && grid.Columns[ColFreq].Width < 140)
            {
                grid.Columns[ColFreq].Width = 140;
            }
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.Tag is PagerMessage m)
                {
                    row.Cells[ColFreq].Value = FreqCell(m.FrequencyHz);
                    FitColumn(grid, ColFreq, (string)row.Cells[ColFreq].Value);
                }
            }
        }
    }

    private string ChannelName(double hz)
    {
        SavedFrequency? saved = _settings.SavedFrequencies.FirstOrDefault(f => Math.Abs(f.Hz - hz) < 1000 && !string.IsNullOrWhiteSpace(f.Name));
        return saved != null ? saved.Name : $"{hz / 1e6:0.0000} MHz";
    }

    private void UpdateTitle()
    {
        string state;
        if (!_running)
        {
            state = "Stopped";
        }
        else if (_engine != null)
        {
            int total = _engine.Channels.Count;
            int synced = _engine.Channels.Count(c => c.Synced);
            // Channels that are decoding right now, by their saved name (e.g. "Hospital paging") or else their frequency.
            var active = _engine.Channels.Where(c => c.Synced).Select(c => ChannelName(c.FrequencyHz)).ToList();
            string names = active.Count <= 3 ? string.Join(", ", active) : string.Join(", ", active.Take(3)) + $" +{active.Count - 3}";
            state = total == 0 ? "Listening, no channel set"
                : synced == 0 ? (total == 1 ? $"Searching {ChannelName(_engine.Channels[0].FrequencyHz)}" : $"Searching {total} channels")
                : total == 1 ? $"Decoding {names}"
                : $"Decoding {synced} of {total} channels: {names}";
        }
        else
        {
            state = _hub?.Synced == true ? "Decoding sound card" : "Listening to sound card";
        }
        string title = $"PagerView {Branding.Version} - {state} - {_shownCount + _favoriteCount} pages";
        if (_recorder.IsRecording)
        {
            title += " - Recording";
        }
        if (!_settings.UseIgnoreRules)
        {
            title += " - Ignore rules off";
        }
        if (_lastRejected.Length > 0 && (DateTime.Now - _lastRejectedAt).TotalSeconds < 8)
        {
            title += " - " + _lastRejected;
        }
        if (title != _lastTitle)
        {
            _lastTitle = title;
            Text = title;
        }
    }

    private void OnTimer()
    {
        UpdateTitle();
        bool added = false;
        while (_incoming.TryDequeue(out PagerMessage? m))
        {
            // Seen before repeat-dropping, so a page on a steady timer is recognised even when its copies are dropped.
            bool housekeeping = _housekeeping.IsTimedRepeat(m) || Housekeeping.LooksLikeTest(m.Text);
            string? hidden = null;
            FilterResult result = _filters.Evaluate(m, _settings.UseIgnoreRules);
            if (result.Rejected && !_settings.UseIgnoreRules)
            {
                result = FilterResult.None;
            }
            if (_dropDuplicates.Checked && IsRepeat(m))
            {
                _duplicateCount++;
                hidden = "repeat";
                NoteRejected("Blocked Duplicate Message", m);
            }
            else
            {
                if (result.Rejected || result.Favorite)
                {
                    _filtersDirty = true;
                }
                if (result.Rejected)
                {
                    _ignoredCount++;
                    NoteRejected("Rejected Message", m);
                    FilterRule rule = result.RejectRule!;
                    hidden = rule.Kind == FilterKind.Text ? $"ignore rule text \"{rule.Text}\"" : $"ignore rule capcode {rule.Capcode}";
                }
                else if (!result.Favorite && _hideTests.Checked && housekeeping)
                {
                    _testCount++;
                    hidden = "test/keep-alive";
                }
                // A favorite is always shown; anything else that is not readable text is dropped when asked.
                else if (!result.Favorite && _hideUnreadable.Checked && (m.Type == PageType.Binary || Readability.LooksUnreadable(m.Text)))
                {
                    _unreadableCount++;
                    NoteRejected("Unreadable Message", m);
                    hidden = "unreadable";
                }
            }
            WriteDiag(m, hidden ?? (Passes(new Entry(m, null, null)) ? "shown" : m.HasErrors && _hideErrors.Checked ? "damaged" : "tone"));
            if (hidden != null && !_showHidden.Checked)
            {
                continue;
            }
            var entry = new Entry(m, hidden == null ? result.FavoriteRule : null, hidden);
            if (hidden == null && _groupSame.Checked && FindSamePage(entry) is Entry group)
            {
                // The same page to another pager: one row with "+N" instead of a new row (like PDW's message-only duplicate check).
                if (group.Message.HasErrors && !m.HasErrors)
                {
                    // Show the clean copy instead of the damaged one; the damaged one's capcode joins the "+N" list.
                    var better = new Entry(m, group.Favorite, null);
                    better.Others.Add(group.Message.CapcodeText);
                    better.Others.AddRange(group.Others);
                    _all[_all.IndexOf(group)] = better;
                    RebuildGrid();
                }
                else
                {
                    group.Others.Add(m.CapcodeText);
                    UpdateCapcodeCell(group);
                }
                if (_logToFile.Checked)
                {
                    _log.Write(m, result.Label);
                }
                continue;
            }
            _all.Add(entry);
            if (_logToFile.Checked && hidden == null)
            {
                _log.Write(m, result.Label);
            }
            if (entry.InFavPane)
            {
                if (_settings.BeepOnFavorite)
                {
                    System.Media.SystemSounds.Exclamation.Play();
                }
            }
            if (Passes(entry))
            {
                AddRow(entry);
                added = true;
            }
        }
        if (_all.Count > MaxRows * 2)
        {
            _all.RemoveRange(0, _all.Count - MaxRows);
            RebuildGrid();
        }
        if (added && _autoScroll.Checked)
        {
            ScrollToNewest(_grid);
            ScrollToNewest(_favGrid);
        }

        DecoderHub? hub = _hub;
        RadioTick();
        if (_running && _engine != null)
        {
            UpdateSyncLabel();
        }
        else if (_running && hub != null)
        {
            _level.Value = (float)hub.InputLevel;
            UpdateSyncLabel();
        }
        if (_scope.Visible)
        {
            _scope.Refresh();
        }
        _favTitle.Text = $"  Favorites ({_favoriteCount})";
        if (_recorder.IsRecording)
        {
            _statusText.Text = $"Recording {_recorder.Length:mm\\:ss} to {_recorder.Path}";
        }
        string logNote = _log.LastError != null ? "   Log error: " + _log.LastError : "";
        _countText.Text = $"{_shownCount} shown, {_favoriteCount} favorites, {(_settings.UseIgnoreRules ? $"{_ignoredCount} ignored" : "IGNORE RULES OFF")}, {_unreadableCount} unreadable hidden, {_testCount} test/keep-alive hidden, {_duplicateCount} repeats dropped{logNote}";
    }

    // Saves a picture of the PagerView window to the desktop, like SDRTrunk's screenshot button.
    private void TakeScreenshot()
    {
        try
        {
            // Let the menu close before taking the picture.
            Application.DoEvents();
            Rectangle r = WindowState == FormWindowState.Maximized ? Screen.FromControl(this).WorkingArea : Bounds;
            using var bmp = new Bitmap(r.Width, r.Height);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(r.Location, Point.Empty, r.Size);
            }
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string path = Path.Combine(desktop, $"PagerView-{DateTime.Now:yyyy-MM-dd-HHmmss}.png");
            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            _statusText.Text = "Screenshot saved: " + path;
        }
        catch (Exception ex)
        {
            _statusText.Text = "Could not save the screenshot: " + ex.Message;
        }
    }

    private string? _diagPath;

    // Every page the decoder hands over, with what the list did with it. Small text file for troubleshooting.
    private void WriteDiag(PagerMessage m, string fate)
    {
        if (_diagPath == null)
        {
            return;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_diagPath)!);
            File.AppendAllText(_diagPath, string.Join('\t', m.Time.ToString("HH:mm:ss"), (m.FrequencyHz / 1e6).ToString("0.0000"), m.CapcodeText, m.Type, m.Detail, m.HasErrors ? "ERR" : "", fate, m.Text.Replace('\t', ' ')) + "\r\n");
        }
        catch (Exception)
        {
            _diagPath = null;
        }
    }


    private Entry? FindSamePage(Entry e)
    {
        PagerMessage m = e.Message;
        string text = m.Text.Trim();
        if (text.Length < 6 || m.Type == PageType.Tone)
        {
            return null;
        }
        for (int i = _all.Count - 1, n = 0; i >= 0 && n < 300; i--, n++)
        {
            Entry g = _all[i];
            if (m.Time - g.Message.Time > SamePageWindow)
            {
                break;
            }
            if (g.Hidden == null && g.InFavPane == e.InFavPane && g.Message.Capcode != m.Capcode
                && !g.Others.Contains(m.CapcodeText) && SamePage.Similar(g.Message.Text, text))
            {
                return g;
            }
        }
        return null;
    }

    private void UpdateCapcodeCell(Entry g)
    {
        DataGridView grid = g.InFavPane ? _favGrid : _grid;
        foreach (DataGridViewRow row in grid.Rows)
        {
            if (ReferenceEquals(row.Tag, g.Message))
            {
                row.Cells[ColCapcode].Value = g.CapcodeCell;
                row.Cells[ColCapcode].ToolTipText = string.Join("\n", new[] { g.Message.CapcodeText }.Concat(g.Others));
                FitColumn(grid, ColCapcode, g.CapcodeCell);
                break;
            }
        }
    }

    // The same page to the same pager again within the window (paging systems resend), even with a few garbled characters.
    private bool IsRepeat(PagerMessage m)
    {
        TimeSpan window = SamePageWindow;
        _recent.RemoveAll(r => m.Time - r.Time > window);
        bool repeat = false;
        for (int i = _recent.Count - 1; i >= 0; i--)
        {
            if (_recent[i].Capcode == m.Capcode && (_recent[i].Text == m.Text || SamePage.Similar(_recent[i].Text, m.Text)))
            {
                repeat = true;
                break;
            }
        }
        if (!repeat && m.Text.Trim().Length > 0)
        {
            _recent.Add((m.Capcode, m.Text, m.Time));
        }
        if (_recent.Count > 3000)
        {
            _recent.RemoveRange(0, _recent.Count - 3000);
        }
        return repeat;
    }

    private bool Passes(Entry e)
    {
        PagerMessage m = e.Message;
        if (e.Hidden != null && !_showHidden.Checked)
        {
            return false;
        }
        if (_hideTone.Checked && m.Type == PageType.Tone)
        {
            return false;
        }
        // Favorites are always shown, numeric or not.
        if (_hideNumeric.Checked && m.Type == PageType.Numeric && e.Favorite == null)
        {
            return false;
        }
        if (_hideErrors.Checked && m.HasErrors)
        {
            return false;
        }
        return true;
    }

    // Favorites go to the lower pane, everything else to the upper one.
    // Line breaks inside a page are shown as " | " so a page stays on one line of the list.
    private static string DisplayText(string text)
    {
        return text.Replace("<CR><LF>", "<LF>").Replace("<LF>", " | ").Replace("<CR>", " | ");
    }

    private void AddRow(Entry e)
    {
        PagerMessage m = e.Message;
        DataGridView grid = e.InFavPane ? _favGrid : _grid;
        string text = DisplayText(m.Text);
        if (m.HasErrors)
        {
            text += "  [damaged]";
        }
        if (e.Hidden != null)
        {
            text = $"[hidden: {e.Hidden}]  {text}";
        }
        object[] cells = { m.Time.ToString("yyyy-MM-dd HH:mm:ss"), FreqCell(m.FrequencyHz), e.CapcodeCell, TypeName(m.Type), e.Favorite?.Label ?? "", text };
        int i;
        if (_newestFirst.Checked)
        {
            grid.Rows.Insert(0, cells);
            i = 0;
        }
        else
        {
            i = grid.Rows.Add(cells);
        }
        DataGridViewRow row = grid.Rows[i];
        row.Tag = m;
        FitColumn(grid, ColFreq, (string)cells[ColFreq]);
        FitColumn(grid, ColCapcode, (string)cells[ColCapcode]);
        if (e.Hidden != null)
        {
            row.DefaultCellStyle.ForeColor = _theme.DimText;
            row.DefaultCellStyle.Font = new Font("Consolas", 9.5f, FontStyle.Italic);
        }
        else if (m.HasErrors)
        {
            row.DefaultCellStyle.BackColor = _theme.DamagedBack;
        }
        else if (m.Type == PageType.Numeric)
        {
            row.DefaultCellStyle.ForeColor = _theme.NumericText;
        }
        else if (m.Type == PageType.Tone)
        {
            row.DefaultCellStyle.ForeColor = _theme.ToneText;
        }
        if (e.Favorite != null)
        {
            // PDW-style label colour: shown on the whole favorite row so it is visible without the Label column.
            Color c = _theme.LabelColour(e.Favorite.ColourIndex);
            if (c != Color.Empty)
            {
                row.DefaultCellStyle.ForeColor = c;
            }
        }
        if (e.InFavPane)
        {
            _favoriteCount++;
        }
        else
        {
            _shownCount++;
        }
        if (grid.Rows.Count > MaxRows)
        {
            grid.Rows.RemoveAt(_newestFirst.Checked ? grid.Rows.Count - 1 : 0);
            if (grid == _grid)
            {
                _shownCount--;
            }
            else
            {
                _favoriteCount--;
            }
        }
    }

    // Scrolling fails while the grid has no room to show rows (for example when minimized); that is harmless.
    private void ScrollToNewest(DataGridView grid)
    {
        if (!_newestFirst.Checked)
        {
            ScrollToEnd(grid);
        }
        else if (grid.Rows.Count > 0)
        {
            try
            {
                grid.FirstDisplayedScrollingRowIndex = 0;
            }
            catch (InvalidOperationException)
            {
            }
        }
    }

    public static void ScrollToEnd(DataGridView grid)
    {
        if (grid.Rows.Count == 0)
        {
            return;
        }
        try
        {
            grid.FirstDisplayedScrollingRowIndex = grid.Rows.Count - 1;
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static string TypeName(PageType t)
    {
        return t switch
        {
            PageType.Alpha => "Alpha",
            PageType.Numeric => "Numeric",
            PageType.Tone => "Tone",
            PageType.Binary => "Binary",
            _ => "Other"
        };
    }

    private void RebuildGrid()
    {
        _grid.SuspendLayout();
        _favGrid.SuspendLayout();
        _grid.Rows.Clear();
        _favGrid.Rows.Clear();
        _shownCount = 0;
        _favoriteCount = 0;
        _theme.ApplyGrid(_grid);
        _theme.ApplyGrid(_favGrid);
        int start = Math.Max(0, _all.Count - MaxRows);
        for (int i = start; i < _all.Count; i++)
        {
            if (Passes(_all[i]))
            {
                AddRow(_all[i]);
            }
        }
        _grid.ResumeLayout();
        _favGrid.ResumeLayout();
        if (_autoScroll.Checked)
        {
            ScrollToNewest(_grid);
            ScrollToNewest(_favGrid);
        }
    }

    private void ClearList(bool favorites)
    {
        _all.RemoveAll(e => e.InFavPane == favorites);
        RebuildGrid();
    }

    private void ClearMessages()
    {
        _all.Clear();
        _recent.Clear();
        _duplicateCount = 0;
        _ignoredCount = 0;
        _unreadableCount = 0;
        _testCount = 0;
        RebuildGrid();
    }

    private static PagerMessage? SelectedMessage(DataGridView grid)
    {
        return grid.SelectedRows.Count > 0 ? grid.SelectedRows[0].Tag as PagerMessage : null;
    }

    private static void CopySelected(DataGridView grid, Func<PagerMessage, string> pick)
    {
        var sb = new StringBuilder();
        foreach (DataGridViewRow row in grid.SelectedRows.Cast<DataGridViewRow>().OrderBy(r => r.Index))
        {
            if (row.Tag is PagerMessage m)
            {
                sb.AppendLine(pick(m));
            }
        }
        if (sb.Length > 0)
        {
            Clipboard.SetText(sb.ToString().TrimEnd());
        }
    }

    private static string FormatLine(PagerMessage m)
    {
        return $"{m.Time:yyyy-MM-dd HH:mm:ss}\t{m.CapcodeText}\t{m.Type}\t{m.Text}";
    }

    private void OpenLogFolder()
    {
        try
        {
            Directory.CreateDirectory(_log.Folder);
            Process.Start(new ProcessStartInfo { FileName = _log.Folder, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not open " + _log.Folder + "\n" + ex.Message, Text);
        }
    }

    private void OnClosing()
    {
        SaveSettingsFromControls();
        if (_filtersDirty)
        {
            SaveFilters();
        }
        _recorder.Dispose();
        _audio.Dispose();
    }
}
