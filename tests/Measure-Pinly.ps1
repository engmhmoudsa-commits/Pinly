[CmdletBinding()]
param([ValidateRange(10,1800)][int]$Seconds = 60)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'Release\Pinly.exe'
if (Get-Process Pinly -ErrorAction SilentlyContinue) { throw 'Close other Pinly instances before measuring.' }

function Get-MemorySample($Process) {
    $Process.Refresh()
    [pscustomobject]@{
        WorkingSetMiB = [math]::Round($Process.WorkingSet64 / 1MB, 2)
        PrivateMiB = [math]::Round($Process.PrivateMemorySize64 / 1MB, 2)
        Handles = $Process.HandleCount
        Threads = $Process.Threads.Count
    }
}

$app = Start-Process -FilePath $exe -PassThru -WindowStyle Hidden
try {
    Start-Sleep -Milliseconds 1600
    if ($app.HasExited) { throw "Pinly exited before sampling ($($app.ExitCode))." }
    $second = Start-Process -FilePath $exe -PassThru -WindowStyle Hidden -Wait
    if ($second.ExitCode -ne 0 -or $app.HasExited) { throw 'The single-instance smoke test failed.' }
    'PASS second launch exits while the original process stays alive'
    $start = Get-MemorySample $app
    $cpuStart = $app.TotalProcessorTime
    $samples = @($start)
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ($clock.Elapsed.TotalSeconds -lt $Seconds) {
        Start-Sleep -Milliseconds 1000
        $samples += Get-MemorySample $app
    }
    $clock.Stop()
    $end = $samples[-1]
    $cpu = ($app.TotalProcessorTime - $cpuStart).TotalMilliseconds
    $endpoints = @(& "$env:WINDIR\System32\netstat.exe" -ano | Where-Object { $_ -match ('\s' + $app.Id + '\s*$') })
    [pscustomobject]@{
        Seconds = [math]::Round($clock.Elapsed.TotalSeconds,2)
        LogicalProcessors = [Environment]::ProcessorCount
        CpuMilliseconds = $cpu
        PercentOneLogicalProcessor = [math]::Round(100 * $cpu / $clock.Elapsed.TotalMilliseconds,4)
        PercentTotalCpuCapacity = [math]::Round(100 * $cpu / $clock.Elapsed.TotalMilliseconds / [Environment]::ProcessorCount,4)
        WorkingSetStartMiB = $start.WorkingSetMiB
        WorkingSetEndMiB = $end.WorkingSetMiB
        WorkingSetPeakSampleMiB = ($samples.WorkingSetMiB | Measure-Object -Maximum).Maximum
        PrivateStartMiB = $start.PrivateMiB
        PrivateEndMiB = $end.PrivateMiB
        HandlesStart = $start.Handles
        HandlesEnd = $end.Handles
        HandlesPeakSample = ($samples.Handles | Measure-Object -Maximum).Maximum
        ThreadsStart = $start.Threads
        ThreadsEnd = $end.Threads
        NetworkEndpointsAtFinalSample = $endpoints.Count
    } | ConvertTo-Json
}
finally {
    $exit = Start-Process -FilePath $exe -ArgumentList '--exit' -PassThru -WindowStyle Hidden -Wait
    if ($exit.ExitCode -ne 0 -or !$app.WaitForExit(4000)) { throw 'Pinly did not close normally after measurement.' }
}
