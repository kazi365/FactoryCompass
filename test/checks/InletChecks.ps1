#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Fixture,
    [string]$Blueprints='',
    # -1 for the small orders, else one part of the large ones
    [int]$Sheets=-1
)
$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$mg=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp' |
    ForEach-Object {"/r:$mg\$_.dll"}
Get-ChildItem -LiteralPath $mg -Filter 'Unity*.dll' -File |
    ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$mg\Assembly-CSharp.dll")
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$sources=Get-FactorySources -Source "$root/src"
$units=$sources.Units
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark','InletTests' |
    ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
$tests+=Join-Path $root 'src/Core/PlanSpec.cs'
$file=Join-Path ([IO.Path]::GetTempPath()) ('InletChecks-'+[guid]::NewGuid().ToString('N')+'.dll')
try {
    & $csc '/define:FC020,FC030,FC_CRAFT' /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ @refs "/out:$file" @units @tests
    if($LASTEXITCODE){throw 'Could not build inlet tests'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    $data=(Resolve-Path -LiteralPath $Fixture).Path
    if($Sheets -ge 0){[ChainTests]::InletSheets($data,$Blueprints,$Sheets)}
    else{[ChainTests]::InletChecks($data,$Blueprints)}
}finally{
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
}
