#requires -Version 7.0
# Run in its own pwsh process so the fixture assembly cannot shadow another test host.
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Fixture,
    # One of the parts named in DualTargetTests.cs. All of them, one after the other, without it.
    [string]$Part=''
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$sources=Get-FactorySources
$units=@($sources.Units)+@($sources.ByName.PlanSpec,$sources.ByName.ProductionWorkspace,$sources.ByName.IndependentSupply)
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark','DualTargetTests','IndependentSupplyHost' |
    ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
$managed=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp' |
    ForEach-Object {"/r:$managed\$_.dll"}
Get-ChildItem -LiteralPath $managed -Filter 'Unity*.dll' -File |
    ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$managed\Assembly-CSharp.dll")
$file=Join-Path ([IO.Path]::GetTempPath()) ('FactoryCompass-DualTarget-'+[guid]::NewGuid().ToString('N')+'.dll')
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /define:FC020,FC030,FC_CRAFT /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ /warn:4 /warnaserror+ @refs "/out:$file" @units @tests
    if($LASTEXITCODE){throw 'Dual-target fixture compilation failed'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    [ChainTests]::DualTargets((Resolve-Path -LiteralPath $Fixture).Path,$Part)
} finally {
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
}
