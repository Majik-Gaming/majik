$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

try {
    # Parse inside the handler so a bad invocation cannot return the blocked result code.
    $options = @{}
    for ($i = 0; $i -lt $args.Count; $i += 2) {
        $name = [string]$args[$i]
        $value = [string]$args[$i + 1]
        if ($name -notin @('-ExpectedRevision', '-Fixture', '-Out', '-Decks') -or $options.ContainsKey($name) -or
            [string]::IsNullOrWhiteSpace($value) -or $value.StartsWith('-', [StringComparison]::Ordinal)) {
            throw 'Provide each option once with its value.'
        }
        $options.Add($name, $value)
    }
    $revision = $options['-ExpectedRevision']
    $decks = $options['-Decks']
    if ($revision -notmatch '\A[0-9a-fA-F]{40}\z' -or -not $options.ContainsKey('-Fixture') -or -not $options.ContainsKey('-Out')) {
        throw 'A full Git revision, explicit stock fixture, and output path are required.'
    }
    if (-not $IsWindows) { throw 'The local acceptance run requires the Windows test-slot wrapper.' }

    $directory = (Get-Location).ProviderPath
    $fixture = [IO.Path]::GetFullPath($options['-Fixture'], $directory)
    $output = [IO.Path]::GetFullPath($options['-Out'], $directory)
    if ([StringComparer]::OrdinalIgnoreCase.Equals($fixture, $output) -or -not [IO.File]::Exists($fixture)) {
        throw 'Supply an existing stock fixture and a different output path.'
    }

    . (Join-Path $PSScriptRoot 'commander-audit-snapshot.ps1')
    $snapshot = New-CommanderAuditSnapshot -Checkout (Split-Path -Parent $PSScriptRoot) -ExpectedRevision $revision
    try {
        $private = $snapshot.Temporary.CreateSubdirectory('evidence').FullName
        $localFixture = Join-Path $private 'fixture.json'
        $admission = Join-Path $private 'admission.json'
        $report = Join-Path $private 'acceptance.json'
        $log = Join-Path $private 'run.log'
        $trx = Join-Path $private 'stock.trx'
        $run = [Guid]::NewGuid().ToString('N')
        [IO.File]::Copy($fixture, $localFixture)

        Push-Location -LiteralPath $snapshot.Source
        try {
            $project = 'Majik.Bot.Tests/Majik.Bot.Tests.csproj'
            & (Join-Path $PSScriptRoot 'test-slot.ps1') -- dotnet build $project -c Release --no-incremental -m:2 --nologo -p:MajikStampCommit=true *> $log
            if ($LASTEXITCODE -ne 0) { throw 'Could not build the Commander test project at the requested revision.' }
            Assert-CommanderAuditCheckout -Checkout $snapshot.Checkout -ExpectedRevision $revision
            Assert-CommanderAuditCheckout -Checkout $snapshot.Source -ExpectedRevision $revision

            $console = 'Majik.Console/bin/Release/net10.0/Majik.Console.dll'
            $evidenceArguments = @('--fixture', $localFixture, '--expect-revision', $revision, '--run-id', $run, '--out', $report)
            if ($decks) {
                $evidenceArguments += @('--decks', $decks)
                & dotnet $console commander-acceptance-evidence @evidenceArguments *>> $log
                $result = $LASTEXITCODE
                if ($result -notin @(1, 3)) { throw 'Could not verify the named decks or their admission.' }
                $runGames = $result -eq 3
            }
            else {
                & dotnet $console commander-audit --fixture $localFixture --expect-revision $revision --out $admission *>> $log
                $admissionExit = $LASTEXITCODE
                if ($admissionExit -notin @(0, 1)) { throw 'Could not obtain current stock deck admission evidence.' }
                $evidenceArguments += @('--admission', $admission)
                $runGames = $admissionExit -eq 0
            }
            if ($runGames) {
                $variables = @{
                    MAJIK_COMMANDER_PRECON_FILE = $localFixture
                    MAJIK_COMMANDER_EVIDENCE_REVISION = $revision
                    MAJIK_COMMANDER_EVIDENCE_RUN = $run
                }
                if ($decks) { $variables.MAJIK_COMMANDER_EVIDENCE_DECKS = $decks }
                $previous = @{}
                try {
                    foreach ($key in $variables.Keys) {
                        $previous[$key] = [Environment]::GetEnvironmentVariable($key)
                        [Environment]::SetEnvironmentVariable($key, $variables[$key])
                    }
                    $filter = 'FullyQualifiedName~CommanderFullGameGateTests.AStockDeckFinishesAgainstBots|FullyQualifiedName~CommanderFullGameGateTests.AllFourStockDecksFinishAtOneTable'
                    if ($decks) { $filter = 'FullyQualifiedName~CommanderFullGameGateTests.NamedDecksFinishAgainstFinishedDecks' }
                    # A named run plays all its games in one test case: with many decks, the wrapper's default limit
                    # and the hang limit taken from it would stop a healthy run.
                    $limit = $decks ? '3h' : '30m'
                    & ./tools/test-slot.ps1 -Timeout $limit -- dotnet test $project -c Release --no-build --filter $filter --results-directory $private --logger 'trx;LogFileName=stock.trx' *>> $log
                    $testExit = $LASTEXITCODE
                }
                finally {
                    foreach ($key in $previous.Keys) { [Environment]::SetEnvironmentVariable($key, $previous[$key]) }
                }
                if ($testExit -notin @(0, 1) -or -not [IO.File]::Exists($trx)) { throw 'The Commander game run did not complete.' }
                $evidenceArguments += @('--trx', $trx, '--test-exit', [string]$testExit)
            }

            if (-not $decks -or $runGames) {
                & dotnet $console commander-acceptance-evidence @evidenceArguments *>> $log
                $result = $LASTEXITCODE
            }
            if ($result -notin @(0, 1) -or -not [IO.File]::Exists($report)) { throw 'The run did not produce verifiable Commander evidence.' }
            Assert-CommanderAuditCheckout -Checkout $snapshot.Checkout -ExpectedRevision $revision
            Assert-CommanderAuditCheckout -Checkout $snapshot.Source -ExpectedRevision $revision
            $bytes = [IO.File]::ReadAllBytes($report)
        }
        finally { Pop-Location }
    }
    finally { Remove-CommanderAuditSnapshot -Snapshot $snapshot }

    Assert-CommanderAuditCheckout -Checkout $snapshot.Checkout -ExpectedRevision $revision
    $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
    $folder = [IO.Path]::GetDirectoryName($output)
    [IO.Directory]::CreateDirectory($folder) | Out-Null
    $staged = Join-Path $folder ([IO.Path]::GetRandomFileName())
    try {
        [IO.File]::WriteAllBytes($staged, $bytes)
        [IO.File]::Move($staged, $output, $true)
    }
    finally { [IO.File]::Delete($staged) }
    Write-Output "SHA256 $hash"
    exit $result
}
catch {
    [Console]::Error.WriteLine('Could not publish current Commander game evidence.')
    exit 2
}
