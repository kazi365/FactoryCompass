using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace FactoryCompass {
    internal enum PlaceKind { Box, Tank, Supply, Store, Demand, Producer, Fault }
    // Store numeric snapshots only. A search result must never keep a save alive.
    internal sealed class FactoryPlace {
        internal int Planet,Entity,Proto,Item,Amount,Recipe;
        internal bool Shop,Placed;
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
            return places.OrderBy(p=>p.Planet!=local).ThenBy(p=>p.Kind==PlaceKind.Demand)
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
        static void Add(List<FactoryPlace> hits,PlanetFactory f,int entity,int item,PlaceKind kind=PlaceKind.Producer,int amount=0,int recipe=0){
            var point=FactoryPlace.At(f,entity,item,kind,amount,recipe);
            if(point!=null)hits.Add(point);
        }
        // Walk component pools, never the entire belt or entity pool. No
        // speculative stock from logistics orders, filters or machine buffers.
        internal static void Read(PlanetFactory f,int item,List<FactoryPlace> hits,bool stocksOnly=false){
            if(f==null||f.planet==null||f.entityPool==null||item<=0)return;
            var s=f.factorySystem;
            if(!stocksOnly&&s!=null){
                if(s.assemblerPool!=null)for(int i=1;i<Math.Min(s.assemblerCursor,s.assemblerPool.Length);i++){
                    var a=s.assemblerPool[i];
                    if(a.id==i&&Makes(a.recipeId,item))Add(hits,f,a.entityId,item,recipe:a.recipeId);
                }
                if(s.labPool!=null)for(int i=1;i<Math.Min(s.labCursor,s.labPool.Length);i++){
                    var a=s.labPool[i];
                    if(a.id==i&&!a.researchMode&&Makes(a.recipeId,item))Add(hits,f,a.entityId,item,recipe:a.recipeId);
                }
                if(s.fractionatorPool!=null)for(int i=1;i<Math.Min(s.fractionatorCursor,s.fractionatorPool.Length);i++){
                    var a=s.fractionatorPool[i];
                    if(a.id==i&&a.productId==item)Add(hits,f,a.entityId,item);
                }
                if(s.minerPool!=null)for(int i=1;i<Math.Min(s.minerCursor,s.minerPool.Length);i++){
                    var a=s.minerPool[i];
                    if(a.id==i&&Extracts(f.planet,a,item))Add(hits,f,a.entityId,item);
                }
                var power=f.powerSystem;
                if(power!=null&&power.genPool!=null)for(int i=1;i<Math.Min(power.genCursor,power.genPool.Length);i++){
                    var g=power.genPool[i];
                    if(g.id==i&&g.gamma&&g.productId==item)Add(hits,f,g.entityId,item);
                }
            }
            var fs=f.factoryStorage;
            if(fs!=null&&fs.storagePool!=null)for(int i=1;i<Math.Min(fs.storageCursor,fs.storagePool.Length);i++){
                var b=fs.storagePool[i];
                if(b==null||b.id!=i||b.isPlayerInventory||b.grids==null||b.entityId<=0||
                    b.entityId>=f.entityPool.Length||f.entityPool[b.entityId].storageId!=i)continue;
                int count=0;
                for(int j=0;j<Math.Min(b.size,b.grids.Length);j++)
                    if(b.grids[j].itemId==item&&b.grids[j].count>0)count+=b.grids[j].count;
                if(count>0)Add(hits,f,b.entityId,item,PlaceKind.Box,count);
            }
            if(fs!=null&&fs.tankPool!=null)for(int i=1;i<Math.Min(fs.tankCursor,fs.tankPool.Length);i++){
                var b=fs.tankPool[i];
                if(b.id==i&&b.fluidId==item&&b.fluidCount>0)Add(hits,f,b.entityId,item,PlaceKind.Tank,b.fluidCount);
            }
            var tr=f.transport;
            if(tr==null||tr.stationPool==null)return;
            for(int i=1;i<Math.Min(tr.stationCursor,tr.stationPool.Length);i++){
                var t=tr.stationPool[i];
                if(t==null||t.id!=i||t.storage==null)continue;
                foreach(var bin in t.storage){
                    if(bin.itemId!=item)continue;
                    if(t.isCollector){if(!stocksOnly)Add(hits,f,t.entityId,item);continue;}
                    if(bin.count<=0)continue;
                    var kind=bin.localLogic==ELogisticStorage.Demand||bin.remoteLogic==ELogisticStorage.Demand?
                        PlaceKind.Demand:bin.localLogic==ELogisticStorage.Supply||bin.remoteLogic==ELogisticStorage.Supply?
                        PlaceKind.Supply:PlaceKind.Store;
                    Add(hits,f,t.entityId,item,kind,bin.count);
                }
            }
        }
        internal static PlanetFactory Planet(int id){
            if(!World.Playing||GameMain.data.factories==null)return null;
            var data=GameMain.data;
            for(int i=0;i<Math.Min(data.factoryCount,data.factories.Length);i++){
                var f=data.factories[i];
                if(f!=null&&f.planet!=null&&f.planet.id==id)return f;
            }
            return null;
        }
        internal static bool Current(FactoryPlace target){
            var f=Planet(target.Planet);
            if(f==null)return false;
            if(target.Kind==PlaceKind.Fault)return target.Matches(FactoryPlace.At(f,target.Entity,target.Item,target.Kind));
            var hits=new List<FactoryPlace>();
            Read(f,target.Item,hits,target.Stock);
            return hits.Any(target.Matches);
        }
    }
}
