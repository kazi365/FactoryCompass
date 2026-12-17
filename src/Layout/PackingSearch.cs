using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass
{
    public sealed partial class ChainSheets
    {
        internal bool PackedSupply;

        // Preserve the exact, already measured process and page partition.
        // Comparing against its final compact result (rather than the initial
        // unsqueezed plan) also protects small/capped starter blueprints.
        internal ChainSheets CompactFinal(AutoPlan model, Stock equipment, Func<bool> stop, ref int forecasts)
        {
            var original = ReferenceFit(model,equipment,stop,ref forecasts);
            return original.PackFinal(model,equipment,stop,ref forecasts,false);
        }

        internal ChainSheets PackFinal(AutoPlan model,Stock equipment,Func<bool> stop,ref int forecasts,bool tight)
        {
            var original=this;
            var plan = model.Chain;
            if (plan == null || original.Planar || original.SpecialLine || original.IntegratedMall ||
                original.Perimeter && !tight || !AutoPlan.Verified(original)) return original;
            // The starter solver reserves parallel, two-cell iron transfers
            // for slow sorters. A shorter run must not erase that headroom.
            if (!original.Modular && equipment.Dock==0 && equipment.Limit>0 &&
                equipment.Limit<=150 && !equipment.Unlocked(GameIds.SorterII)) return original;
            var inputs = plan.Active.Where(n => n.Recipe == null && n.Import > 1e-8)
                .ToDictionary(n => n.Id,n => n.Import);
            int trials = 0;
            FlowResult reference = null;
            Func<ChainSheets,FlowResult> simulate = line => {
                trials++;
                return line.Modular ? line.ForecastModuleSupply(plan,equipment,inputs,stop,SupplyWindow,SupplyWindow/2)
                    : line.ForecastSupply(plan,equipment,inputs,stop,SupplyWindow,false,SupplyWindow/2);
            };
            Func<ChainSheets,bool> accept = line => {
                if (line.Parts == 0 || line.Area >= original.Area || line.Missing > original.Missing ||
                    line.Docks > original.Docks || line.Power > original.Power + 1e-6 ||
                    line.NetInlets.Count != original.NetInlets.Count || original.NetInlets.Any(p =>
                        !line.NetInlets.ContainsKey(p.Key) || Math.Abs(line.NetInlets[p.Key]-p.Value)>1e-6)) return false;
                var limited = simulate(line);
                if (limited.HasFatalStop)
                {
                    if (reference == null) reference = simulate(original);
                    if (limited.FatalBlocked>reference.FatalBlocked || limited.SteadySideBlocked>reference.SteadySideBlocked) return false;
                }
                double rate = PlantBalance.At(limited.Rate,model.Product);
                if (AutoPlan.Safe(limited) && rate >= model.PerMinute * FlowResult.Target)
                {
                    line.PackedSupply = true;
                    return true;
                }
                // A pre-existing shortfall may be improved but never introduced.
                if (reference == null) reference = simulate(original);
                return !(AutoPlan.Safe(reference) && PlantBalance.At(reference.Rate,model.Product) >=
                    model.PerMinute * FlowResult.Target) && rate >= PlantBalance.At(reference.Rate,model.Product)
                    && limited.Fulfilment >= reference.Fulfilment;
            };
            try
            {
                if (!original.Modular)
                {
                    var probe=equipment.Fresh();
                    probe.TightShelves=tight;
                    var candidate=original.Repack(plan,probe,stop,false,ref forecasts,accept);
                    if (candidate==original && !tight && !original.Modular && original.Coaters==0 &&
                        original.Area>=900 && plan.Steps.Count()>=5)
                    {
                        probe.TightShelves=true;
                        candidate=original.Repack(plan,probe,stop,false,ref forecasts,accept);
                    }
                    return candidate;
                }
                Stock selected;
                var packed = Modules(plan,model.Stock,stop,out selected,true,original,tight);
                forecasts += packed.ModuleTrials;
                if (AutoPlan.Verified(packed) && accept(packed))
                {
                    packed.Raw = original.Raw;
                    return packed;
                }
            }
            catch (InvalidDataException) { }
            catch (InvalidOperationException) { }
            finally { forecasts += trials; }
            return original;
        }

        ModulePage PackModule(Stock stock, int index, Func<bool> stop, ref int trials, bool tight, bool autoTower)
        {
            var old = moduleChecks[moduleChecks.Count-1-index];
            var setup = old.Setup.Fresh();
            setup.Bag = stock.Bag;
            setup.TightShelves = tight;
            // For automatic local logistics a fifth commodity can fit one
            // unlocked ILS. Preserve local-only trade, never require warpers.
            if (autoTower && setup.Dock==1 && !setup.DockWarper && setup.Unlocked(GameIds.ILS) &&
                old.Pick.Docks>1 && (!setup.InGame || setup.Bag(GameIds.ILS)>0))
            {
                var goods=old.Pick.Layouts.Strips[0].Feeds.Union(old.Exports.Keys).Union(old.Pick.Surplus.Keys).ToList();
                if (goods.Count==5)
                {
                    setup.Dock=2;
                    setup.Trade=goods.ToDictionary(id=>id,id=>1);
                }
            }
            var inputs = old.Sub.Active.Where(n=>n.Recipe==null && n.Import>1e-8).ToDictionary(n=>n.Id,n=>n.Import);
            int audited = 0;
            var page = old.Pick.Repack(old.Sub,setup,stop,true,ref trials,line => {
                audited++;
                var trial = line.ForecastSupply(old.Sub,setup,inputs,stop,SupplyWindow,old.Exports.Count>1,SupplyWindow/2);
                return AutoPlan.Safe(trial);
            });
            trials += audited;
            return new ModulePage { Pick=page, Setup=setup, Sub=old.Sub, Group=old.Group,
                Exports=old.Exports, Copies=old.Copies, Missing=page.Missing };
        }

        // Placement operates on the actual demand graph selected by the
        // process search. No changes of recipe, requested rate or tower tier.
        ChainSheets Repack(SupplyChain plan, Stock stock, Func<bool> stop, bool module, ref int forecasts, Func<ChainSheets,bool> accept)
        {
            if (IntegratedMall || SpecialLine || Planar || !Single || !AutoPlan.Verified(this) ||
                stock.Outlet == 1 || stock.Outlet == 2 || stock.Feed != 0 || stock.DockSide != 0)
                return this;
            bool docks = stock.Dock != 0;
            if (!docks && plan.Steps.Count() < 3 && Units.Sum(p => p.Value.Count) < 10) return this;
            ChainSheets partial = null;
            var candidates = new List<ChainSheets>();
            var probe = stock.Fresh();
            probe.WestBank = docks;
            probe.Outlet = 0;
            int stages = plan.Steps.Count();
            int attempts = stages < 8 ? 3 : 4;
            if (module && stages == 1) attempts = Area >= 480 ? 5 : stock.Spray > 0 ? 2 : 1;
            else if (docks && stages < 8 && Area >= 500) attempts = 5;
            else if (stages >= 8 && stock.Spray > 0) attempts = Area >= 4500 ? 10 : 6;
            if (stock.Spray == 0 && stock.TightShelves) attempts = 4;
            if (!docks && stock.Spray == 0 && Area >= 1200 && !stock.TightShelves) attempts = 6;
            // Preserve the normal pitch as a candidate. A narrower
            // approach can prevent a ramp or force a longer detour.
            int passes = !docks && stock.Spray>0 && stock.TightShelves ? 2 : 1;
            for (int pass=0; pass<passes; ++pass)
            for (int mode = docks && !stock.TightShelves ? 0 : 1; mode <= attempts; ++mode)
            {
                if (stop()) throw new OperationCanceledException();
                probe.NarrowCoating = pass==1;
                probe.Shelves = mode;
                try
                {
                    var pick = AssembleOne(plan, probe.Fresh(), false, true, null, true);
                    var bp = pick.Layouts.Pages.Single();
                    if (pick.Area >= Area || pick.Parts > Parts*1.32 && !docks || pick.Missing > Missing ||
                        pick.Docks > Docks || pick.Power > Power + 1e-6 ||
                        pick.TransportBound < .999999 || !FitsPage(bp, stock) ||
                        stock.Narrow && bp.dragBoxSize_y > Layouts.Pages[0].dragBoxSize_y) continue;
                    if (module && docks && !ModuleOutputs(bp).SetEquals(ModuleOutputs(Layouts.Pages[0]))) continue;
                    candidates.Add(pick);
                }
                catch (InvalidDataException) { }
                catch (InvalidOperationException) { }
            }
            foreach (var pick in candidates.OrderBy(p => p.Area).ThenBy(p => p.Parts))
            {
                if (stop()) throw new OperationCanceledException();
                try
                {
                    var page = RoundTripModule(pick.Layouts.Pages.Single(), !module || !docks);
                    Layout.ValidatePowerClearance(page);
                    pick.Layouts.Pages[0] = page;
                    forecasts++;
                    pick.Trial = module ? pick.Forecast(plan,stock,stop,false,0,true) :
                        pick.ForecastLine(plan,stock,stop,false,true);
                    if (!AutoPlan.Verified(pick) || plan.Steps.Where(n=>module||n.IsFinal).Any(n =>
                        PlantBalance.At(pick.Trial.Delivered,n.Id) + 1e-6 < n.Rate * FlowResult.Target)) continue;
                    pick.Raw = Raw;
                    if (accept == null || accept(pick))
                    {
                        if (module || pick.PackedSupply) return pick;
                        if (partial == null) partial=pick;
                    }
                }
                catch (InvalidDataException) { }
                catch (InvalidOperationException) { }
            }
            return partial ?? this;
        }
    }
}
