param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('Install', 'Upgrade', 'Uninstall')]
    [string] $Action,
    [string] $HomeDirectory = [Environment]::GetFolderPath('UserProfile')
)

$ErrorActionPreference = 'Stop'
$id = 'agy-powertools-mods-windows-tray'
$files = @('AgyWindowsTray.exe','plugin.json','LICENSE','README.md','manage.ps1','sidecars\tray\sidecar.json','sidecars\tray\main.mjs')
$subdirs = @('sidecars\tray','sidecars')
$homePath = [IO.Path]::GetFullPath($HomeDirectory)
if ($HomeDirectory -notmatch '^[A-Za-z]:[\\/]' -or $homePath.Length -le 3 -or $homePath.IndexOf(':', 2) -ge 0 -or
    $homePath -match '[\r\n"]' -or ([IO.DriveInfo]::new([IO.Path]::GetPathRoot($homePath))).DriveType -notin @('Fixed', 'Removable', 'Ram')) {
    throw 'Use an absolute user home directory on a local drive.'
}
$plugins = Join-Path $homePath '.gemini\config\plugins'
$destination = Join-Path $plugins $id
$state = Join-Path $homePath ('.gemini\antigravity\plugin_data\' + $id)

function Assert-OrdinaryDirectory([string] $Directory) {
    $chain = [Collections.Generic.Stack[string]]::new()
    for ($item = [IO.DirectoryInfo]::new($Directory); $null -ne $item; $item = $item.Parent) {
        $chain.Push($item.FullName)
    }
    foreach ($path in $chain) {
        $existing = Get-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
        if ($existing -and (!$existing.PSIsContainer -or ($existing.Attributes -band [IO.FileAttributes]::ReparsePoint))) {
            throw "Expected an ordinary directory at $path"
        }
    }
}

function Assert-CompanionPackage([string] $Directory, [bool] $Legacy = $false) {
    foreach ($subdir in $subdirs) {
        if ($Legacy) { continue }
        $dirPath = Join-Path $Directory $subdir
        $dirItem = Get-Item -LiteralPath $dirPath -Force -ErrorAction Stop
        if (!$dirItem.PSIsContainer -or ($dirItem.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Unexpected package directory $($dirItem.FullName)"
        }
    }
    foreach ($file in $files) {
        if ($Legacy -and $file.StartsWith('sidecars\')) { continue }
        $item = Get-Item -LiteralPath (Join-Path $Directory $file) -Force -ErrorAction Stop
        if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Unexpected package file $($item.FullName)"
        }
    }
    $manifestFile = Get-Item -LiteralPath (Join-Path $Directory 'plugin.json')
    if ($manifestFile.Length -gt 32768) { throw 'plugin.json is too large.' }
    $manifest = Get-Content -Raw -Encoding UTF8 -LiteralPath $manifestFile.FullName | ConvertFrom-Json
    if ($manifest.name -cne $id) { throw "Unexpected plugin identity in $($manifestFile.FullName)" }
    if ($Legacy -and $manifest.version -ne '1.0.0') { throw 'Missing companion Sidecar files.' }
}

function Restore-Companion {
    $restore = @{
        FilePath = Join-Path $destination 'AgyWindowsTray.exe'
        ArgumentList = @('--restore', '--home', ('"' + $homePath.TrimEnd('\') + '"'))
        Wait = $true
        PassThru = $true
        WindowStyle = 'Hidden'
    }
    $process = Start-Process @restore
    if ($process.ExitCode -ne 0) { throw 'Restoration is incomplete. The companion and its recovery journal were kept.' }
    if ((Test-Path -LiteralPath $state) -and (Get-ChildItem -LiteralPath $state -Force -Filter 'recovery-*')) {
        throw 'There is another recovery journal. Restore the windows in their original Windows session first.'
    }
}

Assert-OrdinaryDirectory $destination
Assert-OrdinaryDirectory $state
if ($Action -ne 'Uninstall') {
    if ($Action -eq 'Install' -and (Test-Path -LiteralPath $destination)) { throw 'Already installed. Use -Action Upgrade from the new package.' }
    if ($Action -eq 'Upgrade') {
        if ($PSScriptRoot -eq $destination) { throw 'Run Upgrade from a newly extracted ZIP.' }
        $legacy = !(Test-Path -LiteralPath (Join-Path $destination 'sidecars'))
        Assert-CompanionPackage $destination $legacy
    }
    Assert-OrdinaryDirectory $PSScriptRoot
    Assert-CompanionPackage $PSScriptRoot
    $configRoot = Split-Path -Parent $plugins
    [void][IO.Directory]::CreateDirectory($plugins)
    $stage = Join-Path $configRoot ('.tray-' + [Guid]::NewGuid().ToString('N').Substring(0,12))
    [void][IO.Directory]::CreateDirectory($stage)
    try {
        foreach ($file in $files) {
            $target = Join-Path $stage $file
            [void][IO.Directory]::CreateDirectory((Split-Path -Parent $target))
            Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $target
        }
        Assert-CompanionPackage $stage
        if ($Action -eq 'Install') { [IO.Directory]::Move($stage, $destination) }
        else {
            Restore-Companion
            # Replace only manifest-owned files. Keep settings and unrelated files in place.
            $changed = [Collections.Generic.Stack[string]]::new()
            $backup = $stage + '-backup'
            [void][IO.Directory]::CreateDirectory($backup)
            try {
                foreach ($file in $files) {
                    $before = Join-Path $destination $file
                    $after = Join-Path $stage $file
                    $saved = Join-Path $backup ([IO.Path]::GetFileName($file))
                    if (Test-Path -LiteralPath $before) { [IO.File]::Replace($after, $before, $saved) }
                    else {
                        [void][IO.Directory]::CreateDirectory((Split-Path -Parent $before))
                        [IO.File]::Move($after, $before)
                    }
                    $changed.Push($file)
                }
                Assert-CompanionPackage $destination
            }
            catch {
                foreach ($file in $changed) {
                    $before = Join-Path $destination $file
                    $saved = Join-Path $backup ([IO.Path]::GetFileName($file))
                    if (Test-Path -LiteralPath $saved) { [IO.File]::Replace($saved, $before, ($saved + '.failed')) }
                    else { [IO.File]::Move($before, (Join-Path $stage $file)) }
                }
                throw
            }
            foreach ($file in $changed) {
                $saved = Join-Path $backup ([IO.Path]::GetFileName($file))
                if (Test-Path -LiteralPath $saved) { Remove-Item -LiteralPath $saved }
            }
            [IO.Directory]::Delete($backup)
        }
    }
    finally {
        if (Test-Path -LiteralPath $stage) {
            foreach ($file in $files) {
                $path = Join-Path $stage $file
                if (Test-Path -LiteralPath $path -PathType Leaf) { Remove-Item -LiteralPath $path }
            }
            foreach ($subdir in $subdirs) {
                $dirPath = Join-Path $stage $subdir
                if ((Test-Path -LiteralPath $dirPath) -and !(Get-ChildItem -LiteralPath $dirPath -Force)) { Remove-Item -LiteralPath $dirPath }
            }
            if (!(Get-ChildItem -LiteralPath $stage -Force)) { Remove-Item -LiteralPath $stage }
        }
    }
    Write-Output "$Action complete. Restart Antigravity to load $destination"
    return
}

Assert-CompanionPackage $destination
Restore-Companion
$ownedSettings = @()
if (Test-Path -LiteralPath $state) {
    $ownedSettings = @(Get-ChildItem -LiteralPath $state -Force | Where-Object { $_.Name -cmatch '^settings\.json(?:\.(?:[a-f0-9]{32}\.)?tmp)?$' })
    foreach ($item in $ownedSettings) {
        if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Unexpected state file $($item.FullName)" }
    }
}
foreach ($file in $files) { Remove-Item -LiteralPath (Join-Path $destination $file) }
foreach ($subdir in $subdirs) {
    $dirPath = Join-Path $destination $subdir
    if ((Test-Path -LiteralPath $dirPath) -and !(Get-ChildItem -LiteralPath $dirPath -Force)) { Remove-Item -LiteralPath $dirPath }
}
if (!(Get-ChildItem -LiteralPath $destination -Force)) { Remove-Item -LiteralPath $destination }
if (Test-Path -LiteralPath $state) {
    foreach ($item in $ownedSettings) { Remove-Item -LiteralPath $item.FullName }
    if (!(Get-ChildItem -LiteralPath $state -Force)) { Remove-Item -LiteralPath $state }
}
Write-Output "Uninstalled $destination"
