$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$checkout = Split-Path -Parent $PSScriptRoot

$snapshot = $null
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

    . (Join-Path $PSScriptRoot 'commander-audit-snapshot.ps1')
    $snapshot = New-CommanderAuditSnapshot $checkout $ExpectedRevision
    Push-Location -LiteralPath $snapshot.Source
    try {
        $consoleProject = Join-Path $snapshot.Source 'Majik.Console/Majik.Console.csproj'
        # A developer's Windows PC gives builds slots; a CI runner builds directly.
        $slot = Join-Path $PSScriptRoot 'test-slot.ps1'
        if ($IsWindows -and $env:GITHUB_ACTIONS -ne 'true' -and (Test-Path -LiteralPath $slot)) {
            & $slot -- dotnet build $consoleProject --no-incremental --nologo -p:MajikStampCommit=true
        } else {
            & dotnet build $consoleProject --no-incremental --nologo -p:MajikStampCommit=true
        }
        if ($LASTEXITCODE -ne 0) { exit 2 }
        Assert-CommanderAuditCheckout $snapshot.Source $ExpectedRevision
        Assert-CommanderAuditCheckout $checkout $ExpectedRevision

        $auditArguments = @('--fixture', $Fixture, '--expect-revision', $ExpectedRevision, '--out', $Out)
        if ($DetailsOut) { $auditArguments += @('--details-out', $DetailsOut) }
        & dotnet run --project $consoleProject --no-build -- commander-audit @auditArguments
        $result = $LASTEXITCODE
        if ($result -notin @(0, 1)) { exit 2 }

        Get-FileHash -LiteralPath $Out -Algorithm SHA256 -ErrorAction SilentlyContinue | Select-Object Path, Hash
        exit $result
    }
    finally {
        Pop-Location
    }
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 2
}
finally {
    if ($snapshot) {
        try { Remove-CommanderAuditSnapshot $snapshot }
        catch { [Console]::Error.WriteLine($_.Exception.Message) }
    }
}
