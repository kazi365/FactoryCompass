using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass
{
    public sealed partial class ChainSheets
    {
        public bool IsFractionator;
        public static ChainSheets FractionateOne(Stock source, double targetRate)
        {
            var set=BuildFractionateOne(source,targetRate);
            set.Trial=set.Forecast(null,source);
            int forecasts=1;
            return set.FitReturnRows(null,source,null,null,()=>false,ref forecasts);
        }

        internal static ChainSheets BuildFractionateOne(Stock source, double targetRate, bool compact=false, int gap=0)
        {
            var s = source.Fresh();
            var set = new ChainSheets(s.Facilities) { Joined = true, Variant = s.Variant, IsFractionator = true };
            double actualRate;
            int count;
            var whole = new Layout(s).FractionatorLine(set, targetRate, out actualRate, out count, compact, gap);
            set.Append(whole, 0);
            set.Flights.Add("");
            set.Missing = set.Layouts.Short = s.Miss;
            var req = new Request(GameIds.Deuterium, 115, 0, new[] { GameIds.Hydrogen }, new[] { 1 }, GameIds.Fractionator);
            set.Units[GameIds.Deuterium] = Enumerable.Repeat(req, count).ToList();
            set.Capacity[GameIds.Deuterium] = actualRate;
            double unitMw = 0.72 * (s.Spray > 0 ? s.Power : 1.0);
            set.Power = count * unitMw;
            set.EstimateSpecial(GameIds.Deuterium, targetRate);
            if(s.Inlets!=null)set.CheckInlets(s);
            return set;
        }
    }

    internal sealed partial class Layout
    {
        static void SideMerge(BlueprintBuilding branch, BlueprintBuilding main, int slot = 2)
        {
            branch.outputObj = main;
            branch.tempOutputObjIdx = main.index;
            branch.outputToSlot = slot;
        }

        BlueprintBuilding FracStub(BlueprintBuilding frac, float dx, float dy, float yaw, int slot, bool isInput)
        {
            var stub = Piece(s.Take(Stock.Belts), frac.localOffset_x + dx, frac.localOffset_y + dy, yaw);
            stub.inputToSlot = 1;
            if (isInput)
            {
                stub.outputObj = frac;
                stub.tempOutputObjIdx = frac.index;
                stub.outputToSlot = slot;
            }
            else
            {
                stub.inputObj = frac;
                stub.tempInputObjIdx = frac.index;
                stub.inputFromSlot = slot;
            }

            return stub;
        }

        internal Draft FractionatorLine(ChainSheets set, double targetRate, out double totalOutput, out int totalUnits, bool compact, int gap)
        {
            one = set;
            if (!s.Unlocked(GameIds.Fractionator))
                throw new InvalidOperationException("分馏塔尚未解锁");
            if (!s.Unlocked(GameIds.Splitter))
                throw new InvalidOperationException("分馏循环需要解锁四向分流器");
            var trial = s.Fresh();
            int grade = trial.Take(Stock.Belts);
            if (s.BeltTier == 0)
                s.BeltTier = Array.IndexOf(Stock.Belts, grade) + 1;
            bandwidth = grade == GameIds.BeltI ? 360 : grade == GameIds.BeltII ? 720 : 1800;

            bool canPile = s.Routing != 1 && s.Unlocked(GameIds.Piler) && (!s.InGame || s.Left(GameIds.Piler) > 0);
            int pilers = 0;
            if (canPile)
            {
                pilers = (s.Variant % 3 == 2) ? 0 : (s.Variant % 3 == 1) ? 1 : 2;
                if (s.InGame && s.Left(GameIds.Piler) < pilers)
                    pilers = Math.Max(0, s.Left(GameIds.Piler));
            }

            // Station stacking applies to make-up hydrogen only. A fractionator consumes
            // individual items. Recompress the return before admitting fresh cargo.
            int loopStack = pilers == 2 ? 4 : pilers == 1 ? 2 : 1;
            double prob = 0.01 * (s.Spray > 0 ? 1.0 + s.Acc : 1.0);
            double loopFlow = bandwidth * loopStack;

            int maxCols = s.SiteWidth > 0 ? Math.Max(1, (s.SiteWidth - 18) / 4) : 12;
            int maxPerLoop = Math.Max(2, Math.Min(24, maxCols * 2));
            if (s.Variant >= 3)
                maxPerLoop = Math.Max(2, Math.Min(maxPerLoop, 12));
            // Match the stepped ring's occupancy allowance when sizing a row.
            Func<int,double> output=count=>Math.Min(bandwidth,loopFlow*ChainSheets.FractionYield(loopStack,count,prob));
            double maxPerOval = output(maxPerLoop);
            int loops = Math.Max(1, (int)Math.Ceiling(targetRate / Math.Max(1e-6, maxPerOval) - 1e-7));
            int perLoop = 1;
            while (perLoop < maxPerLoop && loops * output(perLoop) + 1e-6 < targetRate)
                perLoop++;
            if (loops > 10)
                throw new InvalidOperationException("分馏循环排数过多，请升级传送带或开启增产/集装");

            double perOvalOut = output(perLoop);
            totalOutput = loops * perOvalOut;
            totalUnits = loops * perLoop;

            int cols = Math.Max(1, (perLoop + 1) / 2);
            int topCount = perLoop - cols;
            // The last tower already has a whole grid cell two positions
            // west of centre. A piler can take that cell as its input.
            int firstPort = gap==1 ? -3 : -4;
            int xSplit = firstPort - pilers * 3;
            int xEast = 4 * (cols - 1) + 3;
            int drugCol = xSplit - 4;
            bool useSpray = s.Spray > 0;
            if (useSpray && (!s.Unlocked(GameIds.SprayCoater) || !s.Unlocked(GameIds.Proliferator(s.Grade))))
                throw new InvalidOperationException("喷涂机或增产剂尚未解锁");

            // The collector may run beside the U-turn. Leave one straight
            // cell beyond the merge and keep all hydrogen stubs unchanged.
            int collector = xEast + (gap==0?2:1);
            int outlet = collector + (gap==0?2:gap);
            int inlet = xSplit - (useSpray || gap==0?5:gap+1);
            int rowPitch = gap==0 ? 14 : 10+gap;
            var sprayerYs = new List<int>();
            for (int l = 0; l < loops; l++)
            {
                int y0 = -l * rowPitch;
                int yBotDeut = y0, yBotFrac = y0 + 3, yTopFrac = y0 + 7, yTopDeut = y0 + 10;

                // Priority splitter on west end: North port 0 prioritizes returning loop over fresh west port 3.
                var splitter = JunctionAt(Splitter, xSplit, yBotFrac);
                splitter.parameters[0] = 1;
                one.Splitters--;
                one.FeedSplitters++;
                one.Branched.Add(GameIds.Hydrogen);

                // Fresh Hydrogen intake entering West port 3
                BlueprintBuilding intake = null;
                for (int x = inlet; x <= xSplit - 1; x++)
                {
                    intake = FeedCell(intake, x, yBotFrac);
                    if (x == inlet)
                        intake.parameters = new[] { GameIds.Hydrogen, (int)Math.Ceiling(perOvalOut - 1e-7) };
                    if (useSpray && x == xSplit - 3)
                    {
                        var sprayer = Piece(s.Take(new[] { GameIds.SprayCoater }), x, yBotFrac, 90);
                        sprayer.inputFromSlot = sprayer.outputFromSlot = 15;
                        sprayer.inputToSlot = sprayer.outputToSlot = 14;
                        coatCount++;
                        sprayerYs.Add(yBotFrac);
                    }
                }

                Port(splitter, 3, intake);
                var loop = Port(splitter, 1);

                for (int x = (int)Math.Round(loop.localOffset_x) + 1; x <= -2; x++)
                    loop = FeedCell(loop, x, yBotFrac);

                // Bottom Deuterium collection belt along yBotDeut
                var botDeut = new Dictionary<int, BlueprintBuilding>();
                BlueprintBuilding deutTip = null;
                for (int x = 0; x <= outlet; x++)
                {
                    deutTip = FeedCell(deutTip, x, yBotDeut);
                    botDeut[x] = deutTip;
                }

                // Bottom row fractionators (yaw = 180: H2 flows East, D2 exits South)
                for (int c = 0; c < cols; c++)
                {
                    int fx = 4 * c;
                    var frac = Piece(s.Take(new[] { GameIds.Fractionator }), fx, yBotFrac, 180);
                    var inStub = FracStub(frac, -1.168f, 0, 90, 1, true);
                    Wire(loop, inStub);
                    var outStub = FracStub(frac, 1.168f, 0, 90, 2, false);
                    var mid = Piece(s.Take(Stock.Belts), fx + 2, yBotFrac, 90);
                    mid.inputToSlot = 1;
                    Wire(outStub, mid);
                    loop = mid;

                    var dStub = FracStub(frac, 0, -1.113f, 180, 0, false);
                    var dMid = Piece(s.Take(Stock.Belts), fx, yBotDeut + 1, 180);
                    dMid.inputToSlot = 1;
                    Wire(dStub, dMid);
                    SideMerge(dMid, botDeut[fx], c == 0 ? 1 : 2);
                }

                // East U-turn from bottom row up to top row
                loop = FeedCell(loop, xEast, yBotFrac);
                for (int y = yBotFrac + 1; y <= yTopFrac; y++)
                    loop = FeedCell(loop, xEast, y);

                // Top Deuterium collection belt (only if topCount > 0)
                var topDeut = new Dictionary<int, BlueprintBuilding>();
                if (topCount > 0)
                {
                    int startTopX = 4 * (cols - topCount);
                    BlueprintBuilding tTip = null;
                    for (int x = startTopX; x <= collector; x++)
                    {
                        tTip = FeedCell(tTip, x, yTopDeut);
                        topDeut[x] = tTip;
                    }

                    for (int y = yTopDeut - 1; y >= yBotDeut + 1; y--)
                        tTip = FeedCell(tTip, collector, y);
                    SideMerge(tTip, botDeut[collector]);
                }

                // Top row fractionators (yaw = 0: H2 flows West, D2 exits North)
                for (int c = cols - 1; c >= cols - topCount; c--)
                {
                    int fx = 4 * c;
                    for (int x = (int)Math.Round(loop.localOffset_x) - 1; x >= fx + 2; x--)
                        loop = FeedCell(loop, x, yTopFrac);
                    var frac = Piece(s.Take(new[] { GameIds.Fractionator }), fx, yTopFrac, 0);
                    var inStub = FracStub(frac, 1.168f, 0, 270, 1, true);
                    Wire(loop, inStub);
                    var outStub = FracStub(frac, -1.168f, 0, 270, 2, false);
                    var mid = Piece(s.Take(Stock.Belts), fx - 2, yTopFrac, 270);
                    mid.inputToSlot = 1;
                    Wire(outStub, mid);
                    loop = mid;

                    var dStub = FracStub(frac, 0, 1.113f, 0, 0, false);
                    var dMid = Piece(s.Take(Stock.Belts), fx, yTopDeut - 1, 0);
                    dMid.inputToSlot = 1;
                    Wire(dStub, dMid);
                    SideMerge(dMid, topDeut[fx], c == cols - topCount ? 1 : 2);
                }

                // Stack the return *before* the priority merge. Each free cargo
                // position can now receive a fresh stack without starving the loop.
                for (int p = 0; p < pilers; p++)
                {
                    int px = firstPort - p * 3;
                    var piler = JunctionAt(Piler, px, yTopFrac);
                    piler.yaw = piler.yaw2 = 270;
                    one.Pilers--;
                    one.FeedPilers++;
                    one.Packed.Add(GameIds.Hydrogen);
                    for (int x = (int)Math.Round(loop.localOffset_x) - 1; x >= px + 1; x--)
                        loop = FeedCell(loop, x, yTopFrac);
                    Port(piler, 1, loop);
                    loop = Port(piler, 3);
                }
                for (int x = (int)Math.Round(loop.localOffset_x) - 1; x >= xSplit; x--)
                    loop = FeedCell(loop, x, yTopFrac);
                for (int y = yTopFrac - 1; y >= yBotFrac + 1; y--)
                    loop = FeedCell(loop, xSplit, y);
                Port(splitter, 0, loop);

                products.Add(new ExitLane { Tail = botDeut[outlet], Item = GameIds.Deuterium, Rate = perOvalOut });
            }

            one.Routing = s.Routing;
            Outlets();

            if (useSpray)
            {
                int drug = GameIds.Proliferator(s.Grade);
                one.Drug = drug;
                one.Coaters = coatCount;
                one.PlainBottles = totalOutput / Math.Max(1, s.Doses);
                int netDoses = s.Doses + (int)(s.Doses * s.Bonus + .1) - 1;
                one.Bottles = s.SelfSpray ? totalOutput / Math.Max(1, netDoses) : one.PlainBottles;
                int yMin = sprayerYs.Min() - 4;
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
            GridPower(compactEnds:compact || gap!=0);
            var jobs = new List<Request> { new Request(GameIds.Deuterium, 115, 0, new[] { GameIds.Hydrogen }, new[] { 1 }, GameIds.Fractionator) };
            var bp = Finish(jobs, false);
            OrientLine(bp);

            bp.shortDesc = "分馏重氢 " + totalOutput.ToString("0.#") + "/分";
            string dockInfo = (one.Docks > 0 ? (s.Dock == 1 ? "行星" : "星际") + "物流塔 ×" + one.Docks + "。" : "")
                + one.Inlet + "进氢、" + one.Outlet + "出重氢。";
            string sprayInfo = useSpray ? one.DrugInlet + "进药，" + (s.SelfSpray ? "内置自喷环，" : "") + s.Name(one.Drug) + "约 " + Math.Ceiling(one.Bottles) + " 瓶/分。" : "";
            bp.desc = ChainSheets.Latitude(bp.dragBoxSize_y) + "。" + TowerHint(bp) + "分馏塔 ×" + totalUnits + "（" + loops + " 组循环，" + loopStack + " 叠）。" + dockInfo + sprayInfo + "优先回流防卡死，接电通氢即可运行。";
            if (bp.desc.Length > 185)
                bp.desc = bp.desc.Substring(0, 184) + "…";

            var record = new StripInfo { Orders = jobs, Form = 7 };
            Plan.Add(record.InputRates, GameIds.Hydrogen, totalOutput);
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
