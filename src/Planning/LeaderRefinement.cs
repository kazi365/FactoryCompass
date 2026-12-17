using System;
using System.Collections.Generic;

namespace FactoryCompass
{
    internal sealed partial class RecipeSearch
    {
        internal sealed partial class Front
        {
            // Do not feed improvements back into anchoring or cross-recipe
            // normalization. Each preset has its own immutable upper bound.
            readonly Dictionary<Draft,ChainSheets> refinements=new Dictionary<Draft,ChainSheets>();
            ChainSheets Refined(ChainSheets original)
            {
                ChainSheets next;
                return refinements.TryGetValue(original.Layouts,out next)?next:original;
            }

            void RefineLeaders(Stock stock,Func<bool> stop,ref int count,ChainSheets.ModuleSamples samples)
            {
                var leaders=new List<KeyValuePair<AutoPlan,AutoPlan.Result>>();
                var seen=new HashSet<Draft>();
                foreach(var weights in OptimizeWeights.Presets){
                    if(stop())throw new OperationCanceledException();
                    Select(Preview(stock,weights),0,0,(m,r)=>{
                        if(seen.Add(r.Pick.Layouts))leaders.Add(new KeyValuePair<AutoPlan,AutoPlan.Result>(m,r));
                    });
                }
                foreach(var leader in leaders){
                    if(stop())throw new OperationCanceledException();
                    var model=leader.Key;
                    var result=leader.Value;
                    var old=result.Pick;
                    if(model.Chain==null || old.SpecialLine || old.IntegratedMall || old.BeltCopies)continue;
                    var next=old.Modular?old.RefineModules(model,stop,ref count,samples):
                        old.PolishPage(model.Chain,result.Equipment,stop,false,ref count,model);
                    double rate;
                    if(old.DominantLayout(next) && AutoPlan.Verified(next) && Buildable(next,stock) &&
                       next.Raw<=old.Raw+1e-9 && next.Trial.Rate.TryGetValue(model.Product,out rate) &&
                       rate>=model.PerMinute*FlowResult.Target)
                        refinements.Add(old.Layouts,next);
                }
            }
        }
    }
}
