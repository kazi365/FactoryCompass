// Signature-only stand-in for HarmonyX as shipped with BepInEx 5. Compile check only.
using System;
using System.Reflection;
[assembly: System.Reflection.AssemblyVersion("2.9.0.0")]
namespace HarmonyLib {
    public class HarmonyMethod { public HarmonyMethod(){} public HarmonyMethod(MethodInfo method){} }
    public class Harmony {
        public Harmony(string id){}
        public MethodInfo Patch(MethodBase original,HarmonyMethod prefix=null,HarmonyMethod postfix=null,HarmonyMethod transpiler=null,HarmonyMethod finalizer=null,HarmonyMethod ilmanipulator=null){return null;}
        public void UnpatchSelf(){}
    }
    public static class AccessTools { public static MethodInfo DeclaredMethod(Type type,string name,Type[] parameters=null,Type[] generics=null){return null;} }
}
