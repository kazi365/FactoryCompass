#requires -Version 7.0
param([Parameter(Mandatory)][string]$GameRoot)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$sources=Get-FactorySources
$managed=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp' | ForEach-Object {"/r:$managed\$_.dll"}
Get-ChildItem -LiteralPath $managed -Filter 'Unity*.dll' -File | ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$managed\Assembly-CSharp.dll")
$file=Join-Path ([IO.Path]::GetTempPath()) ('FactoryCompass-Site-'+[guid]::NewGuid().ToString('N')+'.dll')
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ @refs "/out:$file" `
        @($sources.Units) (Join-Path $PSScriptRoot '..\..\src\Monitor\SiteSearch.cs') (Join-Path $PSScriptRoot '..\..\src\Monitor\SiteGround.cs') (Join-Path $PSScriptRoot '..\..\src\Monitor\TerrainCopy.cs') `
        (Join-Path $PSScriptRoot '..\..\src\UI\World\GlobeFrame.cs') (Join-Path $PSScriptRoot 'SiteSearchTests.cs') (Join-Path $PSScriptRoot 'SiteMapTests.cs')
    if ($LASTEXITCODE) {throw 'Site search fixture compilation failed'}
    $built=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    foreach ($name in 'SiteSearchTests','SiteMapTests') {
        try {$built.GetType("FactoryCompass.$name").GetMethod("Run").Invoke($null,@())} catch {throw "$name failed: $($_.Exception.GetBaseException())"}
    }
} finally {
    if (Test-Path -LiteralPath $file) {Remove-Item -LiteralPath $file}
}
