#requires -Version 7.0
param([Parameter(Mandatory)][string]$GameRoot,[Parameter(Mandatory)][string]$Folder,[Parameter(Mandatory)][string]$Csv,
      [string]$Source=(Join-Path (Split-Path $PSScriptRoot -Parent) 'src'))
$ErrorActionPreference='Stop'
$mg=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp'|ForEach-Object {"/r:$mg\$_.dll"}
Get-ChildItem -LiteralPath $mg -Filter 'Unity*.dll'|ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$mg\Assembly-CSharp.dll")
$verify=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'verify.ps1') -Raw
$names=[regex]::Match($verify,'(?m)^\$units=([^|]+)\|').Groups[1].Value.Split(',')
$units=$names|ForEach-Object {Join-Path $Source ($_.Trim().Trim("'")+'.cs')}|Where-Object {Test-Path -LiteralPath $_}
$file=Join-Path $PSScriptRoot "LayoutStats-$PID.dll"
try {
    & $csc /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ @refs "/out:$file" @units (Join-Path $PSScriptRoot 'LayoutStats.cs')
    if($LASTEXITCODE){throw 'compile layout statistics'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    [LayoutStats]::Run([IO.Path]::GetFullPath($Folder),[IO.Path]::GetFullPath($Csv))
} finally {
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
}
