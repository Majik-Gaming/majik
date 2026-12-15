<#
Tests of test-slot.ps1, with trivial child commands and a private slot folder
(real test runs on the machine are neither blocked nor counted).

  pwsh -NoProfile -File tools/test-slot.tests.ps1

Takes about two minutes. Windows only. Keep this file ASCII.
#>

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

# Holds until told to let go (or 90 s, so a failed test leaves nothing behind).
$holdScript = Join-Path $work 'hold.ps1'
Set-Content $holdScript @'
param($Dir, $Name)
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

function Test-Running([string] $Name) { Test-Path (Join-Path $work "$Name.started") }
function Release([string] $Name) { Set-Content (Join-Path $work "$Name.release") x }
function Get-Id([string] $File) { [int](Get-Content (Join-Path $work $File)) }
function Test-Alive([int] $Id) { [bool](Get-Process -Id $Id -ErrorAction SilentlyContinue) }
# The command of a run: the child of its wrapper.
function Get-CommandId($Wrapper) {
    (Get-CimInstance Win32_Process -Filter "ParentProcessId=$($Wrapper.Id) AND Name<>'conhost.exe'").ProcessId
}
function Get-Waiting([string] $Name) {
    $path = Join-Path $work "$Name.err"
    if (Test-Path $path) { @(Get-Content $path | Where-Object { $_ -like 'test-slot: waiting*' }) } else { @() }
}

try {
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
    $command = Get-CommandId $t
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
    $u = Start-Holder 'u' @('-Slots', '1') $treeScript @('-Server')
    Assert (Wait-Until { Test-Running 'u' }) 'it runs'
    $grandchild = Get-Id 'u.grandchild'
    $server = Get-Id 'u.server'
    Release 'u'
    Assert ($u.WaitForExit(30000) -and $u.ExitCode -eq 0) 'it finishes with exit code 0'
    Assert (-not (Test-Alive $grandchild)) 'the grandchild it left is gone'
    Assert (Test-Alive $server) 'the compiler server is left running'
    $v = Start-Holder 'v' @('-Slots', '1') $treeScript
    Assert (Wait-Until { Test-Running 'v' } 15) 'and does not hold the slot'
    $grandchild = Get-Id 'v.grandchild'
    Stop-Process -Id (Get-CommandId $v) -Force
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
    Assert (Wait-Until { Test-Running 'g' }) '-Slots 2 overrides the variable'

    Write-Host 'Missing command'
    # Windows PowerShell 5.1 makes redirected native stderr an error; expected from here on.
    $ErrorActionPreference = 'Continue'
    $watch = [Diagnostics.Stopwatch]::StartNew()
    & $shell -NoProfile -ExecutionPolicy Bypass -File $wrapper -- no-such-command-4541 2>$null
    Assert ($LASTEXITCODE -eq 127 -and $watch.Elapsed.TotalSeconds -lt 20) 'fails at once with 127, without waiting for a slot'
    Release 'e'; Release 'f'; Release 'g'
    Assert ($e.WaitForExit(30000) -and $f.WaitForExit(30000) -and $g.WaitForExit(30000)) 'all three finish'
    $env:MAJIK_TEST_SLOTS = $null

    Write-Host 'Pass-through, started with -File'
    $given = @('-p:Foo=bar', '-v:q', '-c', 'Release', '--filter', 'A~b|C=d', 'with space', '--', '-s')
    $expected = ($given | ForEach-Object { "arg<$_>" }) -join "`n"
    $out = & $shell -NoProfile -ExecutionPolicy Bypass -File $wrapper -Slots 1 -- $shell -NoProfile -ExecutionPolicy Bypass -File $emitScript @given 2>$null
    $code = $LASTEXITCODE
    Assert ($code -eq 7) "exit code passes through (got $code)"
    Assert (($out -join "`n") -ceq $expected) "arguments and stdout pass through unchanged: $($out -join ' ')"
    # The raw streams, without this shell's redirection in between.
    $streams = Start-Process $shell -PassThru -NoNewWindow -Wait `
        -RedirectStandardOutput (Join-Path $work 'streams.out') -RedirectStandardError (Join-Path $work 'streams.err') `
        -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$wrapper`"", '--',
            "`"$shell`"", '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$emitScript`"", 'x')
    Assert ((Get-Content (Join-Path $work 'streams.out') -Raw).Trim() -ceq 'arg<x>') 'stdout is the command''s alone'
    Assert ((Get-Content (Join-Path $work 'streams.err') -Raw).Trim() -ceq 'to-stderr') 'stderr is the command''s alone'

    Write-Host 'Pass-through, called from a PowerShell session'
    $out = & $wrapper -- $shell -NoProfile -ExecutionPolicy Bypass -File $emitScript -p:Foo=bar -v:q -c Release --filter 'A~b|C=d' 'with space' -- -s 2>$null
    $code = $LASTEXITCODE
    Assert ($code -eq 7) "exit code passes through (got $code)"
    Assert (($out -join "`n") -ceq $expected) "arguments and stdout pass through unchanged: $($out -join ' ')"
    Assert (-not $env:MAJIK_TEST_SLOT_HELD) 'the session is left as it was'
    Assert (@(Get-ChildItem $env:MAJIK_TEST_SLOT_DIR | Where-Object Length -gt 0).Count -le 1) `
        'a released slot is left empty (only the killed holder''s record may remain)'

    Write-Host 'A .ps1 command'
    $paramScript = Join-Path $work 'param.ps1'
    Set-Content $paramScript 'param($Filter) "filter=$Filter"; exit 5'
    $out = & $wrapper -- $paramScript -Filter abc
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
    $parent = Start-Process $shell -PassThru -NoNewWindow -ArgumentList @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$spawnScript`"", "`"$work`"")
    $null = $parent.Handle
    $parent.WaitForExit()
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
    $parent = Start-Process $shell -PassThru -NoNewWindow -ArgumentList @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$spawnScript`"", "`"$work`"")
    $null = $parent.Handle
    $parent.WaitForExit()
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
        $process = Start-Process $shell -PassThru -WindowStyle Hidden -ArgumentList @(
            '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$wrapper`"", '-Slots', '1', '--',
            "`"$shell`"", '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$Script`"", "`"$work`"", $Name)
        $null = $process.Handle
        $started.Add($process)
        return $process
    }
    function Send-CtrlC($Process) {
        Start-Process $shell -Wait -WindowStyle Hidden -ArgumentList @(
            '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$interruptScript`"", $Process.Id)
    }
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'ctrlc'
    $i = Start-InConsole 'i' $treeScript
    Assert (Wait-Until { Test-Running 'i' }) 'one runs'
    $grandchild = Get-Id 'i.grandchild'
    $j = Start-InConsole 'j'
    Start-Sleep -Seconds 4
    Send-CtrlC $j
    Assert ($j.WaitForExit(30000) -and $j.ExitCode -eq 130 -and -not (Test-Running 'j')) 'while waiting: 130, never ran'
    Send-CtrlC $i
    Assert ($i.WaitForExit(30000) -and $i.ExitCode -eq 130) 'while running: 130'
    Assert (-not (Test-Alive $grandchild)) 'the grandchild is gone'
    $k = Start-Holder 'k' @('-Slots', '1')
    Assert (Wait-Until { Test-Running 'k' } 20) 'the slot is free again'
    Release 'k'
    $null = $k.WaitForExit(30000)
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'slots'

    Write-Host 'A run over its time limit (#5795)'
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'limit'
    $limited = Start-Holder 'l' @('-Slots', '1', '-Timeout', '8s') $treeScript
    Assert (Wait-Until { Test-Running 'l' }) 'it runs'
    $grandchild = Get-Id 'l.grandchild'
    $command = Get-CommandId $limited
    $after = Start-Holder 'm' @('-Slots', '1', '-Timeout', '1m')
    Assert ((Wait-Until { (Get-Waiting 'm').Count -gt 0 }) -and -not (Test-Running 'm')) 'the next one waits for the slot'
    Assert ($limited.WaitForExit(30000) -and $limited.ExitCode -eq 124) "exit code 124 (got $(if ($limited.HasExited) { $limited.ExitCode }))"
    $said = @(Get-Content (Join-Path $work 'l.err') -ErrorAction SilentlyContinue) -join "`n"
    Assert ($said -match 'test-slot: time limit of 8 s exceeded' -and $said -match 'tree\.ps1') "a line names the limit and the command: $said"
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
        & $shell -NoProfile -ExecutionPolicy Bypass -File $wrapper -Timeout $bad -- cmd /c exit 0 2>$null
        Assert ($LASTEXITCODE -eq 2) "-Timeout '$bad' fails with 2 (got $LASTEXITCODE)"
    }
    & $shell -NoProfile -ExecutionPolicy Bypass -File $wrapper -Timeout:24h -- cmd /c exit 0 2>$null
    Assert ($LASTEXITCODE -eq 0) "-Timeout:24h is accepted (got $LASTEXITCODE)"
    $null = & $wrapper -Timeout 8s -- $shell -NoProfile -Command 'Start-Sleep 60' 2>&1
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
    # Stands in for a holder: a slot file held open with a record of our own.
    function Lock-Slot([int] $Number, [hashtable] $Record) {
        $stream = [IO.File]::Open((Join-Path $env:MAJIK_TEST_SLOT_DIR "slot-$Number.lock"), 'Create', 'Write', 'Read')
        $bytes = [Text.Encoding]::UTF8.GetBytes(($Record | ConvertTo-Json -Compress))
        $stream.Write($bytes, 0, $bytes.Length)
        $stream.Flush()
        return $stream
    }
    # One from a wrapper that records no limit, two hours old; one that will pass
    # its limit while the other run waits.
    $old = Lock-Slot 1 @{ pid = 11; since = [DateTime]::UtcNow.AddHours(-2).Ticks; cwd = 'x'; command = 'old' }
    $soon = Lock-Slot 2 @{ pid = 22; since = [DateTime]::UtcNow.Ticks; cwd = 'x'; command = 'soon'; limit = 12 }
    try {
        $p = Start-Holder 'p' @('-Slots', '2')
        Assert (Wait-Until { (Get-Waiting 'p').Count -gt 0 }) 'it waits'
        $line = @(Get-Waiting 'p')[0]
        Assert ($line -match 'pid 11 [^;]*\[held 120 min, over the default 30 min limit') "the old holder is marked: $line"
        Assert ($line -notmatch 'pid 22 [^;]*\[held') 'the young one is not'
        Assert (Wait-Until { (Get-Waiting 'p').Count -gt 1 } 30) 'a holder that becomes overdue gets a second line'
        $line = @(Get-Waiting 'p')[-1]
        Assert ($line -match 'pid 22 [^;]*\[held \d+ s, over its 12 s limit\]') "which marks it: $line"
        Start-Sleep -Seconds 3
        Assert (@(Get-Waiting 'p').Count -eq 2) 'and no third line'
    } finally {
        $old.Dispose()
        $soon.Dispose()
    }
    Assert (Wait-Until { Test-Running 'p' } 15) 'it runs once a slot frees'
    Release 'p'
    $null = $p.WaitForExit(30000)

    Write-Host 'Hang evidence for "dotnet test"'
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'blame'
    $echo = Join-Path $work 'echo'
    New-Item -ItemType Directory $echo | Out-Null
    Set-Content (Join-Path $echo 'dotnet.cmd') '@echo %*'
    $stubDotnet = Join-Path $echo 'dotnet.cmd'
    function Get-Given([string[]] $Arguments, [string[]] $Options = @()) {
        (& $shell -NoProfile -ExecutionPolicy Bypass -File $wrapper @Options -- $stubDotnet @Arguments 2>$null) -join "`n"
    }
    $blame = '--blame-hang --blame-hang-timeout {0}s --blame-hang-dump-type mini'
    $got = Get-Given 'test', 'P', '--no-build'
    Assert ($got -ceq "test P --no-build $($blame -f 600)") "a third of the default limit: $got"
    $got = Get-Given @('test', 'P') @('-Timeout', '2m')
    Assert ($got -ceq "test P $($blame -f 40)") "a third of the limit given: $got"
    $got = Get-Given 'test', 'P', '--', 'A.B=1'
    Assert ($got -ceq "test P $($blame -f 600) -- A.B=1") "before the run settings: $got"
    $got = Get-Given 'test', 'P', '--blame-hang-timeout', '5m'
    Assert ($got -ceq 'test P --blame-hang-timeout 5m') "the caller's own hang settings win: $got"
    $got = Get-Given 'build', 'P'
    Assert ($got -ceq 'build P') "only for test: $got"
    $env:MAJIK_TEST_SLOT_DIR = Join-Path $work 'slots'

    Write-Host 'Git Bash'
    # <Git>\mingw64\libexec\git-core -> <Git>\bin\bash.exe (the bash on PATH may be WSL's)
    $gitBash = Join-Path ([IO.Path]::GetFullPath((Join-Path (& git --exec-path) '..\..\..'))) 'bin\bash.exe'
    if (Test-Path $gitBash) {
        $bashScript = Join-Path $work 'emit marker.sh'
        [IO.File]::WriteAllText($bashScript, 'printf "shell-marker<%s>\n" "$1"' + "`nexit 3`n")
        $out = & $wrapper -Timeout 20s -- $bashScript 'with space' 2>$null
        $code = $LASTEXITCODE
        Assert ($code -eq 3 -and ($out -join "`n") -ceq 'shell-marker<with space>') "direct .sh command runs and exits 3 (got $code)"

        Push-Location $work
        try {
            $out = & $gitBash $bashWrapper -Timeout 20s -- './emit marker.sh' 'with space' 2>$null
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
            $out = & $name -NoProfile -ExecutionPolicy Bypass -File $call 2>$null
            $code = $LASTEXITCODE
            $want = -join ($hostile | ForEach-Object { "<$_>" })
            Assert ($code -eq 0 -and "$out" -ceq $want) "a .sh gets its arguments unchanged under $name (exit $code, $out)"
        }
        $env:SLOT_TEST_WRAPPER = $env:SLOT_TEST_SCRIPT = $null

        $killed = Join-Path $work 'killed.sh'
        [IO.File]::WriteAllText($killed, 'kill -9 $$' + "`n")
        & $wrapper -Timeout 20s -- $killed 2>$null
        $code = $LASTEXITCODE
        Assert ($code -eq 137) "a .sh that is killed exits 137 (got $code)"
        & $gitBash $bashWrapper -Timeout 20s -- ($killed.Replace('\', '/')) 2>$null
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

        $out = & $gitBash $bashWrapper -Slots 1 -- $shell -NoProfile -ExecutionPolicy Bypass -File $emitScript @given 2>$null
        $code = $LASTEXITCODE
        Assert ($code -eq 7) "exit code passes through (got $code)"
        Assert (($out -join "`n") -ceq $expected) "arguments and stdout pass through unchanged: $($out -join ' ')"

        $null = & $gitBash $bashWrapper -Slots 1 -Timeout 5s -- $shell -NoProfile -Command 'Start-Sleep 60' 2>$null
        Assert ($LASTEXITCODE -eq 124) "a run over its limit exits 124 (got $LASTEXITCODE)"

        # --guards, with a stand-in for dotnet that records each call and exits as told.
        $stub = Join-Path $work 'stub'
        $calls = Join-Path $stub 'calls.txt'
        New-Item -ItemType Directory $stub | Out-Null
        $holders = Join-Path $stub 'holders.txt'
        # Each call also writes down who holds slot 1 as the call runs.
        Set-Content (Join-Path $stub 'dotnet.cmd') "@echo %2>>`"$calls`"",
            "@type `"%MAJIK_TEST_SLOT_DIR%\slot-1.lock`" >> `"$holders`" 2>nul", "@echo.>>`"$holders`"", '@exit /b %STUB_EXIT%'
        $path = $env:PATH
        $env:PATH = "$stub;$path"
        try {
            $projects = @(Get-ChildItem (Join-Path $PSScriptRoot '..\*\*.csproj') |
                Where-Object { $_.Directory.Name.Split('.') -contains 'Tests' }).Count
            # What each project's run exits with; what --guards must exit with, after how many runs.
            foreach ($case in @(@(0, 0, $projects), @(1, 1, $projects), @(130, 130, 1))) {
                $env:STUB_EXIT = $case[0]
                Remove-Item $calls -ErrorAction SilentlyContinue
                $null = & $gitBash $bashWrapper --guards --no-build 2>&1
                $code = $LASTEXITCODE
                $ran = @(Get-Content $calls -ErrorAction SilentlyContinue).Count
                Assert ($code -eq $case[1] -and $ran -eq $case[2]) "--guards when runs exit $($case[0]): exit $code after $ran of $projects projects"
            }
            # One slot for the whole run (#5245): with a single slot, a run that took one
            # for each project would wait for its own parent's slot and never end.
            $env:STUB_EXIT = 0
            Remove-Item $calls, $holders -ErrorAction SilentlyContinue
            $single = Start-Process $gitBash -PassThru -NoNewWindow -ArgumentList (
                @($bashWrapper, '-Slots', '1', '--guards', '--no-build') | ForEach-Object { '"' + $_.Replace('\', '/') + '"' })
            $started.Add($single)
            $ended = $single.WaitForExit(120000)
            $ran = @(Get-Content $calls -ErrorAction SilentlyContinue).Count
            Assert ($ended -and $single.ExitCode -eq 0 -and $ran -eq $projects) "--guards with one slot ends and runs every project: ended $ended, exit $(if ($ended) { $single.ExitCode }), $ran of $projects projects"
            $distinct = @(Get-Content $holders -ErrorAction SilentlyContinue | Where-Object { $_ } | Sort-Object -Unique).Count
            Assert ($distinct -eq 1) "--guards takes one slot for every project: $distinct different holders"
            # The sweep's own limit (#5795).
            foreach ($case in @(@(@(), 3600), @(@('-Timeout', '5m'), 300), @(@('-Timeout:2h'), 7200))) {
                Remove-Item $holders -ErrorAction SilentlyContinue
                $options = @($case[0])
                $null = & $gitBash $bashWrapper @options --guards --no-build 2>&1
                $code = $LASTEXITCODE
                $record = Get-Content $holders -ErrorAction SilentlyContinue | Where-Object { $_ } | Select-Object -First 1
                $limit = if ($record) { ($record | ConvertFrom-Json).limit }
                Assert ($code -eq 0 -and $limit -eq $case[1]) "--guards $options holds its slot for at most $($case[1]) s (got $limit, exit $code)"
            }
            # A project that hangs: the sweep stops, and the slot is free again.
            Set-Content (Join-Path $stub 'dotnet.cmd') "@echo %2>>`"$calls`"", '@ping -n 60 127.0.0.1 >nul'
            Remove-Item $calls -ErrorAction SilentlyContinue
            $out = & $gitBash $bashWrapper -Slots 1 -Timeout 8s --guards --no-build 2>&1
            $code = $LASTEXITCODE
            $ran = @(Get-Content $calls -ErrorAction SilentlyContinue).Count
            Assert ($code -eq 124 -and $ran -eq 1) "--guards over its limit: exit $code after $ran project"
            Assert (($out -join "`n") -match 'time limit of 8 s exceeded') 'and says so'
            $null = & $gitBash $bashWrapper -Slots 1 -Timeout 20s -- cmd //c exit 0 2>&1
            Assert ($LASTEXITCODE -eq 0) 'and leaves the slot free'
        } finally {
            $env:PATH = $path
            $env:STUB_EXIT = $null
        }
    } else {
        Assert $false "Git Bash not found at $gitBash"
    }
} finally {
    foreach ($process in $started) {
        if (-not $process.HasExited) { & taskkill /T /F /PID $process.Id 2>$null | Out-Null }
    }
    foreach ($name in 'a', 'b', 'c', 'd', 'e', 'f', 'g', 'h', 'i', 'j', 'k', 'l', 'm', 'n', 'o', 'p', 't', 'u', 'v', 'w', 'x', 'y') { Release $name }
    foreach ($file in Get-ChildItem $work -Include *.grandchild, *.server -Recurse) {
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
