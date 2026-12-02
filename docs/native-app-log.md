# The native iOS app's log

Added 2026-11-30, after an error on the Captain's phone ("Unable to load plan: An unexpected
error occurred", 12:58 PM CST) could not be named afterwards. The app logged it, but only to
its console, and a phone discards an app's console. The phone's system log held the system's
own events (the app left the foreground at 12:46:47 PM and iOS dropped its connection
mid-request) and none of the app's.

## Where the log goes

`src/SentenceStudio.Native.iOS/Platform/NativeAppLog.cs` adds one destination beside the
console (which a simulator run still shows): a file in the app's own container,
`Library/Logs/SentenceStudio/app.log`.

- **What it holds:** the app's own lines from Information up, any library's from Warning up,
  and each exception in full (types, messages, stack).
- **How long:** until the file reaches 2 MB; then it becomes `app.previous.log` (replacing the
  one before) and a new file starts. Two files, 4 MB at most. An hour of study writes about
  100 KB, so that is days of use.
- **Other libraries' Information lines** (every SQL command, every HTTP request) are left out
  on purpose: they would turn the file over in minutes.

The file is `SentenceStudio.Native/Diagnostics/NativeFileLogProvider.cs` (shared, no platform
types; `NativeFileLogProviderTests`). Every line is flushed as it is written, so what led up
to a crash or a suspension is on disk.

**It stays on the phone.** Some lines carry the learner's own data: a sync conflict prints
the row it skipped, the profile's email with it. That is why the log is a file in the app's
container, beside the database that holds the same rows, and is not copied into the system
log, which iOS can include in a diagnostic report. The folder is marked as excluded from
device backups (iCloud or a Mac), which would otherwise take everything under `Library`.
Nothing sends the file anywhere; what is sent of its lines is below.

If the file cannot be written (a full disk), the app carries on, the file is tried again a
minute later, and the first line then says from when it could not be written and how many
lines were lost.

## What goes to Application Insights

Added for issue 545. A failure on a phone was known only if someone reported it or pulled the
file off the device. Now the app's lines of **Warning and above** also go to the Application
Insights resource the API, the web app, the workers and the MAUI apps use.

- **Who sends.** Only a Release build made against the production API. The project file
  (`SentenceStudio.Native.iOS.csproj`) reads the production API's address and the connection
  string from `src/SentenceStudio.AppLib/appsettings.Production.json` and writes the connection
  string into the assembly when `NativeApiBaseUrl` is that address and the configuration is not
  Debug. A Debug build, and any build against a session stack or another API, has no
  connection string and registers nothing (`Platform/NativeTelemetry.cs`). The build scripts
  pass nothing new. `-p:NativeTelemetryConnectionString=<one>` on a Release build replaces it,
  to send to a local listener.
- **Told apart by** `cloud_RoleName == "SentenceStudio.Native.iOS"`. Every line carries
  `app.version`, `app.build`, `app.commit` and `os.version` in `customDimensions` (the facts
  the file's first line gives), and `application_Version` is the app version.
  `cloud_RoleInstance` is a random id made each run, not the phone's name.
- **What stays only in the file.** The file keeps every line whole. A sent line is its
  template with only the values that cannot be learner content
  (`SentenceStudio.Native/Diagnostics/NativeTelemetryScrub.cs`): numbers, booleans, enums and
  times, and text under a placeholder name that only holds the app's own words (a screen, a
  tab, a phase, a table, an HTTP status). Any other text or object is sent as `[withheld]`;
  email addresses and ids left in what remains become `[email]` and `[id]`. So the sync
  library's "Skip conflict for Insert on ..." goes out as `Sync: Skip conflict [withheld]`,
  without the row. Information lines, scopes and user ids are never sent.
- **Exceptions** go out whole (type, message, stack), in `exceptions`, with the line's own
  message in `customDimensions.OriginalFormat`. One whose text holds an email address or an
  id goes out in `traces` instead, as text with those taken out.
- **Offline.** A batch that could not be sent is kept in `Library/Caches/SentenceStudio/Telemetry`
  (kept between runs, never in a backup; the system may clear it when the phone is short of
  space) and sent by the exporter later. Its own default folder is the temporary one. The
  exporter keeps a batch only for a failure raised by `System.Net.Http`, so the export uses
  the managed handler (`SocketsHttpHandler`), not the system's.
- **Before the app stops.** The exporter batches (every five seconds). What is waiting is sent
  when the app leaves the foreground, off the main thread, inside an expiring activity, and
  (for up to two seconds) when an unhandled exception is ending the app.
- **A failure to send** never reaches the app: nothing is thrown to a caller or shown, and
  the exporter is built on a background thread.

Queries (Logs, in the Application Insights resource):

```kusto
// A phone's warnings and errors
traces
| where cloud_RoleName == "SentenceStudio.Native.iOS"
| project timestamp, severityLevel, message, customDimensions

// Its exceptions, with the line that logged each
exceptions
| where cloud_RoleName == "SentenceStudio.Native.iOS"
| project timestamp, type, outerMessage, logged = tostring(customDimensions.OriginalFormat),
          version = tostring(customDimensions["app.version"]), commit = tostring(customDimensions["app.commit"]),
          details
```

## Reading it from the phone

No cable and no `sudo` are needed; the phone only has to be paired and reachable:

```sh
xcrun devicectl device copy from \
  --device 00008160-001A2D2A0C60000A \
  --domain-type appDataContainer \
  --domain-identifier com.simplyprofound.sentencestudio.native.preview \
  --source Library/Logs/SentenceStudio \
  --destination <a scratch folder>
```

This only reads. On a simulator the same folder is under
`xcrun simctl get_app_container <udid> <bundle id> data`.

To set the app's lines beside the system's own (its network and lifecycle events), collect the
system log as before (`sudo log collect --device-udid <udid> --last 90m`, which needs a cable)
and match by time: each line of the file carries the phone's local time to the millisecond.

## What a failure looks like in it

- Each run opens with the bundle id, version, build and iOS version.
- Leaving and returning: `The app left the foreground at Dashboard on tab Study (Study Loading,
  action running: True).` and `The app returned to the foreground after 631 s ...`, then
  `Study is loaded again after the app returned to the foreground.` when a reload was due.
- An action that threw what nothing recognised: `Native iOS SwiftUI action failed at
  {Destination} on tab {Tab} (Study {StudyPhase}, scene {ScenePhase}).` with the exception
  under it, then `The failed action (...) was shown as ... on tab ...; kept as a notice: ...`.
- A Study load that was cut off: `Native dashboard load was interrupted (...)` with the
  exception.
- What no code caught: `An unhandled exception is ending the app` (Critical), and
  `A background task failed and nothing observed it` (Error).

Times are the phone's local time with its offset.

## Not done

- Android writes to logcat (`AndroidLogProvider`) and has no file yet, and sends nothing to
  Application Insights. `NativeTelemetryLogProvider` is shared, so it needs only its head's wiring.
- The file is not attached to feedback sent from the app. That would send exception messages
  and some of the learner's data off the device and needs its own decision.
