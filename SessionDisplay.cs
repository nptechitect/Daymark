namespace Daymark;

internal static class SessionDisplay
{
    public static string MeetingStatus(CalendarMeeting meeting, bool isRunning, TimeSpan tracked, DateTimeOffset now)
    {
        if (!isRunning)
            return $"Meeting · tracked {tracked:hh\\:mm\\:ss} (paused) · ends {meeting.End.LocalDateTime:t}";

        var remaining = meeting.End - now;
        if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
        return $"Meeting ends in {remaining:hh\\:mm\\:ss}";
    }
}
