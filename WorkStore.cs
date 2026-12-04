using System.Text.Json;

namespace Daymark;

internal sealed record WorkSession(string Task, DateTimeOffset StartedAt, DateTimeOffset EndedAt,
    double FocusSeconds, bool Completed, string? Accomplishment = null, string? MeetingId = null,
    List<WorkSegment>? Segments = null);

internal sealed record ActiveSession(string? Task, DateTimeOffset StartedAt, double ElapsedSeconds,
    double DurationSeconds, bool IsBreak, int CompletedCount, CalendarMeeting? Meeting = null,
    ActiveSession? Interrupted = null, bool IsPaused = false, List<WorkSegment>? Segments = null)
{
    public bool ShouldResumeMeeting(DateTimeOffset now) =>
        !IsPaused && !IsBreak && Meeting is { } meeting && meeting.Start <= now && now < meeting.End;
}

internal sealed record WorkData(List<WorkSession> Sessions, ActiveSession? Active, List<string> RecentTasks);

internal sealed class WorkStore
{
    private readonly string path;
    public List<WorkSession> Sessions { get; private set; } = [];
    public ActiveSession? Active { get; private set; }
    public List<string> RecentTasks { get; private set; } = [];
    public string? LoadError { get; private set; }
    private bool readOnly;

    public WorkStore(string? storagePath = null)
    {
        path = storagePath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DailyLogger", "sessions.json");
        try
        {
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                using var document = JsonDocument.Parse(json);
                if (document.RootElement.ValueKind == JsonValueKind.Array)
                {
                    // Upgrade the original session-list format on the next save.
                    Sessions = JsonSerializer.Deserialize<List<WorkSession>>(json)!;
                    RecentTasks = Sessions.OrderByDescending(s => s.StartedAt).Select(s => s.Task)
                        .Distinct(StringComparer.OrdinalIgnoreCase).Take(10).ToList();
                }
                else
                {
                    var data = JsonSerializer.Deserialize<WorkData>(json) ?? throw new JsonException("Missing work data.");
                    Sessions = data.Sessions ?? throw new JsonException("Missing sessions.");
                    RecentTasks = data.RecentTasks ?? throw new JsonException("Missing recent tasks.");
                    Active = data.Active;
                    if (Sessions.Any(s => !ValidSegments(s.Segments))) throw new JsonException("Invalid work segments.");
                    if (Active is { } a && !ValidActive(a))
                        throw new JsonException("Invalid active session.");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            readOnly = true;
            LoadError = $"Could not read {path}. Existing data will not be overwritten.\n\n{ex.Message}";
        }
    }

    private static bool ValidActive(ActiveSession a) =>
        ValidSegments(a.Segments) &&
        double.IsFinite(a.ElapsedSeconds) && a.ElapsedSeconds >= 0 &&
        double.IsFinite(a.DurationSeconds) && a.DurationSeconds > 0 && a.DurationSeconds <= 86400 &&
        a.ElapsedSeconds <= a.DurationSeconds && a.CompletedCount >= 0 &&
        (a.IsBreak || !string.IsNullOrWhiteSpace(a.Task)) &&
        (a.Meeting is null || (!a.IsBreak && a.Meeting.End > a.Meeting.Start &&
            !string.IsNullOrWhiteSpace(a.Meeting.Id))) &&
        (a.Interrupted is null || (a.Meeting is not null && a.Interrupted.Meeting is null &&
            a.Interrupted.Interrupted is null && ValidActive(a.Interrupted)));

    private static bool ValidSegments(List<WorkSegment>? segments) => segments is null || segments.All(s =>
        double.IsFinite(s.Seconds) && s.Seconds >= 0 &&
        ((s.StartedAt is null && s.EndedAt is null) ||
            (s.StartedAt is not null && s.EndedAt is not null && s.EndedAt >= s.StartedAt)));

    public void Add(WorkSession session, ActiveSession? next = null)
    {
        // Commit the finished session and clear recovery data in a single atomic save.
        Save(new WorkData(Sessions.Append(session).ToList(), next, RecentTasks));
    }

    public void SaveProgress(ActiveSession? active)
    {
        var recent = RecentTasks;
        if (active?.Task is { } name)
            recent = new[] { name }.Concat(recent).Distinct(StringComparer.OrdinalIgnoreCase).Take(10).ToList();
        Save(new WorkData(Sessions, active, recent));
    }

    private void Save(WorkData data)
    {
        if (readOnly) throw new IOException("Session storage is unavailable. Restart after fixing the data file.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, path, overwrite: true);
        Sessions = data.Sessions;
        Active = data.Active;
        RecentTasks = data.RecentTasks;
    }
}
