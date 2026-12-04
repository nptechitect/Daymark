# Daymark

A tray-first Windows application built with C# / .NET 10 and Windows Forms.

Daymark tracks focused work, meetings, and daily accomplishments. Previously named DailyLogger, it keeps the existing `%LOCALAPPDATA%\DailyLogger` data folder so saved sessions and settings remain available after upgrading. The executable and Microsoft Entra registration display name are **Daymark**.

## Run

Install the .NET 10 SDK, then run from this directory:

```powershell
dotnet run --project Daymark.csproj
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
- Reports open to a chronological **Timeline** showing separate work blocks with start/end times and why each block ended (meeting interruption, pause, completion, stop, or app closure). Resumed blocks share a session number; the **Sessions** tab shows that session's combined time and accomplishment once. Task totals and completed Pomodoro counts still count each session only once. The timeline includes active and interrupted focus work when the report is opened; summary totals include finished/stopped sessions only.
- Configurable week boundary: right-click the tray icon → **Week starts on** → choose any day. Defaults to Monday and persists across restarts in `%LOCALAPPDATA%\DailyLogger\settings.json`. Changing it refreshes any open report and recalculates historical report boundaries without modifying recorded work. **Previous week** covers the seven days before the current week's start, including weekend work. This controls report coverage, not a scheduled delivery day; reports remain on demand.
- Atomic local JSON saves at `%LOCALAPPDATA%\DailyLogger\sessions.json`. Optional Microsoft 365 calendar integration uses Microsoft Graph and Microsoft's MSAL.NET authentication library.

## Outlook / Microsoft 365 meetings

Choose **Outlook calendar → Connect Microsoft 365…** from the tray menu once. This immediately opens Microsoft's sign-in page in your default browser, without another Sign in button. A progress window shows connection status and offers **Retry sign-in** only if the attempt fails. Choose your work account in the browser and complete sign-in there; Microsoft returns the result to Daymark automatically. No device code or tenant ID is needed. Keep the progress window open while signing in; **Cancel** or closing it cancels the attempt. MSAL saves the sign-in in **Windows DPAPI-protected storage**, scoped to your Windows user, under `%LOCALAPPDATA%\DailyLogger\Authentication`. There is no plaintext fallback, client secret, or stored password. Legacy per-user `calendar.json` app-ID settings are ignored.

On subsequent launches Daymark silently restores the remembered account and refreshes tokens as needed, without opening a browser. Temporary network failures retry in the background. Microsoft may still require interactive sign-in after consent is revoked, session policies change, or an MFA challenge is required; Daymark then shows **Sign-in required** in the calendar submenu and a tray notification. **Disconnect** removes the remembered account and cached tokens, preventing automatic reconnection; it does not sign you out of Microsoft in your browser. After upgrading from the earlier memory-only version, sign in once more to create the protected cache.

### Organization approval

If Microsoft requires approval, an authorized administrator approves **Daymark** on behalf of the organization using Microsoft's consent experience or the organization's enterprise-app approval process. Users then sign in with their own work accounts. Tenant-wide consent for the requested delegated permissions normally means users aren't prompted to consent to those same permissions again. Sign-in, account access, app assignment, and Conditional Access policies still apply. Approval doesn't give Daymark unattended access to everyone's calendars: it operates on behalf of the signed-in user. See [Microsoft's admin-consent guidance](https://learn.microsoft.com/en-us/entra/identity/enterprise-apps/grant-admin-consent).

### Publisher setup (once, not per customer or user)

The publisher owns **one** Microsoft Entra application registration. Daymark's public client ID, `8e2194aa-1ecd-4e68-88ae-4def197733a6`, is included in normal builds. It is an identifier, not a secret.

For the registration's **Branding & properties → Logo**, upload [Daymark-Entra-Logo.png](Assets/Daymark-Entra-Logo.png): a 215 × 215 PNG with a transparent background, under 100 KB. Regenerate it alongside the Windows icon with `powershell -File Assets/Generate-Icon.ps1`.

1. Register Daymark in a tenant the publisher controls, selecting **Accounts in any organizational directory (multitenant)**.
2. Under **Authentication → Add a platform → Mobile and desktop applications**, add **`http://localhost`** as a redirect URI and save. Use the desktop platform, not Web or Single-page application. This is a local callback handled by MSAL on a temporary port; no hosted callback service or client secret is needed. The previous device-code setup is no longer used, and its **Allow public client flows** switch alone does not configure this redirect URI.
3. Add Microsoft Graph **delegated Calendars.ReadBasic** permission; MSAL also requests `offline_access` for token refresh between app launches. Configure recognizable branding and publisher information, and complete publisher verification for distribution where required by customer consent policies.
4. Normal builds already embed Daymark's client ID. To publish a fork using a different registration, override it:

```powershell
dotnet publish Daymark.csproj -c Release -p:Microsoft365ClientId=YOUR-PUBLISHER-CLIENT-ID
```

For development, the same `-p:Microsoft365ClientId=...` property works with `dotnet build` or `dotnet run`. The ID is embedded in assembly metadata; it is a public identifier, not a credential. Sign-in uses Microsoft's `organizations` authority to discover the user's organization instead of fixing a customer tenant in the application. Customer organizations consent to this existing app; they do not create their own registrations. See [Microsoft's multitenant guidance](https://learn.microsoft.com/en-us/entra/identity-platform/howto-convert-app-to-be-multi-tenant).

Only the signed-in account's **default calendar** is read. Events are never changed, message bodies are not read, and calls aren't joined. See Microsoft's [calendarView documentation](https://learn.microsoft.com/en-us/graph/api/calendar-list-calendarview?view=graph-rest-1.0) and [desktop app registration documentation](https://learn.microsoft.com/en-us/entra/identity-platform/scenario-desktop-app-registration).

If an older build reports **AADSTS50059** before sign-in, update to the browser-based build rather than supplying a customer tenant ID. If Microsoft reports **AADSTS50011**, verify that `http://localhost` is registered under the desktop platform. Sign-in errors now include Microsoft's detailed diagnostic; calendar permissions and organization approval still apply.

### Behavior

- Polls every 30 seconds, including recurring occurrences and all result pages. Cached meetings start on the app's 500 ms timer. Newly added/rescheduled events can take a poll to appear. After sync errors, no meetings start from a cache older than two minutes; see connection status in the tray submenu.
- Meeting start preserves and pauses your focus session or break, then starts tracking under the meeting title. Connecting partway through a meeting starts tracking **now**, without backfilling time.
- Scheduled end opens the accomplishment window, even if paused. Saving/skipping restores the interrupted session **paused**; choose **Resume** when ready. Meetings appear in reports but don't increment Pomodoro cycles or trigger breaks.
- Running meetings show a live **ends in** countdown. Paused meetings instead show stationary **tracked time (paused)** and the fixed scheduled end time. Pausing stops recorded work time, not the calendar's scheduled end.
- **Stop session** finishes a meeting early and prompts for accomplishments; that occurrence won't restart. Pause doesn't move the end time. Disconnect prevents new starts but lets the current meeting finish.
- Canceled, declined, all-day, free, and working-elsewhere entries are skipped. Busy/tentative entries are tracked; use Stop if you don't attend.
- Overlaps keep the current meeting until it ends; the earliest still-active unhandled meeting starts next. Back-to-back meetings start after the previous accomplishment prompt closes. Prompt time isn't tracked.
- Updated end times apply after syncing. If an active meeting is canceled/removed, its last known end is retained; Stop finishes early.
- Meeting recovery and interrupted focus are saved together. Reopening before the scheduled end automatically resumes a previously running meeting, without counting closed-app time. Meetings you explicitly paused stay paused. Ordinary focus sessions and breaks still restore paused. Older meeting saves without a pause flag are treated as previously running. An overdue meeting prompts on the next tick. If saving fails, it remains paused; **Stop session** retries.
- Daymark must be running and Windows awake for timely prompts. Sleep detection isn't included; missed ends are handled on the next app tick. Modal task/accomplishment dialogs defer meeting transitions until dismissed.

## Scope and next steps

This is a runnable first version. Reports are on demand, not scheduled. It tracks self-reported focus sessions, not applications, websites, or keyboard activity. Pause the timer when away: idle/sleep detection is not included. Exit preserves the active focus session or break; reopen and choose **Resume** in the tray menu. Closed-app time does not count as work. Progress is also checkpointed every 10 seconds for crash recovery and saved on pause/resume. **Stop session** finishes and logs partial work; Exit does not finish it. Session totals and summaries include finished/stopped sessions only; the timeline also shows active and interrupted work. Sessions crossing midnight are attributed to their original start date. Existing session-list files are automatically upgraded without losing history.

Segment boundaries are recorded from this version onward, including across interruptions and restarts. Older sessions (or time already tracked in an older active session) retain their totals but show **timing unavailable** in the timeline: historical pause/meeting boundaries cannot be recovered reliably. Session numbers are report-local labels linking rows, not separate Pomodoro counts. Reports are snapshots; reopen or change period to refresh active work.

Potential next steps: configurable durations and task reminders, idle/suspend handling, SQLite storage, CSV export, startup registration, and an installer.

## Automated testing and PR validation

```powershell
dotnet test tests/StoreChecks.csproj -c Release /p:CollectCoverage=true /p:CoverletOutputFormat=cobertura /p:CoverletOutput=../artifacts/coverage/ /p:Threshold=81 /p:ThresholdType=line /p:ThresholdStat=total
```

The xUnit suite includes the existing persistence/recovery regression checks and mocked
Microsoft 365 HTTP/authentication tests. No real account, credentials, browser sign-in,
or live calendar calls are required. Protected-cache tests run on Windows with temporary
fake account data; they do not touch the user's sign-in cache.

Coverage measures the production **Daymark.Core** assembly shared by the app and tests:
calendar parsing, Graph transport, MSAL authentication, registration, storage, settings,
session display and timeline logic. No core files are excluded from measurement.
Windows Forms orchestration and UI are outside this metric and still need manual smoke
testing (sign-in, meeting interruption/resume, tray controls, reports) before release.

[PR validation](.github/workflows/ci.yml) runs on PRs targeting dev or main, pushes to either branch, merge queues, and manual
dispatch. It requires passing tests and at least **81% line coverage**, treats build
warnings as errors, and validates a self-contained win-x64 publish. TRX results,
Cobertura line/branch coverage, and the validated Windows build are downloadable Actions
artifacts. The run summary displays coverage. Builds are not automatically installed or
published as GitHub Releases.

The workflow exposes separate **Tests**, **Coverage gate (81% minimum)**,
**Release build**, and **Windows publish** jobs. Tests and build run in parallel;
coverage consumes the test artifact, and publish waits for all three validations.
The final **Tests, coverage, and release build** required check runs even after
failures and fails if any dependency failed, was cancelled, or was skipped.
This keeps branch protection stable while showing the source of a failure separately.

### Required GitHub merge protection

Both dev and main should require the following protection (configured in GitHub,
not by the workflow file):

1. Require a pull request before merging.
2. Require status check **Tests, coverage, and release build** from GitHub Actions.
3. Require branches to be up to date (or use a merge queue).
4. Block force pushes/deletions and prevent bypass if all merges must satisfy the gate.

Workflow files alone cannot prevent merges; this repository setting must be enabled.
Keep the required job name stable. Do not use path filters that could skip a required
check. Raising the coverage floor requires changing the workflow and local command.

## Branching and release strategy

The integration flow is **feature branch → dev → main → version tag**.

- Start feature/fix branches from dev and open PRs targeting dev. The required
  **Tests, coverage, and release build** check runs the suite, enforces 81% core line
  coverage, and builds the Windows artifact. Do not push feature work directly to dev.
- Keep main protected and release-ready. Promote a tested dev snapshot with a PR
  from dev to main. For now the same automated gate runs again on that PR;
  review the cumulative changes and manually smoke-test Windows sign-in, recovery,
  meeting interruption/resume, tray controls, and reports before merging.
- Use merge commits for dev → main promotions so dev remains a common ancestor;
  avoid squash-merging repeated promotions. Merge main back into dev after hotfixes.
- Recommended release policy: create immutable annotated semantic-version tags
  such as v0.1.0 on approved main commits. A tag identifies the exact release;
  main itself is not a version. Do not tag dev builds as production releases.
- Release branches are unnecessary initially. Introduce release/x.y only when
  maintaining multiple supported versions or stabilizing a release while dev
  continues moving. Hotfixes branch from main and return through a PR to main,
  then merge back into dev.

Release automation is deliberately not enabled yet. The next stage should validate
tag format and main ancestry, rerun validation for the tagged commit, stamp the
version into the binary, package the build with checksums, and prepare a draft GitHub
Release. Signing and an approval-protected publishing environment can be added when
distribution requirements are decided. Tags alone must never bypass validation.

Bootstrap: create dev from the current main, put this CI/testing work on a feature
branch, and merge its PR into dev first. Branch protection may show the required
check as pending until that first PR introduces and runs the workflow. No direct
push to main is needed to bootstrap.
