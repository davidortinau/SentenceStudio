#!/usr/bin/env python3
"""Whether a fix session ran the app where its change needs it, and reviewed its own diff,
before the reviewer on GitHub is asked to read the pull request.

Why (Captain, 2026-12-15: the share of Lem's pull requests the reviewer recommends merging on
its first read was about 8%). Of 77 first reviews that said "Fix first" from 2026-11-28 on, 34
were held up only by a run of the app that was missing or partial: iOS run when Android had
changed too, Korean never set, the screen never reached. So the runner looks for itself, from
the session's run record, and sends the session back once for what is missing
(scripts/admin-feedback-check.sh, runs_gate).

The run record is `session-runs.jsonl` in the session worktree's git folder (not tracked), one
JSON object per line, written by the session's scripts:

  {"kind": "run", "client": "ios"|"android"|"web", "locale": "en"|"ko", "at": ..., "src_tree": ...,
   "file": "<the screenshot>", "sha256": "<of the screenshot>"}
  {"kind": "skip", "client": ..., "reason": "<a sentence>", "at": ..., "src_tree": ...}
  {"kind": "review", "at": ..., "src_tree": ..., "must_fix": <n>, "file": "<the findings>",
   "cost_usd": <dollars>}

src_tree is the tree id of src/ as it was built or reviewed (scripts/session-src-tree.sh). An
entry counts only when it equals `git rev-parse <head>:src`: a run of other code than what was
pushed says nothing about the pull request. A run counts only while its screenshot is there with
the same contents.

Which clients a change needs (the same list as docs/app-run-acceptance.md):
  src/SentenceStudio.Native.iOS/      ios
  src/SentenceStudio.Native.Android/  android
  src/SentenceStudio.Native/          ios and android (the shared native code)
  src/SentenceStudio.UI/, src/SentenceStudio.WebApp/   web
  src/**/AppResources*.resx           Korean on every client that is needed; when the
                                      resources are the only screen change, all three clients
                                      (which client uses a changed key is not worked out here)
Nothing under tests/, docs/ or scripts/, no test project and no Markdown file ever needs a run.
Every other change under src/ (the API, the domain, the MAUI heads) needs no run here, but any
change under src/ needs the self-review (scripts/session-review.sh) of the code pushed, with no
must-fix item left.

  admin-feedback-runs.py required --base REF --head REF [--repo-dir DIR]
      Prints {"clients": [...], "korean": bool, "src_changed": bool} for the change base...head.
  admin-feedback-runs.py check --tree DIR --head SHA [--base REF] [--as USER] [--json FILE]
                               [--missing FILE] [--line]
      Reads the record of the worktree DIR and prints what it shows for the commit SHA:
      {"required", "korean", "satisfied", "korean_seen", "review", "missing"}. With --line it
      prints the one line for the run's summary instead, "RUNS: complete", "RUNS: incomplete
      (<what>)", "RUNS: not needed" or "RUNS: not checked (<why>)"; --json writes the JSON to a
      file, and --missing what is missing, one item a line, for the prompt that sends the
      session back. --as names the macOS user the worktree belongs to: every command that reads
      it runs as that user (admin-feedback-verify.py, become). --base defaults to origin/main.

Exit 0 whatever is found; 2 on bad arguments. Nothing here talks to GitHub.
"""
import importlib.util
import json
import re
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
CLIENTS = ("ios", "android", "web")
LOCALES = ("en", "ko")
RECORD = "session-runs.jsonl"
# How much of the record is read: a session that writes more than this is not reading it.
MOST = 2_000_000
TREE_ID = re.compile(r"^[0-9a-f]{40}([0-9a-f]{24})?$")
NAMES = {"ios": "iOS", "android": "Android", "web": "web"}
# The start of every command that touches the worktree (see --as).
AS = []


def become(user):
    """The same command admin-feedback-verify.py and admin-feedback-check.sh run a session
    user's commands with, taken from the first so there is one copy of it here."""
    spec = importlib.util.spec_from_file_location("admin_feedback_verify", HERE / "admin-feedback-verify.py")
    verify = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(verify)
    return verify.become(user)


def tool(command, limit=120):
    return subprocess.run([*AS, *command], capture_output=True, text=True, errors="replace", timeout=limit,
                          cwd="/" if AS else None)


def git(tree, *args):
    done = tool(["git", "-C", str(tree), *args])
    if done.returncode != 0:
        raise RuntimeError(f"git {' '.join(args[:2])} failed: {(done.stderr or done.stdout).strip()[:200]}")
    return done.stdout


# ---------------------------------------------------------------- what a change needs

def is_test_path(path):
    for part in Path(path).parts[:-1]:
        lowered = part.lower()
        if lowered in ("tests", "test") or lowered.endswith(".tests") or part.endswith("Tests"):
            return True
    return False


def needs_nothing(path):
    return (path.startswith(("tests/", "docs/", "scripts/")) or path.lower().endswith(".md")
            or is_test_path(path))


def required(paths):
    """(clients in a fixed order, Korean needed, src/ changed) for the changed paths."""
    clients, korean, src = set(), False, False
    for path in paths:
        if not path.startswith("src/") or needs_nothing(path):
            continue
        src = True
        if re.search(r"(^|/)AppResources[^/]*\.resx$", path):
            korean = True
        elif path.startswith("src/SentenceStudio.Native.iOS/"):
            clients.add("ios")
        elif path.startswith("src/SentenceStudio.Native.Android/"):
            clients.add("android")
        elif path.startswith("src/SentenceStudio.Native/"):
            clients.update(("ios", "android"))
        elif path.startswith(("src/SentenceStudio.UI/", "src/SentenceStudio.WebApp/")):
            clients.add("web")
    if korean and not clients:
        clients.update(CLIENTS)
    return [client for client in CLIENTS if client in clients], korean, src


def changed_paths(tree, base, head):
    # With -z each path is one NUL-ended field, whatever is in its name.
    return [path for path in git(tree, "diff", "--no-renames", "--name-only", "-z", f"{base}...{head}").split("\0") if path]


# ---------------------------------------------------------------- what the record shows

def read_record(tree):
    """The record's entries, oldest first. A missing record is no entries."""
    folder = git(tree, "rev-parse", "--absolute-git-dir").strip()
    done = tool(["/usr/bin/head", "-c", str(MOST), "--", f"{folder}/{RECORD}"])
    if done.returncode != 0:
        return []
    entries = []
    for line in done.stdout.splitlines():
        try:
            entry = json.loads(line)
        except ValueError:
            continue
        if isinstance(entry, dict):
            entries.append(entry)
    return entries


def screenshot_holds(entry):
    """Whether a run's screenshot is still there with the contents the record names."""
    file, digest = entry.get("file"), entry.get("sha256")
    if not isinstance(file, str) or not file.startswith("/") or not isinstance(digest, str):
        return False
    try:
        done = tool(["/usr/bin/shasum", "-a", "256", "--", file], limit=60)
    except subprocess.TimeoutExpired:
        return False
    return done.returncode == 0 and done.stdout.split(" ", 1)[0].strip().lower() == digest.strip().lower()


def assess(clients, korean, src, entries, head_tree, holds=screenshot_holds):
    """What the record shows against what the change needs. holds is replaced in tests."""
    current = [entry for entry in entries if entry.get("src_tree") == head_tree]
    runs, skips, earlier = {}, {}, set()
    for entry in entries:
        if entry.get("kind") == "run" and entry.get("client") in CLIENTS and entry.get("src_tree") != head_tree:
            earlier.add(entry["client"])
    for entry in current:
        client = entry.get("client")
        if entry.get("kind") == "run" and client in CLIENTS and entry.get("locale") in LOCALES and holds(entry):
            runs.setdefault(client, set()).add(entry["locale"])
        elif entry.get("kind") == "skip" and client in CLIENTS:
            reason = re.sub(r"\s+", " ", str(entry.get("reason") or "")).strip()
            if reason:
                skips[client] = reason[:300]
    reviews = [entry for entry in current if entry.get("kind") == "review" and isinstance(entry.get("must_fix"), int)]

    satisfied, missing = {}, []
    korean_seen = True
    for client in clients:
        name = NAMES[client]
        if client in runs:
            satisfied[client] = "run"
        elif client in skips:
            satisfied[client] = f"skip: {skips[client]}"
        else:
            satisfied[client] = None
            again = " (the runs recorded were of other code than this commit's: build and run it again)" \
                if client in earlier else ""
            missing.append((f"{name} run", f"a run of the {name} app at this commit, with a screenshot, or a skip "
                            f"with its reason (scripts/session-runs.sh skip {client} \"<reason>\"){again}"))
        if korean and client not in skips and "ko" not in runs.get(client, set()):
            korean_seen = False
            missing.append((f"{name} Korean run", f"a run of the {name} app in Korean at this commit: the "
                            "change touches the app's text (AppResources), so the Korean screen is seen too"))
    review = None
    if reviews:
        review = {"must_fix": reviews[-1]["must_fix"]}
    if src:
        if review is None:
            missing.append(("self-review", "the self-review of this commit's src/ (scripts/session-review.sh "
                            "<description file>), run after the last change to src/"))
        elif review["must_fix"] > 0:
            count = review["must_fix"]
            missing.append(("self-review must-fix", f"the self-review found {count} must-fix "
                            f"item{'s' if count != 1 else ''} at this commit: fix them, then run it again"))
    return {
        "required": clients,
        "korean": korean,
        "satisfied": satisfied,
        "korean_seen": korean_seen,
        "review": review,
        "missing": [long for _, long in missing],
        "missing_short": [short for short, _ in missing],
    }


def summary_line(result):
    if not result["required"] and not result["missing"] and result["review"] is None:
        return "RUNS: not needed"
    if result["missing"]:
        return f"RUNS: incomplete ({'; '.join(result['missing_short'])})"
    parts = [f"{NAMES[client]} {result['satisfied'][client].split(':', 1)[0]}" for client in result["required"]]
    if result["korean"]:
        parts.append("Korean seen")
    if result["review"] is not None:
        parts.append("self-review clean")
    return "RUNS: complete (" + ", ".join(parts) + ")"


# ---------------------------------------------------------------- the commands

def option(args, name):
    if name in args:
        position = args.index(name)
        if position + 1 < len(args):
            return args[position + 1]
    return None


def write(path, text):
    if path:
        Path(path).write_text(text, encoding="utf-8")


def check(args):
    tree, head = option(args, "--tree"), option(args, "--head")
    if not tree or not head or not re.fullmatch(r"[0-9a-f]{7,64}", head):
        print(__doc__)
        return 2
    base = option(args, "--base") or "origin/main"
    user = option(args, "--as")
    if user:
        try:
            AS[:] = become(user)
        except KeyError:
            print(f"--as {user}: no such macOS user, or not one apart from this one", file=sys.stderr)
            return 2
    try:
        clients, korean, src = required(changed_paths(tree, base, head))
        found = tool(["git", "-C", str(tree), "rev-parse", "--verify", "-q", f"{head}:src"])
        head_tree = found.stdout.strip() if found.returncode == 0 else ""
        if head_tree and not TREE_ID.match(head_tree):
            raise RuntimeError("the head's src/ is not a tree")
        entries = read_record(tree) if (clients or src) else []
    except (RuntimeError, subprocess.TimeoutExpired, OSError) as error:
        print(error, file=sys.stderr)
        line = f"RUNS: not checked (the worktree could not be read: {str(error)[:150]})"
        write(option(args, "--json"), json.dumps({"error": str(error)[:300]}) + "\n")
        write(option(args, "--missing"), "")
        print(line if "--line" in args else json.dumps({"error": str(error)[:300]}))
        return 0
    result = assess(clients, korean, src, entries, head_tree)
    line = summary_line(result)
    result["line"] = line
    write(option(args, "--json"), json.dumps(result, indent=1) + "\n")
    write(option(args, "--missing"), "".join(f"- {item}\n" for item in result["missing"]))
    print(line if "--line" in args else json.dumps(result, indent=1))
    return 0


def main(args):
    if args and args[0] == "required":
        base, head = option(args, "--base"), option(args, "--head")
        if not base or not head:
            print(__doc__)
            return 2
        try:
            clients, korean, src = required(changed_paths(option(args, "--repo-dir") or ".", base, head))
        except (RuntimeError, subprocess.TimeoutExpired, OSError) as error:
            print(error, file=sys.stderr)
            return 1
        print(json.dumps({"clients": clients, "korean": korean, "src_changed": src}))
        return 0
    if args and args[0] == "check":
        return check(args[1:])
    print(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
