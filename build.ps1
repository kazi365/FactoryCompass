param(
    [string]$GameRoot = 'C:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program',
    [string]$BepInExCore = '',
    [string]$Destination = '',
    [switch]$Public,
    [switch]$Thunderstore,
    [switch]$Install
)
$ErrorActionPreference = 'Stop'
$managed = Join-Path $GameRoot 'DSPGAME_Data\Managed'
if (!(Test-Path -LiteralPath $managed)) {
    throw "Game Managed folder not found: $managed. Pass -GameRoot <your DSP install folder>."
}
if (!$BepInExCore) { $BepInExCore = Join-Path $PSScriptRoot 'loader\BepInEx\core' }
if (!(Test-Path -LiteralPath $BepInExCore)) { $BepInExCore = Join-Path $GameRoot 'BepInEx\core' }
if (!(Test-Path -LiteralPath (Join-Path $BepInExCore 'BepInEx.dll'))) {
    throw "BepInEx.dll not found in $BepInExCore. Pass -BepInExCore <path>."
}
if (!$Destination) {
    $relative = if ($Thunderstore) { 'build\thunderstore\FactoryCompass.dll' } elseif ($Public) { 'build\public\FactoryCompass.dll' } else { 'build\FactoryCompass.dll' }
    $Destination = Join-Path $PSScriptRoot $relative
}
$Destination = [IO.Path]::GetFullPath($Destination)
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Destination)) | Out-Null

$names = @(
    'mscorlib','System','System.Core','netstandard','Assembly-CSharp',
    'UnityEngine','UnityEngine.CoreModule','UnityEngine.UI','UnityEngine.UIModule',
    'UnityEngine.TextRenderingModule','UnityEngine.InputLegacyModule','UnityEngine.IMGUIModule',
    'UnityEngine.ImageConversionModule','UnityEngine.UnityWebRequestModule',
    'UnityEngine.TextCoreFontEngineModule','UnityEngine.TextCoreTextEngineModule'
)
$refs = @($names | ForEach-Object { $lib = Join-Path $managed "$_.dll"; if (Test-Path -LiteralPath $lib) { "/reference:$lib" } })
$refs += '/reference:' + (Join-Path $BepInExCore 'BepInEx.dll')
$src = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter *.cs | ForEach-Object FullName)

$extraArgs = @()
if ($Public -or $Thunderstore) {
    $extraArgs += '/define:PUBLIC_RELEASE'
} else {
    $index = Join-Path $PSScriptRoot 'build\index.tsv'
    if (Test-Path -LiteralPath $index) {
        $extraArgs += "/resource:$index,FactoryCompass.Catalog"
    } else {
        $extraArgs += '/define:PUBLIC_RELEASE'
    }
}
if ($Thunderstore) {
    $extraArgs += '/define:THUNDERSTORE_BUILD'
}

& "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /noconfig /nostdlib+ /codepage:65001 /target:library /optimize+ /warn:4 "/out:$Destination" @extraArgs @refs @src
if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)" }

if ($Install) {
    $targetDir = Join-Path $GameRoot 'BepInEx\plugins\FactoryCompass'
    [IO.Directory]::CreateDirectory($targetDir) | Out-Null
    Copy-Item -LiteralPath $Destination -Destination (Join-Path $targetDir 'FactoryCompass.dll') -Force
}
Get-Item -LiteralPath $Destination | Select-Object -Property Name, Length