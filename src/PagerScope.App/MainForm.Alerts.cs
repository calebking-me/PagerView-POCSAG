using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using PagerScope.Core;

namespace PagerScope.App;

// PagerView-POCSAG: the main window's side of the alerts, the CSV export, word wrap and the spectrum and
// waterfall colours (see docs/UI-AND-ALERTS.md). MainForm.cs calls these from the list and logging code.
public sealed partial class MainForm
{
    private int AlertLevelCount => Math.Clamp(_settings.AlertLevelCount, 1, 5);

    private AlertLevelSettings LevelSettings(int level) => _settings.AlertLevels[Math.Clamp(level, 1, _settings.AlertLevels.Count) - 1];

    // "3 Urgent", for the CSV files and the page window; "" when there is no alert.
    private string AlertText(int level)
    {
        if (level <= 0)
        {
            return "";
        }
        string name = LevelSettings(level).Name.Trim();
        return name.Length > 0 ? $"{level} {name}" : level.ToString(CultureInfo.InvariantCulture);
    }

    private bool AlertPlaysSound(int level) => level > 0 && !_settings.AlertSoundsMuted && LevelSettings(level).Sound != AlertLevelSettings.SoundNone;

    // The saved name of a frequency, or "" (the CSV Channel column).
    private string SavedName(double hz) => _settings.SavedFrequencies.FirstOrDefault(f => Math.Abs(f.Hz - hz) < 1000 && !string.IsNullOrWhiteSpace(f.Name))?.Name ?? "";

    // A page set off an alert: the sound, taskbar flash and pop-up of its level. Bold text, colour and highlight
    // are applied to the page's row by StyleRow.
    private void FireAlert(PagerMessage m, int level, AlertRule rule)
    {
        _alertCount++;
        AlertLevelSettings s = LevelSettings(level);
        if (!_settings.AlertSoundsMuted)
        {
            AlertSounds.Play(s, level);
        }
        if (s.FlashTaskbar)
        {
            WindowFlash.Flash(this);
        }
        if (s.PopUp)
        {
            ShowAlertPopup(m, level, s, rule.Describe());
        }
    }

    private void ShowAlertPopup(PagerMessage m, int level, AlertLevelSettings s, string rule, bool test = false)
    {
        if (_alertPopup == null || _alertPopup.IsDisposed)
        {
            _alertPopup = new AlertPopup(_theme);
            _alertPopup.ShowRequested += ShowInList;
        }
        _alertPopup.ShowAlert(m, level, s, rule, m.FrequencyHz > 0 ? ChannelName(m.FrequencyHz) : "", this, test);
    }

    // The pop-up's Show in list: PagerView to the front with the page's row selected.
    private void ShowInList(PagerMessage m)
    {
        if (WindowState == FormWindowState.Minimized)
        {
            ShowWindow(Handle, 9); // SW_RESTORE: back to normal or maximized, as it was
        }
        Activate();
        // A page grouped onto another page's row ("+N") is found through that row.
        Entry? entry = _all.LastOrDefault(e => ReferenceEquals(e.Message, m))
                       ?? _all.LastOrDefault(e => e.Others.Contains(m.CapcodeText) && SamePage.Similar(e.Message.Text, m.Text.Trim()));
        PagerMessage target = entry?.Message ?? m;
        foreach (DataGridView grid in new[] { _grid, _favGrid })
        {
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (!ReferenceEquals(row.Tag, target))
                {
                    continue;
                }
                grid.ClearSelection();
                grid.CurrentCell = row.Cells[ColMessage];
                row.Selected = true;
                try
                {
                    grid.FirstDisplayedScrollingRowIndex = row.Index;
                }
                catch (InvalidOperationException)
                {
                }
                grid.Focus();
                return;
            }
        }
        _statusText.Text = "That page is not in the lists now (cleared, or hidden by the search box or a View option).";
    }

    // Alerts > Test level N, and the Test buttons in the alert window (which pass the settings being edited).
    private void TestAlert(AlertLevelSettings s, int level)
    {
        string name = s.Name.Trim().Length > 0 ? s.Name.Trim() : "Level " + level;
        var m = new PagerMessage
        {
            Time = DateTime.Now,
            Protocol = "Test",
            Capcode = 1234567,
            Type = PageType.Alpha,
            Text = $"TEST of alert level {level} ({name}). No page was received: this is how a page that sets off this level is announced.",
        };
        AlertSounds.Play(s, level); // a test plays even while alert sounds are muted
        if (s.FlashTaskbar)
        {
            WindowFlash.Flash(this, 3);
        }
        if (s.PopUp)
        {
            ShowAlertPopup(m, level, s, "test", test: true);
        }
        _statusText.Text = AlertSounds.LastError != null ? "Could not play the alert sound: " + AlertSounds.LastError
            : s.Sound == AlertLevelSettings.SoundNone && !s.FlashTaskbar && !s.PopUp ? $"Alert level {level} ({name}) only changes how the page looks in the list."
            : $"Tested alert level {level} ({name})." + (_settings.AlertSoundsMuted && s.Sound != AlertLevelSettings.SoundNone ? " Alert sounds are muted (Alerts menu), so pages will not play it." : "");
    }

    // Alerts > Alert rules and levels, or a new rule from the list's right-click menu.
    private void EditAlerts(AlertRule? newRule)
    {
        using var editor = new AlertsForm(_settings.AlertRules, _settings.AlertLevels, AlertLevelCount, _theme, TestAlert, newRule);
        if (editor.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }
        _settings.AlertRules = editor.Rules;
        _settings.AlertLevels = editor.Levels;
        _settings.AlertLevelCount = editor.LevelCount;
        _settings.Save();
        RebuildGrid(); // rows that alerted already take the new colours
        int on = _settings.AlertRules.Count(r => r.Enabled);
        _statusText.Text = $"{on} alert rule{(on == 1 ? "" : "s")} switched on, {AlertLevelCount} alert level{(AlertLevelCount == 1 ? "" : "s")} in use.";
    }

    private ToolStripMenuItem BuildAlertsMenu()
    {
        var alerts = new ToolStripMenuItem("A&lerts");
        alerts.DropDownItems.Add(new ToolStripMenuItem("Alert rules and levels...", null, (_, _) => EditAlerts(null)) { Font = UiFonts.Sans(9.5f, FontStyle.Bold) });
        var mute = new ToolStripMenuItem("Mute alert sounds")
        {
            CheckOnClick = true,
            Checked = _settings.AlertSoundsMuted,
            AutoToolTip = false,
            ToolTipText = "Alerts still colour the list, flash the taskbar and show the pop-up; only the sounds stop.",
        };
        alerts.DropDown.ShowItemToolTips = true;
        mute.CheckedChanged += (_, _) =>
        {
            _settings.AlertSoundsMuted = mute.Checked;
            if (mute.Checked)
            {
                AlertSounds.Stop();
            }
        };
        alerts.DropDownItems.Add(mute);
        alerts.DropDownItems.Add(new ToolStripSeparator());
        var tests = new List<ToolStripMenuItem>();
        for (int i = 1; i <= 5; i++)
        {
            int level = i;
            var item = new ToolStripMenuItem("Test level " + level, null, (_, _) => TestAlert(LevelSettings(level), level));
            tests.Add(item);
            alerts.DropDownItems.Add(item);
        }
        alerts.DropDownOpening += (_, _) =>
        {
            mute.Checked = _settings.AlertSoundsMuted;
            for (int i = 0; i < tests.Count; i++)
            {
                string name = LevelSettings(i + 1).Name.Trim();
                tests[i].Text = $"Test level {i + 1}" + (name.Length > 0 ? $": {name}" : "");
                tests[i].Visible = i < AlertLevelCount;
            }
        };
        return alerts;
    }

    // View > Show long pages in full: the Message column wraps and each row grows to fit its page. Only the
    // rows on screen are measured, so long lists stay quick. Off: one line per page, as before.
    private void ApplyWrap()
    {
        foreach (DataGridView grid in new[] { _grid, _favGrid })
        {
            grid.Columns[ColMessage].DefaultCellStyle.WrapMode = _wrapMessages.Checked ? DataGridViewTriState.True : DataGridViewTriState.False;
            grid.AutoSizeRowsMode = _wrapMessages.Checked ? DataGridViewAutoSizeRowsMode.DisplayedCells : DataGridViewAutoSizeRowsMode.None;
        }
    }

    // View > Spectrum and waterfall colours. The window previews on the live displays; Cancel puts back the
    // saved colours.
    private void EditDisplayColors()
    {
        using var form = new DisplayColorsForm(_settings.DisplayColors, _theme, ApplyDisplayColors);
        if (form.ShowDialog(this) == DialogResult.OK)
        {
            _settings.DisplayColors = form.Result.Clone();
            _settings.Save();
        }
        ApplyDisplayColors(_settings.DisplayColors);
    }

    private void ApplyDisplayColors(DisplayColorSettings s)
    {
        (float T, Color C)[] stops = DisplayColors.Stops(s);
        foreach (WaterfallControl v in Views)
        {
            v.SpectrumLineColor = DisplayColors.Parse(s.SpectrumLine);
            v.SpectrumBackColor = DisplayColors.Parse(s.SpectrumBack);
            v.SpectrumFill = s.SpectrumFill;
            v.SetPalette(stops);
        }
        _scope.TraceColor = DisplayColors.Parse(s.ScopeTrace);
        _scope.Invalidate();
    }

    // File > Export the lists to CSV: the pages in both lists as the View options and the search box show them,
    // oldest first. A page grouped on one row lists the other capcodes in "Also sent to".
    private void ExportCsv()
    {
        // The same pages RebuildGrid puts in the lists (the newest MaxRows), less the greyed hidden ones.
        List<Entry> entries = _all.Skip(Math.Max(0, _all.Count - MaxRows)).Where(e => e.Hidden == null && Passes(e) && MatchesSearch(e)).ToList();
        if (entries.Count == 0)
        {
            MessageBox.Show(this, "There are no pages in the lists to export.", Text);
            return;
        }
        using var dialog = new SaveFileDialog
        {
            Title = "Export the lists to CSV",
            Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
            FileName = $"pagerview-export-{DateTime.Now:yyyy-MM-dd-HHmm}.csv",
        };
        if (Directory.Exists(_log.Folder))
        {
            dialog.InitialDirectory = _log.Folder;
        }
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }
        try
        {
            var text = new StringBuilder();
            text.Append(Csv.HeaderLine).Append("\r\n");
            foreach (Entry e in entries)
            {
                text.Append(Csv.PageLine(e.Message, SavedName(e.Message.FrequencyHz), e.Favorite?.Label ?? "", AlertText(e.AlertLevel), e.Others)).Append("\r\n");
            }
            File.WriteAllText(dialog.FileName, text.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            _statusText.Text = $"Exported {entries.Count} pages to {dialog.FileName}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not export the pages:\n" + ex.Message, Text);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);
}
