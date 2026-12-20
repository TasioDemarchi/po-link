[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PresentMon,
    [Parameter(Mandatory)][int]$GameProcessId,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][ValidatePattern('^[a-zA-Z0-9_-]+$')][string]$Sample,
    [ValidateRange(5, 300)][int]$Seconds = 60,
    [ValidateRange(0, 30)][int]$Delay = 5,
    [switch]$Elevated
)

$ErrorActionPreference = 'Stop'
$null = Get-Process -Id $GameProcessId -ErrorAction Stop
$exe = (Resolve-Path -LiteralPath $PresentMon).Path
$null = New-Item -ItemType Directory -Path $OutputDirectory -Force
$folder = (Resolve-Path -LiteralPath $OutputDirectory).Path
$csv = Join-Path $folder "$Sample-frames.csv"
$gpuCsv = Join-Path $folder "$Sample-gpu.csv"
$captureLog = Join-Path $folder "$Sample-presentmon.log"
$captureErrors = Join-Path $folder "$Sample-presentmon.err"
$gpuErrors = Join-Path $folder "$Sample-gpu.err"
foreach ($path in @($csv, $gpuCsv, $captureLog, $captureErrors, $gpuErrors)) {
    if (Test-Path -LiteralPath $path) { throw "Sample output already exists: $path" }
}

$gpuTool = Get-Command nvidia-smi.exe -ErrorAction Stop
$gpu = $null
$capture = $null
try {
    $captureArguments = @(
        '--process_id', $GameProcessId, '--delay', $Delay, '--timed', $Seconds,
        '--terminate_after_timed', '--terminate_on_proc_exit', '--no_console_stats',
        '--no_track_input', '--v1_metrics', '--session_name', "po-link-h1-t4-$Sample",
        '--output_file', ('"' + $csv + '"')
    )
    if ($Elevated) {
        $capture = Start-Process -FilePath $exe -ArgumentList $captureArguments -Verb RunAs -WindowStyle Hidden -PassThru
    }
    else {
        $capture = Start-Process -FilePath $exe -ArgumentList $captureArguments -WindowStyle Hidden -PassThru -RedirectStandardOutput $captureLog -RedirectStandardError $captureErrors
    }
    $gpu = Start-Process -FilePath $gpuTool.Source -ArgumentList @(
        '--query-gpu=timestamp,utilization.gpu,utilization.decoder,utilization.encoder,temperature.gpu,power.draw,clocks.gr,memory.used',
        '--format=csv,noheader,nounits', '-l', '1'
    ) -WindowStyle Hidden -PassThru -RedirectStandardOutput $gpuCsv -RedirectStandardError $gpuErrors
    if (-not $capture.WaitForExit(($Seconds + $Delay + 30) * 1000)) {
        throw 'PresentMon did not exit after the timed capture.'
    }
    if ($capture.ExitCode -ne 0) {
        throw "PresentMon failed with exit code $($capture.ExitCode). Check its diagnostic output."
    }
    if (-not (Test-Path -LiteralPath $csv)) { throw 'PresentMon produced no CSV.' }
    $rows = @(Import-Csv -LiteralPath $csv)
    if ($rows.Count -eq 0) { throw 'PresentMon captured no frames.' }
    Write-Output "Sample ${Sample}: $($rows.Count) frames; raw data in $folder"
}
finally {
    if ($null -ne $capture -and -not $capture.HasExited) { Stop-Process -Id $capture.Id }
    if ($null -ne $gpu -and -not $gpu.HasExited) { Stop-Process -Id $gpu.Id }
}
