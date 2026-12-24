#requires -Version 7.0
param([string]$GameRoot='C:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program')
$ErrorActionPreference='Stop'
$core=Join-Path $GameRoot 'BepInEx\core'
$root=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
# Check the installed game's signatures and autosave call graph without invoking them.
$null=[Reflection.Assembly]::LoadFrom((Join-Path $core 'Mono.Cecil.dll'))
$game=[Mono.Cecil.ModuleDefinition]::ReadModule((Join-Path $GameRoot 'DSPGAME_Data\Managed\Assembly-CSharp.dll'))
try {
    $methods=$game.GetType('GameSave').Methods
    foreach($name in 'LoadCurrentGame','SaveCurrentGame','AutoSave','AutoSaveAfterErrored','SaveAsLastExit'){
        $argsText=if($name.EndsWith('CurrentGame')){'System.String'}else{''}
        $matchesForMethod=@($methods | Where-Object { $_.IsStatic -and $_.FullName -eq "System.Boolean GameSave::${name}($argsText)" })
        if($matchesForMethod.Count -ne 1){throw "Missing signature $name"}
        $body=$matchesForMethod[0].Body.Instructions
        if(!$argsText -and !($body.Operand -match 'GameSave::SaveCurrentGame\(System.String\)')){throw "Unexpected call graph $name"}
        if($name -eq 'AutoSave' -and !($body.Operand -match 'GameSave::AutoSaveTmp')){throw 'Unexpected autosave staging'}
    }
    'GameSave signatures and wrappers verified from assembly metadata.'
} finally { $game.Dispose() }

$probe=Join-Path ([IO.Path]::GetTempPath()) ('FactoryCompass-hooks-'+[Guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $probe
$libs='Mono.Cecil.dll','MonoMod.Utils.dll','MonoMod.RuntimeDetour.dll','0Harmony.dll'
$program=Join-Path $probe 'Test.exe'
try {
    foreach($file in $libs){Copy-Item -LiteralPath (Join-Path $core $file) -Destination $probe}
    $files=@("$root\src\Monitor\ShopSaveHooks.cs","$root\src\Monitor\ShopSaveSession.cs","$PSScriptRoot\ShopSaveHookTests.cs")
    & "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /codepage:65001 /warn:4 /warnaserror+ "/out:$program" "/r:$probe\0Harmony.dll" @files
    if($LASTEXITCODE){throw 'Hook fixture compilation failed'}
    & $program
    if($LASTEXITCODE){throw 'HarmonyX hook verification failed'}
} finally {
    foreach($file in $libs+@('Test.exe')){
        $path=Join-Path $probe $file
        if(Test-Path -LiteralPath $path){Remove-Item -LiteralPath $path}
    }
    [IO.Directory]::Delete($probe)
}
