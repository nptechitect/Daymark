namespace Daymark;

internal sealed record WorkSegment(DateTimeOffset? StartedAt, DateTimeOffset? EndedAt,
    double Seconds, string EndReason);

// Stopwatch totals measure work; wall-clock boundaries locate that work on the timeline.
internal sealed class SegmentTracker
{
    private List<WorkSegment> closed = [];
    private DateTimeOffset? openedAt;
    private double openedSeconds;

    public void Restore(List<WorkSegment>? saved, double elapsedSeconds)
    {
        closed = saved?.Select(s => s.EndReason == "Running" ? s with { EndReason = "App interrupted" } : s).ToList() ?? [];
        var unknownSeconds = elapsedSeconds - closed.Sum(s => s.Seconds);
        // Older saves lack pause boundaries: retain their time without inventing a continuous block.
        if (unknownSeconds > 0.001)
            closed.Insert(0, new(null, null, unknownSeconds, "Earlier time · timing unavailable"));
        openedAt = null;
    }

    public void Start(DateTimeOffset now, double elapsedSeconds)
    {
        if (openedAt is not null) return;
        openedAt = now;
        openedSeconds = elapsedSeconds;
    }

    public List<WorkSegment> Snapshot(DateTimeOffset now, double elapsedSeconds, string reason,
        DateTimeOffset? endLimit = null)
    {
        var result = closed.ToList();
        if (openedAt is not { } start) return result;
        var end = endLimit is { } limit && limit < now ? limit : now;
        var seconds = Math.Max(0, Math.Min(elapsedSeconds - openedSeconds, (end - start).TotalSeconds));
        if (seconds > 0)
            result.Add(new(start, start.AddSeconds(seconds), seconds, reason));
        return result;
    }

    public void Close(DateTimeOffset now, double elapsedSeconds, string reason, DateTimeOffset? endLimit = null)
    {
        closed = Snapshot(now, elapsedSeconds, reason, endLimit);
        openedAt = null;
    }
}

internal sealed record TimelineEntry(WorkSession Session, int SessionNumber, WorkSegment Segment,
    int SegmentNumber, int SegmentCount, bool IsActive);

internal static class SessionTimeline
{
    public static List<TimelineEntry> Build(IEnumerable<WorkSession> finished, ActiveSession? active = null)
    {
        var sessions = finished.Select(s => (Session: s, IsActive: false)).ToList();
        for (var current = active; current is not null; current = current.Interrupted)
            if (!current.IsBreak && current.Task is not null)
                sessions.Add((new WorkSession(current.Task, current.StartedAt, current.StartedAt,
                    current.ElapsedSeconds, false, MeetingId: current.Meeting?.Id, Segments: current.Segments), true));
        var entries = new List<TimelineEntry>();
        var sessionNumber = 0;
        foreach (var (session, isActive) in sessions.OrderBy(s => s.Session.StartedAt))
        {
            sessionNumber++;
            var segments = session.Segments ?? [new WorkSegment(null, null, session.FocusSeconds, "Timing unavailable (older session)")];
            for (var i = 0; i < segments.Count; i++)
                entries.Add(new(session, sessionNumber, segments[i], i + 1, segments.Count, isActive));
        }
        return entries.OrderBy(e => e.Segment.StartedAt ?? e.Session.StartedAt).ToList();
    }
}
