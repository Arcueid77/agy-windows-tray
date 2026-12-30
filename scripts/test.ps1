param([string] $PackagePath, [switch] $Headless, [string] $PreviewDirectory, [string] $PreviewCulture)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).ProviderPath
$manifest = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $root 'plugin.json') | ConvertFrom-Json
if (!$PackagePath) {
    $PackagePath = Join-Path $root ('dist\' + $manifest.name + '-v' + $manifest.version + '-windows-x64.zip')
}
$zip = (Resolve-Path -LiteralPath $PackagePath).ProviderPath
$stage = Join-Path ([IO.Path]::GetTempPath()) ('tray-' + [Guid]::NewGuid().ToString('N').Substring(0,12))
$fixturePath = Join-Path $stage 'fixture\Antigravity.exe'
[void][IO.Directory]::CreateDirectory((Split-Path -Parent $fixturePath))
$framework = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$arguments = @('/nologo','/noconfig','/langversion:5','/target:winexe','/platform:x64','/warnaserror+')
$arguments += ('/reference:' + (Join-Path $framework 'System.Windows.Forms.dll')), ('/reference:' + (Join-Path $framework 'System.dll'))
$arguments += ('/out:' + $fixturePath), (Join-Path $root 'tests\Fixture.cs')
& (Join-Path $framework 'csc.exe') @arguments
if ($LASTEXITCODE -ne 0) { throw 'Could not compile the fixture.' }
Expand-Archive -LiteralPath $zip -DestinationPath $stage
$package = Join-Path $stage $manifest.name
$probe = Join-Path $stage 'DelayedHide.exe'
$references = foreach ($name in @('System','System.Core','System.Drawing','System.Windows.Forms','System.Runtime.Serialization','System.Xml')) {
    '/reference:' + (Join-Path $framework ($name + '.dll'))
}
$sources = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' -File | ForEach-Object { $_.FullName })
$opts = @('/nologo','/noconfig','/langversion:5','/codepage:65001','/target:exe','/platform:x64','/warnaserror+','/main:AgyWindowsTray.DelayedHide')
$opts += ('/out:' + $probe), (Join-Path $root 'tests\DelayedHide.cs'), (Join-Path $root 'tests\PanelTests.cs')
& (Join-Path $framework 'csc.exe') @opts @references @sources
if ($LASTEXITCODE) { throw 'Regression test compilation failed.' }
if ($PreviewDirectory) { & $probe $PreviewDirectory $PreviewCulture }
else { & $probe }
if ($LASTEXITCODE) { throw 'Recovery, panel or preference tests failed.' }
$env:TRAY_TEST_ROOT = $package
& node --test (Join-Path $root 'tests\sidecar.test.mjs')
if ($LASTEXITCODE) { throw 'Sidecar tests failed.' }
if ($Headless) { Write-Output 'Desktop smoke tests skipped in headless mode.'; return }
& python (Join-Path $root 'tests\smoke.py') $package $fixturePath $stage
if ($LASTEXITCODE -ne 0) { throw "Packaged runtime smoke test failed. Fixture files $stage" }
