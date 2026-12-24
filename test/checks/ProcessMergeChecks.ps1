#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Fixture,
    [Parameter(Mandatory)][string]$Directory,
    [string]$Depths='15',
    [string]$Limits='-1,45000',
    [ValidateSet('Both','Normal','Fog','Pinned')][string]$Technology='Both',
    [ValidateSet('Both','Offline','Empty','Partial')][string]$Inventory='Both',
    [int]$MaxPages=1
)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath($Directory)
if(Test-Path -LiteralPath $root){ throw 'Please choose a new test directory.' }
$null=New-Item -ItemType Directory -Path $root
$mg=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp' |
    ForEach-Object {"/r:$mg\$_.dll"}
Get-ChildItem -LiteralPath $mg -Filter 'Unity*.dll' -File |
    ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$mg\Assembly-CSharp.dll")
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$units=(Get-FactorySources).Units
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark','ModuleSupplyTests','SupplyChecks','ProcessMergeChecks' |
    ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
$file=Join-Path $root 'ProcessMergeChecks.dll'
try {
    & $csc '/define:FC020,FC030,FC_CRAFT,FC_SUPPLY' /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ @refs "/out:$file" @units @tests
    if($LASTEXITCODE){throw 'Could not compile process merge checks'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    [ChainTests]::ProcessMergeChecks((Resolve-Path -LiteralPath $Fixture).Path,$root,$Depths,$Limits,$Technology,$Inventory,$MaxPages)
} finally {
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
}
