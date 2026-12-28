# Measures the 40 selected Commander precons with the engine built at one revision, for refresh-commander.mjs.
# The deck lists are local and private: nothing here prints a card name, a list or a path. It writes deck
# names and counts only, to -Out. Exit 0 wrote the figures, 2 refused.
#
#   commander-measure.ps1 -Bin <built Majik.Console folder> -Revision <full SHA> -Four <file> -Selected <file> -Out <file>
#
# -Four holds the four stock lists (StockCommanderLists); -Selected holds all 40 decks. The four stock lists
# replace their copies in -Selected, so both figures for them come from the verified lists.
param(
    [Parameter(Mandatory)][string]$Bin,
    [Parameter(Mandatory)][string]$Revision,
    [Parameter(Mandatory)][string]$Four,
    [Parameter(Mandatory)][string]$Selected,
    [Parameter(Mandatory)][string]$Out,
    [string]$AcceptanceDecks,
    [string]$WorkNames
)
$ErrorActionPreference = 'Stop'

function Get-Canonical($cards, [string]$name) {
    $card = $cards.GetByName($name)
    if ($card) { $card.Name } else { $name }
}

try {
    if ($Revision -notmatch '\A[0-9a-fA-F]{40}\z') { throw 'A full Git commit SHA is required.' }
    $assemblies = 'Majik.Console', 'Majik.Core', 'Majik.Core.Api', 'Majik.Bot', 'Majik.Bot.Probes'
    if (Test-Path -LiteralPath (Join-Path $Bin 'Majik.DefinitionPack.dll')) { $assemblies += 'Majik.DefinitionPack' }
    foreach ($name in $assemblies) {
        $file = Join-Path $Bin "$name.dll"
        $version = (Get-Item -LiteralPath $file).VersionInfo.ProductVersion
        # --acceptance may name a revision whose pack project never stamped; the assemblies beside it did.
        $unstampedPack = $name -eq 'Majik.DefinitionPack' -and -not $version.Contains('+')
        if (-not $unstampedPack -and -not $version.EndsWith("+$Revision", [StringComparison]::OrdinalIgnoreCase)) {
            [Console]::Error.WriteLine("$name requires the requested revision. Build with -p:MajikStampCommit=true.")
            exit 2
        }
        $null = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $file).Path)
    }
    # --acceptance measures at the revision the games were played at, which may be older than MergeRows.
    if (-not [Majik.Bot.Probes.CommanderAdmission].GetMethod('MergeRows')) {
        [Console]::Error.WriteLine("This revision is too old for this script: it cannot add up repeated deck rows (Majik-Gaming/majik#6930). Measure a newer revision.")
        exit 2
    }

    $cards = [Majik.Core.CardData.EmbeddedCardRepository]::Shared
    $checking = $null
    if ($WorkNames) {
        $checking = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        foreach ($name in [IO.File]::ReadAllLines($WorkNames)) {
            $card = $cards.GetByName($name)
            if ($card -and $card.Name -ceq $name -and -not $card.IsAnotherPrinting -and
                $null -ne [Majik.Core.CardData.CardRecords]::Judge($card, [Majik.Core.CardData.CardRecords]::All[$name])) {
                $null = $checking.Add($name)
            }
        }
    }
    if ($AcceptanceDecks) {
        # A named report is for the published lists only: refuse a list that changed since its games. The figures
        # are measured the same way with or without one.
        $null = [Majik.Bot.Probes.NamedCommanderAcceptance]::ReadAsync($Selected, $AcceptanceDecks).GetAwaiter().GetResult()
    }
    $all = [System.Text.Json.JsonSerializer]::Deserialize(
        [IO.File]::ReadAllText($Selected),
        [Majik.Bot.Probes.CommanderGateDeck[]],
        [System.Text.Json.JsonSerializerOptions]::new([System.Text.Json.JsonSerializerDefaults]::Web))
    $stock = [Majik.Bot.Probes.StockCommanderLists]::ReadAsync($Four).GetAwaiter().GetResult()
    $priority = @($stock.Decks | ForEach-Object Name)
    $missing = @($priority | Where-Object { $_ -cnotin @($all | ForEach-Object Name) })
    if ($missing) {
        [Console]::Error.WriteLine("The 40-deck fixture lacks a priority deck: $($missing -join ', ').")
        exit 2
    }
    $decks = @($all | Where-Object { $_.Name -cnotin $priority }) + @($stock.Decks)
    $decks = @($decks | ForEach-Object { [Majik.Bot.Probes.CommanderAdmission]::MergeRows($_, $cards) })

    $missingCards = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $deckChecking = [ordered]@{}
    $rows = foreach ($deck in $decks) {
        $distinct = @($deck.List | ForEach-Object { Get-Canonical $cards $_.Name } | Sort-Object -CaseSensitive -Unique).Count
        $mostRefused = @()
        $seatRows = foreach ($seats in 2, 4) {
            $problems = [Majik.Bot.Probes.CommanderAdmission]::Problems($deck, $cards, $seats)
            $refused = @($problems | Where-Object { $_.Kind -in 'NotImplemented', 'NotPlayable', 'UnknownCard' })
            $canonical = @($refused | ForEach-Object { Get-Canonical $cards $_.CardName } | Sort-Object -CaseSensitive -Unique)
            # Use four seats on a tie, so there is still only one contribution per deck.
            if ($canonical.Count -ge $mostRefused.Count) { $mostRefused = $canonical }
            [ordered]@{ refusedCards = $canonical.Count; deckProblems = $problems.Count - $refused.Count; problems = $problems.Count }
        }
        if ($null -ne $checking) {
            $deckChecking[$deck.Name] = @($mostRefused | Where-Object { $checking.Contains($_) }).Count
        }
        foreach ($name in $mostRefused) { $null = $missingCards.Add($name) }
        [ordered]@{ name = $deck.Name; distinctCards = $distinct; twoSeats = $seatRows[0]; fourSeats = $seatRows[1] }
    }
    $result = @{ rows = @($rows); missingCards = $missingCards.Count }
    if ($null -ne $checking) {
        $result.checkedNames = @($checking)
        $result.deckChecking = $deckChecking
    }
    ConvertTo-Json -InputObject $result -Depth 5 |
        Set-Content -Encoding utf8NoBOM -LiteralPath $Out
    exit 0
}
catch {
    # An engine or parser message can quote a list entry: name the failure's type only.
    [Console]::Error.WriteLine("The Commander decks could not be measured ($($_.Exception.GetType().Name)).")
    exit 2
}
