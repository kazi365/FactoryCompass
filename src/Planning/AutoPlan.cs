using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass
{
    // Rates are items/min. Stock only proves there is a possible pickup point.
    internal sealed class LocalFeed {
        internal double Nominal=0,NominalUse=0,Made=0,Used=0;
        internal long Inventory=0,Stock=0;
        internal bool Measured=false;
        internal double Net {get{return Measured?Math.Max(0,Made-Used):0;}}
        internal double Available {get{return Stock>0?Net:0;}}
        internal double Gap(double need){return Math.Max(0,need-Available);}
        internal bool Covers(double need){return need>0&&Available>0&&Gap(need)<1e-7;}
    }

    // The key describes a requested probe. Inventory and the pass (original
    // geometry or optimized) are constant for the lifetime of one search.
    // Apply those overrides only after deduplication to keep the probe order.
    internal struct SearchOption : IEquatable<SearchOption>
    {
        internal readonly int BeltTier, ArmTier, Shape, Routing, RowSpan;
        internal readonly bool Cluster, PreferHistory, KeepOrder, KeepLanes, MixedBelts, AirBridge;

        internal SearchOption(int belt, int arm, int shape, int routing,
            bool cluster = false, bool preferHistory = false, int rowSpan = 0,
            bool keepOrder = false, bool keepLanes = false, bool mixedBelts = true, bool airBridge = false)
        {
            BeltTier = belt;
            ArmTier = arm;
            Shape = shape;
            Routing = routing;
            Cluster = cluster;
            PreferHistory = preferHistory;
            RowSpan = rowSpan;
            KeepOrder = keepOrder;
            KeepLanes = keepLanes;
            MixedBelts = mixedBelts;
            AirBridge = airBridge;
        }

        internal SearchOption WithRouting(int routing)
        {
            return new SearchOption(BeltTier, ArmTier, Shape, routing, Cluster, PreferHistory,
                RowSpan, KeepOrder, KeepLanes, MixedBelts, AirBridge);
        }

        internal SearchOption WithOriginalLanes()
        {
            return new SearchOption(BeltTier, ArmTier, Shape, Routing, Cluster, PreferHistory,
                RowSpan, KeepOrder, true, MixedBelts, AirBridge);
        }

        internal static SearchOption UniformRows(int belt, int arm, int shape, int routing, bool cluster = false)
        {
            return new SearchOption(belt, arm, shape, routing, cluster: cluster, keepOrder: true, mixedBelts: false);
        }

        internal Stock Apply(Stock stock, bool original)
        {
            var state = stock.Fresh();
            state.BeltTier = BeltTier;
            state.ArmTier = ArmTier;
            state.Variant = Shape;
            state.Routing = Routing;
            state.Cluster = stock.Cluster || Cluster;
            state.PreferHistory = PreferHistory;
            state.KeepOrder = original || KeepOrder;
            state.KeepLanes = original || KeepLanes;
            state.MixedBelts = stock.BeltTier == 0 && MixedBelts;
            state.AirBridge = stock.AirBridge && AirBridge;
            if (state.RowPolicy == 0)
            {
                if (state.RowSpan == 0) state.RowSpan = RowSpan;
                if (PreferHistory && state.RefRun >= 3 && state.RefPitch >= 3)
                    state.RowSpan = Math.Min(88, Math.Max(16, state.RefPitch * state.RefRun));
            }
            return state;
        }

        public bool Equals(SearchOption other)
        {
            return BeltTier == other.BeltTier && ArmTier == other.ArmTier &&
                Shape == other.Shape && Routing == other.Routing && RowSpan == other.RowSpan &&
                Cluster == other.Cluster && PreferHistory == other.PreferHistory &&
                KeepOrder == other.KeepOrder && KeepLanes == other.KeepLanes &&
                MixedBelts == other.MixedBelts && AirBridge == other.AirBridge;
        }

        public override bool Equals(object obj) { return obj is SearchOption && Equals((SearchOption)obj); }
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = BeltTier;
                hash = hash * 31 + ArmTier;
                hash = hash * 31 + Shape;
                hash = hash * 31 + Routing;
                hash = hash * 31 + RowSpan;
                hash = hash * 31 + Cluster.GetHashCode();
                hash = hash * 31 + PreferHistory.GetHashCode();
                hash = hash * 31 + KeepOrder.GetHashCode();
                hash = hash * 31 + KeepLanes.GetHashCode();
                hash = hash * 31 + MixedBelts.GetHashCode();
                return hash * 31 + AirBridge.GetHashCode();
            }
        }
    }

    // Everything reachable here is a snapshot. No player, inventory or Unity callbacks.
    internal sealed class AutoPlan
    {
        internal const string LayoutProblem = "当前组合无法自动排布，请更换布局、外接中间品或调整目标。";
        internal string LayoutDetail { get; private set; }
        internal Action<string> Trace;
        void TraceChoice(string step, Result result)
        {
            if (Trace == null) return;
            var q = result.Pick;
            if (q == null) { Trace(step+" rejected "+result.Problem); return; }
            var b = q.Layouts.Pages[0];
            Trace(string.Format("{0} pages={1} first={2}x{3} largest={4} FitsPage={5} TransportBound={6:R} Safe={7} rate={8:R} backpressure={9} fatal={10} side={11}",
                step,q.Layouts.Pages.Count,b.dragBoxSize_x,b.dragBoxSize_y,q.LargestPage,
                q.Layouts.Pages.All(bp=>ChainSheets.FitsPage(bp,Stock)),q.TransportBound,
                Safe(q.Trial),PlantBalance.At(q.Trial.Rate,Product),q.Trial.Backpressure,
                q.Trial.FatalBlocked,q.Trial.SteadySideBlocked));
        }

        // Keep the failing geometry for diagnostics without exposing internal port/slot names.
        internal string DescribeFailure(Exception ex)
        {
            if (!(ex is System.IO.InvalidDataException))
                return ex.Message;
            LayoutDetail = ex.Message;
            return LayoutProblem;
        }

        // Keep a repeated, actionable failure instead of whichever template
        // happened to run last. Ties keep the original probe order.
        internal static string MainProblem(IEnumerable<string> failures, string fallback)
        {
            return failures.Where(message => !string.IsNullOrEmpty(message))
                .GroupBy(message => message)
                .OrderBy(group => group.Key == LayoutProblem)
                .ThenByDescending(group => group.Count())
                .Select(group => group.Key).FirstOrDefault() ?? fallback;
        }

        // Explain the actual veto on the selected candidate. Inventory and
        // optional layout advice are not evidence of a throughput failure.
        internal string Rejection(ChainSheets q)
        {
            foreach (var page in q.Layouts.Pages)
            {
                if (ChainSheets.FitsPage(page, Stock)) continue;
                string site = ChainSheets.SiteProblem(page, Stock);
                if (site != null) return site;
                if (page.dragBoxSize_y > 156)
                    return "蓝图高度 " + page.dragBoxSize_y + " 格超过纬线限制 156 格，请缩短产线或外接中间品。";
                return "单张蓝图需 " + page.buildings.Length + " 件，超过上限 " + Stock.Limit + " 件，请拆页或外接中间品。";
            }

            var trial = q.Trial;
            if (trial != null && trial.SteadySideBlocked > 0)
                return "副产物出口堵塞，请增加出料运力或持续消耗副产物。";
            if (q.TransportBound < .999999)
                return (q.TransferProblem ?? "运输能力不足") + "，请升级分拣器或传送带。";
            if (trial == null || trial.Seconds <= 0)
                return "尚未完成稳态产量验证，无法生成蓝图。";
            if (trial.FatalBlocked > 0)
                return "出料受阻，无法稳定达产，请增加出料运力或降低目标。";
            var shortage = trial.Lost.Where(pair => pair.Value > 0)
                .OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key).FirstOrDefault();
            if (trial.SteadyWaiting > 0 && shortage.Key > 0 && Stock.Name != null)
                return "产线等待 " + Stock.Name(shortage.Key) + " 进料，请检查供料和分拣运力。";
            double rate;
            if (trial.Rate.TryGetValue(Product, out rate) && rate < PerMinute * FlowResult.Target)
                return "稳态产量 " + rate.ToString("G6") + " 件/分，低于目标 " + PerMinute.ToString("G6") +
                    " 件/分，请提高供料运力或降低目标。";
            return "稳态产量未达标，请检查各工序的供料和出料能力。";
        }

        internal Stock Stock;
        internal Planner Recipes;
        internal SupplyChain Chain;
        internal int Product;
        internal ProbeBank Probes;
        internal int[] ItemIds=null;
        internal string Technology=null;
        internal double PerMinute;
        internal HashSet<int> Outside;
        internal Func<int, int> Family;
        internal sealed class Result
        {
            internal ChainSheets Pick;
            internal ChainSheets AlternativePages;
            internal Stock AlternativeEquipment;
            internal ConstructionCost AlternativeCost;
            internal void SwitchPages(){
                if(AlternativePages==null)return;
                var old=Pick;Pick=AlternativePages;AlternativePages=old;
                var cost=Current;Current=AlternativeCost;AlternativeCost=cost;
                if(AlternativeEquipment!=null){
                    var previous=Equipment;Equipment=AlternativeEquipment;AlternativeEquipment=previous;
                }
            }
            internal ConstructionCost Current;
            internal System.Collections.ObjectModel.ReadOnlyCollection<ConstructionCost> Alternatives;
            internal HashSet<int> AutomaticFeeds=new HashSet<int>();
            internal Stock Equipment;
            internal bool Complete;
            // One sheet is far too small for this line, whatever its shape.
            internal bool Hopeless;
            // The plan is final, but its comparison is still being drawn up.
            internal bool Preparing;
            // The comparison was broken off and takes another search.
            internal bool Unfinished;
            internal Result Copy(){return (Result)MemberwiseClone();}
            // Off and sprayed fractionation use different probabilities. Both
            // spray buttons are equivalent for this process.
            internal int[] FractionatorCounts;
            internal int Tested,Forecasts;
            internal double NoSprayRaw=0, CoatedAlternativeRaw;
            internal string SplitReason="";
            // The same process as modules, when a large line fits as well.
            internal Result Split;
            internal string Problem = "";
            // Paste the sheet this many times to make the whole order. All
            // figures of the model and the pick are those of one sheet.
            internal int Repeat=1;
            // Bring this in from outside when a whole line has no place.
            internal int Suggest;
        }

        // Never trade away a reachable production target for a smaller footprint.
        // Compare relative area and item costs so a grid cell is not treated
        // as a building. A candidate that meets the target gets no extra
        // credit for unused output capacity.
        internal static bool Safe(FlowResult trial) {
            return trial!=null && trial.Fulfilment>=FlowResult.Target && !trial.HasFatalStop;
        }

        // A zero-second analytical screen can rank a candidate but cannot
        // authorize publication, editing or construction.
        internal static bool Verified(ChainSheets q) {
            return q!=null && Safe(q.Trial) && q.Trial.Seconds>0 && q.TransportBound>=.999999;
        }

        // Analytical screens and rejected attempts may guide a retry, but
        // only measured, safe layouts can pass the final publication barrier.
        internal static ChainSheets Recommend(IEnumerable<ChainSheets> all,int limit=0,OptimizeWeights weights=null) {
            return Rank(all.ToList(),limit,false,weights??OptimizeWeights.Balanced).First();
        }

        // These are measured, buildable points. Do not let a smaller fleet
        // estimate win by requiring unavailable logistics technology.
        internal static List<ConstructionCost> Rank(List<ConstructionCost> points, OptimizeWeights weights,bool narrow) {
            var front=ConstructionCost.Pareto(points);
            var score=ConstructionCost.Scorer(front,weights);
            return front.OrderBy(x=>x.Missing).ThenBy(x=>x.Constraints)
                .ThenBy(x=>narrow?x.Height:0).ThenBy(x=>x.Unavailable)
                .ThenBy(score).ThenBy(x=>x.Pages).ThenBy(x=>x.Parts).ThenBy(x=>x.Area).ToList();
        }

        internal static List<ChainSheets> Rank(List<ChainSheets> all,int limit,bool narrow,OptimizeWeights weights,bool readable=false) {
            Func<ChainSheets,bool> over=q=>limit>0&&q.LargestPage>limit;
            // Legacy staged malls refill finite product bins. Their normal
            // end-of-batch stops have no bearing on continuous-line safety.
            bool batch=all.Any(q=>q.Level.Count>0)&&all.All(q=>!q.Single&&!q.Modular);
            Func<ChainSheets,int> risk=q=>batch||Safe(q.Trial)?0:q.Trial.HasFatalStop?2:1;
            // Normalize only against comparable feasible plans. A tiny,
            // starved candidate cannot distort the scale of any objective.
            var ranked=all.OrderBy(over).ThenBy(risk).ThenByDescending(q=>Safe(q.Trial)?1:Math.Min(1,q.Trial.Fulfilment))
                .ThenBy(q=>q.Missing).ThenBy(q=>q.Constraints.Count)
                .ThenBy(q=>narrow?q.Layouts.Pages[0].dragBoxSize_y:0);
            var eligible=all.Where(q=>Safe(q.Trial)&&!over(q)).ToList();
            if(eligible.Count==0)eligible=all;
            int missing=eligible.Min(q=>q.Missing);
            var minima=Objective.Min(eligible.Where(q=>q.Missing==missing).Select(q=>q.Metrics));
            bool aligned=weights.Area<.42 && eligible.Any(q=>!q.Staggered && q.Missing==missing && !over(q));
            ranked=ranked.ThenBy(q=>aligned && q.Staggered?1:0);
            return ranked.ThenBy(q=>batch?q.Layouts.Pages.Count:0).ThenBy(q=>q.Metrics.Score(weights,minima)+
                (readable && q.Trial!=null && q.Trial.Seconds>0 && !batch ? (weights.Area+weights.Parts)*q.Readability : 0)).ThenBy(q=>q.Layouts.Pages.Count)
                .ThenBy(q=>q.Parts).ThenBy(q=>q.Area).ThenBy(q=>q.FeedSplitters).ThenBy(q=>q.Power).ToList();
        }

        internal void PublishChecked(Result result,Action<Result> output,Func<bool> canceled){Publish(result,output,canceled);}
        void Publish(Result result,Action<Result> output,Func<bool> canceled) {
            var q=result.Pick;
            if(q!=null&&Stock.Single){
                double outputRate;
                if(!Verified(q)||
                    !q.Trial.Rate.TryGetValue(Product,out outputRate)||!(outputRate>=PerMinute*FlowResult.Target)||
                    q.Layouts.Pages.Any(bp=>!ChainSheets.FitsPage(bp,Stock))){
                    TraceChoice("Publish veto",result);
                    if(result.Complete)output(new Result{Complete=true,Tested=result.Tested,Forecasts=result.Forecasts,
                        Problem=Rejection(q)});
                    return;
                }
                if(Probes==null||!Probes.Checked.Contains(q.Layouts)){
                    foreach(var page in q.Layouts.Pages){
                        if(canceled())return;
                        if(!q.SpecialLine&&!q.IntegratedMall)Layout.GroundOpenEnds(page);
                        Layout.Validate(page);Layout.ValidatePowerClearance(page);
                        var copy=BlueprintCopy.Of(page);
                        if(copy==null)throw new System.IO.InvalidDataException("蓝图序列化往返失败");
                        Layout.Validate(copy);Layout.ValidatePowerClearance(copy);
                    }
                    if(Probes!=null)Probes.Checked.Add(q.Layouts);
                }
                if(Stock.Inlets!=null)q.CheckInlets(Stock);
                q.Raw=RawValuation.Total(Recipes,q.NetInlets);
                if(result.AlternativePages!=null)result.AlternativePages.Raw=q.Raw;
            }
            // RecipeSearch owns the final bid when probing several processes.
            // A standalone request has no front and publishes here instead.
            if(Probes==null && Stock.Single && result.Complete && q!=null && !q.IsMatrix && !q.IsSeam && !q.InSections &&
                !q.SpecialLine && !q.IntegratedMall && q.Single && result.Equipment!=null &&
                result.AlternativePages==null)
                result.Pick=q.MatrixBid(this,result.Equipment,canceled,ref result.Forecasts);
            TraceChoice("Publish",result);
            output(result);
        }

        // Recheck a saved goal or an integrated shop without publishing
        // intermediate layouts. The simulation uses only the frozen stock.
        internal static ChainSheets BestGoal(SupplyChain plan,Stock stock,ChainSheets initial,Func<bool> stop)
        {
            if(stop())throw new OperationCanceledException();
            var first=initial.Evaluated(plan,stock,stop);
            var choices=new List<ChainSheets>{first};
            Action<Func<ChainSheets>> consider=build=>{
                if(stop())throw new OperationCanceledException();
                try{
                    var candidate=build();
                    if(candidate==null||stop())return;
                    if(stock.Limit>0&&candidate.Parts>Math.Max(first.Parts,stock.Limit))return;
                    choices.Add(candidate.Evaluated(plan,stock,stop));
                }catch(InvalidOperationException){}
                catch(System.IO.InvalidDataException){}
            };
            if(first.Single&&!first.IntegratedMall){
                // Longer networks cost more to simulate. Bound the search
                // by machine count, and check cancellation between variants.
                int size=first.Units.Values.Sum(group=>group.Count);
                int count=size<=80?6:size<=160?3:2;
                for(int variant=0;variant<count;variant++){
                    if(first.Single&&first.Variant==variant)continue;
                    var attempt=stock.Fresh();attempt.Variant=variant;
                    consider(()=>ChainSheets.One(plan,attempt));
                }
            }
            if(stop())throw new OperationCanceledException();
            return Recommend(choices,stock.Limit,stock.Weights);
        }

        // Start with the inventory-aware mix. Probe the remaining unlocked transport
        // grades before spending the larger search budget on the leading combination.
        IEnumerable<int> Tiers(int[] pool, int manual)
        {
            yield return manual;
            if (manual != 0)
                yield break;
            for (int k = 0; k < pool.Length; k++)
            {
                if (!Stock.Unlocked(pool[k]))
                    continue;
                if (!Stock.InGame && k == 0)
                    continue;
                yield return k + 1;
            }
        }

        List<ChainSheets> PreferFitting(List<ChainSheets> candidates)
        {
            var fitting = candidates.Where(q => ChainSheets.FitsPage(q.Layouts.Pages[0], Stock)).ToList();
            return fitting.Count == 0 ? candidates : fitting;
        }

        ChainSheets BestSingle(List<ChainSheets> candidates)
        {
            return Rank(PreferFitting(candidates),Stock.Limit,Stock.Narrow,Stock.Weights).First();
        }

        double HistoryDistance(ChainSheets layout)
        {
            double count = Math.Max(1, layout.Units.Sum(p => p.Value.Count));
            return Math.Abs(layout.Area / count - Stock.RefArea) / Math.Max(10, Stock.RefArea)
                + Math.Abs(Stock.Belts.Sum(id => layout.BillCount(id)) / count - Stock.RefBelts) / Math.Max(5, Stock.RefBelts)
                + Math.Abs(layout.FeedSplitters / count - Stock.RefForks)
                + Math.Abs(layout.FeedPilers / count - Stock.RefPiles)
                + 3 * Math.Abs(layout.Linked / count - Stock.RefDirect);
        }

        // A row swap can save belt length yet miss the selected rectangle.
        // Sample each embedding only once per manufacturing process. The
        // inventory snapshot is immutable for the lifetime of this probe bank.
        List<ChainSheets> FloorChoices(Func<bool> stop)
        {
            if (Probes!=null && Probes.Planar!=null) return Probes.Planar;
            var choices=new List<ChainSheets>();
            if (Probes!=null) Probes.Planar=choices;
            var setup=Stock.Fresh();
            // At a two-cell direct handoff choose the lowest unlocked arm
            // that can carry one machine's demand through one socket.
            if(setup.ArmTier==0 && !setup.InGame && setup.Spray==0 && setup.Dock==0 && Chain.Steps.Count()<=9){
                double peak=Chain.Steps.Select(n=>n.Rate*Math.Max(1,n.Recipe.Qty.DefaultIfEmpty(1).Max()/
                    (double)n.Recipe.Amount(n.Id))/(n.Kind==2 ? 1 : Math.Max(1,n.Machines.Count))).DefaultIfEmpty(0).Max();
                for(int tier=1;tier<=Stock.Arms.Length;tier++){
                    int id=Stock.Arms[tier-1];
                    if(setup.Unlocked(id)&&ArmTransport.Rate(setup,id,2)+1e-7>=peak){setup.ArmTier=tier;break;}
                }
            }
            foreach(var map in FloorPlan.Search(Chain,setup,stop))
            {
                if(stop())throw new OperationCanceledException();
                try
                {
                    var page=ChainSheets.AssembleOne(Chain,setup.Fresh(),false,false,map);
                    page.FloorArm=setup.ArmTier;
                    if(!ChainSheets.FitsPage(page.Layouts.Pages.Single(),Stock)||page.TransportBound<.999999)continue;
                    page.Raw=RawValuation.Total(Recipes,page.NetInlets);
                    if(choices.Any(p=>p.Area<=page.Area && p.Parts<=page.Parts && p.Missing<=page.Missing))continue;
                    page.Trial=page.ForecastLine(Chain,setup,stop,false,true);
                    if(!Verified(page))continue;
                    // A multi-tap inlet, or an intermediate shared by two
                    // consumers, can be safe at saturation but starve its tail.
                    if(Chain.NeedsSorterTrial || map.Lanes.Any(l=>l.Taps.Count(t=>!t.Supply)>1) ||
                        map.Links.Length>0){
                        var feed=Chain.Active.Where(n=>n.Recipe==null&&n.Import>1e-8).ToDictionary(n=>n.Id,n=>n.Import);
                        if(!page.PassSupply(Chain,setup,feed,stop,Product,PerMinute))continue;
                    }
                    choices.Add(page);
                }
                catch(InvalidOperationException ex){if(Trace!=null)Trace("Floor "+ex.Message);}
                catch(System.IO.InvalidDataException ex){if(Trace!=null)Trace("Floor "+ex.Message);}
            }
            return choices;
        }

        internal Result SolveOne(int size, Func<bool> stop)
        {
            var planar=Stock.Inlets==null?FloorChoices(stop):new List<ChainSheets>();
            Result fallback=null;
            if(Stock.Inlets==null && Product==GameIds.BlueMatrix && (Stock.Limit>0&&Stock.Limit<=300 || ChainSheets.MayRepeat(Stock))
                && Layout.CanPackBlue(Chain,Stock)){
                try{
                    var stock=Stock.Fresh();
                    var packed=ChainSheets.AssembleOne(Chain,stock,true);
                    if(stop())throw new OperationCanceledException();
                    if(ChainSheets.FitsPage(packed.Layouts.Pages[0],Stock)&&packed.TransportBound>=.999999){
                        packed.Trial=packed.Forecast(Chain,stock,stop);
                        if(Verified(packed))
                            fallback=new Result{Pick=packed,Equipment=Stock.Fresh(),Complete=true,Tested=1,Forecasts=1};
                    }
                }catch(InvalidOperationException ex){if(Trace!=null)Trace("Blue "+ex.Message);}
                catch(System.IO.InvalidDataException ex){if(Trace!=null)Trace("Blue "+ex.Message);}
            }
            // A small all-direct block has already been measured. There is
            // no intervening conveyor for a row-order probe to shorten.
            if(planar.Count>0 && !Stock.Narrow && Chain.Stages<=4 &&
                planar.Any(p=>p.Missing==0 && p.Constraints.Count==0 && p.Linked>=Chain.Stages-1 &&
                    p.Parts<=32 && p.Area<=100 && p.Layouts.Pages[0].buildings.All(b=>b.localOffset_z==0)) &&
                Chain.Steps.All(n=>n.Machines.Count==1)){
                var block=Rank(planar,Stock.Limit,Stock.Narrow,Stock.Weights,true).First();
                var transport=Stock.Fresh();transport.ArmTier=block.FloorArm;
                return new Result{Pick=block,Equipment=transport,Complete=true,
                    Tested=planar.Count,Forecasts=planar.Count};
            }
            var first = fallback ?? FitSingle(SearchSingle(size, stop, false),stop);
            if(planar.Count>0){
                var pool=new List<ChainSheets>(planar);
                if(first.Pick!=null)pool.Add(first.Pick);
                var winner=Rank(PreferFitting(pool),Stock.Limit,Stock.Narrow,Stock.Weights,true).First();
                if(winner.Planar){
                    first.Pick=winner;first.Equipment=Stock.Fresh();first.Equipment.ArmTier=winner.FloorArm;
                    first.Complete=true;first.Problem=null;
                }
                first.Tested+=planar.Count;first.Forecasts+=planar.Count;
            }
            CheckSorterSupply(first,stop);
            TraceChoice("SolveOne", first);
            if (stop()) throw new OperationCanceledException();
            if (first.Pick != null && Safe(first.Pick.Trial) && first.Pick.TransportBound>=.999999 && ChainSheets.FitsPage(first.Pick.Layouts.Pages[0], Stock))
                return first;

            if(first.Hopeless)throw new InvalidOperationException(first.Problem);

            var original = FitSingle(SearchSingle(size, stop, true),stop);
            CheckSorterSupply(original,stop);
            TraceChoice("KeepOrder+KeepLanes", original);
            if (stop()) throw new OperationCanceledException();
            bool fits = original.Pick != null && Safe(original.Pick.Trial) && original.Pick.TransportBound>=.999999 && ChainSheets.FitsPage(original.Pick.Layouts.Pages[0], Stock);
            if (!fits && !Stock.KeepLanes && Stock.Routing <= 1)
            {
                // Try order and lane compaction independently before splitting.
                var rescue = Chain.NeedsSorterTrial ? TryFullRow(original, stop, false) : null;
                // A row with no spare sockets can require unlocked splitters
                // even if the backpack doesn't currently contain them.
                if (rescue == null && Stock.InGame && Stock.Routing == 0 && Stock.Unlocked(GameIds.Splitter) &&
                    Chain.Steps.Any(n => n.Kind < 2 && n.Recipe.In.Length + n.Recipe.Out.Length >= 6))
                    rescue = TryFullRow(original, stop, true);
                // A saturated machine face can leave the first parallel
                // ordering short of supply even with enough installed arms.
                // Keep the selected machine family and all transport locks.
                if (rescue == null && Chain.NeedsSorterTrial && Stock.Routing == 0 &&
                    Stock.Unlocked(GameIds.Splitter) && !Stock.IntegratedMall && Stock.Feed == 0 &&
                    Chain.Steps.Any(n => n.NearestInputs && n.Kind < 2 && n.Recipe.In.Length + n.Recipe.Out.Length >= 6))
                {
                    if (!Stock.InGame) rescue = TryFullRow(original, stop, true);
                    if (rescue == null) rescue = TryFullRow(original, stop, true, 1);
                    if (rescue == null) rescue = TryFullRow(original, stop, true, 0, true);
                    if (rescue == null && Stock.RowSpan == 0)
                        rescue = TryFullRow(original, stop, true, 3, true, Layout.MatrixWidths(Chain, Stock).Min());
                }
                if (rescue != null)
                {
                    rescue.Tested += first.Tested;
                    rescue.Forecasts += first.Forecasts;
                    return rescue;
                }
            }
            if (first.Pick == null && original.Pick == null)
                throw new InvalidOperationException(first.Problem);
            var chosen = fits || first.Pick == null ? original : first;
            chosen.Tested = first.Tested + original.Tested;
            chosen.Forecasts = first.Forecasts + original.Forecasts;
            return chosen;
        }

        Result TryFullRow(Result attempts, Func<bool> stop, bool branch, int variant = -1, bool retain = false, int width = 0)
        {
            if (stop()) throw new OperationCanceledException();
            var state = Stock.Fresh();
            state.ArmTier = Tiers(Stock.Arms, Stock.ArmTier).Max();
            state.BeltTier = Tiers(Stock.Belts, Stock.BeltTier).Max();
            state.KeepOrder = !branch || Stock.KeepOrder || retain;
            if (width > 0) state.RowSpan = width;
            state.Routing = branch ? 0 : 1;
            state.PlanMissingTrunks = branch && Stock.InGame;
            if (variant >= 0) state.Variant = variant;
            attempts.Tested++;
            try
            {
                var page = ChainSheets.One(Chain, state, Probes == null ? null : Probes.Coverage);
                if (page.TransportBound >= .999999 && ChainSheets.FitsPage(page.Layouts.Pages[0], Stock) &&
                    Layout.PasteClearance(page.Layouts.Pages[0]))
                {
                    attempts.Forecasts++;
                    page.Trial = page.ForecastLine(Chain, state, stop, false, true);
                    if (Verified(page))
                    {
                        var candidate = new Result { Pick = page, Equipment = state, Complete = true };
                        CheckSorterSupply(candidate, stop, true);
                        attempts.Forecasts += candidate.Forecasts;
                        if (candidate.Pick != null)
                        {
                            candidate.Tested = attempts.Tested;
                            candidate.Forecasts = attempts.Forecasts;
                            return candidate;
                        }
                    }
                }
            }
            catch (InvalidOperationException ex) { if (Trace != null) Trace(DescribeFailure(ex)); }
            catch (System.IO.InvalidDataException ex) { if (Trace != null) Trace(DescribeFailure(ex)); }
            if (stop()) throw new OperationCanceledException();
            return null;
        }

        // A saturated tap can pass the aggregate transfer bound but still
        // starve its neighbour on a finite raw supply. Check both row orders
        // before admitting a sorter-limited line to the recipe/cache front.
        void CheckSorterSupply(Result result,Func<bool> stop,bool force=false)
        {
            var q=result.Pick;
            if(!force && !Chain.NeedsSorterTrial || !Verified(q) || !q.Single || q.PackedSupply ||
                !ChainSheets.FitsPage(q.Layouts.Pages[0],Stock))return;
            if(stop())throw new OperationCanceledException();
            if(Probes!=null && Probes.SorterSupplied.Contains(q.Layouts))return;
            var feed=Chain.Active.Where(n=>n.Recipe==null && n.Import>0).ToDictionary(n=>n.Id,n=>n.Import);
            result.Forecasts++;
            bool passed=q.PassSupply(Chain,result.Equipment,feed,stop,Product,PerMinute);
            if(stop())throw new OperationCanceledException();
            if(passed){
                if(Probes!=null)Probes.SorterSupplied.Add(q.Layouts);
                return;
            }
            result.Pick=null;
            result.Problem="分拣负载较高，未通过满供和按需供料验证。";
        }

        // A verified line above the paste cap still has a chance to fit
        // before the planner allocates a second page or a station.
        Result FitSingle(Result result, Func<bool> stop)
        {
            if (Verified(result.Pick) && !ChainSheets.FitsPage(result.Pick.Layouts.Pages[0],Stock))
            {
                result.Pick = result.Pick.CompactFinal(this,result.Equipment,stop,ref result.Forecasts);
                // A cap equal to a previously published, refined bill can
                // reject the template before it reaches Front.Pack. Allow the
                // same guarded transformation while the draft is still here.
                if(Stock.Limit>0 && result.Pick.Parts>Stock.Limit && result.Pick.Parts<=2L*Stock.Limit)
                    result.Pick=result.Pick.PolishPage(Chain,result.Equipment,stop,false,ref result.Forecasts,this);
            }
            return result;
        }

        Result SearchSingle(int size, Func<bool> stop, bool original)
        {
            var candidates = new List<ChainSheets>();
            var settings = new Dictionary<ChainSheets, Stock>();
            var seen = new HashSet<SearchOption>();
            var failures = new List<string>();
            var shared=Probes==null?null:original?Probes.Original:Probes.Normal;
            var samples=new Dictionary<ChainSheets,ProbeBank.Probe>();
            // Lines that the search is about to ask for, drawn side by side.
            // It still takes them one by one, so one that it does not reach
            // after all changes nothing.
            var drawn=new Dictionary<SearchOption,ProbeBank.Probe>();
            double over=double.PositiveInfinity;
            Func<SearchOption,ProbeBank.Probe> draw=option=>{
                var state=option.Apply(Stock,original);
                try{
                    var line=ChainSheets.One(Chain,state,Probes==null?null:Probes.Coverage);
                    if(stop())return null;
                    // Shortlist only. Never publish an analytical estimate.
                    line.Trial=Screen(Chain,line);
                    line.Raw=RawValuation.Total(Recipes,line.NetInlets);
                    return new ProbeBank.Probe{Layout=line,Settings=state};
                }catch(InvalidOperationException ex){
                    var large=ex as TooLarge;
                    return new ProbeBank.Probe{Error=DescribeFailure(ex),Over=large==null?0:large.Over};
                }catch(System.IO.InvalidDataException ex){return new ProbeBank.Probe{Error=DescribeFailure(ex)};}
            };
            Action<IEnumerable<SearchOption>> ahead=options=>{
                if(Workers.Helpers==0)return;
                var open=options.Distinct().Where(o=>!seen.Contains(o)&&!drawn.ContainsKey(o)&&
                    (shared==null||!shared.ContainsKey(o))).ToArray();
                if(open.Length<2)return;
                var lines=Workers.Map(open.Length,i=>stop()?null:draw(open[i]));
                for(int i=0;i<open.Length;i++)if(lines[i]!=null)drawn.Add(open[i],lines[i]);
            };
            // A line that cannot be drawn is tried once more with serial routing.
            Action<IEnumerable<SearchOption>> bothWays=options=>{
                var all=options.ToArray();
                ahead(all);
                ProbeBank.Probe line;
                ahead(all.Where(o=>o.Routing==0&&drawn.TryGetValue(o,out line)&&line.Error!=null).Select(o=>o.WithRouting(1)));
            };
            Action<SearchOption> probe = option =>
            {
                if (stop() || !seen.Add(option))
                    return;
                ProbeBank.Probe saved;
                if(shared!=null&&shared.TryGetValue(option,out saved)){
                    if(saved.Error!=null){failures.Add(saved.Error);if(saved.Over>0)over=Math.Min(over,saved.Over);return;}
                    var copy=saved.Layout.RankingCopy();
                    var settingsCopy=saved.Settings.Fresh();
                    settingsCopy.Weights=Stock.Weights;
                    settings[copy]=settingsCopy;samples[copy]=saved;candidates.Add(copy);
                    return;
                }
                ProbeBank.Probe line;
                if(!drawn.TryGetValue(option,out line))line=draw(option);
                if(line==null)return;
                if(line.Error!=null){
                    failures.Add(line.Error);
                    if(line.Over>0)over=Math.Min(over,line.Over);
                    if(shared!=null)shared[option]=line;
                    return;
                }
                var result=line.Layout;
                settings[result]=line.Settings;
                candidates.Add(result);
                if(shared!=null&&Probes.Parts+result.Parts<=32000){
                    Probes.Parts+=result.Parts;
                    shared[option]=samples[result]=new ProbeBank.Probe{Layout=result.RankingCopy(),Settings=line.Settings};
                }
            };
            Action<SearchOption> check = option =>
            {
                int before = candidates.Count;
                probe(option);
                // A plain shape is not a substitute for a clustered attempt
                // when deciding whether to retry it with serial routing.
                if (option.Routing == 0 && before == candidates.Count && !stop() &&
                    (option.Cluster || !candidates.Any(q => q.Variant == option.Shape &&
                        settings[q].BeltTier == option.BeltTier && settings[q].ArmTier == option.ArmTier)))
                    probe(option.WithRouting(1));
            };
            var beltTiers = Tiers(Stock.Belts, Stock.BeltTier).Reverse().ToList();
            var arms = Tiers(Stock.Arms, Stock.ArmTier).ToList();
            if (Stock.InGame)
            {
                beltTiers.Remove(Stock.BeltTier);
                beltTiers.Insert(0, Stock.BeltTier);
            }

            bothWays(beltTiers.SelectMany(b=>new[]{arms[0],arms.Last()},(b,a)=>new SearchOption(b,a,0,Stock.Routing)));
            foreach (int beltTier in beltTiers)
            {
                if (stop())
                    throw new OperationCanceledException();
                int arm = arms[0];
                check(new SearchOption(beltTier, arm, 0, Stock.Routing));
                if (arms.Count > 1)
                    check(new SearchOption(beltTier, arms.Last(), 0, Stock.Routing));
            }

            if (stop())
                throw new OperationCanceledException();
            // Far too large with every belt and sorter. The steps go on their
            // own sheets then, and the other shapes only cost time.
            if(candidates.Count==0 && over>=TooLarge.Hopeless && over<double.PositiveInfinity &&
                (ChainSheets.MaySplit(Stock) || ChainSheets.MayRepeat(Stock)))
                return new Result{Problem=MainProblem(failures,"当前原料和设备无法组成一张图"),Hopeless=true};
            if (candidates.Count == 0)
            {
                foreach (int beltTier in beltTiers)
                    for (int shapeIndex = 1; shapeIndex <= 5 && !stop() && candidates.Count == 0; shapeIndex++)
                    {
                        check(new SearchOption(beltTier, arms[0], shapeIndex, Stock.Routing));
                        if (arms.Count > 1 && candidates.Count == 0)
                            check(new SearchOption(beltTier, arms.Last(), shapeIndex, Stock.Routing));
                        if (candidates.Count == 0 && Stock.RowPolicy == 0)
                            probe(new SearchOption(beltTier, arms[0], shapeIndex, Stock.Routing, cluster: true));
                    }

                if (stop())
                    throw new OperationCanceledException();
            }

            if (candidates.Count == 0)
                return new Result { Problem = MainProblem(failures, "当前原料和设备无法组成一张图") };
            var lead = settings[BestSingle(candidates)];
            ahead(arms.Select(a=>new SearchOption(lead.BeltTier,a,lead.Variant,Stock.Routing,cluster:lead.Cluster)));
            foreach (int arm in arms)
                check(new SearchOption(lead.BeltTier, arm, lead.Variant, Stock.Routing, cluster: lead.Cluster));
            if(stop())throw new OperationCanceledException();
            var first = BestSingle(candidates);
            lead=settings[first];
            int rounds=size<=110?6:size<=220?4:3;
            bool shorter=Stock.RowPolicy==0 && Stock.RowSpan==0 && size>=4 && first.FeedPilers==0 && Stock.Routing==0;
            ahead(Enumerable.Range(1,rounds-1).Select(shape=>new SearchOption(lead.BeltTier,lead.ArmTier,shape,Stock.Routing)).Concat(
                !shorter?new SearchOption[0]:new[]{
                    new SearchOption(lead.BeltTier,lead.ArmTier,0,Stock.Routing,rowSpan:24),
                    new SearchOption(lead.BeltTier,lead.ArmTier,1,Stock.Routing,rowSpan:32),
                    new SearchOption(lead.BeltTier,lead.ArmTier,2,Stock.Routing,rowSpan:20),
                    new SearchOption(lead.BeltTier,lead.ArmTier,0,Stock.Routing,cluster:true,rowSpan:24)}).Concat(
                Stock.Cluster || Stock.RowPolicy==1 || first.FeedPilers!=0 || Stock.Routing!=0?new SearchOption[0]:
                    new[]{0,1,2}.Take(size>150?1:3).Select(v=>new SearchOption(lead.BeltTier,lead.ArmTier,v,Stock.Routing,cluster:true))));
            for (int shape = 1; shape < rounds && !stop(); shape++)
                check(new SearchOption(lead.BeltTier, lead.ArmTier, shape, Stock.Routing));
            if(shorter) {
                // Shorter rows may fit where a long run hits a site edge.
                probe(new SearchOption(lead.BeltTier, lead.ArmTier, 0, Stock.Routing, rowSpan: 24));
                probe(new SearchOption(lead.BeltTier, lead.ArmTier, 1, Stock.Routing, rowSpan: 32));
                probe(new SearchOption(lead.BeltTier, lead.ArmTier, 2, Stock.Routing, rowSpan: 20));
                probe(new SearchOption(lead.BeltTier, lead.ArmTier, 0, Stock.Routing, cluster: true, rowSpan: 24));
            }
            if(!Stock.Cluster && Stock.RowPolicy!=1 && first.FeedPilers==0 && Stock.Routing==0){
                foreach(int v in new[]{0,1,2}.Take(size>150?1:3))
                    probe(new SearchOption(lead.BeltTier, lead.ArmTier, v, Stock.Routing, cluster: true));
            }
            if(stop())throw new OperationCanceledException();
            first=BestSingle(candidates);lead=settings[first];
            if(Stock.Routing==0&&candidates.Any(c=>c.FeedSplitters>0)){
                var forms=Enumerable.Range(0,first.FeedPilers>0?6:3).Concat(new[]{first.Variant,5}).Distinct().ToArray();
                ahead(forms.SelectMany(v=>first.FeedPilers>0?new[]{1,2}:new[]{1},(v,r)=>new SearchOption(lead.BeltTier,lead.ArmTier,v,r)));
                foreach(int v in forms){
                    probe(new SearchOption(lead.BeltTier, lead.ArmTier, v, 1));
                    if(first.FeedPilers>0)probe(new SearchOption(lead.BeltTier, lead.ArmTier, v, 2));
                }
                // A stacked lead skips the direct-link probes above. When an
                // unstacked routing now leads, try them once: gears at 720/min
                // on basic belts drop from 324 to 167 parts.
                first=BestSingle(candidates);lead=settings[first];
                if(!Stock.Cluster&&Stock.RowPolicy!=1&&first.FeedPilers==0&&!lead.Cluster)
                    foreach(int v in new[]{0,1,2}.Take(size>150?1:3))
                        probe(new SearchOption(lead.BeltTier, lead.ArmTier, v, lead.Routing, cluster: true));
            }
            if(Stock.AirBridge&&!original&&Stock.Dock==0&&Stock.CanDeliver){
                probe(new SearchOption(lead.BeltTier, lead.ArmTier, lead.Variant, lead.Routing, airBridge: true));
                int nextShape = lead.Variant == 5 ? 0 : lead.Variant + 1;
                probe(new SearchOption(lead.BeltTier, lead.ArmTier, nextShape, lead.Routing, airBridge: true));
            }
            if(Stock.PreferHistory&&Stock.RefCount>0){
                probe(new SearchOption(lead.BeltTier, lead.ArmTier, first.Variant, Stock.Routing, preferHistory: true));
                if (Stock.RowPolicy == 0)
                    probe(new SearchOption(lead.BeltTier, lead.ArmTier, first.Variant, Stock.Routing,
                        cluster: true, preferHistory: true));
            }
            if(stop())throw new OperationCanceledException();
            int k=size>140?4:size>60?5:6;
            var ranked=Shortlist(PreferFitting(candidates),Stock.Limit,Stock.Narrow);
            var full=new List<ChainSheets>();
            int forecasts=0;
            var untried=new ChainSheets[0];
            FlowResult[] flows=null;
            Action<ChainSheets> simulate=q=>{
                if(stop())throw new OperationCanceledException();
                if(full.Contains(q))return;
                ProbeBank.Probe saved;
                samples.TryGetValue(q,out saved);
                if(saved!=null&&saved.Sample!=null)q.Trial=saved.Sample;
                else{
                    int i=Array.IndexOf(untried,q);
                    q.Trial=i>=0&&flows[i]!=null?flows[i]:q.ForecastLine(Chain,settings[q],stop,false,true);
                    forecasts++;
                    if(saved!=null)saved.Sample=q.Trial;
                }
                if(stop())throw new OperationCanceledException();
                full.Add(q);
            };
            // Protect the simple transport alternative against splitter starvation.
            var serial=ranked.FirstOrDefault(q=>q.FeedSplitters==0);
            var priority=ranked.Take(k-1).ToList();
            if(first.FeedPilers>0){
                var plain=ranked.FirstOrDefault(q=>q.FeedPilers==0);
                if(plain!=null)priority.Insert(0,plain);
            }
            if(serial!=null&&!priority.Contains(serial))priority.Add(serial);
            if(Stock.PreferHistory&&Stock.RefCount>0){
                var close=ranked.Where(c=>settings[c].PreferHistory).OrderBy(HistoryDistance).FirstOrDefault();
                if(close!=null)priority.Insert(0,close);
            }
            var shortlist=priority.Concat(ranked).Distinct().Take(k).ToArray();
            untried=shortlist.Where(q=>{
                ProbeBank.Probe saved;
                return !samples.TryGetValue(q,out saved)||saved.Sample==null;
            }).ToArray();
            flows=Workers.Map(untried.Length,i=>stop()?null:untried[i].ForecastLine(Chain,settings[untried[i]],stop,false,true));
            foreach(var q in shortlist)simulate(q);
            var best=BestSingle(full);
            if(!Safe(best.Trial)||best.TransportBound<.999999){
                // Fallback for dynamic starvation. Keep a separate, bounded
                // budget for the fastest safe grade and unshared transports.
                int direct=Stock.Routing==0?1:Stock.Routing;
                int fast=beltTiers.Max();
                // Retry distinct turn orders on uniform belts. A slower arm
                // can share an intake more fairly than a saturated first tap.
                var alternatives = new List<SearchOption>();
                foreach (int shape in new[] { 2, 5, 0, 1, 3, 4 })
                {
                    if (shape == 3)
                        alternatives.Add(SearchOption.UniformRows(fast, arms[0], shape, Stock.Routing));
                    alternatives.Add(SearchOption.UniformRows(fast, arms[0], shape, direct));
                }
                foreach (int belt in beltTiers)
                {
                    if (arms.Contains(2)) alternatives.Add(SearchOption.UniformRows(belt, 2, 2, direct));
                    if (Stock.RowPolicy == 0)
                        alternatives.Add(SearchOption.UniformRows(belt, arms[0], 4, direct, cluster: true));
                    alternatives.Add(SearchOption.UniformRows(belt, arms.Max(), best.Variant, Stock.Routing));
                }
                // First try the shorter corridors. Only replay templates that
                // actually moved a lane (or failed geometry) if still starved.
                // Only shorten the retry list for an irreversible failure.
                if(best.Trial.HasFatalStop&&ChainSheets.MaySplit(Stock))
                    alternatives=alternatives.Take(2).Concat(alternatives.Where(opt=>opt.ArmTier==arms.Max()).Take(2)).ToList();
                // The uniform retry bank disables mixed belts. In the
                // original geometry, first measure the short serial rows
                // with the original grades, even when they were screened
                // out of the first shortlist. Transit times affect sharing.
                if(original && Stock.BeltTier==0){
                    foreach(int shape in new[]{2,5}){
                        probe(new SearchOption(fast, arms[0], shape, direct));
                        var mixed=candidates.FirstOrDefault(q=>{
                            var st=settings[q];
                            return st.MixedBelts && st.Variant==shape && st.Cluster==Stock.Cluster &&
                                st.Routing==direct && st.BeltTier==fast && st.ArmTier==arms[0];
                        });
                        if(mixed==null||!ChainSheets.FitsPage(mixed.Layouts.Pages[0],Stock)||mixed.TransportBound<.999999)continue;
                        simulate(mixed);
                        if(Safe(mixed.Trial)){best=mixed;break;}
                    }
                }
                var retry = new List<SearchOption>();
                foreach (bool keepLanes in new[] { false, true })
                {
                    if (Safe(best.Trial)&&best.TransportBound>=.999999) break;
                    if (keepLanes && (original || retry.Count == 0))
                        break;
                    // Spend at most one more shortlist on old lanes. Try a
                    // different sorter speed before repeating every turn order.
                    var attempts = !keepLanes ? alternatives : retry
                        .OrderByDescending(o => o.BeltTier == fast && o.ArmTier != arms[0] && o.Routing == direct)
                        .Take(k).ToList();
                    int turn=0;
                    foreach (var opt in attempts)
                    {
                        if (stop()) throw new OperationCanceledException();
                        // One of these often settles it, so only a few at once.
                        if(turn++%3==0)ahead(attempts.Skip(turn-1).Take(3));
                        int previous = candidates.Count;
                        probe(opt);
                        var q = previous == candidates.Count ? null : candidates.Last();
                        if (!original && !keepLanes && (q == null || q.Repacked || q.Trial.Seconds==0&&best.Trial.HasFatalStop))
                            retry.Add(opt.WithOriginalLanes());
                        if (q == null) continue;
                        simulate(q);
                        if (Safe(q.Trial) && q.TransportBound>=.999999 && ChainSheets.FitsPage(q.Layouts.Pages[0], Stock))
                            break;
                    }
                    best = BestSingle(full);
                    if (Safe(best.Trial)&&best.TransportBound>=.999999) break;
                }
            }
            if(Stock.PreferHistory&&Stock.RefCount>0&&!Stock.Narrow){
                var close=PreferFitting(full).Where(c=>Safe(c.Trial)&&c.TransportBound>=.999999&&c.Missing<=best.Missing&&c.Constraints.Count<=best.Constraints.Count&&
                    c.Trial.Fulfilment>=best.Trial.Fulfilment-1e-6&&c.Area<=best.Area*1.25&&c.Parts<=best.Parts*1.2&&
                    (Stock.Limit<=0||c.Parts<=Stock.Limit||best.Parts>Stock.Limit));
                best=close.OrderBy(HistoryDistance).ThenByDescending(c=>settings[c].PreferHistory).FirstOrDefault()??best;
            }
            // The raw single-page result is also used in diagnostics.
            // Re-measure the best rejected line for a meaningful explanation.
            if(!stop()&&best.Trial.HasFatalStop&&!ChainSheets.MaySplit(Stock)){
                best.Trial=best.ForecastLine(Chain,settings[best],stop);
                forecasts++;
            }
            if(!stop()&&best.Trial.Fulfilment<FlowResult.Target&&Chain.Stages>2&&!ChainSheets.MaySplit(Stock)){
                var late=best.Forecast(Chain,settings[best],stop,false,3600);
                best.Trial.LateRate=late.Rate[Product];
                forecasts++;
            }
            if (stop()) throw new OperationCanceledException();
            return new Result { Pick = best, Equipment = settings[best], Tested = candidates.Count,
                Forecasts = forecasts, Complete = true };
        }

        static FlowResult Screen(SupplyChain chain,ChainSheets q){
            double ratio=q.TransportBound;
            foreach(var n in chain.Steps)ratio=Math.Min(ratio,PlantBalance.At(q.Capacity,n.Id)/n.Rate);
            return new FlowResult{Seconds=0,Fulfilment=Math.Min(1,ratio)};
        }

        List<ChainSheets> Shortlist(List<ChainSheets> all,int limit,bool narrow){
            return Rank(all,limit,narrow,Stock.Weights);
        }

        // Only fully stepped rings can reach the UI. Keep the first feasible
        // layout for quick preview, then compare compact and fast alternatives.
        void FinishLoops(List<ChainSheets> candidates,Dictionary<ChainSheets,Stock> settings,
            Func<bool> stop,Action<Result> send){
            var ranked=Shortlist(candidates,Stock.Limit,Stock.Narrow);
            var measured=new List<ChainSheets>{candidates[0]};
            var grades=ranked.GroupBy(q=>settings[q].BeltTier).Select(g=>g.First());
            foreach(var q in grades.Concat(ranked).Distinct()){
                if(stop())return;
                if(measured.Contains(q))continue;
                if(measured.Count>=6&&measured.Any(t=>Safe(t.Trial)&&
                    (Stock.Limit<=0||t.Parts<=Stock.Limit)))break;
                q.Trial=q.Forecast(null,settings[q],stop);
                measured.Add(q);
            }
            var best=BestSingle(measured);
            int forecasts=measured.Count;
            var compact=best.CompactLoop(this,settings[best],stop,ref forecasts);
            send(new Result{Pick=compact,Equipment=settings[best],Tested=candidates.Count,Forecasts=forecasts,Complete=true});
        }

        void RegisterLoop(ChainSheets q,Stock s,List<ChainSheets> candidates,Dictionary<ChainSheets,Stock> settings,
            Func<bool> stop,Action<Result> send){
            q.Raw=RawValuation.Total(Recipes,q.NetInlets);
            settings[q]=s;
            if(candidates.Count==0){
                q.Trial=q.Forecast(null,s,stop);
                send(new Result{Pick=q,Equipment=s,Tested=1,Forecasts=1});
            }else q.Trial=new FlowResult{Seconds=0,Fulfilment=Math.Min(1,q.Capacity[Product]/PerMinute)};
            candidates.Add(q);
        }

        void SolveFractionator(Func<bool> stop, Action<Result> send)
        {
            var candidates = new List<ChainSheets>();
            var settings = new Dictionary<ChainSheets, Stock>();
            var seen = new HashSet<SearchOption>();
            var failures = new List<string>();
            var belts = Tiers(Stock.Belts, Stock.BeltTier).Reverse().ToList();
            if (Stock.InGame)
            {
                belts.Remove(Stock.BeltTier);
                belts.Insert(0, Stock.BeltTier);
            }

            foreach (int b in belts)
            {
                for (int v = 0; v < 6 && !stop(); v++)
                {
                    if (!seen.Add(new SearchOption(b, Stock.ArmTier, v, Stock.Routing)))
                        continue;
                    var state = Stock.Fresh();
                    state.BeltTier = b;
                    state.Variant = v;
                    try
                    {
                        var result = ChainSheets.BuildFractionateOne(state, PerMinute);
                        if (stop())
                            return;
                        RegisterLoop(result,state,candidates,settings,stop,send);
                    }
                    catch (InvalidOperationException ex) { failures.Add(DescribeFailure(ex)); }
                    catch (System.IO.InvalidDataException ex) { failures.Add(DescribeFailure(ex)); }
                }
            }

            if (stop())
                return;
            if (candidates.Count == 0)
                throw new InvalidOperationException(MainProblem(failures, "当前设备和科技无法生成分馏蓝图"));
            FinishLoops(candidates,settings,stop,send);
        }

        void SolveSelfLoop(Func<bool> stop, Action<Result> send)
        {
            var formula = Recipes.Loops[Stock.LoopRecipe];
            var candidates = new List<ChainSheets>();
            var settings = new Dictionary<ChainSheets, Stock>();
            var seen = new HashSet<SearchOption>();
            var failures = new List<string>();
            var belts = Tiers(Stock.Belts, Stock.BeltTier).Reverse().ToList();
            var arms = Tiers(Stock.Arms, Stock.ArmTier).ToList();
            if (Stock.InGame)
            {
                belts.Remove(Stock.BeltTier);
                belts.Insert(0, Stock.BeltTier);
            }

            foreach (int b in belts)
            {
                foreach (int a in new[] { arms[0], arms.Last() }.Distinct())
                {
                    for (int v = 0; v < 6 && !stop(); v++)
                    {
                        if (!seen.Add(new SearchOption(b, a, v, Stock.Routing)))
                            continue;
                        var state = Stock.Fresh();
                        state.BeltTier = b;
                        state.ArmTier = a;
                        state.Variant = v;
                        try
                        {
                            var result = ChainSheets.BuildLoopOne(Recipes, state, formula, Product, PerMinute, Family);
                            if (stop())
                                return;
                            RegisterLoop(result,state,candidates,settings,stop,send);
                        }
                        catch (InvalidOperationException ex) { failures.Add(DescribeFailure(ex)); }
                        catch (System.IO.InvalidDataException ex) { failures.Add(DescribeFailure(ex)); }
                    }
                }
            }

            if (stop())
                return;
            if (candidates.Count == 0)
                throw new InvalidOperationException(MainProblem(failures, "当前设备和科技无法生成自循环蓝图"));
            FinishLoops(candidates,settings,stop,send);
        }

        // One line over a whole chain grows with its longest belt, modules
        // with their machines. This is the size before folding, which leaves
        // about a third. A smaller line hardly ever loses, and it needs no
        // towers in between.
        internal const int SplitArea=10000;
        internal bool CompareSplit;
        internal static bool LargeLine(ChainSheets q){
            return q.Single && !q.SpecialLine && !q.IntegratedMall && q.Area>=SplitArea;
        }
        Result SplitPlan(Result line,string reason,Func<bool> canceled){
            Stock chosen;
            ChainSheets group;
            if(Probes!=null&&Probes.Module!=null){
                group=Probes.Module;chosen=Probes.ModuleStock.Fresh();chosen.Weights=Stock.Weights;
            }else{
                group=ChainSheets.Modules(Chain,Stock,canceled,out chosen);
                if(Probes!=null){Probes.Module=group;Probes.ModuleStock=chosen;}
            }
            return new Result{Pick=group,Equipment=chosen,Complete=true,SplitReason=reason,
                Tested=group.ModuleCandidates+(line==null?0:line.Tested),Forecasts=group.ModuleTrials+(line==null?0:line.Forecasts)};
        }

        internal void Run(Func<bool> canceled, Action<Result> receive)
        {
            Action<Result> output=r=>Publish(r,receive,canceled);
            try
            {
                if (Stock.Single && Stock.Fractionate && Product == GameIds.Deuterium)
                {
                    SolveFractionator(canceled, result => {
                        if (!result.Complete) { output(result); return; }
                        int mode = Stock.Spray > 0 ? 1 : 0;
                        var counts = new int[2];
                        counts[mode] = result.Pick.Units[Product].Count;
                        // Run the other probability through the same inventory,
                        // belt, stacking and site search on the worker thread.
                        var alt = new AutoPlan { Stock = Stock.Fresh(), Product = Product,
                            PerMinute = PerMinute };
                        alt.Stock.Spray = mode == 0 ? 2 : 0;
                        try {
                            alt.SolveFractionator(canceled, other => {
                                if (other.Complete&&Safe(other.Pick.Trial)&&ChainSheets.FitsPage(other.Pick.Layouts.Pages[0],alt.Stock)){counts[1-mode]=other.Pick.Units[Product].Count;result.Forecasts+=other.Forecasts;result.Tested+=other.Tested;}
                            });
                        } catch (InvalidOperationException) {
                            // A locked coater or a restricted site may rule out just one mode.
                        }
                        if (canceled()) return;
                        result.FractionatorCounts = counts;
                        output(result);
                    });
                    return;
                }
                if (Stock.Single && Stock.LoopRecipe > 0 && Recipes.Loops.ContainsKey(Stock.LoopRecipe))
                {
                    SolveSelfLoop(canceled, output);
                    return;
                }

                var order=new Dictionary<int,int>{{Product,1}};
                if(Stock.Single){
                    Result regular=null;
                    string splitReason=Stock.Zone==null?"单页未通过校验":"这个纬度一张放不下";
                    bool canPage=ChainSheets.MaySplit(Stock)||ChainSheets.MayRepeat(Stock);
                    Chain=null;
                    try {
                        Chain=new SupplyChain(Recipes,Stock,Family,order,PerMinute,Outside,new PlantBalance(),false);
                        regular=SolveOne(Chain.Steps.Sum(n=>n.Machines.Count),canceled);
                    }catch(InvalidOperationException ex){
                        if(!canPage||Chain==null&&!(ex is MachineBudgetExceeded))throw;
                        if(ex is MachineBudgetExceeded)splitReason="设备件数超限";
                        else if(ex.Message.StartsWith("产线过宽"))splitReason="原排布跨纬线";
                        else if(ex is SiteTooSmall&&Stock.Zone==null)splitReason="场地宽高受限";
                    }
                    if(canceled())return;
                    if(regular!=null&&Verified(regular.Pick)&&ChainSheets.FitsPage(regular.Pick.Layouts.Pages[0],Stock)){
                        if(CompareSplit && LargeLine(regular.Pick) && ChainSheets.MaySplit(Stock)){
                            try{
                                var split=SplitPlan(null,"分工序更紧凑",canceled);
                                if(split!=null)Publish(split,r=>{if(r.Pick!=null)regular.Split=r;},canceled);
                            }catch(InvalidOperationException ex){if(Trace!=null)Trace("Split "+ex.Message);}
                            catch(System.IO.InvalidDataException ex){if(Trace!=null)Trace("Split "+ex.Message);}
                            if(canceled())return;
                        }
                        output(regular);return;
                    }
                    if(regular!=null&&regular.Pick!=null){
                        var page=regular.Pick.Layouts.Pages[0];
                        if(ChainSheets.SiteProblem(page,Stock)!=null)splitReason="场地宽高受限";
                        else if(Stock.Limit>0&&page.buildings.Length>Stock.Limit){
                            if(Product==GameIds.BlueMatrix&&Layout.TryBluePair(Chain,Stock,regular,canceled)){output(regular);return;}
                            splitReason="单页件数超限";
                        }
                        else if(page.dragBoxSize_y>156)splitReason="单页高度超限";
                        else if(regular.Pick.TransportBound<.999999)splitReason="单页运力不足";
                    }
                    if(!canPage){
                        if(regular!=null){output(regular);return;}
                        throw new InvalidOperationException(Stock.Closed?splitReason:"拆页需要解锁物流塔");
                    }
                    if(Chain==null)Chain=new SupplyChain(Recipes,Stock,Family,order,PerMinute,Outside,new PlantBalance(),false,true);
                    if(Trace!=null)Trace("Split");
                    Result result;
                    try {
                        result=SplitPlan(regular,splitReason,canceled);
                    } catch (InvalidOperationException ex) {
                        if (regular == null) throw;
                        throw new InvalidOperationException("单页方案：" + (regular.Pick==null?regular.Problem:Rejection(regular.Pick)) + " 拆页方案：" + ex.Message, ex);
                    }
                    if(!canceled()){
                        var group=result.Pick;
                        // RecipeSearch prepares placement options only after the
                        // final compacted winners have been selected.
                        if(Probes==null){
                            var placed=group.ReducePages(this,canceled,ref result.Tested,ref result.Forecasts);
                            if(placed!=group){
                                result.AlternativePages=placed;
                                result.AlternativeEquipment=placed.PageEquipment;
                                result.SwitchPages();
                            }
                        }
                        output(result);
                    }
                    return;
                }
                Chain = new SupplyChain(Recipes,Stock,Family,order,PerMinute,Outside,new PlantBalance(),false);
                int size=Chain.Steps.Sum(n=>n.Machines.Count);

                var versions = new List<ChainSheets>();
                var failures = new List<string>();
                int[] tests = size > 160 ? new[]
                {
                    0,
                    21,
                    25,
                    16,
                    18,
                    1,
                    6,
                    19,
                    28
                }

                : size > 90 ? new[]
                {
                    0,
                    21,
                    22,
                    25,
                    16,
                    18,
                    1,
                    19,
                    28,
                    4,
                    7,
                    10,
                    17,
                    20
                }

                : size < 2 ? new[]
                {
                    0,
                    1,
                    16
                }

                : new[]
                {
                    0,
                    21,
                    22,
                    23,
                    24,
                    25,
                    26,
                    27,
                    28,
                    16,
                    18,
                    1,
                    19,
                    6,
                    7,
                    4,
                    17,
                    20,
                    2,
                    3,
                    5,
                    8,
                    9,
                    10,
                    11,
                    12,
                    13,
                    14,
                    15
                };
                var stockFor = new Dictionary<ChainSheets, Stock>();
                var attempts = new HashSet<SearchOption>();
                Action<int, int, int> evaluate = (b, a, v) =>
                {
                    if (canceled() || !attempts.Add(new SearchOption(b, a, v, Stock.Routing)))
                        return;
                    var s = Stock.Fresh();
                    s.BeltTier = b;
                    s.ArmTier = a;
                    s.Variant = v;
                    if (v >= 10)
                        s.LabDepth = 1;
                    try
                    {
                        foreach (var candidate in ChainSheets.Compare(Chain, s))
                        {
                            if (canceled())
                                return;
                            candidate.Trial = Screen(Chain,candidate);
                            if (canceled())
                                return;
                            versions.Add(candidate);
                            stockFor[candidate] = s;
                        }
                    }
                    catch (InvalidOperationException ex)
                    {
                        failures.Add(DescribeFailure(ex));
                    }
                    catch (System.IO.InvalidDataException ex)
                    {
                        failures.Add(DescribeFailure(ex));
                    }
                };
                evaluate(Stock.BeltTier, Stock.ArmTier, 0);
                if (versions.Count > 0 && !canceled())
                {
                    var first = Recommend(versions, Stock.Limit, Stock.Weights);
                    output(new Result { Pick = first.Evaluated(Chain,stockFor[first],canceled), Equipment = stockFor[first], Tested = versions.Count });
                }

                if (canceled())
                    return;
                foreach (int belt in Tiers(Stock.Belts, Stock.BeltTier))
                    foreach (int arm in Tiers(Stock.Arms, Stock.ArmTier))
                    {
                        if (canceled())
                            return;
                        evaluate(belt, arm, 0);
                        if (size > 1 && size <= 100)
                            evaluate(belt, arm, 21);
                    }

                if (canceled())
                    return;
                var lead = versions.Count == 0 ? Stock : stockFor[Recommend(versions, Stock.Limit, Stock.Weights)];
                foreach (int variantIndex in tests)
                {
                    if (canceled())
                        return;
                    evaluate(lead.BeltTier, lead.ArmTier, variantIndex);
                    if (variantIndex <= 1 || variantIndex == 16 || variantIndex == 18)
                        evaluate(Stock.BeltTier, Stock.ArmTier, variantIndex);
                }

                if (canceled())
                    return;
                if (versions.Count == 0)
                    throw new InvalidOperationException(MainProblem(failures, "当前设备组合无法排布"));
                var finalists=Shortlist(versions,Stock.Limit,false).Take(size>100?5:8).ToList();
                foreach(var q in finalists)q.Trial=q.Forecast(Chain,stockFor[q],canceled);
                var best = Recommend(finalists, Stock.Limit, Stock.Weights);
                var selected = stockFor[best];
                output(new Result { Pick = best, Equipment = selected, Tested = versions.Count, Forecasts=finalists.Count+1, Complete = true });
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!canceled())
                    output(new Result { Complete = true, Problem = DescribeFailure(ex) });
            }
        }
    }
}
