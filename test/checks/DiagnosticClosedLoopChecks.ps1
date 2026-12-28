#requires -Version 7.0
param(
    [string]$GameRoot = 'C:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program',
    [string]$Output = (Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'build\diagnostics')
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$mg=Join-Path (Resolve-Path -LiteralPath $GameRoot).Path 'DSPGAME_Data\Managed'
$null=New-Item -ItemType Directory -Force -Path $Output
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp'|ForEach-Object {"/r:$mg\$_.dll"}
Get-ChildItem -LiteralPath $mg -Filter 'Unity*.dll' | ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$mg\Assembly-CSharp.dll")
# Include the actual read-only cycle sampler without its Unity panel.
$accept=Get-Content -LiteralPath "$root\src\Simulation\Acceptance.cs" -Raw -Encoding utf8
$end=$accept.IndexOf('public sealed partial class Assistant',[StringComparison]::Ordinal)
if ($end -le 0){throw 'Cannot find the Acceptance sampler'}
Set-Content -LiteralPath "$Output\Acceptance.cs" -Value ($accept.Substring(0,$end)+'}') -Encoding utf8
$files=@("$root\src\Core\GameIds.cs","$root\src\Core\PlanSpec.cs","$root\src\Monitor\DiagnosticClosedLoop.cs","$root\src\Monitor\Diagnostics.cs",
    "$root\src\Monitor\DiagnosticPriority.cs","$root\src\Monitor\FactoryLocations.cs","$root\src\Monitor\PlacedSites.cs",
    "$root\src\Monitor\ShopSites.cs","$root\src\Monitor\ShopSaveSession.cs","$root\src\Monitor\ShopStock.cs","$root\src\Monitor\ShopFinder.cs","$root\src\Monitor\ShopIndex.cs","$root\src\Monitor\LocationGroups.cs","$root\src\Monitor\MarkerView.cs",
    "$PSScriptRoot\FactoryLocatorTests.cs","$PSScriptRoot\ShopFinderTests.cs",
    "$Output\Acceptance.cs","$PSScriptRoot\DiagnosticClosedLoopTests.cs")
& $csc /nologo /codepage:65001 /warnaserror+ /noconfig /nostdlib+ /target:library "/out:$Output\Diagnostics.dll" @refs @files
if ($LASTEXITCODE){throw 'Could not compile the diagnosis fixture'}
$null=[Reflection.Assembly]::LoadFrom("$Output\Diagnostics.dll")
[FactoryCompass.DiagnosticClosedLoopTests]::Run()
