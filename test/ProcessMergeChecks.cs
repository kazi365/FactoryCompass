using System;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FactoryCompass;

public static partial class ChainTests {
    static void CheckMergedCase(string file,string output,string tech,string stock,int depth,int limit,int maxPages) {
        string key=tech+"-"+stock+"-d"+depth+"-cap"+limit;
        Stock basic;
        var p=Vanilla(file,out basic);
        var s=basic.Fresh();
        s.AutoSpray=true;s.Weights=OptimizeWeights.Balanced;s.Limit=limit;
        s.LabDepth=depth;s.InGame=stock!="Offline";
        if(stock=="Partial")s.Bag=id=>Stock.IsBelt(id)?24:1;
        if(tech=="Normal"||tech=="Pinned")s.Unlocked=id=>basic.Unlocked(id)&&id!=GameIds.RecomposingAssembler&&
            id!=GameIds.NegentropySmelter&&id!=GameIds.SelfEvolutionLab;
        if(tech=="Pinned"){
            s.MachineIds=new Dictionary<int,int>();
            foreach(var item in p.Recipes){
                var kind=item.Value.First().Type;
                if(kind==0)s.MachineIds[item.Key]=GameIds.AssemblerIII;
                if(kind==1)s.MachineIds[item.Key]=GameIds.PlaneSmelter;
            }
        }
        const int product=6005;
        const double target=120;
        var task=new AutoPlan{Recipes=p,Product=product,PerMinute=target,Stock=s,Family=i=>i,
            Outside=new HashSet<int>()};
        var sw=Stopwatch.StartNew();
        AutoPlan model=null;AutoPlan.Result r=null;
        new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>()).Run(
            ()=>false,(m,q)=>{if(q.Complete){r=q;model=m;}});
        long elapsed=sw.ElapsedMilliseconds;
        A(r!=null && r.Pick!=null,key+" no valid result "+(r==null?"":r.Problem));
        var merged=r.Pick;var original=r.AlternativePages;
        A(AutoPlan.Verified(merged)&&merged.Level.Count<=maxPages,key+" pages="+merged.Level.Count);
        A(original!=null && original.Level.Count>merged.Level.Count && original.Docks>merged.Docks,
            key+" missing independent alternative");
        A(merged.ReducedPages && merged.PackedSupply && merged.ModulesBeforePlacement==original,key+" merge provenance");
        A(Layout.WithinPageBudget(original.Area,merged.Area),key+" area");
        A(merged.Power<=original.Power+1e-6 && merged.TotalMW<=original.TotalMW+1e-6,key+" power");
        A(merged.Missing==merged.Layouts.Short && merged.Missing==(s.InGame?
            merged.Layouts.Bill.Sum(t=>Math.Max(0,t.Value-s.Bag(t.Key))):0),key+" stock");
        if(stock=="Empty")A(merged.Missing==merged.Parts && original.Missing>0,key+" empty stock");
        A(merged.NetInlets.Count==original.NetInlets.Count,key+" intake");
        foreach(var item in original.NetInlets)Eq(item.Value,merged.NetInlets[item.Key]);
        foreach(var n in model.Chain.Steps)
            A(merged.Units.ContainsKey(n.Id)&&!merged.NetInlets.ContainsKey(n.Id),key+" imported intermediate "+n.Id);
        Eq(merged.Raw,original.Raw);Eq(merged.Bottles,original.Bottles);
        var all=merged.Layouts.Pages.SelectMany(b=>b.buildings).ToArray();
        if(tech=="Pinned")foreach(int family in new[]{0,1}){
            var used=all.Where(b=>b.recipeId>0&&Stock.Pools[family].Contains(b.itemId)).ToList();
            int grade=family==0?GameIds.AssemblerIII:GameIds.PlaneSmelter;
            A(used.Count>0&&used.All(b=>b.itemId==grade),key+" locked workshop family "+family);
        }
        A(all.All(b=>s.Unlocked(b.itemId)),key+" locked device");
        A(all.Length==merged.Layouts.Bill.Sum(t=>t.Value),key+" bill");
        var labs=all.Where(b=>Stock.Pools[2].Contains(b.itemId)).ToArray();
        int bases=labs.Count(b=>b.localOffset_z==0);
        A(bases>0 && labs.Length<=depth*bases,key+" lab stack");
        var belts=all.Where(b=>Stock.IsBelt(b.itemId)).ToArray();
        A(belts.All(b=>b.localOffset_z<=2),key+" excessive bridge");
        for(int j=0;j<merged.Layouts.Pages.Count;j++){
            var bp=RoundTrip(merged.Layouts.Pages[j]);
            Layout.Validate(bp);Layout.ValidatePowerClearance(bp);GridCheck(bp);
            MountedClearance(bp);ChainSheets.ValidateModule(bp);TransportGraph(bp,merged);
            A(ChainSheets.FitsPage(bp,s)&&bp.dragBoxSize_y<=156&&bp.buildings.Length<=ChainSheets.PasteBudget(s),key+" budget");
            A(Layout.PasteClearance(bp),key+" clearance");
            if(merged.Single)A(Layout.NoLargeYard(bp),key+" tower yard");
        }
        var feeds=model.Chain.Active.Where(n=>n.Recipe==null && n.Import>0).ToDictionary(n=>n.Id,n=>n.Import);
        int main=feeds.OrderByDescending(x=>x.Value).ThenBy(x=>x.Key).First().Key;
        var rates=new List<double>();
        for(int mode=0;mode<4;mode++){
            var caps=mode==0?new Dictionary<int,double>():
                feeds.ToDictionary(t=>t.Key,t=>t.Value*(mode==3 || mode==2&&t.Key==main?.5:1));
            var result=merged.Single?merged.ForecastSupply(model.Chain,r.Equipment,caps,null,21600,false,10800):
                merged.ForecastModuleSupply(model.Chain,r.Equipment,caps,null,21600,10800);
            double rate=PlantBalance.At(result.Rate,product);
            rates.Add(rate);
            File.AppendAllText(Path.Combine(output,"feed.csv"),String.Join(",",new object[]{
                key,mode,result.Seconds,rate,result.FatalBlocked,result.SideBlocked,result.Backpressure}.Select(Cell).ToArray())+"\n");
            A(result.Seconds==21600 && result.SideBlocked==0 && (mode>=2 || AutoPlan.Safe(result)) &&
                rate+1e-6>=target*(mode>=2?.5:1),key+" mode "+mode+" rate "+rate);
        }
        r.SwitchPages();A(r.Pick==original && r.AlternativePages==merged,key+" restore compact");
        r.SwitchPages();A(r.Pick==merged && r.AlternativePages==original,key+" restore merged");
        int index=0;
        foreach(var page in merged.Layouts.Pages)
            File.WriteAllText(Path.Combine(output,key+"-"+(++index)+".txt"),page.ToBase64String(),new UTF8Encoding(false));
        File.AppendAllText(Path.Combine(output,"summary.csv"),String.Join(",",new object[]{
            key,tech,stock,depth,limit,original.Level.Count,merged.Level.Count,original.Docks,merged.Docks,
            original.Missing,merged.Missing,original.Area,merged.Area,merged.Parts,merged.LargestPage,
            merged.Layouts.Pages.Max(b=>b.dragBoxSize_y),labs.Length,bases,belts.Length,
            belts.Count(b=>b.localOffset_z==1),belts.Count(b=>b.localOffset_z==2),belts.Count(b=>b.localOffset_z%1!=0),
            elapsed,rates[0],rates[1],rates[2],rates[3],String.Join(" ",feeds.Keys.OrderBy(id=>id).ToArray())}.Select(Cell).ToArray())+"\n");
        Console.WriteLine("PASS "+key+" pages="+merged.Level.Count+" towers="+merged.Docks+" area="+merged.Area+
            " stock="+original.Missing+"->"+merged.Missing+" bridge2="+belts.Count(b=>b.localOffset_z==2));
    }

    public static void ProcessMergeChecks(string file,string output,string depths,string limits,string technology,string inventory,int maxPages){
        A(!ChainSheets.LosesReadyBuild(0,0) && ChainSheets.LosesReadyBuild(0,1) &&
           !ChainSheets.LosesReadyBuild(1,2) && !ChainSheets.LosesReadyBuild(1,0),"inventory policy");
        File.WriteAllText(Path.Combine(output,"summary.csv"),"case,technology,inventory,depth,limit,oldPages,pages,oldTowers,towers,oldMissing,missing,oldArea,area,parts,largest,height,labs,bases,belts,z1,z2,slopes,ms,full,net,mainHalf,allHalf,inputs\n");
        File.WriteAllText(Path.Combine(output,"feed.csv"),"case,mode,seconds,rate,fatal,side,backpressure\n");
        var errors=new List<string>();
        foreach(var tech in technology=="Both"?new[]{"Normal","Fog"}:new[]{technology})
        foreach(var stock in inventory=="Both"?new[]{"Offline","Empty"}:new[]{inventory})
        foreach(int depth in depths.Split(',').Select(int.Parse))
        foreach(int limit in limits.Split(',').Select(int.Parse)){
            A(depth>=1&&depth<=LayoutLimits.LabLevels,"invalid depth");
            try{CheckMergedCase(file,output,tech,stock,depth,limit,maxPages);}
            catch(Exception ex){
                string message=tech+"-"+stock+"-d"+depth+"-"+limit+" "+ex.Message;
                errors.Add(message);
                File.AppendAllText(Path.Combine(output,"failures.log"),message+"\n"+ex+"\n");
                Console.WriteLine("FAIL "+message);
            }
        }
        A(errors.Count==0,String.Join(" | ",errors.ToArray()));
    }
}
