[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$FramesCsv,
    [ValidateRange(5, 300)][int]$WindowSeconds = 60,
    [ValidateRange(1, 10)][int]$Windows = 3
)

$ErrorActionPreference = 'Stop'
$rows = @(Import-Csv -LiteralPath $FramesCsv)
if ($rows.Count -eq 0) { throw 'No frames were captured.' }
$required = @('ProcessID', 'SwapChainAddress', 'TimeInSeconds', 'MsBetweenPresents')
foreach ($column in $required) {
    if ($column -notin $rows[0].PSObject.Properties.Name) { throw "Missing CSV column: $column" }
}

$culture = [Globalization.CultureInfo]::InvariantCulture
function Read-Number($value) {
    [double]$parsed = 0
    if ([double]::TryParse([string]$value, [Globalization.NumberStyles]::Float, $culture, [ref]$parsed)) { return $parsed }
    return $null
}

$chains = @($rows | Group-Object ProcessID, SwapChainAddress | Sort-Object Count -Descending)
$primary = $chains[0]
$frames = @(
    foreach ($row in $primary.Group) {
        $time = Read-Number $row.TimeInSeconds
        $interval = Read-Number $row.MsBetweenPresents
        if ($null -ne $time -and $null -ne $interval -and $interval -gt 0) {
            [pscustomobject]@{ Time = $time; Interval = $interval; Dropped = $row.Dropped }
        }
    }
)
if ($frames.Count -lt 2) { throw 'Dominant swap chain has insufficient valid intervals.' }
$start = ($frames | Measure-Object Time -Minimum).Minimum
for ($index = 0; $index -lt $Windows; $index++) {
    $from = $start + $index * $WindowSeconds
    $to = $from + $WindowSeconds
    $sample = @($frames | Where-Object { $_.Time -ge $from -and $_.Time -lt $to })
    if ($sample.Count -lt 2) { throw "No complete data for interval $($index + 1)." }
    $duration = ($sample[-1].Time - $sample[0].Time)
    if ($duration -lt $WindowSeconds - 1) { throw "Interval $($index + 1) is too short ($duration s)." }
    $sorted = @($sample.Interval | Sort-Object)
    $slowCount = [math]::Max(1, [math]::Ceiling($sorted.Count * 0.01))
    $slowMean = ($sorted | Select-Object -Last $slowCount | Measure-Object -Average).Average
    $mean = ($sorted | Measure-Object -Average).Average
    $p99 = $sorted[[math]::Max(0, [math]::Ceiling($sorted.Count * 0.99) - 1)]
    [pscustomobject]@{
        Window = $index + 1
        Frames = $sample.Count
        DurationSeconds = [math]::Round($duration, 2)
        AverageFps = [math]::Round(1000 / $mean, 2)
        OnePercentLowFps = [math]::Round(1000 / $slowMean, 2)
        P99FrameTimeMs = [math]::Round($p99, 2)
        Dropped = @($sample | Where-Object { $_.Dropped -in @('1', 'true', 'True') }).Count
        SwapChain = $primary.Name
        OtherChainFrames = $rows.Count - $primary.Count
    }
}
