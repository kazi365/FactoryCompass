#requires -Version 7.0
# The recommended first goals, planned with the technology of their phase.
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Fixture,
    [string]$Levels='0,1,2,3,4'
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$units=@((Get-FactorySources).Units)
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark','TechLevels','StarterSetTests' |
    ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
$managed=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp' |
    ForEach-Object {"/r:$managed\$_.dll"}
Get-ChildItem -LiteralPath $managed -Filter 'Unity*.dll' -File |
    ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$managed\Assembly-CSharp.dll")
$file=Join-Path ([IO.Path]::GetTempPath()) ('FactoryCompass-StarterSet-'+[guid]::NewGuid().ToString('N')+'.dll')
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /define:FC020,FC030 /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ /warn:4 /warnaserror+ @refs "/out:$file" @units @tests
    if($LASTEXITCODE){throw 'Starter set fixture compilation failed'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    [ChainTests]::StarterSetChecks((Resolve-Path -LiteralPath $Fixture).Path,[int[]]($Levels -split ','))
} finally {
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
}
