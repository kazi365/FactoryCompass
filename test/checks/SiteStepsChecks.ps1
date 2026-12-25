#requires -Version 7.0
# The follow-up of a new building site: what it reads off the fresh sites and
# which steps the player sees, and where labels go on screen. Uses the game's own part and connection pools.
param(
    [string]$GameRoot = 'C:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program',
    [string]$Output = (Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'build\site-steps')
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$mg=Join-Path (Resolve-Path -LiteralPath $GameRoot).Path 'DSPGAME_Data\Managed'
$null=New-Item -ItemType Directory -Force -Path $Output
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp'|ForEach-Object {"/r:$mg\$_.dll"}
Get-ChildItem -LiteralPath $mg -Filter 'Unity*.dll' | ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$mg\Assembly-CSharp.dll")
. "$PSScriptRoot\ResolveSources.ps1"
$files=@((Get-FactorySources).Units)+@("$root\src\Monitor\DiagnosticClosedLoop.cs","$root\src\Monitor\SiteSteps.cs","$root\src\Monitor\SiteWatch.cs","$root\src\Monitor\TagLayout.cs","$root\src\Monitor\MarkerView.cs",
    "$PSScriptRoot\SiteStepsTests.cs")
& $csc /nologo /codepage:65001 /warnaserror+ /noconfig /nostdlib+ /target:library "/out:$Output\SiteSteps.dll" @refs @files
if ($LASTEXITCODE){throw 'Could not compile the site follow-up fixture'}
$null=[Reflection.Assembly]::LoadFrom("$Output\SiteSteps.dll")
[FactoryCompass.SiteStepsTests]::Run()
