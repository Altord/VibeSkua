param(
    [ValidateRange(10, 3600)]
    [int]$Seconds = 60,

    [ValidateRange(1, 30)]
    [int]$IntervalSeconds = 1,

    [string]$OutputPath = (Join-Path (Get-Location) ("vibeskua-perf-{0}.csv" -f (Get-Date -Format 'yyyyMMdd-HHmmss')))
)

$ErrorActionPreference = 'Stop'
$processPattern = '^(VibeSkua|VibeSkua Manager|Skua|Skua Manager)$'
$previousCpu = @{}
$rows = [System.Collections.Generic.List[object]]::new()
$gpuCountersAvailable = $false

try {
    $null = Get-Counter -ListSet 'GPU Engine' -ErrorAction Stop
    $gpuCountersAvailable = $true
} catch {
    Write-Warning 'Windows GPU Engine counters are unavailable; CPU and memory will still be recorded.'
}

$stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
$nextSample = [TimeSpan]::Zero
while ($stopwatch.Elapsed.TotalSeconds -lt $Seconds) {
    $now = $stopwatch.Elapsed
    $processes = @(Get-Process | Where-Object { $_.ProcessName -match $processPattern })
    $gpuByPid = @{}

    if ($gpuCountersAvailable) {
        try {
            $gpu = Get-Counter '\GPU Engine(*)\Utilization Percentage' -ErrorAction Stop
            foreach ($sample in $gpu.CounterSamples) {
                if ($sample.Path -match 'pid_(\d+)_.*engtype_([^\\#]+)') {
                    $pid = [int]$Matches[1]
                    $engine = $Matches[2]
                    if (-not $gpuByPid.ContainsKey($pid)) { $gpuByPid[$pid] = @{} }
                    if (-not $gpuByPid[$pid].ContainsKey($engine)) { $gpuByPid[$pid][$engine] = 0.0 }
                    $gpuByPid[$pid][$engine] += [double]$sample.CookedValue
                }
            }
        } catch {
            $gpuCountersAvailable = $false
            Write-Warning 'GPU Engine sampling failed; continuing with CPU and memory.'
        }
    }

    foreach ($process in $processes) {
        $cpuSeconds = $process.TotalProcessorTime.TotalSeconds
        $cpuPercent = $null
        if ($previousCpu.ContainsKey($process.Id)) {
            $prior = $previousCpu[$process.Id]
            $elapsed = [Math]::Max(0.001, ($now - $prior.Elapsed).TotalSeconds)
            $cpuPercent = [Math]::Round((($cpuSeconds - $prior.CpuSeconds) / $elapsed / [Environment]::ProcessorCount) * 100, 2)
        }
        $previousCpu[$process.Id] = @{ CpuSeconds = $cpuSeconds; Elapsed = $now }

        $gpu3d = $null
        $gpuCopy = $null
        if ($gpuByPid.ContainsKey($process.Id)) {
            foreach ($engine in $gpuByPid[$process.Id].Keys) {
                if ($engine -match '3D') { $gpu3d = [Math]::Round($gpuByPid[$process.Id][$engine], 2) }
                if ($engine -match 'Copy') { $gpuCopy = [Math]::Round($gpuByPid[$process.Id][$engine], 2) }
            }
        }

        $rows.Add([pscustomobject]@{
            Timestamp = Get-Date -Format 'o'
            ElapsedSeconds = [Math]::Round($now.TotalSeconds, 2)
            ProcessName = $process.ProcessName
            PID = $process.Id
            CpuPercent = $cpuPercent
            WorkingSetMB = [Math]::Round($process.WorkingSet64 / 1MB, 1)
            PrivateMB = [Math]::Round($process.PrivateMemorySize64 / 1MB, 1)
            Gpu3DPercent = $gpu3d
            GpuCopyPercent = $gpuCopy
        })
    }

    $nextSample += [TimeSpan]::FromSeconds($IntervalSeconds)
    $remaining = $nextSample - $stopwatch.Elapsed
    if ($remaining.TotalMilliseconds -gt 0) { Start-Sleep -Milliseconds ([int]$remaining.TotalMilliseconds) }
}

$rows | Export-Csv -LiteralPath $OutputPath -NoTypeInformation -Encoding UTF8
Write-Output "Saved $($rows.Count) process samples to $OutputPath"
