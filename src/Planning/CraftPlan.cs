using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // A collection source never enters Planner.Recipes or the production
    // solver. Its empty input list belongs to the route presentation.
    internal sealed class CraftSource {
        static readonly int[] NoInputs=new int[0];
        internal readonly Formula Recipe;
        internal CraftSource(Formula recipe){Recipe=recipe;}
        internal bool IsMining {get{return Recipe==null;}}
        internal int[] Inputs {get{return IsMining?NoInputs:Recipe.In;}}
        internal int Id {get{return IsMining?Planner.Gather:Recipe.Id;}}
    }

    public sealed partial class Planner {
        // Positive IDs address game recipes, 0 restores automatic selection.
        // Gather is stored outside the range of zero-based recipe indices.
        internal const int Gather=-1;
        // A fractionator uses its own looping blueprint. Keep its source
        // distinct from a gas-giant import after connecting that feeder.
        const int Fractionation=-115;
        internal static Formula FractionRecipe(){
            return new Formula{Id=115,Type=-1,Ticks=60,In=new[]{GameIds.Hydrogen},Qty=new[]{1},
                Out=new[]{GameIds.Deuterium},Yield=new[]{1}};
        }
        internal bool CanGather(int item){
            return item==GameIds.SiliconOre || item==GameIds.SulfuricAcid ||
                item==GameIds.OrganicCrystal || item==GameIds.Hydrogen ||
                item==GameIds.Deuterium || !Recipes.ContainsKey(item);
        }
        internal IEnumerable<CraftSource> Sources(int item){
            if(CanGather(item))yield return new CraftSource(null);
            if(item==GameIds.Deuterium)yield return new CraftSource(FractionRecipe());
            List<Formula> list;
            if(Recipes.TryGetValue(item,out list))foreach(var f in list)yield return new CraftSource(f);
        }
        internal int SourceChoice(int item){
            int index;
            if(Choices.TryGetValue(item,out index)&&index<0)return index==Fractionation?115:Gather;
            return ChosenRecipe(item);
        }
        internal CraftSource SelectedSource(int item){
            int pin=SourceChoice(item);
            if(pin==115&&item==GameIds.Deuterium)return new CraftSource(FractionRecipe());
            if(pin==Gather||pin==0&&(item==GameIds.SiliconOre||
                item==GameIds.Hydrogen||item==GameIds.Deuterium))return new CraftSource(null);
            return new CraftSource(Get(item));
        }
        // Steps from the ore by the usual recipes, to group lists by. Unlocks
        // and recipe choices must not move a product to another group.
        readonly Dictionary<int,int> usualLevels=new Dictionary<int,int>();
        internal int UsualLevel(int item){
            int level;
            if(usualLevels.TryGetValue(item,out level))return level;
            List<Formula> list;
            if(item==GameIds.SiliconOre||item==GameIds.Hydrogen||item==GameIds.Deuterium||
                !Recipes.TryGetValue(item,out list)||list.Count==0)return usualLevels[item]=1;
            // A recipe that leads back to its own product ends here.
            usualLevels[item]=0;
            foreach(int input in list.OrderBy(f=>f.Out[0]!=item).ThenBy(f=>f.Id).First().In)
                level=Math.Max(level,UsualLevel(input));
            return usualLevels[item]=Math.Max(2,level+1);
        }
        internal bool SelectSource(int item,int id){
            if(id==115&&item==GameIds.Deuterium){
                if(Known!=null&&!Known(id))return false;
                Choices[item]=Fractionation;
                External.Add(item);
                return true;
            }
            bool feeder=SourceChoice(item)==115;
            if(id==Gather){
                if(!CanGather(item))return false;
                Choices[item]=Gather;
            }else if(!ChooseRecipe(item,id))return false;
            if(feeder||SelectedSource(item).IsMining)External.Remove(item);
            return true;
        }
        // External contains only explicit imports. Translate direct sources
        // into the existing search's input contract on the snapshot boundary.
        internal HashSet<int> InputBoundary(int product){
            var result=new HashSet<int>(External.Where(id=>id!=product&&!SelectedSource(id).IsMining));
            foreach(int id in new[]{GameIds.Hydrogen,GameIds.Deuterium,GameIds.Photon})
                if(id!=product && SourceChoice(id)<=0)result.Add(id);
            foreach(var pair in Choices)
                if(pair.Key!=product&&pair.Value==Gather&&pair.Key!=GameIds.SiliconOre)result.Add(pair.Key);
            return result;
        }
        // The existing belt-only planner tests with no stations available.
        // Excluding them must never remove a station that is itself a product
        // or ingredient, including in an alternate recipe.
        internal bool UsesStationItems(int product){
            var visited=new HashSet<int>();
            var pending=new Stack<int>();
            pending.Push(product);
            while(pending.Count!=0){
                int id=pending.Pop();
                if(id==GameIds.PLS||id==GameIds.ILS)return true;
                List<Formula> recipes;
                if(!visited.Add(id)||!Recipes.TryGetValue(id,out recipes))continue;
                foreach(var recipe in recipes)foreach(var input in recipe.In)pending.Push(input);
            }
            return false;
        }
        internal bool SetImport(int item,bool external,ISet<int> inside){
            if(SelectedSource(item).IsMining||SourceChoice(item)==115)return false;
            if(external){External.Add(item);inside.Remove(item);}
            else{External.Remove(item);inside.Add(item);}
            return true;
        }
    }

    internal sealed class CraftRow {
        internal int Item,Level,MachineCount;
        internal double TotalRate,InletRate;
        internal bool Final,Byproduct;
        internal CraftSource Source;
        internal bool IsInput {get{return InletRate>0;}}
        internal bool Made {get{return MachineCount>0;}}
        internal bool Editable {get{return !Final&&!Byproduct&&Level>=2;}}
        internal readonly HashSet<int> Consumers=new HashSet<int>();
    }

    // A read-only view of the selected plan. The layout's levels, order,
    // and module boundaries are intentionally absent from this model.
    internal sealed class CraftPlan {
        readonly Planner planner;
        readonly Plan plan;
        readonly int product;
        readonly IDictionary<int,Formula> remembered;
        readonly Dictionary<int,int> levels=new Dictionary<int,int>();
        readonly HashSet<int> visiting=new HashSet<int>();
        readonly Dictionary<int,double> gross=new Dictionary<int,double>();
        internal readonly Dictionary<int,CraftRow> Items=new Dictionary<int,CraftRow>();
        internal IEnumerable<CraftRow> Inputs {get{return Items.Values.Where(r=>r.IsInput);}}
        internal IEnumerable<CraftRow> Materials {get{return Items.Values.Where(r=>r.Level>=2&&(r.Made||r.IsInput));}}
        internal CraftPlan(Planner data,Plan current,int target,IDictionary<int,Formula> history=null){
            planner=data;plan=current;product=target;remembered=history;
            foreach(var pair in plan.Steps){
                var line=pair.Value;
                var row=Row(pair.Key);
                row.MachineCount=(int)line.Count;
                row.TotalRate=line.Rate;
                var f=line.Formula;
                for(int i=0;i<f.In.Length;i++){
                    int id=f.In[i];
                    if(plan.Seed.ContainsKey(id))continue;
                    Row(id).Consumers.Add(pair.Key);
                    Plan.Add(gross,id,plan.Runs(line)*f.Qty[i]);
                }
            }
            foreach(var p in plan.Supply){
                if(p.Value<=0)continue;
                var row=Row(p.Key);
                row.InletRate=p.Value;
                if(!row.Made)row.TotalRate=p.Value;
                if(p.Key==plan.Coating)
                    foreach(var line in plan.Steps.Values)
                        if(line.Factor>1||line.Boost>1||line.Formula.Id==115)row.Consumers.Add(line.Product);
            }
            foreach(var row in Items.Values){
                row.Byproduct=!row.Made&&!row.IsInput;
                if(row.Byproduct)gross.TryGetValue(row.Item,out row.TotalRate);
            }
        }
        CraftSource Source(int id){
            Line line;
            if(plan.Steps.TryGetValue(id,out line))return new CraftSource(line.Formula);
            var selected=planner.SelectedSource(id);
            Formula previous;
            if(!selected.IsMining&&remembered!=null&&planner.SourceChoice(id)==0&&remembered.TryGetValue(id,out previous))
                return new CraftSource(previous);
            return selected;
        }
        // Resolve even hidden children from selected recipes. Neither
        // membership in External nor the selected page affects a level.
        internal int CraftLevel(int id){
            int value;
            if(levels.TryGetValue(id,out value))return value;
            if(!visiting.Add(id))return 0;
            try{
                var source=Source(id);
                value=source.IsMining?1:2;
                foreach(int input in source.Inputs)
                    value=Math.Max(value,1+CraftLevel(input));
                return levels[id]=value;
            }finally{visiting.Remove(id);}
        }
        CraftRow Row(int id){
            CraftRow row;
            if(!Items.TryGetValue(id,out row)){
                row=new CraftRow{Item=id,Level=CraftLevel(id),Source=Source(id),Final=id==product};
                Items.Add(id,row);
            }
            return row;
        }
        internal IEnumerable<int> ReachableRecipes(){
            var pending=new Stack<int>();
            var visited=new HashSet<int>();
            pending.Push(product);
            while(pending.Count!=0){
                int id=pending.Pop();
                if(!visited.Add(id))continue;
                var source=Source(id);
                if(source.IsMining||source.Id==115)continue;
                if(id!=product)yield return id;
                foreach(int child in source.Inputs)pending.Push(child);
            }
        }
        internal bool Highlight(int id,int selected){
            CraftRow row;
            return selected>0&&(id==selected||Items.TryGetValue(selected,out row)&&row.Consumers.Contains(id));
        }
        internal List<RecipeEdge> Tree(HashSet<int> folded=null){
            var rows=new List<RecipeEdge>();
            Walk(product,1,0,rows,new HashSet<int>(),folded);
            return rows;
        }
        void Walk(int parent,double share,int depth,List<RecipeEdge> rows,HashSet<int> path,HashSet<int> folded){
            Line line;
            if(!plan.Steps.TryGetValue(parent,out line)||!path.Add(parent))return;
            var f=line.Formula;
            bool special=plan.Seed.Count!=0||f.Id==115&&parent==GameIds.Deuterium;
            for(int i=0;i<f.In.Length;i++){
                int id=f.In[i];
                var row=Row(id);
                bool recycle=plan.Seed.ContainsKey(id)||path.Contains(id);
                double rate=plan.Runs(line)*f.Qty[i]*share;
                bool build=!special&&!recycle&&row.Made;
                rows.Add(new RecipeEdge{Item=id,Parent=parent,Depth=depth,Quantity=f.Qty[i],
                    PerMinute=rate,Last=i+1==f.In.Length,Return=recycle,Byproduct=row.Byproduct,
                    Toggle=!special&&!recycle&&(row.Editable||planner.Sources(id).Skip(1).Any()),
                    External=row.IsInput&&!row.Made,Expandable=build});
                if(build&&(folded==null||!folded.Contains(id))){
                    double demand;
                    if(gross.TryGetValue(id,out demand)&&demand>0)
                        Walk(id,rate/demand,depth+1,rows,path,folded);
                }
            }
            path.Remove(parent);
        }
    }

    internal static class BlueprintTech {
        internal static int Level(int count){
            return count<=150?1:count<=300?2:count<=900?3:count<=3600?4:5;
        }
        internal static string Label(int count){
            return "批量建造 Lv."+Level(count);
        }
    }
}
