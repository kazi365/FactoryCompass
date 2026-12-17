using System;
using System.Collections.Generic;
using System.Linq;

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

            // A better graph can use a different tier or machine count at the
            // same net input rates. Its chain, equipment and graph travel together.
            sealed class MeasuredLayout
            {
                internal readonly Option Owner;
                internal readonly ChainSheets Page;
                internal MeasuredLayout(Option owner,ChainSheets page){Owner=owner;Page=page;}
            }
            sealed class Improvements
            {
                internal readonly List<MeasuredLayout> Choices;
                internal readonly Objective Minimum;
                internal Improvements(List<MeasuredLayout> choices){
                    Choices=choices;
                    Minimum=Objective.Min(choices.Select(c=>c.Page.Metrics));
                }
            }
            readonly Dictionary<ChainSheets,Improvements> improvements=new Dictionary<ChainSheets,Improvements>();

            // Run geometry scans once, after all leaders have been refined.
            // Only keep candidates reachable from an actual selectable graph.
            void IndexLayouts(List<MeasuredLayout> pool,int selectable,Func<bool> stop)
            {
                for(int i=0;i<selectable;i++){
                    if(stop())throw new OperationCanceledException();
                    var pick=pool[i].Page;
                    var better=pool.Where(c=>c.Page.Raw<=pick.Raw+1e-9 && pick.DominantLayout(c.Page) &&
                        (!c.Page.Staggered || pick.Staggered || c.Page.Readability<=pick.Readability)).ToList();
                    if(better.Count>0)improvements.Add(pick,new Improvements(better));
                }
            }
            MeasuredLayout Improvement(ChainSheets pick,OptimizeWeights w)
            {
                Improvements group;
                if(!improvements.TryGetValue(pick,out group))return null;
                // Stable ties follow cold measurement order. Warm switches
                // only read scalar metrics, including for custom weights.
                var best=group.Choices[0];
                double score=best.Page.Metrics.Score(w,group.Minimum);
                for(int i=1;i<group.Choices.Count;i++){
                    var next=group.Choices[i];
                    double value=next.Page.Metrics.Score(w,group.Minimum);
                    if(value<score){best=next;score=value;}
                }
                return best;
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
