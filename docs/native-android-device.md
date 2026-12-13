# Native Android on a USB phone against a local API

A Debug build of `src/SentenceStudio.Native.Android` points at `http://10.0.2.2:5081/` by
default (`NativeAndroidApiUrl` in the project file). That address is the emulator's alias for the
Mac; a real phone cannot reach it. A phone on USB reaches the Mac's API through `adb reverse`,
which carries the phone's own `127.0.0.1:<port>` to the Mac's `localhost:<port>`.

Debug builds allow plain HTTP only to `10.0.2.2`, `127.0.0.1` and `localhost`
(`AndroidDebugHttp`, and `Resources/xml/native_network_security_config.xml`, which a test keeps
equal to it). Release builds allow HTTPS only.

## Steps (worked on a Pixel 8, Android 17, 2026-12-05)

1. A stack to point at, from a worktree: `scripts/session-stack.sh up` prints
   `API=http://localhost:<port>` for an isolated stack with the seeded test accounts
   (`docs/local-dev-test-accounts.md`). The everyday stack's API is on 5081.
2. `adb -s <serial> reverse tcp:<port> tcp:<port>`
3. Build and install:

   ```bash
   dotnet build src/SentenceStudio.Native.Android/SentenceStudio.Native.Android.csproj \
     -f net11.0-android -c Debug -t:Run -p:AdbTarget="-s <serial>" \
     -p:NativeAndroidApiUrl=http://127.0.0.1:<port>/
   ```

4. Sign in with a test account. Google Password Manager may offer a saved account and then
   offer to save the password: use Cancel and Not now for a test account.

`adb reverse` lasts until the cable is unplugged or adb restarts; run step 2 again after either.

## The risk this accepts

While no `adb reverse` is active (the phone unplugged), any app on the phone can listen on
`127.0.0.1:<port>`, and a Debug build pointed there sends it its requests, bearer token included,
in plain text. Point a Debug build at loopback only on a development phone, and only while the
reverse is in place. A build for anyone else uses the production HTTPS URL.
