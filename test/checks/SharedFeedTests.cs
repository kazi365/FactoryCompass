using System;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.IO.Compression;
using System.Text;
using FactoryCompass;

public static partial class ChainTests {
    static readonly CultureInfo cultureTurbine=CultureInfo.InvariantCulture;
    static string TabTurbine(params object[] values) {
        return String.Join("\t",values.Select(v=>Convert.ToString(v,cultureTurbine).Replace("\n"," ").Replace("\r"," ").Replace("\t"," ")).ToArray());
    }
    static string DigestTurbine(byte[] bytes) {
        using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-","");
    }
    static string InflateDigestTurbine(string body) {
        using(var src=new GZipStream(new MemoryStream(Convert.FromBase64String(body)),CompressionMode.Decompress))
        using(var dst=new MemoryStream()){src.CopyTo(dst);return DigestTurbine(dst.ToArray());}
    }
    // Both inputs are shared by two stages. The motor stage consumes iron in
    // parallel with gears, and coils in parallel with the final turbine stage.
    static void SharedFeedIntake(BlueprintBuilding[] arms,FactoryCompass.FlowResult flow,
            int recipe,int material,double expected,string key){
        double rate=arms.Where(a=>a.outputObj.recipeId==recipe&&a.filterId==material)
            .Sum(a=>flow.Load[a.index].Rate);
        A(Math.Abs(rate-expected)<1e-6,key+" recipe "+recipe+" material "+material+" net "+rate);
    }
    static void OneTurbine(string file,string folder,int target,int stocked,bool pin){
        string key=String.Format(cultureTurbine,"{0:D3}-{1}-{2:D2}",target,pin?"yellow":"auto",stocked);
        Stock baseStock;
        var planner=Vanilla(file,out baseStock);
        var s=baseStock.Fresh();
        s.Tier=s.BeltTier=0;s.ArmTier=pin?1:0;
        s.InGame=true;s.Limit=1200;s.Spray=0;s.AutoSpray=false;s.Weights=OptimizeWeights.Balanced;
        s.Unlocked=id=>baseStock.Unlocked(id)&&id!=GameIds.AssemblerIII&&id!=GameIds.RecomposingAssembler&&id!=GameIds.SatelliteSubstation&&id!=GameIds.PLS&&id!=GameIds.ILS&&
             Array.IndexOf(Stock.Belts,id)<2&&Array.IndexOf(Stock.Arms,id)<2;
        s.Bag=id=>id==GameIds.SorterI||id==GameIds.BeltI?1000:id==GameIds.BeltII?200:id==GameIds.SorterII?stocked:0;
        var task=new AutoPlan{Recipes=planner,Product=GameIds.Turbine,PerMinute=target,Stock=s,Family=i=>i,
            Outside=new HashSet<int>{GameIds.IronIngot,GameIds.MagneticCoil}};
        var timer=Stopwatch.StartNew();
        AutoPlan model=null;AutoPlan.Result r=null;
        new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>()).Run(
            ()=>false,(m,q)=>{if(q.Complete){r=q;model=m;}});
        timer.Stop();
        A(r!=null&&r.Pick!=null&&r.Pick.Single&&r.Pick.Layouts.Pages.Count==1,key+" single page");
        var line=r.Pick;var eq=r.Equipment;
        var chain=model.Chain;
        var bp=line.Layouts.Pages[0];
        var feeds=chain.Active.Where(n=>n.Recipe==null&&n.Import>0).ToDictionary(n=>n.Id,n=>n.Import);
        var raw=bp.ToBase64String();
        File.WriteAllText(Path.Combine(folder,key+".txt"),raw,new UTF8Encoding(false));
        var body=raw.Split('"')[1];
        var copy=RoundTrip(bp);
        Layout.Validate(copy);Layout.ValidatePowerClearance(copy);GridCheck(copy);
        A(Layout.PasteClearance(copy)&&ChainSheets.FitsPage(copy,s),"page checks: "+key);
        line.Layouts.Pages[0]=copy;
        var all=copy.buildings;
        var trial=new SupplyTrial(line,chain,eq,GameIds.Turbine,target);
        var totals=trial.Ports.Where(p=>!p.IsLane).ToArray();
        A(totals.Length==2&&totals.All(p=>feeds.ContainsKey(p.Item)&&p.Count>0&&
            Math.Abs(feeds[p.Item]-p.Demand)<1e-6),key+" external demand and port grouping");
        var quota=trial.MeasurePlan();
        A(quota.Met&&quota.Seconds==21600&&Math.Abs(quota.Target-target)<1e-6,key+" plan estimate");
        bool checksPassed=true;
        var rates=new Dictionary<string,double>();
        var snapshots=new Dictionary<string,FactoryCompass.FlowResult>();
        var maxed=feeds.OrderByDescending(kv=>kv.Value).ThenBy(kv=>kv.Key).First().Key;
        using(var flow=File.AppendText(Path.Combine(folder,"feed.tsv"))){
            foreach(string scenario in new[]{"full","net","mainHalf","allHalf","iron288","coil192","cut"}){
                var caps=scenario=="full"?new Dictionary<int,double>():new Dictionary<int,double>(feeds);
                if(scenario=="mainHalf")caps[maxed]*=.5;
                if(scenario=="allHalf")foreach(int id in feeds.Keys)caps[id]*=.5;
                if(scenario=="iron288")caps[GameIds.IronIngot]=Math.Min(288,feeds[GameIds.IronIngot]);
                if(scenario=="coil192")caps[GameIds.MagneticCoil]=Math.Min(192,feeds[GameIds.MagneticCoil]);
                if(scenario=="cut")foreach(int id in feeds.Keys)caps[id]=0;
                var f=line.ForecastSupply(chain,eq,caps,null,21600,false,10800);
                snapshots[scenario]=f;
                double rate=rates[scenario]=PlantBalance.At(f.Rate,GameIds.Turbine);
                int first;f.First.TryGetValue(GameIds.Turbine,out first);
                double expected=scenario=="full"?target:Math.Min(target,Math.Min(caps[GameIds.IronIngot]/6,caps[GameIds.MagneticCoil]/4));
                bool pass=f.Seconds==21600&&f.SideBlocked==0&&(expected==0?Math.Abs(rate)<=1e-6:rate+1e-6>=expected)
                    &&(scenario!="net"&&scenario!="full"||AutoPlan.Safe(f));
                // The two 48/min probes model player-entered delivery.
                // Preserve the signed difference even for fractional losses.
                SupplyTrial.Estimate edited=null;
                bool limited=scenario=="iron288"||scenario=="coil192";
                if(limited){
                    edited=trial.Measure(totals.ToDictionary(p=>p,p=>caps[p.Item]),longWindow:true);
                    A(!edited.Met&&!edited.SideBlocked&&edited.Seconds==21600&&
                        Math.Abs(edited.Rate-rate)<1e-6&&Math.Abs(edited.Suggested-Math.Min(rate,expected))<1e-6,
                        key+" "+scenario+" finite delivery estimate");
                    // A buffer can fill or drain across the 180-minute boundary.
                    // Enforce the mass balance from the actual empty start,
                    // plus an independent bound on the suggested steady target.
                    A(Math.Abs(expected-rate)*180<=1&&f.SideBlocked==0&&f.Seconds==21600,
                        key+" "+scenario+" steady output "+rate);
                    A(f.Made[GameIds.Turbine]<=expected*f.Seconds/60+1e-6&&edited.Suggested<=expected+1e-6,
                        key+" "+scenario+" material balance or sustainable rate");
                }else checksPassed&=pass;
                flow.WriteLine(TabTurbine(key,scenario,f.Seconds,10800,scenario=="full"?"":caps[GameIds.IronIngot].ToString(cultureTurbine),
                    scenario=="full"?"":caps[GameIds.MagneticCoil].ToString(cultureTurbine),expected,rate,rate-expected,pass,first,f.FatalBlocked,f.SideBlocked,f.Backpressure,
                    PlantBalance.At(f.Delivered,GameIds.Gear),PlantBalance.At(f.Delivered,GameIds.Motor),PlantBalance.At(f.Delivered,GameIds.Turbine),
                    edited==null?"":edited.Rate.ToString(cultureTurbine),edited==null?"":edited.Suggested.ToString(cultureTurbine),
                    String.Join(" ",f.Starved.OrderBy(p=>p.Key).Select(p=>p.Key+"="+p.Value).ToArray())));
            }
        }
        var arms=all.Where(b=>Stock.IsArm(b.itemId)).ToArray();
        var belts=all.Where(b=>Stock.IsBelt(b.itemId)).ToArray();
        int exactInputs=0,greenInputs=0,motorGreen=0,yellowLong=0;
        using(var rows=File.AppendText(Path.Combine(folder,"arms.tsv"))){
            foreach(var arm in arms){
                var from=arm.inputObj;var to=arm.outputObj;
                int span=ArmTransport.Span(arm);
                double capacity=ArmTransport.Rate(eq,arm);
                var measured=snapshots["net"].Load[arm.index];
                bool inlet=to.recipeId>0;
                if(inlet){
                    if(measured.Rate+1e-6>=capacity)exactInputs++;
                    if(arm.itemId==GameIds.SorterII)greenInputs++;
                    if(arm.itemId==GameIds.SorterII&&to.recipeId==97&&measured.Material==GameIds.MagneticCoil)motorGreen++;
                    if(arm.itemId==GameIds.SorterI&&span>=3)yellowLong++;
                }
                rows.WriteLine(TabTurbine(key,arm.index,arm.itemId,span,capacity,inlet,measured.Material,from.index,from.itemId,from.recipeId,to.index,
                    to.itemId,to.recipeId,measured.Rate,snapshots["full"].Load[arm.index].Rate,arm.localOffset_x,arm.localOffset_y,arm.localOffset_x2,arm.localOffset_y2));
            }
        }
        using(var rows=File.AppendText(Path.Combine(folder,"belts.tsv"))){
            foreach(var belt in belts){
                LoadInfo load;
                if(!snapshots["net"].Load.TryGetValue(belt.index,out load))continue;
                rows.WriteLine(TabTurbine(key,belt.index,belt.itemId,belt.outputObj==null?-1:belt.outputObj.index,
                    belt.outputObj==null?0:belt.outputObj.itemId,load.Material,load.Line,load.Rate,load.Limit,belt.localOffset_x,belt.localOffset_y,belt.localOffset_z));
            }
        }
        SharedFeedIntake(arms,snapshots["net"],5,GameIds.IronIngot,target*2,key);
        SharedFeedIntake(arms,snapshots["net"],97,GameIds.IronIngot,target*4,key);
        SharedFeedIntake(arms,snapshots["net"],97,GameIds.MagneticCoil,target*2,key);
        SharedFeedIntake(arms,snapshots["net"],98,GameIds.MagneticCoil,target*2,key);
        bool matched=feeds.Count==2&&Math.Abs(feeds[GameIds.IronIngot]-6*target)<1e-7&&
            Math.Abs(feeds[GameIds.MagneticCoil]-4*target)<1e-7&&all.Where(x=>x.recipeId>0).All(x=>x.itemId==GameIds.AssemblerII);
        bool stockOk=arms.Count(x=>x.itemId==GameIds.SorterII)<=stocked;
        bool pinOk=!pin||arms.All(x=>x.itemId==GameIds.SorterI);
        bool passed=matched&&pinOk&&rates["full"]+1e-6>=target&&rates["net"]+1e-6>=target&&AutoPlan.Safe(snapshots["full"])&&AutoPlan.Safe(snapshots["net"]);
        // With only three Mk.II arms the long single pickups need them
        // ahead of spare output capacity. At 60 the donor is an intermediate
        // motor. At 100 with seven available, both kinds of donor are needed.
        if(!pin&&(target==60||target==100)&&(stocked==3||stocked==7)){
            int wanted=Math.Min(stocked,all.Count(b=>b.recipeId==97));
            A(motorGreen==wanted,key+" expected "+wanted+" green motor coil pickups");
        }
        if(target==100&&stocked==3&&!pin){
            A(line.Area<=702&&line.Parts<=284&&belts.Length<=212,key+" reference envelope");
            A(all.Count(b=>b.recipeId==5)==4&&all.Count(b=>b.recipeId==97)==7&&
                all.Count(b=>b.recipeId==98)==4,key+" reference assembler counts");
        }
        A(arms.All(a=>(a.itemId==GameIds.SorterI||a.itemId==GameIds.SorterII)&&ArmTransport.Span(a)<=3)&&
            belts.All(b=>b.itemId==GameIds.BeltI||b.itemId==GameIds.BeltII),key+" available tiers and reach");
        A(line.Area==bp.dragBoxSize_x*bp.dragBoxSize_y&&line.Parts==all.Length&&
            line.TotalMW>0&&line.Missing>=0,key+" page metrics");
        A(stockOk&&passed&&checksPassed&&Math.Abs(quota.Rate-rates["net"])<1e-6,key+" supply or inventory");
        string summary=TabTurbine(key,target,stocked,pin,matched,pinOk,stockOk,bp.dragBoxSize_x,bp.dragBoxSize_y,line.Area,line.Parts,
            belts.Length,belts.Count(x=>x.itemId==GameIds.BeltI),belts.Count(x=>x.itemId==GameIds.BeltII),
            belts.Count(x=>x.itemId==GameIds.BeltII&&x.outputObj!=null&&x.outputObj.itemId==GameIds.BeltI),
            all.Count(x=>x.recipeId==5),all.Count(x=>x.recipeId==97),all.Count(x=>x.recipeId==98),
            arms.Count(x=>x.itemId==GameIds.SorterI),arms.Count(x=>x.itemId==GameIds.SorterII),greenInputs,motorGreen,yellowLong,exactInputs,
            line.Missing,line.TotalMW,rates["full"],rates["net"],rates["mainHalf"],rates["allHalf"],passed,timer.ElapsedMilliseconds,
            DigestTurbine(Encoding.ASCII.GetBytes(body)),InflateDigestTurbine(body),quota.Rate,quota.Seconds,quota.Met);
        File.AppendAllText(Path.Combine(folder,"summary.tsv"),summary+"\n");
        Console.WriteLine(key+" "+line.Area+"/"+line.Parts+" green="+greenInputs+" to motors="+motorGreen+" longYellow="+yellowLong+
            " full="+rates["full"]+" net="+rates["net"]+" ok="+passed);
    }
    public static void SharedFeedChecks(string file,string folder) {
        File.WriteAllText(Path.Combine(folder,"summary.tsv"),"key\ttarget\tstockGreen\tpinYellow\tmatchesGraph\tpinOk\twithinGreenStock\twidth\theight\tarea\tparts\tbelts\tyellowBelts\tgreenBelts\tgreenToYellow\tgear\tmotor\tturbine\tyellowArms\tgreenArms\tgreenInputs\tmotorGreenCoil\tlongYellowInputs\tloadedInputs\tmissing\tMW\tfull\tnet\tmainHalf\tallHalf\tpassFullNet\tms\tpayloadSHA256\tinflatedSHA256\tplanRate\tplanSeconds\tplanMet\n");
        File.WriteAllText(Path.Combine(folder,"arms.tsv"),"key\tindex\titem\tspan\tcapacity\tinlet\tmaterial\tfrom\tfromItem\tfromRecipe\tto\ttoItem\ttoRecipe\tnetRate\tfullRate\tx\ty\tx2\ty2\n");
        File.WriteAllText(Path.Combine(folder,"belts.tsv"),"key\tindex\titem\tto\ttoItem\tmaterial\tline\trate\tcapacity\tx\ty\tz\n");
        File.WriteAllText(Path.Combine(folder,"feed.tsv"),"key\tscenario\tseconds\twindow\tironCap\tcoilCap\texpected\trate\tdelta\tatMaterialBound\tfirst\tfatal\tside\tbackpressure\tgear\tmotor\tturbine\tmeasured\tsuggested\tstarved\n");
        foreach(int goal in new[]{60,90,100,105,120}){
            foreach(int green in new[]{0,3,7,52})OneTurbine(file,folder,goal,green,false);
            OneTurbine(file,folder,goal,3,true);
        }
        Console.WriteLine("Shared feed: 25 plans, 175 six-hour flow samples, 25 quota and 50 finite-input estimates passed.");
    }
}
