[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PresentMon,
    [Parameter(Mandatory)][int]$GameProcessId,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][ValidatePattern('^[a-zA-Z0-9_-]+$')][string]$Sample,
    [ValidateRange(5, 300)][int]$Seconds = 60,
    [ValidateRange(0, 30)][int]$Delay = 5,
    [switch]$Elevated,
    [switch]$FocusGame,
    [long]$VisibleWindowHandle = 0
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

if ($VisibleWindowHandle -ne 0 -and !$FocusGame) { throw 'Visible-window verification requires game focus verification.' }

if ($FocusGame -and -not ('T4CaptureFocus' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class T4CaptureFocus {
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X,Y; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out Rect rect);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint id);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
}
'@
}

function Restore-GameFocus {
    $game = Get-Process -Id $GameProcessId
    if ($game.MainWindowHandle -eq [IntPtr]::Zero) { throw 'The game has no main window.' }
    [uint32]$foregroundId = 0
    $thread = [T4CaptureFocus]::GetWindowThreadProcessId([T4CaptureFocus]::GetForegroundWindow(), [ref]$foregroundId)
    if ($foregroundId -ne $GameProcessId) {
        $currentThread = [T4CaptureFocus]::GetCurrentThreadId()
        $attached = [T4CaptureFocus]::AttachThreadInput($currentThread, $thread, $true)
        try {
            [T4CaptureFocus]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
            [T4CaptureFocus]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)
            [void][T4CaptureFocus]::SetForegroundWindow($game.MainWindowHandle)
        } finally {
            if ($attached) { [void][T4CaptureFocus]::AttachThreadInput($currentThread, $thread, $false) }
        }
    }
    [uint32]$verifiedId = 0
    $focusDeadline = [Diagnostics.Stopwatch]::StartNew()
    do {
        [void][T4CaptureFocus]::GetWindowThreadProcessId([T4CaptureFocus]::GetForegroundWindow(), [ref]$verifiedId)
        if ($verifiedId -eq $GameProcessId) { break }
        Start-Sleep -Milliseconds 50
    } while ($focusDeadline.ElapsedMilliseconds -lt 1500)
    if ($verifiedId -ne $GameProcessId) { throw 'The game could not regain foreground focus.' }
    Write-Output "Game foreground verified at $([DateTimeOffset]::UtcNow.ToString('o'))"
}

function Confirm-CaptureView {
    if (!$FocusGame) { return }
    [uint32]$foregroundId = 0
    [void][T4CaptureFocus]::GetWindowThreadProcessId([T4CaptureFocus]::GetForegroundWindow(), [ref]$foregroundId)
    if ($foregroundId -ne $GameProcessId) { throw 'Game lost foreground focus during measurement.' }
    if ($VisibleWindowHandle -eq 0) { return }
    $handle = [IntPtr]$VisibleWindowHandle
    $rect = [T4CaptureFocus+Rect]::new()
    if (![T4CaptureFocus]::GetWindowRect($handle, [ref]$rect)) { throw 'Renderer window is unavailable.' }
    $point = [T4CaptureFocus+Point]::new()
    $point.X = [int](($rect.Left + $rect.Right) / 2)
    $point.Y = [int](($rect.Top + $rect.Bottom) / 2)
    [uint32]$rendererId = 0
    [uint32]$pointId = 0
    [void][T4CaptureFocus]::GetWindowThreadProcessId($handle, [ref]$rendererId)
    [void][T4CaptureFocus]::GetWindowThreadProcessId([T4CaptureFocus]::WindowFromPoint($point), [ref]$pointId)
    if (!$rendererId -or $rendererId -ne $pointId) { throw 'Renderer is not visible over the foreground game.' }
    Write-Output "Visible renderer over foreground game verified at $([DateTimeOffset]::UtcNow.ToString('o'))"
}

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
    if ($FocusGame) { Restore-GameFocus; Confirm-CaptureView }
    $gpu = Start-Process -FilePath $gpuTool.Source -ArgumentList @(
        '--query-gpu=timestamp,utilization.gpu,utilization.decoder,utilization.encoder,temperature.gpu,power.draw,clocks.gr,memory.used',
        '--format=csv,noheader,nounits', '-l', '1'
    ) -WindowStyle Hidden -PassThru -RedirectStandardOutput $gpuCsv -RedirectStandardError $gpuErrors
    if (-not $capture.WaitForExit(($Seconds + $Delay + 30) * 1000)) {
        throw 'PresentMon did not exit after the timed capture.'
    }
    Confirm-CaptureView
    if ($capture.ExitCode -ne 0) {
        throw "PresentMon failed with exit code $($capture.ExitCode). Check its diagnostic output."
    }
    if (-not (Test-Path -LiteralPath $csv)) { throw 'PresentMon produced no CSV.' }
    $rows = @(Import-Csv -LiteralPath $csv)
    if ($rows.Count -eq 0) { throw 'PresentMon captured no frames.' }
    Write-Output "Sample ${Sample}: $($rows.Count) frames; raw data in $folder"
}
finally {
    if ($null -ne $capture -and -not $capture.HasExited) {
        try { Stop-Process -Id $capture.Id -ErrorAction Stop }
        catch { Write-Warning "Could not stop PresentMon; its timed termination remains active. $_" }
    }
    if ($null -ne $gpu -and -not $gpu.HasExited) { Stop-Process -Id $gpu.Id }
}
