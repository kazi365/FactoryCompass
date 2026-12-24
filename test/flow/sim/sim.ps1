# Compile the simulator once per change and run one scene of it.
param(
    [Parameter(Mandatory)][string]$Managed,[Parameter(Mandatory)][string]$Engine,[Parameter(Mandatory)][string]$Data,[Parameter(Mandatory)][string]$Bin,
    [string]$Call='Plan',[string]$Arg1='',[string]$Arg2='',[string]$Arg3=''
)
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.Encoding]::UTF8
$env:SIM_DATA=$Data;$env:SIM_ENGINE=$Engine;$env:SIM_GAME=Split-Path -Parent $Managed
Add-Type -TypeDefinition @'
using System;using System.IO;using System.Reflection;
public static class Find { public static string[] Dirs;
    public static void On(){AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{var n=new AssemblyName(e.Name);if(n.Name.EndsWith(".resources"))return null;
        foreach(var d in Dirs){var f=Path.Combine(d,n.Name+".dll");if(File.Exists(f))return Assembly.LoadFrom(f);}return null;};}
}
'@
[Find]::Dirs=@("$Engine\run",$Managed);[Find]::On()
$refs='UnityEngine.CoreModule','UnityEngine.PhysicsModule','Assembly-CSharp','FakeUnity'|ForEach-Object{"$Engine\run\$_.dll"}
foreach($r in $refs){$null=[Reflection.Assembly]::LoadFrom($r)}
$src=@(Get-ChildItem "$PSScriptRoot\*.cs"|ForEach-Object FullName)
$text=(($src|ForEach-Object{[IO.File]::ReadAllText($_)}) -join "`n")+(Get-Item "$Engine\run\FakeUnity.dll").LastWriteTimeUtc.Ticks
$key=[BitConverter]::ToString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($text))).Replace('-','').Substring(0,16)
$dll="$Bin\sim-$key.dll"
if(!(Test-Path -LiteralPath $dll)){
    $null=New-Item -ItemType Directory -Force $Bin
    $gate=[Threading.Mutex]::new($false,"flow-sim-$key");$null=$gate.WaitOne()
    try{
        if(!(Test-Path -LiteralPath $dll)){
            $names='netstandard','System.IO.MemoryMappedFiles','System.Reflection.Metadata','System.Collections.Immutable','System.Runtime','System.Collections','System.Linq','System.Console','System.Threading','System.Threading.Thread','System.Threading.Tasks.Parallel','System.Collections.Concurrent','System.Threading.Tasks','System.Text.Json','System.Runtime.Extensions','System.Memory','System.Text.RegularExpressions','System.Text.Encoding.Extensions','System.Text.Encodings.Web','mscorlib','System.Core','System.Runtime.InteropServices'
            $bad=$null;$part="$dll.$PID"
            try{Add-Type -Path $src -OutputAssembly $part -ReferencedAssemblies ($refs+$names) -CompilerOptions '-unsafe','-optimize+','-debug:embedded','-nowarn:CS0436;CS8632;CS1701;CS1702;CS0108;CS8019;CS0219;SYSLIB0050','-langversion:latest' -ErrorVariable bad -ErrorAction SilentlyContinue}catch{}
            if($bad){$bad|ForEach-Object{"$($_.Exception.Message)"}|Select-Object -First 12;exit 1}
            Move-Item -Force $part $dll
        }
    }finally{$gate.ReleaseMutex()}
}
$null=[Reflection.Assembly]::LoadFrom($dll)
try{[Scene]::$Call($Arg1,$Arg2,$Arg3)}catch{
    $x=$_.Exception;while($x.InnerException){$x=$x.InnerException}
    "FAILED $($x.GetType().Name) $($x.Message)";($x.StackTrace -split "`n"|Select-Object -First 16) -join "`n";exit 1
}
