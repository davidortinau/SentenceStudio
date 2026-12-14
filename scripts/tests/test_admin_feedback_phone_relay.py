"""The phone relay (scripts/phone-relay.py) does for a fix session only what a running-app check
needs, to its own app, while that app is pinned in front. These tests run it against a stand-in
adb that records what it was asked and answers like a phone."""
import importlib.util
import json
import os
import pathlib
import re
import stat
import tempfile
import textwrap
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[2]
SCRIPT = ROOT / "scripts" / "phone-relay.py"
SESSION_PACKAGE = "com.simplyprofound.sentencestudio.compose.session"

FAKE_ADB = textwrap.dedent("""\
    #!/bin/bash
    printf '%s\\n' "$*" >> "$FAKE/calls"
    case "$*" in
      *"dumpsys activity activities"*) cat "$FAKE/front" ;;
      *"dumpsys window"*) echo "mDreamingLockscreen=false"; cat "$FAKE/focus" 2>/dev/null ;;
      *"resolve-activity"*) echo "priority=0"; echo "$(cat "$FAKE/package")/.MainActivity" ;;
      *"am stack list"*) echo "  taskId=42: $(cat "$FAKE/package")/.MainActivity bounds=[0,0][1,1]" ;;
      *"screencap"*) printf 'PNG' ;;
      devices) printf 'List of devices attached\\nSERIAL8\\tdevice\\n' ;;
      *"pm list packages"*) cat "$FAKE/installed" 2>/dev/null ;;
      *"reverse --list"*) ;;
    esac
    exit 0
    """)
FAKE_AAPT2 = '#!/bin/bash\ncat "$FAKE/apk-package"\n'


def front(package, pinned="PINNED"):
    return (f"  topResumedActivity=ActivityRecord{{1a2b u0 {package}/.MainActivity t42}}\n"
            f"    mLockTaskModeState={pinned}\n")


class RelayTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        base = pathlib.Path(self.tmp.name)
        self.fake = base / "fake"
        self.fake.mkdir()
        sdk = base / "sdk"
        (sdk / "platform-tools").mkdir(parents=True)
        (sdk / "build-tools" / "37.0.0").mkdir(parents=True)
        for path, body in ((sdk / "platform-tools" / "adb", FAKE_ADB),
                           (sdk / "build-tools" / "37.0.0" / "aapt2", FAKE_AAPT2)):
            path.write_text(body)
            path.chmod(0o755)
        (self.fake / "front").write_text(front("com.google.android.apps.nexuslauncher", "NONE"))
        (self.fake / "package").write_text(SESSION_PACKAGE)
        (self.fake / "apk-package").write_text(SESSION_PACKAGE)
        self.place = base / "relay"
        (self.place / "drop").mkdir(parents=True)
        phones = base / "phones.json"
        phones.write_text(json.dumps({"pixel8": "SERIAL8", "pixel5": "SERIAL5"}))
        self.env = {"FAKE": str(self.fake), "ANDROID_HOME": str(sdk), "PHONE_RELAY_DIR": str(self.place),
                    "PHONE_RELAY_PHONES": str(phones),
                    "FEEDBACK_CHECK_DIR": str(base / "check"), "FEEDBACK_SESSION_USER": os.environ.get("USER") or "nobody"}
        self.saved = {k: os.environ.get(k) for k in self.env}
        os.environ.update(self.env)
        spec = importlib.util.spec_from_file_location("phone_relay", SCRIPT)
        self.module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(self.module)
        self.module.time.sleep = lambda _seconds: None
        self.module.session_listens = lambda port: port == 6123
        self.relay = self.module.Relay()

    def tearDown(self):
        for key, value in self.saved.items():
            if value is None:
                os.environ.pop(key, None)
            else:
                os.environ[key] = value
        self.tmp.cleanup()

    def ask(self, who=None, **request):
        return self.relay.handle(request, who or self.module.SESSION_USER)

    def refused(self, pattern, **request):
        with self.assertRaisesRegex(self.module.Refused, pattern):
            self.ask(**request)

    def calls(self):
        path = self.fake / "calls"
        return path.read_text().splitlines() if path.exists() else []

    def take(self, phone="pixel8"):
        return self.ask(op="take", phone=phone)["lease"]

    def started(self):
        lease = self.take()
        apk = self.place / "drop" / "app.apk"
        apk.write_bytes(b"apk")
        self.ask(op="install", phone="pixel8", lease=lease, apk="app.apk")
        (self.fake / "front").write_text(front(SESSION_PACKAGE))
        self.focus(SESSION_PACKAGE)
        self.ask(op="start", phone="pixel8", lease=lease)
        return lease

    def focus(self, package):
        (self.fake / "focus").write_text(f"  mCurrentFocus=Window{{4c2c8f6 u0 {package}/.MainActivity}}\n")

    def test_only_the_named_phones_and_one_session_at_a_time(self):
        self.refused("no phone named", op="take", phone="duotopia")
        self.take()
        self.refused("taken by another session", op="take", phone="pixel8")

    def test_a_phone_the_captain_holds_cannot_be_taken_and_a_lease_on_it_ends(self):
        lease = self.take()
        self.module.write_holds({"pixel8": self.module.time.time() + 600})
        self.refused("took pixel8 back", op="tap", phone="pixel8", lease=lease, x=1, y=1)
        self.refused("the Captain holds", op="take", phone="pixel8")

    def test_a_request_without_the_lease_is_refused(self):
        self.take()
        self.refused("do not hold", op="tap", phone="pixel8", lease="guess", x=1, y=1)

    def test_the_screen_is_touched_only_while_the_sessions_app_is_pinned_in_front(self):
        lease = self.take()
        self.refused("not pinned in front", op="tap", phone="pixel8", lease=lease, x=5, y=5)
        lease = None
        self.relay.leases.clear()
        lease = self.started()
        self.ask(op="tap", phone="pixel8", lease=lease, x=5, y=5)
        self.assertIn("-s SERIAL8 shell input tap 5 5", self.calls())
        # A link opened Chrome: nothing reaches it.
        (self.fake / "front").write_text(front("com.android.chrome"))
        self.refused("not pinned in front", op="screenshot", phone="pixel8", lease=lease)
        (self.fake / "front").write_text(front(SESSION_PACKAGE, "NONE"))
        self.refused("not pinned in front", op="text", phone="pixel8", lease=lease, text="hi")

    def test_a_system_sheet_over_the_app_is_neither_seen_nor_touched_and_back_dismisses_it(self):
        lease = self.started()
        # Google Password Manager's save sheet: the app stays in front, the focus is the system's.
        (self.fake / "focus").write_text("  mCurrentFocus=Window{fbfae1d u0 android}\n")
        self.refused("another window is over your app", op="screenshot", phone="pixel8", lease=lease)
        self.refused("another window is over your app", op="tap", phone="pixel8", lease=lease, x=900, y=2230)
        self.refused("another window is over your app", op="text", phone="pixel8", lease=lease, text="x")
        self.refused("only BACK", op="key", phone="pixel8", lease=lease, key="ENTER")
        self.ask(op="key", phone="pixel8", lease=lease, key="BACK")
        self.assertIn("-s SERIAL8 shell input keyevent KEYCODE_BACK", self.calls())

    def test_start_pins_the_app(self):
        self.started()
        self.assertIn("-s SERIAL8 shell am task lock 42", self.calls())

    def test_only_the_sessions_own_package_is_installed(self):
        lease = self.take()
        (self.place / "drop" / "other.apk").write_bytes(b"apk")
        (self.fake / "apk-package").write_text("com.google.android.gm")
        self.refused("only com.simplyprofound", op="install", phone="pixel8", lease=lease, apk="other.apk")
        self.refused("the name of an .apk", op="install", phone="pixel8", lease=lease, apk="../../etc/passwd")
        os.symlink("/etc/hosts", self.place / "drop" / "link.apk")
        self.refused("cannot read", op="install", phone="pixel8", lease=lease, apk="link.apk")
        self.assertFalse([c for c in self.calls() if " install " in f" {c} "])

    def test_no_shell_no_home_key_no_other_requests(self):
        lease = self.started()
        self.refused("no request named", op="shell", phone="pixel8", lease=lease)
        self.refused("key takes one of", op="key", phone="pixel8", lease=lease, key="HOME")
        self.refused("key takes one of", op="key", phone="pixel8", lease=lease, key="APP_SWITCH")
        self.ask(op="key", phone="pixel8", lease=lease, key="back")
        self.assertIn("-s SERIAL8 shell input keyevent KEYCODE_BACK", self.calls())

    def test_text_is_ascii_and_escaped_for_the_phones_shell(self):
        lease = self.started()
        self.refused("ASCII", op="text", phone="pixel8", lease=lease, text="안녕")
        self.ask(op="text", phone="pixel8", lease=lease, text="a b;rm")
        self.assertIn("-s SERIAL8 shell input text a%sb\\;rm", self.calls())

    def test_giving_back_stops_unpins_and_removes_the_app(self):
        lease = self.started()
        self.ask(op="reverse", phone="pixel8", lease=lease, port=6123)
        self.ask(op="give", phone="pixel8", lease=lease)
        calls = self.calls()
        for expected in ("shell am task lock stop", f"uninstall {SESSION_PACKAGE}",
                         "forward --remove tcp:9341", "reverse --remove tcp:6123"):
            self.assertTrue(any(expected in c for c in calls), expected)
        self.assertNotIn("pixel8", self.relay.leases)

    def test_a_phone_is_carried_only_to_a_port_of_the_sessions_own(self):
        lease = self.take()
        self.refused("your own stack", op="reverse", phone="pixel8", lease=lease, port=5037)
        self.refused("your own stack", op="reverse", phone="pixel8", lease=lease, port=5081)
        self.refused("your own stack", op="reverse", phone="pixel8", lease=lease, port=True)
        self.refused("listens on port 7000", op="reverse", phone="pixel8", lease=lease, port=7000)
        self.ask(op="reverse", phone="pixel8", lease=lease, port=6123)
        self.assertIn("-s SERIAL8 reverse tcp:6123 tcp:6123", self.calls())

    def test_ailoha_is_forwarded_only_to_the_sessions_running_app_on_its_own_port(self):
        lease = self.take()
        self.refused("not pinned in front", op="forward-ailoha", phone="pixel8", lease=lease)
        self.relay.leases.clear()
        lease = self.started()
        self.ask(op="forward-ailoha", phone="pixel8", lease=lease)
        self.assertIn("-s SERIAL8 forward tcp:9341 tcp:9234", self.calls())

    def test_another_app_in_front_after_an_action_ends_the_lease(self):
        lease = self.started()
        real = self.module.adb
        def adb(serial, *args, **kw):
            out = real(serial, *args, **kw)
            if args[:3] == ("shell", "input", "tap"):
                (self.fake / "front").write_text(front("com.android.settings"))
                self.focus("com.android.settings")
            return out
        self.module.adb = adb
        self.refused("lease ended", op="tap", phone="pixel8", lease=lease, x=1, y=1)
        self.assertNotIn("pixel8", self.relay.leases)

    def test_a_give_back_that_did_not_finish_is_tried_again_and_said(self):
        lease = self.started()
        (self.fake / "installed").write_text(f"package:{SESSION_PACKAGE}\n")
        reply = self.relay.handle({"op": "give-all"}, "captain")
        self.assertEqual(["pixel8"], reply["unfinished"])
        self.refused("still being cleared", op="take", phone="pixel8")
        (self.fake / "installed").write_text("")
        (self.fake / "front").write_text(front("com.google.android.apps.nexuslauncher", "NONE"))
        self.assertEqual([], self.relay.handle({"op": "give-all"}, "captain")["unfinished"])
        self.take()

    def test_a_fifo_in_the_drop_folder_does_not_hold_the_relay(self):
        lease = self.take()
        os.mkfifo(self.place / "drop" / "pipe.apk")
        self.refused("is not a file", op="install", phone="pixel8", lease=lease, apk="pipe.apk")

    def test_the_phones_are_not_in_the_repository(self):
        # Their serials are read from a file on the Mac, never written in the script.
        self.assertNotRegex(SCRIPT.read_text(), r'"pixel\d+"\s*:\s*"')

    def test_give_all_is_the_runners_not_the_sessions(self):
        self.take()
        self.refused("runner's", op="give-all")
        self.relay.handle({"op": "give-all"}, "captain")
        self.assertFalse(self.relay.leases)

    def test_the_session_ids_agree_everywhere(self):
        android = (ROOT / "scripts" / "session-android.sh").read_text()
        package = re.search(r"^PACKAGE=(\S+)", android, re.M).group(1)
        self.assertIn(package, self.module.SESSION_PACKAGES)
        host = (ROOT / "src" / "SentenceStudio.Native.Android" / "AndroidServiceHost.cs").read_text()
        self.assertIn(f'"{package}"', host)
        self.assertNotIn("com.simplyprofound.sentencestudio", [p for p in self.module.SESSION_PACKAGES])
        self.assertNotIn("com.simplyprofound.sentencestudio.compose.debug", self.module.SESSION_PACKAGES)

    def test_the_fence_closes_the_adb_servers_port_to_the_session_user(self):
        fence = (ROOT / "scripts" / "lem-adb-fence.sh").read_text()
        self.assertIn("block return out quick proto tcp from any to any port %s user %s", fence)
        self.assertIn("PORT=5037", fence)


if __name__ == "__main__":
    unittest.main()
