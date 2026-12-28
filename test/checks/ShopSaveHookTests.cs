using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;

namespace FactoryCompass {
    // No game instance or real save path. The installed HarmonyX patches this
    // process's surrogate methods with the plugin's actual hook definitions.
    static class GameSave {
        public const string AutoSaveTmp="tmp",AutoSave0="zero";
        public static bool AllowRecursive {get{return false;}}
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool LoadCurrentGame(string saveName){return saveName!="failure";}
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool SaveCurrentGame(string saveName){return saveName!="failure";}
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool AutoSave(){return SaveCurrentGame(AutoSaveTmp);}
    }
    static class CommonUtils {
        internal static string ValidFileName(string s){return s;}
        internal static string ValidPathedFileName(string s){return s;}
    }
    static class GameMain {
        internal class Data {
            internal Data gameDesc {get{return this;}}
            internal DateTime creationTime=new DateTime(42);
            internal int galaxySeed=17;
        }
        internal static Data data=new Data();
    }
    static class PlanSpec {internal static string Hash(string s){return s;}}
    static class ShopArchive {
        internal static string Saved,Rotated;
        internal static bool RejectStage;
        internal static string Slot(string root,long created,int seed,string name,Func<string,string> hash){return name;}
        internal static string Source(string root,long created,int seed,string name,Func<string,string> hash){return null;}
        internal static void Save(string path,IEnumerable<int> entries){
            if(path=="readonly"||RejectStage&&path==GameSave.AutoSaveTmp)throw new IOException("read-only test");
            Saved=path;
        }
        internal static void Rotate(string root,long created,int seed,string stage){Rotated=stage;}
    }
    public sealed partial class Assistant {
        const string SiteRoot="";
        readonly Dictionary<int,int> shops=new Dictionary<int,int>();
        WeakReference siteSession;
        bool siteReadFailed;
        bool rejectLoad;
        string card,restored,turned;
        partial void ReadFollowTick(){card=null;}
        partial void SaveFollow(string name){card=name;}
        partial void RotateFollow(bool success){if(success)turned=card;}
        partial void RestoreFollow(string name){restored=name;}
        int warnings,checks;
        void SiteWarning(string msg){warnings++;Console.WriteLine(msg);}
        void SiteInfo(string msg){Console.WriteLine(msg);}
        void StopWatchingBuild(){
            if(rejectLoad)throw new IOException("test failure on load");
            siteSession=null;
        }
        void OpenSiteSession(string path){siteSession=new WeakReference(GameMain.data);}
        void Check(bool condition,string label){
            if(!condition)throw new Exception(label);
            checks++;
        }
        void Exercise(){
            InstallSiteHooks();
            Check(sitePatches!=null,"install");
            Check(GameSave.LoadCurrentGame("A")&&loadedSlot=="A","load argument");
            Check(!GameSave.LoadCurrentGame("failure")&&loadedSlot=="A","failed load ignored");
            Check(GameSave.SaveCurrentGame("B")&&ShopArchive.Saved=="B","save as argument");
            Check(!GameSave.SaveCurrentGame("failure")&&ShopArchive.Saved=="B","failed save ignored");
            Check(GameSave.AutoSave()&&ShopArchive.Saved=="tmp"&&ShopArchive.Rotated=="tmp","outer autosave follows inner save");
            Check(GameSave.SaveCurrentGame("readonly")&&warnings==1,"plugin IO failure preserves true");
            Check(restored=="A"&&turned=="tmp"&&card=="readonly","construction snapshots follow successful game slots");
            rejectLoad=true;
            Check(GameSave.LoadCurrentGame("C")&&warnings==2,"postfix load failure preserves true");
            ShopArchive.RejectStage=true;
            Check(GameSave.AutoSave()&&ShopArchive.Rotated==null&&warnings==4,"failed plugin stage still rotates with game");
            ShopArchive.RejectStage=false;
            Check(GameSave.AutoSave()&&ShopArchive.Rotated=="tmp"&&warnings==4,"next autosave commits new snapshot");
            RemoveSiteHooks();
            Check(GameSave.SaveCurrentGame("D")&&ShopArchive.Saved=="tmp"&&warnings==4,"unpatch");
            Console.WriteLine("HarmonyX save hooks OK, "+checks+" checks on surrogate methods.");
        }
        public static int Main(){
            try{new Assistant().Exercise();return 0;}
            catch(Exception ex){Console.Error.WriteLine(ex.Message);return 1;}
        }
    }
}
