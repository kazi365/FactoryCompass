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
            // How far a line was over its limits, or 0.
            internal double Over;
        }
        internal readonly Dictionary<SearchOption,Probe> Normal=new Dictionary<SearchOption,Probe>();
        internal readonly Dictionary<SearchOption,Probe> Original=new Dictionary<SearchOption,Probe>();
        internal readonly HashSet<Draft> Checked=new HashSet<Draft>();
        // This cold run owns one request and one process. RankingCopy shares
        // the exact draft (including sorter grades), never a rebuilt page.
        internal readonly HashSet<Draft> SorterSupplied=new HashSet<Draft>();
        internal readonly Layout.PowerMemo Coverage = new Layout.PowerMemo();
        internal List<ChainSheets> Planar;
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

        internal sealed partial class Front {
            Option[] rows;
            readonly Option[] reference;
            readonly Dictionary<OptimizeWeights,Option> floors;
            internal int Count {get{return rows.Length;}}
            // Packed pages belong to this front, never to the mutable
            // per-process probe bank. Cache hits only rank measured graphs.
            readonly Dictionary<Draft,ChainSheets> fitted = new Dictionary<Draft,ChainSheets>();
            readonly Dictionary<ChainSheets,Option> pageOwners=new Dictionary<ChainSheets,Option>();
            readonly Dictionary<ChainSheets,ChainSheets> placements=new Dictionary<ChainSheets,ChainSheets>();
            ChainSheets compactSource,compactLayout;
            internal bool Contains(ChainSheets pick){
                return pick==compactLayout||pick==constructionLayout||costs.ContainsKey(pick)||fitted.ContainsValue(pick)||refinements.ContainsValue(pick)||
                    rows.Concat(floors.Values).Any(x=>x.Result.Pick==pick);
            }
            Option Anchor(Stock stock, OptimizeWeights w){
                var baseline=reference.AsEnumerable();
                foreach(var pair in floors){
                    var a=pair.Key;
                    if(a.Area!=w.Area||a.Parts!=w.Parts||a.Power!=w.Power||a.Raw!=w.Raw)continue;
                    var prior=pair.Value.Result.Pick;
                    var comparable=baseline.Where(o=>{
                        var x=o.Result.Pick;
                        return (w.Area>=.42||prior.Staggered||!x.Staggered) && NoWorse(x.Metrics,prior.Metrics)&&
                            x.Layouts.Pages.Count<=prior.Layouts.Pages.Count&&x.Docks<=prior.Docks&&
                            x.LargestPage<=prior.LargestPage&&x.Trial.Backpressure<=prior.Trial.Backpressure;
                    }).ToList();
                    baseline=comparable.Count>0 ? comparable : new List<Option>{pair.Value};
                    break;
                }
                var initial=AutoPlan.Recommend(baseline.Select(o=>o.Result.Pick),stock.Limit,w);
                return baseline.First(o=>o.Result.Pick==initial);
            }

            internal int Pack(Func<bool> stop,Front prior,RecipeSearch search,ref int tested){
                var stock=search.root.Stock;
                var samples=new ChainSheets.ModuleSamples();
                int count=0;
                // A cold front can contain a dozen variants of the same
                // process. Spend full packing / supply trials only on real
                // preset winners. Preserve the other measured points for
                // exact custom-weight ranking and inventory fallbacks.
                var leaders=new HashSet<Draft>(OptimizeWeights.Presets.Concat(floors.Keys)
                    .Select(w=>Anchor(stock,w).Result.Pick.Layouts));
                // The resource tie-breaker can move a small planar winner
                // to a coated peer. Fit those eligible points before selection.
                if(rows.Any(o=>o.Result.Pick.Planar))
                    foreach(var option in reference.Where(o=>o.Result.Pick.Single && o.Result.Pick.Coaters>0))
                        leaders.Add(option.Result.Pick.Layouts);
                // Sheets are drawn loosely and folded afterwards. Fold the two
                // best rivals of every preset as well. See SheetChoice.
                foreach(var w in OptimizeWeights.Presets.Concat(floors.Keys))
                    leaders.UnionWith(RivalSheets(Anchor(stock,w).Result.Pick,o=>o.Result.Pick,stock,w)
                        .Take(2).Select(o=>o.Result.Pick.Layouts));
                var drafts=rows.Concat(floors.Values).GroupBy(o=>o.Result.Pick.Layouts).Select(g=>g.First()).ToArray();
                var trials=new int[drafts.Length];
                var compact=Workers.Map(drafts.Length,i=>{
                    if(stop())throw new OperationCanceledException();
                    var option=drafts[i];
                    var before=option.Result.Pick;
                    ChainSheets after;
                    if(prior!=null&&prior.fitted.TryGetValue(before.Layouts,out after))return after;
                    return leaders.Contains(before.Layouts) || before.Parts<180 ?
                        before.CompactFinal(option.Model,option.Result.Equipment,stop,ref trials[i],samples) : before;
                });
                count+=trials.Sum();
                for(int i=0;i<drafts.Length;i++)fitted.Add(drafts[i].Result.Pick.Layouts,compact[i]);
                var measured=rows;
                var unique=rows.OrderBy(x=>Page(x).Layouts.Pages.Count)
                    .ThenBy(x=>Page(x).Readability).ThenBy(x=>Page(x).FeedSplitters)
                    .GroupBy(x=>new { Page(x).Metrics, Page(x).Staggered }).Select(g=>g.First()).ToList();
                // Loose pages do not show the gaps between them yet, so they
                // cannot rule out a line. LineChoice compares the two later.
                rows=unique.Where(x=>!unique.Any(y=>Page(y).Staggered==Page(x).Staggered &&
                    (Page(x).Modular || !Page(y).Modular) && Dominates(Page(y).Metrics,Page(x).Metrics))).ToArray();
                // Explore tighter row pitches once per front, never in the
                // slider's Select path. This graph must pass the same finite
                // feed and assembly checks as the normal shelf proposal.
                var preview=Preview(stock,OptimizeWeights.Compact);
                AutoPlan winner=null;
                AutoPlan.Result selected=null;
                if (Select(preview,0,0,(m,r)=>{winner=m;selected=r;}) && selected.Pick.Area>=220 && !selected.Pick.Modular){
                    var before=selected.Pick;
                    var after=before.PackFinal(winner,selected.Equipment,stop,ref count,true,samples);
                    if (after!=before && after.PackedSupply && after.Area<before.Area &&
                        after.Parts<=before.Parts*1.08 && Buildable(after,preview)){
                        compactSource=before;
                        compactLayout=after;
                    }
                }
                RefineLeaders(stock,stop,ref count,samples);
                ComposeConstruction(measured,search,stop,ref tested,ref count,samples);
                pending=search.cache!=null;
                PreparePages(stock,false,stop,ref tested,ref count);
                PrepareFolds(stock,false,stop,ref count);
                PrepareMatrices(stock,false,stop,ref count);
                return count;
            }
            // Merging the pages of every plan a slider could reach takes many
            // times longer than the plan on screen. It runs after that plan is
            // published, and only a completed front goes into the cache.
            bool pending;
            readonly HashSet<ChainSheets> merged=new HashSet<ChainSheets>(),unfolded=new HashSet<ChainSheets>(),
                plain=new HashSet<ChainSheets>();
            internal void Complete(Stock stock,Func<bool> stop){
                if(!pending)return;
                int tested=0,forecasts=0;
                PreparePages(stock,true,stop,ref tested,ref forecasts);
                PrepareFolds(stock,true,stop,ref forecasts);
                PrepareMatrices(stock,true,stop,ref forecasts);
                pageOwners.Clear();
                pending=false;
            }
            // A mixed-inventory line may be slightly larger as loose pages,
            // yet use far fewer interconnects after fitting. Compare one close
            // rival using the same recipes and boundary, within the same cap.
            readonly Dictionary<ChainSheets,MeasuredLayout> inventoryRivals=new Dictionary<ChainSheets,MeasuredLayout>();
            void IncludeInventoryRival(HashSet<ChainSheets> winners,Stock stock){
                if(!stock.InGame || stock.Tier!=0 || stock.Spray!=0 || stock.AutoSpray)return;
                foreach(var q in winners.ToArray()){
                    Option o;
                    if(!pageOwners.TryGetValue(q,out o) || q.BeltCopies || o.Model.Stock.MachineIds.Count<=stock.MachineIds.Count)
                        continue;
                    var other=pageOwners.Where(x=>x.Key!=q && !x.Key.BeltCopies &&
                        x.Value.Model.Stock.MachineIds.Count==stock.MachineIds.Count &&
                        x.Key.Missing<=q.Missing && x.Key.Constraints.Count<=q.Constraints.Count &&
                        x.Key.Parts<=q.Parts*1.08 && x.Key.Area<=q.Area*1.08 &&
                        x.Value.Model.Outside.SetEquals(o.Model.Outside) &&
                        Signature(x.Value.Model.Stock.RecipeIds)==Signature(o.Model.Stock.RecipeIds) &&
                        x.Key.NetInlets.Count==q.NetInlets.Count &&
                        x.Key.NetInlets.All(t=>Math.Abs(PlantBalance.At(q.NetInlets,t.Key)-t.Value)<1e-6))
                        .OrderBy(x=>x.Key.Parts).ThenBy(x=>x.Key.Area).FirstOrDefault();
                    if(other.Key==null)continue;
                    winners.Add(other.Key);
                    inventoryRivals[q]=new MeasuredLayout(other.Value,other.Key);
                }
            }
            void PreparePages(Stock stock,bool cached,Func<bool> stop,ref int tested,ref int forecasts){
                if(!fitted.Values.Any(q=>q.Modular))return;
                var winners=new HashSet<ChainSheets>();
                // A cached front can later select a different winner on any
                // slider position. Prepare those graphs on the worker as well.
                if(cached)winners.UnionWith(costs.Keys.Where(q=>q.Modular));
                Action<AutoPlan,AutoPlan.Result> add=(m,r)=>{if(r.Pick.Modular)winners.Add(r.Pick);};
                Select(stock,0,0,add);
                // Where size comes first, join the balanced plan as well.
                if(!cached && stock.Weights.Area>=.42)Select(Preview(stock,OptimizeWeights.Balanced),0,0,add);
                if(!cached)IncludeInventoryRival(winners,stock);
                var mapping=new Dictionary<ConstructionCost,ConstructionCost>();
                foreach(var q in winners){
                    Option owner;
                    if(!pageOwners.TryGetValue(q,out owner) || !merged.Add(q))continue;
                    var next=q.ReducePages(owner.Model,stop,ref tested,ref forecasts);
                    if(next==q)continue;
                    placements.Add(q,next);joined.Add(new MeasuredLayout(owner,q));
                    ConstructionCost cost;
                    var actual=new ConstructionCost(next,rows[0].Model.Product,costs.TryGetValue(q,out cost)?cost.Preset:-1,stop);
                    costs.Add(next,actual);
                    if(cost!=null)mapping.Add(cost,actual);
                }
                if(!pending)pageOwners.Clear();
                if(mapping.Count>0 && alternatives!=null)
                    alternatives=alternatives.Select(c=>mapping.ContainsKey(c)?mapping[c]:c).ToList().AsReadOnly();
            }
            ChainSheets Page(Option o){return fitted[o.Result.Pick.Layouts];}
            internal Front(IEnumerable<Option> source,Dictionary<OptimizeWeights,Option> floors){
                var points=source.ToList();
                int missing=points.Min(x=>x.Result.Pick.Missing);
                points.RemoveAll(x=>x.Result.Pick.Missing!=missing);
                // A line repeats one note for every belt that carries the item,
                // a set of modules states it once.
                Func<Option,int> notes=x=>x.Result.Pick.Constraints.Distinct().Count();
                int constraints=points.Min(notes);
                points.RemoveAll(x=>notes(x)!=constraints);
                // Store one verified fallback per preset. A point dominated in
                // four dimensions may still be preferable under its page cap.
                this.floors=floors.Where(p=>points.Contains(p.Value)).ToDictionary(p=>p.Key,p=>p.Value);
                // Defer Pareto pruning until the actual packed metrics are known.
                rows=points.GroupBy(x=>x.Result.Pick.Layouts).Select(g=>g.First()).ToArray();
                var prior=points.OrderBy(x=>x.Result.Pick.Layouts.Pages.Count)
                    .ThenBy(x=>x.Result.Pick.FeedSplitters).GroupBy(x=>x.Result.Pick.Metrics)
                    .Select(g=>g.First()).ToList();
                reference=prior.Where(x=>!prior.Any(y=>Dominates(y.Result.Pick.Metrics,x.Result.Pick.Metrics))).ToArray();
            }
            internal void IncludeIn(List<Option> candidates){candidates.AddRange(rows);}
            internal static Stock Preview(Stock original,OptimizeWeights weights){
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
                if(w.Construction>0 && constructionChoice!=null)
                    return PublishChoice(constructionChoice,constructionLayout,stock,tested,forecasts,0,publish);
                // Keep the historic stagger/compact policy when establishing
                // the process and its cost ceiling. The final layout pass can
                // cross preset boundaries without changing these anchors.
                var anchor=Anchor(stock,w);
                var guard=Page(anchor);
                // A very small block can skew area/part normalization enough to
                // defeat a resource preset. Protect substantial savings before
                // breaking ties on shape. Never trade an extra page or tower.
                if(w.Area<.42 && (guard.Planar || (guard.Linked>0 && anchor.Model.Chain.Stages==2)) && guard.Layouts.Pages.Count==1){
                    var peers=rows.Where(o=>{
                        var x=Page(o);
                        return x.Layouts.Pages.Count==1 && x.Docks<=guard.Docks && !x.Staggered &&
                            x.Raw<=guard.Raw+1e-7 && x.Trial.Backpressure<=guard.Trial.Backpressure;
                    }).ToList();
                    if(peers.Count>0){
                        var resource=w.Raw>.5;
                        var economical=peers.Where(o=>Page(o).Power<=guard.Power*1.1).ToList();
                        var minRaw=economical.Select(o=>Page(o).Raw).DefaultIfEmpty(guard.Raw).Min();
                        if(resource && minRaw<.8*guard.Raw){
                            // Within one percent of the raw floor, save power.
                            anchor=economical.Where(o=>Page(o).Raw<=minRaw*1.01).OrderBy(o=>Page(o).Power).First();
                        }else{
                            // Prefer an efficient machine tier on similarly
                            // sized blocks, or at equal feed in resource mode.
                            anchor=peers.Where(o=>{
                                var x=Page(o);
                                return x.Planar==guard.Planar && x.Power*1.5<guard.Power &&
                                    (resource || (x.Area<=guard.Area*1.6 && x.Parts<=guard.Parts*2));
                            }).OrderBy(o=>Page(o).Power).FirstOrDefault()??anchor;
                        }
                        guard=Page(anchor);
                    }
                }
                // A hard parts cap can disqualify an uncompressed, efficient
                // single line before we know that its folded shape fits.
                // Reconsider only measured singles, never a high-yield spray
                // or a cheaper recipe in return for a larger power bill.
                if(stock.Limit>0 && guard.Layouts.Pages.Count==1 && w.Power>=.15 && w.Raw<.5){
                    anchor=rows.Where(o=>{
                        var x=Page(o);
                        return x.PackedSupply && x.Layouts.Pages.Count==1 && x.LargestPage<=stock.Limit &&
                            x.Raw<=guard.Raw*1.04 && x.Power*1.5<guard.Power &&
                            x.Parts<=guard.Parts && x.Area<=guard.Area && x.Docks<=guard.Docks;
                    }).OrderBy(o=>Page(o).Power).FirstOrDefault()??anchor;
                    guard=Page(anchor);
                }
                // Re-evaluate the page boundary after fitting, across all
                // sampled directions. A cheaper single can lose on raw area
                // alone before compaction; preserve it even in manual mode.
                if(guard.Modular && !guard.BeltCopies){
                    anchor=rows.Where(o=>{
                        var x=Page(o);
                        return x.Single && x.PackedSupply && Buildable(x,stock) &&
                            x.Missing<=guard.Missing && x.Docks<=guard.Docks &&
                            x.Power<=guard.Power+1e-7 && x.Raw<=guard.Raw+1e-7 &&
                            // Loose pages leave out about a quarter of the
                            // ground they take once they share a sheet.
                            (w.Area<.42 ? !AutoPlan.LargeLine(o.Result.Pick) || x.Area<=guard.Area*1.25 && x.Parts<=guard.Parts*1.1 : x.Area<=guard.Area) &&
                            (guard.Coaters==0 || x.Coaters>0);
                    }).OrderBy(o=>Page(o).Area).ThenBy(o=>Page(o).Parts).FirstOrDefault()??anchor;
                    guard=Page(anchor);
                }
                var options=rows.Where(o=>{
                    var x=Page(o);
                    return (w.Area>=.42||guard.Staggered||!x.Staggered) && NoWorse(x.Metrics,guard.Metrics)&&
                        x.Layouts.Pages.Count<=guard.Layouts.Pages.Count&&x.Docks<=guard.Docks&&
                        x.LargestPage<=guard.LargestPage;
                }).Concat(new[]{anchor}).Distinct().ToList();
                // Automatic coating belongs to the chosen process. Geometry
                // may improve the result, but cannot silently buy space by
                // discarding its spray budget or increasing raw / power.
                if (guard.Coaters > 0 && stock.AutoSpray)
                    options.RemoveAll(o=>Page(o).Coaters==0);
                bool compact=w.Area>=.42;
                var pick=AutoPlan.Rank(options.Select(Page).ToList(),stock.Limit,stock.Narrow,w,true).First();
                if (compact) pick=options.Select(Page).Where(x=>x==pick || x.PackedSupply)
                    .OrderBy(x=>x.Area).ThenBy(x=>x.Parts).First();
                double coatedAlternative=0;
                // Only the explicit compact preset can choose the existing
                // single-page alternative over a tower set. It must also save
                // parts and production power and pass finite feed. Surface any
                // coating trade-off to the player at the point of selection.
                if(w.Area==OptimizeWeights.Compact.Area && w.Parts==OptimizeWeights.Compact.Parts &&
                    w.Power==OptimizeWeights.Compact.Power && w.Raw==OptimizeWeights.Compact.Raw &&
                    pick.Modular && !pick.BeltCopies){
                    var single=rows.Where(o=>{
                        var x=Page(o);
                        return x.Single && x.PackedSupply && x.Area<pick.Area && x.Parts<pick.Parts &&
                            x.Power<=pick.Power && x.Missing<=pick.Missing && Buildable(x,stock) &&
                            (x.Raw<=pick.Raw || stock.AutoSpray && x.Coaters==0 && pick.Coaters>0 &&
                                x.Power<=pick.Power*.7 && x.Area<=pick.Area*.8);
                    }).OrderBy(o=>Page(o).Raw).ThenBy(o=>Page(o).Area).FirstOrDefault();
                    if(single!=null){
                        if(Page(single).Coaters==0 && pick.Coaters>0 && Page(single).Raw>pick.Raw)
                            coatedAlternative=pick.Raw;
                        options.Add(single);
                        pick=Page(single);
                    }
                }
                var choice=options.First(o=>Page(o)==pick);
                if (compact && pick==compactSource) pick=compactLayout;
                pick=Refined(pick);
                var better=Improvement(pick,w);
                if(better!=null){
                    choice=better.Owner;
                    pick=better.Sheets;
                    if(pick.Coaters>0)coatedAlternative=0;
                }
                var process=ProcessChoice(pick,w);
                if(process!=null){
                    coatedAlternative=process.Sheets.Coaters==0?pick.Raw:0;
                    choice=process.Owner;
                    pick=process.Sheets;
                }
                ChainSheets page;
                if(finished.TryGetValue(pick,out page))pick=page;
                var sheet=SheetChoice(pick,w)??LineChoice(pick,w);
                if(sheet!=null){
                    choice=sheet.Owner;
                    pick=sheet.Sheets;
                    if(pick.Coaters>0)coatedAlternative=0;
                }
                var built=JoinedChoice(pick,w,stock);
                if(built!=null){choice=built.Owner;pick=built.Sheets;}
                MeasuredLayout rival;
                ChainSheets placed,alternate;
                if(w.Construction==0 && inventoryRivals.TryGetValue(pick,out rival) &&
                    placements.TryGetValue(pick,out placed) && placements.TryGetValue(rival.Sheets,out alternate) &&
                    alternate.Level.Count<=placed.Level.Count && alternate.Missing<=placed.Missing &&
                    alternate.Constraints.Count<=placed.Constraints.Count && alternate.Raw<=placed.Raw+1e-7 &&
                    alternate.Area<=placed.Area && alternate.Parts<placed.Parts &&
                    CanPublish(rival.Owner.Model,alternate,stock)){
                    var min=Objective.Min(new[]{placed.Metrics,alternate.Metrics});
                    if(alternate.Metrics.Score(w,min)<placed.Metrics.Score(w,min)-Gain){
                        choice=rival.Owner;pick=rival.Sheets;
                    }
                }
                return PublishChoice(choice,pick,stock,tested,forecasts,coatedAlternative,publish);
            }
            static bool CanPublish(AutoPlan m,ChainSheets pick,Stock stock){
                double rate;
                return AutoPlan.Verified(pick) && pick.Trial.Rate.TryGetValue(m.Product,out rate) &&
                    rate>=m.PerMinute*FlowResult.Target && Buildable(pick,stock);
            }
            bool PublishChoice(Option choice,ChainSheets pick,Stock stock,int tested,int forecasts,
                double coatedAlternative,Action<AutoPlan,AutoPlan.Result> publish){
                var w=stock.Weights;
                var r=choice.Result;
                var m=choice.Model;
                // The graph is read-only until Detach. Never write current
                // weights or per-run counters into another preview's snapshot.
                if(!CanPublish(m,pick,stock))return false;
                var input=Preview(m.Stock,w);
                var equipment=Preview(r.Pick.Modular && pick.Single ? m.Stock : r.Equipment,w);
                var model=new AutoPlan{Stock=input,Product=m.Product,PerMinute=m.PerMinute,Chain=m.Chain,
                    Family=m.Family,Recipes=m.Recipes,Outside=new HashSet<int>(m.Outside)};
                ConstructionCost current;
                costs.TryGetValue(pick,out current);
                var result=new AutoPlan.Result{Pick=pick,Equipment=equipment,Complete=true,
                    Current=current,Alternatives=pending?null:alternatives,Preparing=pending,
                    Tested=tested,Forecasts=forecasts,NoSprayRaw=r.NoSprayRaw,CoatedAlternativeRaw=coatedAlternative,SplitReason=pick.Single?"":r.SplitReason,
                    FractionatorCounts=r.FractionatorCounts==null?null:(int[])r.FractionatorCounts.Clone(),
                    AutomaticFeeds=new HashSet<int>(choice.Auto)};
                ChainSheets placed;
                if(placements.TryGetValue(pick,out placed)){
                    result.AlternativePages=placed;
                    result.AlternativeCost=costs[placed];
                    if(placed.PageEquipment!=null)result.AlternativeEquipment=Preview(placed.PageEquipment,w);
                    result.SwitchPages();
                }
                ApplyFold(result);
                ApplyMatrix(result);
                publish(model,result);
                return true;
            }
        }

        readonly Cache cache;
        readonly int epoch;
        PlanKey key;
        internal bool CacheHit {get;private set;}
        internal int SampledDirections {get;private set;}
        internal int FrontierCount {get;private set;}

        // Candidate pages may still be folded, joined or replaced. Only
        // label the two final sets the player can actually save or place.
        static Action<AutoPlan,AutoPlan.Result> WithSiteNotes(Action<AutoPlan,AutoPlan.Result> publish){
            return (model,result)=>{
                if(result.Complete&&result.Pick!=null){
                    result.Pick.DescribeSite(model.Stock);
                    if(result.AlternativePages!=null)result.AlternativePages.DescribeSite(model.Stock);
                }
                publish(model,result);
            };
        }

        // This path is also used synchronously on the main thread. There is
        // no layout, serialization, discrete simulation or worker wait here.
        internal bool TryCached(Action<AutoPlan,AutoPlan.Result> publish){
            if(cache==null||!root.Stock.Single)return false;
            key=PlanKey.Capture(root,local,inside);
            var front=cache.Lookup(key,Axis(root.Stock.Weights),epoch);
            if(front==null)return false;
            if(!front.Select(root.Stock,0,0,WithSiteNotes(publish))){
                cache.Clear();return false;
            }
            CacheHit=true;FrontierCount=front.Count;
            return true;
        }

        internal void Run(Func<bool> stop,Action<AutoPlan,AutoPlan.Result> publish){
            if(stop())return;
            if(!root.Stock.Single){RunDirection(stop,WithSiteNotes(publish),null);return;}
            if(!Repeats){RunLine(stop,publish);return;}
            try{RunClosed(stop,WithSiteNotes(publish));}
            catch(OperationCanceledException){}
            catch(Exception ex){
                if(!stop())publish(root,new AutoPlan.Result{Complete=true,Problem=root.DescribeFailure(ex)});
            }
        }
        void RunLine(Func<bool> stop,Action<AutoPlan,AutoPlan.Result> publish){
            try{
                if(TryCached(publish))return;
                using(Layout.BeginRouting()){
                    RunCold(stop,WithSiteNotes(publish));
                }
            }catch(OperationCanceledException){}
            catch(Exception ex){
                if(!stop())publish(root,new AutoPlan.Result{Complete=true,Problem=root.DescribeFailure(ex)});
            }finally{probes=null;}
        }

        void RunCold(Func<bool> stop,Action<AutoPlan,AutoPlan.Result> publish){
                int axis=Axis(root.Stock.Weights),tested=0,forecasts=0;
                var failures=new List<string>();
                var verified=new List<Option>();
                var floors=new Dictionary<OptimizeWeights,Option>();
                var shared=probes=new Dictionary<string,ProbeBank>();
                Func<OptimizeWeights,RecipeSearch> direction=w=>{
                    var input=root.Stock.Fresh();input.Weights=w;
                    // An explicit matrix request still needs the exact same
                    // fallback as Auto when the chosen DAG has no legal page.
                    if(input.RowPolicy==5)input.RowPolicy=0;
                    var model=new AutoPlan{Product=root.Product,PerMinute=root.PerMinute,Recipes=root.Recipes,
                        Family=root.Family,Stock=input,Outside=new HashSet<int>(root.Outside),Trace=root.Trace};
                    return new RecipeSearch(model,local,inside){probes=shared};
                };
                Action<OptimizeWeights,RecipeSearch> sample=(w,run)=>{
                    if(stop())throw new OperationCanceledException();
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
                    var runs=OptimizeWeights.Presets.Select(direction).ToArray();
                    DrawAhead(runs,stop);
                    for(int i=0;i<runs.Length;i++)sample(OptimizeWeights.Presets[i],runs[i]);
                    if(stop())return;
                    if(verified.Count>0){
                        seed=front=MeasuredFront(verified,floors,0);
                        forecasts+=front.Pack(stop,null,this,ref tested);
                    }
                }
                if(axis!=0){
                    verified.Clear();floors.Clear();
                    if(front!=null)front.IncludeIn(verified);
                    int previous=verified.Count;
                    sample(root.Stock.Weights,direction(root.Stock.Weights));
                    if(stop())return;
                    if(verified.Count>0){
                        var prior=front;
                        front=MeasuredFront(verified,floors,previous);
                        forecasts+=front.Pack(stop,prior,this,ref tested);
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
                FrontierCount=front.Count;
                AutoPlan.Result shown=null;
                if(!front.Select(root.Stock,tested,forecasts,(m,r)=>{shown=r;publish(m,r);}))
                    publish(root,new AutoPlan.Result{Complete=true,Problem="方案未通过产量或场地复核，请重新规划。"});
                if(cache!=null)CompleteFronts(seed,axis!=0?front:null,axis,shown,stop);
        }

        internal Action Prepared {get;set;}
        // The published plan is the player's from here on, so nothing below
        // may write to it. A failure or a new request only costs the
        // comparison. Saving or building it only costs the instant sliders:
        // Store refuses a front whose plan was handed out meanwhile.
        void CompleteFronts(Front seed,Front extension,int axis,AutoPlan.Result shown,Func<bool> stop){
            var thread=System.Threading.Thread.CurrentThread;
            var priority=thread.Priority;
            Action ready=()=>{
                if(shown==null || !shown.Preparing)return;
                shown.Preparing=false;
                if(Prepared!=null)Prepared();
            };
            try{
                thread.Priority=System.Threading.ThreadPriority.BelowNormal;
                // The front of the plan on screen comes first.
                foreach(var front in new[]{extension,seed}){
                    if(front==null)continue;
                    front.Complete(root.Stock,stop);
                    if(stop())return;
                    cache.Store(key,front==seed?0:axis,front,epoch);
                    if(shown!=null && shown.Preparing)
                        front.Select(root.Stock,0,0,(m,r)=>shown.Alternatives=r.Alternatives);
                    ready();
                }
            }catch(Exception){
            }finally{
                thread.Priority=priority;
                ready();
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
