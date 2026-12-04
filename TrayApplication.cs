using System.Diagnostics;


namespace Daymark;

internal sealed partial class TrayApplication : ApplicationContext
{
    private readonly WorkStore store = new();
    private readonly ReportSettings settings = new();
    private string? openReportPeriod;
    private readonly NotifyIcon tray;
    private readonly Icon appIcon = AppTheme.LoadIcon();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 500 };
    private readonly Stopwatch elapsed = new();
    private readonly SegmentTracker segments = new();
    private TimeSpan restoredElapsed;
    private TimeSpan TotalElapsed => restoredElapsed + elapsed.Elapsed;
    private DateTimeOffset lastCheckpoint = DateTimeOffset.Now;
    private readonly ToolStripMenuItem status = new("Ready to focus") { Enabled = false };
    private readonly ToolStripMenuItem start = new("Start focus session");
    private readonly ToolStripMenuItem pause = new("Pause") { Enabled = false };
    private readonly ToolStripMenuItem stop = new("Stop session") { Enabled = false };
    private string? task;
    private string? accomplishment;
    private bool sessionPromptOpen;
    private DateTimeOffset startedAt;
    private bool isBreak;
    private int completedCount;
    private TimeSpan duration = TimeSpan.FromMinutes(25);
    private Form? reportWindow;

    public TrayApplication()
    {
        var menu = new ContextMenuStrip { Font = new Font("Segoe UI", 10), Padding = new Padding(4), ShowImageMargin = false };
        menu.Items.AddRange([status, new ToolStripSeparator(), start, pause, stop, new ToolStripSeparator()]);
        var reports = new ToolStripMenuItem("Reports");
        foreach (var period in new[] { "Today", "This week", "Previous week", "This month" })
            reports.DropDownItems.Add(period, null, (_, _) => ShowReport(period));
        menu.Items.Add(reports);
        var weekStart = new ToolStripMenuItem("Week starts on");
        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            var item = new ToolStripMenuItem(day.ToString()) { Checked = day == settings.WeekStartsOn };
            item.Click += (_, _) =>
            {
                try
                {
                    settings.SetWeekStart(day);
                    foreach (ToolStripMenuItem choice in weekStart.DropDownItems)
                        choice.Checked = choice == item;
                    if (reportWindow is { IsDisposed: false } && openReportPeriod is not null)
                        ShowReport(openReportPeriod);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    MessageBox.Show($"Could not save report settings. The previous day is still selected.\n\n{ex.Message}", "Daymark");
                }
            };
            weekStart.DropDownItems.Add(item);
        }
        menu.Items.Add(weekStart);
        AddCalendarMenu(menu);
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        tray = new NotifyIcon
        {
            Icon = appIcon, Text = "Daymark", ContextMenuStrip = menu, Visible = true
        };
        start.Click += (_, _) => StartFocus();
        pause.Click += (_, _) => TogglePause();
        stop.Click += (_, _) => StopSession();
        tray.DoubleClick += (_, _) => ShowReport("Today");
        timer.Tick += (_, _) => Tick();
        if (store.LoadError is null && store.Active is { } saved)
        {
            RestoreSession(saved);
            if (saved.ShouldResumeMeeting(DateTimeOffset.Now)) ResumeTracking();
        }
        UpdateControls();
        timer.Start();
        if (store.LoadError is not null) MessageBox.Show(store.LoadError, "Daymark storage error");
        if (settings.LoadError is not null) MessageBox.Show(settings.LoadError, "Daymark settings error");
        tray.ShowBalloonTip(5000, "Daymark", meeting is not null && elapsed.IsRunning
            ? "Your ongoing meeting has resumed. Its scheduled end is unchanged."
            : task is not null || isBreak
                ? "Your session was restored paused. Choose Resume from the tray menu to continue."
                : "Right-click the tray icon to start a focus session. Double-click for today's report.", ToolTipIcon.Info);
        _ = RestoreCalendarConnection();
    }

    private void StartFocus()
    {
        if (task is not null) return;
        using var dialog = new Form
        {
            Text = "What are you working on?", ClientSize = new Size(500, 244),
            StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false
        };
        AppTheme.Apply(dialog);
        var heading = AppTheme.Label("Make room for focused work", 20, true);
        heading.Location = new Point(24, 20);
        var label = AppTheme.Label("Choose a task. Give it your next 25 minutes.");
        label.Location = new Point(24, 67);
        var input = new ComboBox
        {
            Left = 24, Top = 108, Width = 452, MaxLength = 250, DropDownStyle = ComboBoxStyle.DropDown,
            MaxDropDownItems = 10, AutoCompleteMode = AutoCompleteMode.SuggestAppend,
            AutoCompleteSource = AutoCompleteSource.ListItems
        };
        input.Items.AddRange(store.RecentTasks.Take(10).Cast<object>().ToArray());
        var accept = new Button { Text = "Start focus", Left = 234, Top = 180, Width = 132, Enabled = false, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", Left = 378, Top = 180, Width = 98, DialogResult = DialogResult.Cancel };
        input.TextChanged += (_, _) => accept.Enabled = !string.IsNullOrWhiteSpace(input.Text);
        AppTheme.StyleButton(accept, true);
        AppTheme.StyleButton(cancel);
        input.AccessibleName = "Focus task";
        dialog.Controls.AddRange([heading, label, input, accept, cancel]);
        dialog.AcceptButton = accept;
        dialog.CancelButton = cancel;
        dialog.Shown += (_, _) => input.Focus();
        timer.Stop();
        DialogResult result;
        try { result = dialog.ShowDialog(); }
        finally { timer.Start(); }
        if (result != DialogResult.OK) return;
        var entered = input.Text.Trim();
        task = store.RecentTasks.FirstOrDefault(t => string.Equals(t, entered, StringComparison.OrdinalIgnoreCase)) ?? entered;
        startedAt = DateTimeOffset.Now;
        isBreak = false;
        duration = TimeSpan.FromMinutes(25);
        restoredElapsed = TimeSpan.Zero;
        segments.Restore(null, 0);
        elapsed.Restart();
        segments.Start(startedAt, 0);
        PersistProgress();
        UpdateControls();
    }

    private void TogglePause()
    {
        if (elapsed.IsRunning) PauseTracking("Paused");
        else ResumeTracking();
        PersistProgress();
        UpdateControls();
    }

    private void ResumeTracking()
    {
        if (!isBreak && task is not null) segments.Start(DateTimeOffset.Now, Math.Min(TotalElapsed.TotalSeconds, duration.TotalSeconds));
        elapsed.Start();
    }

    private void PauseTracking(string reason)
    {
        elapsed.Stop();
        if (!isBreak && task is not null)
            segments.Close(DateTimeOffset.Now, Math.Min(TotalElapsed.TotalSeconds, duration.TotalSeconds), reason, meeting?.End);
    }

    private ActiveSession? CaptureProgress(bool? isPaused = null) => task is not null || isBreak
        ? new ActiveSession(task, startedAt, Math.Min(TotalElapsed.TotalSeconds, duration.TotalSeconds),
            duration.TotalSeconds, isBreak, completedCount, meeting, interrupted, isPaused ?? !elapsed.IsRunning,
            isBreak ? null : segments.Snapshot(DateTimeOffset.Now, Math.Min(TotalElapsed.TotalSeconds, duration.TotalSeconds),
                elapsed.IsRunning ? "Running" : "Paused", meeting?.End))
        : null;

    private bool PersistProgress(bool? isPaused = null)
    {
        try
        {
            store.SaveProgress(CaptureProgress(isPaused));
            lastCheckpoint = DateTimeOffset.Now;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            PauseTracking("Storage error");
            UpdateControls();
            MessageBox.Show($"Could not preserve your session. It remains paused. Resume to retry; the app will not exit until it can save.\n\n{ex.Message}", "Daymark", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private bool SaveFocus(bool completed)
    {
        if (task is null) return true;
        PauseTracking(completed ? "Completed" : "Stopped");
        var endedAt = meeting is not null && DateTimeOffset.Now > meeting.End ? meeting.End : DateTimeOffset.Now;
        // Modal dialogs pump messages: suspend ticks so completion cannot re-enter.
        timer.Stop();
        sessionPromptOpen = true;
        try
        {
            accomplishment = PromptAccomplishment(task, accomplishment);
            store.Add(new WorkSession(task, startedAt, endedAt,
                Math.Min(TotalElapsed.TotalSeconds, duration.TotalSeconds), completed, accomplishment, meeting?.Id,
                segments.Snapshot(endedAt, TotalElapsed.TotalSeconds, "Stopped")), interrupted);
            task = null;
            accomplishment = null;
            if (reportWindow is { IsDisposed: false } && openReportPeriod is not null)
                ShowReport(openReportPeriod);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"Your session could not be saved. It remains paused; use Stop session to retry.\n\n{ex.Message}", "Daymark", MessageBoxButtons.OK, MessageBoxIcon.Error);
            UpdateControls();
            return false;
        }
        finally { sessionPromptOpen = false; timer.Start(); }
    }

    private static string? PromptAccomplishment(string taskName, string? previous)
    {
        using var dialog = new Form
        {
            Text = "What did you accomplish?", ClientSize = new Size(500, 230),
            StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false
        };
        var label = new Label
        {
            Text = $"{taskName}\r\nBrief accomplishment summary (optional):",
            Left = 16, Top = 16, Width = 468, Height = 44, AutoEllipsis = true
        };
        var input = new TextBox
        {
            Left = 16, Top = 66, Width = 468, Height = 100, Multiline = true,
            MaxLength = 1000, ScrollBars = ScrollBars.Vertical, Text = previous ?? ""
        };
        var save = new Button { Text = "Save session", Left = 268, Top = 186, Width = 110, DialogResult = DialogResult.OK };
        var skip = new Button { Text = "Skip blurb", Left = 388, Top = 186, Width = 96, DialogResult = DialogResult.Cancel };
        AppTheme.Apply(dialog);
        AppTheme.StyleButton(save, true);
        AppTheme.StyleButton(skip);
        input.AccessibleName = "Session accomplishment";
        dialog.Controls.AddRange([label, input, save, skip]);
        dialog.AcceptButton = save;
        dialog.CancelButton = skip;
        dialog.Shown += (_, _) => input.Focus();
        return dialog.ShowDialog() == DialogResult.OK && !string.IsNullOrWhiteSpace(input.Text)
            ? input.Text.Trim() : null;
    }

    private void StopSession()
    {
        if (meeting is not null) { FinishMeeting(false); return; }
        if (!isBreak && !SaveFocus(false)) return;
        if (isBreak)
        {
            try { store.SaveProgress(null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                elapsed.Stop();
                MessageBox.Show($"Could not stop the break. Retry Stop session.\n\n{ex.Message}", "Daymark");
                return;
            }
        }
        Reset();
    }

    private void Reset()
    {
        elapsed.Reset();
        restoredElapsed = TimeSpan.Zero;
        isBreak = false;
        task = null;
        segments.Restore(null, 0);
        UpdateControls();
    }

    private void Tick()
    {
        CalendarTick();
        if (meeting is not null)
        {
            if (DateTimeOffset.Now >= meeting.End && !meetingSaveFailed) FinishMeeting(true);
            if (elapsed.IsRunning && DateTimeOffset.Now - lastCheckpoint >= TimeSpan.FromSeconds(10)) PersistProgress();
            UpdateControls();
            return;
        }
        if (elapsed.IsRunning && TotalElapsed >= duration)
        {
            if (isBreak)
            {
                StopSession();
                if (isBreak) return;
                tray.ShowBalloonTip(10000, "Break finished", "Start a focus session from the tray menu to choose your next task.", ToolTipIcon.Info);
            }
            else if (SaveFocus(true))
            {
                completedCount++;
                isBreak = true;
                duration = TimeSpan.FromMinutes(completedCount % 4 == 0 ? 15 : 5);
                restoredElapsed = TimeSpan.Zero;
                segments.Restore(null, 0);
                elapsed.Restart();
                PersistProgress();
                tray.ShowBalloonTip(10000, "Focus complete", $"Work saved. Take a {duration.TotalMinutes:0}-minute break.", ToolTipIcon.Info);
            }
        }
        if (elapsed.IsRunning && DateTimeOffset.Now - lastCheckpoint >= TimeSpan.FromSeconds(10))
            PersistProgress();
        UpdateControls();
    }

    private void UpdateControls()
    {
        var active = task is not null || isBreak;
        start.Enabled = task is null;
        pause.Enabled = stop.Enabled = active;
        pause.Text = elapsed.IsRunning ? "Pause" : "Resume";
        var remaining = meeting is null ? duration - TotalElapsed : meeting.End - DateTimeOffset.Now;
        if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
        var text = meeting is not null
            ? SessionDisplay.MeetingStatus(meeting, elapsed.IsRunning, TotalElapsed, DateTimeOffset.Now)
            : active
                ? $"{(isBreak ? "Break" : "Focus")} {remaining:hh\\:mm\\:ss}{(elapsed.IsRunning ? "" : " (paused)")}"
                : "Ready to focus";
        status.Text = task is null ? text : $"{text} — {task}";
        if (elapsed.IsRunning)
        {
            var suffix = $" — {remaining:hh\\:mm\\:ss}";
            var title = isBreak ? "Break" : task ?? "Daymark";
            // Keep the tooltip within the native tray limit, preserving the countdown.
            var titleLimit = 63 - suffix.Length;
            if (title.Length > titleLimit)
                title = title[..(titleLimit - 1)] + "…";
            tray.Text = title + suffix;
        }
        else
        {
            tray.Text = "Daymark";
        }
    }

    private void ShowReport(string period)
    {
        reportWindow?.Close();
        openReportPeriod = period;
        var today = DateTime.Today;
        var from = period switch
        {
            "This week" => settings.StartOfWeek(today),
            "Previous week" => settings.StartOfWeek(today).AddDays(-7),
            "This month" => new DateTime(today.Year, today.Month, 1),
            _ => today
        };
        var until = period switch
        {
            "This week" or "Previous week" => from.AddDays(7),
            "This month" => from.AddMonths(1),
            _ => from.AddDays(1)
        };
        var sessions = store.Sessions.Where(s => s.StartedAt.LocalDateTime >= from && s.StartedAt.LocalDateTime < until).ToList();
        var progress = sessionPromptOpen ? store.Active : CaptureProgress();
        reportWindow = new ReportForm(period, from, until, settings.WeekStartsOn, sessions, ShowReport, progress);
        reportWindow.Show();
    }

    protected override void ExitThreadCore()
    {
        var wasPaused = !elapsed.IsRunning;
        PauseTracking("App closed");
        if ((task is not null || isBreak) && !PersistProgress(wasPaused)) return;
        calendarLifetime.Cancel();
        connectionWindow?.Close();
        calendar?.Dispose();
        timer.Stop();
        timer.Dispose();
        tray.Visible = false;
        tray.ContextMenuStrip?.Dispose();
        tray.Dispose();
        appIcon.Dispose();
        reportWindow?.Dispose();
        base.ExitThreadCore();
    }
}
