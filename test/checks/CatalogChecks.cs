// Compile with the real Blueprints.cs, isolating only the DSP I/O types.
using System;
using System.IO;
using System.Linq;
using FactoryCompass;
static class GameConfig { public static string blueprintFolder; }
enum BlueprintDataIOError { OK }
class TestBuilding { public int recipeId=1, itemId=2001; }
class BlueprintData {
    public int icon0=1;
    public string shortDesc="Fixture",desc="";
    public bool isValid=true;
    public TestBuilding[] buildings={new TestBuilding()};
    public BlueprintDataIOError LoadBlueprintData(string path){return BlueprintDataIOError.OK;}
}
class TestProto { public int[] Results={1}; }
class TestSet { public TestProto Select(int id){return new TestProto();} }
static class LDB { public static TestSet items=new TestSet(),recipes=new TestSet(); }
class Planner { public double FinalCapacity(int id,int recipe,int machine,int count){return 0;} }
static class World {
    public static bool Playing {get{return false;}}
    public static int Limit {get{return 0;}}
    public static bool Known(int r){return true;}
    public static bool Item(int id){return true;}
    public static int Have(int id){return 0;}
    public static bool Fits(int n){return true;}
    public static string Name(int id){return "";}
    public static string Alias(int id){return "";}
    public static string RecipeName(int id){return "";}
}
class CatalogChecks {
    static void Check(bool ok,string what){if(!ok)throw new Exception(what);}
    static void Add(string file){
        var name=Path.Combine(GameConfig.blueprintFolder,file);
        Directory.CreateDirectory(Path.GetDirectoryName(name));File.WriteAllText(name,"fixture");
    }
    public static void Main(string[] args){
        GameConfig.blueprintFolder=args[0];
        string mode=args[1];
        var c=new Catalog();
        c.Scan();
        Check(!c.HasStages&&c.DefaultGroup==0&&c.Unreadable==0&&c.All.Count==0,"nonexistent folder");
        Directory.CreateDirectory(args[0]);c.Scan();
        Check(!c.HasStages&&c.DefaultGroup==0&&c.All.Count==0,"empty folder");
        if(mode!="index")Check(c.Missing==0,"no index must not report missing files");
        Add("ordinary.txt");Add("A/one.TXT");Add("A/Nested/two.txt");Add("B/three.txt");
        Add("00 工业助手定制/规划 01/four.txt");Add("00 工业助手定制外/five.txt");
        Add("A/plan.fcplan");Add("text.txt.bak");
        c.Scan();
        Check(!c.HasStages&&c.DefaultGroup==0&&c.All.Count==6&&c.Unreadable==0,"ordinary files");
        Check(c.Folders.Count==3&&c.Folders["A"]==2,"directory categories");
        Check(c.All.Single(x=>x.Group==Entry.GeneratedGroup).Verified,"only generated folder in My Customs");
        Check(c.All.Count(x=>x.Group==Entry.LocalGroup)==5,"ordinary classification");
        var keys=c.All.Select(e=>e.Key).OrderBy(x=>x).ToArray();
        c.Scan();
        Check(c.All.Count==6&&c.Folders["A"]==2&&keys.SequenceEqual(c.All.Select(e=>e.Key).OrderBy(x=>x)),"repeat scan and favourites");
        if(mode=="index")Check(c.Missing==1,"unmatched dev resource");
        else Check(c.Missing==0,"missing without index");
        Add("sample.txt");c.Scan();
        Check(c.All.Count==7&&c.Missing==0,"deduplication");
        Check(c.HasStages==(mode=="index")&&c.DefaultGroup==(mode=="index"?-1:0),"stage selection");
        File.Delete(Path.Combine(args[0],"sample.txt"));c.Scan();
        Check(!c.HasStages&&c.DefaultGroup==0&&c.Folders.Count==3,"refresh fallback");
        Console.WriteLine("Catalog checks OK: "+mode);
    }
}
