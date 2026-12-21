[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Directory,
    [Parameter(Mandatory)] [string] $DotnetRoot,
    [Parameter(Mandatory)] [string] $Renderer,
    [Parameter(Mandatory)] [string] $Bridge,
    [Parameter(Mandatory)] [string] $ClientDll
)

# Run in the interactive Windows session with the isolated T10 link already paired.
# The Linux-side test operator creates phase.ready files in Directory after moving
# each synthetic target to the virtual output. No real user files are opened.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$dir = $Directory
$env:DOTNET_ROOT = $DotnetRoot
$env:PO_LINK_VIDEO_CLIENT = $Renderer
$env:PO_LINK_VIDEO_BRIDGE = $Bridge
$env:PO_LINK_VIDEO_STATS_DIR = $Directory
$appDll = $ClientDll
if (Get-Process gliff-windows -ErrorAction SilentlyContinue) {
    throw 'Close the existing Gliff test window before running the isolated validation.'
}
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class InputT10 {
 [StructLayout(LayoutKind.Sequential)] public struct Point { public int X,Y; }
 [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left,Top,Right,Bottom; }
 [StructLayout(LayoutKind.Sequential)] public struct CursorInfo { public int cbSize; public int flags; public IntPtr hCursor; public Point ptScreenPos; }
 [DllImport("user32.dll")] public static extern bool GetCursorInfo(ref CursorInfo info);
 [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h,out Rect r);
 [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h,ref Point p);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint p);
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")] public static extern void mouse_event(uint flags,uint dx,uint dy,uint data,UIntPtr extra);
 [DllImport("user32.dll")] public static extern void keybd_event(byte vk,byte scan,uint flags,UIntPtr extra);
 [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint value,uint type);
}
'@
function Log($message) {
    Add-Content (Join-Path $dir 'ui-result.txt') $message
}

function Find([string]$name) {
    $script:app.Refresh()
    if ($script:app.MainWindowHandle -eq [IntPtr]::Zero) { return }
    $root = [Windows.Automation.AutomationElement]::FromHandle($script:app.MainWindowHandle)
    $condition = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty),$name
    $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
}

function Click-Button([string]$name) {
    $deadline = [DateTime]::UtcNow.AddSeconds(25)
    do {
        $element = Find $name
        if ($element -and $element.Current.IsEnabled) {
            $element.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
            return
        }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Button unavailable: $name"
}

function Focus-Video {
    $script:video.Refresh()
    if ($script:video.HasExited) { throw 'Renderer terminated' }
    [void][InputT10]::SetForegroundWindow($script:video.MainWindowHandle)
    [uint32]$focused = 0
    [void][InputT10]::GetWindowThreadProcessId([InputT10]::GetForegroundWindow(), [ref]$focused)
    if ($focused -ne $script:video.Id) { throw 'Renderer not in foreground; input refused' }
}

function Position([int]$x, [int]$y) {
    Focus-Video
    $state = Get-Content $script:stats -Raw | ConvertFrom-Json
    $geometry = $state.input.geometry
    if ($geometry.stream[0] -ne $geometry.view[0] -or $geometry.stream[1] -ne $geometry.view[1] -or $geometry.scale_milli -ne 1000) {
        throw 'Unexpected video geometry'
    }
    $width = [int]$geometry.view[0]
    $height = [int]$geometry.view[1]
    if ($x -lt 0 -or $x -ge $width -or $y -lt 0 -or $y -ge $height) {
        throw 'Test coordinates outside renderer'
    }
    $origin = [InputT10+Point]::new()
    $rect = [InputT10+Rect]::new()
    [void][InputT10]::ClientToScreen($script:video.MainWindowHandle, [ref]$origin)
    [void][InputT10]::GetClientRect($script:video.MainWindowHandle, [ref]$rect)
    $top = $rect.Bottom - [int]$state.window.client[1]
    $dx = [int][math]::Floor(([int]$state.window.client[0] - $width) / 2)
    $dy = [int][math]::Floor(([int]$state.window.client[1] - $height) / 2)
    [void][InputT10]::SetCursorPos($origin.X + $dx + $x, $origin.Y + $top + $dy + $y)
    Start-Sleep -Milliseconds 100
    Log "POSITION remote=$x,$y viewport=${width}x${height} client=$($rect.Right)x$($rect.Bottom) top=$top"
}

function Cursor-Info([string]$context) {
    $info = [InputT10+CursorInfo]::new()
    $info.cbSize = [Runtime.InteropServices.Marshal]::SizeOf($info)
    if (![InputT10]::GetCursorInfo([ref]$info)) { throw 'GetCursorInfo failed' }
    Log "CURSOR $context flags=$($info.flags) handle=$($info.hCursor)"
    return $info
}

function Mouse-Click([int]$x, [int]$y, [int]$button = 1) {
    Position $x $y
    $flags = @(2, 8, 32)
    $down = $flags[$button - 1]
    [InputT10]::mouse_event($down, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 60
    [InputT10]::mouse_event($down * 2, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 250
}

function Key([int]$vk, [bool]$up = $false) {
    Focus-Video
    [InputT10]::keybd_event([byte]$vk, [byte][InputT10]::MapVirtualKey($vk, 0), $(if ($up) { 2 } else { 0 }), [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 45
}

function Tap([int]$vk) {
    Key $vk
    Key $vk $true
}

function Type-Text([string]$value) {
    foreach ($char in $value.ToCharArray()) {
        Tap ([int][char]([string]$char).ToUpperInvariant())
    }
}

try {
    $before = @(Get-ChildItem $env:TEMP -Directory -Filter 'po-link-video-*' | ForEach-Object FullName)
    $app = Start-Process (Join-Path $env:DOTNET_ROOT 'dotnet.exe') -ArgumentList ('"' + $appDll + '"') -PassThru
    Click-Button 'Escritorio 60 FPS'
    $deadline = [DateTime]::UtcNow.AddSeconds(25)
    do {
        Start-Sleep -Milliseconds 200
        $video = Get-Process gliff-windows -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } | Select-Object -First 1
        $candidate = Get-ChildItem $env:TEMP -Directory -Filter 'po-link-video-*' | Where-Object { $_.FullName -notin $before } | Sort-Object CreationTime -Descending | Select-Object -First 1
        if ($candidate) { $stats = Join-Path $Directory ($candidate.Name + ".json") }
    } while ((!$video -or !$stats -or !(Test-Path $stats)) -and [DateTime]::UtcNow -lt $deadline)
    if (!$video -or !$stats -or !(Test-Path $stats)) { throw 'No native renderer' }
    Log "READY $($candidate.FullName)"
    foreach ($phase in @('target', 'cursor', 'terminal', 'ide', 'revoke')) {
        $deadline = [DateTime]::UtcNow.AddSeconds(150)
        $ready = Join-Path $dir "$phase.ready"
        while (!(Test-Path $ready) -and [DateTime]::UtcNow -lt $deadline) {
            Start-Sleep -Milliseconds 200
        }
        if (!(Test-Path $ready)) { throw "No phase $phase" }
        switch ($phase) {
            'target' {
                Mouse-Click 200 200
                Mouse-Click 700 450 2
                Mouse-Click 1150 700 3
                Position 700 450
                [InputT10]::mouse_event(0x800, 0, 0, 120, [UIntPtr]::Zero)
                Start-Sleep -Milliseconds 200
                Type-Text 'abc123'
                Key 16
                Tap 65
                Key 16 $true
                Tap 32
                Tap 13
            }
            'cursor' {
                Position 700 450
                Start-Sleep -Milliseconds 400
                $inside = Cursor-Info 'focused viewport'
                if ($inside.flags -band 1) { throw 'Native cursor still visible in focused viewport' }
                [void][InputT10]::SetCursorPos(10, 10)
                Start-Sleep -Milliseconds 500
                $outside = Cursor-Info 'outside'
                if (!$outside.hCursor -or !($outside.flags -band 1)) { throw 'Native cursor not restored outside viewport' }
                Position 700 450
                Start-Sleep -Milliseconds 400
                $insideAgain = Cursor-Info 'return'
                if ($insideAgain.flags -band 1) { throw 'Native cursor visible on return' }
                Log 'CURSOR VISUAL READY'
                New-Item -ItemType File -Force (Join-Path $dir 'cursor.visual.ready') | Out-Null
                $until = [DateTime]::UtcNow.AddSeconds(90)
                while (!(Test-Path (Join-Path $dir 'cursor.visual.done')) -and [DateTime]::UtcNow -lt $until) {
                    Start-Sleep -Milliseconds 250
                }
            }
            'terminal' {
                Mouse-Click 600 400
                Type-Text 'polink t10 123'
                Tap 13
            }
            'ide' {
                Mouse-Click 650 300
                Key 17
                Tap 35
                Key 17 $true
                Tap 13
                Type-Text 'polink t10 ide 456'
                Key 17
                Tap 83
                Key 17 $true
            }
            'revoke' {
                $until = [DateTime]::UtcNow.AddSeconds(15)
                $credential = Join-Path $env:LOCALAPPDATA 'po-link\link.v1'
                while ((Test-Path $credential) -and [DateTime]::UtcNow -lt $until) {
                    Start-Sleep -Milliseconds 250
                }
                if (Test-Path $credential) { throw 'DPAPI not revoked' }
                if (!$video.WaitForExit(10000)) { throw 'Renderer did not exit after revocation' }
                Log 'REVOKED DPAPI and renderer closed'
            }
        }
        Log "DONE $phase"
        New-Item -ItemType File -Force (Join-Path $dir "$phase.done") | Out-Null
    }
} catch {
    Log ('ERROR ' + $_.Exception.Message)
    throw
} finally {
    if ($video -and !$video.HasExited) {
        [void]$video.CloseMainWindow()
        [void]$video.WaitForExit(5000)
    }
    if ($app -and !$app.HasExited) {
        [void]$app.CloseMainWindow()
        [void]$app.WaitForExit(5000)
    }
}
