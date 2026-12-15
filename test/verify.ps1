param([string]$GameRoot='C:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program')
$ErrorActionPreference='Stop'
$src=Join-Path (Split-Path $PSScriptRoot -Parent) 'src'
$mg=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp'|ForEach-Object {"/r:$mg\$_.dll"}
foreach($name in 'Tests','SpecTests'){
    $dep=if($name -eq 'Tests'){'Planner'}else{'PlanSpec'}
    $file=Join-Path $PSScriptRoot "$name.exe"
    & $csc /nologo /codepage:65001 /target:exe "/out:$file" "$PSScriptRoot\$name.cs" "$src\$dep.cs" "$src\GameIds.cs"
    if($LASTEXITCODE){throw "compile $name"}
    & $file
    if($LASTEXITCODE){throw "run $name"}
}
Get-ChildItem -LiteralPath $mg -Filter 'Unity*.dll'|ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$mg\Assembly-CSharp.dll")
$units='GameIds','Planner','MallPlan','Bus','Compact','Layout','Priority','SupplyChain','ChainSheets','Choices','TrialFlow','Special','AutoPlan','RecipeSearch','ShopRows','ShopPlanner','Single','Outlets','Recovery','GridPower','Trunks','PairRows','Stations','EditLine','ArmTransport','FlowAudit','Fractionator','SelfLoop','FractionFlow','TowerModules','Objectives','StretchLines','PackedTrunk','ProcessSearch','Geometry','CourierLinks'|ForEach-Object {Join-Path $src "$_.cs"}
$file=Join-Path $PSScriptRoot 'LayoutTests.dll'
& $csc /nologo /codepage:65001 /noconfig /nostdlib+ /target:library @refs "/out:$file" @units "$PSScriptRoot\MallTests.cs" "$PSScriptRoot\BusTests.cs" "$PSScriptRoot\ChainTests.cs" "$PSScriptRoot\OutputTests.cs" "$PSScriptRoot\NetworkTests.cs" "$PSScriptRoot\UpgradeTests.cs" "$PSScriptRoot\CourierTests.cs"
if($LASTEXITCODE){throw 'compile layout tests'}
$null=[Reflection.Assembly]::LoadFrom($file)
[MallTests]::Run()
[BusTests]::Run()
[ChainTests]::CourierTests()
[ChainTests]::UpgradeTests()
[ChainTests]::Run()

[ChainTests]::NetworkTests()
