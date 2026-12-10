using PagerScope.Core;

namespace PagerScope.App;

// "PagerView X is available": Update now / Skip this version / Later, with a download progress bar.
// DialogResult.OK means the zip is downloaded (ZipPath) and ready to install.
public sealed class UpdateForm : Form
{
    public string? ZipPath { get; private set; }
    public bool SkipThisVersion { get; private set; }

    private readonly ReleaseInfo _release;
    private readonly ProgressBar _bar = new() { Dock = DockStyle.Bottom, Height = 18, Visible = false };
    private readonly Label _status = new() { Dock = DockStyle.Bottom, Height = 24, Padding = new Padding(8, 4, 8, 0), UseMnemonic = false };
    private readonly Button _update = new() { Text = "Update now" };
    private readonly Button _skip = new() { Text = "Skip this version" };
    private readonly Button _later = new() { Text = "Later" };
    private CancellationTokenSource? _cts;

    public UpdateForm(ReleaseInfo release, Theme theme)
    {
        _release = release;
        Text = "PagerView update";
        Icon = Branding.AppIcon;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(560, 400);
        MinimumSize = new Size(420, 260);
        Font = Theme.UiFont; // PagerView-POCSAG: bundled font
        BackColor = theme.Back;
        ForeColor = theme.Text;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;

        string size = release.ZipSize > 0 ? $" ({release.ZipSize / 1048576.0:0} MB download)" : "";
        var top = new Label
        {
            Text = $"PagerView {release.VersionText} is available. You have {Branding.Version}.{size}\n" +
                   "Updating replaces the files in your PagerView folder and restarts it. Your settings, favorites and logs are kept.",
            AutoSize = true,
            Padding = new Padding(8, 8, 8, 6),
            UseMnemonic = false,
        };
        // Wraps to the window width and grows as tall as the text needs (no cut-off lines at any DPI).
        var topPanel = new Panel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        topPanel.Controls.Add(top);
        void FitTop() => top.MaximumSize = new Size(Math.Max(200, ClientSize.Width), 0);
        Resize += (_, _) => FitTop();
        Load += (_, _) => FitTop();
        var notes = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            BackColor = theme.GridBack,
            ForeColor = theme.Text,
            Text = string.IsNullOrWhiteSpace(release.Notes) ? "(No release notes.)" : PlainNotes(release.Notes),
        };
        var notesPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8), BackColor = theme.GridBack };
        notesPanel.Controls.Add(notes);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        buttons.Controls.Add(_later);
        buttons.Controls.Add(_skip);
        buttons.Controls.Add(_update);
        foreach (Button b in buttons.Controls.OfType<Button>())
        {
            b.AutoSize = true;
            b.MinimumSize = new Size(100, 0);
            theme.Apply(b);
        }
        _status.ForeColor = theme.DimText;
        AcceptButton = _update;

        _update.Click += async (_, _) => await UpdateNow();
        _skip.Click += (_, _) => { SkipThisVersion = true; DialogResult = DialogResult.Cancel; };
        _later.Click += (_, _) =>
        {
            if (_cts != null)
            {
                _cts.Cancel();
                return;
            }
            DialogResult = DialogResult.Cancel;
        };
        FormClosing += (_, e) =>
        {
            if (_cts != null && DialogResult != DialogResult.OK)
            {
                _cts.Cancel();
            }
        };

        Controls.Add(notesPanel);
        Controls.Add(_status);
        Controls.Add(_bar);
        Controls.Add(buttons);
        Controls.Add(topPanel);
    }

    // GitHub release notes are Markdown; show them as plain text (no ##, ** or backticks).
    private static string PlainNotes(string md)
    {
        var lines = md.Replace("\r\n", "\n").Split('\n').Select(l =>
        {
            string t = System.Text.RegularExpressions.Regex.Replace(l, @"^\s{0,3}#{1,6}\s*", "");
            t = t.Replace("**", "").Replace("__", "").Replace("`", "");
            t = System.Text.RegularExpressions.Regex.Replace(t, @"^(\s*)[-*]\s+", "$1•  ");
            t = System.Text.RegularExpressions.Regex.Replace(t, @"\[([^\]]+)\]\([^)]+\)", "$1");
            return t;
        });
        return string.Join("\r\n", lines).Trim();
    }

    private async Task UpdateNow()
    {
        if (string.IsNullOrEmpty(_release.ZipUrl))
        {
            MessageBox.Show(this, "This release has no PagerView zip attached yet, so it can't update itself.\nThe release page will open instead.", Text);
            Updater.OpenPage(_release.PageUrl);
            DialogResult = DialogResult.Cancel;
            return;
        }
        if (!Updater.CanWriteAppFolder())
        {
            MessageBox.Show(this,
                $"PagerView can't change the files in its folder:\n{Updater.AppFolder}\n\n" +
                "This happens in protected places like Program Files. Move the PagerView folder somewhere like C:\\PagerView, " +
                "or download the update yourself. The release page will open now.", Text);
            Updater.OpenPage(_release.PageUrl);
            DialogResult = DialogResult.Cancel;
            return;
        }

        _update.Enabled = false;
        _skip.Enabled = false;
        _later.Text = "Cancel";
        _bar.Visible = true;
        _cts = new CancellationTokenSource();
        var progress = new Progress<(long done, long total)>(p =>
        {
            int pct = p.total > 0 ? (int)Math.Min(100, p.done * 100 / p.total) : 0;
            _bar.Value = pct;
            _status.Text = p.total > 0
                ? $"Downloading... {p.done / 1048576.0:0.0} of {p.total / 1048576.0:0.0} MB"
                : $"Downloading... {p.done / 1048576.0:0.0} MB";
        });
        try
        {
            ZipPath = await Updater.DownloadAsync(_release, progress, _cts.Token);
            _status.Text = "Downloaded. Installing...";
            DialogResult = DialogResult.OK;
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Download cancelled.";
            Reset();
        }
        catch (Exception ex)
        {
            _status.Text = "Download failed: " + ex.Message;
            Reset();
        }
    }

    private void Reset()
    {
        _cts = null;
        _bar.Visible = false;
        _update.Enabled = true;
        _skip.Enabled = true;
        _later.Text = "Later";
    }
}
