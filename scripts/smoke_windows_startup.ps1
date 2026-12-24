param(
    [Parameter(Mandatory = $true)]
    [string] $Executable
)

$ErrorActionPreference = 'Stop'
$path = (Resolve-Path -LiteralPath $Executable).Path
$process = Start-Process -FilePath $path -PassThru
try {
    if (-not $process.WaitForInputIdle(30000)) {
        throw 'The Windows application did not become idle within 30 seconds.'
    }
    Start-Sleep -Seconds 3
    $process.Refresh()
    if ($process.HasExited) {
        throw "The Windows application exited during startup with code $($process.ExitCode)."
    }
    Write-Host "Windows startup smoke test passed. Process $($process.Id) is running."
}
finally {
    $process.Refresh()
    if (-not $process.HasExited) {
        Stop-Process -Id $process.Id -Force
    }
    $process.Dispose()
}

