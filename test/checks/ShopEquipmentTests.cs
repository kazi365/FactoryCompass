using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using FactoryCompass;

namespace FactoryCompass {
    public sealed partial class ChainSheets {
        // Continuous orders have no shelf cap. ForecastSupply is the single
        // production-line API and intentionally refuses integrated shops.
        internal FlowResult AuditContinuousShop(ShopPlan plan) {
            if(!IntegratedMall || Shelf.Count!=0)throw new InvalidOperationException("Expected a continuous shop");
            return SimulateFlow(plan.Chain,plan.Stock,null,true,21600,false,new Dictionary<int,double>(),false,10800);
        }
    }
}
public static partial class ChainTests {
    public static void ShopEquipment(string fixture,string dest) {
        System.Threading.Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        Stock basis;
        var p=Vanilla(fixture,out basis);
        var all=new[]{2001,2011,2101,2201,2202,2203,2301,2302,2303,2901,2204,2205,2308,2309,2313,2012};
        var early=all.Take(4).ToArray();
        // The west pair moves ahead of the original column order. The first
        // preset exceeds 32 machines and cannot rely on the clustering pass.
        var wide=new[]{2105,2104,2103,2040,2206,2208,2209,2212,2201,2202,2203,2204,2205};
        var families=Stock.Pools.Concat(new[]{Stock.Belts,Stock.Arms}).ToArray();
        var firsts=new Dictionary<string,double[]>();
        var cases=new List<string>{"case\tinGame\ttargets\tparts\tmissing\tfirstAll\tseconds\tfulfilment\tfatal\tside\tmachines\tbelts\tarms\tshelves\ttowers"};
        foreach(bool live in new[]{false,true}){
            var frozen=basis.Fresh();frozen.IntegratedMall=true;frozen.InGame=live;frozen.Limit=live?45000:-1;
            var locked=frozen.Fresh();
            locked.Unlocked=id=>basis.Unlocked(id)&&!families.Any(f=>f.Skip(1).Contains(id));
            foreach(var pool in families)A(locked.Take(pool)==pool[0],"starter tier");
            locked.ShopMachines[0]=GameIds.AssemblerIII;
            bool rejected=false;
            try{locked.Take(Stock.Pools[0]);}catch(InvalidOperationException){rejected=true;}
            A(rejected&&frozen.ShopMachines.Count==0,"locked manual grade or shared snapshot");
            var tech=frozen.Fresh();tech.PreferShopTech=true;
            tech.Bag=id=>families.Any(f=>id==f[0])?2000:0;
            A(tech.Take(Stock.Pools[0])==GameIds.AssemblerIII && tech.Take(Stock.Pools[1])==GameIds.PlaneSmelter &&
              tech.Take(Stock.Pools[3])==GameIds.QuantumChemicalPlant && tech.Take(Stock.Arms)==GameIds.PileSorter &&
              tech.Take(Stock.Belts)==GameIds.BeltIII,"late technology priority");
            tech.ShopMachines[0]=GameIds.RecomposingAssembler;
            tech.ShopMachines[1]=GameIds.NegentropySmelter;
            A(tech.Take(Stock.Pools[0])==GameIds.RecomposingAssembler&&tech.Take(Stock.Pools[1])==GameIds.NegentropySmelter,"manual rare grades");
            foreach(string tag in new[]{"auto","early","manual","partial","rate","ore","buy","make","bins","chemical",
                                        "tower-wide","tower-upgrade","tower-full","tower-cut","tower-more"}){
                var name=tag+(live?"-game":"-offline");
                var s=frozen.Fresh();
                var ids=tag=="chemical"?new[]{2305}:new[]{"early","ore","buy","make"}.Contains(tag)?early:all;
                bool tower=tag.StartsWith("tower-",StringComparison.Ordinal);
                if(tower){
                    ids=tag=="tower-upgrade"?wide.Except(new[]{2104}).ToArray():
                        tag=="tower-full"?wide.Concat(new[]{2003}).ToArray():
                        tag=="tower-cut"?wide.Concat(new[]{2210}).ToArray():wide;
                    s.Dock=s.ShopBoundary=2;
                    // Three stations keep the recipe cut and the refit under
                    // test. The panel allows six, see tower-more.
                    if(tag!="tower-more")s.StationLimit=3;
                    s.Bidirectional=s.PreferShopTech=s.CanDeliver=true;
                    s.StackInput=s.StackOutput=4;
                }
                bool rate=tag=="rate";
                s.Limits=rate?new Dictionary<int,int>():ids.ToDictionary(i=>i,s.Stack);
                if(tag=="bins")s.Limits[ids[0]]*=2;
                if(tag=="early")s.Unlocked=locked.Unlocked;
                if(tag=="manual"){s.ShopMachines[0]=Stock.Pools[0][1];s.BeltTier=s.ArmTier=2;}
                if(tag=="partial"){s.PreferShopTech=true;s.Bag=id=>families.Any(f=>id==f[0])?2:0;}
                if(tag=="ore"||tag=="buy"||tag=="make"||tag=="chemical")s.ShopBoundary=1;
                var buy=new HashSet<int>();
                var make=new HashSet<int>();
                if(tag=="buy")buy.Add(GameIds.Gear);
                if(tag=="make"){make.Add(GameIds.Gear);s.ShopMachines[1]=GameIds.ArcSmelter;}
                if(tag=="chemical"){make.Add(1124);s.ShopMachines[3]=GameIds.ChemicalPlant;}
                var o=new ShopPlanner(p,s,k=>k,Basket(ids),1,buy,make,new Dictionary<int,LocalFeed>()).Choose();
                var q=o.Layout;CheckBus(o,true);
                var bp=RoundTrip(q.Layouts.Pages.Single());
                q.Layouts.Pages[0]=bp;
                var entries=bp.buildings;
                A(entries.All(b=>s.Unlocked(b.itemId)),name+" locked building");
                A(q.Parts==entries.Length&&ChainSheets.FitsPage(bp,s),name+" count");
                A(!live||q.Missing>0,name+" empty bag");
                if(tag=="tower-more"){
                    var few=firsts["tower-wide"+(live?"-game":"-offline")];
                    A(q.TowerIn&&q.Docks>3&&q.Docks<=ShopPlanner.TowerLimit,name+" more stations "+q.Docks);
                    // A quarter was asked for while the shelf of planetary stations was
                    // forecast to share evenly with the interstellar ones: 98 seconds,
                    // where the game's own code needed up to 99 minutes. It is 591 now.
                    A(q.Parts<few[0]*.6&&q.Forecast(o.Chain,o.Stock).First.Values.Max()<Math.Min(660,few[1]/3),name+" smaller and quicker than three stations");
                    A(entries.Any(b=>Stock.IsArm(b.itemId)&&b.filterId==GameIds.PLS&&b.inputObj.recipeId>0&&b.outputObj.recipeId>0),
                        name+" planetary stations handed on without a belt");
                }else if(tower){
                    A(q.TowerIn&&q.Docks==3&&entries.Count(b=>b.itemId==GameIds.ILS)==3,name+" original tower preset");
                    A(q.Layouts.Strips.Single().Feeds.Length<=ShopPlanner.FeedLimit(s),name+" tower slots");
                    if(tag=="tower-cut")A(q.Layouts.Strips.Single().Feeds.Length==15,name+" minimum cut fills three towers");
                    A(entries.Any(b=>Stock.IsArm(b.itemId)&&b.inputObj.recipeId>0&&b.outputObj.recipeId>0&&
                        s.Limits.ContainsKey(b.filterId)),name+" direct stocked upgrade");
                }
                foreach(var x in o.Chain.Steps){
                    int expected;
                    if(!s.ShopMachines.TryGetValue(x.Kind,out expected))
                        expected=tag=="early"?Stock.Pools[x.Kind][0]:
                          x.Kind==0?GameIds.AssemblerIII:x.Kind==1?GameIds.PlaneSmelter:GameIds.QuantumChemicalPlant;
                    A(x.Machines.All(m=>m.FixedMachine==expected)&&entries.Any(b=>b.recipeId==x.Recipe.Id&&b.itemId==expected),name+" grade mismatch");
                }
                int arm=tag=="early"?GameIds.SorterI:tag=="manual"?GameIds.SorterII:GameIds.PileSorter;
                int belt=tag=="early"?GameIds.BeltI:tag=="manual"?GameIds.BeltII:GameIds.BeltIII;
                A(entries.Where(b=>Stock.IsBelt(b.itemId)).All(b=>b.itemId==belt)&&
                  entries.Where(b=>Stock.IsArm(b.itemId)).All(b=>b.itemId==arm),name+" transport");
                A(buy.All(i=>o.External.Contains(i)&&!q.Units.ContainsKey(i))&&make.All(i=>q.Units.ContainsKey(i)),name+" input boundary");
                var flow=rate?q.AuditContinuousShop(o):q.Forecast(o.Chain,o.Stock);
                A(flow.First.Count==ids.Length&&flow.Fulfilment>=.999999&&flow.FatalBlocked==0&&flow.SideBlocked==0,name+" stock and flow");
                if(rate)A(flow.Seconds==21600&&ids.All(i=>PlantBalance.At(flow.Rate,i)>=1-1e-6),name+" continuous 6h");
                else A(ids.All(i=>q.Shelf[i]==s.Limits[i]&&flow.Made[i]+1e-6>=s.Limits[i]),name+" all bins filled");
                cases.Add(String.Join("\t",new object[]{name,live,ids.Length,q.Parts,q.Missing,flow.First.Values.Max(),flow.Seconds,
                   flow.Fulfilment,flow.FatalBlocked,flow.SideBlocked,String.Join(",",entries.Where(b=>b.recipeId>0).Select(b=>b.itemId).Distinct().OrderBy(v=>v)),
                   belt,arm,q.Shelf.Values.Sum(),q.Docks}));
                Console.WriteLine(cases.Last());
                firsts[name]=new[]{(double)q.Parts,flow.First.Values.Max()};
                if(dest.Length>0)File.WriteAllText(Path.Combine(dest,name+".txt"),bp.ToBase64String());
            }
        }
        if(dest.Length>0)File.WriteAllLines(Path.Combine(dest,"shop.tsv"),cases);
        Console.WriteLine("Shop equipment and order checks: "+(cases.Count-1));
    }
}
