using System;
using System.Linq;
using System.Collections.Generic;
namespace FactoryCompass {
    // Live, read-only observations. Only consecutive observations of the same
    // equipment, item and symptom are displayed. Dense belts may still flow.
    internal sealed class Observation {
        public int Group,Entity,Item,Product,Value,Hits,Count,Sample,Related;
        public long Since;
        public Fault Kind;
        public double Lost;
        public string Note,Tip;
        // Every product of the recipe. A co-product can be the scarce one.
        public int[] Outputs;
        // Samples in a row, not capped like Hits.
        internal int Seen;
        // Worth listing as new. Once it is, it stays until it ends.
        internal bool Shown;
        internal bool Listed(bool early){return Hits>=3||early&&Shown;}
        internal Observation Counted(int count){
            var o=(Observation)MemberwiseClone();o.Count=count;return o;
        }
    }
    internal sealed class FactoryScan {
        // A lookup happens for each alert and each belt inspected, even on a
        // quiet planet. The key must compare all three fields without boxing.
        struct Symptom : IEquatable<Symptom> {
            readonly int entity,item;
            readonly string note;
            internal Symptom(int entity,int item,string note){this.entity=entity;this.item=item;this.note=note;}
            public bool Equals(Symptom other){
                return entity==other.entity&&item==other.item&&note==other.note;
            }
            public override bool Equals(object other){return other is Symptom&&Equals((Symptom)other);}
            public override int GetHashCode(){
                unchecked{return ((entity*397)^item)*397^(note==null?0:note.GetHashCode());}
            }
        }
        readonly Dictionary<Symptom,Observation> history=new Dictionary<Symptom,Observation>();
        public Diagnosis PowerIssue;
        internal int GridSamples;
        internal readonly Dictionary<int,int> ProducerCounts=new Dictionary<int,int>();
        // Items that some sampled machine on this planet takes in. Silos,
        // ejectors and turrets are not sampled.
        internal readonly HashSet<int> Used=new HashSet<int>();
        // Items that a tower sends out and still has room for.
        internal readonly HashSet<int> Exports=new HashSet<int>();
        internal IEnumerable<Observation> Observations {get{return history.Values;}}
        readonly Dictionary<int,double> rates=new Dictionary<int,double>();
        // Nominal output foregone per minute if this sample persists.
        // Unknown rates (research hashes, logistics, generators) stay unknown.
        internal static double OutputRate(RecipeExecuteData recipe,int speed,int extra,int product){
            if(recipe==null||recipe.timeSpend<=0||recipe.products==null||recipe.productCounts==null||speed<=0)return 0;
            int index=Array.IndexOf(recipe.products,product);
            if(index<0||index>=recipe.productCounts.Length)return 0;
            double batches=(double)speed/recipe.timeSpend;
            if(extra>0&&recipe.extraTimeSpend>0)batches+=(double)extra/recipe.extraTimeSpend;
            return 3600*batches*recipe.productCounts[index];
        }
        void CountProducer(int product){
            int n;ProducerCounts.TryGetValue(product,out n);ProducerCounts[product]=n+1;
        }
        internal static int FuelTarget(PowerGeneratorComponent generator,int[][] needs){
            if(generator.curFuelId>0)return generator.curFuelId;
            if(generator.fuelId>0)return generator.fuelId;
            int mask=generator.fuelMask;
            if(needs==null||mask<=0||mask>=needs.Length)return 0;
            var compatible=needs[mask];
            return compatible!=null&&compatible.Length==1?compatible[0]:0;
        }
        // Grouped on demand. Nobody looks at most background samples.
        List<Observation> rows,found;
        public List<Observation> Rows {get{return rows??(rows=Listing(false));}}
        // With what is new and not confirmed yet.
        internal List<Observation> Found {get{return found??(found=Listing(true));}}
        // A state is new after one sample. A wait needs a few, or machines that
        // pause would come and go. Just after landing two are enough.
        bool New(Fault kind,int seen){
            return kind!=Fault.Other&&(!Flow(kind)||seen>=(Settled?4:2));
        }
        public int Samples,Workshops,Labs,Stations,Boxes,Paths;
        public bool Partial;
        public PlanetFactory Factory;
        long tick=-1,watched;
        int pathCursor=1;
        // Long enough to walk to a marked machine and come back. A signal seen
        // before and after the gap still holds, a repaired one drops out.
        internal const int MemoryTicks=36000;
        internal int Seconds {get{return (int)(watched/60);}}
        // Not before a wait can be confirmed as well.
        internal bool Settled {get{return watched>=LastingTicks&&Samples>=LastingSamples;}}
        internal bool Recent(PlanetFactory f,long now){return f!=null&&f==Factory&&tick>=0&&now>=tick&&now-tick<=MemoryTicks;}
        public static bool HasDeficit(PlanetFactory f,int entity){
            if(entity<=0||entity>=f.entityCursor||f.entityPool[entity].id!=entity)return false;
            var net=Network(f,f.entityPool[entity].powerConId);
            return DiagnosticClosedLoop.MissingJoules(net)>0;
        }
        public static double Power(PlanetFactory f,int pc){
            var net=Network(f,pc);
            return net==null?0:net.consumerRatio;
        }
        static PowerNetwork Network(PlanetFactory f,int pc){
            var s=f.powerSystem;
            if(s==null||s.consumerPool==null||s.netPool==null||pc<1||pc>=s.consumerCursor||pc>=s.consumerPool.Length||s.consumerPool[pc].id!=pc)return null;
            int key=s.consumerPool[pc].networkId;
            if(key<=0||key>=s.netCursor||key>=s.netPool.Length||s.netPool[key]==null||s.netPool[key].id!=key)return null;
            return s.netPool[key];
        }
        // Machines pause between batches and a drone trip leaves a gap, so a
        // flow signal must last this long. Power and logistics are states.
        internal const int LastingTicks=600;
        // Fewer samples would confirm machines that merely happened to pause
        // at each of them, so sparse reading in the background takes longer.
        internal const int LastingSamples=8;
        const int ViewedTicks=60,QuietTicks=150;
        // A fixed interval can keep step with a production cycle and meet the
        // same short pause every time. These steps, 60 to 100 and 150 to
        // 300 ticks, were tried against cycles of 30 to 600 ticks that pause for
        // three tenths of the time.
        int Interval(bool viewed){
            return viewed||!Settled?ViewedTicks+Samples*8%41:QuietTicks+Samples*21%151;
        }
        internal static bool Flow(Fault kind){return kind==Fault.Input||kind==Fault.Matrix||kind==Fault.Blocked;}
        void Flag(int k,int entity,int item,int product,string msg,string fix,int value=0,Fault kind=Fault.Other,int related=0,int[] outputs=null){
            if(entity<=0||entity>=Factory.entityCursor||Factory.entityPool[entity].id!=entity)return;
            // One lab can lack several matrices, and a station can lack both
            // drones and vessels. Count each facility once per symptom.
            var key=new Symptom(entity,item,msg);
            Observation prior;
            int count=1,seen=1;
            bool shown=false;
            long since=tick;
            if(history.TryGetValue(key,out prior)&&prior.Product==product&&prior.Related==related){
                int more=prior.Sample==Samples?0:1;
                count=prior.Hits+more;seen=prior.Seen+more;since=prior.Since;shown=prior.Shown;
            }
            // Three hits mean confirmed everywhere else in this feature.
            if(Flow(kind)&&(tick-since<LastingTicks||seen<LastingSamples))count=Math.Min(count,2);
            double lost;rates.TryGetValue(entity,out lost);
            if(kind==Fault.Unpowered)lost*=Math.Max(0,1-value/100.0);
            history[key]=new Observation{Entity=entity,Group=k,Item=item,Product=product,Note=msg,Lost=lost,
                Tip=fix,Hits=count,Seen=seen,Shown=shown||New(kind,seen),Value=value,Sample=Samples,Kind=kind,Related=related,Since=since,Outputs=outputs};
        }
        bool Brownout(int entity,int pc,int product){
            double power=Power(Factory,pc);
            if(power>=DiagnosticClosedLoop.GridThreshold)return false;
            Flag(1,entity,product,product,power<.01?"设备没电":"供电不足","检查电网覆盖和发电余量",(int)(power*100),Fault.Unpowered);
            return true;
        }
        // A starved inlet can be correlated with an empty remote demand slot.
        // Count individual ILS, not all towers displaying the same warper alert.
        public Diagnosis MissingWarper(int item){
            var tr=Factory==null?null:Factory.transport;
            if(tr==null||tr.stationPool==null)return null;
            int count=0,first=int.MaxValue;
            foreach(var alert in history.Values){
                if(alert.Kind!=Fault.Warper||alert.Hits<3||alert.Entity>=Factory.entityCursor)continue;
                int slot=Factory.entityPool[alert.Entity].stationId;
                if(slot<=0||slot>=tr.stationCursor||slot>=tr.stationPool.Length)continue;
                var tower=tr.stationPool[slot];
                if(tower==null||tower.entityId!=alert.Entity||tower.storage==null)continue;
                if(!tower.storage.Any(bin=>bin.itemId==item&&bin.remoteLogic==ELogisticStorage.Demand&&bin.count<=0))continue;
                first=Math.Min(first,tower.entityId);count++;
            }
            return count>0?new Diagnosis(Fault.Warper,first,GameIds.SpaceWarper,count):null;
        }
        public void Read(PlanetFactory f,long now){
            foreach(var step in Sample(f,now)){}
        }
        // Unwatched, the planet is read less often once it has settled.
        internal bool Due(PlanetFactory f,long now,bool viewed=true){
            return f!=Factory||tick<0||now<tick||now-tick>=Interval(viewed);
        }
        // Build into a fresh scan so renderers never see half a planet.
        internal IEnumerable<int> Sample(PlanetFactory f,long now,FactoryScan previous=null,Action<int,int> register=null){
            if(f==null||f.factorySystem==null)yield break;
            if(previous!=null&&previous.Recent(f,now)){
                Factory=f;tick=previous.tick;watched=previous.watched;pathCursor=previous.pathCursor;
                Samples=previous.Samples;GridSamples=previous.GridSamples;
                foreach(var pair in previous.history){
                    if((history.Count&63)==0)yield return 0;
                    history.Add(pair.Key,pair.Value);
                }
            }
            if(!Recent(f,now)){Factory=f;history.Clear();Samples=0;pathCursor=1;tick=-1;watched=0;}
            if(tick>=0&&now-tick<ViewedTicks)yield break;
            // Time spent away from the page was not observed.
            if(tick>=0)watched+=Math.Min(now-tick,300);
            rows=found=null;
            tick=now;Samples++;Workshops=Labs=Stations=Boxes=Paths=0;Partial=false;
            var sys=f.factorySystem;
            foreach(var step in DiagnosticClosedLoop.ReadGrid(f.powerSystem,d=>PowerIssue=d))yield return step;
            GridSamples=PowerIssue==null?0:Samples==1?1:GridSamples+1;
            ProducerCounts.Clear();Used.Clear();Exports.Clear();rates.Clear();
            for(int i=1;i<sys.assemblerCursor;i++) {
                if((i&15)==1)yield return 0;
                var a=sys.assemblerPool[i];if(a.id!=i||a.recipeId<=0)continue;
                var r=LDB.recipes.Select(a.recipeId);if(r==null||r.Results.Length==0)continue;
                Workshops++;int product=r.Results[0];
                foreach(int item in r.Items)Used.Add(item);
                if(register!=null)register(a.entityId,a.recipeId);
                rates[a.entityId]=OutputRate(a.recipeExecuteData,a.speedOverride>0?a.speedOverride:a.speed,a.extraSpeed,product);
                for(int j=0;j<r.Results.Length;j++)if(Array.IndexOf(r.Results,r.Results[j])==j)CountProducer(r.Results[j]);
                if(Brownout(a.entityId,a.pcId,product))continue;
                if(a.replicating)continue;
                int blocked=DiagnosticClosedLoop.BlockedProduct(a.recipeExecuteData,a.produced,a.time,a.recipeType);
                if(blocked>0){
                    rates[a.entityId]=OutputRate(a.recipeExecuteData,a.speedOverride>0?a.speedOverride:a.speed,a.extraSpeed,blocked);
                    Flag(3,a.entityId,blocked,product,"出料口堵住了","看看出料的传送带、下游和箱子是不是满了",kind:Fault.Blocked);
                    continue;
                }
                if(a.served==null)continue;
                for(int j=0;j<r.Items.Length&&j<a.served.Length;j++)if(a.served[j]<r.ItemCounts[j])
                    Flag(2,a.entityId,r.Items[j],product,"等原料","检查进料带和分拣器",kind:Fault.Input,outputs:r.Results);
            }
            if(sys.labPool!=null)for(int i=1;i<sys.labCursor;i++){
                if((i&15)==1)yield return 0;
                var a=sys.labPool[i];if(a.id!=i)continue;
                if(!a.researchMode&&a.recipeId>0){
                    var r=LDB.recipes.Select(a.recipeId);if(r==null||r.Results.Length==0)continue;
                    Labs++;int product=r.Results[0];
                    foreach(int item in r.Items)Used.Add(item);
                    if(register!=null)register(a.entityId,a.recipeId);
                    rates[a.entityId]=OutputRate(a.recipeExecuteData,a.speedOverride>0?a.speedOverride:a.speed,a.extraSpeed,product);
                    for(int j=0;j<r.Results.Length;j++)if(Array.IndexOf(r.Results,r.Results[j])==j)CountProducer(r.Results[j]);
                    if(Brownout(a.entityId,a.pcId,product))continue;
                    if(a.replicating)continue;
                    int blocked=DiagnosticClosedLoop.BlockedProduct(a.recipeExecuteData,a.produced,a.time,ERecipeType.Research,a.speedOverride);
                    if(blocked>0){
                        rates[a.entityId]=OutputRate(a.recipeExecuteData,a.speedOverride>0?a.speedOverride:a.speed,a.extraSpeed,blocked);
                        Flag(3,a.entityId,blocked,product,"研究站出料口堵住了","看看矩阵有没有及时取走",kind:Fault.Blocked);
                        continue;
                    }
                    if(a.served==null)continue;
                    for(int j=0;j<r.Items.Length&&j<a.served.Length;j++)if(a.served[j]<r.ItemCounts[j])
                        Flag(2,a.entityId,r.Items[j],product,"等原料","检查研究站进料带和分拣器",kind:Fault.Input,outputs:r.Results);
                }else if(a.researchMode&&a.techId>0){
                    Labs++;
                    if(LabComponent.matrixIds!=null&&LabComponent.matrixPoints!=null)
                        for(int j=0;j<Math.Min(LabComponent.matrixIds.Length,LabComponent.matrixPoints.Length);j++)
                            if(LabComponent.matrixPoints[j]>0)Used.Add(LabComponent.matrixIds[j]);
                    if(Brownout(a.entityId,a.pcId,GameIds.MatrixLab))continue;
                    if(a.replicating||a.matrixServed==null)continue;
                    foreach(int m in DiagnosticClosedLoop.MissingMatrices(LabComponent.matrixIds,LabComponent.matrixPoints,a.matrixServed))
                        Flag(2,a.entityId,m,GameIds.MatrixLab,"科研缺矩阵","检查这种矩阵的供料",kind:Fault.Matrix);
                }
            }
            if(sys.fractionatorPool!=null)for(int i=1;i<sys.fractionatorCursor;i++){
                if((i&15)==1)yield return 0;
                var fr=sys.fractionatorPool[i];if(fr.id!=i)continue;
                Workshops++;
                CountProducer(GameIds.Deuterium);Used.Add(GameIds.Hydrogen);
                if(Brownout(fr.entityId,fr.pcId,GameIds.Deuterium))continue;
                if(fr.isWorking)continue;
                if(fr.productOutputCount>=fr.productOutputMax){
                    Flag(3,fr.entityId,GameIds.Deuterium,GameIds.Deuterium,"分馏塔的重氢送不出去","检查重氢出料带和成品仓",kind:Fault.Blocked);
                }else if(fr.fluidInputCount==0){
                    Flag(2,fr.entityId,GameIds.Hydrogen,GameIds.Deuterium,"分馏塔缺氢","检查氢的进料带和回流带",kind:Fault.Input);
                }
            }
            var ps=f.powerSystem;
            if(ps!=null&&ps.genPool!=null)for(int i=1;i<ps.genCursor;i++){
                if((i&15)==1)yield return 0;
                var g=ps.genPool[i];
                if(g.id!=i||g.photovoltaic||g.gamma||g.fuelMask==0||g.useFuelPerTick<=0)continue;
                if(g.fuelId>0)Used.Add(g.fuelId);
                // On the last charge the stack and fuelHeat are cleared,
                // but fuelEnergy still powers the generator until exhausted.
                if(g.fuelCount==0&&g.fuelEnergy<=0){
                    int proto=g.entityId>0&&g.entityId<f.entityCursor?f.entityPool[g.entityId].protoId:GameIds.ThermalPlant;
                    int fuel=FuelTarget(g,ItemProto.fuelNeeds);
                    if(fuel<=0)fuel=proto;
                    Flag(1,g.entityId,fuel,proto,"发电机缺燃料","检查燃料的进料带、分拣器和上游供应",kind:Fault.GeneratorFuel);
                }
            }
            var tr=f.transport;
            var flights=new LocalFlights();
            var localDroneSenders=new HashSet<int>();
            var remoteShipSenders=new HashSet<int>();
            if(tr!=null&&tr.stationPool!=null)for(int i=1;i<tr.stationCursor;i++){
                if((i&15)==1)yield return 0;
                var s=tr.stationPool[i];
                if(s==null||s.id!=i||s.isCollector||s.storage==null)continue;
                flights.Include(s);
                foreach(var bin in s.storage)if(bin.itemId>0&&bin.count<bin.max&&
                    (bin.localLogic==ELogisticStorage.Supply||bin.remoteLogic==ELogisticStorage.Supply))Exports.Add(bin.itemId);
                if(s.idleDroneCount+s.workDroneCount<=0||Power(f,s.pcId)<DiagnosticClosedLoop.GridThreshold)continue;
                for(int j=0;j<s.storage.Length;j++)if(s.storage[j].itemId>0&&s.storage[j].localLogic==ELogisticStorage.Supply)localDroneSenders.Add(s.storage[j].itemId);
            }
            var gt=GameMain.data!=null?GameMain.data.galacticTransport:null;
            if(gt!=null&&gt.stationPool!=null)for(int i=1;i<gt.stationCursor;i++){
                if((i&15)==1)yield return 0;
                var s=gt.stationPool[i];
                if(s==null||s.gid!=i||s.storage==null||s.idleShipCount+s.workShipCount<=0)continue;
                for(int j=0;j<s.storage.Length;j++)if(s.storage[j].itemId>0&&s.storage[j].remoteLogic==ELogisticStorage.Supply)remoteShipSenders.Add(s.storage[j].itemId);
            }
            if(tr!=null&&tr.stationPool!=null)for(int i=1;i<tr.stationCursor;i++){
                if((i&15)==1)yield return 0;
                var s=tr.stationPool[i];if(s==null||s.id!=i||s.isCollector)continue;
                Stations++;
                int proto=s.isVeinCollector?GameIds.MiningMachine:s.isStellar?GameIds.ILS:GameIds.PLS;
                if(Brownout(s.entityId,s.pcId,proto))continue;
                if(!s.isVeinCollector&&s.storage!=null)foreach(var bin in s.storage){
                    int angle,range,supplier;
                    if(flights.OutOfRange(s,bin,out angle,out range,out supplier))
                        Flag(4,s.entityId,bin.itemId,proto,"运输机飞不到","两座塔相距 "+angle+"°，运输机最远飞 "+range+"°",angle,Fault.Range,supplier);
                }
                foreach(var missing in DiagnosticClosedLoop.Station(s,localDroneSenders,remoteShipSenders)){
                    if(missing.Kind==Fault.Warper)
                        Flag(4,s.entityId,missing.Item,proto,"星际塔缺翘曲器","放入空间翘曲器，或给塔加一格翘曲器的本地需求",kind:missing.Kind);
                    else if(missing.Kind==Fault.Drone)
                        Flag(4,s.entityId,missing.Item,proto,"两端都没有运输机","在需求塔或本地供货塔放入运输机",kind:missing.Kind);
                    else Flag(4,s.entityId,missing.Item,proto,"两端都没有运输船","在需求塔或星际供货塔放入运输船",kind:missing.Kind);
                }
            }
            var senders=new HashSet<int>();
            if(tr!=null)for(int i=1;i<tr.dispenserCursor;i++){
                if((i&15)==1)yield return 0;
                var d=tr.dispenserPool[i];if(d!=null&&d.id==i&&d.storageMode==EStorageDeliveryMode.Supply&&d.workCourierCount+d.idleCourierCount>0&&Power(f,d.pcId)>=DiagnosticClosedLoop.GridThreshold)
                    senders.Add(d.filter);
            }
            if(tr!=null)for(int i=1;i<tr.dispenserCursor;i++){
                if((i&15)==1)yield return 0;
                var d=tr.dispenserPool[i];if(d==null||d.id!=i||d.filter<=0||d.storage==null||d.storageMode!=EStorageDeliveryMode.Demand)continue;
                Boxes++;
                if(!Brownout(d.entityId,d.pcId,d.filter)){
                    if(d.storage.GetItemCount(d.filter)>0)continue;
                    if(d.pairCount==0)Flag(4,d.entityId,d.filter,d.filter,"没有供货的箱子","检查供货箱的模式、物品和距离",kind:Fault.Delivery);
                    else if(d.workCourierCount+d.idleCourierCount==0&&!senders.Contains(d.filter))
                        Flag(4,d.entityId,d.filter,d.filter,"两端都没有运输机","选一端放入配送运输机",kind:Fault.Delivery);
                    else Flag(4,d.entityId,d.filter,d.filter,"需求箱总是空的","可能还在路上，也可能一到货就被取走",d.workCourierCount);
                }
            }
            var t=f.cargoTraffic;
            // Scan a bounded rotating window. Keep results until a path is
            // checked again, evict removed entities even outside the window.
            if(t!=null&&t.pathCursor>1){
                int remaining=t.pathCursor-1,budget=240000;
                while(remaining>0&&budget>0&&Paths<480){
                    if((remaining&7)==0)yield return 0;
                    if(t.pathCursor<=1)break;
                    if(pathCursor>=t.pathCursor)pathCursor=1;
                    int i=pathCursor++;remaining--;
                    var path=t.pathPool[i];
                    if(path==null||path.id!=i||path.buffer==null||path.belts==null||path.belts.Count<1)continue;
                    int key=path.belts[0];if(key<1||key>=t.beltCursor||t.beltPool[key].id!=key)continue;
                    int eid=t.beltPool[key].entityId;
                    int len=Math.Min(10000,Math.Min(path.pathLength,path.buffer.Length)),marks=0;
                    if(len<60){history.Remove(new Symptom(eid,0,"带上货物密集"));continue;}
                    Paths++;budget-=len;
                    for(int k=0;k<len;k++)if(path.buffer[k]==CargoPath.kCargoSign)marks++;
                    int percent=Math.Min(100,100*marks*CargoPath.kCargoLength/len);
                    if(percent>=85)Flag(3,eid,0,0,"带上货物密集","看下游是否取货，满带也能正常运行",percent);
                    else history.Remove(new Symptom(eid,0,"带上货物密集"));
                }
                Partial=remaining>0;
            }
            int seen=0;
            List<Symptom> expired=null;
            foreach(var entry in history){
                if((seen++&63)==0)yield return 0;
                var r=entry.Value;int id=r.Entity;
                if(r.Item>0?r.Sample!=Samples:id>=f.entityCursor||f.entityPool[id].id!=id||f.entityPool[id].beltId<=0||t==null){
                    if(expired==null)expired=new List<Symptom>();
                    expired.Add(entry.Key);
                }
            }
            if(expired!=null)foreach(var key in expired){
                if((seen++&63)==0)yield return 0;
                history.Remove(key);
            }
        }
        List<Observation> Listing(bool early){
            return history.Values.Where(o=>o.Listed(early))
                .GroupBy(o=>new{o.Group,o.Note,o.Item,o.Product,Sure=o.Hits>=3}).Select(g=>g.OrderByDescending(v=>v.Hits).ThenBy(v=>v.Entity).First().Counted(g.Count()))
                .OrderBy(o=>o.Group).ThenByDescending(o=>o.Count).ThenBy(o=>o.Entity).ThenBy(o=>o.Item).ThenBy(o=>o.Kind).ToList();
        }
    }
}
