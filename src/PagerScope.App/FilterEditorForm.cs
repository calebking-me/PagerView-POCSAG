using System.Globalization;
using PagerScope.Core;

namespace PagerScope.App;

// Edits the favorite / ignore rules. Changes apply when Save is pressed.
public sealed class FilterEditorForm : Form
{
    private const string Favorite = "Favorite";
    private const string Ignore = "Ignore";
    private const string MonitorOnly = "Monitor only";
    private const string ByCapcode = "Capcode";
    private const string ByText = "Text";

    private const int ColExact = 4, ColLabel = 5;

    private readonly FilterSet _set;
    private readonly DataGridView _grid = new();

    public FilterEditorForm(FilterSet set, FilterRule? newRule = null)
    {
        _set = set;
        Text = "Favorites and ignore rules";
        Width = 1000;
        Height = 600;
        StartPosition = FormStartPosition.CenterParent;
        Font = UiFonts.Sans(9f); // PagerView-POCSAG: bundled font (was Segoe UI 9)

        var help = new Label
        {
            Dock = DockStyle.Top,
            Height = 70,
            UseMnemonic = false,
            Padding = new Padding(8, 6, 8, 0),
            Text = "Capcode rules: '?' matches any digit (12????? = every capcode starting with 12). " +
                   "Text rules: not case sensitive; join words with & to require all of them; '?' matches any one character; " +
                   "start with ^ for 'page starts with'; tick Exact for 'whole page is exactly this'. A capcode rule with text needs both.\n" +
                   "Works like PDW: the FIRST rule from the top that matches decides (use Move up / Move down). Ignore drops the page, " +
                   "Favorite puts it in the lower pane, Monitor only keeps it in the upper list with its label. New rules go to the top."
        };

        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = true;
        _grid.AllowUserToDeleteRows = true;
        _grid.RowHeadersWidth = 24;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.BackgroundColor = SystemColors.Window;
        var action = new DataGridViewComboBoxColumn { HeaderText = "Action", Width = 100, FlatStyle = FlatStyle.Flat };
        action.Items.AddRange(Favorite, Ignore, MonitorOnly);
        var kind = new DataGridViewComboBoxColumn { HeaderText = "Match on", Width = 80, FlatStyle = FlatStyle.Flat };
        kind.Items.AddRange(ByCapcode, ByText);
        _grid.Columns.Add(action);
        _grid.Columns.Add(kind);
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Capcode", Width = 100 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Text", Width = 260 });
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Exact", Width = 50, ToolTipText = "Match exact message: the whole page must be this text (PDW's setting)" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Label", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Hits", Width = 60, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Last hit", Width = 130, ReadOnly = true });
        _grid.DefaultValuesNeeded += (_, e) =>
        {
            e.Row.Cells[0].Value = Favorite;
            e.Row.Cells[1].Value = ByCapcode;
        };

        foreach (FilterRule r in set.Rules)
        {
            AddRow(r);
        }
        if (newRule != null)
        {
            int i = AddRow(newRule, atTop: true);
            _grid.CurrentCell = _grid.Rows[i].Cells[newRule.Kind == FilterKind.Capcode ? ColLabel : 3];
        }

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        var save = new Button { Text = "Save", Width = 90, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", Width = 90, DialogResult = DialogResult.Cancel };
        var delete = new Button { Text = "Delete selected", AutoSize = true };
        var dedupe = new Button { Text = "Remove duplicates", AutoSize = true };
        dedupe.Click += (_, _) => RemoveDuplicates();
        var up = new Button { Text = "Move up", AutoSize = true };
        var down = new Button { Text = "Move down", AutoSize = true };
        up.Click += (_, _) => MoveSelected(-1);
        down.Click += (_, _) => MoveSelected(+1);
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(save);
        buttons.Controls.Add(delete);
        buttons.Controls.Add(dedupe);
        buttons.Controls.Add(down);
        buttons.Controls.Add(up);
        delete.Click += (_, _) =>
        {
            foreach (DataGridViewRow row in _grid.SelectedRows)
            {
                if (!row.IsNewRow)
                {
                    _grid.Rows.Remove(row);
                }
            }
        };
        save.Click += (_, _) => Apply();
        Shown += (_, _) => MarkDuplicates();
        AcceptButton = save;
        CancelButton = cancel;

        Controls.Add(_grid);
        Controls.Add(buttons);
        Controls.Add(help);
    }

    private int AddRow(FilterRule r, bool atTop = false)
    {
        int i = atTop ? 0 : _grid.Rows.Count - (_grid.AllowUserToAddRows ? 1 : 0);
        _grid.Rows.Insert(i,
            r.Reject ? Ignore : r.MonitorOnly ? MonitorOnly : Favorite,
            r.Kind == FilterKind.Capcode ? ByCapcode : ByText,
            r.Capcode,
            r.Text,
            r.MatchExact,
            r.Label,
            r.Hits > 0 ? r.Hits.ToString(CultureInfo.InvariantCulture) : "",
            r.LastHit?.ToString("yyyy-MM-dd HH:mm:ss") ?? "");
        _grid.Rows[i].Tag = r;
        return i;
    }

    // Two rules are duplicates when they would match exactly the same pages. With "first match wins"
    // a later copy can never fire, so it is only clutter (the first one, and its place in the list, is kept).
    private string RowKey(DataGridViewRow row)
    {
        string action = row.Cells[0].Value as string ?? "";
        string kind = row.Cells[1].Value as string ?? "";
        string capcode = (row.Cells[2].Value as string ?? "").Trim();
        string text = System.Text.RegularExpressions.Regex.Replace((row.Cells[3].Value as string ?? "").Trim(), @"\s+", " ").ToUpperInvariant();
        bool exact = row.Cells[ColExact].Value is bool b && b;
        return $"{kind}|{capcode}|{text}|{exact}";
    }

    private List<DataGridViewRow> FindDuplicates()
    {
        var seen = new HashSet<string>();
        var dups = new List<DataGridViewRow>();
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.IsNewRow)
            {
                continue;
            }
            string key = RowKey(row);
            if (key == "||||False" || key.EndsWith("|||False"))
            {
                continue;
            }
            if (!seen.Add(key))
            {
                dups.Add(row);
            }
        }
        return dups;
    }

    private void MarkDuplicates()
    {
        _grid.EndEdit();
        List<DataGridViewRow> dups = FindDuplicates();
        foreach (DataGridViewRow row in _grid.Rows)
        {
            row.DefaultCellStyle.BackColor = Color.Empty;
            row.DefaultCellStyle.ForeColor = Color.Empty;
        }
        foreach (DataGridViewRow row in dups)
        {
            row.DefaultCellStyle.BackColor = Color.FromArgb(255, 235, 160);
            row.DefaultCellStyle.ForeColor = Color.Black;
        }
        Text = dups.Count == 0 ? "Favorites and ignore rules"
            : $"Favorites and ignore rules - {dups.Count} duplicate rule(s) marked yellow (they can never fire)";
    }

    private void RemoveDuplicates()
    {
        _grid.EndEdit();
        List<DataGridViewRow> dups = FindDuplicates();
        foreach (DataGridViewRow row in dups)
        {
            _grid.Rows.Remove(row);
        }
        MarkDuplicates();
        MessageBox.Show(this, dups.Count == 0 ? "No duplicate rules found." : $"Removed {dups.Count} duplicate rule(s). The first copy of each was kept. Press Save to keep this.", Text);
    }

    private void MoveSelected(int step)
    {
        _grid.EndEdit();
        if (_grid.CurrentRow == null || _grid.CurrentRow.IsNewRow)
        {
            return;
        }
        int from = _grid.CurrentRow.Index;
        int to = from + step;
        int last = _grid.Rows.Count - (_grid.AllowUserToAddRows ? 2 : 1);
        if (to < 0 || to > last)
        {
            return;
        }
        DataGridViewRow row = _grid.Rows[from];
        int col = _grid.CurrentCell?.ColumnIndex ?? 0;
        _grid.Rows.RemoveAt(from);
        _grid.Rows.Insert(to, row);
        _grid.ClearSelection();
        _grid.CurrentCell = _grid.Rows[to].Cells[col];
        _grid.Rows[to].Selected = true;
    }

    // True when the user added a new Ignore rule in this session of the editor.
    public bool AddedIgnoreRule { get; private set; }

    private void Apply()
    {
        _grid.EndEdit();
        var rules = new List<FilterRule>();
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.IsNewRow)
            {
                continue;
            }
            string capcode = (row.Cells[2].Value as string ?? "").Trim();
            string text = row.Cells[3].Value as string ?? "";
            if (capcode.Length == 0 && text.Length == 0)
            {
                continue;
            }
            FilterRule r = row.Tag as FilterRule ?? new FilterRule();
            r.Reject = (row.Cells[0].Value as string) == Ignore;
            r.MonitorOnly = (row.Cells[0].Value as string) == MonitorOnly;
            r.Kind = (row.Cells[1].Value as string) == ByText ? FilterKind.Text : FilterKind.Capcode;
            if (r.Kind == FilterKind.Capcode && capcode.Length == 0)
            {
                r.Kind = FilterKind.Text;
            }
            // Text typed into the Capcode column of a text rule (or letters in a capcode rule) belongs in Text.
            if (r.Kind == FilterKind.Text && text.Length == 0)
            {
                text = capcode;
                capcode = "";
            }
            else if (r.Kind == FilterKind.Capcode && capcode.Any(c => !char.IsDigit(c) && c != '?'))
            {
                r.Kind = FilterKind.Text;
                text = text.Length == 0 ? capcode : text;
                capcode = "";
            }
            if (r.Reject && row.Tag == null)
            {
                AddedIgnoreRule = true;
            }
            r.Capcode = capcode;
            r.Text = text;
            r.MatchExact = row.Cells[ColExact].Value is bool exact && exact;
            r.Label = row.Cells[ColLabel].Value as string ?? "";
            rules.Add(r);
        }
        _set.Rules.Clear();
        _set.Rules.AddRange(rules);
    }
}
