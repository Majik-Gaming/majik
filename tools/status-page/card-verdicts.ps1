
# Judge the embedded pool and record snapshots with the same predicate as the catalog.
param(
    [Parameter(Mandatory)][string]$Bin,
    [Parameter(Mandatory)][string]$Revision,
    [Parameter(Mandatory)][string]$Out,
    [Parameter(Mandatory)][string]$Plan,
    [Parameter(Mandatory)][string]$Objects
)
$ErrorActionPreference = 'Stop'
try {
    if ($Revision -notmatch '\A[0-9a-fA-F]{40}\z') { throw 'A full Git commit SHA is required.' }
    $file = Join-Path $Bin 'Majik.Core.dll'
    $pack = Join-Path $Bin 'Majik.DefinitionPack.dll'
    $assemblies = @($file)
    if (Test-Path -LiteralPath $pack) { $assemblies += $pack }
    foreach ($assembly in $assemblies) {
        $version = (Get-Item -LiteralPath $assembly).VersionInfo.ProductVersion
        if (-not $version.EndsWith("+$Revision", [StringComparison]::OrdinalIgnoreCase)) {
            [Console]::Error.WriteLine('The card judge requires the requested revision. Build with -p:MajikStampCommit=true.')
            exit 2
        }
    }
    $core = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $file).Path)
    $pool = [Majik.Core.CardData.EmbeddedCardRepository]::Shared.Search(
        $null, $false, [int]::MaxValue, $null, $null, $null)
    $records = [Majik.Core.CardData.CardRecords]::All
    $planData = Get-Content -Raw -LiteralPath $Plan | ConvertFrom-Json -AsHashtable -Depth 10
    $seed = $core.GetType('Majik.Core.CardData.CardSeed', $true)
    $objectsFile = [IO.File]::OpenRead($Objects)
    $editions = @{}
    $parsed = @{}

    function Read-Object([string]$id) {
        $location = $planData.objects[$id]
        if ($null -eq $location) { throw 'A requested card object is missing.' }
        $bytes = [byte[]]::new($location.size)
        $objectsFile.Position = $location.offset
        $objectsFile.ReadExactly($bytes)
        return ,$bytes
    }

    function Get-Edition([string]$id) {
        if (!$editions.ContainsKey($id)) {
            $cards = $pool
            if ($id -ne $planData.currentPool) {
                $stream = [IO.MemoryStream]::new((Read-Object $id), $false)
                try {
                    $seedRows = $seed.GetMethod('Read').Invoke($null, @(,$stream))
                    $cards = $seed.GetMethod('ToEntities').Invoke($null, @(,$seedRows))
                } finally { $stream.Dispose() }
            }
            $byName = [Collections.Generic.Dictionary[string, Majik.Core.CardData.CardEntity]]::new([StringComparer]::Ordinal)
            foreach ($card in $cards) {
                if (-not $card.IsAnotherPrinting) { $byName.Add($card.Name, $card) }
            }
            $editions[$id] = $byName
        }
        return ,$editions[$id]
    }

    function Test-Playable($card, $record) {
        $null -ne $card -and $null -eq [Majik.Core.CardData.CardRecords]::Judge($card, $record)
    }

    try {
        $current = Get-Edition $planData.currentPool
        $playable = @(foreach ($card in $current.Values) {
            if (Test-Playable $card $records[$card.Name]) { $card.Name }
        })
        $sides = [Collections.Generic.List[object]]::new()
        foreach ($query in $planData.queries) {
            $edition = Get-Edition $query.pool
            $sides.Add(@(foreach ($id in $query.records) {
                if (!$parsed.ContainsKey($id)) {
                    $text = [Text.Encoding]::UTF8.GetString((Read-Object $id))
                    $parsed[$id] = [Majik.Core.CardData.CardRecords]::Parse($text)
                }
                $record = $parsed[$id]
                if (Test-Playable $edition[$record.Card] $record) { $record.Card }
            }))
        }
        $result = @{ pool = @($current.Keys); playable = $playable; sides = $sides }
        ConvertTo-Json -InputObject $result -Depth 4 -Compress | Set-Content -Encoding utf8NoBOM -LiteralPath $Out
    } finally { $objectsFile.Dispose() }
    exit 0
} catch {
    [Console]::Error.WriteLine("The public card verdicts could not be read ($($_.Exception.GetType().Name), line $($_.InvocationInfo.ScriptLineNumber)).")
    exit 2
}
