[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Directory,
    [Parameter(Mandatory)] [string] $DotnetRoot,
    [Parameter(Mandatory)] [string] $Renderer,
    [Parameter(Mandatory)] [string] $Bridge,
    [Parameter(Mandatory)] [string] $ClientDll,
    [int[]] $FpsModes = @(30,60),
    [switch] $PhysicalDrag,
    [switch] $Maximize,
    [int] $SampleSeconds = 5,
    [switch] $OffCenter,
    [switch] $Snap,
    [switch] $ManualSnap,
    [switch] $Quick,
    [int] $MaxSampleSeconds = 0
)

# Run interactively with an isolated po-link pairing and Linux test target.
# Each phase exports the real presented geometry and waits for Linux to
# verify the compositor mode before injecting a click into the test target.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class ResizeT11 {
 [StructLayout(LayoutKind.Sequential)] public struct Point { public int X,Y; }
 [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left,Top,Right,Bottom; }
 [StructLayout(LayoutKind.Sequential)] public struct CursorInfo { public int Size,Flags; public IntPtr Handle; public Point Position; }
 [DllImport("user32.dll", SetLastError=true)] public static extern bool GetCursorInfo(ref CursorInfo info);
 [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h,int command);
 [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
 [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h,out Rect r);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out Rect r);
 [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h,ref Point p);
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int width,int height,uint flags);
 [DllImport("user32.dll")] public static extern IntPtr SendMessageW(IntPtr h,uint msg,IntPtr w,IntPtr l);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint p);
 [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point p);
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")] public static extern void mouse_event(uint flags,uint dx,uint dy,uint data,UIntPtr extra);
}
'@
[void][ResizeT11]::SetProcessDpiAwarenessContext([IntPtr](-4))
$env:DOTNET_ROOT = $DotnetRoot
$env:PO_LINK_VIDEO_CLIENT = $Renderer
$env:PO_LINK_VIDEO_BRIDGE = $Bridge
$env:PO_LINK_VIDEO_STATS_DIR = $Directory
if (Get-Process gliff-windows -ErrorAction SilentlyContinue) { throw 'Existing renderer' }
function Wait-Until($test, [int] $seconds = 25) {
    $deadline = [DateTime]::UtcNow.AddSeconds($seconds)
    do {
        $result = & $test
        if ($result) { return $result }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'Validation phase timed out'
}
function Read-Stats {
    if (Test-Path $script:stats) {
        try { Get-Content $script:stats -Raw | ConvertFrom-Json } catch { }
    }
}
function Click-Button($name) {
    $button = Wait-Until {
        $app.Refresh()
        if ($app.MainWindowHandle -eq [IntPtr]::Zero) { return }
        $root = [Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
        $condition = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty),$name
        $item = $root.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)
        if ($item -and $item.Current.IsEnabled) { $item }
    }
    $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Write-Json($path, $data) {
    $data | ConvertTo-Json -Depth 20 -Compress | Set-Content -Encoding UTF8 $path
}
function Owner($hwnd) {
    [uint32]$processId = 0
    [void][ResizeT11]::GetWindowThreadProcessId($hwnd,[ref]$processId)
    $processId
}
function Hit($h,$x,$y) {
    [ResizeT11]::SendMessageW($h,0x84,[IntPtr]::Zero,[IntPtr](($y -shl 16) -bor ($x -band 0xffff))).ToInt64()
}
function Focus-Video {
    $h = $video.MainWindowHandle
    [void][ResizeT11]::SetForegroundWindow($h)
    Start-Sleep -Milliseconds 100
    if ((Owner ([ResizeT11]::GetForegroundWindow())) -eq $video.Id) { return }
    $outer = [ResizeT11+Rect]::new()
    [void][ResizeT11]::GetWindowRect($h,[ref]$outer)
    # Activate via native caption only when its hit test and owner agree.
    $point = [ResizeT11+Point]::new()
    $point.X = $outer.Left + 70; $point.Y = $outer.Top + 15
    if ((Owner ([ResizeT11]::WindowFromPoint($point))) -eq $video.Id -and (Hit $h $point.X $point.Y) -eq 2) {
        [void][ResizeT11]::SetCursorPos($point.X,$point.Y)
        [ResizeT11]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
        Start-Sleep -Milliseconds 70
        [ResizeT11]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
    }
    $null = Wait-Until { (Owner ([ResizeT11]::GetForegroundWindow())) -eq $video.Id } 20
}
function Snap-Window {
    Focus-Video
    if ($ManualSnap) {
        New-Item -ItemType File -Force (Join-Path $Directory 'snap.ready') | Out-Null
        return
    }
    $h=$video.MainWindowHandle; $outer=[ResizeT11+Rect]::new()
    [void][ResizeT11]::GetWindowRect($h,[ref]$outer)
    $point=[ResizeT11+Point]::new(); $point.X=$outer.Left+70; $point.Y=$outer.Top+15
    if ((Owner ([ResizeT11]::WindowFromPoint($point))) -ne $video.Id -or (Hit $h $point.X $point.Y) -ne 2) { throw 'Native caption unavailable for Snap' }
    [void][ResizeT11]::SetCursorPos($point.X,$point.Y)
    Start-Sleep -Milliseconds 100
    [ResizeT11]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
    try {
        Start-Sleep -Milliseconds 150
        [void][ResizeT11]::SetCursorPos(0,500)
        Start-Sleep -Milliseconds 850
    } finally { [ResizeT11]::mouse_event(4,0,0,0,[UIntPtr]::Zero) }
}
function Resize-Window($width, $height, $state) {
    $h = $video.MainWindowHandle
    $client = [ResizeT11+Rect]::new(); $outer = [ResizeT11+Rect]::new()
    if (![ResizeT11]::GetClientRect($h,[ref]$client) -or ![ResizeT11]::GetWindowRect($h,[ref]$outer)) { throw 'Window geometry unavailable' }
    $extraWidth = $outer.Right - $outer.Left - $state.window.client[0]
    $extraHeight = $outer.Bottom - $outer.Top - $state.window.client[1]
    if ($PhysicalDrag) {
        Focus-Video
        # Move the window near the origin before dragging the bottom-right border.
        if (![ResizeT11]::SetWindowPos($h,[IntPtr]::Zero,20,30,0,0,0x15)) { throw 'Move failed' }
        [void][ResizeT11]::GetWindowRect($h,[ref]$outer)
        $point = [ResizeT11+Point]::new()
        $found = $false
        for ($dy=2; $dy -le 12 -and !$found; $dy++) {
            for ($dx=2; $dx -le 12; $dx++) {
                $point.X=$outer.Right-$dx; $point.Y=$outer.Bottom-$dy
                if ((Owner ([ResizeT11]::WindowFromPoint($point))) -eq $video.Id -and (Hit $h $point.X $point.Y) -eq 17) { $found=$true; break }
            }
        }
        if (!$found) { throw 'Native resize corner unavailable' }
        $deltaX = $width - $state.window.client[0]
        $deltaY = $height - $state.window.client[1]
        [void][ResizeT11]::SetCursorPos($point.X,$point.Y)
        Start-Sleep -Milliseconds 100
        [ResizeT11]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
        try {
            Start-Sleep -Milliseconds 100
            for ($step=1; $step -le 5; $step++) {
                [void][ResizeT11]::SetCursorPos(($point.X+[int]($deltaX*$step/5)),($point.Y+[int]($deltaY*$step/5)))
                Start-Sleep -Milliseconds 80
            }
        } finally { [ResizeT11]::mouse_event(4,0,0,0,[UIntPtr]::Zero) }
        return
    }
    # Exercise the same modal message path as the final edge-drag release.
    [void][ResizeT11]::SendMessageW($h,0x0231,[IntPtr]::Zero,[IntPtr]::Zero)
    try {
        if (![ResizeT11]::SetWindowPos($h,[IntPtr]::Zero,20,30,($width+$extraWidth),($height+$extraHeight),0x14)) { throw 'SetWindowPos failed' }
    } finally {
        [void][ResizeT11]::SendMessageW($h,0x0232,[IntPtr]::Zero,[IntPtr]::Zero)
    }
}
$app = Start-Process (Join-Path $DotnetRoot 'dotnet.exe') -ArgumentList ('"'+$ClientDll+'"') -PassThru
try {
    foreach ($fps in $FpsModes) {
        $before = @(Get-ChildItem $env:TEMP -Directory -Filter 'po-link-video-*' | ForEach-Object FullName)
        Click-Button "Escritorio $fps FPS"
        $video = Wait-Until { Get-Process gliff-windows -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } | Select-Object -First 1 }
        $candidate = Wait-Until { Get-ChildItem $env:TEMP -Directory -Filter 'po-link-video-*' | Where-Object { $_.FullName -notin $before } | Select-Object -First 1 }
        $script:stats = Join-Path $Directory ($candidate.Name + ".json")
        $state = Wait-Until { $s = Read-Stats; if ($s.input.geometry -and $s.session.frames -gt 0) { $s } }
        $index = 0
        $sizes = @(@(1600,900),@(2980,1020),@(880,1220),@(1200,800),@(2980,1020),@(880,1220),@(1600,900))
        if ($Quick) { $sizes = ,@(1600,900) }
        if ($Snap) { $sizes += ,@(-1,-1) }
        if ($Maximize) { $sizes += ,@(0,0) }
        foreach ($size in $sizes) {
            $index++
            $prefix = "$fps-$index"
            $oldCount = @($state.resizes).Count
            if ($size[0] -eq 0) { Focus-Video; [void][ResizeT11]::ShowWindow($video.MainWindowHandle,3) }
            elseif ($size[0] -eq -1) { Snap-Window }
            else { Resize-Window $size[0] $size[1] $state }
            $state = Wait-Until {
                $s = Read-Stats
                if (@($s.resizes).Count -gt $oldCount -and $s.resizes[-1].first_picture_ms -ne $null -and ($size[0] -le 0 -or ($s.input.geometry.view[0] -eq $size[0] -and $s.input.geometry.view[1] -eq $size[1]))) { $s }
            } $(if ($size[0] -eq -1 -and $ManualSnap) { 90 } else { 15 })
            Write-Json (Join-Path $Directory "$prefix-presented.json") $state
            $null = Wait-Until { Test-Path (Join-Path $Directory "$prefix-click.ready") } 60
            $h = $video.MainWindowHandle
            Focus-Video
            [uint32]$focused = 0
            [void][ResizeT11]::GetWindowThreadProcessId([ResizeT11]::GetForegroundWindow(),[ref]$focused)
            $origin = [ResizeT11+Point]::new(); $rect = [ResizeT11+Rect]::new()
            [void][ResizeT11]::ClientToScreen($h,[ref]$origin)
            [void][ResizeT11]::GetClientRect($h,[ref]$rect)
            $w = [int]$state.input.geometry.view[0]; $height = [int]$state.input.geometry.view[1]
            $dx = [int][math]::Floor(($state.window.client[0]-$w)/2)
            $dy = [int][math]::Floor(($state.window.client[1]-$height)/2)
            $x = [int]($w/2); $y = [int]($height/2)
            if ($OffCenter) { $x = [int]($w*0.31); $y = [int]($height*0.63) }
            Write-Json (Join-Path $Directory "$prefix-pointer.json") @{x=$x; y=$y}
            $top = $rect.Bottom - $state.window.client[1]
            $point = [ResizeT11+Point]::new()
            $point.X = $origin.X+$dx+$x; $point.Y = $origin.Y+$top+$dy+$y
            [uint32]$under = 0
            [void][ResizeT11]::GetWindowThreadProcessId([ResizeT11]::WindowFromPoint($point),[ref]$under)
            if ($focused -eq $video.Id -and $under -eq $video.Id) {
                [void][ResizeT11]::SetCursorPos($point.X,$point.Y)
                Start-Sleep -Milliseconds 120
                [ResizeT11]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
                Start-Sleep -Milliseconds 60
                [ResizeT11]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
            } else {
                "focus=$focused target=$under renderer=$($video.Id)" | Set-Content (Join-Path $Directory "$prefix-click.skipped")
            }
            if ($focused -eq $video.Id -and $under -eq $video.Id) {
                $cursor = [ResizeT11+CursorInfo]::new()
                $cursor.Size = [Runtime.InteropServices.Marshal]::SizeOf($cursor)
                Start-Sleep -Milliseconds 200
                if (![ResizeT11]::GetCursorInfo([ref]$cursor)) { throw 'GetCursorInfo inside failed' }
                $inside = $cursor.Flags; $insideHandle=$cursor.Handle.ToInt64()
                # Crop only the synthetic GTK text within the verified renderer.
                $crop = [ResizeT11+Point]::new()
                $scale=$state.input.geometry.scale_milli/1000.0
                $crop.X=$origin.X+$dx+[int](16*$scale); $crop.Y=$origin.Y+$top+$dy+[int](125*$scale)
                $cropWidth=[int][math]::Min(550*$scale,$w-32); $cropHeight=[int](150*$scale)
                $end=[ResizeT11+Point]::new(); $end.X=$crop.X+$cropWidth-1; $end.Y=$crop.Y+$cropHeight-1
                if ((Owner ([ResizeT11]::GetForegroundWindow())) -eq $video.Id -and (Owner ([ResizeT11]::WindowFromPoint($crop))) -eq $video.Id -and (Owner ([ResizeT11]::WindowFromPoint($end))) -eq $video.Id) {
                    $bitmap=New-Object Drawing.Bitmap $cropWidth,$cropHeight
                    $graphics=[Drawing.Graphics]::FromImage($bitmap)
                    try { $graphics.CopyFromScreen($crop.X,$crop.Y,0,0,$bitmap.Size); $bitmap.Save((Join-Path $Directory "$prefix-text.png"),[Drawing.Imaging.ImageFormat]::Png) }
                    finally { $graphics.Dispose(); $bitmap.Dispose() }
                }
                $outer = [ResizeT11+Rect]::new()
                [void][ResizeT11]::GetWindowRect($h,[ref]$outer)
                $outside = [ResizeT11+Point]::new(); $outside.X=10; $outside.Y=10
                if ((Owner ([ResizeT11]::WindowFromPoint($outside))) -ne $video.Id) {
                    [void][ResizeT11]::SetCursorPos($outside.X,$outside.Y)
                    Start-Sleep -Milliseconds 500
                    $cursor = [ResizeT11+CursorInfo]::new()
                    $cursor.Size = [Runtime.InteropServices.Marshal]::SizeOf($cursor)
                    $outsideInfo = [ResizeT11]::GetCursorInfo([ref]$cursor)
                    $outsideError = if (!$outsideInfo) { [Runtime.InteropServices.Marshal]::GetLastWin32Error() } else { 0 }
                    Write-Json (Join-Path $Directory "$prefix-cursor.json") @{inside=$inside; insideHandle=$insideHandle; outside=$(if ($outsideInfo) {$cursor.Flags} else {$null}); outsideHandle=$(if ($outsideInfo) {$cursor.Handle.ToInt64()} else {$null}); outsideX=$cursor.Position.X; outsideY=$cursor.Position.Y; outsideError=$outsideError}
                } else {
                    Write-Json (Join-Path $Directory "$prefix-cursor.json") @{inside=$inside; outside=$null}
                }
            }
            $sampleStart = Read-Stats
            Write-Json (Join-Path $Directory "$prefix-sample-start.json") $sampleStart
            if ($size[0] -eq 0 -and $MaxSampleSeconds -gt 0) { Start-Sleep -Seconds $MaxSampleSeconds }
            else { Start-Sleep -Seconds $SampleSeconds }
            $state = Read-Stats
            Write-Json (Join-Path $Directory "$prefix-sample.json") $state
            $null = Wait-Until { Test-Path (Join-Path $Directory "$prefix-sample.done") } 60
        }
        [void]$video.CloseMainWindow()
        if (!$video.WaitForExit(10000)) { throw 'Renderer did not close' }
        Write-Json (Join-Path $Directory "$fps-final.json") (Read-Stats)
        $video = $null
    }
    New-Item -ItemType File -Path (Join-Path $Directory 'matrix.done') | Out-Null
} catch {
    $_.Exception.Message | Set-Content (Join-Path $Directory 'matrix.error')
    throw
} finally {
    if ($video -and !$video.HasExited) { [void]$video.CloseMainWindow(); [void]$video.WaitForExit(5000) }
    if (!$app.HasExited) { [void]$app.CloseMainWindow(); [void]$app.WaitForExit(5000) }
}
