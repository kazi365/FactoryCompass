using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass
{
    public sealed partial class ChainSheets
    {
        public int LoopRecipe;
        internal static double LoopDuty(int machineId, double speed)
        {
            return speed > 1 && machineId == GameIds.Refinery ? .9 : 1;
        }

        public static ChainSheets LoopOne(Planner recipes, Stock source, Formula formula, int product, double targetRate, Func<int, int> family)
        {
            var set=BuildLoopOne(recipes,source,formula,product,targetRate,family);
            set.Trial=set.Forecast(null,source);
            int forecasts=1;
            return set.FitReturnRows(recipes,source,formula,family,()=>false,ref forecasts);
        }

        internal static ChainSheets BuildLoopOne(Planner recipes, Stock source, Formula formula, int product, double targetRate, Func<int, int> family, bool compact=false, int gap=0)
        {
            var s = source.Fresh();
            var set = new ChainSheets(s.Facilities) { Joined = true, Variant = s.Variant, LoopRecipe = formula.Id };
            double actualRate, unitMw;
            int count, machineId;
            var whole = new Layout(s).SelfLoopLine(recipes, set, formula, product, targetRate, family, out actualRate, out count, out machineId, out unitMw, compact, gap);
            set.Append(whole, 0);
            set.Flights.Add("");
            set.Missing = set.Layouts.Short = s.Miss;
            int kind = family(formula.Type);
            var req = new Request(product, formula.Id, kind, formula.In, formula.Qty, machineId);
            set.Units[product] = Enumerable.Repeat(req, count).ToList();
            set.Capacity[product] = actualRate;
            set.Power = count * unitMw;
            set.EstimateSpecial(product, targetRate);
            if(s.Inlets!=null)set.CheckInlets(s);
            set.refining=new SupplyChain(recipes,s,formula,product,targetRate,actualRate,machineId);
            return set;
        }

        // Special lines size their circulating flow separately from the
        // external demand. Retain the measured reference and its exact
        // split into rings, including all priority ports and seed loops.
        internal ChainSheets FitReturnRows(Planner recipes, Stock equipment, Formula formula,
            Func<int,int> family, Func<bool> stop, ref int forecasts)
        {
            if(!AutoPlan.Verified(this) || equipment.KeepLanes || equipment.PreferHistory || SpecialTarget<=0)return this;
            var before=Layouts.Pages.Single();
            var leads=Layout.Approaches(before);
            // The annotated supply may exceed demand due to rounding to a
            // whole refinery or ring. Check both settings at the same ports.
            var inputs=NetInlets.Where(p=>p.Key!=Drug).ToDictionary(p=>p.Key,p=>p.Value);
            var budgets=new List<Dictionary<int,double>>{inputs};
            double capacity=Capacity[SpecialProduct];
            if(capacity>SpecialTarget+1e-6)
                budgets.Add(inputs.ToDictionary(p=>p.Key,p=>p.Value*SpecialTarget/capacity));
            var choices=new List<ChainSheets>();
            for(int option=0;option<3;option++)
            {
                if(option==0 && equipment.Dock!=0 && equipment.ShortDock)continue;
                if(stop())throw new OperationCanceledException();
                try
                {
                    var stock=equipment.Fresh();
                    // The first probe shortens tower leads or contracts the
                    // belt grid. On an open page also retain untrimmed ports:
                    // a shorter belt end may leave extra work at the edge.
                    if(option==0 && stock.Dock!=0)stock.ShortDock=true;
                    bool contract=stock.Dock!=0 || option==0;
                    int gap=option==2 ? 2 : 1;
                    var next=IsFractionator ? BuildFractionateOne(stock,SpecialTarget,contract,gap) :
                        BuildLoopOne(recipes,stock,formula,SpecialProduct,SpecialTarget,family,contract,gap);
                    var bp=next.Layouts.Pages.Single();
                    if(next.Area>=Area || bp.dragBoxSize_x>before.dragBoxSize_x || bp.dragBoxSize_y>before.dragBoxSize_y ||
                        !FitsPage(bp,equipment) || !DominantLayout(next) || next.Capacity[SpecialProduct]!=Capacity[SpecialProduct] ||
                        next.Coaters!=Coaters || next.FeedSplitters!=FeedSplitters || next.FeedPilers!=FeedPilers ||
                        next.Discharge.Count!=Discharge.Count || next.SideOutlets.Count!=SideOutlets.Count ||
                        Layout.CompactTowers(bp) && !Layout.CompactTowers(before) ||
                        !Layout.AccessibleEnds(bp) || !Layout.Approaches(bp).Fits(leads))continue;
                    choices.Add(next);
                }
                catch(InvalidOperationException){}
                catch(InvalidDataException){}
            }
            foreach(var next in choices.OrderBy(q=>q.Area).ThenBy(q=>q.Parts).Take(2))
            {
                if(stop())throw new OperationCanceledException();
                try
                {
                    next.Layouts.Pages[0]=RoundTripModule(next.Layouts.Pages[0],true);
                    forecasts++;
                    next.Trial=next.Forecast(null,equipment,stop);
                    if(!AutoPlan.Verified(next) || next.Trial.SideBlocked>Trial.SideBlocked ||
                        PlantBalance.At(next.Trial.Rate,SpecialProduct)+1e-6<PlantBalance.At(Trial.Rate,SpecialProduct))continue;
                    int start,arrival;
                    if(Trial.First.TryGetValue(SpecialProduct,out start) &&
                        (!next.Trial.First.TryGetValue(SpecialProduct,out arrival) || arrival>start))continue;
                    bool verified=true;
                    foreach(var feed in budgets)
                    {
                        forecasts++;
                        var limited=next.ForecastSpecialSupply(equipment,feed,stop,SupplyWindow);
                        if(!AutoPlan.Safe(limited) || limited.SideBlocked>0 ||
                            PlantBalance.At(limited.Rate,SpecialProduct)<SpecialTarget*FlowResult.Target)
                        {
                            verified=false;
                            break;
                        }
                    }
                    if(!verified)continue;
                    next.Raw=Raw;
                    return next;
                }
                catch(InvalidOperationException){}
                catch(InvalidDataException){}
            }
            return this;
        }
    }

    internal sealed partial class Layout
    {
        void AttachLoopArms(Band band, BlueprintBuilding machine, int side, int port, int itemId, double perMachineRate, Dictionary<int, BlueprintBuilding> cells, bool isOut)
        {
            var socket = Position(band, machine, side, port);
            int column = (int)Math.Round(socket.X);
            var target = new End(cells[column], socket.X);
            if (isOut)
                Arm(socket, target, itemId);
            else
                Arm(target, socket, itemId);

            double supplied = ArmTransport.Rate(s, parts.Last());
            for (int extraPort = 0; extraPort < 3 && perMachineRate > supplied + 1e-6; extraPort++)
            {
                if (extraPort == port)
                    continue;
                var extra = Position(band, machine, side, extraPort);
                BlueprintBuilding cell;
                if (!cells.TryGetValue((int)Math.Round(extra.X), out cell))
                    continue;
                if (!extraSockets.Add(machine.index * 16 + extra.Slot))
                    continue;
                var beltEnd = new End(cell, extra.X);
                if (isOut)
                    Arm(extra, beltEnd, itemId);
                else
                    Arm(beltEnd, extra, itemId);
                supplied += ArmTransport.Rate(s, parts.Last());
            }
        }

        internal Draft SelfLoopLine(Planner recipes, ChainSheets set, Formula formula, int product, double targetRate, Func<int, int> family,
            out double totalOutput, out int totalUnits, out int chosenMachine, out double unitMw, bool compact, int gap)
        {
            one = set;
            if (formula == null || !formula.Out.Contains(product))
                throw new InvalidOperationException("找不到匹配的循环配方");
            if (recipes.Known != null && !recipes.Known(formula.Id))
                throw new InvalidOperationException("该循环配方尚未解锁");
            if (!s.Unlocked(Splitter))
                throw new InvalidOperationException("自循环产线需要解锁四向分流器");

            int kind = family(formula.Type);
            if (kind < 0 || kind >= Stock.Pools.Length)
                throw new InvalidOperationException("不支持的循环设备类型");

            int loopId = 0, loopCount = 0;
            for (int i = 0; i < formula.In.Length; i++)
                if (formula.Out.Contains(formula.In[i])) { loopId = formula.In[i]; loopCount++; }
            if (loopCount != 1)
                throw new InvalidOperationException("仅支持单回流物料的循环配方");

            int loopInIdx = Array.IndexOf(formula.In, loopId);
            int coProduct = formula.Out.FirstOrDefault(x => x != loopId);
            var extIndices = Enumerable.Range(0, formula.In.Length).Where(i => formula.In[i] != loopId).ToArray();
            if (extIndices.Length > 2)
                throw new InvalidOperationException("该循环配方外接原料过多");

            var trial = s.Fresh();
            int grade = trial.Take(Stock.Belts);
            if (s.BeltTier == 0)
                s.BeltTier = Array.IndexOf(Stock.Belts, grade) + 1;
            bandwidth = grade == GameIds.BeltI ? 360 : grade == GameIds.BeltII ? 720 : 1800;

            int manual;
            int machineId = s.MachineIds.TryGetValue(product, out manual) && s.Tier == 0 && Stock.Pools[kind].Contains(manual)
                ? trial.Take(new[] { manual })
                : trial.Take(Stock.Pools[kind], 1, true);
            var machineInfo = recipes.Machines[formula.Type].FirstOrDefault(m => m.Id == machineId);
            if (machineInfo == null || machineInfo.Speed <= 0)
                throw new InvalidOperationException("无法读取 " + s.Name(machineId) + " 的速度");
            chosenMachine = machineId;

            double gain = s.Gain(formula);
            double speed = s.Speed(formula);
            double draw = s.Draw(formula);
            unitMw = machineInfo.MW * draw;

            // A boosted refinery needs to reload the recycled ingredient between
            // batches. Size the line for sustained throughput, not a perfect duty cycle.
            double duty = ChainSheets.LoopDuty(machineId, speed);
            double unitCycles = machineInfo.Speed * 3600.0 * speed * duty / formula.Ticks;
            double inLoopRate = unitCycles * formula.Qty[loopInIdx];
            double grossLoopRate = unitCycles * formula.Amount(loopId) * gain;
            double netLoopRate = grossLoopRate - inLoopRate;
            if (netLoopRate <= 1e-6)
                throw new InvalidOperationException("该循环配方无净产出");
            double coRate = coProduct > 0 ? unitCycles * formula.Amount(coProduct) * gain : 0;
            double targetUnitRate = product == loopId ? netLoopRate : coRate;
            if (targetUnitRate <= 1e-6)
                throw new InvalidOperationException("该循环配方不产出目标产物");

            double maxExtRate = extIndices.Length == 0 ? 0 : extIndices.Max(i => unitCycles * formula.Qty[i]);
            double peakBeltPerMachine = Math.Max(Math.Max(grossLoopRate, inLoopRate), Math.Max(coRate, maxExtRate));
            int maxByBelt = Math.Max(1, (int)Math.Floor(bandwidth / Math.Max(1e-6, peakBeltPerMachine) + 1e-7));

            int pitch = Pitch(kind);
            int maxWidth = new[] { 68, 48, 36, 84, 56, 40 }[s.Variant % 6];
            if (s.RowSpan >= 12)
                maxWidth = Math.Min(maxWidth, s.RowSpan);
            if (s.SiteWidth > 0)
                maxWidth = Math.Min(maxWidth, Math.Max(pitch, s.SiteWidth - 16 - (s.Spray > 0 ? 8 : 0)));
            int maxPerRow = Math.Max(1, Math.Min(maxByBelt, Math.Max(1, maxWidth / pitch)));

            totalUnits = Math.Max(1, (int)Math.Ceiling(targetRate / targetUnitRate - 1e-7));
            int pageLimit = s.Limit > 0 ? Math.Min(s.Limit, LayoutLimits.PageParts) : LayoutLimits.PageParts;
            if (totalUnits > pageLimit)
                throw new MachineBudgetExceeded(pageLimit);
            int numRows = Math.Max(1, (int)Math.Ceiling(totalUnits / (double)maxPerRow));
            totalOutput = totalUnits * targetUnitRate;

            bool useSpray = s.Spray == 2 || (s.Spray == 1 && formula.Productive);
            if (useSpray && (!s.Unlocked(GameIds.SprayCoater) || !s.Unlocked(GameIds.Proliferator(s.Grade))))
                throw new InvalidOperationException("喷涂机或增产剂尚未解锁");

            int first = PadY(kind);
            int bottomPad = kind == 3 ? 2 : first;
            int topExtent = first + extIndices.Length;
            int bottomExtent = bottomPad + 2;
            // Reserve the full reagent and net-output lanes. Only move
            // complete rows and shorten the extensions outside the sorters.
            int margin = gap==0?3:gap;
            int rowPitch = topExtent + bottomExtent + margin;

            int xSplit = useSpray ? -9 : -4;
            int drugCol = -6;
            int xWestIn = xSplit - margin;
            int widestRow = (int)Math.Ceiling(totalUnits / (double)numRows);
            int xMaxGlobal = (widestRow - 1) * pitch + 2;
            int xEastOut = xMaxGlobal + margin;

            var sprayerYs = new List<int>();
            var extTotals = new Dictionary<int, double>();
            var jobs = new List<Request>();
            double totalDoses = 0;

            int placed = 0;
            for (int r = 0; r < numRows; r++)
            {
                int rowUnits = (totalUnits - placed + (numRows - r) - 1) / (numRows - r);
                placed += rowUnits;
                int rowY = -r * rowPitch;
                int xEnd = (rowUnits - 1) * pitch + 2;

                var band = new Band
                {
                    N = new Need { Id = product, Kind = kind, Recipe = formula },
                    Y = rowY,
                    Pitch = pitch,
                    Top = topExtent,
                    Bottom = bottomExtent,
                    Width = (rowUnits - 1) * pitch
                };

                var req = new Request(product, formula.Id, kind, formula.In, formula.Qty, machineId);
                for (int i = 0; i < rowUnits; i++)
                {
                    var m = Machine(req, i * pitch, rowY);
                    if (kind == 5)
                        m.yaw = m.yaw2 = 90;
                    band.Units.Add(m);
                    jobs.Add(req);
                }

                // North belts: loopId input (yLoopIn), then external inputs above it
                int yLoopIn = rowY + first;
                int yLoopOut = rowY - bottomPad;
                int yCoOut = rowY - bottomPad - 1;
                int yNetOut = rowY - bottomPad - 2;

                // Priority Splitter at (xSplit, yLoopOut): East(1) in, North(0) priority return, South(2) net overflow
                var splitter = JunctionAt(Splitter, xSplit, yLoopOut);
                splitter.parameters[0] = 1;
                one.Splitters--;
                one.FeedSplitters++;
                one.Branched.Add(loopId);

                // Loop OUTPUT belt flowing WEST along yLoopOut from xEnd to xSplit+1 into East port(1)
                var loopOutCells = new Dictionary<int, BlueprintBuilding>();
                BlueprintBuilding outBelt = null;
                for (int x = xEnd; x >= xSplit + 1; x--)
                {
                    outBelt = FeedCell(outBelt, x, yLoopOut);
                    loopOutCells[x] = outBelt;
                }
                Port(splitter, 1, outBelt);

                // Priority RETURN belt: North port(0) -> up to yLoopIn -> EAST to xEnd
                var loopInCells = new Dictionary<int, BlueprintBuilding>();
                BlueprintBuilding ret = Port(splitter, 0);
                for (int y = yLoopOut + 2; y <= yLoopIn; y++)
                    ret = FeedCell(ret, xSplit, y);
                for (int x = xSplit + 1; x <= xEnd; x++)
                {
                    ret = FeedCell(ret, x, yLoopIn);
                    loopInCells[x] = ret;
                    if (useSpray && x == drugCol + 1)
                    {
                        var sp = Piece(s.Take(new[] { GameIds.SprayCoater }), x, yLoopIn, 90);
                        sp.inputFromSlot = sp.outputFromSlot = 15;
                        sp.inputToSlot = sp.outputToSlot = 14;
                        coatCount++;
                        sprayerYs.Add(yLoopIn);
                    }
                }
                if (useSpray)
                    totalDoses += rowUnits * inLoopRate;

                // External INPUT belts flowing EAST along yLoopIn + 1 + eIdx
                var extCellsList = new List<Dictionary<int, BlueprintBuilding>>();
                for (int e = 0; e < extIndices.Length; e++)
                {
                    int idx = extIndices[e];
                    int mat = formula.In[idx];
                    double rowRate = rowUnits * unitCycles * formula.Qty[idx];
                    Plan.Add(extTotals, mat, rowRate);
                    int yExt = yLoopIn + 1 + e;
                    var cells = new Dictionary<int, BlueprintBuilding>();
                    BlueprintBuilding ext = null;
                    for (int x = xWestIn; x <= xEnd; x++)
                    {
                        ext = FeedCell(ext, x, yExt);
                        if (x == xWestIn)
                            ext.parameters = new[] { mat, (int)Math.Ceiling(rowRate - 1e-7) };
                        cells[x] = ext;
                        if (useSpray && x == drugCol + 1)
                        {
                            var sp = Piece(s.Take(new[] { GameIds.SprayCoater }), x, yExt, 90);
                            sp.inputFromSlot = sp.outputFromSlot = 15;
                            sp.inputToSlot = sp.outputToSlot = 14;
                            coatCount++;
                            sprayerYs.Add(yExt);
                        }
                    }
                    if (useSpray)
                        totalDoses += rowRate;
                    extCellsList.Add(cells);
                }

                // Overflow NET loopId output: South port(2) -> yNetOut -> EAST to xEastOut
                BlueprintBuilding netBelt = Port(splitter, 2);
                for (int y = yLoopOut - 2; y >= yNetOut; y--)
                    netBelt = FeedCell(netBelt, xSplit, y);
                for (int x = xSplit + 1; x <= xEastOut; x++)
                    netBelt = FeedCell(netBelt, x, yNetOut);

                // Optional Co-Product output belt flowing EAST along yCoOut from x=-2 to xEastOut
                Dictionary<int, BlueprintBuilding> coCells = null;
                BlueprintBuilding coBelt = null;
                if (coProduct > 0)
                {
                    coCells = new Dictionary<int, BlueprintBuilding>();
                    for (int x = -2; x <= xEastOut; x++)
                    {
                        coBelt = FeedCell(coBelt, x, yCoOut);
                        coCells[x] = coBelt;
                    }
                }

                // Attach sorters for every machine in this row
                foreach (var m in band.Units)
                {
                    // Reserve primary ports before extra-arm expansion
                    extraSockets.Add(m.index * 16 + Position(band, m, 0, 0).Slot);
                    for (int e = 0; e < extIndices.Length; e++)
                        extraSockets.Add(m.index * 16 + Position(band, m, 0, 1 + e).Slot);
                    extraSockets.Add(m.index * 16 + Position(band, m, 2, 0).Slot);
                    if (coProduct > 0)
                        extraSockets.Add(m.index * 16 + Position(band, m, 2, 1).Slot);

                    AttachLoopArms(band, m, 0, 0, loopId, inLoopRate, loopInCells, false);
                    for (int e = 0; e < extIndices.Length; e++)
                    {
                        int idx = extIndices[e];
                        AttachLoopArms(band, m, 0, 1 + e, formula.In[idx], unitCycles * formula.Qty[idx], extCellsList[e], false);
                    }
                    AttachLoopArms(band, m, 2, 0, loopId, grossLoopRate, loopOutCells, true);
                    if (coProduct > 0)
                        AttachLoopArms(band, m, 2, 1, coProduct, coRate, coCells, true);
                }

                double rowNetLoop = rowUnits * netLoopRate;
                double rowCoOut = rowUnits * coRate;
                if (product == loopId)
                {
                    products.Add(new ExitLane { Tail = netBelt, Item = loopId, Rate = rowNetLoop });
                    if (coProduct > 0)
                    {
                        one.SideOutlets[coBelt.index] = coProduct;
                        coBelt.parameters = new[] { coProduct, (int)Math.Ceiling(rowCoOut - 1e-7) };
                        Plan.Add(one.Surplus, coProduct, rowCoOut);
                    }
                }
                else
                {
                    products.Add(new ExitLane { Tail = coBelt, Item = coProduct, Rate = rowCoOut });
                    one.SideOutlets[netBelt.index] = loopId;
                    netBelt.parameters = new[] { loopId, (int)Math.Ceiling(rowNetLoop - 1e-7) };
                    Plan.Add(one.Surplus, loopId, rowNetLoop);
                }
            }

            foreach (var sur in one.Surplus)
                one.Constraints.Add(s.Name(sur.Key) + " 净余 " + sur.Value.ToString("0.##") + "/分，" + (s.Dock > 0 && s.DockSide != 1 ? "请从塔取走" : "请接带取走"));

            one.Routing = s.Routing;
            Outlets();

            if (useSpray)
            {
                int drug = GameIds.Proliferator(s.Grade);
                one.Drug = drug;
                one.Coaters = coatCount;
                one.PlainBottles = totalDoses / Math.Max(1, s.Doses);
                int netDoses = s.Doses + (int)(s.Doses * s.Bonus + .1) - 1;
                one.Bottles = s.SelfSpray ? totalDoses / Math.Max(1, netDoses) : one.PlainBottles;
                if (one.Bottles > bandwidth)
                    throw new InvalidOperationException("增产剂超过单带运力");
                int yMin = -(numRows - 1) * rowPitch - bottomExtent - 3;
                int yMax = sprayerYs.Max() + 1;
                BlueprintBuilding dLink = null;
                if (s.SelfSpray)
                {
                    dLink = SelfSprayLoop(drugCol, yMin, drug, true);
                    for (int y = yMin; y <= yMax; y++)
                        dLink = FeedCell(dLink, drugCol, y, 1f);
                }
                else
                {
                    for (int y = yMin; y <= yMax; y++)
                    {
                        dLink = FeedCell(dLink, drugCol, y, Math.Min(1f, (y - yMin) * .5f));
                        if (y == yMin)
                            dLink.parameters = new[] { drug, (int)Math.Ceiling(one.Bottles - 1e-7) };
                    }
                }
            }

            Docks();
            if (compact) CompactGrid();
            if (parts.Count > LayoutLimits.PageParts)
                throw new InvalidOperationException("图纸过大，请调低目标产量");
            GridPower(compactEnds:compact || gap!=0);

            var bp = Finish(jobs, false);
            OrientLine(bp);

            bp.shortDesc = "循环 " + s.Name(product) + " " + totalOutput.ToString("0.#") + "/分";
            string dockInfo = (one.Docks > 0 ? (s.Dock == 1 ? "行星" : "星际") + "物流塔 ×" + one.Docks + "。" : "")
                + one.Inlet + "进外料、" + one.Outlet + "出净产。";
            string sprayInfo = useSpray ? one.DrugInlet + "进药，" + (s.SelfSpray ? "内置自喷环，" : "") + s.Name(one.Drug) + "约 " + Math.Ceiling(one.Bottles) + " 瓶/分。" : "";
            bp.desc = ChainSheets.Latitude(bp.dragBoxSize_y) + "。" + TowerHint(bp) + s.Name(machineId) + " ×" + totalUnits + "（" + numRows + " 组闭环，优先回流 " + s.Name(loopId) + "）。" + dockInfo + sprayInfo + "首次启动投入少量 " + s.Name(loopId) + " 即可自循环。";
            if (bp.desc.Length > 185)
                bp.desc = bp.desc.Substring(0, 184) + "…";

            var record = new StripInfo { Orders = jobs, Form = 7 };
            foreach (var kv in extTotals)
                Plan.Add(record.InputRates, kv.Key, kv.Value);
            if (useSpray)
                Plan.Add(record.InputRates, one.Drug, one.Bottles);
            record.Feeds = record.InputRates.Keys.ToArray();

            var draft = new Draft { Bill = s.Used, Short = s.Miss };
            draft.Pages.Add(bp);
            draft.Strips.Add(record);
            draft.Delivery.Add(false);
            if (s.Limit > 0 && bp.buildings.Length > s.Limit)
                set.Constraints.Add("超出蓝图上限 " + s.Limit + " 件，可降低目标");
            return draft;
        }
    }
}
