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
                internal readonly ChainSheets Sheets;
                internal MeasuredLayout(Option owner,ChainSheets page){Owner=owner;Sheets=page;}
            }
            sealed class Improvements
            {
                internal readonly List<MeasuredLayout> Choices;
                internal readonly Objective Minimum;
                internal Improvements(List<MeasuredLayout> choices){
                    Choices=choices;
                    Minimum=Objective.Min(choices.Select(c=>c.Sheets.Metrics));
                }
            }
            readonly Dictionary<ChainSheets,Improvements> improvements=new Dictionary<ChainSheets,Improvements>();

            // Geometry-only passes run after process selection. Their results
            // never re-normalize scores or move the comparison baseline.
            readonly Dictionary<ChainSheets,ChainSheets> finished=new Dictionary<ChainSheets,ChainSheets>();
            // Smaller sheets that draw a little more power. They stand beside
            // the sheet they come from and win only by SheetChoice.
            readonly HashSet<ChainSheets> roomSavers=new HashSet<ChainSheets>();
            void FinishLeaders(List<MeasuredLayout> pool,ChainSheets[] published,Stock stock,
                Func<bool> stop,ref int forecasts,ChainSheets.ModuleSamples samples){
                var open=pool.Where(t=>published.Contains(t.Sheets) && !finished.ContainsKey(t.Sheets) &&
                    !finished.ContainsValue(t.Sheets) && t.Owner.Model.Chain!=null && !t.Sheets.SpecialLine &&
                    !t.Sheets.IntegratedMall).GroupBy(t=>t.Sheets).Select(g=>g.First()).ToArray();
                var trials=new int[open.Length];
                var savers=new ChainSheets[open.Length];
                var better=Workers.Map(open.Length,i=>{
                    if(stop())throw new OperationCanceledException();
                    var q=open[i].Sheets;
                    var o=open[i].Owner;
                    var m=o.Model;
                    int used=0;
                    var equipment=o.Result.Pick.Modular && q.Single?m.Stock:o.Result.Equipment;
                    var next=q;
                    if(q.Coaters>0)
                        next=q.Modular?q.RefineModules(m,stop,ref used,samples,ChainSheets.ModulePass.SharedCoating):
                            q.PolishPage(m.Chain,equipment,stop,false,ref used,m,true);
                    if(next.Modular)
                        next=next.RefineModules(m,stop,ref used,samples,ChainSheets.ModulePass.SmallPages);
                    else
                        next=next.CloseRowGaps(m,equipment,stop,ref used).ShareWarpers(m,equipment,stop,ref used);
                    bool tighter=q.DominantLayout(next) && CanPublish(m,next,stock) && next.Raw<=q.Raw+1e-9;
                    if(!roomSavers.Contains(q)){
                        var saver=(tighter?next:q).RoomSaver(m,equipment,stop,ref used);
                        if(saver!=null && CanPublish(m,saver,stock) && saver.Raw<=q.Raw+1e-9)savers[i]=saver;
                    }
                    trials[i]=used;
                    return tighter?next:null;
                });
                forecasts+=trials.Sum();
                for(int n=0;n<open.Length;n++){
                    var o=open[n].Owner;
                    var q=open[n].Sheets;
                    var next=better[n];
                    if(savers[n]!=null && roomSavers.Add(savers[n]))pool.Add(new MeasuredLayout(o,savers[n]));
                    if(next==null)continue;
                    finished.Add(q,next);
                    pool.Add(new MeasuredLayout(o,next));
                    for(int i=0;i<published.Length;i++)if(published[i]==q)published[i]=next;
                }
            }

            // Run geometry scans once, after all leaders have been refined.
            // Only keep candidates reachable from an actual selectable graph.
            void IndexLayouts(List<MeasuredLayout> pool,int selectable,Func<bool> stop)
            {
                for(int i=0;i<selectable;i++){
                    if(stop())throw new OperationCanceledException();
                    var pick=pool[i].Sheets;
                    var better=pool.Where(c=>c.Sheets.Raw<=pick.Raw+1e-9 && pick.DominantLayout(c.Sheets) &&
                        (!c.Sheets.Staggered || pick.Staggered || c.Sheets.Readability<=pick.Readability)).ToList();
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
                double score=best.Sheets.Metrics.Score(w,group.Minimum);
                for(int i=1;i<group.Choices.Count;i++){
                    var next=group.Choices[i];
                    double value=next.Sheets.Metrics.Score(w,group.Minimum);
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
                        var rival=RivalSheets(r.Pick,Page,stock,weights).FirstOrDefault(o=>Page(o).PackedSupply);
                        if(rival!=null && seen.Add(Page(rival).Layouts))
                            leaders.Add(new KeyValuePair<AutoPlan,AutoPlan.Result>(rival.Model,
                                new AutoPlan.Result{Pick=Page(rival),Equipment=rival.Result.Equipment}));
                    });
                }
                var trials=new int[leaders.Count];
                var refined=Workers.Map(leaders.Count,i=>{
                    if(stop())throw new OperationCanceledException();
                    var model=leaders[i].Key;
                    var old=leaders[i].Value.Pick;
                    if(model.Chain==null || old.SpecialLine || old.IntegratedMall || old.BeltCopies)return null;
                    return old.Modular?old.RefineModules(model,stop,ref trials[i],samples):
                        old.PolishPage(model.Chain,leaders[i].Value.Equipment,stop,false,ref trials[i],model);
                });
                count+=trials.Sum();
                for(int i=0;i<leaders.Count;i++){
                    var model=leaders[i].Key;
                    var old=leaders[i].Value.Pick;
                    var next=refined[i];
                    if(next==null)continue;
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
