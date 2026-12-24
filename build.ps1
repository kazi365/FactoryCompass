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
    'mscorlib','System','System.Core','netstandard','Assembly-CSharp','Newtonsoft.Json',
    'UnityEngine','UnityEngine.CoreModule','UnityEngine.UI','UnityEngine.UIModule',
    'UnityEngine.TextRenderingModule','UnityEngine.InputLegacyModule','UnityEngine.IMGUIModule',
    'UnityEngine.ImageConversionModule','UnityEngine.UnityWebRequestModule',
    'UnityEngine.TextCoreFontEngineModule','UnityEngine.TextCoreTextEngineModule','UnityEngine.PhysicsModule'
)
$refs = @($names | ForEach-Object { $lib = Join-Path $managed "$_.dll"; if (Test-Path -LiteralPath $lib) { "/reference:$lib" } })
$refs += '/reference:' + (Join-Path $BepInExCore 'BepInEx.dll')
$harmony = Join-Path $BepInExCore '0Harmony.dll'
if (!(Test-Path -LiteralPath $harmony)) { throw "HarmonyX (0Harmony.dll) not found in $BepInExCore." }
$refs += '/reference:' + $harmony
. (Join-Path $PSScriptRoot 'test\checks\ResolveSources.ps1')
$src = (Get-FactorySources).Files.FullName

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

$refs = @(Get-JsonFacadeReference -Managed $managed) + $refs
& "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /noconfig /nostdlib+ /codepage:65001 /target:library /optimize+ /warn:4 /warnaserror+ "/out:$Destination" @extraArgs @refs @src
if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)" }

if ($Install) {
    if (Get-Process -Name DSPGAME -ErrorAction SilentlyContinue) { throw 'Exit DSPGAME before installing.' }
    $rel = 'BepInEx\plugins\FactoryCompass\FactoryCompass.dll'
    $target = Join-Path $GameRoot $rel
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
    $record = Join-Path $PSScriptRoot 'installed.json'
    $rows = @()
    if (Test-Path -LiteralPath $record) {
        $rows = @(Get-Content -LiteralPath $record -Raw -Encoding UTF8 | ConvertFrom-Json |
            Where-Object { $_.path.Replace('/','\') -ne $rel })
    }
    $hash = (Get-FileHash -LiteralPath $Destination -Algorithm SHA256).Hash
    $rows += [pscustomobject]@{path=$rel;sha=$hash}
    $id = [guid]::NewGuid().ToString('N')
    $temp = "$target.$id.tmp"
    $tempRecord = "$record.$id.tmp"
    try {
        ConvertTo-Json -InputObject $rows | Set-Content -LiteralPath $tempRecord -Encoding UTF8
        Copy-Item -LiteralPath $Destination -Destination $temp
        if ((Get-FileHash -LiteralPath $temp).Hash -ne $hash) { throw 'Plugin copy failed verification' }
        if ([IO.File]::Exists($target)) { [IO.File]::Replace($temp,$target,"$target.previous") }
        else { [IO.File]::Move($temp,$target) }
        if ((Get-FileHash -LiteralPath $target).Hash -ne $hash) { throw 'Installed plugin hash mismatch' }
        if ([IO.File]::Exists($record)) { [IO.File]::Replace($tempRecord,$record,"$record.previous") }
        else { [IO.File]::Move($tempRecord,$record) }
    } finally {
        if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
        if ([IO.File]::Exists($tempRecord)) { [IO.File]::Delete($tempRecord) }
    }
}
Get-Item -LiteralPath $Destination | Select-Object -Property Name, Length
