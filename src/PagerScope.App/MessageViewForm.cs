using System.Diagnostics;
using System.Text.RegularExpressions;
using PagerScope.Core;

namespace PagerScope.App;

// Shows one whole page: wrapped, selectable text with clickable links. Opened by double-clicking a page.
public sealed class MessageViewForm : Form
{
    private static readonly Regex UrlPattern = new(@"(https?://|www\.)[^\s<>""|]+", RegexOptions.IgnoreCase);

    // PagerView-POCSAG: alert = the alert the page set off (e.g. "3 Urgent, keyword \"FIRE\""), shown in the header.
    public MessageViewForm(PagerMessage m, string? label, Theme theme, IReadOnlyList<string>? others = null, string? alert = null)
    {
        Text = "Page from " + m.CapcodeText;
        Icon = Branding.AppIcon;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(640, 380);
        MinimumSize = new Size(360, 220);
        BackColor = theme.Back;
        ForeColor = theme.Text;
        Font = Theme.UiFont; // PagerView-POCSAG: bundled font
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };

        string header = $"{m.Time:yyyy-MM-dd HH:mm:ss}    {(m.FrequencyHz > 0 ? (m.FrequencyHz / 1e6).ToString("0.0000") + " MHz    " : "")}{(m.Protocol.Length > 0 ? m.Protocol + "    " : "")}Capcode {m.CapcodeText}"
            + (string.IsNullOrWhiteSpace(label) ? "" : "    " + label)
            + (m.RepairedWords > 0 ? $"    (weak signal: {m.RepairedWords} word{(m.RepairedWords == 1 ? "" : "s")} repaired)" : "");
        if (others != null && others.Count > 0)
        {
            header += $"\nAlso sent to {others.Count} more: " + string.Join(", ", others);
        }
        if (!string.IsNullOrEmpty(alert))
        {
            header += "\nAlert: " + alert;
        }
        // PagerView-POCSAG: as tall as the header lines need at the current text size (was 26 or 46 pixels).
        int headerLines = header.Split('\n').Length;
        var top = new Label { Text = header, Dock = DockStyle.Top, Height = headerLines * (Font.Height + 2) + 10, Padding = new Padding(8, 6, 8, 0), ForeColor = theme.DimText, UseMnemonic = false };

        string body = m.Text.Replace("<CR><LF>", "\n").Replace("<LF>", "\n").Replace("<CR>", "\n").Trim('\n');
        var box = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            WordWrap = true,
            DetectUrls = true,
            BorderStyle = BorderStyle.None,
            Font = UiFonts.Sans(12f), // PagerView-POCSAG: bundled font (was Consolas 11)
            BackColor = theme.GridBack,
            ForeColor = theme.Text,
            Text = body,
            ScrollBars = RichTextBoxScrollBars.Vertical,
        };
        box.LinkClicked += (_, e) => OpenLink(e.LinkText);
        // PagerView-POCSAG: colour the text itself too; some RichEdit versions give text set after ForeColor the
        // default black, which cannot be read on the dark theme.
        box.SelectAll();
        box.SelectionColor = theme.Text;
        box.Select(0, 0);
        var bodyPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8), BackColor = theme.GridBack };
        bodyPanel.Controls.Add(box);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        var close = new Button { Text = "Close", Width = 90, DialogResult = DialogResult.Cancel };
        var copy = new Button { Text = "Copy text", Width = 90 };
        copy.Click += (_, _) => Clipboard.SetText(box.SelectionLength > 0 ? box.SelectedText : body);
        buttons.Controls.Add(close);
        buttons.Controls.Add(copy);
        var links = UrlPattern.Matches(body).Select(x => x.Value.TrimEnd('.', ',', ')', '>')).Distinct().ToList();
        if (links.Count > 0)
        {
            var open = new Button { Text = links.Count == 1 ? "Open link" : $"Open first link", Width = 110 };
            open.Click += (_, _) => OpenLink(links[0]);
            var copyLink = new Button { Text = "Copy link", Width = 90 };
            copyLink.Click += (_, _) => Clipboard.SetText(links[0]);
            buttons.Controls.Add(open);
            buttons.Controls.Add(copyLink);
        }
        foreach (Button b in buttons.Controls.OfType<Button>())
        {
            b.AutoSize = true;
            b.MinimumSize = new Size(b.Width, 0);
            theme.Apply(b);
        }
        CancelButton = close;

        Controls.Add(bodyPanel);
        Controls.Add(buttons);
        Controls.Add(top);
    }

    private void OpenLink(string url)
    {
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            url = "https://" + url;
        }
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not open " + url + "\n" + ex.Message, Text);
        }
    }
}
