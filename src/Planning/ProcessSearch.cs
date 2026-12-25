using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    internal sealed partial class RecipeSearch {
        // Each search has its own prices and state. In particular, a recipe or
        // a machine selected for one rate must never become a pin at the next.
        readonly Dictionary<int,double> unitCost=new Dictionary<int,double>();
        double Unit(int id){
            double result;
            if(!unitCost.TryGetValue(id,out result))
                unitCost[id]=result=RawValuation.Total(root.Recipes,new Dictionary<int,double>{{id,1}});
            return result;
        }
        bool AutomaticCoating {get{
            var s=root.Stock;
            return s.AutoSpray&&s.Single&&s.Spray!=2&&s.Bonus>0&&s.Doses>0&&
                s.Unlocked(GameIds.SprayCoater)&&s.Unlocked(GameIds.Proliferator(s.Grade));
        }}

        // Compute a marginal saving per dose, using this branch's actual
        // ingredients. Exclude cheap operations whose extra yield costs more
        // in bottles than it saves. Re-expand the complete bill of materials
        // for every mask, since a downstream change can round off an upstream
        // machine, turn an import into an export, or remove a local feed.
        IEnumerable<Option> Coatings(Option o){
            var s=o.Model.Stock;
            double price=Unit(GameIds.Proliferator(s.Grade))/s.NetDoses;
            var costs=new Dictionary<int,double>();
            var savings=new Dictionary<int,double>();
            for(int i=o.Demand.Order.Count-1;i>=0;i--){
                var n=o.Demand.Order[i];var f=n.Recipe;
                if(f==null){costs[n.Id]=Unit(n.Id);continue;}
                double raw=0;int units=0;
                for(int j=0;j<f.In.Length;j++){
                    raw+=costs[f.In[j]]*f.Qty[j];units+=f.Qty[j];
                }
                costs[n.Id]=raw/f.Amount(n.Id);
                if(f.Productive&&units>0)savings[f.Id]=raw*s.Bonus/units-price;
            }
            if(savings.Count==0)yield break;
            var positive=savings.Where(k=>k.Value>0).OrderByDescending(k=>k.Value).ToArray();
            int previous=0;
            foreach(int count in new[]{(positive.Length+1)/2,positive.Length,savings.Count}){
                if(count==previous)continue;
                previous=count;
                var stock=s.Fresh();stock.Spray=1;
                stock.SprayRecipes=count==savings.Count?null:new HashSet<int>(positive.Take(count).Select(k=>k.Key));
                var v=o.Copy(stock);
                v.Demand=Demand(v.Model);
                v.Feeds=Inputs(v.Demand);
                // A previously balanced coproduct may need an inlet after
                // spraying. Recheck all automatic boundaries, even those
                // which had no net import in the original graph.
                v.Auto=new HashSet<int>(v.Model.Outside.Except(root.Outside));
                v.Auto.IntersectWith(v.Feeds.Keys);
                if(v.Auto.Any(id=>!Covers(id,v.Feeds[id])))continue;
                Assess(v);
                yield return v;
            }
        }

        struct Plant {
            internal int Id,Count;
            internal double Area,Parts,MW;
            internal double Cost(OptimizeWeights w,Objective lower){
                return Area*w.Area/lower.Area+Parts*w.Parts/lower.Parts+MW*w.Power/Math.Max(1e-9,lower.Power);
            }
        }

        // A price-per-dose prefix can coat an expensive intermediate even
        // when a different mask removes an entire bank of sprayer sockets.
        // Test one deletion at a time, re-expanding net coproducts and the
        // integer machine bill. Keep the chosen recipes and equipment pins.
        // Only the construction view sees this extra direction.
        static Option ConstructionNeighbor(Option seed,Func<bool> stop,ref int forecasts){
            var original=seed.Model;
            var stock=original.Stock;
            var setup=seed.Result.Equipment;
            if(seed.Auto.Count!=0 || !stock.AutoSpray || stock.Spray!=1 || setup==null ||
                setup.Dock!=0 || setup.Outlet!=0 || setup.KeepLanes || setup.KeepOrder ||
                setup.RowPolicy!=0 || setup.RowSpan!=0 || setup.PreferHistory || stock.Feed!=0)return null;
            var coated=original.Chain.Steps.Where(n=>stock.Applies(n.Recipe)).ToArray();
            if(coated.Length<2 || seed.Result.Pick.Parts>1800)return null;
            var masks=new List<Option>();
            var basket=new Dictionary<int,int>{{original.Product,1}};
            foreach(var n in coated.OrderByDescending(x=>x.Recipe.In.Length).ThenBy(x=>x.Level).Take(8)){
                if(stop())throw new OperationCanceledException();
                var s=stock.Fresh();
                s.SprayRecipes=new HashSet<int>(coated.Where(x=>x!=n).Select(x=>x.Recipe.Id));
                var trial=seed.Copy(s);
                try{
                    var plan=new SupplyChain(original.Recipes,s,original.Family,basket,original.PerMinute,
                        trial.Model.Outside,new PlantBalance(),false);
                    trial.Demand=trial.Model.Chain=plan;
                    trial.Feeds=Inputs(plan);
                    if(trial.Feeds.Keys.Except(seed.Feeds.Keys).Any())continue;
                    int machines=plan.Steps.Sum(x=>x.Machines.Count);
                    int sockets=plan.Steps.Where(x=>s.Applies(x.Recipe)).Sum(x=>x.Recipe.In.Length);
                    trial.Estimate=new Objective(0,machines+sockets,plan.Power,RawValuation.Total(original.Recipes,trial.Feeds));
                    masks.Add(trial);
                }catch(InvalidOperationException){}
            }
            var next=masks.OrderBy(o=>o.Estimate.Parts).ThenBy(o=>o.Estimate.Raw)
                .ThenBy(o=>o.Estimate.Power).FirstOrDefault();
            if(next==null)return null;
            var model=next.Model;
            var equipment=setup.Fresh();
            equipment.Spray=model.Stock.Spray;
            equipment.SprayRecipes=model.Stock.SprayRecipes;
            // Leave at most two physical probes after the machine bill
            // comparison. Never promote a proxy without finite supply.
            for(int mode=1;mode<=2;mode++){
                if(stop())throw new OperationCanceledException();
                try{
                    var s=equipment.Fresh();
                    s.Shelves=mode;s.TightShelves=true;s.NarrowCoating=true;
                    var q=ChainSheets.AssembleOne(model.Chain,s,false,true,null,true,null,mode+1);
                    if(q.Missing>seed.Result.Pick.Missing || q.Constraints.Count>seed.Result.Pick.Constraints.Count ||
                       !Buildable(q,stock) || !q.VerifyProcess(model,equipment,stop,ref forecasts))continue;
                    q.Raw=RawValuation.Total(model.Recipes,q.NetInlets);
                    next.Result=new AutoPlan.Result{Pick=q,Equipment=equipment,Complete=true,Tested=mode,
                        NoSprayRaw=seed.Result.NoSprayRaw};
                    return next;
                }catch(InvalidOperationException){}catch(System.IO.InvalidDataException){}
            }
            return null;
        }
        static readonly int[] pitches={4,4,6,8,10,8};
        // Pre-layout area and parts are estimates. Count integral machines,
        // sorter arms, input and output lanes, row ends, and coater positions.
        // The final ranking reads only measured pages, bill and net inlets.
        // During the estimate the demand nodes are shared by several options.
        // Do not record a trial machine's lane order on the shared recipe.
        internal static int EstimateUnits(Need n,Stock s,Machine m){
            var f=n.Recipe;
            double mechanical=n.Gain*n.Speed*m.Speed*3600*f.Amount(n.Id)/f.Ticks;
            var row=new Need{Id=n.Id,Kind=n.Kind,Rate=n.Rate,Gain=n.Gain,Recipe=f};
            double rate=Math.Min(mechanical,ArmTransport.RowLimit(s,row,mechanical));
            return Math.Max(Math.Max(1,n.MinCount),(int)Math.Ceiling((n.Rate-1e-7)/rate));
        }
        static Plant[] Choices(Need n,SupplyChain chain,Stock s,bool reference){
            var f=n.Recipe;
            int pinned;
            var pool=Stock.Pools[n.Kind];
            if(s.Tier>0)pinned=pool[Math.Min(s.Tier,pool.Length)-1];
            else if(!s.MachineIds.TryGetValue(n.Id,out pinned)||!pool.Contains(pinned))pinned=0;
            var choices=new List<Plant>(pool.Length);
            double work=n.Rate*f.Ticks/(3600.0*n.Gain*n.Speed*f.Amount(n.Id));
            int pitch=pitches[n.Kind],lanes=f.In.Length+f.Out.Length;
            int width=s.RowSpan>=12?s.RowSpan:60;
            int depth=n.Kind<2?4+lanes:n.Kind==2?6+lanes:7+lanes;
            foreach(var m in chain.Data.Machines[f.Type]){
                if(m.Speed<=0||pinned!=0&&m.Id!=pinned||!pool.Contains(m.Id)||!s.Unlocked(m.Id))continue;
                int count=reference ? Math.Max(1,(int)Math.Ceiling(work/m.Speed-1e-9)) : EstimateUnits(n,s,m);
                int floor=n.Kind==2?ArmTransport.LabHeight(s,n,m):1;
                int bases=(count+floor-1)/floor,run=Math.Max(1,width/pitch),rows=(bases+run-1)/run;
                int sprayed=s.Applies(f)?rows:0;
                int sockets=sprayed*f.In.Length;
                // The historical sample is a reproducible cost ceiling. Only
                // that control uses the physical socket footprint. Rank new
                // processes by the fitted excess over the Manual bill instead
                // (test/tools/SprayFit.py, 34 pairs, zero independent machine term).
                double extraArea=reference?4*sockets:23.602*sockets+52.571*sprayed;
                double extraParts=reference?3*sockets:9.396*sockets+20.319*sprayed;
                choices.Add(new Plant{Id=m.Id,MW=m.MW*n.Draw*count,
                    Area=(pitch*bases+rows*6)*depth+extraArea,
                    Parts=count+bases*lanes+(pitch*(bases-rows)+rows*7)*lanes+extraParts,
                    Count=count});
            }
            return choices.ToArray();
        }

        static readonly OptimizeWeights leastPower=new OptimizeWeights(0,0,1,0);
        static readonly OptimizeWeights leastSpace=new OptimizeWeights(1,1,0,0);

        // Re-open only the coating decision. Preserve the exact recipe path,
        // outside boundaries and player pins. Automatic equipment may change
        // as different yields round the required machine counts differently.
        List<Option> SprayPlans(Option seed){
            var s=root.Stock.Fresh();
            s.Weights=OptimizeWeights.Balanced;
            s.RecipeIds=new Dictionary<int,int>(seed.Model.Stock.RecipeIds);
            s.Spray=0;s.SprayRecipes=null;
            var bare=seed.Copy(s);
            bare.Demand=Demand(bare.Model);
            bare.Feeds=Inputs(bare.Demand);
            var plans=new List<Option>();
            Equipment(bare,plans);
            foreach(var painted in Coatings(bare))Equipment(painted,plans);
            return plans;
        }

        Option MeasureProcess(Option option,Func<bool> stop,ref int tested,ref int forecasts,ChainSheets.ModuleSamples samples){
            var m=option.Model;
            option.Result=null;
            try{
                m.Run(stop,r=>{if(r.Complete)option.Result=r;});
            }finally{m.Probes=null;}
            if(stop())throw new OperationCanceledException();
            var result=option.Result;
            if(result==null)return null;
            tested+=result.Tested;forecasts+=result.Forecasts;
            if(!string.IsNullOrEmpty(result.Problem)||m.Chain==null||
                !AutoPlan.Verified(result.Pick)||!Buildable(result.Pick,root.Stock))return null;
            var q=result.Pick.CompactFinal(m,result.Equipment,stop,ref forecasts,samples);
            if(!AutoPlan.Verified(q)||!Buildable(q,root.Stock)||
                option.Auto.Any(id=>!q.NetInlets.ContainsKey(id)||!Covers(id,q.NetInlets[id])))return null;
            if(result.Pick.Modular && q.Single)result.Equipment=m.Stock;
            result.Pick=q;
            return option;
        }

        internal sealed partial class Front {
            const int HeavySpray=10;
            readonly Dictionary<ChainSheets,List<MeasuredLayout>> processes=
                new Dictionary<ChainSheets,List<MeasuredLayout>>();

            static string RouteKey(Option o){
                return Signature(o.Model.Stock.RecipeIds)+"/"+string.Join(",",o.Model.Outside.OrderBy(i=>i));
            }
            static string Mask(Option o){
                var s=o.Model.Stock;
                return s.Spray==0?"off":s.SprayRecipes==null?"all":string.Join(",",s.SprayRecipes.OrderBy(i=>i));
            }
            static bool Supplied(MeasuredLayout c,Func<bool> stop,ref int forecasts,ChainSheets.ModuleSamples samples){
                var q=c.Sheets;
                if(q.PackedSupply)return true;
                var m=c.Owner.Model;
                var s=c.Owner.Result.Pick.Modular && q.Single?m.Stock:c.Owner.Result.Equipment;
                var feed=m.Chain.Active.Where(n=>n.Recipe==null && n.Import>1e-8).ToDictionary(n=>n.Id,n=>n.Import);
                forecasts++;
                if(!q.Modular)return q.PassSupply(m.Chain,s,feed,stop,m.Product,m.PerMinute);
                var check=q.ForecastModuleSupply(m.Chain,s,feed,stop,21600,10800,null,samples);
                return AutoPlan.Safe(check) && PlantBalance.At(check.Rate,m.Product)>=m.PerMinute*FlowResult.Target;
            }

            // These additional probes are cold-only. Reuse real measurements
            // across directions and never inject a new point into the historic
            // geometry anchors or into the construction ranking.
            void IndexProcesses(RecipeSearch search,List<MeasuredLayout> pool,ChainSheets[] published,
                Func<bool> stop,ref int tested,ref int forecasts,ChainSheets.ModuleSamples samples){
                var heavy=pool.Where(c=>published.Contains(c.Sheets) && c.Sheets.Coaters>=HeavySpray &&
                    !c.Sheets.SpecialLine && !c.Sheets.BeltCopies && c.Owner.Model.Chain!=null).GroupBy(c=>RouteKey(c.Owner)).ToList();
                foreach(var group in heavy){
                    if(stop())throw new OperationCanceledException();
                    var seed=group.First().Owner;
                    var peers=pool.Where(c=>c.Owner.Model.Chain!=null && !c.Sheets.SpecialLine && !c.Sheets.BeltCopies &&
                        RouteKey(c.Owner)==group.Key && c.Owner.Auto.SetEquals(seed.Auto)).ToList();
                    var masks=new HashSet<string>(peers.Select(c=>Mask(c.Owner)));
                    try{
                        var plans=search.SprayPlans(seed);
                        if(plans.Count>0){
                            var min=Objective.Min(plans.Select(o=>o.Estimate));
                            var ranked=plans.OrderBy(o=>o.Missing).ThenBy(o=>o.Estimate.Score(OptimizeWeights.Balanced,min)).ToList();
                            // A measured bare peer is mandatory for the comparison.
                            // Also sample the best as-yet unseen spray mask.
                            var probes=new[]{false,true}.Select(paint=>ranked.FirstOrDefault(o=>
                                (o.Model.Stock.Spray!=0)==paint && !masks.Contains(Mask(o)))).Where(o=>o!=null).ToArray();
                            var tries=new int[probes.Length];var flows=new int[probes.Length];
                            var problems=new InvalidOperationException[probes.Length];
                            search.CandidateCount+=probes.Length;
                            foreach(var probe in probes)probe.Model.Probes=search.Bank(probe.Model);
                            var found=Workers.Map(probes.Length,i=>{
                                try{return search.MeasureProcess(probes[i],stop,ref tries[i],ref flows[i],samples);}
                                catch(OperationCanceledException){throw;}
                                catch(InvalidOperationException ex){problems[i]=ex;return null;}
                            });
                            for(int i=0;i<probes.Length;i++){
                                tested+=tries[i];forecasts+=flows[i];
                                if(problems[i]!=null)throw problems[i];
                                var option=found[i];
                                if(option==null || !option.Auto.SetEquals(seed.Auto) ||
                                    !CanPublish(option.Model,option.Result.Pick,search.root.Stock))continue;
                                var item=new MeasuredLayout(option,option.Result.Pick);
                                if(!pool.Any(c=>c.Sheets==item.Sheets)){peers.Add(item);pool.Add(item);}
                            }
                        }
                    }catch(InvalidOperationException){
                        // A change in yield can invalidate a coproduct boundary.
                        // The original measured process remains available.
                    }
                    var safe=new List<MeasuredLayout>();
                    foreach(var c in peers){
                        if(stop())throw new OperationCanceledException();
                        // With non-negative weights a later point cannot beat a
                        // verified earlier point that is no dearer on any axis.
                        // Keep separate masks and eligibility for each leader.
                        if(!group.Any(a=>Mask(a.Owner)!=Mask(c.Owner) && EligibleProcess(a.Sheets,c.Sheets) &&
                            !safe.Any(p=>Mask(p.Owner)==Mask(c.Owner) && EligibleProcess(a.Sheets,p.Sheets) &&
                                p.Sheets.Area<=c.Sheets.Area && p.Sheets.Parts<=c.Sheets.Parts &&
                                p.Sheets.Power<=c.Sheets.Power && p.Sheets.Raw<=c.Sheets.Raw &&
                                (c.Sheets.Coaters==0 || p.Sheets.Coaters>0))))continue;
                        if(Supplied(c,stop,ref forecasts,samples))safe.Add(c);
                    }
                    foreach(var a in group){
                        var choices=safe.Where(c=>Mask(a.Owner)!=Mask(c.Owner) && EligibleProcess(a.Sheets,c.Sheets)).ToList();
                        if(choices.Count>0)processes.Add(a.Sheets,choices);
                    }
                }
                for(int i=0;i<published.Length;i++){
                    if(published[i]==null)continue;
                    var next=ProcessChoice(published[i],OptimizeWeights.Presets[i]);
                    if(next!=null)published[i]=next.Sheets;
                }
            }
            static bool EligibleProcess(ChainSheets pick,ChainSheets q){
                return q.Missing<=pick.Missing && q.Constraints.Count<=pick.Constraints.Count &&
                    (pick.Layouts.Pages.Count>1 || q.Layouts.Pages.Count==1) &&
                    (q.Area<pick.Area || q.Parts<pick.Parts || q.Power<pick.Power || q.Raw<pick.Raw);
            }
            MeasuredLayout ProcessChoice(ChainSheets pick,OptimizeWeights w){
                List<MeasuredLayout> choices;
                if(!processes.TryGetValue(pick,out choices))return null;
                var b=OptimizeWeights.Balanced;
                bool balanced=w.Area==b.Area && w.Parts==b.Parts && w.Power==b.Power && w.Raw==b.Raw;
                double score=1;
                MeasuredLayout best=null;
                foreach(var c in choices){
                    var q=c.Sheets;
                    if((balanced || w.Raw>=.5) && q.Raw>pick.Raw)continue;
                    if(balanced && (q.Coaters==0 || q.Power>pick.Power))continue;
                    double value=q.Metrics.Score(w,pick.Metrics);
                    if(value<score-1e-10){score=value;best=c;}
                }
                return best;
            }
        }

        // Fixing the recipes, boundary and spray mask fixes the exact rates.
        // The component-wise minima normalize a weighted estimate. Reserve
        // the actual units across stages; different products can compete for
        // the same assemblers or labs. This is a heuristic, not an optimum.
        // Three directions sample the non-dominated equipment combinations
        // without enumerating every combination of tiers in a long chain.
        void Equipment(Option o,List<Option> dest,bool reference=false){
            var s=o.Model.Stock;
            double raw=0;
            foreach(var feed in o.Feeds)raw+=Unit(feed.Key)*feed.Value;
            if(o.Demand==null){
                // Closed loops use specialized rate, priming and ring solvers.
                // Reserve their physical evaluation independently of this proxy.
                o.Estimate=new Objective(1,1,1,raw);dest.Add(o);return;
            }
            var stages=o.Demand.Steps.ToArray();
            var choices=new Plant[stages.Length][];
            double area=0,parts=0,mw=0,doses=0;
            for(int i=0;i<stages.Length;i++){
                var n=stages[i];var f=n.Recipe;
                if(s.Applies(f))doses+=n.Rate*f.Qty.Sum()/(n.Gain*f.Amount(n.Id));
                var machines=choices[i]=Choices(n,o.Demand,s,reference);
                if(machines.Length==0)return;
                area+=machines.Min(m=>m.Area);parts+=machines.Min(m=>m.Parts);mw+=machines.Min(m=>m.MW);
            }
            if(doses>0)raw+=Unit(GameIds.Proliferator(s.Grade))*doses/s.NetDoses;
            var lower=new Objective(area,parts,mw,raw);
            var visited=new List<int[]>();
            foreach(var w in new[]{s.Weights,leastPower,leastSpace}){
                area=parts=mw=0;
                int missing=0;
                var ids=new int[stages.Length];
                var used=new Dictionary<int,int>();
                // A pinned choice must have its stock before flexible stages.
                // Keep the original order for the reference candidate.
                IEnumerable<int> order=Enumerable.Range(0,stages.Length);
                if(s.InGame && !reference)order=order.OrderBy(i=>choices[i].Length);
                foreach(int i in order){
                    Plant best=choices[i][0];
                    int shortage=int.MaxValue;
                    foreach(var m in choices[i]){
                        int reserved;
                        used.TryGetValue(m.Id,out reserved);
                        int gap=s.InGame?Math.Max(0,m.Count-Math.Max(0,s.Bag(m.Id)-reserved)):0;
                        if(gap>shortage)continue;
                        double delta=m.Cost(w,lower)-best.Cost(w,lower);
                        if(gap<shortage||delta<0||delta==0&&
                            (m.MW<best.MW||m.MW==best.MW&&m.Area<best.Area)){
                            best=m;shortage=gap;
                        }
                    }
                    int before;
                    used.TryGetValue(best.Id,out before);
                    if(!reference)used[best.Id]=before+best.Count;
                    ids[i]=best.Id;area+=best.Area;parts+=best.Parts;mw+=best.MW;missing+=shortage;
                }
                if(visited.Any(t=>t.SequenceEqual(ids)))continue;
                visited.Add(ids);
                var stock=s.Fresh();
                stock.MachineIds=new Dictionary<int,int>(s.MachineIds);
                if(s.Tier==0)for(int i=0;i<ids.Length;i++)stock.MachineIds[stages[i].Id]=ids[i];
                var v=o.Copy(stock);
                v.Estimate=new Objective(area,parts,mw,raw);v.Missing=missing;
                dest.Add(v);
            }
        }

        // A preset has an independently measured incumbent. Expanding the
        // front must not regress any of its four dimensions.
        static bool NoWorse(Objective a,Objective b){
            return a.Area<=b.Area&&a.Parts<=b.Parts&&a.Power<=b.Power&&a.Raw<=b.Raw;
        }
        static bool Dominates(Objective a,Objective b){
            return NoWorse(a,b)&&
                (a.Area<b.Area||a.Parts<b.Parts||a.Power<b.Power||a.Raw<b.Raw);
        }
        // Eligibility is evaluated before any soft score. The standard
        // profile must not silently assume a new, unverified rare deposit.
        // When all inputs can be covered locally, preserve that guarantee.
        List<Option> Available(List<Option> options){
            var group=options;
            if(root.Recipes.Preference==RoutePreference.Rare){
                int most=group.Max(x=>x.Rare);
                group=group.Where(x=>x.Rare==most).ToList();
            }
            int uncertain=group.Min(x=>x.Uncertain);
            group=group.Where(x=>x.Uncertain==uncertain).ToList();
            if(root.Recipes.Preference==RoutePreference.Standard){
                int unknown=group.Min(x=>x.Unknown);
                group=group.Where(x=>x.Unknown==unknown).ToList();
            }
            if(group.Any(x=>x.Gap<1e-7))group=group.Where(x=>x.Gap<1e-7).ToList();
            return group;
        }
        // Page count and real inlet demand are only known after simulation.
        // Keep this out of the estimate-only equipment search.
        List<Option> MeasuredChoices(List<Option> options){
            var group=Available(options);
            var s=root.Stock;
            if(group.Count<2||!ChainSheets.MayRepeat(s)||s.BeltTier>1||
                !s.Unlocked(GameIds.BeltI)||s.Unlocked(GameIds.BeltII)||s.Unlocked(GameIds.BeltIII))return group;
            var copies=group.Select(o=>o.Result.Pick).Where(q=>q.BeltCopies).ToList();
            if(copies.Count==0)return group;
            // Saving a page must never require more missing parts or assume
            // that a new or larger external feed can be supplied.
            var singles=group.Where(o=>{
                var q=o.Result.Pick;
                return q.Single&&AutoPlan.Verified(q)&&Buildable(q,s)&&
                    PlantBalance.At(q.Trial.Rate,root.Product)>=root.PerMinute*FlowResult.Target&&
                    copies.All(other=>q.Missing<=other.Missing&&q.Constraints.Count<=other.Constraints.Count&&
                        q.NetInlets.All(feed=>feed.Value<=PlantBalance.At(other.NetInlets,feed.Key)+1e-7||
                            Covers(feed.Key,feed.Value)));
            }).ToList();
            return singles.Count>0?singles:group;
        }
        List<Option> Frontier(Func<bool> stop){
            var all=new List<Option>();
            var feasible=Available(options);
            foreach(var o in feasible){
                if(stop())throw new OperationCanceledException();
                Equipment(o,all);
                if(AutomaticCoating&&o.Demand!=null)
                    foreach(var painted in Coatings(o))Equipment(painted,all,true);
            }
            if(all.Count==0)return new List<Option>{options.First()};
            var regular=all.Where(x=>x.Demand!=null).ToList();
            var chosen=new List<Option>();
            if(regular.Count>0){
                int missing=regular.Min(x=>x.Missing);
                var affordable=regular.Where(x=>x.Missing==missing).ToList();
                var min=Objective.Min(affordable.Select(x=>x.Estimate));
                foreach(var o in regular)o.Score=o.Estimate.Score(root.Stock.Weights,min);
                var ranked=regular.OrderBy(x=>x.Missing).ThenBy(x=>x.Score)
                    .ThenBy(x=>x.Gap).ThenBy(x=>x.DefaultCost).ToList();
                // Only compare with earlier points. A later point cannot
                // dominate an earlier one with strictly lower weighted cost.
                var front=new List<Option>();
                foreach(var x in ranked)
                    if(x.Missing==missing&&!front.Any(y=>Dominates(y.Estimate,x.Estimate)))front.Add(x);
                chosen.Add(front[0]);
                chosen.Add(front.OrderBy(x=>x.Estimate.Raw).First());
                chosen.Add(front.OrderBy(x=>x.Estimate.Power).First());
                chosen.Add(front.OrderBy(x=>x.Estimate.Score(leastSpace,min)).First());
                chosen=chosen.Distinct().Concat(front).Distinct().Take(4).ToList();
            }
            chosen.AddRange(all.Where(x=>x.Demand==null));
            // In a live save the unpinned plan can mix machine tiers using
            // inventory left by earlier rows. Keep it as a shortage fallback.
            if(root.Stock.InGame&&!chosen.Contains(options[0]))chosen.Add(options[0]);
            return chosen.Take(5).ToList();
        }
    }
}
