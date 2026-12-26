using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // What every part of a sheet carries, read from the sheet alone. Inlets,
    // tower ports and machines say what enters a belt, and the belt leads it
    // on. It needs no forecast, so it also holds for joined sheets and shops.
    internal sealed class SheetFlow {
        internal const int None=0,Carries=1,Makes=2,Uses=3;
        static readonly int[] Nothing=new int[0];
        readonly BlueprintBuilding[] parts;
        readonly List<int>[] held;
        readonly Func<int,int[]> makes,uses;
        // Sorters by what they take from, belts by what they come out of.
        readonly ILookup<BlueprintBuilding,BlueprintBuilding> arms,leaving;
        readonly Queue<KeyValuePair<BlueprintBuilding,int>> open=new Queue<KeyValuePair<BlueprintBuilding,int>>();
        readonly HashSet<int> sprays=new HashSet<int>();
        // Every material on the sheet: what comes in, then what is made on
        // the way, then what only leaves.
        internal readonly List<int> Goods=new List<int>();
        internal readonly HashSet<int> Entering=new HashSet<int>(),Leaving=new HashSet<int>();

        // `makes` and `uses` name the items of a recipe.
        internal SheetFlow(BlueprintData sheet,Func<int,int[]> makes,Func<int,int[]> uses){
            parts=sheet.buildings;this.makes=makes;this.uses=uses;
            held=new List<int>[parts.Length];
            arms=parts.Where(b=>Stock.IsArm(b.itemId)&&b.inputObj!=null).ToLookup(b=>b.inputObj);
            leaving=parts.Where(b=>Stock.IsBelt(b.itemId)&&b.inputObj!=null).ToLookup(b=>b.inputObj);
            var fed=new HashSet<BlueprintBuilding>(parts.Where(b=>b.outputObj!=null).Select(b=>b.outputObj));
            foreach(var b in parts){
                if(Layout.Tower(b.itemId)){
                    for(int i=0;i<5;i++)Put(b,Slot(b,i));
                    foreach(var belt in leaving[b])Put(belt,Slot(b,Port(b,belt.inputFromSlot)));
                }else if(Stock.IsArm(b.itemId)){
                    if(b.filterId>0)Put(b,b.filterId);
                    else if(b.inputObj!=null&&b.inputObj.recipeId>0)foreach(int item in makes(b.inputObj.recipeId))Put(b,item);
                }else if(b.itemId==GameIds.Fractionator){
                    foreach(var belt in leaving[b])Put(belt,belt.inputFromSlot==0?GameIds.Deuterium:GameIds.Hydrogen);
                }else if(b.itemId==GameIds.Dispenser){Put(b,b.filterId);Put(b.inputObj,b.filterId);}
                else if(Stock.IsBelt(b.itemId)&&b.inputObj==null&&!fed.Contains(b))Put(b,Label(b));
            }
            Lead();
            // Something else fills this belt. Its label still tells.
            foreach(var b in parts)if(held[b.index]==null&&Stock.IsBelt(b.itemId)&&Label(b)>0){Put(b,Label(b));Lead();}
            foreach(var list in held)if(list!=null)foreach(int item in list)
                if(item>=GameIds.ProliferatorI&&item<=GameIds.ProliferatorIII)sprays.Add(item);
            Sort();
        }
        static int Label(BlueprintBuilding b){
            int item=b.parameters==null||b.parameters.Length==0?0:b.parameters[0];
            // Belts can also show signals and recipes.
            return item>=1000&&item<12000?item:0;
        }
        static int Slot(BlueprintBuilding tower,int slot){
            var a=tower.parameters;
            return slot<0||slot>4||a==null||a.Length<=6*slot?0:a[6*slot];
        }
        static int Port(BlueprintBuilding tower,int port){
            var a=tower.parameters;
            return port<0||port>11||a==null||a.Length<=193+4*port?-1:a[193+4*port]-1;
        }
        void Put(BlueprintBuilding b,int item){
            if(b==null||item<=0)return;
            var list=held[b.index];
            if(list==null)held[b.index]=list=new List<int>(1);
            else if(list.Contains(item))return;
            list.Add(item);
            open.Enqueue(new KeyValuePair<BlueprintBuilding,int>(b,item));
        }
        void Lead(){
            while(open.Count>0){
                var next=open.Dequeue();
                var b=next.Key;int item=next.Value;
                bool belt=Stock.IsBelt(b.itemId),arm=Stock.IsArm(b.itemId);
                if(belt||arm)Enter(b.outputObj,item);
                else if(b.itemId==GameIds.Splitter||b.itemId==GameIds.Piler||b.itemId==GameIds.StorageTank)
                    foreach(var way in leaving[b])if(Lets(b,way,item))Put(way,item);
                // A machine keeps what it is given.
                if(arm||b.recipeId>0||Layout.Tower(b.itemId))continue;
                foreach(var a in arms[b])
                    if((a.filterId==0||a.filterId==item)&&Wants(a.outputObj,item))Put(a,item);
            }
        }
        void Enter(BlueprintBuilding b,int item){
            if(b!=null&&b.recipeId==0&&!Layout.Tower(b.itemId)&&b.itemId!=GameIds.Fractionator)Put(b,item);
        }
        bool Wants(BlueprintBuilding b,int item){
            return b==null||b.recipeId==0||uses(b.recipeId).Contains(item);
        }
        // CargoTraffic.UpdateSplitter: with a filter, the first outlet takes
        // that item only and the others take the rest.
        static bool Lets(BlueprintBuilding splitter,BlueprintBuilding way,int item){
            var a=splitter.parameters;
            int filter=splitter.itemId!=GameIds.Splitter?0:splitter.filterId>0?splitter.filterId:a!=null&&a.Length>5?a[5]:0;
            if(filter==0)return true;
            int slot=way.inputFromSlot;
            bool first=slot>=0&&slot<4&&a!=null&&a.Length>slot&&a[slot]==1;
            return first==(item==filter);
        }
        void Sort(){
            var recipes=parts.Where(b=>b.recipeId>0).Select(b=>(int)b.recipeId).Distinct().ToList();
            var made=new HashSet<int>(recipes.SelectMany(r=>makes(r)));
            var used=new HashSet<int>(recipes.SelectMany(r=>uses(r)));
            if(parts.Any(b=>b.itemId==GameIds.Fractionator)){made.Add(GameIds.Deuterium);used.Add(GameIds.Hydrogen);}
            var all=new HashSet<int>(held.Where(h=>h!=null).SelectMany(h=>h));
            all.UnionWith(made);all.UnionWith(used);
            foreach(int item in all){
                if(!made.Contains(item))Entering.Add(item);
                else if(!used.Contains(item)&&!sprays.Contains(item))Leaving.Add(item);
            }
            var level=all.ToDictionary(i=>i,i=>0);
            // Loops such as X-ray cracking stop after as many rounds as there
            // are recipes.
            for(int round=0,moved=1;round<recipes.Count&&moved>0;round++){
                moved=0;
                foreach(int r in recipes){
                    int up=1+uses(r).Select(i=>level[i]).DefaultIfEmpty(0).Max();
                    foreach(int item in makes(r))if(level[item]<up&&!uses(r).Contains(item)){level[item]=up;moved++;}
                }
            }
            Goods.AddRange(all.OrderBy(i=>Entering.Contains(i)?0:Leaving.Contains(i)?2:1).ThenBy(i=>level[i]).ThenBy(i=>i));
        }

        // What lies on a belt, in a sorter, a tower or a box.
        internal IList<int> At(int index){
            return index<0||index>=held.Length||held[index]==null?(IList<int>)Nothing:held[index];
        }
        internal int Role(BlueprintBuilding b,int item){
            if(b.recipeId>0)return makes(b.recipeId).Contains(item)?Makes:uses(b.recipeId).Contains(item)?Uses:None;
            if(b.itemId==GameIds.Fractionator)return item==GameIds.Deuterium?Makes:item==GameIds.Hydrogen?Uses:None;
            if(b.itemId==GameIds.SprayCoater)return sprays.Contains(item)?Uses:None;
            if(held[b.index]==null||!held[b.index].Contains(item))return None;
            // Generators burn what a sorter brings.
            return Stock.IsBelt(b.itemId)||Stock.IsArm(b.itemId)||Layout.Tower(b.itemId)||b.itemId==GameIds.Splitter||b.itemId==GameIds.Piler||b.itemId==GameIds.StorageTank||
                b.itemId==GameIds.Dispenser||leaving.Contains(b)||arms.Contains(b)||!Generator(b.itemId)?Carries:Uses;
        }
        static bool Generator(int id){
            return id==GameIds.ThermalPlant||id==GameIds.FusionPlant||id==GameIds.ArtificialStar||id==GameIds.RayReceiver;
        }
        // The material that a click on this part means. Machines are known by
        // what they make.
        internal int Main(BlueprintBuilding b){
            if(b.recipeId>0){var list=makes(b.recipeId);return list.Length>0?list[0]:0;}
            if(b.itemId==GameIds.Fractionator)return GameIds.Deuterium;
            if(b.itemId==GameIds.SprayCoater)return sprays.Count>0?sprays.First():0;
            return At(b.index).FirstOrDefault();
        }
    }
}
