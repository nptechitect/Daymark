using Daymark;
using System.Text.Json;

public sealed class RegressionChecks
{
[Xunit.Fact]
public async Task ExistingPersistenceAndAuthenticationChecks()
{
var directory = Path.Combine(Path.GetTempPath(), "DaymarkChecks-" + Guid.NewGuid());
Directory.CreateDirectory(directory);
var path = Path.Combine(directory, "sessions.json");
void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

var now = DateTimeOffset.Now;
Check(Microsoft365Registration.NormalizeClientId(null) is null &&
    Microsoft365Registration.NormalizeClientId("YOUR-PUBLISHER-CLIENT-ID") is null &&
    Microsoft365Registration.NormalizeClientId(Guid.Empty.ToString()) is null,
    "Unconfigured publisher builds cannot start sign-in with placeholder IDs");
using (var publisherCalendar = new OutlookCalendar("3D750902-2304-456A-B1CD-3C04F4A0D118"))
    Check(publisherCalendar.ClientId == "3d750902-2304-456a-b1cd-3c04f4a0d118" &&
        new Uri(Microsoft365Registration.Authority).AbsolutePath == "/organizations",
        "Publisher registration accepts work accounts without a customer tenant ID");
// A 10-minute focus segment, a 30-minute meeting, then the remaining 15 minutes.
var timelineStart = new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.FromHours(-5));
var ticketSegments = new SegmentTracker();
ticketSegments.Start(timelineStart, 0);
var checkpoint = ticketSegments.Snapshot(timelineStart.AddMinutes(5), 300, "Running");
Check(checkpoint.Count == 1 && checkpoint[0].Seconds == 300, "Checkpoint captures running work for recovery");
ticketSegments.Close(timelineStart.AddMinutes(10), 600, "Meeting started");
var interruptedParts = ticketSegments.Snapshot(timelineStart.AddMinutes(40), 600, "Paused");
Check(interruptedParts.Count == 1 && interruptedParts[0].Seconds == 600,
    "Checkpoint doesn't split a segment, and meeting time isn't attributed to paused focus");
ticketSegments.Start(timelineStart.AddMinutes(40), 600);
ticketSegments.Close(timelineStart.AddMinutes(55), 1500, "Completed");
var ticketParts = ticketSegments.Snapshot(timelineStart.AddMinutes(56), 1500, "Completed");
var ticketWork = new WorkSession("Ticket Handling", timelineStart, timelineStart.AddMinutes(55), 1500, true,
    "Handled tickets", Segments: ticketParts);
var auditWork = new WorkSession("Account Audit", timelineStart.AddMinutes(10), timelineStart.AddMinutes(40), 1800, true,
    MeetingId: "audit-occurrence", Segments: [new(timelineStart.AddMinutes(10), timelineStart.AddMinutes(40), 1800, "Completed")]);
var splitTimeline = SessionTimeline.Build([ticketWork, auditWork]);
Check(splitTimeline.Count == 3 && splitTimeline[0].Session.Task == "Ticket Handling" &&
    splitTimeline[1].Session.Task == "Account Audit" && splitTimeline[2].Session.Task == "Ticket Handling",
    "Timeline displays focus / meeting / resumed focus in chronological order");
Check(splitTimeline[0].SessionNumber == splitTimeline[2].SessionNumber &&
    ticketParts.Sum(s => s.Seconds) == 1500 && ticketParts[0].EndedAt == auditWork.StartedAt &&
    ticketParts[1].StartedAt == auditWork.EndedAt,
    "Split blocks remain linked to one 25-minute session without overlapping the meeting");
var segmentStorePath = Path.Combine(directory, "segments.json");
var segmentStore = new WorkStore(segmentStorePath);
segmentStore.Add(ticketWork);
Check(new WorkStore(segmentStorePath).Sessions[0].Segments!.SequenceEqual(ticketParts), "Finished segment boundaries survive reload");
var ticketRecovery = new ActiveSession("Ticket Handling", timelineStart, 600, 1500, false, 0,
    IsPaused: true, Segments: interruptedParts);
segmentStore.SaveProgress(new ActiveSession("Account Audit", auditWork.StartedAt, 900, 1800, false, 0,
    new("audit-occurrence", "Account Audit", auditWork.StartedAt, auditWork.EndedAt), ticketRecovery));
Check(new WorkStore(segmentStorePath).Active!.Interrupted!.Segments!.SequenceEqual(interruptedParts),
    "Interrupted focus preserves its segments across restart during a meeting");
var liveTimeline = SessionTimeline.Build([], segmentStore.Active);
Check(liveTimeline.Any(e => e.IsActive && e.Session.Task == "Ticket Handling" && e.Segment.Seconds == 600),
    "Interrupted focus is visible in timeline before its logical session finishes");
File.Delete(segmentStorePath);
var crashTracker = new SegmentTracker();
crashTracker.Restore(checkpoint, 300);
crashTracker.Start(timelineStart.AddMinutes(20), 300);
crashTracker.Close(timelineStart.AddMinutes(25), 600, "App closed");
var recoveredParts = crashTracker.Snapshot(timelineStart.AddMinutes(30), 600, "Paused");
Check(recoveredParts.Count == 2 && recoveredParts.Sum(s => s.Seconds) == 600 &&
    recoveredParts[1].StartedAt == timelineStart.AddMinutes(20), "Restart creates a new block without filling closed-app time");
var legacyTracker = new SegmentTracker();
legacyTracker.Restore(null, 600);
Check(legacyTracker.Snapshot(now, 600, "Paused")[0].StartedAt is null &&
    SessionTimeline.Build([new WorkSession("Legacy", now, now.AddMinutes(25), 1500, true)])[0].Segment.StartedAt is null,
    "Legacy timings stay unknown instead of fabricating interruption-free work");
var legacy = new WorkSession("Existing task", now.AddDays(-1), now, 123, false);
File.WriteAllText(path, JsonSerializer.Serialize(new[] { new { legacy.Task, legacy.StartedAt, legacy.EndedAt, legacy.FocusSeconds, legacy.Completed } }));
var store = new WorkStore(path);
Check(store.Sessions.Count == 1 && store.RecentTasks[0] == "Existing task", "Legacy history migration");
Check(store.Sessions[0].Accomplishment is null, "Legacy sessions without a blurb remain readable");
var active = new ActiveSession("New task", now, 317.5, 1500, false, 2);
store.SaveProgress(active);
store = new WorkStore(path);
Check(store.Active == active && store.Sessions.Count == 1, "Restore exact task, elapsed time, duration and cycle count");
Check(store.RecentTasks[0] == "New task", "Task remembered before completion");
for (var i = 0; i < 12; i++) store.SaveProgress(active with { Task = "Task " + i });
store.SaveProgress(active with { Task = "TASK 11" });
store = new WorkStore(path);
Check(store.RecentTasks.Count == 10 && store.RecentTasks[0] == "TASK 11" && store.RecentTasks[1] == "Task 10", "Recent tasks bounded, ordered and deduplicated ignoring case");
var blurb = "Fixed the report boundary.\r\nVerified weekend work — ready for review.";
store.Add(new WorkSession("TASK 11", now, now, 317.5, false, blurb));
store = new WorkStore(path);
Check(store.Active is null && store.Sessions.Count == 2, "Completion clears recovery atomically without losing history");
Check(store.Sessions[1].Accomplishment == blurb, "Partial session blurb survives reload with newlines and Unicode");
store.Add(new WorkSession("Completed task", now, now, 1500, true, "Shipped the fix."));
store = new WorkStore(path);
Check(store.Sessions[2].Accomplishment == "Shipped the fix." && store.Sessions[2].Completed,
    "Completed session retains its accomplishment");
Check(store.Sessions[0] == legacy, "Saving blurbs preserves existing session history");
var breakState = new ActiveSession(null, now, 20, 300, true, 3);
store.SaveProgress(breakState);
Check(new WorkStore(path).Active == breakState, "Break recovery");
store.SaveProgress(null);
Check(new WorkStore(path).Active is null, "Stopped break does not return");
var meeting = new CalendarMeeting("occurrence-1", "Weekly planning", now, now.AddHours(1));
var pausedMeetingText = SessionDisplay.MeetingStatus(meeting, false, TimeSpan.FromMinutes(12), now);
Check(pausedMeetingText == SessionDisplay.MeetingStatus(meeting, false, TimeSpan.FromMinutes(12), now.AddSeconds(30)) &&
    pausedMeetingText.Contains("tracked 00:12:00 (paused)"), "Paused meeting display stays stationary as wall-clock time passes");
var runningMeetingText = SessionDisplay.MeetingStatus(meeting, true, TimeSpan.FromMinutes(12), now);
Check(!runningMeetingText.Contains("paused") &&
    runningMeetingText != SessionDisplay.MeetingStatus(meeting, true, TimeSpan.FromMinutes(12), now.AddSeconds(30)),
    "Running meeting shows a live scheduled-end countdown without a paused label");
Check(SessionDisplay.MeetingStatus(meeting, true, TimeSpan.Zero, meeting.End.AddSeconds(1)).EndsWith("00:00:00"),
    "Overdue meeting countdown never displays negative time");
var meetingState = new ActiveSession(meeting.Title, now, 90, 3600, false, 2, meeting, active);
Check(meetingState.ShouldResumeMeeting(now.AddMinutes(10)), "Running meeting resumes after reopening before scheduled end");
Check(!meetingState.ShouldResumeMeeting(meeting.End) && !meetingState.ShouldResumeMeeting(meeting.Start.AddSeconds(-1)),
    "Only an ongoing meeting auto-resumes, not an expired or future one");
Check(!(meetingState with { IsPaused = true }).ShouldResumeMeeting(now.AddMinutes(10)),
    "An explicitly paused meeting stays paused after restarting");
Check(!active.ShouldResumeMeeting(now) && !breakState.ShouldResumeMeeting(now),
    "Ordinary focus and breaks still restore paused");
store.SaveProgress(meetingState);
store = new WorkStore(path);
Check(store.Active == meetingState, "Meeting end and interrupted focus survive restart together");
store.SaveProgress(meetingState with { IsPaused = true });
Check(new WorkStore(path).Active is { IsPaused: true } pausedMeeting && !pausedMeeting.ShouldResumeMeeting(now.AddMinutes(10)),
    "Explicit meeting pause survives persistence");
store.Add(new WorkSession(meeting.Title, now, meeting.End, 600, true, "Agreed priorities", meeting.Id), active);
store = new WorkStore(path);
Check(store.Active == active && store.Sessions.Last().MeetingId == meeting.Id,
    "Meeting completion atomically restores interrupted focus and records occurrence ID");
var later = new CalendarMeeting("occurrence-2", "Next meeting", now.AddMinutes(30), now.AddHours(2));
Check(CalendarMeeting.Due([later, meeting], now.AddMinutes(40), []) == meeting, "Overlaps choose earliest start deterministically");
Check(CalendarMeeting.Due([meeting, later], now.AddMinutes(40), [meeting.Id]) == later, "Handled occurrence does not restart");
Check(CalendarMeeting.Due([meeting], meeting.End, []) is null, "End boundary is exclusive");
Check(CalendarMeeting.Due([later], now, []) is null, "Future meetings cannot start early");
using (var page = JsonDocument.Parse("""
{"value":[
 {"id":"utc","subject":"Planning","start":{"dateTime":"2026-12-03T15:00:00.0000000"},"end":{"dateTime":"2026-12-03T16:00:00.0000000"},"isCancelled":false,"isAllDay":false,"responseStatus":{"response":"accepted"},"showAs":"busy"},
 {"id":"cancelled","isCancelled":true},
 {"id":"all-day","isCancelled":false,"isAllDay":true},
 {"id":"declined","isCancelled":false,"isAllDay":false,"responseStatus":{"response":"declined"}},
 {"id":"free","isCancelled":false,"isAllDay":false,"responseStatus":{"response":"accepted"},"showAs":"free"}
]}
"""))
{
    var parsed = CalendarMeeting.Parse(page.RootElement);
    Check(parsed.Count == 1 && parsed[0].Id == "utc", "Cancelled, all-day, declined and free events excluded");
    Check(parsed[0].Start == new DateTimeOffset(2026, 12, 3, 15, 0, 0, TimeSpan.Zero), "Graph UTC values ignore local timezone");
}
store.SaveProgress(meetingState with { Interrupted = breakState });
Check(new WorkStore(path).Active?.Interrupted == breakState, "Interrupted break is recoverable too");
File.WriteAllText(path, "invalid json");
store = new WorkStore(path);
Check(store.LoadError is not null, "Corrupt file detected");
try { store.SaveProgress(active); throw new Exception("Corrupt file overwritten"); }
catch (IOException) { }
Check(File.ReadAllText(path) == "invalid json", "Corrupt data preserved");
File.Delete(path);
Directory.Delete(directory);
var browserAuth = new Microsoft365Authentication("8e2194aa-1ecd-4e68-88ae-4def197733a6");
Check(browserAuth.Client.AppConfig.RedirectUri == "http://localhost" &&
    browserAuth.Client.AppConfig.ClientId == "8e2194aa-1ecd-4e68-88ae-4def197733a6",
    "Browser sign-in uses publisher registration with desktop loopback redirect");
var fakeAuth = new TestCalendarAuthentication();
var pagesRead = 0;
using (var calendar = new OutlookCalendar("8e2194aa-1ecd-4e68-88ae-4def197733a6",
    new SignInHandler(request =>
    {
        Check(request.Headers.Authorization?.Parameter == "test-access-token", "Graph receives the signed-in user's token");
        Check(request.RequestUri!.Host == "graph.microsoft.com", "Tokens sent to Microsoft Graph only");
        pagesRead++;
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent(pagesRead == 1
                ? "{\"value\":[],\"@odata.nextLink\":\"https://graph.microsoft.com/v1.0/me/calendarView?$skip=100\"}"
                : "{\"value\":[]}")
        });
    }), fakeAuth))
{
    await calendar.SignInAsync(CancellationToken.None);
    Check(fakeAuth.SignedIn, "Calendar delegates browser sign-in to authentication provider");
    Check((await calendar.ReadAsync(now, CancellationToken.None)).Count == 0 && pagesRead == 2,
        "Signed-in calendar reads every Graph page");
}
using (var rejectedCalendar = new OutlookCalendar("8e2194aa-1ecd-4e68-88ae-4def197733a6",
    new SignInHandler(_ => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.BadRequest)
    { Content = new StringContent("{\"error\":\"invalid_request\",\"error_description\":\"AADSTS50059: No tenant-identifying information.\"}") })), fakeAuth))
{
    try
    {
        await rejectedCalendar.ReadAsync(now, CancellationToken.None);
        throw new Exception("Microsoft error was ignored");
    }
    catch (InvalidOperationException ex)
    { Check(ex.Message.Contains("AADSTS50059"), "Microsoft's detailed diagnostic is visible instead of only invalid_request"); }
}
if (OperatingSystem.IsWindows())
{
    var cacheDirectory = Path.Combine(Path.GetTempPath(), "DaymarkCacheChecks-" + Guid.NewGuid());
    Directory.CreateDirectory(cacheDirectory);
    try
    {
        const string clientId = "8e2194aa-1ecd-4e68-88ae-4def197733a6";
        var emptyAuth = new Microsoft365Authentication(clientId, cacheDirectory);
        Check(!await emptyAuth.TryRestoreAsync(CancellationToken.None), "First launch doesn't open a browser or invent an account");
        var fileName = $"msal-{clientId}.bin";
        var storage = new Microsoft.Identity.Client.Extensions.Msal.StorageCreationPropertiesBuilder(fileName, cacheDirectory).Build();
        var helper = await Microsoft.Identity.Client.Extensions.Msal.MsalCacheHelper.CreateAsync(storage);
        var fakeCache = System.Text.Encoding.UTF8.GetBytes("""
        {"Account":{"test-user.test-tenant-login.windows.net-test-tenant":{
            "home_account_id":"test-user.test-tenant","environment":"login.windows.net","realm":"test-tenant",
            "local_account_id":"test-user","username":"cache-test@example.invalid","authority_type":"MSSTS"}},
         "RefreshToken":{"test-user.test-tenant-login.windows.net-refreshtoken-8e2194aa-1ecd-4e68-88ae-4def197733a6--":{
            "home_account_id":"test-user.test-tenant","environment":"login.windows.net","credential_type":"RefreshToken",
            "client_id":"8e2194aa-1ecd-4e68-88ae-4def197733a6","secret":"FAKE-NOT-A-REAL-TOKEN"}}}
        """);
        helper.SaveUnencryptedTokenCache(fakeCache);
        Check(!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(cacheDirectory, fileName))).Contains("cache-test@example.invalid"),
            "Account cache is Windows-encrypted on disk, not plaintext JSON");
        Check(helper.LoadUnencryptedTokenCache().SequenceEqual(fakeCache), "Protected cache round-trips without data loss");
        var restoredAuth = new Microsoft365Authentication(clientId, cacheDirectory);
        Check(await restoredAuth.TryRestoreAsync(CancellationToken.None), "New app instance discovers the remembered account without a browser");
        await restoredAuth.SignOutAsync(CancellationToken.None);
        var afterDisconnect = new Microsoft365Authentication(clientId, cacheDirectory);
        Check(!await afterDisconnect.TryRestoreAsync(CancellationToken.None), "Disconnect removes persisted account so restart stays disconnected");
    }
    finally
    {
        foreach (var cacheFile in Directory.GetFiles(cacheDirectory)) File.Delete(cacheFile);
        Directory.Delete(cacheDirectory);
    }
}
Console.WriteLine("All persistence, sign-in, and protected-cache checks passed.");

}
}

sealed class SignInHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => respond(request);
}

sealed class TestCalendarAuthentication : ICalendarAuthentication
{
    public bool SignedIn { get; private set; }
    public Task SignInAsync(CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        SignedIn = true;
        return Task.CompletedTask;
    }
    public Task<string> GetAccessTokenAsync(CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        return Task.FromResult("test-access-token");
    }
    public Task<bool> TryRestoreAsync(CancellationToken cancellation) => Task.FromResult(SignedIn);
    public Task SignOutAsync(CancellationToken cancellation)
    {
        SignedIn = false;
        return Task.CompletedTask;
    }
}
