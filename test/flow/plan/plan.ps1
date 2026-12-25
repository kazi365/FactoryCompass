# Compile the planner once per change; plan one order when one is given.
param([Parameter(Mandatory)][string]$Tree,[Parameter(Mandatory)][string]$Managed,[Parameter(Mandatory)][string]$Fixture,[Parameter(Mandatory)][string]$Bin,[string]$Order='',[string]$Out='')
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.Encoding]::UTF8
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='mscorlib','System','System.Core','netstandard','UnityEngine.CoreModule','Assembly-CSharp'|ForEach-Object{"/r:$Managed\$_.dll"}
$test=Join-Path $Tree 'test\checks'
if(!(Test-Path (Join-Path $test 'ResolveSources.ps1'))){$test=Join-Path $Tree 'test'}  # up to 0.4.4 they lay there
. (Join-Path $test 'ResolveSources.ps1')
$sources=Get-FactorySources
$units=@($sources.Units)+@($sources.ByName['PowerPlant'])+@('MallTests','BusTests','ChainTests','OutputTests','NetworkTests','Benchmark'|ForEach-Object{Join-Path $test "$_.cs"})+@((Join-Path $PSScriptRoot '..\..\checks\TechLevels.cs'),(Join-Path $PSScriptRoot 'Sheets.cs'))
$text=($units|ForEach-Object{[IO.File]::ReadAllText($_)}) -join "`n"
$key=[BitConverter]::ToString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($text))).Replace('-','').Substring(0,16)
$dll="$Bin\plan-$key.dll"
$null=New-Item -ItemType Directory -Force $Bin
$gate=[Threading.Mutex]::new($false,"flow-plan-$key");$null=$gate.WaitOne()
try{
    if(!(Test-Path -LiteralPath $dll)){
        & $csc '/define:FC020,FC030' /nologo /utf8output /codepage:65001 /noconfig /nostdlib+ /target:library /optimize+ @refs "/out:$dll.part" @units|Where-Object{$_ -match 'error'}
        if($LASTEXITCODE){exit 1}
        Move-Item -Force "$dll.part" $dll
    }
}finally{$gate.ReleaseMutex()}
if(!$Order){'compiled';exit 0}
Get-ChildItem -LiteralPath $Managed -Filter 'Unity*.dll'|ForEach-Object{try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}
$null=[Reflection.Assembly]::LoadFrom("$Managed\Assembly-CSharp.dll")
$null=[Reflection.Assembly]::LoadFrom($dll)
[ChainTests]::Sheets($Fixture,$Order,$Out)
