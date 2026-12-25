using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace FactoryCompass {
    // A value snapshot for the comparison panel. No references to a mutable
    // page, trial, facility profile, option, or inventory survive here.
    internal sealed class ConstructionCost {
        internal readonly int Area, Parts, Pages, Largest, Height, Missing, Constraints;
        internal readonly int Inputs, Towers, Slots, Ports, Belts, Raised, Bends, Couriers, Warnings;
        internal readonly long Drones, Ships;
        internal readonly double Power, TotalMW, Raw, Feed, Warpers, Readability, Rate;
        internal readonly bool NoDrone, NoWarp;
        readonly FacilityReport facilities;
        internal int Crew { get { return facilities.Staffed().Sum(t=>t.Crew); } }
        internal readonly int Preset;
        internal bool Unavailable { get { return NoDrone || NoWarp; } }

        internal ConstructionCost(ChainSheets line,int product,int preset,Func<bool> stop) {
            Preset=preset;
            Rate=line.Trial.Rate[product];
            Missing=line.Missing; Constraints=line.Constraints.Count;
            Area=line.Area; Parts=line.Parts; Pages=line.Layouts.Pages.Count;
            Largest=line.LargestPage; Height=line.Layouts.Pages.Max(p=>p.dragBoxSize_y);
            Power=line.Power; TotalMW=line.TotalMW; Raw=line.Raw;
            foreach(var flow in line.NetInlets.Values)
                if(flow>0){Inputs++;Feed+=flow;}
            Couriers=line.Couriers;
            Towers=line.Facilities.Towers.Count; Warnings=line.Facilities.Warnings; facilities=line.Facilities;
            foreach(var tower in line.Facilities.Towers){
                Drones+=tower.Drones; Ships+=tower.Ships10; Warpers+=tower.WarperRate;
                NoDrone|=tower.NoDrone; NoWarp|=tower.NoWarp;
            }
            Readability=line.Readability;
            foreach(var page in line.Layouts.Pages){
                if(stop())throw new OperationCanceledException();
                // A labelled tap inside a through belt is not an external port.
                // Native belts link forward only. Check reverse incidence too.
                var incoming=new bool[page.buildings.Length];
                foreach(var b in page.buildings){
                    if(Layout.Tower(b.itemId)){
                        int count=b.itemId==GameIds.ILS?5:4;
                        for(int i=0;i<count;i++)if(b.parameters[i*6]>0)Slots++;
                    }
                    if(!Stock.Belts.Contains(b.itemId))continue;
                    Belts++;
                    if(b.localOffset_z>.1)Raised++;
                    var next=b.outputObj;
                    if(next==null||!Stock.Belts.Contains(next.itemId))continue;
                    incoming[next.index]=true;
                    if(next.outputObj!=null && b.yaw!=next.yaw)Bends++;
                }
                foreach(var b in page.buildings){
                    if(b.parameters==null||b.parameters.Length<1||b.parameters[0]<=0||
                        !Stock.Belts.Contains(b.itemId))continue;
                    if(b.outputObj==null || b.inputObj==null && !incoming[b.index])Ports++;
                }
            }
        }

        // Keep the dimensions separate for dominance. A reduction in pages
        // must not erase an alternative with fewer inlets or straighter belts.
        internal bool NoWorse(ConstructionCost b){
            return Area<=b.Area && Parts<=b.Parts && Power<=b.Power && Raw<=b.Raw && TotalMW<=b.TotalMW &&
                Missing<=b.Missing && Constraints<=b.Constraints && Height<=b.Height && Largest<=b.Largest &&
                Pages<=b.Pages && Ports<=b.Ports && Slots<=b.Slots && Towers<=b.Towers &&
                Belts<=b.Belts && Raised<=b.Raised && Bends<=b.Bends && Readability<=b.Readability &&
                Inputs<=b.Inputs && Feed<=b.Feed && Drones<=b.Drones && Ships<=b.Ships &&
                Couriers<=b.Couriers && Warpers<=b.Warpers && Warnings<=b.Warnings &&
                (!NoDrone||b.NoDrone) && (!NoWarp||b.NoWarp);
        }
        internal static List<ConstructionCost> Pareto(IEnumerable<ConstructionCost> points){
            var front=new List<ConstructionCost>();
            foreach(var x in points){
                if(front.Any(y=>y.NoWorse(x)))continue;
                front.RemoveAll(x.NoWorse);
                front.Add(x);
            }
            return front;
        }
        // Five equal construction budgets: extra pages, wiring, readability,
        // inlets, logistics. Divide by the observed maximum, so a zero minimum
        // or a high item/min rate cannot consume another category's budget.
        internal static Func<ConstructionCost,double> Scorer(List<ConstructionCost> front,OptimizeWeights w){
            var max=new Objective(front.Max(x=>x.Area),front.Max(x=>x.Parts),front.Max(x=>x.TotalMW),front.Max(x=>x.Raw));
            var pages=Scale(front,x=>x.Pages-1);
            var wiring=Scale(front,x=>x.Ports+x.Slots);
            var clarity=Scale(front,x=>x.Readability);
            var items=Scale(front,x=>x.Inputs);
            var feed=Scale(front,x=>x.Feed);
            var towers=Scale(front,x=>x.Towers);
            var fleet=Scale(front,x=>x.Drones+x.Ships+x.Couriers);
            var warpers=Scale(front,x=>x.Warpers);
            var warnings=Scale(front,x=>x.Warnings);
            return x=>new Objective(x.Area,x.Parts,x.TotalMW,x.Raw).BuildScore(w,max,
                (pages(x)+wiring(x)+clarity(x)+(items(x)+feed(x))/2+
                (towers(x)+fleet(x)+warpers(x)+warnings(x))/4)/5);
        }
        static Func<ConstructionCost,double> Scale(List<ConstructionCost> front,Func<ConstructionCost,double> read){
            double max=front.Max(read);
            return x=>max>0?read(x)/max:0;
        }
    }

    internal sealed partial class RecipeSearch {
        internal sealed partial class Front {
            readonly Dictionary<ChainSheets,ConstructionCost> costs=new Dictionary<ChainSheets,ConstructionCost>();
            ReadOnlyCollection<ConstructionCost> alternatives;
            Option constructionChoice;
            ChainSheets constructionLayout;

            // Keep the historical four-axis path independent. The larger front
            // sees preset winners plus finite-feed layouts that four-axis
            // pruning could otherwise discard. Only scan on the cold worker.
            void ComposeConstruction(Option[] measured,RecipeSearch search,Func<bool> stop,ref int tested,ref int forecasts,
                ChainSheets.ModuleSamples samples){
                var stock=search.root.Stock;
                var leaders=new ChainSheets[OptimizeWeights.Presets.Length];
                for(int i=0;i<leaders.Length;i++){
                    if(stop())throw new OperationCanceledException();
                    Select(Preview(stock,OptimizeWeights.Presets[i]),0,0,(m,r)=>leaders[i]=r.Pick);
                }
                var pool=new List<MeasuredLayout>();
                var seen=new HashSet<ChainSheets>();
                Action<Option,ChainSheets> capture=(o,q)=>{
                    if(stop())throw new OperationCanceledException();
                    if(!seen.Contains(q) && CanPublish(o.Model,q,stock)){
                        seen.Add(q);
                        pool.Add(new MeasuredLayout(o,q));
                    }
                };
                foreach(var o in measured){
                    var q=Page(o);
                    capture(o,Refined(q));
                    if(q==compactSource)capture(o,Refined(compactLayout));
                }
                int selectable=pool.Count;
                if(stock.AutoSpray && stock.SprayRecipes==null && stock.Spray!=2){
                    var source=pool.Where(c=>leaders.Contains(c.Sheets) && c.Sheets.Layouts.Pages.Count==1 && c.Sheets.Facilities.Towers.Count==0)
                        .OrderBy(c=>Array.IndexOf(leaders,c.Sheets)).Select(c=>c.Owner).FirstOrDefault(o=>o.Auto.Count==0 &&
                            o.Model.Chain!=null && o.Model.Stock.Spray==1 && o.Result.Pick.Single &&
                            o.Result.Pick.Coaters>1 && !o.Result.Pick.SpecialLine);
                    if(source!=null){
                        var extra=ConstructionNeighbor(source,stop,ref forecasts);
                        if(extra!=null)capture(extra,extra.Result.Pick);
                    }
                }
                // Freeze construction membership before admitting pre-fit and
                // pre-refinement candidates for the four-axis comparison.
                int constructionCount=pool.Count;
                foreach(var o in measured){
                    capture(o,o.Result.Pick);
                    capture(o,Page(o));
                    if(Page(o)==compactSource)capture(o,compactLayout);
                }
                IndexLayouts(pool,selectable,stop);
                // A preset button in the comparison panel must still replay
                // the graph it names, even when several leaders now coincide.
                var published=(ChainSheets[])leaders.Clone();
                for(int i=0;i<leaders.Length;i++){
                    if(leaders[i]==null)continue;
                    var better=Improvement(leaders[i],OptimizeWeights.Presets[i]);
                    if(better!=null)published[i]=better.Sheets;
                }
                if(search.AutomaticCoating && stock.SprayRecipes==null)
                    IndexProcesses(search,pool,published,stop,ref tested,ref forecasts,samples);
                FinishLeaders(pool,published,stock,stop,ref forecasts,samples);
                FinishRivals(pool,published,stock,stop,ref forecasts,samples);
                var points=new List<ConstructionCost>();
                var options=new Dictionary<ConstructionCost,Option>();
                for(int i=0;i<pool.Count;i++){
                    var o=pool[i].Owner;
                    var q=pool[i].Sheets;
                    var cost=new ConstructionCost(q,o.Model.Product,Array.IndexOf(published,q),stop);
                    costs.Add(q,cost);
                    if(q.Modular)pageOwners[q]=o;
                    // A compact sheet is easier to place than the strip it
                    // comes from. Let it stand for the easy build as well.
                    if(i<constructionCount && (leaders.Contains(q)||q.PackedSupply) || roomSavers.Contains(q)){
                        points.Add(cost);
                        options.Add(cost,o);
                    }
                }
                if(points.Count==0)return;
                var ranked=AutoPlan.Rank(points,OptimizeWeights.Build,stock.Narrow);
                constructionChoice=options[ranked[0]];
                constructionLayout=costs.First(p=>p.Value==ranked[0]).Key;
                // Preserve the original construction ranking. Reuse the
                // selected layout's tighter variant only when it also wins
                // on construction criteria (bends, access, logistics).
                ChainSheets tighter;
                if(finished.TryGetValue(constructionLayout,out tighter) && tighter.ClosedRows &&
                    tighter.Layouts.Pages.Count==constructionLayout.Layouts.Pages.Count &&
                    costs[tighter].NoWorse(ranked[0])){
                    constructionLayout=tighter;
                    ranked[0]=costs[tighter];
                    ranked=ConstructionCost.Pareto(ranked);
                }
                alternatives=ranked.AsReadOnly();
            }
        }
    }
}
