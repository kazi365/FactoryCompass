#requires -Version 7.0
# -ReadPages adds a geometry index for existing native mall exports without altering the .txt files.
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Fixture,
    [Parameter(Mandatory)][string]$Output,
    [string]$Source=(Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'src'),
    [switch]$ReadPages,
    [switch]$RequireSingle
)
$ErrorActionPreference='Stop'
$mg=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp' |
    ForEach-Object {"/r:$mg\$_.dll"}
Get-ChildItem -LiteralPath $mg -Filter 'Unity*.dll'|ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$mg\Assembly-CSharp.dll")
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$sources=Get-FactorySources -Source $Source -AllowMissing
$units=$sources.Units
$defines='FC020,FC030'
if(Select-String -LiteralPath $sources.ByName.TrialFlow -Pattern 'internal bool PassSupply\(' -Quiet){
    $defines+=',FC_SUPPLY_GATE'
}
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark','TopologyChecks' |
    ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
$folder=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if($ReadPages -and !(Test-Path -LiteralPath $folder -PathType Container)){throw 'Missing mall export directory'}
if(!$ReadPages -and (Test-Path -LiteralPath $folder) -and (Get-ChildItem -LiteralPath $folder -Force | Select-Object -First 1)){
    throw 'Use a new directory for each topology audit to avoid stale exports'
}
$null=[IO.Directory]::CreateDirectory($folder)
$file=Join-Path $folder ('topology-'+[guid]::NewGuid().ToString('N')+'.dll')
try {
    & $csc "/define:$defines" /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ @refs "/out:$file" @units @tests
    if($LASTEXITCODE){throw 'compile topology audit'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    [ChainTests]::TopologyChecks((Resolve-Path -LiteralPath $Fixture).Path,$folder,$ReadPages.IsPresent,$RequireSingle.IsPresent)
} finally {
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
}
