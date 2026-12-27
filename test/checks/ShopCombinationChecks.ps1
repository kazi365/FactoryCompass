#requires -Version 7.0
# Example: pwsh -NoProfile -File test/checks/ShopCombinationChecks.ps1 -GameRoot ... -Fixture ... -Report shops.tsv -Mixed -SixHourProbe
# Use a fresh pwsh process per source tree. ReportOnly is for baseline discovery.
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Fixture,
    [Parameter(Mandatory)][string]$Report,
    [string]$Source=(Join-Path $PSScriptRoot '..\..\src'),
    [ValidateRange(1,100)][int]$Samples=4,
    [int]$Part=0,
    [ValidateRange(1,1000)][int]$Parts=1,
    [switch]$SixHourProbe,
    [switch]$Mixed,
    [switch]$ReportOnly
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$sources=Get-FactorySources -Source $Source -AllowMissing
$units=@($sources.Units)
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark' |
    ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
$managed=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp' |
    ForEach-Object {"/r:$managed\$_.dll"}
Get-ChildItem -LiteralPath $managed -Filter 'Unity*.dll' -File |
    ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$managed\Assembly-CSharp.dll")
$stem=Join-Path ([IO.Path]::GetTempPath()) ('FactoryCompass-Combination-'+[guid]::NewGuid().ToString('N'))
$hostCode=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'ShopCombinationTests.cs.in') -Raw
$defines='/define:FC020,FC030'
if ($Mixed) {$defines+=',SHOP_MIXED'}
try {
    Set-Content -LiteralPath "$stem.cs" -Encoding utf8BOM -Value $hostCode
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" $defines /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ /warn:4 /warnaserror+ @refs "/out:$stem.dll" @units @tests "$stem.cs"
    if ($LASTEXITCODE) {throw 'Combination fixture compilation failed'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$stem.dll"))
    $path=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Report)
    [ChainTests]::ShopCombinations((Resolve-Path -LiteralPath $Fixture).Path,$path,$Samples,[bool]$SixHourProbe,$Part,$Parts)
    $rows=Import-Csv -Delimiter "`t" -LiteralPath $path
    # One sample is the short round, see ShopCombinations.
    $expected=if ($Samples -eq 1) {6+5*3+4*2+9*3} else {15+9*(6*$Samples+3)}
    if ($Mixed) {$expected+=36}
    $expected=[math]::Floor(($expected+$Parts-1-$Part)/$Parts)
    if (@($rows).Count -ne $expected) {throw "Expected $expected combinations, found $(@($rows).Count)"}
    $rows | Group-Object status | Select-Object Name,Count | Format-Table
    # A capacity rejection is a valid outcome only for a random tower request.
    $failed=$rows | Where-Object {
        $_.status -ne 'ok' -and !($_.status -eq 'limit' -and $_.name -like 'random-*' -and $_.mode -in '4','5')
    }
    if (!$ReportOnly -and $failed) {throw "Failed combinations, see $path"}
} finally {
    foreach ($file in "$stem.cs","$stem.dll") {
        if (Test-Path -LiteralPath $file) {Remove-Item -LiteralPath $file}
    }
}
