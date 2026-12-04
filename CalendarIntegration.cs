using System.Text.Json;

namespace Daymark;

internal sealed partial class TrayApplication
{
    private OutlookCalendar? calendar;
    private readonly CancellationTokenSource calendarLifetime = new();
    private List<CalendarMeeting> meetings = [];
    private DateTimeOffset nextCalendarPoll, lastCalendarSync;
    private bool polling, connecting, meetingSaveFailed;
    private bool signInRequiredNotified;
    private CalendarMeeting? meeting;
    private ActiveSession? interrupted;
    private readonly ToolStripMenuItem calendarStatus = new("Not connected") { Enabled = false };
    private readonly ToolStripMenuItem connectCalendar = new("Connect Microsoft 365…");
    private readonly ToolStripMenuItem disconnectCalendar = new("Disconnect") { Enabled = false };
    private Form? connectionWindow;

    private void AddCalendarMenu(ContextMenuStrip menu)
    {
        var item = new ToolStripMenuItem("Outlook calendar");
        item.DropDownItems.AddRange([calendarStatus, connectCalendar, disconnectCalendar]);
        connectCalendar.Click += async (_, _) => await ConnectCalendar();
        disconnectCalendar.Click += async (_, _) =>
        {
            var source = calendar;
            if (source is null) return;
            disconnectCalendar.Enabled = false;
            connectCalendar.Enabled = false;
            try
            {
                await source.SignOutAsync(calendarLifetime.Token);
                calendar = null;
                source.Dispose();
                meetings.Clear();
                calendarStatus.Text = "Disconnected · saved sign-in removed";
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
            { MessageBox.Show("Could not remove saved sign-in. Please retry Disconnect.\n\n" + ex.Message, "Daymark"); }
            finally
            {
                disconnectCalendar.Enabled = calendar is not null;
                connectCalendar.Enabled = true;
            }
        };
        menu.Items.Add(item);
    }

    private async Task RestoreCalendarConnection()
    {
        if (Microsoft365Registration.ClientId is not { } clientId) return;
        connecting = true;
        connectCalendar.Enabled = false;
        calendarStatus.Text = "Checking saved sign-in…";
        OutlookCalendar? candidate = null;
        try
        {
            candidate = new OutlookCalendar(clientId);
            if (!await candidate.TryRestoreAsync(calendarLifetime.Token))
            { calendarStatus.Text = "Not connected"; return; }
            calendarLifetime.Token.ThrowIfCancellationRequested();
            calendar = candidate;
            candidate = null;
            calendarStatus.Text = "Reconnecting…";
            disconnectCalendar.Enabled = true;
            // Polling silently refreshes tokens; temporary network failures retain the cached connection.
            nextCalendarPoll = DateTimeOffset.MinValue;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        { calendarStatus.Text = "Saved sign-in unavailable · choose Connect"; }
        finally
        {
            candidate?.Dispose();
            connecting = false;
            connectCalendar.Enabled = true;
        }
    }

    private async Task ConnectCalendar()
    {
        if (connecting) return;
        var clientId = Microsoft365Registration.ClientId;
        if (clientId is null)
        {
            MessageBox.Show("Outlook sign-in isn't configured in this build. Contact the Daymark publisher for an updated build.",
                "Connect Outlook", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        connecting = true;
        connectCalendar.Enabled = false;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(calendarLifetime.Token);
        var cancellation = cancel.Token;
        using var dialog = new Form { Text = "Connect Outlook", ClientSize = new Size(560, 360),
            StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false };
        connectionWindow = dialog;
        AppTheme.Apply(dialog);
        var heading = AppTheme.Label("Connect your work calendar", 18, true);
        heading.Location = new Point(24, 20);
        var instructions = new TextBox { Left = 24, Top = 76, Width = 510, Height = 205,
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, AccessibleName = "Microsoft sign-in instructions",
            Text = "Opening Microsoft sign-in in your browser…" };
        var button = new Button { Text = "Retry sign-in", Left = 374, Top = 300, Width = 160, Visible = false };
        var cancelButton = new Button { Text = "Cancel", Left = 24, Top = 300, Width = 100 };
        AppTheme.StyleButton(button, true);
        AppTheme.StyleButton(cancelButton);
        cancelButton.Click += (_, _) => dialog.Close();
        dialog.CancelButton = cancelButton;
        dialog.Controls.AddRange([heading, instructions, button, cancelButton]);
        async Task StartSignIn()
        {
            if (!button.Enabled || cancellation.IsCancellationRequested) return;
            button.Enabled = false;
            button.Visible = false;
            instructions.Text = "Opening Microsoft sign-in in your browser. Complete sign-in there, then return to Daymark. Keep this window open.";
            OutlookCalendar? candidate = null;
            try
            {
                candidate = new OutlookCalendar(clientId);
                await candidate.SignInAsync(cancellation);
                if (!dialog.IsDisposed)
                {
                    instructions.Text = "Signed in. Loading your calendar…";
                }
                var initial = await candidate.ReadAsync(DateTimeOffset.Now, cancellation);
                cancellation.ThrowIfCancellationRequested();
                calendar?.Dispose();
                calendar = candidate; candidate = null;
                meetings = initial;
                lastCalendarSync = DateTimeOffset.Now;
                nextCalendarPoll = lastCalendarSync.AddSeconds(30);
                calendarStatus.Text = "Connected · calendar synced";
                disconnectCalendar.Enabled = true;
                dialog.Close();
            }
            catch (OperationCanceledException)
            { if (!cancellation.IsCancellationRequested && !dialog.IsDisposed) instructions.Text = "Microsoft 365 timed out. Choose Retry sign-in to try again."; }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException or JsonException)
            { if (!dialog.IsDisposed) instructions.Text = ex.Message; }
            finally
            {
                candidate?.Dispose();
                if (!dialog.IsDisposed)
                {
                    button.Enabled = true;
                    button.Visible = true;
                    cancelButton.Text = "Close";
                }
            }
        }
        button.Click += async (_, _) => await StartSignIn();
        // The tray action already expresses intent to sign in; no second confirmation click.
        dialog.Shown += async (_, _) => await StartSignIn();
        dialog.FormClosing += (_, _) => cancel.Cancel();
        // Modeless: the scheduled meeting-end prompt must still work during sign-in.
        var closed = new TaskCompletionSource();
        dialog.FormClosed += (_, _) => closed.TrySetResult();
        dialog.Show();
        await closed.Task;
        connectionWindow = null;
        connecting = false;
        connectCalendar.Enabled = true;
    }

    private void RestoreSession(ActiveSession saved)
    {
        elapsed.Reset();
        task = saved.Task; startedAt = saved.StartedAt;
        restoredElapsed = TimeSpan.FromSeconds(saved.ElapsedSeconds);
        duration = TimeSpan.FromSeconds(saved.DurationSeconds);
        isBreak = saved.IsBreak; completedCount = saved.CompletedCount;
        meeting = saved.Meeting; interrupted = saved.Interrupted;
        segments.Restore(saved.Segments, saved.ElapsedSeconds);
    }

    private void CalendarTick()
    {
        var now = DateTimeOffset.Now;
        if (calendar is not null && !polling && now >= nextCalendarPoll) _ = PollCalendar();
        if (meeting is not null || calendar is null || now - lastCalendarSync > TimeSpan.FromMinutes(2)) return;
        var due = CalendarMeeting.Due(meetings, now, store.Sessions.Where(s => s.MeetingId is not null).Select(s => s.MeetingId!));
        if (due is null) return;
        PauseTracking("Meeting started");
        var previous = CaptureProgress(true);
        var next = new ActiveSession(due.Title, now, 0, (due.End - now).TotalSeconds, false, completedCount, due, previous);
        try { store.SaveProgress(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Disable automatic retries to avoid repeated modal error prompts.
            calendar?.Dispose(); calendar = null; meetings.Clear();
            calendarStatus.Text = "Storage error · reconnect to retry";
            MessageBox.Show($"Could not start the meeting. Your previous session is paused.\n\n{ex.Message}", "Daymark");
            return;
        }
        RestoreSession(next);
        meetingSaveFailed = false;
        ResumeTracking();
        tray.ShowBalloonTip(5000, "Meeting started", due.Title + " · previous session paused", ToolTipIcon.Info);
    }

    private async Task PollCalendar()
    {
        polling = true;
        var source = calendar!;
        try
        {
            var updated = await source.ReadAsync(DateTimeOffset.Now, calendarLifetime.Token);
            if (calendar != source) return;
            meetings = updated;
            lastCalendarSync = DateTimeOffset.Now;
            calendarStatus.Text = "Connected · synced " + lastCalendarSync.ToString("t");
            signInRequiredNotified = false;
            if (!sessionPromptOpen && meeting is not null && updated.FirstOrDefault(m => m.Id == meeting.Id) is { } changed)
            {
                meeting = changed;
                duration = TimeSpan.FromSeconds(Math.Max(TotalElapsed.TotalSeconds, Math.Max(1, (changed.End - startedAt).TotalSeconds)));
            }
        }
        catch (CalendarSignInRequiredException)
        {
            if (calendar == source)
            {
                calendarStatus.Text = "Sign-in required · choose Connect";
                if (!signInRequiredNotified)
                    tray.ShowBalloonTip(5000, "Outlook needs sign-in", "Choose Connect Microsoft 365 from the tray menu to reconnect.", ToolTipIcon.Info);
                signInRequiredNotified = true;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException or OperationCanceledException or ObjectDisposedException)
        { if (calendar == source) calendarStatus.Text = "Sync failed · retrying (reconnect if sign-in expired)"; }
        finally { polling = false; nextCalendarPoll = DateTimeOffset.Now.AddSeconds(30); }
    }

    private void FinishMeeting(bool completed)
    {
        var previous = interrupted;
        if (!SaveFocus(completed)) { meetingSaveFailed = true; return; }
        meeting = null; interrupted = null; meetingSaveFailed = false;
        Reset();
        if (previous is not null) RestoreSession(previous);
        UpdateControls();
        tray.ShowBalloonTip(5000, "Meeting saved", previous is null ? "Ready for your next task." : "Your previous session is paused. Choose Resume when ready.", ToolTipIcon.Info);
    }
}
