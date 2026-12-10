using System.Globalization;
using PagerScope.Core;

namespace PagerScope.App;

// PagerView-POCSAG: Alerts > Alert rules and levels. Two pages:
//  - Rules: keywords, phrases and capcodes to alert on, each with a level.
//  - Levels: how many levels are in use (1-5) and what each one does: bold text, text and highlight colours,
//    taskbar flash, pop-up window, and a sound (Windows sound, tone, or an MP3/WAV file), with a Test button.
// Nothing changes until Save is pressed.
public sealed class AlertsForm : Form
{
    private const int ColOn = 0, ColLevel = 1, ColKind = 2, ColPattern = 3, ColCase = 4, ColWord = 5, ColLabel = 6, ColHits = 7, ColLast = 8;
    private const string KindText = "Keyword";
    private const string KindCapcode = "Capcode";

    private readonly Theme _theme;
    private readonly Action<AlertLevelSettings, int> _test;
    private readonly DataGridView _grid = new();
    // The drop-down button shows only on the selected cell: Windows draws it light grey, whatever the theme.
    private readonly DataGridViewComboBoxColumn _levelColumn = new() { HeaderText = "Level", Width = 140, FlatStyle = FlatStyle.Flat, ValueType = typeof(int), DisplayStyleForCurrentCellOnly = true };
    private readonly NumericUpDown _levelCount = new() { Minimum = 1, Maximum = 5, Width = 56 };
    private readonly FlowLayoutPanel _levelList = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(8) };
    private readonly Panel _rulesPage = new() { Dock = DockStyle.Fill };
    private readonly Panel _levelsPage = new() { Dock = DockStyle.Fill };
    private readonly TextBox _sample = new() { Width = 300, PlaceholderText = "Type a page here to see which rule it sets off" };
    private readonly Label _sampleResult = new() { AutoSize = true, Padding = new Padding(0, 6, 0, 0), Tag = "dim" };
    private readonly List<AlertLevelSettings> _levels;

    public List<AlertRule> Rules { get; private set; } = new();
    public List<AlertLevelSettings> Levels => _levels;
    public int LevelCount => (int)_levelCount.Value;

    public AlertsForm(IEnumerable<AlertRule> rules, IEnumerable<AlertLevelSettings> levels, int levelCount, Theme theme, Action<AlertLevelSettings, int> test, AlertRule? newRule = null)
    {
        _theme = theme;
        _test = test;
        _levels = levels.Select(l => l.Clone()).ToList();
        List<AlertLevelSettings> defaults = AlertLevelSettings.Defaults();
        while (_levels.Count < 5)
        {
            _levels.Add(defaults[_levels.Count]);
        }
        Text = "Alerts";
        Icon = Branding.AppIcon;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(1040, 660);
        MinimumSize = new Size(780, 480);
        Font = Theme.UiFont;
        ShowInTaskbar = false;

        // Rules | Levels switch.
        var rulesTab = new RadioButton { Text = "Rules", Appearance = Appearance.Button, AutoSize = false, Size = new Size(120, 32), TextAlign = ContentAlignment.MiddleCenter, Checked = true, Margin = new Padding(0) };
        var levelsTab = new RadioButton { Text = "Levels", Appearance = Appearance.Button, AutoSize = false, Size = new Size(120, 32), TextAlign = ContentAlignment.MiddleCenter, Margin = new Padding(0) };
        rulesTab.CheckedChanged += (_, _) => ShowPage(rulesTab.Checked);
        var tabs = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10, 10, 10, 6) };
        tabs.Controls.Add(rulesTab);
        tabs.Controls.Add(levelsTab);

        BuildRulesPage(rules, newRule);
        _levelCount.Value = Math.Clamp(levelCount, 1, 5);
        BuildLevelsPage();

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        var save = new Button { Text = "Save", AutoSize = true, MinimumSize = new Size(96, 0), Tag = "primary" };
        var cancel = new Button { Text = "Cancel", AutoSize = true, MinimumSize = new Size(96, 0), DialogResult = DialogResult.Cancel };
        save.Click += (_, _) =>
        {
            if (Apply())
            {
                DialogResult = DialogResult.OK;
            }
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(save);
        CancelButton = cancel;

        Controls.Add(_rulesPage);
        Controls.Add(_levelsPage);
        Controls.Add(buttons);
        Controls.Add(tabs);
        theme.Apply(this);
        _grid.BackgroundColor = theme.GridBack;
        ShowPage(true);
        if (newRule != null)
        {
            Shown += (_, _) =>
            {
                // A keyword taken from a page usually needs shortening, so its text is ready to edit; a capcode
                // only needs its level.
                bool capcode = newRule.Kind == AlertMatchKind.Capcode && newRule.Pattern.Length > 0;
                _grid.CurrentCell = _grid.Rows[0].Cells[capcode ? ColLevel : ColPattern];
                _grid.BeginEdit(true);
            };
        }
    }

    private void ShowPage(bool rules)
    {
        _rulesPage.Visible = rules;
        _levelsPage.Visible = !rules;
        if (rules)
        {
            RefreshLevelChoices();
        }
    }

    // ---------------------------------------------------------------- Rules

    private void BuildRulesPage(IEnumerable<AlertRule> rules, AlertRule? newRule)
    {
        var help = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = false,
            Height = 54,
            Padding = new Padding(10, 4, 10, 0),
            UseMnemonic = false,
            Tag = "dim",
            Text = "Alert when a page contains a keyword or phrase, or is sent to a capcode. Every rule is checked, and when several " +
                   "match, the highest level wins. Capcode rules can list several capcodes (separated by commas) and use ? for any digit " +
                   "(12????? = all capcodes starting with 12). A page that sets off an alert is always shown, like a favorite, unless an ignore rule drops it."
        };

        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = true;
        _grid.AllowUserToResizeRows = false;
        _grid.RowHeadersVisible = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        // Cells are edited as in the favorites and ignore rules window (type, F2 or double-click), except that one
        // click opens a drop-down (see CellClick below). Escape then cancels an edit, and closes the window only
        // when nothing is being edited.
        _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        _grid.ColumnHeadersDefaultCellStyle.Font = UiFonts.Sans(9f, FontStyle.Bold);
        _grid.DefaultCellStyle.Padding = new Padding(4, 2, 4, 2);
        _grid.RowTemplate.Height = 30;
        _grid.DataError += (_, e) => e.ThrowException = false;
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "On", Width = 44, FlatStyle = FlatStyle.Flat, ToolTipText = "Untick to switch the rule off without deleting it" });
        _levelColumn.DisplayMember = "Text";
        _levelColumn.ValueMember = "Value";
        _grid.Columns.Add(_levelColumn);
        var kind = new DataGridViewComboBoxColumn { HeaderText = "Alert on", Width = 100, FlatStyle = FlatStyle.Flat, DisplayStyleForCurrentCellOnly = true };
        kind.Items.AddRange(KindText, KindCapcode);
        _grid.Columns.Add(kind);
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Keyword, phrase or capcodes", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 180 });
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Match case", Width = 84, FlatStyle = FlatStyle.Flat, ToolTipText = "Upper and lower case must match exactly (keywords only)" });
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Whole word", Width = 88, FlatStyle = FlatStyle.Flat, ToolTipText = "Not when the keyword is part of a longer word: CPR does not match CPRS (keywords only)" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Note (shown with the alert)", Width = 190 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Hits", Width = 54, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Last hit", Width = 140, ReadOnly = true });
        foreach (DataGridViewColumn c in _grid.Columns)
        {
            c.SortMode = DataGridViewColumnSortMode.NotSortable;
        }
        RefreshLevelChoices();
        foreach (AlertRule r in rules)
        {
            AddRow(r, atTop: false);
        }
        if (newRule != null)
        {
            AddRow(newRule, atTop: true);
        }
        _grid.CellValueChanged += (_, _) => UpdateSample();
        _grid.CellClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0 || _grid.Columns[e.ColumnIndex] is not DataGridViewComboBoxColumn)
            {
                return;
            }
            _grid.BeginEdit(false);
            if (_grid.EditingControl is ComboBox combo)
            {
                combo.DroppedDown = true;
            }
        };
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            // Tick boxes take effect at once (not when the cell is left).
            if (_grid.CurrentCell is DataGridViewCheckBoxCell)
            {
                _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            }
        };

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6, 6, 6, 0) };
        var addText = new Button { Text = "Add a keyword", AutoSize = true };
        var addCapcode = new Button { Text = "Add a capcode", AutoSize = true };
        var delete = new Button { Text = "Delete selected", AutoSize = true };
        addText.Click += (_, _) => StartNewRule(AlertMatchKind.Text);
        addCapcode.Click += (_, _) => StartNewRule(AlertMatchKind.Capcode);
        delete.Click += (_, _) =>
        {
            foreach (DataGridViewRow row in _grid.SelectedRows)
            {
                _grid.Rows.Remove(row);
            }
            UpdateSample();
        };
        _sample.TextChanged += (_, _) => UpdateSample();
        _sample.Margin = new Padding(24, 4, 6, 3);
        buttons.Controls.Add(addText);
        buttons.Controls.Add(addCapcode);
        buttons.Controls.Add(delete);
        buttons.Controls.Add(_sample);
        buttons.Controls.Add(_sampleResult);

        _rulesPage.Controls.Add(_grid);
        _rulesPage.Controls.Add(buttons);
        _rulesPage.Controls.Add(help);
    }

    private sealed record LevelChoice(int Value, string Text);

    // The Level drop-down lists all five levels by name; levels not in use are marked, and act as the top one.
    private void RefreshLevelChoices()
    {
        int count = (int)_levelCount.Value;
        var choices = new List<LevelChoice>();
        for (int i = 1; i <= 5; i++)
        {
            string name = _levels[i - 1].Name.Trim().Length > 0 ? _levels[i - 1].Name.Trim() : "Level " + i;
            choices.Add(new LevelChoice(i, i <= count ? $"{i}  {name}" : $"{i}  {name} (acts as {count})"));
        }
        _levelColumn.DataSource = choices;
    }

    private int AddRow(AlertRule r, bool atTop)
    {
        int i = atTop ? 0 : _grid.Rows.Count;
        _grid.Rows.Insert(i,
            r.Enabled,
            Math.Clamp(r.Level, 1, 5),
            r.Kind == AlertMatchKind.Capcode ? KindCapcode : KindText,
            r.Pattern,
            r.MatchCase,
            r.WholeWord,
            r.Label,
            AlertRules.HitsText(r),
            r.LastHit?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "");
        _grid.Rows[i].Tag = r;
        return i;
    }

    private void StartNewRule(AlertMatchKind kind)
    {
        _grid.EndEdit();
        int i = AddRow(new AlertRule { Kind = kind, Level = Math.Min(2, (int)_levelCount.Value) }, atTop: true);
        _grid.ClearSelection();
        _grid.Rows[i].Selected = true;
        _grid.CurrentCell = _grid.Rows[i].Cells[ColPattern];
        _grid.BeginEdit(true);
    }

    private static AlertRule ReadRow(DataGridViewRow row)
    {
        AlertRule r = row.Tag as AlertRule ?? new AlertRule();
        var copy = new AlertRule
        {
            Enabled = row.Cells[ColOn].Value is true,
            Level = row.Cells[ColLevel].Value is int level ? level : 1,
            Kind = (row.Cells[ColKind].Value as string) == KindCapcode ? AlertMatchKind.Capcode : AlertMatchKind.Text,
            Pattern = (row.Cells[ColPattern].Value as string ?? "").Trim(),
            MatchCase = row.Cells[ColCase].Value is true,
            WholeWord = row.Cells[ColWord].Value is true,
            Label = (row.Cells[ColLabel].Value as string ?? "").Trim(),
            Hits = r.Hits,
            LastHit = r.LastHit,
        };
        return copy;
    }

    // Shows which rule the sample text (and a capcode, if the sample is only digits) would set off.
    private void UpdateSample()
    {
        string text = _sample.Text;
        if (text.Trim().Length == 0)
        {
            _sampleResult.Text = "";
            return;
        }
        bool digits = text.Trim().All(char.IsDigit) && text.Trim().Length <= 10;
        var m = new PagerMessage { Text = text, Capcode = digits && long.TryParse(text.Trim(), out long cap) ? cap : -1 };
        var rules = _grid.Rows.Cast<DataGridViewRow>().Select(ReadRow).ToList();
        AlertRule? hit = AlertRules.Evaluate(rules, m, (int)_levelCount.Value);
        if (hit == null)
        {
            _sampleResult.Text = "No alert";
            return;
        }
        int level = AlertRules.EffectiveLevel(hit, (int)_levelCount.Value);
        _sampleResult.Text = $"Level {level} ({_levels[level - 1].Name}) from {hit.Describe()}";
    }

    // ---------------------------------------------------------------- Levels

    private void BuildLevelsPage()
    {
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10, 6, 10, 0) };
        top.Controls.Add(new Label { Text = "Number of alert levels in use", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
        top.Controls.Add(_levelCount);
        top.Controls.Add(new Label
        {
            Text = "Level 1 is the mildest. Rules set to a level that is not in use act as the highest level in use.",
            AutoSize = true,
            Padding = new Padding(12, 6, 0, 0),
            Tag = "dim"
        });
        _levelCount.ValueChanged += (_, _) => BuildLevelCards();
        Shown += (_, _) => EqualizeCards();
        _levelList.Resize += (_, _) => EqualizeCards();
        _levelsPage.Controls.Add(_levelList);
        _levelsPage.Controls.Add(top);
        BuildLevelCards();
    }

    private void BuildLevelCards()
    {
        _levelList.SuspendLayout();
        foreach (Control c in _levelList.Controls.Cast<Control>().ToList())
        {
            c.Dispose();
        }
        for (int i = 0; i < (int)_levelCount.Value; i++)
        {
            _levelList.Controls.Add(LevelCard(i));
        }
        _theme.Apply(_levelList);
        _levelList.ResumeLayout();
        EqualizeCards();
    }

    // All level cards as wide as the widest one (or the window), so their borders line up. Done again once the
    // window is shown, when the cards have their final fonts, and when it is resized.
    private void EqualizeCards()
    {
        List<Control> cards = _levelList.Controls.Cast<Control>().ToList();
        foreach (Control c in cards)
        {
            c.MinimumSize = Size.Empty;
        }
        int width = Math.Max(cards.Select(c => c.PreferredSize.Width).DefaultIfEmpty(0).Max(),
                             _levelList.ClientSize.Width - _levelList.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - 4);
        foreach (Control c in cards)
        {
            c.MinimumSize = new Size(width, 0);
        }
    }

    // One level: name and look on the first line, what it does (and a Test button) on the second, the sound on
    // the third (and the tone's pitch and beeps on a fourth when the sound is a tone).
    private Control LevelCard(int index)
    {
        AlertLevelSettings s = _levels[index];
        var card = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Padding = new Padding(10, 8, 10, 10), Margin = new Padding(0, 0, 0, 10) };
        card.Paint += (_, e) =>
        {
            using var pen = new Pen(_theme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
        };

        var preview = new Label { AutoSize = true, Text = "  Sample page: ENGINE 4 RESPOND  ", Padding = new Padding(4, 5, 4, 5), Margin = new Padding(16, 2, 3, 3), Tag = "keep-colour", Font = UiFonts.Sans(10f) };
        void UpdatePreview()
        {
            Color highlight = DisplayColors.Parse(s.Highlight);
            Color text = DisplayColors.Parse(s.TextColor);
            preview.BackColor = highlight.IsEmpty ? _theme.GridBack : highlight;
            preview.ForeColor = !text.IsEmpty ? (highlight.IsEmpty ? _theme.OnList(text) : text) : highlight.IsEmpty ? _theme.Text : Theme.TextOn(highlight);
            preview.Font = UiFonts.Sans(10f, s.Bold ? FontStyle.Bold : FontStyle.Regular);
        }

        // Line 1: name, bold, colours, preview. Everything keeps its place from card to card, so the cards line up.
        var line1 = Line();
        Font titleFont = UiFonts.Sans(10.5f, FontStyle.Bold);
        int titleWidth = Enumerable.Range(1, 5).Max(n => TextRenderer.MeasureText($"Level {n}", titleFont).Width) + 8;
        line1.Controls.Add(new Label { Text = $"Level {index + 1}", AutoSize = true, Font = titleFont, Padding = new Padding(0, 6, 8, 0), MinimumSize = new Size(titleWidth, 0) });
        var name = new TextBox { Text = s.Name, Width = 130, Margin = new Padding(3, 4, 12, 3) };
        name.TextChanged += (_, _) => s.Name = name.Text;
        line1.Controls.Add(name);
        var bold = new CheckBox { Text = "Bold text", Checked = s.Bold, AutoSize = true, Margin = new Padding(3, 7, 12, 3) };
        bold.CheckedChanged += (_, _) =>
        {
            s.Bold = bold.Checked;
            UpdatePreview();
        };
        line1.Controls.Add(bold);
        line1.Controls.Add(ColourPicker("Text colour", () => s.TextColor, v => { s.TextColor = v; UpdatePreview(); }));
        line1.Controls.Add(ColourPicker("Highlight", () => s.Highlight, v => { s.Highlight = v; UpdatePreview(); }));
        line1.Controls.Add(preview);
        card.Controls.Add(line1);

        // Line 2: flash, pop-up and Test (here rather than after the sound settings, which change length).
        var line2 = Line();
        var flash = new CheckBox { Text = "Flash PagerView's taskbar button", Checked = s.FlashTaskbar, AutoSize = true, Margin = new Padding(3, 4, 16, 3) };
        flash.CheckedChanged += (_, _) => s.FlashTaskbar = flash.Checked;
        var popup = new CheckBox { Text = "Pop-up alert window (stays on top until dismissed)", Checked = s.PopUp, AutoSize = true, Margin = new Padding(3, 4, 16, 3) };
        popup.CheckedChanged += (_, _) => s.PopUp = popup.Checked;
        var test = new Button { Text = "Test this level", AutoSize = true, Margin = new Padding(3, 2, 3, 3) };
        test.Click += (_, _) => _test(s, index + 1);
        line2.Controls.Add(flash);
        line2.Controls.Add(popup);
        line2.Controls.Add(test);
        card.Controls.Add(line2);

        // Line 3: the sound. Only the settings for the chosen kind of sound are shown.
        var line3 = Line();
        var sound = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, Margin = new Padding(3, 4, 8, 3) };
        sound.Items.AddRange(new object[] { "No sound", "Windows sound", "Tone", "Sound file (MP3 or WAV)" });
        string[] kinds = { AlertLevelSettings.SoundNone, AlertLevelSettings.SoundWindows, AlertLevelSettings.SoundTone, AlertLevelSettings.SoundFile };
        sound.SelectedIndex = Math.Max(0, Array.IndexOf(kinds, s.Sound));

        var windows = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130, Margin = new Padding(3, 4, 8, 3) };
        windows.Items.AddRange(AlertLevelSettings.WindowsSounds);
        windows.SelectedItem = AlertLevelSettings.WindowsSounds.Contains(s.WindowsSound) ? s.WindowsSound : "Exclamation";
        windows.SelectedIndexChanged += (_, _) => s.WindowsSound = (string)windows.SelectedItem!;

        var tone = Line();
        tone.Margin = new Padding(52, 0, 0, 2);
        NumericUpDown hz = Number(100, 5000, s.ToneHz, 64);
        NumericUpDown hz2 = Number(0, 5000, s.ToneHz2, 64);
        NumericUpDown ms = Number(30, 2000, s.ToneMs, 60);
        NumericUpDown beeps = Number(1, 20, s.ToneBeeps, 48);
        hz.ValueChanged += (_, _) => s.ToneHz = (int)hz.Value;
        hz2.ValueChanged += (_, _) => s.ToneHz2 = (int)hz2.Value;
        ms.ValueChanged += (_, _) => s.ToneMs = (int)ms.Value;
        beeps.ValueChanged += (_, _) => s.ToneBeeps = (int)beeps.Value;
        tone.Controls.AddRange(new Control[] { hz, Small("Hz,  second tone"), hz2, Small("Hz (0 = none),"), beeps, Small("beeps of"), ms, Small("ms") });

        var file = Line();
        file.Margin = new Padding(0);
        var path = new TextBox { Text = s.SoundFilePath, Width = 300, Margin = new Padding(3, 4, 3, 3) };
        path.TextChanged += (_, _) => s.SoundFilePath = path.Text.Trim();
        var browse = new Button { Text = "Browse...", AutoSize = true, Margin = new Padding(3, 2, 8, 3) };
        browse.Click += (_, _) =>
        {
            using var dialog = new OpenFileDialog { Filter = "Sound files (*.mp3;*.wav)|*.mp3;*.wav|All files (*.*)|*.*", Title = "Alert sound" };
            if (File.Exists(path.Text))
            {
                dialog.InitialDirectory = Path.GetDirectoryName(path.Text);
            }
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                path.Text = dialog.FileName;
            }
        };
        file.Controls.Add(path);
        file.Controls.Add(browse);

        var volumeLabel = Small("Volume");
        NumericUpDown volume = Number(0, 100, s.Volume, 52);
        volume.ValueChanged += (_, _) => s.Volume = (int)volume.Value;
        var percent = Small("%");

        void ShowSoundSettings()
        {
            s.Sound = kinds[Math.Max(0, sound.SelectedIndex)];
            windows.Visible = s.Sound == AlertLevelSettings.SoundWindows;
            tone.Visible = s.Sound == AlertLevelSettings.SoundTone;
            file.Visible = s.Sound == AlertLevelSettings.SoundFile;
            bool hasVolume = s.Sound is AlertLevelSettings.SoundTone or AlertLevelSettings.SoundFile;
            volumeLabel.Visible = hasVolume;
            volume.Visible = hasVolume;
            percent.Visible = hasVolume;
        }
        sound.SelectedIndexChanged += (_, _) => ShowSoundSettings();
        line3.Controls.Add(Small("Sound"));
        line3.Controls.AddRange(new Control[] { sound, windows, file, volumeLabel, volume, percent });
        card.Controls.Add(line3);
        card.Controls.Add(tone);
        ShowSoundSettings();
        UpdatePreview();
        return card;
    }

    // A colour swatch (click to choose) with a small button to clear it. The clear button sits in a fixed-size
    // slot, so hiding it does not move the controls after it.
    private Control ColourPicker(string caption, Func<string> get, Action<string> set)
    {
        var row = Line();
        row.Margin = new Padding(0, 0, 12, 0);
        row.Controls.Add(Small(caption));
        var swatch = new Button { Width = 64, Height = 26, FlatStyle = FlatStyle.Flat, Margin = new Padding(3, 3, 2, 3), Tag = "keep-colour" };
        var clear = new Button { Text = "×", Width = 26, Height = 26, Location = new Point(0, 3) };
        var slot = new Panel { Width = 29, Height = 32, Margin = new Padding(0) };
        slot.Controls.Add(clear);
        void Show()
        {
            Color c = DisplayColors.Parse(get());
            swatch.BackColor = c.IsEmpty ? _theme.ButtonBack : c;
            swatch.Text = c.IsEmpty ? "None" : "";
            swatch.ForeColor = _theme.DimText;
            swatch.FlatAppearance.BorderColor = _theme.Border;
            swatch.FlatAppearance.MouseOverBackColor = swatch.BackColor;
            clear.Visible = !c.IsEmpty;
        }
        swatch.Click += (_, _) =>
        {
            using var dialog = new ColorDialog { FullOpen = true, AnyColor = true, Color = DisplayColors.Parse(get()) is { IsEmpty: false } c ? c : Color.Orange };
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                set(DisplayColors.ToHex(dialog.Color));
                Show();
            }
        };
        clear.Click += (_, _) =>
        {
            set("");
            Show();
        };
        row.Controls.Add(swatch);
        row.Controls.Add(slot);
        Show();
        return row;
    }

    private static FlowLayoutPanel Line()
    {
        return new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 2) };
    }

    private static Label Small(string text)
    {
        return new Label { Text = text, AutoSize = true, Padding = new Padding(0, 7, 0, 0), Margin = new Padding(3, 0, 3, 0), Tag = "dim" };
    }

    private static NumericUpDown Number(int min, int max, int value, int width)
    {
        return new NumericUpDown { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), Width = width, Margin = new Padding(3, 4, 3, 3) };
    }

    // ---------------------------------------------------------------- Save

    private bool Apply()
    {
        _grid.EndEdit();
        var rules = new List<AlertRule>();
        foreach (DataGridViewRow row in _grid.Rows)
        {
            AlertRule r = ReadRow(row);
            if (r.Pattern.Length == 0)
            {
                continue;
            }
            if (r.Kind == AlertMatchKind.Capcode && !AlertRule.IsValidCapcodeList(r.Pattern))
            {
                ShowPage(true);
                _grid.CurrentCell = row.Cells[ColPattern];
                MessageBox.Show(this, $"\"{r.Pattern}\" is not a list of capcodes. Use digits, and ? for any digit, separated by commas " +
                                      "(for example 1234567, 12?????). To alert on text, set Alert on to Keyword.", Text);
                return false;
            }
            rules.Add(r);
        }
        Rules = rules;
        return true;
    }
}
