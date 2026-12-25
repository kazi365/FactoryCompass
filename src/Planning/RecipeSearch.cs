using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // Evaluated on an immutable copy of recipes, unlocks, inventory and
    // planet statistics. Never read current game state from this worker.
    internal sealed partial class RecipeSearch {
        readonly AutoPlan root;
        readonly Dictionary<int,LocalFeed> local;
        readonly HashSet<int> inside,manual;
        readonly List<Option> options=new List<Option>();
        readonly HashSet<string> seen=new HashSet<string>();
        readonly Dictionary<int,int> order;
        readonly Dictionary<int,double> baseline=new Dictionary<int,double>();
        internal double ProcessMs;
        internal int CandidateCount;
        internal sealed class Option {
            internal AutoPlan Model;
            internal AutoPlan.Result Result;
            internal SupplyChain Demand;
            internal Objective Estimate;
            internal double Score;
            internal int Missing;
            internal int Uncertain,Unknown,DefaultCost,Rare;
            internal double Gap;
            internal HashSet<int> Auto=new HashSet<int>();
            internal Dictionary<int,double> Feeds;
            internal Option With(AutoPlan.Result result){
                var o=(Option)MemberwiseClone();
                o.Result=result;
                return o;
            }
            internal Option Copy(Stock stock){
                var o=(Option)MemberwiseClone();
                o.Model=new AutoPlan{Product=Model.Product,PerMinute=Model.PerMinute,Recipes=Model.Recipes,
                    Family=Model.Family,Stock=stock,Outside=new HashSet<int>(Model.Outside)};
                return o;
            }
        }
        internal RecipeSearch(AutoPlan model,Dictionary<int,LocalFeed> supplies,HashSet<int> forcedInside,Cache pool=null){
            cache=pool;epoch=pool==null?0:pool.Generation;
            root=model;local=supplies;inside=new HashSet<int>(forcedInside);
            // Keep the consumers too. A loaded supply of the parent must not
            // turn a manually selected child recipe into an invisible import.
            foreach(int id in model.Recipes.Choices.Keys)
                if(id!=model.Product&&!model.Outside.Contains(id))inside.Add(id);
            manual=new HashSet<int>(model.Outside.Where(id=>id!=GameIds.Hydrogen&&
                id!=GameIds.Deuterium&&id!=GameIds.Photon));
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
                if(!verified&&!manual.Contains(p.Key)){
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
            // An upstream cut can remove a pinned material entirely. Keep
            // the UI preference, but do not change transport on unrelated pages.
            var pins=model.Stock.Inlets;
            if(pins!=null && !pins.Choices.Keys.Any(id=>feeds.ContainsKey(id) ||
                (model.Stock.Spray!=0||AutomaticCoating) && id==GameIds.Proliferator(model.Stock.Grade)))
                model.Stock.Inlets=null;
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
            var o=new Option{Model=model,Demand=plan,DefaultCost=cost,Feeds=feeds,Auto=automatic,
                Rare=plan.Steps.Count(n=>Planner.RareInput(n.Recipe))};
            Assess(o);options.Add(o);
        }
        // A byproduct can sometimes replace an entire production branch.
        // Solving this as a boundary change lets the existing priority merge
        // accept a verified local top-up, and still export any excess. Never
        // create a circular dependency or let a manual choice disappear.
        void BalanceSides(Dictionary<int,int> recipes,SupplyChain plan,int cost,HashSet<int> outside,HashSet<int> automatic,HashSet<int> keep){
            if(!root.Stock.Single)return;
            var candidates=new HashSet<int>();
            foreach(var n in plan.Steps){
                if(n.Recipe.Out.Length!=2)continue;
                int side=n.Recipe.Out[0]==n.Id?n.Recipe.Out[1]:n.Recipe.Out[0];
                Need sink;
                if(!plan.Nodes.TryGetValue(side,out sink)||sink.IsFinal||sink.Recipe==null||
                    outside.Contains(side)||keep.Contains(side)||root.Stock.RecipeIds.ContainsKey(side)||
                    root.Recipes.Choices.ContainsKey(side)||root.Stock.MachineIds.ContainsKey(side))continue;
                candidates.Add(side);
            }
            foreach(int side in candidates){
                var cut=Fork(recipes,new HashSet<int>(outside){side});
                if(AutomaticCoating)cut.Stock.Spray=0;
                var next=Demand(cut);
                Need sink;
                if(!next.Nodes.TryGetValue(side,out sink)||sink.Reused<=1e-7)continue;
                // The ordinary belt router cannot prime a cyclic side feed.
                var dependent=new HashSet<int>{side};
                bool cyclic=false;
                for(int i=next.Order.Count-1;i>=0;i--){
                    var n=next.Order[i];
                    if(n.Recipe==null||!n.Recipe.In.Any(dependent.Contains))continue;
                    dependent.Add(n.Id);
                    if(n.Recipe.Out.Contains(side)){cyclic=true;break;}
                }
                if(cyclic)continue;
                AddRegular(cut,next,cost,new HashSet<int>(automatic){side});
            }
        }
        SupplyChain Explore(Dictionary<int,int> recipes,int cost,Func<bool> stop){
            var model=Fork(recipes,root.Outside);
            if(AutomaticCoating)model.Stock.Spray=0;
            var plan=Demand(model);
            if(options.Count==0)foreach(var p in Inputs(plan))baseline[p.Key]=p.Value;
            var keep=inside;
            if(inside.Count!=0||manual.Count!=0){
                keep=new HashSet<int>(inside);
                plan.KeepConsumers(keep,manual);
            }
            AddRegular(model,plan,cost,new HashSet<int>());
            BalanceSides(recipes,plan,cost,root.Outside,new HashSet<int>(),keep);
            var original=plan;
            if(local.Count==0)return original;
            // A downstream cut changes the quantities of shared ingredients.
            // Recompute before accepting each new cut. Never treat the stock
            // in a warehouse, or a nominal machine speed, as a sustained rate.
            var outside=new HashSet<int>(root.Outside);
            var picked=new HashSet<int>();
            for(int round=0;round<24;round++){
                if(stop())throw new OperationCanceledException();
                var hit=plan.Steps.FirstOrDefault(n=>!n.IsFinal&&!keep.Contains(n.Id)&&
                    !root.Stock.RecipeIds.ContainsKey(n.Id)&&!root.Recipes.Choices.ContainsKey(n.Id)&&
                    !root.Stock.MachineIds.ContainsKey(n.Id)&&!outside.Contains(n.Id)&&Covers(n.Id,n.Input));
                if(hit==null)break;
                outside.Add(hit.Id);picked.Add(hit.Id);
                var cut=Fork(recipes,outside);
                if(AutomaticCoating)cut.Stock.Spray=0;
                var next=Demand(cut);
                var need=Inputs(next);
                if(picked.Any(id=>need.ContainsKey(id)&&!Covers(id,need[id])))break;
                plan=next;
                AddRegular(cut,plan,cost,new HashSet<int>(picked));
                BalanceSides(recipes,plan,cost,outside,picked,keep);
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
                var o=new Option{Model=loop,Feeds=net.Supply,DefaultCost=1};
                Assess(o);options.Add(o);
            }
        }
        void Generate(Func<bool> stop){
            var initial=new Dictionary<int,int>(root.Stock.RecipeIds);
            var product=root.Product;
            // Raw resources stop the graph unless the stock explicitly specifies a process.
            if(product!=GameIds.SiliconOre&&!initial.ContainsKey(GameIds.SiliconOre)&&
                root.Recipes.ChosenRecipe(GameIds.SiliconOre)==RecipeIds.SiliconFromStone)
                initial[GameIds.SiliconOre]=RecipeIds.SiliconFromStone;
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
            // An alternate recipe higher up can remove a whole chosen branch.
            // Explicit parent choices and imports already constrain every path.
            // A pin below such a cut stays dormant until its branch returns.
            if(options.Count>1&&root.Recipes.Choices.Count>0){
                int[] selected=root.Recipes.Choices.Keys.Where(id=>id!=product&&!root.Outside.Contains(id)).ToArray();
                if(selected.Length>0){
                    Func<Option,int> matched=o=>o.Demand==null?0:selected.Count(o.Model.Stock.RecipeIds.ContainsKey);
                    int most=options.Max(matched);
                    if(most>0)options.RemoveAll(o=>matched(o)<most);
                }
            }
        }
        static bool Buildable(ChainSheets q,Stock stock){return q.FitsSite(stock);}
        // A single blueprint earns priority only if it is safe to paste
        // and reaches the target. A multi-page set is judged page by page.
        internal static List<ChainSheets> Shortlist(IEnumerable<ChainSheets> picks,Stock stock){
            var all=picks.ToList();
            var valid=all.Where(q=>Buildable(q,stock)).ToList();
            if(valid.Count>0)all=valid;
            else if(stock.Limit>0&&all.Any(q=>q.LargestPage<=stock.Limit))
                all.RemoveAll(q=>q.LargestPage>stock.Limit);
            if(all.Any(q=>AutoPlan.Verified(q)))all.RemoveAll(q=>!AutoPlan.Verified(q));
            double rate=all.Max(q=>Math.Min(1,q.Trial.Fulfilment));
            all.RemoveAll(q=>q.Trial.Fulfilment+1e-6<rate);
            int missing=all.Min(q=>q.Missing);
            all.RemoveAll(q=>q.Missing>missing);
            if(all.Any(q=>q.Single&&AutoPlan.Verified(q)))all.RemoveAll(q=>q.Modular);
            return all;
        }
        // Null when the measured plan may take part, otherwise the reason,
        // which is empty when there is nothing to tell the player.
        string Admit(Option o){
            var pick=o.Result.Pick;
            if(!AutoPlan.Verified(pick)||!Buildable(pick,root.Stock))return "";
            var actual=pick.NetInlets;
            int shortFeed=o.Auto.OrderBy(id=>id).FirstOrDefault(id=>!actual.ContainsKey(id)||!Covers(id,actual[id]));
            if(shortFeed>0)return root.Stock.Name(shortFeed)+" 的本地供料不足，请改用外接或提高产能。";
            o.Feeds=new Dictionary<int,double>(actual);
            if(pick.Drug>0&&o.Feeds.ContainsKey(pick.Drug)){
                o.Feeds[pick.Drug]-=pick.Bottles;
                if(o.Feeds[pick.Drug]<1e-7)o.Feeds.Remove(pick.Drug);
            }
            Assess(o);
            return null;
        }
        void Draw(Option o,ProbeBank bank,Func<bool> stop){
            o.Model.Trace=root.Trace;
            o.Model.Probes=bank;
            o.Model.CompareSplit=bank!=null;
            try{
                o.Model.Run(stop,r=>{
                    if(r.Complete)o.Result=r;
                });
            }finally{o.Model.Probes=null;o.Model.CompareSplit=false;}
        }
        // The processes of all directions, drawn side by side before the
        // directions are judged in turn. Those that share a bank read each
        // other's probes and keep their order. A failure is left for the
        // direction itself, which draws the process again and reports it.
        List<Option> drafted;
        static void DrawAhead(IEnumerable<RecipeSearch> runs,Func<bool> stop){
            var queues=new Dictionary<ProbeBank,List<Action>>();
            foreach(var run in runs){
                var search=run;
                try{
                    var timer=System.Diagnostics.Stopwatch.StartNew();
                    search.Generate(stop);
                    if(stop())return;
                    if(search.options.Count==0)continue;
                    var all=search.Frontier(stop);
                    search.ProcessMs=timer.Elapsed.TotalMilliseconds;
                    foreach(var option in all){
                        var o=option;
                        var bank=search.Bank(o.Model);
                        List<Action> queue;
                        if(!queues.TryGetValue(bank,out queue))queues.Add(bank,queue=new List<Action>());
                        queue.Add(()=>search.Draw(o,bank,stop));
                    }
                    search.drafted=all;
                }catch(OperationCanceledException){return;}
                 catch(InvalidOperationException){search.options.Clear();}
                 catch(System.IO.InvalidDataException){search.options.Clear();}
            }
            // The longest queue first, so that it does not end up alone.
            var order=queues.Values.OrderByDescending(q=>q.Count).ToArray();
            Workers.Each(order.Length,i=>{
                foreach(var draw in order[i]){
                    if(stop())return;
                    try{draw();}
                    catch(OperationCanceledException){return;}
                    catch(InvalidOperationException){}
                    catch(System.IO.InvalidDataException){}
                }
            });
        }
        void RunDirection(Func<bool> stop,Action<AutoPlan,AutoPlan.Result> publish,List<Option> verified){
            try{
                var timer=System.Diagnostics.Stopwatch.StartNew();
                var candidates=drafted;
                if(candidates==null)Generate(stop);
                if(stop())return;
                if(options.Count==0){
                    root.Run(stop,result=>{
                        if(verified!=null&&result.Complete&&AutoPlan.Verified(result.Pick)&&Buildable(result.Pick,root.Stock))
                            verified.Add(new Option{Model=root,Result=result});
                        publish(root,result);
                    });return;
                }
                var eligible=new List<Option>();
                if(candidates==null)candidates=Frontier(stop);
                ProcessMs+=timer.Elapsed.TotalMilliseconds;
                CandidateCount=candidates.Count;
                // A tentative cut or a denser process may fail at the belt
                // level. Retry the original source only when needed.
                if(!candidates.Contains(options[0]))candidates.Add(options[0]);
                var failures=new List<string>();int tested=0,forecasts=0;
                for(int i=0;i<candidates.Count;i++){
                    if(stop())return;
                    if(i>=CandidateCount&&eligible.Count>0)break;
                    var o=candidates[i];
                    if(o.Result==null)Draw(o,probes==null?null:Bank(o.Model),stop);
                    if(stop())return;
                    if(o.Result!=null){tested+=o.Result.Tested;forecasts+=o.Result.Forecasts;}
                    if(o.Result==null||o.Result.Pick==null||!string.IsNullOrEmpty(o.Result.Problem)){
                        if(o.Result!=null)failures.Add(o.Result.Problem);
                        continue;
                    }
                    // Both ways of drawing the process compete from here on.
                    if(o.Result.Split!=null){
                        var split=o.With(o.Result.Split);
                        string issue=Admit(split);
                        if(issue==null)eligible.Add(split);
                    }
                    string problem=Admit(o);
                    if(problem==null)eligible.Add(o);
                    else if(problem!="")failures.Add(problem);
                }
                if(stop())return;
                if(eligible.Count==0){
                    publish(root,new AutoPlan.Result{Complete=true,Problem=AutoPlan.MainProblem(failures,"现有供料无法满足目标，请核对原料来源。")});
                    return;
                }
                var stable=MeasuredChoices(eligible);
                if(verified!=null)verified.AddRange(stable);
                var best=AutoPlan.Recommend(stable.Select(x=>x.Result.Pick),root.Stock.Limit,root.Stock.Weights);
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
            plan.CourierMW=pick.CourierMW;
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
