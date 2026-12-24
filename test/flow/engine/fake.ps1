# Compile the Unity stand-in and list which engine calls it covers.
param([Parameter(Mandatory)][string]$Source,[Parameter(Mandatory)][string]$Out)
$ErrorActionPreference='Stop'
$refs=@('UnityEngine.CoreModule','UnityEngine.UIModule','UnityEngine.TextRenderingModule','UnityEngine.InputLegacyModule','UnityEngine.PhysicsModule')|ForEach-Object{"$Out\ref\$_.dll"}
$names='netstandard','System.Runtime','System.Collections','System.Linq','System.Console','System.Runtime.InteropServices','System.Runtime.CompilerServices.Unsafe','System.Threading','System.Memory','System.Collections.Concurrent'
$null=New-Item -ItemType Directory -Force "$Out\run"
$dll="$Out\run\FakeUnity.dll"
if(Test-Path -LiteralPath $dll){Remove-Item -LiteralPath $dll}
Add-Type -Path @(Get-ChildItem "$Source\Fake*.cs"|ForEach-Object FullName) -ReferencedAssemblies ($refs+$names) -OutputAssembly $dll -CompilerOptions '-unsafe','-optimize+','-nowarn:CS0436;CS8632;CS1701;CS1702;CS0108;CS8019','-langversion:latest'
$dir="$Out\ref"
[AppDomain]::CurrentDomain.add_AssemblyResolve({param($s,$e) $n=[Reflection.AssemblyName]::new($e.Name).Name;if([IO.File]::Exists("$dir\$n.dll")){[Reflection.Assembly]::LoadFrom("$dir\$n.dll")}}.GetNewClosure())
$a=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($dll))
$calls=foreach($t in $a.GetTypes()){if($t.Name.StartsWith('UnityEngine_')){foreach($m in $t.GetMethods('Public,Static,DeclaredOnly')){"$($t.Name)|$($m.Name)|$($m.GetParameters().Length)"}}}
[IO.File]::WriteAllLines("$Out\impl.txt",[string[]]$calls);"covers $($calls.Count) calls"
