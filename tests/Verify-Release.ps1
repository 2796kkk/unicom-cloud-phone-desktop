[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$ReleaseDirectory)
$ErrorActionPreference = 'Stop'
$Project = Split-Path -Parent $PSScriptRoot
$Release = (Resolve-Path -LiteralPath $ReleaseDirectory).Path
$Info = ConvertFrom-StringData ([IO.File]::ReadAllText((Join-Path $Release 'build-info.txt')))
$Files = @{
    ExecutableSHA256 = (Join-Path $Release 'UnicomPhoneClient.exe')
    SourceMainWindowSHA256 = (Join-Path $Project 'src\MainWindow.cs'); SourceProgramSHA256 = (Join-Path $Project 'src\Program.cs')
    SourceDialogsSHA256 = (Join-Path $Project 'src\Dialogs.cs'); SourceUiThemeSHA256 = (Join-Path $Project 'src\UiTheme.cs')
    SourceClipRoomSHA256 = (Join-Path $Project 'src\ClipRoomDialog.cs')
    SourceStorageSHA256 = (Join-Path $Project 'src\Storage.cs'); SourceAdapterSHA256 = (Join-Path $Project 'src\site-adapter.js')
    AppConfigSHA256 = (Join-Path $Project 'src\app.config'); BuildScriptSHA256 = (Join-Path $Project 'build.ps1')
}
foreach ($Key in $Files.Keys) {
    if ((Get-FileHash -LiteralPath $Files[$Key] -Algorithm SHA256).Hash -ne $Info[$Key]) { throw "Hash mismatch: $Key" }
}
foreach ($Item in @(@('site-adapter.js','SourceAdapterSHA256'),@('UnicomPhoneClient.exe.config','AppConfigSHA256'))) {
    if ((Get-FileHash -LiteralPath (Join-Path $Release $Item[0]) -Algorithm SHA256).Hash -ne $Info[$Item[1]]) { throw "Release copy mismatch: $($Item[0])" }
}
$Archive = Join-Path $Project ('packages\webview2-' + $Info.WebView2PackageVersion + '\package.zip')
if (-not (Test-Path -LiteralPath $Archive)) { $Archive = [IO.Path]::ChangeExtension($Archive,'nupkg') }
if ((Get-FileHash -LiteralPath $Archive -Algorithm SHA256).Hash -ne $Info.OfficialNuGetPackageSHA256) { throw 'SDK archive mismatch' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$Zip = [IO.Compression.ZipFile]::OpenRead($Archive)
try {
    foreach ($Name in @('lib/net462/Microsoft.Web.WebView2.Core.dll','lib/net462/Microsoft.Web.WebView2.WinForms.dll','runtimes/win-x64/native/WebView2Loader.dll')) {
        $Entry = $Zip.GetEntry($Name); $Stream = $Entry.Open(); $Hash = [Security.Cryptography.SHA256]::Create()
        try { $Expected = [BitConverter]::ToString($Hash.ComputeHash($Stream)).Replace('-','') } finally { $Stream.Dispose(); $Hash.Dispose() }
        if ((Get-FileHash -LiteralPath (Join-Path $Release $Entry.Name) -Algorithm SHA256).Hash -ne $Expected) { throw "Release DLL mismatch: $Name" }
    }
} finally { $Zip.Dispose() }
$Reports = @(Get-ChildItem -LiteralPath $Release -Filter 'self-test*.json' -File)
if ($Reports.Count -eq 0) { throw 'Missing offline test result' }
$Seen = @{}
foreach ($File in $Reports) {
    $Report = [IO.File]::ReadAllText($File.FullName) | ConvertFrom-Json
    if ($Report.executableSHA256 -ne $Info.ExecutableSHA256 -or !$Report.runUtc -or $Seen.ContainsKey([string]$Report.runUtc)) { throw "Unbound or duplicated report: $($File.Name)" }
    $Seen[[string]$Report.runUtc] = $true
    if ($Report.passed -ne $true -or $Report.networkUsed -ne $false -or !$Report.results.Count -or @($Report.results | Where-Object { $_.passed -ne $true }).Count) { throw "Invalid test results: $($File.Name)" }
    Write-Output ("{0}: {1} offline checks passed ({2})" -f $File.Name,$Report.results.Count,$Report.runUtc)
}
Write-Output ('Verified executable, source, dependencies and test provenance: ' + $Info.ExecutableSHA256)
