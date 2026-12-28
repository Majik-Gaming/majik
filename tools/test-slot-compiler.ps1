# The compiler belongs to the SDK that dotnet resolves in the build directory.
function Get-SdkCompiler([string] $Dotnet) {
    $start = [Diagnostics.ProcessStartInfo]::new($Dotnet, '--version')
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.EnvironmentVariables['DOTNET_CLI_UI_LANGUAGE'] = 'en-US'
    $start.WorkingDirectory = (Get-Location).ProviderPath
    $process = [Diagnostics.Process]::Start($start)
    try {
        $output = $process.StandardOutput.ReadToEndAsync()
        $null = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit(3000)) { $process.Kill(); throw 'dotnet SDK lookup timed out' }
        if ($process.ExitCode -ne 0 -or $output.Result -notmatch '^\s*([0-9]+\.[0-9]+\.[0-9]+(?:-[A-Za-z0-9.-]+)?)\s*$') {
            throw 'dotnet SDK lookup failed'
        }
        $compiler = Join-Path ([IO.Path]::GetDirectoryName($Dotnet)) "sdk/$($Matches[1])/Roslyn/bincore/VBCSCompiler.exe"
        if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) { throw 'SDK compiler not found' }
        $compiler
    } finally { $process.Dispose() }
}

function Start-ScopedCompiler([string] $Compiler, [string] $PipeName, [string] $ConserveMemory) {
    $gate = [Threading.Mutex]::new($false, "Global\$PipeName.client")
    $held = $false
    try {
        try { $held = $gate.WaitOne(2000) } catch [Threading.AbandonedMutexException] { $held = $true }
        if (-not $held) { throw 'compiler startup wait timed out' }

        $serverMutex = $null
        if ([Threading.Mutex]::TryOpenExisting("Global\$PipeName.server", [ref]$serverMutex)) {
            $serverMutex.Dispose()
            return
        }

        $start = [Diagnostics.ProcessStartInfo]::new($Compiler, "-pipename:$PipeName")
        $start.UseShellExecute = $false
        $start.CreateNoWindow = $true
        $start.WorkingDirectory = [IO.Path]::GetDirectoryName($Compiler)
        $start.RedirectStandardInput = $true
        $start.RedirectStandardOutput = $true
        $start.RedirectStandardError = $true
        $start.EnvironmentVariables['DOTNET_GCConserveMemory'] = $ConserveMemory
        $process = [Diagnostics.Process]::Start($start)
        try {
            if (-not $process.HasExited) { $process.PriorityClass = [Diagnostics.ProcessPriorityClass]::BelowNormal }
            $deadline = [Diagnostics.Stopwatch]::StartNew()
            while (-not $process.HasExited -and $deadline.ElapsedMilliseconds -lt 1500) {
                if ([Threading.Mutex]::TryOpenExisting("Global\$PipeName.server", [ref]$serverMutex)) {
                    $serverMutex.Dispose()
                    return
                }
                Start-Sleep -Milliseconds 20
            }
            throw 'compiler server failed to start'
        } finally { $process.Dispose() }
    } finally {
        if ($held) { $gate.ReleaseMutex() }
        $gate.Dispose()
    }
}

# Read the values that the caller supplied before appending compiler properties.
function Get-CompilerMemoryArguments([string] $Dotnet, [string[]] $Arguments) {
    $properties = @{
        SharedCompilationId = $env:SharedCompilationId
        UseSharedCompilation = $env:UseSharedCompilation
        CscEnvironment = $env:CscEnvironment
    }
    foreach ($word in $Arguments) {
        if ($word -notmatch '^[-/](?:p|property):(.+)$') { continue }
        foreach ($assignment in ($Matches[1] -split '[;,]')) {
            $name, $value = $assignment -split '=', 2
            if ($properties.ContainsKey($name)) { $properties[$name] = $value }
        }
    }

    # CscEnvironment goes to csc when Roslyn runs it locally. The build process
    # and any test or game it launches keep their original CLR settings.
    $conserveMemory = '5'
    $setting = "DOTNET_GCConserveMemory=$conserveMemory"
    $compilerEnv = @($properties.CscEnvironment, $setting) | Where-Object { $_ }
    $environmentProperty = ($compilerEnv -join ';').Replace(';', '%3B').Replace(',', '%2C')
    $configured = $Arguments + "-p:CscEnvironment=$environmentProperty"
    if ($properties.UseSharedCompilation -eq 'false') { return $configured }

    $compiler = Get-SdkCompiler $Dotnet
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $principal = [Security.Principal.WindowsPrincipal]::new($identity)
        $admin = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
        # A test job may end with all its processes. Its compiler is only shared
        # by builds in that job, so other builds keep running when it ends.
        $key = "$($identity.User.Value)|$admin|$($compiler.ToLowerInvariant())|$($properties.SharedCompilationId)|$env:MAJIK_TEST_SLOT_HELD"
        $hash = [Convert]::ToBase64String($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($key))).Replace('/', '_').TrimEnd('=')
    } finally {
        $identity.Dispose()
        $sha.Dispose()
    }
    $prefix = if ($properties.SharedCompilationId -match '^[a-zA-Z0-9_-]{1,64}$') { $properties.SharedCompilationId } else { 'majik' }
    # Use a new pipe so a server launched without the policy can finish work
    # already sent to it and leave on Roslyn's regular idle timer.
    $pipe = "$prefix-gc${conserveMemory}-$hash"
    Start-ScopedCompiler $compiler $pipe $conserveMemory
    $configured + "-p:SharedCompilationId=$pipe"
}