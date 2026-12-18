using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    // Optional offline experiment. Durations use one-based seconds, rates use
    // items/minute. Each demand station sends its own fleet to collect goods.
    internal sealed class DeliveryScenario {
        // Zero samples the last half of the run, as in the finite feed audit.
        internal int Seconds=21600, SampleSeconds=0;
        internal int Drones=int.MaxValue, Ships=int.MaxValue, Couriers=int.MaxValue;
        internal double LocalMetres=100*Math.PI, RemoteLY=5, WarpersPerMinute=double.MaxValue;
        // Cut one external supply (0 = all) during [Cut,Resume). A cut
        // affects new dispatches only. Cargo in transit still arrives.
        internal int Item=0, Cut=1, Resume=1;
        internal readonly Dictionary<int,double> Feed=new Dictionary<int,double>();

        internal void Validate(Dictionary<int,double> external) {
            if(Seconds<1800 || Seconds>86400 || SampleSeconds<0 || SampleSeconds>Seconds ||
               Cut<1 || Resume<Cut || Resume>Seconds+1 ||
               Drones<0 || Ships<0 || Couriers<0 || !(LocalMetres>=0 && LocalMetres<double.PositiveInfinity) ||
               !(RemoteLY>=.2*GalaxyData.AU/GalaxyData.LY && RemoteLY<double.PositiveInfinity) ||
               !(WarpersPerMinute>=0 && WarpersPerMinute<double.PositiveInfinity))
                throw new ArgumentOutOfRangeException("scenario");
            if(Item!=0 && !external.ContainsKey(Item))throw new ArgumentException("只能中断外接原料");
            foreach(var pair in Feed)
                if(!external.ContainsKey(pair.Key) || !(pair.Value>=0 && pair.Value<=external[pair.Key]))
                    throw new ArgumentException("外料配额须介于零和标注的净用量之间");
        }
    }

    internal sealed class DeliveryAudit {
        internal readonly double[] Output;
        internal int First,ConstrainedSlots,FatalBlocked,SideBlocked;
        internal DeliveryAudit(double[] output){Output=output;}
        internal double Rate(int from,int through) {
            if(from<1 || from>through || through>=Output.Length)throw new ArgumentOutOfRangeException();
            double total=0;
            for(int i=from;i<=through;i++)total+=Output[i];
            return total*60/(through-from+1);
        }
    }

    public sealed partial class ChainSheets {
        // One budget per item, shared between all physical pages including
        // identical copies. Transit delays apply to measured exports and fresh
        // supply alike. Unaccepted upstream exports are taken away externally.
        sealed class Arrival {
            internal int Item,Delay,Cut,Resume;
            internal double Share,External,PerSecond,Room;
            internal double[] Upstream;
            internal Buffer Source;
            internal void Tick(int second) {
                int sent=second-Delay;
                if(sent<1)return;
                double outside=sent>=Cut && sent<Resume ? 0 : External;
                double made=Upstream==null ? 0 : Upstream[sent];
                double received=Math.Min(PerSecond,(outside+made)*Share);
                // A direct inlet has no storage beyond the belt itself.
                Source.Rate=Room==0 ? received :
                    Math.Min(Room,Math.Max(0,Source.Rate-Source.Sent)+received);
            }
        }

        sealed class DeliveryReplay {
            internal int Couriers,Copies;
            internal Arrival[] Inputs;
            internal Dictionary<int,double[]> Exports;
            internal void Bind(Dictionary<int,Buffer> joins) {
                foreach(var item in Inputs) {
                    item.Source=joins[item.Item];
                    item.Source.Rate=0;
                }
            }
            internal void Arrive(int second) {
                foreach(var item in Inputs)item.Tick(second);
            }
            internal void Export(int second,int item,double amount) {
                double[] series;
                if(Exports.TryGetValue(item,out series))series[second]+=amount*Copies;
            }
        }

        // Several belts can draw from one slot. Split *unrounded* demand
        // between stations by their port labels, charging each slot once.
        sealed class DemandSlot {
            internal BlueprintBuilding Station;
            internal Arrival Inlet;
            internal bool Remote;
            internal double Weight,Load;
            internal int Room;
        }

        static int BudgetFleet(BlueprintData bp,Dictionary<int,Arrival> inputs,FacilityProfile tech,
            DeliveryScenario scenario) {
            var slots=new List<DemandSlot>();
            var lines=bp.buildings.Where(b=>Stock.Belts.Contains(b.itemId) && b.inputObj!=null &&
                Layout.Tower(b.inputObj.itemId)).GroupBy(b=>new{
                    Station=b.inputObj, Slot=b.inputObj.parameters[193+4*b.inputFromSlot]-1});
            foreach(var line in lines) {
                var t=line.Key.Station;
                var config=t.parameters;
                int start=6*line.Key.Slot;
                if(config[328]<1 || config[328]>4 || config[start+3]<1)
                    throw new InvalidDataException("需求塔叠层或货槽容量无效");
                Arrival inlet;
                if(!inputs.TryGetValue(config[start],out inlet))continue; // separately supplied coater
                slots.Add(new DemandSlot{Inlet=inlet,Station=t,Room=config[start+3],
                    Remote=config[start+1]!=2,Weight=line.Sum(b=>b.parameters.Length>1?
                        Math.Max(1,b.parameters[1]):1.0)});
            }
            foreach(var inlet in inputs.Values) {
                var ports=slots.Where(s=>s.Inlet==inlet).ToArray();
                if(ports.Length==0 && inlet.PerSecond>0)throw new InvalidDataException("缺少需求塔货槽");
                double weight=ports.Sum(s=>s.Weight);
                foreach(var slot in ports)slot.Load=inlet.PerSecond*slot.Weight/weight;
                inlet.PerSecond=0;
            }
            int limited=0;
            foreach(var group in slots.GroupBy(s=>new{s.Station,s.Remote})) {
                // A dual-mode slot uses local transport. Remote-only slots
                // share ships and two warpers per round trip, never both fleets.
                bool remote=group.Key.Remote;
                int bays=remote ? tech.ShipBays : group.Key.Station.itemId==GameIds.PLS ?
                    tech.LocalBays : tech.StellarBays;
                int fleet=Math.Max(0,Math.Min(bays,remote ? scenario.Ships : scenario.Drones));
                int carry=remote ? tech.ShipCarry : tech.DroneCarry;
                double seconds=remote ? tech.WarpDrive && tech.ShipSpeed>0 && tech.WarpSpeed>0 ?
                    TowerEstimate.RoundTrip(tech,scenario.RemoteLY) : double.PositiveInfinity :
                    tech.DroneSpeed>0 ? 2*(scenario.LocalMetres/tech.DroneSpeed+2) : double.PositiveInfinity;
                double trips=fleet/seconds;
                if(remote)trips=Math.Min(trips,scenario.WarpersPerMinute/120);
                double needed=carry<=0 ? double.PositiveInfinity : group.Sum(s=>s.Load/Math.Min(s.Room,carry));
                double fraction=needed>0 ? Math.Min(1,trips/needed) : 1;
                foreach(var slot in group) {
                    var inlet=slot.Inlet;
                    inlet.Room+=slot.Room;
                    inlet.Delay=Math.Max(inlet.Delay,(int)Math.Ceiling(Math.Min(scenario.Seconds,seconds)));
                    inlet.PerSecond+=fraction*slot.Load;
                    if(fraction<1 && slot.Load>0)limited++;
                }
            }
            return limited;
        }

        // Replay the original page simulations in dependency order. Never
        // fabricate initial stock for a cross-page cycle. No replay writes to
        // Trial, a cached forecast, station parameters or a selected layout.
        internal DeliveryAudit AuditDeliveries(SupplyChain plan,Stock stock,DeliveryScenario scenario,
            Func<bool> cancel=null) {
            if(cancel!=null && cancel())throw new OperationCanceledException();
            if(plan==null || scenario==null || stock==null)throw new ArgumentNullException();
            if(SpecialLine || IntegratedMall || (!Single && !Modular) || plan.Active.Any(n=>n.Borrow>0) ||
                plan.Steps.Count(n=>n.IsFinal)!=1)throw new InvalidOperationException("需要单目标普通产线");
            var external=plan.Active.Where(n=>n.Recipe==null && n.Import>0).ToDictionary(n=>n.Id,n=>n.Import);
            scenario.Validate(external);
            foreach(var limit in scenario.Feed)external[limit.Key]=limit.Value;
            var target=plan.Steps.Single(n=>n.IsFinal);
            var pending=Modular ? new List<ModulePage>(moduleChecks) : new List<ModulePage>{
                new ModulePage{Sub=plan,Pick=this,Copies=1,Exports=new Dictionary<int,double>{{target.Id,target.Final}}}};
            var logical=LogicalPages.Layouts;
            if(pending.Sum(m=>m.Copies)!=logical.Pages.Count)
                throw new InvalidOperationException("缺少完整的模块供料数据");
            var published=new Dictionary<ModulePage,BlueprintData>();
            var demand=new Dictionary<int,double>();
            var suppliers=new Dictionary<int,int>();
            int offset=0;
            foreach(var page in pending) {
                // Assembly may lower the storage limit of an internal slot
                // after selecting a page. Read that limit from the actual copy.
                published.Add(page,logical.Pages[offset]);
                offset+=page.Copies;
                foreach(var n in page.Sub.Active.Where(n=>n.Recipe==null && n.Import>0))
                    Plan.Add(demand,n.Id,page.Copies*n.Import);
                foreach(int id in page.Exports.Keys.Concat(page.Pick.Surplus.Keys))AddBill(suppliers,id,1);
            }
            var ids=suppliers.Keys.Where(id=>id==target.Id || demand.ContainsKey(id)).ToArray();
            // At most 64 MiB of timelines, one per shared material, never per
            // machine or per copy. TrialFlow already polls every sixteen ticks.
            if((long)ids.Length*(scenario.Seconds+1)>8388608)throw new InvalidOperationException("供料时间序列过长");
            var history=ids.ToDictionary(id=>id,id=>new double[scenario.Seconds+1]);
            var report=new DeliveryAudit(history[target.Id]);
            while(pending.Count>0) {
                if(cancel!=null && cancel())throw new OperationCanceledException();
                var page=pending.FirstOrDefault(p=>p.Sub.Active.Where(n=>n.Recipe==null && n.Import>0)
                    .All(n=>!suppliers.ContainsKey(n.Id) || suppliers[n.Id]==0));
                if(page==null)throw new InvalidOperationException("跨页回路缺少明确的启动库存");
                pending.Remove(page);
                var inputs=new Dictionary<int,Arrival>();
                foreach(var n in page.Sub.Active.Where(n=>n.Recipe==null)) {
                    var inlet=new Arrival{Item=n.Id,PerSecond=n.Import/60,
                        External=PlantBalance.At(external,n.Id)/60,Share=n.Import>0 ? n.Import/demand[n.Id] : 0,
                        Cut=scenario.Cut,Resume=(scenario.Item==0 || scenario.Item==n.Id)?scenario.Resume:1};
                    history.TryGetValue(n.Id,out inlet.Upstream);
                    inputs.Add(n.Id,inlet);
                }
                var bp=published[page];
                Layout.Validate(bp);
                if(page.Pick.TowerIn)
                    {
                        var towerInputs=inputs;
                        if(page.Pick.HasMixedPorts){
                            var ports=InletPolicy.Ports(bp);
                            towerInputs=inputs.Where(p=>ports.ContainsKey(p.Key)&&ports[p.Key]==InletKind.Station)
                                .ToDictionary(p=>p.Key,p=>p.Value);
                        }
                        report.ConstrainedSlots+=page.Copies*BudgetFleet(bp,towerInputs,stock.Facilities,scenario);
                    }
                var replay=new DeliveryReplay{Inputs=inputs.Values.ToArray(),Exports=history,
                    Couriers=scenario.Couriers,Copies=page.Copies};
                int sample=scenario.SampleSeconds==0 ? scenario.Seconds/2 : scenario.SampleSeconds;
                var flow=page.Pick.SimulateFlow(page.Sub,stock,cancel,true,scenario.Seconds,false,
                    inputs.Keys.ToDictionary(id=>id,id=>0.0),page.Exports.Count>1,sample,replay:replay);
                report.FatalBlocked+=page.Copies*flow.FatalBlocked;
                report.SideBlocked+=page.Copies*flow.SteadySideBlocked;
                foreach(int id in page.Exports.Keys.Concat(page.Pick.Surplus.Keys))suppliers[id]--;
            }
            double made=0;
            for(int i=1;i<=scenario.Seconds;i++) {
                made+=report.Output[i];
                if(made>=1){report.First=i;break;}
            }
            return report;
        }
    }
}
