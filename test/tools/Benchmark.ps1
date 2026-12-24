#requires -Version 7.0
param([Parameter(Mandatory)][string]$GameRoot,[Parameter(Mandatory)][string]$Fixture,
      [Parameter(Mandatory)][string]$Csv,[string]$Blueprints='', [string]$CasePattern='.',
      [ValidateSet('Standard','Rare','Economy')][string]$Preference='Standard',
      [ValidateSet('Balanced','Compact','Economy','Resources','Construction')][string]$Preset='Balanced',
      [switch]$AutoSpray,[string]$Source=(Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'src'),[switch]$LayoutChecks,[string]$SupplyCsv='',
      [string]$SpraySamples='', [switch]$FixedTiers, [switch]$RecipeRoutes, [switch]$MakeHydrogen)
$ErrorActionPreference='Stop'
if($MakeHydrogen -and !$RecipeRoutes){throw 'MakeHydrogen requires RecipeRoutes'}
if($RecipeRoutes -and ($FixedTiers -or $LayoutChecks)){throw 'RecipeRoutes uses a separate matrix'}
if($FixedTiers){
    if($LayoutChecks -or $CasePattern -ne '.'){throw 'FixedTiers runs the complete 12 x 3 x 4 matrix separately'}
    if(!$PSBoundParameters.ContainsKey('AutoSpray')){$AutoSpray=$true}
    if(!$SupplyCsv){$SupplyCsv=[IO.Path]::ChangeExtension($Csv,'supply.csv')}
}
$mg=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp'|ForEach-Object {"/r:$mg\$_.dll"}
Get-ChildItem -LiteralPath $mg -Filter 'Unity*.dll'|ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$mg\Assembly-CSharp.dll")
$checks=Join-Path (Split-Path $PSScriptRoot -Parent) 'checks'
. (Join-Path $checks 'ResolveSources.ps1')
$sources = Get-FactorySources -Source $Source -AllowMissing
$units = $sources.Units
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark'|ForEach-Object {Join-Path $checks "$_.cs"}
if(!$sources.ByName.ContainsKey('Objectives')){
    $previous=Join-Path (Split-Path $sources.Root -Parent) 'test'
    if(!(Test-Path (Join-Path $previous 'ChainTests.cs'))){throw 'Legacy source requires the matching test folder next to src.'}
    $tests=@('MallTests','BusTests','ChainTests','OutputTests','NetworkTests'|ForEach-Object {Join-Path $previous "$_.cs"})+@(Join-Path $checks 'Benchmark.cs')
}
$file=Join-Path $PSScriptRoot "Benchmark-$PID.dll"
try {
    $defines=if($sources.ByName.ContainsKey('TowerModules')){'/define:FC020'}else{'/define:LEGACY'}
    if($sources.ByName.ContainsKey('Objectives')){$defines='/define:FC020,FC030'}
    if($sources.ByName.ContainsKey('CraftPlan')){$defines+=',FC_CRAFT'}
    if($Preset -eq 'Construction'){
        if(!$sources.ByName.ContainsKey('ConstructionFront')){throw 'Construction requires a source with ConstructionFront.cs'}
        $defines+=',FC_CONSTRUCTION'
    }
    if($defines -eq '/define:FC020'){
        # Measure the reference inlets with the current prices. Keep its own
        # planner, simulation, and test helpers unchanged.
        $units=@($units)+@((Get-FactorySources).ByName['Objectives'])
    }
    if($SpraySamples){
        if(!$sources.ByName.ContainsKey('PlanCache')){throw 'Spray samples need automatic coating support'}
        $defines+=',FC_SPRAY_SAMPLES'
    }
    if($SupplyCsv){
        if(!$sources.ByName.ContainsKey('SteelPairs')){throw 'Supply checks require finite inputs'}
        $tests+=@(Join-Path $checks 'SupplyChecks.cs')
        $defines+=',FC_SUPPLY'
    }
    & $csc $defines /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ @refs "/out:$file" @units @tests
    if($LASTEXITCODE){throw 'compile benchmark'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    if($SpraySamples){
        [ChainTests]::SpraySamples=[IO.Path]::GetFullPath($SpraySamples)
        'case,recipe,inputs,units,rows,applies'|Set-Content -LiteralPath $SpraySamples -Encoding utf8
    }
    if($SupplyCsv){
        [ChainTests]::SupplyCsv=[IO.Path]::GetFullPath($SupplyCsv)
        'case,id,name,mode,kind,goal,baseline,exact,half,weak,inputs,starved,missing,issue,budget,pages,parts,area,drug,bottles,initial,first,seconds,expected,limited,blocked,side,cut,maxBudget,strict,reserve5,reserveSafe,day,daySafe,oneInput,oneRate'|Set-Content -LiteralPath $SupplyCsv -Encoding utf8
    }
    [ChainTests]::Benchmark([IO.Path]::GetFullPath($Fixture),[IO.Path]::GetFullPath($Csv),$Blueprints,$CasePattern,$Preference,$LayoutChecks.IsPresent,$Preset,$AutoSpray.IsPresent,$FixedTiers.IsPresent,$RecipeRoutes.IsPresent,$MakeHydrogen.IsPresent)
    if($SupplyCsv){
        $audited=@(Import-Csv -LiteralPath $SupplyCsv)
        $count=$audited.Count
        $met=@($audited|Where-Object strict -eq '1').Count
        Write-Output "Supply at stated rates, strict $met/$count. See separate follow-ups in the audit CSV."
        $baseCount=@(Import-Csv -LiteralPath $Csv).Count
        if(!$count -or $count -ne $baseCount -or [ChainTests]::SupplyErrors){
            throw "Supply audit incomplete or invalid. Measured $count of $baseCount, errors $([ChainTests]::SupplyErrors)"
        }
        if($FixedTiers){
            $keys=@($audited.case | Sort-Object -Unique)
            $short=@($audited | Where-Object { $_.seconds -ne '21600' })
            if($count -ne 144 -or $keys.Count -ne 144 -or $met -ne 144 -or $short.Count){
                throw "Fixed tiers require 144 distinct six-hour strict passes, got $met of $count"
            }
        }
    }
} finally {
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
}
Get-FileHash -LiteralPath $Fixture,$Csv | Format-List Hash,Path
