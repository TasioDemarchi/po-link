[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Directory,
    [Parameter(Mandatory)] [string] $DotnetRoot,
    [Parameter(Mandatory)] [string] $Renderer,
    [Parameter(Mandatory)] [string] $Bridge,
    [Parameter(Mandatory)] [string] $ClientDll,
    [ValidateSet(30,60)] [int] $FpsMode=60,
    [switch] $GameCheck,
    [string] $GameProcess = 'enshrouded',
    [switch] $CaptureOverlay,
    [switch] $ReviewChecks
)

# Run only on the idle native desktop, with an isolated authorized link.
# The Linux controller opens the synthetic GTK target with --focus-test and
# creates target.ready after placing that target on the headless output.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Windows.Forms,System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class FocusT12 {
 [StructLayout(LayoutKind.Sequential)] public struct Point { public int X,Y; }
 [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left,Top,Right,Bottom; }
 [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
 [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h,out Rect r);
 [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h,ref Point p);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string cls,string title);
 [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr hwnd,uint msg,UIntPtr w,IntPtr l,uint flags,uint timeout,out UIntPtr result);
 [DllImport("user32.dll")] public static extern int GetMenuItemCount(IntPtr menu);
 [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetMenuString(IntPtr menu,uint item,System.Text.StringBuilder text,int max,uint flags);
 [DllImport("user32.dll")] public static extern IntPtr GetSubMenu(IntPtr menu,int pos);
 [DllImport("user32.dll")] public static extern uint GetMenuState(IntPtr menu,uint item,uint flags);
 [DllImport("user32.dll")] public static extern bool GetMenuItemRect(IntPtr hwnd,IntPtr menu,uint item,out Rect rect);
 [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point p);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint p);
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")] public static extern void mouse_event(uint flags,uint dx,uint dy,uint data,UIntPtr extra);
 [DllImport("user32.dll")] public static extern void keybd_event(byte vk,byte scan,uint flags,UIntPtr extra);
 [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint value,uint type);
}
'@
[void][FocusT12]::SetProcessDpiAwarenessContext([IntPtr](-4))
$env:DOTNET_ROOT = $DotnetRoot
$env:PO_LINK_VIDEO_CLIENT = $Renderer
$env:PO_LINK_VIDEO_BRIDGE = $Bridge
$env:PO_LINK_VIDEO_STATS_DIR = $Directory
if (Get-Process gliff-windows -ErrorAction SilentlyContinue) { throw 'Existing renderer' }
function Trace($phase) { Add-Content (Join-Path $Directory 'focus-trace.txt') $phase }
function Wait-Until($test, [int]$seconds = 25) {
    $deadline = [DateTime]::UtcNow.AddSeconds($seconds)
    do {
        [Windows.Forms.Application]::DoEvents()
        $result = & $test
        if ($result) { return $result }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'Validation phase timed out'
}
function Stats {
    if ($script:statsPath -and (Test-Path $script:statsPath)) {
        try { Get-Content $script:statsPath -Raw | ConvertFrom-Json } catch { }
    }
}
function Save($name, $value) {
    $value | ConvertTo-Json -Depth 20 -Compress | Set-Content -Encoding UTF8 (Join-Path $Directory "$name.json")
}
function Owner($h) {
    [uint32]$processId=0
    [void][FocusT12]::GetWindowThreadProcessId($h,[ref]$processId)
    $processId
}
function Foreground { Owner ([FocusT12]::GetForegroundWindow()) }
function Key([byte]$vk,[bool]$up=$false) {
    [FocusT12]::keybd_event($vk,[byte][FocusT12]::MapVirtualKey($vk,0),$(if($up){2}else{0}),[UIntPtr]::Zero)
    Start-Sleep -Milliseconds 70
}
function Tap([byte]$vk) { Key $vk; Key $vk $true }
function Alt-Tab {
    Key 18
    try { Tap 9 } finally { Key 18 $true }
}
function Point($x,$y) {
    $origin=[FocusT12+Point]::new()
    if (![FocusT12]::ClientToScreen($video.MainWindowHandle,[ref]$origin)) { throw 'Renderer origin unavailable' }
    $origin.X += $x; $origin.Y += $y
    if ((Owner ([FocusT12]::WindowFromPoint($origin))) -ne $video.Id) { throw 'Pointer target is not renderer' }
    [void][FocusT12]::SetCursorPos($origin.X,$origin.Y)
    Start-Sleep -Milliseconds 100
}
function Click {
    [FocusT12]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
    Start-Sleep -Milliseconds 60
    [FocusT12]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
}
function Open-TabMenu {
    Point 60 ([int]($top/2))
    [FocusT12]::mouse_event(8,0,0,0,[UIntPtr]::Zero)
    Start-Sleep -Milliseconds 60
    [FocusT12]::mouse_event(16,0,0,0,[UIntPtr]::Zero)
    Wait-Until { $h=[FocusT12]::FindWindow('#32768',$null); if($h -ne [IntPtr]::Zero -and (Owner $h) -eq $video.Id){$h} }
}
function Native-Menu($popup) {
    # MN_GETHMENU obtains the handle of an already visible standard Win32 popup.
    $result=[UIntPtr]::Zero
    if ([FocusT12]::SendMessageTimeout($popup,0x1e1,[UIntPtr]::Zero,[IntPtr]::Zero,2,1000,[ref]$result) -eq [IntPtr]::Zero -or $result -eq [UIntPtr]::Zero) { throw 'Native popup menu handle unavailable' }
    [IntPtr]([long]$result.ToUInt64())
}
function Menu-Position([IntPtr]$menu,[string]$name) {
    for($i=0;$i -lt [FocusT12]::GetMenuItemCount($menu);$i++) {
        $text=New-Object System.Text.StringBuilder 512
        [void][FocusT12]::GetMenuString($menu,[uint32]$i,$text,$text.Capacity,0x400)
        if ($text.ToString() -eq $name) { return $i }
    }
    throw "Menu item unavailable: $name"
}
function Lock-Policy {
    $path='Software\Microsoft\Windows\CurrentVersion\Policies\System'
    $key=[Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($path)
    try {
        if ($key -and $key.GetValueNames() -contains 'DisableLockWorkstation') {
            return @{ exists=$true; kind=$key.GetValueKind('DisableLockWorkstation').ToString(); value=$key.GetValue('DisableLockWorkstation') }
        }
        return @{ exists=$false }
    } finally { if ($key) { $key.Dispose() } }
}
function Verify-LockPolicy($phase) {
    if (!$ReviewChecks) { return }
    $policy=Lock-Policy
    if (($policy | ConvertTo-Json -Compress) -ne $initialPolicy) { throw "Windows lock policy changed: $phase" }
    Save "lock-$phase" $policy
}
$initialPolicy=Lock-Policy | ConvertTo-Json -Compress
Verify-LockPolicy 'before'
$app=Start-Process (Join-Path $DotnetRoot 'dotnet.exe') -ArgumentList ('"'+$ClientDll+'"') -PassThru
try {
    $before=@(Get-ChildItem $env:TEMP -Directory -Filter 'po-link-video-*' | ForEach-Object FullName)
    $button=Wait-Until {
        $app.Refresh()
        if ($app.MainWindowHandle -eq [IntPtr]::Zero) { return }
        $root=[Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
        $condition=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty),"Escritorio $FpsMode FPS"
        $item=$root.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)
        if ($item -and $item.Current.IsEnabled) { $item }
    }
    $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $video=Wait-Until { Get-Process gliff-windows -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } | Select-Object -First 1 }
    $candidate=Wait-Until { Get-ChildItem $env:TEMP -Directory -Filter 'po-link-video-*' | Where-Object { $_.FullName -notin $before } | Select-Object -First 1 }
    $script:statsPath=Join-Path $Directory ($candidate.Name + ".json")
    $state=Wait-Until { $s=Stats; if($s.input.geometry -and $s.sessions[0].stream.rtt_ms -ne $null){$s} }
    Save 'initial' $state
    $null=Wait-Until { Test-Path (Join-Path $Directory 'target.ready') } 90
    # A synthetic local text box is the witness for keyboard delivery after Alt+Tab.
    $local=[Windows.Forms.Form]::new()
    $local.Text='po-link T12 local focus target'; $local.TopMost=$true; $local.Size=[Drawing.Size]::new(360,160)
    $local.StartPosition='Manual'; $area=[Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    $local.Location=[Drawing.Point]::new(($area.Right-390),($area.Top+50))
    $edit=[Windows.Forms.TextBox]::new(); $edit.Dock='Fill'; $edit.Multiline=$true
    $local.Controls.Add($edit); $local.Show(); $local.Activate(); $edit.Focus() | Out-Null
    [Windows.Forms.Application]::DoEvents()
    Trace 'witness focus'
    $witnessPoint=[FocusT12+Point]::new(); $witnessPoint.X=$local.Left+60; $witnessPoint.Y=$local.Top+70
    $null=Wait-Until { (Owner ([FocusT12]::WindowFromPoint($witnessPoint))) -eq $PID } 15
    [void][FocusT12]::SetCursorPos($witnessPoint.X,$witnessPoint.Y); Click
    $null=Wait-Until { (Foreground) -eq $PID }
    $local.TopMost=$false
    [void][FocusT12]::SetForegroundWindow($video.MainWindowHandle)
    $null=Wait-Until { (Foreground) -eq $video.Id }
    $rect=[FocusT12+Rect]::new(); [void][FocusT12]::GetClientRect($video.MainWindowHandle,[ref]$rect)
    $top=$rect.Bottom-$state.window.client[1]
    $x=[int]($state.window.client[0]/2); $y=$top+[int]($state.window.client[1]/2)
    Trace 'renderer focus'
    Point $x $y; Click
    $null=Wait-Until { (Foreground) -eq $video.Id }
    Trace 'holding inputs'
    Key 65
    [FocusT12]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
    try {
        $held=Wait-Until { $s=Stats; if($s.sessions[0].keys_down -gt 0 -and $s.sessions[0].buttons_down -gt 0){$s} }
        Save 'held' $held
        Verify-LockPolicy 'held'
        Trace 'Alt+Tab to witness'
        Alt-Tab
        $null=Wait-Until { (Foreground) -eq $PID }
        $lost=Wait-Until { $s=Stats; if(!$s.input.grab -and !$s.sessions[0].keys_down -and !$s.sessions[0].buttons_down){$s} }
        Save 'lost' $lost
        Verify-LockPolicy 'lost'
    } finally {
        Key 65 $true
        [FocusT12]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
    }
    Trace 'local input'
    Tap 66
    $null=Wait-Until { $edit.Text -match 'b' }
    Point ($x+80) ($y+40)
    [FocusT12]::mouse_event(0x800,0,0,120,[UIntPtr]::Zero)
    Start-Sleep -Seconds 2
    $localState=Stats
    if ($localState.input.grab -or $localState.sessions[0].keys_down -or $localState.sessions[0].buttons_down) { throw 'Remote inputs retained without focus' }
    if (($localState.input.wheel_steps_sent | ConvertTo-Json -Compress) -ne ($lost.input.wheel_steps_sent | ConvertTo-Json -Compress)) { throw 'Wheel leaked to unfocused renderer' }
    Save 'local' @{ text=$edit.Text; stats=$localState }
    Trace 'Alt+Tab to renderer'
    Alt-Tab
    $null=Wait-Until { (Foreground) -eq $video.Id }
    Point $x $y; Click; Tap 67
    $state=Wait-Until { $s=Stats; if($s.input.grab -and !$s.sessions[0].keys_down -and !$s.sessions[0].buttons_down){$s} }
    Save 'returned' $state
    Verify-LockPolicy 'returned'
    # The native strip uses right pad 6, gap 6, and two 28px buttons at 96 DPI.
    $px={param($n) [int][math]::Floor(($n*$state.window.dpi+48)/96)}
    $buttonWidth = & $px 28; $pad = & $px 6; $gap = & $px 6
    $statsX=$rect.Right-$pad-$buttonWidth-$gap-[int]($buttonWidth/2)
    foreach ($mode in @('basic','detailed','hidden')) {
        Trace "overlay $mode"
        Point $statsX ([int]($top/2)); Click
        $s=Wait-Until { $sample=Stats; if($sample.overlay -eq $mode){$sample} }
        if ($mode -ne 'hidden' -and ($s.sessions[0].stream.presented_fps -eq $null -or $s.sessions[0].stream.rtt_ms -eq $null)) { throw 'Overlay lacks measured data' }
        Save "overlay-$mode" $s
        if ($CaptureOverlay) {
            Start-Sleep -Milliseconds 250
            $origin=[FocusT12+Point]::new()
            [void][FocusT12]::ClientToScreen($video.MainWindowHandle,[ref]$origin)
            $width=[int][math]::Min(900,$s.window.client[0]); $height=[int][math]::Min(110,$s.window.client[1])
            $origin.X += $s.window.client[0]-$width
            $origin.Y += $top+$s.window.client[1]-$height
            $end=[FocusT12+Point]::new(); $end.X=$origin.X+$width-1; $end.Y=$origin.Y+$height-1
            if ((Foreground) -eq $video.Id -and (Owner ([FocusT12]::WindowFromPoint($origin))) -eq $video.Id -and (Owner ([FocusT12]::WindowFromPoint($end))) -eq $video.Id) {
                $bitmap=[Drawing.Bitmap]::new($width,$height); $graphics=[Drawing.Graphics]::FromImage($bitmap)
                try { $graphics.CopyFromScreen($origin.X,$origin.Y,0,0,$bitmap.Size); $bitmap.Save((Join-Path $Directory "overlay-$mode.png"),[Drawing.Imaging.ImageFormat]::Png) }
                finally { $graphics.Dispose(); $bitmap.Dispose() }
            }
        }
    }
    if ($GameCheck) {
        $local.Dispose(); $local=$null
        [void][FocusT12]::SetForegroundWindow($video.MainWindowHandle)
        $null=Wait-Until { (Foreground) -eq $video.Id }
        Point $x $y; Click
        $gameBefore=Wait-Until { $s=Stats; if($s.input.grab){$s} }
        Save 'game-before' $gameBefore
        New-Item -ItemType File -Path (Join-Path $Directory 'game.ready') | Out-Null
        $gamePid=Wait-Until {
            $owner=Foreground
            if ($owner -ne 0) {
                $process=Get-Process -Id $owner -ErrorAction SilentlyContinue
                if ($process.ProcessName -eq $GameProcess) { $owner }
            }
        } 120
        $away=Wait-Until { $s=Stats; if(!$s.input.grab -and !$s.sessions[0].keys_down -and !$s.sessions[0].buttons_down){$s} } 20
        Save 'game-away' @{ process=(Get-Process -Id $gamePid).ProcessName; stats=$away }
        Start-Sleep -Seconds 5
        $during=Stats
        if ((Foreground) -ne $gamePid -or $during.input.grab -or $during.sessions[0].keys_down -or $during.sessions[0].buttons_down) { throw 'Game focus or remote release did not persist' }
        if (($during.input.wheel_steps_sent | ConvertTo-Json -Compress) -ne ($away.input.wheel_steps_sent | ConvertTo-Json -Compress) -or ($during.input.button_presses_sent | ConvertTo-Json -Compress) -ne ($away.input.button_presses_sent | ConvertTo-Json -Compress)) { throw 'Pointer input leaked from game' }
        Save 'game-during' $during
        New-Item -ItemType File -Path (Join-Path $Directory 'game.return.ready') | Out-Null
        $null=Wait-Until { (Foreground) -eq $video.Id } 120
        $returned=Wait-Until { $s=Stats; if($s.input.grab){$s} } 20
        Save 'game-return' $returned
    }
    if ($ReviewChecks) {
        $prior=(Stats).sessions[0].id
        $popup=Open-TabMenu
        try {
            $menu=Native-Menu $popup
            $settings=[FocusT12]::GetSubMenu($menu,(Menu-Position $menu 'Connection settings'))
            if ($settings -eq [IntPtr]::Zero) { throw 'Native settings submenu unavailable' }
            $sharp=[FocusT12]::GetMenuState($settings,[uint32](Menu-Position $settings 'Sharp colour'),0x400)
            $lock=[FocusT12]::GetMenuState($settings,[uint32](Menu-Position $settings 'Send Win+L to this machine'),0x400)
            if ($sharp -eq [uint32]::MaxValue -or $lock -eq [uint32]::MaxValue -or !($sharp -band 3) -or !($lock -band 3) -or !($sharp -band 8) -or ($lock -band 8)) { throw 'Required native menu state is incorrect' }
            Save 'locked-menu' @{ sharpFlags=$sharp; sendWinLFlags=$lock }
            Verify-LockPolicy 'menu'
            $rectMenu=[FocusT12+Rect]::new()
            if(![FocusT12]::GetMenuItemRect($popup,$menu,[uint32](Menu-Position $menu 'Reconnect'),[ref]$rectMenu)) { throw 'Reconnect item geometry unavailable' }
            [void][FocusT12]::SetCursorPos([int](($rectMenu.Left+$rectMenu.Right)/2),[int](($rectMenu.Top+$rectMenu.Bottom)/2))
            Click
        } finally {
            if ([FocusT12]::FindWindow('#32768',$null) -ne [IntPtr]::Zero) { Tap 27 }
        }
        $reconnected=Wait-Until { $sample=Stats; if($sample.sessions[0].status -eq 'streaming' -and $sample.sessions[0].id -ne $prior -and $sample.sessions[0].frames -gt 30){$sample} } 30
        Save 'reconnected' $reconnected
        Verify-LockPolicy 'reconnected'
    }
    [void]$video.CloseMainWindow()
    if (!$video.WaitForExit(10000)) { throw 'Renderer close failed' }
    $final=Stats
    Save 'final' $final
    Verify-LockPolicy 'closed'
    if ($ReviewChecks) {
        $null=Wait-Until { !(Test-Path $candidate.FullName) }
        Save 'cleanup' @{ removed=$true; finalStatsRetained=(Test-Path $script:statsPath) }
    }
    if (!$final.complete -or $final.end -ne 'bye' -or $final.input.grab -or $final.sessions[0].keys_down -or $final.sessions[0].buttons_down) { throw 'Final input state or shutdown is not clean' }
    New-Item -ItemType File -Path (Join-Path $Directory 'focus.done') | Out-Null
} catch {
    $_.Exception.Message | Set-Content (Join-Path $Directory 'focus.error')
    throw
} finally {
    if ($local) { $local.Dispose() }
    if ($video -and !$video.HasExited) { [void]$video.CloseMainWindow(); [void]$video.WaitForExit(5000) }
    if (!$app.HasExited) { [void]$app.CloseMainWindow(); [void]$app.WaitForExit(5000) }
}
