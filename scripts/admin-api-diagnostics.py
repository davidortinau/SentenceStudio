#!/usr/bin/env python3
"""What scripts/admin-api.sh does with a diagnostics answer: show it, keep it, compare two.

  show <file>                               the JSON, with every UTC time also given in St. Louis time
  token <file>                              checks a GET /api/admin/token answer holds "diagnostics"
  record <dir> <report> <host> <status> <file>
                                            appends the answer to <dir>/YYYY-MM-DD.jsonl (St. Louis day)
  snapshot <dir> <name> <host> <schema file> <tables file>
                                            keeps the two reports as <dir>/snapshots/<name>.json
  diff <dir> <before> <after>               what changed between two snapshots, and nothing else

No network: the shell script sends the requests. Times shown are America/Chicago (AGENTS.md).
"""

import datetime
import json
import os
import re
import sys
from zoneinfo import ZoneInfo

LOCAL = ZoneInfo("America/Chicago")
UTC_TIME = re.compile(r"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?Z$")
NAME = re.compile(r"^[A-Za-z0-9._-]{1,64}$")


def now_utc():
    return datetime.datetime.now(datetime.timezone.utc)


def parse_utc(text):
    # Python reads at most 6 fractional digits; .NET writes up to 7.
    text = re.sub(r"(\.\d{6})\d+Z$", r"\1Z", text)
    return datetime.datetime.fromisoformat(text.replace("Z", "+00:00"))


def local(when):
    """As the Captain reads a time: 7:41 PM CST Dec 20, 2026."""
    at = when.astimezone(LOCAL)
    hour = at.strftime("%I").lstrip("0") or "12"
    return "%s:%s %s %s %s %d, %d" % (hour, at.strftime("%M"), at.strftime("%p"), at.tzname(),
                                        at.strftime("%b"), at.day, at.year)


def with_local_times(value):
    """Each UTC time string becomes {"utc": ..., "local": ...}, so the answer reads in local time
    and keeps the exact value."""
    if isinstance(value, dict):
        return {key: with_local_times(item) for key, item in value.items()}
    if isinstance(value, list):
        return [with_local_times(item) for item in value]
    if isinstance(value, str) and UTC_TIME.match(value):
        return {"utc": value, "local": local(parse_utc(value))}
    return value


def load(path):
    with open(path, encoding="utf-8") as source:
        return json.load(source)


def show(path):
    print(json.dumps(with_local_times(load(path)), indent=2, ensure_ascii=True))
    return 0


def token(path):
    answer = load(path)
    permissions = answer.get("permissions") or []
    expires = answer.get("expiresAtUtc")
    when = local(parse_utc(expires)) if isinstance(expires, str) and UTC_TIME.match(expires) else "unknown"
    if "diagnostics" not in permissions:
        print("STOP: the token is live but does not hold diagnostics (it holds: %s)."
              % (", ".join(permissions) or "nothing"), file=sys.stderr)
        return 3
    print("token %s holds diagnostics; it expires %s" % (answer.get("name", "?"), when), file=sys.stderr)
    return 0


def private_folder(path):
    os.makedirs(path, mode=0o700, exist_ok=True)


def record(folder, report, host, status, path):
    private_folder(folder)
    at = now_utc()
    try:
        response = load(path)
    except (OSError, ValueError):
        response = None
    line = {
        "recordedAtUtc": at.strftime("%Y-%m-%dT%H:%M:%SZ"),
        "recordedAtLocal": local(at),
        "report": report,
        "host": host,
        "status": int(status),
        "response": response,
    }
    target = os.path.join(folder, at.astimezone(LOCAL).strftime("%Y-%m-%d") + ".jsonl")
    with open(target, "a", encoding="utf-8") as out:
        out.write(json.dumps(line, ensure_ascii=True) + "\n")
    print("recorded in %s" % target, file=sys.stderr)
    return 0


def snapshot_path(folder, name):
    if not NAME.match(name):
        print("STOP: a snapshot name is letters, digits, dot, dash and underscore", file=sys.stderr)
        sys.exit(2)
    return os.path.join(folder, "snapshots", name + ".json")


def snapshot(folder, name, host, schema_path, tables_path):
    target = snapshot_path(folder, name)
    if os.path.exists(target):
        print("STOP: snapshot %s already exists (%s); choose another name" % (name, target), file=sys.stderr)
        return 2
    private_folder(os.path.dirname(target))
    at = now_utc()
    kept = {
        "name": name,
        "takenAtUtc": at.strftime("%Y-%m-%dT%H:%M:%SZ"),
        "takenAtLocal": local(at),
        "host": host,
        "schema": load(schema_path),
        "tables": load(tables_path),
    }
    with open(target, "x", encoding="utf-8") as out:
        json.dump(kept, out, indent=2, ensure_ascii=True)
    print("snapshot %s kept in %s (%d tables)" % (name, target, len(kept["tables"].get("tables", []))))
    return 0


def keyed(items, *fields):
    return {tuple(item.get(field) for field in fields): item for item in items or []}


def diff(folder, before_name, after_name):
    before = load(snapshot_path(folder, before_name))
    after = load(snapshot_path(folder, after_name))
    lines = []
    if before.get("host") != after.get("host"):
        lines.append("host: %s -> %s" % (before.get("host"), after.get("host")))

    old_build = before["schema"].get("build") or {}
    new_build = after["schema"].get("build") or {}
    for field in ("version", "commit", "revision"):
        if old_build.get(field) != new_build.get(field):
            lines.append("build %s: %s -> %s" % (field, old_build.get(field), new_build.get(field)))

    old_migrations = keyed(before["schema"].get("migrations"), "context")
    new_migrations = keyed(after["schema"].get("migrations"), "context")
    for key in sorted(set(old_migrations) | set(new_migrations)):
        old = set((old_migrations.get(key) or {}).get("applied") or [])
        new = set((new_migrations.get(key) or {}).get("applied") or [])
        for migration in sorted(new - old):
            lines.append("migration applied (%s): %s" % (key[0], migration))
        for migration in sorted(old - new):
            lines.append("migration no longer applied (%s): %s" % (key[0], migration))
        unknown = (new_migrations.get(key) or {}).get("unknownToBuild") or []
        if unknown:
            lines.append("migrations the answering build does not know (%s): %s" % (key[0], ", ".join(unknown)))

    old_tables = keyed(before["schema"].get("tables"), "schema", "name")
    new_tables = keyed(after["schema"].get("tables"), "schema", "name")
    for key in sorted(set(new_tables) - set(old_tables)):
        lines.append("table added: %s.%s" % key)
    for key in sorted(set(old_tables) - set(new_tables)):
        lines.append("table removed: %s.%s" % key)
    for key in sorted(set(old_tables) & set(new_tables)):
        old_columns = keyed(old_tables[key].get("columns"), "name")
        new_columns = keyed(new_tables[key].get("columns"), "name")
        for column in sorted(set(new_columns) - set(old_columns)):
            item = new_columns[column]
            lines.append("column added: %s.%s.%s %s%s" % (key + column + (item.get("type"),)
                                                           + ("" if item.get("nullable") else " not null",)))
        for column in sorted(set(old_columns) - set(new_columns)):
            lines.append("column removed: %s.%s.%s" % (key + column))
        for column in sorted(set(old_columns) & set(new_columns)):
            old, new = old_columns[column], new_columns[column]
            if (old.get("type"), old.get("nullable")) != (new.get("type"), new.get("nullable")):
                lines.append("column changed: %s.%s.%s %s%s -> %s%s" % (
                    key + column + (old.get("type"), "" if old.get("nullable") else " not null",
                                    new.get("type"), "" if new.get("nullable") else " not null")))

    for kind, fields in (("index", ("schema", "table", "name")), ("trigger", ("schema", "table", "name")),
                         ("function", ("schema", "name"))):
        old = keyed(before["schema"].get(kind + ("es" if kind == "index" else "s")), *fields)
        new = keyed(after["schema"].get(kind + ("es" if kind == "index" else "s")), *fields)
        for key in sorted(set(new) - set(old)):
            lines.append("%s added: %s" % (kind, ".".join(key)))
        for key in sorted(set(old) - set(new)):
            lines.append("%s removed: %s" % (kind, ".".join(key)))

    old_counts = keyed(before["tables"].get("tables"), "schema", "name")
    new_counts = keyed(after["tables"].get("tables"), "schema", "name")
    for key in sorted(set(old_counts) | set(new_counts)):
        old = (old_counts.get(key) or {}).get("rows")
        new = (new_counts.get(key) or {}).get("rows")
        if old != new:
            change = "" if old is None or new is None else " (%+d)" % (new - old)
            lines.append("rows %s.%s: %s -> %s%s" % (key + (old, new, change)))

    for which, snap in (("before", before), ("after", after)):
        conforming = snap["schema"].get("nonConforming") or {}
        if any(conforming.values()) or snap["tables"].get("nonConformingNames"):
            lines.append("%s has values of another shape, left out: %s, table names %s"
                         % (which, json.dumps(conforming, sort_keys=True), snap["tables"].get("nonConformingNames")))

    print("%s (%s) -> %s (%s)" % (before_name, before.get("takenAtLocal"), after_name, after.get("takenAtLocal")))
    print("\n".join(lines) if lines else "no change")
    return 0


def main(argv):
    commands = {
        "show": (show, 1), "token": (token, 1), "record": (record, 5),
        "snapshot": (snapshot, 5), "diff": (diff, 3),
    }
    if len(argv) < 2 or argv[1] not in commands or len(argv) - 2 != commands[argv[1]][1]:
        print(__doc__, file=sys.stderr)
        return 2
    function, _ = commands[argv[1]]
    return function(*argv[2:])


if __name__ == "__main__":
    sys.exit(main(sys.argv))
