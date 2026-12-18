using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    public sealed partial class ChainSheets {
        // Only independent conveyor copies have a separate logical layout.
        // Rebuilt pages are simulated, wired and saved as the actual new graph.
        internal ChainSheets LogicalPages {get{return pasteOf==null?this:ModulesBeforePlacement;}}
        internal bool ReducedPages {get{return ModulesBeforePlacement!=null;}}
        internal Stock PageEquipment;

        internal ChainSheets ReducePages(AutoPlan model,Func<bool> stop,ref int tested,ref int forecasts){
            if(stop())throw new OperationCanceledException();
            var s=model.Stock;
            if(!Modular || ReducedPages || model.Chain==null || !AutoPlan.Verified(this) ||
                moduleChecks.Sum(m=>m.Copies)!=Level.Count)return this;
            if(BeltCopies)return PlaceModules(s,model.Product,stop);
            if(s.PreferHistory || s.KeepOrder || s.KeepLanes || s.DockSide!=0 ||
                s.Outlet!=0 || s.Feed!=0 || s.Routing>1 || !MaySplit(s))return this;
            var search=new PageSearch(this,model,stop);
            var result=search.Run();
            tested+=search.Tested;
            forecasts+=search.Forecasts;
            return result;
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
            readonly ModuleSamples samples=new ModuleSamples();
            readonly Dictionary<int,double> reference=new Dictionary<int,double>();
            internal int Tested,Forecasts;
            int reserved;
            bool balancedCut;
            const int PrimaryBudget=34,RetryBudget=16;
            int budget=PrimaryBudget;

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
                trial.ArmTier=ModuleTiers(trial,Stock.Arms,trial.ArmTier).First();
                trial.BeltTier=ModuleTiers(trial,Stock.Belts,trial.BeltTier).First();
                trial.Limit=cap;
                trial.WestBank=true;
                trial.ShortDock=true;
                return trial;
            }

            // Use the actual material net of the selected recipe graph. Only
            // residual products cross a cut. Never synthesize a partial batch
            // by adding a second demand for an intermediate consumed locally.
            ModulePage Combine(int start,int end,int tries){
                bool whole=start==0 && end==pages.Count;
                var old=pages.GetRange(start,end-start);
                int area=old.Sum(p=>p.Pick.Area*p.Copies);
                int towers=old.Sum(p=>p.Pick.Docks*p.Copies);
                var sub=plan;
                var group=whole?plan.Steps.ToArray():old.SelectMany(p=>p.Group).ToArray();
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
                        setup.Rates.Keys.ToDictionary(id=>id,id=>1),setup.Rates.Values.First(),inputs,new PlantBalance(),false);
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
                int span=(int)Math.Round(Math.Sqrt(area)*(heated?.42:.81));
                for(int i=0;i<tries;i++){
                    if(stop())throw new OperationCanceledException();
                    var trial=setup.Fresh();
                    if(canTrade && (cargo>slots*maxTowers || i==tries-1))trial.Dock=2;
                    int capacity=trial.Dock==1 || trial.DockWarper?4:5;
                    int minTowers=(cargo+capacity-1)/capacity;
                    Layout.JointInput input=null;
                    int refine=0;
                    // Retry wide dependency graphs with folded panels and a
                    // shared coating gate. Seeds are deterministic search starts,
                    // shared by all products, independent of recipe or item IDs.
                    if(i<2 || i>=4){
                        int width=i==0?span:i==1?span+2:i==4?span*7/6:span*3/4;
                        if(trial.RowSpan>=12)width=Math.Min(trial.RowSpan,width);
                        trial.Shelves=i==5?3:4;
                        refine=i==0 || i==4?5:9;
                        input=new Layout.JointInput(i==0?2321:i==1?1478:i==4?17:53,Math.Max(9,width),i<=1,stop);
                    }else{
                        trial.Shelves=i==2?4:0;
                        refine=i==2?6:0;
                    }
                    Tested++;
                    try{
                        var pick=AssembleOne(sub,trial.Fresh(),false,true,null,true,null,refine,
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
                        if(!AutoPlan.Verified(pick) || !whole && group.Any(n=>
                            PlantBalance.At(pick.Trial.Delivered,n.Id)<n.Rate*FlowResult.Target)){
                            Skip("满供未达标");continue;
                        }
                        if(whole){
                            if(!Accept(pick,trial))continue;
                        }else{
                            Forecasts++;
                            if(!ModuleFed(pick,sub,trial,exports,stop)){Skip("分区限量供料不足");continue;}
                        }
                        return new ModulePage{Group=group,Sub=sub,Setup=trial,Pick=pick,Copies=1,
                            Exports=exports,Missing=pick.Missing};
                    }catch(InvalidDataException ex){Skip(ex.Message);}
                    catch(InvalidOperationException ex){Skip(ex.Message);}
                }
                return null;
            }

            static bool SameRates(Dictionary<int,double> before,Dictionary<int,double> after){
                return before.Count==after.Count && before.All(p=>after.ContainsKey(p.Key) &&
                    Math.Abs(after[p.Key]-p.Value)<=1e-6);
            }
            bool Accept(ChainSheets next,Stock equipment){
                if(next.Level.Count>=original.Level.Count || next.Docks>=original.Docks ||
                    next.Missing>original.Missing || next.Constraints.Count>original.Constraints.Count ||
                    next.Power>original.Power+1e-6 || next.TotalMW>original.TotalMW+1e-6 ||
                    next.Drug!=original.Drug || Math.Abs(next.Bottles-original.Bottles)>1e-6 ||
                    !Layout.WithinPageBudget(original.Area,next.Area) || !SameRates(original.NetInlets,next.NetInlets) ||
                    !SameRates(original.Surplus,next.Surplus) || !SameRates(original.Reuse,next.Reuse) ||
                    next.Units.Count!=original.Units.Count || next.Units.Any(p=>!original.Units.ContainsKey(p.Key) ||
                    p.Value.Count>original.Units[p.Key].Count) ||
                    !AutoPlan.Verified(next) || PlantBalance.At(next.Trial.Rate,model.Product)<model.PerMinute*FlowResult.Target ||
                    next.Layouts.Pages.Any(p=>!FitsPage(p,requested)))return false;
                next.Raw=RawValuation.Total(plan.Data,next.NetInlets);
                if(original.Raw>0 && next.Raw>original.Raw+1e-6)return false;
                int primary=feed.OrderByDescending(p=>p.Value).ThenBy(p=>p.Key).Select(p=>p.Key).FirstOrDefault();
                for(int scenario=0;scenario<=(feed.Count<2?1:2);scenario++){
                    var limits=feed.ToDictionary(p=>p.Key,p=>p.Value*(scenario==2 || scenario==1&&p.Key==primary?.5:1));
                    Forecasts++;
                    var trial=next.Modular?
                        next.ForecastModuleSupply(plan,equipment,limits,stop,SupplyWindow,SupplyWindow/2,null,samples):
                        next.ForecastSupply(plan,equipment,limits,stop,SupplyWindow,false,SupplyWindow/2);
                    double rate=PlantBalance.At(trial.Rate,model.Product);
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
                        if(rate+1e-6<reference[scenario] || rate>=model.PerMinute*.999)return false;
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
                    if(Accept(next,chosen))return next;
                }catch(InvalidOperationException e){Skip(e.Message);}
                catch(InvalidDataException e){Skip(e.Message);}
                return null;
            }
            internal ChainSheets Run(){
                var full=Attempt(0,pages.Count,6);
                if(full!=null)return full.Pick;
                if(pages.Count<3)return original;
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
