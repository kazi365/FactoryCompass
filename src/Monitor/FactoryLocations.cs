using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace FactoryCompass {
    internal enum PlaceKind { Box, Tank, Supply, Store, Demand, Producer, Fault, Center }
    // Store numeric snapshots only. A search result must never keep a save alive.
    internal sealed class FactoryPlace {
        internal int Planet,Entity,Proto,Item,Amount,Recipe;
        internal bool Shop,Placed,Running,Counter,AllowEmpty,Fed;
        internal long Output,Tick;
        internal double Rate,Seconds;
        internal int Component;
        internal FactoryPlace[] Members;
        internal string Caption;
        internal static FactoryPlace CenterOf(FactoryPlace[] members,string caption){
            var head=members[0];Vector3 sum=Vector3.zero;float length=0;
            foreach(var member in members){sum+=member.Position;length+=member.Position.magnitude;}
            return new FactoryPlace{Planet=head.Planet,WorldName=head.WorldName,Kind=PlaceKind.Center,
                Position=sum.sqrMagnitude<.0001f?head.Position:sum.normalized*(length/members.Length),Members=members,Caption=caption,Item=head.Item,Entity=-head.Entity};
        }
        internal PlaceKind Kind;
        internal Vector3 Position;
        internal string WorldName;
        internal bool Stock { get { return Kind<PlaceKind.Producer&&Amount>0; } }
        internal bool Matches(FactoryPlace other){
            return other!=null&&Planet==other.Planet&&Entity==other.Entity&&Proto==other.Proto&&
                Item==other.Item&&Recipe==other.Recipe&&Kind==other.Kind&&(Position-other.Position).sqrMagnitude<.01f;
        }
        internal static FactoryPlace At(PlanetFactory f,int id,int item,PlaceKind kind,int amount=0,int recipe=0){
            if(f==null||f.planet==null||id<=0||f.entityPool==null||id>=Math.Min(f.entityCursor,f.entityPool.Length))return null;
            var e=f.entityPool[id];
            if(e.id!=id||e.protoId<=0||e.pos.sqrMagnitude<1)return null;
            return new FactoryPlace{Planet=f.planet.id,WorldName=f.planet.displayName,Entity=id,Proto=e.protoId,
                Position=e.pos,Item=item,Kind=kind,Amount=amount,Recipe=recipe};
        }
        internal static IEnumerable<FactoryPlace> Ranked(IEnumerable<FactoryPlace> places,int local,Vector3 player,bool shop){
            return places.OrderBy(p=>p.Kind==PlaceKind.Demand).ThenBy(p=>p.Planet!=local)
                .ThenBy(p=>shop&&!p.Shop).ThenBy(p=>p.Kind).ThenBy(p=>!p.Placed)
                .ThenBy(p=>p.Planet).ThenBy(p=>p.Planet==local?(p.Position-player).sqrMagnitude:0)
                .ThenByDescending(p=>p.Amount).ThenBy(p=>p.Entity);
        }
    }

    internal static class FactoryLocations {
        static bool Makes(int recipe,int item){
            if(recipe<=0)return false;
            var proto=LDB.recipes.Select(recipe);
            return proto!=null&&proto.Results!=null&&Array.IndexOf(proto.Results,item)>=0;
        }
        static bool Extracts(PlanetData planet,MinerComponent m,int item){
            if(m.type==EMinerType.Water)return planet.waterItemId==item;
            var pool=planet.runtimeVeinPool;
            if(pool==null||m.veins==null)return m.productId==item;
            for(int k=0;k<Math.Min(m.veinCount,m.veins.Length);k++){
                int id=m.veins[k];
                if(id>0&&id<planet.runtimeVeinCursor&&id<pool.Length&&pool[id].id==id&&
                    pool[id].amount>0&&pool[id].productId==item)return true;
            }
            return false;
        }
        internal static int StockIn(StorageComponent b,int item){
            if(b==null||b.grids==null||b.isPlayerInventory)return 0;
            int count=0;
            for(int j=0;j<Math.Min(b.size,b.grids.Length);j++)
                if(b.grids[j].itemId==item&&b.grids[j].count>0)count+=b.grids[j].count;
            return count;
        }
        static PlaceKind TowerKind(StationStore bin){
            if(bin.localLogic==ELogisticStorage.Demand||bin.remoteLogic==ELogisticStorage.Demand)return PlaceKind.Demand;
            return bin.localLogic==ELogisticStorage.Supply||bin.remoteLogic==ELogisticStorage.Supply?PlaceKind.Supply:PlaceKind.Store;
        }
        internal static long RecipeOutput(RecipeProto r,int item,long cycles,long extra){
            int per=0,returned=0;
            for(int j=0;j<r.Results.Length;j++)if(r.Results[j]==item)per+=r.ResultCounts[j];
            for(int j=0;j<r.Items.Length;j++)if(r.Items[j]==item)returned+=r.ItemCounts[j];
            return Acceptance.NetOutput(cycles,extra,per,returned);
        }
        static void Producer(List<FactoryPlace> hits,PlanetFactory f,int entity,int item,int recipe,
            bool running,int component,long cycles=-1,long extra=0){
            var p=FactoryPlace.At(f,entity,item,PlaceKind.Producer,recipe:recipe);
            if(p==null)return;
            p.Running=running;p.Counter=cycles>=0;p.Component=component;
            p.Output=recipe>0?RecipeOutput(LDB.recipes.Select(recipe),item,cycles,extra):cycles;
            p.Tick=GameMain.gameTick;hits.Add(p);
        }
        static void Stock(List<FactoryPlace> hits,PlanetFactory f,int entity,int item,PlaceKind kind,int amount,int component){
            if(amount<=0)return;
            var p=FactoryPlace.At(f,entity,item,kind,amount);
            if(p!=null){p.Component=component;hits.Add(p);}
        }
        // Yield on empty slots as well as matches. A single very large planet
        // is never a unit of work for the frame scheduler.
        internal static IEnumerable<int> Scan(PlanetFactory f,int item,List<FactoryPlace> hits,bool stocksOnly=false){
            if(f==null||f.planet==null||f.entityPool==null||item<=0)yield break;
            var s=f.factorySystem;
            if(!stocksOnly&&s!=null){
                if(s.assemblerPool!=null)for(int i=1;i<Math.Min(s.assemblerCursor,s.assemblerPool.Length);i++){
                    if((i&15)==1)yield return 0;
                    var a=s.assemblerPool[i];
                    if(a.id==i&&Makes(a.recipeId,item))Producer(hits,f,a.entityId,item,a.recipeId,a.replicating,i,a.cycleCount,a.extraCycleCount);
                }
                if(s.labPool!=null)for(int i=1;i<Math.Min(s.labCursor,s.labPool.Length);i++){
                    if((i&15)==1)yield return 0;
                    var a=s.labPool[i];
                    if(a.id==i&&!a.researchMode&&Makes(a.recipeId,item))Producer(hits,f,a.entityId,item,a.recipeId,a.replicating,i,a.cycleCount,a.extraCycleCount);
                }
                if(s.fractionatorPool!=null)for(int i=1;i<Math.Min(s.fractionatorCursor,s.fractionatorPool.Length);i++){
                    if((i&15)==1)yield return 0;
                    var a=s.fractionatorPool[i];
                    if(a.id==i&&a.productId==item)Producer(hits,f,a.entityId,item,0,a.isWorking,i,a.productOutputTotal);
                }
                if(s.minerPool!=null)for(int i=1;i<Math.Min(s.minerCursor,s.minerPool.Length);i++){
                    if((i&15)==1)yield return 0;
                    var a=s.minerPool[i];
                    if(a.id==i&&Extracts(f.planet,a,item))Producer(hits,f,a.entityId,item,0,a.workstate==EWorkState.Running,i);
                }
                var power=f.powerSystem;
                if(power!=null&&power.genPool!=null)for(int i=1;i<Math.Min(power.genCursor,power.genPool.Length);i++){
                    if((i&15)==1)yield return 0;
                    var g=power.genPool[i];
                    if(g.id==i&&g.gamma&&g.productId==item)Producer(hits,f,g.entityId,item,0,g.productive,i);
                }
            }
            var fs=f.factoryStorage;
            if(fs!=null&&fs.storagePool!=null)for(int i=1;i<Math.Min(fs.storageCursor,fs.storagePool.Length);i++){
                if((i&15)==1)yield return 0;
                var b=fs.storagePool[i];
                if(b==null||b.id!=i||b.entityId<=0||b.entityId>=f.entityPool.Length||f.entityPool[b.entityId].storageId!=i)continue;
                Stock(hits,f,b.entityId,item,PlaceKind.Box,StockIn(b,item),i);
            }
            if(fs!=null&&fs.tankPool!=null)for(int i=1;i<Math.Min(fs.tankCursor,fs.tankPool.Length);i++){
                if((i&15)==1)yield return 0;
                var b=fs.tankPool[i];
                if(b.id==i&&b.fluidId==item)Stock(hits,f,b.entityId,item,PlaceKind.Tank,b.fluidCount,i);
            }
            var tr=f.transport;
            if(tr==null||tr.stationPool==null)yield break;
            for(int i=1;i<Math.Min(tr.stationCursor,tr.stationPool.Length);i++){
                if((i&15)==1)yield return 0;
                var t=tr.stationPool[i];
                if(t==null||t.id!=i||t.storage==null)continue;
                foreach(var bin in t.storage){
                    if(bin.itemId!=item)continue;
                    if(t.isCollector){if(!stocksOnly)Producer(hits,f,t.entityId,item,0,bin.count<bin.max,i);continue;}
                    Stock(hits,f,t.entityId,item,TowerKind(bin),bin.count,i);
                }
            }
        }
        internal static PlanetFactory Planet(int id){
            if(id<=0||!World.Playing||GameMain.data==null||GameMain.data.factories==null)return null;
            var data=GameMain.data;
            if(data.galaxy!=null){
                var p=data.galaxy.PlanetById(id);
                if(p==null)return null;
                if(p.factory!=null)return p.factory;
                int slot=p.factoryIndex;
                if(slot<0||slot>=Math.Min(data.factoryCount,data.factories.Length))return null;
                var loaded=data.factories[slot];
                return loaded!=null&&loaded.planet==p?loaded:null;
            }
            for(int i=0;i<Math.Min(data.factoryCount,data.factories.Length);i++){
                var f=data.factories[i];
                if(f!=null&&f.planet!=null&&f.planet.id==id)return f;
            }
            return null;
        }
        // Recheck the indexed component at click time. Never rescan the
        // planet, and never substitute a different facility after ID reuse.
        internal static bool Current(FactoryPlace target){
            if(target==null)return false;
            var f=Planet(target.Planet);
            if(f==null)return false;
            if(target.Kind==PlaceKind.Center){
                if(target.Members==null)return false;
                var surviving=target.Members.Where(Current).ToArray();
                if(surviving.Length==0)return false;
                target.Position=FactoryPlace.CenterOf(surviving,target.Caption).Position;
                return true;
            }
            int id=target.Entity,i=target.Component,item=target.Item;
            var point=FactoryPlace.At(f,id,item,target.Kind,recipe:target.Recipe);
            if(!target.Matches(point))return false;
            if(target.Kind==PlaceKind.Fault)return true;
            if(i<=0)return false;
            var e=f.entityPool[id];var fs=f.factoryStorage;var s=f.factorySystem;
            if(e.storageId==i&&fs!=null&&fs.storagePool!=null&&i<Math.Min(fs.storageCursor,fs.storagePool.Length)){
                var b=fs.storagePool[i];
                return b!=null&&b.id==i&&b.entityId==id&&target.Kind==PlaceKind.Box&&
                    (target.Fed?ShopFinder.Takes(b,item):target.AllowEmpty?ShopCard.ShelfItem(b,item)==item:StockIn(b,item)>0);
            }
            if(e.tankId==i&&fs!=null&&fs.tankPool!=null&&i<Math.Min(fs.tankCursor,fs.tankPool.Length)){
                var b=fs.tankPool[i];
                return b.id==i&&b.entityId==id&&b.fluidId==item&&b.fluidCount>0&&target.Kind==PlaceKind.Tank;
            }
            if(s!=null&&target.Kind==PlaceKind.Producer){
                if(e.assemblerId==i&&s.assemblerPool!=null&&i<Math.Min(s.assemblerCursor,s.assemblerPool.Length)){
                    var a=s.assemblerPool[i];return a.id==i&&a.entityId==id&&a.recipeId==target.Recipe;
                }
                if(e.labId==i&&s.labPool!=null&&i<Math.Min(s.labCursor,s.labPool.Length)){
                    var a=s.labPool[i];return a.id==i&&a.entityId==id&&!a.researchMode&&a.recipeId==target.Recipe;
                }
                if(e.fractionatorId==i&&s.fractionatorPool!=null&&i<Math.Min(s.fractionatorCursor,s.fractionatorPool.Length)){
                    var a=s.fractionatorPool[i];return a.id==i&&a.entityId==id&&a.productId==item;
                }
                if(e.minerId==i&&s.minerPool!=null&&i<Math.Min(s.minerCursor,s.minerPool.Length)){
                    var a=s.minerPool[i];return a.id==i&&a.entityId==id&&Extracts(f.planet,a,item);
                }
                if(e.powerGenId==i&&f.powerSystem!=null&&f.powerSystem.genPool!=null&&i<Math.Min(f.powerSystem.genCursor,f.powerSystem.genPool.Length)){
                    var g=f.powerSystem.genPool[i];return g.id==i&&g.entityId==id&&g.gamma&&g.productId==item;
                }
            }
            if(e.stationId!=i||f.transport==null||f.transport.stationPool==null||i>=Math.Min(f.transport.stationCursor,f.transport.stationPool.Length))return false;
            var t=f.transport.stationPool[i];
            return t!=null&&t.id==i&&t.entityId==id&&t.storage!=null&&t.storage.Any(b=>b.itemId==item&&
                (t.isCollector?target.Kind==PlaceKind.Producer:b.count>0&&TowerKind(b)==target.Kind));
        }
    }
}
