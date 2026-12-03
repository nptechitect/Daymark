# DailyLogger

A tray-first Windows application built with C# / .NET 10 and Windows Forms.

## Run

Install the .NET 10 SDK, then run from this directory:

```powershell
dotnet run --project DailyLogger.csproj
```

Look in the Windows tray overflow menu if the icon is hidden. Right-click for controls; double-click for today's report. A second instance exits automatically.

## Included

- Modern light-themed task dialog and report dashboard with summary cards, task totals, session history, and an in-window period selector.
- Custom multi-resolution focus-clock icon for the tray, windows, and executable. Rebuild it with `powershell -File Assets/Generate-Icon.ps1`.
- Editable task dropdown before each 25-minute focus session, with the 10 most recently used names (case-insensitive matching preserves consistent naming).
- Pause/resume and stop (partial work is saved).
- Optional accomplishment blurb when a focus session finishes or is stopped (up to 1,000 characters). Choose **Save session** to keep it or **Skip blurb** to save just the time; closing the prompt also skips the blurb. Summaries appear in a wrapping Accomplishment column in all reports and are saved locally with history. Older sessions remain unchanged. Time spent writing the blurb does not count as focus or break time.
- Automatic 5-minute breaks, or 15 minutes after every fourth completed focus session in the current app run. Start the next focus session manually to choose its task. Starting during a break skips the remaining break.
- Daily, current-week, previous-week, and calendar-month reports with task totals and session history.
- Configurable week boundary: right-click the tray icon → **Week starts on** → choose any day. Defaults to Monday and persists across restarts in `%LOCALAPPDATA%\DailyLogger\settings.json`. Changing it refreshes any open report and recalculates historical report boundaries without modifying recorded work. **Previous week** covers the seven days before the current week's start, including weekend work. This controls report coverage, not a scheduled delivery day; reports remain on demand.
- Atomic local JSON saves at `%LOCALAPPDATA%\DailyLogger\sessions.json`. No cloud service or external packages.

## Scope and next steps

This is a runnable first version. Reports are on demand, not scheduled. It tracks self-reported focus sessions, not applications, websites, or keyboard activity. Pause the timer when away: idle/sleep detection is not included. Exit preserves the active focus session or break; reopen and choose **Resume** in the tray menu. Closed-app time does not count as work. Progress is also checkpointed every 10 seconds for crash recovery and saved on pause/resume. **Stop session** finishes and logs partial work; Exit does not finish it. Reports include finished/stopped sessions only. Sessions crossing midnight are attributed to their original start date. Existing session-list files are automatically upgraded without losing history.

Potential next steps: configurable durations and task reminders, idle/suspend handling, SQLite storage, CSV export, startup registration, and an installer.

## Persistence checks

```powershell
dotnet run --project tests/StoreChecks.csproj
```
