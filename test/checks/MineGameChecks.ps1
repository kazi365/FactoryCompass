#requires -Version 7.0
# Mining fields of real planets, checked by the game's own paste tool. Needs
# the engine that `flow.py` builds, so run a flow once before.
param([Parameter(Mandatory)][string]$GameRoot,[string]$Fixture=$env:FC_FIXTURE,[string]$Build,[string]$Scene,[string]$Seeds='11,12,13,14',[int]$Fields=20,[ValidateSet('Fields','Work','Wire','Lines','Haul','Near','Rules','Batch','Deploy','Rings')][string]$Part='Fields',[double]$Speed=1)
$ErrorActionPreference='Stop'
$PSStyle.OutputRendering='PlainText'
[Console]::OutputEncoding=[Text.Encoding]::UTF8
$root=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if(!$Build){$Build=Join-Path $root 'build\flow'}
if(!$Scene){$Scene=Join-Path $root 'test\flow\sim\sim.ps1'} # the flow checks a copy of the code without itself
$engine=Join-Path $Build 'engine';$bin=Join-Path $Build 'bin'
if(!(Test-Path "$engine\run\FakeUnity.dll")){throw "No engine in $engine, run flow.py quick first"}
$managed=Join-Path $GameRoot 'DSPGAME_Data\Managed'
$env:SIM_DATA=$Fixture;$env:SIM_ENGINE=$engine;$env:SIM_GAME=Split-Path -Parent $managed
$text=& $Scene -Managed $managed -Engine $engine -Data $Fixture -Bin $bin -Call Ready
if($LASTEXITCODE){throw ($text -join "`n")}
$sim=[AppDomain]::CurrentDomain.GetAssemblies()|Where-Object{!$_.IsDynamic -and $_.Location -like '*\sim-*.dll'}|Select-Object -Last 1
$names='netstandard','System.Runtime','System.Collections','System.Linq','System.Console','System.Threading','System.Threading.Thread','System.Threading.ThreadPool','System.Runtime.Extensions','mscorlib','System.Core','System.Diagnostics.Process'
$refs=@('UnityEngine.CoreModule','UnityEngine.PhysicsModule','Assembly-CSharp','FakeUnity'|ForEach-Object{"$engine\run\$_.dll"})+$sim.Location+$names
$src=@('MineField','MineSearch','MineLines','MineRoute','MinePower','TerrainCopy','ResourceSurvey'|ForEach-Object{"$root\src\Monitor\$_.cs"})+"$root\src\Core\Workers.cs"+"$PSScriptRoot\MineGameTests.cs"
$bad=$null
try{Add-Type -Path $src -ReferencedAssemblies $refs -CompilerOptions '-optimize+','-nowarn:CS9236','-nowarn:CS0436;CS8632;CS1701;CS1702;CS0108;CS8019;CS0219;CS0649;SYSLIB0050','-langversion:latest' -ErrorVariable bad -ErrorAction SilentlyContinue}catch{}
if($bad){throw (($bad|ForEach-Object{($_.Exception.Message -split "`n")[0]}|Select-Object -First 12) -join "`n")}
try{if($Part -eq 'Work'){[MineGameTests]::Work($Seeds)}elseif($Part -eq 'Wire'){[MineGameTests]::Wire($Seeds)}elseif($Part -eq 'Lines'){[MineGameTests]::Lines($Seeds,$Fields)}elseif($Part -eq 'Rules'){[MineGameTests]::Rules($Seeds)}elseif($Part -eq 'Near'){[MineGameTests]::Near($Seeds)}elseif($Part -eq 'Rings'){[MineGameTests]::Rings($Seeds,$Fields)}elseif($Part -eq 'Deploy'){[MineGameTests]::Deploy($Seeds,$Fields)}elseif($Part -eq 'Batch'){[MineGameTests]::Batch($Seeds)}elseif($Part -eq 'Haul'){[MineGameTests]::Haul($Seeds,$Speed)}else{[MineGameTests]::Run($Seeds,$Fields)}}catch{
    $x=$_.Exception;while($x.InnerException){$x=$x.InnerException}
    throw "Mining fields failed: $($x.Message)`n$(($x.StackTrace -split "`n"|Select-Object -First 8) -join "`n")"
}
