[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Reject','Accept','Cancel','CloseCancel')][string]$Phase,
    [Parameter(Mandatory)][string]$Directory,
    [string]$Dotnet,
    [string]$CheckerDll,
    [string]$ClientExe
)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$link=Join-Path $env:LOCALAPPDATA 'po-link\link.v1'
if((Test-Path $link) -or (Get-Process PoLink.Windows -ErrorAction SilentlyContinue)){throw 'Expected unlinked, closed client'}
function Wait-Until($test,[int]$seconds=25){
    $deadline=[DateTime]::UtcNow.AddSeconds($seconds)
    do {$result=& $test;if($result){return $result};Start-Sleep -Milliseconds 100}while([DateTime]::UtcNow -lt $deadline)
    throw 'Timed out waiting for native UI'
}
function Find-Element($name,$pattern=$null){
    $app.Refresh()
    if($app.HasExited){throw 'Client exited unexpectedly'}
    if($app.MainWindowHandle -eq [IntPtr]::Zero){return}
    $root=[Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
    $cond=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty),$name
    $items=@($root.FindAll([Windows.Automation.TreeScope]::Descendants,$cond)|Where-Object {$_.Current.IsEnabled -and !$_.Current.IsOffscreen})
    if($pattern){$items=@($items|Where-Object {$supported=$null; $_.TryGetCurrentPattern($pattern,[ref]$supported)})}
    $items|Select-Object -First 1
}
function Click($name){
    $pattern=[Windows.Automation.InvokePattern]::Pattern
    (Wait-Until {Find-Element $name $pattern}).GetCurrentPattern($pattern).Invoke()
}
function Start-App {
    if($ClientExe){Start-Process $ClientExe}
    else{Start-Process (Join-Path ([Environment]::GetFolderPath('Programs')) 'po-link.lnk')}
    $script:app=Wait-Until {Get-Process PoLink.Windows -ErrorAction SilentlyContinue|Select-Object -First 1}
}
try {
    Start-App
    Click 'Vincular dispositivo'
    Click 'Comprobar equipo'
    Click 'Vincular equipo'
    $null=Wait-Until {Find-Element 'Esperando autorización en Omarchy'}
    $null=Wait-Until {Find-Element 'Solicitud enviada. Autorizá el vínculo en Omarchy.'}
    'READY' | Set-Content (Join-Path $Directory "$Phase.ready")
    if($Phase -eq 'Accept'){
        $null=Wait-Until {Find-Element 'Vínculo seguro establecido'} 115
        if(!(Test-Path $link)){throw 'Accepted link missing'}
        Click 'Ir al inicio'
        $null=Wait-Until {Find-Element 'Conectar'}
        'PASS installed WPF linked through Omarchy approval only'
    }elseif($Phase -eq 'Cancel'){
        if($Dotnet -and $CheckerDll){
            & $Dotnet $CheckerDll --approval-pending
            if($LASTEXITCODE -ne 0){throw 'Pending security checks failed'}
        }
        Click 'Cancelar'
        $null=Wait-Until {Find-Element 'Vincular dispositivo'} 20
        if(Test-Path $link){throw 'Cancelled link retained'}
        'PASS cancellation removed pending credential'
    }elseif($Phase -eq 'CloseCancel'){
        [void]$app.CloseMainWindow()
        if(!$app.WaitForExit(10000)){throw 'Client did not close during approval'}
        Start-App
        $null=Wait-Until {Find-Element 'Vincular dispositivo' ([Windows.Automation.InvokePattern]::Pattern)} 20
        if(Test-Path $link){throw 'Close cancellation retained a completed link'}
        if(Get-Process gliff-windows,PoLink.VideoBridge -ErrorAction SilentlyContinue){throw 'Unexpected video after close cancellation'}
        'PASS closing pending WPF request and restarting reconciled cancellation'
    }else{
        $null=Wait-Until {Find-Element 'Solicitud de autorización rechazada, vencida o inscripción inválida.'} 115
        if(Test-Path $link){throw 'Rejected link retained'}
        'PASS Omarchy rejection removed pending credential'
    }
    'PASS' | Set-Content (Join-Path $Directory "$Phase.done")
}finally{
    if($app -and !$app.HasExited){[void]$app.CloseMainWindow(); if(!$app.WaitForExit(10000)){throw 'App did not close'}}
}
