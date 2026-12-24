using System;
using System.Collections.Generic;
using System.Linq;
using FactoryCompass;

public static partial class ChainTests
{
    static void CheckOptionKeys()
    {
        var plain = new SearchOption(1, 2, 3, 0);
        var options = new[] {
            plain,
            new SearchOption(2, 2, 3, 0),
            new SearchOption(1, 3, 3, 0),
            new SearchOption(1, 2, 4, 0),
            plain.WithRouting(1),
            new SearchOption(1, 2, 3, 0, cluster: true),
            new SearchOption(1, 2, 3, 0, preferHistory: true),
            new SearchOption(1, 2, 3, 0, rowSpan: 24),
            new SearchOption(1, 2, 3, 0, keepOrder: true),
            plain.WithOriginalLanes(),
            new SearchOption(1, 2, 3, 0, mixedBelts: false),
            new SearchOption(1, 2, 3, 0, airBridge: true)
        };
        var keys = new HashSet<SearchOption>(options);
        A(keys.Count == options.Length, "each field participates in the probe key");
        foreach (var option in options)
        {
            var copy = option.WithRouting(2).WithRouting(option.Routing);
            A(option.Equals(copy) && option.GetHashCode() == copy.GetHashCode() && !keys.Add(copy),
                "deduplicate identical requests without losing other flags");
        }

        var stock = new Stock { AirBridge = true, PreferHistory = true, RefPitch = 5, RefRun = 8 };
        var ordinary = plain.Apply(stock, false);
        A(ordinary.MixedBelts && !ordinary.AirBridge && !ordinary.PreferHistory && ordinary.RowSpan == 0,
            "only explicit history and courier probes get those settings");
        var history = new SearchOption(1, 2, 3, 0, cluster: true, preferHistory: true).Apply(stock, false);
        A(history.Cluster && history.PreferHistory && history.RowSpan == 40 && history.Variant == 3,
            "history probe with pairing");
        var shortRow = new SearchOption(1, 2, 3, 0, rowSpan: 24);
        A(shortRow.Apply(stock, false).RowSpan == 24 && stock.RowSpan == 0, "snapshot isolation");
        var retry = SearchOption.UniformRows(3, 4, 4, 1, cluster: true);
        var rows = retry.Apply(stock, false);
        var lanes = retry.WithOriginalLanes().Apply(stock, false);
        A(rows.KeepOrder && !rows.KeepLanes && !rows.MixedBelts && rows.Cluster && rows.Variant == 4,
            "uniform retry with original rows");
        A(lanes.KeepOrder && lanes.KeepLanes && !lanes.MixedBelts && lanes.Cluster &&
            lanes.BeltTier == 3 && lanes.ArmTier == 4 && lanes.Routing == 1 && lanes.Variant == 4,
            "lane retry retains every other choice");
        stock.Cluster = true;
        stock.RowSpan = 35;
        stock.BeltTier = 1;
        var original = shortRow.Apply(stock, true);
        A(original.Cluster && original.KeepOrder && original.KeepLanes && !original.MixedBelts &&
            original.RowSpan == 35, "respect explicit inventory and geometry overrides");
    }

    static AutoPlan.Result ProbePlan(Planner planner, Stock stock, int product, int rate)
    {
        var task = new AutoPlan { Stock = stock, Recipes = planner, Product = product, PerMinute = rate,
            Family = k => k, Outside = new HashSet<int>() };
        AutoPlan.Result result = null;
        task.Run(() => false, r => { if (r.Complete) result = r; });
        A(result != null, "expected a final result");
        return result;
    }

    public static void SearchOptionChecks()
    {
        CheckOptionKeys();
        var planner = Make();
        // Frozen v0.3.0 probes, including forced pairing and a pinned transport mix.
        var inventory = Inventory(planner);
        inventory.Single = inventory.Factory = true;
        var paired = inventory.Fresh(); paired.Cluster = true;
        var history = inventory.Fresh(); history.PreferHistory = true; history.RefCount = 1;
        history.RefPitch = history.RefRun = 5;
        var air = inventory.Fresh(); air.AirBridge = true;
        var pinned = inventory.Fresh(); pinned.BeltTier = 1; pinned.ArmTier = 2; pinned.RowSpan = 30;
        var cases = new[] { inventory, paired, history, air, pinned };
        int[] counts = { 24, 23, 26, 26, 16 };
        for (int i = 0; i < cases.Length; i++)
        {
            var result = ProbePlan(planner, cases[i], 1201, 720);
            A(result.Tested == counts[i] && result.Forecasts == 6, "probe budget " + i);
            bool fixedTiers = cases[i] == pinned;
            A(AutoPlan.Verified(result.Pick) && result.Pick.Parts == (fixedTiers ? 461 : 268) &&
                result.Pick.Area == (fixedTiers ? 1410 : 737) && result.Pick.Variant == (fixedTiers ? 1 : 0) &&
                result.Equipment.Routing == (fixedTiers ? 1 : 0), "selected design " + i);
            Eq(720, result.Pick.Trial.Rate[1201]);
        }

        var slow = inventory.Fresh(); slow.Factory = false; slow.ArmTier = 1;
        var fixedGrade = ProbePlan(planner, slow, 2303, 120);
        CheckLockedSupply(planner, slow, 2303, 120, fixedGrade);
        A(fixedGrade.Tested > 0 && fixedGrade.Tested <= 21 &&
            fixedGrade.Forecasts > 0 && fixedGrade.Forecasts <= 6, "bounded grade-I search");
        A(fixedGrade.Pick.Units[2303].Count == 16 && fixedGrade.Pick.Units[1301].Count == 6,
            "grade-I transfer requires enough assemblers and circuit producers");
        var small = inventory.Fresh(); small.SiteWidth = small.SiteHeight = 2;
        var noRoom = ProbePlan(planner, small, 1201, 720);
        A(noRoom.Pick == null && noRoom.Problem.Contains("宽") && noRoom.Problem.Contains("高") &&
            noRoom.Problem.Contains("限 2 格"), "site dimensions survive module fallback");
        var locked = inventory.Fresh(); locked.ArmTier = 4; locked.Unlocked = id => id != Stock.Arms[3];
        var missing = ProbePlan(planner, locked, 1201, 720);
        A(missing.Pick == null && missing.Problem.Contains(locked.Name(Stock.Arms[3])) &&
            missing.Problem.Contains("未解锁"), "identify locked equipment");
        var blocked = Candidate(12, 80, 1);
        blocked.Trial.FatalBlocked = blocked.Trial.SteadySideBlocked = 1;
        var plan = new AutoPlan { Stock = inventory };
        A(plan.Rejection(blocked).Contains("副产物"), "distinguish a blocked byproduct outlet");
        Console.WriteLine("PASS structured search keys, v0.3.0 probe budgets, layout selection and rejection reasons");
    }
}
