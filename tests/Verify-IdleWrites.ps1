[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$ReleaseDirectory,[Parameter(Mandatory=$true)][string]$TestRoot)
$ErrorActionPreference = 'Stop'
$Assembly = [Reflection.Assembly]::LoadFrom((Join-Path (Resolve-Path -LiteralPath $ReleaseDirectory).Path 'UnicomPhoneClient.exe'))
$Type = $Assembly.GetType('UnicomPhoneClient.Storage',$true)
$Flags = [Reflection.BindingFlags]'Instance,NonPublic,Public'
$Ctor = $Type.GetConstructor($Flags,$null,[type[]]@([string]),$null)
$Load = $Type.GetMethod('Load',$Flags); $Save = $Type.GetMethod('Save',$Flags)
$Dir = [IO.Path]::Combine((Resolve-Path -LiteralPath $TestRoot).Path,[guid]::NewGuid().ToString('N'))
if ([IO.Directory]::Exists($Dir)) { throw 'Scratch directory collision' }
$Arg = [Array]::CreateInstance([object],1); $Arg.SetValue($Dir,0)
$File = [IO.Path]::Combine($Dir,'settings.json'); $Bak = $File + '.bak'
$Store = $Ctor.Invoke($Arg); [void]$Load.Invoke($Store,$null); [void]$Save.Invoke($Store,$null)
$Id = ([IO.File]::ReadAllText($File) | ConvertFrom-Json).SelectedId
$BaselineHash = (Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash
$Stamp = [datetime]::new(2022,2,2,2,2,2,[DateTimeKind]::Utc)
[IO.File]::SetLastWriteTimeUtc($File,$Stamp)
$HadBackup = [IO.File]::Exists($Bak); if ($HadBackup) { [IO.File]::SetLastWriteTimeUtc($Bak,$Stamp) }
for ($i=0; $i -lt 100; $i++) {
    $Store = $Ctor.Invoke($Arg)
    if ($Load.Invoke($Store,$null)) { throw "Unexpected recovery during healthy load $i" }
    [void]$Save.Invoke($Store,$null)
}
if ($Stamp -ne [IO.File]::GetLastWriteTimeUtc($File) -or $HadBackup -ne [IO.File]::Exists($Bak) -or ($HadBackup -and $Stamp -ne [IO.File]::GetLastWriteTimeUtc($Bak))) { throw 'Unchanged startup/save rotated or rewrote primary/backup' }
if ((Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash -ne $BaselineHash -or ([IO.File]::ReadAllText($File) | ConvertFrom-Json).SelectedId -ne $Id) { throw 'Unexpected account/config change' }
Write-Output 'PASS: 100 fresh Storage instances ran Load + Save without rewriting stable settings or rotating the backup.'
