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

    internal sealed class FeedOption {
        internal readonly Dictionary<int,double> Imports=new Dictionary<int,double>();
        internal int Machines,Parts,Area,Missing,Warnings;
        internal double MW,Output;
        internal bool Supplied;
    }

    // Use exactly the preview solver, including the chosen site, equipment,
    // logistics and spray. No blueprints need to survive the comparison.
    internal sealed class FeedComparison {
        internal readonly List<FeedOption> Results=new List<FeedOption>();
        internal int Tested;
        internal string Error="";
        internal static HashSet<int> Match(Planner planner,Plan plan,int product,Dictionary<int,LocalFeed> local){
            var matches=new HashSet<int>(planner.Route(plan,product)
                .Where(e=>e.Toggle&&!e.External&&plan.Steps.ContainsKey(e.Item)&&
                    local.ContainsKey(e.Item)&&local[e.Item].Covers(plan.Required(e.Item))).Select(e=>e.Item));
            // An upstream source hidden by a downstream import must stay untouched.
            matches.IntersectWith(planner.Route(plan,product,matches).Select(e=>e.Item).ToArray());
            return matches;
        }
        internal static int[] Shortlist(Planner planner,Plan plan,int product,Dictionary<int,LocalFeed> local){
            return planner.Route(plan,product)
                .Where(e=>e.Toggle&&!e.External&&plan.Steps.ContainsKey(e.Item))
                .GroupBy(e=>e.Item)
                .OrderByDescending(g=>local.ContainsKey(g.Key)&&local[g.Key].Covers(plan.Required(g.Key)))
                .ThenBy(g=>g.Min(e=>e.Depth)).ThenByDescending(g=>plan.Steps[g.Key].Count)
                .ThenByDescending(g=>plan.Steps[g.Key].MW).Select(g=>g.Key).Take(6).ToArray();
        }
        internal static FeedComparison Compare(AutoPlan model,int[] ids,Dictionary<int,LocalFeed> local,Func<bool> stop){
            var report=new FeedComparison();
            var groups=ids.Select(id=>new[]{id}).ToList();
            // At most six singles and three pairs. Skip redundant pairs where
            // one import cuts off the only path to the other.
            for(int i=0;i<Math.Min(3,ids.Length);i++)
                for(int j=i+1;j<Math.Min(3,ids.Length);j++)groups.Add(new[]{ids[i],ids[j]});
            foreach(var group in groups){
                if(stop())break;
                var alt=new AutoPlan{Stock=model.Stock.Fresh(),Product=model.Product,PerMinute=model.PerMinute,
                    Recipes=model.Recipes,Priority=model.Priority,Family=model.Family,Outside=new HashSet<int>(model.Outside)};
                alt.Outside.UnionWith(group);
                AutoPlan.Result final=null;
                alt.Run(stop,r=>{if(r.Complete)final=r;});
                if(stop())break;
                report.Tested++;
                if(final==null||final.Pick==null||!String.IsNullOrEmpty(final.Problem))continue;
                var bp=final.Pick;
                double output;
                if(bp.Trial==null||!bp.Trial.Rate.TryGetValue(model.Product,out output)||output+.01<model.PerMinute||
                    model.Stock.Limit>0&&bp.Parts>model.Stock.Limit)continue;
                var option=new FeedOption{Machines=bp.Units.Values.Sum(q=>q.Count),Parts=bp.Parts,MW=bp.Power,
                    Area=bp.Area,Missing=bp.Missing,Warnings=bp.Constraints.Count,Output=output};
                foreach(int id in group){
                    double need=bp.Layouts.Strips.Sum(row=>PlantBalance.At(row.InputRates,id));
                    if(need>1e-7)option.Imports.Add(id,need);
                }
                if(option.Imports.Count!=group.Length)continue;
                option.Supplied=option.Imports.All(p=>local.ContainsKey(p.Key)&&local[p.Key].Covers(p.Value));
                report.Results.Add(option);
            }
            var ranking=report.Results.OrderByDescending(q=>q.Supplied).ThenBy(q=>q.Warnings);
            if(model.Priority==1)ranking=ranking.ThenBy(q=>q.Area);
            if(model.Priority==2)ranking=ranking.ThenByDescending(q=>q.Output);
            if(model.Priority==3)ranking=ranking.ThenBy(q=>q.Parts);
            var sorted=ranking.ThenBy(q=>q.Missing).ThenBy(q=>q.Parts).ThenBy(q=>q.Machines).ThenBy(q=>q.MW).ToList();
            report.Results.Clear();report.Results.AddRange(sorted);
            return report;
        }
    }

    // Everything reachable here is a snapshot. No player, inventory or Unity callbacks.
    internal sealed class AutoPlan
    {
        internal const string LayoutProblem = "当前组合无法自动排布，请更换布局、外接中间品或调整目标。";
        internal string LayoutDetail { get; private set; }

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
        internal int Product, Priority, PerMinute;
        internal HashSet<int> Outside;
        internal Func<int, int> Family;
        internal sealed class Result
        {
            internal ChainSheets Pick;
            internal Stock Equipment;
            internal List<ChainSheets> Options;
            internal Dictionary<ChainSheets, Stock> Settings;
            internal bool Complete;
            // Off and sprayed fractionation use different probabilities. Both
            // spray buttons are equivalent for this process.
            internal int[] FractionatorCounts;
            internal int Tested;
            internal string Problem = "";
        }

        internal static ChainSheets Recommend(IEnumerable<ChainSheets> all, int priority)
        {
            var plans = all.ToList();
            var baseSet = plans.Any(q => q.Missing == 0) ? plans.Where(q => q.Missing == 0).ToList() : plans;
            if (priority == 2)
                baseSet = plans;
            double bestRate = baseSet.Max(q => q.Trial.Fulfilment);
            double minimumRate = bestRate >= .999999 || priority == 2 ? bestRate - 1e-6 : bestRate - .003;
            var eligible = baseSet.Where(q => q.Trial.Fulfilment >= minimumRate - 1e-8);
            if (priority == 3)
                return eligible.OrderBy(q => q.Parts).ThenBy(q => q.Area).First();
            if (priority == 1)
                return eligible.OrderBy(q => q.Area).ThenBy(q => q.Parts).ThenBy(q => q.Missing).First();
            if (priority == 2)
                return eligible.OrderBy(q => q.Constraints.Count)
                    .ThenBy(q => q.FeedSplitters)
                    .ThenBy(q => q.Missing)
                    .ThenBy(q => q.Layouts.Pages.Count)
                    .ThenBy(q => q.Parts).First();
            return eligible.OrderBy(q => q.Missing).ThenBy(q => q.Constraints.Count)
                .ThenBy(q => q.Layouts.Pages.Count)
                .ThenByDescending(q => q.Bots)
                .ThenBy(q => q.ServiceArea + q.Installed)
                .ThenBy(q => q.Parts).First();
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
                if (Stock.InGame && Stock.Bag(pool[k]) == 0 && Priority != 2)
                    continue;
                yield return k + 1;
            }
        }

        ChainSheets BestSingle(List<ChainSheets> candidates)
        {
            if (Stock.Limit > 0)
            {
                var withinLimit = candidates.Where(c => c.Parts <= Stock.Limit).ToList();
                if (withinLimit.Count > 0)
                    candidates = withinLimit;
            }

            if (Stock.Narrow)
            {
                var reference = Recommend(candidates, Priority);
                var valid = candidates.Where(q => q.Missing <= reference.Missing &&
                    q.Trial.Fulfilment + 1e-6 >= reference.Trial.Fulfilment &&
                    q.Constraints.Count <= reference.Constraints.Count);
                int height = valid.Min(q => q.Layouts.Pages[0].dragBoxSize_y);
                return Recommend(valid.Where(q => q.Layouts.Pages[0].dragBoxSize_y == height), Priority);
            }

            return Recommend(candidates, Priority);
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

        void SolveOne(int size, Func<bool> stop, Action<Result> send)
        {
            var candidates = new List<ChainSheets>();
            var settings = new Dictionary<ChainSheets, Stock>();
            var seen = new HashSet<int>();
            string reason = "";
            Action<int, int, int, int> probe = (belt, arm, variant, routing) =>
            {
                if (stop() || !seen.Add(routing * 10000 + belt * 1000 + arm * 100 + variant))
                    return;
                var state = Stock.Fresh();
                state.Routing = routing;
                state.Cluster = variant % 12 >= 6 || Stock.Cluster;
                state.Variant = variant % 6;
                state.PreferHistory = variant >= 12;
                if (state.PreferHistory && state.RefRun >= 3 && state.RefPitch >= 3 && state.RowPolicy == 0)
                    state.RowSpan = Math.Min(88, Math.Max(16, state.RefPitch * state.RefRun));
                state.ArmTier = arm;
                state.BeltTier = belt;
                try
                {
                    var result = ChainSheets.One(Chain, state);
                    if (stop())
                        return;
                    result.Trial = result.Forecast(Chain, state, stop);
                    if (stop())
                        return;
                    settings[result] = state;
                    candidates.Add(result);
                    if (candidates.Count == 1)
                        send(new Result { Pick = result, Equipment = state, Tested = 1 });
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
                    return;
                int arm = arms[0];
                check(beltTier, arm, 0);
                if (arms.Count > 1)
                    check(beltTier, arms.Last(), 0);
            }

            if (stop())
                return;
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
                    return;
            }

            if (candidates.Count == 0)
                throw new InvalidOperationException(reason == "" ? "当前原料和设备无法组成一张图" : reason);
            var lead = settings[BestSingle(candidates)];
            foreach (int armTier in arms)
                check(lead.BeltTier, armTier, 0);
            if (stop())
                return;
            lead = settings[BestSingle(candidates)];
            int rounds = size <= 110 ? 6 : size <= 220 ? 4 : 2;
            for (int shapeIndex = 1; shapeIndex < rounds && !stop(); shapeIndex++)
                check(lead.BeltTier, lead.ArmTier, shapeIndex);
            if (stop())
                return;
            // Test less costly transport using the leading shape as well.
            var best = BestSingle(candidates);
            int shape = best.Variant;
            // A large chain can fit ONLY the folded layout. Its transport choices
            // are independent of what fitted on the default layout.
            if (shape != 0)
                foreach (int armTier in arms)
                    check(settings[best].BeltTier, armTier, shape);
            if (BestSingle(candidates).Trial.Fulfilment < .999999)
            {
                foreach (int beltTier in beltTiers)
                {
                    foreach (int shapeIndex in candidates.Where(q => settings[q].BeltTier == beltTier).Select(q => q.Variant).Distinct().ToArray())
                        foreach (int armTier in arms)
                        {
                            if (stop())
                                return;
                            check(beltTier, armTier, shapeIndex);
                        }

                    if (BestSingle(candidates).Trial.Fulfilment >= .999999)
                        break;
                }
            }

            if (stop())
                return;
            best = BestSingle(candidates);
            if (Stock.Routing == 0 && candidates.Any(q => q.FeedSplitters > 0))
            {
                // Measure the serial alternative with the same equipment. Stacking
                // has a real setup cost and is optional even on saturated paths.
                var leadStock = settings[best];
                for (int shapeIndex = 0; shapeIndex < rounds && !stop(); shapeIndex++)
                {
                    probe(leadStock.BeltTier, leadStock.ArmTier, shapeIndex, 1);
                    if (candidates.Any(q => q.Variant == shapeIndex && q.FeedPilers > 0))
                        probe(leadStock.BeltTier, leadStock.ArmTier, shapeIndex, 2);
                }

                if (stop())
                    return;
                best = BestSingle(candidates);
            }

            // Equal steady-state rates can hide starvation when a heavily
            // loaded multi-stage line shares splitters between unequal consumers.
            if (Stock.Routing == 0 && Priority == 0 && best.FeedSplitters > 0 && best.FeedPilers == 0 && size >= 60)
            {
                var simple = candidates.Where(q => q.FeedSplitters == 0 &&
                    q.Missing <= best.Missing &&
                    q.Trial.Fulfilment >= best.Trial.Fulfilment - 1e-6 &&
                    q.Constraints.Count <= best.Constraints.Count &&
                    q.Parts <= best.Parts * 1.2).ToList();
                if (simple.Count > 0)
                    best = BestSingle(simple);
            }

            if (!Stock.Cluster && Stock.RowPolicy != 1 && Stock.Routing == 0 && best.FeedPilers == 0 && best.Discharge.Count == 1)
            {
                var state = settings[best];
                for (int shapeIndex = 0; shapeIndex < (size < 85 ? 2 : 1) && !stop(); shapeIndex++)
                {
                    int second = shapeIndex == 0 ? best.Variant : (best.Variant + 1) % 6;
                    probe(state.BeltTier, state.ArmTier, 6 + second, state.Routing);
                    if (Priority == 1 && arms.Count > 1)
                        probe(state.BeltTier, arms.Last(), 6 + second, state.Routing);
                }

                var paired = candidates.Where(c => c.Paired + c.Linked > 0 &&
                    c.Missing <= best.Missing &&
                    c.Constraints.Count <= best.Constraints.Count &&
                    c.Trial.Fulfilment + 1e-6 >= best.Trial.Fulfilment &&
                    (Stock.Limit == 0 || best.Parts > Stock.Limit || c.Parts <= Stock.Limit)).ToList();
                if (paired.Count != 0)
                    best = Recommend(paired.Concat(new[] { best }), Priority);
            }

            if (Stock.PreferHistory && Stock.RefCount > 0)
            {
                var hint = settings[best];
                foreach (int shapeIndex in new[]
                {
                    best.Variant,
                    (best.Variant + 1) % 6
                }

                )
                {
                    probe(hint.BeltTier, hint.ArmTier, shapeIndex + 12, hint.Routing);
                    if (Stock.RowPolicy == 0)
                        probe(hint.BeltTier, hint.ArmTier, shapeIndex + 18, hint.Routing);
                }

                if (stop())
                    return;
                var close = candidates.Where(c => c.Missing <= best.Missing &&
                    c.Constraints.Count <= best.Constraints.Count &&
                    c.Trial.Fulfilment >= best.Trial.Fulfilment - 1e-6 &&
                    c.Area <= best.Area * 1.25 &&
                    c.Parts <= best.Parts * 1.2 &&
                    (Stock.Limit <= 0 || c.Parts <= Stock.Limit || best.Parts > Stock.Limit));
                best = close.OrderBy(HistoryDistance).ThenByDescending(c => settings[c].PreferHistory).FirstOrDefault() ?? best;
            }

            if (stop())
                return;
            if (Stock.Narrow)
                best = BestSingle(candidates);
            var selected = settings[best];
            var choices = candidates.Where(c => settings[c].ArmTier == selected.ArmTier && settings[c].BeltTier == selected.BeltTier)
                .OrderByDescending(c => c == best)
                .ThenByDescending(c => c.Trial.Fulfilment)
                .ThenBy(c => c.Area)
                .GroupBy(c => c.Area + " " + c.Parts)
                .Select(g => g.First())
                .Take(5).ToList();
            send(new Result { Pick = best, Equipment = selected, Tested = candidates.Count, Complete = true, Settings = settings, Options = choices });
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
                        var result = ChainSheets.FractionateOne(state, PerMinute);
                        if (stop())
                            return;
                        settings[result] = state;
                        candidates.Add(result);
                        if (candidates.Count == 1)
                            send(new Result { Pick = result, Equipment = state, Tested = 1 });
                    }
                    catch (InvalidOperationException ex) { reason = DescribeFailure(ex); }
                    catch (System.IO.InvalidDataException ex) { reason = DescribeFailure(ex); }
                }
            }

            if (stop())
                return;
            if (candidates.Count == 0)
                throw new InvalidOperationException(reason == "" ? "当前设备和科技无法生成分馏蓝图" : reason);
            var best = BestSingle(candidates);
            var selected = settings[best];
            var choices = candidates.OrderByDescending(c => c == best)
                .ThenBy(c => c.Area).ThenBy(c => c.Parts)
                .GroupBy(c => c.Area + " " + c.Parts).Select(g => g.First()).Take(5).ToList();
            send(new Result { Pick = best, Equipment = selected, Tested = candidates.Count, Complete = true, Settings = settings, Options = choices });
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
                            var result = ChainSheets.LoopOne(Recipes, state, formula, Product, PerMinute, Family);
                            if (stop())
                                return;
                            settings[result] = state;
                            candidates.Add(result);
                            if (candidates.Count == 1)
                                send(new Result { Pick = result, Equipment = state, Tested = 1 });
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
            var best = BestSingle(candidates);
            var selected = settings[best];
            var choices = candidates.OrderByDescending(c => c == best)
                .ThenBy(c => c.Area).ThenBy(c => c.Parts)
                .GroupBy(c => c.Area + " " + c.Parts).Select(g => g.First()).Take(5).ToList();
            send(new Result { Pick = best, Equipment = selected, Tested = candidates.Count, Complete = true, Settings = settings, Options = choices });
        }

        internal void Run(Func<bool> canceled, Action<Result> output)
        {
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
                            PerMinute = PerMinute, Priority = Priority };
                        alt.Stock.Spray = mode == 0 ? 2 : 0;
                        try {
                            alt.SolveFractionator(canceled, other => {
                                if (other.Complete) counts[1-mode] = other.Pick.Units[Product].Count;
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

                Chain = new SupplyChain(Recipes, Stock, Family, new Dictionary<int, int> { { Product, 1 } }, PerMinute, Outside, new PlantBalance(), false);
                int size = Chain.Steps.Sum(n => n.Machines.Count);
                if (Stock.Single)
                {
                    SolveOne(size, canceled, output);
                    return;
                }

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
                            candidate.Trial = candidate.Forecast(Chain, s, canceled);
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
                    var first = Recommend(versions, Priority);
                    output(new Result { Pick = first, Equipment = stockFor[first], Tested = versions.Count });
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
                var lead = versions.Count == 0 ? Stock : stockFor[Recommend(versions, Priority)];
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
                var best = Recommend(versions, Priority);
                var selected = stockFor[best];
                var same = versions.Where(q => stockFor[q].BeltTier == selected.BeltTier && stockFor[q].ArmTier == selected.ArmTier).ToList();
                var picks = new List<ChainSheets>
                {
                    best
                };
                for (int i = 0; i < 3; i++)
                {
                    var other = Recommend(same, i);
                    if (!picks.Contains(other))
                        picks.Add(other);
                }

                output(new Result { Pick = best, Equipment = selected, Tested = versions.Count, Complete = true, Options = picks });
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
