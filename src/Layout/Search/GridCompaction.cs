using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass
{
    public sealed partial class ChainSheets
    {
        internal ChainSheets CompactLoop(AutoPlan model, Stock equipment, Func<bool> stop, ref int forecasts)
        {
            if (!SpecialLine || !AutoPlan.Verified(this)) return this;
            var original=ContractLoopGrid(model,equipment,stop,ref forecasts);
            return original.FitReturnRows(model.Recipes,equipment,IsFractionator?null:model.Recipes.Loops[LoopRecipe],
                model.Family,stop,ref forecasts);
        }

        ChainSheets ContractLoopGrid(AutoPlan model, Stock equipment, Func<bool> stop, ref int forecasts)
        {
            if (stop()) throw new OperationCanceledException();
            try
            {
                var candidate = IsFractionator ? BuildFractionateOne(equipment, SpecialTarget, true) :
                    BuildLoopOne(model.Recipes,equipment,model.Recipes.Loops[LoopRecipe],SpecialProduct,
                        SpecialTarget,model.Family,true);
                if (!Improves(candidate) || !FitsPage(candidate.Layouts.Pages.Single(),equipment)) return this;
                var inputs = NetInlets.Where(p=>p.Key!=Drug).ToDictionary(p=>p.Key,p=>p.Value);
                forecasts++;
                candidate.Trial = candidate.Forecast(null,equipment,stop);
                if (!AutoPlan.Verified(candidate)) return this;
                forecasts++;
                var limited = candidate.ForecastSpecialSupply(equipment,inputs,stop,SupplyWindow);
                if (!AutoPlan.Safe(limited) || PlantBalance.At(limited.Rate,SpecialProduct) <
                    SpecialTarget * FlowResult.Target) return this;
                candidate.Raw = Raw;
                return candidate;
            }
            catch (InvalidOperationException) { return this; }
            catch (System.IO.InvalidDataException) { return this; }
        }

        const int SupplyWindow = 6 * 60 * 60;

        // Recheck the chosen process under its actual external material
        // budget. A saturated belt simulation cannot expose arrival skew
        // between dependent rows or different modules.
        ChainSheets ReferenceFit(AutoPlan model, Stock equipment, Func<bool> stop, ref int forecasts)
        {
            var plan = model.Chain;
            if (plan == null || Planar || SpecialLine || IntegratedMall || !AutoPlan.Verified(this)) return this;
            var baseline=CheckFit(model,equipment,stop,ref forecasts,false);
            if(Modular || equipment.Dock!=0 || equipment.Cluster || !plan.Steps.Any(n=>n.Kind==1 && n.Machines.Count>=2))
                return baseline;
            // A tighter pitch can change the partition between lanes. Retain
            // the first verified envelope if the new split has worse flow.
            var dense=CheckFit(model,equipment,stop,ref forecasts,true);
            if(!baseline.Improves(dense) || dense.LargestPage>baseline.LargestPage)return baseline;
            // A change of pitch can move a trunk above a second row. A few
            // shorter ground runs should not buy more elevated sections.
            if(RaisedBelts(dense)<=RaisedBelts(baseline))return dense;
            // CheckFit has already proved the finite supply of any replacement.
            // The uncompressed original may still fail at its annotated rate.
            if(baseline!=this)return baseline;
            var inputs=plan.Active.Where(n=>n.Recipe==null && n.Import>1e-8).ToDictionary(n=>n.Id,n=>n.Import);
            forecasts++;
            return baseline.PassSupply(plan,equipment,inputs,stop,model.Product,model.PerMinute) ? baseline : dense;
        }

        static int RaisedBelts(ChainSheets q)
        {
            return q.Layouts.Pages.Sum(p=>p.buildings.Count(b=>
                b.localOffset_z>0 && Stock.IsBelt(b.itemId)));
        }

        ChainSheets CheckFit(AutoPlan model, Stock equipment, Func<bool> stop, ref int forecasts, bool dense)
        {
            var plan=model.Chain;
            try
            {
                ChainSheets next;
                if (Modular)
                {
                    Stock chosen;
                    next = Modules(plan, model.Stock, stop, out chosen, true);
                    forecasts += next.ModuleTrials;
                    if (!AutoPlan.Verified(next) || next.Layouts.Pages.Count > Layouts.Pages.Count ||
                        next.LargestPage > LargestPage || next.Docks > Docks || !Improves(next)) return this;
                    next.Raw = Raw;
                }
                else
                {
                    next = CompactVerified(plan, equipment, stop, false, ref forecasts, dense);
                    if (next == this) return this;
                    var page = next.Layouts.Pages.Single();
                    var copy = BlueprintCopy.Of(page);
                    if (copy == null) return this;
                    Layout.Validate(copy);
                    Layout.ValidatePowerClearance(copy);
                }
                if (stop()) throw new OperationCanceledException();
                var inputs = plan.Active.Where(n => n.Recipe == null && n.Import > 1e-8)
                    .ToDictionary(n => n.Id, n => n.Import);
                forecasts++;
                // Use the same final three-hour observation window as the
                // full finite-supply audit. Short windows can sit on a
                // favourable phase of a split, hiding an underfed tail.
                const int duration = SupplyWindow;
                if (!next.Modular)
                    return next.PassSupply(plan,equipment,inputs,stop,model.Product,model.PerMinute) ? next : this;
                var limited = next.ForecastModuleSupply(plan,equipment,inputs,stop,duration,duration/2);
                if (!AutoPlan.Safe(limited) || PlantBalance.At(limited.Rate,model.Product) <
                    model.PerMinute * FlowResult.Target) return this;
                return next;
            }
            catch (InvalidOperationException) { return this; }
            catch (System.IO.InvalidDataException) { return this; }
        }

        bool Improves(ChainSheets candidate)
        {
            return candidate.Area <= Area && candidate.Parts <= Parts && candidate.Missing <= Missing &&
                candidate.Power <= Power + 1e-6 && candidate.TotalMW <= TotalMW + 1e-6 &&
                candidate.Constraints.Count <= Constraints.Count && candidate.TransportBound >= .999999 &&
                (candidate.Area < Area || candidate.Parts < Parts) && candidate.NetInlets.Count == NetInlets.Count &&
                NetInlets.All(p => candidate.NetInlets.ContainsKey(p.Key) &&
                    Math.Abs(candidate.NetInlets[p.Key] - p.Value) <= 1e-6);
        }

        // The original is owned by the search/cache. Never move its buildings
        // in place. Only the winning topology gets this additional simulation.
        internal ChainSheets CompactVerified(SupplyChain plan, Stock stock, Func<bool> stop,
            bool module, ref int forecasts, bool dense=false)
        {
            if (!AutoPlan.Verified(this) || !Single || IntegratedMall || SpecialLine) return this;
            if (stop()) throw new OperationCanceledException();
            try
            {
                var candidate = One(plan, stock, true, dense);
                if (!Improves(candidate)) return this;
                var page = candidate.Layouts.Pages.Single();
                if (!FitsPage(page, stock) || stock.Narrow && page.dragBoxSize_y > Layouts.Pages[0].dragBoxSize_y)
                    return this;
                Layout.ValidatePowerClearance(page);
                if (stop()) throw new OperationCanceledException();
                forecasts++;
                candidate.Trial = module ? candidate.Forecast(plan,stock,stop,false,0,true) :
                    candidate.ForecastLine(plan,stock,stop,false,true);
                if (!AutoPlan.Verified(candidate)) return this;
                foreach (var n in plan.Steps.Where(n => n.IsFinal))
                    if (PlantBalance.At(candidate.Trial.Delivered,n.Id) + 1e-6 <
                        Math.Min(n.Rate,PlantBalance.At(Trial.Delivered,n.Id))) return this;
                candidate.Raw = Raw;
                return candidate;
            }
            catch (InvalidOperationException) { return this; }
            catch (System.IO.InvalidDataException) { return this; }
        }
    }

    internal sealed partial class Layout
    {
        // Compact the actual routed graph before stretching and power placement.
        // No product, recipe, throughput or search weight enters the geometry.
        void CompactGrid()
        {
            var incoming = new BlueprintBuilding[parts.Count];
            var pinned = new bool[parts.Count];
            foreach (var b in parts)
            {
                if (Stock.IsArm(b.itemId))
                {
                    pinned[b.inputObj.index] = pinned[b.outputObj.index] = true;
                    continue;
                }
                if (!Stock.IsBelt(b.itemId)) continue;
                var next = b.outputObj;
                if (next == null || !Stock.IsBelt(next.itemId)) continue;
                if (incoming[next.index] != null) pinned[next.index] = true;
                incoming[next.index] = b;
            }
            // Keep the entire conveyor through a sprayer, including its
            // neighbours. The coater is not linked via inputObj/outputObj.
            var coaters = new HashSet<int>();
            foreach (var b in parts.Where(p => p.itemId == GameIds.SprayCoater))
                for (int k = -1; k <= 1; ++k)
                {
                    int x = (int)b.localOffset_x, y = (int)b.localOffset_y;
                    coaters.Add(GridKey(x + k, y));
                    coaters.Add(GridKey(x, y + k));
                }
            if (coaters.Count > 0)
                foreach (var b in parts)
                    if (Stock.IsBelt(b.itemId) && coaters.Contains(GridKey((int)b.localOffset_x, (int)b.localOffset_y)))
                        pinned[b.index] = true;

            LowerClearRuns(pinned);
            if (Refinement!=0) ShortenBridges(incoming,pinned);
            var removed = new bool[parts.Count];
            // A routed edge is the external interface. A projection that is
            // clear on the ground can still cross a raised lane or a pole.
            if (Refinement==1 && s.Dock==0) TrimFreeEnds(incoming,pinned,removed);
            else if (!one.Perimeter && s.Shelves == 0 && (!SharedCoating || s.Dock!=0 && !ReplayCoating))
                TrimApproaches(incoming, pinned, removed);
            ContractAxis(incoming, pinned, removed, true);
            ContractAxis(incoming, pinned, removed, false);
            if (removed.Contains(true)) RemoveBeltCells(removed);
        }

        // A whole elevated run can descend together only if both ends are
        // ground belts. Inspect every projected half-cell, even at turns.
        void LowerClearRuns(bool[] pinned)
        {
            if (!parts.Any(b => Stock.IsBelt(b.itemId) && b.localOffset_z > 0)) return;
            var space = new BeltSpace(parts.Count);
            foreach (var b in parts) if (Stock.IsBelt(b.itemId)) space.Check(b);
            space.ProtectOpenPorts(parts);
            var run = new List<BlueprintBuilding>();
            foreach (var first in parts)
            {
                if (!Stock.IsBelt(first.itemId) || first.localOffset_z != 0 ||
                    first.outputObj == null || first.outputObj.localOffset_z == 0) continue;
                run.Clear();
                var prior = first;
                for (var b = first.outputObj; b != null && run.Count < parts.Count; b = b.outputObj)
                {
                    if (!Stock.IsBelt(b.itemId) || b.inputObj != null || space.Crossed(prior, b)) break;
                    if (b.localOffset_z == 0)
                    {
                        foreach (var p in run) p.localOffset_z = p.localOffset_z2 = 0;
                        break;
                    }
                    if (pinned[b.index] || b.parameters.Length != 0) break;
                    run.Add(b);
                    prior = b;
                }
            }
        }

        static bool SameLane(BlueprintBuilding a, BlueprintBuilding b)
        {
            return b != null && b.itemId == a.itemId && b.inputObj == null &&
                   a.localOffset_z == b.localOffset_z && a.localOffset_y == b.localOffset_y &&
                   b.localOffset_x == a.localOffset_x + 1;
        }

        void TrimApproaches(BlueprintBuilding[] incoming, bool[] pinned, bool[] removed)
        {
            var overpasses = new HashSet<int>();
            foreach (var b in parts)
                if (Stock.IsBelt(b.itemId) && b.localOffset_z > 0)
                    overpasses.Add(GridKey((int)b.localOffset_x,(int)b.localOffset_y));
            foreach (var end in parts)
            {
                if (removed[end.index] || !Stock.IsBelt(end.itemId) || end.inputObj != null ||
                    end.localOffset_z != 0 || end.parameters.Length < 2 || end.parameters[0] <= 0) continue;
                bool output = end.outputObj == null;
                if (!output && incoming[end.index] != null) continue;
                var tip = end;
                // Stop before an arm, turn, port, ramp or grade transition.
                while (!pinned[tip.index] && !overpasses.Contains(GridKey((int)tip.localOffset_x,(int)tip.localOffset_y)))
                {
                    var next = output ? incoming[tip.index] : tip.outputObj;
                    if (next == null || next.parameters.Length != 0 || pinned[next.index] ||
                        next.inputObj != null || !(output ? SameLane(next, tip) : SameLane(tip, next))) break;
                    var following = output ? incoming[next.index] : next.outputObj;
                    if (following == null || !(output ? SameLane(following, next) : SameLane(next, following))) break;
                    removed[tip.index] = true;
                    tip = next;
                }
                if (tip == end) continue;
                tip.parameters = end.parameters;
                if (output)
                {
                    tip.outputObj = null;
                    tip.tempOutputObjIdx = -1;
                    tip.outputToSlot = end.outputToSlot;
                    var ports = one.Discharge.ContainsKey(end.index) ? one.Discharge : one.SideOutlets;
                    int material;
                    if (ports.TryGetValue(end.index, out material))
                    {
                        ports.Remove(end.index);
                        ports.Add(tip.index, material);
                    }
                }
                else incoming[tip.index] = null;
            }
        }

        // Every occupied slice is rigid unless all its objects are interior
        // cells of straight, level unit belts along this axis. A single prefix
        // sum then translates every retained object without changing order.
        static int FixedPadding(BlueprintBuilding b,bool horizontal)
        {
            int pad=Math.Max(1,BodyPadding(b,horizontal));
            // Native assemblers still collide at a three-cell horizontal
            // pitch when there is no sorter on either facing side.
            return horizontal && Stock.Pools[0].Contains(b.itemId)?Math.Max(2,pad):pad;
        }

        int ColumnPadding(BlueprintBuilding b,int minimum)
        {
            int pitch=s.Zone.BodyPitch(b.itemId,Math.Round(b.yaw/90)%2!=0);
            return Math.Max(minimum,pitch/2);
        }

        void ContractAxis(BlueprintBuilding[] incoming, bool[] pinned, bool[] removed, bool horizontal)
        {
            Func<BlueprintBuilding,float> coord = horizontal ?
                (Func<BlueprintBuilding,float>)(b => b.localOffset_x) : b => b.localOffset_y;
            int min = (int)Math.Floor(parts.Min(coord)), max = (int)Math.Ceiling(parts.Max(coord));
            var keep = new bool[max - min + 1];
            Action<int,int> reserve = (lo,hi) => {
                for (int i = Math.Max(lo, min); i <= Math.Min(hi, max); ++i) keep[i - min] = true;
            };
            var towers = new SortedSet<int>();
            foreach (var b in parts)
            {
                if (removed[b.index]) continue;
                int x = (int)Math.Round(coord(b));
                if (Stock.IsArm(b.itemId))
                {
                    int from = (int)Math.Round(coord(b.inputObj)), to = (int)Math.Round(coord(b.outputObj));
                    int tip = (int)Math.Round(horizontal ? b.localOffset_x2 : b.localOffset_y2);
                    reserve(Math.Min(Math.Min(from,to), Math.Min(x,tip)), Math.Max(Math.Max(from,to), Math.Max(x,tip)));
                    continue;
                }
                if (Stock.IsBelt(b.itemId))
                {
                    var a = incoming[b.index];
                    var c = b.outputObj;
                    if (!pinned[b.index] && b.inputObj == null && b.parameters.Length == 0 &&
                        a != null && c != null && a.itemId == b.itemId && c.itemId == b.itemId &&
                        a.localOffset_z == b.localOffset_z && c.localOffset_z == b.localOffset_z &&
                        x == coord(b) && Math.Abs(coord(a) - x) == 1 && coord(c) - x == x - coord(a))
                        continue;
                    reserve((int)Math.Floor(coord(b)), (int)Math.Ceiling(coord(b)));
                    continue;
                }
                int pad = FixedPadding(b,horizontal);
                // Whole-column deletion must preserve the latitude pitch.
                // Do not inflate the optimistic shelf bound or bind adjacent
                // tracks together: they can slide independently before fitting.
                if(horizontal&&s.Zone!=null&&!s.Zone.Middle)
                    pad=ColumnPadding(b,pad);
                reserve(x - pad, x + pad);
                if (Tower(b.itemId)) towers.Add(x);
            }
            // Reserve the original class of tower spacing. Never turn a
            // wide-latitude design into an equator-only one to save cells.
            int last = int.MinValue;
            foreach (int x in towers)
            {
                if (last != int.MinValue)
                {
                    int required = Math.Min(x-last, TowerPitch(s.Dock == 2,true));
                    int free = x-last-required;
                    for (int k=last+1; k<x; ++k)
                        if (!keep[k-min] && free-- <= 0) keep[k-min] = true;
                }
                last=x;
            }
            var shift = new int[keep.Length];
            int cuts = 0;
            for (int i = 0; i < keep.Length; ++i)
            {
                shift[i] = cuts;
                if (!keep[i]) ++cuts;
            }
            if (cuts == 0) return;
            foreach (var b in parts)
            {
                if (removed[b.index]) continue;
                int slot = (int)Math.Round(coord(b)) - min;
                if (!keep[slot])
                {
                    // A whole axis shift preserves both ends of every sorter.
                    if (!Stock.IsBelt(b.itemId)) throw new System.IO.InvalidDataException("压缩触及固定建筑");
                    removed[b.index] = true;
                    continue;
                }
                if (horizontal) { b.localOffset_x -= shift[slot]; b.localOffset_x2 -= shift[slot]; }
                else { b.localOffset_y -= shift[slot]; b.localOffset_y2 -= shift[slot]; }
            }
            foreach (var b in parts)
            {
                if (removed[b.index] || !Stock.IsBelt(b.itemId)) continue;
                var next = b.outputObj;
                while (next != null && removed[next.index]) next = next.outputObj;
                if (next == b.outputObj) continue;
                b.outputObj = next;
                incoming[next.index] = b;
            }
        }
    }
}
