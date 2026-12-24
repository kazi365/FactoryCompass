// Signature-only stand-in for BepInEx 5.4.23.5. Compile check only, never shipped or loaded by a game.
using System;
using UnityEngine;
[assembly: System.Reflection.AssemblyVersion("5.4.23.5")]
namespace BepInEx.Logging {
    public class ManualLogSource {
        public void LogInfo(object data){} public void LogWarning(object data){} public void LogError(object data){}
    }
}
namespace BepInEx.Configuration {
    public abstract class ConfigEntryBase {}
    public sealed class ConfigEntry<T>:ConfigEntryBase { public T Value{get;set;} }
    public abstract class AcceptableValueBase {}
    public class ConfigDescription { public ConfigDescription(string description,AcceptableValueBase acceptableValues=null,params object[] tags){} }
    public class ConfigFile {
        public ConfigEntry<T> Bind<T>(string section,string key,T defaultValue,string description){return null;}
        public ConfigEntry<T> Bind<T>(string section,string key,T defaultValue,ConfigDescription configDescription=null){return null;}
        public void Save(){}
    }
}
namespace BepInEx {
    public abstract class BaseUnityPlugin:MonoBehaviour {
        protected Logging.ManualLogSource Logger{get{return null;}}
        public Configuration.ConfigFile Config{get{return null;}}
    }
    [AttributeUsage(AttributeTargets.Class)] public class BepInPlugin:Attribute { public BepInPlugin(string GUID,string Name,string Version){} }
    [AttributeUsage(AttributeTargets.Class,AllowMultiple=true)] public class BepInProcess:Attribute { public BepInProcess(string ProcessName){} }
    public static class Paths { public static string ConfigPath{get{return "";}} }
}
