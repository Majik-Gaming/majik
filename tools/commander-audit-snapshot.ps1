function Assert-CommanderAuditCheckout([string]$Checkout, [string]$ExpectedRevision) {
    $head = & git -C $Checkout rev-parse HEAD
    if ($LASTEXITCODE -ne 0 -or $head -ne $ExpectedRevision) {
        throw 'The checkout must be at the requested revision.'
    }
    $changes = & git -C $Checkout status --porcelain=v1 --untracked-files=all
    if ($LASTEXITCODE -ne 0 -or $changes) {
        throw 'The audit requires a clean checkout.'
    }
}

function New-CommanderAuditSnapshot([string]$Checkout, [string]$ExpectedRevision) {
    $Checkout = [IO.Path]::GetFullPath($Checkout, (Get-Location).ProviderPath)
    Assert-CommanderAuditCheckout $Checkout $ExpectedRevision
    # Git status leaves ignored files in the caller's directory. Build the
    # requested tree in a fresh detached worktree with checkout hooks disabled.
    $temporary = [IO.Directory]::CreateTempSubdirectory('majik-commander-audit-')
    $snapshot = [pscustomobject]@{
        Checkout = $Checkout
        Source = Join-Path $temporary.FullName 'source'
        Temporary = $temporary
        Registered = $false
    }
    try {
        $hooks = $temporary.CreateSubdirectory('hooks').FullName
        & git -C $Checkout -c "core.hooksPath=$hooks" -c core.sparseCheckout=false worktree add --quiet --detach $snapshot.Source $ExpectedRevision
        if ($LASTEXITCODE -ne 0) { throw 'Could not check out the requested revision for the audit.' }
        $snapshot.Registered = $true
        Assert-CommanderAuditCheckout $snapshot.Source $ExpectedRevision
        return $snapshot
    }
    catch {
        Remove-CommanderAuditSnapshot $snapshot
        throw
    }
}

function Remove-CommanderAuditSnapshot($Snapshot) {
    if (-not $Snapshot) { return }
    $root = $Snapshot.Temporary.FullName
    $source = [IO.Path]::GetFullPath($Snapshot.Source)
    if ($source -cne (Join-Path $root 'source')) {
        throw 'Could not verify the path of the isolated audit checkout.'
    }
    if ($Snapshot.Registered) {
        & git -C $Snapshot.Checkout worktree remove --force $source
        if ($LASTEXITCODE -ne 0) { throw 'Could not remove the isolated audit checkout.' }
    }
    $Snapshot.Temporary.Delete($true)
}
