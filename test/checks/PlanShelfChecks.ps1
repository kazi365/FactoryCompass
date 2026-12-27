#requires -Version 7.0
# A plan that was drawn once comes back at once while the bag, the stocks and
# the production of the planet change, and only then.
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Fixture
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$sources=Get-FactorySources
$units=$sources.Units
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark','PlanShelfTests' |
    ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
$managed=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp' |
    ForEach-Object {"/r:$managed\$_.dll"}
Get-ChildItem -LiteralPath $managed -Filter 'Unity*.dll' -File |
    ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$managed\Assembly-CSharp.dll")
$file=Join-Path ([IO.Path]::GetTempPath()) ('FactoryCompass-PlanShelf-'+[guid]::NewGuid().ToString('N')+'.dll')
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /define:FC020,FC030 /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ @refs "/out:$file" @units @tests
    if($LASTEXITCODE){throw 'Plan shelf fixture compilation failed'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    [ChainTests]::PlanShelf((Resolve-Path -LiteralPath $Fixture).Path)
} finally {
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
}
