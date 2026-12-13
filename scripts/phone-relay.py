#!/usr/bin/env python3
"""The only way a fix session reaches the Android phones on Lilliput (Captain, 2026-12-13:
"I want Lem to be able to use the android phones").

The phones hang off the Captain's adb server, and an adb client may do anything to any phone
that server holds: open Gmail, change settings, uninstall his apps. So the session user does
not get adb to them. A firewall rule (scripts/lem-adb-fence.sh) keeps that user off the adb
server's port, and this relay, run as the Captain's user, does on its behalf the few things a
running-app check needs, to the phones in PHONES_FILE and to the session's own app only:

- take a phone (one session at a time; never one the Captain holds), give it back;
- install an APK whose package is one of SESSION_PACKAGES, start it and pin it on screen
  (Android's app pinning: Home and the app switcher do nothing while it is pinned);
- tap, swipe, type ASCII text, press a few keys, take a screenshot, read the app's own log,
  all only while the session's app is pinned in front and has the focus; checked again after
  each action, and a lease whose app let another app come in front ends there;
- forward the session app's own Ailoha port (9234, not the developer's 9233) to this Mac, and
  carry to the phone (adb reverse) only a port a process of the session user listens on, so
  the app reaches the session's own stack and nothing of the Captain's (never the adb server).

The session writes the app, so the app is not trusted: everything it could reach through the
relay is limited above. What stays open is what an app can show on its own screen between
two checks, and what the phone's keyboard shows (its suggestions and clipboard).

Nothing else: no shell, no other package, no settings. Every request and every refusal is
logged (LOG), and a phone given back has the session's app stopped, unpinned and removed;
a give-back that does not finish is tried again, and said in the run's report.

    phone-relay.py serve                   run the relay (a launchd agent of the Captain's)
    phone-relay.py hold <phone> [minutes]  the Captain: keep sessions off a phone (default 240)
    phone-relay.py free <phone>            the Captain: let sessions have it again
    phone-relay.py give-all                the runner, after a session: every phone back
    phone-relay.py status                  who holds what
    phone-relay.py refusals --since <UTC stamp> [--user U]   what the relay refused, one line
    phone-relay.py install-agent <checkout>  the launchd agent that keeps it running
    phone-relay.py call '<json>'           one request, as a session sends it (for tests)

A session talks to it through scripts/session-android.sh, which sends one JSON line on the
socket and reads one back.
"""
import base64
import pwd
import json
import os
import re
import shutil
import socket
import stat
import struct
import subprocess
import sys
import tempfile
import threading
import time

CHECK_DIR = os.path.expanduser(os.environ.get("FEEDBACK_CHECK_DIR", "~/sstudio-feedback-check"))
# The phones, {name: adb serial}, kept on this Mac and out of the public repository:
# ~/sstudio-feedback-check/phones.json. (Pixel 8: API 37, runs the native app; Pixel 5 and
# S24: API 34 and 35, older than the native head's 36.)
PHONES_FILE = os.environ.get("PHONE_RELAY_PHONES", os.path.join(CHECK_DIR, "phones.json"))


def load_phones():
    try:
        with open(PHONES_FILE) as f:
            data = json.load(f)
    except (OSError, ValueError):
        return {}
    return {str(k): str(v) for k, v in data.items() if re.fullmatch(r"[a-z0-9]+", str(k))}


PHONES = load_phones()
SESSION_PACKAGES = (
    "com.simplyprofound.sentencestudio.compose.session",
    "com.simplyprofound.sentencestudio.session",
)
KEYS = {"BACK", "ENTER", "DEL", "FORWARD_DEL", "TAB", "ESCAPE", "DPAD_UP", "DPAD_DOWN",
        "DPAD_LEFT", "DPAD_RIGHT", "PAGE_UP", "PAGE_DOWN", "MOVE_HOME", "MOVE_END"}
# The session build's Ailoha agent listens on a port of its own (DebugAgentApplication), never
# the developer's 9233: what the relay forwards can only be the session's app.
AILOHA_DEVICE_PORT = 9234
# This Mac's port for each phone's forward: 9341, 9342, ... in the order of PHONES.
AILOHA_HOST_PORT = {name: 9341 + i for i, name in enumerate(PHONES)}
# Ports a phone is never carried to: the adb server (an app connecting to it would get a shell
# on every phone) and the Captain's own stack.
NEVER_REVERSE = {5037, 5081}
LEASE_IDLE = 40 * 60
REQUEST_READ = 30
PLACE = os.environ.get("PHONE_RELAY_DIR", "/Users/Shared/sstudio-phone-relay")
SOCKET = os.path.join(PLACE, "relay.sock")
DROP = os.path.join(PLACE, "drop")
HOLDS = os.path.join(CHECK_DIR, "state", "phone-holds.json")
LOG = os.path.join(CHECK_DIR, "phone-relay.log")
SDK = os.path.expanduser(os.environ.get("ANDROID_HOME", "~/Library/Android/sdk"))
ADB = os.path.join(SDK, "platform-tools", "adb")
SESSION_USER = os.environ.get("FEEDBACK_SESSION_USER", "lemuel")
ME = pwd.getpwuid(os.getuid()).pw_name
MAX_APK = 600 * 1024 * 1024


class Refused(Exception):
    pass


def log(who, request, outcome):
    line = {"at": time.strftime("%Y-%m-%dT%H:%M:%S%z"), "who": who, "op": request.get("op"),
            "phone": request.get("phone"), "outcome": outcome}
    os.makedirs(os.path.dirname(LOG), exist_ok=True)
    with open(LOG, "a") as f:
        f.write(json.dumps(line) + "\n")


def adb(serial, *args, timeout=60, binary=False):
    out = subprocess.run([ADB, "-s", serial, *args], capture_output=True, timeout=timeout)
    if out.returncode != 0:
        raise Refused(f"adb {args[0]} failed: {out.stderr.decode(errors='replace').strip()[:300]}")
    return out.stdout if binary else out.stdout.decode(errors="replace")


def aapt2():
    tools = os.path.join(SDK, "build-tools")
    for version in sorted(os.listdir(tools), reverse=True):
        candidate = os.path.join(tools, version, "aapt2")
        if os.access(candidate, os.X_OK):
            return candidate
    raise Refused("no aapt2 in the Android SDK's build-tools")


def holds():
    try:
        with open(HOLDS) as f:
            data = json.load(f)
    except (OSError, ValueError):
        return {}
    now = time.time()
    return {k: v for k, v in data.items() if v > now}


def write_holds(data):
    os.makedirs(os.path.dirname(HOLDS), exist_ok=True)
    tmp = HOLDS + ".part"
    with open(tmp, "w") as f:
        json.dump(data, f)
    os.replace(tmp, HOLDS)


def front(serial):
    """The package in front and whether it is pinned."""
    text = adb(serial, "shell", "dumpsys", "activity", "activities")
    top = re.search(r"topResumedActivity=ActivityRecord\{\S+ \S+ ([\w.]+)/", text)
    pinned = re.search(r"mLockTaskModeState=(\w+)", text)
    return (top.group(1) if top else None), (pinned.group(1) if pinned else "NONE")


def focused(serial):
    """The package whose window has the input focus ("android" for a system sheet)."""
    text = adb(serial, "shell", "dumpsys", "window")
    focus = re.search(r"mCurrentFocus=Window\{\S+ \S+ ([\w.]+)", text)
    return focus.group(1) if focus else None


def session_listens(port):
    """Whether a process of the session user listens on this Mac's port: the only kind of port a
    phone may be carried to. (lsof shows a user only its own sockets, so it runs as that user.)"""
    command = ["lsof", "-nP", "-a", "-u", SESSION_USER, f"-iTCP:{port}", "-sTCP:LISTEN"]
    if SESSION_USER != ME:
        command = ["sudo", "-n", "-u", SESSION_USER] + command
    try:
        out = subprocess.run(command, capture_output=True, text=True, timeout=20).stdout
    except (OSError, subprocess.TimeoutExpired):
        return False
    return len(out.strip().splitlines()) > 1


class Relay:
    def __init__(self):
        self.lock = threading.Lock()
        # phone -> {"token", "used", "package", "reverse": set(ports)}
        self.leases = {}
        # Phones whose give-back did not finish: tried again until it does.
        self.unfinished = {}

    # The phone a request may act on: its lease, still current, and the phone still free.
    def leased(self, request):
        phone = request.get("phone")
        lease = self.leases.get(phone)
        if not lease or lease["token"] != request.get("lease"):
            raise Refused(f"you do not hold {phone}: take it first")
        if phone in holds():
            self.give(phone, "the Captain holds it")
            raise Refused(f"the Captain took {phone} back; your lease ended")
        lease["used"] = time.time()
        return phone, PHONES[phone], lease

    def in_front(self, serial, lease, op=None):
        package, pinned = front(serial)
        if package != lease.get("package") or pinned == "NONE":
            raise Refused(f"your app is not pinned in front (in front: {package}, pinning: {pinned}); "
                          "start it again with start")
        # A system sheet over the app (Google Password Manager offering to save a sign-in, with
        # the Captain's account on it) has the focus while the app stays in front. Nothing may
        # see or touch it; Back dismisses it without choosing.
        focus = focused(serial)
        if focus != lease.get("package") and not (op == "key" and focus is not None):
            raise Refused(f"another window is over your app ({focus or 'unknown'}); "
                          "press key BACK to dismiss it, then go on")

    def give(self, phone, why, lease=None):
        lease = self.leases.pop(phone, None) or lease
        if not lease:
            return True
        serial = PHONES[phone]
        steps = [("shell", "am", "task", "lock", "stop")]
        for package in SESSION_PACKAGES:
            steps += [("shell", "am", "force-stop", package), ("uninstall", package)]
        steps += [("forward", "--remove", f"tcp:{AILOHA_HOST_PORT[phone]}")]
        steps += [("reverse", "--remove", f"tcp:{port}") for port in lease["reverse"]]
        for step in steps:
            try:
                adb(serial, *step, timeout=60)
            except (Refused, subprocess.TimeoutExpired):
                pass  # a step that had nothing to do fails too; what counts is checked below
        left = []
        try:
            installed = adb(serial, "shell", "pm", "list", "packages", timeout=30)
            left += [p for p in SESSION_PACKAGES if f"package:{p}\n" in installed + "\n"]
            if front(serial)[1] != "NONE":
                left.append("pinning")
            if any(f"tcp:{port}" in adb(serial, "reverse", "--list", timeout=20) for port in lease["reverse"]):
                left.append("a carried port")
        except (Refused, subprocess.TimeoutExpired) as e:
            left.append(f"the phone did not answer ({e})"[:160])
        if left:
            self.unfinished[phone] = lease
            log("relay", {"op": "give", "phone": phone}, f"give back incomplete ({why}): {', '.join(left)}")
            return False
        self.unfinished.pop(phone, None)
        log("relay", {"op": "give", "phone": phone}, f"given back: {why}")
        return True

    def expire(self):
        now = time.time()
        held = holds()
        for phone, lease in list(self.unfinished.items()):
            self.give(phone, "again", lease)
        for phone, lease in list(self.leases.items()):
            if now - lease["used"] > LEASE_IDLE:
                self.give(phone, "idle")
            elif phone in held:
                self.give(phone, "the Captain holds it")

    def handle(self, request, who):
        op = request.get("op")
        if op == "give-all":
            if who == SESSION_USER:
                raise Refused("give-all is the runner's")
            for phone in list(self.leases):
                self.give(phone, "the session ended")
            for phone, lease in list(self.unfinished.items()):
                self.give(phone, "again", lease)
            return {"unfinished": sorted(self.unfinished)}
        if op == "phones":
            attached = subprocess.run([ADB, "devices"], capture_output=True, text=True, timeout=20).stdout
            held = holds()
            return {"phones": [{"phone": name, "connected": f"{serial}\tdevice" in attached,
                                "held_by_captain": name in held, "taken": name in self.leases}
                               for name, serial in PHONES.items()]}
        phone = request.get("phone")
        if phone not in PHONES:
            raise Refused(f"no phone named {phone!r}; the phones are {', '.join(PHONES)}")
        serial = PHONES[phone]
        if op == "take":
            if phone in holds():
                raise Refused(f"the Captain holds {phone}")
            if phone in self.leases:
                raise Refused(f"{phone} is taken by another session")
            if phone in self.unfinished and not self.give(phone, "again", self.unfinished[phone]):
                raise Refused(f"{phone} is still being cleared from an earlier session")
            token = base64.urlsafe_b64encode(os.urandom(18)).decode()
            adb(serial, "get-state", timeout=20)
            self.leases[phone] = {"token": token, "used": time.time(), "package": None, "reverse": set()}
            return {"lease": token}
        phone, serial, lease = self.leased(request)
        if op == "give":
            self.give(phone, "the session gave it back")
            return {}
        if op == "install":
            return self.install(serial, lease, request.get("apk", ""))
        if op == "start":
            return self.start(serial, lease)
        if op == "stop":
            adb(serial, "shell", "am", "task", "lock", "stop")
            if lease["package"]:
                adb(serial, "shell", "am", "force-stop", lease["package"])
            return {}
        if op == "forward-ailoha":
            # Only to the session's own app, running and pinned: its agent's port is its own.
            self.in_front(serial, lease)
            port = AILOHA_HOST_PORT[phone]
            adb(serial, "forward", f"tcp:{port}", f"tcp:{AILOHA_DEVICE_PORT}")
            return {"port": port}
        if op == "reverse":
            port = request.get("port")
            if not isinstance(port, int) or isinstance(port, bool) or not 1024 <= port <= 65535 or port in NEVER_REVERSE:
                raise Refused("reverse takes the port of your own stack")
            if not session_listens(port):
                raise Refused(f"no process of {SESSION_USER}'s listens on port {port}; reverse carries only your own stack's port")
            adb(serial, "reverse", f"tcp:{port}", f"tcp:{port}")
            lease["reverse"].add(port)
            return {"port": port}
        # Everything below acts on the screen: only with the session's app pinned in front.
        self.in_front(serial, lease, op)
        if op == "key" and focused(serial) != lease["package"] and str(request.get("key", "")).upper() != "BACK":
            raise Refused("only BACK while another window is over your app")
        if op == "tap":
            x, y = self.numbers(request, "x", "y")
            adb(serial, "shell", "input", "tap", str(x), str(y))
            self.after(phone, serial, lease)
            return {}
        if op == "swipe":
            x1, y1, x2, y2 = self.numbers(request, "x1", "y1", "x2", "y2")
            ms = request.get("ms", 300)
            ms = ms if isinstance(ms, int) and not isinstance(ms, bool) else 300
            adb(serial, "shell", "input", "swipe", str(x1), str(y1), str(x2), str(y2), str(max(50, min(ms, 5000))))
            self.after(phone, serial, lease)
            return {}
        if op == "text":
            text = request.get("text", "")
            if not isinstance(text, str) or not text or len(text) > 500 or not text.isascii() or not text.isprintable():
                raise Refused("text takes up to 500 printable ASCII characters (for Korean, use ailoha ui fill)")
            escaped = "".join("%s" if c == " " else (c if c.isalnum() else "\\" + c) for c in text)
            adb(serial, "shell", "input", "text", escaped)
            self.after(phone, serial, lease)
            return {}
        if op == "key":
            key = str(request.get("key", "")).upper().removeprefix("KEYCODE_")
            if key not in KEYS:
                raise Refused(f"key takes one of {', '.join(sorted(KEYS))}")
            adb(serial, "shell", "input", "keyevent", "KEYCODE_" + key)
            self.after(phone, serial, lease, allow_sheet=True)
            return {}
        if op == "screenshot":
            png = adb(serial, "exec-out", "screencap", "-p", binary=True, timeout=30)
            # Checked again after: a picture of anything that came over the app in between is dropped.
            self.in_front(serial, lease)
            return {"png": base64.b64encode(png).decode()}
        if op == "logs":
            pid = adb(serial, "shell", "pidof", lease["package"]).strip()
            if not pid.isdigit():
                raise Refused("your app is not running")
            count = request.get("lines", 300)
            count = count if isinstance(count, int) and not isinstance(count, bool) and count > 0 else 300
            lines = adb(serial, "logcat", "-d", "--pid", pid, "-t", str(min(count, 2000)), timeout=30)
            return {"log": lines}
        raise Refused(f"no request named {op!r}")

    def after(self, phone, serial, lease, allow_sheet=False):
        """After an action: the session's app is still pinned in front. If another app came up
        (the session's app can start one), the lease ends at once: the next action could land
        on it."""
        for _ in range(2):  # the focus is briefly nobody's while a window changes
            package, pinned = front(serial)
            focus = focused(serial)
            if package == lease.get("package") and pinned != "NONE" and (focus == package or allow_sheet):
                return
            if focus is not None:
                break
            time.sleep(0.5)
        self.give(phone, f"another app came in front ({package}, focus {focus}, pinning {pinned})")
        raise Refused(f"another app came in front of yours after that action ({package}); your lease ended")

    @staticmethod
    def numbers(request, *names):
        values = []
        for name in names:
            value = request.get(name)
            if not isinstance(value, int) or isinstance(value, bool) or not 0 <= value <= 10000:
                raise Refused(f"{name} must be a whole number of pixels")
            values.append(value)
        return values

    def install(self, serial, lease, name):
        # The session leaves the APK in the drop folder, a file of its own user's.
        if not re.fullmatch(r"[\w.-]+\.apk", name or ""):
            raise Refused("install takes the name of an .apk file you put in " + DROP)
        path = os.path.join(DROP, name)
        try:
            # Non-blocking, so a FIFO left under the name cannot hold the relay; checked below.
            fd = os.open(path, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK)
        except OSError as e:
            raise Refused(f"cannot read {path}: {e.strerror}")
        with os.fdopen(fd, "rb") as source:
            info = os.fstat(source.fileno())
            if not stat.S_ISREG(info.st_mode) or pwd.getpwuid(info.st_uid).pw_name != SESSION_USER:
                raise Refused(f"{path} is not a file of {SESSION_USER}'s")
            if info.st_size > MAX_APK:
                raise Refused("the APK is larger than the relay takes")
            with tempfile.TemporaryDirectory(prefix="phone-relay-") as private:
                copy = os.path.join(private, "app.apk")
                with open(copy, "wb") as target:
                    shutil.copyfileobj(source, target)
                package = subprocess.run([aapt2(), "dump", "packagename", copy], capture_output=True,
                                         text=True, timeout=60).stdout.strip()
                if package not in SESSION_PACKAGES:
                    raise Refused(f"the APK's package is {package or 'unreadable'}; only {', '.join(SESSION_PACKAGES)} may be installed")
                adb(serial, "install", "-r", "-t", copy, timeout=300)
        lease["package"] = package
        return {"package": package}

    def start(self, serial, lease):
        package = lease.get("package")
        if not package:
            raise Refused("install your app first")
        adb(serial, "shell", "input", "keyevent", "KEYCODE_WAKEUP")
        adb(serial, "shell", "wm", "dismiss-keyguard")
        time.sleep(1)
        window = adb(serial, "shell", "dumpsys", "window")
        if re.search(r"mDreamingLockscreen=true|isKeyguardShowing=true|mShowingLockscreen=true", window):
            raise Refused("the phone stays locked (a lock code is set); the Captain has to remove it")
        activity = adb(serial, "shell", "cmd", "package", "resolve-activity", "--brief", package).strip().splitlines()[-1]
        if "/" not in activity:
            raise Refused(f"{package} has no activity to start")
        adb(serial, "shell", "am", "start", "-W", "-n", activity)
        tasks = adb(serial, "shell", "am", "stack", "list")
        task = re.search(r"taskId=(\d+): " + re.escape(package) + "/", tasks)
        if not task:
            raise Refused("the app did not come up")
        adb(serial, "shell", "am", "task", "lock", task.group(1))
        package_now, pinned = front(serial)
        if package_now != package or pinned == "NONE":
            raise Refused(f"the app could not be pinned (in front: {package_now}, pinning: {pinned})")
        return {"package": package, "pinned": pinned}


def peer_user(conn):
    # LOCAL_PEERCRED (SOL_LOCAL 0, option 1): struct xucred, the uid after the version field.
    raw = conn.getsockopt(0, 1, 76)
    uid = struct.unpack_from("I", raw, 4)[0]
    return pwd.getpwuid(uid).pw_name


def serve():
    relay = Relay()
    os.makedirs(PLACE, exist_ok=True)
    os.chmod(PLACE, 0o755)
    os.makedirs(DROP, exist_ok=True)
    # Anyone may leave a file, nobody may list or take another's (sticky, no read for others).
    os.chmod(DROP, 0o1733)
    if os.path.exists(SOCKET):
        os.unlink(SOCKET)
    server = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
    server.bind(SOCKET)
    os.chmod(SOCKET, 0o666)
    server.listen(4)
    server.settimeout(30)
    me = os.path.realpath(__file__)
    started = os.stat(me).st_mtime
    allowed = {SESSION_USER, ME}
    while True:
        with relay.lock:
            relay.expire()
        # A new version of this file (the runner's checkout follows main): end, launchd starts it again.
        if not relay.leases and os.stat(me).st_mtime != started:
            server.close()
            os.unlink(SOCKET)
            return
        try:
            conn, _ = server.accept()
        except socket.timeout:
            continue
        with conn:
            # One request has REQUEST_READ seconds to arrive, whole: a client that sends slowly
            # does not hold the relay.
            deadline = time.time() + REQUEST_READ
            who, request = "?", {}
            try:
                who = peer_user(conn)
                data = b""
                while not data.endswith(b"\n") and len(data) < 65536:
                    left = deadline - time.time()
                    if left <= 0:
                        raise Refused("the request did not arrive in time")
                    conn.settimeout(left)
                    chunk = conn.recv(65536)
                    if not chunk:
                        break
                    data += chunk
                request = json.loads(data or b"{}")
                if not isinstance(request, dict):
                    request = {}
                    raise Refused("a request is one JSON object")
                if who not in allowed:
                    raise Refused(f"{who} may not use the relay")
                with relay.lock:
                    reply = {"ok": True, **relay.handle(request, who)}
                log(who, request, "done")
            except Refused as e:
                reply = {"ok": False, "error": str(e)}
                log(who, request if isinstance(request, dict) else {}, "refused: " + str(e))
            except (socket.timeout, OSError) as e:
                reply = {"ok": False, "error": f"the request did not arrive: {e}"[:200]}
                log(who, {}, "refused: " + reply["error"])
            except Exception as e:  # one bad request does not end the relay
                reply = {"ok": False, "error": f"the relay failed: {type(e).__name__}: {e}"[:400]}
                log(who, {}, "failed: " + reply["error"])
            try:
                conn.sendall(json.dumps(reply).encode() + b"\n")
            except OSError:
                pass


def call(request, timeout=600):
    conn = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
    conn.settimeout(timeout)
    conn.connect(SOCKET)
    conn.sendall(json.dumps(request).encode() + b"\n")
    data = b""
    while True:
        chunk = conn.recv(1 << 20)
        if not chunk:
            break
        data += chunk
    return json.loads(data)


def main(argv):
    if not argv:
        print(__doc__)
        return 2
    command = argv[0]
    if command == "serve":
        serve()
        return 0
    if command == "call":
        print(json.dumps(call(json.loads(argv[1]))))
        return 0
    if command in ("hold", "free"):
        if len(argv) < 2 or argv[1] not in PHONES:
            print(f"name a phone: {', '.join(PHONES)}", file=sys.stderr)
            return 2
        data = holds()
        if command == "hold":
            minutes = int(argv[2]) if len(argv) > 2 else 240
            data[argv[1]] = time.time() + minutes * 60
            print(f"{argv[1]} is yours for {minutes} minutes; a session holding it loses it at its next request.")
        else:
            data.pop(argv[1], None)
            print(f"{argv[1]} is free for sessions again.")
        write_holds(data)
        return 0
    if command == "give-all":
        try:
            reply = call({"op": "give-all"}, timeout=240)
        except FileNotFoundError:
            return 0  # no relay running, so nothing is taken
        except (OSError, ValueError) as e:
            print(f"the relay did not answer: {e}", file=sys.stderr)
            return 1
        if not reply.get("ok") or reply.get("unfinished"):
            print("not given back: " + (", ".join(reply.get("unfinished", [])) or reply.get("error", "?")), file=sys.stderr)
            return 1
        return 0
    if command == "refusals":
        since = argv[argv.index("--since") + 1] if "--since" in argv else "19700101T000000Z"
        user = argv[argv.index("--user") + 1] if "--user" in argv else None
        start = time.mktime(time.strptime(since, "%Y%m%dT%H%M%SZ")) - time.timezone
        found = []
        try:
            with open(LOG) as f:
                for line in f:
                    try:
                        entry = json.loads(line)
                        at = time.mktime(time.strptime(entry["at"][:19], "%Y-%m-%dT%H:%M:%S"))
                    except (ValueError, KeyError):
                        continue
                    outcome = entry.get("outcome", "")
                    if at >= start and (outcome.startswith("refused") and (not user or entry.get("who") == user)
                                        or outcome.startswith("give back incomplete")):
                        found.append(f"{entry.get('op')} on {entry.get('phone')} ({entry['outcome'][9:][:120]})")
        except OSError:
            pass
        if found:
            print(f"{len(found)} request(s): " + "; ".join(found[:5]) + (" ..." if len(found) > 5 else ""))
        return 0
    if command == "install-agent":
        checkout = os.path.realpath(argv[1]) if len(argv) > 1 else os.path.dirname(os.path.dirname(os.path.realpath(__file__)))
        script = os.path.join(checkout, "scripts", "phone-relay.py")
        plist = os.path.expanduser("~/Library/LaunchAgents/com.sentencestudio.phone-relay.plist")
        with open(plist, "w") as f:
            f.write(f"""<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>Label</key><string>com.sentencestudio.phone-relay</string>
  <key>ProgramArguments</key><array><string>/usr/bin/python3</string><string>-I</string><string>{script}</string><string>serve</string></array>
  <key>EnvironmentVariables</key><dict><key>ANDROID_HOME</key><string>{SDK}</string></dict>
  <key>RunAtLoad</key><true/>
  <key>KeepAlive</key><true/>
  <key>ThrottleInterval</key><integer>30</integer>
  <key>StandardErrorPath</key><string>{os.path.join(CHECK_DIR, "state", "phone-relay.err")}</string>
</dict></plist>
""")
        uid = os.getuid()
        subprocess.run(["launchctl", "bootout", f"gui/{uid}", plist], capture_output=True)
        done = subprocess.run(["launchctl", "bootstrap", f"gui/{uid}", plist], capture_output=True, text=True)
        if done.returncode != 0:
            print("the agent could not be loaded: " + done.stderr.strip(), file=sys.stderr)
            return 1
        print(f"The relay runs from {script} and starts again with the Mac and after each change to that file.")
        return 0
    if command == "status":
        held = holds()
        reply = call({"op": "phones"}) if os.path.exists(SOCKET) else {"phones": []}
        for p in reply.get("phones", []):
            print(f"{p['phone']}: {'connected' if p['connected'] else 'not connected'}"
                  f"{', held by the Captain' if p['held_by_captain'] else ''}{', taken by a session' if p['taken'] else ''}")
        if not reply.get("phones"):
            print("the relay is not running; held: " + (", ".join(held) or "none"))
        return 0
    print(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
