using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    public sealed partial class ChainSheets {
        // Tower regions retain their fully rebuilt supply graph even when
        // several verified regions are mounted together under the paste cap.
        internal ChainSheets LogicalPages {get{return pasteOf==null?this:stitchedRegions??ModulesBeforePlacement;}}
        internal bool ReducedPages {get{return ModulesBeforePlacement!=null;}}
        internal Stock PageEquipment;
        // A modular bill and a single tower bank present their inventory
        // warnings differently. Compare stock once, using the complete bill,
        // and keep every other safety or throughput warning in the gate.
        int towerStockNotes;
        internal void NoteTowerStock(string message){
            Constraints.Insert(0,message);
            towerStockNotes++;
        }
        internal static bool LosesReadyBuild(int before,int after){
            return before==0 && after>0;
        }

        internal ChainSheets ReducePages(AutoPlan model,Func<bool> stop,ref int tested,ref int forecasts){
            if(stop())throw new OperationCanceledException();
            var s=model.Stock;
            if(!Modular || ReducedPages || model.Chain==null || !AutoPlan.Verified(this) ||
                moduleChecks.Sum(m=>m.Copies)!=Level.Count)return this;
            if(BeltCopies)return PlaceModules(s,model.Product,stop);
            if(s.PreferHistory || s.KeepOrder || s.KeepLanes || s.DockSide!=0 ||
                s.Outlet!=0 || s.Feed!=0 || s.Routing>1 || !MaySplit(s))return JoinSheets(s,model.Product,stop);
            var search=new PageSearch(this,model,stop);
            // Merged modules may take a quarter more ground to save a sheet.
            // That buys nothing where the modules go on one sheet anyway, so
            // that sheet is needed in any case.
            ChainSheets result=null,loose=null;
            Workers.Each(2,i=>{
                if(i==0)result=search.Run();
                else loose=JoinSheets(s,model.Product,stop);
            });
            tested+=search.Tested;
            forecasts+=search.Forecasts;
            if(result==this)return loose;
            var sheet=result.JoinSheets(s,model.Product,stop);
            // Where every stage just meets its rate, none makes up for a
            // pause: warpers at 180/min stayed at 173. Spare machines are
            // worth a quarter more, unless the sheet without them saves a
            // third of the towers, which is what it is tried for.
            double room=search.Bare && 3*sheet.Docks>=2*loose.Docks?1.25:1;
            return loose.Layouts.Pages.Count<=sheet.Layouts.Pages.Count &&
                !LosesReadyBuild(sheet.Missing,loose.Missing) &&
                SheetCost(loose)<=room*SheetCost(sheet)?loose:sheet;
        }
        // The same weight for pieces and towers as in BankCost. Long strips and
        // shut-in ground cost extra, as they do while the blocks are packed.
        static double SheetCost(ChainSheets q){
            return q.Layouts.Pages.Sum(p=>Layout.Outline(p.dragBoxSize_x,p.dragBoxSize_y)+Layout.RingedYards(p,Layout.WideYard)[1])+.4*q.Parts+55*q.Docks;
        }

        sealed class PageSearch {
            readonly ChainSheets original;
            readonly AutoPlan model;
            readonly SupplyChain plan;
            readonly Stock requested;
            readonly int cap;
            readonly Func<bool> stop;
            readonly Dictionary<int,double> feed;
            readonly List<ModulePage> pages;
            ModuleSamples samples=new ModuleSamples();
            readonly Dictionary<int,double> reference=new Dictionary<int,double>();
            internal int Tested,Forecasts;
            int reserved;
            bool balancedCut;
            const int PrimaryBudget=34,RetryBudget=16;
            int budget=PrimaryBudget;
            // Leave the spare machines out of merged pages.
            bool lean;

            internal PageSearch(ChainSheets old,AutoPlan task,Func<bool> canceled){
                original=old;model=task;plan=model.Chain;requested=model.Stock;
                cap=PasteBudget(requested);stop=canceled;pages=old.moduleChecks;
                feed=plan.Active.Where(n=>n.Recipe==null&&n.Import>0).ToDictionary(n=>n.Id,n=>n.Import);
            }
            void Skip(string reason){
                if(model.Trace!=null)model.Trace("联合排布 "+Tested+" · "+reason);
            }
            Stock Settings(bool whole){
                var trial=whole?requested.Fresh():ModuleStock(plan,requested,false);
                if(trial.Dock==0)trial.Dock=trial.Unlocked(GameIds.PLS)?1:2;
                var arms=ModuleTiers(trial,Stock.Arms,trial.ArmTier);
                var belts=ModuleTiers(trial,Stock.Belts,trial.BeltTier);
                // A handful of low tier items can otherwise force every
                // branch of a tall stack to share that one slow grade.
                // Explicit grades remain singleton sets in ModuleTiers.
                bool tall=whole && original.Missing>0 && trial.LabDepth>1 &&
                    plan.Steps.Any(n=>n.Kind==2 && n.Machines.Count>1);
                trial.ArmTier=tall?arms.Max():arms.First();
                trial.BeltTier=tall?belts.Max():belts.First();
                trial.Limit=cap;
                trial.WestBank=true;
                trial.ShortDock=true;
                return trial;
            }

            // LabDepth is an upper limit. A tall stack removes horizontal
            // tap runs without removing a single edge from the recipe DAG.
            // Try near-square stacks and a column for every occupied face
            // port as well as the highest individually legal stack.
            sealed class Panel {
                internal int Width,Depth,Pass,Mode,Seed;
                internal bool Matrix,Wide,Tight,Budgeted,Overflow,Follow;
            }
            IEnumerable<Panel> Panels(SupplyChain sub,Stock setup,bool whole,bool heated,int span,int cargo,int tries){
                var labs=sub.Steps.Where(n=>n.Kind==2).OrderByDescending(n=>n.Machines.Count).FirstOrDefault();
                int count=labs==null?0:labs.Machines.Count;
                int ports=labs==null?1:labs.Recipe.In.Length+labs.Recipe.Out.Length;
                int layers=Math.Max(1,setup.LabDepth);
                int stages=sub.Steps.Count();
                if(!whole){
                    // Small independent sections also need the ordinary
                    // shelf and plain panel probes, even on a tight cap.
                    for(int flat=0;flat<2;flat++){
                        int width=Math.Max(9,span+2*flat);
                        if(setup.RowSpan>=12)width=Math.Min(setup.RowSpan,width);
                        yield return new Panel{Width=width,Depth=layers,Mode=4,Pass=flat==0?5:9,
                            Follow=true,Seed=width*width+stages+cargo*flat};
                    }
                    yield return new Panel{Mode=4,Depth=layers,Pass=6};
                    yield return new Panel{Mode=0,Depth=layers};
                    yield break;
                }
                var depths=new[]{
                    Math.Min(layers,Math.Max(1,(int)Math.Ceiling(Math.Sqrt(count)))),
                    Math.Min(layers,Math.Max(1,(count+ports-1)/ports)),layers
                };
                if(whole && sub.Steps.All(n=>n.Machines.Count>0 && n.Borrow<1e-7)){
                    // Start with real straight-channel layouts. A failed
                    // candidate goes through exactly the same physical gates
                    // as the shared tower panels below.
                    foreach(int width in Layout.MatrixWidths(sub,setup).Take(2))
                        yield return new Panel{Matrix=true,Width=width,Depth=layers,Mode=Layout.FlowFold};
                }
                bool tall=whole && count>1 && layers>1 && stages>1;
                if(tall){
                    // At a bus end, keep a socket for each feed and export.
                    // Budget a flat lead at either end when widening rows.
                    // A second direction weights the whole tower approach,
                    // so dense panels can trade width for fewer short runs.
                    int traffic=Math.Max(1,cargo-1);
                    int square=Math.Max(1,(int)Math.Sqrt(count));
                    int paired=(count+1)/2;
                    // A two-sided row needs a full bank of ports at each
                    // end. Test both orientations of that bank, then the
                    // single-ended and flush forms. The annealing sequence
                    // depends only on the physical shape and traffic.
                    foreach(var shape in new[]{
                        new{Lead=ports+1,Stack=paired,Phase=2*ports-1,Wide=false,Pass=9},
                        new{Lead=2*ports,Stack=square,Phase=4*ports-1,Wide=false,Pass=9},
                        new{Lead=2*ports,Stack=depths[1],Phase=ports,Wide=true,Pass=9},
                        new{Lead=ports,Stack=layers,Phase=ports+1,Wide=true,Pass=9},
                        new{Lead=0,Stack=layers,Phase=ports+1,Wide=true,Pass=9},
                        new{Lead=0,Stack=square,Phase=2*ports-1,Wide=true,Pass=9},
                        new{Lead=ports+2,Stack=depths[0],Phase=4*ports,Wide=false,Pass=5},
                        new{Lead=ports+2,Stack=layers,Phase=2*ports-1,Wide=false,Pass=5},
                        new{Lead=2*ports+1,Stack=layers,Phase=ports+1,Wide=false,Pass=9}}){
                        int width=Math.Max(9,span+shape.Lead);
                        if(setup.RowSpan>=12)width=Math.Min(setup.RowSpan,width);
                        bool costed=shape.Lead==2*ports+1;
                        int seed=costed?stages*width:width*width+stages;
                        yield return new Panel{Width=width,Depth=Math.Min(layers,shape.Stack),Mode=4,
                            Seed=seed+traffic*shape.Phase,Follow=true,Pass=shape.Pass,
                            Wide=shape.Wide,Budgeted=costed};
                    }
                }
                var seen=new HashSet<string>();
                int passes=tall?2:1;
                for(int bridge=0;bridge<passes;bridge++){
                    int admitted=0;
                    // Vary the lead, row width and orientation together.
                    // On a tight budget the third plane is available only
                    // to joint shelves after all two-plane attempts fail.
                    foreach(int shift in new[]{3,-1,-3,1,5,7})
                    foreach(int family in new[]{2,0,1})
                    foreach(int side in new[]{0,1}){
                        if(admitted>=(tall?tries*3:tries))break;
                        bool wide=heated && (shift==-1 && side==1 || shift==3 && family==2 && side==0 && bridge==0);
                        int width=Math.Max(9,span+shift);
                        if(setup.RowSpan>=12)width=Math.Min(setup.RowSpan,width);
                        int phase=2*family+side;
                        int seed=width*width+stages+Math.Max(1,cargo-1)*phase;
                        int depth=depths[family];
                        string key=seed+"/"+width+"/"+depth+"/"+bridge;
                        if(!seen.Add(key))continue;
                        admitted++;
                        yield return new Panel{Width=width,Depth=depth,Mode=4,Seed=seed,
                            Overflow=bridge!=0,Wide=wide,Tight=shift<0 && !wide,
                            Follow=shift!=1,Pass=shift%4==1 || shift%4==-3?5:9};
                    }
                    if(bridge==0 && tries>=4){
                        yield return new Panel{Mode=4,Depth=layers,Pass=6};
                        yield return new Panel{Mode=0,Depth=layers};
                    }
                }
            }

            // A merged page keeps the spare machines its modules had. It must
            // not ask for more of them than those did.
            Dictionary<int,double> Spares(){
                return plan.Spares==null ? null : plan.Spares.ToDictionary(p=>p.Key,
                    p=>Math.Min(p.Value,PlantBalance.At(original.Capacity,p.Key)));
            }

            // Use the actual material net of the selected recipe graph. Only
            // residual products cross a cut. Never synthesize a partial batch
            // by adding a second demand for an intermediate consumed locally.
            ModulePage Combine(int start,int end,int tries){
                bool whole=start==0 && end==pages.Count;
                var old=pages.GetRange(start,end-start);
                int area=old.Sum(p=>p.Pick.Area*p.Copies);
                int towers=old.Sum(p=>p.Pick.Docks*p.Copies);
                var sub=whole&&lean?plan.Lean():plan;
                if(sub==null)return null;
                var group=whole?sub.Steps.ToArray():old.SelectMany(p=>p.Group).ToArray();
                // A physical lower bound, independent of machine/step counts.
                // A demand-only whole graph means the machine allocation
                // already exceeded this paste budget. Its subgraphs can
                // still be allocated independently below.
                if(whole && group.Any(n=>n.Machines.Count==0))return null;
                if(group.Sum(n=>n.Machines.Count)>cap)return null;
                var setup=Settings(whole);
                if(!whole){
                    setup.RecipeIds=group.ToDictionary(n=>n.Id,n=>n.Recipe.Id);
                    HashSet<int> inputs;
                    setup.Rates=ModuleRates(group,1,out inputs);
                    if(setup.Rates.Count==0)return null;
                    sub=new SupplyChain(plan.Data,setup,k=>group.First(n=>n.Recipe.Type==k).Kind,
                        setup.Rates.Keys.ToDictionary(id=>id,id=>1),setup.Rates.Values.First(),inputs,new PlantBalance(),false,false,
                        lean?new Dictionary<int,double>():Spares());
                    if(sub.Steps.Count()!=group.Length || group.Any(n=>!sub.Nodes.ContainsKey(n.Id) ||
                        sub.Nodes[n.Id].Recipe!=n.Recipe || Math.Abs(sub.Nodes[n.Id].Rate-n.Rate)>1e-5))return null;
                }
                var exports=whole?new Dictionary<int,double>{{model.Product,model.PerMinute}}:setup.Rates;
                int spare=original.Area/4-reserved;
                int allowance=area+(balancedCut?Math.Min(Math.Max(200,area/2),spare):spare);
                int slots=setup.Dock==1||setup.DockWarper?4:5;
                int cargo=exports.Count+sub.Active.Count(n=>n.Recipe==null&&n.Import>0&&
                    (setup.Inlets==null||InletPolicy.TowerFeed(setup,n.Id)));
                bool heated=group.Any(n=>setup.Applies(n.Recipe));
                if(heated)cargo++;
                // Double-output processes may add further residuals. The
                // station bank is fitted to actual lanes after expansion.
                int maxTowers=whole?towers-1:towers;
                bool canTrade=requested.Dock==0 && slots==4 && !setup.DockWarper &&
                    setup.Unlocked(GameIds.ILS) && (cargo+4)/5<(cargo+3)/4;
                if(cargo>(canTrade?5:slots)*maxTowers)return null;
                int physical=sub.Steps.Sum(n=>n.Machines.Count*(n.Kind==2?1:n.Recipe.In.Length+2));
                if(physical>cap)return null;
                // The rows are as wide as the machines that are left ask for.
                double share=sub==plan?1:(double)sub.Steps.Sum(n=>n.Machines.Count)/old.Sum(p=>p.Copies*p.Pick.Units.Sum(u=>u.Value.Count));
                int span=(int)Math.Round(Math.Sqrt(area*Math.Min(1,share))*(heated?.42:.81));
                int i=0;
                ModulePage best=null;
                foreach(var panel in Panels(sub,setup,whole,heated,span,cargo,tries)){
                    if(stop())throw new OperationCanceledException();
                    if(!whole && i>=tries)break;
                    var trial=setup.Fresh();
                    trial.LabDepth=panel.Depth;
                    if(canTrade && (cargo>slots*maxTowers || i==tries-1))trial.Dock=2;
                    i++;
                    int capacity=trial.Dock==1 || trial.DockWarper?4:5;
                    int minTowers=(cargo+capacity-1)/capacity;
                    trial.Shelves=panel.Mode;
                    var input=panel.Seed==0?null:
                        new Layout.JointInput(panel.Seed,panel.Width,panel.Follow,stop){
                            WideEnds=panel.Wide,TightEnds=panel.Tight,Budgeted=panel.Budgeted};
                    Tested++;
                    try{
                        ChainSheets pick;
                        if(panel.Matrix)pick=MatrixBuild(sub,trial,panel.Width,panel.Mode);
                        else using(input==null?null:Layout.BeginJointRouting(panel.Overflow,stop))
                            pick=AssembleOne(sub,trial.Fresh(),false,true,null,true,null,panel.Pass,
                                allowance,cap,RowFit.Slide,input);
                        var bp=pick.Layouts.Pages.Single();
                        if(pick.Docks<1 || pick.Docks>maxTowers || pick.Docks>minTowers+1 ||
                            !pick.IntakeNetwork || !pick.TowerOut || !FitsPage(bp,trial) ||
                            pick.Area>allowance || !Layout.NoLargeYard(bp) ||
                            !Layout.PasteClearance(bp) || !trial.Narrow && Layout.CompactTowers(bp) ||
                            !ModuleOutputs(bp).SetEquals(exports.Keys.Concat(pick.Surplus.Keys)) ||
                            pick.TransportBound<.999999 || pick.Units.Any(p=>!original.Units.ContainsKey(p.Key) ||
                            p.Value.Count>original.Units[p.Key].Count) || pick.Power>old.Sum(p=>p.Pick.Power*p.Copies)+1e-6 ||
                            pick.TotalMW>old.Sum(p=>p.Pick.TotalMW*p.Copies)+1e-6){
                            Skip("面积、塔距、功耗或供需不合格");continue;
                        }
                        pick.Layouts.Pages[0]=RoundTripModule(bp,false,trial.Inlets);
                        Forecasts++;
                        pick.Trial=pick.ForecastLine(sub,trial,stop,false,true);
                        if(!AutoPlan.Verified(pick) || !whole && !Delivers(pick,sub,group,exports,1)){
                            Skip("满供未达标");continue;
                        }
                        if(whole){
                            if(!Accept(pick,trial,sub))continue;
                        }else{
                            Forecasts++;
                            if(!ModuleFed(pick,sub,trial,exports,stop)){Skip("分区限量供料不足");continue;}
                        }
                        var option=new ModulePage{Group=group,Sub=sub,Setup=trial,Pick=pick,Copies=1,
                            Exports=exports,Missing=pick.Missing};
                        if(whole)return option;
                        // An oversized subpage can exhaust the global area
                        // allowance. Spend only the remaining local probes
                        // on a tighter replacement before fixing this cut.
                        if(best==null || pick.Area<best.Pick.Area && pick.Docks<=best.Pick.Docks &&
                            !LosesReadyBuild(original.Missing,pick.Missing) &&
                            pick.Power<=best.Pick.Power+1e-6 && pick.TotalMW<=best.Pick.TotalMW+1e-6 &&
                            pick.Parts<=old.Sum(p=>p.Pick.Parts*p.Copies))best=option;
                        if(best.Pick.Area<=area)return best;
                    }catch(InvalidDataException ex){Skip(ex.Message);}
                    catch(InvalidOperationException ex){Skip(ex.Message);}
                }
                return best;
            }

            static bool SameRates(Dictionary<int,double> before,Dictionary<int,double> after){
                return before.Count==after.Count && before.All(p=>after.ContainsKey(p.Key) &&
                    Math.Abs(after[p.Key]-p.Value)<=1e-6);
            }
            bool Accept(ChainSheets next,Stock equipment,SupplyChain chain=null){
                if(chain==null)chain=plan;
                if(next.Level.Count>=original.Level.Count || next.Docks>=original.Docks ||
                    LosesReadyBuild(original.Missing,next.Missing) ||
                    next.Constraints.Count-next.towerStockNotes>original.Constraints.Count-original.towerStockNotes ||
                    next.Power>original.Power+1e-6 || next.TotalMW>original.TotalMW+1e-6 ||
                    next.Drug!=original.Drug || Math.Abs(next.Bottles-original.Bottles)>1e-6 ||
                    !Layout.WithinPageBudget(original.Area,next.Area) || !SameRates(original.NetInlets,next.NetInlets) ||
                    !SameRates(original.Surplus,next.Surplus) || !SameRates(original.Reuse,next.Reuse) ||
                    next.Units.Count!=original.Units.Count || next.Units.Any(p=>!original.Units.ContainsKey(p.Key) ||
                    p.Value.Count>original.Units[p.Key].Count ||
                    (plan.ModuleTargets!=null && p.Value.Count<original.Units[p.Key].Count)) ||
                    (plan.ModuleTargets!=null && original.Capacity.Any(p=>PlantBalance.At(next.Capacity,p.Key)+1e-6<p.Value)) ||
                    !AutoPlan.Verified(next) || PlantBalance.At(next.Trial.Rate,model.Product)<model.PerMinute*FlowResult.Target ||
                    next.Layouts.Pages.Any(p=>!FitsPage(p,requested)))return false;
                next.Raw=RawValuation.Total(plan.Data,next.NetInlets);
                if(original.Raw>0 && next.Raw>original.Raw+1e-6)return false;
                if(next.Single){
                    // Uncapped imports may saturate a route which passed
                    // at exact net input. Verify the exported graph again
                    // with no external throttle over the full horizon.
                    Forecasts++;
                    var full=next.ForecastModuleSample(chain,equipment,new Dictionary<int,double>(),stop,false);
                    if(full.Seconds!=SupplyWindow || !AutoPlan.Safe(full) || full.SideBlocked!=0 ||
                        PlantBalance.At(full.Rate,model.Product)+1e-6<model.PerMinute){
                        Skip("六小时满供未达标");return false;
                    }
                }
                int primary=feed.OrderByDescending(p=>p.Value).ThenBy(p=>p.Key).Select(p=>p.Key).FirstOrDefault();
                for(int scenario=0;scenario<=(feed.Count<2?1:2);scenario++){
                    var limits=feed.ToDictionary(p=>p.Key,p=>p.Value*(scenario==2 || scenario==1&&p.Key==primary?.5:1));
                    Forecasts++;
                    var trial=next.Modular?
                        next.ForecastModuleSupply(plan,equipment,limits,stop,SupplyWindow,SupplyWindow/2,null,samples):
                        next.ForecastModuleSample(chain,equipment,limits,stop,false);
                    double rate=PlantBalance.At(trial.Rate,model.Product);
                    if(next.Single && (trial.Seconds!=SupplyWindow || trial.SideBlocked!=0 ||
                        rate+1e-6<model.PerMinute*(scenario==0?1:.5))){
                        Skip("六小时供料场景 "+scenario+" 未达标 "+rate);return false;
                    }
                    if(scenario==0){
                        if(!AutoPlan.Safe(trial)||trial.SideBlocked>0||rate<model.PerMinute*FlowResult.Target){
                            Skip("六小时实供未达标");return false;
                        }
                    }else{
                        if(!reference.ContainsKey(scenario)){
                            Forecasts++;
                            var prior=original.ForecastModuleSupply(plan,requested,limits,stop,SupplyWindow,SupplyWindow/2,null,samples);
                            reference[scenario]=PlantBalance.At(prior.Rate,model.Product);
                        }
                        // The reserve also gets a few more products out of half
                        // the ore. That is no reason to keep all the towers.
                        double least=reference[scenario]-(lean?model.PerMinute*.06:0);
                        if(rate+1e-6<least || rate>=model.PerMinute*.999)return false;
                    }
                }
                next.PackedSupply=true;
                next.ModulesBeforePlacement=original;
                // Keep search-only flags and page-local stock callbacks out of
                // subsequent edits, cache keys and the alternative construction.
                next.PageEquipment=requested.Fresh();
                next.PageEquipment.Dock=equipment.Dock;
                next.PageEquipment.BeltTier=equipment.BeltTier;
                next.PageEquipment.ArmTier=equipment.ArmTier;
                return true;
            }

            // Score cuts on the verified dependency order. Penalize
            // inter-page transfers and the slots they occupy. The second
            // pass gives more weight to balancing the page sizes.
            int Cut(int first,int end){
                int split=first+1;
                double cost=double.PositiveInfinity;
                int total=0,left=0;
                for(int i=first;i<end;i++)total+=pages[i].Pick.Parts*pages[i].Copies;
                var shipped=new Dictionary<int,double>();
                var needed=new Dictionary<int,double>();
                for(int i=first;i<end;i++)
                    foreach(var p in pages[i].Pick.NetInlets)Plan.Add(needed,p.Key,p.Value*pages[i].Copies);
                for(int i=first;i<end-1;i++){
                    var page=pages[i];
                    left+=page.Pick.Parts*page.Copies;
                    foreach(var p in page.Exports.Concat(page.Pick.Surplus))Plan.Add(shipped,p.Key,p.Value*page.Copies);
                    foreach(var p in page.Pick.NetInlets)Plan.Add(needed,p.Key,-p.Value*page.Copies);
                    double transfer=0;
                    foreach(var p in shipped){
                        double rate=Math.Min(p.Value,PlantBalance.At(needed,p.Key));
                        if(rate>1e-6)transfer+=rate+100;
                    }
                    double score=transfer+(balancedCut?2.25:.45)*Math.Abs(total-2*left)+Math.Max(0,Math.Max(left,total-left)-cap);
                    if(score<cost){cost=score;split=i+1;}
                }
                return split;
            }
            ModulePage Attempt(int first,int end,int tries){
                try{return Combine(first,end,tries);}
                catch(InvalidOperationException e){Skip(e.Message);}
                catch(InvalidDataException e){Skip(e.Message);}
                return null;
            }
            void Split(List<ModulePage> result,int first,int end){
                if(stop())throw new OperationCanceledException();
                if(end-first<=1 || Tested>=budget){
                    result.AddRange(pages.GetRange(first,end-first));return;
                }
                // Skip a wasteful sub-probe when several cuts are inevitable.
                int pieces=0;
                for(int i=first;i<end;i++)pieces+=pages[i].Pick.Parts*pages[i].Copies;
                if(pieces<=cap){
                    var page=Attempt(first,end,Math.Min(4,budget-Tested));
                    if(page!=null){
                        for(int i=first;i<end;i++)reserved-=pages[i].Pick.Area*pages[i].Copies;
                        reserved+=page.Pick.Area;
                        result.Add(page);return;
                    }
                }
                int cut=Cut(first,end);
                Split(result,first,cut);Split(result,cut,end);
            }
            ChainSheets CheckPartition(List<ModulePage> partition){
                if(partition.Sum(p=>p.Copies)>=original.Level.Count ||
                    partition.Sum(p=>p.Pick.Docks*p.Copies)>=original.Docks)return null;
                try{
                    Stock chosen;
                    var next=AssembleModules(plan,requested,stop,out chosen,true,original,false,null,null,partition);
                    if(!Accept(next,chosen))return null;
                    try{
                        var regions=next.PlaceRegions(requested,model.Product,stop,original.Area);
                        if(regions!=next && Accept(regions,chosen))return regions;
                    }catch(InvalidOperationException e){Skip(e.Message);}
                    catch(InvalidDataException e){Skip(e.Message);}
                    return next;
                }catch(InvalidOperationException e){Skip(e.Message);}
                catch(InvalidDataException e){Skip(e.Message);}
                return null;
            }
            // The pages it found are without the spare machines of the plan.
            internal bool Bare;
            internal ChainSheets Run(){
                // Spare machines may be what does not fit. A sheet without
                // them saves more towers than it loses.
                int ways=plan.Spares==null?1:2,best=int.MaxValue;
                // All ways at once. The first that works in this order counts,
                // and the ones behind it stop.
                var searches=new PageSearch[pages.Count<3?ways:2*ways];
                var found=Workers.Map(searches.Length,i=>{
                    Func<bool> late=()=>stop()||System.Threading.Volatile.Read(ref best)<i;
                    if(late())return null;
                    var part=searches[i]=new PageSearch(original,model,late){samples=samples,lean=i%ways!=0};
                    ChainSheets pick=null;
                    try{
                        if(i<ways){
                            var full=part.Attempt(0,pages.Count,6);
                            if(full!=null)pick=full.Pick;
                        }else pick=part.Partitioned();
                    }catch(OperationCanceledException){if(stop())throw;return null;}
                    if(pick==null||pick==original)return null;
                    lock(searches)best=Math.Min(best,i);
                    return pick;
                });
                foreach(var part in searches.Where(x=>x!=null)){Tested+=part.Tested;Forecasts+=part.Forecasts;}
                Bare=best<found.Length && best%ways!=0;
                return best<found.Length?found[best]:original;
            }
            ChainSheets Partitioned(){
                // Whole-page routing attempts do not consume the separate
                // partition budget. Otherwise a tall graph that exceeds the
                // paste cap would never even have its regions evaluated.
                budget=Tested+PrimaryBudget;
                int lowFlow=Cut(0,pages.Count);
                for(int pass=0;pass<2;pass++){
                    // The cheapest material cut may peel off a single
                    // small step at a time. Spend a bounded second pass
                    // on more evenly sized panels if that did not work.
                    balancedCut=pass>0;
                    if(balancedCut)budget=Tested+RetryBudget;
                    reserved=0;
                    int cut=balancedCut?Cut(0,pages.Count):lowFlow;
                    if(balancedCut && cut==lowFlow)break;
                    var partition=new List<ModulePage>();
                    Split(partition,0,cut);
                    Split(partition,cut,pages.Count);
                    var next=CheckPartition(partition);
                    if(next!=null)return next;
                    if(balancedCut && partition.Count>1 && partition.Count<pages.Count){
                        // A locally sound joint supplier may starve one
                        // consumer when inputs are rationed. Reopen the
                        // first changed group and test the remaining cuts.
                        int first=0;
                        while(first<partition.Count && pages[first]==partition[first])first++;
                        if(first==partition.Count)continue;
                        var replaced=partition[first];
                        int last=first,steps=0;
                        while(last<pages.Count && steps<replaced.Group.Length)steps+=pages[last++].Group.Length;
                        partition.RemoveAt(first);
                        partition.InsertRange(first,pages.GetRange(first,last-first));
                        next=CheckPartition(partition);
                        if(next!=null)return next;
                    }
                }
                return original;
            }
        }
    }
}
