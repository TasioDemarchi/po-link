[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Install','Uninstall','EnrollHost')][string]$Action,
    [string]$Renderer,
    [string]$GliffSource,
    [string]$DotnetRoot,
    [string]$RepoRoot
)
$ErrorActionPreference = 'Stop'
$app = Join-Path $env:LOCALAPPDATA 'po-link\app'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'po-link.lnk'
$marker = Join-Path $app 'installed-by-po-link'

if ($Action -eq 'EnrollHost') {
    # Read enrollment only from a verified administrative channel's stdin.
    # Do not put the enrollment token in command-line arguments or logs.
    try { $data = [Console]::In.ReadToEnd() | ConvertFrom-Json }
    catch { throw 'Invalid enrollment response.' }
    if ($data.version -ne 1 -or $data.type -ne 'pair_enrolled' -or
        $data.fingerprint -cnotmatch '^[0-9A-Fa-f]{64}$' -or
        $data.enrollment_token -cnotmatch '^[0-9A-Fa-f]{64}$') { throw 'Invalid enrollment response.' }
    $directory = Split-Path $app -Parent
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
    if (Test-Path (Join-Path $directory 'link.v1')) { throw 'Revoke the existing link before enrolling.' }
    $lock = [IO.File]::Open((Join-Path $directory 'link.v1.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
    try {
        if (Test-Path (Join-Path $directory 'link.v1')) { throw 'Revoke the existing link before enrolling.' }
        Add-Type -AssemblyName System.Security
        $plain = [Text.Encoding]::UTF8.GetBytes((@{ HostFingerprint=$data.fingerprint; EnrollmentToken=$data.enrollment_token } | ConvertTo-Json -Compress))
        try { $cipher = [Security.Cryptography.ProtectedData]::Protect($plain, $null, [Security.Cryptography.DataProtectionScope]::CurrentUser) }
        finally { [Array]::Clear($plain,0,$plain.Length) }
        $target = Join-Path $directory 'enrollment.v1'
        $temporary = $target + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
        try {
            [IO.File]::WriteAllBytes($temporary,$cipher)
            if (Test-Path $target) { [IO.File]::Replace($temporary,$target,$null) }
            else { [IO.File]::Move($temporary,$target) }
        } finally { if (Test-Path $temporary) { Remove-Item -LiteralPath $temporary } }
        Write-Output 'Secure installation enrollment stored for this Windows user.'
    } finally { $lock.Dispose() }
    return
}

if ($Action -eq 'Uninstall') {
    if (!(Test-Path -LiteralPath $marker -PathType Leaf)) { throw 'No managed installation found.' }
    $running = Get-Process -Name 'PoLink.Windows','PoLink.VideoBridge','gliff-windows' -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -and $_.Path.StartsWith($app+'\', [StringComparison]::OrdinalIgnoreCase) }
    if ($running) { throw 'Close po-link and its video session before uninstalling.' }
    if (Test-Path -LiteralPath $shortcut) {
        $link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
        if ($link.TargetPath -ne (Join-Path $app 'launch.cmd')) { throw 'Start menu shortcut was modified.' }
        Remove-Item -LiteralPath $shortcut
    }
    $runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    $launch = Join-Path $app 'launch.cmd'
    $startup = '"' + $env:ComSpec + '" /d /c ""' + $launch + '" --background"'
    $registered = (Get-ItemProperty -LiteralPath $runKey -Name 'po-link' -ErrorAction SilentlyContinue).'po-link'
    if ($registered -eq $startup) { Remove-ItemProperty -LiteralPath $runKey -Name 'po-link' }
    Remove-Item -LiteralPath $app -Recurse
    Write-Output 'Removed application and shortcut. Existing preferences and DPAPI link retained.'
    return
}

if (!$Renderer -or !$GliffSource -or !$DotnetRoot) { throw 'Specify Renderer, GliffSource and DotnetRoot.' }
if ((Test-Path -LiteralPath $app) -or (Test-Path -LiteralPath $shortcut)) { throw 'Installation exists; uninstall first.' }
$Renderer = (Resolve-Path -LiteralPath $Renderer).Path
$GliffSource = (Resolve-Path -LiteralPath $GliffSource).Path
$DotnetRoot = (Resolve-Path -LiteralPath $DotnetRoot).Path
if (!$RepoRoot) { $RepoRoot = Split-Path $PSScriptRoot -Parent }
$RepoRoot = (Resolve-Path -LiteralPath $RepoRoot).Path
$dotnet = Join-Path $DotnetRoot 'dotnet.exe'
$env:DOTNET_ROOT = $DotnetRoot
if ((& $dotnet --version) -ne '10.0.405') { throw 'Expected .NET SDK 10.0.405.' }
if (!(Test-Path -LiteralPath (Join-Path $GliffSource 'LICENSE') -PathType Leaf) -or
    !(Test-Path -LiteralPath (Join-Path $GliffSource 'NOTICE') -PathType Leaf)) { throw 'Gliff license and notices required.' }
$parent = Split-Path $app -Parent
New-Item -ItemType Directory -Path $parent -Force | Out-Null
$stage = Join-Path $parent ('install-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
$installed = $false
$linked = $false
try {
    foreach ($project in @('PoLink.Windows','PoLink.VideoBridge')) {
        $csproj = Join-Path $RepoRoot "apps\windows-client\$project\$project.csproj"
        & $dotnet publish $csproj -c Release --no-self-contained -o (Join-Path $stage $project)
        if ($LASTEXITCODE -ne 0) { throw "Publish failed: $project" }
    }
    Copy-Item -LiteralPath $Renderer -Destination (Join-Path $stage 'gliff-windows.exe')
    Copy-Item -LiteralPath (Join-Path $GliffSource 'LICENSE') -Destination (Join-Path $stage 'GLIFF-LICENSE')
    Copy-Item -LiteralPath (Join-Path $GliffSource 'NOTICE') -Destination (Join-Path $stage 'GLIFF-NOTICE')
    Copy-Item -LiteralPath (Join-Path $RepoRoot 'apps\video-engine\inventory\gliff-windows-msvc.txt') -Destination $stage
    # Retain available notices from the locally built dependency versions.
    $noticeRoot = Join-Path $stage 'notices'
    New-Item -ItemType Directory -Path $noticeRoot | Out-Null
    $cargoHome = if ($env:CARGO_HOME) { $env:CARGO_HOME } else { Join-Path $env:USERPROFILE '.cargo' }
    foreach ($line in Get-Content (Join-Path $stage 'gliff-windows-msvc.txt')) {
        if ($line -match '^([a-zA-Z0-9_-]+) v([^ ]+) ') {
            $package = $Matches[1] + '-' + $Matches[2]
            foreach ($crate in Get-ChildItem (Join-Path $cargoHome "registry\src\*\$package") -Directory -ErrorAction SilentlyContinue) {
                $files = Get-ChildItem -LiteralPath $crate.FullName -File
                $files += Get-ChildItem -LiteralPath $crate.FullName -Directory | ForEach-Object { Get-ChildItem -LiteralPath $_.FullName -File }
                foreach ($notice in $files | Where-Object Name -match '^(LICENSE|NOTICE|COPYING|COPYRIGHT)') {
                    $target = Join-Path (Join-Path $noticeRoot $package) $notice.FullName.Substring($crate.FullName.Length+1)
                    New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force | Out-Null
                    Copy-Item -LiteralPath $notice.FullName -Destination $target
                }
            }
        }
    }
    $revision = & git -C $RepoRoot rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw 'Cannot identify source revision.' }
    Set-Content -LiteralPath (Join-Path $stage 'installed-by-po-link') -Value $revision -Encoding ASCII
    @"
@echo off
setlocal
set "DOTNET_ROOT=$DotnetRoot"
set "PO_LINK_VIDEO_CLIENT=%~dp0gliff-windows.exe"
set "PO_LINK_VIDEO_BRIDGE=%~dp0PoLink.VideoBridge\PoLink.VideoBridge.exe"
start "" "%~dp0PoLink.Windows\PoLink.Windows.exe" %*
"@ | Set-Content -LiteralPath (Join-Path $stage 'launch.cmd') -Encoding Default
    Get-ChildItem -LiteralPath $stage -Recurse -File | Get-FileHash -Algorithm SHA256 |
        ForEach-Object { '{0}  {1}' -f $_.Hash, $_.Path.Substring($stage.Length+1) } |
        Set-Content -LiteralPath (Join-Path $stage 'SHA256SUMS') -Encoding ASCII
    Move-Item -LiteralPath $stage -Destination $app
    $installed = $true
    $link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
    $link.TargetPath = Join-Path $app 'launch.cmd'
    $link.WorkingDirectory = $app
    $link.IconLocation = (Join-Path $app 'PoLink.Windows\PoLink.Windows.exe') + ',0'
    $link.WindowStyle = 7
    $link.Save()
    $linked = $true
    Write-Output "Installed: $shortcut"
} catch {
    if ($linked) { Remove-Item -LiteralPath $shortcut }
    if ($installed) { Remove-Item -LiteralPath $app -Recurse }
    throw
} finally {
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse }
}
