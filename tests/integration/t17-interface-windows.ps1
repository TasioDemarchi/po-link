[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][string]$DotnetRoot,
    [Parameter(Mandatory)][string]$Renderer,
    [Parameter(Mandatory)][string]$Bridge,
    [Parameter(Mandatory)][string]$ClientDll,
    [int[]]$FpsModes=@(30,60)
)

# Native interactive desktop only; isolated DPAPI link and synthetic Linux target.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class InterfaceT17 {
 [DllImport("user32.dll")] public static extern IntPtr SendMessageW(IntPtr hwnd,uint msg,IntPtr w,IntPtr l);
 [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
 [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd,int command);
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int width,int height,uint flags);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
 [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
}
'@
[void][InterfaceT17]::SetProcessDpiAwarenessContext([IntPtr](-4))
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
    } while([DateTime]::UtcNow -lt $deadline)
    throw 'Validation phase timed out'
}
function Stats {
    if ($script:statsPath -and (Test-Path $script:statsPath)) {
        try { Get-Content $script:statsPath -Raw | ConvertFrom-Json } catch { }
    }
}
function Save($name,$value){$value | ConvertTo-Json -Depth 20 -Compress | Set-Content -Encoding UTF8 (Join-Path $Directory "$name.json")}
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
$app=Start-Process (Join-Path $DotnetRoot 'dotnet.exe') -ArgumentList ('"'+$ClientDll+'"') -PassThru
try {
    foreach($fps in $FpsModes){
        $before=@(Get-ChildItem $Directory -File -Filter 'po-link-video-*.json' | ForEach-Object FullName)
        (Button "$fps FPS").GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        (Button "Conectar").GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        $video=Wait-Until {Get-Process gliff-windows -ErrorAction SilentlyContinue | Where-Object {$_.MainWindowHandle -ne [IntPtr]::Zero} | Select-Object -First 1}
        try {
            $script:statsPath=(Wait-Until { Get-ChildItem $Directory -File -Filter 'po-link-video-*.json' | Where-Object {$_.FullName -notin $before} | Select-Object -First 1 }).FullName
            $null=Wait-Until {$s=Stats; if($s.sessions[0].stream -and $s.input.geometry -and $s.sessions[0].stream.rtt_ms -ne $null){$s} }
            [void][InterfaceT17]::ShowWindow($video.MainWindowHandle,9)
            [void][InterfaceT17]::SetWindowPos($video.MainWindowHandle,[IntPtr]::Zero,150,100,1456,950,0x10)
            [void][InterfaceT17]::SetForegroundWindow($video.MainWindowHandle)
            Start-Sleep -Seconds 3
            $initial=Wait-Until {$s=Stats; if($s.sessions[0].stream -and $s.fps_cap -eq $fps -and $s.window.client[0] -gt 0 -and $s.input.geometry.scale_milli -eq 1250){$s} }
            Save "fps-$fps-initial" $initial
            if($initial.overlay -ne "basic" -or $initial.sessions[0].stream.presented_fps -eq $null){throw "Initial overlay lacks real measures"}
            foreach($mode in @(@(0x40,"detailed"),@(0x20,"hidden"),@(0x30,"basic"))){
                [void][InterfaceT17]::SendMessageW($video.MainWindowHandle,0x112,[IntPtr]$mode[0],[IntPtr]::Zero)
                $sample=Wait-Until {$s=Stats; if($s.overlay -eq $mode[1] -and $s.sessions[0].stream.rtt_ms -ne $null){$s}}
                Save "fps-$fps-overlay-$($mode[1])" $sample
            }
            foreach($size in @(@(900,1200),@(3000,1050))){
                [void][InterfaceT17]::SetWindowPos($video.MainWindowHandle,[IntPtr]::Zero,100,60,$size[0],$size[1],0x10)
                Start-Sleep -Seconds 3
                $resized=Wait-Until {$s=Stats; if($s.sessions[0].stream -and $s.sessions[0].stream.stream[0] -eq $s.sessions[0].stream.view[0] -and $s.sessions[0].stream.stream[1] -eq $s.sessions[0].stream.view[1]){$s}}
                if($resized.input.geometry.scale_milli -ne 1250){throw "125% was not retained after resize"}
                if($size[0] -eq 900 -and $resized.sessions[0].stream.stream[0] -ge $resized.sessions[0].stream.stream[1]){throw "Portrait geometry failed"}
                if($size[0] -eq 3000 -and $resized.sessions[0].stream.stream[0] -le 2*$resized.sessions[0].stream.stream[1]){throw "Ultrawide geometry failed"}
                Save "fps-$fps-resize-$($size[0])" $resized
            }
            [void][InterfaceT17]::SetForegroundWindow($video.MainWindowHandle)
            [void][InterfaceT17]::SendMessageW($video.MainWindowHandle,0x112,[IntPtr]0xF030,[IntPtr]::Zero)
            Start-Sleep -Seconds 3
            $maximized=Wait-Until {$s=Stats; if($s.input.geometry.scale_milli -eq 1250 -and $s.sessions[0].stream.stream[0] -ge 3300){$s}}
            Save "fps-$fps-maximized" $maximized
            [void][InterfaceT17]::ShowWindow($video.MainWindowHandle,9)
            [void][InterfaceT17]::SetWindowPos($video.MainWindowHandle,[IntPtr]::Zero,150,100,1456,950,0x10)
            Start-Sleep -Seconds 3
            foreach($cycle in 1,2){
                $old=Stats
                [void][InterfaceT17]::ShowWindow($video.MainWindowHandle,6)
                $null=Wait-Until {$s=Stats; if([InterfaceT17]::IsIconic($video.MainWindowHandle) -and $s.sessions[0].video_paused){$s} }
                Start-Sleep -Seconds 3
                $paused=Stats
                Save "fps-$fps-cycle-$cycle-paused" $paused
                Start-Sleep -Seconds 5
                $quiet=Stats
                Save "fps-$fps-cycle-$cycle-quiet" $quiet
                if(!$quiet.sessions[0].video_paused -or $paused.sessions[0].frames -ne $quiet.sessions[0].frames -or
                    $paused.present.shown -ne $quiet.present.shown -or $quiet.sessions[0].keys_down -or $quiet.sessions[0].buttons_down -or
                    $quiet.input.grab -or ($quiet.sessions[0].stream.rtt_ms -eq $null -and $paused.sessions[0].stream.rtt_ms -eq $null)){throw "Video/input not suspended for cap $fps cycle ${cycle}: frames $($paused.sessions[0].frames) -> $($quiet.sessions[0].frames), presented $($paused.present.shown) -> $($quiet.present.shown), grab $($quiet.input.grab), keys $($quiet.sessions[0].keys_down), buttons $($quiet.sessions[0].buttons_down), RTT $($quiet.sessions[0].stream.rtt_ms)"}
                if($quiet.sessions[0].id -ne $initial.sessions[0].id -or $quiet.sessions[0].retries -ne $initial.sessions[0].retries){throw 'Session reconnected while minimized'}
                [void][InterfaceT17]::ShowWindow($video.MainWindowHandle,9)
                $restored=Wait-Until {
                    $s=Stats
                    if(![InterfaceT17]::IsIconic($video.MainWindowHandle) -and !$s.sessions[0].video_paused -and $s.sessions[0].frames -gt $quiet.sessions[0].frames -and $s.present.shown -gt $quiet.present.shown -and $s.fps_cap -eq $fps){$s}
                }
                if($restored.sessions[0].id -ne $initial.sessions[0].id -or $restored.sessions[0].retries -ne $initial.sessions[0].retries -or
                    ($restored.sessions[0].stream.stream -join ',') -ne ($old.sessions[0].stream.stream -join ',') -or
                    ($restored.sessions[0].stream.view -join ',') -ne ($old.sessions[0].stream.view -join ',') -or
                    $restored.input.geometry.scale_milli -ne 1250 -or $restored.session.decode_errors -or $restored.session.drain_errors){throw 'Restore changed native geometry or session, or decode failed'}
                Save "fps-$fps-cycle-$cycle-restored" $restored
                Write-Output "PASS cap $fps cycle ${cycle}: zero received/presented frames while minimized, RTT remains, same session and native geometry after restore"
                Start-Sleep -Seconds 2
            }
        } finally {
            if(!$video.HasExited){[void]$video.CloseMainWindow(); if(!$video.WaitForExit(15000)){throw 'Renderer did not close cleanly'}}
        }
        $final=Stats
        if(!$final.complete -or $final.session.decode_errors -or $final.session.drain_errors){throw 'Renderer final stats not clean'}
        Save "fps-$fps-final" $final
        Start-Sleep -Seconds 3
    }
    'PASS' | Set-Content (Join-Path $Directory 'interface.done')
} finally {
    if(!$app.HasExited){[void]$app.CloseMainWindow(); [void]$app.WaitForExit(10000)}
}
