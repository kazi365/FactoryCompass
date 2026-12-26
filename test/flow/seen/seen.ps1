# Compile the recorder once per change. With -Dll, write the marks of the methods in that file to -Out.
param([Parameter(Mandatory)][string]$Bin,[string]$Managed='',[string]$Stubs='',[string]$Dll='',[string]$Out='')
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.Encoding]::UTF8
$source=Join-Path $PSScriptRoot 'Seen.cs'
$key=(Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.Substring(0,16)
$tool="$Bin\seen-$key.dll"
$null=New-Item -ItemType Directory -Force $Bin
if(!(Test-Path -LiteralPath $tool)){
    Add-Type -Path $source -OutputAssembly "$tool.$PID" -CompilerOptions '-optimize+'
    Move-Item -Force "$tool.$PID" $tool
}
if($Dll){
    foreach($at in $Stubs,$Managed){Get-ChildItem -LiteralPath $at -Filter '*.dll'|Where-Object{$_.Name -match '^(Unity|Assembly-CSharp|BepInEx|0Harmony)'}|ForEach-Object{try{$null=[Reflection.Assembly]::LoadFrom($_.FullName)}catch{}}}
    $null=[Reflection.Assembly]::LoadFrom($tool)
    [Marks]::Write($Dll,$Out)
}
"TOOL $tool"
