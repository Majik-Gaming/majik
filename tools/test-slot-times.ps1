<#
Summarizes the wait and run times test-slot.ps1 records, over a range of UTC days.

  tools/test-slot-times.ps1                                  # all that is kept
  tools/test-slot-times.ps1 -From 2026-12-21 -To 2026-12-21  # one day; both inclusive

-Path names another record folder (default: MAJIK_TEST_SLOT_LOG_DIR, else
%LOCALAPPDATA%\majik\test-slot-times). Times are in seconds. "no-slot" runs were
stopped while they waited. Tests: tools/test-slot.tests.ps1. Keep this file ASCII.
#>
param([string] $From, [string] $To, [string] $Path)

$ErrorActionPreference = 'Stop'
$invariant = [Globalization.CultureInfo]::InvariantCulture

function Read-Day([string] $Text, [string] $Option) {
    $day = [DateTime]::MinValue
    $style = [Globalization.DateTimeStyles]'AssumeUniversal, AdjustToUniversal'
    if ([DateTime]::TryParseExact($Text, 'yyyy-MM-dd', $invariant, $style, [ref]$day)) { return $day }
    [Console]::Error.WriteLine("test-slot-times: $Option takes a date as yyyy-MM-dd, not '$Text'")
    exit 2
}

$first = if ($From) { Read-Day $From '-From' } else { [DateTime]::MinValue }
$end = if ($To) { (Read-Day $To '-To').AddDays(1) } else { [DateTime]::MaxValue }
if (-not $Path) { $Path = $env:MAJIK_TEST_SLOT_LOG_DIR }
if (-not $Path) { $Path = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'majik\test-slot-times' }
$Path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)

$records = New-Object Collections.Generic.List[object]
$oldest = $null
$bad = 0
foreach ($file in 'times.1.jsonl', 'times.jsonl') {
    $full = Join-Path $Path $file
    if (-not (Test-Path -LiteralPath $full)) { continue }
    # Shared so that reading never costs a running wrapper its line.
    $stream = [IO.File]::Open($full, 'Open', 'Read', 'ReadWrite, Delete')
    try { $text = (New-Object IO.StreamReader($stream)).ReadToEnd() } finally { $stream.Dispose() }
    foreach ($line in $text -split "`n") {
        if (-not $line.Trim()) { continue }
        try {
            $entry = $line | ConvertFrom-Json
            # PowerShell 7 reads the time as a DateTime, Windows PowerShell as text.
            $start = if ($entry.start -is [DateTime]) { $entry.start.ToUniversalTime() }
                else { [DateTimeOffset]::Parse($entry.start, $invariant).UtcDateTime }
            if (-not $entry.category -or $null -eq $entry.waitMs -or $null -eq $entry.exit) { throw 'incomplete' }
        } catch { $bad++; continue }
        if ($null -eq $oldest -or $start -lt $oldest) { $oldest = $start }
        if ($start -ge $first -and $start -lt $end) { $records.Add($entry) }
    }
}

if ($bad) { "skipped $bad unreadable line(s)" }
if ($From -and $oldest -and $oldest -ge $first.AddDays(1)) {
    "the record only goes back to $($oldest.ToString('yyyy-MM-dd HH:mm', $invariant)) UTC"
}
$range = "$(if ($From) { $From } else { 'the start' }) to $(if ($To) { $To } else { 'now' }) (UTC)"
if (-not $records.Count) { "no runs recorded from $range"; exit 0 }

# Nearest rank.
function Get-Percentile([double[]] $Sorted, [double] $Share) {
    if (-not $Sorted.Count) { return 0 }
    $Sorted[[Math]::Max(0, [int][Math]::Ceiling($Share * $Sorted.Count) - 1)]
}

function Format-Row([string] $Name, [object[]] $Rows) {
    $waits = [double[]]@($Rows | ForEach-Object { $_.waitMs / 1000 } | Sort-Object)
    $runs = [double[]]@($Rows | Where-Object { $null -ne $_.runMs } | ForEach-Object { $_.runMs / 1000 } | Sort-Object)
    $wait = [double]($waits | Measure-Object -Sum).Sum
    $run = [double]($runs | Measure-Object -Sum).Sum
    [string]::Format($invariant, '{0,-22} {1,5} {2,7} {3,8} {4,6} {5,4} {6,10:0} {7,8:0.0} {8,8:0.0} {9,10:0} {10,8:0.0} {11,8:0.0}',
        $Name, $Rows.Count, ($Rows.Count - $runs.Count),
        @($Rows | Where-Object { $_.filter }).Count, @($Rows | Where-Object { $_.exit -ne 0 }).Count,
        @($Rows | Where-Object { $_.exit -eq 124 }).Count,
        $wait, (Get-Percentile $waits 0.5), (Get-Percentile $waits 0.9),
        $run, (Get-Percentile $runs 0.5), (Get-Percentile $runs 0.9))
}

"test-slot times from $range, seconds"
'{0,-22} {1,5} {2,7} {3,8} {4,6} {5,4} {6,10} {7,8} {8,8} {9,10} {10,8} {11,8}' -f `
    'category', 'runs', 'no-slot', 'filtered', 'failed', '124', 'wait sum', 'wait p50', 'wait p90', 'run sum', 'run p50', 'run p90'
foreach ($group in $records | Group-Object category | Sort-Object Name) { Format-Row $group.Name @($group.Group) }
# Light runs and builds wait for slots of their own, so they are not in the totals.
$tests = @($records | Where-Object { $_.category -notin 'light', 'build', 'focused-build' })
if ($tests.Count) {
    Format-Row 'all tests' $tests
    $wait = [double]($tests | Measure-Object waitMs -Sum).Sum
    $total = $wait + [double]($tests | ForEach-Object { [double]$_.runMs } | Measure-Object -Sum).Sum
    if ($total) { [string]::Format($invariant, 'Waiting was {0:0}% of the time these runs spent in the wrapper.', 100 * $wait / $total) }
}
exit 0
