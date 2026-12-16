[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$ReleaseDirectory)
$ErrorActionPreference = 'Stop'
$Path = Join-Path (Resolve-Path -LiteralPath $ReleaseDirectory).Path 'UnicomPhoneClient.exe'
$Assembly = [Reflection.Assembly]::LoadFrom($Path)
$Module = $Assembly.ManifestModule
$Codes = @{}
foreach ($Field in [Reflection.Emit.OpCodes].GetFields()) {
    $Op = $Field.GetValue($null); $Codes[([int]$Op.Value -band 0xffff)] = $Op
}
function Get-Instructions($Method) {
    $Body = $Method.GetMethodBody(); if (!$Body) { return }
    $Bytes = $Body.GetILAsByteArray(); $i = 0
    while ($i -lt $Bytes.Length) {
        $Id = [int]$Bytes[$i]; $i++
        if ($Id -eq 254) { $Id = 0xfe00 + $Bytes[$i]; $i++ }
        $Op = $Codes[$Id]; if (!$Op) { throw "Unrecognized IL $Id at byte $($i-1) in $Method" }
        $Member = $null
        switch -Regex ($Op.OperandType.ToString()) {
            '^InlineNone$' { break }
            '^ShortInline(BrTarget|I|Var)$' { $i++; break }
            '^InlineVar$' { $i += 2; break }
            '^Inline(Method|Field)$' { $Member = $Module.ResolveMember([BitConverter]::ToInt32($Bytes,$i)); $i += 4; break }
            '^(Inline(BrTarget|I|Sig|String|Tok|Type)|ShortInlineR)$' { $i += 4; break }
            '^Inline(I8|R)$' { $i += 8; break }
            '^InlineSwitch$' { $i += 4 + 4 * [BitConverter]::ToInt32($Bytes,$i); break }
            default { throw "Unknown operand $($Op.OperandType)" }
        }
        [pscustomobject]@{ Op=$Op.Name; Member=$Member }
    }
}
$Flags = [Reflection.BindingFlags]'Public,NonPublic,Static,Instance,DeclaredOnly'
$ExportChecked = $false; $PermissionChecked = $false
$Async = [Runtime.CompilerServices.AsyncStateMachineAttribute]
foreach ($Type in $Assembly.GetTypes()) {
    if ($Type.FullName -notlike 'UnicomPhoneClient.MainWindow*') { continue }
    foreach ($Method in $Type.GetMethods($Flags)) {
        $Export = ($Type.Name -like '<ExportToken>*' -and $Method.Name -eq 'MoveNext')
        $Permission = @($Method.GetParameters() | Where-Object { $_.ParameterType.Name -eq 'CoreWebView2PermissionRequestedEventArgs' }).Count -gt 0
        if (!$Export -and !$Permission) { continue }
        $BodyMethod = $Method
        if ($Permission) {
            $State = @($Method.GetCustomAttributes($Async,$false))
            if ($State.Count) { $BodyMethod = $State[0].StateMachineType.GetMethod('MoveNext',$Flags) }
        }
        $Ops = @(Get-Instructions $BodyMethod)
        if ($Export) {
            if (@($Ops | Where-Object { $_.Member -and $_.Member.Name -eq 'SaveToken' }).Count) { throw 'Viewing an exported token still invokes vault persistence' }
            $ExportChecked = $true
        }
        if ($Permission) {
            for ($j=1; $j -lt $Ops.Count; $j++) {
                if ($Ops[$j].Member -and $Ops[$j].Member.Name -eq 'set_SavesInProfile' -and $Ops[$j-1].Op -eq 'ldc.i4.0') { $PermissionChecked = $true }
            }
        }
    }
}
if (!$ExportChecked -or !$PermissionChecked) { throw "Missing expected privacy behavior (export=$ExportChecked transient permission=$PermissionChecked)" }
Write-Output 'PASS: compiled export handler does not call SaveToken; permission handler explicitly disables persistence.'
