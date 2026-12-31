#requires -Version 7.0
# Run in its own pwsh process so the fixture assembly cannot shadow another test host.
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Fixture,
    # Order plans a tiny shop, Sheet and Close a whole one from ore,
    # Same one with helpers and without.
    [ValidateSet('Order','Sheet','Close','Same')][string]$Part='Order'
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$sources=Get-FactorySources
$units=$sources.Units
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark','ShopRowTests' |
    ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
$managed=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp' |
    ForEach-Object {"/r:$managed\$_.dll"}
Get-ChildItem -LiteralPath $managed -Filter 'Unity*.dll' -File |
    ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$managed\Assembly-CSharp.dll")
$file=Join-Path ([IO.Path]::GetTempPath()) ('FactoryCompass-ShopRow-'+[guid]::NewGuid().ToString('N')+'.dll')
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /define:FC020,FC030,FC_CRAFT /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ /warn:4 /warnaserror+ @refs "/out:$file" @units @tests
    if($LASTEXITCODE){throw 'Shop-row fixture compilation failed'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    [ChainTests]::ShopRows((Resolve-Path -LiteralPath $Fixture).Path,$Part)
} finally {
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
}
