$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$checkout = Split-Path -Parent $PSScriptRoot

function Assert-Checkout {
    $head = & git -C $checkout rev-parse HEAD
    if ($LASTEXITCODE -ne 0 -or $head -ne $ExpectedRevision) {
        throw 'The checkout must be at the requested revision.'
    }
    $changes = & git -C $checkout status --porcelain=v1 --untracked-files=all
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
    # Parse within the guarded entry point so binding errors also return 2.
    $options = @{}
    for ($i = 0; $i -lt $args.Count; $i += 2) {
        $option = [string]$args[$i]
        $value = [string]$args[$i + 1]
        if ($option -notin @('-ExpectedRevision', '-Fixture', '-Out', '-DetailsOut') -or
            $options.ContainsKey($option) -or [string]::IsNullOrWhiteSpace($value) -or
            $value.StartsWith('-', [StringComparison]::Ordinal)) {
            throw 'Provide each option once with its value.'
        }
        $options.Add($option, $value)
    }
    $ExpectedRevision = $options['-ExpectedRevision']
    if ($ExpectedRevision -notmatch '\A[0-9a-fA-F]{40}\z') {
        throw 'The expected revision must be a full 40-character Git commit SHA.'
    }
    if (-not $options.ContainsKey('-Fixture') -or -not $options.ContainsKey('-Out')) {
        throw 'The fixture and aggregate output are required.'
    }

    $directory = (Get-Location).ProviderPath
    $Fixture = [IO.Path]::GetFullPath($options['-Fixture'], $directory)
    $Out = [IO.Path]::GetFullPath($options['-Out'], $directory)
    $DetailsOut = $options['-DetailsOut']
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
