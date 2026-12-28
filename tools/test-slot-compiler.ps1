# EventPipe diagnostics from the .NET runtime IPC protocol. Each request has
# one deadline covering both connections, both replies and the trace drain.
# The first reply comes only after the collection, which took a 0.6 GB compiler
# 1.2 to 3.7 s on a busy PC: the deadline is for a server that does not answer.
function Get-CompilerDiagnosticsTime($Clock) {
    $remaining = 10000 - [int]$Clock.ElapsedMilliseconds
    if ($remaining -le 0) { throw 'Compiler diagnostics timed out.' }
    $remaining
}

function Connect-CompilerDiagnostics([int] $CompilerId, $Clock) {
    $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', "dotnet-diagnostic-$CompilerId", 'InOut', 'Asynchronous')
    try {
        $pipe.Connect([Math]::Min(350, (Get-CompilerDiagnosticsTime $Clock)))
        $pipe
    } catch {
        $pipe.Dispose()
        throw
    }
}

function Read-CompilerDiagnostics($Pipe, [int] $Length, $Clock) {
    $bytes = [byte[]]::new($Length)
    for ($offset = 0; $offset -lt $Length; $offset += $read.Result) {
        $read = $Pipe.ReadAsync($bytes, $offset, $Length - $offset)
        if (-not $read.Wait((Get-CompilerDiagnosticsTime $Clock)) -or $read.Result -eq 0) {
            throw 'Incomplete compiler diagnostics reply.'
        }
    }
    return ,$bytes
}

function Send-CompilerDiagnostics($Pipe, [byte] $Command, [byte[]] $Payload, $Clock) {
    # https://github.com/dotnet/diagnostics/blob/main/documentation/design-docs/ipc-protocol.md
    $packet = [IO.MemoryStream]::new()
    $writer = [IO.BinaryWriter]::new($packet)
    try {
        $writer.Write([Text.Encoding]::ASCII.GetBytes("DOTNET_IPC_V1" + [char]0))
        $writer.Write([uint16](20 + $Payload.Length))
        $writer.Write([byte]2) # EventPipe command set
        $writer.Write($Command)
        $writer.Write([uint16]0)
        $writer.Write($Payload)
        $bytes = $packet.ToArray()
        if (-not $Pipe.WriteAsync($bytes, 0, $bytes.Length).Wait((Get-CompilerDiagnosticsTime $Clock))) {
            throw 'Compiler diagnostics write timed out.'
        }
    } finally { $writer.Dispose() }

    $header = Read-CompilerDiagnostics $Pipe 20 $Clock
    if ([Text.Encoding]::ASCII.GetString($header, 0, 14) -ne ("DOTNET_IPC_V1" + [char]0) -or
        [BitConverter]::ToUInt16($header, 14) -ne 28 -or $header[16] -ne 255 -or $header[17] -ne 0) {
        throw 'Unexpected compiler diagnostics reply.'
    }
    Read-CompilerDiagnostics $Pipe 8 $Clock
}

function Invoke-CompilerCollection([int] $CompilerId) {
    $body = [IO.MemoryStream]::new()
    $writer = [IO.BinaryWriter]::new($body)
    try {
        $name = 'Microsoft-Windows-DotNETRuntime' + [char]0
        $writer.Write([uint32]1)        # 1 MiB circular buffer
        $writer.Write([uint32]1)        # NetTrace
        $writer.Write($false)           # no rundown
        $writer.Write($false)           # no stack walking
        $writer.Write([uint32]1)        # one provider
        $writer.Write([uint64]0x800000) # GCHeapCollect
        $writer.Write([uint32]4)        # informational
        $writer.Write([uint32]$name.Length)
        $writer.Write([Text.Encoding]::Unicode.GetBytes($name))
        $writer.Write([uint32]0)        # no provider arguments
        $payload = $body.ToArray()
    } finally { $writer.Dispose() }

    $clock = [Diagnostics.Stopwatch]::StartNew()
    $trace = Connect-CompilerDiagnostics $CompilerId $clock
    try {
        [byte[]]$session = Send-CompilerDiagnostics $trace 4 $payload $clock # CollectTracing3
        # Keep reading during StopTracing and then wait for EOF.
        $drain = $trace.CopyToAsync([IO.Stream]::Null)
        $stop = Connect-CompilerDiagnostics $CompilerId $clock
        try { $null = Send-CompilerDiagnostics $stop 1 $session $clock } finally { $stop.Dispose() }
        if (-not $drain.Wait((Get-CompilerDiagnosticsTime $clock))) { throw 'Compiler diagnostics drain timed out.' }
    } finally { $trace.Dispose() }
}

function Find-LargeCompiler([string[]] $Arguments, [long] $Limit) {
    $pipe = $env:SharedCompilationId
    foreach ($word in $Arguments) {
        if ($word -match '^[-/](?:p|property):(?:.*[;,])?SharedCompilationId=([^;,]*)') { $pipe = $Matches[1] }
    }
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    try { $owner = $identity.User.Value } finally { $identity.Dispose() }
    foreach ($process in (Get-Process -Name VBCSCompiler, dotnet -ErrorAction SilentlyContinue)) {
        if ($process.PrivateMemorySize64 -le $Limit) { continue }
        $server = Get-CimInstance Win32_Process -Filter "ProcessId=$($process.Id)" -ErrorAction Stop
        if (-not $server) { continue }

        # An SDK can run Roslyn directly or host its DLL in dotnet.exe.
        if ($server.Name -eq 'VBCSCompiler.exe') {
            if ($server.ExecutablePath -notmatch '\\Roslyn\\bincore\\VBCSCompiler\.exe$') { continue }
        } elseif ($server.CommandLine -notmatch '^(?:"[^"]+"|\S+)\s+(?:exec\s+)?(?:"[^"]+\\Roslyn\\bincore\\VBCSCompiler\.dll"|[^"\s]+\\Roslyn\\bincore\\VBCSCompiler\.dll)(?:\s|$)') {
            continue
        }
        # Keep explicitly isolated builds confined to their own compiler.
        if ($pipe -and $server.CommandLine -notmatch ('-pipename:' + [regex]::Escape($pipe) + '(?:"|\s|$)')) { continue }
        if ((Invoke-CimMethod -InputObject $server -MethodName GetOwnerSid -ErrorAction SilentlyContinue).Sid -eq $owner -and
            -not $process.HasExited) { $process }
    }
}

function Limit-CompilerMemory([string[]] $Arguments, [long] $Limit = 8GB) {
    $ErrorActionPreference = 'Stop'
    foreach ($process in (Find-LargeCompiler $Arguments $Limit)) {
        $mutex = [Threading.Mutex]::new($false, "Global\majik-compiler-collection-$($process.Id)")
        $held = $false
        try {
            try { $held = $mutex.WaitOne(0) } catch [Threading.AbandonedMutexException] { $held = $true }
            if (-not $held) { continue }
            $process.Refresh()
            if (-not $process.HasExited -and $process.PrivateMemorySize64 -gt $Limit) {
                try { Invoke-CompilerCollection $process.Id } catch {
                    if (-not $process.HasExited) { throw }
                }
            }
        } finally {
            if ($held) { $mutex.ReleaseMutex() }
            $mutex.Dispose()
        }
    }
}
