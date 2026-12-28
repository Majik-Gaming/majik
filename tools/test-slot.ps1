<#
Runs a command under a machine-wide limit on concurrent local test runs
(default 3). Since #4556 a testhost peaks at about 3 GB (Core.Tests); before it,
5-8 GB, and too many at once crashed the machine (Majik-Gaming-LLC/majik#4541). Measured
2026-12-07: 4 full suites at once add about 5 GB and finish 2.4x faster than in
sequence; 3 stays safe even for a checkout that predates #4556.

A run that starts no testhost (a shell test suite, a script self-test) takes a
--light slot instead (#6286): another class with its own count (default 4), so it
never leaves fewer slots for "dotnet test".

  tools/test-slot.sh  --light -- tools/pr-shepherd.tests.sh
  tools/test-slot.ps1 -- dotnet test Majik.Core.Tests --no-build
  tools/test-slot.ps1 -Slots 1 -- dotnet test Majik.sln --no-build -m:1
  tools/test-slot.sh  -- dotnet test Majik.Core.Tests --no-build    (Git Bash)
  tools/test-slot.sh  -Timeout 3h -- dotnet test ...
  tools/test-slot.sh  --full "<reason>" -- dotnet test Majik.Core.Tests --no-build

"dotnet test" of Majik.Core.Tests or Majik.Core.Api.Tests (by project, directory,
assembly, solution or the current directory) without --filter (or a --settings
file with a TestCaseFilter) runs for a long
time on a shared slot, so it is refused (exit 2) before it waits. A deliberate
full run passes --full "<reason>" (or -Full:<reason>) before "--"; the reason is
printed on stderr. Listing tests needs neither.

A filter that selects more than 2,000 known cases in Core, Api or Bot also
needs --full. MAJIK_TEST_SLOT_MAX_FILTERED sets the limit. Completed runs
teach the counts per test method without a discovery pass.

Normal slots: at most 3. $env:MAJIK_TEST_SLOTS can set a lower ceiling;
-Slots can lower the count for one call. Light slots use -Slots, else
$env:MAJIK_TEST_SLOTS_LIGHT, else 4. The command is a program, a .ps1 file, or a .sh file run
with Git Bash. The wrapper waits for a free slot, runs the command, and passes
its output and exit code through (130 if Ctrl+C stopped it).

While it waits, a line on stderr says who holds the slots: when each run started,
how long ago, and the first words of its command (no paths: logs get pasted into
public issues). It prints at once, again after every five minutes of waiting, and
when a holder goes over its time limit.

A wrapped command that calls the wrapper again runs in the slot it already has,
except that a normal call inside a --light run takes a normal slot of its own.

--light is refused (exit 2) for "dotnet test", "dotnet vstest" and the like, and
a --light run in which a testhost appears outside a normal slot is stopped with
exit 2: the limit of 3 cannot be got round by calling a test run light.

A mutation loop takes a slot for each mutant, not one around the loop: do not
wrap the loop script; have it call the wrapper for each mutant's test command.

A run may hold its slot for 30 minutes (#5795). -Timeout <n>[s|m|h] sets
another limit for one call (a bare number is minutes; at most 24 h). Waiting for
a slot does not count. A run over its limit is stopped, every process of it, the
slot is freed and the wrapper exits 124 with a line naming the limit and the
command. The call that takes the slot sets the limit: a nested one adds none.

"dotnet test" also gets --blame-hang with a third of the limit (10 minutes by
default) and a mini dump, unless the caller gives its own --blame-hang options:
when no test finishes for that long, the project's TestResults folder keeps the
tests that were running and the dump.

By default direct "dotnet test" and "dotnet vstest" fail if no test runs.
Discovery and callers that set RunConfiguration.TreatNoTestsAsError keep
their own behavior. A solution is checked across all its projects.

One solution can start several testhosts. Direct "dotnet test" solution
runs require -m:1 or its MSBuild equivalent before the run settings separator.
This applies to explicit solutions and to directories where dotnet selects a solution.
Name one test project to run it on its own.

A slot is a file the wrapper holds open for writing. Windows closes the handle
when the process ends, however it ends, so a killed or crashed wrapper cannot
leak a slot.

Nothing a run starts (testhost, Godot, ...) outlives it (#5244). The wrapper is
in a job object that Windows empties when the wrapper dies. When the command
ends or is interrupted, the wrapper ends what is left and only then frees the
slot. It also stops the run when the shell that called it dies, so do not detach
a run from its shell. The compiler server is left running; MSBuild nodes are not
reused inside a run. A slot left by a wrapper without a job object (an older
checkout) stays busy while its command runs.

A call that takes a slot, or is stopped while it waits for one, leaves one line
in a local record: UTC start, wait and run time in ms, a category from a fixed
list, whether a filter was given, and the exit code. No paths, arguments or
names. A newly measured filter adds its count. A wide filter refused before
queueing records status "refused" and its count.
tools/test-slot-times.ps1 summarizes a date range. The record is in
%LOCALAPPDATA%\majik\test-slot-times (times.jsonl and one older file, at most
2 MiB each). Writing it never changes the run: it gives up after a few seconds
without a word. A wrapper killed from outside leaves no line.
$env:MAJIK_TEST_SLOT_LOG_DIR overrides the folder; without it, a private
MAJIK_TEST_SLOT_DIR keeps the record in a folder beside it ("<dir>-times").

"dotnet build" (and publish, pack, msbuild) takes a build slot by itself, a
third class (default 3; -Slots, else $env:MAJIK_TEST_SLOTS_BUILD), so
builds queue behind each other and never behind tests:

  tools/test-slot.sh -- dotnet build Majik.Core.Tests

A build asked for by something that already holds a normal slot runs at once, in
that slot: a test slot holder that waited for a build slot, while a build slot
holder waited for a test slot, would wait for ever. A build with nothing to do
takes a build slot like any other, so do not build again when nothing changed.

Windows only. The slot files (slot-N.lock, light-N.lock, build-N.lock) are in
%ProgramData%\majik\test-slots. For test-slot.tests.ps1 only:
$env:MAJIK_TEST_SLOT_DIR overrides that folder, $env:MAJIK_TEST_SLOT_CLOCK names
a file that holds the time (UTC ticks) the waiting message goes by, and
$env:MAJIK_TEST_SLOT_HOSTS adds stand-in host names for a private slot folder.
Tests: tools/test-slot.tests.ps1. Keep this file ASCII (Windows PowerShell 5.1).
#>

# No param() block: PowerShell would bind the command's own options (-c, -s, -v)
# to this script's parameters.
$ErrorActionPreference = 'Stop'

function Stop-Usage([string] $Message, [int] $Code) {
    [Console]::Error.WriteLine("test-slot: $Message")
    exit $Code
}

# The arguments as the caller typed them. PowerShell splits "-p:Name=value" in
# two before a script sees it.
function Get-TypedArgument([object[]] $ScriptArgs) {
    # Started as "pwsh -File test-slot.ps1 ...": the process arguments are exact.
    $process = [Environment]::GetCommandLineArgs()
    for ($i = 1; $i -lt $process.Count; $i++) {
        if ($process[$i] -match '^-(c|co|com|comm|comma|comman|command|commandwithargs|cwa|e|ec|encodedcommand)$') { break }
        if ($process[$i] -notlike '*test-slot.ps1') { continue }
        $path = [IO.Path]::GetFullPath([IO.Path]::Combine([Environment]::CurrentDirectory, $process[$i]))
        if ($path -eq $PSCommandPath) {
            $script:ownsProcess = $true
            return $process | Select-Object -Skip ($i + 1)
        }
    }

    # Called from a PowerShell session: join the split halves again.
    for ($i = 0; $i -lt $ScriptArgs.Count; $i++) {
        $argument = @($ScriptArgs[$i]) -join ','
        if ($argument -match '^-[^:=\s]+:$' -and $i + 1 -lt $ScriptArgs.Count) {
            $i++
            $argument += @($ScriptArgs[$i]) -join ','
        }
        $argument
    }
}

# The job object of this run. The wrapper is in it, so everything it starts is.
function Enter-RunJob([string] $Name, [bool] $BelowNormal) {
    $references = @([Management.ManagementObjectSearcher].Assembly.Location)
    if ($PSVersionTable.PSEdition -eq 'Core') {
        $references += 'System.Runtime.dll', 'System.Collections.dll', 'System.ComponentModel.Primitives.dll',
            'Microsoft.Win32.Primitives.dll', 'System.Console.dll',
            'System.Diagnostics.Process.dll', 'System.Text.RegularExpressions.dll', 'System.Threading.dll', 'System.Threading.Thread.dll',
            'System.Text.Encoding.Extensions.dll', 'System.Runtime.InteropServices.dll', 'System.Xml.ReaderWriter.dll'
    } else { $references += 'System.dll', 'System.Xml.dll' }
    Add-Type -ReferencedAssemblies $references -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;

public static class MajikTestSlotCounts
{
    // Use postfix instructions so very long unions need no recursive evaluation.
    // False < Unknown < True makes AND the minimum and OR the maximum.
    enum Truth { False, Unknown, True }
    sealed class Clause
    {
        public string Value;
        public string Operator;
        public bool Name;
        public bool Guard;
        public char Join;
    }

    static bool Same(string first, string second)
    {
        return String.Equals(first, second, StringComparison.OrdinalIgnoreCase);
    }

    static Clause ParseClause(string text)
    {
        var parts = new List<string>();
        var value = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\\')
            {
                if (++i == text.Length || "\\()&|=!~".IndexOf(text[i]) < 0) throw new FormatException();
                value.Append(text[i]);
            }
            else if ("=!~".IndexOf(c) >= 0)
            {
                parts.Add(value.ToString().Trim());
                value.Clear();
                string op = c.ToString();
                if (c == '!' && i + 1 < text.Length && "=~".IndexOf(text[i + 1]) >= 0)
                    op += text[++i];
                if (op == "!") throw new FormatException();
                parts.Add(op);
            }
            else value.Append(c);
        }
        parts.Add(value.ToString().Trim());
        string name = parts.Count == 1 ? "FullyQualifiedName" : parts[0];
        if ((parts.Count != 1 && parts.Count != 3) || name.Length == 0 || parts[parts.Count - 1].Length == 0)
            throw new FormatException();
        string operand = parts[parts.Count - 1];
        string operation = parts.Count == 1 ? "~" : parts[1];
        return new Clause {
            Name = Same(name, "FullyQualifiedName"),
            Guard = Same(name, "Category") && operation == "=" && Same(operand, "Guard"),
            Value = operand, Operator = operation
        };
    }

    static List<Clause> Parse(string filter)
    {
        // MSBuild can decode percent escapes before VSTest sees the filter.
        // Without its expanded expression we cannot determine the grouping.
        if (Regex.IsMatch(filter, "%[0-9a-fA-F]{2}")) throw new FormatException();
        var clauses = new List<Clause>();
        var operators = new Stack<char>();
        bool needsOperand = true;
        for (int i = 0; i < filter.Length;)
        {
            char c = filter[i];
            if (Char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '(')
            {
                if (!needsOperand) throw new FormatException();
                operators.Push(c);
                i++;
            }
            else if (c == ')' || c == '&' || c == '|')
            {
                if (needsOperand) throw new FormatException();
                while (operators.Count > 0 && operators.Peek() != '(' &&
                    (c != '&' || operators.Peek() == '&'))
                    clauses.Add(new Clause { Join = operators.Pop() });
                if (c == ')')
                {
                    if (operators.Count == 0) throw new FormatException();
                    operators.Pop();
                }
                else
                {
                    operators.Push(c);
                    needsOperand = true;
                }
                i++;
            }
            else
            {
                if (!needsOperand) throw new FormatException();
                int start = i;
                while (i < filter.Length && "()&|".IndexOf(filter[i]) < 0)
                    i += filter[i] == '\\' && i + 1 < filter.Length ? 2 : 1;
                clauses.Add(ParseClause(filter.Substring(start, i - start)));
                needsOperand = false;
            }
        }
        if (needsOperand) throw new FormatException();
        while (operators.Count > 0)
        {
            char op = operators.Pop();
            if (op == '(') throw new FormatException();
            clauses.Add(new Clause { Join = op });
        }
        return clauses;
    }

    static bool SurelyMatches(List<Clause> clauses, Truth[] values, string name)
    {
        int size = 0;
        foreach (var clause in clauses)
        {
            if (clause.Join != '\0')
            {
                int right = (int)values[--size];
                int left = (int)values[size - 1];
                values[size - 1] = (Truth)(clause.Join == '&' ? Math.Min(left, right) : Math.Max(left, right));
                continue;
            }
            if (!clause.Name) { values[size++] = Truth.Unknown; continue; }
            bool match = clause.Operator.EndsWith("=", StringComparison.Ordinal) ?
                Same(name, clause.Value) : name.IndexOf(clause.Value, StringComparison.OrdinalIgnoreCase) >= 0;
            if (clause.Operator.StartsWith("!", StringComparison.Ordinal)) match = !match;
            values[size++] = match ? Truth.True : Truth.False;
        }
        return values[0] == Truth.True;
    }

    public static bool CanLearn(string filter, bool guards)
    {
        if (String.IsNullOrEmpty(filter)) return true;
        try
        {
            // The guard front end selects class/method-level Category=Guard, optionally
            // intersected with a shard of fully qualified names.
            foreach (var clause in Parse(filter))
                if (clause.Join == '\0' && !clause.Name && !(guards && clause.Guard)) return false;
            return true;
        }
        catch (FormatException) { return false; }
    }

    sealed class Observation
    {
        public int Count;
        public long Seen;
    }

    const string TableHeader = "majik-test-method-counts-v1";
    const int MaxTableBytes = 16 * 1024 * 1024;
    // How xunit logs a failed test: as an error of the run.
    static readonly Regex FailedCase = new Regex(@"^\[xUnit\.net [0-9:.]+\]\s+[^\r\n]*\[FAIL\]\s*$");

    static Dictionary<string, Observation> ReadTable(FileStream stream)
    {
        var table = new Dictionary<string, Observation>(StringComparer.Ordinal);
        if (stream.Length > MaxTableBytes) throw new FormatException();
        using (var reader = new StreamReader(stream, new UTF8Encoding(false, true)))
        {
            if (reader.ReadLine() != TableHeader) throw new FormatException();
            long oldest = DateTime.UtcNow.AddDays(-14).Ticks;
            long now = DateTime.UtcNow.Ticks;
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length == 0)
                {
                    if (reader.ReadLine() != null) throw new FormatException();
                    return table;
                }
                var fields = line.Split('\t');
                int count;
                long seen;
                if (fields.Length != 3 || fields[0].Length == 0 ||
                    !Int32.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out count) || count <= 0 ||
                    !Int64.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out seen) ||
                    seen <= 0 || seen > now) throw new FormatException();
                if (seen >= oldest) table.Add(fields[0], new Observation { Count = count, Seen = seen });
            }
            // The blank line is a commit marker even for an empty table.
            throw new FormatException();
        }
    }

    public static long Count(string path, string filter)
    {
        try
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var clauses = Parse(filter);
                var values = new Truth[clauses.Count];
                long count = 0;
                foreach (var pair in ReadTable(file))
                    if (SurelyMatches(clauses, values, pair.Key)) count += pair.Value.Count;
                return count;
            }
        }
        catch (Exception) { return -1; }
    }

    static Dictionary<string, int> ReadReport(string path, int code)
    {
        var methods = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var results = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        using (var reader = XmlReader.Create(path))
        {
            const string ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
            string id = null, outcome = null;
            int total = -1, resultCount = 0;
            bool broken = false;
            while (reader.Read())
            {
                if (reader.NamespaceURI != ns) continue;
                if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "UnitTest") id = null;
                if (reader.NodeType != XmlNodeType.Element) continue;
                switch (reader.LocalName)
                {
                    case "UnitTest":
                        id = reader.GetAttribute("id");
                        break;
                    case "TestMethod":
                        string type = (reader.GetAttribute("className") ?? "").Split(',')[0];
                        string method = reader.GetAttribute("name");
                        if (id != null && type.Length > 0 && !String.IsNullOrEmpty(method))
                            methods.Add(id, type + "." + method);
                        break;
                    case "UnitTestResult":
                        string testId = reader.GetAttribute("testId");
                        string status = reader.GetAttribute("outcome");
                        if (status != "Passed" && status != "Failed" && status != "NotExecuted" && status != "Skipped") broken = true;
                        int runs;
                        results.TryGetValue(testId, out runs);
                        results[testId] = runs + 1;
                        resultCount++;
                        break;
                    case "ResultSummary":
                        outcome = reader.GetAttribute("outcome");
                        break;
                    case "Counters":
                        total = Int32.Parse(reader.GetAttribute("total"), CultureInfo.InvariantCulture);
                        foreach (string field in new[] { "aborted", "error", "timeout", "passedButRunAborted" })
                            if ((reader.GetAttribute(field) ?? "0") != "0") broken = true;
                        break;
                    case "RunInfo":
                        // A failed test is an error of the run, which is complete all the same. Any other
                        // error (a crashed or hung testhost) means cases may be missing from the report.
                        string level = reader.GetAttribute("outcome");
                        if (level != "Error" && level != "Aborted") break;
                        var text = new StringBuilder();
                        using (var info = reader.ReadSubtree())
                            while (info.Read())
                                if (info.NodeType == XmlNodeType.Text || info.NodeType == XmlNodeType.CDATA) text.Append(info.Value);
                        if (level == "Aborted" || !FailedCase.IsMatch(text.ToString())) broken = true;
                        break;
                }
            }
            if (broken || resultCount != total || (code == 0 ? outcome != "Completed" && outcome != "Passed" : outcome != "Failed"))
                return null;
        }
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var pair in results)
        {
            string method = methods[pair.Key];
            if (method.IndexOfAny(new[] { '\t', '\r', '\n' }) >= 0) return null;
            int count;
            counts.TryGetValue(method, out count);
            counts[method] = count + pair.Value;
        }
        return counts;
    }

    static FileStream LockTable(string path)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            try { return new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException)
            {
                if (watch.ElapsedMilliseconds >= 250) throw;
                Thread.Sleep(10);
            }
        }
    }

    public static int Learn(string path, string report, int code, long seen)
    {
        string pending = null;
        try
        {
            var counts = ReadReport(report, code);
            if (counts == null || counts.Count == 0) return -1;
            int total = 0;
            foreach (int count in counts.Values) total += count;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (LockTable(path))
            {
                Dictionary<string, Observation> table;
                try
                {
                    using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        table = ReadTable(file);
                }
                catch (FileNotFoundException) { table = new Dictionary<string, Observation>(StringComparer.Ordinal); }
                catch (FormatException) { table = new Dictionary<string, Observation>(StringComparer.Ordinal); }
                catch (ArgumentException) { table = new Dictionary<string, Observation>(StringComparer.Ordinal); }
                foreach (var pair in counts)
                {
                    Observation old;
                    if (!table.TryGetValue(pair.Key, out old) || old.Seen <= seen)
                        table[pair.Key] = new Observation { Count = pair.Value, Seen = seen };
                }
                pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                using (var writer = new StreamWriter(pending, false, new UTF8Encoding(false)))
                {
                    writer.WriteLine(TableHeader);
                    foreach (var pair in table)
                        writer.WriteLine("{0}\t{1}\t{2}", pair.Key, pair.Value.Count, pair.Value.Seen);
                    writer.WriteLine();
                }
                if (File.Exists(path)) File.Replace(pending, path, null);
                else File.Move(pending, path);
            }
            return total;
        }
        catch (Exception) { return -1; }
        finally { if (pending != null) try { File.Delete(pending); } catch (Exception) { } }
    }
}

public static class MajikTestSlotJob
{
    [StructLayout(LayoutKind.Sequential)]
    struct ExtendedLimits
    {
        public long PerProcessUserTime, PerJobUserTime;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSet, MaximumWorkingSet;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
        public ulong ReadCount, WriteCount, OtherCount, ReadBytes, WriteBytes, OtherBytes;
        public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ProcessEntry
    {
        public uint Size, Usage, Id;
        public UIntPtr Heap;
        public uint Module, Threads, ParentId;
        public int Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Executable;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObjectW(IntPtr security, string name);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr OpenJobObjectW(uint access, bool inherit, string name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int kind, ref ExtendedLimits limits, int size);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool QueryInformationJobObject(IntPtr job, int kind, IntPtr buffer, int size, IntPtr written);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool result);
    [DllImport("kernel32.dll")] static extern bool TerminateJobObject(IntPtr job, uint exitCode);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr memory);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint process);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry entry);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CommandLineToArgvW(string command, out int count);

    static readonly object Gate = new object();
    static IntPtr job;
    static bool belowNormal;

    // The record of this run's wait and run time (test-slot-times.ps1). Each
    // file holds at most MaxLog bytes; there are two.
    const long MaxLog = 2 * 1024 * 1024;
    static string logDirectory, logCategory;
    static bool logFiltered;
    static string logCount = "";
    static DateTime logStart;
    static Stopwatch logClock;
    static long logWaited = -1;

    // Called when the run starts to wait. "category" is from a fixed list.
    public static void Record(string directory, string category, bool filtered)
    {
        logCategory = category;
        logFiltered = filtered;
        logStart = DateTime.UtcNow;
        logClock = Stopwatch.StartNew();
        logDirectory = directory;
    }

    public static void Acquired()
    {
        if (logClock != null) logWaited = logClock.ElapsedMilliseconds;
    }

    public static void Count(long count, bool refused)
    {
        logCount = (refused ? ",\"status\":\"refused\"" : "") +
            ",\"count\":" + count.ToString(CultureInfo.InvariantCulture);
    }

    // Writes the record, once. On a thread of its own and not waited for long:
    // a locked, full or unreachable folder must not hold up the run.
    public static void Finish(int code)
    {
        string directory = logDirectory;
        if (directory == null) return;
        logDirectory = null;
        try
        {
            long now = logClock.ElapsedMilliseconds;
            string line = String.Format(CultureInfo.InvariantCulture,
                "{{\"start\":\"{0:yyyy-MM-ddTHH:mm:ss.fffZ}\",\"waitMs\":{1},\"runMs\":{2},\"category\":\"{3}\",\"filter\":{4},\"exit\":{5}{6}}}\n",
                logStart, logWaited < 0 ? now : logWaited,
                logWaited < 0 ? "null" : (now - logWaited).ToString(CultureInfo.InvariantCulture),
                logCategory, logFiltered ? "true" : "false", code, logCount);
            var writer = new Thread(() => Append(directory, line));
            writer.IsBackground = true;
            writer.Start();
            writer.Join(3000);
        }
        catch (Exception) { }
    }

    // One writer at a time, by way of a lock file that Windows frees if the
    // writer dies. Anything that goes wrong loses the line and nothing else.
    static void Append(string directory, string line)
    {
        try
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "times.jsonl");
            for (var watch = Stopwatch.StartNew(); ; Thread.Sleep(10))
            {
                try
                {
                    using (new FileStream(Path.Combine(directory, "times.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                    {
                        var current = new FileInfo(path);
                        if (current.Exists && current.Length + line.Length + 1 > MaxLog)
                        {
                            string older = Path.Combine(directory, "times.1.jsonl");
                            File.Delete(older);
                            File.Move(path, older);
                        }
                        using (var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
                        {
                            // A line cut short (a full disk) must not take this one with it.
                            if (stream.Length > 0)
                            {
                                stream.Seek(-1, SeekOrigin.End);
                                if (stream.ReadByte() != '\n') line = "\n" + line;
                            }
                            stream.Seek(0, SeekOrigin.End);
                            byte[] bytes = System.Text.Encoding.ASCII.GetBytes(line);
                            stream.Write(bytes, 0, bytes.Length);
                        }
                    }
                    return;
                }
                catch (IOException)
                {
                    if (watch.ElapsedMilliseconds > 2000) return;
                }
            }
        }
        catch (Exception) { }
    }

    static void KillOnClose(bool on)
    {
        var limits = new ExtendedLimits();
        limits.LimitFlags = on ? 0x2000u : 0u;
        if (belowNormal)
        {
            limits.LimitFlags |= 0x20u; // JOB_OBJECT_LIMIT_PRIORITY_CLASS
            limits.PriorityClass = (uint)ProcessPriorityClass.BelowNormal;
        }
        if (!SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(limits))) throw new Win32Exception();
    }

    // A normal run's job has a name, so that a --light run around it can tell
    // its testhosts from ones that have no slot.
    public static void Enter(string name, bool lowerPriority)
    {
        // PowerShell passes a null name as "".
        job = CreateJobObjectW(IntPtr.Zero, String.IsNullOrEmpty(name) ? null : name);
        if (job == IntPtr.Zero) throw new Win32Exception();
        belowNormal = lowerPriority;
        KillOnClose(true);
        if (!AssignProcessToJobObject(job, Process.GetCurrentProcess().Handle)) throw new Win32Exception();
    }

    // Ends the whole run, this process too, when the caller dies.
    public static void Watch(Process caller)
    {
        var thread = new Thread(() =>
        {
            caller.WaitForExit();
            lock (Gate)
            {
                if (job == IntPtr.Zero) return;
                try { Console.Error.WriteLine("test-slot: the caller (pid " + caller.Id + ") is gone; stopping the run"); }
                catch (Exception) { }
                Finish(130);
                TerminateJobObject(job, 130);
            }
        });
        thread.IsBackground = true;
        thread.Start();
    }

    public static int[] Members()
    {
        int size = 8 + 4096 * IntPtr.Size;
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (!QueryInformationJobObject(job, 3, buffer, size, IntPtr.Zero)) throw new Win32Exception();
            var ids = new int[Marshal.ReadInt32(buffer, 4)];
            for (int i = 0; i < ids.Length; i++) ids[i] = (int)Marshal.ReadIntPtr(buffer, 8 + i * IntPtr.Size);
            return ids;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    public static bool Contains(Process process)
    {
        bool result;
        return IsProcessInJob(process.Handle, job, out result) && result;
    }

    // Ends the run, this process too, when it has held its slot for the limit.
    public static void Limit(int seconds, string message)
    {
        var thread = new Thread(() =>
        {
            Thread.Sleep(TimeSpan.FromSeconds(seconds));
            lock (Gate)
            {
                if (job == IntPtr.Zero) return;
                End(124, message);
            }
        });
        thread.IsBackground = true;
        thread.Start();
    }

    // Ends a --light run that started a testhost. "hosts" are process names.
    public static void Forbid(string[] hosts, string slots, string message)
    {
        var names = new HashSet<string>(hosts, StringComparer.OrdinalIgnoreCase);
        var thread = new Thread(() =>
        {
            var dotnet = new Dictionary<int, KeyValuePair<long, bool>>();
            while (true)
            {
                Thread.Sleep(500);
                int[] members;
                lock (Gate)
                {
                    if (job == IntPtr.Zero) return;
                    members = Members();
                }
                var liveDotnet = new Dictionary<int, KeyValuePair<long, bool>>();
                foreach (int id in members)
                {
                    try
                    {
                        using (var process = Process.GetProcessById(id))
                        {
                            string name = process.ProcessName;
                            bool isDotnet = name.Equals("dotnet", StringComparison.OrdinalIgnoreCase);
                            if (!isDotnet && !names.Contains(name)) continue;
                            lock (Gate)
                            {
                                if (job == IntPtr.Zero) return;
                                if (!Contains(process)) continue;
                            }
                            // Keep lookups outside Gate so caller death and the
                            // hold limit can still stop the run during a query.
                            if (isDotnet)
                            {
                                long started = process.StartTime.ToUniversalTime().Ticks;
                                KeyValuePair<long, bool> known;
                                if (!dotnet.TryGetValue(id, out known) || known.Key != started)
                                    known = new KeyValuePair<long, bool>(started, IsManagedHost(id, names));
                                liveDotnet[id] = known;
                                if (!known.Value) continue;
                            }
                            if (InNormalRun(process, slots, members)) continue;
                            lock (Gate)
                            {
                                if (job == IntPtr.Zero) return;
                                if (!process.HasExited && Contains(process)) End(2, message);
                            }
                        }
                    }
                    catch (ArgumentException) { }  // it ended
                    catch (InvalidOperationException) { }
                    catch (Win32Exception) { }
                    catch (ManagementException) { }
                    catch (COMException) { }
                }
                dotnet = liveDotnet;
            }
        });
        thread.IsBackground = true;
        thread.Start();
    }

    // VSTest can run its host assembly under dotnet.exe. Inspect only new dotnet
    // processes in this job, and match the entry assembly, not later arguments.
    static bool IsManagedHost(int id, HashSet<string> hosts)
    {
        using (var search = new ManagementObjectSearcher(
            "SELECT CommandLine FROM Win32_Process WHERE Name='dotnet.exe' AND ProcessId=" + id))
        using (var results = search.Get())
        foreach (ManagementObject result in results)
        using (result)
        {
            var command = result["CommandLine"] as string;
            if (String.IsNullOrEmpty(command)) return false;
            int count;
            IntPtr args = CommandLineToArgvW(command, out count);
            if (args == IntPtr.Zero) throw new Win32Exception();
            try
            {
                for (int i = 1; i < count; i++)
                {
                    string arg = Marshal.PtrToStringUni(Marshal.ReadIntPtr(args, i * IntPtr.Size));
                    switch (arg)
                    {
                        case "exec":
                        case "-d":
                        case "--diagnostics": continue;
                        case "--depsfile":
                        case "--runtimeconfig":
                        case "--additionalprobingpath":
                        case "--additional-deps":
                        case "--fx-version":
                        case "--roll-forward":
                        case "--roll-forward-on-no-candidate-fx": i++; continue;
                    }
                    return Path.GetExtension(arg).Equals(".dll", StringComparison.OrdinalIgnoreCase) &&
                        hosts.Contains(Path.GetFileNameWithoutExtension(arg));
                }
            }
            finally { LocalFree(args); }
        }
        return false;
    }

    // Whether the process belongs to a run that holds a normal slot.
    static bool InNormalRun(Process process, string slots, int[] members)
    {
        Dictionary<int, int> parents = null;
        foreach (string path in Directory.GetFiles(slots, "slot-*.lock"))
        {
            string record;
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(stream)) record = reader.ReadToEnd();
            }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            var name = Regex.Match(record, "\"job\":\\s*\"(majik-test-slot-[0-9]+-[0-9]+)\"");
            if (name.Success)
            {
                IntPtr other = OpenJobObjectW(4, false, name.Groups[1].Value);  // query only
                if (other == IntPtr.Zero) continue;
                try
                {
                    bool result;
                    if (IsProcessInJob(process.Handle, other, out result) && result) return true;
                }
                finally { CloseHandle(other); }
                continue;
            }

            // Older wrappers still lock the same files, but their jobs have no
            // name. Use the live holder's ancestry, with creation times to rule
            // out a PID that was reused after the slot was acquired.
            int holder;
            long since;
            if (!Int32.TryParse(Regex.Match(record, "\"pid\":\\s*([0-9]+)").Groups[1].Value, out holder) ||
                !Int64.TryParse(Regex.Match(record, "\"since\":\\s*([0-9]+)").Groups[1].Value, out since)) continue;
            if (Array.IndexOf(members, holder) < 0) continue;
            if (parents == null) parents = ParentIds();
            if (HasHolderAncestor(process, parents, holder, since)) return true;
        }
        return false;
    }

    static Dictionary<int, int> ParentIds()
    {
        var parents = new Dictionary<int, int>();
        IntPtr snapshot = CreateToolhelp32Snapshot(2, 0);  // process list
        if (snapshot == new IntPtr(-1)) throw new Win32Exception();
        try
        {
            var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf(typeof(ProcessEntry)) };
            if (Process32FirstW(snapshot, ref entry))
                do { parents[(int)entry.Id] = (int)entry.ParentId; } while (Process32NextW(snapshot, ref entry));
        }
        finally { CloseHandle(snapshot); }
        return parents;
    }

    static bool HasHolderAncestor(Process process, Dictionary<int, int> parents, int holder, long since)
    {
        int id = process.Id;
        long started = process.StartTime.ToUniversalTime().Ticks;
        if (started < since) return false;
        while (parents.TryGetValue(id, out id) && id != 0)
        {
            using (var parent = Process.GetProcessById(id))
            {
                long parentStarted = parent.StartTime.ToUniversalTime().Ticks;
                if (parentStarted >= started) return false;
                if (id == holder) return parentStarted <= since;
                if (parentStarted < since) return false;
                started = parentStarted;
            }
        }
        return false;
    }

    // Ends the run, this process too. The caller holds Gate.
    static void End(int code, string message)
    {
        KillOthers();
        // After the kill, and not for ever: stderr may be a pipe that nobody
        // reads, and that must not keep the slot.
        var say = new Thread(() =>
        {
            try { Console.Error.WriteLine(message); }
            catch (Exception) { }
        });
        say.IsBackground = true;
        say.Start();
        say.Join(5000);
        Finish(code);
        TerminateJobObject(job, (uint)code);
    }

    // Kills all else in the job and waits for it to be gone: the slot frees as
    // this process ends, and must not be taken while a testhost is still there.
    static void KillOthers()
    {
        int self = Process.GetCurrentProcess().Id;
        for (var watch = Stopwatch.StartNew(); watch.Elapsed.TotalSeconds < 30; Thread.Sleep(50))
        {
            bool found = false;
            foreach (int id in Members())
            {
                if (id == self) continue;
                try
                {
                    var process = Process.GetProcessById(id);
                    // conhost is this console: the end of the job takes it.
                    if (process.ProcessName == "conhost" || !Contains(process)) continue;
                    found = true;
                    process.Kill();
                }
                catch (Exception) { }  // it ended by itself
            }
            if (!found) return;
        }
    }

    // What is still in the job from here on stays alive.
    public static void Leave()
    {
        lock (Gate)
        {
            KillOnClose(false);
            CloseHandle(job);
            job = IntPtr.Zero;
        }
    }
}
'@
    [MajikTestSlotJob]::Enter($Name, $BelowNormal)
}

# The processes whose death stops the run: the parent, the shells above it, and
# the shell test-slot.sh names (Git Bash breaks the Windows parent chain).
function Watch-Caller {
    $ids = @()
    $child = Get-CimInstance Win32_Process -Filter "ProcessId=$PID"
    while ($child) {
        $parent = Get-CimInstance Win32_Process -Filter "ProcessId=$($child.ParentProcessId)"
        # Younger than its child: the id was reused.
        if (-not $parent -or $parent.CreationDate -gt $child.CreationDate) { break }
        if ($ids -and $parent.Name -notmatch '^(bash|sh|env|cmd|pwsh|powershell)\.exe$') { break }
        $ids += [int]$parent.ProcessId
        $child = $parent
    }
    if ($env:MAJIK_TEST_SLOT_CALLER) { $ids += [int]$env:MAJIK_TEST_SLOT_CALLER }
    $env:MAJIK_TEST_SLOT_CALLER = $null
    foreach ($id in $ids | Select-Object -Unique) {
        try {
            $process = [Diagnostics.Process]::GetProcessById($id)
            $null = $process.Handle
        } catch { continue }   # gone already, or not ours to watch
        [MajikTestSlotJob]::Watch($process)
    }
}

# Ends what the command left running, and returns only when it is gone. The
# compiler server and reusable MSBuild nodes are meant to outlive a run.
function Stop-RunLeftover {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $said = $false
    while ($true) {
        $ids = @([MajikTestSlotJob]::Members() | Where-Object { $_ -ne $PID })
        if (-not $ids) { return }
        $found = @(Get-CimInstance Win32_Process -Filter (($ids | ForEach-Object { "ProcessId=$_" }) -join ' OR '))
        $servers = @($found | Where-Object {
            $_.CommandLine -match 'VBCSCompiler\.(dll|exe)' -or
            ($_.CommandLine -match '[/-]nodemode:' -and $_.CommandLine -notmatch '[/-]nodereuse:false')
        } | ForEach-Object ProcessId)
        $left = @($found | Where-Object {
            $_.ProcessId -notin $servers -and
            -not ($_.Name -eq 'conhost.exe' -and ($_.ParentProcessId -eq $PID -or $_.ParentProcessId -in $servers))
        })
        $new = @([MajikTestSlotJob]::Members() | Where-Object { $_ -ne $PID -and $_ -notin $ids })
        if (-not $left -and -not $new) { return }
        foreach ($entry in $left) {
            try {
                $process = [Diagnostics.Process]::GetProcessById($entry.ProcessId)
                if ([MajikTestSlotJob]::Contains($process)) { $process.Kill() }
            } catch { }   # it ended by itself
        }
        if (-not $said -and $watch.Elapsed.TotalSeconds -gt 15) {
            [Console]::Error.WriteLine("test-slot: keeping the slot until these end: $($left.ProcessId -join ', ')")
            $said = $true
        }
        Start-Sleep -Milliseconds 100
    }
}

function Open-Slot([string] $Path) {
    try { return [IO.File]::Open($Path, 'OpenOrCreate', 'ReadWrite', 'Read') }
    catch {
        $cause = $_.Exception.GetBaseException()
        # 32 sharing violation, 33 lock violation: someone holds the slot.
        if ($cause -is [IO.IOException] -and ($cause.HResult -band 0xFFFF) -in 32, 33) { return $null }
        throw
    }
}

function Read-Record([IO.Stream] $Stream) {
    try { return (New-Object IO.StreamReader($Stream)).ReadToEnd() | ConvertFrom-Json }
    catch { return $null }
}

function Read-HeldRecord([string] $Path) {
    try { $stream = [IO.File]::Open($Path, 'Open', 'Read', 'ReadWrite') } catch { return $null }
    try { return Read-Record $stream } finally { $stream.Dispose() }
}

# The command of a wrapper that died without releasing its slot, if it still runs.
function Get-OrphanedCommand($Record) {
    $acquired = New-Object DateTime([long]$Record.since, [DateTimeKind]::Utc)
    $id = [int]$Record.pid
    $found = @(Get-CimInstance Win32_Process -Filter "ProcessId=$id OR ParentProcessId=$id" |
        Where-Object CreationDate)
    # A later process may have reused the wrapper's id; its children are not ours.
    $until = [DateTime]::MaxValue
    foreach ($process in $found) {
        if ($process.ProcessId -eq $id -and $process.CreationDate.ToUniversalTime() -gt $acquired) {
            $until = $process.CreationDate.ToUniversalTime()
        }
    }
    # The second of slack covers the coarser clock of process creation times.
    $found | Where-Object {
        $_.ParentProcessId -eq $id -and
        $_.Name -ne 'conhost.exe' -and
        $_.CreationDate.ToUniversalTime() -ge $acquired.AddSeconds(-1) -and
        # The command starts right after the slot is taken. A much later child
        # belongs to a reused id (after a crash and reboot, say) and could hold
        # the slot for as long as the machine is up.
        $_.CreationDate.ToUniversalTime() -lt $acquired.AddSeconds(60) -and
        $_.CreationDate.ToUniversalTime() -lt $until
    } | Select-Object -First 1
}

# The time the waiting message goes by; the tests move it (MAJIK_TEST_SLOT_CLOCK).
$script:clock = [DateTime]::UtcNow
function Get-Now {
    if (-not $env:MAJIK_TEST_SLOT_CLOCK) { return [DateTime]::UtcNow }
    try {
        $text = Get-Content -LiteralPath $env:MAJIK_TEST_SLOT_CLOCK -Raw
        $ticks = 0L
        if ([long]::TryParse($text, [ref]$ticks) -and $ticks -gt 0 -and $ticks -le [DateTime]::MaxValue.Ticks) {
            $script:clock = [DateTime]::new($ticks, [DateTimeKind]::Utc)
        }
    } catch { }   # being written: the last reading stands
    return $script:clock
}

# The waiting message gets pasted into public issues. Show the executable and
# recognizable test words, and stop before any free-form arguments or paths.
function Format-Words([string[]] $Words) {
    $program = ($Words[0] -split '[\\/]')[-1]
    if ($program -notmatch '^[\w.-]{1,40}$') { return 'command given by path' }
    $shown = @($program)
    for ($i = 1; $i -lt $Words.Count -and $shown.Count -lt 4; $i++) {
        $word = $Words[$i]
        if ($word -eq '-ExecutionPolicy') { $i++; continue }
        if ($word -match '^-(NoProfile|NoLogo|NonInteractive|File)$') { continue }
        if ($word -match '^(-c|/c|-Command|-EncodedCommand)$') { $shown += $word; break }
        $leaf = ($word -split '[\\/]')[-1]
        if ($word -match '^(test|vstest|build|run|msbuild|--no-build|--guards-held|--guards|--light)$' -or
            $leaf -match '^(Majik(?:\.[\w]+)*\.Tests(?:\.Integration)?(?:\.csproj)?|Majik\.slnx?|test-slot(?:\.tests)?\.(ps1|sh)|pr-(shepherd|refresh)(?:\.tests)?\.sh)$') {
            $shown += $leaf
        } else { break }
    }
    $shown -join ' '
}

# An old wrapper joined its arguments without quotes. Only identify a known
# executable when that joined string starts with a path containing whitespace.
function Format-OldCommand([string] $Command) {
    $words = $Command -split '\s+'
    if ($words.Count -gt 1 -and $words[0] -match '[\\/]' -and
        $words[0] -notmatch '\.(exe|cmd|bat|sh|ps1|py|mjs|js)$') {
        $known = [regex]::Match($Command, '(?i)[\\/](dotnet|bash|sh|pwsh|powershell|cmd)\.exe(?=\s|$)')
        if ($known.Success) { return $known.Value.Substring(1) }
        return 'command given by path'
    }
    Format-Words $words
}

# Whole minutes as minutes, else seconds.
function Format-Seconds([int] $Seconds) {
    if ($Seconds % 60) { "$Seconds s" } else { "$($Seconds / 60) min" }
}

# " [held ...]" for a holder past its limit, else nothing. A record without a
# limit is from a wrapper that enforces none: the default says when to look.
function Format-Overdue($Record, [DateTime] $Now) {
    if (-not $Record) { return }
    $held = [int]($Now - (New-Object DateTime([long]$Record.since, [DateTimeKind]::Utc))).TotalSeconds
    $limit = [int]$Record.limit
    $which = "its $(Format-Seconds $limit) limit"
    if (-not $limit) {
        $limit = $DefaultLimit
        $which = "the default $(Format-Seconds $limit) limit, its wrapper enforces none"
    }
    if ($held -le $limit) { return }
    if ($held -ge 60) { $held -= $held % 60 }
    " [held $(Format-Seconds $held), over $which]"
}

function Format-Holder([int] $Number, $Record, [DateTime] $Now) {
    if (-not $Record) { return "slot ${Number}: holder unknown" }
    $since = New-Object DateTime([long]$Record.since, [DateTimeKind]::Utc)
    $age = [Math]::Max(0, [int][Math]::Floor(($Now - $since).TotalSeconds))
    $age = if ($age -lt 60) { "$age s" } else { "$([Math]::Floor($age / 60)) min" }
    $words = Format-OldCommand ([string]$Record.command)
    "slot ${Number}: pid $($Record.pid) since $($since.ToLocalTime().ToString('HH:mm:ss')), $age ago ($words)$(Format-Overdue $Record $Now)"
}

function Wait-Slot([string] $Directory, [int] $Count, [string] $Prefix, [string] $Kind) {
    $said = $false
    $overdue = @{}   # holders already named as over their limit
    $every = 300     # seconds between reports to a run that goes on waiting
    $now = Get-Now
    $from = $now
    $report = $every
    while ($true) {
        $holders = @()
        $news = $false
        foreach ($number in 1..$Count) {
            $path = Join-Path $Directory "$Prefix-$number.lock"
            $stream = Open-Slot $path
            if (-not $stream) {
                $record = Read-HeldRecord $path
                $holders += Format-Holder $number $record $now
                if ((Format-Overdue $record $now) -and -not $overdue["$($record.pid) $($record.since)"]) {
                    $overdue["$($record.pid) $($record.since)"] = $news = $true
                }
                continue
            }
            # A record in a slot nobody holds: its wrapper was killed.
            $record = Read-Record $stream
            $orphan = if ($record) { Get-OrphanedCommand $record }
            if (-not $orphan) { return $stream }
            $stream.Dispose()
            $holders += (Format-Holder $number $record $now) + " [wrapper gone, pid $($orphan.ProcessId) still running]"
        }
        # At once, every five minutes, and when a holder goes over its limit.
        $waited = ($now - $from).TotalSeconds
        if (-not $said -or $news -or $waited -ge $report) {
            $so = ''
            if ($waited -ge $report) {
                $so = " for $([Math]::Floor($waited / 60)) min"
                $report = ([Math]::Floor($waited / $every) + 1) * $every
            }
            [Console]::Error.WriteLine("test-slot: waiting for a $Kind$so ($Count of $Count busy): $($holders -join '; ')")
            $said = $true
        }
        Start-Sleep -Seconds 1
        $now = Get-Now
    }
}

$ownsProcess = $false   # true when this process exists to run this script
$typed = @(Get-TypedArgument $args)
if (-not $ownsProcess) {
    # Called from a PowerShell session: run in a process of our own, which can go
    # into a job object without taking the session with it. Windows PowerShell
    # turns a child's redirected stderr into an error, which "Stop" would throw.
    $ErrorActionPreference = 'Continue'
    & (Get-Process -Id $PID).Path -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath @typed
    exit $LASTEXITCODE
}
$slots = $null
$timeout = $null
$light = $false
$fullReason = ''
$next = 0
while ($next -lt $typed.Count -and $typed[$next] -match '^(?:-?-(Light)|(?:-(Slots|Timeout)|-?-(Full))(?::(.*))?)$') {
    if ($Matches[1]) { $light = $true; $next++; continue }
    $option = "$($Matches[2])$($Matches[3])"
    $value = $Matches[4]
    if (-not $value) { $next++; $value = $typed[$next] }
    if ($option -eq 'Full') {
        $fullReason = ([string]$value).Trim()
        # From a PowerShell session "--" is consumed, so a missing reason takes the command.
        if (-not $fullReason -or $fullReason.StartsWith('-') -or $fullReason -match '(^|[\\/])dotnet(\.\w+)?$') {
            Stop-Usage '--full needs a reason: --full "<why the whole suite must run>"' 2
        }
    }
    elseif ($option -eq 'Slots') { $slots = $value } else { $timeout = [string]$value }
    $next++
}
if ($next -lt $typed.Count -and $typed[$next] -eq '--') { $next++ }
if ($next -ge $typed.Count) { Stop-Usage 'usage: test-slot.ps1 [--light] [-Slots N] [-Timeout <n>[s|m|h]] [--full <reason>] -- <command> [arguments]' 2 }
$name = $typed[$next]
$rest = @($typed | Select-Object -Skip ($next + 1))

function Get-DotnetVerbIndex([string[]] $Arguments) {
    for ($i = 0; $i -lt $Arguments.Count; $i++) {
        if ($Arguments[$i] -notmatch '^-') { return $i }
    }
    return -1
}

function Test-SolutionDirectory([string] $Directory) {
    $solutions = @(Get-ChildItem -LiteralPath $Directory -Filter '*.sln*' -File -Force -ErrorAction SilentlyContinue)
    if ('.sln' -in $solutions.Extension -or '.slnx' -in $solutions.Extension) { return $true }
    if ('.slnf' -notin $solutions.Extension) { return $false }

    # The SDK selects a single local project ahead of an implicit solution filter.
    $projects = @(Get-ChildItem -LiteralPath $Directory -Filter '*.*proj' -File -Force -ErrorAction SilentlyContinue |
        Select-Object -First 2)
    return $projects.Count -ne 1
}

# The large suites a "dotnet test" target runs: a project, assembly, solution or
# a directory that holds one.
function Get-LargeSuite([string] $Target) {
    $names = @($Target)
    if (Test-Path -LiteralPath $Target -PathType Container -ErrorAction SilentlyContinue) {
        $pattern = if (Test-SolutionDirectory $Target) { '*.sln*' } else { '*.*proj' }
        $names = @(Get-ChildItem -LiteralPath $Target -Filter $pattern -File -Force -ErrorAction SilentlyContinue |
            ForEach-Object FullName)
    }
    foreach ($name in $names) {
        $text = if ($name -match '\.sln[fx]?$') {
            Get-Content -LiteralPath $name -Raw -ErrorAction SilentlyContinue
        } else { ($name -split '[\\/]')[-1] }
        [regex]::Matches([string]$text, '(?i)(?<![\w.])Majik\.Core(?:\.Api)?\.Tests(?=\.(?:csproj|dll))') |
            ForEach-Object Value
    }
}

# VSTest CLI options with a separate value: a filter, logger or output name
# can look like a project path or an MSBuild switch.
$valueOptions = @(
    '-a', '--arch', '--artifacts-path', '--blame-crash-dump-type', '--blame-hang-dump-type', '--blame-hang-timeout',
    '-c', '--configuration', '--collect', '-d', '--diag', '-e', '--environment', '-f', '--framework', '--filter',
    '-l', '--logger', '-o', '--output', '--os', '-p', '--p', '/p', '-property', '--property', '/property',
    '-r', '--runtime', '--results-directory', '-s', '--settings',
    '--test-adapter-path', '-v', '--verbosity'
)

function Read-RunConfiguration([string] $Path) {
    if (-not $Path) { return }
    try {
        [xml]$settings = Get-Content -LiteralPath $Path -Raw -ErrorAction Stop
        return $settings.SelectSingleNode('/RunSettings/RunConfiguration')
    } catch { }
}

# Refuses a "dotnet test" that may start several testhosts, or runs a whole large
# suite without saying why.
function Assert-TestArguments([string[]] $Arguments, [string] $FullReason) {
    $explicit = $false
    $solution = $false
    $serial = $false
    $parallel = $false
    $filter = $null
    $settingsPath = $null
    $listing = $false
    $targets = @()
    $end = [Array]::IndexOf([object[]]$Arguments, '--')
    if ($end -lt 0) { $end = $Arguments.Count }
    # MSBuild expands these before interpreting an option's value or node count.
    if (@($Arguments | Select-Object -First $end) -match '^@') {
        Stop-Usage 'dotnet test response files can hide the input and parallelism; pass the arguments directly' 2
    }
    for ($i = 0; $i -lt $end; $i++) {
        $argument = $Arguments[$i]
        if ($argument -in '-?', '-h', '--help', '/?') { return }
        if ($argument -eq '--filter' -and $i + 1 -lt $end) { $filter = $Arguments[$i + 1] }
        if ($argument -match '^--filter[:=](.+)$') { $filter = $Matches[1]; continue }
        if ($argument -in '-s', '--settings' -and $i + 1 -lt $end) { $settingsPath = $Arguments[$i + 1] }
        if ($argument -match '^(?:-s|--settings)[:=](.+)$') { $settingsPath = $Matches[1]; continue }
        if ($argument -in '-t', '--list-tests') { $listing = $true; continue }
        if ($argument -in $valueOptions) { $i++; continue }
        if ($argument -match '^(?:--?|/)(?:m|maxcpucount)(?::(.*))?$') {
            $nodes = 0
            if ([int]::TryParse($Matches[1], [ref]$nodes) -and $nodes -eq 1) { $serial = $true } else { $parallel = $true }
            continue
        }
        if ($argument -match '^--solution(?:[:=].*)?$') {
            $solution = $true
            if ($argument -eq '--solution') { $i++; if ($i -lt $end) { $targets += $Arguments[$i] } }
            else { $targets += $argument -replace '^--solution[:=]' }
            continue
        }
        if ($argument -eq '--project') {
            $i++
            if ($i -ge $end) { break }
            $argument = $Arguments[$i]
        } elseif ($argument -match '^--project[:=](.*)$') {
            $argument = $Matches[1]
        } elseif ($argument -match '^(?:-|/[a-z][a-z0-9-]*(?::|$))') {
            continue
        }
        if ($argument -match '\.sln[fx]?$') {
            $solution = $true
            $targets += $argument
        } elseif (Test-Path -LiteralPath $argument -PathType Container -ErrorAction SilentlyContinue) {
            $explicit = $true
            $targets += $argument
            if (Test-SolutionDirectory $argument) { $solution = $true }
        } elseif ($argument -match '\.(?:[a-z]*proj|dll|exe)$') {
            $explicit = $true
            $targets += $argument
        }
    }

    $solution = $solution -or (-not $explicit -and (Test-SolutionDirectory '.'))
    if ($solution -and (-not $serial -or $parallel)) {
        Stop-Usage 'dotnet test on a solution requires -m:1 before -- and no conflicting MSBuild parallelism; or name one test project' 2
    }

    if ($listing) { return }
    if (-not $targets) { $targets = @('.') }
    $configuration = Read-RunConfiguration $settingsPath
    if (-not $filter -and $configuration) { $filter = $configuration.SelectSingleNode('TestCaseFilter').InnerText }
    if ([string]::IsNullOrWhiteSpace($filter)) {
        $suites = @($targets | ForEach-Object { Get-LargeSuite $_ } | Sort-Object -Unique)
        if ($suites) {
            if (-not $FullReason) {
                Stop-Usage ("without --filter this runs the whole of $($suites -join ' and '). Add --filter `"...`", " +
                    "or for a deliberate full run put --full `"<reason>`" before --") 2
            }
            [Console]::Error.WriteLine("test-slot: full run of $($suites -join ', '), reason: $FullReason")
        }
    }
    return @{
        Filter = $filter
        Solution = $solution
        Configuration = $configuration
        Target = if (-not $solution -and $targets.Count -eq 1) { $targets[0] }
    }
}

function Get-VSTestInput([string[]] $Arguments) {
    $settingsPath = $null
    foreach ($argument in $Arguments) {
        if ($argument -eq '--') { break }
        if ($argument -match '^(?:--?|/)(?:lt|list[\w-]*|h|help|\?)(?::|$)') { return }
        if ($argument -match '^(?:--?|/)settings:(.+)$') { $settingsPath = $Matches[1] }
    }
    return @{ Configuration = (Read-RunConfiguration $settingsPath) }
}

# Resolve one suite and its effective filter. Only ordinary VSTest options
# are eligible, since others can change discovery, select rows or own the TRX.
function Get-CountInput([string] $Target, [string[]] $Arguments) {
    if (-not $Target -or $env:MAJIK_FOCUS_KEY -or $env:MAJIK_GUARD_CARDS -or
        $env:MAJIK_RELEASE_COHORT_CHECKS -or $env:MAJIK_RELEASE_COHORT_CARDS -or $env:VSTestTestCaseFilter -or
        $env:VSTestSetting) { return }
    try {
        $path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Target)
        if ([IO.Directory]::Exists($path)) {
            $projects = [IO.Directory]::GetFiles($path, '*.*proj')
            if ($projects.Count -ne 1) { return }
            $path = $projects[0]
        }
        $suite = [IO.Path]::GetFileNameWithoutExtension($path)
        if ($suite -notin 'Majik.Core.Tests', 'Majik.Core.Api.Tests', 'Majik.Bot.Tests') { return }
        $filter = $null
        $settingsFilter = $null
        $hasSettings = $false
        $customTrx = $false
        for ($i = 0; $i -lt $Arguments.Count; $i++) {
            $arg = $Arguments[$i]
            # Options that do not change which cases run.
            if ($arg -ceq $Target -or $arg -in '--no-build', '--no-restore', '--nologo', '-nologo', '--blame',
                '--blame-crash', '--blame-hang' -or $arg -match '^(--?|/)((m|maxcpucount):1|tl(:\w+)?)$') { continue }
            if ($arg -eq '--' -and $i -eq $Arguments.Count - 2 -and
                $Arguments[$i + 1] -eq 'RunConfiguration.TreatNoTestsAsError=true') { break }
            if (-not ($arg -match ('^(-c|--configuration|-f|--framework|-s|--settings|--filter|--project|-v|--verbosity|' +
                '-l|--logger|--results-directory|--blame-hang-timeout|--blame-hang-dump-type|--blame-crash-dump-type)' +
                '(?:[:=](.+))?$'))) { return }
            $option = $Matches[1]
            $value = $Matches[2]
            if (-not $value) { $i++; $value = $Arguments[$i] }
            if (-not $value) { return }
            switch -Regex ($option) {
                '^--filter$' {
                    if ($null -ne $filter) { return }
                    $filter = $value
                }
                '^(-l|--logger)$' {
                    if ($value -match '^trx(?:;|$)|logger://.*trx') { $customTrx = $true }
                }
                '^(-s|--settings)$' {
                    if ($hasSettings) { return }
                    $hasSettings = $true
                    [xml]$settings = Get-Content -LiteralPath $value -Raw -ErrorAction Stop
                    if ($settings.SelectSingleNode('/RunSettings/LoggerRunSettings')) { $customTrx = $true }
                    # The ordinary runsettings file has only the filter and this
                    # no-tests check. Other settings may select a different host.
                    if ($settings.SelectSingleNode('/RunSettings/*[not(self::RunConfiguration)] | /RunSettings/RunConfiguration/*[not(self::TestCaseFilter or self::TreatNoTestsAsError)]')) { return }
                    $settingsFilter = $settings.SelectSingleNode('/RunSettings/RunConfiguration/TestCaseFilter').InnerText
                }
            }
        }
        if ($filter -and $settingsFilter) { return }
        if ($settingsFilter) { $filter = $settingsFilter }
        return @{ Suite = $suite; Filter = $filter; CustomTrx = $customTrx }
    } catch { }
}

# A light slot is for runs that start no testhost: refuse one that plainly would.
function Test-TestRun([string] $Program, [string[]] $Arguments) {
    $stem = [IO.Path]::GetFileNameWithoutExtension($Program)
    if ($stem -match '^(testhost(\..+)?|vstest\.console|xunit\.console.*)$') { return $true }
    if ($stem -eq 'dotnet') {
        $verbAt = Get-DotnetVerbIndex $Arguments
        return ($verbAt -ge 0 -and $Arguments[$verbAt] -in 'test', 'vstest') -or
            [bool](@($Arguments) -match '(vstest\.console|testhost[\w.]*)\.dll$') -or
            [bool](@($Arguments) -match '^(-|--|/)(t|target):(.*[;,])?(Test|VSTest)([;,]|$)')
    }
    # A shell handed the command as words or text.
    return $stem -match '^(bash|sh|env|cmd|pwsh|powershell)$' -and
        ($Arguments -join ' ') -match '\bdotnet(\.exe)?["'']?\s+(test|vstest)\b'
}
if ($light -and (Test-TestRun $name $rest)) {
    Stop-Usage '--light is for runs that start no testhost; this one does, so run it without --light' 2
}

# A build is recognized by its verb, so callers have one command to remember.
$build = $false
if ([IO.Path]::GetFileNameWithoutExtension($name) -eq 'dotnet' -and -not (Test-TestRun $name $rest)) {
    $at = Get-DotnetVerbIndex $rest
    $build = $at -ge 0 -and $rest[$at] -in 'build', 'publish', 'pack', 'msbuild'
}
if ($build) { $light = $false }

if ($build) {
    if (-not $slots) { $slots = $env:MAJIK_TEST_SLOTS_BUILD }
    if (-not $slots) { $slots = '3' }
    if ($slots -notmatch '^[1-9][0-9]{0,2}$') { Stop-Usage "the build slot count must be a number from 1 to 999, not '$slots'" 2 }
} elseif ($light) {
    if (-not $slots) { $slots = $env:MAJIK_TEST_SLOTS_LIGHT }
    if (-not $slots) { $slots = '4' }
    if ($slots -notmatch '^[1-9][0-9]{0,2}$') { Stop-Usage "the light slot count must be a number from 1 to 999, not '$slots'" 2 }
} else {
    $ceiling = $env:MAJIK_TEST_SLOTS
    if (-not $ceiling) { $ceiling = '3' }
    if ($ceiling -notmatch '^[1-3]$') { Stop-Usage 'MAJIK_TEST_SLOTS must be a number from 1 to 3' 2 }
    if (-not $slots) { $slots = $ceiling }
    if ($slots -notmatch '^[1-3]$' -or [int]$slots -gt [int]$ceiling) {
        Stop-Usage "the normal slot count must be a number from 1 to $ceiling, not '$slots'" 2
    }
}

$dotnetTest = $false
$testInput = $null
$runInput = $null
if ([IO.Path]::GetFileNameWithoutExtension($name) -eq 'dotnet') {
    $verbAt = Get-DotnetVerbIndex $rest
    $dotnetTest = $verbAt -ge 0 -and $rest[$verbAt] -eq 'test'
    if ($dotnetTest) {
        $testArguments = @($rest | Select-Object -Skip ($verbAt + 1))
        $testInput = Assert-TestArguments $testArguments $fullReason
        $runInput = $testInput
    } elseif ($verbAt -ge 0 -and $rest[$verbAt] -eq 'vstest') {
        $runInput = Get-VSTestInput @($rest | Select-Object -Skip ($verbAt + 1))
    }
}

# The record's category: a name from this list, never words of the command.
$suiteNames = 'Core.Tests', 'Core.Api.Tests', 'Bot.Tests', 'Bot.Tests.Integration', 'Server.Tests'
function Get-Category {
    if ($light) { return 'light' }
    $focused = $env:MAJIK_FOCUS_PROJECT -and $env:MAJIK_FOCUS_KEY
    if ($build) { if ($focused) { return 'focused-build' }; return 'build' }
    if ($rest -contains '--guards-held') { return 'guards' }
    if ([IO.Path]::GetFileNameWithoutExtension($name) -ne 'dotnet') { return 'other' }
    $at = Get-DotnetVerbIndex $rest
    if ($at -lt 0 -or $rest[$at] -notin 'test', 'vstest') { return 'other' }
    if ($focused) { return 'focused-test' }
    $targets = @()
    for ($i = $at + 1; $i -lt $rest.Count -and $rest[$i] -ne '--'; $i++) {
        if ($rest[$i] -in $valueOptions) { $i++; continue }
        if ($rest[$i] -notmatch '^-') { $targets += $rest[$i] }
    }
    # Without a target, dotnet takes what is in the current directory.
    if (-not $targets) { $targets = @((Get-Location).ProviderPath) }
    foreach ($target in $targets) {
        # "." and ".." name a directory, so the name is taken from the full path.
        # A target that is no usable path keeps the name it was given.
        $full = $target
        try { $full = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($target) } catch { }
        $leaf = ($full.TrimEnd('\', '/') -split '[\\/]')[-1] -replace '\.(csproj|dll)$'
        foreach ($suite in $suiteNames) { if ($leaf -eq "Majik.$suite") { return $suite } }
        if ($leaf -match '\.sln[fx]?$') { return 'solution' }
        try { if ((Test-Path -LiteralPath $full -PathType Container) -and (Test-SolutionDirectory $full)) { return 'solution' } }
        catch { }
    }
    return 'other-tests'
}

function Test-Filtered {
    if ($testInput.Filter -or $rest -contains '--guards-held') { return $true }
    foreach ($argument in $rest) {
        if ($argument -eq '--') { break }
        if ($argument -match '^(--|/)(filter|testcasefilter)([:=]|$)') { return $true }
    }
    return $false
}

# A record or count that cannot be set up is left out; the run goes on.
function Get-RecordFolder {
    try {
        $folder = $env:MAJIK_TEST_SLOT_LOG_DIR
        if (-not $folder -and $env:MAJIK_TEST_SLOT_DIR) { $folder = $env:MAJIK_TEST_SLOT_DIR.TrimEnd('\', '/') + '-times' }
        if (-not $folder) {
            $local = [Environment]::GetFolderPath('LocalApplicationData')
            if (-not $local) { return }
            $folder = Join-Path $local 'majik\test-slot-times'
        }
        return $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($folder)
    } catch { }
}

function Start-Record {
    try {
        if ($recordFolder) { [MajikTestSlotJob]::Record($recordFolder, (Get-Category), (Test-Filtered)) }
    } catch { }
}

$DefaultLimit = 1800   # seconds
$limit = $DefaultLimit
# The slot this call would run in. A normal slot covers every class; a build slot
# also light calls (a build run must not wait for one); a light one only light
# calls. They are marked by different variables so that a normal call inside a
# light or build run, from an older checkout's wrapper too, takes a normal slot.
$held = $env:MAJIK_TEST_SLOT_HELD
$heldLimit = $env:MAJIK_TEST_SLOT_LIMIT
if (-not $held -and ($light -or $build)) {
    $held = $env:MAJIK_TEST_SLOT_BUILD_HELD
    $heldLimit = $env:MAJIK_TEST_SLOT_BUILD_LIMIT
}
if (-not $held -and $light) {
    $held = $env:MAJIK_TEST_SLOT_LIGHT_HELD
    $heldLimit = $env:MAJIK_TEST_SLOT_LIGHT_LIMIT
}
if ($held) {
    # The limit of the run whose slot this is.
    if ($heldLimit) { $limit = [int]$heldLimit }
} elseif ($null -ne $timeout) {
    $limit = 0
    if ($timeout -match '^([1-9][0-9]{0,4})([smh]?)$') {
        $unit = if ($Matches[2]) { $Matches[2] } else { 'm' }
        $limit = [int]$Matches[1] * @{ s = 1; m = 60; h = 3600 }[$unit]
    }
    if (-not $limit -or $limit -gt 86400) { Stop-Usage "the time limit must be <n>[s|m|h] up to 24h, not '$timeout'" 2 }
}

# Before waiting: a command that cannot start should fail at once.
$command = Get-Command $name -CommandType Application, ExternalScript -ErrorAction SilentlyContinue |
    Select-Object -First 1
if (-not $command) { Stop-Usage "command not found: $name" 127 }

$recordFolder = Get-RecordFolder
$countInput = $null
$reportPath = $null
$guardReports = $env:MAJIK_TEST_SLOT_GUARD_REPORTS
$ownsGuardReports = $false
$scriptGuardSweep = $rest -contains '--guards-held' -and [IO.Path]::GetFileName($rest[0]) -eq 'test-slot.sh'
$learnLocally = $recordFolder -and -not $env:CI -and $env:GITHUB_ACTIONS -ne 'true'
if ($learnLocally) {
    $tableFolder = Join-Path $recordFolder 'method-counts'
    if ($testInput.Target -and (-not $held -or $guardReports)) {
        $countInput = Get-CountInput $testInput.Target $testArguments
    }
}

# Running a .sh as an application can open its Windows file association
# without waiting. Use Git for Windows' bash.exe; bash on PATH may be WSL's.
$gitBash = $null
if ([IO.Path]::GetExtension($command.Source) -eq '.sh') {
    $git = Get-Command git.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($git) {
        $gitExecPath = & $git.Source --exec-path
        if ($LASTEXITCODE -eq 0 -and $gitExecPath) {
            $gitRoot = [IO.Path]::GetFullPath((Join-Path $gitExecPath '..\..\..'))
            $gitBash = Join-Path $gitRoot 'bin\bash.exe'
        }
    }
    if (-not $gitBash -or -not (Test-Path -LiteralPath $gitBash -PathType Leaf)) {
        Stop-Usage "Git Bash is required to run $name" 127
    }
}

# A hang in "dotnet test" leaves evidence, before the limit stops the run.
$passed = $rest
$at = [Array]::IndexOf([object[]]$rest, '--')
$aggregate = $false
if ($runInput -and -not ($at -ge 0 -and
        @($rest | Select-Object -Skip ($at + 1)) -match '^RunConfiguration\.TreatNoTestsAsError\s*=') -and
        -not ($runInput.Configuration -and $runInput.Configuration.SelectSingleNode('TreatNoTestsAsError'))) {
    if ($runInput.Solution) {
        # The SDK runs VSTest separately for each project in a solution.
        $aggregate = $true
    } else {
        if ($at -lt 0) { $passed += '--' }
        $passed += 'RunConfiguration.TreatNoTestsAsError=true'
    }
}
if ($dotnetTest -and $testInput -and -not @($rest -like '--blame-hang*')) {
    $hang = [Math]::Max(1, [int][Math]::Floor($limit / 3))
    # Before "--": what follows it is run settings.
    $at = [Array]::IndexOf([object[]]$passed, '--')
    if ($at -lt 0) { $at = $passed.Count }
    $passed = @($passed | Select-Object -First $at) +
        @('--blame-hang', '--blame-hang-timeout', "${hang}s", '--blame-hang-dump-type', 'mini') +
        @($passed | Select-Object -Skip $at)
}

# Runs a program, passing its stdout on line by line, so that the caller can read
# it; its stderr stays where it is. Not a PowerShell pipeline: that ends only when
# every process holding stdout is gone, so a build server or a child a test left
# would keep the slot until the time limit (#5795).
function Invoke-Observed([string] $Program, [string[]] $Arguments) {
    $start = New-Object Diagnostics.ProcessStartInfo $Program
    # Windows PowerShell 5.1 has no ArgumentList: quote as CommandLineToArgvW reads.
    $start.Arguments = @($Arguments | ForEach-Object {
        if ($_ -and $_ -notmatch '[\s"]') { $_ }
        else { '"' + ($_ -replace '(\\*)"', '$1$1\"' -replace '(\\+)$', '$1$1') + '"' }
    }) -join ' '
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.WorkingDirectory = (Get-Location).ProviderPath
    $process = [Diagnostics.Process]::Start($start)
    $read = $process.StandardOutput.ReadLineAsync()
    $ended = $null
    $quiet = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        if ($read.Wait(100)) {
            if ($null -eq $read.Result) { break }
            $read.Result
            $read = $process.StandardOutput.ReadLineAsync()
            $quiet.Restart()
        }
        if (-not $process.HasExited) { continue }
        # What the program wrote before it ended is here at once: the rest is from
        # what it left behind, which Stop-RunLeftover ends.
        if (-not $ended) { $ended = [Diagnostics.Stopwatch]::StartNew(); $quiet.Restart() }
        if ($quiet.Elapsed.TotalSeconds -ge 2 -or $ended.Elapsed.TotalSeconds -ge 30) { break }
    }
    $process.WaitForExit()
    $global:LASTEXITCODE = $process.ExitCode
}

$localRun = -not $env:CI -and $env:GITHUB_ACTIONS -ne 'true'
$slot = $null
$inJob = $false
$code = 1
$ranBuild = $false
$finished = $false
try {
    if (-not $held) {
        # Before waiting: a caller that dies while we wait wants no run.
        $jobName = if (-not $light -and -not $build) { "majik-test-slot-$PID-$([DateTime]::UtcNow.Ticks)" }
        Enter-RunJob $jobName $localRun
        $inJob = $true
        Watch-Caller
        Start-Record

        if ($countInput.Filter -and -not $fullReason) {
            $maxFiltered = 0
            if (-not [int]::TryParse($env:MAJIK_TEST_SLOT_MAX_FILTERED, [ref]$maxFiltered) -or $maxFiltered -lt 1) {
                $maxFiltered = 2000
            }
            $count = [MajikTestSlotCounts]::Count((Join-Path $tableFolder "$($countInput.Suite).tsv"), $countInput.Filter)
            if ($count -gt $maxFiltered) {
                [MajikTestSlotJob]::Count($count, $true)
                [MajikTestSlotJob]::Finish(2)
                [MajikTestSlotJob]::Leave()
                $inJob = $false
                $finished = $true
                Stop-Usage ("filter for $($countInput.Suite) selects $count known tests (limit $maxFiltered). " +
                    "Narrow it to a class or use tools/focus-build.sh or tools/covering-tests.sh. " +
                    "For a deliberate wide run put --full `"<reason>`" before --") 2
            }
        }

        if ($learnLocally -and $scriptGuardSweep) {
            try {
                $guardReports = Join-Path ([IO.Path]::GetTempPath()) "majik-guard-reports-$([Guid]::NewGuid().ToString('N'))"
                [void][IO.Directory]::CreateDirectory($guardReports)
                $env:MAJIK_TEST_SLOT_GUARD_REPORTS = $guardReports
                $ownsGuardReports = $true
            } catch { }
        }

        $directory = $env:MAJIK_TEST_SLOT_DIR
        if (-not $directory) {
            $directory = Join-Path ([Environment]::GetFolderPath('CommonApplicationData')) 'majik\test-slots'
        }
        $directory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($directory)
        [void][IO.Directory]::CreateDirectory($directory)

        $prefix = if ($build) { 'build' } elseif ($light) { 'light' } else { 'slot' }
        $kind = if ($build) { 'build slot' } elseif ($light) { 'light slot' } else { 'slot' }
        $slot = Wait-Slot $directory ([int]$slots) $prefix $kind
        [MajikTestSlotJob]::Acquired()
        $record = @{
            pid     = $PID
            since   = [DateTime]::UtcNow.Ticks
            # Older waiting wrappers still print both fields as written.
            cwd     = 'its checkout'
            command = Format-Words (@($name) + $rest)
            limit   = $limit
            job     = $jobName
        } | ConvertTo-Json -Compress
        $bytes = [Text.Encoding]::UTF8.GetBytes($record)
        $slot.SetLength(0)
        $slot.Position = 0
        $slot.Write($bytes, 0, $bytes.Length)
        $slot.Flush()
        [MajikTestSlotJob]::Limit($limit, "test-slot: time limit of $(Format-Seconds $limit) exceeded; " +
            "stopping the run and freeing the slot: $((@($name) + $rest) -join ' ')")
        if ($light) {
            $hosts = @('testhost', 'testhost.x86', 'testhost.arm64')
            if ($env:MAJIK_TEST_SLOT_DIR -and $env:MAJIK_TEST_SLOT_HOSTS) { $hosts += $env:MAJIK_TEST_SLOT_HOSTS -split ',' }
            [MajikTestSlotJob]::Forbid([string[]]$hosts, $directory, "test-slot: a testhost started in a " +
                "--light run; stopped it. Run tests without --light: in a script, each through tools/test-slot.sh")
            $env:MAJIK_TEST_SLOT_LIGHT_HELD = "$PID"
            $env:MAJIK_TEST_SLOT_LIGHT_LIMIT = "$limit"
        } elseif ($build) {
            $env:MAJIK_TEST_SLOT_BUILD_HELD = "$PID"
            $env:MAJIK_TEST_SLOT_BUILD_LIMIT = "$limit"
        } else {
            $env:MAJIK_TEST_SLOT_HELD = "$PID"
            $env:MAJIK_TEST_SLOT_LIMIT = "$limit"
        }
        # A reusable MSBuild node would die with a killed run, perhaps while
        # another build is using it.
        $env:MSBUILDDISABLENODEREUSE = '1'
    }

    if ($countInput -and -not $countInput.CustomTrx) {
        # A nested guard transfers its report to the slot owner before parsing.
        # That path is trusted only inside the guard front end's own scope.
        $teach = if ($held) {
            $fullReason -eq 'test-slot.sh --guards selection' -and $guardReports -and
                $countInput.Filter -match '^Category=Guard(?:$|&\()'
        } else { [MajikTestSlotCounts]::CanLearn($countInput.Filter, $false) }
        if ($teach) {
            $reportFolder = if ($held) { $guardReports } else { [IO.Path]::GetTempPath() }
            # The logger announces the file, so its name says whose it is. The line stays: piping the output
            # to hide it would wait for every process that inherits the pipe (a build server lives for
            # minutes) and would reorder stdout against stderr.
            $reportPath = Join-Path $reportFolder "test-slot-count.$($countInput.Suite).$([Guid]::NewGuid().ToString('N')).trx"
            $at = [Array]::IndexOf([object[]]$passed, '--')
            if ($at -lt 0) { $at = $passed.Count }
            $passed = @($passed | Select-Object -First $at) +
                @('--logger', "trx;LogFileName=$reportPath") + @($passed | Select-Object -Skip $at)
        }
    }

    # The command's stderr and exit code are its own business, not script errors.
    $ErrorActionPreference = 'Continue'
    $PSNativeCommandUseErrorActionPreference = $false
    $global:LASTEXITCODE = 0
    try {
        if ($aggregate) {
            # VSTest's console summaries and the SDK terminal logger report
            # totals in different formats, both in English here.
            $language = $env:DOTNET_CLI_UI_LANGUAGE
            $env:DOTNET_CLI_UI_LANGUAGE = 'en-US'
            $matched = $false
            $program = $command.Source
            $words = $passed
            if ($command.CommandType -eq 'ExternalScript') {
                $program = (Get-Process -Id $PID).Path
                $words = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $command.Source) + $passed
            }
            try {
                Invoke-Observed $program $words | ForEach-Object {
                    $line = $_ -replace '\x1b\[[0-9;]*m', ''
                    if ($line -match '^\s*(?:(?:Passed!|Skipped!).*?Total:|Total tests:|Test summary: total:)\s*[1-9][0-9]*\b') {
                        $matched = $true
                    }
                    $_
                }
            } finally {
                $env:DOTNET_CLI_UI_LANGUAGE = $language
            }
            if ($global:LASTEXITCODE -eq 0 -and -not $matched) {
                $selection = if ($testInput.Filter) { " for filter '$($testInput.Filter)'" }
                [Console]::Error.WriteLine("test-slot: no tests ran in the solution$selection")
                $global:LASTEXITCODE = 1
            }
        } elseif ($command.CommandType -eq 'ExternalScript') {
            # A child shell, so the script's -Name options bind as parameters.
            & (Get-Process -Id $PID).Path -NoProfile -ExecutionPolicy Bypass -File $command.Source @passed
        } elseif ($gitBash) {
            # Git Bash re-reads a Windows command line by its own rules (an
            # apostrophe, *, {a,b}, ~ and @file all change), so the script and
            # its arguments go as bash words in the environment.
            $words = @($command.Source.Replace('\', '/')) + $passed |
                ForEach-Object { "'" + ([string]$_).Replace("'", "'\''") + "'" }
            $env:MAJIK_TEST_SLOT_SH = 'unset MAJIK_TEST_SLOT_SH; exec "$BASH" -- ' + ($words -join ' ')
            # Keep a failure code if bash.exe fails to start.
            $global:LASTEXITCODE = 126
            # No quote characters here: Windows PowerShell does not escape them.
            & $gitBash -c 'set -f; IFS=; eval $MAJIK_TEST_SLOT_SH'
        } else {
            & $command.Source @passed
        }
        $code = $global:LASTEXITCODE
        $ranBuild = $build -and [IO.Path]::GetFileName($command.Source) -eq 'dotnet.exe'
        # Git Bash reports death by signal n as n * 256, which a calling Git
        # Bash reads as 0: exit 128+n, as bash itself does.
        if ($gitBash -and $code -gt 255 -and -not ($code -band 0xFF)) { $code = 128 + ($code -shr 8) }
    } catch {
        [Console]::Error.WriteLine("test-slot: could not run ${name}: $($_.Exception.Message)")
        $code = 126
    }
    $finished = $true
} catch {
    $finished = $true
    throw
} finally {
    if ($inJob) {
        # If this fails, the job still empties when this process ends.
        Stop-RunLeftover
        [MajikTestSlotJob]::Leave()
    }
    if ($slot) {
        # An empty slot file means "released"; see Get-OrphanedCommand.
        $slot.SetLength(0)
        $slot.Dispose()
    }
    # A finished build has its exit code already. Collection takes no slot.
    if ($localRun -and $ranBuild) {
        try {
            & {
                $ErrorActionPreference = 'Stop'
                . (Join-Path $PSScriptRoot 'test-slot-compiler.ps1')
                Limit-CompilerMemory $rest
            }
        } catch {
            [Console]::Error.WriteLine('test-slot: compiler memory cleanup unavailable')
        }
    }
    # Reading TRX and publishing the table happen after the slot is free.
    if ($reportPath) {
        try {
            $seen = [DateTime]::UtcNow.Ticks
            if ($finished -and $code -in 0, 1 -and [IO.File]::Exists($reportPath)) {
                if ($held) {
                    $ready = Join-Path $guardReports "$($countInput.Suite).$seen.$code.ready"
                    [IO.File]::WriteAllText("$ready.filter", $countInput.Filter)
                    [IO.File]::Move($reportPath, $ready)
                } else {
                    $observed = [MajikTestSlotCounts]::Learn((Join-Path $tableFolder "$($countInput.Suite).tsv"),
                        $reportPath, $code, $seen)
                    if ($observed -ge 0) { [MajikTestSlotJob]::Count($observed, $false) }
                }
            }
        } catch { }
        try { [IO.File]::Delete($reportPath) } catch { }
    }
    if ($ownsGuardReports) {
        try {
            foreach ($file in [IO.Directory]::GetFiles($guardReports, '*.ready')) {
                if ([IO.Path]::GetFileName($file) -match '^(Majik\.(?:Core(?:\.Api)?|Bot)\.Tests)\.(\d+)\.([01])\.ready$') {
                    if ([IO.File]::Exists("$file.filter") -and
                        [MajikTestSlotCounts]::CanLearn([IO.File]::ReadAllText("$file.filter"), $true)) {
                        $null = [MajikTestSlotCounts]::Learn((Join-Path $tableFolder "$($Matches[1]).tsv"),
                            $file, [int]$Matches[3], [long]$Matches[2])
                    }
                }
            }
            foreach ($file in [IO.Directory]::GetFiles($guardReports)) { [IO.File]::Delete($file) }
            [IO.Directory]::Delete($guardReports)
        } catch { }
    }
    if ($inJob) { [MajikTestSlotJob]::Finish($(if ($finished) { $code } else { 130 })) }
    # Ctrl+C skips "exit $code" below, and the process would then report success.
    if (-not $finished) { $host.SetShouldExit(130) }
}
exit $code
