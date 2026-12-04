using Daymark;
using Xunit;

public sealed class SettingsTests
{
    [Fact]
    public void WeekBoundariesPersistAndCorruptionRecovers()
    {
        var directory = Path.Combine(Path.GetTempPath(), "DaymarkSettings-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "settings.json");
            var settings = new ReportSettings(path);
            Assert.Equal(DayOfWeek.Monday, settings.WeekStartsOn);
            foreach (var day in Enum.GetValues<DayOfWeek>())
            {
                settings.SetWeekStart(day);
                settings = new ReportSettings(path);
                var date = new DateTime(2026, 12, 4, 15, 0, 0);
                var start = settings.StartOfWeek(date);
                Assert.Equal(day, start.DayOfWeek);
                Assert.True(start <= date && date < start.AddDays(7));
            }
            Assert.Throws<ArgumentOutOfRangeException>(() => settings.SetWeekStart((DayOfWeek)99));
            foreach (var json in new[] { "invalid", "null", "{\"WeekStartsOn\":99}" })
            {
                File.WriteAllText(path, json);
                Assert.NotNull(new ReportSettings(path).LoadError);
                Assert.Equal(DayOfWeek.Monday, new ReportSettings(path).WeekStartsOn);
            }
        }
        finally { Directory.Delete(directory, true); }
    }
}
