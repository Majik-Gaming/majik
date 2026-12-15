<#
Runs a command under a machine-wide limit on concurrent local test runs
(default 3). Since #4556 a testhost peaks at about 3 GB (Core.Tests); before it,
5-8 GB, and too many at once crashed the machine (Majik-Gaming-LLC/majik#4541). Measured
2026-12-07: 4 full suites at once add about 5 GB and finish 2.4x faster than in
sequence; 3 stays safe even for a checkout that predates #4556.

  tools/test-slot.ps1 -- dotnet test Majik.Core.Tests --no-build
  tools/test-slot.ps1 -Slots 1 -- dotnet test Majik.sln --no-build
  tools/test-slot.sh  -- dotnet test Majik.Core.Tests --no-build    (Git Bash)
  tools/test-slot.sh  -Timeout 3h -- dotnet test ...

Slot count: -Slots, else $env:MAJIK_TEST_SLOTS, else 3. Everyone on the machine
should use the same count. The command is a program, a .ps1 file, or a .sh file
run with Git Bash. The wrapper waits for a free slot (one line on stderr says
who holds them), runs the command, and passes its output and exit code through
(130 if Ctrl+C stopped it).
A wrapped command that calls the wrapper again runs in the slot it already has.

A run may hold its slot for 30 minutes (#5795). -Timeout <n>[s|m|h] sets
another limit for one call (a bare number is minutes; at most 24 h). Waiting for
a slot does not count. A run over its limit is stopped, every process of it, the
slot is freed and the wrapper exits 124 with a line naming the limit and the
command. The call that takes the slot sets the limit: a nested one adds none.

"dotnet test" also gets --blame-hang with a third of the limit (10 minutes by
default) and a mini dump, unless the caller gives its own --blame-hang options:
when no test finishes for that long, the project's TestResults folder keeps the
tests that were running and the dump.

A slot limits runs, not testhosts: "dotnet test" on a solution starts one per
test project at once, so give a solution-wide run -m:1.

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

Windows only. The slot files are in %ProgramData%\majik\test-slots;
$env:MAJIK_TEST_SLOT_DIR overrides that (for test-slot.tests.ps1).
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
function Enter-RunJob {
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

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

    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateJobObjectW(IntPtr security, IntPtr name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int kind, ref ExtendedLimits limits, int size);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool QueryInformationJobObject(IntPtr job, int kind, IntPtr buffer, int size, IntPtr written);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool result);
    [DllImport("kernel32.dll")] static extern bool TerminateJobObject(IntPtr job, uint exitCode);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

    static readonly object Gate = new object();
    static IntPtr job;

    static void KillOnClose(bool on)
    {
        var limits = new ExtendedLimits();
        limits.LimitFlags = on ? 0x2000u : 0u;
        if (!SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(limits))) throw new Win32Exception();
    }

    public static void Enter()
    {
        job = CreateJobObjectW(IntPtr.Zero, IntPtr.Zero);
        if (job == IntPtr.Zero) throw new Win32Exception();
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
                KillOthers();
                // After the kill, and not for ever: stderr may be a pipe that
                // nobody reads, and that must not keep the slot.
                var say = new Thread(() =>
                {
                    try { Console.Error.WriteLine(message); }
                    catch (Exception) { }
                });
                say.IsBackground = true;
                say.Start();
                say.Join(5000);
                TerminateJobObject(job, 124);
            }
        });
        thread.IsBackground = true;
        thread.Start();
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
    [MajikTestSlotJob]::Enter()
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

# Whole minutes as minutes, else seconds.
function Format-Seconds([int] $Seconds) {
    if ($Seconds % 60) { "$Seconds s" } else { "$($Seconds / 60) min" }
}

# " [held ...]" for a holder past its limit, else nothing. A record without a
# limit is from a wrapper that enforces none: the default says when to look.
function Format-Overdue($Record) {
    if (-not $Record) { return }
    $held = [int]([DateTime]::UtcNow - (New-Object DateTime([long]$Record.since, [DateTimeKind]::Utc))).TotalSeconds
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

function Format-Holder([int] $Number, $Record) {
    if (-not $Record) { return "slot ${Number}: holder unknown" }
    $since = (New-Object DateTime([long]$Record.since, [DateTimeKind]::Utc)).ToLocalTime()
    $command = [string]$Record.command
    if ($command.Length -gt 100) { $command = $command.Substring(0, 100) + '...' }
    "slot ${Number}: pid $($Record.pid) since $($since.ToString('HH:mm:ss')) in $($Record.cwd) ($command)$(Format-Overdue $Record)"
}

function Wait-Slot([string] $Directory, [int] $Count) {
    $said = $false
    $overdue = @{}   # holders already named as over their limit
    while ($true) {
        $holders = @()
        $news = $false
        foreach ($number in 1..$Count) {
            $path = Join-Path $Directory "slot-$number.lock"
            $stream = Open-Slot $path
            if (-not $stream) {
                $record = Read-HeldRecord $path
                $holders += Format-Holder $number $record
                if ((Format-Overdue $record) -and -not $overdue["$($record.pid) $($record.since)"]) {
                    $overdue["$($record.pid) $($record.since)"] = $news = $true
                }
                continue
            }
            # A record in a slot nobody holds: its wrapper was killed.
            $record = Read-Record $stream
            $orphan = if ($record) { Get-OrphanedCommand $record }
            if (-not $orphan) { return $stream }
            $stream.Dispose()
            $holders += (Format-Holder $number $record) + " [wrapper gone, pid $($orphan.ProcessId) still running]"
        }
        # Once, and again when a holder goes over its limit while we wait.
        if (-not $said -or $news) {
            [Console]::Error.WriteLine("test-slot: waiting for a slot ($Count of $Count busy): $($holders -join '; ')")
            $said = $true
        }
        Start-Sleep -Seconds 1
    }
}

$ownsProcess = $false   # true when this process exists to run this script
$typed = @(Get-TypedArgument $args)
if (-not $ownsProcess) {
    # Called from a PowerShell session: run in a process of our own, which can go
    # into a job object without taking the session with it.
    & (Get-Process -Id $PID).Path -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath @typed
    exit $LASTEXITCODE
}
$slots = $null
$timeout = $null
$next = 0
while ($next -lt $typed.Count -and $typed[$next] -match '^-(Slots|Timeout)(?::(.*))?$') {
    $option = $Matches[1]
    $value = $Matches[2]
    if (-not $value) { $next++; $value = $typed[$next] }
    if ($option -eq 'Slots') { $slots = $value } else { $timeout = [string]$value }
    $next++
}
if ($next -lt $typed.Count -and $typed[$next] -eq '--') { $next++ }
if ($next -ge $typed.Count) { Stop-Usage 'usage: test-slot.ps1 [-Slots N] [-Timeout <n>[s|m|h]] -- <command> [arguments]' 2 }
$name = $typed[$next]
$rest = @($typed | Select-Object -Skip ($next + 1))

if (-not $slots) { $slots = $env:MAJIK_TEST_SLOTS }
if (-not $slots) { $slots = '3' }
if ($slots -notmatch '^[1-9][0-9]{0,2}$') { Stop-Usage "the slot count must be a number from 1 to 999, not '$slots'" 2 }

$DefaultLimit = 1800   # seconds
$limit = $DefaultLimit
if ($env:MAJIK_TEST_SLOT_HELD) {
    # The limit of the run whose slot this is.
    if ($env:MAJIK_TEST_SLOT_LIMIT) { $limit = [int]$env:MAJIK_TEST_SLOT_LIMIT }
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
if (-not $gitBash -and [IO.Path]::GetFileNameWithoutExtension($command.Name) -eq 'dotnet' -and $rest.Count -and $rest[0] -eq 'test' -and
    -not @($rest -like '--blame-hang*')) {
    $hang = [Math]::Max(1, [int][Math]::Floor($limit / 3))
    # Before "--": what follows it is run settings.
    $at = [Array]::IndexOf([object[]]$rest, '--')
    if ($at -lt 0) { $at = $rest.Count }
    $passed = @($rest | Select-Object -First $at) +
        @('--blame-hang', '--blame-hang-timeout', "${hang}s", '--blame-hang-dump-type', 'mini') +
        @($rest | Select-Object -Skip $at)
}

$slot = $null
$inJob = $false
$code = 1
$finished = $false
try {
    if (-not $env:MAJIK_TEST_SLOT_HELD) {
        # Before waiting: a caller that dies while we wait wants no run.
        Enter-RunJob
        $inJob = $true
        Watch-Caller

        $directory = $env:MAJIK_TEST_SLOT_DIR
        if (-not $directory) {
            $directory = Join-Path ([Environment]::GetFolderPath('CommonApplicationData')) 'majik\test-slots'
        }
        $directory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($directory)
        [void][IO.Directory]::CreateDirectory($directory)

        $slot = Wait-Slot $directory ([int]$slots)
        $record = @{
            pid     = $PID
            since   = [DateTime]::UtcNow.Ticks
            cwd     = (Get-Location).ProviderPath
            command = (@($name) + $rest) -join ' '
            limit   = $limit
        } | ConvertTo-Json -Compress
        $bytes = [Text.Encoding]::UTF8.GetBytes($record)
        $slot.SetLength(0)
        $slot.Position = 0
        $slot.Write($bytes, 0, $bytes.Length)
        $slot.Flush()
        [MajikTestSlotJob]::Limit($limit, "test-slot: time limit of $(Format-Seconds $limit) exceeded; " +
            "stopping the run and freeing the slot: $((@($name) + $rest) -join ' ')")
        $env:MAJIK_TEST_SLOT_HELD = "$PID"
        $env:MAJIK_TEST_SLOT_LIMIT = "$limit"
        # A reusable MSBuild node would die with a killed run, perhaps while
        # another build is using it.
        $env:MSBUILDDISABLENODEREUSE = '1'
    }

    # The command's stderr and exit code are its own business, not script errors.
    $ErrorActionPreference = 'Continue'
    $PSNativeCommandUseErrorActionPreference = $false
    $global:LASTEXITCODE = 0
    try {
        if ($command.CommandType -eq 'ExternalScript') {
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
    # Ctrl+C skips "exit $code" below, and the process would then report success.
    if (-not $finished) { $host.SetShouldExit(130) }
}
exit $code
