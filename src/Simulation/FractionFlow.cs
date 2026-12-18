using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;

namespace FactoryCompass {
    public sealed partial class ChainSheets {
        // Limit only fresh material. The initial refinery seed and the return
        // stream are internal. Coaters still assume a sufficient drug supply.
        internal FlowResult ForecastSpecialSupply(Stock stock,IDictionary<int,double> supplyPerMinute,Func<bool> cancel=null,int duration=0,
            IDictionary<int,double> headRates=null){
            if(!SpecialLine||Layouts.Pages.Count!=1||(!IsFractionator&&refining==null))
                throw new InvalidOperationException("限量供料试算需要单页分馏或自循环产线");
            if(supplyPerMinute==null)throw new ArgumentNullException("supplyPerMinute");
            foreach(var entry in supplyPerMinute){
                if(entry.Key==Drug||!NetInlets.ContainsKey(entry.Key))
                    throw new ArgumentException("请指定循环产线的外接原料，增产剂按足量计算","supplyPerMinute");
                if(entry.Value<0||double.IsNaN(entry.Value)||double.IsInfinity(entry.Value))
                    throw new ArgumentOutOfRangeException("supplyPerMinute");
            }
            // Parallel refinery rows first fill the upstream belt buffers.
            // A stacked station outlet can retain more than 12 minutes of feed.
            if(!IsFractionator)return SimulateFlow(refining,stock,cancel,true,duration>0?duration:1800,false,supplyPerMinute,false,0,headRates);
            return ForecastFraction(stock,cancel,supplyPerMinute,duration,headRates);
        }

        // Conservative occupancy allowance, not a second hydrogen sink.
        // A layer is vacant with probability v after k un-repacked towers.
        // Estimate stranded space by matching holes in two successive cargo
        // slots (v^2). Two entirely empty slots can be refilled normally.
        // This is a planning estimate, not a change to the conversion recipe.
        internal static double StackUse(int layers,int sincePiler,double probability){
            if(layers<=1||sincePiler<=0)return 1;
            double v=1-Math.Pow(1-probability,sincePiler);
            return 1-v*v+Math.Pow(v,2*layers);
        }
        internal static double FractionYield(int layers,int count,double probability){
            double left=1;
            for(int i=0;i<count;i++)left*=1-probability*StackUse(layers,i,probability);
            return 1-left;
        }

        // One fluid packet per second. Hydrogen already between machines is
        // neither available to the next tower nor lost to the outside world.
        sealed class Pass {
            readonly double[] flight;
            int cursor;
            internal double Utilization=1;
            internal int Tower;
            internal double Input;
            internal int Delay {get{return flight.Length;}}
            internal Pass(double seconds){flight=new double[Math.Max(1,(int)Math.Ceiling(seconds))];}
            internal double Shift(double value){
                double old=flight[cursor];flight[cursor]=value;
                cursor=(cursor+1)%flight.Length;return old;
            }
        }
        sealed class Ring {
            internal readonly List<Pass> Hops=new List<Pass>();
            internal Pass Return,Collector;
            internal double MakeUp,Throughput,Outlet,Probability,Returning,Pending;
            internal int Delay;
            // At exact makeup it takes many circuits to fill a cold return.
            // Bound the residual transient, then measure actual dispatches.
            internal int Warmup(){
                double survival=1;
                foreach(var hop in Hops)survival*=1-hop.Utilization*Probability;
                int cycles=(int)Math.Ceiling(Math.Log(1e-12)/Math.Log(survival));
                return Delay+Collector.Delay+cycles*(1+Return.Delay+Hops.Sum(h=>h.Delay));
            }
            internal double Step(int second,int measureFrom,FlowResult result){
                // Priority input is the return. Makeup fills only unoccupied
                // capacity. A full product lane holds hydrogen upstream.
                double sent=Math.Min(Pending,Outlet);
                Pending-=sent;
                double feed=Math.Min(Throughput,Returning+(second>=Delay?MakeUp:0));
                Returning-=Math.Min(Returning,feed);
                foreach(var hop in Hops){
                    double available=hop.Shift(feed);
                    if(second>measureFrom)hop.Input+=available;
                    double potential=available*hop.Utilization*Probability;
                    double converted=Math.Min(potential,Math.Max(0,Outlet*2-Pending));
                    if(second>measureFrom&&converted+1e-8<potential)result.FatalBlocked++;
                    Pending+=converted;
                    feed=available-converted;
                }
                Returning+=Return.Shift(feed);
                return Collector.Shift(sent);
            }
        }
        static bool IsConveyor(BlueprintBuilding b){return b!=null&&Stock.Belts.Contains(b.itemId);}
        FlowResult ForecastFraction(Stock stock,Func<bool> cancel,IDictionary<int,double> supplyPerMinute=null,int duration=0,
            IDictionary<int,double> headRates=null){
            var a=Layouts.Pages.Single().buildings;
            var starts=a.Where(b=>IsConveyor(b)&&b.inputObj!=null).ToLookup(b=>b.inputObj);
            var ends=a.Where(b=>IsConveyor(b)&&b.outputObj!=null).ToLookup(b=>b.outputObj);
            var rings=new List<Ring>();
            var visited=new HashSet<BlueprintBuilding>();
            foreach(var split in a.Where(b=>b.itemId==GameIds.Splitter&&b.parameters[0]==1)){
                var ring=new Ring{Throughput=30,MakeUp=30,Outlet=30,Probability=.01*(stock.Spray>0?1+stock.Acc:1)};
                var fresh=ends[split].Single(b=>b.outputToSlot==3);
                double delay=0;
                for(var b=fresh;IsConveyor(b);b=ends[b].SingleOrDefault()){
                    if(!visited.Add(b))throw new InvalidDataException("分馏补氢带重复");
                    ring.MakeUp=Math.Min(ring.MakeUp,ArmTransport.Belt(b.itemId)/60);
                    delay+=180/ArmTransport.Belt(b.itemId);
                    if(b.inputObj!=null&&Layout.Tower(b.inputObj.itemId))
                        ring.MakeUp*=Math.Min(4,Math.Max(1,b.inputObj.parameters[328]));
                    double head;
                    if(headRates!=null&&headRates.TryGetValue(b.index,out head))
                        ring.MakeUp=Math.Min(ring.MakeUp,head/60);
                }
                BoxSupply flight;
                if(HasMixedPorts && BoxSupplies.TryGetValue(GameIds.Hydrogen,out flight)){
                    ring.MakeUp=Math.Min(ring.MakeUp,flight.PerSecond);
                    delay+=flight.Delay;
                }
                ring.Delay=Math.Max(1,(int)Math.Ceiling(delay));
                var next=starts[split].Single(b=>b.inputFromSlot==1);
                int layers=1;
                var resets=new HashSet<int>();
                double transit=0,collection=0;
                while(next!=split){
                    if(next==null||!visited.Add(next))throw new InvalidDataException("分馏回流未闭合");
                    if(IsConveyor(next)){
                        ring.Throughput=Math.Min(ring.Throughput,ArmTransport.Belt(next.itemId)/60);
                        transit+=180/ArmTransport.Belt(next.itemId);
                        if(next.outputObj==split&&next.outputToSlot!=0)throw new InvalidDataException("回氢端口无优先权");
                        next=next.outputObj;
                    }else if(next.itemId==GameIds.Piler){
                        resets.Add(ring.Hops.Count);
                        layers=Math.Min(4,2*layers);
                        next=starts[next].Single();
                    }else if(next.itemId==GameIds.Fractionator){
                        if(ends[next].Single().outputToSlot!=1)throw new InvalidDataException("分馏进氢端口错误");
                        ring.Hops.Add(new Pass(transit){Tower=next.index});transit=0;
                        double travel=0;
                        var tail=starts[next].Single(b=>b.inputFromSlot==0);
                        int remaining=a.Length;
                        while(IsConveyor(tail)){
                            if(--remaining==0)throw new InvalidDataException("重氢出口循环");
                            ring.Outlet=Math.Min(ring.Outlet,ArmTransport.Belt(tail.itemId)/60);
                            travel+=180/ArmTransport.Belt(tail.itemId);
                            if(tail.outputObj==null||Layout.Tower(tail.outputObj.itemId)){
                                if(!Discharge.ContainsKey(tail.index))ring.Outlet=0;
                                break;
                            }
                            if(!IsConveyor(tail.outputObj))break;
                            tail=tail.outputObj;
                        }
                        collection=Math.Max(collection,travel);
                        next=starts[next].Single(b=>b.inputFromSlot==2);
                    }else throw new InvalidDataException("分馏环存在未知端口");
                }
                // The priority split is not a piler. Continue the last
                // un-repacked segment across it until we encounter a reset.
                int depth=resets.Count==0?0:ring.Hops.Count-resets.Max();
                for(int i=0;i<ring.Hops.Count;i++){
                    if(resets.Contains(i))depth=0;
                    ring.Hops[i].Utilization=StackUse(layers,depth++,ring.Probability);
                }
                ring.Throughput*=layers;
                ring.Return=new Pass(transit);ring.Collector=new Pass(collection);
                rings.Add(ring);
            }
            int count=rings.Sum(r=>r.Hops.Count);
            if(count==0||count!=a.Count(b=>b.itemId==GameIds.Fractionator))throw new InvalidDataException("分馏回路不完整");
            const int product=GameIds.Deuterium,window=180;
            var flow=new FlowResult{Seconds=Math.Max(1200,Math.Min(duration,86400)),Nodes=count};
            double hydrogenPerMinute;
            if(supplyPerMinute!=null&&supplyPerMinute.TryGetValue(GameIds.Hydrogen,out hydrogenPerMinute)){
                // FractionatorLine creates equal-sized parallel rings. A
                // single external quota must not be counted once per ring.
                foreach(var ring in rings){
                    ring.MakeUp=Math.Min(ring.MakeUp,hydrogenPerMinute/60/rings.Count);
                    if(duration<=0)flow.Seconds=Math.Max(flow.Seconds,ring.Warmup()+window);
                }
            }
            if(duration<=0&&headRates!=null&&headRates.Count>0)
                foreach(var ring in rings)flow.Seconds=Math.Max(flow.Seconds,ring.Warmup()+window);
            int measureFrom=flow.Seconds-window;
            double made=0,measured=0;
            for(int second=1;second<=flow.Seconds;second++){
                if((second&15)==0&&cancel!=null&&cancel())throw new OperationCanceledException();
                double sent=0;
                foreach(var ring in rings)sent+=ring.Step(second,measureFrom,flow);
                made+=sent;
                if(made>=1&&!flow.First.ContainsKey(product))flow.First[product]=second;
                if(second>measureFrom)measured+=sent;
            }
            flow.Made[product]=made;flow.Upper[product]=Capacity[product];
            flow.Delivered[product]=flow.Rate[product]=60*measured/window;
            flow.Fulfilment=Math.Min(1,flow.Rate[product]/SpecialTarget);
            if(flow.Fulfilment<FlowResult.Target)flow.Worst=product;
            if(supplyPerMinute!=null){
                flow.Starved=new Dictionary<int,int>();
                foreach(var ring in rings){
                    // Later towers naturally see less hydrogen even at full feed.
                    double expected=ring.Throughput;
                    foreach(var hop in ring.Hops){
                        if(flow.Worst==product&&!flow.HasFatalStop&&hop.Input/window+1e-8<expected)
                            flow.Starved[hop.Tower]=GameIds.Hydrogen;
                        expected*=1-hop.Utilization*ring.Probability;
                    }
                }
            }
            return flow;
        }
    }
}
