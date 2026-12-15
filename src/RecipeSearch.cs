using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // Evaluated on an immutable copy of recipes, unlocks, inventory and
    // planet statistics. Never read current game state from this worker.
    internal sealed class RecipeSearch {
        readonly AutoPlan root;
        readonly Dictionary<int,LocalFeed> local;
        readonly HashSet<int> inside;
        readonly List<Option> options=new List<Option>();
        readonly HashSet<string> seen=new HashSet<string>();
        readonly Dictionary<int,int> order;
        readonly Dictionary<int,double> baseline=new Dictionary<int,double>();
        sealed class Option {
            internal AutoPlan Model;
            internal AutoPlan.Result Result;
            internal int Uncertain,Unknown,DefaultCost,Rare;
            internal double Gap,Work;
            internal HashSet<int> Auto=new HashSet<int>();
            internal Dictionary<int,double> Feeds;
        }
        internal RecipeSearch(AutoPlan model,Dictionary<int,LocalFeed> supplies,HashSet<int> forcedInside){
            root=model;local=supplies;inside=new HashSet<int>(forcedInside);
            order=new Dictionary<int,int>{{model.Product,1}};
        }
        bool Known(int recipe){return root.Recipes.Known==null||root.Recipes.Known(recipe);}
        bool Usable(Formula f){
            int k=root.Family(f.Type);
            return k>=0&&k<Stock.Pools.Length&&Known(f.Id)&&root.Recipes.Machines.ContainsKey(f.Type)&&
                Stock.Pools[k].Any(root.Stock.Unlocked)&&f.Out.Length<=2&&f.In.Length>0&&f.In.Length<=6;
        }
        bool Covers(int id,double need){
            LocalFeed f;return local.TryGetValue(id,out f)&&f.Covers(need);
        }
        AutoPlan Fork(Dictionary<int,int> recipes,HashSet<int> outside){
            var s=root.Stock.Fresh();
            s.RecipeIds=new Dictionary<int,int>(recipes);
            s.Fractionate=false;s.LoopRecipe=0;
            return new AutoPlan{Product=root.Product,PerMinute=root.PerMinute,Recipes=root.Recipes,
                Family=root.Family,Stock=s,Outside=new HashSet<int>(outside)};
        }
        SupplyChain Demand(AutoPlan model){
            return new SupplyChain(root.Recipes,model.Stock,root.Family,order,root.PerMinute,
                model.Outside,new PlantBalance(),false,true);
        }
        static Dictionary<int,double> Inputs(SupplyChain chain){
            return chain.Active.Where(n=>n.Import>1e-7).ToDictionary(n=>n.Id,n=>n.Import);
        }
        static string Signature(Dictionary<int,int> map){
            return string.Join(",",map.OrderBy(k=>k.Key).Select(k=>k.Key+"="+k.Value).ToArray());
        }
        void Assess(Option o){
            o.Uncertain=o.Unknown=0;o.Gap=0;
            foreach(var p in o.Feeds){
                LocalFeed f;
                double available=local.TryGetValue(p.Key,out f)?f.Available:0;
                bool verified=available+1e-7>=p.Value;
                bool manual=root.Outside.Contains(p.Key)&&p.Key!=GameIds.Hydrogen&&
                    p.Key!=GameIds.Deuterium&&p.Key!=GameIds.Photon;
                if(!verified&&!manual){
                    o.Gap+=p.Value-available;
                    // Do not assume a new rare ore or an unproduced component
                    // is available just because it shortens a blueprint.
                    if(!baseline.ContainsKey(p.Key))o.Unknown++;
                    if(p.Key>GameIds.LastRawResource&&p.Key!=GameIds.Hydrogen&&p.Key!=GameIds.Deuterium&&
                        p.Key!=GameIds.Photon)o.Uncertain++;
                }
            }
        }
        internal static double MachineWork(Planner planner,Formula f,int product,double cycles){
            var m=planner.GetMachine(f.Type,product);
            return m==null||!(m.Speed>0)?double.PositiveInfinity:cycles*f.Ticks/m.Speed;
        }
        void AddRegular(AutoPlan model,SupplyChain plan,int cost,HashSet<int> automatic){
            var feeds=Inputs(plan);
            automatic.IntersectWith(feeds.Keys);
            if(automatic.Any(id=>!Covers(id,feeds[id])))return;
            var path=plan.Steps.ToDictionary(n=>n.Id,n=>n.Recipe.Id);
            string key=Signature(path)+"/"+string.Join(",",feeds.Keys.OrderBy(i=>i).Select(i=>i.ToString()).ToArray());
            if(!seen.Add(key))return;
            // Pin the exact recipes used in the costing pass. Rebuilding the
            // diagram and saving it must agree even for dual-output recipes.
            model.Stock.RecipeIds=path;
            // A requested boundary can consume only a byproduct. It has no
            // net inlet, but must remain a boundary when replaying the plan.
            model.Outside.IntersectWith(plan.Active.Where(n=>n.Recipe==null).Select(n=>n.Id));
            var o=new Option{Model=model,DefaultCost=cost,Feeds=feeds,Auto=automatic,
                Rare=plan.Steps.Count(n=>Planner.RareInput(n.Recipe)),
                Work=plan.Steps.Sum(n=>MachineWork(plan.Data,n.Recipe,n.Id,n.Rate/(n.Gain*n.Speed*n.Recipe.Amount(n.Id))))};
            Assess(o);options.Add(o);
        }
        SupplyChain Explore(Dictionary<int,int> recipes,int cost,Func<bool> stop){
            var model=Fork(recipes,root.Outside);
            var plan=Demand(model);
            if(options.Count==0)foreach(var p in Inputs(plan))baseline[p.Key]=p.Value;
            AddRegular(model,plan,cost,new HashSet<int>());
            var original=plan;
            if(local.Count==0)return original;
            // A downstream cut changes the quantities of shared ingredients.
            // Recompute before accepting each new cut. Never treat the stock
            // in a warehouse, or a nominal machine speed, as a sustained rate.
            var outside=new HashSet<int>(root.Outside);
            var picked=new HashSet<int>();
            for(int round=0;round<24;round++){
                if(stop())throw new OperationCanceledException();
                var hit=plan.Steps.FirstOrDefault(n=>!n.IsFinal&&!inside.Contains(n.Id)&&
                    !outside.Contains(n.Id)&&Covers(n.Id,n.Input));
                if(hit==null)break;
                outside.Add(hit.Id);picked.Add(hit.Id);
                var cut=Fork(recipes,outside);
                var next=Demand(cut);
                var need=Inputs(next);
                if(picked.Any(id=>need.ContainsKey(id)&&!Covers(id,need[id])))break;
                plan=next;
                AddRegular(cut,plan,cost,new HashSet<int>(picked));
            }
            return original;
        }
        void Special(){
            var p=root.Product;
            if(!root.Stock.Unlocked(p)||root.Stock.RecipeIds.ContainsKey(p)||root.Recipes.Choices.ContainsKey(p))return;
            if(root.Stock.LoopRecipe==0&&p==GameIds.Deuterium&&root.Stock.Unlocked(GameIds.Fractionator)&&Known(115)&&
                !inside.Contains(GameIds.Hydrogen)){
                var f=Fork(root.Stock.RecipeIds,new HashSet<int>());
                f.Stock.Fractionate=true;f.Stock.RecipeIds.Remove(p);
                var o=new Option{Model=f,Feeds=new Dictionary<int,double>{{GameIds.Hydrogen,root.PerMinute}},DefaultCost=1};
                Assess(o);options.Add(o);
            }
            if(root.Stock.Fractionate||!root.Stock.Unlocked(GameIds.Splitter))return;
            foreach(var formula in root.Recipes.LoopRecipesFor(p)){
                if(root.Stock.LoopRecipe>0&&root.Stock.LoopRecipe!=formula.Id)continue;
                if(!Usable(formula)||root.Stock.Spray==1&&!formula.Productive)continue;
                Plan net;
                try{net=Planner.Balance(formula,p,root.PerMinute,root.Stock.Gain(formula)-1);}
                catch(InvalidOperationException){continue;}
                if(net.Supply.Keys.Any(inside.Contains))continue;
                var loop=Fork(root.Stock.RecipeIds,new HashSet<int>());
                loop.Stock.LoopRecipe=formula.Id;loop.Stock.RecipeIds.Remove(p);
                var o=new Option{Model=loop,Feeds=net.Supply,DefaultCost=1,Work=MachineWork(root.Recipes,formula,p,net.Cycles/root.Stock.Speed(formula))};
                Assess(o);options.Add(o);
            }
        }
        void Generate(Func<bool> stop){
            var initial=new Dictionary<int,int>(root.Stock.RecipeIds);
            var product=root.Product;
            if(root.Stock.Fractionate||root.Stock.LoopRecipe>0){Special();return;}
            int pin;initial.TryGetValue(product,out pin);
            var top=root.Recipes.Ranked(product,pin);
            var pending=new Queue<Dictionary<int,int>>();
            var paths=new HashSet<string>();
            // Prefer a primary recipe over making the product as a by-product
            // unless the alternate route has a supply or construction advantage.
            foreach(var f in top.Where(Usable)){
                var path=new Dictionary<int,int>(initial);path[product]=f.Id;
                if(paths.Add(Signature(path)))pending.Enqueue(path);
            }
            if(pending.Count==0)pending.Enqueue(initial);
            for(int i=0;i<24&&pending.Count>0;i++){
                if(stop())throw new OperationCanceledException();
                var path=pending.Dequeue();
                SupplyChain plan;
                try{plan=Explore(path,i==0?0:path.Count,stop);}
                catch(InvalidOperationException){continue;}
                foreach(var n in plan.Steps){
                    if(n.IsFinal||path.ContainsKey(n.Id)||paths.Count>=40)continue;
                    var variants=root.Recipes.Ranked(n.Id);
                    foreach(var f in variants.Where(x=>x.Id!=n.Recipe.Id&&Usable(x))){
                        var branch=new Dictionary<int,int>(path);branch[n.Id]=f.Id;
                        if(paths.Add(Signature(branch)))pending.Enqueue(branch);
                    }
                }
            }
            Special();
        }
        IOrderedEnumerable<Option> Sort(IEnumerable<Option> all){
            if(root.Recipes.Preference==RoutePreference.Rare)
                return all.OrderByDescending(x=>x.Rare).ThenBy(x=>x.Uncertain).ThenBy(x=>x.Unknown).ThenBy(x=>x.Gap).ThenBy(x=>x.DefaultCost);
            if(root.Recipes.Preference==RoutePreference.Economy)
                return all.OrderBy(x=>x.Uncertain).ThenBy(x=>x.Work).ThenBy(x=>x.Gap).ThenBy(x=>x.DefaultCost);
            return all.OrderBy(x=>x.Uncertain).ThenBy(x=>x.Unknown)
                .ThenBy(x=>Math.Round(x.Gap,5)).ThenBy(x=>x.Work).ThenBy(x=>x.DefaultCost);
        }
        static bool Buildable(ChainSheets q,Stock stock){
            return q.Layouts.Pages.All(bp=>ChainSheets.FitsPage(bp,stock));
        }
        // A single blueprint earns priority only if it is safe to paste
        // and reaches the target. A multi-page set is judged page by page.
        internal static List<ChainSheets> Shortlist(IEnumerable<ChainSheets> picks,Stock stock){
            var all=picks.ToList();
            var valid=all.Where(q=>Buildable(q,stock)).ToList();
            if(valid.Count>0)all=valid;
            else if(stock.Limit>0&&all.Any(q=>q.LargestPage<=stock.Limit))
                all.RemoveAll(q=>q.LargestPage>stock.Limit);
            double rate=all.Max(q=>Math.Min(1,q.Trial.Fulfilment));
            all.RemoveAll(q=>q.Trial.Fulfilment+1e-6<rate);
            if(valid.Any(q=>q.Single&&q.Trial.Fulfilment>=.999999))all.RemoveAll(q=>q.Modular);
            return all;
        }
        internal void Run(Func<bool> stop,Action<AutoPlan,AutoPlan.Result> publish){
            try{
                Generate(stop);
                if(stop())return;
                if(options.Count==0){
                    root.Run(stop,result=>publish(root,result));return;
                }
                var original=options[0];
                var eligible=new List<Option>();
                var ordered=Sort(options).ToList();
                // The default source remains a fallback when stock-aware
                // shortcuts fail their full belt, power or site checks.
                var candidates=ordered.Take(5).Concat(new[]{original}).Distinct().ToList();
                string problem="";int tested=0,forecasts=0;
                foreach(var o in candidates){
                    if(stop())return;
                    if(root.Recipes.Preference==RoutePreference.Standard&&o.Unknown>0&&eligible.Any(x=>x.Unknown==0&&x.Result.Pick.Trial.Fulfilment>=.999999&&
                        Buildable(x.Result.Pick,root.Stock)))continue;
                    o.Model.Run(stop,r=>{
                        if(r.Complete)o.Result=r;
                    });
                    if(stop())return;
                    if(o.Result==null||o.Result.Pick==null||!string.IsNullOrEmpty(o.Result.Problem)){
                        if(o.Result!=null&&problem=="")problem=o.Result.Problem;
                        continue;
                    }
                    var pick=o.Result.Pick;
                    tested+=o.Result.Tested;forecasts+=o.Result.Forecasts;
                    var actual=pick.NetInlets;
                    if(o.Auto.Any(id=>!actual.ContainsKey(id)||!Covers(id,actual[id])))continue;
                    o.Feeds=actual.Where(p=>p.Key!=pick.Drug).ToDictionary(p=>p.Key,p=>p.Value);
                    Assess(o);
                    eligible.Add(o);
                }
                if(stop())return;
                if(eligible.Count==0){
                    publish(root,new AutoPlan.Result{Complete=true,Problem=problem!=""?problem:"现有供料无法满足目标，请核对原料来源。"});
                    return;
                }
                int limit=root.Stock.Limit;
                var preferred=Shortlist(eligible.Select(o=>o.Result.Pick),root.Stock);
                eligible.RemoveAll(o=>!preferred.Contains(o.Result.Pick));
                var lead=Sort(eligible).First();
                var stable=eligible.Where(o=>o.Unknown==lead.Unknown&&o.Uncertain==lead.Uncertain&&o.Gap<=lead.Gap+1e-6);
                if(root.Recipes.Preference==RoutePreference.Rare)stable=stable.Where(x=>x.Rare==lead.Rare);
                ChainSheets best;
                if(root.Recipes.Preference==RoutePreference.Economy){
                    var picks=eligible.Where(o=>o.Uncertain==lead.Uncertain).Select(o=>o.Result.Pick).ToList();
                    double area=Math.Max(1,picks.Min(x=>x.Area)),power=Math.Max(.001,picks.Min(x=>x.Power));
                    best=picks.OrderBy(x=>x.Missing).ThenBy(x=>x.Constraints.Count)
                        .ThenBy(x=>x.Area/area+x.Power/power).ThenBy(x=>x.Parts).First();
                }else best=AutoPlan.Recommend(stable.Select(x=>x.Result.Pick),limit);
                var chosen=eligible.First(x=>x.Result.Pick==best);
                chosen.Result.Tested=tested;chosen.Result.Forecasts=forecasts;
                chosen.Result.AutomaticFeeds=chosen.Auto;
                if(!stop())publish(chosen.Model,chosen.Result);
            }catch(OperationCanceledException){}
            catch(Exception ex){
                if(!stop())publish(root,new AutoPlan.Result{Complete=true,Problem=root.DescribeFailure(ex)});
            }
        }

        // Reflect the actual recipe, equipment and net incoming streams.
        // Default planner choices can differ from a freshly selected layout.
        internal static Plan Route(AutoPlan model,AutoPlan.Result selected){
            var plan=new Plan{FromLayout=true};
            var pick=selected.Pick;
            foreach(var n in model.Chain.Steps){
                var units=pick.Units[n.Id];
                var machine=model.Recipes.Machines[n.Recipe.Type].First(m=>m.Id==units[0].FixedMachine);
                plan.Steps[n.Id]=new Line{Product=n.Id,Formula=n.Recipe,Rate=n.Rate,Boost=n.Gain,
                    Factor=n.Draw,Equivalent=units.Count,Machine=machine,
                    InstalledMW=units.Sum(u=>model.Recipes.Machines[n.Recipe.Type].First(m=>m.Id==u.FixedMachine).MW*n.Draw)};
                plan.Order.Add(n.Id);
            }
            foreach(var p in pick.NetInlets)plan.Supply[p.Key]=p.Value;
            foreach(var p in pick.Surplus)plan.Extra[p.Key]=p.Value;
            return plan;
        }
    }
}
