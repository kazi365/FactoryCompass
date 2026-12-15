#requires -Version 7.0
param([Parameter(Mandatory)][string]$GameRoot,[Parameter(Mandatory)][string]$Fixture,
      [Parameter(Mandatory)][string]$Csv,[string]$Blueprints='', [string]$CasePattern='.',
      [ValidateSet('Standard','Rare','Economy')][string]$Preference='Standard',
      [ValidateSet('Balanced','Compact','Economy','Resources')][string]$Preset='Balanced',
      [switch]$AutoSpray,[string]$Source=(Join-Path (Split-Path $PSScriptRoot -Parent) 'src'),[switch]$LayoutChecks)
$ErrorActionPreference='Stop'
$mg=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp'|ForEach-Object {"/r:$mg\$_.dll"}
Get-ChildItem -LiteralPath $mg -Filter 'Unity*.dll'|ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$mg\Assembly-CSharp.dll")
$verify=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'verify.ps1') -Raw
$names=[regex]::Match($verify,'(?m)^\$units=([^|]+)\|').Groups[1].Value.Split(',')
$units=$names|ForEach-Object {Join-Path $Source ($_.Trim().Trim("'")+'.cs')}|Where-Object {Test-Path -LiteralPath $_}
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark'|ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
if(!(Test-Path (Join-Path $Source 'Objectives.cs'))){
    $previous=Join-Path (Split-Path (Resolve-Path $Source).Path -Parent) 'test'
    if(!(Test-Path (Join-Path $previous 'ChainTests.cs'))){throw 'Legacy source requires the matching test folder next to src.'}
    $tests=@('MallTests','BusTests','ChainTests','OutputTests','NetworkTests'|ForEach-Object {Join-Path $previous "$_.cs"})+@(Join-Path $PSScriptRoot 'Benchmark.cs')
}
$file=Join-Path $PSScriptRoot "Benchmark-$PID.dll"
try {
    $defines=if(Test-Path (Join-Path $Source 'TowerModules.cs')){'/define:FC020'}else{'/define:LEGACY'}
    if(Test-Path (Join-Path $Source 'Objectives.cs')){$defines='/define:FC020,FC030'}
    if($defines -eq '/define:FC020'){
        # Measure the reference inlets with the current prices. Keep its own
        # planner, simulation, and test helpers unchanged.
        $units=@($units)+@(Join-Path (Split-Path $PSScriptRoot -Parent) 'src\Objectives.cs')
    }
    & $csc $defines /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ @refs "/out:$file" @units @tests
    if($LASTEXITCODE){throw 'compile benchmark'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    [ChainTests]::Benchmark([IO.Path]::GetFullPath($Fixture),[IO.Path]::GetFullPath($Csv),$Blueprints,$CasePattern,$Preference,$LayoutChecks.IsPresent,$Preset,$AutoSpray.IsPresent)
} finally {
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
}
Get-FileHash -LiteralPath $Fixture,$Csv | Format-List Hash,Path
