#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Fixture,
    [string]$ScaleBlueprints=''
)
$ErrorActionPreference='Stop'
$mg=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp' | ForEach-Object {"/r:$mg\$_.dll"}
Get-ChildItem -LiteralPath $mg -Filter 'Unity*.dll' | ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$mg\Assembly-CSharp.dll")
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$sources = Get-FactorySources
$units = $sources.Units
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark','OptimizationTests','ScaleTests','SearchOptionTests','FacilityTests','CacheTests' |
    ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
$file=Join-Path $PSScriptRoot "OptimizationTests-$PID.dll"
try {
    & $csc '/define:FC020,FC030' /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ @refs "/out:$file" @units $sources.ByName['PlanSpec'] @tests
    if($LASTEXITCODE){throw 'compile optimization tests'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    $fixtureFile=(Resolve-Path -LiteralPath $Fixture).Path
    [ChainTests]::SearchOptionChecks()
    if($ScaleBlueprints){$ScaleBlueprints=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ScaleBlueprints)}
    [ChainTests]::FacilityChecks($fixtureFile,$ScaleBlueprints)
    [ChainTests]::CacheRuleChecks($fixtureFile)
    [ChainTests]::CacheChecks($fixtureFile)
    [ChainTests]::CacheColdChecks($fixtureFile)
    [ChainTests]::OptimizationChecks($fixtureFile)
    [ChainTests]::ScaleChecks($fixtureFile,$ScaleBlueprints)
} finally {
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
}
