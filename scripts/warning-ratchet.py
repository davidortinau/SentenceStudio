#!/usr/bin/env python3
"""The compiler-warning ratchet (docs/quality-gates.md): a build may not add warnings.

    scripts/warning-ratchet.py check  BUILD BUILD_LOG   fail if any count went up
    scripts/warning-ratchet.py record BUILD BUILD_LOG   write the counts as the new baseline

BUILD names one CI build (the ci.yml build matrix's `project`). BUILD_LOG is the output of its
`dotnet build`. Warnings are counted once each (by file, position and code), per project (the
.csproj a warning names) and warning code, and compared with scripts/warning-baseline.json.
A count above its baseline fails, and so does a code or project the baseline does not have.
A count below it passes and says so: record it then, so the ratchet holds the gain.

NuGet's own warnings (NU...) are not counted: restore and audit results change with the network
and with advisories published elsewhere, not with the code. CI's SDKs float, so a new SDK or
analyzer release can add warnings with no code change; then, and only then, the baseline is
recorded again, in a commit of its own that names the SDK change.
"""
import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
CONFIG_FAULTS = re.compile(r"warning (MultipleGlobalAnalyzerKeys|InvalidSeverityInAnalyzerConfig|MultipleGlobalAnalyzerSections)\b")
BASELINE = ROOT / "scripts" / "warning-baseline.json"

WARNING = re.compile(
    r"^(?P<file>.*?)(?:\((?P<pos>[\d,]+)\))?\s*:\s*warning\s+(?P<code>[A-Za-z]+\d+)\s*:.*?\[(?P<proj>[^\]]+\.csproj)[^\]]*\]\s*$"
)


def relative(path):
    """A path as the repository names it, whichever machine built it."""
    text = path.replace("\\", "/")
    for marker in ("/src/", "/tests/", "/tools/"):
        if marker in text:
            return text[text.index(marker) + 1:]
    return pathlib.PurePosixPath(text).name


def counts(log_text):
    """{project: {code: count}}, each distinct warning once."""
    seen, result = set(), {}
    for line in log_text.splitlines():
        match = WARNING.match(line.strip())
        if not match or match["code"].upper().startswith("NU"):
            continue
        project = pathlib.PurePosixPath(match["proj"].replace("\\", "/")).stem
        key = (relative(match["file"]), match["pos"] or "", match["code"], project)
        if key in seen:
            continue
        seen.add(key)
        codes = result.setdefault(project, {})
        codes[match["code"]] = codes.get(match["code"], 0) + 1
    return result


def compare(now, before):
    """(rises, falls) as lists of 'project code: before -> now' lines."""
    rises, falls = [], []
    for project in sorted(set(now) | set(before)):
        for code in sorted(set(now.get(project, {})) | set(before.get(project, {}))):
            was, is_ = before.get(project, {}).get(code, 0), now.get(project, {}).get(code, 0)
            line = f"{project} {code}: {was} -> {is_}"
            if is_ > was:
                rises.append(line)
            elif is_ < was:
                falls.append(line)
    return rises, falls


def main(argv):
    if len(argv) != 4 or argv[1] not in ("check", "record"):
        print(__doc__)
        return 2
    mode, build, log = argv[1], argv[2], pathlib.Path(argv[3])
    text = log.read_text(encoding="utf-8", errors="replace")
    broken = sorted({m for m in CONFIG_FAULTS.findall(text)})
    if broken:
        # A conflicting or invalid analyzer config unsets the gates' severities without an error.
        print(f"FAIL: {build}: the analyzer configuration is broken ({', '.join(broken)}); the gates are off")
        return 1
    now = counts(text)
    baseline = json.loads(BASELINE.read_text(encoding="utf-8")) if BASELINE.exists() else {}
    if mode == "record":
        baseline[build] = now
        BASELINE.write_text(json.dumps(baseline, indent=2, sort_keys=True) + "\n", encoding="utf-8")
        total = sum(sum(c.values()) for c in now.values())
        print(f"recorded {total} warnings for {build} in scripts/warning-baseline.json")
        return 0
    if build not in baseline:
        print(f"FAIL: {build} has no baseline; run scripts/warning-ratchet.py record {build} <log>")
        return 1
    rises, falls = compare(now, baseline[build])
    for line in falls:
        print(f"fewer: {line}")
    if rises:
        for line in rises:
            print(f"MORE: {line}")
        print(f"FAIL: {build} has more compiler warnings than its baseline. Fix the new warnings "
              "(do not suppress them); scripts/warning-baseline.json only goes down.")
        return 1
    total = sum(sum(c.values()) for c in now.values())
    note = "; record the lower counts to hold them" if falls else ""
    print(f"ok: {build} has {total} warnings, none above its baseline{note}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
