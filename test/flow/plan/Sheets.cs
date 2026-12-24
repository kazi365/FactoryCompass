using System;using System.Collections.Generic;using System.Globalization;using System.IO;using System.Linq;using FactoryCompass;
// Plans one order the way the panel does and saves every sheet as product-rate-number.txt.
public static partial class ChainTests {
    static string Setting(string name){return Environment.GetEnvironmentVariable(name)??"";}
    static double Setting(string name,double other){double v;return double.TryParse(Setting(name),NumberStyles.Float,CultureInfo.InvariantCulture,out v)?v:other;}
    public static void Sheets(string fixture,string order,string folder){
        var part=order.Split(',');int id=int.Parse(part[0]);double rate=double.Parse(part[1],CultureInfo.InvariantCulture);
        Stock basic;var recipes=Vanilla(fixture,out basic);var s=basic.Fresh();
        // late research: labs 15 high, towers and sorters stacking four
        if(Setting("FC_LATE")=="1"){s.LabDepth=15;s.StationStack=4;s.StackInput=4;s.StackOutput=4;s.LegacyStack=6;}
        // as the panel does: towers pick their own stacks, the drones are those of the research
        s.AutoStationStack=Setting("FC_STACK")!="fixed";
        s.Facilities=new FacilityProfile(Setting("SIM_SPEED",78.4),(int)Setting("SIM_CARRY",200),warpDrive:true);
        int zone;if(int.TryParse(Setting("FC_ZONE"),out zone)&&zone>0){s.Zone=Latitude.Zones(200)[zone];s.SiteHeight=s.Zone.Rows;}
        int spray;if(int.TryParse(Setting("FC_SPRAY"),out spray)&&spray>0){s.Spray=spray;recipes.Spray=spray;}
        var task=new AutoPlan{Recipes=recipes,Product=id,PerMinute=rate,Stock=s,Family=i=>i,Outside=new HashSet<int>(new[]{1120,1121,1208}.Where(x=>x!=id))};
        AutoPlan.Result best=null;var clock=System.Diagnostics.Stopwatch.StartNew();
        new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>(),null).Run(()=>clock.Elapsed.TotalSeconds>540,(m,x)=>{if(x.Complete)best=x;});
        string took=(clock.ElapsedMilliseconds/1000.0).ToString("0.0",CultureInfo.InvariantCulture);
        if(best==null||best.Pick==null){Console.WriteLine("PLAN none "+took+" s");return;}
        Directory.CreateDirectory(folder);foreach(var old in Directory.GetFiles(folder,"*.txt"))File.Delete(old);
        var pages=best.Pick.Layouts.Pages;int n=0;
        foreach(var b in pages)File.WriteAllText(Path.Combine(folder,part[0]+"-"+part[1]+"-"+(++n).ToString("00")+".txt"),b.ToBase64String());
        Console.WriteLine("PLAN "+n+" sheets "+best.Pick.Area+" cells "+best.Pick.Parts+" parts "+best.Pick.Power.ToString("0.0",CultureInfo.InvariantCulture)+" MW "+took+" s");
    }
}
