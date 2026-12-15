using System;
using System.Collections.Generic;

namespace FactoryCompass {
    // Called only from the UI on demand. Never ask the game to generate a
    // planet, run its scan thread, initialize a factory, or recalculate groups.
    internal sealed class ResourceSurveyLive {
        internal readonly List<ResourceSurvey> Planets=new List<ResourceSurvey>();
        internal readonly ResourceSurvey SystemTotal=new ResourceSurvey(0,"本星系合计");
        internal readonly HashSet<int> Raw=new HashSet<int>();
        internal readonly int Star,Local;
        internal readonly string TimeLabel;
        internal readonly int PlanetCount;

        static double BaseRate(int id,double tech){
            var proto=LDB.items.Select(id);
            return proto==null||proto.prefabDesc==null?0:ResourceSurvey.PerMinute(proto.prefabDesc.minerPeriod,10000,tech);
        }
        // Standing on a planet permits reading its already loaded factory.
        // Apply UIPlanetDetail.OnPlanetDataSet visibility only to other worlds.
        // This path never requests a scan of unknown data.
        internal static bool Visible(bool local,bool hasFactory,bool scanned,int observe){
            return local||scanned&&observe>=(hasFactory?1:2);
        }
        internal ResourceSurveyLive(StarData star,PlanetData here,GameHistoryData history,bool infinite){
            TimeLabel=DateTime.Now.ToString("HH:mm:ss");
            Star=star.id;Local=here==null?0:here.id;
            var products=new Dictionary<EVeinType,int>();
            foreach(var vein in LDB.veins.dataArray){
                if(vein==null||vein.MiningItem<=0)continue;
                products[(EVeinType)vein.ID]=vein.MiningItem;
                Raw.Add(vein.MiningItem);
            }
            foreach(var theme in LDB.themes.dataArray){
                if(theme==null)continue;
                if(theme.WaterItemId>0)Raw.Add(theme.WaterItemId);
                if(theme.GasItems!=null)foreach(int item in theme.GasItems)if(item>0)Raw.Add(item);
            }
            double tech=history.miningSpeedScale;
            double oreRate=BaseRate(ItemProto.kVeinMinerId,tech),oilRate=BaseRate(ItemProto.kOilMinerId,tech);
            foreach(var p in star.planets){
                if(p==null)continue;
                PlanetCount++;
                var f=p.factory;
                if(!Visible(p==here,f!=null,p.scanned,history.universeObserveLevel))continue;
                var survey=new ResourceSurvey(p.id,p.displayName);
                var covered=new HashSet<int>();
                var veins=p.runtimeVeinPool;
                int limit=veins==null?0:Math.Min(veins.Length,p.runtimeVeinCursor);
                Sources(survey,p.waterItemId,p.gasItems,p.gasSpeeds);
                if(f!=null){
                    EachMiner(f,(m,large,served)=>Miner(survey,m,large,served,tech,
                        p.waterItemId,veins,limit,covered));
                    var tr=f.transport;
                    if(tr!=null&&tr.stationPool!=null){
                        double factor=ResourceSurvey.OrbitalFactor(p.gasTotalHeat,tr.collectorsWorkCost,tech);
                        int stop=Math.Min(tr.stationCursor,tr.stationPool.Length);
                        for(int j=1;j<stop;j++){
                            var station=tr.stationPool[j];
                            if(station!=null&&station.id==j&&station.isCollector)Collector(survey,station,factor);
                        }
                    }
                }
                if(limit>1)Deposits(survey,veins,limit,covered,infinite,oreRate,oilRate);
                else if(f==null)Groups(survey,p.runtimeVeinGroups,products,infinite,oreRate,oilRate);
                Planets.Add(survey);SystemTotal.Add(survey);
            }
            Raw.UnionWith(SystemTotal.Items.Keys);
        }

        static void EachMiner(PlanetFactory f,Action<MinerComponent,bool,double> visit){
            var fs=f.factorySystem;
            var power=f.powerSystem;
            if(fs!=null&&fs.minerPool!=null){
                int stop=Math.Min(fs.minerCursor,fs.minerPool.Length);
                for(int j=1;j<stop;j++){
                    var m=fs.minerPool[j];
                    if(m.id!=j||m.entityId<=0||f.entityPool==null||m.entityId>=f.entityPool.Length)continue;
                    var entity=f.entityPool[m.entityId];
                    if(entity.id!=m.entityId||entity.minerId!=j)continue;
                    double served=power==null?0:Power(m,power.consumerPool,power.networkServes);
                    visit(m,entity.protoId==ItemProto.kAdvancedVeinMinerId,served);
                }
            }
        }

        internal static double PointRate(double tech){
            return BaseRate(ItemProto.kVeinMinerId,tech);
        }

        // Only the selected planet's active miners, and only when the
        // player opens or refreshes the inlet check. Never follow distant
        // belts across splitters, mergers, towers or other consumers.
        internal static OreSource ReadOre(PlanetData planet,int product,double tech){
            var f=planet==null?null:planet.factory;
            if(f==null||f.factorySystem==null||planet.runtimeVeinPool==null)return null;
            var source=new OreSource();
            var belts=f.cargoTraffic==null?null:f.cargoTraffic.beltPool;
            var veins=planet.runtimeVeinPool;
            int cursor=Math.Min(veins.Length,planet.runtimeVeinCursor);
            EachMiner(f,(m,large,served)=>{
                if(m.type!=EMinerType.Vein)return;
                int speed=OutletSpeed(m.insertTarget,f.entityPool,belts);
                CountOre(source,product,m,large,served,tech,speed,veins,cursor);
            });
            return source;
        }

        internal static int OutletSpeed(int target,EntityData[] entities,BeltComponent[] belts){
            if(entities==null||belts==null||target<=0||target>=entities.Length||entities[target].id!=target)return 0;
            int id=entities[target].beltId;
            if(id<=0||id>=belts.Length||belts[id].id!=id||belts[id].entityId!=target)return 0;
            return belts[id].speed;
        }

        internal static void CountOre(OreSource source,int product,MinerComponent m,bool large,double power,
                                      double tech,int beltSpeed,VeinData[] veins,int cursor){
            if(m.type!=EMinerType.Vein||m.veins==null||veins==null||m.period<=0)return;
            int count=0;
            for(int k=0;k<Math.Min(m.veinCount,m.veins.Length);k++){
                int id=m.veins[k];
                if(id<=0||id>=cursor||id>=veins.Length)continue;
                var v=veins[id];
                if(v.id==id&&v.amount>0&&v.productId==product&&v.type!=EVeinType.None)count++;
            }
            if(count==0)return;
            source.Taps+=count;
            if(large)source.Advanced++;else source.Miners++;
            // MinerComponent.InternalUpdate truncates progress once per tick,
            // after multiplying by the number of active veins.
            double work=power<.1||m.workstate==EWorkState.Full||m.productCount>=MinerComponent.kMaxStack?
                0:Math.Floor(power*m.speedDamper*m.speed*tech*count);
            double rate=ResourceSurvey.PerMinute(m.period,work,1);
            source.Extraction+=rate;
            // Advanced miners have built-in tower storage and multiple ports.
            if(large||beltSpeed<=0)return;
            source.Direct++;
            double nominal=ResourceSurvey.PerMinute(m.period,10000,tech)*m.veinCount;
            double cap=OreSource.OutletRate(beltSpeed,CargoPath.kCargoLength,nominal);
            if(nominal>cap+1e-7)source.Limited++;
            source.DirectRate+=Math.Min(rate,cap);
        }

        // Unloaded, surveyed worlds often retain only group totals.
        internal static void Groups(ResourceSurvey survey,VeinGroup[] groups,Dictionary<EVeinType,int> products,
                                    bool infinite,double oreRate,double oilRate){
            if(groups==null)return;
            foreach(var g in groups){
                int item;
                if(g.type==EVeinType.None||g.count<=0||!products.TryGetValue(g.type,out item))continue;
                bool oil=g.type==EVeinType.Oil;
                survey.Deposit(item,g.amount,g.count,false,oil,infinite,
                               VeinData.oilSpeedMultiplier,oil?oilRate:oreRate);
            }
        }

        internal static void Sources(ResourceSurvey survey,int water,int[] gasItems,float[] gasSpeeds){
            if(water>0)survey.Get(water).Oceans++;
            if(gasItems==null)return;
            for(int i=0;i<gasItems.Length;i++){
                if(gasItems[i]<=0)continue;
                var gas=survey.Get(gasItems[i]);gas.GasGiants++;
                if(gasSpeeds!=null&&i<gasSpeeds.Length)gas.GasFlow+=60.0*gasSpeeds[i];
            }
        }

        internal static void Deposits(ResourceSurvey survey,VeinData[] veins,int limit,HashSet<int> covered,
                                      bool infinite,double oreRate,double oilRate){
            for(int j=1;j<limit;j++){
                var v=veins[j];
                if(v.id!=j||v.type==EVeinType.None)continue;
                bool oil=v.type==EVeinType.Oil;
                survey.Deposit(v.productId,v.amount,1,covered.Contains(j),oil,infinite,
                               VeinData.oilSpeedMultiplier,oil?oilRate:oreRate);
            }
        }

        internal static double Power(MinerComponent miner,PowerConsumerComponent[] consumers,float[] serves){
            if(consumers==null||serves==null||miner.pcId<=0||miner.pcId>=consumers.Length)return 0;
            var c=consumers[miner.pcId];
            if(c.id!=miner.pcId||c.entityId!=miner.entityId||c.networkId<=0||c.networkId>=serves.Length)return 0;
            return serves[c.networkId];
        }

        // Mirrors MinerComponent.InternalUpdate's progress scale. Snapshot
        // throughput is a capacity estimate, not the one-minute factory history.
        internal static void Miner(ResourceSurvey survey,MinerComponent m,bool large,double power,double tech,
                                   int water,VeinData[] veins,int cursor,HashSet<int> covered){
            double rate=power<.1||m.workstate==EWorkState.Full||m.productCount>=MinerComponent.kMaxStack?
                0:ResourceSurvey.PerMinute(m.period,m.speed,tech)*power*Math.Max(0,m.speedDamper);
            if(m.type==EMinerType.Water){
                if(water>0){var a=survey.Get(water);a.Pumps++;a.Rate+=rate;}
                return;
            }
            bool oil=m.type==EMinerType.Oil;
            if((!oil&&m.type!=EMinerType.Vein)||m.veins==null||veins==null)return;
            int count=Math.Min(m.veinCount,m.veins.Length);
            if(oil)count=Math.Min(1,count);
            int previous=0;
            for(int k=0;k<count;k++){
                int id=m.veins[k];
                if(id<=0||id>=cursor||id>=veins.Length)continue;
                var v=veins[id];
                if(v.id!=id||v.amount<=0||v.productId<=0||v.type==EVeinType.None||(v.type==EVeinType.Oil)!=oil)continue;
                // Two miners on one vein both contribute throughput. Only
                // the distinct vein is removed from expansion potential.
                covered.Add(id);
                var a=survey.Get(v.productId);
                if(oil){a.Wells++;a.Rate+=rate*v.amount*VeinData.oilSpeedMultiplier;}
                else{
                    if(previous!=v.productId){if(large)a.Advanced++;else a.Miners++;previous=v.productId;}
                    a.Rate+=rate;
                }
            }
        }
        internal static void Collector(ResourceSurvey survey,StationComponent station,double factor){
            if(!station.isCollector||station.collectionIds==null||station.collectionPerTick==null||station.storage==null)return;
            int count=Math.Min(station.storage.Length,Math.Min(station.collectionIds.Length,station.collectionPerTick.Length));
            for(int k=0;k<count;k++){
                int item=station.collectionIds[k];
                var slot=station.storage[k];
                if(item<=0||slot.itemId!=item)continue;
                var a=survey.Get(item);a.Collectors++;
                if(slot.count<slot.max)a.Rate+=3600.0*station.collectionPerTick[k]*factor;
            }
        }
    }
}
