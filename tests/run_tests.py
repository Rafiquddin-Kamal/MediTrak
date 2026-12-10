#!/usr/bin/env python3
"""Runs every unit test one by one, each in its own process, and logs whether it passed or failed.

    python3 tests/run_tests.py              run all tests
    python3 tests/run_tests.py Encounter    run only tests whose name contains "Encounter"

Log: tests/logs/test-run-<date>_<time>.log      Exit code: 0 = no failures, 1 = something failed.
"""
import json
import re
import subprocess
import sys
import time
from datetime import datetime
from pathlib import Path

TESTS = Path(__file__).resolve().parent
PROJECT = TESTS / "MediTrak.Tests" / "MediTrak.Tests.csproj"
DLL = TESTS / "MediTrak.Tests" / "bin" / "Debug" / "net10.0" / "MediTrak.Tests.dll"
SUMMARY = re.compile(r"Total: (\d+), Errors: (\d+), Failed: (\d+), Skipped: (\d+)")
TIMEOUT_SECONDS = 60


def run(args, timeout=None):
    return subprocess.run(args, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                          encoding="utf-8", errors="replace", timeout=timeout)


def run_one(test_id):
    """Returns (PASS | FAIL | SKIP, runner output). Anything unexpected, such as a crash, counts as FAIL."""
    try:
        result = run(["dotnet", str(DLL), "-preEnumerateTheories", "-id", test_id, "-noLogo", "-noColor"], TIMEOUT_SECONDS)
    except subprocess.TimeoutExpired:
        return "FAIL", f"Timed out after {TIMEOUT_SECONDS} seconds."

    summary = SUMMARY.search(result.stdout)
    if result.returncode != 0 or not summary:
        return "FAIL", result.stdout
    total, errors, failed, skipped = map(int, summary.groups())
    if total == 0 or errors or failed:
        return "FAIL", result.stdout
    return ("SKIP" if skipped == total else "PASS"), result.stdout


def main():
    name_filter = sys.argv[1].lower() if len(sys.argv) > 1 else ""

    print("Building...", flush=True)
    build = run(["dotnet", "build", str(PROJECT), "-v", "quiet", "-nologo"])
    if build.returncode != 0:
        print(build.stdout + "\nBuild failed: no tests were run.")
        return 1

    listing = run(["dotnet", str(DLL), "-list", "full/json", "-preEnumerateTheories"])
    tests = sorted(json.loads(listing.stdout), key=lambda t: t["DisplayName"])
    tests = [t for t in tests if name_filter in t["DisplayName"].lower()]
    if not tests:
        print("No tests found.")
        return 1

    logs = TESTS / "logs"
    logs.mkdir(exist_ok=True)
    log_path = logs / f"test-run-{datetime.now():%Y-%m-%d_%H%M%S}.log"
    counts = {"PASS": 0, "FAIL": 0, "SKIP": 0}
    failed_names = []

    with log_path.open("w", encoding="utf-8") as log:
        def write(line):
            print(line, flush=True)
            log.write(line + "\n")
            log.flush()

        write(f"MediTrak unit tests - {datetime.now():%Y-%m-%d %H:%M:%S} - {len(tests)} tests")
        for number, test in enumerate(tests, 1):
            started = time.monotonic()
            status, output = run_one(test["ID"])
            counts[status] += 1
            write(f"[{number:>3}/{len(tests)}] {status}  {test['DisplayName']}  ({time.monotonic() - started:.2f}s)")
            if status == "FAIL":
                failed_names.append(test["DisplayName"])
            if status != "PASS":
                for line in output.strip().splitlines():
                    write("        " + line)

        write(f"\nPassed: {counts['PASS']}   Failed: {counts['FAIL']}   Skipped: {counts['SKIP']}   Total: {len(tests)}")
        for name in failed_names:
            write(f"  FAILED: {name}")

    print(f"Log: {log_path}")
    return 1 if counts["FAIL"] else 0


if __name__ == "__main__":
    sys.exit(main())
