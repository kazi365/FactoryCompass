#requires -Version 7.0
param([string]$GameRoot = 'C:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program')
$ErrorActionPreference='Stop'
$ModRoot=Split-Path -Parent $PSScriptRoot
$GameRoot=(Resolve-Path -LiteralPath $GameRoot).Path
$reviewDir=Join-Path $ModRoot 'build\review'
$null=New-Item -ItemType Directory -Path $reviewDir -Force
Set-Location -LiteralPath $ModRoot
$mg=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='mscorlib','System','System.Core','netstandard','Newtonsoft.Json','UnityEngine.CoreModule','Assembly-CSharp'|ForEach-Object {"/r:$mg\$_.dll"}
Get-ChildItem -LiteralPath $mg -Filter 'Unity*.dll' | ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$mg\Assembly-CSharp.dll")
$units='GameIds','Planner','MallPlan','Bus','Compact','Layout','Priority','SupplyChain','ChainSheets','Choices','TrialFlow','Special','AutoPlan','RecipeSearch','ShopRows','ShopPlanner','Single','Outlets','Recovery','GridPower','Trunks','PairRows','Stations','EditLine','ArmTransport','FlowAudit','Fractionator','SelfLoop','FractionFlow','TowerModules','Objectives','StretchLines','PackedTrunk','ProcessSearch','Geometry','CourierLinks' | ForEach-Object {"src\$_.cs"}
function Get-ReviewSlice([string]$sourceName,[string]$begin,[string]$until){
    $code=Get-Content -LiteralPath "src\$sourceName.cs" -Raw -Encoding utf8
    $i=$code.IndexOf($begin,[StringComparison]::Ordinal)
    $j=$code.IndexOf($until,$i+1,[StringComparison]::Ordinal)
    if($i -lt 0 -or $j -lt $i){throw "Cannot identify $sourceName"}
    $code.Substring($i,$j-$i)
}
$accept=Get-ReviewSlice 'Acceptance' 'internal sealed class Acceptance' 'public sealed partial class Assistant'
$manifest=Get-ReviewSlice 'Updater' 'internal sealed class UpdateManifest' 'public sealed partial class Assistant'
$local=Get-ReviewSlice 'PlanningView' 'PlantBalance ReadPlanet()' 'void OpenPlanning()'
$feeds=Get-ReviewSlice 'SupplyDesk' 'static Dictionary<int,LocalFeed> CollectFeeds(' 'void SupplyTab('
$theory=Get-ReviewSlice 'Workbench' 'Plan SpecialTheoretical(' 'void Workbench()'
$source=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'ReviewTests.cs.in') -Encoding utf8 -Raw
$source=$source.Replace('/*ACCEPT*/',$accept).Replace('/*MANIFEST*/',$manifest).Replace('/*LOCAL*/',$local).Replace('/*FEEDS*/',$feeds).Replace('/*THEORY*/',$theory)
Set-Content -LiteralPath (Join-Path $reviewDir 'Fixture.cs') -Value $source -Encoding utf8
& $csc /nologo /codepage:65001 /noconfig /nostdlib+ /target:library "/out:$reviewDir\Fixture.dll" @refs @units test\MallTests.cs test\BusTests.cs test\ChainTests.cs test\OutputTests.cs test\NetworkTests.cs "$reviewDir\Fixture.cs"
if($LASTEXITCODE){throw 'Failed to build test fixture'}
$null=[Reflection.Assembly]::LoadFrom((Join-Path $reviewDir 'Fixture.dll'))
[ChainTests]::Review()
"Review checks OK"

