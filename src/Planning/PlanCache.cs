using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    public sealed partial class ChainSheets {
        // Within one cold search geometry is immutable. Each ranking pass
        // replaces its own Trial field (analytical screen vs. real sample).
        internal ChainSheets RankingCopy(){return (ChainSheets)MemberwiseClone();}
    }

    // Scratch space for one product/quantity and one exact manufacturing
    // process. Discarded before handing the Pareto front to the LRU.
    internal sealed class ProbeBank {
        internal sealed class Probe {
            internal Stock Settings;
            internal ChainSheets Layout;
            internal FlowResult Sample;
            internal string Error;
        }
        internal readonly Dictionary<SearchOption,Probe> Normal=new Dictionary<SearchOption,Probe>();
        internal readonly Dictionary<SearchOption,Probe> Original=new Dictionary<SearchOption,Probe>();
        internal readonly HashSet<Draft> Checked=new HashSet<Draft>();
        internal ChainSheets Module;
        internal Stock ModuleStock;
        internal int Parts;
    }

    internal sealed partial class RecipeSearch {
        Dictionary<string,ProbeBank> probes;
        ProbeBank Bank(AutoPlan model){
            // The surrounding cold run owns product, site, inventory, tech
            // and all manual inputs. Only these process choices can vary.
            var s=model.Stock;
            string id=Signature(s.RecipeIds)+"/"+Signature(s.MachineIds)+"/"+
                string.Join(",",model.Outside.OrderBy(i=>i))+"/"+s.Fractionate+"/"+s.LoopRecipe+"/"+
                s.Spray+"/"+(s.SprayRecipes==null?"all":string.Join(",",s.SprayRecipes.OrderBy(i=>i)));
            ProbeBank bank;
            if(!probes.TryGetValue(id,out bank))probes.Add(id,bank=new ProbeBank());
            return bank;
        }
        // The base front is sampled in the same order on cold and warm runs.
        // A pure custom axis gets one additional, lazily measured direction.
        // Keep those extensions separate so later requests are order independent.
        static int Axis(OptimizeWeights w){
            return w.Area==1?1:w.Parts==1?2:w.Power==1?3:w.Raw==1?4:0;
        }

        internal sealed class Cache {
            sealed class Entry {
                internal PlanKey Key;
                internal readonly Front[] Views=new Front[5];
            }
            readonly LinkedList<Entry> lru=new LinkedList<Entry>();
            readonly Dictionary<PlanKey,LinkedListNode<Entry>> index=new Dictionary<PlanKey,LinkedListNode<Entry>>();
            readonly int capacity;
            int generation;
            internal Cache(int capacity=16){this.capacity=Math.Max(1,Math.Min(16,capacity));}
            internal int Count {get{lock(index)return index.Count;}}
            internal int Generation {get{lock(index)return generation;}}
            internal void Clear(){lock(index){generation++;index.Clear();lru.Clear();}}
            internal void Detach(ChainSheets pick){
                // Inspection and editing can write to the displayed graph. Drop
                // its owner's entire entry before handing out a mutable reference.
                lock(index){
                    generation++;
                    for(var node=lru.First;node!=null;node=node.Next){
                        if(!node.Value.Views.Any(v=>v!=null&&v.Contains(pick)))continue;
                        index.Remove(node.Value.Key);lru.Remove(node);break;
                    }
                }
            }
            internal Front Lookup(PlanKey key,int axis,int epoch){
                lock(index){
                    LinkedListNode<Entry> node;
                    if(generation!=epoch||!index.TryGetValue(key,out node))return null;
                    lru.Remove(node);lru.AddFirst(node);
                    return node.Value.Views[axis];
                }
            }
            internal void Store(PlanKey key,int axis,Front front,int epoch){
                lock(index){
                    if(generation!=epoch)return;
                    LinkedListNode<Entry> node;
                    if(!index.TryGetValue(key,out node)){
                        if(index.Count==capacity){
                            index.Remove(lru.Last.Value.Key);lru.RemoveLast();
                        }
                        node=lru.AddFirst(new Entry{Key=key});index.Add(key,node);
                    }else{lru.Remove(node);lru.AddFirst(node);}
                    node.Value.Views[axis]=front;
                }
            }
        }

        internal sealed class Front {
            readonly Option[] rows;
            readonly Dictionary<OptimizeWeights,Option> floors;
            internal int Count {get{return rows.Length;}}
            // Keep original scores for selection. A tighter belt run must not
            // indirectly switch the player to a larger or costlier process.
            readonly Dictionary<Draft,ChainSheets> fitted = new Dictionary<Draft,ChainSheets>();
            internal bool Contains(ChainSheets pick){
                return fitted.ContainsValue(pick)||rows.Concat(floors.Values).Any(x=>x.Result.Pick==pick);
            }
            internal int Pack(Func<bool> stop,Front prior){
                int count=0;
                foreach(var option in rows.Concat(floors.Values)){
                    if(stop())throw new OperationCanceledException();
                    var before=option.Result.Pick;
                    if(fitted.ContainsKey(before.Layouts))continue;
                    ChainSheets after;
                    if(prior==null||!prior.fitted.TryGetValue(before.Layouts,out after))
                        after=before.CompactFinal(option.Model,option.Result.Equipment,stop,ref count);
                    fitted.Add(before.Layouts,after);
                }
                return count;
            }
            internal Front(IEnumerable<Option> source,Dictionary<OptimizeWeights,Option> floors){
                var points=source.ToList();
                int missing=points.Min(x=>x.Result.Pick.Missing);
                points.RemoveAll(x=>x.Result.Pick.Missing!=missing);
                int constraints=points.Min(x=>x.Result.Pick.Constraints.Count);
                points.RemoveAll(x=>x.Result.Pick.Constraints.Count!=constraints);
                // Store one verified fallback per preset. A point dominated in
                // four dimensions may still be preferable under its page cap.
                this.floors=floors.Where(p=>points.Contains(p.Value)).ToDictionary(p=>p.Key,p=>p.Value);
                // Select only after all hard constraints. Equal cost vectors
                // use the same deterministic tie-breaks as AutoPlan.Rank.
                var unique=points.OrderBy(x=>x.Result.Pick.Layouts.Pages.Count)
                    .ThenBy(x=>x.Result.Pick.FeedSplitters).GroupBy(x=>x.Result.Pick.Metrics)
                    .Select(g=>g.First()).ToList();
                rows=unique.Where(x=>!unique.Any(y=>Dominates(y.Result.Pick.Metrics,x.Result.Pick.Metrics))).ToArray();
            }
            internal void IncludeIn(List<Option> candidates){candidates.AddRange(rows);}
            static Stock Preview(Stock original,OptimizeWeights weights){
                var s=original.Fresh();
                s.Weights=weights;
                s.MachineIds=new Dictionary<int,int>(s.MachineIds);
                s.RecipeIds=new Dictionary<int,int>(s.RecipeIds);
                s.Trade=new Dictionary<int,int>(s.Trade);
                s.Limits=new Dictionary<int,int>(s.Limits);
                s.Rates=new Dictionary<int,double>(s.Rates);
                s.Prep=new Dictionary<int,Request>(s.Prep);
                if(s.Intermediate!=null)s.Intermediate=new HashSet<int>(s.Intermediate);
                if(s.SprayRecipes!=null)s.SprayRecipes=new HashSet<int>(s.SprayRecipes);
                return s;
            }
            internal bool Select(Stock stock,int tested,int forecasts,Action<AutoPlan,AutoPlan.Result> publish){
                var w=stock.Weights;
                var candidates=rows.Select(x=>x.Result.Pick);
                Option fallback=null;
                foreach(var pair in floors){
                    var a=pair.Key;
                    if(a.Area!=w.Area||a.Parts!=w.Parts||a.Power!=w.Power||a.Raw!=w.Raw)continue;
                    var prior=pair.Value.Result.Pick;
                    var comparable=candidates.Where(x=>NoWorse(x.Metrics,prior.Metrics)&&
                        x.Layouts.Pages.Count<=prior.Layouts.Pages.Count&&x.Docks<=prior.Docks&&
                        x.LargestPage<=prior.LargestPage&&x.Trial.Backpressure<=prior.Trial.Backpressure).ToList();
                    if(comparable.Count>0)candidates=comparable;
                    else fallback=pair.Value;
                    break;
                }
                var pick=fallback==null?AutoPlan.Recommend(candidates,stock.Limit,w):fallback.Result.Pick;
                var choice=fallback??rows.First(x=>x.Result.Pick==pick);
                ChainSheets after;
                if(fitted.TryGetValue(pick.Layouts,out after))pick=after;
                var r=choice.Result;
                var m=choice.Model;
                // The graph is read-only until Detach. Never write current
                // weights or per-run counters into another preview's snapshot.
                double rate;
                if(!AutoPlan.Verified(pick)||!pick.Trial.Rate.TryGetValue(m.Product,out rate)||
                    !(rate>=m.PerMinute*FlowResult.Target)||!Buildable(pick,stock))return false;
                var input=Preview(m.Stock,w);
                var equipment=Preview(r.Equipment,w);
                var model=new AutoPlan{Stock=input,Product=m.Product,PerMinute=m.PerMinute,Chain=m.Chain,
                    Family=m.Family,Recipes=m.Recipes,Outside=new HashSet<int>(m.Outside)};
                publish(model,new AutoPlan.Result{Pick=pick,Equipment=equipment,Complete=true,
                    Tested=tested,Forecasts=forecasts,NoSprayRaw=r.NoSprayRaw,SplitReason=r.SplitReason,
                    FractionatorCounts=r.FractionatorCounts==null?null:(int[])r.FractionatorCounts.Clone(),
                    AutomaticFeeds=new HashSet<int>(choice.Auto)});
                return true;
            }
        }

        readonly Cache cache;
        readonly int epoch;
        PlanKey key;
        internal bool CacheHit {get;private set;}
        internal int SampledDirections {get;private set;}
        internal int FrontierCount {get;private set;}

        // This path is also used synchronously on the main thread. There is
        // no layout, serialization, discrete simulation or worker wait here.
        internal bool TryCached(Action<AutoPlan,AutoPlan.Result> publish){
            if(cache==null||!root.Stock.Single)return false;
            key=PlanKey.Capture(root,local,inside);
            var front=cache.Lookup(key,Axis(root.Stock.Weights),epoch);
            if(front==null)return false;
            if(!front.Select(root.Stock,0,0,publish)){
                cache.Clear();return false;
            }
            CacheHit=true;FrontierCount=front.Count;
            return true;
        }

        internal void Run(Func<bool> stop,Action<AutoPlan,AutoPlan.Result> publish){
            if(stop())return;
            if(!root.Stock.Single){RunDirection(stop,publish,null);return;}
            try{
                if(TryCached(publish))return;
                int axis=Axis(root.Stock.Weights),tested=0,forecasts=0;
                var failures=new List<string>();
                var verified=new List<Option>();
                var floors=new Dictionary<OptimizeWeights,Option>();
                var shared=new Dictionary<string,ProbeBank>();
                Action<OptimizeWeights> sample=w=>{
                    if(stop())throw new OperationCanceledException();
                    var input=root.Stock.Fresh();input.Weights=w;
                    var model=new AutoPlan{Product=root.Product,PerMinute=root.PerMinute,Recipes=root.Recipes,
                        Family=root.Family,Stock=input,Outside=new HashSet<int>(root.Outside),Trace=root.Trace};
                    var run=new RecipeSearch(model,local,inside){probes=shared};
                    run.RunDirection(stop,(m,r)=>{
                        if(!r.Complete)return;
                        var incumbent=verified.FirstOrDefault(o=>o.Result==r);
                        if(incumbent!=null)floors[w]=incumbent;
                        tested+=r.Tested;forecasts+=r.Forecasts;
                        if(!string.IsNullOrEmpty(r.Problem))failures.Add(r.Problem);
                    },verified);
                    SampledDirections++;
                    CandidateCount+=run.CandidateCount;
                    ProcessMs+=run.ProcessMs;
                };
                Front front=cache==null?null:cache.Lookup(key,0,epoch);
                Front seed=null;
                if(front==null){
                    foreach(var w in OptimizeWeights.Presets)sample(w);
                    if(stop())return;
                    if(verified.Count>0){
                        seed=front=MeasuredFront(verified,floors,0);
                        forecasts+=front.Pack(stop,null);
                    }
                }
                if(axis!=0){
                    verified.Clear();floors.Clear();
                    if(front!=null)front.IncludeIn(verified);
                    int previous=verified.Count;
                    sample(root.Stock.Weights);
                    if(stop())return;
                    if(verified.Count>0){
                        var prior=front;
                        front=MeasuredFront(verified,floors,previous);
                        forecasts+=front.Pack(stop,prior);
                    }
                }
                if(stop())return;
                if(front==null){
                    publish(root,new AutoPlan.Result{Complete=true,Tested=tested,Forecasts=forecasts,
                        Problem=AutoPlan.MainProblem(failures,"请检查目标产量、原料解锁和供料能力。")});
                    return;
                }
                // Publish only after the last probe. Never let an in-flight
                // axis sample write to a graph already visible on the UI thread.
                if(cache!=null){
                    if(seed!=null)cache.Store(key,0,seed,epoch);
                    if(axis!=0)cache.Store(key,axis,front,epoch);
                }
                FrontierCount=front.Count;
                if(!front.Select(root.Stock,tested,forecasts,publish))
                    publish(root,new AutoPlan.Result{Complete=true,Problem="方案未通过产量或场地复核，请重新规划。"});
            }catch(OperationCanceledException){}
            catch(Exception ex){
                if(!stop())publish(root,new AutoPlan.Result{Complete=true,Problem=root.DescribeFailure(ex)});
            }
        }

        Front MeasuredFront(List<Option> verified,Dictionary<OptimizeWeights,Option> floors,int previous){
            var stable=MeasuredChoices(verified);
            foreach(var option in verified.Skip(previous)){
                var r=option.Result;
                if(r.Pick.Bottles<=0||r.NoSprayRaw>0)continue;
                var bare=stable.Where(o=>o.Result.Pick.Bottles<=0&&
                    o.Model.Outside.SetEquals(option.Model.Outside)&&
                    Signature(o.Model.Stock.RecipeIds)==Signature(option.Model.Stock.RecipeIds))
                    .Select(o=>o.Result.Pick.Raw).DefaultIfEmpty(0).Min();
                if(bare>0)r.NoSprayRaw=bare;
            }
            return new Front(stable,new Dictionary<OptimizeWeights,Option>(floors));
        }
    }
}
