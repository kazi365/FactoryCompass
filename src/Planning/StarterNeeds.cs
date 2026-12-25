using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // Which technologies stand between a save and its first sheet of an item:
    // blueprints, belts and sorters, and for every step a recipe and a machine.
    // The product alone says too little. The blue matrix (1002) needs only 1001,
    // while belts, assemblers, smelters and blueprints are 1601, 1201, 1401 and
    // 2701 of the game's technology table, in any order.
    internal sealed class StarterNeeds {
        internal Func<int,IEnumerable<Formula>> Recipes {get;set;}
        internal Func<int,int> Kind {get;set;}
        // What the save has, and the technology that brings the rest.
        internal Func<int,bool> Item {get;set;}
        internal Func<int,bool> Recipe {get;set;}
        internal Func<int,bool> Tech {get;set;}
        internal Func<int,int> ItemTech {get;set;}
        internal Func<int,int> RecipeTech {get;set;}
        internal Func<int,IEnumerable<int>> Before {get;set;}
        // The technology of blueprints, 0 once the save has them.
        internal int Blueprints {get;set;}

        internal int[] For(int product){
            var need=new HashSet<int>();
            Research(Blueprints,need);
            OneOf(Stock.Belts,need);OneOf(Stock.Arms,need);
            Step(product,true,new HashSet<int>(),need);
            // Drops of the Dark Fog have no technology.
            if(need.Count==0&&!Item(product))need.Add(0);
            return need.OrderBy(t=>t).ToArray();
        }
        // Without these no sheet of it can be drawn at all: belts, sorters and the
        // last step. What goes into that can come from outside.
        internal int[] Line(int product){
            var need=new HashSet<int>();
            OneOf(Stock.Belts,need);OneOf(Stock.Arms,need);
            Step(product,true,null,need);
            return need.OrderBy(t=>t).ToArray();
        }
        void Research(int tech,HashSet<int> need){
            if(tech<=0||Tech(tech)||!need.Add(tech))return;
            foreach(int before in Before(tech))Research(before,need);
        }
        void OneOf(int[] pool,HashSet<int> need){
            if(!pool.Any(Item))Research(ItemTech(pool[0]),need);
        }
        void Step(int item,bool goal,HashSet<int> seen,HashSet<int> need){
            // These come from outside in the planner too.
            if(seen!=null&&!seen.Add(item)||!goal&&(item<=GameIds.LastRawResource||item==GameIds.Hydrogen||item==GameIds.Deuterium||item==GameIds.Photon))return;
            var known=Recipes(item).Where(f=>Kind(f.Type)>=0&&Kind(f.Type)<Stock.Pools.Length).ToList();
            var pick=known.FirstOrDefault(f=>Recipe(f.Id)&&Stock.Pools[Kind(f.Type)].Any(Item))??known.FirstOrDefault();
            if(pick==null)return;
            if(!Recipe(pick.Id))Research(RecipeTech(pick.Id),need);
            OneOf(Stock.Pools[Kind(pick.Type)],need);
            if(seen!=null)foreach(int part in pick.In)Step(part,false,seen,need);
        }
    }
}
