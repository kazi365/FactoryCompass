param([string]$GameRoot='C:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$sources = Get-FactorySources
$units = $sources.Units
$mg=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp'|ForEach-Object {"/r:$mg\$_.dll"}
foreach($name in 'Tests','SpecTests'){
    $dep=if($name -eq 'Tests'){'Planner'}else{'PlanSpec'}
    $extra=if($name -eq 'Tests'){$sources.ByName.CraftPlan}
    $file=Join-Path $PSScriptRoot "$name.exe"
    & $csc /nologo /codepage:65001 /target:exe "/out:$file" "$PSScriptRoot\$name.cs" $sources.ByName[$dep] $sources.ByName['GameIds'] $extra
    if($LASTEXITCODE){throw "compile $name"}
    & $file
    if($LASTEXITCODE){throw "run $name"}
}
Get-ChildItem -LiteralPath $mg -Filter 'Unity*.dll'|ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$mg\Assembly-CSharp.dll")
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
