using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass
{
    public sealed partial class ChainSheets
    {
        internal bool PackedSupply;
        // The lowest share of its fair output measured with one short inlet.
        double shortShare=1;

        // Slow sorters on shared starter feeds can drain an accumulated
        // buffer in bursts. Require a proportional response to one limited
        // inlet as well as steady output with all inlets available. A line
        // with a by-product can even stop for good when an inlet runs short.
        bool StableIntakes(AutoPlan model,Stock stock,Dictionary<int,double> feed,
            Func<bool> stop,ChainSheets baseline)
        {
            // Only compare shortage recovery with a slow-arm constraint.
            // Auto-selected inexpensive arms in a high-tech plan are not
            // an early-game equipment limit.
            var requested=model.Stock;
            bool limited=requested.ArmTier>0 ? requested.ArmTier<=2 :
                !requested.Unlocked(GameIds.SorterIII) && !requested.Unlocked(GameIds.PileSorter);
            if (!limited || stock.Spray!=0 || stock.Dock!=0 || feed.Count<2 ||
                !Layouts.Pages[0].buildings.Any(b=>b.itemId==GameIds.SorterI || b.itemId==GameIds.SorterII))
                return true;
            var plan=model.Chain;
            int product=model.Product;
            double goal=model.PerMinute;
            const double fraction=.6;
            // On much less land a line may lose a twentieth of that response,
            // on a third of the land a ninth.
            double saved=1-Area/(double)baseline.Area;
            double least=saved>=.15?1-Math.Max(.05,saved/6):baseline.shortShare;
            foreach(var material in feed)
            {
                if(stop())throw new OperationCanceledException();
                var partial=new Dictionary<int,double>(feed);
                partial[material.Key]*=fraction;
                var sample=ForecastSupply(plan,stock,partial,stop);
                if(Math.Abs(PlantBalance.At(sample.Rate,product)/goal-fraction)<=1e-5 &&
                    sample.Starved.Count>0)continue;
                // The bursts come and go within an hour or two. Ten minutes
                // only tell where in that cycle a line is, so take three
                // hours. More than the share is a drained buffer, no fault.
                sample=ForecastSupply(plan,stock,partial,stop,SupplyWindow,false,SupplyWindow/2);
                double share=PlantBalance.At(sample.Rate,product)/(goal*fraction);
                if(share<least-Math.Min(.1/goal,.001)/fraction ||
                    sample.Starved.Count==0 || sample.SideBlocked>0)
                {
                    // A transient improvement must never displace the only
                    // line that reaches the nominal six-hour target.
                    return baseline.Single && !baseline.PassSupply(plan,stock,feed,stop,product,goal);
                }
                shortShare=Math.Min(shortShare,share);
            }
            return true;
        }

        // A compact sheet has longer shared belts than the loose one. Fed
        // with exactly what it needs, they still take a little after three
        // hours. Tells whether a line that fails PassSupply misses only the
        // last thousandth, and makes its full rate once it may take more.
        bool NearGoal(AutoPlan model,Stock stock,Dictionary<int,double> feed,Func<bool> stop)
        {
            var exact=ForecastSupply(model.Chain,stock,feed,stop,SupplyWindow,false,SupplyWindow/2);
            if(exact.SideBlocked>0 || PlantBalance.At(exact.Rate,model.Product)<model.PerMinute*.999)return false;
            var full=ForecastSupply(model.Chain,stock,new Dictionary<int,double>(),stop,SupplyWindow,false,SupplyWindow/2);
            return AutoPlan.Safe(full) && PlantBalance.At(full.Rate,model.Product)>=model.PerMinute*FlowResult.Target;
        }

        // Preserve the exact, already measured process and page partition.
        // Comparing against its final compact result (rather than the initial
        // unsqueezed plan) also protects small/capped starter blueprints.
        internal ChainSheets CompactFinal(AutoPlan model, Stock equipment, Func<bool> stop, ref int forecasts,
            ModuleSamples samples=null)
        {
            var original = this;
            if (model.Chain!=null && Single && !Planar && !SpecialLine && !IntegratedMall &&
                equipment.Dock==0 && equipment.Spray==0 && (equipment.Limit<=0 || equipment.Limit>150 || equipment.Unlocked(GameIds.SorterII)) && AutoPlan.Verified(this))
            {
                var facing=TryFacing(model,equipment,stop,ref forecasts);
                if (facing!=null) return facing;
            }
            // The packed geometry does not consume the output of the old
            // compaction pass. Avoid simulating an unused intermediate.
            if (!Modular && (Coaters>0 || Parts<240 || equipment.Dock!=0 || Planar || Perimeter ||
                equipment.Limit>0 && equipment.Limit<=150))
                original=ReferenceFit(model,equipment,stop,ref forecasts);
            else if(!Modular) {
                var packed=PackFinal(model,equipment,stop,ref forecasts,false,samples);
                if (packed!=this && packed.PackedSupply) return packed;
                original=ReferenceFit(model,equipment,stop,ref forecasts);
                if (original==this) return packed;
            }
            return original.PackFinal(model,equipment,stop,ref forecasts,false,samples);
        }

        ChainSheets TryFacing(AutoPlan model, Stock stock, Func<bool> stop, ref int forecasts)
        {
            var plan=model.Chain;
            var setup=stock.Fresh();
            var maps=FloorPlan.Facing(plan,setup,stop);
            if(maps.Count==0)return null;
            var inputs=plan.Active.Where(n=>n.Recipe==null && n.Import>1e-8)
                .ToDictionary(n=>n.Id,n=>n.Import);
            int attempts=0;
            foreach(var map in maps){
                if(stop())throw new OperationCanceledException();
                try{
                    var line=AssembleOne(plan,setup.Fresh(),false,false,map);
                    if (line.Area>=Area || line.Parts>Parts || line.Missing>Missing ||
                        line.Power>Power+1e-6 || line.TransportBound<.999999 ||
                        line.NetInlets.Count!=NetInlets.Count ||
                        NetInlets.Any(p=>Math.Abs(p.Value-PlantBalance.At(line.NetInlets,p.Key))>1e-6))continue;
                    var page=RoundTripModule(line.Layouts.Pages.Single(),true);
                    if(!FitsPage(page,stock))continue;
                    line.Layouts.Pages[0]=page;
                    forecasts++;
                    line.Trial=line.ForecastLine(plan,setup,stop,false,true);
                    if(!AutoPlan.Verified(line))continue;
                    if(++attempts>3)break;
                    forecasts++;
                    if(!line.PassSupply(plan,setup,inputs,stop,model.Product,model.PerMinute) ||
                        !line.StableIntakes(model,setup,inputs,stop,this))continue;
                    line.Raw=Raw;
                    line.PackedSupply=true;
                    line.FloorArm=setup.ArmTier;
                    return line;
                }catch(InvalidOperationException){}
                 catch(InvalidDataException){}
            }
            return null;
        }

        // The rows of a compact sheet split a stage differently, and each of
        // them needs whole machines. An extra one mostly idles, but its rated
        // power counts in full. Offer the sheet that the power limit of the
        // other passes rejects when it takes much less land, or null. The
        // caller weighs land against power up to the same limit. See
        // Front.Rival.
        internal const double MostPower=1.5;
        internal ChainSheets RoomSaver(AutoPlan model,Stock equipment,Func<bool> stop,ref int forecasts)
        {
            if(!Single || Modular)return null;
            var next=PackFinal(model,equipment,stop,ref forecasts,false,null,MostPower);
            if(next==this || !next.PackedSupply)return null;
            var fine=next.PolishPage(model.Chain,equipment,stop,false,ref forecasts,model);
            return next.DominantLayout(fine) && AutoPlan.Verified(fine)?fine:next;
        }

        internal ChainSheets PackFinal(AutoPlan model,Stock equipment,Func<bool> stop,ref int forecasts,bool tight,
            ModuleSamples samples=null,double power=1)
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
            // Second best: it counts only where every full one is much larger.
            ChainSheets near=null;
            var rejected=new HashSet<int>();
            Func<ChainSheets,bool> accept = line => {
                if (line.Parts == 0 || line.Area >= original.Area || line.Missing > original.Missing ||
                    line.Docks > original.Docks || line.Power > original.Power*power + 1e-6 ||
                    line.NetInlets.Count != original.NetInlets.Count || original.NetInlets.Any(p =>
                        !line.NetInlets.ContainsKey(p.Key) || Math.Abs(line.NetInlets[p.Key]-p.Value)>1e-6)) return false;
                trials++;
                if (!line.Modular)
                {
                    bool full=line.PassSupply(plan,equipment,inputs,stop,model.Product,model.PerMinute);
                    if((full || !tight && (near==null || line.Outline<near.Outline) && line.NearGoal(model,equipment,inputs,stop)) &&
                        line.StableIntakes(model,equipment,inputs,stop,original))
                    {
                        if(full)line.PackedSupply=true;
                        else near=line;
                    }
                }
                else
                {
                    var limited=line.ForecastModuleSupply(plan,equipment,inputs,stop,SupplyWindow,SupplyWindow/2,rejected,samples);
                    line.PackedSupply=AutoPlan.Safe(limited) &&
                        PlantBalance.At(limited.Rate,model.Product)>=model.PerMinute*FlowResult.Target;
                }
                return line.PackedSupply;
            };
            try
            {
                if (!original.Modular)
                {
                    var probe=equipment.Fresh();
                    probe.TightShelves=tight;
                    var candidate=original.Repack(plan,probe,stop,false,ref forecasts,accept,power);
                    if (candidate==original && !tight && !original.Modular && original.Coaters==0 &&
                        original.Area>=900 && plan.Steps.Count()>=5)
                    {
                        probe.TightShelves=true;
                        candidate=original.Repack(plan,probe,stop,false,ref forecasts,accept,power);
                    }
                    // Only then give slow ones an hour. A sheet that passes at
                    // once can often be squeezed further than a smaller slow one.
                    // The squeezing itself takes nothing but full, quick sheets.
                    if(!tight && (candidate==original || near!=null && near.Outline*100L<=candidate.Outline*85L))
                    {
                        probe.TightShelves=false;
                        var late=original.Repack(plan,probe,stop,false,ref forecasts,accept,power,true);
                        if(late!=original && late.Outline*100L<=candidate.Outline*(candidate==original?85L:99L))
                        {
                            // It makes the full rate, so nothing less is needed.
                            candidate=late;
                            near=null;
                        }
                    }
                    if(near!=null && near.Outline*100L<=candidate.Outline*85L)
                    {
                        near.PackedSupply=true;
                        return near;
                    }
                    // On a long coated line a shared ingredient may fill
                    // early machines before the tail. If no shelf survives,
                    // try different return lengths on the serial topology.
                    // Keep the same recipe, sockets, arm and belt settings.
                    if(candidate==original && !tight && power==1 && Coaters>0 && equipment.Dock==0 &&
                        equipment.RowSpan==0 && equipment.RowPolicy==0 && !equipment.KeepOrder)
                    {
                        trials++;
                        if(!original.PassSupply(plan,equipment,inputs,stop,model.Product,model.PerMinute))
                            return SerialFallback(model,equipment,stop,ref forecasts,accept);
                    }
                    return candidate;
                }
                // The first pass may have stopped at a long serial layout.
                // Preserve the cheap pure-belt retry on the compact option.
                // ReducePages independently tries the full graph with shared
                // stations regardless of these machine and stage thresholds.
                if (!BeltCopies && model.Stock.Dock==0 && model.Stock.Feed==0 &&
                    model.Stock.RowSpan==0 && model.Stock.RowPolicy==0 &&
                    plan.Steps.Sum(n=>n.Machines.Count)<=40 && plan.Steps.Count()<=20)
                {
                    var setup=model.Stock.Fresh();
                    setup.ArmTier=ModuleTiers(setup,Stock.Arms,setup.ArmTier).First();
                    setup.BeltTier=ModuleTiers(setup,Stock.Belts,setup.BeltTier).First();
                    var single=Repack(plan,setup,stop,false,ref forecasts,accept);
                    if(single!=this && single.PackedSupply)return single;
                }
                Stock selected;
                var packed = Modules(plan,model.Stock,stop,out selected,true,original,tight);
                forecasts += packed.ModuleTrials;
                bool passed=AutoPlan.Verified(packed) && accept(packed);
                if (!passed && rejected.Count>0 && !packed.BeltCopies)
                {
                    packed=Modules(plan,model.Stock,stop,out selected,true,original,tight,packed,rejected);
                    forecasts+=packed.ModuleTrials;
                    passed=AutoPlan.Verified(packed) && accept(packed);
                }
                if (passed)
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

        ChainSheets SerialFallback(AutoPlan model,Stock equipment,Func<bool> stop,
            ref int forecasts,Func<ChainSheets,bool> accept)
        {
            var shortlist=new List<ChainSheets>();
            for(int v=0;v<6;v++)
            {
                if(v==equipment.Variant)continue;
                if(stop())throw new OperationCanceledException();
                try
                {
                    var trial=equipment.Fresh();
                    trial.Variant=v;
                    var page=One(model.Chain,trial,true);
                    if(Improves(page) && FitsPage(page.Layouts.Pages.Single(),trial) &&
                        (!trial.Narrow || page.Layouts.Pages[0].dragBoxSize_y<=Layouts.Pages[0].dragBoxSize_y) &&
                        RaisedBelts(page)<=RaisedBelts(this)*1.25+6)
                        shortlist.Add(page);
                }
                catch(InvalidDataException){}
                catch(InvalidOperationException){}
            }
            foreach(var line in shortlist.OrderBy(c=>c.Area).ThenBy(c=>c.Parts).Take(4))
            {
                if(stop())throw new OperationCanceledException();
                try
                {
                    line.Layouts.Pages[0]=RoundTripModule(line.Layouts.Pages[0],true);
                    forecasts++;
                    line.Trial=line.ForecastLine(model.Chain,equipment,stop,false,true);
                    if(!AutoPlan.Verified(line) || !accept(line))continue;
                    line.Raw=Raw;
                    return line;
                }
                catch(InvalidDataException){}
                catch(InvalidOperationException){}
            }
            return this;
        }

        static bool ModuleFed(ChainSheets page,SupplyChain sub,Stock setup,
            Dictionary<int,double> exports,Func<bool> stop)
        {
            var feed=sub.Active.Where(n=>n.Recipe==null && n.Import>0).ToDictionary(n=>n.Id,n=>n.Import);
            if(exports.Count==1)
                return page.PassSupply(sub,setup,feed,stop,exports.First().Key,exports.First().Value);
            var sample=page.ForecastSupply(sub,setup,feed,stop,SupplyWindow,true,SupplyWindow/2);
            return AutoPlan.Safe(sample) && exports.All(p=>
                PlantBalance.At(sample.Rate,p.Key)>=p.Value*FlowResult.Target);
        }

        ModulePage PackModule(Stock stock, int index, Func<bool> stop, ref int trials, bool tight, bool autoTower, ChainSheets exclude=null)
        {
            var old = moduleChecks[moduleChecks.Count-1-index];
            if (old.Pick.Dense) return old;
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
            // A single bad branch must not discard an entire packed factory.
            // Screen the local flow first for shared or branching subgraphs,
            // then verify actual measured transfers across all pages together.
            Func<ChainSheets,bool> verify=pick=>
                (exclude==null || pick.Area!=exclude.Area || pick.Parts!=exclude.Parts) &&
                (old.Group.Length==1 && pick.Linked==0 && pick.FeedSplitters==0 ||
                 Delivers(pick,old.Sub,old.Group,old.Exports,old.Copies) && ModuleFed(pick,old.Sub,setup,old.Exports,stop));
            var page = old.Pick.Repack(old.Sub,setup,stop,true,ref trials,verify);
            return new ModulePage { Pick=page, Setup=setup, Sub=old.Sub, Group=old.Group,
                Exports=old.Exports, Copies=old.Copies, Missing=page.Missing };
        }

        // For near-equal footprints prefer the shorter outer corridor.
        // Penalize empty margins, belt count and towers together so a
        // larger footprint alone can never improve a fully occupied bank.
        static double BankCost(ChainSheets page)
        {
            var units=page.Layouts.Pages[0].buildings.Where(b=>b.recipeId>0).ToArray();
            if(units.Length==0)return page.Area;
            double span=(units.Max(b=>b.localOffset_x)-units.Min(b=>b.localOffset_x)+3)*
                (units.Max(b=>b.localOffset_y)-units.Min(b=>b.localOffset_y)+3);
            return page.Area+1.6*Math.Max(0,page.Area-span)+.4*page.Parts+55*page.Docks;
        }

        // Placement operates on the actual demand graph selected by the
        // process search. No changes of recipe, requested rate or tower tier.
        // With a power factor above one only sheets the strict search left out
        // are considered, and only for a real gain in area.
        ChainSheets Repack(SupplyChain plan, Stock stock, Func<bool> stop, bool module, ref int forecasts, Func<ChainSheets,bool> accept,
            double power=1,bool patient=false)
        {
            if (IntegratedMall || SpecialLine || Planar || !(Single || Modular && !module) || !AutoPlan.Verified(this) ||
                stock.Outlet == 1 || stock.Outlet == 2 || stock.Feed != 0 || stock.DockSide != 0)
                return this;
            bool docks = stock.Dock != 0;
            if (!docks && plan.Steps.Count() < 3 && Units.Sum(p => p.Value.Count) < 10) return this;
            var candidates = new List<ChainSheets>();
            var probe = stock.Fresh();
            probe.WestBank = docks;
            probe.Outlet = 0;
            int stages = plan.Steps.Count();
            int attempts = stages < 8 ? 3 : 4;
            if (module && stages == 1) attempts = Area >= 480 ? 5 : Units.Sum(p=>p.Value.Count)>=6 ? 3 : stock.Spray > 0 ? 2 : 1;
            else if (docks && stages < 8 && Area >= 500) attempts = 5;
            else if (stages >= 8 && stock.Spray > 0) attempts = Area >= 4500 ? 10 : 6;
            if (module && docks && Area>240) attempts=8;
            if (stock.Spray == 0 && stock.TightShelves) attempts = Area>=900 ? 10 : 4;
            if (!docks && stock.Spray == 0 && Area >= 1200 && !stock.TightShelves) attempts = 8;
            // Preserve the normal pitch as a candidate. A narrower
            // approach can prevent a ramp or force a longer detour.
            int passes = !docks && stock.Spray>0 && (stock.TightShelves || stages>=8) ? 2 : 1;
            for (int pass=0; pass<passes; ++pass)
            for (int mode = docks && !stock.TightShelves ? 0 : 1; mode <= attempts; ++mode)
            {
                if (stop()) throw new OperationCanceledException();
                if(pass==1 && !stock.TightShelves && mode>4)break;
                if(module && mode==8 && stock.Spray==0)continue;
                probe.NarrowCoating = pass==1;
                probe.Shelves = mode;
                try
                {
                    var pick = AssembleOne(plan, probe.Fresh(), false, true, null, true,
                        maxArea:Area-1,maxParts:docks?int.MaxValue:(int)(Parts*1.12));
                    var bp = pick.Layouts.Pages.Single();
                    if (pick.Area >= Area || pick.Parts > Parts*1.12 && !docks || pick.Missing > Missing ||
                        (!docks && pick.Area > Area*.80 && (pick.Parts > Parts*1.03 ||
                         RaisedBelts(pick)>RaisedBelts(this)*1.25+6)) ||
                        pick.Docks > Docks || pick.Power > Power*power + 1e-6 ||
                        power > 1 && (pick.Power <= Power + 1e-6 || pick.Area*100L > Area*85L) ||
                        pick.TransportBound < .999999 || !FitsPage(bp, stock) ||
                        stock.Narrow && bp.dragBoxSize_y > Layouts.Pages[0].dragBoxSize_y) continue;
                    if (docks && !stock.Narrow && Layout.CompactTowers(bp) && !Layout.CompactTowers(Layouts.Pages[0])) continue;
                    if (module && docks && !ModuleOutputs(bp).SetEquals(ModuleOutputs(Layouts.Pages[0]))) continue;
                    candidates.Add(pick);
                }
                catch (InvalidDataException) { }
                catch (InvalidOperationException) { }
            }
            // Shortlist before paying for serialization and long validation.
            // Distinct geometry first, deterministic order within equal cost.
            int checkedFlows=0;
            foreach (var pick in candidates.OrderBy(p => module ? BankCost(p) : p.Outline).ThenBy(p => p.Parts))
            {
                if (stop()) throw new OperationCanceledException();
                try
                {
                    // RoundTripModule already checks geometry and power on this copy.
                    var page = RoundTripModule(pick.Layouts.Pages.Single(), !module || !docks);
                    pick.Layouts.Pages[0] = page;
                    forecasts++;
                    pick.Trial = module ? pick.Forecast(plan,stock,stop,false,0,true) :
                        pick.ForecastLine(plan,stock,stop,false,true);
                    // The short window can end while long shared belts still
                    // fill. Look again after an hour before giving up.
                    if (patient && !module && !AutoPlan.Safe(pick.Trial) && pick.Trial.SideBlocked==0)
                        pick.Trial = pick.Forecast(plan,stock,stop,false,3600,true);
                    if (!AutoPlan.Verified(pick) || plan.Steps.Where(n=>module||n.IsFinal).Any(n =>
                        PlantBalance.At(pick.Trial.Delivered,n.Id) + 1e-6 < n.Rate * FlowResult.Target)) continue;
                    pick.Raw = Raw;
                    if (++checkedFlows>(module?3:5)) break;
                    if (accept(pick)) return pick;
                }
                catch (InvalidDataException) { }
                catch (InvalidOperationException) { }
            }
            return this;
        }
    }
}
