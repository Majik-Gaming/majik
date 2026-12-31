<#
Tests of test-slot.ps1, with trivial child commands and a private slot folder
(real test runs on the machine are neither blocked nor counted).

  tools/test-slot.sh --light -- pwsh -NoProfile -File tools/test-slot.tests.ps1

Use "-Part 1" or "-Part 2" for one of the two CI legs. Only part 2 needs the
.NET SDK. "-CompilerOnly" runs only the compiler checks. Windows only. It
starts no testhost: run it with "tools/test-slot.sh --light". Keep this file
ASCII.
#>

param([ValidateSet('all', '1', '2')][string] $Part = 'all', [switch] $CompilerOnly)

$ErrorActionPreference = 'Stop'

$wrapper = Join-Path $PSScriptRoot 'test-slot.ps1'
$bashWrapper = Join-Path $PSScriptRoot 'test-slot.sh'
$shell = (Get-Process -Id $PID).Path
$work = Join-Path ([IO.Path]::GetTempPath()) "test-slot-tests-$PID"
[void][IO.Directory]::CreateDirectory($work)
$env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'slots'
$env:MAJIK_TEST_SLOTS = $null
$env:MAJIK_TEST_SLOT_HELD = $null
$env:MAJIK_TEST_SLOT_LIMIT = $null
$env:MAJIK_TEST_SLOTS_LIGHT = $null
$env:MAJIK_TEST_SLOT_LIGHT_HELD = $null
$env:MAJIK_TEST_SLOT_LIGHT_LIMIT = $null
$env:MAJIK_TEST_SLOTS_BUILD = $null
$env:MAJIK_TEST_SLOT_BUILD_HELD = $null
$env:MAJIK_TEST_SLOT_BUILD_LIMIT = $null
$env:MAJIK_TEST_SLOT_CLOCK = $null
$env:MAJIK_TEST_SLOT_LOG_DIR = $null
# Not "testhost": no real one is ever started, stopped or counted here.
$env:MAJIK_TEST_SLOT_HOSTS = 'majik-fake-host'

# Holds until told to let go (or 90 s, so a failed test leaves nothing behind).
$holdScript = Join-Path $work 'hold.ps1'
Set-Content $holdScript @'
param($Dir, $Name)
Set-Content (Join-Path $Dir "$Name.command") $PID   # before ".started": Get-CommandId
Set-Content (Join-Path $Dir "$Name.started") x
$end = (Get-Date).AddSeconds(90)
while (-not (Test-Path (Join-Path $Dir "$Name.release")) -and (Get-Date) -lt $end) { Start-Sleep -Milliseconds 100 }
'@

# Starts a grandchild by way of a process that exits at once (so no walk of the
# parent ids can find it), and a "compiler server", then holds like hold.ps1.
$treeScript = Join-Path $work 'tree.ps1'
Set-Content $treeScript @'
param($Dir, $Name, [switch] $Server)
$shell = (Get-Process -Id $PID).Path
$middle = Join-Path $Dir 'middle.ps1'
& $shell -NoProfile -ExecutionPolicy Bypass -File $middle (Join-Path $Dir "$Name.grandchild") 'Start-Sleep 90'
if ($Server) { & $shell -NoProfile -ExecutionPolicy Bypass -File $middle (Join-Path $Dir "$Name.server") 'Start-Sleep 90 # VBCSCompiler.dll' }
& (Join-Path $Dir 'hold.ps1') $Dir $Name
'@
Set-Content (Join-Path $work 'middle.ps1') @'
param($PidFile, $Code)
$child = Start-Process (Get-Process -Id $PID).Path -PassThru -WindowStyle Hidden -ArgumentList "-NoProfile -Command `"$Code`""
$child.PriorityClass = 'Normal'
Set-Content $PidFile $child.Id
'@

# Prints the arguments its process received, writes to stderr, exits 7.
$emitScript = Join-Path $work 'emit.ps1'
Set-Content $emitScript @'
$all = [Environment]::GetCommandLineArgs()
$start = [array]::IndexOf($all, '-File') + 2
$all | Select-Object -Skip $start | ForEach-Object { "arg<$_>" }
[Console]::Error.WriteLine('to-stderr')
exit 7
'@

$started = New-Object Collections.Generic.List[object]
$script:failures = 0

function Assert([bool] $Condition, [string] $What) {
    if ($Condition) { Write-Host "  ok    $What" }
    else { Write-Host "  FAIL  $What"; $script:failures++ }
}

# Bound the entire child invocation, including PowerShell startup and slot wait.
# A wrapper's -Timeout only bounds the command after it acquires a slot.
function Invoke-CaseProcess {
    [CmdletBinding()]
    param([string] $Case, [string] $Program, [string[]] $Arguments,
        [int] $Seconds = 60, [switch] $IncludeError, [switch] $SeparateStreams,
        [switch] $InheritStreams)

    $start = [Diagnostics.ProcessStartInfo]::new($Program)
    $start.WorkingDirectory = (Get-Location).ProviderPath
    $start.UseShellExecute = $false
    $start.CreateNoWindow = -not $InheritStreams
    $start.RedirectStandardOutput = $start.RedirectStandardError = -not $InheritStreams
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }

    foreach ($attempt in 1..2) {
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $process = [Diagnostics.Process]::Start($start)
        try {
            if (-not $InheritStreams) {
                $stdout = $process.StandardOutput.ReadToEndAsync()
                $stderr = $process.StandardError.ReadToEndAsync()
            }
            $finished = $process.WaitForExit($Seconds * 1000)
            if ($finished -and -not $InheritStreams) {
                $remaining = [Math]::Max(0, $Seconds * 1000 - [int]$watch.ElapsedMilliseconds)
                $finished = [Threading.Tasks.Task]::WaitAll(@($stdout, $stderr), $remaining)
            }
            if ($finished) {
                $global:LASTEXITCODE = $process.ExitCode
                if ($InheritStreams) { return @{ Id = $process.Id; ExitCode = $process.ExitCode } }
                if ($SeparateStreams) {
                    return @{ ExitCode = $process.ExitCode; Out = $stdout.Result; Err = $stderr.Result }
                }
                $output = $stdout.Result
                if ($IncludeError) { $output += $stderr.Result }
                $lines = [IO.StringReader]::new($output)
                while ($null -ne ($line = $lines.ReadLine())) { $line }
                $lines.Dispose()
                return
            }
            # Also when it has exited: a child that still holds one of its streams
            # is left running, and the walk of the tree finds it by its parent's id.
            try { $process.Kill($true) } catch [InvalidOperationException] {
                if (-not $process.HasExited) { throw }
            }
            if (-not $process.WaitForExit(10000)) { throw "${Case}: could not stop process $($process.Id)" }
        } finally {
            $process.Dispose()
        }
        if ($attempt -eq 1) { Write-Host "${Case}: attempt 1 timed out after ${Seconds}s; starting attempt 2" }
    }
    throw "${Case}: attempt 2 timed out after ${Seconds}s"
}

# These calls exercise the script from a PowerShell session. A child session
# keeps that behavior while giving the suite a process it can stop.
function Invoke-CaseWrapper {
    param([string] $Case, [string] $Script, [string[]] $Arguments,
        [int] $Seconds = 60, [switch] $IncludeError)

    $literals = @($Script) + $Arguments | ForEach-Object { "'" + $_.Replace("'", "''") + "'" }
    $command = '& ' + ($literals -join ' ') + '; exit $LASTEXITCODE'
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
    Invoke-CaseProcess $Case $shell @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-EncodedCommand', $encoded) `
        -Seconds $Seconds -IncludeError:$IncludeError
}

function Wait-Until([scriptblock] $Condition, [int] $Seconds = 30) {
    $end = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $end) {
        if (& $Condition) { return $true }
        Start-Sleep -Milliseconds 100
    }
    return $false
}

# Starts a wrapper around hold.ps1 (or tree.ps1) in the background.
function Start-Holder([string] $Name, [string[]] $Options = @(), [string] $Script = $holdScript, [string[]] $More = @()) {
    $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$wrapper`"") + $Options +
        @('--', "`"$shell`"", '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$Script`"", "`"$work`"", $Name) + $More
    $process = Start-Process $shell -ArgumentList $arguments -PassThru -NoNewWindow `
        -RedirectStandardError (Join-Path $work "$Name.err") -RedirectStandardOutput (Join-Path $work "$Name.out")
    $null = $process.Handle
    $started.Add($process)
    return $process
}

# The same through test-slot.sh.
function Start-BashHolder([string] $Name, [string[]] $Options = @()) {
    $arguments = @($bashWrapper) + $Options +
        @('--', $shell, '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $holdScript, $work, $Name)
    $process = Start-Process $gitBash -PassThru -NoNewWindow `
        -ArgumentList ($arguments | ForEach-Object { '"' + $_.Replace('\', '/') + '"' }) `
        -RedirectStandardError (Join-Path $work "$Name.err") -RedirectStandardOutput (Join-Path $work "$Name.out")
    $null = $process.Handle
    $started.Add($process)
    return $process
}

function Test-Running([string] $Name) { Test-Path (Join-Path $work "$Name.started") }
function Release([string] $Name) { Set-Content (Join-Path $work "$Name.release") x }
function Get-Id([string] $File) { [int](Get-Content (Join-Path $work $File)) }
function Test-Alive([int] $Id) { [bool](Get-Process -Id $Id -ErrorAction SilentlyContinue) }
# Whether a stand-in testhost of this test run is running. Found by its image,
# not by an id from a file: a run the wrapper stops may be gone before it has
# written one. An image that cannot be read counts as running.
function Test-StandIn {
    $image = '*\' + (Split-Path $work -Leaf) + '\majik-fake-host.exe'   # short or long temp path
    [bool](Get-Process 'majik-fake-host' -ErrorAction SilentlyContinue |
        Where-Object { -not $_.Path -or $_.Path -like $image })
}
# The command of a run: the process that runs hold.ps1 (tree.ps1 runs it in its
# own process). It writes its own id: the wrapper may have other children.
function Get-CommandId([string] $Name) {
    if (-not (Wait-Until { Test-Running $Name })) { throw "run '$Name' has not started its command" }
    Get-Id "$Name.command"
}
function Get-Waiting([string] $Name) {
    $path = Join-Path $work "$Name.err"
    if (Test-Path $path) { @(Get-Content $path | Where-Object { $_ -like 'test-slot: waiting*' }) } else { @() }
}

function Set-Clock([DateTime] $Instant) {
    $clockPath = $env:MAJIK_TEST_SLOT_CLOCK
    $nextClock = "$clockPath.next"
    [IO.File]::WriteAllText($nextClock, $Instant.Ticks.ToString([cultureinfo]::InvariantCulture))
    for ($attempt = 0; ; $attempt++) {
        try {
            if ([IO.File]::Exists($clockPath)) {
                [IO.File]::Replace($nextClock, $clockPath, [NullString]::Value)
            } else {
                [IO.File]::Move($nextClock, $clockPath)
            }
            break
        } catch [IO.IOException] {
            if ($attempt -ge 19) { throw }
            Start-Sleep -Milliseconds 100
        }
    }
}

# <Git>\mingw64\libexec\git-core -> <Git>\bin\bash.exe (the bash on PATH may be WSL's)
$gitBash = Join-Path ([IO.Path]::GetFullPath((Join-Path (& git --exec-path) '..\..\..'))) 'bin\bash.exe'

# What the sections of both parts use.
$given = @('-p:Foo=bar', '-v:q', '-c', 'Release', '--filter', 'A~b|C=d', 'with space', '--', '-s')
$expected = ($given | ForEach-Object { "arg<$_>" }) -join "`n"
# Prints what "dotnet" was given.
$echo = Join-Path $work 'echo'
New-Item -ItemType Directory $echo | Out-Null
Set-Content (Join-Path $echo 'dotnet.cmd') '@echo %*'
$stubDotnet = Join-Path $echo 'dotnet.cmd'
# Stands in for a holder: a slot file held open with a record of our own.
function Lock-Slot([int] $Number, [hashtable] $Record) {
    $stream = [IO.File]::Open((Join-Path $env:MAJIK_TEST_SLOT_DIR "slot-$Number.lock"), 'Create', 'Write', 'Read')
    $bytes = [Text.Encoding]::UTF8.GetBytes(($Record | ConvertTo-Json -Compress))
    $stream.Write($bytes, 0, $bytes.Length)
    $stream.Flush()
    return $stream
}

try {
if (-not $CompilerOnly -and $Part -ne '2') {   # part 1: CI leg windows-slots-1
    Write-Host 'A stalled case is stopped and retried once'
    $stallScript = Join-Path $work 'stall.ps1'
    Set-Content $stallScript @'
param([string] $Record, [int] $Stalls, [int] $Leave)
$attempt = @(Get-Content -LiteralPath $Record -ErrorAction SilentlyContinue).Count + 1
if ($attempt -le $Stalls) {
    # With -Leave this process exits and its child keeps the output open.
    $how = if ($Leave) { @{ NoNewWindow = $true } } else { @{ WindowStyle = 'Hidden' } }
    $child = Start-Process (Get-Process -Id $PID).Path -PassThru @how -ArgumentList `
        '-NoProfile -Command Start-Sleep -Seconds 90'
    Add-Content -LiteralPath $Record "$PID,$($child.Id)"
    if (-not $Leave) { Start-Sleep -Seconds 90 }
} else {
    Add-Content -LiteralPath $Record "$PID,0"
}
'@
    foreach ($standIn in @(@{ Stalls = 1; Leave = 0 }, @{ Stalls = 2; Leave = 0 }, @{ Stalls = 2; Leave = 1 })) {
        $stalls = $standIn.Stalls
        $leave = $standIn.Leave
        $caseName = "stand-in that stalls $stalls time(s)"
        if ($leave) { $caseName = 'stand-in that exits and leaves a child on its output' }
        $record = Join-Path $work "stall-$stalls-$leave.txt"
        $retryInformation = $null
        $failure = $null
        try {
            Invoke-CaseProcess $caseName $shell @('-NoProfile', '-File', $stallScript, $record, $stalls, $leave) `
                -Seconds 5 -InformationVariable retryInformation | Out-Null
        } catch {
            $failure = "$_"
        }
        $runs = @(Get-Content -LiteralPath $record -ErrorAction SilentlyContinue)
        Assert ($runs.Count -eq 2) "$caseName starts exactly twice"
        Assert ("$retryInformation" -like "*${caseName}: attempt 1 timed out after 5s; starting attempt 2*") `
            "$caseName logs the second attempt"
        if ($stalls -eq 1) {
            Assert (-not $failure -and $LASTEXITCODE -eq 0) "$caseName succeeds on retry"
        } else {
            Assert ($failure -eq "${caseName}: attempt 2 timed out after 5s") "$caseName fails by case name"
        }
        $ids = @(($runs -split ',') | Where-Object { $_ -and $_ -ne '0' } | ForEach-Object { [int]$_ })
        Assert (Wait-Until { -not ($ids | Where-Object { Test-Alive $_ }) } 5) "$caseName stops the stalled process and its child"
    }

    $env:MAJIK_TEST_SLOTS = '2'   # the cases below are written for two slots, whatever the default
    Write-Host 'Three runs, two slots'
    $a = Start-Holder 'a'
    $b = Start-Holder 'b'
    Assert (Wait-Until { (Test-Running 'a') -and (Test-Running 'b') }) 'the first two run'
    $c = Start-Holder 'c'
    Assert (Wait-Until { (Get-Waiting 'c').Count -gt 0 }) 'the third says it is waiting'
    Start-Sleep -Seconds 4
    Assert (-not (Test-Running 'c')) 'the third does not run while both slots are held'
    $lines = @(Get-Waiting 'c')
    Assert ($lines.Count -eq 1) 'one waiting line after several polls'
    Assert ($lines[0] -match "pid $($a.Id) since \d\d:\d\d:\d\d" -and $lines[0] -match "pid $($b.Id) since") `
        'the line names both holders and since when'

    Write-Host 'A killed holder frees its slot'
    & taskkill /T /F /PID $a.Id | Out-Null
    Assert (Wait-Until { Test-Running 'c' } 15) 'the third runs after one holder and its command are killed'

    Write-Host 'A killed wrapper takes its whole run with it'
    Release 'c'
    $null = $c.WaitForExit(30000)
    $t = Start-Holder 't' @() $treeScript
    Assert (Wait-Until { Test-Running 't' }) 'a run with a grandchild runs'
    $grandchild = Get-Id 't.grandchild'
    $command = Get-CommandId 't'
    $d = Start-Holder 'd'
    Assert (Wait-Until { (Get-Waiting 'd').Count -gt 0 }) 'a third waits'
    Stop-Process -Id $t.Id -Force
    Assert (Wait-Until { Test-Running 'd' } 15) 'the slot frees'
    Assert (-not (Test-Alive $command) -and -not (Test-Alive $grandchild)) 'the command and its grandchild are gone by then'

    Release 'b'
    Release 'd'
    Assert ($b.WaitForExit(30000) -and $d.WaitForExit(30000) -and $b.ExitCode -eq 0 -and $d.ExitCode -eq 0) `
        'the others finish with exit code 0'

    Write-Host 'A run that finishes, or whose command is killed'
    $ci = $env:CI
    $actions = $env:GITHUB_ACTIONS
    try {
        $env:CI = $env:GITHUB_ACTIONS = $null
        $u = Start-Holder 'u' @('-Slots', '1') $treeScript @('-Server')
    } finally {
        $env:CI = $ci
        $env:GITHUB_ACTIONS = $actions
    }
    Assert (Wait-Until { Test-Running 'u' }) 'it runs'
    $grandchild = Get-Id 'u.grandchild'
    $server = Get-Id 'u.server'
    Assert ((Get-Process -Id (Get-CommandId 'u')).PriorityClass -eq 'BelowNormal') 'a local command runs below normal priority'
    Assert ((Get-Process -Id $grandchild).PriorityClass -eq 'BelowNormal') 'a grandchild that requested normal priority runs below normal'
    Release 'u'
    Assert ($u.WaitForExit(30000) -and $u.ExitCode -eq 0) 'it finishes with exit code 0'
    Assert (-not (Test-Alive $grandchild)) 'the grandchild it left is gone'
    Assert (Test-Alive $server) 'the compiler server is left running'
    Assert ((Get-Process -Id $server).PriorityClass -eq 'BelowNormal') 'the surviving compiler server stays below normal priority'
    $v = Start-Holder 'v' @('-Slots', '1') $treeScript
    Assert (Wait-Until { Test-Running 'v' } 15) 'and does not hold the slot'
    $grandchild = Get-Id 'v.grandchild'
    Stop-Process -Id (Get-CommandId 'v') -Force
    Assert ($v.WaitForExit(30000) -and -not (Test-Alive $grandchild)) 'killed command: the grandchild is gone too'
    Stop-Process -Id $server -Force

    Write-Host 'A killed caller'
    $callerScript = Join-Path $work 'caller.ps1'
    Set-Content $callerScript 'param($Wrapper, $Tree, $Dir, $Name) & $Wrapper -- $Tree $Dir $Name'
    $caller = Start-Process $shell -PassThru -NoNewWindow -ArgumentList @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$callerScript`"",
        "`"$wrapper`"", "`"$treeScript`"", "`"$work`"", 'w')
    $started.Add($caller)
    Assert (Wait-Until { Test-Running 'w' }) 'a run called from a PowerShell session runs'
    $grandchild = Get-Id 'w.grandchild'
    Stop-Process -Id $caller.Id -Force
    Assert (Wait-Until { -not (Test-Alive $grandchild) } 15) 'killing the session ends the grandchild'

    Write-Host 'Slot count'
    $env:MAJIK_TEST_SLOTS = '1'
    $e = Start-Holder 'e'
    Assert (Wait-Until { Test-Running 'e' }) 'MAJIK_TEST_SLOTS=1: one runs'
    $f = Start-Holder 'f'
    Assert ((Wait-Until { (Get-Waiting 'f').Count -gt 0 }) -and -not (Test-Running 'f')) 'MAJIK_TEST_SLOTS=1: a second waits'
    $g = Start-Holder 'g' @('-Slots', '2')
    Assert ($g.WaitForExit(20000) -and $g.ExitCode -eq 2 -and -not (Test-Running 'g')) '-Slots 2 cannot raise a ceiling of 1'

    Write-Host 'Missing command'
    # Windows PowerShell 5.1 makes redirected native stderr an error; expected from here on.
    $ErrorActionPreference = 'Continue'
    $watch = [Diagnostics.Stopwatch]::StartNew()
    Invoke-CaseProcess 'a nonexistent command' $shell `
        @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--', 'no-such-command-4541')
    Assert ($LASTEXITCODE -eq 127 -and $watch.Elapsed.TotalSeconds -lt 20) 'fails at once with 127, without waiting for a slot'
    Release 'e'
    Assert (Wait-Until { Test-Running 'f' } 15) 'the second run takes the one slot after the first'
    Release 'f'
    Assert ($e.WaitForExit(30000) -and $f.WaitForExit(30000)) 'both accepted runs finish'
    $env:MAJIK_TEST_SLOTS = $null

    Write-Host 'Pass-through, started with -File'
    $out = Invoke-CaseProcess 'pass-through from -File' $shell `
        (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '-Slots', 1, '--', $shell, '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $emitScript) + @($given))
    $code = $LASTEXITCODE
    Assert ($code -eq 7) "exit code passes through (got $code)"
    Assert (($out -join "`n") -ceq $expected) "arguments and stdout pass through unchanged: $($out -join ' ')"
    # The raw streams, without this shell's redirection in between.
    $streams = Invoke-CaseProcess 'native stdout and stderr pass through separately' $shell `
        @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--',
            $shell, '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $emitScript, 'x') -SeparateStreams
    Assert ($streams.Out.Trim() -ceq 'arg<x>') 'stdout is the command''s alone'
    Assert ($streams.Err.Trim() -ceq 'to-stderr') 'stderr is the command''s alone'

    Write-Host 'Pass-through, called from a PowerShell session'
    $sessionScript = Join-Path $work 'pass-through.ps1'
    Set-Content $sessionScript @'
param($Shell, $EmitScript, $SlotReleased)
& $env:SLOT_TEST_WRAPPER -- $Shell -NoProfile -ExecutionPolicy Bypass -File $EmitScript -p:Foo=bar -v:q -c Release --filter 'A~b|C=d' 'with space' -- -s
$code = $LASTEXITCODE
if (-not $env:MAJIK_TEST_SLOT_HELD) { Set-Content -LiteralPath $SlotReleased x }
exit $code
'@
    $slotReleased = Join-Path $work 'session-released'
    # The wrapper distinguishes a -File invocation from a session call by its
    # process arguments. Its path must stay out of the child's command line.
    $env:SLOT_TEST_WRAPPER = $wrapper
    try {
        $out = Invoke-CaseProcess 'pass-through from a PowerShell session' $shell `
            @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $sessionScript, $shell, $emitScript, $slotReleased)
    } finally {
        $env:SLOT_TEST_WRAPPER = $null
    }
    $code = $LASTEXITCODE
    Assert ($code -eq 7) "exit code passes through (got $code)"
    Assert (($out -join "`n") -ceq $expected) "arguments and stdout pass through unchanged: $($out -join ' ')"
    Assert (Test-Path -LiteralPath $slotReleased) 'the session is left as it was'
    Assert (@(Get-ChildItem $env:MAJIK_TEST_SLOT_DIR | Where-Object Length -gt 0).Count -le 1) `
        'a released slot is left empty (only the killed holder''s record may remain)'

    Write-Host 'A .ps1 command'
    $paramScript = Join-Path $work 'param.ps1'
    Set-Content $paramScript 'param($Filter) "filter=$Filter"; exit 5'
    $out = Invoke-CaseWrapper 'PowerShell script parameter binding' $wrapper @('--', $paramScript, '-Filter', 'abc')
    Assert ($LASTEXITCODE -eq 5 -and $out -eq 'filter=abc') 'its parameters bind by name and its exit code passes through'

    Write-Host 'Wrapper inside wrapper, one slot'
    $nested = Start-Process $shell -PassThru -NoNewWindow -ArgumentList @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$wrapper`"", '-Slots', '1', '--',
        "`"$shell`"", '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$wrapper`"", '-Slots', '1', '--',
        'cmd', '/c', 'exit 3')
    $null = $nested.Handle
    $started.Add($nested)
    Assert ($nested.WaitForExit(30000) -and $nested.ExitCode -eq 3) 'the inner one uses the outer slot instead of waiting'

    Write-Host 'A leftover record whose id now belongs to someone else'
    # A process that starts a long-lived one and exits, as the parents of
    # explorer.exe do; the record is a day older than that child.
    $spawnScript = Join-Path $work 'spawn.ps1'
    Set-Content $spawnScript @'
param($Dir)
$child = Start-Process (Get-Process -Id $PID).Path -PassThru -WindowStyle Hidden -ArgumentList '-NoProfile -Command Start-Sleep 90'
Set-Content (Join-Path $Dir 'unrelated.pid') $child.Id
'@
    $parent = Invoke-CaseProcess 'spawn an unrelated process for a reused slot record' $shell `
        @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $spawnScript, $work) -InheritStreams
    $unrelated = Get-Process -Id ([int](Get-Content (Join-Path $work 'unrelated.pid')))
    $started.Add($unrelated)
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'leftover'
    [void][IO.Directory]::CreateDirectory($env:MAJIK_TEST_SLOT_DIR)
    Set-Content (Join-Path $env:MAJIK_TEST_SLOT_DIR 'slot-1.lock') (@{
        pid = $parent.Id; since = [DateTime]::UtcNow.AddDays(-1).Ticks; cwd = 'x'; command = 'x'
    } | ConvertTo-Json -Compress)
    $h = Start-Holder 'h' @('-Slots', '1')
    Assert (Wait-Until { Test-Running 'h' } 20) 'it does not keep the slot busy'
    Release 'h'
    $null = $h.WaitForExit(30000)
    Stop-Process -Id $unrelated.Id -Force

    Write-Host 'A leftover record of a wrapper without a job object'
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'no-job'
    [void][IO.Directory]::CreateDirectory($env:MAJIK_TEST_SLOT_DIR)
    $since = [DateTime]::UtcNow.Ticks
    $parent = Invoke-CaseProcess 'spawn the orphan for a slot record without a job' $shell `
        @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $spawnScript, $work) -InheritStreams
    $orphan = Get-Process -Id (Get-Id 'unrelated.pid')
    $started.Add($orphan)
    Set-Content (Join-Path $env:MAJIK_TEST_SLOT_DIR 'slot-1.lock') (@{
        pid = $parent.Id; since = $since; cwd = 'x'; command = 'x'
    } | ConvertTo-Json -Compress)
    $x = Start-Holder 'x' @('-Slots', '1')
    Assert ((Wait-Until { (Get-Waiting 'x').Count -gt 0 }) -and -not (Test-Running 'x')) 'it stays busy while that command runs'
    Stop-Process -Id $orphan.Id -Force
    Assert (Wait-Until { Test-Running 'x' } 15) 'and frees when the command ends'
    Release 'x'
    $null = $x.WaitForExit(30000)

    Write-Host 'Ctrl+C'
    # Sends a real Ctrl+C to the console of another process.
    $interruptScript = Join-Path $work 'interrupt.ps1'
    Set-Content $interruptScript @'
param([int] $Id)
Add-Type -Namespace Win32 -Name Console4541 -MemberDefinition @"
[DllImport("kernel32.dll")] public static extern bool FreeConsole();
[DllImport("kernel32.dll")] public static extern bool AttachConsole(uint id);
[DllImport("kernel32.dll")] public static extern bool SetConsoleCtrlHandler(System.IntPtr handler, bool add);
[DllImport("kernel32.dll")] public static extern bool GenerateConsoleCtrlEvent(uint ctrlEvent, uint group);
"@
[void][Win32.Console4541]::FreeConsole()
[void][Win32.Console4541]::AttachConsole($Id)
[void][Win32.Console4541]::SetConsoleCtrlHandler([IntPtr]::Zero, $true)
[void][Win32.Console4541]::GenerateConsoleCtrlEvent(0, 0)
Start-Sleep -Seconds 1
'@
    # A non-interactive shell (CI, an agent's) may have started us with Ctrl+C
    # ignored, which children inherit. Turn it back on for what we start.
    Add-Type -Namespace Win32 -Name Console5244 -MemberDefinition @'
[DllImport("kernel32.dll")] public static extern bool SetConsoleCtrlHandler(System.IntPtr handler, bool add);
'@
    [void][Win32.Console5244]::SetConsoleCtrlHandler([IntPtr]::Zero, $false)
    # Each in a console of its own, so the Ctrl+C does not reach this one.
    function Start-InConsole([string] $Name, [string] $Script = $holdScript) {
        $process = Start-Process $shell -PassThru -WindowStyle Hidden -RedirectStandardError (Join-Path $work "$Name.err") -ArgumentList @(
            '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$wrapper`"", '-Slots', '1', '--',
            "`"$shell`"", '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$Script`"", "`"$work`"", $Name)
        $null = $process.Handle
        $started.Add($process)
        return $process
    }
    function Send-CtrlC($Process) {
        $null = Invoke-CaseProcess 'send Ctrl+C to a slot fixture' $shell `
            @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $interruptScript, $Process.Id) -InheritStreams
    }
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'ctrlc'
    $i = Start-InConsole 'i' $treeScript
    Assert (Wait-Until { Test-Running 'i' } 90) 'one runs'
    $grandchild = Get-Id 'i.grandchild'
    $j = Start-InConsole 'j'
    Assert (Wait-Until { (Get-Waiting 'j').Count -gt 0 }) 'the console run reaches the slot wait before Ctrl+C'
    Send-CtrlC $j
    Assert ($j.WaitForExit(30000) -and $j.ExitCode -eq 130 -and -not (Test-Running 'j')) 'while waiting: 130, never ran'
    Send-CtrlC $i
    Assert ($i.WaitForExit(30000) -and $i.ExitCode -eq 130) 'while running: 130'
    Assert (-not (Test-Alive $grandchild)) 'the grandchild is gone'
    $records = @(Get-Content (Join-Path $work 'ctrlc-times\times.jsonl') | ConvertFrom-Json)
    Assert ($records.Count -eq 2 -and $records[0].exit -eq 130 -and $null -eq $records[0].runMs -and
        $records[1].exit -eq 130 -and $null -ne $records[1].runMs) 'both are recorded, the waiting one without a run'
    $k = Start-Holder 'k' @('-Slots', '1')
    Assert (Wait-Until { Test-Running 'k' } 20) 'the slot is free again'
    Release 'k'
    $null = $k.WaitForExit(30000)
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'slots'

    Write-Host 'A run over its time limit (#5795)'
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'limit'
    # The next run has to be up and waiting before the limit ends this one.
    $limitSeconds = [Math]::Min(50, [Math]::Max(8, 2 * $startSeconds))
    $limited = Start-Holder 'l' @('-Slots', '1', '-Timeout', "${limitSeconds}s") $treeScript
    Assert (Wait-Until { Test-Running 'l' }) 'it runs'
    $grandchild = Get-Id 'l.grandchild'
    $command = Get-CommandId 'l'
    $after = Start-Holder 'm' @('-Slots', '1', '-Timeout', '1m')
    Assert ((Wait-Until { (Get-Waiting 'm').Count -gt 0 }) -and -not (Test-Running 'm')) 'the next one waits for the slot'
    Assert ($limited.WaitForExit(($limitSeconds + 22) * 1000) -and $limited.ExitCode -eq 124) "exit code 124 (got $(if ($limited.HasExited) { $limited.ExitCode }))"
    $said = @(Get-Content (Join-Path $work 'l.err') -ErrorAction SilentlyContinue) -join "`n"
    Assert ($said -match "test-slot: time limit of $limitSeconds s exceeded" -and $said -match 'tree\.ps1') "a line names the limit and the command: $said"
    Assert (-not (Test-Alive $command) -and -not (Test-Alive $grandchild)) 'the command and its grandchild are gone'
    Assert (Wait-Until { Test-Running 'm' } 15) 'and the slot is free for the next run'
    Release 'm'
    Assert ($after.WaitForExit(30000) -and $after.ExitCode -eq 0) 'which finishes with exit code 0'

    Write-Host 'Waiting does not count against the limit'
    $first = Start-Holder 'n' @('-Slots', '1')
    Assert (Wait-Until { Test-Running 'n' }) 'one runs'
    $second = Start-Holder 'o' @('-Slots', '1', '-Timeout', '8s')
    Start-Sleep -Seconds 10
    Release 'n'
    Assert (Wait-Until { Test-Running 'o' } 15) 'a run that waited longer than its limit still starts'
    Release 'o'
    Assert ($second.WaitForExit(30000) -and $second.ExitCode -eq 0) 'and finishes with exit code 0'
    $null = $first.WaitForExit(30000)
    Assert (-not ((Get-Content (Join-Path $work 'o.err') -Raw) -match 'time limit')) 'with no word of a limit'

    Write-Host 'A bad limit'
    foreach ($bad in '0', '5x', '1441', '') {
        Invoke-CaseProcess 'a bad timeout' $shell `
            @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '-Timeout', $bad, '--', 'cmd', '/c', 'exit', 0)
        Assert ($LASTEXITCODE -eq 2) "-Timeout '$bad' fails with 2 (got $LASTEXITCODE)"
    }
    Invoke-CaseProcess 'a 24-hour timeout' $shell `
        @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '-Timeout:24h', '--', 'cmd', '/c', 'exit', 0)
    Assert ($LASTEXITCODE -eq 0) "-Timeout:24h is accepted (got $LASTEXITCODE)"
    $null = Invoke-CaseWrapper 'timeout from a PowerShell session' $wrapper `
        @('-Timeout', '8s', '--', $shell, '-NoProfile', '-Command', 'Start-Sleep 60') -IncludeError
    Assert ($LASTEXITCODE -eq 124) "called from a PowerShell session, a run over its limit exits 124 (got $LASTEXITCODE)"

    Write-Host 'A limit with nobody reading stderr'
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'undrained'
    $flood = Join-Path $work 'flood.cmd'
    Set-Content $flood '@for /L %%i in (1,1,200000) do @echo xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx 1>&2'
    $info = New-Object Diagnostics.ProcessStartInfo $shell
    $info.Arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$wrapper`" -Slots 1 -Timeout 5s -- `"$flood`""
    $info.UseShellExecute = $false
    $info.RedirectStandardError = $true   # and never read: the pipe fills up
    $deaf = [Diagnostics.Process]::Start($info)
    $null = $deaf.Handle
    $started.Add($deaf)
    Assert ($deaf.WaitForExit(60000) -and $deaf.ExitCode -eq 124) 'the run is stopped all the same, with 124'

    Write-Host 'The waiting line names a slot held longer than its limit'
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'overdue'
    [void][IO.Directory]::CreateDirectory($env:MAJIK_TEST_SLOT_DIR)
    $env:MAJIK_TEST_SLOT_CLOCK = Join-Path $work 'overdue-clock.txt'
    $now = [DateTime]::UtcNow
    Set-Clock $now
    # One from a wrapper that records no limit, two hours old; one that will pass
    # its limit while the other run waits.
    $old = Lock-Slot 1 @{ pid = 11; since = $now.AddHours(-2).Ticks; cwd = 'x'; command = 'old' }
    $soon = Lock-Slot 2 @{ pid = 22; since = $now.Ticks; cwd = 'x'; command = 'soon'; limit = 12 }
    try {
        $p = Start-Holder 'p' @('-Slots', '2')
        Assert (Wait-Until { (Get-Waiting 'p').Count -gt 0 }) 'it waits'
        $line = @(Get-Waiting 'p')[0]
        Assert ($line -match 'pid 11 [^;]*\[held 120 min, over the default 30 min limit') "the old holder is marked: $line"
        Assert ($line -notmatch 'pid 22 [^;]*\[held') 'the young one is not'
        Set-Clock ($now.AddSeconds(13))
        Assert (Wait-Until { (Get-Waiting 'p').Count -gt 1 } 30) 'a holder that becomes overdue gets a second line'
        $line = @(Get-Waiting 'p')[-1]
        Assert ($line -match 'pid 22 [^;]*\[held \d+ s, over its 12 s limit\]') "which marks it: $line"
        Start-Sleep -Seconds 3
        Assert (@(Get-Waiting 'p').Count -eq 2) 'and no third line'
    } finally {
        $old.Dispose()
        $soon.Dispose()
        $env:MAJIK_TEST_SLOT_CLOCK = $null
    }
    Assert (Wait-Until { Test-Running 'p' } 15) 'it runs once a slot frees'
    Release 'p'
    $null = $p.WaitForExit(30000)

    Write-Host 'Hang evidence for "dotnet test"'
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'blame'
    function Get-Given([string[]] $Arguments, [string[]] $Options = @()) {
        (Invoke-CaseProcess 'empty filter argument binding' $shell `
            (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper) + @($Options) + @('--', $stubDotnet) + @($Arguments))) -join "`n"
    }
    $blame = '--blame-hang --blame-hang-timeout {0}s --blame-hang-dump-type mini'
    $emptySetting = 'RunConfiguration.TreatNoTestsAsError=true'
    $got = Get-Given 'test', 'P.csproj', '--no-build'
    Assert ($got -ceq "test P.csproj --no-build $($blame -f 600) -- $emptySetting") "a third of the default limit: $got"
    $got = Get-Given @('test', 'P.csproj') @('-Timeout', '2m')
    Assert ($got -ceq "test P.csproj $($blame -f 40) -- $emptySetting") "a third of the limit given: $got"
    $got = Get-Given 'test', 'P.csproj', '--', 'A.B=1'
    Assert ($got -ceq "test P.csproj $($blame -f 600) -- A.B=1 $emptySetting") "before the run settings: $got"
    $got = Get-Given 'test', 'P.csproj', '--blame-hang-timeout', '5m'
    Assert ($got -ceq "test P.csproj --blame-hang-timeout 5m -- $emptySetting") "the caller's own hang settings win: $got"
    $got = Get-Given 'build', 'P.csproj'
    Assert ($got -ceq 'build P.csproj') "only for test: $got"
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'slots'

    Write-Host 'A VSTest run with nothing selected must fail by default'
    $emptyDir = Join-Path $work 'empty-stub'
    [void][IO.Directory]::CreateDirectory($emptyDir)
    $emptyStub = Join-Path $emptyDir 'dotnet.ps1'
    Set-Content $emptyStub @'
$all = [Environment]::GetCommandLineArgs()
$start = [array]::IndexOf($all, '-File') + 2
$given = $all[$start..($all.Count - 1)]
$given | ForEach-Object { "arg<$_>" }
if ($given -contains 'RunConfiguration.TreatNoTestsAsError=true') { exit 1 }
if ($given -contains 'FullyQualifiedName~OneMatch') {
    'Passed!  - Failed: 0, Passed: 1, Skipped: 0, Total: 1'
}
if ($given -contains 'FullyQualifiedName~Linger') {
    # A build server or a test's own child: it holds this run's output open.
    $child = New-Object Diagnostics.ProcessStartInfo (Get-Process -Id $PID).Path, '-NoProfile -Command Start-Sleep 90'
    $child.UseShellExecute = $false
    $null = [Diagnostics.Process]::Start($child)
    'Passed!  - Failed: 0, Passed: 1, Skipped: 0, Total: 1'
}
if ($given -contains 'FullyQualifiedName~FailedRun') { exit 7 }
exit 0
'@
    $emptyFilter = 'FullyQualifiedName~FamilyProofGuardTests.EveryReading_IsPlayed&DisplayName~line.triggered'
    foreach ($entry in @('test', 'vstest')) {
        $inputArgs = if ($entry -eq 'test') { @('P.csproj', '--no-build', '--filter', $emptyFilter) }
        else { @('P.dll', "--TestCaseFilter:$emptyFilter") }
        $got = Invoke-CaseProcess 'empty-test fixture' $shell `
            (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--', $emptyStub, $entry) + @($inputArgs))
        Assert ($LASTEXITCODE -eq 1 -and "$got".Contains($emptyFilter) -and $got[-2] -eq 'arg<-->' -and
            $got[-1] -eq "arg<$emptySetting>") "the $entry call sets the empty-selection default (exit ${LASTEXITCODE}): $got"
        $got = Invoke-CaseProcess 'empty-test fixture with run settings' $shell `
            (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--', $emptyStub, $entry) + @($inputArgs) + @('--', 'A.B=1', 'RunConfiguration.TreatNoTestsAsError=false', 'C.D=2'))
        Assert ($LASTEXITCODE -eq 0 -and ($got[-4..-1] -join ' ') -eq
            'arg<--> arg<A.B=1> arg<RunConfiguration.TreatNoTestsAsError=false> arg<C.D=2>') "$entry preserves explicit settings"
        $got = Invoke-CaseProcess 'empty-test fixture listing' $shell `
            @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--', $emptyStub, $entry, $inputArgs[0], '--list-tests')
        Assert ($LASTEXITCODE -eq 0 -and $got -notcontains "arg<$emptySetting>") "$entry leaves discovery alone"
    }
    $emptySolution = Join-Path $emptyDir 'Probe.sln'
    Set-Content $emptySolution 'fixture'
    foreach ($case in @(@($emptyFilter, 1), @('FullyQualifiedName~OneMatch', 0), @('FullyQualifiedName~FailedRun', 7))) {
        $got = Invoke-CaseProcess 'multi-project no-test handling' $shell `
            @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--', $emptyStub, 'test', $emptySolution, '--no-build', '-m:1', '--filter', $case[0]) -IncludeError
        Assert ($LASTEXITCODE -eq $case[1] -and $got -notcontains "arg<$emptySetting>" -and
            ($case[1] -ne 1 -or "$got".Contains("no tests ran in the solution for filter '$emptyFilter'"))) `
            "solution filter $($case[0]) exits $($case[1]): $LASTEXITCODE"
    }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $got = Invoke-CaseProcess 'a lingering solution child' $shell `
        @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '-Timeout', '60s', '--', $emptyStub, 'test', $emptySolution, '--no-build', '-m:1', '--filter', 'FullyQualifiedName~Linger') -Seconds 90
    Assert ($LASTEXITCODE -eq 0 -and $watch.Elapsed.TotalSeconds -lt 45) `
        "a solution run does not wait for what it left behind: exit $LASTEXITCODE after $([int]$watch.Elapsed.TotalSeconds) s"
    $odd = 'a b "c" d\'
    $got = Invoke-CaseProcess 'a solution logger named like a switch' $shell `
        @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--', $emptyStub, 'test', $emptySolution, '-m:1', '--filter', 'FullyQualifiedName~OneMatch', '--logger', $odd)
    Assert ($LASTEXITCODE -eq 0 -and $got -ccontains "arg<$odd>") "a solution run keeps each argument as typed: $got"
    if (Test-Path $gitBash) {
        $got = Invoke-CaseProcess 'empty-test handling through Git Bash' $gitBash `
            @($bashWrapper, '--', ($emptyStub.Replace('\', '/')), 'test', 'P.csproj', '--no-build', '--filter', "$emptyFilter")
        Assert ($LASTEXITCODE -eq 1 -and "$got".Contains($emptyFilter) -and $got[-1] -eq "arg<$emptySetting>") `
            'Git Bash passes the filter and the default through the Windows front end'
    }

    Write-Host 'Direct solution tests require one effective MSBuild node'
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'capacity-rejected'
    $solutionDir = Join-Path $work 'solutions with spaces'
    $filterDir = Join-Path $work 'solution filter directory'
    $projectDir = Join-Path $work 'single project'
    $mixedDir = Join-Path $work 'single project with filter'
    $null = New-Item -ItemType Directory $solutionDir, $filterDir, $projectDir, $mixedDir
    $solution = Join-Path $solutionDir 'classic.sln'
    $solutionXml = Join-Path $solutionDir 'modern.slnx'
    $solutionFilter = Join-Path $filterDir 'subset.slnf'
    $mixedFilter = Join-Path $mixedDir 'outside.slnf'
    $responseFile = Join-Path $work 'extra.rsp'
    Set-Content -LiteralPath $solution, $solutionXml, $solutionFilter 'fixture'
    Set-Content -LiteralPath $responseFile @('Name=Fixture', '-m:4')
    Set-Content -LiteralPath (Join-Path $projectDir 'tests.csproj') 'fixture'
    Set-Content -LiteralPath $mixedFilter, (Join-Path $mixedDir 'local.csproj') 'fixture'
    function Assert-CapacityRejected([string] $Description, [string[]] $Arguments, [string[]] $Options = @(),
        [string] $Diagnostic = 'requires -m:1') {
        $out = Invoke-CaseProcess 'slot arguments' $shell `
            (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper) + @($Options) + @('--', $stubDotnet) + @($Arguments)) -IncludeError
        $code = $LASTEXITCODE
        $rejected = $code -eq 2 -and ($out -join "`n") -match $Diagnostic
        Assert ($rejected -and -not (Test-Path $env:MAJIK_TEST_SLOT_DIR)) "$($Description): rejected before opening a slot (exit $code)"
    }

    Assert-CapacityRejected 'explicit .sln' @('test', $solution, '--no-build')
    Assert-CapacityRejected 'explicit .slnx' @('test', '--nologo', $solutionXml)
    Assert-CapacityRejected 'explicit .slnf without a sibling solution' @('test', $solutionFilter, '--no-build')
    Assert-CapacityRejected 'explicit solution filter beside a project' @('test', $mixedFilter, '--no-build')
    Assert-CapacityRejected 'named directory containing only a solution filter' @('test', $filterDir, '--no-build')
    Assert-CapacityRejected 'explicit solution directory' @('test', $solutionDir)
    Assert-CapacityRejected 'named solution' @('test', '--solution', $solutionXml)
    Assert-CapacityRejected 'unbounded short switch' @('test', $solution, '-m')
    Assert-CapacityRejected 'conflicting switches with parallelism last' @('test', $solution, '-m:1', '/maxcpucount:2')
    Assert-CapacityRejected 'conflicting switches with serialization last' @('test', $solution, '/m:3', '-m:1')
    Assert-CapacityRejected 'run settings do not serialize MSBuild' @('test', $solution, '--', '-m:1')
    Assert-CapacityRejected 'a discovery flag leaves the following solution as input' @('test', '-t', $solution)
    Assert-CapacityRejected 'unverifiable response file' @('test', "@$solution", '-m:1') -Diagnostic 'response files'
    Assert-CapacityRejected 'response file concealed as an option value' @('test', $solution, '-m:1', '--filter', "@$responseFile") -Diagnostic 'response files'

    $propertyAliases = '-p', '--p', '/p', '-property', '--property', '/property'
    Push-Location -LiteralPath $solutionDir
    try {
        Assert-CapacityRejected 'implicit solution directory' @('test', '--no-build')
        Assert-CapacityRejected 'a filter value does not name a project' @('test', '--filter', 'Fixture.csproj')
        foreach ($property in $propertyAliases) {
            Assert-CapacityRejected "$property value does not name a project" @('test', '--no-build', $property, 'SomePath=Fixture.csproj')
        }
        Assert-CapacityRejected 'a slash switch value does not name a test assembly' @('test', '/logger:Logger.dll')
        Assert-CapacityRejected 'an option value after the separator is not serialization' @('test', '--filter', '--', '-m:1')
    } finally {
        Pop-Location
    }
    Push-Location -LiteralPath $filterDir
    try {
        Assert-CapacityRejected 'implicit directory containing only a solution filter' @('test', '--no-build')
    } finally {
        Pop-Location
    }

    Write-Host 'The normal slot override cannot raise the configured ceiling'
    Assert-CapacityRejected 'default machine limit' @('test', 'P.csproj') @('-Slots', '4') 'normal slot count.*1 to 3'
    $env:MAJIK_TEST_SLOTS = '2'
    Assert-CapacityRejected 'lower configured limit' @('test', 'P.csproj') @('-Slots:3') 'normal slot count.*1 to 2'
    $env:MAJIK_TEST_SLOTS = '4'
    Assert-CapacityRejected 'environment cannot raise the machine limit' @('test', 'P.csproj') @() 'MAJIK_TEST_SLOTS.*1 to 3'
    $env:MAJIK_TEST_SLOTS = '2'

    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'capacity-accepted'
    # The solution checks from here on simulate a run with at least one result.
    Set-Content $stubDotnet '@echo %*', '@if "%1"=="test" echo Passed!  - Failed: 0, Passed: 1, Skipped: 0, Total: 1'
    function Assert-CapacityAccepted([string] $Description, [string[]] $Arguments, [string[]] $Options = @()) {
        $out = Get-Given -Arguments $Arguments -Options $Options
        $code = $LASTEXITCODE
        Assert ($code -eq 0 -and $out -like 'test*') "$($Description): child ran (exit $code)"
    }

    Assert-CapacityAccepted 'short switch serialization' @('test', $solution, '-m:1')
    Assert-CapacityAccepted 'numeric serialization' @('test', $solution, '-m:01')
    Assert-CapacityAccepted 'long MSBuild switch serialization' @('test', $solutionXml, '/MaxCPUCount:1')
    Assert-CapacityAccepted 'serialized solution filter' @('test', $solutionFilter, '-m:1')
    Assert-CapacityAccepted 'serialized solution filter directory' @('test', $filterDir, '-m:1')
    Assert-CapacityAccepted 'directory with a solution' @('test', $solutionDir, '--maxcpucount:1')
    Assert-CapacityAccepted 'one explicit project and a filter value' @('test', 'P.csproj', '--filter', 'example.sln')
    foreach ($property in $propertyAliases) {
        Assert-CapacityAccepted "one explicit project with a solution name in $property" @('test', 'P.csproj', $property, 'SomePath=Fixture.sln')
    }
    Assert-CapacityAccepted 'one named test directory' @('test', $projectDir, '--no-build')
    Assert-CapacityAccepted 'one project selected from a named directory with a filter' @('test', $mixedDir, '--no-build')
    Assert-CapacityAccepted 'one DLL' @('test', 'P.dll')
    Assert-CapacityAccepted 'a lower per-call normal limit' @('test', 'P.csproj') @('-Slots', '1')
    Assert-CapacityAccepted 'matching aliases and separate run settings' @('test', $solution, '-m:1', '/maxcpucount:1', '--', '-m:8')
    Push-Location -LiteralPath $solutionDir
    try {
        Assert-CapacityAccepted 'implicit directory with serialization' @('test', '--filter', 'Fixture.csproj', '-m:1')
    } finally {
        Pop-Location
    }
    Push-Location -LiteralPath $projectDir
    try {
        Assert-CapacityAccepted 'implicit single-project directory' @('test', '--no-build')
    } finally {
        Pop-Location
    }
    Push-Location -LiteralPath $mixedDir
    try {
        Assert-CapacityAccepted 'implicit single project beside a solution filter' @('test', '--no-build')
        Assert-CapacityAccepted 'current directory selects the project beside its filter' @('test', '.', '--no-build')
    } finally {
        Pop-Location
    }
    $null = Invoke-CaseProcess 'a light slot ceiling' $shell `
        @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--light', '-Slots', 4, '--', 'cmd', '/c', 'exit', 0) -IncludeError
    Assert ($LASTEXITCODE -eq 0) 'a light override remains independent of the normal ceiling of 2'
    $env:MAJIK_TEST_SLOTS = $null
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'slots'

    Write-Host 'A normal call inside a light run takes a normal slot'
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'nest'
    $loopScript = Join-Path $work 'loop.ps1'
    # A mutation loop: each mutant's command goes through the wrapper.
    # The wrapper's path goes in the environment: as an argument it would be taken
    # for this process's own start of the wrapper.
    Set-Content $loopScript @'
param($Hold, $Dir)
$Wrapper = $env:SLOT_TEST_WRAPPER
"held=[$env:MAJIK_TEST_SLOT_HELD]" | Set-Content (Join-Path $Dir 'loop.env')
& $Wrapper -Slots 1 -- $Hold $Dir mutant1
Set-Content (Join-Path $Dir 'between.started') x
while (-not (Test-Path (Join-Path $Dir 'between.release'))) { Start-Sleep -Milliseconds 100 }
& $Wrapper -Slots 1 -- $Hold $Dir mutant2
'@
    $first = Start-Holder 'q' @('-Slots', '1')
    Assert (Wait-Until { Test-Running 'q' }) 'the one normal slot is taken'
    $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$wrapper`"", '--light', '-Slots', '1', '--',
        "`"$loopScript`"", "`"$holdScript`"", "`"$work`"")
    $env:SLOT_TEST_WRAPPER = $wrapper
    $loop = Start-Process $shell -ArgumentList $arguments -PassThru -NoNewWindow `
        -RedirectStandardError (Join-Path $work 'loop.err') -RedirectStandardOutput (Join-Path $work 'loop.out')
    $null = $loop.Handle
    $started.Add($loop)
    Assert (Wait-Until { (Get-Waiting 'loop').Count -gt 0 }) 'the first mutant waits for it'
    Assert (-not (Test-Running 'mutant1')) 'and does not run in the light slot'
    Assert ((Get-Content (Join-Path $work 'loop.env')) -ceq 'held=[]') `
        'a light run does not claim to hold a normal slot (an older wrapper inside it takes one too)'
    Release 'q'
    Assert (Wait-Until { Test-Running 'mutant1' } 15) 'it runs once the slot is free'
    Release 'mutant1'
    Assert (Wait-Until { Test-Running 'between' } 15) 'the loop goes on'
    $other = Start-Holder 'r' @('-Slots', '1')
    Assert (Wait-Until { Test-Running 'r' } 20) 'between mutants the loop holds no normal slot'
    Release 'between'
    Assert ((Wait-Until { (Get-Waiting 'loop').Count -gt 1 }) -and -not (Test-Running 'mutant2')) 'the next mutant waits its turn'
    Release 'r'
    Assert (Wait-Until { Test-Running 'mutant2' } 15) 'and runs'
    Release 'mutant2'
    Assert ($loop.WaitForExit(30000) -and $loop.ExitCode -eq 0) 'the loop ends with exit code 0'
    $env:SLOT_TEST_WRAPPER = $null
    foreach ($process in $first, $other) { $null = $process.WaitForExit(30000) }
    foreach ($case in @(@('a light call inside a normal run', @(), '--light', 'slot-1.lock'),
            @('a light call inside a light run', @('--light'), '--light', 'light-1.lock'))) {
        $env:MAJIK_TEST_SLOT_DIR = Join-Path $work "in-$($case[3])"
        $outer = @($case[1])
        $null = Invoke-CaseProcess 'nested light slot' $shell `
            (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper) + @($outer) + @('-Slots', 1, '-Timeout', '20s', '--', $shell, '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, $case[2], '-Slots', 1, '--', 'cmd', '/c', 'exit', 3))
        $code = $LASTEXITCODE
        $files = @(Get-ChildItem $env:MAJIK_TEST_SLOT_DIR).Name -join ' '
        Assert ($code -eq 3 -and $files -ceq $case[3]) "$($case[0]) uses that slot: exit $code, $files"
    }

    Write-Host 'A whole large suite needs a filter or a reason'
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'full-refused'
    $large = Join-Path $work 'large checkout'
    $small = Join-Path $work 'small checkout'
    $coreDir = Join-Path $large 'Majik.Core.Tests'
    $apiDir = Join-Path $large 'Majik.Core.Api.Tests'
    $botDir = Join-Path $large 'Majik.Bot.Tests'
    $null = New-Item -ItemType Directory $large, $small, $coreDir, $apiDir, $botDir
    $core = Join-Path $coreDir 'Majik.Core.Tests.csproj'
    $api = Join-Path $apiDir 'Majik.Core.Api.Tests.csproj'
    $bot = Join-Path $botDir 'Majik.Bot.Tests.csproj'
    Set-Content -LiteralPath $core, $api, $bot 'fixture'
    Set-Content -LiteralPath (Join-Path $large 'Majik.sln') 'Project("x") = "Majik.Core.Tests", "Majik.Core.Tests\Majik.Core.Tests.csproj", "y"'
    Set-Content -LiteralPath (Join-Path $large 'api.slnf') '{"solution":{"projects":["Majik.Core.Api.Tests\\Majik.Core.Api.Tests.csproj"]}}'
    Set-Content -LiteralPath (Join-Path $small 'Small.slnx') '<Solution><Project Path="Majik.Bot.Tests/Majik.Bot.Tests.csproj" /></Solution>'
    # A filter too long for a command line goes in run settings (card-guards).
    $narrowed = Join-Path $work 'narrowed (1).runsettings'
    $wide = Join-Path $work 'wide.runsettings'
    $blank = Join-Path $work 'blank.runsettings'
    Set-Content -LiteralPath $narrowed '<RunSettings><RunConfiguration><TestCaseFilter>FullyQualifiedName~A</TestCaseFilter></RunConfiguration></RunSettings>'
    Set-Content -LiteralPath $wide '<RunSettings><RunConfiguration><MaxCpuCount>1</MaxCpuCount></RunConfiguration></RunSettings>'
    Set-Content -LiteralPath $blank '<RunSettings><RunConfiguration><TestCaseFilter> </TestCaseFilter></RunConfiguration></RunSettings>'

    function Invoke-InDirectory([string] $Directory, [string[]] $Arguments, [string[]] $Options = @()) {
        Push-Location -LiteralPath $Directory
        try {
            $out = Invoke-CaseProcess 'suite selection and full-run reason' $shell `
                (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper) + @($Options) + @('--', $stubDotnet) + @($Arguments)) -IncludeError
            return @{ Code = $LASTEXITCODE; Said = ($out -join "`n") }
        } finally { Pop-Location }
    }
    foreach ($case in @(
            @('a project file', $work, @('test', $core), 'Majik\.Core\.Tests'),
            @('the Api project file', $work, @('test', $api, '--no-build', '-c', 'Release'), 'Majik\.Core\.Api\.Tests'),
            @('a directory', $large, @('test', 'Majik.Core.Tests'), 'Majik\.Core\.Tests'),
            @('a directory with a slash', $large, @('test', 'Majik.Core.Api.Tests/'), 'Majik\.Core\.Api\.Tests'),
            @('--project', $work, @('test', '--project', $coreDir), 'Majik\.Core\.Tests'),
            @('--project=', $work, @('test', "--project=$core"), 'Majik\.Core\.Tests'),
            @('a test assembly', $work, @('test', 'bin/Debug/Majik.Core.Tests.dll'), 'Majik\.Core\.Tests'),
            @('the implicit project', $coreDir, @('test', '--no-build'), 'Majik\.Core\.Tests'),
            @('a solution', $large, @('test', 'Majik.sln', '-m:1'), 'Majik\.Core\.Tests'),
            @('a solution filter', $large, @('test', 'api.slnf', '-m:1'), 'Majik\.Core\.Api\.Tests'),
            @('the implicit solution', $large, @('test', '-m:1'), 'Majik\.Core\.Tests'),
            @('a solution directory', $work, @('test', $large, '-m:1'), 'Majik\.Core\.Tests'),
            @('an empty filter', $work, @('test', $core, '--filter='), 'Majik\.Core\.Tests'),
            @('a filter only in the run settings', $work, @('test', $core, '--', '--filter', 'A'), 'Majik\.Core\.Tests'),
            @('a logger named like a switch', $work, @('test', $core, '--logger', '--list-tests'), 'Majik\.Core\.Tests'),
            @('run settings with no filter', $work, @('test', $core, '--settings', $wide), 'Majik\.Core\.Tests'),
            @('run settings with a blank filter', $work, @('test', $core, '-s', $blank), 'Majik\.Core\.Tests'),
            @('run settings that are not there', $work, @('test', $core, '--settings', 'no-such.runsettings'), 'Majik\.Core\.Tests'))) {
        $run = Invoke-InDirectory $case[1] $case[2]
        Assert ($run.Code -eq 2 -and $run.Said -match $case[3] -and $run.Said -match '--filter' -and $run.Said -match '--full') `
            "$($case[0]) without a filter is refused: exit $($run.Code), $($run.Said)"
    }
    foreach ($options in @(@('--full'), @('--full', ''), @('--full', '  '), @('-Full:'))) {
        $run = Invoke-InDirectory $work @('test', $core) $options
        Assert ($run.Code -eq 2 -and $run.Said -match 'reason') "'$($options -join ' ')' gives no reason: exit $($run.Code), $($run.Said)"
    }
    Assert (-not (Test-Path $env:MAJIK_TEST_SLOT_DIR)) 'no slot is joined for any of them'

    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'full-allowed'
    foreach ($case in @(
            @('a filter', $work, @('test', $core, '--filter', 'FullyQualifiedName~A')),
            @('--filter=', $work, @('test', $api, '--filter=Category=Guard')),
            @('--filter:', $work, @('test', $api, '--filter:Category=Guard')),
            @('a filtered solution', $large, @('test', '-m:1', '--filter', 'A')),
            @('a filter in run settings', $work, @('test', $core, '--settings', $narrowed)),
            @('-s with a filter', $work, @('test', $api, '-s', $narrowed)),
            @('--settings= with a filter', $work, @('test', $core, "--settings=$narrowed")),
            @('listing', $work, @('test', $core, '--list-tests')),
            @('listing with -t', $work, @('test', $core, '-t')),
            @('help', $work, @('test', $core, '--help')),
            @('a small project', $work, @('test', $bot)),
            @('the implicit small project', $botDir, @('test')),
            @('a small solution', $small, @('test', '-m:1')),
            @('a build', $work, @('build', $core)))) {
        $run = Invoke-InDirectory $case[1] $case[2]
        Assert ($run.Code -eq 0 -and $run.Said -notmatch 'test-slot:') "$($case[0]) runs as before: exit $($run.Code), $($run.Said)"
    }
    foreach ($options in @(@('--full', 'CI leg fails only there'), @('-Full:CI leg fails only there'), @('-Full', 'CI leg fails only there'))) {
        $run = Invoke-InDirectory $work @('test', $core) $options
        Assert ($run.Code -eq 0 -and $run.Said -match 'test-slot: full run of Majik\.Core\.Tests, reason: CI leg fails only there' -and
            $run.Said -match '(?m)^test .*Majik\.Core\.Tests\.csproj') "$($options[0]) with a reason runs and says it: exit $($run.Code), $($run.Said)"
    }
    Push-Location -LiteralPath $coreDir
    try { $out = Invoke-CaseWrapper 'full run from a PowerShell session' $wrapper @('--full', 'from a session', '--', $stubDotnet, 'test') -IncludeError; $code = $LASTEXITCODE } finally { Pop-Location }
    Assert ($code -eq 0) "and --full works from a PowerShell session: exit $code, $out"
    $out = Invoke-CaseWrapper 'missing reason from a PowerShell session' $wrapper @('--full', '--', $stubDotnet, 'test', $core) -IncludeError
    Assert ($LASTEXITCODE -eq 2 -and "$out" -match 'needs a reason') "a session that gives no reason is refused: exit $LASTEXITCODE, $out"
    $session = "& '$wrapper' --full r -- '$stubDotnet' test '$core' *> `$null; exit `$LASTEXITCODE"
    Invoke-CaseProcess 'Windows PowerShell runs a full run with its output redirected' 'powershell' `
        @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command', $session)
    Assert ($LASTEXITCODE -eq 0) "Windows PowerShell runs a full run with its output redirected: exit $LASTEXITCODE"

    Write-Host 'Known filtered cases across checkouts'
    $countsDir = Join-Path $work 'count-log'
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'count-slots'
    $countStub = Join-Path (New-Item -ItemType Directory (Join-Path $work 'count-stub')).FullName 'dotnet.ps1'
    $another = Join-Path (New-Item -ItemType Directory (Join-Path $work 'another build')).FullName 'Majik.Core.Tests.csproj'
    Set-Content -LiteralPath $another 'another checkout'
    Set-Content -LiteralPath $countStub @'
$filter = $args[[array]::IndexOf($args, '--filter') + 1]
if ($env:SLOT_COUNT_BARRIER) {
    Set-Content (Join-Path $env:SLOT_COUNT_BARRIER "$PID.ready") x
    $end = (Get-Date).AddSeconds(30)
    while (@(Get-ChildItem $env:SLOT_COUNT_BARRIER -Filter '*.ready').Count -lt 2) {
        if ((Get-Date) -ge $end) { exit 93 }
        Start-Sleep -Milliseconds 100
    }
}
$method = $filter -replace '^FullyQualifiedName=Majik\.Core\.Tests\.Fixture\.', ''
if ($filter -eq 'Category=Guard') { $method = 'guardProbe' }
if ($filter -like 'wide&DisplayName*') { $method = 'wide' }
$total = @{ wide = 2001; edge = 2000; narrow = 5; raceOne = 2002; raceTwo = 2003
    failed = 2004; aborted = 2005; guardProbe = 2006 }[$method]
$logger = $args -like 'trx;LogFileName=*'
if ($logger -and $total) {
    if ($env:SLOT_COUNT_ROWS) { $total = [int]$env:SLOT_COUNT_ROWS }
    $report = $logger[0].Substring('trx;LogFileName='.Length)
    $outcome = if ($method -in 'failed', 'aborted') { 'Failed' } else { 'Completed' }
    $status = if ($method -eq 'failed') { 'Failed' } else { 'Passed' }
    $said = @{ failed = '[xUnit.net 00:00:00.45]     Majik.Core.Tests.Fixture.failed(card: "A [FAIL]") [FAIL]'
        aborted = 'The active test run was aborted. Reason: Test host process crashed' }[$method]
    $runInfo = if ($said) { "<RunInfos><RunInfo outcome=`"Error`"><Text>$said</Text></RunInfo></RunInfos>" } else { '' }
    $results = ('<UnitTestResult testId="one" outcome="' + $status + '" />') * $total
    [IO.File]::WriteAllText($report, @"
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Results>$results</Results>
  <TestDefinitions><UnitTest id="one"><TestMethod className="Majik.Core.Tests.Fixture, Majik.Core.Tests" name="$method" /></UnitTest></TestDefinitions>
  <ResultSummary outcome="$outcome"><Counters total="$total" />$runInfo</ResultSummary>
</TestRun>
"@)
}
"ran $filter"
if ($method -in 'failed', 'aborted') { exit 1 }
exit 0
'@
    function Invoke-CountFixture([string] $Filter, [string[]] $Options = @(), [string] $Project = $core, [string[]] $Extra = @()) {
        $out = Invoke-CaseProcess "known filtered cases: $Filter" $shell `
            (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper) + @($Options) + @('--', $countStub, 'test', $Project, '--no-build') + @($Extra) + @('--filter', $Filter)) -IncludeError
        @{ Code = $LASTEXITCODE; Said = $out -join "`n" }
    }
    $ci = $env:CI
    $actions = $env:GITHUB_ACTIONS
    $oldMax = $env:MAJIK_TEST_SLOT_MAX_FILTERED
    try {
        $env:CI = $env:GITHUB_ACTIONS = $env:MAJIK_TEST_SLOT_MAX_FILTERED = $null
        $env:MAJIK_TEST_SLOT_LOG_DIR = $countsDir
        $countsLog = Join-Path $countsDir 'times.jsonl'
        $table = Join-Path $countsDir 'method-counts/Majik.Core.Tests.tsv'
        $run = Invoke-CountFixture wide @('--full', 'teach a wide filter')
        $entry = Get-Content -LiteralPath $countsLog -Tail 1 | ConvertFrom-Json
        Assert ($run.Code -eq 0 -and $run.Said -eq 'ran wide' -and $entry.count -eq 2001) 'a reason teaches the real count into an empty table'

        $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'count-refused'
        $run = Invoke-CountFixture 'fullyqualifiedname=majik.core.tests.fixture.WIDE' -Project $another
        $entry = Get-Content -LiteralPath $countsLog -Tail 1 | ConvertFrom-Json
        Assert ($run.Code -eq 2 -and $run.Said -match 'selects 2001 known tests \(limit 2000\)' -and $run.Said -match 'class' -and
            $run.Said -match 'focus-build\.sh' -and $run.Said -match 'covering-tests\.sh' -and $run.Said -match '--full' -and
            $run.Said -notmatch 'ran ' -and -not (Test-Path -LiteralPath $env:MAJIK_TEST_SLOT_DIR)) 'a new build and equivalent spelling reuse the count without joining a slot'
        Assert ($entry.status -eq 'refused' -and $entry.count -eq 2001 -and $entry.exit -eq 2 -and
            $entry.filter -and $null -eq $entry.runMs) 'the timing record identifies the refusal and count'

        foreach ($case in @(
                @('wide&DisplayName~x', 0), @('wide|DisplayName~x', 2),
                @('wide&DisplayName!=x', 0), @('wide|DisplayName!~x', 2),
                @('wide&DisplayName~x|wide', 2), @('wide&(DisplayName~x|narrow)', 0),
                @('narrow|wide&Category=Guard', 0), @('FullyQualifiedName!~Other&FullyQualifiedName!=Excluded', 2),
                @('wide|DisplayName~a\|b\(c\)\!\=d', 2), @('wide|DisplayName~bad\q', 0),
                @('(wide', 0), @('FullyQualifiedName~wi\|de', 0), @('wide|FullyQualifiedName=x%26narrow', 0))) {
            $run = Invoke-CountFixture $case[0]
            Assert ($run.Code -eq $case[1]) "conservative filter $($case[0]): exit $($run.Code)"
        }

        foreach ($reason in 'investigating a performance problem', 'full-check.sh selected Api guards',
                'covering-tests.sh selected covering tests', 'card-guards.sh selected checks',
                'release-cohort.sh selected writers and guards', 'focus-build.sh selected test classes',
                'test-slot.sh --guards selection') {
            $run = Invoke-CountFixture wide @('--full', $reason)
            Assert ($run.Code -eq 0 -and $run.Said -eq 'ran wide') "wide run with the reason '$reason' passes"
        }
        $env:CI = 'true'
        $run = Invoke-CountFixture wide
        Assert ($run.Code -eq 0 -and $run.Said -eq 'ran wide') 'a known wide filter runs in CI'
        $env:CI = $null

        foreach ($filter in 'edge', 'narrow') {
            $null = Invoke-CountFixture $filter
            $run = Invoke-CountFixture $filter
            Assert ($run.Code -eq 0 -and $run.Said -eq "ran $filter") "a cached filter at or below the limit runs: $filter"
        }
        $env:MAJIK_TEST_SLOT_MAX_FILTERED = '1999'
        $run = Invoke-CountFixture edge
        Assert ($run.Code -eq 2 -and $run.Said -match 'limit 1999') 'the environment setting changes the limit'
        $env:MAJIK_TEST_SLOT_MAX_FILTERED = $null

        Assert ((Invoke-CountFixture 'edge|narrow').Code -eq 2) 'the union sums known cases across methods'
        Assert ((Invoke-CountFixture 'edge|edge').Code -eq 0) 'a repeated clause counts a method only once'
        $run = Invoke-CountFixture wide -Extra '-m:1', '-tl:off', '-nologo', '--blame-crash', '--blame-hang-timeout', '5m'
        Assert ($run.Code -eq 2) "options that select no other cases do not avoid the check: exit $($run.Code)"
        # A native dotnet whose child stays on its output, as a build server does: the report must not
        # make the wrapper wait for it.
        $lingering = Join-Path (New-Item -ItemType Directory (Join-Path $work 'count-lingering')).FullName 'dotnet.cmd'
        Set-Content -LiteralPath $lingering "@echo off`r`necho ran`r`nstart /b ping -n 90 127.0.0.1"
        $clock = [Diagnostics.Stopwatch]::StartNew()
        $out = Invoke-CaseProcess 'a lingering filtered-test child' $shell `
            @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--', $lingering, 'test', $core, '--no-build', '--filter', 'narrow') -IncludeError
        Assert ($LASTEXITCODE -eq 0 -and "$out" -match '\bran\b' -and $clock.Elapsed.TotalSeconds -lt 45) "a counted run does not wait for a process left on its output: $([int]$clock.Elapsed.TotalSeconds) s"
        $env:SLOT_COUNT_ROWS = '5'
        $null = Invoke-CountFixture edge @('--full', 'observe the rebuilt method')
        $env:MAJIK_TEST_SLOT_MAX_FILTERED = '4'
        $run = Invoke-CountFixture edge
        Assert ($run.Code -eq 2 -and $run.Said -match 'selects 5 known tests') 'a newer complete count replaces an older count'
        $env:MAJIK_TEST_SLOT_MAX_FILTERED = $null
        $env:SLOT_COUNT_ROWS = '1'
        Assert ((Invoke-CountFixture 'wide&DisplayName~x').Code -eq 0) 'a display-name filtered run can execute'
        Assert ((Invoke-CountFixture wide).Code -eq 2) 'a display-name filtered run did not lower the count'

        $env:MAJIK_GUARD_CARDS = 'selection fixture'
        $env:SLOT_COUNT_ROWS = '1'
        Assert ((Invoke-CountFixture wide).Code -eq 0) 'a per-card run skips the whole-method count'
        $env:MAJIK_GUARD_CARDS = $env:SLOT_COUNT_ROWS = $null
        Assert ((Invoke-CountFixture wide).Code -eq 2) 'the narrowed run did not lower the method count'
        Assert ((Invoke-CountFixture failed).Code -eq 1 -and (Invoke-CountFixture failed).Code -eq 2) 'completed failed tests teach'
        Assert ((Invoke-CountFixture aborted).Code -eq 1 -and (Invoke-CountFixture aborted).Code -eq 1) 'an aborted report teaches nothing'
        $heldTable = [IO.File]::Open($table, 'Open', 'ReadWrite', 'None')
        try { Assert ((Invoke-CountFixture wide).Code -eq 0) 'an unreadable locked table admits the run' }
        finally { $heldTable.Dispose() }
        $rows = Get-Content -LiteralPath $table -Raw
        $stale = [regex]::Replace($rows, '(?m)(\.wide\t2001\t)\d+', { param($m) $m.Groups[1].Value + [DateTime]::UtcNow.AddDays(-15).Ticks })
        [IO.File]::WriteAllText($table, $stale)
        Assert ((Invoke-CountFixture wide).Code -eq 0) 'a fifteen-day-old method is forgotten and relearned'
        [IO.File]::WriteAllText($table, "majik-test-method-counts-v1`nMajik.Core.Tests.Fixture.wide`t2001`t$([DateTime]::UtcNow.Ticks)`n")
        $run = Invoke-CountFixture wide
        Assert ($run.Code -eq 0 -and $run.Said -eq 'ran wide') 'a corrupt record runs and is replaced'
        Assert ((Invoke-CountFixture wide).Code -eq 2) 'the replaced record can refuse again'
        $env:SLOT_COUNT_BARRIER = (New-Item -ItemType Directory (Join-Path $work 'count-race')).FullName
        $runs = @('raceOne', 'raceTwo' | ForEach-Object {
            $process = Start-Process $shell -PassThru -NoNewWindow -ArgumentList @(
                '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$wrapper`"", '--', "`"$countStub`"",
                'test', "`"$core`"", '--no-build', '--filter', $_) `
                -RedirectStandardOutput (Join-Path $work "count-race-$_.out") -RedirectStandardError (Join-Path $work "count-race-$_.err")
            $null = $process.Handle
            $started.Add($process)
            $process
        })
        foreach ($process in $runs) { Assert ($process.WaitForExit(60000) -and $process.ExitCode -eq 0) 'a concurrent cold run finishes' }
        $env:SLOT_COUNT_BARRIER = $null
        $entries = @(Get-Content -LiteralPath $countsLog | ConvertFrom-Json | Where-Object { $_.count -in 2002,2003 })
        Assert ($entries.Count -eq 2 -and $null -ne $entries[0].runMs -and
            $null -ne $entries[1].runMs) 'both processes append complete count records to the log'
        Assert ((Invoke-CountFixture raceOne).Code -eq 2 -and (Invoke-CountFixture raceTwo).Code -eq 2) 'both concurrent updates remain in the suite table'

        $guardScript = Join-Path (New-Item -ItemType Directory (Join-Path $work 'guard-count')).FullName 'test-slot.sh'
        [IO.File]::WriteAllText($guardScript, @'
shift
"$@" --full "test-slot.sh --guards selection" -- "$SLOT_GUARD_STUB" test "$SLOT_GUARD_PROJECT" --no-build --filter Category=Guard
'@)
        $env:SLOT_GUARD_STUB = $countStub.Replace('\', '/')
        $env:SLOT_GUARD_PROJECT = $core.Replace('\', '/')
        $run = Invoke-CaseProcess 'a guard sweep inside a slot' $shell `
            @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--', $gitBash, $guardScript, '--guards-held', $shell, '-NoProfile', '-File', $wrapper) -IncludeError
        Assert ($LASTEXITCODE -eq 0 -and "$run" -eq 'ran Category=Guard') 'a named local guard runs in the held slot'
        Assert ((Invoke-CountFixture guardProbe).Code -eq 2) 'the guard slot owner teaches the count after releasing the slot'
    } finally {
        $env:CI = $ci
        $env:GITHUB_ACTIONS = $actions
        $env:MAJIK_TEST_SLOT_MAX_FILTERED = $oldMax
        $env:MAJIK_TEST_SLOT_LOG_DIR = $env:SLOT_COUNT_BARRIER = $env:SLOT_GUARD_STUB = $env:SLOT_GUARD_PROJECT = $null
    }
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'slots'
}   # end of part 1

if (-not $CompilerOnly -and $Part -ne '1') {   # part 2: CI leg windows-slots-2
    # Part 1 leaves this set ("Missing command"); these sections run under it.
    $ErrorActionPreference = 'Continue'

    Write-Host 'Light runs are a class of their own (#6286)'
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'classes'
    $light = 1..4 | ForEach-Object { Start-Holder "l$_" @('--light') }
    Assert (Wait-Until { @(1..4 | Where-Object { Test-Running "l$_" }).Count -eq 4 }) 'four light runs run by default'
    $fifth = Start-Holder 'l5' @('-Light')
    Assert (Wait-Until { (Get-Waiting 'l5').Count -gt 0 }) 'a fifth waits (-Light is the same option)'
    $line = @(Get-Waiting 'l5')[0]
    Assert ($line -match 'waiting for a light slot \(4 of 4 busy\)') "and says which class: $line"
    $normal = 1..3 | ForEach-Object { Start-Holder "s$_" }
    Assert (Wait-Until { @(1..3 | Where-Object { Test-Running "s$_" }).Count -eq 3 }) `
        'with every light slot taken, three normal runs still start'
    $more = Start-Holder 's4'
    Assert ((Wait-Until { (Get-Waiting 's4').Count -gt 0 }) -and -not (Test-Running 's4')) 'and the normal limit is still 3'
    $line = @(Get-Waiting 's4')[0]
    Assert ($line -match 'waiting for a slot \(3 of 3 busy\)') "it says so: $line"
    Assert (-not (Test-Running 'l5')) 'a free normal slot is not given to a light run, nor a light one to it'
    & taskkill /T /F /PID $light[0].Id | Out-Null
    Assert (Wait-Until { Test-Running 'l5' } 15) 'a killed light holder frees its slot'
    Assert (-not (Test-Running 's4')) 'which the normal run does not get'
    1..5 | ForEach-Object { Release "l$_" }
    1..4 | ForEach-Object { Release "s$_" }
    foreach ($process in @($light) + $fifth + @($normal) + $more) { $null = $process.WaitForExit(30000) }

    Write-Host 'Both wrappers share both classes'
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'both'
    foreach ($class in @(@(), @('--light'))) {
        $of = if ($class) { 'light' } else { 'normal' }
        $options = $class + @('-Slots', '1')
        $sh = Start-BashHolder "${of}1" $options
        Assert (Wait-Until { Test-Running "${of}1" }) "${of}: a run of test-slot.sh runs"
        $ps = Start-Holder "${of}2" $options
        Assert ((Wait-Until { (Get-Waiting "${of}2").Count -gt 0 }) -and -not (Test-Running "${of}2")) "${of}: test-slot.ps1 waits for it"
        Release "${of}1"
        Assert (Wait-Until { Test-Running "${of}2" } 15) "${of}: and runs after it"
        $sh2 = Start-BashHolder "${of}3" $options
        Assert ((Wait-Until { (Get-Waiting "${of}3").Count -gt 0 }) -and -not (Test-Running "${of}3")) "${of}: test-slot.sh waits for test-slot.ps1"
        Release "${of}2"
        Assert (Wait-Until { Test-Running "${of}3" } 15) "${of}: and runs after it"
        Release "${of}3"
        foreach ($process in $sh, $ps, $sh2) { $null = $process.WaitForExit(30000) }
    }

    Write-Host '--light is refused for a test run'
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'refused'
    foreach ($refused in @(
            @('dotnet', 'test', 'P'), @('dotnet.exe', 'vstest', 'P.dll'), @('dotnet', '-d', 'test'),
            @($stubDotnet, 'test'), @('dotnet', 'x/vstest.console.dll'), @('dotnet', 'build', 'P', '-t:Test'),
            @('dotnet', 'msbuild', '/t:Build;VSTest'), @('vstest.console.exe', 'P.dll'), @('testhost', 'P.dll'),
            @('bash', '-c', 'cd x && dotnet test P'), @('cmd', '/c', 'dotnet', 'test'), @('env', 'dotnet', 'vstest'),
            @('pwsh', '-Command', 'dotnet test'))) {
        $said = Invoke-CaseProcess 'light refuses a testhost command' $shell `
            (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--light', '--') + @($refused)) -IncludeError
        Assert ($LASTEXITCODE -eq 2 -and "$said" -match 'start no testhost') "$($refused -join ' '): exit $LASTEXITCODE"
    }
    Assert (-not (Test-Path $env:MAJIK_TEST_SLOT_DIR)) 'no slot is taken for any of them'
    foreach ($allowed in @(@('build', 'P'), @('run', '--project', 'scripts/codemod', '--', '--self-test'), @('tool', 'test-report'))) {
        $got = Invoke-CaseProcess 'light accepts a command that starts no testhost' $shell `
            (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--light', '--', $stubDotnet) + @($allowed))
        Assert ($LASTEXITCODE -eq 0 -and $got -ceq ($allowed -join ' ')) "dotnet $($allowed -join ' ') is allowed, with no hang options: $got"
    }
    $null = Invoke-CaseWrapper 'light runs from a PowerShell session' $wrapper @('--light', '--', 'cmd', '/c', 'exit', 0) -IncludeError
    Assert ($LASTEXITCODE -eq 0) 'and --light works from a PowerShell session'

    Write-Host 'A light run that starts a testhost after all'
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'sneaky'
    $fake = Join-Path $work 'majik-fake-host.exe'
    Copy-Item (Join-Path ([Environment]::SystemDirectory) 'PING.EXE') $fake
    $sneaky = Join-Path $work 'sneaky.ps1'
    Set-Content $sneaky @'
param($Fake, [int] $Seconds)
$child = Start-Process $Fake -ArgumentList '-n', $Seconds, '127.0.0.1' -PassThru -WindowStyle Hidden
$child.WaitForExit()
'@
    $run = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $sneaky, $fake)
    $said = Invoke-CaseProcess 'light rejects an accidental testhost' $shell `
        (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--light', '-Slots', 1, '-Timeout', '60s', '--', $shell) + @($run) + @(30)) -IncludeError -Seconds 90
    $code = $LASTEXITCODE
    Assert ($code -eq 2 -and "$said" -match 'a testhost started in a --light run') "it is stopped with 2: exit $code, $said"
    Assert (-not (Test-StandIn)) 'and its testhost is gone'
    $null = Invoke-CaseWrapper 'light can take a slot after stopping a testhost' $wrapper `
        @('--light', '-Slots', 1, '-Timeout', '20s', '--', 'cmd', '/c', 'exit', 0) -IncludeError
    Assert ($LASTEXITCODE -eq 0) 'the light slot is free again'
    $said = Invoke-CaseProcess 'light detects a testhost in a nested wrapper' $shell `
        (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--light', '-Timeout', '60s', '--', $shell, '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '-Slots', 1, '--', $shell) + @($run) + @(4)) -IncludeError -Seconds 90
    Assert ($LASTEXITCODE -eq 0) "one started through a normal slot inside a light run is left alone: exit $LASTEXITCODE $said"
    $legacyDir = Join-Path $work 'older wrapper'
    [void][IO.Directory]::CreateDirectory($legacyDir)
    $legacy = Join-Path $legacyDir 'test-slot.ps1'
    # The older wrappers use the same record and hold an unnamed job.
    $legacySource = (Get-Content -LiteralPath $wrapper -Raw) -replace '(?m)^\s*\$jobName = if .*$', '        $jobName = $null'
    Set-Content -LiteralPath $legacy -Value $legacySource -Encoding ascii
    $said = Invoke-CaseProcess 'light detects a testhost in a legacy wrapper' $shell `
        (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--light', '-Timeout', '60s', '--', $shell, '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $legacy, '-Slots', 1, '--', $shell) + @($run) + @(4)) -IncludeError -Seconds 90
    Assert ($LASTEXITCODE -eq 0) "an older wrapper's nested normal slot is honored: exit $LASTEXITCODE $said"

    # Use an independently launched normal job whose stand-in host stays alive
    # until the light run has returned.
    $separateScript = Join-Path $work 'separate.ps1'
    Set-Content $separateScript @'
param($Dir, $Name)
$child = Start-Process (Join-Path $Dir 'majik-fake-host.exe') -ArgumentList '-n', 45, '127.0.0.1' -PassThru -WindowStyle Hidden
Set-Content (Join-Path $Dir "$Name.host") $child.Id
& (Join-Path $Dir 'hold.ps1') $Dir $Name
'@
    $heavy = Start-Holder 'separate' @('-Slots', '1') $separateScript
    Assert (Wait-Until { Test-Running 'separate' }) 'an unrelated normal job starts its host'
    $light = Start-Holder 'alongside' @('--light', '-Slots', '1')
    Assert (Wait-Until { Test-Running 'alongside' }) 'a light job starts alongside the normal job'
    Start-Sleep -Seconds 2
    Assert (-not $light.HasExited -and -not $heavy.HasExited -and (Test-Alive (Get-Id 'separate.host')) -and (Test-StandIn)) `
        'the light job leaves the separate normal job and host alone'
    Release 'alongside'
    Release 'separate'
    Assert ($light.WaitForExit(30000) -and $light.ExitCode -eq 0 -and $heavy.WaitForExit(30000) -and $heavy.ExitCode -eq 0) `
        'both jobs return success'

    # VSTest can use dotnet.exe as its host. Build a stand-in with no test SDK
    # and exercise both the entry assembly and an ordinary argument of that name.
    $managedDir = Join-Path $work 'managed host'
    [void][IO.Directory]::CreateDirectory($managedDir)
    $managedProject = Join-Path $managedDir 'SlotProbe.csproj'
    Set-Content $managedProject @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>
</Project>
'@
    Set-Content (Join-Path $managedDir 'Program.cs') @'
using System.Threading;

Thread.Sleep(int.Parse(args[0]));
'@
    $built = Invoke-CaseWrapper 'build the managed host stand-in' $wrapper `
        @('--', 'dotnet', 'build', $managedProject, '--nologo') -IncludeError -Seconds 120
    if ($LASTEXITCODE -ne 0) { throw "Could not build the managed stand-in: $built" }
    $managedOutput = Join-Path $managedDir 'bin/Debug/net10.0'
    # Only the inner wrapper recognizes this name, so the suite's own light
    # slot can remain independent of the private slots the fixtures take.
    $managedHost = Join-Path $managedOutput 'majik-fake-host.dll'
    Copy-Item (Join-Path $managedOutput 'SlotProbe.dll') $managedHost
    $managedScript = Join-Path $managedDir 'run.ps1'
    Set-Content $managedScript @'
param($Output, $Entry, $Milliseconds, $Other)
& dotnet exec --runtimeconfig (Join-Path $Output 'SlotProbe.runtimeconfig.json') $Entry $Milliseconds $Other
exit $LASTEXITCODE
'@
    $said = Invoke-CaseProcess 'light detects a managed testhost' $shell `
        @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--light', '-Timeout', '20s', '--', $managedScript, $managedOutput, $managedHost, 10000, 'x') -IncludeError
    Assert ($LASTEXITCODE -eq 2 -and "$said" -match 'a testhost started in a --light run') `
        "a stand-in hosted by dotnet.exe is stopped: $said"
    $said = Invoke-CaseProcess 'light accepts a managed program' $shell `
        @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--light', '-Timeout', '20s', '--', $managedScript, $managedOutput, (Join-Path $managedOutput 'SlotProbe.dll'), 2500, $managedHost) -IncludeError
    Assert ($LASTEXITCODE -eq 0) "a managed program with the stand-in as an argument is left alone: $said"
    $said = Invoke-CaseProcess 'light detects a nested managed testhost' $shell `
        @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--light', '-Timeout', '30s', '--', $shell, '-NoProfile', '-File', $wrapper, '--', $managedScript, $managedOutput, $managedHost, 2500, 'x') -IncludeError
    Assert ($LASTEXITCODE -eq 0) "a managed host in a nested normal slot is left alone: $said"

    $said = Invoke-CaseProcess 'a test slot allows a testhost' $shell `
        (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '-Slots', 1, '-Timeout', '60s', '--', $shell) + @($run) + @(3)) -IncludeError -Seconds 90
    Assert ($LASTEXITCODE -eq 0) "and so is one in a normal run: exit $LASTEXITCODE $said"
    $null = Invoke-CaseWrapper 'light records a run stopped at its limit' $wrapper `
        @('--light', '-Timeout', '5s', '--', $shell, '-NoProfile', '-Command', 'Start-Sleep 60') -IncludeError
    Assert ($LASTEXITCODE -eq 124) "a light run has a time limit too: exit $LASTEXITCODE"

    Write-Host 'The first words of a command, with no paths'
    $source = [Management.Automation.Language.Parser]::ParseFile($wrapper, [ref]$null, [ref]$null)
    foreach ($function in $source.FindAll({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -in 'Format-Words', 'Format-OldCommand' }, $true)) {
        . ([scriptblock]::Create($function.Extent.Text))
    }
    foreach ($case in @(
            @(@('dotnet', 'test', 'Majik.Core.Tests', '--no-build', '--filter', 'A~b'), 'dotnet test Majik.Core.Tests --no-build'),
            @(@('tools/pr-shepherd.tests.sh'), 'pr-shepherd.tests.sh'),
            @(@('C:\Program Files\Git\bin\bash.exe', 'C:\Users\Some Body\repo\tools\test-slot.sh', '--guards-held'), 'bash.exe test-slot.sh --guards-held'),
            @(@('pwsh', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', '/home/somebody/x.ps1'), 'pwsh'),
            @(@('cmd', '/c', 'dir', 'C:\Users\somebody'), 'cmd /c'),
            @(@('tool', '-p:Out=D:\work\somebody', '--to=/home/somebody', '~/somebody'), 'tool'),
            @(@('bash', '-c', 'FirstName LastName'), 'bash -c'),
            @(@('pwsh', 'account=FirstName'), 'pwsh'),
            @(@('bash', '-c', 'cd /home/somebody'), 'bash -c'),
            @(@('bash', '-c', 'echo a; echo b'), 'bash -c'))) {
        $got = Format-Words $case[0]
        Assert ($got -ceq $case[1]) "'$got' is '$($case[1])'"
    }
    foreach ($case in @(
            @('dotnet test Majik.Core.Tests/Majik.Core.Tests.csproj --no-build', 'dotnet test Majik.Core.Tests.csproj --no-build'),
            @('bash tools/pr-shepherd.tests.sh 3', 'bash pr-shepherd.tests.sh'),
            @('make -C /home/somebody', 'make -C'),
            @('C:\Program Files\Git\bin\bash.exe C:\Users\Some Body\t.sh', 'bash.exe'),
            @('tools/pr-refresh.tests.sh', 'pr-refresh.tests.sh'),
            @('C:\Users\Some Body\thing', 'command given by path'))) {
        $got = Format-OldCommand $case[0]
        Assert ($got -ceq $case[1]) "an older wrapper's '$($case[0])': '$got'"
    }

    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'clock'
    [void][IO.Directory]::CreateDirectory($env:MAJIK_TEST_SLOT_DIR)

    Write-Host 'A waiting line uses one clock reading for both holders and the report'
    & {
        foreach ($function in $source.FindAll({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -in 'Open-Slot', 'Read-Record', 'Read-HeldRecord', 'Format-Seconds',
                        'Format-Overdue', 'Format-Holder', 'Wait-Slot' }, $true)) {
            . ([scriptblock]::Create($function.Extent.Text))
        }
        $clock = @{ Origin = [DateTime]::new(2026, 1, 1, 0, 0, 0, [DateTimeKind]::Utc); Seconds = 0; Poll = 1 }
        function Get-Now { $clock.Origin.AddSeconds($clock.Seconds) }
        $readHeldRecord = ${function:Read-HeldRecord}
        function Read-HeldRecord([string] $Path) {
            if ($clock.Poll -eq 2 -and (Split-Path -Leaf $Path) -eq 'slot-2.lock') { $clock.Seconds = 301 }
            & $readHeldRecord $Path
        }
        function Start-Sleep {
            $clock.Poll++
            if ($clock.Poll -eq 2) { $clock.Seconds = 299 }
            if ($clock.Poll -eq 4) {
                foreach ($stream in $held) {
                    $stream.SetLength(0)
                    $stream.Dispose()
                }
            }
        }

        $held = @(
            (Lock-Slot 1 @{ pid = 31; since = $clock.Origin.AddMinutes(-2).Ticks; command = 'first'; limit = 7200 }),
            (Lock-Slot 2 @{ pid = 32; since = $clock.Origin.Ticks; command = 'second'; limit = 300 }))
        $stderr = [Console]::Error
        $capture = New-Object IO.StringWriter
        try {
            [Console]::SetError($capture)
            (Wait-Slot $env:MAJIK_TEST_SLOT_DIR 2 'slot' 'slot').Dispose()
            $lines = $capture.ToString().Trim() -split '\r?\n'
        } finally {
            [Console]::SetError($stderr)
            $capture.Dispose()
            $held | ForEach-Object { $_.Dispose() }
        }
        Assert ($lines.Count -eq 2 -and $lines[-1] -match '^test-slot: waiting for a slot for 5 min \(2 of 2 busy\): ' -and
            $lines[-1] -match 'pid 31 since [\d:]+, 7 min ago \(first\); slot 2: pid 32 since [\d:]+, 5 min ago \(second\) \[held 5 min, over its 5 min limit\]$') `
            "the report after the clock moves shows both ages and the overdue holder: $($lines -join ' | ')"
    }

    Write-Host 'A run that goes on waiting says who holds the slots every five minutes (a fake clock)'
    $env:MAJIK_TEST_SLOT_CLOCK = Join-Path $work 'now.txt'
    $now = [DateTime]::UtcNow
    Set-Clock $now
    $held = @(
        (Lock-Slot 1 @{ pid = 31; since = $now.AddMinutes(-2).Ticks; cwd = 'C:\Users\somebody\a'; limit = 7200
                 command = 'bash.exe pr-refresh.tests.sh' }),
        (Lock-Slot 2 @{ pid = 32; since = $now.Ticks; cwd = 'C:\Users\somebody\b'; limit = 7200
                 command = 'dotnet test C:\Users\somebody\b\Majik.Core.Tests.csproj' }))
    try {
        $y = Start-Holder 'z' @('-Slots', '2')
        Assert (Wait-Until { (Get-Waiting 'z').Count -gt 0 }) 'it says at once that it waits'
        Set-Clock ($now.AddSeconds(299))
        Start-Sleep -Seconds 3
        Assert (@(Get-Waiting 'z').Count -eq 1) 'and no more in the first five minutes'
        foreach ($case in @(@(301, 2, 5), @(599, 2, 5), @(601, 3, 10), @(1900, 4, 31))) {
            Set-Clock ($now.AddSeconds($case[0]))
            $null = Wait-Until { (Get-Waiting 'z').Count -ge $case[1] } 15
            Start-Sleep -Seconds 2
            $lines = @(Get-Waiting 'z')
            Assert ($lines.Count -eq $case[1] -and ($lines.Count -eq 1 -or $lines[-1] -match "for $($case[2]) min \(2 of 2 busy\)")) `
                "at $($case[0]) s: $($lines.Count) lines, the last: $($lines[-1])"
        }
        $line = @(Get-Waiting 'z')[1]
        $at = $now.ToLocalTime().ToString('HH:mm:ss')
        Assert ($line -match 'pid 31 since \d\d:\d\d:\d\d, 7 min ago \(bash\.exe pr-refresh\.tests\.sh\)') "start time, age and first words: $line"
        Assert ($line -match "pid 32 since $at, 5 min ago \(dotnet test Majik\.Core\.Tests\.csproj\)") 'for a holder from an older wrapper too'
        $all = @(Get-Waiting 'z') -join "`n"
        Assert ($all -notmatch 'somebody|Users|Program|\\|[A-Za-z]:/') 'no line holds a path or a name from one'
    } finally {
        $held | ForEach-Object { $_.Dispose() }
        $env:MAJIK_TEST_SLOT_CLOCK = $null
    }
    Assert (Wait-Until { Test-Running 'z' } 15) 'it runs once a slot frees'
    Release 'z'
    $null = $y.WaitForExit(30000)

    Write-Host 'A record of the wait and run times'
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'times'
    $summary = Join-Path $PSScriptRoot 'test-slot-times.ps1'
    $recordStub = Join-Path $work 'recordstub'
    New-Item -ItemType Directory $recordStub | Out-Null
    $testStub = Join-Path $recordStub 'dotnet.cmd'
    Set-Content $testStub '@if "%1"=="test" echo Passed!  - Failed: 0, Passed: 1, Skipped: 0, Total: 1', '@exit /b 0'
    function Get-Lines([string] $Folder) {
        $file = Join-Path $Folder 'times.jsonl'
        if (Test-Path -LiteralPath $file) { @(Get-Content -LiteralPath $file | Where-Object { $_ }) } else { @() }
    }
    function Get-Shape([string] $Category, [string] $Filter, [string] $Code, [string] $Run = '\d+') {
        '^\{"start":"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z","waitMs":\d+,"runMs":' + $Run +
            ',"category":"' + [regex]::Escape($Category) + '","filter":' + $Filter + ',"exit":' + $Code + '\}$'
    }
    $env:MAJIK_TEST_SLOT_LOG_DIR = $null
    Invoke-CaseProcess 'write a private slot record' $shell `
        @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--', 'cmd', '/c', 'exit', 0)
    Assert (@(Get-Lines (Join-Path $work 'times-times')).Count -eq 1) 'a private slot folder keeps its record beside it'
    Assert (-not (Test-Path (Join-Path $env:MAJIK_TEST_SLOT_DIR 'times.jsonl'))) 'and not among the slots'

    foreach ($engine in 'pwsh', 'powershell') {
        if (-not (Get-Command $engine -ErrorAction SilentlyContinue)) { continue }
        $env:MAJIK_TEST_SLOT_LOG_DIR = $log = Join-Path $work "log-$engine"
        $cases = @(
            @('Bot.Tests', 'true', 0, @($testStub, 'test', 'x/Majik.Bot.Tests.csproj', '--filter', 'Name~Secret')),
            @('Core.Tests', 'true', 0, @($testStub, 'test', 'x\Majik.Core.Tests\Majik.Core.Tests.csproj', '--no-build', '--filter=A')),
            @('other-tests', 'true', 0, @($testStub, 'test', 'Other.csproj', '--filter', 'Majik.Core.Tests')),
            @('solution', 'true', 0, @($testStub, 'test', 'Majik.sln', '-m:1', '--filter', 'A')),
            @('build', 'false', 0, @($testStub, 'build', 'Majik.Core.Tests')),
            @('other', 'false', 3, @('cmd', '/c', 'exit 3')),
            @('other-tests', 'true', 0, @($testStub, 'test', 'no-such-drive-4541:\Other.csproj', '--filter', 'A')))
        foreach ($case in $cases) {
            $before = @(Get-Lines $log).Count
            $command = $case[3]
            Invoke-CaseProcess "$engine writes a $($case[0]) slot record" $engine `
                (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--') + @($command))
            $code = $LASTEXITCODE
            $lines = @(Get-Lines $log)
            Assert ($code -eq $case[2] -and $lines.Count -eq $before + 1 -and $lines[-1] -match (Get-Shape $case[0] $case[1] $case[2])) `
                "${engine}: $($case[0]) filter=$($case[1]) exit $($case[2]) (got $code, $(if ($lines) { $lines[-1] }))"
        }
        $env:MAJIK_FOCUS_PROJECT = 'Majik.Core.Tests'
        $env:MAJIK_FOCUS_KEY = '0123456789abcdef'
        try {
            Invoke-CaseProcess "$engine records a focused build" $engine `
                @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--', $testStub, 'build', 'Majik.Core.Tests')
            Assert (@(Get-Lines $log)[-1] -match (Get-Shape 'focused-build' 'false' 0)) "${engine}: a focused build"
            Invoke-CaseProcess "$engine records a focused test" $engine `
                @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--', $testStub, 'test', 'Majik.Core.Tests', '--filter', 'A')
            Assert (@(Get-Lines $log)[-1] -match (Get-Shape 'focused-test' 'true' 0)) "${engine}: a focused test"
        } finally {
            Remove-Item Env:MAJIK_FOCUS_PROJECT, Env:MAJIK_FOCUS_KEY
        }
        $suiteFolder = Join-Path $work 'Majik.Core.Api.Tests'
        [void][IO.Directory]::CreateDirectory($suiteFolder)
        Push-Location $suiteFolder
        try { Invoke-CaseProcess "$engine infers the suite from the current directory" $engine @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--', $testStub, 'test', '--filter', 'A') } finally { Pop-Location }
        Assert (@(Get-Lines $log)[-1] -match (Get-Shape 'Core.Api.Tests' 'true' 0)) "${engine}: without a target, the current directory names the suite"
        Push-Location $suiteFolder
        try { Invoke-CaseProcess "$engine infers the suite from a dot target" $engine @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--', $testStub, 'test', '.', '--filter', 'A') } finally { Pop-Location }
        Assert (@(Get-Lines $log)[-1] -match (Get-Shape 'Core.Api.Tests' 'true' 0)) "${engine}: '.' is the current directory"
        $solutionFolder = Join-Path $work 'solutionroot'
        [void][IO.Directory]::CreateDirectory($solutionFolder)
        Set-Content (Join-Path $solutionFolder 'Majik.sln') ''
        Push-Location $solutionFolder
        # As an array: written out, PowerShell would pass "-m:1" as two arguments.
        $command = @($testStub, 'test', '-m:1', '--filter', 'A')
        try { Invoke-CaseProcess "$engine infers the solution" $engine (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--') + @($command)) } finally { Pop-Location }
        Assert (@(Get-Lines $log)[-1] -match (Get-Shape 'solution' 'true' 0)) "${engine}: a directory that holds a solution runs the solution"
        Invoke-CaseProcess "$engine records a light run" $engine `
            @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--light', '--', 'cmd', '/c', 'exit', 0)
        Assert (@(Get-Lines $log)[-1] -match (Get-Shape 'light' 'false' 0)) "${engine}: a light run"
        $before = @(Get-Lines $log).Count
        Invoke-CaseProcess "$engine records a nested wrapper once" $engine `
            @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--', $engine, '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--', 'cmd', '/c', 'exit', 0)
        Assert (@(Get-Lines $log).Count -eq $before + 1) "${engine}: a wrapper inside a wrapper records once"
        Invoke-CaseProcess "$engine records a timeout" $engine `
            @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '-Timeout', '5s', '--', $engine, '-NoProfile', '-Command', 'Start-Sleep 60')
        $code = $LASTEXITCODE
        $last = @(Get-Lines $log)[-1]
        Assert ($code -eq 124 -and $last -match (Get-Shape 'other' 'false' 124) -and ($last | ConvertFrom-Json).runMs -ge 4000) `
            "${engine}: a run stopped at its limit is recorded as 124: $last"
        $said = Invoke-CaseProcess "$engine reads recorded run times" $engine `
            @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $summary, '-Path', $log) -IncludeError
        Assert ($LASTEXITCODE -eq 0 -and ($said -join "`n") -match '(?m)^Bot\.Tests\s+1\s') "${engine}: the summary reads what was written"
    }

    # A waits for the one slot; so does a run whose caller then dies.
    $env:MAJIK_TEST_SLOT_LOG_DIR = $log = Join-Path $work 'log-wait'
    $holder = Start-Holder 'ta' @('-Slots', '1')
    Assert (Wait-Until { Test-Running 'ta' }) 'one holds the slot'
    $never = Start-Process $shell -PassThru -NoNewWindow -RedirectStandardError (Join-Path $work 'tb.err') -ArgumentList @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command',
        "`"& '$wrapper' -Slots 1 -- cmd /c exit 0`"")
    $null = $never.Handle
    $started.Add($never)
    Assert (Wait-Until { (Get-Waiting 'tb').Count -gt 0 }) 'a second waits'
    Stop-Process -Id $never.Id -Force
    Assert (Wait-Until { @(Get-Lines $log).Count -eq 1 }) 'and is recorded when its caller dies'
    Assert (@(Get-Lines $log)[0] -match (Get-Shape 'other' 'false' 130 'null')) "as a run that never got a slot: $(@(Get-Lines $log)[0])"
    $waiter = Start-Holder 'tc' @('-Slots', '1')
    Assert (Wait-Until { (Get-Waiting 'tc').Count -gt 0 }) 'another waits'
    Start-Sleep -Seconds 3
    Release 'ta'
    Assert (Wait-Until { Test-Running 'tc' }) 'it gets the slot'
    Release 'tc'
    $null = $holder.WaitForExit(30000)
    $null = $waiter.WaitForExit(30000)
    $last = @(Get-Lines $log)[-1] | ConvertFrom-Json
    Assert ($last.waitMs -ge 3000 -and $last.exit -eq 0) "its wait is counted: $(@(Get-Lines $log)[-1])"

    Write-Host 'Writers at once'
    $env:MAJIK_TEST_SLOT_LOG_DIR = $log = Join-Path $work 'log-many'
    $many = @(1..8 | ForEach-Object { Start-Holder "tm$_" @('--light', '-Slots', '8') })
    Assert (Wait-Until { @(1..8 | Where-Object { Test-Running "tm$_" }).Count -eq 8 } 120) 'eight runs are running'
    1..8 | ForEach-Object { Release "tm$_" }
    foreach ($process in $many) { $null = $process.WaitForExit(120000) }
    $lines = @(Get-Lines $log)
    Assert ($lines.Count -eq 8 -and @($lines | Where-Object { $_ -match (Get-Shape 'light' 'false' 0) }).Count -eq 8) `
        "eight whole records, one each (got $($lines.Count))"

    Write-Host 'A record that cannot be written changes nothing'
    function Assert-Unchanged([string] $Folder, [string] $What) {
        $env:MAJIK_TEST_SLOT_LOG_DIR = $Folder
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $run = Invoke-CaseProcess $What $shell @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--',
            $shell, '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $emitScript, 'x') -SeparateStreams
        $out = $run.Out.Trim()
        $err = $run.Err.Trim()
        # Generous: it covers two starts of PowerShell on a loaded machine.
        Assert ($run.ExitCode -eq 7 -and $out -ceq 'arg<x>' -and $err -ceq 'to-stderr' -and $watch.Elapsed.TotalSeconds -lt 90) `
            "${What}: exit $($run.ExitCode), out '$out', err '$err', $([int]$watch.Elapsed.TotalSeconds) s"
    }
    $notFolder = Join-Path $work 'a-file'
    Set-Content $notFolder x
    Assert-Unchanged (Join-Path $notFolder 'sub') 'a folder that cannot be made'
    Assert-Unchanged 'no-such-drive-4541:\x' 'a drive that is not there'
    $broken = Join-Path $work 'log-broken'
    [void][IO.Directory]::CreateDirectory($broken)
    foreach ($name in 'times.lock', 'times.jsonl') {
        $held = [IO.File]::Open((Join-Path $broken $name), 'OpenOrCreate', 'ReadWrite', 'None')
        try { Assert-Unchanged $broken "$name locked" } finally { $held.Dispose() }
    }
    Set-ItemProperty (Join-Path $broken 'times.jsonl') IsReadOnly $true
    Assert-Unchanged $broken 'a read-only record'
    Set-ItemProperty (Join-Path $broken 'times.jsonl') IsReadOnly $false
    $held = [IO.File]::Open((Join-Path $broken 'times.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
    try {
        Invoke-CaseProcess 'a timeout with a locked record' $shell `
            @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '-Timeout', '5s', '--', $shell, '-NoProfile', '-Command', 'Start-Sleep 60')
        Assert ($LASTEXITCODE -eq 124) "a limit still ends a run with 124: $LASTEXITCODE"
    } finally { $held.Dispose() }
    Assert (@(Get-Lines $broken).Count -eq 0) 'and none of those left a line'
    # What a full disk leaves: half a line.
    [IO.File]::WriteAllText((Join-Path $broken 'times.jsonl'), '{"start":"20')
    Invoke-CaseProcess 'append a record after a partial line' $shell `
        @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--', 'cmd', '/c', 'exit', 0)
    $lines = @(Get-Lines $broken)
    Assert ($lines.Count -eq 2 -and $lines[1] -match (Get-Shape 'other' 'false' 0)) 'the next record starts on a line of its own'

    Write-Host 'The record is bounded'
    $env:MAJIK_TEST_SLOT_LOG_DIR = $log = Join-Path $work 'log-full'
    [void][IO.Directory]::CreateDirectory($log)
    $current = Join-Path $log 'times.jsonl'
    $older = Join-Path $log 'times.1.jsonl'
    foreach ($round in 'first', 'second') {
        [IO.File]::WriteAllText($current, "$round`n" + ('x' * (2MB - 20)) + "`n")
        Invoke-CaseProcess "rotate the timing record ($round)" $shell `
            @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--', 'cmd', '/c', 'exit', 0)
        Assert (@(Get-Lines $log).Count -eq 1 -and (Get-Content $older -TotalCount 1) -eq $round) "a full file becomes the older one ($round)"
    }
    Assert (@(Get-ChildItem $log).Count -eq 3 -and (Get-ChildItem $log | Measure-Object Length -Sum).Sum -le 4MB) `
        'two files and the lock, at most 4 MiB'

    Write-Host 'The summary of a date range'
    $sums = Join-Path $work 'log-summary'
    [void][IO.Directory]::CreateDirectory($sums)
    function Get-Record([string] $Start, [int] $Wait, $Run, [string] $Category, [int] $Code) {
        $ran = if ($null -eq $Run) { 'null' } else { $Run }
        "{`"start`":`"$Start`",`"waitMs`":$Wait,`"runMs`":$ran,`"category`":`"$Category`",`"filter`":true,`"exit`":$Code}"
    }
    Set-Content (Join-Path $sums 'times.1.jsonl') (Get-Record '2026-12-20T23:59:59.000Z' 999000 1000 'Bot.Tests' 0)
    Set-Content (Join-Path $sums 'times.jsonl') @(
        (Get-Record '2026-12-21T00:00:00.000Z' 10000 30000 'Core.Tests' 0),
        (Get-Record '2026-12-21T12:00:00.000Z' 30000 90000 'Core.Tests' 124),
        (Get-Record '2026-12-21T23:59:59.999Z' 20000 $null 'Core.Tests' 130),
        (Get-Record '2026-12-21T12:00:00.000Z' 5000 5000 'light' 0),
        (Get-Record '2026-12-21T12:00:00.000Z' 999000 1000 'focused-build' 0),
        'not a record',
        (Get-Record '2026-12-22T00:00:00.000Z' 999000 1000 'Bot.Tests' 0))
    foreach ($engine in 'pwsh', 'powershell') {
        if (-not (Get-Command $engine -ErrorAction SilentlyContinue)) { continue }
        $said = @(Invoke-CaseProcess "$engine summarizes a date range" $engine `
            @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $summary, '-Path', $sums, '-From', '2026-12-21', '-To', '2026-12-21')) -join "`n"
        $row = '\s+3\s+1\s+3\s+2\s+1\s+60\s+20\.0\s+30\.0\s+120\s+30\.0\s+90\.0(\n|$)'
        Assert ($said -match "Core\.Tests$row" -and $said -match "all tests$row" -and $said -match 'focused-build') "${engine}: counts and times of the day: $said"
        Assert ($said -notmatch 'Bot\.Tests' -and $said -match 'skipped 1 unreadable' -and $said -match 'Waiting was 33%') `
            "${engine}: other days left out, a bad line counted, the share of waiting"
        $said = @(Invoke-CaseProcess "$engine reports an empty date range" $engine `
            @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $summary, '-Path', $sums, '-From', '2026-12-01', '-To', '2026-12-01')) -join "`n"
        Assert ($said -match 'no runs recorded' -and $said -match 'only goes back to 2026-12-20') "${engine}: an empty range says so: $said"
        $null = Invoke-CaseProcess "$engine refuses a bad date" $engine `
            @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $summary, '-Path', $sums, '-From', '21/12/2026') -IncludeError
        Assert ($LASTEXITCODE -eq 2) "${engine}: a bad date is refused"
    }
    if (Test-Path $gitBash) {
        $env:MAJIK_TEST_SLOT_LOG_DIR = $log = Join-Path $work 'log-bash'
        Invoke-CaseProcess 'Git Bash writes a timing record' $gitBash @($bashWrapper, '--', 'cmd', '//c', 'exit', 4)
        Assert ($LASTEXITCODE -eq 4 -and @(Get-Lines $log)[-1] -match (Get-Shape 'other' 'false' 4)) "through test-slot.sh: $(@(Get-Lines $log)[-1])"
    }
    $env:MAJIK_TEST_SLOT_LOG_DIR = $null
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'slots'

    Write-Host 'Git Bash'
    if (Test-Path $gitBash) {
        # A Linux CI job has no slots: the runner is its own machine.
        $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'linux'
        $os = $env:OSTYPE
        $ci = $env:GITHUB_ACTIONS
        $env:OSTYPE = 'linux-gnu'
        $env:GITHUB_ACTIONS = 'true'
        try {
            $out = Invoke-CaseProcess 'Linux CI runs a light command directly' $gitBash `
                @($bashWrapper, '--light', '-Timeout', '5m', '-Slots:2', '--', 'printf', '<%s>', 'a b', '--') -IncludeError
            $code = $LASTEXITCODE
            Assert ($code -eq 0 -and "$out" -ceq '<a b><-->' -and -not (Test-Path $env:MAJIK_TEST_SLOT_DIR)) `
                "a --light command runs directly there: exit $code, $out"
            foreach ($command in @(@('dotnet', 'test'), @('dotnet', 'vstest'), @('bash', '-c', 'dotnet test'))) {
                $line = Invoke-CaseProcess 'Linux CI refuses a testhost in a light slot' $gitBash `
                    (@($bashWrapper, '--light', '--') + @($command)) -IncludeError
                Assert ($LASTEXITCODE -eq 2 -and "$line" -match 'start no testhost') "Linux CI refuses $($command -join ' ')"
            }
        } finally {
            $env:OSTYPE = $os
            $env:GITHUB_ACTIONS = $ci
        }
        $null = Invoke-CaseProcess 'Git Bash refuses light guards' $gitBash @($bashWrapper, '--light', '--guards') -IncludeError
        Assert ($LASTEXITCODE -eq 2) "--guards cannot be --light (got $LASTEXITCODE)"
        $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'slots'

        $bashScript = Join-Path $work 'emit marker.sh'
        [IO.File]::WriteAllText($bashScript, 'printf "shell-marker<%s>\n" "$1"' + "`nexit 3`n")
        $out = Invoke-CaseWrapper 'run a shell script directly' $wrapper @('-Timeout', '20s', '--', $bashScript, 'with space')
        $code = $LASTEXITCODE
        Assert ($code -eq 3 -and ($out -join "`n") -ceq 'shell-marker<with space>') "direct .sh command runs and exits 3 (got $code)"

        Push-Location $work
        try {
            $out = Invoke-CaseProcess 'Git Bash runs a relative shell script' $gitBash `
                @($bashWrapper, '-Timeout', '20s', '--', './emit marker.sh', 'with space')
            $code = $LASTEXITCODE
            Assert ($code -eq 3 -and ($out -join "`n") -ceq 'shell-marker<with space>') `
                "Git Bash wrapper runs a relative .sh command and returns 3 (got $code)"
        } finally {
            Pop-Location
        }

        # What Git Bash would change if it parsed these from a command line.
        $argsScript = Join-Path $work "it's args.sh"
        [IO.File]::WriteAllText($argsScript, 'printf "<%s>" "$@"' + "`n")
        $plain = @("it's", '*', '?.ps1', '{a,b}', '@caller.sh', '$HOME', '`id`', ';x', 'a  b')
        # Quotes and empty arguments: Windows PowerShell mangles these itself on
        # the way into any child, so only pwsh is held to them.
        $quoted = @('say "hi"', 'a"b', '"quoted"', 'C:\dir\', 'a\\b', 'sp ace\', '', '-p:N=v', '--', '-Timeout')
        $call = Join-Path $work 'call.ps1'
        foreach ($name in 'pwsh', 'powershell') {
            $hostile = if ($name -eq 'pwsh') { $plain + $quoted } else { $plain }
            # A call from inside a session, so no -File splits the arguments.
            Set-Content $call ('& $env:SLOT_TEST_WRAPPER -Timeout 20s -- $env:SLOT_TEST_SCRIPT ' +
                (($hostile | ForEach-Object { "'" + $_.Replace("'", "''") + "'" }) -join ' ') + "`nexit `$LASTEXITCODE")
            $env:SLOT_TEST_WRAPPER = $wrapper
            $env:SLOT_TEST_SCRIPT = $argsScript
            $out = Invoke-CaseProcess "$name passes shell script arguments" $name @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $call)
            $code = $LASTEXITCODE
            $want = -join ($hostile | ForEach-Object { "<$_>" })
            Assert ($code -eq 0 -and "$out" -ceq $want) "a .sh gets its arguments unchanged under $name (exit $code, $out)"
        }
        $env:SLOT_TEST_WRAPPER = $env:SLOT_TEST_SCRIPT = $null

        $killed = Join-Path $work 'killed.sh'
        [IO.File]::WriteAllText($killed, 'kill -9 $$' + "`n")
        Invoke-CaseWrapper 'a killed shell script' $wrapper @('-Timeout', '20s', '--', $killed)
        $code = $LASTEXITCODE
        Assert ($code -eq 137) "a .sh that is killed exits 137 (got $code)"
        Invoke-CaseProcess 'a killed script through Git Bash' $gitBash @($bashWrapper, '-Timeout', '20s', '--', ($killed.Replace('\', '/')))
        $code = $LASTEXITCODE
        Assert ($code -eq 137) "and through test-slot.sh (got $code)"

        $bashCaller = Join-Path $work 'caller.sh'
        Set-Content $bashCaller ('cat /proc/$$/winpid > "$1/y.caller"' + "`n" +
            '"$2" -- "$3" -NoProfile -ExecutionPolicy Bypass -File "$4" "$1" y' + "`ntrue`n") -NoNewline
        $caller = Start-Process $gitBash -PassThru -NoNewWindow -ArgumentList (
            @($bashCaller, $work, $bashWrapper, $shell, $treeScript) | ForEach-Object { '"' + $_.Replace('\', '/') + '"' })
        $started.Add($caller)
        Assert (Wait-Until { Test-Running 'y' }) 'a run started by a Git Bash script runs'
        $grandchild = Get-Id 'y.grandchild'
        # That shell alone, not its tree.
        Stop-Process -Id (Get-Id 'y.caller') -Force
        Assert (Wait-Until { -not (Test-Alive $grandchild) } 15) 'killing the calling shell ends the grandchild'

        $out = Invoke-CaseProcess 'Git Bash passes arguments and stdout through' $gitBash `
            (@($bashWrapper, '-Slots', 1, '--', $shell, '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $emitScript) + @($given))
        $code = $LASTEXITCODE
        Assert ($code -eq 7) "exit code passes through (got $code)"
        Assert (($out -join "`n") -ceq $expected) "arguments and stdout pass through unchanged: $($out -join ' ')"

        $null = Invoke-CaseProcess 'Git Bash propagates a run timeout' $gitBash `
            @($bashWrapper, '-Slots', 1, '-Timeout', '5s', '--', $shell, '-NoProfile', '-Command', 'Start-Sleep 60')
        Assert ($LASTEXITCODE -eq 124) "a run over its limit exits 124 (got $LASTEXITCODE)"

        # The reason for a full run passes through this wrapper too, as one argument.
        $echoStub = Join-Path $work 'echo\dotnet.cmd'
        $out = Invoke-CaseProcess 'Git Bash passes a full-run reason' $gitBash `
            @($bashWrapper, '--full', 'a reason with spaces', '--', $echoStub.Replace('\', '/'), 'test', 'Majik.Core.Tests.csproj') -IncludeError
        Assert ($LASTEXITCODE -eq 0 -and "$out" -match 'reason: a reason with spaces') "--full through test-slot.sh: exit $LASTEXITCODE, $out"
        $out = Invoke-CaseProcess 'Git Bash refuses a full run without a reason' $gitBash `
            @($bashWrapper, '--', $echoStub.Replace('\', '/'), 'test', 'Majik.Core.Tests.csproj') -IncludeError
        Assert ($LASTEXITCODE -eq 2) "and without it test-slot.sh refuses the whole suite: exit $LASTEXITCODE, $out"

        # The real merge self-test, once: --guards on a Windows PC runs it, and it
        # reads paths and line ends. The sweeps below use a stand-in for it.
        Push-Location (Join-Path $PSScriptRoot '..')
        try {
            $out = Invoke-CaseProcess 'merge-rows self-test' 'python' @('-E', 'scripts\merge-rows.py', '--self-test') -IncludeError -Seconds 90
            Assert ($LASTEXITCODE -eq 0) "the merge self-test passes on Windows: exit $LASTEXITCODE, $out"
        } finally { Pop-Location }

        # Copy the real wrappers into a fixture checkout with a stand-in self-test.
        # The wrappers in an engine checkout always run its real merge-rows.py.
        $guardRoot = Join-Path $work 'guards'
        $guardTools = Join-Path $guardRoot 'tools'
        $guardScripts = Join-Path $guardRoot 'scripts'
        [void](New-Item -ItemType Directory $guardRoot, $guardTools, $guardScripts)
        Copy-Item -LiteralPath $wrapper, $bashWrapper -Destination $guardTools
        $guardWrapper = (Join-Path $guardTools 'test-slot.sh').Replace('\', '/')
        # Every project, so that the wrapper's own choice of test projects is tested.
        $projects = 0
        foreach ($file in Get-ChildItem (Join-Path $PSScriptRoot '..\*\*.csproj')) {
            $dir = Join-Path $guardRoot $file.Directory.Name
            [void](New-Item -ItemType Directory -Force $dir)
            Copy-Item -LiteralPath $file.FullName -Destination $dir
            if ($file.Directory.Name.Split('.') -contains 'Tests') { $projects++ }
        }
        Set-Content (Join-Path $guardScripts 'merge-rows.py') @'
from pathlib import Path
import sys

assert sys.flags.ignore_environment and sys.argv[1:] == ["--self-test"]
with Path("calls.txt").open("a", encoding="utf-8") as calls:
    calls.write("self-test\n")
sys.exit(23 if Path("self-test-fails").exists() else 0)
'@
        # The stand-in for dotnet records each project after that self-test.
        $stub = Join-Path $work 'stub'
        $calls = Join-Path $guardRoot 'calls.txt'
        New-Item -ItemType Directory $stub | Out-Null
        $holders = Join-Path $stub 'holders.txt'
        # Each call also writes down who holds slot 1 as the call runs.
        Set-Content (Join-Path $stub 'dotnet.cmd') "@echo %2>>`"$calls`"",
            "@type `"%MAJIK_TEST_SLOT_DIR%\slot-1.lock`" >> `"$holders`" 2>nul", "@echo.>>`"$holders`"", '@exit /b %STUB_EXIT%'
        $path = $env:PATH
        $env:PATH = "$stub;$path"
        try {
            # What each project's run exits with; what --guards must exit with, after how many runs.
            foreach ($case in @(@(0, 0, $projects), @(1, 1, $projects), @(130, 130, 1))) {
                $env:STUB_EXIT = $case[0]
                Remove-Item $calls -ErrorAction SilentlyContinue
                $null = Invoke-CaseProcess 'run guards with a passing self-test' $gitBash `
                    @($guardWrapper, '--guards', '--no-build') -IncludeError -Seconds 120
                $code = $LASTEXITCODE
                $trace = @(Get-Content $calls -ErrorAction SilentlyContinue)
                $ran = @($trace -ne 'self-test').Count
                Assert ($code -eq $case[1] -and $ran -eq $case[2]) "--guards when runs exit $($case[0]): exit $code after $ran of $projects projects"
                if ($case[0] -eq 0) {
                    Assert ($trace[0] -eq 'self-test' -and @($trace -eq 'self-test').Count -eq 1 -and $ran -gt 0) `
                        '--guards runs the merge self-test once before any project'
                }
            }
            $failure = Join-Path $guardRoot 'self-test-fails'
            Set-Content $failure x
            Remove-Item $calls
            $null = Invoke-CaseProcess 'a failing self-test stops the guard sweep' $gitBash `
                @($guardWrapper, '--guards', '--no-build') -IncludeError
            $code = $LASTEXITCODE
            Assert ($code -eq 23 -and (Get-Content $calls -Raw) -match '\Aself-test\r?\n\z') `
                '--guards propagates self-test failure before running any project'
            Remove-Item $failure
            # One slot for the whole run (#5245): with a single slot, a run that took one
            # for each project would wait for its own parent's slot and never end.
            $env:STUB_EXIT = 0
            Remove-Item $calls, $holders -ErrorAction SilentlyContinue
            $single = Start-Process $gitBash -PassThru -NoNewWindow -ArgumentList (
                @($guardWrapper, '-Slots', '1', '--guards', '--no-build') | ForEach-Object { '"' + $_.Replace('\', '/') + '"' })
            $started.Add($single)
            $ended = $single.WaitForExit(120000)
            $ran = @(Get-Content $calls -ErrorAction SilentlyContinue | Where-Object { $_ -ne 'self-test' }).Count
            Assert ($ended -and $single.ExitCode -eq 0 -and $ran -eq $projects) "--guards with one slot ends and runs every project: ended $ended, exit $(if ($ended) { $single.ExitCode }), $ran of $projects projects"
            $distinct = @(Get-Content $holders -ErrorAction SilentlyContinue | Where-Object { $_ } | Sort-Object -Unique).Count
            Assert ($distinct -eq 1) "--guards takes one slot for every project: $distinct different holders"
            # The sweep's own limit (#5795).
            foreach ($case in @(@(@(), 3600), @(@('-Timeout', '5m'), 300), @(@('-Timeout:2h'), 7200))) {
                Remove-Item $holders -ErrorAction SilentlyContinue
                $options = @($case[0])
                $null = Invoke-CaseProcess 'guard sweep slot limit' $gitBash `
                    (@($guardWrapper) + @($options) + @('--guards', '--no-build')) -IncludeError -Seconds 120
                $code = $LASTEXITCODE
                $record = Get-Content $holders -ErrorAction SilentlyContinue | Where-Object { $_ } | Select-Object -First 1
                $limit = if ($record) { ($record | ConvertFrom-Json).limit }
                Assert ($code -eq 0 -and $limit -eq $case[1]) "--guards $options holds its slot for at most $($case[1]) s (got $limit, exit $code)"
            }
            # A project that hangs: the sweep stops, and the slot is free again.
            Set-Content (Join-Path $stub 'dotnet.cmd') "@echo %2>>`"$calls`"", '@ping -n 60 127.0.0.1 >nul'
            Remove-Item $calls -ErrorAction SilentlyContinue
            $out = Invoke-CaseProcess 'a stalled guard project' $gitBash `
                @($guardWrapper, '-Slots', 1, '-Timeout', '8s', '--guards', '--no-build') -IncludeError
            $code = $LASTEXITCODE
            $ran = @(Get-Content $calls -ErrorAction SilentlyContinue | Where-Object { $_ -ne 'self-test' }).Count
            Assert ($code -eq 124 -and $ran -eq 1) "--guards over its limit: exit $code after $ran project"
            Assert (($out -join "`n") -match 'time limit of 8 s exceeded') 'and says so'
            $null = Invoke-CaseProcess 'a timed-out guard sweep frees its slot' $gitBash `
                @($bashWrapper, '-Slots', 1, '-Timeout', '20s', '--', 'cmd', '//c', 'exit', 0) -IncludeError
            Assert ($LASTEXITCODE -eq 0) 'and leaves the slot free'
        } finally {
            $env:PATH = $path
            $env:STUB_EXIT = $null
        }
    } else {
        Assert $false "Git Bash not found at $gitBash"
    }
    Write-Host 'Builds are a class of their own'
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'build'
    $env:MAJIK_TEST_SLOTS_BUILD = $null
    # Stands in for dotnet: says which slots its caller holds, then holds like hold.ps1.
    $dotnetStub = Join-Path (New-Item -ItemType Directory (Join-Path $work 'build-stub')).FullName 'dotnet.ps1'
    Set-Content $dotnetStub @'
param($Verb, $Dir, $Name)
Set-Content (Join-Path $Dir "$Name.env") "test=$([bool]$env:MAJIK_TEST_SLOT_HELD) build=$([bool]$env:MAJIK_TEST_SLOT_BUILD_HELD)"
& (Join-Path $Dir 'hold.ps1') $Dir $Name
'@
    function Start-Build([string] $Name, [string[]] $Options = @(), [string] $Verb = 'build') {
        $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$wrapper`"") + $Options +
            @('--', "`"$dotnetStub`"", $Verb, "`"$work`"", $Name)
        $process = Start-Process $shell -ArgumentList $arguments -PassThru -NoNewWindow `
            -RedirectStandardError (Join-Path $work "$Name.err") -RedirectStandardOutput (Join-Path $work "$Name.out")
        $null = $process.Handle
        $started.Add($process)
        return $process
    }
    function Get-Env([string] $Name) { (Get-Content (Join-Path $work "$Name.env")) }

    $builds = 1..3 | ForEach-Object { Start-Build "b$_" }
    Assert (Wait-Until { @(1..3 | Where-Object { Test-Running "b$_" }).Count -eq 3 }) '3 builds run by default'
    $next = Start-Build 'bw' @() 'publish'
    Assert ((Wait-Until { (Get-Waiting 'bw').Count -gt 0 }) -and -not (Test-Running 'bw')) 'one more waits'
    $line = @(Get-Waiting 'bw')[0]
    Assert ($line -match 'waiting for a build slot \(3 of 3 busy\)') "and says which class: $line"
    $normal = 1..3 | ForEach-Object { Start-Holder "bs$_" }
    Assert (Wait-Until { @(1..3 | Where-Object { Test-Running "bs$_" }).Count -eq 3 }) `
        'with every build slot taken, three test runs still start'

    # A test slot holder never waits for a build slot: that could wait for ever.
    $env:SLOT_TEST_WRAPPER = $wrapper
    $inner = Join-Path $work 'inner-build.ps1'
    Set-Content $inner @'
param($Stub, $Dir)
& $env:SLOT_TEST_WRAPPER -- $Stub build $Dir nested
'@
    foreach ($number in 1..3) { Release "bs$number" }
    foreach ($process in $normal) { $null = $process.WaitForExit(30000) }
    $holder = Start-Process $shell -PassThru -NoNewWindow -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass',
        '-File', "`"$wrapper`"", '--', "`"$inner`"", "`"$dotnetStub`"", "`"$work`"") `
        -RedirectStandardError (Join-Path $work 'inner.err') -RedirectStandardOutput (Join-Path $work 'inner.out')
    $null = $holder.Handle
    $started.Add($holder)
    Assert (Wait-Until { Test-Running 'nested' }) 'a build asked for inside a test slot runs though every build slot is busy'
    Assert ((Get-Env 'nested') -ceq 'test=True build=False' -and (Get-Waiting 'inner').Count -eq 0) "in the test slot: $(Get-Env 'nested')"
    Release 'nested'
    Assert ($holder.WaitForExit(30000) -and $holder.ExitCode -eq 0) 'and the run ends'

    & taskkill /T /F /PID $builds[0].Id | Out-Null
    Assert (Wait-Until { Test-Running 'bw' } 15) 'a killed build frees its slot'
    Assert ((Get-Env 'bw') -ceq 'test=False build=True') "a build marks a build slot, not a test slot: $(Get-Env 'bw')"
    1..3 | ForEach-Object { Release "b$_" }
    Release 'bw'
    foreach ($process in @($builds) + $next) { $null = $process.WaitForExit(30000) }

    $env:MAJIK_TEST_SLOTS_BUILD = '1'
    $first = Start-Build 'bx' @('--light')
    Assert (Wait-Until { Test-Running 'bx' }) 'a build called --light runs'
    $second = Start-Build 'by'
    Assert ((Wait-Until { (Get-Waiting 'by').Count -gt 0 }) -and -not (Test-Running 'by')) 'in a build slot, of MAJIK_TEST_SLOTS_BUILD'
    Release 'bx'
    Assert (Wait-Until { Test-Running 'by' } 15) 'and the next build follows it'
    Release 'by'
    foreach ($process in $first, $second) { $null = $process.WaitForExit(30000) }

    # A build run that starts a test run takes a test slot for it; another build inside it runs at once.
    $outer = Join-Path (New-Item -ItemType Directory (Join-Path $work 'outer')).FullName 'dotnet.ps1'
    Set-Content $outer @'
param($Verb, $Stub, $Hold, $Dir)
& $env:SLOT_TEST_WRAPPER -- $Stub build $Dir again
& $env:SLOT_TEST_WRAPPER -- $Hold $Dir tested
'@
    $run = Start-Process $shell -PassThru -NoNewWindow -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass',
        '-File', "`"$wrapper`"", '--', "`"$outer`"", 'build', "`"$dotnetStub`"", "`"$holdScript`"", "`"$work`"") `
        -RedirectStandardError (Join-Path $work 'outer.err') -RedirectStandardOutput (Join-Path $work 'outer.out')
    $null = $run.Handle
    $started.Add($run)
    Assert (Wait-Until { Test-Running 'again' } 15) 'a build inside a build runs in its slot'
    Release 'again'
    Assert (Wait-Until { Test-Running 'tested' }) 'a test run inside a build runs'
    Assert ((Test-Path (Join-Path $env:MAJIK_TEST_SLOT_DIR 'slot-1.lock'))) 'in a test slot'
    Release 'tested'
    Assert ($run.WaitForExit(30000) -and $run.ExitCode -eq 0) 'and ends'
    $env:MAJIK_TEST_SLOTS_BUILD = $null

    # "-t:Test" makes a build a test run.
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'build-target'
    $null = Invoke-CaseProcess 'a build with a test target' $shell `
        @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $wrapper, '--', $stubDotnet, 'build', '/t:Test') -IncludeError
    Assert ((Test-Path (Join-Path $env:MAJIK_TEST_SLOT_DIR 'slot-1.lock')) -and
        -not (Test-Path (Join-Path $env:MAJIK_TEST_SLOT_DIR 'build-1.lock'))) 'a build with a test target takes a test slot'

    # test-slot.sh: a build slot on this PC, none in GitHub Actions or off Windows.
    if (Test-Path $gitBash) {
        $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'build-bash'
        $fake = Join-Path (New-Item -ItemType Directory (Join-Path $work 'bash-stub')).FullName 'dotnet'
        [IO.File]::WriteAllText($fake, "#!/usr/bin/env bash`necho `"ran `$*`"`n")
        $ci = $env:GITHUB_ACTIONS
        $os = $env:OSTYPE
        try {
            foreach ($case in @(@('true', $os, 'in GitHub Actions'), @($null, 'linux-gnu', 'off Windows'))) {
                $env:GITHUB_ACTIONS = $case[0]
                $env:OSTYPE = $case[1]
                $out = Invoke-CaseProcess 'a direct Git Bash build' $gitBash `
                    @($bashWrapper, '-Timeout', '5m', '--', $fake.Replace('\', '/'), 'build', 'x') -IncludeError
                Assert ($LASTEXITCODE -eq 0 -and "$out" -ceq 'ran build x' -and -not (Test-Path $env:MAJIK_TEST_SLOT_DIR)) `
                    "a build runs directly $($case[2]): exit $LASTEXITCODE, $out"
            }
            $env:GITHUB_ACTIONS = $null
            $env:OSTYPE = $os
            # PowerShell launches the Windows build. Use the native stand-in
            # here so Windows does not open its chooser for the shell script.
            $out = Invoke-CaseProcess 'a local Git Bash build slot' $gitBash `
                @($bashWrapper, '--', $stubDotnet.Replace('\', '/'), 'build', 'x') -IncludeError
            Assert ($LASTEXITCODE -eq 0 -and "$out" -ceq 'build x' -and
                (Test-Path (Join-Path $env:MAJIK_TEST_SLOT_DIR 'build-1.lock'))) 'and in a build slot here'
        } finally {
            $env:GITHUB_ACTIONS = $ci
            $env:OSTYPE = $os
        }
    }
}   # end of part 2

if ($CompilerOnly -or $Part -ne '1') {
    Write-Host 'Compiler heap limit'
    . (Join-Path $PSScriptRoot 'test-slot-compiler.ps1')
    $source = Join-Path $work 'SDK Roslyn'
    $cache = Join-Path $work 'compiler cache'
    [void][IO.Directory]::CreateDirectory((Join-Path $source 'bincore'))
    [void][IO.Directory]::CreateDirectory((Join-Path $source 'binfx'))
    $configName = 'bincore\VBCSCompiler.runtimeconfig.json'
    $config = '{"runtimeOptions":{"configProperties":{"System.GC.Server":true}}}'
    Set-Content (Join-Path $source $configName) $config
    Set-Content (Join-Path $source 'bincore\csc.runtimeconfig.json') $config
    Set-Content (Join-Path $source 'Microsoft.Build.Tasks.CodeAnalysis.dll') 'compiler task'
    $bounded = Get-BoundedRoslyn $source $cache 12GB
    Assert ((Get-BoundedRoslyn $source $cache 12GB) -eq $bounded) 'reuses one toolset for the same SDK and limit'
    $other = Get-BoundedRoslyn $source $cache 8GB
    Assert ($other -ne $bounded) 'a different limit has a different server path'
    $settings = (Get-Content (Join-Path $bounded $configName) -Raw | ConvertFrom-Json).runtimeOptions.configProperties
    Assert ($settings.'System.GC.Server' -and $settings.'System.GC.HeapHardLimit' -eq 12GB) 'sets the server runtime limit in bytes and retains server GC'
    Assert ((Get-Content (Join-Path $source $configName)) -ceq $config -and
        (Get-Content (Join-Path $bounded 'bincore\csc.runtimeconfig.json')) -ceq $config) 'leaves the installed compiler and standalone compiler settings alone'
    Assert (Test-Path (Join-Path $bounded 'Microsoft.Build.Tasks.CodeAnalysis.dll')) 'the copy contains the matching build task'
    Assert (-not (Test-Path (Join-Path $bounded 'binfx'))) 'copies only the .NET SDK toolset'

    # A dotnet whose SDK has no compiler settings.
    $bare = Join-Path $work 'bare dotnet'
    [void][IO.Directory]::CreateDirectory($bare)
    Set-Content (Join-Path $bare 'dotnet.cmd') '@echo 10.0.100'
    $thrown = $null
    try { $null = Get-BoundedCompilerArguments (Join-Path $bare 'dotnet.cmd') @('build') } catch { $thrown = "$_" }
    Assert ($thrown -match 'no compiler settings') 'an SDK without the compiler settings is reported, not skipped'

    # Observe both entry points without starting a compiler.
    $fixture = Join-Path $work 'compiler wrapper'
    [void][IO.Directory]::CreateDirectory($fixture)
    Copy-Item -LiteralPath $wrapper, $bashWrapper -Destination $fixture
    $fixtureWrapper = Join-Path $fixture 'test-slot.ps1'
    $fixtureBash = (Join-Path $fixture 'test-slot.sh').Replace('\', '/')
    Set-Content (Join-Path $fixture 'test-slot-compiler.ps1') @'
function Get-BoundedCompilerArguments([string] $Dotnet, [string[]] $Arguments) {
    if (Test-Path (Join-Path $PSScriptRoot 'fail')) { throw 'toolset unavailable' }
    Set-Content (Join-Path $PSScriptRoot 'configured') $Arguments[0]
    '--verbosity:quiet'
}
'@
    $configured = Join-Path $fixture 'configured'
    $ci = $env:CI
    $actions = $env:GITHUB_ACTIONS
    $env:CI = $env:GITHUB_ACTIONS = $null
    try {
        $null = Invoke-CaseWrapper 'PowerShell configures a local build' $fixtureWrapper @('--', 'dotnet', 'build', '--help') -IncludeError
        Assert ($LASTEXITCODE -eq 0 -and (Get-Content $configured) -eq 'build') 'PowerShell configures a local build'
        Remove-Item -LiteralPath $configured -ErrorAction SilentlyContinue
        $null = Invoke-CaseProcess 'Git Bash configures a local build' $gitBash @($fixtureBash, '--', 'dotnet', 'build', '--help') -IncludeError
        Assert ($LASTEXITCODE -eq 0 -and (Get-Content $configured) -eq 'build') 'Git Bash configures a local build'
        Remove-Item -LiteralPath $configured -ErrorAction SilentlyContinue
        $null = Invoke-CaseWrapper 'a build in a normal slot is configured' $fixtureWrapper `
            @('--', $shell, '-NoProfile', '-File', $fixtureWrapper, '--', 'dotnet', 'build', '--help') -IncludeError
        Assert ($LASTEXITCODE -eq 0 -and (Get-Content $configured) -eq 'build') 'a build in a normal slot gets the same configuration'
        Remove-Item -LiteralPath $configured -ErrorAction SilentlyContinue

        $null = Invoke-CaseWrapper 'a game run skips compiler configuration' $fixtureWrapper @('--', 'dotnet', 'run', '--help') -IncludeError
        Assert ($LASTEXITCODE -eq 0 -and -not (Test-Path -LiteralPath $configured)) 'a game run skips the compiler configuration'
        $null = Invoke-CaseWrapper 'a test run skips compiler configuration' $fixtureWrapper @('--', 'dotnet', 'test', '--help') -IncludeError
        Assert ($LASTEXITCODE -eq 0 -and -not (Test-Path -LiteralPath $configured)) 'a test run skips the compiler configuration'
        Set-Content (Join-Path $fixture 'fail') x
        $said = Invoke-CaseWrapper 'a compiler configuration failure' $fixtureWrapper @('--', 'dotnet', 'build', '--help') -IncludeError
        $warnings = @($said | Where-Object { $_ -match 'could not configure the compiler heap limit' })
        Assert ($LASTEXITCODE -eq 0 -and $warnings.Count -eq 1) 'a toolset setup failure warns once and runs the original command'
        Remove-Item -LiteralPath (Join-Path $fixture 'fail')

        $env:GITHUB_ACTIONS = 'true'
        $null = Invoke-CaseWrapper 'PowerShell leaves CI builds alone' $fixtureWrapper @('--', 'dotnet', 'build', '--help') -IncludeError
        Assert ($LASTEXITCODE -eq 0 -and -not (Test-Path -LiteralPath $configured)) 'the PowerShell entry point leaves GitHub Actions builds alone'
        $null = Invoke-CaseProcess 'Git Bash leaves CI builds alone' $gitBash @($fixtureBash, '--', 'dotnet', 'build', '--help') -IncludeError
        Assert ($LASTEXITCODE -eq 0 -and -not (Test-Path -LiteralPath $configured)) 'the Git Bash entry point leaves GitHub Actions builds alone'
    } finally {
        $env:CI = $ci
        $env:GITHUB_ACTIONS = $actions
    }
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'slots'
}
} catch {
    [Console]::Error.WriteLine($_.ToString())
    $script:failures++
} finally {
    foreach ($process in $started) {
        if (-not $process.HasExited) { & taskkill /T /F /PID $process.Id 2>$null | Out-Null }
    }
    foreach ($name in @('a', 'b', 'c', 'd', 'e', 'f', 'g', 'h', 'i', 'j', 'k', 'l', 'm', 'n', 'o', 'p', 'q', 'r', 't', 'u', 'v', 'w', 'x', 'y', 'z',
            'mutant1', 'mutant2', 'between') + @(1..5 | ForEach-Object { "l$_"; "s$_" }) +
            @(1..3 | ForEach-Object { "normal$_"; "light$_"; "bs$_" }) + @(1..8 | ForEach-Object { "b$_" }) +
            'bw', 'bx', 'by', 'nested', 'again', 'tested', 'ta', 'tc' + @(1..8 | ForEach-Object { "tm$_" })) { Release $name }
    foreach ($file in Get-ChildItem $work -Include *.grandchild, *.server -Recurse -File) {
        $left = Get-Process -Id ([int](Get-Content $file)) -ErrorAction SilentlyContinue
        # Started after the file was written: the id was reused, not ours.
        if ($left -and $left.ProcessName -match 'pwsh|powershell' -and $left.StartTime -le $file.LastWriteTime) {
            Stop-Process $left -Force
        }
    }
    Start-Sleep -Seconds 1
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
    $env:MAJIK_TEST_SLOT_DIR = $null
}

if ($script:failures) { Write-Host "$($script:failures) failed"; exit 1 }
Write-Host 'all passed'
exit 0
