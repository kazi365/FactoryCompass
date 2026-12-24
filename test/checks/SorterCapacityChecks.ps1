#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Fixture,
    [string]$OutputDirectory='',
    [ValidateSet('All','Offline','InGame')][string]$Inventory='All',
    [switch]$RegularTechnology
)
$ErrorActionPreference='Stop'
$mg=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp' |
    ForEach-Object {"/r:$mg\$_.dll"}
Get-ChildItem -LiteralPath $mg -Filter 'Unity*.dll' -File |
    ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$mg\Assembly-CSharp.dll")
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$units=(Get-FactorySources).Units
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark','SorterCapacityTests' |
    ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
$file=Join-Path ([IO.Path]::GetTempPath()) ('SorterCapacity-'+[guid]::NewGuid().ToString('N')+'.dll')
try {
    & $csc '/define:FC020,FC030,FC_CRAFT' /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ @refs "/out:$file" @units @tests
    if($LASTEXITCODE){throw 'Could not build sorter capacity tests'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    if($OutputDirectory){
        if(!(Test-Path -LiteralPath $OutputDirectory)){
            $null=New-Item -ItemType Directory -Path $OutputDirectory
        }
        $OutputDirectory=(Resolve-Path -LiteralPath $OutputDirectory).Path
    }
    [ChainTests]::SorterCapacityChecks((Resolve-Path -LiteralPath $Fixture).Path,$OutputDirectory,$Inventory,$RegularTechnology.IsPresent)
}finally{
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
}
