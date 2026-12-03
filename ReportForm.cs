namespace DailyLogger;

internal sealed class ReportForm : Form
{
    public ReportForm(string period, DateTime from, DateTime until, DayOfWeek weekStart,
        IReadOnlyList<WorkSession> sessions, Action<string> selectPeriod)
    {
        Text = $"DailyLogger — {period}";
        ClientSize = new Size(900, 680);
        MinimumSize = new Size(720, 560);
        StartPosition = FormStartPosition.CenterScreen;
        AppTheme.Apply(this);
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(28), ColumnCount = 1, RowCount = 7
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var height in new[] { 42, 42, 104, 32 })
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        var heading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
        heading.Controls.Add(AppTheme.Label("Your focus, at a glance", 22, true), 0, 0);
        var picker = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Report period" };
        picker.Items.AddRange(["Today", "This week", "Previous week", "This month"]);
        picker.SelectedItem = period;
        picker.SelectedIndexChanged += (_, _) => selectPeriod((string)picker.SelectedItem!);
        heading.Controls.Add(picker, 1, 0);
        layout.Controls.Add(heading, 0, 0);
        layout.Controls.Add(AppTheme.Label($"{period}  ·  {from:MMM d, yyyy} – {until.AddDays(-1):MMM d, yyyy}"), 0, 1);
        var cards = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
        for (var i = 0; i < 3; i++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
        cards.Controls.Add(Card($"{sessions.Sum(s => s.FocusSeconds) / 60:0.#} min", "Focused time"));
        cards.Controls.Add(Card(sessions.Count(s => s.Completed).ToString(), "Completed sessions"));
        cards.Controls.Add(Card(sessions.Select(s => s.Task).Distinct(StringComparer.OrdinalIgnoreCase).Count().ToString(), "Tasks worked on"));
        layout.Controls.Add(cards, 0, 2);
        layout.Controls.Add(AppTheme.Label(sessions.Count == 0 ? "No work recorded yet — start a focus session from the tray." : "TIME BY TASK", 10, true), 0, 3);
        var totals = Grid("Task", "Focused minutes", "Sessions");
        foreach (var group in sessions.GroupBy(s => s.Task, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Sum(s => s.FocusSeconds)))
            totals.Rows.Add(group.Key, $"{group.Sum(s => s.FocusSeconds) / 60:0.#}", group.Count());
        layout.Controls.Add(totals, 0, 4);
        var history = Grid("Session history", "Task", "Minutes", "Result", "Accomplishment");
        history.Columns[0].FillWeight = 90;
        history.Columns[1].FillWeight = 110;
        history.Columns[2].FillWeight = 55;
        history.Columns[3].FillWeight = 75;
        history.Columns[4].FillWeight = 240;
        history.Columns[4].DefaultCellStyle.Alignment = DataGridViewContentAlignment.TopLeft;
        foreach (var session in sessions.OrderByDescending(s => s.StartedAt))
            history.Rows.Add(session.StartedAt.LocalDateTime.ToString(period == "Today" ? "t" : "g"), session.Task,
                $"{session.FocusSeconds / 60:0.#}", session.Completed ? "Completed" : "Partial",
                string.IsNullOrWhiteSpace(session.Accomplishment) ? "—" : session.Accomplishment);
        layout.Controls.Add(history, 0, 5);
        layout.Controls.Add(AppTheme.Label($"Grouped by local start date  ·  Weeks start {weekStart}"), 0, 6);
        Controls.Add(layout);
    }

    private static Control Card(string value, string caption)
    {
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
            BackColor = Color.White, Padding = new Padding(16, 8, 12, 8), Margin = new Padding(0, 0, 12, 12) };
        var number = AppTheme.Label(value, 23, true);
        number.ForeColor = AppTheme.Accent;
        number.Margin = new Padding(0);
        panel.Controls.Add(number);
        panel.Controls.Add(AppTheme.Label(caption));
        return panel;
    }

    private static DataGridView Grid(params string[] columns)
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill, BackgroundColor = Color.White, BorderStyle = BorderStyle.None,
            ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
            AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells, EnableHeadersVisualStyles = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            GridColor = AppTheme.Background, Margin = new Padding(0, 0, 0, 12)
        };
        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = Color.FromArgb(230, 237, 242),
            ForeColor = AppTheme.Ink, Padding = new Padding(8), Font = new Font("Segoe UI", 10, FontStyle.Bold) };
        grid.DefaultCellStyle = new DataGridViewCellStyle { ForeColor = AppTheme.Ink, Padding = new Padding(8, 6, 8, 6),
            SelectionBackColor = Color.FromArgb(216, 239, 237), SelectionForeColor = AppTheme.Ink, WrapMode = DataGridViewTriState.True };
        foreach (var column in columns) grid.Columns.Add(column, column);
        return grid;
    }
}
