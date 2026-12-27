using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace FactoryCompass {
    // Value identity of the frozen input, not the identities of its delegates.
    // Keep the bytes too: a hash collision must never authorize a cache hit.
    internal sealed class PlanKey : IEquatable<PlanKey> {
        readonly byte[] bytes;
        readonly int hash;
        PlanKey(byte[] data){
            bytes=data;
            unchecked {int h=17;foreach(byte b in data)h=h*31+b;hash=h;}
        }
        public override int GetHashCode(){return hash;}
        public override bool Equals(object obj){return Equals(obj as PlanKey);}
        public bool Equals(PlanKey other){
            if(other==null||other.hash!=hash||bytes.Length!=other.bytes.Length)return false;
            for(int i=0;i<bytes.Length;i++)if(bytes[i]!=other.bytes[i])return false;
            return true;
        }
        static void Ids(BinaryWriter w,IEnumerable<int> values){
            if(values==null){w.Write(-1);return;}
            var keys=values.OrderBy(x=>x).ToArray();w.Write(keys.Length);
            foreach(int key in keys)w.Write(key);
        }
        static void Series(BinaryWriter w,int[] v){
            w.Write(v.Length);foreach(int id in v)w.Write(id);
        }
        static void Map(BinaryWriter w,Dictionary<int,int> map){
            w.Write(map.Count);
            foreach(var e in map.OrderBy(x=>x.Key)){w.Write(e.Key);w.Write(e.Value);}
        }
        static void FormulaData(BinaryWriter w,Planner p,Formula f){
            w.Write(f.Id);w.Write(f.Type);w.Write(f.Ticks);w.Write(f.Productive);
            w.Write(p.Known==null||p.Known(f.Id));
            Series(w,f.In);Series(w,f.Qty);Series(w,f.Out);Series(w,f.Yield);
        }
        internal static PlanKey Capture(AutoPlan model,Dictionary<int,LocalFeed> local,HashSet<int> inside){
            return Capture(model,local,inside,true);
        }
        // What the player asked for, without the numbers that move while the
        // factory runs: the bag, the stocks and rates of the planet, and
        // research that changes nothing the planner reads. The weights belong
        // to the question here. The other key keeps one view for each of them.
        internal static PlanKey Request(AutoPlan model,HashSet<int> inside){
            return Capture(model,new Dictionary<int,LocalFeed>(),inside,false);
        }
        internal static PlanKey Shop(AutoPlan model,HashSet<int> inside,Dictionary<int,int> orders,int route){
            using(var stream=new MemoryStream(32768))
            using(var w=new BinaryWriter(stream)){
                w.Write(Request(model,inside).bytes);
                Map(w,orders);w.Write(route);
                return new PlanKey(stream.ToArray());
            }
        }
        static PlanKey Capture(AutoPlan model,Dictionary<int,LocalFeed> local,HashSet<int> inside,bool live){
            var p=model.Recipes;var s=model.Stock;
            using(var stream=new MemoryStream(32768))
            using(var w=new BinaryWriter(stream)){
                w.Write(model.Product);w.Write(model.PerMinute);Ids(w,model.Outside);Ids(w,inside);
                w.Write((int)p.Preference);w.Write(p.Tier);w.Write(p.Spray);w.Write(p.Chain);
                w.Write(p.Power);w.Write(p.Acc);w.Write(p.Bonus);
                Map(w,p.ByType);Map(w,p.ByProduct);Map(w,p.Choices);Ids(w,p.External);
                w.Write(p.Recipes.Count);
                foreach(var pair in p.Recipes.OrderBy(x=>x.Key)){
                    w.Write(pair.Key);w.Write(pair.Value.Count);
                    foreach(var f in pair.Value)FormulaData(w,p,f);
                }
                w.Write(p.Loops.Count);
                foreach(var pair in p.Loops.OrderBy(x=>x.Key)){
                    w.Write(pair.Key);FormulaData(w,p,pair.Value);
                }
                w.Write(p.Known==null||p.Known(115));
                w.Write(p.Machines.Count);
                foreach(var pair in p.Machines.OrderBy(x=>x.Key)){
                    w.Write(pair.Key);w.Write(model.Family(pair.Key));w.Write(pair.Value.Count);
                    foreach(var m in pair.Value){w.Write(m.Id);w.Write(m.MW);w.Write(m.Speed);}
                }
                w.Write(s.Version??"");
                w.Write(s.Factory);w.Write(s.Single);w.Write(s.InGame);w.Write(s.CanDeliver);
                w.Write(s.Compact);w.Write(s.SupplyOutputs);w.Write(s.BeltOutputs);w.Write(s.Suite);
                w.Write(s.ExternalSender);w.Write(s.Balanced);w.Write(s.AirBridge);
                w.Write(s.StackInput);w.Write(s.StackOutput);w.Write(s.LegacyStack);w.Write(s.Bidirectional);
                w.Write(s.Dock);w.Write(s.DockSide);w.Write(s.StationStack);w.Write(s.AutoStationStack);w.Write(s.DockWarper);
                w.Write(s.Fractionate);w.Write(s.LoopRecipe);w.Write(s.RowPolicy);w.Write(s.RowSpan);
                w.Write(s.SiteWidth);w.Write(s.SiteHeight);w.Write(s.Cluster);w.Write(s.Reverse);
                w.Write(s.Zone==null?-1:s.Zone.Index);w.Write(s.Zone==null?0:s.Zone.Segments);
                w.Write(s.Zone==null?0:s.Zone.Low);w.Write(s.Zone==null?0:s.Zone.High);
                w.Write(s.PreferHistory);w.Write(s.SelfSpray);w.Write(s.Narrow);w.Write(s.MixedBelts);
                w.Write(s.Closed);w.Write(s.ShortDock);w.Write(s.KeepOrder);w.Write(s.KeepLanes);
                w.Write(s.WestBank);w.Write(s.Shelves);w.Write(s.TightShelves);w.Write(s.RowScale);w.Write(s.NarrowCoating);
                w.Write(s.RefRun);w.Write(s.RefPitch);w.Write(s.RefCount);w.Write(s.RefBelts);
                w.Write(s.RefForks);w.Write(s.RefPiles);w.Write(s.RefDirect);w.Write(s.RefArea);
                w.Write(s.Variant);w.Write(s.LabDepth);w.Write(s.BoxDepth);w.Write(s.Spray);w.Write(s.AutoSpray);
                w.Write(s.Acc);w.Write(s.Power);w.Write(s.Bonus);w.Write(s.Grade);w.Write(s.Doses);
                w.Write(s.CourierSpeed);w.Write(s.CourierMaxAngle);w.Write(s.Carry);
                w.Write(s.Shape);w.Write(s.Feed);w.Write(s.BeltTier);w.Write(s.ArmTier);
                w.Write(s.IntegratedMall);w.Write(s.ShopPattern);w.Write(s.ShopParallel);w.Write(s.ShopBoundary);w.Write(s.ShopFold);w.Write(s.ShopBelts);w.Write(s.ShopGaps);w.Write(s.ShopClosed);
                if(s.IntegratedMall||s.ShopClosed){Map(w,s.ShopMachines);w.Write(s.OnlyPile);w.Write(s.PreferShopTech);w.Write(s.ShopPairedStage);w.Write(s.ShopPairedCount);}
                w.Write(s.Grid);w.Write(s.Routing);w.Write(s.Outlet);w.Write(s.Limit);w.Write(s.Mode);w.Write(s.Tier);
                Ids(w,s.Intermediate);Ids(w,s.SprayRecipes);Map(w,s.MachineIds);Map(w,s.RecipeIds);
                Map(w,s.Trade);Map(w,s.Limits);Map(w,s.Used);
                w.Write(s.Rates.Count);
                foreach(var r in s.Rates.OrderBy(x=>x.Key)){w.Write(r.Key);w.Write(r.Value);}
                w.Write(s.Prep.Count);
                foreach(var r in s.Prep.OrderBy(x=>x.Key)){
                    var v=r.Value;w.Write(r.Key);w.Write(v.Product);w.Write(v.Recipe);
                    w.Write(v.FixedMachine);w.Write(v.Kind);Series(w,v.Input);Series(w,v.Qty);
                }
                w.Write(local.Count);
                foreach(var r in local.OrderBy(x=>x.Key)){
                    var v=r.Value;w.Write(r.Key);w.Write(v.Inventory);w.Write(v.Stock);w.Write(v.Measured);
                    w.Write(v.Nominal);w.Write(v.NominalUse);w.Write(v.Made);w.Write(v.Used);
                }
                w.Write(live?model.Technology??"":"");
                if(!live){
                    var g=s.Weights;
                    w.Write(g.Area);w.Write(g.Parts);w.Write(g.Power);w.Write(g.Raw);w.Write(g.Construction);
                }
                // The game supplies the entire item table, including hand inventory.
                // Standalone callers can instead derive the closed set of referenced IDs.
                var ids=model.ItemIds??p.Recipes.Values.SelectMany(x=>x).Concat(p.Loops.Values).SelectMany(f=>f.In.Concat(f.Out))
                    .Concat(p.Machines.Values.SelectMany(x=>x).Select(m=>m.Id))
                    .Concat(Stock.Pools.SelectMany(x=>x)).Concat(Stock.Arms).Concat(Stock.Belts)
                    .Concat(new[]{GameIds.PLS,GameIds.ILS,GameIds.Dispenser,GameIds.LogisticsBot,
                        GameIds.TeslaTower,GameIds.SatelliteSubstation,GameIds.Piler,GameIds.Splitter,GameIds.StorageTank,
                        GameIds.SprayCoater,GameIds.SmallStorage,GameIds.Fractionator,GameIds.Proliferator(s.Grade)})
                    .Distinct().OrderBy(i=>i).ToArray();
                w.Write(ids.Length);
                foreach(int id in ids){
                    bool open=s.Unlocked(id);
                    w.Write(id);w.Write(open);w.Write(live?s.Bag(id):0);w.Write(s.Pattern(id));
                    w.Write(p.CanBuild==null||p.CanBuild(id));
                    bool metadata=model.ItemIds!=null||open;
                    w.Write(metadata);
                    if(metadata){
                        w.Write(s.Model==null?0:s.Model(id));w.Write(s.Stack(id));
                        w.Write(s.Name==null?"":s.Name(id)??"");
                    }
                }
                s.Facilities.WriteKey(w);
                if(s.Inlets!=null){
                    w.Write(0x46434932);
                    w.Write(s.Inlets.Distance);
                    Map(w,s.Inlets.Choices);
                }
                return new PlanKey(stream.ToArray());
            }
        }
    }
}
