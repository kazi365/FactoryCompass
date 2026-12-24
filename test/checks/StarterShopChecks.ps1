#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Fixture,
    [string]$Blueprints='',
    [string]$Source=(Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'src'),
    [switch]$Baseline,
    [switch]$Exhaustive,
    [switch]$Four,
    [switch]$LargerCap
)
$ErrorActionPreference='Stop'
$mg=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp' |
    ForEach-Object {"/r:$mg\$_.dll"}
Get-ChildItem -LiteralPath $mg -Filter 'Unity*.dll'|ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$mg\Assembly-CSharp.dll")
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$sources=Get-FactorySources -Source $Source -AllowMissing
$units=$sources.Units
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark','StarterShopTests' |
    ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
$root=[IO.Path]::GetFullPath($PSScriptRoot)
$scratch=Join-Path $root ('starter-shop-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $scratch
$file=Join-Path $scratch "StarterShopTests.dll"
try {
    $defines='/define:FC020,FC030'
    if(!$Baseline){$defines+=',STARTER_COLD'}
    & $csc $defines /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ @refs "/out:$file" @units @tests
    if($LASTEXITCODE){throw 'compile starter shop tests'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    if($Blueprints){$Blueprints=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Blueprints)}
    if($Four){
        [ChainTests]::FourShelfChecks((Resolve-Path -LiteralPath $Fixture).Path,$Blueprints,$Baseline.IsPresent,$LargerCap.IsPresent)
        return
    }
    [ChainTests]::StarterShopChecks((Resolve-Path -LiteralPath $Fixture).Path,$Blueprints,$Baseline.IsPresent,$Exhaustive.IsPresent,$LargerCap.IsPresent)
} finally {
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
    [IO.Directory]::Delete($scratch,$false)
}
