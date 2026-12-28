using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    // One building site, from the first construction drone to the measured
    // output. Where goods come in and what the towers carry is read once, off
    // the fresh sites. After that only their state is read, so that a sheet of
    // tens of thousands of parts costs next to nothing.
    internal sealed partial class SiteWatch {
        // A part that is looked at again. Its number changes when it is built.
        internal sealed class Spot {
            internal int Id;
            internal Vector3 Pos;
        }
        internal sealed class Tower {
            internal Spot At;
            internal bool Stellar;
            internal readonly int[] Item=new int[5],Near=new int[5],Far=new int[5];
            internal readonly double[] Rate=new double[5];
            internal int Drones,Ships,Warpers;
            // A belt brings the warpers from the next tower.
            internal bool Piped;
        }
        internal sealed class Depot {
            internal Spot At;
            internal int Item,Size,Bots;
            internal bool Wants;
        }
        // Slot: -1 the head of a belt, -2 a delivery box, else a tower's slot.
        internal sealed class Gate {
            internal Spot At;
            internal int Item,Slot;
            internal double Rate;
            internal bool Batch,Fed;
        }
        const int Drone=5001,Vessel=5002,Bot=5003,Warper=1210;
        const int LocalOut=1,LocalIn=2;

        internal readonly PlanetFactory Factory;
        internal readonly HashSet<int> Parts=new HashSet<int>();
        internal readonly List<Tower> Towers=new List<Tower>();
        internal readonly List<Depot> Depots=new List<Depot>();
        internal readonly List<Gate> Gates=new List<Gate>();
        // What sheets that are not placed yet will send out themselves.
        internal readonly HashSet<int> Inside=new HashSet<int>();
        internal readonly SiteState State=new SiteState{NeedsPower=false};
        readonly Dictionary<int,Spot> spots=new Dictionary<int,Spot>();
        readonly List<int> plugs=new List<int>();
        readonly Queue<int> fresh=new Queue<int>();
        readonly Dictionary<int,PrefabDesc> models=new Dictionary<int,PrefabDesc>();
        readonly FacilityProfile research;
        readonly double botSpeed;
        readonly int botCarry;

        internal SiteWatch(PlanetFactory factory,FacilityProfile research,double botSpeed,int botCarry){
            Factory=factory;this.research=research;this.botSpeed=botSpeed;this.botCarry=botCarry;
        }
        PrefabDesc Model(int index){
            PrefabDesc d;
            if(models.TryGetValue(index,out d))return d;
            var m=LDB.models.Select(index);
            return models[index]=m==null?null:m.prefabDesc;
        }
        Spot SpotOf(int id,Vector3 pos){
            Spot s;
            if(!spots.TryGetValue(id,out s))spots[id]=s=new Spot{Id=id,Pos=pos};
            return s;
        }

        // Call this right after the paste, while every part is still a site and
        // the player has connected nothing. `rates`: goods per minute that the
        // plan takes in, `batch`: its belt labels count a batch of a shop.
        internal void Add(IEnumerable<int> prebuilds,IDictionary<int,double> rates=null,bool batch=false){
            var pool=Factory.prebuildPool;
            var towers=new List<Tower>();var boxes=new List<Depot>();var heads=new List<Gate>();
            int added=0;
            foreach(int id in prebuilds){
                if(id<=0||id>=Factory.prebuildCursor||pool[id].id!=id||!Parts.Add(-id))continue;
                added++;
                var d=Model(pool[id].modelIndex);
                if(d==null)continue;
                if(d.isPowerConsumer)State.NeedsPower=true;
                var pos=pool[id].pos;var set=pool[id].parameters;
                if(d.isBelt){
                    if(set==null||pool[id].paramCount<1||set[0]<=0||set[0]>=12000||!Head(-id))continue;
                    heads.Add(new Gate{At=SpotOf(-id,pos),Item=set[0],Slot=-1,Batch=batch,Rate=pool[id].paramCount>1?set[1]:0});
                }else if(d.isStation&&!d.isCollectStation&&!d.isVeinCollector){
                    towers.Add(ReadTower(id,d,set,rates,batch));
                }else if(d.isDispenser&&pool[id].filterId>0&&set!=null&&pool[id].paramCount>1){
                    boxes.Add(new Depot{At=SpotOf(-id,pos),Item=pool[id].filterId,Wants=set[1]==2});
                }
            }
            State.Parts+=added;
            foreach(var g in boxes.GroupBy(b=>Tuple.Create(b.Item,b.Wants))){
                double rate=0;
                if(rates!=null)rates.TryGetValue(g.Key.Item1,out rate);
                foreach(var box in g)box.Size=rate>0?Bots(rate/g.Count()):2;
            }
            Towers.AddRange(towers);Depots.AddRange(boxes);Gates.AddRange(heads);
            foreach(var t in towers)for(int i=0;i<5;i++)if(t.Item[i]>0&&(t.Near[i]==LocalIn||t.Far[i]==LocalIn))
                Gates.Add(new Gate{At=t.At,Item=t.Item[i],Slot=i,Rate=t.Rate[i],Batch=batch});
            foreach(var b in boxes)if(b.Wants)Gates.Add(new Gate{At=b.At,Item=b.Item,Slot=-2,Batch=batch});
            Settle();
        }
        // The planner allows 30 m for one flight of a delivery bot.
        int Bots(double rate){
            double leg=Math.Ceiling(30/Math.Max(1,botSpeed))+1;
            return Math.Max(1,(int)Math.Min(10,Math.Ceiling(1.25*rate*2*leg/60/Math.Max(1,botCarry))));
        }
        // Belts keep their exit in slot 0, their entries in 1 to 3 and sorters
        // from 4 on.
        bool Head(int part){
            bool output;int other,slot;
            Factory.ReadObjectConn(part,0,out output,out other,out slot);
            return other!=0&&!Supplied(part);
        }
        bool Supplied(int belt){
            for(int i=1;i<12;i++){
                bool output;int other,slot;
                Factory.ReadObjectConn(belt,i,out output,out other,out slot);
                if(other!=0&&!output)return true;
            }
            return false;
        }
        // Goods behind the head of a belt: put there by hand, or by a sorter
        // that the player has set further along. One piece takes ten cells.
        bool Loaded(Gate g){
            int part=g.At.Id;var ct=Factory.cargoTraffic;
            if(part<=0||part>=Factory.entityCursor||Factory.entityPool[part].id!=part)return false;
            int id=Factory.entityPool[part].beltId;
            if(id<=0||id>=ct.beltCursor||ct.beltPool[id].id!=id)return false;
            var path=ct.GetCargoPath(ct.beltPool[id].segPathId);
            if(path==null)return false;
            int from=ct.beltPool[id].pivotOnPath;
            for(int i=from;i<Math.Min(path.pathLength,from+300);i+=10){
                byte stack,inc;
                if(path.QueryItemAtIndex(i,out stack,out inc)==g.Item)return true;
            }
            return false;
        }
        Tower ReadTower(int id,PrefabDesc d,int[] set,IDictionary<int,double> rates,bool batch){
            var t=new Tower{At=SpotOf(-id,Factory.prebuildPool[id].pos),Stellar=d.isStellarStation};
            if(set==null||Factory.prebuildPool[id].paramCount<=240)return t;
            for(int i=0;i<Math.Min(5,d.stationMaxItemKinds);i++){
                t.Item[i]=set[6*i];t.Near[i]=set[6*i+1];t.Far[i]=t.Stellar?set[6*i+2]:0;
            }
            for(int port=0;port<12;port++){
                bool output;int other,slot;
                Factory.ReadObjectConn(-id,port,out output,out other,out slot);
                int bin=set[193+4*port]-1;
                if(other!=0&&t.Stellar&&bin==Layout.WarperStore-1&&set[192+4*port]==2)t.Piped=true;
                if(other==0||bin<0||bin>4)continue;
                double rate=Label(other);
                if(batch&&rates!=null&&!output&&!rates.TryGetValue(t.Item[bin],out rate))rate=0;
                t.Rate[bin]+=rate;
            }
            return t;
        }
        double Label(int part){
            if(part>0)return part<Factory.entityCursor?Factory.entitySignPool[part].count0:0;
            var p=Factory.prebuildPool[-part];
            return p.id==-part&&p.parameters!=null&&p.paramCount>1?Math.Max(0,p.parameters[1]):0;
        }
        // Which goods come from outside, and how many carriers that takes. Asks
        // for all towers again, since a further sheet may feed an earlier one.
        void Settle(){
            var made=new HashSet<int>(Inside);var relayed=new HashSet<int>();
            foreach(var t in Towers)for(int i=0;i<5;i++){
                if(t.Item[i]<=0||t.Near[i]!=LocalOut&&t.Far[i]!=LocalOut)continue;
                // Fetched from another planet and passed on here.
                (t.Near[i]==LocalIn||t.Far[i]==LocalIn?relayed:made).Add(t.Item[i]);
            }
            var boxed=new HashSet<int>(Depots.Where(b=>!b.Wants).Select(b=>b.Item));
            Gates.RemoveAll(g=>g.Slot>=0&&(made.Contains(g.Item)||relayed.Contains(g.Item)&&!Relay(g))||g.Slot==-2&&boxed.Contains(g.Item));
            var outside=Gates.Where(g=>g.Slot>=0).ToLookup(g=>g.At);
            foreach(var t in Towers){
                double loads=0,far=0;
                for(int i=0;i<5;i++){
                    if(t.Item[i]<=0||t.Rate[i]<=0)continue;
                    if(t.Far[i]==LocalIn&&outside[t.At].Any(g=>g.Slot==i))far+=t.Rate[i];
                    if(t.Near[i]!=LocalIn&&t.Near[i]!=LocalOut)continue;
                    var ends=Towers.Where(o=>o!=t&&Enumerable.Range(0,5).Any(j=>o.Item[j]==t.Item[i]&&o.Near[j]==3-t.Near[i])).ToList();
                    double metres=ends.Count==0?TowerTrips.Away:ends.Average(o=>(double)(o.At.Pos-t.At.Pos).magnitude);
                    loads+=TowerTrips.Airborne(research,t.Rate[i],metres)/Math.Max(1,research.DroneCarry);
                }
                bool flies=Enumerable.Range(0,5).Any(i=>t.Item[i]>0&&(t.Near[i]==LocalIn||t.Near[i]==LocalOut));
                t.Drones=flies?TowerTrips.Crew(loads):0;
                bool sails=t.Stellar&&outside[t.At].Any(g=>t.Far[g.Slot]==LocalIn);
                t.Ships=!sails||research.ShipCarry<=0?0:far<=0?1:
                    1+(int)Math.Ceiling(far/60*TowerEstimate.RoundTrip(research,10)/research.ShipCarry);
                // A slot for warpers fills the tower by itself.
                t.Warpers=research.WarpDrive&&t.Ships>0&&!t.Piped&&Array.IndexOf(t.Item,Warper)<0?10*t.Ships:0;
            }
            // One end of a delivery needs the bots. The plan's own boxes send,
            // goods from outside are fetched.
            foreach(var b in Depots)
                b.Bots=(b.Wants?Gates.Any(g=>g.Slot==-2&&g.Item==b.Item):Depots.Any(o=>o.Wants&&o.Item==b.Item))?b.Size:0;
            State.NeedsCarriers=Towers.Any(t=>t.Drones+t.Ships>0)||Depots.Any(b=>b.Bots>0);
        }

        bool Relay(Gate g){
            var t=Towers.First(x=>x.At==g.At);
            return t.Near[g.Slot]==LocalOut||t.Far[g.Slot]==LocalOut;
        }

        // From the game's events. The event itself only notes the change.
        internal void Built(int entity,int prebuild){
            if(!Parts.Remove(-prebuild))return;
            Parts.Add(entity);fresh.Enqueue(entity);
            Spot s;
            if(!spots.TryGetValue(-prebuild,out s))return;
            spots.Remove(-prebuild);s.Id=entity;spots[entity]=s;
        }
        internal void Removed(int id){
            if(!Parts.Remove(id))return;
            State.Parts--;
            Spot s;
            if(!spots.TryGetValue(id,out s))return;
            spots.Remove(id);s.Id=0;
            Towers.RemoveAll(t=>t.At==s);Depots.RemoveAll(b=>b.At==s);Gates.RemoveAll(g=>g.At==s);
        }

        internal const int Steps=3;
        // A third of the work each time, to spread it over the frames.
        internal void Read(int step,Player player,Func<int,int> have){
            if(step==0)ReadSites(player.position,player.mecha==null?0:player.mecha.buildArea,have);
            else if(step==1)ReadPower();
            else ReadCargo(player.package);
        }
        void ReadSites(Vector3 player,float reach,Func<int,int> have){
            var need=new Dictionary<int,int>();
            var pool=Factory.prebuildPool;
            float near=float.MaxValue;int sites=0;
            foreach(int part in Parts){
                if(part>0)continue;
                int id=-part;sites++;
                if(id>=pool.Length||pool[id].id!=id)continue;
                float away=(pool[id].pos-player).sqrMagnitude;
                if(away<near)near=away;
                if(pool[id].itemRequired<=0)continue;
                int n;need.TryGetValue(pool[id].protoId,out n);need[pool[id].protoId]=n+pool[id].itemRequired;
            }
            State.Sites=sites;State.Away=sites>0&&near>reach*reach;
            State.Missing.Clear();
            foreach(var n in need){int lack=n.Value-have(n.Key);if(lack>0)State.Missing[n.Key]=lack;}
        }
        void ReadPower(){
            while(fresh.Count>0){
                int id=fresh.Dequeue();
                if(id<Factory.entityCursor&&Factory.entityPool[id].id==id&&Factory.entityPool[id].powerConId>0)plugs.Add(id);
            }
            var tally=new Dictionary<int,int>();
            var ps=Factory.powerSystem;
            int plugged=0,dark=0;
            plugs.RemoveAll(id=>!Parts.Contains(id));
            foreach(int id in plugs){
                int net=Net(id);
                plugged++;
                if(net<=0){dark++;continue;}
                int n;tally.TryGetValue(net,out n);tally[net]=n+1;
            }
            double served=1;
            foreach(var t in tally){
                double ratio=ps.netPool[t.Key].consumerRatio;
                if(ratio<.01)dark+=t.Value;else served=Math.Min(served,ratio);
            }
            State.Plugged=plugged;State.Dark=dark;State.Served=served;
        }
        int Net(int entity){
            var ps=Factory.powerSystem;int pc=Factory.entityPool[entity].powerConId;
            if(ps==null||pc<=0||pc>=ps.consumerCursor||ps.consumerPool[pc].id!=pc)return 0;
            int net=ps.consumerPool[pc].networkId;
            return net>0&&net<ps.netCursor&&ps.netPool[net]!=null&&ps.netPool[net].id==net?net:0;
        }
        internal bool NearestSite(Vector3 player,out Vector3 at){
            float near=float.MaxValue;at=Vector3.zero;
            foreach(int part in Parts){
                if(part>0||-part>=Factory.prebuildCursor||Factory.prebuildPool[-part].id!=-part)continue;
                float away=(Factory.prebuildPool[-part].pos-player).sqrMagnitude;
                if(away<near){near=away;at=Factory.prebuildPool[-part].pos;}
            }
            return near<float.MaxValue;
        }
        internal int NearestDark(Vector3 player){
            int best=0;float near=float.MaxValue;
            foreach(int id in plugs){
                if(!Parts.Contains(id))continue;
                int net=Net(id);
                if(net>0&&Factory.powerSystem.netPool[net].consumerRatio>=DiagnosticClosedLoop.GridThreshold)continue;
                float away=(Factory.entityPool[id].pos-player).sqrMagnitude;
                if(away<near){near=away;best=id;}
            }
            return best;
        }
        internal StationComponent Station(int entity){
            if(entity<=0||entity>=Factory.entityCursor||Factory.entityPool[entity].id!=entity)return null;
            if(!Parts.Contains(entity))return null;
            int id=Factory.entityPool[entity].stationId;var pool=Factory.transport.stationPool;
            return id>0&&id<pool.Length&&pool[id]!=null&&pool[id].id==id&&pool[id].entityId==entity?pool[id]:null;
        }
        internal DispenserComponent Box(int entity){
            if(entity<=0||entity>=Factory.entityCursor||Factory.entityPool[entity].id!=entity)return null;
            if(!Parts.Contains(entity))return null;
            int id=Factory.entityPool[entity].dispenserId;var pool=Factory.transport.dispenserPool;
            return id>0&&id<pool.Length&&pool[id]!=null&&pool[id].id==id&&pool[id].entityId==entity?pool[id]:null;
        }
        void ReadCargo(StorageComponent bag){
            State.Carriers.Clear();State.Bag.Clear();
            State.TowersLeft=Towers.Count(t=>t.At.Id<0&&t.Drones+t.Ships>0)+Depots.Count(b=>b.At.Id<0&&b.Bots>0);
            foreach(var t in Towers){
                var s=Station(t.At.Id);
                if(s==null)continue;
                Want(s.entityId,Drone,s.idleDroneCount+s.workDroneCount,Math.Min(t.Drones,s.workDroneDatas.Length));
                if(!s.isStellar)continue;
                Want(s.entityId,Vessel,s.idleShipCount+s.workShipCount,Math.Min(t.Ships,s.workShipDatas.Length));
                Want(s.entityId,Warper,s.warperCount,Math.Min(t.Warpers,s.warperMaxCount));
            }
            foreach(var b in Depots){
                var d=Box(b.At.Id);
                if(d!=null)Want(d.entityId,Bot,d.idleCourierCount+d.workCourierCount,Math.Min(b.Bots,d.workCourierDatas.Length));
            }
            foreach(int id in State.Carriers.Select(c=>c.Item).Distinct())State.Bag[id]=bag.GetItemCount(id);
            ReadGates();
        }
        void Want(int entity,int item,int here,int want){
            if(want>here)State.Carriers.Add(new CarrierNeed{Entity=entity,Item=item,Have=here,Want=want});
        }
        // One place after the other, each time the nearest that was not shown
        // yet. A tower is one place, however many goods it waits for. Its spot
        // stays the same object when the tower is built.
        readonly HashSet<Spot> shown=new HashSet<Spot>();
        Spot last;
        internal List<Gate> NextStop(Vector3 from){
            var open=Gates.Where(g=>!g.Fed).ToLookup(g=>g.At);
            if(open.Count==0)return new List<Gate>();
            var left=open.Where(g=>!shown.Contains(g.Key)).ToList();
            if(left.Count==0){
                shown.Clear();
                left=open.Where(g=>open.Count==1||g.Key!=last).ToList();
            }
            var next=left.OrderBy(g=>(g.Key.Pos-from).sqrMagnitude).First();
            shown.Add(last=next.Key);
            return next.ToList();
        }
        internal IEnumerator<int> SupplyScan;
        void ReadGates(){
            bool missing=false;
            State.Inlets.Clear();
            foreach(var g in Gates){
                // Once goods have come, a pause is no longer a missing connection.
                if(!g.Fed)g.Fed=g.Slot==-1?Supplied(g.At.Id)||Loaded(g):g.Slot==-2?BoxFed(g):TowerFed(g);
                if(g.Slot>=0&&!g.Fed)missing=true;
                State.Inlets.Add(new SiteInlet{Part=g.At.Id,Item=g.Item,Slot=g.Slot,Rate=g.Rate,Fed=g.Fed});
            }
            if(missing&&SupplyScan==null)SupplyScan=CheckOffers().GetEnumerator();
        }
        bool BoxFed(Gate g){
            var d=Box(g.At.Id);
            return d!=null&&(d.filter!=g.Item||d.pairCount>0||d.storage!=null&&d.storage.GetItemCount(g.Item)>0);
        }
        bool TowerFed(Gate g){
            var s=Station(g.At.Id);
            if(s!=null){
                if(g.Slot>=s.storage.Length||s.storage[g.Slot].itemId!=g.Item)return true;
                var bin=s.storage[g.Slot];
                if(bin.count>0||bin.localOrder>0||bin.remoteOrder>0)return true;
            }
            return false;
        }
        // Iterate sparse pools on the main thread, within the frame budget.
        // Gates can disappear while the scan is suspended.
        IEnumerable<int> CheckOffers(){
            var near=new HashSet<int>();var far=new HashSet<int>();
            foreach(int step in Offers(Factory.transport.stationPool,Factory.transport.stationCursor,false,near))yield return step;
            var gt=GameMain.data==null?null:GameMain.data.galacticTransport;
            if(gt!=null&&gt.stationPool!=null)
                foreach(int step in Offers(gt.stationPool,gt.stationCursor,true,far))yield return step;
            foreach(var g in Gates){
                if(g.Fed||g.Slot<0)continue;
                var t=Towers.First(x=>x.At==g.At);
                g.Fed=t.Near[g.Slot]==LocalIn&&near.Contains(g.Item)||t.Far[g.Slot]==LocalIn&&far.Contains(g.Item);
            }
            ReadGates();
        }
        IEnumerable<int> Offers(StationComponent[] pool,int cursor,bool remote,HashSet<int> into){
            for(int i=1;i<cursor;i++){
                yield return 0;
                var s=pool[i];
                if(s==null||s.storage==null||(remote?s.gid!=i||s.planetId==Factory.planetId:s.id!=i))continue;
                foreach(var bin in s.storage)
                    if(bin.itemId>0&&(remote?bin.remoteLogic:bin.localLogic)==ELogisticStorage.Supply)into.Add(bin.itemId);
            }
        }
        // One minute cuts batches at both ends.
        const double Enough=.97;
        // Lines fill up for minutes. Only a rate that has stopped rising for
        // this long calls for the player.
        internal const long Patience=36000;
        internal Acceptance Meter;
        Dictionary<int,double> targets;
        int repeats=1;
        double best;
        long gained=-1;
        internal void Expect(ChainSheets pages,Dictionary<int,double> goods){
            if(Meter!=null||goods.Count==0)return;
            targets=goods;Meter=new Acceptance(Factory,pages,Parts);Meter.Repeat(repeats,repeats);
            if(Meter.Total==0)Meter=null;
            State.Measures=Meter!=null;
        }
        // The same sheet several times over makes several times as much.
        internal void Repeat(int copies){
            if(copies==repeats)return;
            repeats=copies;restored=false;State.Met=false;gained=-1;
            if(Meter!=null)Meter.Repeat(copies,copies);
        }
        bool restored;
        internal void RestoreReading(){restored=State.Measured;}
        internal void Measure(long now){
            if(Meter==null)return;
            Meter.Sample(now);
            // Keep the previous complete minute visible while accumulating
            // a new one. Missing machines invalidate the reading immediately.
            if(restored&&Meter.Complete&&Meter.Seconds<60)return;
            restored=false;
            State.Measured=Meter.Complete&&Meter.Seconds>=60;
            State.Waiting=0;State.Stalled=false;
            if(!State.Measured){gained=-1;return;}
            double low=double.MaxValue;
            foreach(var t in targets){
                double rate;Meter.Rates.TryGetValue(t.Key,out rate);
                double goal=t.Value*repeats;
                if(rate/goal>=low)continue;
                low=rate/goal;State.Product=targets.Count>1?t.Key:0;State.Rate=rate;State.Target=goal;
            }
            if(low>=Enough)State.Met=true;
            if(gained<0||now<gained||low>best+.01){best=low;gained=now;}
            if(State.Met||now-gained<Patience)return;
            State.Stalled=true;
            if(Meter.Starved>Meter.Blocked&&Meter.WaitingFor.Count>0)
                State.Waiting=Meter.WaitingFor.OrderByDescending(w=>w.Value).ThenBy(w=>w.Key).First().Key;
        }

        // Hands out what the bag holds. Everybody gets a share before anybody
        // gets a full load, unlike the game's own automatic refill.
        internal int Load(Player player,int item){
            var open=State.Carriers.Where(c=>c.Item==item&&c.Lack>0).ToList();
            var give=SiteSteps.Share(open.Select(c=>c.Lack).ToList(),player.package.GetItemCount(item));
            int done=0;
            for(int i=0;i<open.Count;i++){
                int id=item,n=give[i],inc;
                if(n<=0)continue;
                var s=Station(open[i].Entity);var d=item==Bot?Box(open[i].Entity):null;
                if(item==Bot?d==null:s==null)continue;
                int room=item==Bot?d.workCourierDatas.Length-d.idleCourierCount-d.workCourierCount:
                    item==Drone?s.workDroneDatas.Length-s.idleDroneCount-s.workDroneCount:
                    item==Vessel?s.workShipDatas.Length-s.idleShipCount-s.workShipCount:s.warperMaxCount-s.warperCount;
                n=Math.Min(n,room);
                if(n<=0)continue;
                player.TakeItemFromPlayer(ref id,ref n,out inc,true,null);
                if(id!=item||n<=0)break;
                if(item==Bot)d.idleCourierCount+=n;
                else if(item==Drone)s.idleDroneCount+=n;
                else if(item==Vessel)s.idleShipCount+=n;
                else s.warperCount+=n;
                open[i].Have+=n;done+=n;
            }
            return done;
        }
    }
}
