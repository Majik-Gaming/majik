# A private copy of the SDK toolset lets Roslyn start or restart its own server
# with a heap limit. Only VBCSCompiler's runtime config gets the setting.
function Get-BoundedRoslyn([string] $Roslyn, [string] $Cache, [long] $Limit) {
    $runtimeConfig = 'bincore\VBCSCompiler.runtimeconfig.json'
    $sourceConfig = Get-Item -LiteralPath (Join-Path $Roslyn $runtimeConfig)
    $hash = [Security.Cryptography.SHA256]::Create()
    try {
        $key = "$($sourceConfig.FullName.ToUpperInvariant())|$($sourceConfig.LastWriteTimeUtc.Ticks)|$Limit"
        $name = [BitConverter]::ToString($hash.ComputeHash([Text.Encoding]::UTF8.GetBytes($key))).Replace('-', '')
    } finally { $hash.Dispose() }

    $destination = Join-Path $Cache $name
    if ([IO.Directory]::Exists($destination)) { return $destination }

    # Publish the complete directory at once so concurrent builds see one
    # toolset and derive the same server pipe from its path.
    $staging = [IO.Path]::GetFullPath((Join-Path $Cache ([Guid]::NewGuid().ToString('N'))))
    [void][IO.Directory]::CreateDirectory($staging)
    try {
        Get-ChildItem -LiteralPath $Roslyn | Where-Object Name -ne 'binfx' |
            Copy-Item -Destination $staging -Recurse
        $config = Get-Content -LiteralPath $sourceConfig.FullName -Raw | ConvertFrom-Json
        $config.runtimeOptions.configProperties | Add-Member -Force -NotePropertyName 'System.GC.HeapHardLimit' -NotePropertyValue $Limit
        [IO.File]::WriteAllText((Join-Path $staging $runtimeConfig), ($config | ConvertTo-Json -Depth 10))
        try {
            [IO.Directory]::Move($staging, $destination)
        } catch [IO.IOException] {
            if (-not [IO.Directory]::Exists($destination)) { throw }
        }
    } finally {
        $cacheRoot = [IO.Path]::GetFullPath($Cache).TrimEnd('\') + '\'
        if ($staging.StartsWith($cacheRoot, [StringComparison]::OrdinalIgnoreCase) -and [IO.Directory]::Exists($staging)) {
            [IO.Directory]::Delete($staging, $true)
        }
    }
    $destination
}

function Get-BoundedCompilerArguments([string] $Dotnet, [string[]] $Arguments) {
    # Preserve an explicitly selected compiler, pipe or build server policy.
    if ($env:SharedCompilationId -or $Arguments -match '^(@|--disable-build-servers$|--help$|-h$|/\?$)' -or
        $Arguments -match '^[-/](?:p|property):(?:.*[;,])?(?:SharedCompilationId|RoslynTargetsPath|RoslynTasksAssembly|CscToolPath|CscToolExe|UseSharedCompilation)=') {
        return
    }

    $sdk = & $Dotnet --version 2>$null
    if ($LASTEXITCODE -ne 0 -or "$sdk" -notmatch '^\d+\.\d+\.\d+(?:-[\w.-]+)?$') { return }
    $roslyn = Join-Path (Split-Path -Parent $Dotnet) "sdk\$sdk\Roslyn"
    # An SDK laid out differently must say so: silence would drop the limit.
    if (-not [IO.File]::Exists((Join-Path $roslyn 'bincore\VBCSCompiler.runtimeconfig.json'))) {
        throw "no compiler settings under $roslyn"
    }

    $cache = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'majik\compiler'
    $toolset = Get-BoundedRoslyn $roslyn $cache 12GB
    # The SDK declares Roslyn's tasks separately from its target imports.
    $escaped = $toolset.Replace('%', '%25').Replace(';', '%3B').Replace(',', '%2C')
    "-p:RoslynTargetsPath=$escaped"
    "-p:RoslynTasksAssembly=$escaped\Microsoft.Build.Tasks.CodeAnalysis.dll"
}
