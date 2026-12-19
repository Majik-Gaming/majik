[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^[0-9a-fA-F]{40}$')]
    [string]$ExpectedRevision,

    [Parameter(Mandatory)]
    [string]$Fixture,

    [Parameter(Mandatory)]
    [string]$Out,

    [string]$DetailsOut
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$checkout = Split-Path -Parent $PSScriptRoot

function Assert-Checkout {
    $head = & git -C $checkout rev-parse HEAD
    if ($LASTEXITCODE -ne 0 -or $head -ne $ExpectedRevision) {
        throw 'The checkout must be at the requested revision.'
    }
    $changes = & git -C $checkout status --porcelain
    if ($LASTEXITCODE -ne 0 -or $changes) {
        throw 'The audit requires a clean checkout.'
    }
}

function Publish-Report([string]$Source, [string]$Destination) {
    $folder = [IO.Path]::GetDirectoryName($Destination)
    [IO.Directory]::CreateDirectory($folder) | Out-Null
    $staged = Join-Path $folder ([IO.Path]::GetRandomFileName())
    [IO.File]::Copy($Source, $staged)
    try {
        [IO.File]::Move($staged, $Destination, $true)
    }
    finally {
        [IO.File]::Delete($staged)
    }
}

$temporary = $null
try {
    $directory = (Get-Location).ProviderPath
    $Fixture = [IO.Path]::GetFullPath($Fixture, $directory)
    $Out = [IO.Path]::GetFullPath($Out, $directory)
    if ($DetailsOut) { $DetailsOut = [IO.Path]::GetFullPath($DetailsOut, $directory) }
    $paths = [Collections.Generic.HashSet[string]]::new(
        $(if ($IsWindows) { [StringComparer]::OrdinalIgnoreCase } else { [StringComparer]::Ordinal }))
    foreach ($path in @($Fixture, $Out, $DetailsOut)) {
        if ($path -and -not $paths.Add($path)) { throw 'The fixture and each output must use distinct paths.' }
    }

    Assert-Checkout
    $consoleProject = Join-Path $checkout 'Majik.Console/Majik.Console.csproj'
    & dotnet build $consoleProject --no-incremental --nologo
    if ($LASTEXITCODE -ne 0) { exit 2 }
    Assert-Checkout

    $temporary = [IO.Directory]::CreateTempSubdirectory('majik-commander-audit-')
    $aggregate = Join-Path $temporary.FullName 'aggregate.json'
    $diagnostics = Join-Path $temporary.FullName 'details.json'
    $auditArguments = @('--fixture', $Fixture, '--expect-revision', $ExpectedRevision, '--out', $aggregate)
    if ($DetailsOut) { $auditArguments += @('--details-out', $diagnostics) }
    $summary = & dotnet run --project $consoleProject --no-build -- commander-audit @auditArguments
    $result = $LASTEXITCODE
    if ($result -notin @(0, 1)) { exit 2 }

    Assert-Checkout
    if ($DetailsOut) { Publish-Report $diagnostics $DetailsOut }
    Publish-Report $aggregate $Out
    $summary
    Get-FileHash -LiteralPath $Out -Algorithm SHA256 | Select-Object Path, Hash
    exit $result
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 2
}
finally {
    if ($temporary) {
        [IO.File]::Delete($aggregate)
        [IO.File]::Delete($diagnostics)
        $temporary.Delete()
    }
}
