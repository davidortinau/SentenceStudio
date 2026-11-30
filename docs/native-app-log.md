# The native iOS app's log

Added 2026-11-30, after an error on the Captain's phone ("Unable to load plan: An unexpected
error occurred", 12:58 PM CST) could not be named afterwards. The app logged it, but only to
its console, and a phone discards an app's console. The phone's system log held the system's
own events (the app left the foreground at 12:46:47 PM and iOS dropped its connection
mid-request) and none of the app's.

## Where the log goes

`src/SentenceStudio.Native.iOS/Platform/NativeAppLog.cs` adds two destinations beside the
console (which a simulator run still shows):

| Destination | What it holds | How long |
| --- | --- | --- |
| A file in the app's container, `Library/Logs/SentenceStudio/app.log` | The app's own lines from Information up, any library's from Warning up, and each exception in full (types, messages, stack) | Until the file reaches 512 KB; then it becomes `app.previous.log` (replacing the one before) and a new file starts. At most about 1 MB, two files |
| The system log, subsystem = the bundle id, category = the logger's category | The same lines; an exception only by its types, never its message | As long as iOS keeps its log (days) |

The file is `SentenceStudio.Native/Diagnostics/NativeFileLogProvider.cs` (shared, no platform
types; `NativeFileLogProviderTests`). Every line is flushed as it is written, so what led up
to a crash or a suspension is on disk. A file that cannot be written stops quietly and the
app carries on. The file never leaves the phone by itself.

Other libraries' Information lines (every SQL command, every HTTP request) are left out on
purpose: they would turn the file over in minutes.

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

The system log is read as before (`sudo log collect --device-udid <udid> --last 90m`, which
needs a cable) with `--predicate 'subsystem == "<bundle id>"'`. Use it when the app's lines
are wanted between the system's network and lifecycle events.

## What a failure looks like in it

- Each run opens with the bundle id, version, build and iOS version.
- Leaving and returning: `The app left the foreground at Dashboard on tab study (Study Loading,
  action running: True).` and `The app returned to the foreground after 631 s ...`.
- An action that threw what nothing recognised: `Native iOS SwiftUI action failed at
  {Destination} on tab {Tab} (Study {StudyPhase}, scene {ScenePhase}).` with the exception
  under it, then `The failed action (...) was shown as ... on tab ...; kept as a notice: ...`.
- A Study load that was cut off: `Native dashboard load was interrupted (...)` with the
  exception.
- What no code caught: `An unhandled exception is ending the app` (Critical), and
  `A background task failed and nothing observed it` (Error).

Times are the phone's local time with its offset.

## Not done

- Android writes to logcat (`AndroidLogProvider`) and has no file yet.
- The file is not attached to feedback sent from the app. That would send exception messages
  off the device and needs its own decision.
