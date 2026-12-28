#requires -Version 7.0
# The recommended first goals, planned with the technology of their phase.
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Fixture,
    [string]$Levels='0,1,2,3,4',
    # The exported technology table, beside the game's files unless given.
    [string]$Techs='',
    # Instead: saves that skipped technologies, planned with other preferences.
    [switch]$Odd,
    # Which of those saves, counted from 0. All of them without it.
    [string]$Cases=''
)
$ErrorActionPreference='Stop'
if(!$Techs){$Techs='GameData','GameData-v3'|ForEach-Object {Join-Path $GameRoot "$_\Techs.json"}|Where-Object {Test-Path -LiteralPath $_}|Select-Object -First 1}
if(!$Techs){throw 'No Techs.json of the exported game data beside the game. Give it with -Techs.'}
# id | those before it | recipes | blueprint limit (function 28) | cost
$table=[string[]]@(Get-Content -LiteralPath $Techs -Raw -Encoding utf8|ConvertFrom-Json|Where-Object {$_.Published -and !$_.IsHiddenTech -and !$_.IsObsolete}|ForEach-Object {
    $at=[Array]::IndexOf([int[]]@($_.UnlockFunctions),28)
    ($_.id,((@($_.PreTechs)+@($_.PreTechsImplicit)) -join ','),(@($_.UnlockRecipes) -join ','),$(if($at -ge 0){[int]$_.UnlockValues[$at]}else{0}),(@($_.Items) -join ',')) -join '|'
})
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$sources=Get-FactorySources
$units=@($sources.Units)+@($sources.ByName.Industry)
$tests='MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark','TechLevels','StarterSetTests','OddTechTests' |
    ForEach-Object {Join-Path $PSScriptRoot "$_.cs"}
$managed=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp' |
    ForEach-Object {"/r:$managed\$_.dll"}
Get-ChildItem -LiteralPath $managed -Filter 'Unity*.dll' -File |
    ForEach-Object {try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$managed\Assembly-CSharp.dll")
$file=Join-Path ([IO.Path]::GetTempPath()) ('FactoryCompass-StarterSet-'+[guid]::NewGuid().ToString('N')+'.dll')
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /define:FC020,FC030 /nologo /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ /warn:4 /warnaserror+ @refs "/out:$file" @units @tests
    if($LASTEXITCODE){throw 'Starter set fixture compilation failed'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    if($Odd){[ChainTests]::OddTechChecks((Resolve-Path -LiteralPath $Fixture).Path,$table,[int[]]@($Cases -split ',' -ne ''));return}
    [ChainTests]::StarterSetChecks((Resolve-Path -LiteralPath $Fixture).Path,[int[]]($Levels -split ','),$table)
} finally {
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
}
