#requires -Version 7.0
# Sprayed rows with shared aisles: coaters, their belts and the forecast.
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Fixture
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$units=@((Get-FactorySources).Units)
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark','CoatedRowsTests' |
    ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
$managed=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp' |
    ForEach-Object {"/r:$managed\$_.dll"}
Get-ChildItem -LiteralPath $managed -Filter 'Unity*.dll' -File |
    ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$managed\Assembly-CSharp.dll")
$file=Join-Path ([IO.Path]::GetTempPath()) ('FactoryCompass-CoatedRows-'+[guid]::NewGuid().ToString('N')+'.dll')
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /define:FC020,FC030 /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ /warn:4 /warnaserror+ @refs "/out:$file" @units @tests
    if($LASTEXITCODE){throw 'Coated rows fixture compilation failed'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    [ChainTests]::CoatedRowsChecks((Resolve-Path -LiteralPath $Fixture).Path)
} finally {
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
}
