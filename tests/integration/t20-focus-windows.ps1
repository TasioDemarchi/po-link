[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Directory,
    [Parameter(Mandatory)] [string] $Renderer
)
# Interactive native Windows test, with an authorized link and idle desktop.
# The Linux controller launches the synthetic GTK target, focuses it on gliff-1
# and writes Target.ready after Renderer.ready. No input targets user content.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms,System.Drawing,UIAutomationClient,UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class FocusCheck {
 [StructLayout(LayoutKind.Sequential)] public struct Point { public int X,Y; }
 [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left,Top,Right,Bottom; }
 [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint p);
 [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
 [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd,int command);
 [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h,out Rect r);
 [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h,ref Point p);
 [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point p);
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")] public static extern void mouse_event(uint flags,uint dx,uint dy,uint data,UIntPtr extra);
 [DllImport("user32.dll")] public static extern void keybd_event(byte vk,byte scan,uint flags,UIntPtr extra);
 [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint value,uint type);
 [DllImport("user32.dll")] public static extern IntPtr SendMessageW(IntPtr hwnd,uint msg,IntPtr w,IntPtr l);
}
'@
[void][FocusCheck]::SetProcessDpiAwarenessContext([IntPtr](-4))
$dir=Join-Path $env:LOCALAPPDATA 'po-link'
$env:DOTNET_ROOT=Join-Path $dir 'tools\dotnet-10.0.405'
$env:PO_LINK_VIDEO_CLIENT=$Renderer
$env:PO_LINK_VIDEO_BRIDGE=Join-Path $dir 'app\PoLink.VideoBridge\PoLink.VideoBridge.exe'
$env:PO_LINK_VIDEO_STATS_DIR=$Directory
$video=$null;$app=$null;$form=$null
function Wait-Until($test,[int]$seconds=25){
 $deadline=[DateTime]::UtcNow.AddSeconds($seconds)
 do {[Windows.Forms.Application]::DoEvents();$r=& $test;if($r){return $r};Start-Sleep -Milliseconds 100}while([DateTime]::UtcNow -lt $deadline)
 throw 'Test phase timeout'
}
function Trace($line){Add-Content (Join-Path $Directory 'trace.txt') $line}
function ForegroundOwner(){[uint32]$p=0;[void][FocusCheck]::GetWindowThreadProcessId([FocusCheck]::GetForegroundWindow(),[ref]$p);$p}
function Owner($h){[uint32]$p=0;[void][FocusCheck]::GetWindowThreadProcessId($h,[ref]$p);$p}
function Tap([byte]$vk){
 [FocusCheck]::keybd_event($vk,[byte][FocusCheck]::MapVirtualKey($vk,0),0,[UIntPtr]::Zero)
 Start-Sleep -Milliseconds 35
 [FocusCheck]::keybd_event($vk,[byte][FocusCheck]::MapVirtualKey($vk,0),2,[UIntPtr]::Zero)
}
function Key([byte]$vk,[bool]$up=$false){[FocusCheck]::keybd_event($vk,[byte][FocusCheck]::MapVirtualKey($vk,0),$(if($up){2}else{0}),[UIntPtr]::Zero)}
function ClickAt([int]$x,[int]$y,[uint32]$owner){
 $point=[FocusCheck+Point]::new();$point.X=$x;$point.Y=$y
 if((Owner ([FocusCheck]::WindowFromPoint($point))) -ne $owner){throw 'Unexpected pointer target'}
 [void][FocusCheck]::SetCursorPos($x,$y)
 [FocusCheck]::mouse_event(2,0,0,0,[UIntPtr]::Zero);[FocusCheck]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
}
function RemoteClick(){
 $rect=[FocusCheck+Rect]::new();$point=[FocusCheck+Point]::new()
 if(![FocusCheck]::GetClientRect($video.MainWindowHandle,[ref]$rect) -or ![FocusCheck]::ClientToScreen($video.MainWindowHandle,[ref]$point)){throw 'No renderer geometry'}
 ClickAt ($point.X+[int](($rect.Right-$rect.Left)/2)) ($point.Y+[int](($rect.Bottom-$rect.Top)/2)) $video.Id
 $null=Wait-Until {(ForegroundOwner) -eq $video.Id}
}
function LocalClick(){
 $center=$edit.PointToScreen([Drawing.Point]::new(50,15))
 ClickAt $center.X $center.Y $PID
 [Windows.Forms.Application]::DoEvents()
}
function Stats(){try{Get-Content $script:statsPath -Raw|ConvertFrom-Json}catch{}}
function Snap($name){
 $s=Stats
 [pscustomobject]@{foreground=(ForegroundOwner);renderer=$video.Id;minimized=[FocusCheck]::IsIconic($video.MainWindowHandle);grab=$s.input.grab;hook=$s.input.hook;keys=$s.sessions[0].keys_down;buttons=$s.sessions[0].buttons_down;local=$edit.Text} | ConvertTo-Json -Compress | Add-Content (Join-Path $Directory "$name.json")
}
try{
 if(Get-Process -Name gliff-windows,PoLink.VideoBridge -ErrorAction SilentlyContinue){throw 'Existing renderer'}
 foreach($old in Get-Process PoLink.Windows -ErrorAction SilentlyContinue){[void]$old.CloseMainWindow();if(!$old.WaitForExit(10000)){throw 'Existing client did not exit'}}
 $form=New-Object Windows.Forms.Form
 $form.Text='po-link foco test local';$form.StartPosition='Manual';$form.Location=[Drawing.Point]::new(30,70);$form.Size=[Drawing.Size]::new(360,130);$form.TopMost=$true
 $edit=New-Object Windows.Forms.TextBox;$edit.Location=[Drawing.Point]::new(20,20);$edit.Width=280;$form.Controls.Add($edit);$form.Show();[Windows.Forms.Application]::DoEvents()
 $before=@(Get-ChildItem $Directory -Filter 'po-link-video-*.json'|ForEach-Object FullName)
 $app=Start-Process (Join-Path $dir 'app\PoLink.Windows\PoLink.Windows.exe') -PassThru
 $btn=Wait-Until {
  $app.Refresh();if($app.MainWindowHandle -eq 0){return}
  $root=[Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
  $cond=New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty,'Conectar')
  $root.FindAll([Windows.Automation.TreeScope]::Descendants,$cond)|Where-Object {$_.Current.IsEnabled -and !$_.Current.IsOffscreen}|Select-Object -First 1
 }
 $btn.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
 $video=Wait-Until {Get-Process gliff-windows -ErrorAction SilentlyContinue|Where-Object MainWindowHandle -ne ([IntPtr]::Zero)|Select-Object -First 1} 30
 $script:statsPath=(Wait-Until {Get-ChildItem $Directory -Filter 'po-link-video-*.json'|Where-Object {$_.FullName -notin $before}|Select-Object -First 1}).FullName
 $null=Wait-Until {$s=Stats;if($s.sessions[0].stream){$s}} 30
 'ready'|Set-Content (Join-Path $Directory 'Renderer.ready')
 $null=Wait-Until {Test-Path (Join-Path $Directory 'Target.ready')} 40
 RemoteClick
 $null=Wait-Until {$s=Stats;if($s.input.grab){$s}}
 Trace 'remote A held'
 Key 65
 try {
  $null=Wait-Until {$s=Stats;if($s.sessions[0].keys_down -gt 0){$s}}
  Snap 'held'
  Trace 'click local and send B'
  LocalClick
  if((ForegroundOwner) -ne $PID){throw 'Local witness not foreground'}
  Tap 66
  [Windows.Forms.Application]::DoEvents()
  Start-Sleep -Milliseconds 100
  Snap 'local-immediate'
  $null=Wait-Until {$s=Stats;if(!$s.input.grab -and !$s.sessions[0].keys_down){$s}}
  Snap 'local-settled'
 }finally{Key 65 $true}
 Trace 'local after focus loss'
 Tap 67;[Windows.Forms.Application]::DoEvents()
 Snap 'local-text'
 RemoteClick; $null=Wait-Until {$s=Stats;if($s.input.grab){$s}}; Tap 68
 Trace 'minimize renderer'
 [void][FocusCheck]::ShowWindow($video.MainWindowHandle,6)
 LocalClick
 if((ForegroundOwner) -ne $PID -or ![FocusCheck]::IsIconic($video.MainWindowHandle)){throw 'Minimize/focus not achieved'}
 Tap 69;Tap 70;[Windows.Forms.Application]::DoEvents()
 $null=Wait-Until {$s=Stats;if(!$s.input.grab -and !$s.sessions[0].keys_down){$s}}
 Snap 'minimized'
 [void][FocusCheck]::ShowWindow($video.MainWindowHandle,9)
 RemoteClick; $null=Wait-Until {$s=Stats;if($s.input.grab){$s}}; Tap 71
 Start-Sleep -Milliseconds 500
 Snap 'restored'
 if($edit.Text -ne 'bcef'){throw 'Local keys missing'}
 [void]$video.CloseMainWindow()
 if(!$video.WaitForExit(15000)){throw 'Renderer did not close'}
 'PASS local witness and minimize'|Set-Content (Join-Path $Directory 'LiveUI.done')
}catch{$_|Out-File (Join-Path $Directory 'LiveUI.error');exit 1}
finally{
 if($video -and !$video.HasExited){[void]$video.CloseMainWindow();[void]$video.WaitForExit(15000)}
 if($form){$form.Close();$form.Dispose()}
}
