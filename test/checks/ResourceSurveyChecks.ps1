#requires -Version 7.0
param([Parameter(Mandatory)][string]$GameRoot)
$ErrorActionPreference='Stop'
$mg=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp' | ForEach-Object {"/r:$mg\$_.dll"}
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$sources=Get-FactorySources
$units=$sources.ByName.ResourceSurvey,$sources.ByName.ResourceSurveyLive,(Join-Path $PSScriptRoot 'ResourceSurveyTests.cs')
$file=Join-Path $PSScriptRoot "ResourceSurveyTests-$PID.dll"
if(Test-Path -LiteralPath $file){throw "Test output already exists: $file"}
try {
    & $csc /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ /warn:4 /warnaserror+ @refs "/out:$file" @units
    if($LASTEXITCODE){throw 'compile resource survey tests'}
    $null=[Reflection.Assembly]::LoadFrom("$mg\UnityEngine.CoreModule.dll")
    $null=[Reflection.Assembly]::LoadFrom("$mg\Assembly-CSharp.dll")
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    [ResourceSurveyTests]::Run()
} finally {
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
}
