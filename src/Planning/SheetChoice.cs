using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    internal sealed partial class RecipeSearch {
        internal sealed partial class Front {
            // The process is named from loose drawings. Folding and polishing
            // then shrink some sheets far more than others, so a plan that lost
            // on its loose size can win on its final one. Compare once more at
            // the end. The earlier winner always takes part, so by the
            // player's own weights the result is never worse. A gain under two
            // percent is not worth a different drawing.
            const double Gain=.02;
            List<MeasuredLayout> sheets=new List<MeasuredLayout>();

            static bool Sheet(ChainSheets q){
                return q.Single && !q.BeltCopies && !q.SpecialLine && !q.IntegratedMall;
            }
            // One sheet without towers, no more ore or missing parts. Coating
            // stays with a process that has it. Where power comes first it may
            // not rise. Elsewhere a sheet that replaces another may use at most
            // half as much again, the ratio at which small blocks already
            // prefer the efficient machine.
            static bool Rival(ChainSheets x,ChainSheets head,OptimizeWeights w){
                return x!=head && Sheet(x) && !head.BeltCopies && !head.SpecialLine && !head.IntegratedMall &&
                    x.Missing<=head.Missing && x.Docks<=head.Docks && x.Raw<=head.Raw+1e-7 &&
                    (w.Area>=.42||head.Staggered||!x.Staggered) && (head.Coaters==0||x.Coaters>0) &&
                    (w.Power>=.5 ? x.Power<=head.Power+1e-7 : w.Area>=.42||!head.Single||x.Power<=ChainSheets.MostPower*head.Power);
            }
            // Tidy belts break near ties, except where only size counts. A
            // strip counts as more land than it takes.
            static double Cost(ChainSheets q,OptimizeWeights w,Objective min){
                return q.Metrics.Score(w,min)+(w.Area>=.42?0:(w.Area+w.Parts)*q.Readability)+
                    w.Area*(q.Outline-q.Area)/Math.Max(1,min.Area);
            }
            // Before folding this only shortlists. Best first.
            IEnumerable<Option> RivalSheets(ChainSheets head,Func<Option,ChainSheets> page,Stock stock,OptimizeWeights w){
                var rivals=rows.Where(o=>Rival(page(o),head,w) && Buildable(page(o),stock)).ToList();
                var min=Objective.Min(rivals.Select(o=>page(o).Metrics).Concat(new[]{head.Metrics}));
                return rivals.OrderBy(o=>Cost(page(o),w,min)).ThenBy(o=>page(o).Parts);
            }
            // Give the best rival of every preset the same last pass.
            void FinishRivals(List<MeasuredLayout> pool,ChainSheets[] published,Stock stock,
                Func<bool> stop,ref int forecasts,ChainSheets.ModuleSamples samples){
                Action index=()=>sheets=pool.Where(c=>c.Sheets.PackedSupply && Sheet(c.Sheets)).ToList();
                index();
                var rivals=published.Select((q,i)=>q==null?null:SheetChoice(q,OptimizeWeights.Presets[i],false))
                    .Where(c=>c!=null).Select(c=>c.Sheets).Distinct().ToArray();
                FinishLeaders(pool,rivals,stock,stop,ref forecasts,samples);
                index();
                for(int i=0;i<published.Length;i++){
                    var sheet=published[i]==null?null:SheetChoice(published[i],OptimizeWeights.Presets[i]);
                    if(sheet!=null)published[i]=sheet.Sheets;
                }
            }
            // Scalar comparisons only. Sliders call this on the UI thread.
            MeasuredLayout SheetChoice(ChainSheets head,OptimizeWeights w,bool better=true){
                var rivals=sheets.Where(c=>Rival(c.Sheets,head,w)).ToList();
                if(rivals.Count==0)return null;
                var min=Objective.Min(rivals.Select(c=>c.Sheets.Metrics).Concat(new[]{head.Metrics}));
                MeasuredLayout best=null;
                double cost=better?Cost(head,w,min)-Gain:double.MaxValue;
                foreach(var c in rivals){
                    double next=Cost(c.Sheets,w,min);
                    if(next<cost){best=c;cost=next;}
                }
                return best;
            }
            // The pages of a split plan leave gaps once they share a sheet. A
            // line of belts that lost to the pages can win against the sheet.
            MeasuredLayout LineChoice(ChainSheets pages,OptimizeWeights w){
                ChainSheets whole;
                return placements.TryGetValue(pages,out whole)?SheetChoice(whole,w):null;
            }
            // How well the pages of a split plan go together shows only once
            // they share a sheet. A plan with smaller pages can end up larger.
            // Where size comes first, the balanced plan is joined as well and
            // the two sheets are compared as they will be built. Always these
            // two, so a return to this preference brings the same drawing.
            readonly List<MeasuredLayout> joined=new List<MeasuredLayout>();
            MeasuredLayout JoinedChoice(ChainSheets pages,OptimizeWeights w,Stock stock){
                ChainSheets head;
                if(w.Area<.42 || !pages.Modular || !placements.TryGetValue(pages,out head))return null;
                MeasuredLayout other=null;
                Select(Preview(stock,OptimizeWeights.Balanced),0,0,(m,r)=>
                    other=joined.FirstOrDefault(c=>c.Sheets==r.Pick||placements[c.Sheets]==r.Pick));
                if(other==null || other.Sheets==pages)return null;
                var sheet=placements[other.Sheets];
                if(sheet.BeltCopies!=head.BeltCopies || sheet.Level.Count>head.Level.Count || sheet.Missing>head.Missing ||
                    sheet.Raw>head.Raw+1e-7 || head.Coaters>0&&sheet.Coaters==0)return null;
                var min=Objective.Min(new[]{head.Metrics,sheet.Metrics});
                return sheet.Metrics.Score(w,min)<head.Metrics.Score(w,min)-Gain?other:null;
            }
        }
    }
}
