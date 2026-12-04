using System.Text.Json;

namespace Daymark;

internal sealed class ReportSettings
{
    private readonly string path;
    public DayOfWeek WeekStartsOn { get; private set; } = DayOfWeek.Monday;
    public string? LoadError { get; private set; }

    public ReportSettings(string? storagePath = null)
    {
        path = storagePath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DailyLogger", "settings.json");
        try
        {
            if (!File.Exists(path)) return;
            var value = JsonSerializer.Deserialize<SavedSettings>(File.ReadAllText(path));
            if (value is null || !Enum.IsDefined(value.WeekStartsOn))
                throw new JsonException("Invalid week-start day.");
            WeekStartsOn = value.WeekStartsOn;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            LoadError = $"Could not load report settings. Monday will be used until you select a day.\n\n{ex.Message}";
        }
    }

    public void SetWeekStart(DayOfWeek day)
    {
        if (!Enum.IsDefined(day)) throw new ArgumentOutOfRangeException(nameof(day));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new SavedSettings(day),
            new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, path, overwrite: true);
        WeekStartsOn = day;
    }

    public DateTime StartOfWeek(DateTime date) =>
        date.Date.AddDays(-((7 + (int)date.DayOfWeek - (int)WeekStartsOn) % 7));

    private sealed record SavedSettings(DayOfWeek WeekStartsOn);
}
