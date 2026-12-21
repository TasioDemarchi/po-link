[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][string]$DotnetRoot,
    [Parameter(Mandatory)][string]$Renderer,
    [Parameter(Mandatory)][string]$Bridge,
    [Parameter(Mandatory)][string]$ClientDll,
    [switch]$ReconnectOnly
)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class RecoveryT16 {
 [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd,int command);
 [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
}
'@
$env:DOTNET_ROOT=$DotnetRoot
$env:PO_LINK_VIDEO_CLIENT=$Renderer
$env:PO_LINK_VIDEO_BRIDGE=$Bridge
$env:PO_LINK_VIDEO_STATS_DIR=$Directory
function Wait-Until($test,[int]$seconds=30) {
    $deadline=[DateTime]::UtcNow.AddSeconds($seconds)
    do { $result=& $test; if($result){return $result}; Start-Sleep -Milliseconds 100 } while([DateTime]::UtcNow -lt $deadline)
    throw 'Validation phase timed out'
}
function Start-Client {
    Start-Process (Join-Path $DotnetRoot 'dotnet.exe') -ArgumentList ('"'+$ClientDll+'"') -PassThru
}
function Open-Video($app,$fps) {
    $before=@(Get-ChildItem $Directory -File -Filter 'po-link-video-*.json' | ForEach-Object FullName)
    $button=Wait-Until {
        $app.Refresh()
        if ($app.MainWindowHandle -eq [IntPtr]::Zero){return}
        $root=[Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
        $cond=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty),"Escritorio $fps FPS"
        $item=$root.FindFirst([Windows.Automation.TreeScope]::Descendants,$cond)
        if($item -and $item.Current.IsEnabled){$item}
    }
    $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $video=Wait-Until {Get-Process gliff-windows -ErrorAction SilentlyContinue | Where-Object {$_.MainWindowHandle -ne [IntPtr]::Zero} | Select-Object -First 1}
    $path=(Wait-Until {Get-ChildItem $Directory -File -Filter 'po-link-video-*.json' | Where-Object {$_.FullName -notin $before} | Select-Object -First 1}).FullName
    $null=Wait-Until {try { $s=Get-Content $path -Raw | ConvertFrom-Json; if($s.sessions[0].stream.rtt_ms -ne $null -and $s.input.geometry){$s} } catch {}}
    return @{Process=$video;Stats=$path}
}
function Wait-Closed($video) {
    $null=Wait-Until { $video.Refresh(); $video.HasExited -and -not (Get-Process PoLink.VideoBridge -ErrorAction SilentlyContinue) } 45
}
function Wait-Acknowledge($name) {
    Set-Content (Join-Path $Directory "$name.ready") "ready"
    $null=Wait-Until {Test-Path (Join-Path $Directory "$name.go")} 150
}
if (Get-Process gliff-windows,PoLink.VideoBridge -ErrorAction SilentlyContinue) {throw 'Existing video process'}
$app=Start-Client
try {
    if($ReconnectOnly){
        $session=Open-Video $app 60
        [void]$session.Process.CloseMainWindow()
        Wait-Closed $session.Process
        'PASS authenticated video after LAN recovery' | Write-Output
        return
    }
    $session=Open-Video $app 30
    if (-not $session.Process.CloseMainWindow()) {throw 'Normal close rejected'}
    Wait-Closed $session.Process
    'PASS voluntary renderer close' | Write-Output
    Wait-Acknowledge 'voluntary'
    $session=Open-Video $app 60
    [void][RecoveryT16]::ShowWindow($session.Process.MainWindowHandle,6)
    $null=Wait-Until {try { $s=Get-Content $session.Stats -Raw | ConvertFrom-Json; if($s.sessions[0].video_paused -and -not $s.input.grab -and -not $s.sessions[0].keys_down -and -not $s.sessions[0].buttons_down){$s} }catch{}}
    $app.Kill()
    $app.WaitForExit()
    Wait-Closed $session.Process
    'PASS abrupt WPF kill with minimized renderer and bridge removed' | Write-Output
    Wait-Acknowledge 'abrupt'
    $app=Start-Client
    $session=Open-Video $app 30
    Wait-Acknowledge 'lan'
    # After link loss the renderer may display an error/reconnect screen. Close
    # it if still present, then prove an authenticated new session can start.
    $session.Process.Refresh()
    if(-not $session.Process.HasExited){[void]$session.Process.CloseMainWindow()}
    Wait-Closed $session.Process
    # T8 allows a manual one-click reconnect after an unavailable state.
    $app.Refresh()
    $root=[Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
    $condition=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty),'Conectar por IP'
    $connect=Wait-Until { $item=$root.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition); if($item -and $item.Current.IsEnabled){$item} }
    $connect.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $session=Open-Video $app 60
    [void]$session.Process.CloseMainWindow()
    Wait-Closed $session.Process
    'PASS authenticated video after LAN recovery'  | Write-Output
} finally {
    if($app -and -not $app.HasExited){[void]$app.CloseMainWindow(); if(-not $app.WaitForExit(10000)){$app.Kill(); $app.WaitForExit()}}
}
