using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass
{
    // Rates are items/min. Stock only proves there is a possible pickup point.
    internal sealed class LocalFeed {
        internal double Nominal,NominalUse,Made,Used;
        internal long Inventory,Stock;
        internal bool Measured;
        internal double Net {get{return Measured?Math.Max(0,Made-Used):0;}}
        internal double Available {get{return Stock>0?Net:0;}}
        internal double Gap(double need){return Math.Max(0,need-Available);}
        internal bool Covers(double need){return need>0&&Available>0&&Gap(need)<1e-7;}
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

        internal Stock Stock;
        internal Planner Recipes;
        internal SupplyChain Chain;
        internal int Product;
        internal double PerMinute;
        internal HashSet<int> Outside;
        internal Func<int, int> Family;
        internal sealed class Result
        {
            internal ChainSheets Pick;
            internal HashSet<int> AutomaticFeeds=new HashSet<int>();
            internal Stock Equipment;
            internal bool Complete;
            // Off and sprayed fractionation use different probabilities. Both
            // spray buttons are equivalent for this process.
            internal int[] FractionatorCounts;
            internal int Tested,Forecasts;
            internal string Problem = "";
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

        static List<ChainSheets> Rank(List<ChainSheets> all,int limit,bool narrow,OptimizeWeights weights) {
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
            return ranked.ThenBy(q=>batch?q.Layouts.Pages.Count:0).ThenBy(q=>q.Metrics.Score(weights,minima)).ThenBy(q=>q.Layouts.Pages.Count)
                .ThenBy(q=>q.Parts).ThenBy(q=>q.Area).ThenBy(q=>q.FeedSplitters).ThenBy(q=>q.Power).ToList();
        }

        void Publish(Result result,Action<Result> output,Func<bool> canceled) {
            var q=result.Pick;
            if(q!=null&&Stock.Single){
                double outputRate;
                if(!Verified(q)||
                    !q.Trial.Rate.TryGetValue(Product,out outputRate)||!(outputRate>=PerMinute*FlowResult.Target)||
                    q.Layouts.Pages.Any(bp=>!ChainSheets.FitsPage(bp,Stock))){
                    TraceChoice("Publish veto",result);
                    if(result.Complete)output(new Result{Complete=true,Tested=result.Tested,Forecasts=result.Forecasts,
                        Problem="未找到符合场地、产量与出料要求的方案，请调整供料或设备。"});
                    return;
                }
                foreach(var page in q.Layouts.Pages){
                    if(canceled())return;
                    Layout.Validate(page);Layout.ValidatePowerClearance(page);
                    var copy=new BlueprintData();
                    if(copy.FromBase64String(page.ToBase64String())!=BlueprintDataIOError.OK||
                        copy.buildings.Length!=page.buildings.Length)
                        throw new System.IO.InvalidDataException("蓝图序列化往返失败");
                    Layout.Validate(copy);Layout.ValidatePowerClearance(copy);
                }
                q.Raw=RawValuation.Total(Recipes,q.NetInlets);
            }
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
        // Exhaust the original single-page template before opening tower pages.
        internal Result SolveOne(int size, Func<bool> stop)
        {
            var first = SearchSingle(size, stop, false);
            TraceChoice("SolveOne", first);
            if (stop()) throw new OperationCanceledException();
            if (first.Pick != null && Safe(first.Pick.Trial) && first.Pick.TransportBound>=.999999 && ChainSheets.FitsPage(first.Pick.Layouts.Pages[0], Stock))
                return first;

            var original = SearchSingle(size, stop, true);
            TraceChoice("KeepOrder+KeepLanes", original);
            if (stop()) throw new OperationCanceledException();
            if (first.Pick == null && original.Pick == null)
                throw new InvalidOperationException(first.Problem);
            bool fits = original.Pick != null && Safe(original.Pick.Trial) && original.Pick.TransportBound>=.999999 && ChainSheets.FitsPage(original.Pick.Layouts.Pages[0], Stock);
            var chosen = fits || first.Pick == null ? original : first;
            chosen.Tested = first.Tested + original.Tested;
            chosen.Forecasts = first.Forecasts + original.Forecasts;
            return chosen;
        }

        Result SearchSingle(int size, Func<bool> stop, bool original)
        {
            // Banks of 12 preserve the same six shapes and their paired versions.
            const int plainRows = 36, plainLanes = 48;
            var candidates = new List<ChainSheets>();
            var settings = new Dictionary<ChainSheets, Stock>();
            var seen = new HashSet<int>();
            string reason = "";
            Action<int, int, int, int> probe = (belt, arm, variant, routing) =>
            {
                if (stop() || !seen.Add(routing * 10000 + belt * 1000 + arm * 100 + variant))
                    return;
                var state = Stock.Fresh();
                state.AirBridge=Stock.AirBridge&&variant>=60;
                if(state.AirBridge)variant-=60;
                state.Routing = routing;
                state.Cluster = variant % 12 >= 6 || Stock.Cluster;
                state.Variant = variant % 6;
                state.PreferHistory = variant >= 12 && variant < 24;
                state.KeepOrder = original || variant >= plainRows;
                state.KeepLanes = original || variant >= plainLanes;
                if (variant >= 24 && variant < plainRows && Stock.RowPolicy==0 && Stock.RowSpan==0)
                    state.RowSpan = variant%6==0 ? 24 : variant%6==1 ? 32 : 20;
                state.MixedBelts = Stock.BeltTier==0 && variant<plainRows;
                if (state.PreferHistory && state.RefRun >= 3 && state.RefPitch >= 3 && state.RowPolicy == 0)
                    state.RowSpan = Math.Min(88, Math.Max(16, state.RefPitch * state.RefRun));
                state.ArmTier = arm;
                state.BeltTier = belt;
                try
                {
                    var result = ChainSheets.One(Chain, state);
                    if (stop())
                        return;
                    // Shortlist only. Never publish an analytical estimate.
                    result.Trial = Screen(Chain,result);
                    result.Raw = RawValuation.Total(Recipes,result.NetInlets);
                    settings[result] = state;
                    candidates.Add(result);
                }
                catch (InvalidOperationException ex)
                {
                    reason = DescribeFailure(ex);
                }
                catch (System.IO.InvalidDataException ex)
                {
                    reason = DescribeFailure(ex);
                }
            };
            Action<int, int, int> check = (belt, arm, variant) =>
            {
                int before = candidates.Count;
                probe(belt, arm, variant, Stock.Routing);
                if (Stock.Routing == 0 &&
                    before == candidates.Count &&
                    !stop() &&
                    !candidates.Any(q => q.Variant == variant &&
                    settings[q].BeltTier == belt &&
                    settings[q].ArmTier == arm))
                    probe(belt, arm, variant, 1);
            };
            var beltTiers = Tiers(Stock.Belts, Stock.BeltTier).Reverse().ToList();
            var arms = Tiers(Stock.Arms, Stock.ArmTier).ToList();
            if (Stock.InGame)
            {
                beltTiers.Remove(Stock.BeltTier);
                beltTiers.Insert(0, Stock.BeltTier);
            }

            foreach (int beltTier in beltTiers)
            {
                if (stop())
                    throw new OperationCanceledException();
                int arm = arms[0];
                check(beltTier, arm, 0);
                if (arms.Count > 1)
                    check(beltTier, arms.Last(), 0);
            }

            if (stop())
                throw new OperationCanceledException();
            if (candidates.Count == 0)
            {
                foreach (int beltTier in beltTiers)
                    for (int shapeIndex = 1; shapeIndex <= 5 && !stop() && candidates.Count == 0; shapeIndex++)
                    {
                        check(beltTier, arms[0], shapeIndex);
                        if (arms.Count > 1 && candidates.Count == 0)
                            check(beltTier, arms.Last(), shapeIndex);
                        if (candidates.Count == 0 && Stock.RowPolicy == 0)
                            probe(beltTier, arms[0], 6 + shapeIndex, Stock.Routing);
                    }

                if (stop())
                    throw new OperationCanceledException();
            }

            if (candidates.Count == 0)
                return new Result { Problem = reason == "" ? "当前原料和设备无法组成一张图" : reason };
            var lead = settings[BestSingle(candidates)];
            foreach (int a in arms) check(lead.BeltTier,a,lead.Variant+(lead.Cluster?6:0));
            if(stop())throw new OperationCanceledException();
            var first = BestSingle(candidates);
            lead=settings[first];
            int rounds=size<=110?6:size<=220?4:3;
            for(int v=1;v<rounds&&!stop();v++)check(lead.BeltTier,lead.ArmTier,v);
            if(Stock.RowPolicy==0 && Stock.RowSpan==0 && size>=4 && first.FeedPilers==0 && Stock.Routing==0) {
                // Short banks and their paired versions use the same checked
                // template. They are useful where long rows hit a site edge.
                foreach(int v in new[]{24,25,26,30})probe(lead.BeltTier,lead.ArmTier,v,Stock.Routing);
            }
            if(!Stock.Cluster && Stock.RowPolicy!=1 && first.FeedPilers==0 && Stock.Routing==0){
                foreach(int v in new[]{0,1,2}.Take(size>150?1:3))
                    probe(lead.BeltTier,lead.ArmTier,v+6,Stock.Routing);
            }
            if(stop())throw new OperationCanceledException();
            first=BestSingle(candidates);lead=settings[first];
            if(Stock.Routing==0&&candidates.Any(c=>c.FeedSplitters>0)){
                foreach(int v in Enumerable.Range(0,first.FeedPilers>0?6:3).Concat(new[]{first.Variant,5}).Distinct()){
                    probe(lead.BeltTier,lead.ArmTier,v,1);
                    if(first.FeedPilers>0)probe(lead.BeltTier,lead.ArmTier,v,2);
                }
                // A stacked lead skips the direct-link probes above. When an
                // unstacked routing now leads, try them once: gears at 720/min
                // on basic belts drop from 324 to 167 parts.
                first=BestSingle(candidates);lead=settings[first];
                if(!Stock.Cluster&&Stock.RowPolicy!=1&&first.FeedPilers==0&&!lead.Cluster)
                    foreach(int v in new[]{0,1,2}.Take(size>150?1:3))
                        probe(lead.BeltTier,lead.ArmTier,v+6,lead.Routing);
            }
            if(Stock.AirBridge&&!original&&Stock.Dock==0&&Stock.CanDeliver){
                probe(lead.BeltTier,lead.ArmTier,60+lead.Variant,lead.Routing);
                probe(lead.BeltTier,lead.ArmTier,60+((lead.Variant+1)%6),lead.Routing);
            }
            if(Stock.PreferHistory&&Stock.RefCount>0){
                probe(lead.BeltTier,lead.ArmTier,12+first.Variant,Stock.Routing);
                if(Stock.RowPolicy==0)probe(lead.BeltTier,lead.ArmTier,18+first.Variant,Stock.Routing);
            }
            if(stop())throw new OperationCanceledException();
            int k=size>140?4:size>60?5:6;
            var ranked=Shortlist(PreferFitting(candidates),Stock.Limit,Stock.Narrow);
            var full=new List<ChainSheets>();
            Action<ChainSheets> simulate=q=>{
                if(stop())throw new OperationCanceledException();
                if(full.Contains(q))return;
                q.Trial=q.Forecast(Chain,settings[q],stop,false,0,true);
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
            foreach(var q in priority.Concat(ranked).Distinct().Take(k))simulate(q);
            var best=BestSingle(full);
            if(!Safe(best.Trial)||best.TransportBound<.999999){
                // Fallback for dynamic starvation. Keep a separate, bounded
                // budget for the fastest safe grade and unshared transports.
                int direct=Stock.Routing==0?1:Stock.Routing;
                int fast=beltTiers.Max();
                // Retry distinct turn orders on uniform belts. A slower arm
                // can share an intake more fairly than a saturated first tap.
                var alternatives=new List<int[]>();
                foreach(int v in new[]{2,5,0,1,3,4}){
                    if(v==3)alternatives.Add(new[]{fast,arms[0],v,Stock.Routing});
                    alternatives.Add(new[]{fast,arms[0],v,direct});
                }
                foreach(int b in beltTiers){
                    if(arms.Contains(2))alternatives.Add(new[]{b,2,2,direct});
                    if(Stock.RowPolicy==0)alternatives.Add(new[]{b,arms[0],10,direct});
                    alternatives.Add(new[]{b,arms.Max(),best.Variant,Stock.Routing});
                }
                // First try the shorter corridors. Only replay templates that
                // actually moved a lane (or failed geometry) if still starved.
                // Only shorten the retry list for an irreversible failure.
                if(best.Trial.HasFatalStop&&ChainSheets.MaySplit(Stock))
                    alternatives=alternatives.Take(2).Concat(alternatives.Where(opt=>opt[1]==arms.Max()).Take(2)).ToList();
                // The uniform retry bank disables mixed belts. In the
                // original geometry, first measure the short serial rows
                // with the original grades, even when they were screened
                // out of the first shortlist. Transit times affect sharing.
                if(original && Stock.BeltTier==0){
                    foreach(int shape in new[]{2,5}){
                        probe(fast,arms[0],shape,direct);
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
                var retry = new List<int[]>();
                foreach (int bank in new[] { plainRows, plainLanes })
                {
                    if (Safe(best.Trial)&&best.TransportBound>=.999999) break;
                    if (bank == plainLanes && (original || retry.Count == 0))
                        break;
                    // Spend at most one more shortlist on old lanes. Try a
                    // different sorter speed before repeating every turn order.
                    var attempts = bank == plainRows ? alternatives : retry
                        .OrderByDescending(o => o[0] == fast && o[1] != arms[0] && o[3] == direct)
                        .Take(k).ToList();
                    foreach (var opt in attempts)
                    {
                        if (stop()) throw new OperationCanceledException();
                        int previous = candidates.Count;
                        probe(opt[0], opt[1], bank + opt[2], opt[3]);
                        var q = previous == candidates.Count ? null : candidates.Last();
                        if (!original && bank == plainRows && (q == null || q.Repacked || q.Trial.Seconds==0&&best.Trial.HasFatalStop))
                            retry.Add(opt);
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
            int forecasts=full.Count;
            // The raw single-page result is also used in diagnostics.
            // Re-measure the best rejected line for a meaningful explanation.
            if(!stop()&&best.Trial.HasFatalStop&&!ChainSheets.MaySplit(Stock)){
                best.Trial=best.Forecast(Chain,settings[best],stop);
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
            send(new Result{Pick=best,Equipment=settings[best],Tested=candidates.Count,Forecasts=measured.Count,Complete=true});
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
            var seen = new HashSet<int>();
            string reason = "";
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
                    if (!seen.Add(b * 100 + v))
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
                    catch (InvalidOperationException ex) { reason = DescribeFailure(ex); }
                    catch (System.IO.InvalidDataException ex) { reason = DescribeFailure(ex); }
                }
            }

            if (stop())
                return;
            if (candidates.Count == 0)
                throw new InvalidOperationException(reason == "" ? "当前设备和科技无法生成分馏蓝图" : reason);
            FinishLoops(candidates,settings,stop,send);
        }

        void SolveSelfLoop(Func<bool> stop, Action<Result> send)
        {
            var formula = Recipes.Loops[Stock.LoopRecipe];
            var candidates = new List<ChainSheets>();
            var settings = new Dictionary<ChainSheets, Stock>();
            var seen = new HashSet<int>();
            string reason = "";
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
                        if (!seen.Add(b * 1000 + a * 100 + v))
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
                        catch (InvalidOperationException ex) { reason = DescribeFailure(ex); }
                        catch (System.IO.InvalidDataException ex) { reason = DescribeFailure(ex); }
                    }
                }
            }

            if (stop())
                return;
            if (candidates.Count == 0)
                throw new InvalidOperationException(reason == "" ? "当前设备和科技无法生成自循环蓝图" : reason);
            FinishLoops(candidates,settings,stop,send);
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
                    bool canPage=ChainSheets.MaySplit(Stock)||ChainSheets.MayRepeat(Stock);
                    Chain=null;
                    try {
                        Chain=new SupplyChain(Recipes,Stock,Family,order,PerMinute,Outside,new PlantBalance(),false);
                        regular=SolveOne(Chain.Steps.Sum(n=>n.Machines.Count),canceled);
                    }catch(InvalidOperationException ex){
                        if(!canPage||Chain==null&&!(ex is MachineBudgetExceeded))throw;
                    }
                    if(canceled())return;
                    if(regular!=null&&Verified(regular.Pick)&&ChainSheets.FitsPage(regular.Pick.Layouts.Pages[0],Stock)){
                        output(regular);return;
                    }
                    if(!canPage){
                        if(regular!=null){output(regular);return;}
                        throw new InvalidOperationException("拆页需要解锁物流塔");
                    }
                    if(Chain==null)Chain=new SupplyChain(Recipes,Stock,Family,order,PerMinute,Outside,new PlantBalance(),false,true);
                    Stock chosen;
                    if(Trace!=null)Trace("Split");
                    var group=ChainSheets.Modules(Chain,Stock,canceled,out chosen);
                    if(!canceled())output(new Result{Pick=group,Equipment=chosen,Complete=true,
                        Tested=group.ModuleCandidates+(regular==null?0:regular.Tested),Forecasts=group.ModuleTrials+(regular==null?0:regular.Forecasts)});
                    return;
                }
                Chain = new SupplyChain(Recipes,Stock,Family,order,PerMinute,Outside,new PlantBalance(),false);
                int size=Chain.Steps.Sum(n=>n.Machines.Count);

                var versions = new List<ChainSheets>();
                string error = "";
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
                var attempts = new HashSet<int>();
                Action<int, int, int> evaluate = (b, a, v) =>
                {
                    if (canceled() || !attempts.Add(b * 1000 + a * 100 + v))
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
                        error = DescribeFailure(ex);
                    }
                    catch (System.IO.InvalidDataException ex)
                    {
                        error = DescribeFailure(ex);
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
                    throw new InvalidOperationException(error != "" ? error : "当前设备组合无法排布");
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
