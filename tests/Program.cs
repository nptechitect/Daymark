using DailyLogger;
using System.Text.Json;

var directory = Path.Combine(Path.GetTempPath(), "DailyLoggerChecks-" + Guid.NewGuid());
Directory.CreateDirectory(directory);
var path = Path.Combine(directory, "sessions.json");
void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

var now = DateTimeOffset.Now;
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
File.WriteAllText(path, "invalid json");
store = new WorkStore(path);
Check(store.LoadError is not null, "Corrupt file detected");
try { store.SaveProgress(active); throw new Exception("Corrupt file overwritten"); }
catch (IOException) { }
Check(File.ReadAllText(path) == "invalid json", "Corrupt data preserved");
File.Delete(path);
Directory.Delete(directory);
Console.WriteLine("All persistence checks passed.");
