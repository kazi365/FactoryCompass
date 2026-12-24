#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Fixture
)
$ErrorActionPreference='Stop'
$mg=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp' |
    ForEach-Object {"/r:$mg\$_.dll"}
Get-ChildItem -LiteralPath $mg -Filter 'Unity*.dll'|ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$mg\Assembly-CSharp.dll")
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$sources=Get-FactorySources
$units=$sources.Units
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark','SupplyChecks','ModuleSupplyTests','DeliveryAuditTests' |
    ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
$root=[IO.Path]::GetFullPath($PSScriptRoot)
$scratch=Join-Path $root ('module-supply-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $scratch
$file=Join-Path $scratch "ModuleSupplyTests.dll"
try {
    & $csc '/define:FC020,FC030,FC_SUPPLY' /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ @refs "/out:$file" @units @tests
    if($LASTEXITCODE){throw 'compile modular supply tests'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    [ChainTests]::ModuleSupplyChecks((Resolve-Path -LiteralPath $Fixture).Path)
    [ChainTests]::DeliveryChecks((Resolve-Path -LiteralPath $Fixture).Path)
} finally {
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
    [IO.Directory]::Delete($scratch,$false)
}
