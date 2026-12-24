// A real star cluster from its seed number: planets, ground, veins and plants, made by the game's own generator.
using System;using System.Collections.Generic;using System.Diagnostics;using System.IO;using System.Linq;using UnityEngine;
public static class Ground {
    public static GameDesc Desc(int seed,int stars,float resources){var d=new GameDesc();d.SetForNewGame(UniverseGen.algoVersion,seed,stars,1,resources);d.isSandboxMode=false;d.isPeaceMode=true;World.Put(typeof(DSPGame),"GameDesc",d);return d;}
    // the steps of PlanetModelingManager.PlanetComputeThreadMain
    public static void Make(PlanetData p){
        var a=PlanetModelingManager.Algorithm(p);p.data=new PlanetRawData(p.precision);p.modData=p.data.InitModData(p.modData);p.data.CalcVerts();p.aux=new PlanetAuxData(p);
        a.GenerateTerrain(p.mod_x,p.mod_y);a.CalcWaterPercent();p.data.vegeCursor=1;p.data.veinCursor=1;
        if(p.type!=EPlanetType.Gas){a.GenerateVegetables();a.GenerateVeins();}
        p.SummarizeVeinGroups();p.GenBirthPoints();
    }
    // metres above sea level
    /// <summary>A direction from latitude and longitude in degrees, north and east positive.</summary>
    public static Vector3 At(double lat,double lng){lat*=Math.PI/180;lng*=Math.PI/180;return new Vector3((float)(Math.Cos(lat)*Math.Sin(lng)),(float)Math.Sin(lat),(float)(-Math.Cos(lat)*Math.Cos(lng)));}
    public static float Height(PlanetData p,Vector3 at)=>p.data.QueryHeight(at)-p.realRadius;
}
public static partial class Scene {
    // engine calls that were asked for and are not covered
    static void Missing(){
        var f=Environment.GetEnvironmentVariable("SIM_ENGINE");if(f==null)return;var n=File.ReadLines(Path.Combine(f,"run/missing.txt")).Select(l=>l.Split('|')).ToDictionary(x=>int.Parse(x[0]),x=>x[1]);
        foreach(var h in Host.Hit.OrderByDescending(h=>h.Value).Take(25))Console.WriteLine("missing x"+h.Value+" "+n[h.Key]);
    }
    /// <summary>The planets around the first star of a cluster, as the game would make them.</summary>
    public static void Land(string seed,string stars,string c){
        Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));foreach(var o in Load.Odd.Take(5))Console.WriteLine("odd "+o);
        var t=Stopwatch.StartNew();var d=GameMain.data=Load.Raw<GameData>();d.gameDesc=Ground.Desc(int.Parse(seed),int.Parse(stars),1);var g=d.galaxy=UniverseGen.CreateGalaxy(d.gameDesc);Console.WriteLine($"cluster {seed}: {g.starCount} stars, {g.stars.Sum(s=>s.planetCount)} planets, start on {g.PlanetById(g.birthPlanetId).name}, {t.ElapsedMilliseconds} ms");
        Host.Quiet=true;try{foreach(var p in g.StarById(g.birthStarId).planets){
            t.Restart();Ground.Make(p);var th=LDB.themes.Select(p.theme);var v=p.data.veinPool.Take(p.data.veinCursor).Where(x=>x.id>0).ToArray();
            Console.WriteLine($"{(p.id==g.birthPlanetId?"*":" ")}{p.name} {th.DisplayName}, algorithm {p.algoId}, water {p.waterItemId} {p.windStrength:0.00} wind {p.luminosity:0.00} sun, land {p.landPercent:0.00}, {p.data.vegeCursor-1} plants, {t.ElapsedMilliseconds} ms");
            Console.WriteLine("   "+string.Join(", ",v.GroupBy(x=>x.type).OrderBy(x=>x.Key).Select(x=>$"{LDB.veins.Select((int)x.Key).Name} {x.Select(y=>y.groupIndex).Distinct().Count()} groups {x.Count()} veins {x.Sum(y=>(long)y.amount)/1e6:0.0}M")));
            if(p.gasItems!=null&&p.gasItems.Length>0)Console.WriteLine("   gas "+string.Join(", ",p.gasItems.Select((x,i)=>LDB.items.Select(x).name+" "+p.gasSpeeds[i].ToString("0.000")+"/s")));
        }}finally{Missing();}
        // spots to compare with the running game: latitude and longitude in degrees, north and east positive
        if(c.Length>0){var p=g.PlanetById(g.birthPlanetId);foreach(var s in c.Split(';')){var q=s.Split(',').Select(x=>double.Parse(x,System.Globalization.CultureInfo.InvariantCulture)).ToArray();var at=Ground.At(q[0],q[1]);Console.WriteLine($"   {s}: {Ground.Height(p,at):0.00} m");}
            float top=-9;Vector3 best=default;for(int i=0;i<p.data.dataLength;i++){float h=p.data.heightData[i]*.01f-p.realRadius;if(h>top){top=h;best=p.data.vertices[i];}}Console.WriteLine($"   highest {top:0.00} m at latitude {Math.Asin(best.y)*180/Math.PI:0.0}");}
    }
}
