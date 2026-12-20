[CmdletBinding()]
param(
    [Parameter(Mandatory)] [int] $ClientProcessId,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [int] $Trials = 25,
    [switch] $InteractionOnly,
    [switch] $UseKeyboard,
    [string] $StatsPath
)

$ErrorActionPreference = 'Stop'
if ($Trials -lt 1) { throw 'Trials must be positive.' }
$process = Get-Process -Id $ClientProcessId
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class T4Interaction {
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint id);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] public static extern uint GetPixel(IntPtr dc, int x, int y);
}
'@

function Get-Rect {
    $rect = [T4Interaction+Rect]::new()
    if (-not [T4Interaction]::GetWindowRect($handle, [ref]$rect)) { throw 'GetWindowRect failed.' }
    return $rect
}

function Get-Colour([int] $X, [int] $Y) {
    $value = [T4Interaction]::GetPixel($dc, $X, $Y)
    if ($value -eq [uint32]::MaxValue) { throw 'GetPixel failed.' }
    $r = $value -band 255
    $g = ($value -shr 8) -band 255
    $b = ($value -shr 16) -band 255
    if ($r -gt 180 -and $g -gt 180 -and $b -gt 180) { return 'white' }
    if ($r -lt 70 -and $g -lt 70 -and $b -lt 70) { return 'black' }
    if ($b -gt ($r + 50) -and $b -gt ($g + 50)) { return 'blue' }
    if ($g -gt ($r + 50) -and $g -gt ($b + 50)) { return 'green' }
    if ($r -gt ($g + 50) -and $r -gt ($b + 50)) { return 'red' }
    if ($r -gt 130 -and $g -gt 100 -and $b -lt 100) { return 'yellow' }
    return "other($r,$g,$b)"
}

function Wait-Colour([int] $X, [int] $Y, [string] $Expected, [Diagnostics.Stopwatch] $Clock) {
    while ($Clock.ElapsedMilliseconds -lt 5000) {
        if ((Get-Colour $X $Y) -eq $Expected) { return $Clock.Elapsed.TotalMilliseconds }
        [Threading.Thread]::Sleep(1)
    }
    throw "Timed out waiting for $Expected at ($X,$Y); latest=$(Get-Colour $X $Y)"
}

function Set-Size([int] $Width, [int] $Height) {
    if (-not [T4Interaction]::SetWindowPos($handle, [IntPtr](-1), 100, 80, $Width, $Height, 0x0040)) {
        throw 'SetWindowPos failed.'
    }
}

function Set-ClientFocus {
    [uint32]$focused = 0
    $thread = [T4Interaction]::GetWindowThreadProcessId([T4Interaction]::GetForegroundWindow(), [ref]$focused)
    if ($focused -ne $ClientProcessId) {
        $current = [T4Interaction]::GetCurrentThreadId()
        $attached = [T4Interaction]::AttachThreadInput($current, $thread, $true)
        try {
            [T4Interaction]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
            [T4Interaction]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)
            [void][T4Interaction]::SetForegroundWindow($handle)
        } finally {
            if ($attached) { [void][T4Interaction]::AttachThreadInput($current, $thread, $false) }
        }
    }
    $deadline = [Diagnostics.Stopwatch]::StartNew()
    do {
        [void][T4Interaction]::GetWindowThreadProcessId([T4Interaction]::GetForegroundWindow(), [ref]$focused)
        if ($focused -eq $ClientProcessId) { return }
        Start-Sleep -Milliseconds 50
    } while ($deadline.ElapsedMilliseconds -lt 1500)
    throw 'Gliff could not regain foreground focus.'
}

$handle = $process.MainWindowHandle
if ($handle -eq [IntPtr]::Zero) { throw 'Client has no main window.' }
$dc = [T4Interaction]::GetDC([IntPtr]::Zero)
if ($dc -eq [IntPtr]::Zero) { throw 'GetDC failed.' }

try {
    if (-not $InteractionOnly) {
        [void] [T4Interaction]::ShowWindow($handle, 9)
        Set-Size 1600 1000
        Set-ClientFocus
        $rect = Get-Rect
        [void] (Wait-Colour ($rect.Left + 650) ($rect.Top + 600) 'green' ([Diagnostics.Stopwatch]::StartNew()))

        $sizes = @(
            @{ Width = 3000; Height = 1100; Colour = 'red' },
            @{ Width = 900; Height = 1300; Colour = 'blue' },
            @{ Width = 1600; Height = 1000; Colour = 'green' },
            @{ Width = 3000; Height = 1100; Colour = 'red' }
        )
        $resizeRows = foreach ($size in $sizes) {
            $clock = [Diagnostics.Stopwatch]::StartNew()
            Set-Size $size.Width $size.Height
            $returned = $clock.Elapsed.TotalMilliseconds
            $rect = Get-Rect
            $visible = Wait-Colour ($rect.Left + 650) ($rect.Top + 600) $size.Colour $clock
            [pscustomobject]@{
                OuterWidth = $size.Width
                OuterHeight = $size.Height
                ExpectedMarker = $size.Colour
                CallMs = [Math]::Round($returned, 2)
                CallStartToVisibleMs = [Math]::Round($visible, 2)
                CallReturnToVisibleMs = [Math]::Round($visible - $returned, 2)
            }
            Start-Sleep -Milliseconds 500
        }
        $resizeRows | Export-Csv (Join-Path $OutputDirectory 'resize-visible.csv') -NoTypeInformation
        $resizeRows | Format-Table
    }

    [void] [T4Interaction]::ShowWindow($handle, 3)
    [void] [T4Interaction]::SetWindowPos($handle, [IntPtr](-1), 0, 0, 0, 0, 0x0013)
    Set-ClientFocus
    $rect = Get-Rect
    [void] (Wait-Colour ($rect.Left + 650) ($rect.Top + 600) 'yellow' ([Diagnostics.Stopwatch]::StartNew()))
    $markerX = $rect.Left + 150
    $markerY = $rect.Top + 200
    [void] [T4Interaction]::SetCursorPos(($rect.Left + 450), ($rect.Top + 420))
    if ($StatsPath) {
        $grabDeadline = [Diagnostics.Stopwatch]::StartNew()
        $grabbed = $false
        do {
            try {
                $inputState = (Get-Content -LiteralPath $StatsPath -Raw | ConvertFrom-Json -ErrorAction Stop).input
                $grabbed = $inputState.grab -and $inputState.hook -eq 'grab'
            } catch { $grabbed = $false }
            if ($grabbed) { break }
            Start-Sleep -Milliseconds 100
        } while ($grabDeadline.ElapsedMilliseconds -lt 7000)
        if (-not $grabbed) { throw 'Gliff did not report an active keyboard grab.' }
    } else {
        Start-Sleep -Milliseconds 2500
    }
    $marker = Get-Colour $markerX $markerY
    if ($marker -notin @('black', 'white')) { throw "Unexpected interaction marker: $marker" }

    $inputRows = foreach ($i in 1..$Trials) {
        $expected = if ($marker -eq 'black') { 'white' } else { 'black' }
        $inputUnixMs = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        $clock = [Diagnostics.Stopwatch]::StartNew()
        if ($UseKeyboard) {
            [T4Interaction]::keybd_event(0x20, 0x39, 0, [UIntPtr]::Zero)
            [T4Interaction]::keybd_event(0x20, 0x39, 0x0002, [UIntPtr]::Zero)
        } else {
            [T4Interaction]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
            [T4Interaction]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
        }
        $visible = Wait-Colour $markerX $markerY $expected $clock
        [pscustomobject]@{
            Trial = $i
            Marker = $expected
            InputUnixMs = $inputUnixMs
            InputToDesktopPixelMs = [Math]::Round($visible, 2)
        }
        $marker = $expected
        Start-Sleep -Milliseconds (300 + (Get-Random -Minimum 0 -Maximum 200))
    }
    $inputRows | Export-Csv (Join-Path $OutputDirectory 'interaction-visible.csv') -NoTypeInformation
    $ordered = @($inputRows.InputToDesktopPixelMs | Sort-Object)
    $middle = [Math]::Floor($ordered.Count / 2)
    $median = if ($ordered.Count % 2 -eq 0) { ($ordered[$middle - 1] + $ordered[$middle]) / 2 } else { $ordered[$middle] }
    [pscustomobject]@{
        Trials = $ordered.Count
        MedianMs = [Math]::Round($median, 2)
        P95Ms = $ordered[[Math]::Max(0, [Math]::Ceiling($ordered.Count * 0.95) - 1)]
        MaxMs = $ordered[-1]
        Under30Ms = @($ordered | Where-Object { $_ -lt 30 }).Count
    } | Format-List
} finally {
    [void] [T4Interaction]::SetWindowPos($handle, [IntPtr](-2), 0, 0, 0, 0, 0x0013)
    [void] [T4Interaction]::ReleaseDC([IntPtr]::Zero, $dc)
}
