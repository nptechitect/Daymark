using System.Text.Json;

namespace DailyLogger;

internal sealed record WorkSession(string Task, DateTimeOffset StartedAt, DateTimeOffset EndedAt,
    double FocusSeconds, bool Completed, string? Accomplishment = null);

internal sealed record ActiveSession(string? Task, DateTimeOffset StartedAt, double ElapsedSeconds,
    double DurationSeconds, bool IsBreak, int CompletedCount);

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
                    if (Active is { } a && (!double.IsFinite(a.ElapsedSeconds) || a.ElapsedSeconds < 0 ||
                        !double.IsFinite(a.DurationSeconds) || a.DurationSeconds <= 0 || a.DurationSeconds > 86400 ||
                        a.ElapsedSeconds > a.DurationSeconds || a.CompletedCount < 0 ||
                        (!a.IsBreak && string.IsNullOrWhiteSpace(a.Task))))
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

    public void Add(WorkSession session)
    {
        // Commit the finished session and clear recovery data in a single atomic save.
        Save(new WorkData(Sessions.Append(session).ToList(), null, RecentTasks));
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
