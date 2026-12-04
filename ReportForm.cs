namespace Daymark;

internal sealed class ReportForm : Form
{
    public ReportForm(string period, DateTime from, DateTime until, DayOfWeek weekStart,
        IReadOnlyList<WorkSession> sessions, Action<string> selectPeriod, ActiveSession? active = null)
    {
        Text = $"Daymark — {period}";
        ClientSize = new Size(1080, 740);
        MinimumSize = new Size(900, 600);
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
        cards.Controls.Add(Card($"{sessions.Sum(s => s.FocusSeconds) / 60:0.#} min", "Tracked time"));
        cards.Controls.Add(Card(sessions.Count(s => s.Completed && s.MeetingId is null).ToString(), "Completed pomodoros"));
        cards.Controls.Add(Card(sessions.Select(s => s.Task).Distinct(StringComparer.OrdinalIgnoreCase).Count().ToString(), "Tasks worked on"));
        layout.Controls.Add(cards, 0, 2);
        layout.Controls.Add(AppTheme.Label(sessions.Count == 0 ? "No work recorded yet — start a focus session from the tray." : "TIME BY TASK", 10, true), 0, 3);
        var totals = Grid("Task", "Tracked minutes", "Sessions");
        foreach (var group in sessions.GroupBy(s => s.Task, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Sum(s => s.FocusSeconds)))
            totals.Rows.Add(group.Key, $"{group.Sum(s => s.FocusSeconds) / 60:0.#}", group.Count());
        layout.Controls.Add(totals, 0, 4);
        var entries = SessionTimeline.Build(sessions, active)
            .Where(e => e.Session.StartedAt.LocalDateTime >= from && e.Session.StartedAt.LocalDateTime < until).ToList();
        var sessionNumbers = entries.GroupBy(e => e.Session).ToDictionary(g => g.Key, g => g.First().SessionNumber);
        var history = Grid("Session", "Started", "Task", "Minutes", "Result", "Accomplishment");
        history.Columns[0].FillWeight = 65;
        history.Columns[1].FillWeight = 90;
        history.Columns[2].FillWeight = 110;
        history.Columns[3].FillWeight = 55;
        history.Columns[4].FillWeight = 75;
        history.Columns[5].FillWeight = 240;
        history.Columns[5].DefaultCellStyle.Alignment = DataGridViewContentAlignment.TopLeft;
        foreach (var session in sessions.OrderByDescending(s => s.StartedAt))
            history.Rows.Add(sessionNumbers.TryGetValue(session, out var number)
                    ? $"{(session.MeetingId is null ? "Focus" : "Meeting")} {number}" : "—",
                session.StartedAt.LocalDateTime.ToString(period == "Today" ? "t" : "g"), session.Task,
                $"{session.FocusSeconds / 60:0.#}", session.MeetingId is not null ? "Meeting" : session.Completed ? "Completed" : "Partial",
                string.IsNullOrWhiteSpace(session.Accomplishment) ? "—" : session.Accomplishment);
        var views = new TabControl { Dock = DockStyle.Fill, AccessibleName = "Report detail view" };
        var timelineTab = new TabPage("Timeline") { BackColor = AppTheme.Background };
        var sessionsTab = new TabPage("Sessions") { BackColor = AppTheme.Background };
        var timeline = Grid("Start", "End", "Task", "Minutes", "Session / part", "Segment ended");
        foreach (var entry in entries)
        {
            var segment = entry.Segment;
            var format = period == "Today" ? "HH:mm:ss" : "MMM d HH:mm:ss";
            var row = timeline.Rows[timeline.Rows.Add(
                segment.StartedAt?.LocalDateTime.ToString(format) ?? "Unknown",
                segment.EndedAt?.LocalDateTime.ToString(format) ?? "Unknown",
                entry.Session.Task, $"{segment.Seconds / 60:0.#}",
                $"{(entry.Session.MeetingId is null ? "Focus" : "Meeting")} {entry.SessionNumber} · {entry.SegmentNumber}/{entry.SegmentCount}",
                segment.EndReason)];
            foreach (DataGridViewCell cell in row.Cells)
                cell.ToolTipText = $"{(entry.IsActive ? "In progress" : entry.Session.Completed ? "Completed" : "Stopped")} session · {entry.Session.FocusSeconds / 60:0.#} min total. " +
                    "Parts with the same session number belong to one session. Accomplishments appear once in the Sessions tab.";
        }
        timelineTab.Controls.Add(timeline);
        sessionsTab.Controls.Add(history);
        views.TabPages.AddRange([timelineTab, sessionsTab]);
        layout.Controls.Add(views, 0, 5);
        layout.Controls.Add(AppTheme.Label($"Totals: finished sessions · Timeline: includes active work · Weeks start {weekStart}"), 0, 6);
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
