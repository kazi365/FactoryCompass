using System;
using System.Collections.Generic;
using System.Linq;
namespace FactoryCompass {
    public sealed partial class ChainSheets {
        // An upper bound at the requested load, calculated during the existing
        // transfer audit. This is only a shortlist key, never a displayed rate.
        internal double TransportBound=1;
        // Retain the warning for the tightest measured transfer. Unrelated
        // inventory, layout and byproduct advice can share Constraints.
        internal string TransferProblem { get; private set; }
        bool Bound(double rate,double demand){
            if(demand<=1e-7)return false;
            double previous=TransportBound;
            TransportBound=Math.Min(previous,rate/demand);
            if(!(TransportBound<previous))return false;
            TransferProblem=null;
            return true;
        }
        readonly List<string> transportWarnings=new List<string>();
        // Take() consumes the bag in drawing order, which can put the few
        // faster sorters on a lightly loaded final output. Reassign only
        // already budgeted, unstacked I/II arms, before the transport audit.
        // The donor must still unload the entire machine at installed speed.
        internal static int PrioritizePickups(SupplyChain plan,Stock stock,List<BlueprintBuilding> arms,
                Dictionary<int,Need> recipes){
            if(!stock.InGame||stock.ArmTier!=0||stock.IntegratedMall||
                !arms.Any(a=>a.itemId==GameIds.SorterII)||!arms.Any(a=>a.itemId==GameIds.SorterI))return 0;
            var loads=new Dictionary<BlueprintBuilding,double>();
            var donors=new List<BlueprintBuilding>();
            var receivers=new List<BlueprintBuilding>();
            var entries=arms.ToLookup(a=>a.outputObj.index);
            foreach(var a in arms){
                bool input=a.itemId==GameIds.SorterI && Stock.IsBelt(a.inputObj.itemId);
                if(!input && !(a.itemId==GameIds.SorterII && Stock.IsBelt(a.outputObj.itemId)))continue;
                var unit=input?a.outputObj:a.inputObj;
                Need n;
                if(unit.recipeId<=0 || !recipes.TryGetValue(unit.recipeId,out n) || n.Kind==2)continue;
                var f=n.Recipe;
                var machine=plan.Data.Machines[f.Type].First(m=>m.Id==unit.itemId);
                double speed=machine.Speed*n.Speed*3600/f.Ticks;
                double basic=ArmTransport.Rate(stock,GameIds.SorterI,ArmTransport.Span(a),!input);
                if(input){
                    int ix=Array.IndexOf(f.In,(int)a.filterId);
                    if(ix<0 || entries[unit.index].Count(t=>t.filterId==a.filterId)!=1)continue;
                    double demand=speed*f.Qty[ix];
                    if(demand+1e-7<basic)continue;
                    loads[a]=demand/basic;
                    receivers.Add(a);
                }else{
                    if(f.Out.Length!=1 || a.filterId!=n.Id)continue;
                    double demand=speed*n.Gain*f.Amount(n.Id);
                    if(demand+1e-7>=basic)continue;
                    loads[a]=demand/basic;
                    donors.Add(a);
                }
            }
            int count=0;
            var offers=donors.OrderBy(a=>loads[a]).ThenBy(a=>a.index).ToArray();
            foreach(var dest in receivers.OrderByDescending(a=>loads[a]).ThenBy(a=>a.index)){
                if(count==offers.Length)break;
                var src=offers[count++];
                var id=dest.itemId;var model=dest.modelIndex;
                dest.itemId=src.itemId;dest.modelIndex=src.modelIndex;
                src.itemId=id;src.modelIndex=model;
            }
            return count;
        }
        void TransferWarning(int page,string message,bool tightest=false){
            if(tightest)TransferProblem=message;
            if(!Single){Warn(page,message);return;}
            if(Constraints.Contains(message))return;
            transportWarnings.Add(message);
            Constraints.Insert(0,message);
        }
        // Sum all lab floors sharing a base before testing that base's arms.
        Dictionary<int,double> AuditTransfers(int page,BlueprintBuilding[] parts,List<BlueprintBuilding> arms,
                SupplyChain plan,Dictionary<int,Need> recipes,Stock stock){
            var imports=new Dictionary<int,double>();
            var pickups=arms.ToLookup(a=>a.inputObj.index);
            var drops=arms.ToLookup(a=>a.outputObj.index);
            var loads=new Dictionary<int,double>();
            var beltLimits=new Dictionary<int,double>();
            var materials=new Dictionary<int,int>();
            var layers=new Dictionary<int,int>();
            foreach(var group in parts.Where(b=>b.recipeId>0).GroupBy(BaseUnit)){
                var root=group.Key;
                var n=recipes[root.recipeId];
                var formula=n.Recipe;
                double cycles=n.Rate/Capacity[n.Id]*group.Sum(b=>plan.Data.Machines[formula.Type].First(m=>m.Id==b.itemId).Speed)
                    *n.Speed*3600/formula.Ticks;
                for(int i=0;i<formula.In.Length;i++){
                    int material=formula.In[i];
                    double demand=cycles*formula.Qty[i];
                    Plan.Add(imports,material,demand);
                    double intake=drops[root.index].Where(a=>a.filterId==material).Sum(a=>ArmTransport.Rate(stock,a));
                    bool tightest=Bound(intake,demand);
                    if(intake+1e-7<demand)TransferWarning(page,stock.Name(n.Id)+" 的"+stock.Name(material)+"进料分拣偏慢",tightest);
                }
                foreach(int id in formula.Out){
                    double need=cycles*formula.Amount(id)*n.Gain;
                    var output=pickups[root.index].Where(a=>a.filterId==id).ToArray();
                    double rate=output.Sum(a=>ArmTransport.Rate(stock,a));
                    string label=id==n.Id?stock.Name(id):"副产物 "+stock.Name(id);
                    bool tightest=Bound(rate,need);
                    if(rate+1e-7<need)TransferWarning(page,label+" 出料分拣不足，需 "+need.ToString("0.#")+" / 分",tightest);
                    if(id==n.Id)continue;
                    foreach(var arm in output){
                        var cell=arm.outputObj;
                        if(!Stock.Belts.Contains(cell.itemId))continue;
                        double limit=ArmTransport.Belt(cell.itemId);
                        int remaining=parts.Length;
                        while(cell.outputObj!=null&&Stock.Belts.Contains(cell.outputObj.itemId)&&--remaining>0){
                            cell=cell.outputObj;
                            limit=Math.Min(limit,ArmTransport.Belt(cell.itemId));
                        }
                        int key=cell.index;
                        int prior;
                        layers[key]=Math.Min(layers.TryGetValue(key,out prior)?prior:4,ArmTransport.Layers(stock,arm.itemId));
                        Plan.Add(loads,key,need*ArmTransport.Rate(stock,arm)/rate);
                        beltLimits[key]=Math.Min(beltLimits.ContainsKey(key)?beltLimits[key]:limit,limit);
                        materials[key]=id;
                        if(Single&&cell.outputObj==null&&!SideOutlets.ContainsKey(key)&&!Reuse.ContainsKey(id))
                            TransferWarning(page,label+" 缺少出料口");
                    }
                }
            }
            foreach(var item in loads){
                int key=item.Key;
                double limit=beltLimits[key]*layers[key];
                bool tightest=Bound(limit,item.Value);
                if(item.Value>limit+1e-6)TransferWarning(page,"副产物 "+stock.Name(materials[key])+" 出料带不足，需 "+item.Value.ToString("0.#")+" / 分，上限 "+limit.ToString("0.#"),tightest);
            }
            return imports;
        }
        static BlueprintBuilding BaseUnit(BlueprintBuilding b){
            while(b.inputObj!=null&&b.inputObj.recipeId==b.recipeId)b=b.inputObj;
            return b;
        }
    }
}
