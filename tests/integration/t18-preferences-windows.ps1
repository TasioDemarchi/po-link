[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Unlinked','Linked','ActiveRevoke')][string]$Phase,
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][string]$DotnetRoot,
    [Parameter(Mandatory)][string]$Renderer,
    [Parameter(Mandatory)][string]$Bridge,
    [Parameter(Mandatory)][string]$ClientDll,
    [Parameter(Mandatory)][string]$CheckerDll,
    [switch]$InstalledShortcut
)

# Interactive Windows desktop only, isolated link and preferences.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class PreferencesT18 {
 [DllImport("user32.dll")] public static extern IntPtr SendMessageW(IntPtr hwnd,uint msg,IntPtr w,IntPtr l);
}
'@
$env:DOTNET_ROOT=$DotnetRoot
if($InstalledShortcut){
    Remove-Item Env:PO_LINK_VIDEO_CLIENT,Env:PO_LINK_VIDEO_BRIDGE -ErrorAction SilentlyContinue
}else{
    $env:PO_LINK_VIDEO_CLIENT=$Renderer
    $env:PO_LINK_VIDEO_BRIDGE=$Bridge
}
$env:PO_LINK_VIDEO_STATS_DIR=$Directory
$preferences=Join-Path $env:LOCALAPPDATA 'po-link\preferences.v1.json'
$link=Join-Path $env:LOCALAPPDATA 'po-link\link.v1'
if(Get-Process gliff-windows -ErrorAction SilentlyContinue){throw 'Existing renderer'}
if($Phase -eq 'Unlinked' -and ((Test-Path $preferences) -or (Test-Path $link))){throw 'Existing preference or link must remain untouched'}
if($Phase -ne 'Unlinked' -and (!(Test-Path $preferences) -or !(Test-Path $link))){throw 'Expected isolated preference and link'}
function Wait-Until($test,[int]$seconds=25){
    $deadline=[DateTime]::UtcNow.AddSeconds($seconds)
    do {
        $result=& $test
        if($result){return $result}
        Start-Sleep -Milliseconds 100
    } while([DateTime]::UtcNow -lt $deadline)
    throw 'Validation phase timed out'
}
function Start-App {
    if($InstalledShortcut){
        $shortcut=Join-Path ([Environment]::GetFolderPath('Programs')) 'po-link.lnk'
        Start-Process $shortcut
        $script:app=Wait-Until {Get-Process PoLink.Windows -ErrorAction SilentlyContinue | Select-Object -First 1}
    }else{
        $script:app=Start-Process (Join-Path $DotnetRoot 'dotnet.exe') -ArgumentList ('"'+$ClientDll+'"') -PassThru
    }
}
function Element($name,$pattern=$null){
    Add-Content (Join-Path $Directory "$Phase-trace.txt") "Find: $name"
    Wait-Until {
        $app.Refresh()
        if($app.HasExited){throw 'WPF exited unexpectedly'}
        if($app.MainWindowHandle -eq [IntPtr]::Zero){return}
        $root=[Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
        $cond=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty),$name
        $items=@($root.FindAll([Windows.Automation.TreeScope]::Descendants,$cond)|Where-Object {$_.Current.IsEnabled})
        if($pattern){$items=@($items | Where-Object {$supported=$null; $_.TryGetCurrentPattern($pattern,[ref]$supported)})}
        if($items.Count){$visible=$items|Where-Object {!$_.Current.IsOffscreen}|Select-Object -First 1; if($visible){$visible}else{$items[0]}}
    }
}
function Click($name){(Element $name ([Windows.Automation.InvokePattern]::Pattern)).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()}
function Select-Radio($name){(Element $name ([Windows.Automation.SelectionItemPattern]::Pattern)).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()}
function Selected($name){(Element $name ([Windows.Automation.SelectionItemPattern]::Pattern)).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected}
function Set-Auto([bool]$enabled){
    $toggle=(Element 'Conexión automática' ([Windows.Automation.TogglePattern]::Pattern)).GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern)
    $expected=if($enabled){[Windows.Automation.ToggleState]::On}else{[Windows.Automation.ToggleState]::Off}
    if($toggle.Current.ToggleState -ne $expected){$toggle.Toggle()}
}
function Check-Prefs([bool]$auto,[int]$fps,[string]$overlay,[string]$name){
    Add-Content (Join-Path $Directory "$Phase-trace.txt") "Preferences: $name"
    $p=Wait-Until {
        try {$data=Get-Content $preferences -Raw|ConvertFrom-Json
            $profiles=@($data.devices.PSObject.Properties)
            $validDevice=if($fps -eq 0){$profiles.Count -eq 0}else{$profiles.Count -eq 1 -and $profiles[0].Value.video_fps -eq $fps}
            if($data.version -eq 2 -and $data.auto_connect -eq $auto -and $validDevice -and $data.overlay -eq $overlay){$data}
        }catch{}
    }
    $names=@($p.PSObject.Properties.Name|Sort-Object)
    if(($names -join ',') -ne 'auto_connect,devices,overlay,version'){throw 'Unexpected data in JSON preferences'}
    $p|ConvertTo-Json -Depth 5 -Compress|Set-Content -Encoding UTF8 (Join-Path $Directory "$name.json")
}
function Stop-App {
    if($app -and !$app.HasExited){
        [void]$app.CloseMainWindow()
        if(!$app.WaitForExit(10000)){throw 'WPF did not close'}
    }
}
function Start-Video([int]$fps,[string]$overlay,$before){
    $script:video=Wait-Until {Get-Process gliff-windows -ErrorAction SilentlyContinue|Where-Object MainWindowHandle -ne ([IntPtr]::Zero)|Select-Object -First 1}
    $script:statsPath=(Wait-Until {Get-ChildItem $Directory -Filter 'po-link-video-*.json'|Where-Object {$_.FullName -notin $before}|Select-Object -First 1}).FullName
    $s=Wait-Until {
        $s=Stats
        if($s.fps_cap -eq $fps -and $s.overlay -eq $overlay -and $s.input.geometry.scale_milli -eq 1250 -and $s.sessions[0].stream){
            if(($s.input.geometry.stream -join 'x') -ne ($s.input.geometry.view -join 'x')){throw 'Geometry mismatch'}
            $s
        }
    }
    $s|ConvertTo-Json -Depth 20 -Compress|Set-Content -Encoding UTF8 (Join-Path $Directory "video-$fps-$overlay.json")
}
function Stats {
    if($script:statsPath){try {Get-Content $script:statsPath -Raw|ConvertFrom-Json}catch{}}
}
function Stop-Video {
    if($video -and !$video.HasExited){
        [void]$video.CloseMainWindow()
        if(!$video.WaitForExit(15000)){throw 'Renderer did not close'}
    }
    $s=Stats
    if(!$s.complete -or $s.session.decode_errors -or $s.session.drain_errors){throw 'Video shutdown failed'}
}
function Before-Stats {@(Get-ChildItem $Directory -Filter 'po-link-video-*.json' | ForEach-Object FullName)}
try {
    if($Phase -eq 'Unlinked'){
        Start-App
        Click 'Configuración'
        Select-Radio 'Detallado'
        Set-Auto $true
        Check-Prefs $true 0 'detailed' 'unlinked-saved'
        Stop-App
        Start-App
        Start-Sleep -Seconds 3
        if(Get-Process gliff-windows -ErrorAction SilentlyContinue){throw 'Automatic session without linked peer'}
        Click 'Configuración'
        if(!(Selected 'Detallado')){throw 'Settings not restored'}
        Set-Auto $false
        Check-Prefs $false 0 'detailed' 'unlinked-restored'
        Stop-App
        'PASS settings accessible without linked peer, persisted and restored after restart, no automatic session without link'
    } elseif($Phase -eq 'Linked') {
        $before=Before-Stats
        Start-App
        $null=Element 'Conectar'
        Start-Sleep -Seconds 2
        if(Get-Process gliff-windows -ErrorAction SilentlyContinue){throw 'Automatic session while disabled'}
        Click 'Configurar conexión'
        Select-Radio '30 FPS'
        Click 'Volver al inicio'
        Click 'Conectar'
        Start-Video 30 'detailed' $before
        [void][PreferencesT18]::SendMessageW($video.MainWindowHandle,0x112,[IntPtr]0x20,[IntPtr]::Zero)
        Check-Prefs $false 30 'hidden' 'overlay-saved-during-session'
        Stop-Video
        Click 'Configuración'
        if(!(Selected 'Oculto')){throw 'Native overlay selection not reflected in settings'}
        Select-Radio 'Básico'
        Set-Auto $true
        Click 'Volver al inicio'
        Click 'Configurar conexión'
        Select-Radio '60 FPS'
        Click 'Volver al inicio'
        Check-Prefs $true 60 'basic' 'automatic-enabled'
        Stop-App
        $before=Before-Stats
        Start-App
        Start-Video 60 'basic' $before
        [void][PreferencesT18]::SendMessageW($video.MainWindowHandle,0x112,[IntPtr]0x40,[IntPtr]::Zero)
        Check-Prefs $true 60 'detailed' 'automatic-overlay-saved'
        Stop-Video

        # Hold the authenticated token only in the checker process until the UI revokes it.
        $start=[Diagnostics.ProcessStartInfo]::new((Join-Path $DotnetRoot 'dotnet.exe'))
        $start.Arguments='"'+$CheckerDll+'" --wait-revocation'
        $start.UseShellExecute=$false
        $start.RedirectStandardInput=$true
        $start.RedirectStandardOutput=$true
        $start.RedirectStandardError=$true
        $checker=[Diagnostics.Process]::Start($start)
        $lines=@()
        try {
            for($i=0;$i -lt 8;$i++){
                $read=$checker.StandardOutput.ReadLineAsync()
                if(!$read.Wait(15000) -or $null -eq $read.Result){throw 'Revocation checker not ready'}
                $line=$read.Result
                $lines+=$line
                if($line.StartsWith('Revoke the link')){break}
            }
            if($lines[-1] -notlike 'Revoke the link*'){throw 'Revocation checker did not authenticate'}
            Click 'Configurar conexión'
            Click 'Revocar vínculo'
            Click 'Confirmar revocación'
            $null=Wait-Until {!(Test-Path $link)}
            $checker.StandardInput.WriteLine()
            $checker.StandardInput.Close()
            if(!$checker.WaitForExit(15000) -or $checker.ExitCode -ne 0){throw 'Revoked credential checker failed'}
            $lines+=$checker.StandardOutput.ReadToEnd()
            $lines|Set-Content (Join-Path $Directory 'revocation.log')
        } finally {
            if(!$checker.HasExited){$checker.Kill()}
            $checker.Dispose()
            $checker=$null
        }
        Stop-App
        Start-App
        Start-Sleep -Seconds 3
        if(Get-Process gliff-windows -ErrorAction SilentlyContinue){throw 'Automatic session after revocation'}
        Check-Prefs $true 60 'detailed' 'preferences-after-revocation'
        $null=Element 'Vincular dispositivo'
        Stop-App
        'PASS 30 FPS manual, in-session overlay persistence, 60 FPS automatic after restart, revocation and no access afterward'
    } else {
        $before=Before-Stats
        Start-App
        Start-Video 60 'detailed' $before
        'READY' | Set-Content (Join-Path $Directory 'active-revoke.ready')
        $null=Wait-Until {Test-Path (Join-Path $Directory 'active-revoke.go')} 90
        if(!$video.HasExited){Stop-Video}
        $null=Wait-Until {!(Test-Path $link)} 30
        $null=Element 'Vincular dispositivo'
        Stop-App
        Start-App
        Start-Sleep -Seconds 3
        if(Get-Process gliff-windows -ErrorAction SilentlyContinue){throw 'Automatic session after host revocation'}
        Check-Prefs $true 60 'detailed' 'active-revoke-preferences'
        Stop-App
        'PASS active host revocation, discarded DPAPI link, no automatic access after restart'
    }
    'PASS' | Set-Content (Join-Path $Directory "$Phase.done")
} finally {
    if($checker -and !$checker.HasExited){$checker.Kill()}
    if($video -and !$video.HasExited){[void]$video.CloseMainWindow();[void]$video.WaitForExit(5000)}
    if($app -and !$app.HasExited){[void]$app.CloseMainWindow();if(!$app.WaitForExit(5000)){$app.Kill()}}
}
