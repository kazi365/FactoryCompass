#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$Fixture,
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference='Stop'
$fixtureFile=(Resolve-Path -LiteralPath $Fixture).Path
$mg=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='mscorlib','System','System.Core','System.IO.Compression','netstandard','UnityEngine.CoreModule','Assembly-CSharp' |
    ForEach-Object {"/r:$mg\$_.dll"}
Get-ChildItem -LiteralPath $mg -Filter 'Unity*.dll' | ForEach-Object {
    try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}
}
$null=[Reflection.Assembly]::LoadFrom("$mg\Assembly-CSharp.dll")
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$units=(Get-FactorySources).Units
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark','ModuleSupplyTests','SupplyChecks','SharedFeedTests' |
    ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
if(Test-Path -LiteralPath $OutputDirectory){
    if(Get-ChildItem -LiteralPath $OutputDirectory -Force | Select-Object -First 1){
        throw 'Use an empty output directory to keep prior evidence intact.'
    }
    $out=(Resolve-Path -LiteralPath $OutputDirectory).Path
}else{
    $out=(New-Item -ItemType Directory -Path $OutputDirectory).FullName
}
$file=Join-Path $out ('SharedFeedTests-'+[guid]::NewGuid().ToString('N')+'.dll')
try{
    & $csc '/define:FC020,FC030,FC_CRAFT,FC_SUPPLY' /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ @refs "/out:$file" @units @tests
    if($LASTEXITCODE){throw 'compile shared-feed tests'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    [ChainTests]::SharedFeedChecks($fixtureFile,$out)
}finally{
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
}
