using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    public sealed partial class ChainSheets {
        internal bool Modular {get{return Grouped || Layouts.Strips.Count>1&&Layouts.Strips.All(row=>row.Form==7);}}
        internal bool BeltCopies {get{return Modular&&!TowerIn&&!TowerOut;}}
        internal int ModuleTrials,ModuleCandidates;
        internal int LargestPage {get{return Layouts.Pages.Max(bp=>bp.buildings.Length);}}
        internal readonly Dictionary<int,double> ExternalRates=new Dictionary<int,double>();
        internal Dictionary<int,double> NetInlets {get{return Modular?ExternalRates:Layouts.Strips.Single().InputRates;}}
        static bool CanPartition(Stock s){
            return s.Factory&&s.Single&&!s.IntegratedMall&&!s.Fractionate&&s.LoopRecipe==0;
        }
        internal static bool MaySplit(Stock s){
            return CanPartition(s)&&!s.Closed&&(s.Dock!=2&&s.Unlocked(GameIds.PLS)||s.Dock!=1&&s.Unlocked(GameIds.ILS));
        }
        internal static bool MayRepeat(Stock s){
            return CanPartition(s)&&!s.Closed&&s.Dock==0&&!s.Unlocked(GameIds.PLS)&&!s.Unlocked(GameIds.ILS);
        }
        internal static bool FitsPage(BlueprintData bp,Stock s){
            return WithinLimits(bp,s)&&HasPlace(bp,s);
        }
        static bool WithinLimits(BlueprintData bp,Stock s){
            return bp.buildings.Length<=LayoutLimits.SheetParts&&(s.Limit<=0||bp.buildings.Length<=s.Limit)&&bp.dragBoxSize_y<=156&&
                (s.SiteWidth<=0||bp.dragBoxSize_x<=s.SiteWidth)&&(s.SiteHeight<=0||bp.dragBoxSize_y<=s.SiteHeight);
        }
        // Cells narrow on both sides of the equator as well. A high page may
        // have no row there where all of its plants and towers are far enough
        // apart, or a belt may pass too close to a tower on every row.
        static bool HasPlace(BlueprintData bp,Stock s){return LatitudeFit.Fits(bp,SheetZone(s));}
        sealed class Place {
            internal readonly LatitudeZone Zone;
            readonly BlueprintBuilding[][] parts;
            readonly int[] widths,heights;
            internal readonly string[] Centres;
            internal readonly bool Found;
            internal Place(List<BlueprintData> pages,LatitudeZone zone){
                Zone=zone;
                parts=pages.Select(bp=>bp.buildings).ToArray();
                widths=pages.Select(bp=>bp.dragBoxSize_x).ToArray();
                heights=pages.Select(bp=>bp.dragBoxSize_y).ToArray();
                Centres=new string[pages.Count];
                for(int i=0;i<pages.Count;i++){
                    if(heights[i]>zone.Rows)return;
                    var fit=new LatitudeFit(pages[i],false,zone.Segments);
                    if(!fit.Fits(zone))return;
                    Centres[i]=Layout.RecommendedCentre(fit,zone);
                }
                Found=true;
            }
            internal bool Matches(List<BlueprintData> pages,LatitudeZone zone){
                if(Zone!=zone||pages.Count!=parts.Length)return false;
                for(int i=0;i<parts.Length;i++)
                    if(parts[i]!=pages[i].buildings||widths[i]!=pages[i].dragBoxSize_x||heights[i]!=pages[i].dragBoxSize_y)return false;
                return true;
            }
        }
        Place place;
        // Finished sheets are judged again whenever the player moves a weight
        // or starts to build. Measuring a large one on the ground takes a few
        // tenths of a second, so the sheets and their copies keep the answer.
        internal bool FitsSite(Stock s){
            var pages=Layouts.Pages;
            if(!pages.All(bp=>WithinLimits(bp,s)))return false;
            var zone=SheetZone(s);var known=place;
            if(known==null||!known.Matches(pages,zone))place=known=new Place(pages,zone);
            return known.Found;
        }
        internal void DescribeSite(Stock stock){
            if(!FitsSite(stock))return;
            var known=place;
            for(int i=0;i<Layouts.Pages.Count;i++)Layout.DescribeCentre(Layouts.Pages[i],known.Zone,known.Centres[i]);
        }
        internal string SuggestedCentre(int index){
            var known=place;
            if(known==null||!known.Found||!known.Matches(Layouts.Pages,known.Zone))return null;
            return known.Centres[index];
        }
        // A page exports only the part of each stage not consumed on this page.
        // Preserve the global recipes, including explicit secondary products.
        internal sealed class ModulePage {
            internal ChainSheets Pick;
            internal Dictionary<int,double> Exports;
            internal Need[] Group;
            internal int Missing;
            internal SupplyChain Sub;
            internal Stock Setup;
            internal int Copies;
        }

        // Keep one subplan per group for end-to-end supply checks. A group
        // consists of identical serialized copies, each with its own inlets.
        readonly List<ModulePage> moduleChecks=new List<ModulePage>();

        // Owned by one cold Front.Pack. Only unchanged, frozen tower pages
        // can be shared across the packing, retry and refinement trials.
        // Never attach observations to a blueprint, cached front or stock.
        internal sealed class ModuleSamples {
            sealed class Observation {
                readonly SupplyChain plan;
                readonly BlueprintData blueprint;
                readonly KeyValuePair<int,double>[] limits;
                readonly bool limitExports,bidirectional;
                readonly int input,output,legacy;
                internal readonly FlowResult Flow;

                internal Observation(SupplyChain sub,BlueprintData bp,Stock stock,
                    Dictionary<int,double> cap,bool limited,FlowResult flow){
                    plan=sub;blueprint=bp;limits=cap.ToArray();limitExports=limited;
                    input=stock.StackInput;output=stock.StackOutput;
                    legacy=stock.LegacyStack;bidirectional=stock.Bidirectional;
                    Flow=flow;
                }

                internal bool Matches(SupplyChain sub,BlueprintData bp,Stock stock,
                    Dictionary<int,double> cap,bool limited){
                    if(plan!=sub||blueprint!=bp||limitExports!=limited||input!=stock.StackInput||
                        output!=stock.StackOutput||legacy!=stock.LegacyStack||
                        bidirectional!=stock.Bidirectional||limits.Length!=cap.Count)return false;
                    foreach(var p in limits){
                        double rate;
                        if(!cap.TryGetValue(p.Key,out rate)||
                            BitConverter.DoubleToInt64Bits(rate)!=BitConverter.DoubleToInt64Bits(p.Value))return false;
                    }
                    return true;
                }
            }
            readonly Dictionary<ChainSheets,Observation> rows=new Dictionary<ChainSheets,Observation>();
            // Only identical frozen pairs from this cold pack can reuse a
            // negative placement. A changed page or cap is a new trial.
            readonly HashSet<Tuple<SupplyChain,ModulePage,ModulePage,int>> emptyPairs=
                new HashSet<Tuple<SupplyChain,ModulePage,ModulePage,int>>();
            readonly Dictionary<Tuple<ModulePage,bool>,ChainSheets> polished=
                new Dictionary<Tuple<ModulePage,bool>,ChainSheets>();
            // Several plans are finished side by side and share these notes.
            // Every note is what a new trial would give, so the only thing
            // that can differ is who does the work.
            internal bool Empty(Tuple<SupplyChain,ModulePage,ModulePage,int> pair){lock(rows)return emptyPairs.Contains(pair);}
            internal void AddEmpty(Tuple<SupplyChain,ModulePage,ModulePage,int> pair){lock(rows)emptyPairs.Add(pair);}
            internal bool TryPolished(Tuple<ModulePage,bool> key,out ChainSheets page){lock(rows)return polished.TryGetValue(key,out page);}
            internal ChainSheets AddPolished(Tuple<ModulePage,bool> key,ChainSheets page){
                lock(rows){
                    ChainSheets first;
                    if(polished.TryGetValue(key,out first))return first;
                    if(polished.Count<256)polished.Add(key,page);
                    return page;
                }
            }
            internal int Hits {get;private set;}

            // A tower module has neither courier trips nor storage bins.
            // Its belt stack is in the immutable blueprint. Only the four
            // sorter research fields below come from the stock snapshot.
            internal FlowResult Measure(ChainSheets pick,SupplyChain sub,Stock stock,
                Dictionary<int,double> cap,Func<bool> stop,bool limited){
                var bp=pick.Layouts.Pages[0];
                Observation old;
                lock(rows)if(rows.TryGetValue(pick,out old)&&old.Matches(sub,bp,stock,cap,limited)){
                    Hits++;
                    return old.Flow;
                }
                var flow=pick.ForecastModuleSample(sub,stock,cap,stop,limited);
                lock(rows)if(old!=null||rows.Count<256)
                    rows[pick]=new Observation(sub,bp,stock,cap,limited,flow);
                return flow;
            }
        }

        static void UpdateTransfers(Dictionary<int,double> budget,Dictionary<int,double> target,
            Dictionary<int,double> previous,Dictionary<int,double> measured,int copies){
            foreach(var item in target){
                double before=previous==null?item.Value:Math.Min(item.Value,PlantBalance.At(previous,item.Key));
                double after=Math.Min(item.Value,PlantBalance.At(measured,item.Key));
                Plan.Add(budget,item.Key,(after-before)*copies);
            }
        }

        internal FlowResult ForecastModuleSupply(SupplyChain plan,Stock inventory,
            IDictionary<int,double> supplyPerMinute,Func<bool> cancel=null,int duration=0,int sampleSeconds=0,
            ISet<int> rejected=null,ModuleSamples samples=null){
            if(!Modular||moduleChecks.Sum(page=>page.Copies)!=LogicalPages.Layouts.Pages.Count)
                throw new InvalidOperationException("需要完整的拆页产线");
            if(supplyPerMinute==null)throw new ArgumentNullException("supplyPerMinute");
            var budget=plan.Active.Where(n=>n.Recipe==null&&n.Import>0).ToDictionary(n=>n.Id,n=>n.Import);
            var extra=new Dictionary<int,double>();
            foreach(var item in supplyPerMinute){
                if(!budget.ContainsKey(item.Key))throw new ArgumentException("请指定产线的外接原料","supplyPerMinute");
                if(item.Value<0||double.IsInfinity(item.Value)||double.IsNaN(item.Value))
                    throw new ArgumentOutOfRangeException("supplyPerMinute");
                if(item.Value>budget[item.Key])extra[item.Key]=item.Value-budget[item.Key];
                budget[item.Key]=item.Value;
            }
            var demands=new Dictionary<int,double>();
            foreach(var page in moduleChecks){
                foreach(var n in page.Sub.Active.Where(n=>n.Recipe==null&&n.Import>0))
                    Plan.Add(demands,n.Id,n.Import*page.Copies);
                foreach(var item in page.Exports)Plan.Add(budget,item.Key,item.Value*page.Copies);
                foreach(var item in page.Pick.Surplus)Plan.Add(budget,item.Key,item.Value*page.Copies);
            }
            // Ideal local tower transfers. Split each material's total budget
            // across all consumers in proportion to their planned net demand.
            // Replace planned transfers with measured exports, including only
            // coproducts actually vented. Revisit earlier pages if necessary.
            var limits=new Dictionary<ModulePage,Dictionary<int,double>>();
            var flows=new Dictionary<ModulePage,FlowResult>();
            Func<ModulePage,Dictionary<int,double>> share=page=>{
                var cap=new Dictionary<int,double>();
                foreach(var n in page.Sub.Active.Where(n=>n.Recipe==null&&n.Import>0)){
                    // Only explicitly supplied external surplus may exceed
                    // nominal demand. Do not invent extra internal transfers.
                    double available=Math.Min(demands[n.Id]+PlantBalance.At(extra,n.Id),PlantBalance.At(budget,n.Id));
                    cap[n.Id]=n.Import*Math.Max(0,available/demands[n.Id]);
                }
                return cap;
            };
            Func<ModulePage,Dictionary<int,double>,FlowResult> measure=(page,cap)=>{
                var pick=page.Pick;
                return samples!=null&&duration==SupplyWindow&&sampleSeconds==SupplyWindow/2&&
                    pick.TowerIn&&pick.TowerOut&&pick.Couriers==0&&pick.BillCount(GameIds.SmallStorage)==0 ?
                    samples.Measure(pick,page.Sub,inventory,cap,cancel,page.Exports.Count>1) :
                    pick.ForecastSupply(page.Sub,inventory,cap,cancel,duration,page.Exports.Count>1,sampleSeconds);
            };
            // A page that gets what it was planned to get does not depend on
            // the pages before it. Measure all of them that way at once. The
            // loop below takes a result only if the limits are the very same.
            var ahead=new Dictionary<ModulePage,KeyValuePair<Dictionary<int,double>,FlowResult>>();
            if(Workers.Helpers>0&&moduleChecks.Count>1){
                var queue=moduleChecks.Distinct().OrderByDescending(p=>p.Pick.Parts).ToArray();
                var caps=queue.Select(share).ToArray();
                var found=Workers.Map(queue.Length,i=>{
                    if(cancel!=null&&cancel())throw new OperationCanceledException();
                    return measure(queue[i],caps[i]);
                });
                for(int i=0;i<queue.Length;i++)
                    ahead[queue[i]]=new KeyValuePair<Dictionary<int,double>,FlowResult>(caps[i],found[i]);
            }
            for(int pass=0;;pass++){
                bool changed=false;
                foreach(var page in moduleChecks){
                    if(cancel!=null&&cancel())throw new OperationCanceledException();
                    var cap=share(page);
                    Dictionary<int,double> previous;
                    if(limits.TryGetValue(page,out previous)&&cap.All(p=>Math.Abs(p.Value-previous[p.Key])<1e-9))continue;
                    FlowResult old;
                    flows.TryGetValue(page,out old);
                    // Only exported demand drains a shared outlet. Unlimited
                    // storage here would starve the page's own consumers.
                    KeyValuePair<Dictionary<int,double>,FlowResult> early;
                    var sample=ahead.TryGetValue(page,out early)&&cap.All(p=>early.Key[p.Key]==p.Value)?
                        early.Value:measure(page,cap);
                    UpdateTransfers(budget,page.Exports,old==null?null:old.Rate,sample.Rate,page.Copies);
                    UpdateTransfers(budget,page.Pick.Surplus,old==null?null:old.Vented,sample.Vented,page.Copies);
                    flows[page]=sample;
                    limits[page]=cap;
                    changed=true;
                }
                if(!changed)break;
                if(pass>moduleChecks.Count+32)throw new InvalidOperationException("跨页副产物供料未收敛");
            }
            var final=plan.Steps.Single(n=>n.IsFinal);
            var result=new FlowResult{Seconds=0,Starved=new Dictionary<int,int>()};
            int offset=0;
            foreach(var page in moduleChecks){
                var flow=flows[page];
                if(rejected!=null && !AutoPlan.Safe(flow))rejected.Add(page.Group[0].Id);
                int count=page.Copies;
                result.Nodes+=flow.Nodes*count;
                result.Seconds=Math.Max(result.Seconds,flow.Seconds);
                result.Backpressure+=flow.Backpressure*count;
                result.FatalBlocked+=flow.FatalBlocked*count;
                result.SteadySideBlocked+=flow.SteadySideBlocked*count;
                result.Waiting+=flow.Waiting*count;
                result.SteadyWaiting+=flow.SteadyWaiting*count;
                foreach(var lost in flow.Lost)Plan.Add(result.Lost,lost.Key,lost.Value*count);
                // Stable whole-set building indices in construction order.
                for(int i=0;i<count;i++){
                    foreach(var missing in flow.Starved){
                        int index=offset+missing.Key;
                        result.Starved.Add(buildingIndex==null?index:buildingIndex[index],missing.Value);
                    }
                    offset+=page.Pick.Layouts.Pages[0].buildings.Length;
                }
                // Use the same delivery metric as TrialFlow for every outlet.
                // Gross production can fluctuate as internal buffers drain.
                foreach(var stage in page.Group)
                    result.Delivered[stage.Id]=PlantBalance.At(flow.Delivered,stage.Id)*count;
                if(flow.Fulfilment<result.Fulfilment){
                    result.Fulfilment=flow.Fulfilment;
                    result.Worst=flow.Worst;
                }
                if(page.Exports.ContainsKey(final.Id)){
                    result.Rate[final.Id]=flow.Rate[final.Id]*count;
                    result.Upper[final.Id]=Capacity[final.Id];
                }
            }
            return result;
        }

        static IEnumerable<int> ModuleTiers(Stock s,int[] pool,int pinned){
            if(pinned!=0)return new[]{pinned};
            var tiers=Enumerable.Range(1,pool.Length).Where(t=>s.Unlocked(pool[t-1])).ToList();
            if(tiers.Count==0)throw new InvalidOperationException("尚未解锁 "+s.Name(pool[0]));
            // Try stocked grades first. Always retain the fastest unlocked
            // option in case all the stocked pairs fall short of throughput.
            int fast=tiers.Last();
            if(!s.InGame)return new[]{fast};
            return tiers.Where(t=>s.Bag(pool[t-1])>0).OrderByDescending(t=>s.Bag(pool[t-1]))
                .ThenBy(t=>t).Concat(new[]{fast}).Distinct().ToArray();
        }


        // On the optional post-pass rank by empty corridor cells per row.
        // Inline coating along the west spine needs no separate gate aisle.
        // Keep the cheapest approaches in original order for stable
        // ties. Preserve the plain row and the initial partition search.
        static IEnumerable<int> JointShapes(bool refine,bool pack,bool coated,bool skipNormal,bool constrained){
            if(!refine)return Enumerable.Range(0,9);
            var shelves=Enumerable.Range(1,8);
            var best=shelves.OrderBy(i=>coated && (i<=2 || i==6 || i==7) ? 0 :
                Layout.ShelfGap(i)+Layout.ShelfAisle(i)).Take(coated?4:3).OrderBy(i=>i).ToArray();
            IEnumerable<int> modes=skipNormal?Enumerable.Empty<int>():new[]{0}.Concat(best);
            // Without a spine, prefer square and wide panels to keep the
            // height of a west-side return low. Keep portrait shapes when
            // the site itself constrains the aspect ratio.
            if(pack){
                var dense=coated?best:shelves.Where(i=>constrained || i%3!=0);
                modes=modes.Concat(dense.Select(i=>8+i));
            }
            return modes;
        }

        // Join adjacent pages only when their actual material balance can be
        // served by at most two stations. Build from the subgraph, so internal
        // flows stop consuming tower slots and every remaining export is real.
        static ModulePage JointPage(SupplyChain sub, Stock local, Need[] group, ChainSheets set,
            Func<bool> stop, ModulePage[] old, bool refine,bool pack,ModuleSamples samples,SupplyChain plan)
        {
            var goods = new HashSet<int>(sub.Active.Where(n=>n.Recipe==null && n.Import>0).Select(n=>n.Id));
            if(local.Inlets!=null)goods.RemoveWhere(id=>!InletPolicy.TowerFeed(local,id));
            goods.UnionWith(local.Rates.Keys);
            if (goods.Count>2*(local.Dock==1||local.DockWarper?4:5)) return null;
            var setup=local.Fresh();
            setup.WestBank=true;
            setup.Outlet=0;
            setup.ShortDock=true;
            setup.ArmTier=old[0].Setup.ArmTier;
            setup.BeltTier=old[0].Setup.BeltTier;
            int area=old.Sum(p=>p.Pick.Area), parts=old.Sum(p=>p.Pick.Parts);
            int towers=old.Sum(p=>p.Pick.Docks);
            var choices=new List<ChainSheets>();
            // Only try a denser shelf family if the normal tower approaches
            // could not fit the pair. Stop once a verified shape is available.
            var key=refine && samples!=null ? Tuple.Create(plan,old[0],old[1],setup.Limit) : null;
            bool skip=pack && key!=null && samples.Empty(key);
            int maxArea=refine?area:(int)(area*1.12);
            int maxParts=refine?parts:(int)(parts*1.1);
            if(setup.Limit>0)maxParts=Math.Min(maxParts,setup.Limit);
            bool constrained=local.SiteWidth>0 || local.SiteHeight>0 || local.Narrow;
            foreach(int mode in JointShapes(refine,pack,group.Any(n=>local.Applies(n.Recipe)),skip,constrained))
            {
                if(stop()) throw new OperationCanceledException();
                bool dense=mode>8;
                if(dense && choices.Count>0)break;
                setup.Shelves=dense?mode-8:mode;
                if(dense){setup.NarrowCoating=true;setup.Variant=0;}
                try
                {
                    var pick=AssembleOne(sub,setup.Fresh(),false,true,null,true,null,dense?3:0,maxArea,maxParts);
                    set.ModuleCandidates++;
                    if(pick.Docks>2 || pick.Docks>towers || pick.Area>area*1.12 || pick.Parts>parts*1.1 ||
                        LosesReadyBuild(old.Sum(p=>p.Missing),pick.Missing) || pick.TransportBound<.999999 ||
                        !pick.IntakeNetwork || !pick.TowerOut || pick.Docks<1 ||
                        pick.Power>old.Sum(p=>p.Pick.Power)+1e-6)continue;
                    var bp=pick.Layouts.Pages.Single();
                    if(!FitsPage(bp,setup)||!setup.Narrow&&Layout.CompactTowers(bp) ||
                        !ModuleOutputs(bp).SetEquals(local.Rates.Keys.Concat(pick.Surplus.Keys)))continue;
                    if(refine ? !CheaperBank(pick,old) : BankCost(pick)>old.Sum(p=>BankCost(p.Pick)))continue;
                    choices.Add(pick);
                    if(refine && choices.Count==2)break;
                }
                catch(InvalidOperationException){}
                catch(InvalidDataException){}
            }
            if(choices.Count==0 && !pack && key!=null)samples.AddEmpty(key);
            foreach(var pick in choices.OrderBy(BankCost).ThenBy(p=>p.Parts).Take(2))
            {
                if(stop()) throw new OperationCanceledException();
                try
                {
                    pick.Layouts.Pages[0]=RoundTripModule(pick.Layouts.Pages.Single(),false,setup.Inlets);
                    set.ModuleTrials++;
                    pick.Trial=pick.Forecast(sub,setup,stop,false,0,true);
                    if(!AutoPlan.Verified(pick) || !Delivers(pick,sub,group,local.Rates,1)) continue;
                    if(refine)set.ModuleTrials++;
                    if(!ModuleFed(pick,sub,setup,local.Rates,stop))continue;
                    return new ModulePage {Pick=pick,Exports=local.Rates,Group=group,Missing=pick.Missing,
                        Sub=sub,Setup=setup.Fresh(),Copies=1};
                }
                catch(InvalidOperationException){}
                catch(InvalidDataException){}
            }
            return null;
        }

        // Belts inside a group are laid out for the bare rate. A machine added
        // as a reserve can then wait for goods that leave by the tower next to
        // it. Seen on coils beside their copper: the fourth machine stood idle
        // for 36 minutes. A reserve that is sent out must arrive there.
        static bool Delivers(ChainSheets page,SupplyChain sub,Need[] group,Dictionary<int,double> exports,int copies){
            return group.All(n=>{
                double made=PlantBalance.At(page.Trial.Delivered,n.Id);
                Need own;
                return made*copies>=n.Rate*FlowResult.Target && (!exports.ContainsKey(n.Id) ||
                    !sub.Nodes.TryGetValue(n.Id,out own) || made>=own.Reserve*FlowResult.Target);
            });
        }

        // The cheap packing screen and the full subplan must agree about
        // which imports disappear and which products still need export slots.
        static Dictionary<int,double> ModuleRates(Need[] group,int banks,out HashSet<int> external){
            var balance=group.ToDictionary(n=>n.Id,n=>n.Rate/banks);
            external=new HashSet<int>();
            foreach(var n in group){
                var f=n.Recipe;
                double cycles=n.Rate/banks/(n.Gain*f.Amount(n.Id));
                for(int j=0;j<f.In.Length;j++){
                    int id=f.In[j];
                    if(balance.ContainsKey(id))balance[id]-=cycles*f.Qty[j];
                    else external.Add(id);
                }
            }
            return balance.Where(p=>p.Value>1e-7).ToDictionary(p=>p.Key,p=>p.Value);
        }

        // A step that only trades with the other modules of the sheet never
        // needs another planet. An interstellar tower there costs ten times
        // the power, more parts and nearly twice the distance to the next.
        static bool StaysInside(SupplyChain plan,Stock s,Need[] group,HashSet<int> external){
            if(s.Dock!=2 || s.Spray!=0 || s.AutoSpray || !s.Unlocked(GameIds.PLS) || s.InGame && s.Bag(GameIds.PLS)<=0)return false;
            return group.All(n=>!n.IsFinal && n.Recipe.Out.All(id=>id==n.Id)) && external.All(id=>{
                Need made;
                return plan.Nodes.TryGetValue(id,out made) && made.Recipe!=null && !(made.Import>1e-7);
            });
        }

        static ModulePage TryModule(SupplyChain plan,Stock s,Need[] group,int banks,
            ChainSheets set,Func<bool> stop,bool compactGrid,ref int over,ref string failure,out int fewerAt,
            ModulePage[] adjacent=null,bool refine=false,bool pack=false,ModuleSamples samples=null){
            fewerAt=-1;
            bool belts=s.Dock==0;
            var local=s.Fresh();
            if(belts)local.Bag=id=>s.Bag(id)/banks;
            local.Feed=0;
            local.RecipeIds=group.ToDictionary(n=>n.Id,n=>n.Recipe.Id);
            HashSet<int> external;
            local.Rates=ModuleRates(group,banks,out external);
            if(StaysInside(plan,s,group,external)){local.Dock=1;local.DockWarper=false;}
            // A page whose goods agree on a tower stands on that one.
            if(!belts)InletPolicy.Agree(local,external);
            local.SizeModulePorts=!belts && s.AutoStationStack && s.StationStack>1 &&
                (plan.ModuleTargets!=null || LocalBuffers(s));
            if(!belts&&group.Length>1){
                int slots=local.Dock==1||local.DockWarper?4:5;
                int requests=s.Inlets==null?external.Count:external.Count(id=>InletPolicy.TowerFeed(local,id));
                if(adjacent==null ? requests>slots||local.Rates.Count>slots :
                    local.Rates.Count==0 || requests+local.Rates.Count>2*slots)return null;
            }
            SupplyChain sub;
            try{
                sub=new SupplyChain(plan.Data,local,k=>group.First(n=>n.Recipe.Type==k).Kind,
                    local.Rates.Keys.ToDictionary(id=>id,id=>1),local.Rates.Values.First(),external,new PlantBalance(),false,false,
                    belts ? null : plan.ModuleTargets==null ? plan.Spares : plan.SizeStationModules(set.Capacity),banks);
            }catch(InvalidOperationException ex){
                if((belts||group.Length==1)&&!(ex is MachineBudgetExceeded))throw;
                failure=ex.Message;return null;
            }
            // The next number of parallel copies at which a stage can
            // drop a machine. Skipping that boundary may miss the only
            // balanced row, especially with a small blueprint allowance.
            fewerAt=0;
            foreach(var stage in sub.Steps){
                int count=stage.Machines.Count;
                if(count<=1)continue;
                double smaller=stage.Capacity*(count-1)/count;
                int next=Math.Max(banks+1,(int)Math.Ceiling(stage.Rate*banks/smaller-1e-7));
                if(fewerAt==0||next<fewerAt)fewerAt=next;
            }
            if(group.Any(n=>!sub.Nodes.ContainsKey(n.Id)||Math.Abs(sub.Nodes[n.Id].Rate*banks-n.Rate)>1e-5))return null;
            ModulePage best=null;
            local.MixedBelts=s.BeltTier==0;
            if(adjacent!=null)return JointPage(sub,local,group,set,stop,adjacent,refine,pack,samples,plan);
            var arms=ModuleTiers(local,Stock.Arms,s.ArmTier);
            // Rows that share their aisles need about half the room.
            if(!belts&&group.Length==1&&DenseReady(local,group[0])&&DenseWorth(sub,local)){
                foreach(int belt in ModuleTiers(local,Stock.Belts,s.BeltTier))foreach(int arm in arms){
                    var probe=local.Fresh();probe.BeltTier=belt;probe.ArmTier=arm;probe.ShortDock=true;
                    var page=DensePick(sub,probe,stop,ref set.ModuleCandidates,ref set.ModuleTrials);
                    if(page==null)continue;
                    int lack=s.InGame?page.Layouts.Bill.Sum(p=>Math.Max(0,p.Value*banks-s.Bag(p.Key))):0;
                    if(best!=null&&lack>=best.Missing)continue;
                    best=new ModulePage{Pick=page,Exports=local.Rates,Group=group,Missing=lack,Sub=sub,Setup=probe.Fresh(),Copies=banks};
                    if(lack==0)return best;
                }
                if(best!=null)return best;
            }
            var shapes=belts&&!local.Cluster&&local.RowPolicy!=1?
                new[]{0,-1,3,2,1,4,5,6,7,8,9,10,11}:new[]{0,-1,3,2,1,4,5};
            foreach(int belt in ModuleTiers(local,Stock.Belts,s.BeltTier))
            foreach(int arm in arms){
                var probe=local.Fresh();probe.BeltTier=belt;probe.ArmTier=arm;
                bool retrySerial=false;
                foreach(int v in shapes){
                    if(stop())throw new OperationCanceledException();
                    // Retry a starved branch with a continuous feed before
                    // changing the row length or opening another tower page.
                    if(v<0&&!retrySerial)continue;
                    probe.Routing=v<0?1:local.Routing;
                    probe.Cluster=local.Cluster||v>=6;
                    probe.Variant=Math.Max(0,v)%6;
                    probe.ShortDock=v<=0||v==3;
                    try{
                        var page=One(sub,probe);
                        set.ModuleCandidates++;
                        var bp=page.Layouts.Pages.Single();
                        // On the compact pass test the routed envelope before
                        // discarding an otherwise viable multi-stage page.
                        bool refit=compactGrid&&!FitsPage(bp,probe);
                        if(refit){
                            if(stop())throw new OperationCanceledException();
                            page=One(sub,probe,true);
                            set.ModuleCandidates++;
                            bp=page.Layouts.Pages.Single();
                        }
                        if(!FitsPage(bp,probe)){
                            over=Math.Min(over,page.Parts);failure="单张超出件数或场地限制";continue;
                        }
                        if(!belts){
                            if(!page.IntakeNetwork||!page.TowerOut||page.Docks<1)throw new InvalidDataException("模块缺少进出塔");
                            if(group.Length>1&&page.Docks>2)continue;
                        }
                        int missing=s.InGame?page.Layouts.Bill.Sum(p=>Math.Max(0,p.Value*banks-s.Bag(p.Key))):0;
                        if(best!=null&&AutoPlan.Safe(best.Pick.Trial)&&missing>=best.Missing)continue;
                        set.ModuleTrials++;
                        page.Trial=page.Forecast(sub,probe,stop,false,0,true);
                        bool full=AutoPlan.Verified(page);
                        if(v==0&&!full&&local.Routing==0&&page.FeedSplitters>0)retrySerial=true;
                        if(!full||group.Length>1&&!Delivers(page,sub,group,local.Rates,banks))continue;
                        if(best!=null){
                            double diff=page.Trial.Fulfilment-best.Pick.Trial.Fulfilment;
                            if(diff< -1e-6||diff<=1e-6&&missing>=best.Missing)continue;
                        }
                        var compact=compactGrid&&!refit?page.CompactVerified(sub,probe,stop,true,ref set.ModuleTrials):page;
                        if(compact!=page && (group.Length==1||Delivers(compact,sub,group,local.Rates,banks))){
                            int shortage=s.InGame?compact.Layouts.Bill.Sum(p=>Math.Max(0,p.Value*banks-s.Bag(p.Key))):0;
                            if(shortage<=missing){
                                missing=shortage;page=compact;bp=page.Layouts.Pages.Single();
                            }
                        }
                        // A failed round trip rejects this candidate only.
                        page.Layouts.Pages[0]=RoundTripModule(bp,belts,probe.Inlets);
                        if(!belts&&!ModuleOutputs(bp).SetEquals(local.Rates.Keys.Concat(page.Surplus.Keys)))
                            throw new InvalidDataException("塔模块出料与配方不符");
                        // At fixed sorter speed an open export can drain an
                        // intermediate ahead of its local consumers. Full belts
                        // hide this shortage. Check the exact split before
                        // closing the group, while another shape is available.
                        if(!belts && s.ArmTier>0 && local.Rates.Count>1){
                            set.ModuleTrials++;
                            if(!ModuleFed(page,sub,probe,local.Rates,stop)){
                                failure="指定分拣器的多路出料无法按量供给";
                                continue;
                            }
                        }
                        best=new ModulePage{Pick=page,Exports=local.Rates,Group=group,Missing=missing};
                        best.Sub=sub;
                        best.Setup=probe.Fresh();
                        best.Copies=banks;
                        if(full&&missing==0)return best;
                        if(full)break;
                    }catch(InvalidOperationException ex){failure=ex.Message;}
                     catch(InvalidDataException ex){failure=ex.Message;}
                }
            }
            return best;
        }

        static Stock ModuleStock(SupplyChain plan,Stock original,bool belts){
            var s=original.Fresh();
            if(!belts && s.Inlets!=null)
                s.TransferGoods=new HashSet<int>(plan.Steps.Select(n=>n.Id).Concat(plan.Active.Where(n=>n.Reused>0).Select(n=>n.Id)));
            if(belts)s.AirBridge=false;
            else if(s.Dock==0)s.Dock=s.Unlocked(GameIds.PLS)?1:2;
            s.DockSide=0;
            // Network boundaries are local even on an ILS. Preserve the
            // requested trade direction for outside goods and final products.
            s.Trade=new Dictionary<int,int>(original.Trade);
            foreach(var n in plan.Steps.Where(n=>!n.IsFinal))s.Trade[n.Id]=1;
            foreach(var n in plan.Active.Where(n=>n.Reused>0))s.Trade[n.Id]=1;
            return s;
        }

        static bool LocalBuffers(Stock s){
            return s.AutoStationStack && s.Dock==1 && s.Inlets==null && s.Spray==0 &&
                !s.AutoSpray && !s.IntegratedMall;
        }
        // At low research a 25-item drone at 8 m/s has a very different round
        // trip from a 200-item drone at 78 m/s. At 8 m/s, 200 oil in transit
        // starved a 270/min consumer across a ~160 m gap. Cover two 180 m
        // legs plus 8 s for pickup and dispatch.
        internal static int ModuleBuffer(FacilityProfile profile,double rate,bool supply){
            return TowerTrips.Room(profile,rate,180,supply);
        }
        static void CapModuleSlots(SupplyChain plan,Stock s,BlueprintData paper,Dictionary<int,double> exports,
            Dictionary<int,double> inputs){
            if(plan.ModuleTargets!=null){
                foreach(var t in paper.buildings.Where(b=>b.itemId==GameIds.PLS)){
                    var a=t.parameters;
                    a[320]=1000000; // 60 MW, per tick
                    a[326]=10;
                    for(int slot=0;slot<4;slot++){
                        int k=6*slot,id=a[k];
                        if(id<=0)continue;
                        double rate=Math.Max(PlantBalance.At(exports,id),PlantBalance.At(inputs,id));
                        bool local=plan.ModuleTargets.ContainsKey(id);
                        if(a[k+1]==2){
                            // Keep a full load in transit. Low-flow consumers
                            // must not sequester a scarce input during startup.
                            Need feed;
                            bool reused=plan.Nodes.TryGetValue(id,out feed) && feed.Reused>0;
                            a[k+3]=reused ? (rate>2700 ? 3000 : 900) :
                                !local ? 5000 : rate>2700 ? 2600 : rate>1800 ? 1000 :
                                rate>900 ? 600 : rate>300 ? 400 : 200;
                        }else if(a[k+1]==1){
                            a[k+3]=rate>0 ? Math.Max(600,Math.Min(3000,300*(int)Math.Ceiling(rate/300))) : 3000;
                        }
                    }
                }
                if(!paper.buildings.Any(t=>t.itemId==GameIds.ILS))return;
            }
            // Keep a fast side branch from filling two full towers
            // before another consumer of the same ingot gets its share.
            // Never cap an outside input, final product or warper slot.
            foreach(var t in paper.buildings.Where(b=>Layout.Tower(b.itemId))){
                if(plan.ModuleTargets!=null && t.itemId==GameIds.PLS)continue;
                var a=t.parameters;
                for(int slot=0;slot<(t.itemId==GameIds.PLS?4:5);slot++){
                    int id=a[slot*6];
                    Need internalStage;
                    if(!plan.Nodes.TryGetValue(id,out internalStage)||internalStage.IsFinal||internalStage.Recipe==null)continue;
                    double rate=Math.Max(PlantBalance.At(exports,id),PlantBalance.At(inputs,id));
                    if(rate<=0)continue;
                    a[slot*6+3]=ModuleBuffer(s.Facilities,rate,a[slot*6+1]==1);
                }
            }
        }

        // Pack from each consumer towards its suppliers: shared intermediates
        // then need fewer dedicated export belts. Reverse the finished pages
        // for construction so suppliers still precede their consumers.
        internal static ChainSheets Modules(SupplyChain plan,Stock original,Func<bool> stop,out Stock chosen,bool compactGrid=false,
            ChainSheets previous=null,bool tight=false,ChainSheets retry=null,ISet<int> rejected=null){
            return AssembleModules(plan,original,stop,out chosen,compactGrid,previous,tight,retry,rejected,null);
        }

        // The same finished line several times over, each with its own inlets.
        internal static ChainSheets Repeated(SupplyChain plan,SupplyChain line,AutoPlan.Result one,int copies,Func<bool> stop,out Stock chosen){
            var s=one.Equipment;var bag=s.Bag;
            var final=plan.Steps.Single(n=>n.IsFinal);
            var page=new ModulePage{Pick=one.Pick,Exports=new Dictionary<int,double>{{final.Id,final.Final/copies}},
                Group=plan.Steps.ToArray(),Sub=line,Setup=s,Copies=copies};
            var original=s.Fresh();original.Bag=id=>bag(id)*copies;
            var set=AssembleModules(plan,original,stop,out chosen,false,null,false,null,null,new List<ModulePage>{page});
            // Only the product leaves a copy. What was counted on its inner
            // belts lags behind while they fill and must not veto the set.
            set.Trial.Fulfilment=one.Pick.Trial.Fulfilment;
            set.Trial.Rate[final.Id]=one.Pick.Trial.Rate[final.Id]*copies;
            set.Trial.Worst=one.Pick.Trial.Worst;
            return set;
        }

        static ChainSheets AssembleModules(SupplyChain plan,Stock original,Func<bool> stop,out Stock chosen,
            bool compactGrid,ChainSheets previous,bool tight,ChainSheets retry,ISet<int> rejected,List<ModulePage> partition){
            // With no station technology, only independent copies of the
            // entire chain are valid. Never leave an intermediate to a
            // nonexistent tower or assume links between the copies.
            bool belts=original.Closed?!partition[0].Pick.TowerIn&&!partition[0].Pick.TowerOut:MayRepeat(original);
            if(!belts&&!original.Closed&&!MaySplit(original))throw new InvalidOperationException("当前方案无法拆页");
            var s=ModuleStock(plan,original,belts);
            var set=new ChainSheets(s.Facilities){HasMixedPorts=s.Inlets!=null,TowerIn=!belts,TowerOut=!belts,Routing=s.Routing,Trial=new FlowResult{Seconds=0}};
            chosen=s;
            var final=plan.Steps.Single(n=>n.IsFinal);
            var totals=new Dictionary<int,double>();
            int pageLimit=s.Limit>0?Math.Min(s.Limit,LayoutLimits.PageParts):LayoutLimits.PageParts;
            s.Bag=id=>Math.Max(0,original.Bag(id)-set.BillCount(id));
            s.Limit=pageLimit;
            var steps=plan.Steps.ToArray();
            int packedIndex=0;
            ModulePage pending=null;
            for(int cursor=0;cursor<steps.Length;){
                var n=steps[cursor];
                int banks=belts?2:Math.Max(1,(int)Math.Ceiling(n.Rate/10000));
                int span=belts?steps.Length:0;
                // Seed with a short row for fast scoring. The final packing pass
                // extends this boundary across complete groups and measures the
                // actual slot count after subtracting local consumption.
                int seedSlots=(s.Dock==2&&!s.DockWarper?5:4);
                while(previous==null&&!belts&&cursor+span<steps.Length&&span+1<steps.Length&&
                    span<=seedSlots){
                    var next=steps[cursor+span];
                    if(next.Rate>10000||next.Machines.Count>seedSlots+2||next.Machines.Count==0&&next.Rate>360)break;
                    span++;
                }
                while(true){
                    if(stop())throw new OperationCanceledException();
                    if(banks>LayoutLimits.Pages-set.Level.Count)throw new InvalidOperationException("模块超过 "+LayoutLimits.Pages+" 张，请降低目标或外接中间品");
                    string failure="";
                    int over=int.MaxValue,fewerAt=-1;
                    ModulePage selection=null;
                    if(partition!=null){
                        // A refined partition is already in construction order.
                        // Reuse the same serialization, slot caps and mass audit.
                        selection=partition[partition.Count-1-packedIndex++];
                        n=selection.Group[0];
                        banks=selection.Copies;
                    }
                    else if(retry!=null){
                        // A downstream branch can be phase-sensitive to real
                        // measured exports. Keep every passing module frozen;
                        // reopen the failed groups at their original seams.
                        var saved=retry.moduleChecks.FirstOrDefault(p=>p.Group[0].Id==n.Id);
                        if(saved!=null && !rejected.Contains(n.Id))selection=saved;
                        else {
                            var source=previous.moduleChecks.First(p=>p.Group[0].Id==n.Id);
                            selection=previous.PackModule(s,previous.moduleChecks.Count-1-previous.moduleChecks.IndexOf(source),
                                stop,ref set.ModuleTrials,tight,original.Dock==0,saved==null?null:saved.Pick);
                        }
                        banks=selection.Copies;
                    }
                    else if(previous!=null){
                        selection=pending??previous.PackModule(s,packedIndex,stop,ref set.ModuleTrials,tight,original.Dock==0);
                        pending=null;
                        packedIndex++;
                        banks=selection.Copies;
                        // Do not join parallel copies, manual delivery shapes or
                        // the last two groups of a partition into a pseudo-single.
                        if(!belts && banks==1 && packedIndex<previous.moduleChecks.Count &&
                            (set.moduleChecks.Count>0 || packedIndex+1<previous.moduleChecks.Count) &&
                            s.Outlet==0 && s.Feed==0 && s.DockSide==0)
                        {
                            var next=previous.moduleChecks[previous.moduleChecks.Count-1-packedIndex];
                            int machines=selection.Group.Concat(next.Group).Sum(m=>m.Machines.Count);
                            if(next.Copies==1 && machines<=20 && selection.Group.Length+next.Group.Length<=11)
                            {
                                if(!original.InGame)pending=previous.PackModule(s,packedIndex,stop,ref set.ModuleTrials,tight,original.Dock==0);
                                var pair=new[]{selection,pending??next};
                                var merged=TryModule(plan,s,selection.Group.Concat(next.Group).ToArray(),1,set,stop,true,
                                    ref over,ref failure,out fewerAt,pair);
                                if(merged!=null){selection=merged;packedIndex++;pending=null;}
                            }
                        }
                    }
                    else for(int size=Math.Max(1,span);size>=(belts?steps.Length:1);size--){
                        over=int.MaxValue;
                        selection=TryModule(plan,s,steps.Skip(cursor).Take(size).ToArray(),banks,set,stop,compactGrid,ref over,ref failure,out fewerAt);
                        if(selection!=null)break;
                    }
                    if(selection==null){
                        if(fewerAt==0)throw new InvalidOperationException(s.Name(n.Id)+(belts?" 每道工序只放一台仍无法达标，请外接中间品或解锁物流塔。":" 拆到最小也放不下。")+failure);
                        if(belts&&fewerAt>0&&(over==int.MaxValue||over<=pageLimit*1.5))banks=fewerAt;
                        else banks=over==int.MaxValue?banks*2:Math.Max(banks+1,(int)Math.Ceiling(banks*(double)over/pageLimit));
                        if(!belts)span=1;
                        continue;
                    }
                    var best=selection.Pick;
                    var exports=selection.Exports;
                    cursor+=selection.Group.Length;
                    var paper=previous==null?best.Layouts.Pages[0]:RoundTripModule(best.Layouts.Pages[0],belts,s.Inlets);
                    var record=best.Layouts.Strips[0];
                    CapModuleSlots(plan,s,paper,exports,record.InputRates);
                    string title=string.Join("、",exports.Select(p=>s.Name(p.Key)+" "+p.Value.ToString("0.##")).ToArray())+" / 分";
                    for(int k=0;k<banks;k++){
                        if(stop())throw new OperationCanceledException();
                        var copy=RoundTripModule(paper,belts,s.Inlets);
                        copy.shortDesc=title+(banks>1?" "+(banks-k)+"/"+banks:"");
                        if(belts)copy.desc="并行产线，每张都要单独供料和取货。本页目标 "+title+"。"+paper.desc;
                        else copy.desc=Layout.TowerHint(copy,s)+"需求塔接入 "+string.Join("、",record.Feeds.Select(s.Name).ToArray())+"。供应塔输出 "+title+
                            (best.Surplus.Count==0?"。":"，另有 "+string.Join("、",best.Surplus.Keys.Select(s.Name).ToArray())+"，需持续取走。")+
                            "同星接通电网，配置供需对端并补充运输机。";
                        if(best.HasMixedPorts){
                            copy.desc=best.PortNote(s)+(belts?"独立分路，按带头取货。":"本页供应 "+title+"。"+Layout.TowerHint(copy,s));
                            if(best.Couriers>0)AddBill(set.Layouts.Bill,GameIds.LogisticsBot,best.Couriers);
                            set.Couriers+=best.Couriers;
                            foreach(var box in best.BoxSupplies)set.BoxSupplies[box.Key]=box.Value;
                        }
                        if(copy.desc.Length>185)copy.desc=copy.desc.Substring(0,184)+"…";
                        set.Layouts.Pages.Add(copy);set.Level.Add(selection.Group.Min(x=>x.Level));
                        set.Layouts.Strips.Add(record);set.Layouts.Delivery.Add(false);set.Flights.Add("");
                        foreach(var b in copy.buildings)AddBill(set.Layouts.Bill,b.itemId,1);
                    }
                    if(previous==null)best.Layouts.Pages[0]=set.Layouts.Pages.Last();
                    set.moduleChecks.Insert(0,selection);
                    // Count observed internal production and constrain exported
                    // stages by the actual rate arriving at their supply tower.
                    foreach(var stage in selection.Group){
                        int id=stage.Id;
                        set.Units[id]=Enumerable.Range(0,banks).SelectMany(i=>best.Units[id]).ToList();
                        set.Capacity[id]=best.Capacity[id]*banks;
                        double made=PlantBalance.At(best.Trial.Delivered,id)*banks;
                        if(exports.ContainsKey(id))made=Math.Min(made,stage.Rate*best.Trial.Rate[id]/exports[id]);
                        set.Trial.Delivered[id]=made;
                    }
                    set.Trial.Backpressure+=best.Trial.Backpressure*banks;
                    set.Trial.FatalBlocked+=best.Trial.FatalBlocked*banks;
                    set.Trial.SteadySideBlocked+=best.Trial.SteadySideBlocked*banks;
                    set.Trial.Waiting+=best.Trial.Waiting*banks;
                    set.Trial.SteadyWaiting+=best.Trial.SteadyWaiting*banks;
                    foreach(var lost in best.Trial.Lost)Plan.Add(set.Trial.Lost,lost.Key,lost.Value*banks);
                    set.Trial.Nodes+=best.Trial.Nodes*banks;
                    set.Trial.Seconds=Math.Max(set.Trial.Seconds,best.Trial.Seconds);
                    set.Power+=best.Power*banks;set.Docks+=best.Docks*banks;
                    set.Linked+=best.Linked*banks;set.Paired+=best.Paired*banks;
                    set.Splitters+=best.Splitters*banks;set.Pilers+=best.Pilers*banks;
                    set.FeedSplitters+=best.FeedSplitters*banks;set.FeedPilers+=best.FeedPilers*banks;
                    set.Coaters+=best.Coaters*banks;
                    set.Bottles+=best.Bottles*banks;set.PlainBottles+=best.PlainBottles*banks;
                    if(best.Drug>0)set.Drug=best.Drug;
                    foreach(var p in record.InputRates)Plan.Add(totals,p.Key,p.Value*banks);
                    foreach(var p in exports)Plan.Add(totals,p.Key,-p.Value*banks);
                    foreach(var p in best.Surplus)Plan.Add(totals,p.Key,-p.Value*banks);
                    if(!AutoPlan.Safe(best.Trial))set.Constraints.Add(s.Name(n.Id)+" 模块出货不足，请升级传送带或分拣器");
                    break;
                }
            }
            set.Layouts.Pages.Reverse();set.Layouts.Strips.Reverse();set.Level.Reverse();
            set.Layouts.Delivery.Reverse();set.Flights.Reverse();
            for(int i=0;i<set.Layouts.Pages.Count;i++){
                var bp=set.Layouts.Pages[i];
                bp.shortDesc=(belts||original.Closed?"并行 ":"模块 ")+(i+1).ToString("00")+" "+bp.shortDesc;
            }
            // Balance all station transfers exactly once. Operating all stages
            // at a common load is feasible under the ideal local-transfer
            // assumption. Never count a downstream tower as a free raw source.
            // Signed balance also covers surplus coproducts and goods with
            // zero net demand which a positive-only comparison would miss.
            var expected=new Dictionary<int,double>();
            foreach(var stage in steps){
                var f=stage.Recipe;
                double batches=stage.Rate/f.Amount(stage.Id);
                for(int i=0;i<f.In.Length;i++)Plan.Add(expected,f.In[i],batches*f.Qty[i]/stage.Gain);
                for(int i=0;i<f.Out.Length;i++)Plan.Add(expected,f.Out[i],-batches*f.Yield[i]);
            }
            if(set.Drug>0)Plan.Add(expected,set.Drug,set.Bottles);
            foreach(int id in expected.Keys.Union(totals.Keys))
                if(Math.Abs(PlantBalance.At(expected,id)-PlantBalance.At(totals,id))>1e-5)
                    throw new InvalidDataException("模块跨页净流量不平衡 "+s.Name(id));
            foreach(var p in totals){
                if(p.Value>1e-6)set.ExternalRates[p.Key]=p.Value;
                if(p.Value< -1e-6&&p.Key!=final.Id)set.Surplus[p.Key]=-p.Value;
            }
            foreach(var n in plan.Active){
                if(n.Reused>0)set.Reuse[n.Id]=n.Reused;
                double need=n.Import+(n.Id==set.Drug?set.Bottles:0);
                if(Math.Abs(need-PlantBalance.At(set.ExternalRates,n.Id))>1e-5)
                    throw new InvalidDataException("模块供需不平衡 "+s.Name(n.Id));
            }
            if(set.Surplus.Count!=0)set.Constraints.Add("会多出"+string.Join("、",set.Surplus.Keys.Select(s.Name).ToArray())+"，要一直取走，不然会堵住");
            var bottleneck=plan.Steps.OrderBy(n=>set.Trial.Delivered[n.Id]/n.Rate).First();
            double fraction=set.Trial.Delivered[bottleneck.Id]/bottleneck.Rate;
            set.Trial.Fulfilment=Math.Min(1,fraction);
            set.Trial.Rate[final.Id]=final.Final*fraction;
            set.Trial.Upper[final.Id]=set.Capacity[final.Id];
            if(fraction<FlowResult.Target)set.Trial.Worst=bottleneck.Id;
            set.Missing=set.Layouts.Short=original.InGame?set.Layouts.Bill.Sum(p=>Math.Max(0,p.Value-original.Bag(p.Key))):0;
            s.Bag=original.Bag;s.Limit=original.Limit;
            set.EstimateSite(belts?set.Layouts.Strips.Sum(r=>r.Feeds.Length):0,0);
            return set;
        }

        // Reconstruction cannot assume every machine on a module produces
        // the icon item. The connected supply ports identify external outputs.
        internal static HashSet<int> ModuleOutputs(BlueprintData bp){
            return new HashSet<int>(bp.buildings.Where(b=>Stock.Belts.Contains(b.itemId)&&
                b.outputObj!=null&&Layout.Tower(b.outputObj.itemId)&&!Layout.WarperPort(b)&&b.parameters!=null&&b.parameters.Length>0)
                .Select(b=>b.parameters[0]));
        }

        static BlueprintData RoundTripModule(BlueprintData bp,bool belts,InletPolicy inlets=null){
            var copy=BlueprintCopy.Of(bp);
            if(copy==null)throw new InvalidDataException("分页往返检查失败");
            Layout.Validate(copy);Layout.ValidatePowerClearance(copy);
            if(!belts)ValidateModule(copy,inlets);
            return copy;
        }

        // On a tower-only page every path must be rooted at a demand port
        // or an output sorter, and must end at a consumer or a supply port.
        internal static void ValidateModule(BlueprintData bp,InletPolicy inlets=null){
            var a=bp.buildings;
            var belts=a.Where(b=>Stock.Belts.Contains(b.itemId)||b.itemId==GameIds.Splitter||b.itemId==GameIds.Piler||b.itemId==GameIds.StorageTank).ToList();
            var edges=belts.ToDictionary(b=>b,b=>new List<BlueprintBuilding>());
            var ins=belts.ToDictionary(b=>b,b=>0);
            var goods=belts.ToDictionary(b=>b,b=>new HashSet<int>());
            var uses=belts.ToDictionary(b=>b,b=>new HashSet<int>());
            foreach(var b in belts){
                if(b.outputObj!=null){
                    if(Layout.Tower(b.outputObj.itemId))uses[b].Add(b.parameters[0]);
                    else{edges[b].Add(b.outputObj);ins[b.outputObj]++;}
                }
                if(b.inputObj!=null){
                    if(Layout.Tower(b.inputObj.itemId))goods[b].Add(b.parameters[0]);
                    else{edges[b.inputObj].Add(b);ins[b]++;}
                }
            }
            foreach(var arm in a.Where(b=>Stock.Arms.Contains(b.itemId))){
                if(goods.ContainsKey(arm.outputObj))goods[arm.outputObj].Add(arm.filterId);
                if(uses.ContainsKey(arm.inputObj))uses[arm.inputObj].Add(arm.filterId);
            }
            if(inlets!=null){
                foreach(var b in belts.Where(x=>ins[x]==0 && x.inputObj==null && x.outputObj!=null &&
                    x.parameters.Length>=2 && Stock.IsBelt(x.itemId) && goods[x].Count==0 &&
                    inlets.Get(x.parameters[0])==InletKind.Belt))
                    goods[b].Add(b.parameters[0]);
            }
            var q=new Queue<BlueprintBuilding>(belts.Where(b=>ins[b]==0));
            int seen=0;
            while(q.Count>0){
                var b=q.Dequeue();seen++;
                if(goods[b].Count>1)throw new InvalidDataException("模块传送带混料");
                foreach(var next in edges[b]){
                    goods[next].UnionWith(goods[b]);uses[next].UnionWith(uses[b]);
                    if(--ins[next]==0)q.Enqueue(next);
                }
                if(edges[b].Count==0&&(goods[b].Count!=1||!goods[b].SetEquals(uses[b])&&
                    !(goods[b].Single()>=GameIds.ProliferatorI&&goods[b].Single()<=GameIds.ProliferatorIII&&uses[b].Count==0&&a.Any(x=>x.itemId==GameIds.SprayCoater))))
                    throw new InvalidDataException("模块缺少对应进出带");
            }
            if(seen!=belts.Count)throw new InvalidDataException("模块传送带意外闭环");
        }
    }
}
