#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Fixture,
    [string]$ScaleBlueprints=''
)
$ErrorActionPreference='Stop'
$src=Join-Path (Split-Path $PSScriptRoot -Parent) 'src'
$mg=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp' | ForEach-Object {"/r:$mg\$_.dll"}
Get-ChildItem -LiteralPath $mg -Filter 'Unity*.dll' | ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$mg\Assembly-CSharp.dll")
$verify=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'verify.ps1') -Raw
$units=[regex]::Match($verify,'(?m)^\$units=([^|]+)\|').Groups[1].Value.Split(',') |
    ForEach-Object {Join-Path $src ($_.Trim().Trim("'")+'.cs')}
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark','OptimizationTests','ScaleTests' |
    ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
$file=Join-Path $PSScriptRoot "OptimizationTests-$PID.dll"
try {
    & $csc '/define:FC020,FC030' /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ @refs "/out:$file" @units "$src\PlanSpec.cs" @tests
    if($LASTEXITCODE){throw 'compile optimization tests'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    $fixtureFile=(Resolve-Path -LiteralPath $Fixture).Path
    [ChainTests]::OptimizationChecks($fixtureFile)
    if($ScaleBlueprints){$ScaleBlueprints=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ScaleBlueprints)}
    [ChainTests]::ScaleChecks($fixtureFile,$ScaleBlueprints)
} finally {
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
}
