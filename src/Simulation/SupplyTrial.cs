using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // A delivery estimate is local to one displayed plan. It never changes
    // the selected trial, the Pareto cache, the stock or any building.
    internal sealed class SupplyTrial {
        internal sealed class Port {
            internal int Item,Head,Number,Count;
            internal double Demand,Limit;
            internal bool IsLane {get{return Number>0;}}
        }

        internal sealed class Estimate {
            internal double Rate,Target,Shortfall;
            internal double FeedLimit=double.PositiveInfinity;
            internal int Waiting,Stage,Missing,Seconds;
            internal bool SideBlocked,OverCapacity;
            internal bool Met {get{return Math.Min(Rate,FeedLimit)>=Target*FlowResult.Target&&!SideBlocked;}}
            // The measured outlet includes all jointly limited ingredients,
            // sorter reach, transit time and any asymmetry between lanes.
            internal double Suggested {
                get {
                    if(Met)return Target;
                    double clean=Math.Round(Rate,6);
                    return Math.Max(0,Math.Min(Math.Min(Target,FeedLimit),Math.Abs(clean-Rate)<1e-9?clean:Rate));
                }
            }
        }

        internal readonly ChainSheets Pick;
        internal readonly List<Port> Ports=new List<Port>();
        readonly SupplyChain plan;
        readonly Stock stock;
        readonly int product;
        readonly double goal;
        readonly List<int> coaterFeeds=new List<int>();

        static bool External(ChainSheets q,SupplyChain plan,int item){
            if(q.NetInlets[item]<=0)return false;
            if(q.SpecialLine)return item!=q.Drug;
            Need n;
            return plan!=null&&plan.Nodes.TryGetValue(item,out n)&&n.Recipe==null&&n.Import>0;
        }

        internal static bool Available(ChainSheets q,SupplyChain plan){
            return q!=null&&q.Single&&!q.IntegratedMall&&!q.Modular&&q.Layouts.Pages.Count==1&&
                q.NetInlets.Keys.Any(id=>External(q,plan,id));
        }

        // Follow the actual graph, including shortened, reversed and vertical
        // inlets. Never infer a lane from screen side, belt grade or recipe.
        internal SupplyTrial(ChainSheets q,SupplyChain plan,Stock stock,int product,double goal){
            if(!Available(q,plan))throw new InvalidOperationException("需要有外接原料的单页产线");
            Pick=q;this.plan=plan;this.stock=stock;this.product=product;this.goal=goal;
            var parts=q.Layouts.Pages[0].buildings;
            var incoming=new HashSet<int>(parts.Where(b=>Stock.Belts.Contains(b.itemId)&&b.outputObj!=null)
                .Select(b=>b.outputObj.index));
            var heads=parts.Where(b=>Stock.Belts.Contains(b.itemId)&&!incoming.Contains(b.index)&&
                (b.inputObj==null||Layout.Tower(b.inputObj.itemId))&&b.parameters!=null&&b.parameters.Length>0&&
                !q.Discharge.ContainsKey(b.index)&&!q.SideOutlets.ContainsKey(b.index))
                .OrderByDescending(b=>b.localOffset_y).ThenBy(b=>b.localOffset_x).ThenBy(b=>b.index)
                .ToLookup(b=>b.parameters[0]);
            foreach(var item in q.NetInlets.Keys.Where(id=>External(q,plan,id)).OrderBy(id=>id)){
                var lanes=heads[item].ToArray();
                if(item==q.Drug){
                    // A proliferator can itself be a recipe input. Only the
                    // independent spray circuit has no sorter or device sink.
                    var taps=new HashSet<int>(parts.Where(b=>Stock.Arms.Contains(b.itemId))
                        .Select(b=>b.inputObj.index));
                    foreach(var head in lanes){
                        var end=head;
                        for(int i=0;i<parts.Length&&end!=null&&Stock.Belts.Contains(end.itemId)&&
                            !taps.Contains(end.index);i++)end=end.outputObj;
                        if(end==null)coaterFeeds.Add(head.index);
                    }
                    lanes=lanes.Where(h=>!coaterFeeds.Contains(h.index)).ToArray();
                }
                // Special loops annotate their fresh feed at installed
                // capacity, whereas a normal line records the target rate.
                double need=q.SpecialLine?q.NetInlets[item]*goal/q.Capacity[product]:plan.Nodes[item].Import;
                var total=new Port{Item=item,Head=lanes.Length==1?lanes[0].index:-1,Count=lanes.Length,Demand=need};
                Ports.Add(total);
                for(int i=0;i<lanes.Length;i++){
                    var first=lanes[i];
                    double cap=ArmTransport.Belt(first.itemId);
                    var b=first;
                    for(int j=0;j<parts.Length&&b!=null&&Stock.Belts.Contains(b.itemId);j++,b=b.outputObj)
                        cap=Math.Min(cap,ArmTransport.Belt(b.itemId));
                    if(first.inputObj!=null&&first.inputObj.parameters!=null&&first.inputObj.parameters.Length>328)
                        cap*=Math.Max(1,Math.Min(4,first.inputObj.parameters[328]));
                    total.Limit+=cap;
                    if(lanes.Length>1)Ports.Add(new Port{Item=item,Head=first.index,Count=lanes.Length,
                        Number=i+1,Limit=cap,Demand=first.parameters.Length>1?first.parameters[1]:0});
                }
            }
        }

        // A target label on a belt specifies demand, not measured delivery.
        // Do not enter the per-lane fields as well as the material totals.
        internal Estimate MeasurePlan(Func<bool> stop=null){
            return Measure(Ports.Where(p=>!p.IsLane).ToDictionary(p=>p,p=>p.Demand),stop,true);
        }

        internal Estimate Measure(IDictionary<Port,double> rates,Func<bool> stop=null,bool longWindow=false){
            if(rates==null||rates.Count==0)throw new ArgumentException("请填写至少一项到带量");
            var totals=new Dictionary<int,double>();
            var lanes=new Dictionary<int,double>();
            foreach(var entry in rates){
                var p=entry.Key;
                if(!Ports.Contains(p))throw new ArgumentException("进料口与当前蓝图不符");
                if(entry.Value<0||Double.IsNaN(entry.Value)||Double.IsInfinity(entry.Value))
                    throw new ArgumentOutOfRangeException("rates");
                if(p.IsLane)lanes.Add(p.Head,entry.Value);
                else totals.Add(p.Item,entry.Value);
            }
            if(rates.Keys.Any(p=>p.IsLane&&totals.ContainsKey(p.Item)))
                throw new ArgumentException("同种原料的合计与分带量不能同时使用");
            // Coating is budgeted separately. Its belt must not draw from the
            // finite external recipe allowance during the initial fill.
            foreach(int index in coaterFeeds)lanes.Add(index,0);
            if(stop!=null&&stop())throw new OperationCanceledException();
            var flow=Pick.SpecialLine?Pick.ForecastSpecialSupply(stock,totals,stop,headRates:lanes):
                longWindow?Pick.ForecastSupply(plan,stock,totals,stop,21600,false,10800,lanes):
                Pick.ForecastSupply(plan,stock,totals,stop,headRates:lanes);
            // Some long chains still fill buffers during a short sample.
            // Confirm near misses against the same six-hour finite-inlet
            // window used by the audit before suggesting a lower target.
            double expected=goal;
            foreach(var total in Ports.Where(p=>!p.IsLane&&p.Demand>0)){
                double available;
                if(!rates.TryGetValue(total,out available)){
                    // Missing lane edits retain the full-feed assumption.
                    var group=rates.Where(r=>r.Key.IsLane&&r.Key.Item==total.Item).ToList();
                    if(group.Count==0||group.Count!=total.Count)continue;
                    available=group.Sum(r=>r.Value);
                }
                expected=Math.Min(expected,goal*available/total.Demand);
            }
            double rate=PlantBalance.At(flow.Rate,product);
            if(!longWindow&&!Pick.SpecialLine&&rate<expected*FlowResult.Target&&rate>=expected*.99)
                flow=Pick.ForecastSupply(plan,stock,totals,stop,21600,false,10800,lanes);
            var answer=new Estimate{Rate=PlantBalance.At(flow.Rate,product),Target=goal,
                // Keep the measured outlet, including releases from existing
                // buffers. Replanning cannot spend those buffers indefinitely.
                FeedLimit=Pick.SpecialLine?double.PositiveInfinity:expected,
                Seconds=flow.Seconds,SideBlocked=flow.SteadySideBlocked>0,
                OverCapacity=rates.Any(r=>r.Key.Limit>0&&r.Value>r.Key.Limit+1e-7)};
            if(answer.Met||flow.Starved==null||flow.Starved.Count==0)return answer;

            // Prefer an underfed first consumer of an edited input to a
            // downstream symptom. Break ties independently of dictionary order.
            var pieces=Pick.Layouts.Pages[0].buildings;
            var items=new HashSet<int>(rates.Keys.Select(p=>p.Item));
            var stages=Pick.Units.Where(p=>p.Value.Count>0).GroupBy(p=>p.Value[0].Recipe)
                .ToDictionary(g=>g.Key,g=>g.Min(p=>p.Key));
            var worst=flow.Starved.GroupBy(p=>new{Recipe=pieces[p.Key].recipeId,Item=p.Value})
                .OrderByDescending(g=>items.Contains(g.Key.Item)).ThenByDescending(g=>g.Count())
                .ThenBy(g=>g.Key.Item).ThenBy(g=>g.Key.Recipe).First();
            answer.Missing=worst.Key.Item;
            answer.Waiting=worst.Count();
            foreach(var entry in rates)
                if(!entry.Key.IsLane&&entry.Key.Item==answer.Missing)
                    answer.Shortfall=Math.Max(0,entry.Key.Demand-entry.Value);
            if(!stages.TryGetValue(worst.Key.Recipe,out answer.Stage))answer.Stage=product;
            return answer;
        }
    }
}
