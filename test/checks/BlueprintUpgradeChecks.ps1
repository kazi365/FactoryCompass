#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Fixture,
    [string]$Samples='',
    [string]$Blueprints=''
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
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark','BlueprintUpgradeTests' |
    ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
$root=[IO.Path]::GetFullPath($PSScriptRoot)
$scratch=Join-Path $root ('upgrade-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $scratch
$file=Join-Path $scratch "BlueprintUpgradeTests.dll"
try {
    & $csc '/define:FC020,FC030' /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ @refs "/out:$file" @units $sources.ByName['BlueprintUpgrade'] @tests
    if($LASTEXITCODE){throw 'compile blueprint upgrade tests'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    if($Samples){$Samples=(Resolve-Path -LiteralPath $Samples).Path}
    if($Blueprints){$Blueprints=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Blueprints)}
    [ChainTests]::BlueprintUpgradeChecks((Resolve-Path -LiteralPath $Fixture).Path,$Samples,$Blueprints,$scratch)
} finally {
    $target=(Resolve-Path -LiteralPath $scratch).Path
    if([IO.Path]::GetDirectoryName($target) -ne $root -or [IO.Path]::GetFileName($target) -notmatch '^upgrade-[0-9a-f]{32}$'){throw "Unexpected test path"}
    foreach($name in 'BlueprintUpgradeTests.dll','local.txt','local_升级.txt','local_升级_2.txt','local_升级_3.txt'){
        $temp=Join-Path $target $name
        if(Test-Path -LiteralPath $temp){Remove-Item -LiteralPath $temp}
    }
    [IO.Directory]::Delete($target,$false)
}
