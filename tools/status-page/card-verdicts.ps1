# Use the catalog's own card-record judge for the public pool at the build and at the 24-hour cutoff.
# The historical archive stays in scratch. No deck fixture is used here.
param(
    [Parameter(Mandatory)][string]$Bin,
    [Parameter(Mandatory)][string]$Revision,
    [Parameter(Mandatory)][string]$Out,
    [string]$BaselineArchive
)
$ErrorActionPreference = 'Stop'
try {
    $file = Join-Path $Bin 'Majik.Core.dll'
    if ($Revision -notmatch '\A[0-9a-fA-F]{40}\z') { throw 'A full Git commit SHA is required.' }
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
    function Get-Playable($cards, $proofs) {
        foreach ($card in $cards) {
            if (-not $card.IsAnotherPrinting -and
                $null -eq [Majik.Core.CardData.CardRecords]::Judge($card, $proofs[$card.Name])) { $card.Name }
        }
    }

    $result = [ordered]@{
        pool = @($pool | ForEach-Object Name)
        playable = @(Get-Playable $pool $records)
    }
    if ($BaselineArchive) {
        $before = [Collections.Generic.Dictionary[string, Majik.Core.CardData.CardRecord]]::new([StringComparer]::Ordinal)
        $oldPool = $pool
        $archive = [System.Formats.Tar.TarReader]::new([IO.File]::OpenRead($BaselineArchive))
        try {
            while ($entry = $archive.GetNextEntry()) {
                if (-not $entry.DataStream) { continue }
                if ($entry.Name -ceq 'Majik.Core/CardData/Embedded/modern-cards.json.gz') {
                    # Use the engine's seed reader, including reversible printings and meld links.
                    $seed = $core.GetType('Majik.Core.CardData.CardSeed', $true)
                    $seedRows = $seed.GetMethod('Read').Invoke($null, @(,$entry.DataStream))
                    $oldPool = $seed.GetMethod('ToEntities').Invoke($null, @(,$seedRows))
                } elseif ($entry.Name -clike 'Majik.Core/CardData/Records/*.tsv') {
                    $reader = [IO.StreamReader]::new($entry.DataStream, [Text.Encoding]::UTF8, $true, 4096, $true)
                    try { $record = [Majik.Core.CardData.CardRecords]::Parse($reader.ReadToEnd()) }
                    finally { $reader.Dispose() }
                    $before.Add($record.Card, $record)
                }
            }
        } finally { $archive.Dispose() }
        $result.before = @(Get-Playable $oldPool $before)
    }
    ConvertTo-Json -InputObject $result -Depth 3 -Compress | Set-Content -Encoding utf8NoBOM -LiteralPath $Out
    exit 0
} catch {
    [Console]::Error.WriteLine("The public card verdicts could not be read ($($_.Exception.GetType().Name)).")
    exit 2
}
