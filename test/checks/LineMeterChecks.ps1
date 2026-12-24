#requires -Version 7.0
# Offline, synthetic recipe counters. Run from a fresh pwsh session with
# -GameRoot pointing to the folder containing DSPGAME_Data. No game launch.
param(
    [string]$GameRoot = 'C:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program',
    [string]$Output = (Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'build\line-meter')
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$managed = (Resolve-Path -LiteralPath (Join-Path $GameRoot 'DSPGAME_Data\Managed')).Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs = 'mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp' |
    ForEach-Object { "/r:$managed\$_.dll" }
Get-ChildItem -LiteralPath $managed -Filter 'Unity*.dll' -File | ForEach-Object {
    try { $null = [Reflection.Assembly]::LoadFrom($_.FullName) } catch [BadImageFormatException] { }
}
$null = [Reflection.Assembly]::LoadFrom("$managed\Assembly-CSharp.dll")

# This compiles the unmodified sampler, with the same diagnostic rules that
# run in the plugin. The Unity window starts at the next top-level class.
$source = Get-Content -LiteralPath "$root\src\Simulation\Acceptance.cs" -Raw -Encoding utf8
$end = $source.IndexOf('public sealed partial class Assistant',[StringComparison]::Ordinal)
if ($end -le 0) { throw 'Cannot locate the Acceptance sampler' }

# A fresh folder and assembly name keep simultaneous checks independent.
$name = 'LineMeter_' + [guid]::NewGuid().ToString('N')
$folder = (New-Item -ItemType Directory -Path (Join-Path $Output $name)).FullName
$slice = Join-Path $folder 'Acceptance.cs'
$assembly = Join-Path $folder "$name.dll"
try {
    Set-Content -LiteralPath $slice -Value ($source.Substring(0,$end)+'}') -Encoding utf8
    $files = @("$root\src\Core\GameIds.cs", "$root\src\Monitor\DiagnosticClosedLoop.cs",
        "$root\src\Monitor\Diagnostics.cs", "$root\src\Monitor\DiagnosticPriority.cs",
        $slice, "$PSScriptRoot\LineMeterTests.cs")
    & $csc /nologo /codepage:65001 /warnaserror+ /noconfig /nostdlib+ /target:library "/out:$assembly" @refs @files
    if ($LASTEXITCODE) { throw "Line meter compilation failed ($LASTEXITCODE)" }
    $test = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($assembly))
    $test.GetType('FactoryCompass.LineMeterTests',$true).GetMethod('Run').Invoke($null,$null)
} finally {
    foreach ($item in @($assembly,$slice)) {
        if (Test-Path -LiteralPath $item) { Remove-Item -LiteralPath $item -Force }
    }
    [IO.Directory]::Delete($folder)
}
