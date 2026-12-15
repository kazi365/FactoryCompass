using System;
using System.Linq;
using System.Collections.Generic;
namespace FactoryCompass {
    // Live, read-only observations. Only consecutive observations of the same
    // equipment, item and symptom are displayed. Dense belts may still flow.
    internal sealed class Observation {
        public int Group,Entity,Item,Product,Value,Hits,Count;
        public string Note,Tip;
    }
    internal sealed class FactoryScan {
        readonly Dictionary<int,Observation> history=new Dictionary<int,Observation>();
        public List<Observation> Rows=new List<Observation>();
        public int Samples,Workshops,Labs,Stations,Boxes,Paths;
        public bool Partial;
        public PlanetFactory Factory;
        long tick=-1;
        int pathCursor=1;
        public static double Power(PlanetFactory f,int pc){
            var s=f.powerSystem;
            if(s==null||pc<1||pc>=s.consumerCursor||s.consumerPool[pc].id!=pc)return 0;
            int key=s.consumerPool[pc].networkId;
            if(key<=0||key>=s.netCursor||s.netPool[key]==null||s.netPool[key].id!=key)return 0;
            return s.netPool[key].consumerRatio;
        }
        void Flag(int k,int entity,int item,int product,string msg,string fix,int value=0){
            if(entity<=0||entity>=Factory.entityCursor||Factory.entityPool[entity].id!=entity)return;
            Observation prior;
            int count=1;
            if(history.TryGetValue(entity,out prior)&&prior.Item==item&&prior.Product==product&&prior.Note==msg)count=prior.Hits+1;
            history[entity]=new Observation{Entity=entity,Group=k,Item=item,Product=product,Note=msg,Tip=fix,Hits=count,Value=value};
        }
        bool Brownout(int entity,int pc,int product){
            double power=Power(Factory,pc);
            if(power>.94)return false;
            Flag(1,entity,product,product,power<.01?"设备没电":"供电不足","检查电网覆盖和发电余量",(int)(power*100));
            return true;
        }
        public void Read(PlanetFactory f,long now){
            if(f==null||f.factorySystem==null)return;
            if(f!=Factory||now<tick){Factory=f;history.Clear();Samples=0;pathCursor=1;tick=-1;}
            if(tick>=0&&now-tick<60)return;
            tick=now;Samples++;Workshops=Labs=Stations=Boxes=Paths=0;Partial=false;
            var sys=f.factorySystem;
            var seen=new HashSet<int>();
            for(int i=1;i<sys.assemblerCursor;i++) {
                var a=sys.assemblerPool[i];if(a.id!=i||a.recipeId<=0)continue;
                var r=LDB.recipes.Select(a.recipeId);if(r==null||r.Results.Length==0)continue;
                Workshops++;int product=r.Results[0];
                if(Brownout(a.entityId,a.pcId,product)){seen.Add(a.entityId);continue;}
                if(a.replicating||a.served==null)continue;
                for(int j=0;j<r.Items.Length&&j<a.served.Length;j++)if(a.served[j]<r.ItemCounts[j]){
                    Flag(2,a.entityId,r.Items[j],product,"等原料","检查进料带和分拣器");
                    seen.Add(a.entityId);break;
                }
                if(!seen.Contains(a.entityId)&&a.produced!=null&&a.produced.Any(n=>n>0)){
                    Flag(3,a.entityId,product,product,"有货停机","检查出料口和成品仓");
                    seen.Add(a.entityId);
                }
            }
            if(sys.labPool!=null)for(int i=1;i<sys.labCursor;i++){
                var a=sys.labPool[i];if(a.id!=i)continue;
                if(!a.researchMode&&a.recipeId>0){
                    var r=LDB.recipes.Select(a.recipeId);if(r==null||r.Results.Length==0)continue;
                    Labs++;int product=r.Results[0];
                    if(Brownout(a.entityId,a.pcId,product)){seen.Add(a.entityId);continue;}
                    if(a.replicating||a.served==null)continue;
                    for(int j=0;j<r.Items.Length&&j<a.served.Length;j++)if(a.served[j]<r.ItemCounts[j]){
                        Flag(2,a.entityId,r.Items[j],product,"等原料","检查研究站进料带和分拣器");
                        seen.Add(a.entityId);break;
                    }
                    if(!seen.Contains(a.entityId)&&a.produced!=null&&a.produced.Any(n=>n>0)){
                        Flag(3,a.entityId,product,product,"有货停机","检查研究站出料口和成品仓");
                        seen.Add(a.entityId);
                    }
                }else if(a.researchMode&&a.techId>0){
                    Labs++;
                    if(Brownout(a.entityId,a.pcId,GameIds.MatrixLab)){seen.Add(a.entityId);continue;}
                    if(a.replicating||a.matrixServed==null)continue;
                    var tech=LDB.techs.Select(a.techId);
                    if(tech==null||tech.Items==null)continue;
                    for(int j=0;j<tech.Items.Length;j++){
                        int m=tech.Items[j],idx=m-GameIds.BlueMatrix;
                        if(idx>=0&&idx<a.matrixServed.Length&&a.matrixServed[idx]<3600){
                            Flag(2,a.entityId,m,GameIds.MatrixLab,"科研缺矩阵","检查对应矩阵供料和研究站堆叠");
                            seen.Add(a.entityId);break;
                        }
                    }
                }
            }
            if(sys.fractionatorPool!=null)for(int i=1;i<sys.fractionatorCursor;i++){
                var fr=sys.fractionatorPool[i];if(fr.id!=i)continue;
                Workshops++;
                if(Brownout(fr.entityId,fr.pcId,GameIds.Deuterium)){seen.Add(fr.entityId);continue;}
                if(fr.isWorking)continue;
                if(fr.productOutputCount>=fr.productOutputMax){
                    Flag(3,fr.entityId,GameIds.Deuterium,GameIds.Deuterium,"分馏重氢堵口","检查重氢出料带和成品仓");
                    seen.Add(fr.entityId);
                }else if(fr.fluidInputCount==0){
                    Flag(2,fr.entityId,GameIds.Hydrogen,GameIds.Deuterium,"分馏缺氢","检查氢进料带和回流循环");
                    seen.Add(fr.entityId);
                }
            }
            var ps=f.powerSystem;
            if(ps!=null&&ps.genPool!=null)for(int i=1;i<ps.genCursor;i++){
                var g=ps.genPool[i];
                if(g.id!=i||g.photovoltaic||g.gamma||g.fuelMask==0||g.useFuelPerTick<=0)continue;
                if(g.fuelCount==0&&g.fuelHeat<=0){
                    int proto=g.entityId>0&&g.entityId<f.entityCursor?f.entityPool[g.entityId].protoId:GameIds.ThermalPlant;
                    int fuel=g.curFuelId>0?g.curFuelId:proto;
                    Flag(1,g.entityId,fuel,proto,"发电机缺燃料","检查燃料进料带、分拣器或上游燃料供应");
                    seen.Add(g.entityId);
                }
            }
            var tr=f.transport;
            var localDroneSenders=new HashSet<int>();
            var remoteShipSenders=new HashSet<int>();
            if(tr!=null&&tr.stationPool!=null)for(int i=1;i<tr.stationCursor;i++){
                var s=tr.stationPool[i];
                if(s==null||s.id!=i||s.isCollector||s.storage==null||s.idleDroneCount+s.workDroneCount<=0||Power(f,s.pcId)<=.94)continue;
                for(int j=0;j<s.storage.Length;j++)if(s.storage[j].itemId>0&&s.storage[j].localLogic==ELogisticStorage.Supply)localDroneSenders.Add(s.storage[j].itemId);
            }
            var gt=GameMain.data!=null?GameMain.data.galacticTransport:null;
            if(gt!=null&&gt.stationPool!=null)for(int i=1;i<gt.stationCursor;i++){
                var s=gt.stationPool[i];
                if(s==null||s.id!=i||s.storage==null||s.idleShipCount+s.workShipCount<=0)continue;
                for(int j=0;j<s.storage.Length;j++)if(s.storage[j].itemId>0&&s.storage[j].remoteLogic==ELogisticStorage.Supply)remoteShipSenders.Add(s.storage[j].itemId);
            }
            if(tr!=null&&tr.stationPool!=null)for(int i=1;i<tr.stationCursor;i++){
                var s=tr.stationPool[i];if(s==null||s.id!=i||s.isCollector)continue;
                Stations++;
                int proto=s.isVeinCollector?GameIds.MiningMachine:s.isStellar?GameIds.ILS:GameIds.PLS;
                if(Brownout(s.entityId,s.pcId,proto)){seen.Add(s.entityId);continue;}
                if(s.isVeinCollector||s.storage==null)continue;
                bool remote=s.isStellar&&s.storage.Any(st=>st.itemId>0&&st.remoteLogic!=ELogisticStorage.None);
                if(remote&&s.warperNecessary&&s.warperCount<=0){
                    Flag(4,s.entityId,GameIds.SpaceWarper,proto,"星际塔缺翘曲器","补充空间翘曲器或设本地翘曲器需求槽");
                    seen.Add(s.entityId);continue;
                }
                for(int j=0;j<s.storage.Length;j++){
                    var st=s.storage[j];if(st.itemId<=0||st.count>0)continue;
                    if(st.localLogic==ELogisticStorage.Demand&&s.idleDroneCount+s.workDroneCount==0&&!localDroneSenders.Contains(st.itemId)){
                        Flag(4,s.entityId,st.itemId,proto,"两端未见运输机","在需求塔或本地供货塔放入运输机");
                        seen.Add(s.entityId);break;
                    }
                    if(s.isStellar&&st.remoteLogic==ELogisticStorage.Demand&&s.idleShipCount+s.workShipCount==0&&!remoteShipSenders.Contains(st.itemId)){
                        Flag(4,s.entityId,st.itemId,proto,"两端未见运输船","在需求塔或星际供货塔放入运输船");
                        seen.Add(s.entityId);break;
                    }
                }
            }
            var senders=new HashSet<int>();
            if(tr!=null)for(int i=1;i<tr.dispenserCursor;i++){
                var d=tr.dispenserPool[i];if(d!=null&&d.id==i&&d.storageMode==EStorageDeliveryMode.Supply&&d.workCourierCount+d.idleCourierCount>0&&Power(f,d.pcId)>.94)
                    senders.Add(d.filter);
            }
            if(tr!=null)for(int i=1;i<tr.dispenserCursor;i++){
                var d=tr.dispenserPool[i];if(d==null||d.id!=i||d.filter<=0||d.storage==null||d.storageMode!=EStorageDeliveryMode.Demand)continue;
                Boxes++;
                if(!Brownout(d.entityId,d.pcId,d.filter)){
                    if(d.storage.GetItemCount(d.filter)>0)continue;
                    if(d.pairCount==0)Flag(4,d.entityId,d.filter,d.filter,"没有配对","核对供货模式、物品和配送距离");
                    else if(d.workCourierCount+d.idleCourierCount==0&&!senders.Contains(d.filter))
                        Flag(4,d.entityId,d.filter,d.filter,"两端未见运输机","选一端放入运输机");
                    else Flag(4,d.entityId,d.filter,d.filter,"需求箱常空","核对在途和上游库存，也可能到货即取",d.workCourierCount);
                }
                seen.Add(d.entityId);
            }
            var t=f.cargoTraffic;
            // Scan a bounded rotating window. Keep results until a path is
            // checked again, evict removed entities even outside the window.
            if(t!=null&&t.pathCursor>1){
                int remaining=t.pathCursor-1,budget=240000;
                while(remaining>0&&budget>0&&Paths<480){
                    if(pathCursor>=t.pathCursor)pathCursor=1;
                    int i=pathCursor++;remaining--;
                    var path=t.pathPool[i];
                    if(path==null||path.id!=i||path.buffer==null||path.belts==null||path.belts.Count<1)continue;
                    int key=path.belts[0];if(key<1||key>=t.beltCursor||t.beltPool[key].id!=key)continue;
                    int eid=t.beltPool[key].entityId;
                    int len=Math.Min(10000,Math.Min(path.pathLength,path.buffer.Length)),marks=0;
                    if(len<60){history.Remove(eid);continue;}
                    Paths++;budget-=len;
                    for(int k=0;k<len;k++)if(path.buffer[k]==CargoPath.kCargoSign)marks++;
                    int percent=Math.Min(100,100*marks*CargoPath.kCargoLength/len);
                    if(percent>=85)Flag(3,eid,0,0,"带上货物密集","看下游是否取货，满带也能正常运行",percent);
                    else history.Remove(eid);
                }
                Partial=remaining>0;
            }
            foreach(var r in history.Values.ToArray()){
                int id=r.Entity;
                if(r.Item>0?!seen.Contains(id):id>=f.entityCursor||f.entityPool[id].id!=id||f.entityPool[id].beltId<=0||t==null)history.Remove(id);
            }
            Rows=history.Values.Where(o=>o.Hits>=3)
                .GroupBy(o=>new{o.Group,o.Note,o.Item,o.Product}).Select(g=>{var o=g.OrderByDescending(v=>v.Hits).First();o.Count=g.Count();return o;})
                .OrderBy(o=>o.Group).ThenByDescending(o=>o.Count).ThenBy(o=>o.Entity).ToList();
        }
    }
}
