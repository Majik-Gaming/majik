#!/usr/bin/env python3
"""Run one CI `dotnet test` and say what its failure was.

    ci-test-verdict.py dotnet test <arguments, with --results-directory>
    ci-test-verdict.py --self-test      real hang, crash and lost-channel runs (starts testhosts)

The blame collector learns of a test's start and end over its own socket to the testhost. When that
socket breaks, the tests go on, but Blame sees none of them: it names no test, and it kills the testhost
after the inactivity time however busy it is. Since test platform 18.7.1 (SDK 10.0.405) the break is
also logged as an error ("Test case event channel failed"), which fails a run whose tests all passed.

The exit code of dotnet test is kept, with one exception: a lost channel where the results file proves
the run finished and passed (xunit's "Finished:" line, no failed test and no other error) is a pass.

So that a hang is still named without the channel, xunit reports long-running tests itself, every third
of the blame inactivity time. A failed run prints one line, "ci-test-verdict: <VERDICT> ...", and the same
in the job summary. tools/pr-refresh.sh re-runs LOST-CHANNEL-UNFINISHED; it reads that word.
"""

import os
import re
import subprocess
import sys
import tempfile
import threading
import xml.etree.ElementTree as ET
from pathlib import Path

CHANNEL = "Test case event channel failed"
INACTIVITY = "The specified inactivity time of"
LONG_RUNNING = re.compile(r"\[Long Running Test\] '(.+)', Elapsed: (\d+):(\d\d):(\d\d)")
NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}


def option(command, name):
    return command[command.index(name) + 1] if name in command[:-1] else None


def seconds(text):
    match = re.fullmatch(r"(\d+)(ms|s|m|h)?", text or "")
    if not match:
        return None
    return int(match[1]) * {"ms": 0.001, None: 0.001, "s": 1, "m": 60, "h": 3600}[match[2]]


def run(command):
    """Runs the command, passing its output through. Returns (exit code, lines)."""
    process = subprocess.Popen(command, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    lines = []

    def copy():
        for raw in iter(process.stdout.readline, b""):
            sys.stdout.buffer.write(raw)
            sys.stdout.buffer.flush()
            lines.append(raw.decode("utf-8", "replace").rstrip("\r\n"))

    reader = threading.Thread(target=copy, daemon=True)
    reader.start()
    status = process.wait()
    reader.join(10)  # a child the run left behind can hold the pipe open
    return status, list(lines)


def read_trx(path):
    root = ET.parse(path).getroot()
    summary = root.find("t:ResultSummary", NS)
    counters = summary.find("t:Counters", NS).attrib
    stdout = summary.findtext("t:Output/t:StdOut", "", NS)
    errors, messages = [], []
    for info in summary.findall("t:RunInfos/t:RunInfo", NS):
        text = info.findtext("t:Text", "", NS)
        messages.append(text)
        if info.get("outcome") == "Error":
            errors.append(text)
    started = set(re.findall(r"\]\s+Starting:\s+(\S+)", stdout))
    finished = set(re.findall(r"\]\s+Finished:\s+(\S+)", stdout))
    return {
        "counts": {name: int(value) for name, value in counters.items()},
        "errors": errors,
        "messages": messages,
        "finished": bool(started) and started <= finished,
        "failed": [r.get("testName") for r in root.findall("t:Results/t:UnitTestResult", NS)
                   if r.get("outcome") == "Failed"],
    }


def lost_channel(messages):
    """True when the channel broke on its own. When Blame kills a healthy testhost the same error
    follows its inactivity message; a channel that broke earlier is reported before it."""
    for text in messages:
        if CHANNEL in text:
            return True
        if INACTIVITY in text:
            return False
    return False


def crash_names(lines):
    """The tests Blame says were running (only when its channel worked)."""
    for index, line in enumerate(lines):
        if line.startswith("The test running when the crash occurred"):
            names = []
            for name in lines[index + 1:]:
                if not name.strip() or name.startswith("This test may"):
                    break
                names.append(name.strip())
            return names
    return []


def judge(status, lines, results, interval):
    """(verdict, detail, exit code) of a run that did not exit 0."""
    if len(results) != 1:
        return "NO-RESULTS", f"{len(results)} results files; see the log (build or startup failure)", status
    trx = results[0]
    counts = trx["counts"]
    failed = sum(counts.get(name, 0) for name in ("failed", "error", "timeout", "aborted"))
    lost = lost_channel(trx["messages"])
    elapsed = {}
    for line in lines:
        match = LONG_RUNNING.search(line)
        if match:
            took = int(match[2]) * 3600 + int(match[3]) * 60 + int(match[4])
            elapsed[match[1]] = max(took, elapsed.get(match[1], 0))
    # Reported twice or more: running for two thirds of the inactivity time.
    hung = sorted(name for name, took in elapsed.items() if interval and took >= 2 * interval)
    ran = f"{counts.get('executed', 0)} tests ran"
    blind = "event channel lost; " if lost else ""

    if failed:
        return "TESTS-FAILED", f"{blind}{failed} failed: {', '.join(trx['failed'][:5])}", status
    if (status == 1 and lost and trx["finished"] and counts.get("executed", 0) > 0
            and counts.get("passed") == counts.get("executed")
            and all(CHANNEL in text for text in trx["errors"])):
        return "LOST-CHANNEL-PASSED", f"all {counts['passed']} tests that ran passed and the run finished", 0
    if not trx["finished"]:
        inactive = any(INACTIVITY in text for text in trx["messages"])
        if inactive and not lost:
            names = crash_names(lines) or hung
            return "HANG", f"{', '.join(names) or 'no test named'} ({ran})", status
        if hung:
            return "HANG", f"{blind}{', '.join(hung)} ({ran})", status
        if lost and inactive:
            return "LOST-CHANNEL-UNFINISHED", (
                f"{ran}, then the testhost was killed with tests left; the hang detector saw no test "
                "after the channel broke and no test was long-running: not a test failure, re-run"), status
        names = crash_names(lines)
        return "ABORTED", f"{blind}the run did not finish ({ran}) {', '.join(names)}".rstrip(), status
    return "ERROR", f"{blind}no test failed; {'; '.join(trx['errors'])[:300] or f'exit {status}'}", status


def verdict(command):
    directory = option(command, "--results-directory")
    if not directory:
        sys.exit("ci-test-verdict: the command needs --results-directory")
    directory = Path(directory)
    command = list(command)
    if not any(argument == "trx" or argument.startswith("trx;") for argument in command):
        command += ["--logger", "trx"]
    interval = 0
    timeout = seconds(option(command, "--blame-hang-timeout"))
    if timeout:
        interval = max(1, int(timeout // 3))
        command += ["--", f"xUnit.LongRunningTestSeconds={interval}", "xUnit.DiagnosticMessages=true"]

    before = set(directory.glob("*.trx"))
    status, lines = run(command)
    if status == 0:
        return 0, "", ""

    results = []
    for path in sorted(set(directory.glob("*.trx")) - before):
        try:
            results.append(read_trx(path))
        except (OSError, ET.ParseError, AttributeError, ValueError) as error:
            print(f"ci-test-verdict: could not read {path.name}: {error}")
    name, detail, code = judge(status, lines, results, interval)
    detail = " ".join(detail.split())
    print(f"ci-test-verdict: {name} {detail}")
    if os.environ.get("GITHUB_ACTIONS") == "true":
        level = "warning" if code == 0 else "error"
        print(f"::{level} title=test run: {name}::{detail}")
    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as out:
            outcome = "passed" if code == 0 else "failed"
            out.write(f"### Test run {outcome}: {name}\n\n`{detail.replace('`', chr(39))}`\n\n")
    sys.stdout.flush()
    return code, name, detail


# --- self-test: the real test platform, on a project written to a temporary folder -----------------

FIXTURE = """
using System;
using System.Linq;
using System.Threading;
using Xunit;

// A fixture: xunit builds it before the first test, whatever order the tests run in.
public class Channel
{
    public Channel()
    {
        if (!(Environment.GetEnvironmentVariable("CASE") ?? "").Contains("lost")) return;
        // Close the testhost's end of the blame collector's event channel.
        var type = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType("Microsoft.VisualStudio.TestPlatform.CommunicationUtilities.DataCollectionTestCaseEventSender"))
            .First(t => t != null)!;
        var sender = type.GetProperty("Instance")!.GetValue(null)!;
        type.GetMethod("Close")!.Invoke(sender, null);
    }
}

public class Cases : IClassFixture<Channel>
{
    private static string Mode => Environment.GetEnvironmentVariable("CASE") ?? "";

    private static void Slow() { if (Mode.Contains("slow")) Thread.Sleep(TimeSpan.FromSeconds(5)); }

    [Fact] public void A_First() { }

    [Fact]
    public void B_Second()
    {
        if (Mode.Contains("hang")) Thread.Sleep(TimeSpan.FromMinutes(5));
        if (Mode.Contains("crash")) Environment.FailFast("planted crash");
        Assert.DoesNotContain("fail", Mode);
    }

    [Fact] public void C_1() => Slow();
    [Fact] public void C_2() => Slow();
    [Fact] public void C_3() => Slow();
    [Fact] public void C_4() => Slow();
    [Fact] public void C_5() => Slow();
    [Fact] public void C_6() => Slow();
}
"""

# case, exit code is 0, verdict, a word the detail must hold
CASES = [
    ("ok", True, "", ""),
    ("lost", True, "LOST-CHANNEL-PASSED", "all 8 tests"),
    ("lost-fail", False, "TESTS-FAILED", "B_Second"),
    ("fail", False, "TESTS-FAILED", "B_Second"),
    ("crash", False, "ABORTED", "did not finish"),
    ("lost-crash", False, "ABORTED", "did not finish"),
    ("hang", False, "HANG", "Cases.B_Second"),
    ("lost-hang", False, "HANG", "Cases.B_Second"),
    # The case seen in CI: a healthy run outlives the inactivity time with Blame blind.
    ("lost-slow", False, "LOST-CHANNEL-UNFINISHED", "re-run"),
]


def self_test():
    repo = Path(__file__).resolve().parent.parent
    packages = (repo / "Directory.Packages.props").read_text(encoding="utf-8-sig")
    versions = dict(re.findall(r'PackageVersion Include="([^"]+)" Version="([^"]+)"', packages))
    references = "".join(
        f'<PackageReference Include="{name}" Version="{versions[name]}" />'
        for name in ("Microsoft.NET.Test.Sdk", "xunit", "xunit.runner.visualstudio"))
    wrong = []
    for variable in ("GITHUB_STEP_SUMMARY", "GITHUB_ACTIONS"):  # planted failures are not this job's
        os.environ.pop(variable, None)
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as folder:
        folder = Path(folder)
        (folder / "Directory.Build.props").write_text("<Project/>")
        (folder / "Directory.Packages.props").write_text(
            "<Project><PropertyGroup><ManagePackageVersionsCentrally>false"
            "</ManagePackageVersionsCentrally></PropertyGroup></Project>")
        (folder / "global.json").write_bytes((repo / "global.json").read_bytes())
        (folder / "Cases.cs").write_text(FIXTURE)
        (folder / "Cases.csproj").write_text(
            '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework>'
            f"</PropertyGroup><ItemGroup>{references}</ItemGroup></Project>")
        home = os.getcwd()
        os.chdir(folder)
        try:
            subprocess.run(["dotnet", "build", "--nologo", "-v", "quiet"], check=True)
            for case, passes, expected, word in CASES:
                print(f"--- ci-test-verdict self-test: {case}", flush=True)
                os.environ["CASE"] = case
                code, name, detail = verdict([
                    "dotnet", "test", "Cases.csproj", "--no-build", "--blame-hang",
                    "--blame-hang-timeout", "20s", "--blame-hang-dump-type", "none",
                    "--results-directory", str(folder / "results" / case)])
                if (code == 0) != passes or name != expected or word not in detail:
                    wrong.append(f"{case}: exit {code}, {name or '(none)'} {detail}")
        finally:
            os.chdir(home)
    for line in wrong:
        print(f"ci-test-verdict self-test FAILED: {line}")
    if not wrong:
        print(f"ci-test-verdict: self-test passed ({len(CASES)} cases)")
    return 1 if wrong else 0


if __name__ == "__main__":
    arguments = sys.argv[1:]
    if arguments == ["--self-test"]:
        sys.exit(self_test())
    if arguments[:2] != ["dotnet", "test"]:
        sys.exit(__doc__)
    sys.exit(verdict(arguments)[0])
