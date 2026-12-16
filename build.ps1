[CmdletBinding()]
param(
    [switch]$SelfTest,
    [switch]$CleanDist,
    [string]$OutputDirectory,
    [string]$SelfTestOutput,
    [switch]$OrientationDiagnostic
)
$ErrorActionPreference = 'Stop'
$Project = Split-Path -Parent $MyInvocation.MyCommand.Path
$Source = Join-Path $Project 'src'
$Dist = if ($OutputDirectory) { [IO.Path]::GetFullPath($OutputDirectory) } else { Join-Path $Project 'dist' }
$PackageRoot = Join-Path $Project 'packages'
$Compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$Version = '1.0.2592.51'
$PackageDir = Join-Path $PackageRoot 'webview2-1.0.2592.51'
$PackageArchive = Join-Path $PackageDir 'package.zip'
$Nupkg = Join-Path $PackageDir 'package.nupkg'
$BuildScript = $MyInvocation.MyCommand.Path
$PackageUrl = 'https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/1.0.2592.51/microsoft.web.webview2.1.0.2592.51.nupkg'
$ExpectedPackageSha256 = '805C79E05184FAB18C9FE7B8BA820C598399B97ADC1FBF5B0EA490EFAD91D5B8'

if (-not (Test-Path -LiteralPath $Compiler)) { throw "Framework64 C# compiler not found: $Compiler" }
New-Item -ItemType Directory -Force -Path $Source, $Dist, $PackageRoot | Out-Null
if (-not (Test-Path -LiteralPath $PackageArchive) -and -not (Test-Path -LiteralPath $Nupkg)) {
    $TempPackage = Join-Path $PackageRoot ('webview2-download-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $TempPackage | Out-Null
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -UseBasicParsing -Uri $PackageUrl -OutFile (Join-Path $TempPackage 'package.nupkg')
        if (-not (Test-Path -LiteralPath $PackageDir)) { New-Item -ItemType Directory -Path $PackageDir | Out-Null }
        Copy-Item -LiteralPath (Join-Path $TempPackage 'package.nupkg') -Destination $Nupkg
    }
    finally { Remove-Item -LiteralPath $TempPackage -Recurse -Force -ErrorAction SilentlyContinue }
}
$HashSource = if (Test-Path -LiteralPath $PackageArchive) { $PackageArchive } elseif (Test-Path -LiteralPath $Nupkg) { $Nupkg } else { throw 'WebView2 package archive is missing after dependency resolution.' }
$ActualPackageSha256 = (Get-FileHash -LiteralPath $HashSource -Algorithm SHA256).Hash
if ($ActualPackageSha256 -ne $ExpectedPackageSha256) { throw "WebView2 package SHA-256 mismatch: expected $ExpectedPackageSha256; got $ActualPackageSha256" }
$Core = Join-Path $Dist 'Microsoft.Web.WebView2.Core.dll'
$Forms = Join-Path $Dist 'Microsoft.Web.WebView2.WinForms.dll'
$Loader = Join-Path $Dist 'WebView2Loader.dll'
foreach ($Required in @((Join-Path $Source 'site-adapter.js'), (Join-Path $Source 'app.config'))) { if (-not (Test-Path -LiteralPath $Required)) { throw "Missing build dependency: $Required" } }
if (-not $CleanDist -and (Get-ChildItem -LiteralPath $Dist -Filter 'self-test*.json' -File | Select-Object -First 1)) { throw 'Existing test reports: use a fresh output directory, or explicitly request -CleanDist.' }

if ($CleanDist) {
    # Only remove files owned by this build from the selected output directory.
    foreach ($Owned in @('UnicomPhoneClient.exe','UnicomPhoneClient.exe.config','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll','site-adapter.js','build-info.txt','self-test.json','self-test-repeat.json','self-test-repeat-2.json')) {
        $Path = Join-Path $Dist $Owned; if (Test-Path -LiteralPath $Path -PathType Leaf) { Remove-Item -LiteralPath $Path -Force }
    }
}

# Extract just the three verified runtime/build dependencies; do not retain an SDK tree per build.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$Archive = [IO.Compression.ZipFile]::OpenRead($HashSource)
try {
    foreach ($Name in @('lib/net462/Microsoft.Web.WebView2.Core.dll','lib/net462/Microsoft.Web.WebView2.WinForms.dll','runtimes/win-x64/native/WebView2Loader.dll')) {
        $Entry = $Archive.GetEntry($Name)
        if (-not $Entry) { throw "Missing dependency in verified archive: $Name" }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($Entry, (Join-Path $Dist $Entry.Name), $true)
    }
} finally { $Archive.Dispose() }
$ExePath = Join-Path $Dist 'UnicomPhoneClient.exe'
$CompilerArguments = @(
    '/nologo','/noconfig','/codepage:65001','/target:winexe','/platform:x64','/optimize+','/langversion:5',
    ('/out:' + $ExePath),
    ('/reference:' + (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\System.Windows.Forms.dll')),
    ('/reference:' + (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\System.Drawing.dll')),
    ('/reference:' + (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\System.Web.Extensions.dll')),
    ('/reference:' + (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\System.Security.dll')),
    ('/reference:' + (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\System.Core.dll')),
    ('/reference:' + (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\System.dll')),
    ('/reference:' + (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\System.Xml.dll')),
    ('/reference:' + $Core),
    ('/reference:' + $Forms),
    ('/resource:' + (Join-Path $Source 'site-adapter.js') + ',UnicomPhoneClient.site-adapter.js')
)
if ($OrientationDiagnostic) { $CompilerArguments += '/define:ORIENTATION_DIAGNOSTIC' }
$CompilerArguments += Get-ChildItem -LiteralPath $Source -Filter '*.cs' -File | ForEach-Object { $_.FullName }
& $Compiler @CompilerArguments
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $ExePath)) { throw "C# compilation failed with exit code $LASTEXITCODE" }

Copy-Item -LiteralPath (Join-Path $Source 'app.config') -Destination ($ExePath + '.config') -Force
$Sha = $ActualPackageSha256
$BuildInfo = @(
    'Application=UnicomPhoneClient',
    'Target=.NET Framework 4.8 (C# 5 compiler)',
    'Architecture=x64',
    "WebView2PackageVersion=$Version",
    "OfficialNuGetPackageSHA256=$Sha",
    'WebView2Runtime=Evergreen runtime required; no runtime installer bundled',
    'SiteAdapter=baseInfo token import/export; visibility-exit guard opt-in; official phone resolution menu; window viewport presets DPI-aware; global boss hotkey enabled; shared notification-area minimize/restore; no server heartbeat; clipboard transfer scoped to official foreground player; optional external room fallback',
    ('SourceMainWindowSHA256=' + (Get-FileHash -LiteralPath (Join-Path $Source 'MainWindow.cs') -Algorithm SHA256).Hash),
    ('SourceProgramSHA256=' + (Get-FileHash -LiteralPath (Join-Path $Source 'Program.cs') -Algorithm SHA256).Hash),
    ('SourceStorageSHA256=' + (Get-FileHash -LiteralPath (Join-Path $Source 'Storage.cs') -Algorithm SHA256).Hash),
    ('SourceAdapterSHA256=' + (Get-FileHash -LiteralPath (Join-Path $Source 'site-adapter.js') -Algorithm SHA256).Hash),
    ('SourceClipRoomSHA256=' + (Get-FileHash -LiteralPath (Join-Path $Source 'ClipRoomDialog.cs') -Algorithm SHA256).Hash),
    ('SourceDialogsSHA256=' + (Get-FileHash -LiteralPath (Join-Path $Source 'Dialogs.cs') -Algorithm SHA256).Hash),
    ('SourceUiThemeSHA256=' + (Get-FileHash -LiteralPath (Join-Path $Source 'UiTheme.cs') -Algorithm SHA256).Hash),
    ('AppConfigSHA256=' + (Get-FileHash -LiteralPath (Join-Path $Source 'app.config') -Algorithm SHA256).Hash),
    ('BuildScriptSHA256=' + (Get-FileHash -LiteralPath $BuildScript -Algorithm SHA256).Hash),
    ('ExecutableSHA256=' + (Get-FileHash -LiteralPath $ExePath -Algorithm SHA256).Hash)
) -join "`r`n"
Copy-Item -LiteralPath (Join-Path $Source 'site-adapter.js') -Destination (Join-Path $Dist 'site-adapter.js') -Force
Set-Content -LiteralPath (Join-Path $Dist 'build-info.txt') -Value $BuildInfo -Encoding ASCII

if ($SelfTest) {
    $SelfTestArguments = @('--self-test')
    $SelfTestResultPath = if ($SelfTestOutput) { [IO.Path]::GetFullPath($SelfTestOutput) } else { Join-Path $Dist 'self-test.json' }
    $SelfTestParent = Split-Path -Parent $SelfTestResultPath
    if ($SelfTestParent) { New-Item -ItemType Directory -Force -Path $SelfTestParent | Out-Null }
    $SelfTestArguments += ('"' + $SelfTestResultPath + '"')
    $Process = Start-Process -FilePath $ExePath -ArgumentList $SelfTestArguments -Wait -PassThru -NoNewWindow
    if ($Process.ExitCode -ne 0) { throw "Offline self-test failed with exit code $($Process.ExitCode). Result: $SelfTestResultPath" }
}
Write-Output "Built $ExePath"
if ($SelfTest) { Write-Output "Offline self-test passed: $SelfTestResultPath" }
