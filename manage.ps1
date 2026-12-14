param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('Install', 'Uninstall')]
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

function Assert-CompanionPackage([string] $Directory) {
    foreach ($subdir in $subdirs) {
        $dirPath = Join-Path $Directory $subdir
        $dirItem = Get-Item -LiteralPath $dirPath -Force -ErrorAction Stop
        if (!$dirItem.PSIsContainer -or ($dirItem.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Unexpected package directory $($dirItem.FullName)"
        }
    }
    foreach ($file in $files) {
        $item = Get-Item -LiteralPath (Join-Path $Directory $file) -Force -ErrorAction Stop
        if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Unexpected package file $($item.FullName)"
        }
    }
    $manifestFile = Get-Item -LiteralPath (Join-Path $Directory 'plugin.json')
    if ($manifestFile.Length -gt 32768) { throw 'plugin.json is too large.' }
    $manifest = Get-Content -Raw -Encoding UTF8 -LiteralPath $manifestFile.FullName | ConvertFrom-Json
    if ($manifest.name -cne $id) { throw "Unexpected plugin identity in $($manifestFile.FullName)" }
}

Assert-OrdinaryDirectory $destination
Assert-OrdinaryDirectory $state
if ($Action -eq 'Install') {
    if (Test-Path -LiteralPath $destination) { throw 'The companion folder already exists. Restore and uninstall that copy before installing a new one.' }
    Assert-OrdinaryDirectory $PSScriptRoot
    Assert-CompanionPackage $PSScriptRoot
    $configRoot = Split-Path -Parent $plugins
    [void][IO.Directory]::CreateDirectory($plugins)
    $stage = Join-Path $configRoot ('.' + $id + '-' + [Guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($stage)
    try {
        foreach ($file in $files) {
            $target = Join-Path $stage $file
            [void][IO.Directory]::CreateDirectory((Split-Path -Parent $target))
            Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $target
        }
        [IO.Directory]::Move($stage, $destination)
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
    Write-Output "Installed $destination"
    return
}

Assert-CompanionPackage $destination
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
foreach ($file in $files) { Remove-Item -LiteralPath (Join-Path $destination $file) }
foreach ($subdir in $subdirs) {
    $dirPath = Join-Path $destination $subdir
    if ((Test-Path -LiteralPath $dirPath) -and !(Get-ChildItem -LiteralPath $dirPath -Force)) { Remove-Item -LiteralPath $dirPath }
}
if (!(Get-ChildItem -LiteralPath $destination -Force)) { Remove-Item -LiteralPath $destination }
if (Test-Path -LiteralPath $state) {
    foreach ($stateFile in @('settings.json', 'settings.json.tmp')) {
        $stateFilePath = Join-Path $state $stateFile
        $item = Get-Item -LiteralPath $stateFilePath -Force -ErrorAction SilentlyContinue
        if ($item) {
            if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                throw "Unexpected state file $($item.FullName)"
            }
            Remove-Item -LiteralPath $stateFilePath
        }
    }
    if (!(Get-ChildItem -LiteralPath $state -Force)) { Remove-Item -LiteralPath $state }
}
Write-Output "Uninstalled $destination"
