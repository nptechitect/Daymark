using System.Globalization;
using System.Text.Json;

namespace Daymark;

internal sealed record CalendarMeeting(string Id, string Title, DateTimeOffset Start, DateTimeOffset End)
{
    public static List<CalendarMeeting> Parse(JsonElement page)
    {
        var meetings = new List<CalendarMeeting>();
        foreach (var item in page.GetProperty("value").EnumerateArray())
        {
            if (item.GetProperty("isCancelled").GetBoolean() || item.GetProperty("isAllDay").GetBoolean() ||
                item.GetProperty("responseStatus").GetProperty("response").GetString() == "declined" ||
                item.GetProperty("showAs").GetString() is "free" or "workingElsewhere") continue;
            // Graph is explicitly requested to return UTC, including recurring occurrences.
            var start = DateTimeOffset.Parse(item.GetProperty("start").GetProperty("dateTime").GetString()!,
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
            var end = DateTimeOffset.Parse(item.GetProperty("end").GetProperty("dateTime").GetString()!,
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
            if (end <= start || end - start > TimeSpan.FromDays(1)) continue;
            var title = item.GetProperty("subject").GetString();
            meetings.Add(new(item.GetProperty("id").GetString()!,
                string.IsNullOrWhiteSpace(title) ? "Meeting" : title, start, end));
        }
        return meetings;
    }

    public static CalendarMeeting? Due(IEnumerable<CalendarMeeting> meetings, DateTimeOffset now,
        IEnumerable<string> handled) => meetings.Where(m => m.Start <= now && m.End > now && !handled.Contains(m.Id))
        .OrderBy(m => m.Start).ThenBy(m => m.Id, StringComparer.Ordinal).FirstOrDefault();
}
