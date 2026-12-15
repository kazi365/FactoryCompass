#requires -Version 7.0
# Optional -Blueprints exports only the Mk.I belt + Mk.I sorter set.
# In -Csv shortRatios, an arrow separates the initial and late samples.
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Fixture,
    [string]$Csv='',
    [string]$Blueprints=''
)
$ErrorActionPreference='Stop'
$mg=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp' |
    ForEach-Object {"/r:$mg\$_.dll"}
Get-ChildItem -LiteralPath $mg -Filter 'Unity*.dll'|ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$mg\Assembly-CSharp.dll")
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$sources=Get-FactorySources
$units=$sources.Units
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark','EarlySupplyTests' |
    ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
$scratch=Join-Path $PSScriptRoot ('early-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $scratch
$file=Join-Path $scratch "EarlySupplyTests.dll"
try {
    & $csc '/define:FC020,FC030' /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ @refs "/out:$file" @units @tests
    if($LASTEXITCODE){throw 'compile early supply tests'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    if($Blueprints){$Blueprints=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Blueprints)}
    if($Csv){$Csv=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Csv)}
    [ChainTests]::EarlySupplyChecks((Resolve-Path -LiteralPath $Fixture).Path,$Csv,$Blueprints)
} finally {
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
    [IO.Directory]::Delete($scratch,$false)
}
