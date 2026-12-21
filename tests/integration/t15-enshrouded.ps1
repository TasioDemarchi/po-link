[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][string]$DotnetRoot,
    [Parameter(Mandatory)][string]$Renderer,
    [Parameter(Mandatory)][string]$Bridge,
    [Parameter(Mandatory)][string]$ClientDll,
    [Parameter(Mandatory)][string]$PresentMon,
    [Parameter(Mandatory)][string]$CaptureScript,
    [Parameter(Mandatory)][int]$GameProcessId,
    [int[]]$FpsModes=@(30,60),
    [switch]$VisibleOnly
)

# The same native game process, scene and settings must be kept for every phase.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class BenchmarkT15 {
 [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
 [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd,int command);
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int width,int height,uint flags);
 [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
}
'@
[void][BenchmarkT15]::SetProcessDpiAwarenessContext([IntPtr](-4))
$env:DOTNET_ROOT=$DotnetRoot
$env:PO_LINK_VIDEO_CLIENT=$Renderer
$env:PO_LINK_VIDEO_BRIDGE=$Bridge
$env:PO_LINK_VIDEO_STATS_DIR=$Directory
if (Get-Process gliff-windows -ErrorAction SilentlyContinue) { throw 'Existing renderer' }
function Wait-Until($test,[int]$seconds=30) {
    $deadline=[DateTime]::UtcNow.AddSeconds($seconds)
    do {
        $result=& $test
        if($result){return $result}
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'Benchmark preparation timed out'
}
function Stats {
    if ($script:statsPath -and (Test-Path $script:statsPath)) {
        try { Get-Content $script:statsPath -Raw | ConvertFrom-Json } catch { }
    }
}
function Save($name,$value) {
    $value | ConvertTo-Json -Depth 20 -Compress | Set-Content -Encoding UTF8 (Join-Path $Directory "$name.json")
}
function Button($name) {
    Wait-Until {
        $app.Refresh()
        if ($app.MainWindowHandle -eq [IntPtr]::Zero){return}
        $root=[Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
        $condition=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty),$name
        $item=$root.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)
        if($item -and $item.Current.IsEnabled){$item}
    }
}
function Capture-Condition($sample,$visibleHandle=0) {
    Write-Output "START $sample at $([DateTimeOffset]::UtcNow.ToString('o'))"
    & $CaptureScript -PresentMon $PresentMon -GameProcessId $GameProcessId -OutputDirectory $Directory -Sample $sample -Seconds 180 -Delay 10 -Elevated -FocusGame -VisibleWindowHandle $visibleHandle
    Write-Output "DONE $sample at $([DateTimeOffset]::UtcNow.ToString('o'))"
}
function Verify-Session($before,$after,$fps) {
    if ($after.sessions[0].id -ne $before.sessions[0].id -or $after.sessions[0].retries -ne $before.sessions[0].retries -or
        ($after.sessions[0].stream.stream -join ',') -ne ($before.sessions[0].stream.stream -join ',') -or
        ($after.sessions[0].stream.view -join ',') -ne ($before.sessions[0].stream.view -join ',') -or
        $after.fps_cap -ne $fps -or $after.session.decode_errors -or $after.session.drain_errors) { throw 'Session, geometry, cadence or decoding changed during benchmark' }
}
$app=Start-Process (Join-Path $DotnetRoot 'dotnet.exe') -ArgumentList ('"'+$ClientDll+'"') -PassThru
try {
    foreach($fps in $FpsModes) {
        $before=@(Get-ChildItem $Directory -File -Filter 'po-link-video-*.json' | ForEach-Object FullName)
        (Button "Escritorio $fps FPS").GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        $video=Wait-Until { Get-Process gliff-windows -ErrorAction SilentlyContinue | Where-Object {$_.MainWindowHandle -ne [IntPtr]::Zero} | Select-Object -First 1 }
        try {
            $handle=$video.MainWindowHandle
            $script:statsPath=(Wait-Until { Get-ChildItem $Directory -File -Filter 'po-link-video-*.json' | Where-Object {$_.FullName -notin $before} | Select-Object -First 1 }).FullName
            $null=Wait-Until { $s=Stats; if($s.sessions[0].stream -and $s.input.geometry){$s} }
            [void][BenchmarkT15]::ShowWindow($handle,9)
            [void][BenchmarkT15]::SetWindowPos($handle,[IntPtr]::Zero,150,100,1600,1000,0x10)
            Start-Sleep -Seconds 4
            $initial=Wait-Until { $s=Stats; if($s.sessions[0].stream -and $s.fps_cap -eq $fps -and $s.window.client[0] -gt 0){$s} }
            Save "cap-$fps-initial" $initial
            $previousFrames=$initial.sessions[0].frames
            if (!$VisibleOnly) {
                [void][BenchmarkT15]::ShowWindow($handle,6)
                $null=Wait-Until { $s=Stats; if([BenchmarkT15]::IsIconic($handle) -and $s.sessions[0].video_paused){$s} }
                Start-Sleep -Seconds 3
                $minBefore=Stats; Save "minimized-$fps-before" $minBefore
                Capture-Condition "minimized-$fps"
                $minAfter=Stats; Save "minimized-$fps-after" $minAfter
                Verify-Session $initial $minAfter $fps
                if(![BenchmarkT15]::IsIconic($handle) -or !$minAfter.sessions[0].video_paused -or
                    $minBefore.sessions[0].frames -ne $minAfter.sessions[0].frames -or $minBefore.present.shown -ne $minAfter.present.shown -or
                    $minAfter.input.grab -or $minAfter.sessions[0].keys_down -or $minAfter.sessions[0].buttons_down) { throw 'The minimized condition did not remain paused' }
                $previousFrames=$minAfter.sessions[0].frames
            }
            [void][BenchmarkT15]::ShowWindow($handle,9)
            if (![BenchmarkT15]::SetWindowPos($handle,[IntPtr](-1),150,100,1600,1000,0x50)) { throw 'Cannot place renderer above game' }
            $null=Wait-Until {$s=Stats; if(!$s.sessions[0].video_paused -and $s.sessions[0].frames -gt $previousFrames -and $s.fps_cap -eq $fps){$s} }
            Start-Sleep -Seconds 3
            $visibleBefore=Stats; Save "visible-$fps-before" $visibleBefore
            Capture-Condition "visible-$fps" ($handle.ToInt64())
            $visibleAfter=Stats; Save "visible-$fps-after" $visibleAfter
            Verify-Session $initial $visibleAfter $fps
            if([BenchmarkT15]::IsIconic($handle) -or $visibleAfter.sessions[0].video_paused -or $visibleAfter.sessions[0].frames -le $visibleBefore.sessions[0].frames -or $visibleAfter.present.shown -le $visibleBefore.present.shown -or $visibleAfter.input.grab) { throw 'The visible condition did not keep streaming with game focus' }
            if ($VisibleOnly) { Write-Output "PASS cap ${fps}: visible condition remained active" } else { Write-Output "PASS cap ${fps}: minimized stayed paused and visible remained active, same session" }
        } finally {
            if(!$video.HasExited){
                [void][BenchmarkT15]::SetWindowPos($video.MainWindowHandle,[IntPtr](-2),0,0,0,0,0x13)
                [void]$video.CloseMainWindow()
                if(!$video.WaitForExit(15000)){throw 'Renderer did not close cleanly'}
            }
        }
        Save "cap-$fps-final" (Stats)
        Start-Sleep -Seconds 3
    }
    'PASS' | Set-Content (Join-Path $Directory 'benchmark.done')
} finally {
    if(!$app.HasExited){[void]$app.CloseMainWindow(); [void]$app.WaitForExit(10000)}
}
