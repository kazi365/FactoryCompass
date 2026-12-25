#requires -Version 7.0
# Lines, shops and power arrays for one latitude zone: 1 = 29-47, 2 = 47-65,
# 3 = 65-76 degrees, 0 = ranges typed by the player. The zones do not depend on each other, so run them side
# by side to save time.
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Fixture,
    [ValidateRange(0,3)][int[]]$Zone=@(0,1,2,3)
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$sources=Get-FactorySources
$units=$sources.Units
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark','PowerPlantTests','LatitudeTests' |
    ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
$managed=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp' |
    ForEach-Object {"/r:$managed\$_.dll"}
Get-ChildItem -LiteralPath $managed -Filter 'Unity*.dll' -File |
    ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$managed\Assembly-CSharp.dll")
$file=Join-Path ([IO.Path]::GetTempPath()) ('FactoryCompass-Latitude-'+[guid]::NewGuid().ToString('N')+'.dll')
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /define:FC020,FC030 /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ @refs "/out:$file" @units $sources.ByName['PowerPlant'] @tests
    if($LASTEXITCODE){throw 'Latitude fixture compilation failed'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    foreach($z in $Zone){[ChainTests]::Latitudes((Resolve-Path -LiteralPath $Fixture).Path,$z)}
} finally {
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
}
