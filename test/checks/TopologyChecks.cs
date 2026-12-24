using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using FactoryCompass;

public static partial class ChainTests {
    // Freeze the starter profile here. Compiling the current supply UI tests
    // against historical source would require classes the baseline lacks.
    static Stock StarterProfile(Stock source,int limit) {
        var s=source.Fresh();
        s.Grid=s.Tier=s.BeltTier=s.ArmTier=1;
        s.Limit=limit;s.InGame=true;s.Bag=id=>12500;
        s.Unlocked=id=>source.Unlocked(id)&&(id<2000||id>6000||id==2001||id==2011||id==2201||
            id==2302||id==2303||id==2308||id==2309||id==2901);
        return s;
    }

    // One bend is a change in heading along a belt-belt-belt path.
    // A grade or slope change by itself is not a turn.
    static int Turns(BlueprintData page) {
        int turns=0;
        foreach(var a in page.buildings.Where(b=>Stock.Belts.Contains(b.itemId))) {
            var b=a.outputObj;
            if(b==null||!Stock.Belts.Contains(b.itemId))continue;
            var c=b.outputObj;
            if(c==null||!Stock.Belts.Contains(c.itemId))continue;
            double x=b.localOffset_x-a.localOffset_x,y=b.localOffset_y-a.localOffset_y;
            double u=c.localOffset_x-b.localOffset_x,v=c.localOffset_y-b.localOffset_y;
            if(Math.Abs(x*v-y*u)>.001||x*u+y*v<0)turns++;
        }
        return turns;
    }

    static void ExportGeometry(TextWriter nodes,string page,BlueprintData bp,Stock s,Dictionary<int,int> outputs) {
        foreach(var b in bp.buildings) {
            int product;
            outputs.TryGetValue(b.recipeId,out product);
            bool belt=Stock.Belts.Contains(b.itemId);
            bool arm=Stock.Arms.Contains(b.itemId);
            int marker=belt&&b.parameters!=null&&b.parameters.Length>=2?b.parameters[0]:0;
            string label=marker>0?s.Name(marker):product>0?s.Name(product):s.Name(b.itemId);
            nodes.WriteLine(string.Join(",",new object[]{
                page,bp.dragBoxSize_x,bp.dragBoxSize_y,b.index,b.itemId,b.recipeId,
                b.localOffset_x,b.localOffset_y,b.localOffset_z,b.localOffset_x2,b.localOffset_y2,b.localOffset_z2,
                b.inputObj==null?-1:b.inputObj.index,b.outputObj==null?-1:b.outputObj.index,
                belt?"belt":arm?"arm":product>0?"machine":b.itemId==2201||b.itemId==2212?"pole":"building",
                marker,marker>0?b.parameters[1]:0,label,b.yaw
            }.Select(Cell).ToArray()));
        }
    }

    static IEnumerable<Scenario> TopologyCases() {
        foreach(int id in new[]{1301,1202,1201,1103,1111,1112,1131,2001,2011,1203,1303,6001,6002}) {
            int[] rates=id==1103?new[]{60,90,180}:id==6001?new[]{45,60,90}:new[]{id==6002?10:6};
            foreach(int goal in rates)yield return new Scenario(id+"-"+goal,id,goal);
        }
    }

#if FC_SUPPLY_GATE
    // Replay estimates on the complete audit path. The fast path can skip
    // steady ticks, but must never change pass/fail, including near target.
    static long slowTicks,fastTicks;
    static int gateChecks;
    static void CheckSupplyGate(ChainSheets q,SupplyChain plan,Stock stock,Dictionary<int,double> net,
        Scenario sc,FactoryCompass.FlowResult sample,long elapsed) {
        foreach(double scale in new[]{1.0,.5,0.0}) {
            var limits=net.ToDictionary(f=>f.Key,f=>f.Value*scale);
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var full=scale==1?sample:q.ForecastSupply(plan,stock,limits,null,21600,false,10800);
            slowTicks+=scale==1?elapsed:timer.ElapsedTicks;
            bool expected=AutoPlan.Safe(full)&&full.Rate[sc.Id]>=sc.Rate*FactoryCompass.FlowResult.Target;
            timer.Restart();
            bool passed=q.PassSupply(plan,stock,limits,null,sc.Id,sc.Rate);
            fastTicks+=timer.ElapsedTicks;
            A(expected==passed,sc.Name+" supply gate differs at scale "+scale);
            gateChecks++;
        }
        if(AutoPlan.Safe(sample)){
            double threshold=sample.Rate[sc.Id]/FactoryCompass.FlowResult.Target;
            A(q.PassSupply(plan,stock,net,null,sc.Id,threshold*(1-1e-12))&&
             !q.PassSupply(plan,stock,net,null,sc.Id,threshold*(1+1e-12)),sc.Name+" supply gate roundoff");
            gateChecks+=2;
        }
        int checks=0;
        bool cancelled=false;
        try{q.PassSupply(plan,stock,net,()=>++checks==100,sc.Id,sc.Rate);}
        catch(OperationCanceledException){cancelled=true;}
        A(cancelled&&checks==100,sc.Name+" supply gate cancellation after warmup");
    }
#endif

    static bool AuditPlan(Planner p,Stock basic,Scenario sc,bool starter,string dir,TextWriter summary,
        TextWriter nodes,Dictionary<int,int> outputs) {
        string mode=starter?"starter":"balanced",key=mode+"-"+sc.Name;
        int cap=starter?150:0;
        // Use the actual production entry point. Only a failed search permits
        // a second, uncapped reference run, which cannot count as a pass.
        Stock s=null;
        AutoPlan model=null;
        AutoPlan.Result result=null;
        string reason="";
        bool uncapped=false;
        for(int attempt=0;attempt<(starter?2:1);attempt++) {
            uncapped=attempt>0;
            s=starter?StarterProfile(basic,uncapped?0:cap):basic.Fresh();
            s.Weights=OptimizeWeights.Presets[0];s.AutoSpray=!starter;
            var task=new AutoPlan{Recipes=p,Product=sc.Id,PerMinute=sc.Rate,Stock=s,Family=i=>i,
                Outside=new HashSet<int>(starter?(sc.Id==6002?new[]{1120}:new int[0]):new[]{1120,1121,1208})};
            result=null;
            new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>()).Run(
                ()=>false,(m,r)=>{if(r.Complete){result=r;model=m;}});
            if(result!=null&&result.Pick!=null)break;
            reason=(reason+" "+(result==null?"no result":result.Problem)).Trim();
        }
        if(result==null||result.Pick==null)throw new InvalidOperationException(key+" "+reason);
        var q=result.Pick;
        A(AutoPlan.Verified(q),key+" unsafe full feed");
        var pages=q.Layouts.Pages.Select(b=>RoundTrip(b)).ToArray();
        int ix=0;
        foreach(var bp in pages) {
            Layout.Validate(bp);Layout.ValidatePowerClearance(bp);GridCheck(bp);
            A(ChainSheets.FitsPage(bp,s),key+" bad page bounds");
            if(starter)A(bp.buildings.All(b=>s.Unlocked(b.itemId)),key+" locked item");
            string page=key+"-"+(++ix);
            File.WriteAllText(Path.Combine(dir,page+".txt"),bp.ToBase64String());
            ExportGeometry(nodes,page,bp,s,outputs);
        }
        var net=model.Chain.Active.Where(n=>n.Recipe==null&&n.Import>1e-8).ToDictionary(n=>n.Id,n=>n.Import);
        A(net.Count>0,key+" no raw inputs");
        const int LongRun=21600;
#if FC_SUPPLY_GATE
        var timer=System.Diagnostics.Stopwatch.StartNew();
#endif
        var supply=q.Modular?q.ForecastModuleSupply(model.Chain,result.Equipment,net,null,LongRun,LongRun/2):
            q.ForecastSupply(model.Chain,result.Equipment,net,null,LongRun,false,LongRun/2);
#if FC_SUPPLY_GATE
        timer.Stop();
        if(!q.Modular)CheckSupplyGate(q,model.Chain,result.Equipment,net,sc,supply,timer.ElapsedTicks);
#endif
        A(supply.Seconds==LongRun,key+" duration");
        bool strict=AutoPlan.Safe(supply)&&supply.Rate[sc.Id]>=sc.Rate*FactoryCompass.FlowResult.Target;
        string feeds=string.Join(" · ",net.OrderBy(f=>f.Key).Select(f=>s.Name(f.Key)+" "+f.Value.ToString("0.########",System.Globalization.CultureInfo.InvariantCulture)).ToArray());
        var pieces=pages.SelectMany(bp=>bp.buildings).ToArray();
        int belts=pieces.Count(b=>Stock.Belts.Contains(b.itemId));
        int raised=pieces.Count(b=>Stock.Belts.Contains(b.itemId)&&b.localOffset_z>.1f);
        int towers=pieces.Count(b=>Layout.Tower(b.itemId));
        int area=pages.Sum(bp=>bp.dragBoxSize_x*bp.dragBoxSize_y);
        int blocked=supply.FatalBlocked+supply.SteadySideBlocked;
        bool ok=!uncapped&&strict&&pages.Length==1&&towers==0&&blocked==0;
        summary.WriteLine(string.Join(",",new object[]{key,mode,sc.Id,basic.Name(sc.Id),sc.Rate,cap,uncapped?1:0,
            pages.Length,pages.Max(bp=>bp.dragBoxSize_x),pages.Max(bp=>bp.dragBoxSize_y),area,pieces.Length,belts,
            raised,pages.Sum(bp=>Turns(bp)),towers,q.Trial.Rate[sc.Id],supply.Rate[sc.Id],strict?1:0,supply.Seconds,
            supply.FatalBlocked,supply.SteadySideBlocked,supply.Backpressure,feeds,reason,ok?1:0}.Select(Cell).ToArray()));
        Console.WriteLine("{0} {1} pages {2} area {3} parts {4} belts {5} raised {6} exact {7:0.######} {8}",
            key,s.Name(sc.Id),pages.Length,area,pieces.Length,belts,raised,supply.Rate[sc.Id],
            uncapped?"uncapped reference":ok?"OK":"check");
        return ok;
    }

    public static void TopologyChecks(string fixture,string folder,bool readPages,bool requireSingle) {
        Stock s;var p=Vanilla(fixture,out s);
        p.Preference=RoutePreference.Standard;
        var outputs=p.Recipes.Values.SelectMany(group=>group).GroupBy(f=>f.Id)
            .ToDictionary(g=>g.Key,g=>g.First().Out[0]);
        int passed=0,total=0;
        using(var nodes=new StreamWriter(Path.Combine(folder,"nodes.csv"),false,new UTF8Encoding(true))) {
            nodes.WriteLine("page,width,height,index,id,recipe,x,y,z,x2,y2,z2,input,output,kind,marker,rate,label,yaw");
            if(readPages) {
                foreach(var file in Directory.GetFiles(folder,"*.txt").OrderBy(x=>x,StringComparer.Ordinal)) {
                    var bp=new BlueprintData();
                    A(bp.FromBase64String(File.ReadAllText(file))==BlueprintDataIOError.OK,file+" unreadable");
                    ExportGeometry(nodes,Path.GetFileNameWithoutExtension(file),bp,s,outputs);
                    total++;
                }
                A(total>0,"empty page folder");
                Console.WriteLine("Indexed "+total+" pages");
                return;
            }
            using(var summary=new StreamWriter(Path.Combine(folder,"lines.csv"),false,new UTF8Encoding(true))) {
                summary.WriteLine("case,mode,id,name,goal,limit,uncapped,pages,width,height,area,parts,belts,raised,turns,towers,full,exact,strict,seconds,blocked,side,pressure,inputs,reason,ok");
                foreach(bool starter in new[]{true,false})foreach(var sc in TopologyCases()) {
                    total++;
                    if(AuditPlan(p,s,sc,starter,folder,summary,nodes,outputs))passed++;
                }
            }
        }
#if FC_SUPPLY_GATE
        double ms=1000.0/System.Diagnostics.Stopwatch.Frequency;
        Console.WriteLine("Supply gate {0} comparisons, full {1:0.0} ms, gate {2:0.0} ms",gateChecks,slowTicks*ms,fastTicks*ms);
#endif
        Console.WriteLine("Single-page verified and supplied "+passed+"/"+total);
        A(total==34&&(!requireSingle||passed==total),"single-page topology gate");
    }
}
