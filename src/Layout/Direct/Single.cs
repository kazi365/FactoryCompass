using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace FactoryCompass
{
    internal class TooLarge : InvalidOperationException
    {
        // How many times over the limit. Other shapes of the same line and
        // closer rows save a third at best, so nothing helps from Hopeless on.
        internal readonly double Over;
        internal const double Hopeless = 2;
        // Another shape changes the bill far less than the outline.
        // Ends, ports and gaps weigh most in a small line and can all but go.
        internal static double Height(int cells, int limit) { return cells < 60 ? 1 : cells / (double)limit; }
        internal static double Bill(int parts) { return 1 + 4 * (parts / (double)LayoutLimits.PageParts - 1); }
        internal TooLarge(string message, double over = 1) : base(message) { Over = over; }
    }
    internal sealed class SiteTooSmall : TooLarge
    {
        internal SiteTooSmall(string message, double over = 1) : base(message, over) {}
    }

    public sealed partial class ChainSheets
    {
        internal static string SiteProblem(BlueprintData page, Stock stock)
        {
            return SizeProblem(page.dragBoxSize_x, page.dragBoxSize_y, stock) ??
                (HasPlace(page, stock) ? null : "这张图放不进南北纬 " + SheetZone(stock).Name + "。");
        }
        internal static string SizeProblem(int across, int high, Stock stock)
        {
            bool wide = stock.SiteWidth > 0 && across > stock.SiteWidth;
            bool tall = stock.SiteHeight > 0 && high > stock.SiteHeight;
            if (!wide && !tall)
                return null;
            // Nobody can widen a band of latitude, so do not suggest it.
            if (!wide && stock.Zone != null && stock.SiteHeight == stock.Zone.Rows)
                return "南北纬 " + stock.Zone.Name + " 最高放 " + stock.SiteHeight + " 格，这张图要 " + high + " 格。";
            string width = wide ? "宽 " + across + " 格（限 " + stock.SiteWidth + " 格）" : "";
            string height = tall ? "高 " + high + " 格（限 " + stock.SiteHeight + " 格）" : "";
            return "超出场地范围，蓝图" + width + (wide && tall ? "、" : "") + height + "，请放宽场地或外接中间品。";
        }

        public bool Single
        {
            get
            {
                return !Grouped && Layouts.Strips.Count == 1 && Layouts.Strips[0].Form == 7;
            }
        }

        // On the standard grid the first two latitude transitions occur
        // at offsets 81 and 131. Keep two cells of clearance at either edge.
        public static string Latitude(int height)
        {
            double half = height * .5 + 2;
            if (half > 80)
                return "跨纬线风险高，建议拆分";
            int latitude = (int)Math.Floor((80 - half) * .36);
            return height <= 44 ? "中低纬可试放，中心约 38°" : "赤道带 · 中心 ±" + latitude + "°";
        }

        internal bool Planar, Staggered, Perimeter;
        internal int FloorArm;
        public int Paired, Linked, Docks;
        public int Drug, Coaters;
        public double Bottles, PlainBottles;
        public bool Turned, Reversed, TowerIn, TowerOut;
        internal string Inlet { get { return HasMixedPorts ? "逐项" : TowerIn ? "物流塔" : Planar || Perimeter ? "原料带头" : Turned ? (Reversed ? "下方" : "上方") : Reversed ? "右侧" : "左侧"; } }
        internal string Outlet { get { return TowerOut ? "物流塔" : Planar || Perimeter ? "成品带尾" : Turned ? (Reversed ? "上方" : "下方") : Reversed ? "左侧" : "右侧"; } }
        internal string DrugInlet { get { return HasMixedPorts ? "按标记" : TowerIn ? "物流塔" : Turned ? (Reversed ? "右侧" : "左侧") : Reversed ? "上方" : "下方"; } }
        internal string ConnectionHint {
            get {
                return Inlet+"进料，"+Outlet+"出货。"+(Drug>0?DrugInlet+"送增产剂。":"")+
                    (Docks>0?"设好对面的塔、放好运输工具，再接上电网。":"接上电网就能用。");
            }
        }
        internal int SpecialProduct;
        internal double SpecialTarget;
        internal bool SpecialLine { get { return IsFractionator || LoopRecipe > 0; } }
        public readonly Dictionary<int, double> Reuse = new Dictionary<int, double>();
        public readonly Dictionary<int, double> Surplus = new Dictionary<int, double>();
        public readonly Dictionary<int, int> SideOutlets = new Dictionary<int, int>();
        public readonly Dictionary<int, int> Discharge = new Dictionary<int, int>();
        public static ChainSheets One(SupplyChain plan, Stock source)
        {
            return One(plan, source, null);
        }

        internal static ChainSheets One(SupplyChain plan, Stock source, Layout.PowerMemo memo)
        {
            try { return One(plan, source, false, false, memo); }
            catch (SiteTooSmall ex)
            {
                if (ex.Over >= TooLarge.Hopeless) throw;
                // The uncompressed envelope can exceed a width/height
                // constraint even when all rigid machine footprints fit.
                // A failed rearrangement must not replace the original,
                // actionable site error with a secondary routing failure.
                try { return One(plan, source, true); }
                catch (InvalidDataException) {}
                catch (InvalidOperationException) {}
                throw;
            }
        }

        internal static ChainSheets One(SupplyChain plan, Stock source, bool compact, bool dense=false, Layout.PowerMemo memo=null)
        {
            bool stackToTower=!source.WestBank&&source.Dock>0&&source.DockSide!=1&&source.Outlet==0&&
                source.Unlocked(GameIds.Piler)&&source.Unlocked(GameIds.Splitter);
            if (source.Outlet != 3&&!stackToTower)
                return AssembleOne(plan, source.Fresh(), false, compact, null, dense, memo);
            // An optional merge must never prevent construction because it costs
            // extra belts, poles, or exceeds the player's blueprint allowance.
            try
            {
                var attempt=source.Fresh();
                if(stackToTower)attempt.Outlet=3;
                var merged = AssembleOne(plan, attempt, false, compact, null, dense, memo);
                if (merged.Pilers == 0 || merged.Missing == 0 && (source.Limit <= 0 || merged.Parts <= source.Limit))
                    return merged;
            }
            catch (InvalidOperationException)
            {
            }
            catch (InvalidDataException)
            {
            }

            var plain = source.Fresh();
            plain.Outlet = 0;
            return AssembleOne(plan, plain, false, compact, null, dense, memo);
        }

        internal static ChainSheets AssembleOne(SupplyChain plan, Stock inventory, bool compactBlue=false, bool compact=false,
            FloorPlan floor=null, bool dense=false, Layout.PowerMemo memo=null, int refinement=0,
            int maxArea=int.MaxValue,int maxParts=int.MaxValue,RowFit fit=RowFit.Original,Layout.JointInput joint=null,
            Layout.FoldSketch sketch=null)
        {
            var set = new ChainSheets(inventory.Facilities)
            {
                IntegratedMall = inventory.IntegratedMall,
                Joined = true,
                Variant = inventory.Variant
            };
            var layout = new Layout(inventory) { Coverage = memo, Refinement = refinement, Fit=fit,
                MaxArea=maxArea,MaxParts=maxParts,Joint=joint,Sketch=sketch };
            var whole = floor != null ? layout.FloorLine(floor,set) : compactBlue ? layout.BlueLine(plan, set) : layout.FactoryLine(plan, set, compact, dense);
            set.Append(whole, 0);
            set.Complete(plan, inventory);
            return set;
        }
        // What every finished line is measured and checked for.
        void Complete(SupplyChain plan, Stock inventory)
        {
            var set = this;
            set.ReadUnits(plan);
            if (set.Flights.Count == 0) set.Flights.Add("");
            set.Missing = set.Layouts.Short = inventory.Miss;
            set.Audit(plan, inventory);
            if(set.IntegratedMall){
                set.ConfigureStores(plan,inventory);
                set.Missing=set.Layouts.Short=!inventory.InGame?0:set.Layouts.Bill.Sum(p=>Math.Max(0,p.Value-inventory.Bag(p.Key)));
            }
            set.Estimate(plan);
            if(inventory.Inlets!=null)set.CheckInlets(inventory);
            foreach (var stage in plan.Steps)
            {
                if (PlantBalance.At(set.Capacity, stage.Id) + 1e-6 < stage.Rate)
                    throw new InvalidOperationException("工序产能不足，请换更快的设备");
            }
        }
    }

    internal sealed partial class Layout
    {
        sealed class Band
        {
            public Need N;
            public int Y, Pitch, Top, Bottom, Width, Offset;
            // Stable row identity while ImproveOrder swaps positions.
            public int OrderIndex;
            public int Layers = 1;
            // The load of a machine here if the whole step were spread evenly,
            // against its load in this row. Never below one.
            public double Even = 1;
            public List<Request> Jobs = new List<Request>();
            public List<BlueprintBuilding> Units = new List<BlueprintBuilding>();
            public List<Route> Positions = new List<Route>();
            // The lower half of a folded row knows the upper one, and the other way round.
            public FoldPlan Fold;
            public Band Lower, Upper;
        }

        sealed class Route
        {
            public Band Row;
            public double Rate, PeakInput;
            public int Id, Dy, Dir, Port;
            public bool Out, Spray, Extra, Shared;
            public int Y
            {
                get
                {
                    return Row.Y + Dy;
                }
            }

            public int Begin, End;
            public Route Next, Twin;
            // Which of the belts between two folded halves, or none.
            public int Lane = -1;
            public int Join, Deck;
            public bool Cross, EntryCross, ExitCross;
        }

        // A single item follows one continuous directed path past producers and
        // then consumers. Parallel paths have disjoint sets of machines.
        sealed class Circuit
        {
            public int Id;
            public double Rate, Peak;
            public bool External, Finish, Byproduct, Trunk, Stacked;
            public int X, Side, PackedInputs;
            public List<Route> Sources = new List<Route>(), Sinks = new List<Route>();
            public List<Route> Segments;
        }

        readonly List<Band> rows = new List<Band>();
        readonly List<Circuit> paths = new List<Circuit>();
        readonly Dictionary<int, List<Route>> uses = new Dictionary<int, List<Route>>();
        double bandwidth;
        // Traditional one-sided serial runs keep 2% free when another
        // consumer joins. Opposing taps on a middle rail reserve 5%.
        const double SerialFill=.98;
        bool SeparateFolds {get{return !SharedCoating && s.WestBank && (s.Shelves==6 || s.Shelves==7);}}
        int rightEdge, margin, drugLeft, drugRight, coatCount;
        bool ReplayCoating {get{return Refinement==6 && s.Shelves==0;}}
        int SprayReach {get{return !ink?2:SharedCoating && !ReplayCoating && !s.SelfSpray?6:7;}}
        double doseCount;
        bool ink;
        ChainSheets one;
        bool denseSmelting, routeFreeEnds;
        int Pitch(int kind)
        {
            if (denseSmelting && kind == 1) return 3;
            return Pitches[kind];
        }
        static readonly int[] Pitches = { 4, 4, 6, 8, 10, 8 };

        static int PadY(int kind)
        {
            return kind == 2 || kind == 3 || kind == 4 ? 3 : 2;
        }

        static double UnitCapacity(SupplyChain plan, Need stage, Request machine)
        {
            return Math.Min(RatedCapacity(plan,stage,machine),stage.SorterLimit);
        }
        static double RatedCapacity(SupplyChain plan, Need stage, Request machine)
        {
            return plan.Data.Machines[stage.Recipe.Type].First(m => m.Id == machine.FixedMachine).Speed * 3600 * stage.Speed * stage.Gain * stage.Recipe.Amount(stage.Id) / stage.Recipe.Ticks;
        }

        List<Circuit> LinesFor(int id)
        {
            return LinesFor(id, bandwidth);
        }

        List<Circuit> LinesFor(int id, double cap, bool independent=false)
        {
            var lines = new List<Circuit>();
            List<Route> input;
            if (!uses.TryGetValue(id, out input))
                return lines;
            // Fill coated consumers together before using spare capacity for
            // plain taps. Independent belts still obey the startup headroom.
            var consumers=SharedCoating && s.Shelves>0 ? input.OrderByDescending(t=>t.Spray).ThenByDescending(t=>t.Rate)
                                        : input.OrderByDescending(t=>t.Rate);
            foreach (var consumer in consumers)
            {
                // Leave surge headroom when adding a second consumer. A
                // dedicated full belt may still serve one high-rate band.
                double shared=s.Shelves>0 ? Math.Min(cap,bandwidth*SerialFill) : cap;
                // Empty buffers let every rounded row run at its installed
                // speed. Do not put another row behind taps that can drain
                // the feed. Keep recipe rates separate from this lane budget.
                var line = SeparateFolds && independent ? null : lines.FirstOrDefault(v =>
                    v.Rate + consumer.Rate <= shared + 1e-7 &&
                    (!s.ShopClosed || !independent || v.Sinks.Sum(t=>t.PeakInput)+consumer.PeakInput<=cap+1e-7));
                if (line == null)
                {
                    line = new Circuit
                    {
                        Id = id
                    };
                    lines.Add(line);
                }

                line.Sinks.Add(consumer);
                line.Rate += consumer.Rate;
            }

            return lines;
        }

        void AddBand(Need stage, List<Request> jobs, Circuit path, double load, int layers, double installed)
        {
            var recipe = stage.Recipe;
            int first = PadY(stage.Kind);
            int pitch = Pitch(stage.Kind);
            var band = new Band
            {
                N = stage,
                Pitch = pitch,
                Layers = layers,
                Width = (jobs.Count - 1) / layers * pitch,
                Jobs = jobs,
                Top = first,
                Bottom = first
            };
            rows.Add(band);
            int[] inputOrder = Enumerable.Range(0, recipe.In.Length).OrderByDescending(i => recipe.Qty[i]).ToArray();
            bool sixInputs = inputOrder.Length == 6;
            int bottom = stage.Kind == 3 ? 2 : first;
            // If a near-lane row pulled every last input past the first
            // assembler, the original-lane replay can throttle that tap.
            // Never use the prior lanes if doing so would need another unit.
            bool nearest = stage.NearestInputs && (!s.KeepLanes || load>stage.OriginalSorterLimit*jobs.Count+1e-7);
            int outlet = nearest ? 2 : 0;
            var output = new Route
            {
                Id = stage.Id,
                Out = true,
                Port = outlet,
                Dy = sixInputs ? 0 : -bottom-outlet,
                Row = band,
                Rate = load
            };
            band.Bottom = Math.Max(band.Bottom,-output.Dy);
            band.Positions.Add(output);
            path.Sources.Add(output);
            int side = recipe.Out.FirstOrDefault(x => x != stage.Id);
            if (side > 0)
            {
                if (inputOrder.Length > 3)
                    throw new InvalidOperationException(s.Name(stage.Id) + " 有副产物，请外接此项");
                // Keep the established chemical byproduct route on the north
                // face. Attach reserves that port before placing extra arms.
                bool north = stage.Kind == 3;
                if (north && inputOrder.Length >= 3)
                    throw new InvalidOperationException(s.Name(stage.Id) + " 没有空余的副产物端口");
                var sideRoute = new Route
                {
                    Id = side,
                    Out = true,
                    Extra = true,
                    Port = north ? inputOrder.Length : 1,
                    Dy = north ? first + inputOrder.Length : -bottom - 1,
                    Row = band,
                    Rate = load * recipe.Amount(side) / recipe.Amount(stage.Id)
                };
                band.Top = Math.Max(band.Top, sideRoute.Dy);
                band.Bottom = Math.Max(band.Bottom, -sideRoute.Dy);
                band.Positions.Add(sideRoute);
                var byproductLine = new Circuit
                {
                    Id = side,
                    Byproduct = true,
                    Finish = true,
                    Rate = sideRoute.Rate
                };
                byproductLine.Sources.Add(sideRoute);
                paths.Add(byproductLine);
            }

            for (int j = 0; j < inputOrder.Length; j++)
            {
                int index = inputOrder[j], id = recipe.In[index];
                int lane = ArmTransport.InputLane(j,inputOrder.Length,nearest);
                var inputRoute = new Route
                {
                    Id = id,
                    Dy = lane < 3 ? first + lane : -(first + lane - 3),
                    Row = band,
                    Port = lane % 3,
                    Rate = load * recipe.Qty[index] / (stage.Gain * recipe.Amount(stage.Id)),
                    PeakInput = installed * recipe.Qty[index] / (stage.Gain * recipe.Amount(stage.Id)),
                    Spray = s.Applies(recipe)
                };
                if (inputRoute.Spray)
                {
                    doseCount += inputRoute.Rate;
                    coatCount++;
                }

                band.Top = Math.Max(band.Top, inputRoute.Dy);
                band.Bottom = Math.Max(band.Bottom, -inputRoute.Dy);
                band.Positions.Add(inputRoute);
                if (!uses.ContainsKey(id))
                    uses[id] = new List<Route>();
                uses[id].Add(inputRoute);
            }
        }

        void Expand(SupplyChain plan, bool compact)
        {
            foreach (var stage in plan.Steps)
            {
                var lines = LinesFor(stage.Id);
                if (stage.Borrow > 1e-7)
                    throw new InvalidOperationException("一体图请在原料栏直接选择外接的中间品");
                bool sixInputs = stage.Recipe.In.Length == 6;
                var heights = new Dictionary<int, int>();
                if (stage.Kind == 2)
                    foreach (var lab in plan.Data.Machines[stage.Recipe.Type])
                        heights[lab.Id] = ArmTransport.LabHeight(s, stage, lab);
                int nextLab = 0;
                if (sixInputs && !stage.IsFinal)
                    throw new InvalidOperationException("请先外接 " + s.Name(stage.Id));
                if (stage.IsFinal)
                {
                    double left = stage.Final;
                    double[] exits;
                    if (s.ExitLanes != null && s.ExitLanes.TryGetValue(stage.Id, out exits))
                    {
                        foreach (double rate in exits) lines.Add(new Circuit { Id = stage.Id, Finish = true, Rate = rate });
                        left = 0;
                    }
                    double exitRate = bandwidth;
                    // Keep full-width, single-level and direct-link shapes in
                    // the search. The packing shape divides evenly before
                    // rounding machines so every branch can retain headroom.
                    if (DividePackedExits && !sixInputs && left > bandwidth && left <= 4 * bandwidth &&
                        (left <= 1.8 * bandwidth || left > 2 * bandwidth))
                        // Four full belts cannot fit a four-stack trunk with
                        // reserve. Use a fifth, independent overflow path.
                        exitRate = left / (left <= 1.8 * bandwidth ? 2 : left <= 3.6 * bandwidth ? 4 : 5);
                    if(s.IntegratedMall){
                        int arm=s.Fresh().Take(Stock.Arms);
                        exitRate=Math.Min(bandwidth,ArmTransport.Rate(s,arm,1));
                    }
                    while (left > 1e-7)
                    {
                        double amount = Math.Min(left, exitRate);
                        if (sixInputs)
                        {
                            // The lateral outlet serves one column per circuit.
                            var job = stage.Machines[Math.Min(nextLab, stage.Machines.Count - 1)];
                            int levels = stage.Kind == 2 ? heights[job.FixedMachine] : 1;
                            double perLab = UnitCapacity(plan, stage, job);
                            amount = Math.Min(amount, bandwidth * stage.Gain * stage.Recipe.Amount(stage.Id) / stage.Recipe.Qty.Max());
                            int count = 1;
                            while (count < levels && count * perLab + 1e-6 < amount &&
                                stage.Machines[Math.Min(nextLab + count, stage.Machines.Count - 1)].FixedMachine == job.FixedMachine)
                                count++;
                            amount = Math.Min(amount, count * perLab);
                            nextLab += count;
                        }

                        lines.Add(new Circuit { Id = stage.Id, Finish = true, Rate = amount });
                        left -= amount;
                    }
                }

                if (lines.Count == 0)
                    throw new InvalidOperationException(s.Name(stage.Id) + " 缺少下游工序");
                int cursor = 0;
                int storedMachines = 0;
                int maxWidth = new[]
                {
                    68,
                    48,
                    36,
                    84,
                    56,
                    40
                }[s.Variant % 6];
                if (s.Shelves > 0) maxWidth = targetSpan;
                // With one stage there is no second shelf to fill a
                // short tail. Preserve a full, aligned, single-belt
                // approach as an alternative to the balanced folds.
                if (s.WestBank && s.Shelves==2 && plan.Steps.Count()==1)
                    maxWidth = Math.Max(maxWidth,84);
                // Shape a tower-fed bank around its short return belts.
                // Offer even folds as well as a single straight run.
                if(SeparateFolds && stage.Machines.Count>=4 && stage.Kind!=2)
                    maxWidth=Math.Min(maxWidth,Pitch(stage.Kind)*((stage.Machines.Count+1)/2));
                if (s.RowSpan >= 12)
                    maxWidth = Math.Min(maxWidth, s.RowSpan);
                int pitch = Pitch(stage.Kind);
                int columns = sixInputs ? 1 : Math.Max(1, maxWidth / pitch);
                var fold = FoldFor(plan, stage);
                if (s.SiteWidth > 0)
                {
                    // The old side-lane allowance can split a row before its
                    // unused columns are even known. On the compact pass use
                    // the smallest possible pitch as a lower bound. The
                    // routed, powered and rotated result must still fit.
                    int allowance = compact ? pitch + 1 : pitch + 7;
                    int step = compact && stage.Kind != 0 ? Math.Max(3,pitch - 1) : pitch;
                    int room = s.SiteWidth - allowance - (s.Spray > 0 ? 12 : 0);
                    columns = Math.Min(columns, 1 + Math.Max(0, room) / step);
                }
                // Balance folds: eleven machines over a six-column span
                // give 6 + 5, not a long row and an isolated tail.
                if (s.Shelves > 0 && stage.Kind != 2 && stage.Machines.Count > columns)
                {
                    int folds = (stage.Machines.Count + columns - 1) / columns;
                    columns = (stage.Machines.Count + folds - 1) / folds;
                }
                // A folded row is half as long as its machines side by side.
                // Where not even that makes a row worth folding, the width stays.
                if (fold != null && 2 * columns >= FoldLeast) columns *= 2;
                double ratio = Math.Max(1, stage.Recipe.Qty.Max() / (stage.Gain * stage.Recipe.Amount(stage.Id)));
                // A lane whose machines only just meet its rate never makes up
                // for a pause, however many stand idle on the lane beside it.
                // So the spare ones are shared out by rate.
                var last = new int[lines.Count];
                List<double> peaks=null;
                // Secondary consumers would compete with existing branches
                // for their parts. Increase capacity only at direct inputs.
                if(s.ShelfPeaks!=null&&stage.Recipe.In.All(id=>InletPolicy.TowerFeed(s,id)))
                    s.ShelfPeaks.TryGetValue(stage.Id,out peaks);
                if (stage.InstalledMinimum > 0 || peaks!=null)
                {
                    double one = UnitCapacity(plan, stage, stage.Machines[0]), total = lines.Sum(p => p.Rate), so = 0;
                    var need = lines.Select(p => (int)Math.Ceiling(p.Rate / one - 1e-7)).ToArray();
                    // In a section every lane feeds its own customers. One that
                    // just meets its rate starves the last of them while the
                    // first one takes more, whatever the lanes beside it make.
                    // So there each lane gets the whole reserve, and what is
                    // left goes, one by one, to the lane with the least room.
                    if (s.ExitLanes != null)
                    {
                        for (int spare = stage.InstalledMinimum - need.Sum(); spare > 0; spare--)
                            need[Enumerable.Range(0, need.Length).OrderBy(i => need[i] / lines[i].Rate).First()]++;
                        if(peaks!=null){
                            var outlets=lines.Where(p=>p.Finish).ToList();
                            // SendOut rounds up. Equal port labels can trade
                            // places during routing, so protect every match.
                            var rates=outlets.Zip(peaks,(p,q)=>new{Rate=Math.Ceiling(p.Rate-1e-7),Peak=q})
                                .ToLookup(x=>x.Rate,x=>x.Peak);
                            for(int i=0;i<lines.Count;i++)if(lines[i].Finish){
                                // Balance the relative increases between the
                                // design rate (including reserve) and peak draw.
                                // The outlet cannot deliver more than its taps.
                                double peak=rates[Math.Ceiling(lines[i].Rate-1e-7)].DefaultIfEmpty(0).Max();
                                double planned=lines[i].Rate*Math.Max(1,stage.Reserve/stage.Rate);
                                double cold=Math.Min(Math.Min(bandwidth,peak),Math.Sqrt(planned*peak));
                                need[i]=Math.Max(need[i],(int)Math.Ceiling(cold/one-1e-7));
                            }
                        }
                        for (int i = 0, all = 0; i < last.Length; i++)
                            last[i] = all += Math.Max(need[i], (int)Math.Ceiling(lines[i].Rate * stage.Reserve / stage.Rate / one - 1e-7));
                    }
                    else for (int i = 0; i < last.Length; i++)
                    {
                        so += lines[i].Rate;
                        last[i] = Math.Min((int)Math.Round(stage.InstalledMinimum * so / total), stage.InstalledMinimum - need.Skip(i + 1).Sum());
                    }
                }
                foreach (var path in lines)
                {
                    paths.Add(path);
                    double remain = path.Rate;
                    while (remain > 1e-7)
                    {
                        int requested = s.IntegratedMall && path.Finish && path==lines.Last()
                            ? Math.Max(0,stage.MinCount-storedMachines) : 0;
                        if(stage.InstalledMinimum>0 || peaks!=null)
                            requested=Math.Max(requested,last[lines.IndexOf(path)]-cursor);
                        int model = stage.Machines[Math.Min(cursor, stage.Machines.Count - 1)].FixedMachine;
                        int layers = stage.Kind == 2 ? heights[model] : 1;
                        int limit = columns * layers;
                        var units = new List<Request>();
                        double groupCapacity = 0;
                        while ((groupCapacity + 1e-6 < remain || units.Count<requested) && units.Count < limit)
                        {
                            var job = stage.Machines[Math.Min(cursor, stage.Machines.Count - 1)];
                            double capacity = UnitCapacity(plan, stage, job);
                            if (stage.Kind == 2 && model != job.FixedMachine)
                                break;
                            if (units.Count > 0 && Math.Min(remain, groupCapacity + capacity) * ratio > bandwidth + 1e-6)
                                break;
                            if (units.Count > 0 && peaks!=null && (groupCapacity+capacity)*ratio > bandwidth+1e-6)
                                break;
                            units.Add(job);
                            groupCapacity += capacity;
                            cursor++;
                        }

                        double amount = Math.Min(remain, Math.Min(groupCapacity, bandwidth / ratio));
                        if(requested>units.Count)amount=Math.Min(amount,remain*units.Count/requested);
                        if(s.IntegratedMall && path.Finish)storedMachines+=units.Count;
                        if (amount < 1e-7 || rows.Count > 160 || cursor > LayoutLimits.PageParts)
                            throw new TooLarge("一体图过大，请多选几种外接料", amount < 1e-7 ? 1 : TooLarge.Hopeless);
                        AddBand(stage, units, path, amount, layers, groupCapacity);
                        if (s.Shelves > 0)
                            rows.Last().Even = Math.Max(1, units.Sum(u => RatedCapacity(plan, stage, u)) * stage.Rate / (stage.Capacity * amount));
                        if (fold != null && units.Count >= FoldLeast && amount <= fold.Made * units.Count * (1 + 1e-6)) FoldBand(rows.Last(), path, fold);
                        path.Peak += groupCapacity;
                        remain -= amount;
                    }
                }
            }

            foreach (var stage in plan.Active.Where(m => m.Recipe == null))
            {
                double cap = stage.Reused <= 1e-7 && InletPolicy.TowerFeed(s,stage.Id) ? bandwidth * Math.Max(1, s.StationStack) : bandwidth;
                // Small shop layouts may use multiple signed inputs for
                // the same material, avoiding a full-width return belt.
                var inputs = LinesFor(stage.Id, cap, stage.Reused<=1e-7);
                if (stage.Reused > 1e-7)
                    ReuseSide(stage, inputs);
                foreach (var circuit in inputs)
                {
                    circuit.External = true;
                    paths.Add(circuit);
                }
            }
        }

        void ReuseSide(Need n, List<Circuit> inputs)
        {
            var sources = paths.Where(p => p.Byproduct && p.Id == n.Id).ToArray();
            double supply = sources.Sum(p => p.Rate);
            var sink = inputs.OrderByDescending(p => p.Rate).FirstOrDefault();
            if (sink != null && (supply > bandwidth + 1e-7 || sink.Rate + 1e-7 < n.Reused) && ShareReuse(n,inputs,sources))
                return;
            if (sink == null || supply > bandwidth + 1e-7 || sink.Rate + 1e-7 < n.Reused)
                throw new InvalidOperationException(s.Name(n.Id) + " 回用跨多条满带，请升级传送带或外接精炼品");
            JoinReuse(sink,sources,inputs);
            one.Reuse[n.Id] = n.Reused;
        }

        // No belt takes all of a by-product. Give each group of its makers to
        // a belt that uses more than the group makes.
        bool ShareReuse(Need n,List<Circuit> inputs,Circuit[] sources)
        {
            var room = inputs.ToDictionary(p => p, p => Math.Min(p.Rate,bandwidth));
            var groups = inputs.ToDictionary(p => p, p => new List<Circuit>());
            foreach (var source in sources.OrderByDescending(p => p.Rate))
            {
                var sink = inputs.OrderByDescending(p => room[p]).First();
                if (room[sink] <= source.Rate + 1e-7)
                {
                    // A shop has tanks. What no belt can use goes there.
                    if (s.ShopClosed) continue;
                    return false;
                }
                room[sink] -= source.Rate;
                groups[sink].Add(source);
            }
            if (groups.All(g => g.Value.Count == 0)) return false;
            foreach (var group in groups.Where(g => g.Value.Count > 0)) JoinReuse(group.Key,group.Value,inputs);
            one.Reuse[n.Id] = n.Reused;
            return true;
        }

        void JoinReuse(Circuit sink,IList<Circuit> sources,List<Circuit> inputs)
        {
            double supply = sources.Sum(p => p.Rate);
            inputs.Remove(sink);
            foreach (var source in sources)
            {
                sink.Sources.AddRange(source.Sources);
                paths.Remove(source);
            }

            double difference = supply - sink.Rate;
            sink.Byproduct = true;
            sink.Finish = difference > 1e-7;
            sink.External = difference < -1e-7;
            sink.Rate = Math.Abs(difference);
            if (sink.External)
            {
                if (!s.Unlocked(Splitter))
                    throw new InvalidOperationException("副产物优先补料需要四向分流器，可先外接精炼品");
                sink.Trunk = true;
            }

            paths.Add(sink);
        }

        void Arrange()
        {
            var ordered = rows.OrderByDescending(r => r.N.Level)
                .ThenBy(r => s.PreferHistory ? s.Pattern(r.N.Id) : 0)
                .ThenBy(r => s.Variant % 2 == 1 ? -r.N.Id : r.N.Id).ToList();
            if (!s.PreferHistory && !s.KeepOrder)
                ImproveOrder(ordered);
            if (s.Cluster)
                PairRows(ordered);
            // The priority merger on the west edge flows south. Move its
            // producing rows ahead of their customers, before assigning Y.
            foreach (var circuit in paths.Where(p => p.Trunk && p.Byproduct))
            {
                foreach (var source in circuit.Sources)
                {
                    ordered.Remove(source.Row);
                    ordered.Insert(0, source.Row);
                }
            }

            SelectTrunks();
            var spacing = new HashSet<Band>();
            foreach (var circuit in paths.Where(t => t.Trunk && (t.Sources.Count > 1 || t.Byproduct)))
            {
                var producer = circuit.Sources.OrderBy(r => ordered.IndexOf(r.Row)).Last();
                var consumer = circuit.Sinks.OrderBy(r => ordered.IndexOf(r.Row)).First();
                if (ordered.IndexOf(producer.Row) + 1 == ordered.IndexOf(consumer.Row) &&
                    producer.Row.Bottom + producer.Dy + consumer.Row.Top - consumer.Dy < 2)
                    spacing.Add(consumer.Row);
            }

            int y = 0;
            rightEdge = ordered.Max(b => b.Width);
            foreach (var row in ordered)
            {
                if (spacing.Contains(row))
                    y -= 2;
                y -= row.Top;
                row.Y = y;
                y -= row.Bottom + 1;
                for (int i = 0; i < row.Jobs.Count; i++)
                {
                    var machine = Machine(row.Jobs[i], row.Offset + i / row.Layers * row.Pitch, row.Y);
                    if (i % row.Layers != 0)
                    {
                        OnTop(machine, parts[parts.Count - 2], 3);
                        continue;
                    }

                    if (row.N.Kind == 5)
                        machine.yaw = machine.yaw2 = 90;
                    row.Units.Add(machine);
                }
            }

            // The row envelope is fixed now. Reject impossible sites before
            // allocating thousands of conveyor cells. OrientLine checks again.
            if (!s.Narrow && s.SiteHeight == 0 && rows.Max(b => b.Y + b.Top) - rows.Min(b => b.Y - b.Bottom) > 155)
                throw new InvalidOperationException("产线过宽，请选择更多外接材料或提升设备等级");
            CheckSite(rightEdge, rows.Max(b => b.Y + b.Top) - rows.Min(b => b.Y - b.Bottom));
            foreach (var link in joinsDirect)
                LinkRows(link);
            foreach (var link in localTransfers)
                LinkShared(link);
            ink = coatCount > 0;
            if (s.AirBridge && s.Inlets==null) TryCourier();
            margin = SprayReach+3;
            drugLeft = -5;
            drugRight = rightEdge + 5;
            AllocateLanes(ordered);
        }

        // A line far over the limit of its site either way round is not worth
        // routing. Compaction can still close gaps, so the limit is not exact.
        void CheckSite(int width, int height)
        {
            if (s.SiteHeight > 0 && !s.IntegratedMall && Math.Min(width, height) > s.SiteHeight * 5 / 4)
                throw new SiteTooSmall("产线超出场地范围，请放宽场地或外接中间品。", TooLarge.Height(Math.Min(width, height), s.SiteHeight));
        }

        BlueprintBuilding FeedCell(BlueprintBuilding prior, int x, int y, float z = 0)
        {
            var cell = Piece(s.Take(Stock.Belts), x, y, 0, z);
            cell.inputToSlot = 1;
            if (prior != null)
            {
                int dx = x - (int)prior.localOffset_x, dy = y - (int)prior.localOffset_y;
                if (Math.Abs(dx) + Math.Abs(dy) != 1 || Math.Abs(z - prior.localOffset_z) > .51f)
                    throw new InvalidDataException("传送带转弯不连续");
                prior.outputObj = cell;
                prior.tempOutputObjIdx = cell.index;
                prior.outputToSlot = 1;
                float yaw = dx > 0 ? 90 : dx < 0 ? 270 : dy > 0 ? 0 : 180;
                prior.yaw = prior.yaw2 = cell.yaw = cell.yaw2 = yaw;
            }

            return cell;
        }

        static float Lift(int x, int turn, int dir)
        {
            int delta = (turn - x) * dir;
            return delta <= 1 ? 0 : delta == 2 ? .5f : 1;
        }

        void RouteLine(Circuit path)
        {
            BlueprintBuilding last = null;
            Route priorRoute = null;
            foreach (var route in path.Segments)
            {
                if (priorRoute != null)
                {
                    int step = Math.Sign(route.Y - priorRoute.Y);
                    if (step == 0)
                        throw new InvalidDataException("进料带重叠");
                    for (int i = priorRoute.Y + step; i != route.Y; i += step)
                        last = FeedCell(last, priorRoute.Join, i, priorRoute.Deck);
                }

                var cells = new Dictionary<int, BlueprintBuilding>();
                int reach = SprayReach;
                for (int x = route.Begin;; x += route.Dir)
                {
                    int outer = x < 0 ? -x : x - (ink ? rightEdge : route.Row.Width);
                    float z = 0;
                    if (outer > reach)
                    {
                        bool incoming = route.Dir == 1 ? x < 0 : x > 0;
                        var bend = incoming ? priorRoute : route;
                        if (incoming && priorRoute == null && path.External || !incoming && route.Next == null && path.Finish)
                        {
                            int end = incoming ? route.Begin : route.End;
                            int dist = Math.Abs(end - x);
                            // The available length only limits the ramp.
                            // Raise a free end solely for a projected crossing.
                            if ((!routeFreeEnds || (incoming ? route.EntryCross : route.ExitCross)) &&
                                Math.Abs(end - (end < 0 ? 0 : ink ? rightEdge : route.Row.Width)) >= margin + 3 && dist >= 2)
                                z = Math.Min(outer == reach + 1 ? .5f : 1f, dist == 2 ? .5f : 1f);
                        }
                        else if (bend != null && bend.Deck > 0)
                        {
                            // Stay flat at the turn and climb at most half a
                            // level per cell. Every inner crossing is at least
                            // a full level above its ground lane.
                            int dist = Math.Abs(bend.Join - x);
                            float bridge = Math.Min(1f, (outer - reach) * .5f);
                            z = Math.Max(bridge, bend.Deck - .5f * Math.Max(0, dist - 1));
                        }
                        else if (bend != null && bend.Cross)
                            z = Math.Min(outer == reach + 1 ? .5f : 1f, Lift(x, bend.Join, bend.Dir));
                    }

                    var cell = FeedCell(last, x, route.Y, z);
                    if (last == null && path.External)
                        cell.parameters = new[]
                        {
                            path.Id,
                            (int)Math.Ceiling(path.Rate - 1e-7)
                        };
                    last = cell;
                    cells[x] = cell;
                    if (x == route.End)
                        break;
                }

                SprayAt(route);
                Attach(route, cells);
                priorRoute = route;
            }

            if (path.Finish) RecordOutput(path,last);
        }

        void RecordOutput(Circuit path, BlueprintBuilding last)
        {
            if (!path.Byproduct)
                products.Add(new ExitLane { Tail = last, Item = path.Id, Rate = path.Rate, Peak = path.Peak });
            else
            {
                one.SideOutlets[last.index] = path.Id;
                last.parameters = new[]
                {
                    path.Id,
                    (int)Math.Ceiling(path.Rate - 1e-7)
                };
                double total = one.Surplus[path.Id];
                string destination = s.Dock > 0 && s.DockSide != 1 ? "请从塔取走" : "请接带取走";
                string scope = total > path.Rate + 1e-7 ? " 净余合计 " : " 净余 ";
                one.Constraints.Add(s.Name(path.Id) + scope + total.ToString("0.##") + "/分，" + destination);
            }
        }

        End Position(Band band, BlueprintBuilding machine, int side, int port)
        {
            int kind = band.N.Kind;
            // Port order follows the physical socket transforms. South ports
            // are not consecutively numbered, including on the rotated refinery.
            if (kind == 3) return ChemicalPort(machine, side, port);
            if (kind == 4)
            {
                if (side == 0)
                    return Socket(machine, port, -.796f * (port + 1), 1.83f);
                int shift = port == 2 ? -1 : port;
                return Socket(machine, 7 + shift, -1.59f + shift * .796f, -1.83f);
            }
            if (kind == 5)
            {
                if (side == 0)
                    return Socket(machine, 3 + port, (1 - port) * .796f, .875f);
                int shift = port == 2 ? -1 : port;
                return Socket(machine, 1 + shift, shift * .796f, -.875f);
            }
            return new End(machine, side, new[] { 0, -1, 1 }[port]);
        }
        End ChemicalPort(BlueprintBuilding machine, int side, int port)
        {
            if (side == 0)
                return Socket(machine, port == 3 ? 7 : port, (port - 1) * .796f, 1.67f);
            int shift = port == 2 ? -1 : port == 3 ? 2 : port;
            return Socket(machine, 5 - shift, shift * .796f, -.716f);
        }

        // A collider releases both outputs in the same cycle. An unrestricted
        // photon inlet can drive the whole machine even on a low-rate order.
        // Reserve enough side discharge for that load without increasing the
        // material budget or the advertised transfer rate.
        static double ColliderSidePeak(Route route)
        {
            var stage=route.Row.N;
            // Internal main products are drawn by downstream stages. Keep
            // their original demand and let the full-chain simulation check
            // backpressure. Only a real export has an unrestricted sink.
            if(!route.Extra || stage.Kind!=4 || !stage.IsFinal || stage.Machines.Count==0)return 0;
            return stage.Capacity/stage.Machines.Count*stage.Recipe.Amount(route.Id)/stage.Recipe.Amount(stage.Id);
        }

        readonly HashSet<int> extraSockets = new HashSet<int>();
        void Attach(Route route, Dictionary<int, BlueprintBuilding> cells)
        {
            if (route.Lane >= 0)
            {
                AttachFold(route, cells);
                return;
            }
            if (route.Twin != null)
                Attach(route.Twin, cells);
            int side = route.Dy > 0 ? 0 : 2;
            var owner = route.Row;
            for (int i = 0; i < owner.Units.Count; i++)
            {
                var machine = owner.Units[i];
                if (route.Out && route.Dy == 0)
                {
                    var face = new End(machine, 1, 0);
                    Arm(face, new End(cells[route.Begin], route.Begin), route.Id);
                    continue;
                }

                var socket = Position(owner, machine, side, route.Port);
                int column = (int)Math.Round(socket.X);
                var target = new End(cells[column], socket.X);
                if (route.Out)
                    Arm(socket, target, route.Id);
                else
                    Arm(target, socket, route.Id);
                if (route.Twin != null || route.Shared)
                    continue;
                // The last base may carry fewer labs. A simple mean would
                // undersupply the taller columns earlier on the same belt.
                double demand = route.Rate / owner.Units.Count;
                if(route.Extra)demand=Math.Max(demand,ColliderSidePeak(route));
                if (owner.Layers > 1)
                {
                    int levels = Math.Min(owner.Layers, owner.Jobs.Count - i * owner.Layers);
                    demand = route.Rate * levels / owner.Jobs.Count;
                }
                // The transfer audit spreads a step evenly over its machines.
                // Give a row with little to do the sorters for that load too.
                demand *= owner.Even;
                double supplied = ArmTransport.Rate(s, parts.Last());
                // Reserve every regular socket even when its material is routed
                // later. A second or third arm may be a different inventory tier.
                int count = owner.N.Kind == 3 ? 4 : 3;
                for (int port = 0; port < count && demand > supplied + 1e-6; port++)
                {
                    if (owner.Positions.Any(q => q.Dy * route.Dy > 0 && q.Port == port))
                        continue;
                    var extra = Position(owner, machine, side, port);
                    BlueprintBuilding cell;
                    if (!cells.TryGetValue((int)Math.Round(extra.X), out cell))
                        continue;
                    double span = Math.Abs(cell.localOffset_y - extra.Y);
                    if (span < .9 || span > 3.48 || Math.Abs(cell.localOffset_x - extra.X) > .501)
                        continue;
                    if (!extraSockets.Add(machine.index * 16 + extra.Slot))
                        continue;
                    var beltEnd = new End(cell, extra.X);
                    if (route.Out)
                        Arm(extra, beltEnd, route.Id);
                    else
                        Arm(beltEnd, extra, route.Id);
                    supplied += ArmTransport.Rate(s, parts.Last());
                    if (owner.N.Kind >= 3)
                        break;
                }
                if (s.Shelves>0 && demand>supplied+1e-6)
                    throw new InvalidOperationException("取放料跨距超出分拣器运力");
            }
        }

        void Coating()
        {
            if (!ink)
                return;
            int drug = GameIds.Proliferator(s.Grade);
            if (!s.Unlocked(drug) || !s.Unlocked(GameIds.SprayCoater))
                throw new InvalidOperationException("喷涂机或增产剂尚未解锁");
            one.Drug = drug;
            one.Coaters = coatCount;
            one.PlainBottles = doseCount / Math.Max(1, s.Doses);
            // Game adds floor(doses*bonus+.1) uses per coated bottle.
            // One of those charges is consumed upstream to coat the bottle.
            one.Bottles = doseCount / s.NetDoses;
            if (one.Bottles > bandwidth)
                throw new InvalidOperationException("增产剂超过单带运力");
            var needed = rows.SelectMany(b => b.Positions).Where(r => r.Spray).ToList();
            int top = needed.Max(r => r.Y) + 3;
            var link = (BlueprintBuilding)null;
            int bottomRow = rows.Min(b => b.Y - b.Bottom) + 1;
            if (CloseFeed)
                bottomRow = needed.Min(r=>r.Y);
            int lastRow = needed.Where(r => r.Dir < 0).Select(r => r.Y).DefaultIfEmpty(top).Min() - 1;
            bool left = needed.Any(r => r.Dir == 1), right = needed.Any(r => r.Dir < 0);
            // With per-stage coating the highest sprayed input may sit below
            // entire unsprayed rows. Cross the factory beyond the last row.
            if (left && right) top = rows.Max(b => b.Y + b.Top) + 3;
            if (left)
            {
                int yEnd = right ? top : needed.Max(r => r.Y) + 1;
                if (s.SelfSpray)
                {
                    link = SelfSprayLoop(drugLeft, bottomRow - 3, drug, true);
                    for (int y = bottomRow - 3; y <= yEnd; y++)
                        link = FeedCell(link, drugLeft, y, 1f);
                }
                else
                {
                    for (int y = bottomRow - 3; y <= yEnd; y++)
                    {
                        link = FeedCell(link, drugLeft, y, Math.Min(1f, (y - bottomRow + 3) * .5f));
                        if (y == bottomRow - 3)
                            link.parameters = new[]
                            {
                                drug,
                                (int)Math.Ceiling(one.Bottles - 1e-7)
                            };
                    }
                }
            }

            if (right)
            {
                if (left)
                {
                    for (int x = drugLeft + 1; x <= drugRight; x++)
                        link = FeedCell(link, x, top, 1);
                    for (int y = top - 1; y >= lastRow; y--)
                        link = FeedCell(link, drugRight, y, 1);
                }
                else if (s.SelfSpray)
                {
                    link = SelfSprayLoop(drugRight, bottomRow - 3, drug, false);
                    for (int y = bottomRow - 3; y <= top - 2; y++)
                        link = FeedCell(link, drugRight, y, 1f);
                }
                else
                    for (int y = bottomRow - 3; y <= top - 2; y++)
                    {
                        link = FeedCell(link, drugRight, y, Math.Min(1f, (y - bottomRow + 3) * .5f));
                        if (y == bottomRow - 3)
                            link.parameters = new[]
                            {
                                drug,
                                (int)Math.Ceiling(one.Bottles - 1e-7)
                            };
                    }
            }
        }

        // Physical self-spray loop at the base of the drug column: ground intake
        // enters eastbound through a dedicated spray coater, loops south by 2 tiles,
        // climbs to z=1 and feeds back through that coater's elevated drug port.
        BlueprintBuilding SelfSprayLoop(int col, int y0, int drug, bool leftColumn)
        {
            int yIn = y0 - 2;
            var link = FeedCell(null, col - 2, yIn, 0);
            link.parameters = new[] { drug, (int)Math.Ceiling(one.Bottles - 1e-7) };
            link = FeedCell(link, col - 1, yIn, 0);
            if (!leftColumn)
            {
                var selfCoater = Piece(s.Take(new[] { GameIds.SprayCoater }), col - 1, yIn, 270);
                selfCoater.inputFromSlot = selfCoater.outputFromSlot = 15;
                selfCoater.inputToSlot = selfCoater.outputToSlot = 14;
                one.Coaters++;
            }

            link = FeedCell(link, col, yIn, 0);
            link = FeedCell(link, col + 1, yIn, 0);
            if (leftColumn)
            {
                var selfCoater = Piece(s.Take(new[] { GameIds.SprayCoater }), col + 1, yIn, 90);
                selfCoater.inputFromSlot = selfCoater.outputFromSlot = 15;
                selfCoater.inputToSlot = selfCoater.outputToSlot = 14;
                one.Coaters++;
            }

            link = FeedCell(link, col + 2, yIn, 0);
            // Finish the straight section before the elbow. The coater occupies
            // its neighbouring belt segment even when the grid cell is free.
            int bend = col + (leftColumn ? 3 : 2);
            if (leftColumn)
                link = FeedCell(link, bend, yIn, 0);
            link = FeedCell(link, bend, yIn - 1, 0);
            link = FeedCell(link, bend, yIn - 2, 0);
            if (leftColumn)
                link = FeedCell(link, col + 2, yIn - 2, 0);
            link = FeedCell(link, col + 1, yIn - 2, .5f);
            link = FeedCell(link, col, yIn - 2, 1f);
            link = FeedCell(link, col, yIn - 1, 1f);
            link = FeedCell(link, col, yIn, 1f);
            link = FeedCell(link, col, y0 - 1, 1f);
            return link;
        }

        void OrientLine(BlueprintData blueprint)
        {
            one.Reversed = s.Reverse;
            if(!one.HasMixedPorts){
                one.TowerIn = one.Docks > 0 && s.DockSide != 2;
                one.TowerOut = one.Docks > 0 && s.DockSide != 1;
            }
            if (s.Reverse)
                ReverseLine(blueprint);
            bool fitsAcross = (s.SiteWidth == 0 || blueprint.dragBoxSize_y <= s.SiteWidth) &&
                (s.SiteHeight == 0 || blueprint.dragBoxSize_x <= s.SiteHeight);
            bool tooTall = s.SiteHeight > 0 && blueprint.dragBoxSize_y > s.SiteHeight;
            bool tooWide = s.SiteWidth > 0 && blueprint.dragBoxSize_x > s.SiteWidth;
            bool preferTurn = (s.Narrow || one.Perimeter) && blueprint.dragBoxSize_y > blueprint.dragBoxSize_x;
            if (fitsAcross && (preferTurn && (!s.IntegratedMall || blueprint.dragBoxSize_y>155) || tooTall || tooWide))
            {
                TurnLine(blueprint);
                one.Turned = true;
            }

            if (s.Reverse || one.Turned)
                Validate(blueprint);
            if (s.Narrow && blueprint.dragBoxSize_y > 156)
                throw new InvalidOperationException("窄带仍跨纬线，请选择更多外接料或提高设备等级");
            string siteProblem = ChainSheets.SiteProblem(blueprint, s);
            // A side belt can clear a long machine on a meridian but clip
            // it on a parallel. Test the other axis before rejecting a line.
            if (siteProblem != null && !one.Turned && fitsAcross && !s.IntegratedMall && blueprint.dragBoxSize_x <= 156)
            {
                TurnLine(blueprint);
                one.Turned = true;
                Validate(blueprint);
                siteProblem = ChainSheets.SiteProblem(blueprint, s);
            }
            if (siteProblem != null)
                throw new SiteTooSmall(siteProblem);
        }

        void DescribeLine(BlueprintData blueprint, Need finalStage, List<Circuit> feeds)
        {
            string input = string.Join("、", feeds.GroupBy(c => c.Id).Select(g => {
                int n = g.Sum(c => Math.Max(1, c.PackedInputs));
                return s.Name(g.Key) + (n > 1 ? "×" + n : "");
            }).ToArray());
            string paint = ink ? one.DrugInlet + "药带接 " + s.Name(one.Drug) + "，约 " + Math.Ceiling(one.Bottles) + " 瓶/分。" : "";
            blueprint.shortDesc = "一体 " + s.Name(finalStage.Id) + " " + finalStage.Final.ToString("0.##") + "/分";
            string network = one.FeedSplitters == 0 ? "" : "线内分流器 ×" + one.FeedSplitters + "、集装机 ×" + one.FeedPilers + "。";
            string inlet = one.Inlet, outlet = one.Outlet;
            blueprint.desc = inlet + "按带头进料 " + input + "。" + outlet + one.OutfeedName + " "
                + one.Discharge.Count + " 路，另接电网。" + network
                + (one.Pilers + one.FeedPilers > 0 ? "集装需要连续供料。" : "") + paint;
            if (one.Docks > 0)
                blueprint.desc = (s.Dock == 1 ? "行星" : "星际") + "物流塔 × " + one.Docks
                    + (s.DockSide == 1 ? "。塔进料、成品带直出。" : s.DockSide == 2 ? "。原料带直入、塔供成品。" : "。进料需求，成品供应。") + "接通电网、补运输工具并配置对端塔。"
                    + (one.TowerOut&&one.Pilers>0?"成品集装 "+one.RawOutlets+" 路合为 "+one.Discharge.Count+" 个入塔口。":"")
                    + network + (ink ? (s.DockSide == 2 ? paint : "含增产剂进料。") : "");
            string detail = SiteHint(blueprint, s);
            if (one.HasMixedPorts)
                blueprint.desc = one.PortNote(s)+(one.TowerOut?"塔供成品。":"成品带直出。")+network+paint;
            else if (one.Couriers > 0) detail += one.Flights[0];
            if (ink && s.SelfSpray)
                detail += "内置药带自喷环 " + one.PlainBottles.ToString("0.##") + "→" + one.Bottles.ToString("0.##") + " 瓶/分。";
            foreach (var reuse in one.Reuse)
                detail += s.Name(reuse.Key) + " 图内回用 " + reuse.Value.ToString("0.##") + "/分。";
            if (one.SideOutlets.Count > 0)
                detail += s.Dock != 0 && s.DockSide != 1 ? "副产物余量由塔供应，请及时取走。" : "副产物余量请接带取走。";
            else if (one.Reuse.Count > 0)
                detail += "下游停机可能堵塞，注意旁路排空。";
            blueprint.desc = detail + blueprint.desc;
            if (blueprint.desc.Length > 185)
                blueprint.desc = blueprint.desc.Substring(0, 184) + "…";
        }

        internal int MaxArea=int.MaxValue,MaxParts=int.MaxValue;

        // Power can add buildings or extend an edge. After contraction and
        // belt stretching it cannot reduce either the bill or the envelope.
        void CheckRoom(){
            if(parts.Count>MaxParts)throw new InvalidOperationException("超过候选件数上限");
            if(MaxArea==int.MaxValue)return;
            float left,right,low,high;
            Envelope(out left,out right,out low,out high);
            if((Math.Ceiling(right)-Math.Floor(left)+1)*(Math.Ceiling(high)-Math.Floor(low)+1)>MaxArea)
                throw new InvalidOperationException("超过候选占地上限");
        }

        void Envelope(out float left,out float right,out float low,out float high){
            left=low=float.PositiveInfinity;right=high=float.NegativeInfinity;
            foreach(var b in parts){
                left=Math.Min(left,b.localOffset_x);right=Math.Max(right,b.localOffset_x);
                low=Math.Min(low,b.localOffset_y);high=Math.Max(high,b.localOffset_y);
            }
        }

        // Too large for its site either way round, so OrientLine cannot save
        // it. Placing the poles would take longer than the line itself.
        void CheckEnvelope(){
            if(s.SiteHeight==0 || s.IntegratedMall)return;
            float left,right,low,high;
            Envelope(out left,out right,out low,out high);
            int width=(int)(right-left)+1,height=(int)(high-low)+1;
            if(Math.Min(width,height)>s.SiteHeight)
                throw new SiteTooSmall(ChainSheets.SizeProblem(width,height,s),TooLarge.Height(Math.Min(width,height),s.SiteHeight));
        }

        void SelectLineBelt()
        {
            var trial = s.Fresh();
            int grade = trial.Take(Stock.Belts);
            if (s.BeltTier == 0)
                s.BeltTier = Array.IndexOf(Stock.Belts, grade) + 1;
            bandwidth = grade == GameIds.BeltI ? 360 : grade == GameIds.BeltII ? 720 : 1800;
        }

        internal Draft FactoryLine(SupplyChain plan, ChainSheets set, bool compact=false, bool dense=false)
        {
            one = set;
            SelectLineBelt();
            if(s.Inlets==null && !s.WestBank && s.Shelves==0 && CanPairStages(plan))return MatchedPairs(plan);
            set.RememberRoute(s,compact,dense,Refinement);
            // Near a saturated full belt, keep the original lane partition
            // so changing the pitch cannot also change its startup inventory.
            denseSmelting = dense && compact && !plan.Active.Any(n=>n.Recipe==null&&n.Import>=.99*bandwidth);
            // Preserve the reference rows for stock/route diagnostics. The
            // compact routing pass can now inspect all crossing intervals.
            routeFreeEnds=dense;
            if (s.Shelves > 0)
            {
                denseSmelting = true;
                targetSpan = Joint==null ? ShelfSpan(plan) : Joint.Span;
            }
            Expand(plan, compact);
            // A recipe can span several rows. Keep fractional per-port
            // markers separate from the whole-factory total shown in the UI.
            foreach (var outlet in paths.Where(p => p.Byproduct && p.Finish))
                Plan.Add(one.Surplus, outlet.Id, outlet.Rate);
            if (s.Shelves > 0) PackLine();
            else
            {
                Arrange();
                foreach (var path in paths)
                {
                    // Downgrade whole dedicated runs, never a segment on a high-flow
                    // trunk. Leave headroom for batches, and respect manual tiers.
                    int main=s.BeltTier;
                    double load=Math.Max(path.Rate,Math.Max(path.Sources.Sum(x=>x.Rate),path.Sinks.Sum(x=>x.Rate)));
                    if(s.MixedBelts && !path.Byproduct && !path.Stacked && !path.Finish && load>0)
                        for(int t=1;t<main;t++){
                            int id=Stock.Belts[t-1];
                            if(load>ArmTransport.Belt(id)*.8 || !s.Unlocked(id))continue;
                            if(s.InGame&&s.Left(id)<path.Segments.Sum(r=>Math.Abs(r.Begin-r.End)+1))continue;
                            s.BeltTier=t;break;
                        }
                    if(path.Trunk)RouteTrunk(path);else RouteLine(path);
                    s.BeltTier=main;
                }
            }
            if (one.FeedSplitters > 0)
                ClearTaps();
            one.Routing = s.Routing;
            if(s.IntegratedMall)MallStores();
            else Outlets();
            if(s.Shelves==0) Coating();
            Docks();
            if (compact || Refinement!=0) CompactGrid();
            if (Fit!=RowFit.Original) CompactRows();
            StretchLines();
            if(MaxParts!=int.MaxValue || MaxArea!=int.MaxValue)CheckRoom();
            if (parts.Count > LayoutLimits.PageParts)
                throw new TooLarge(s.IntegratedMall?"一体图超过 12,500 件，请减少建筑种类或降低产量。":"图纸过大，建议多外接中间品", TooLarge.Bill(parts.Count));
            CheckEnvelope();
            if (compact || Coverage==null || shortShop || s.IntegratedMall) GridPower(compactEnds:compact || Refinement!=0);
            else Coverage.Apply(this);
            var finalStage = plan.Steps.First(n => n.IsFinal);
            var jobs = rows.Where(r => r.N.IsFinal).SelectMany(b => b.Jobs).ToList();
            return FinishLine(jobs, finalStage, paths.Where(c => c.External)
                .OrderByDescending(c => c.Segments[0].Y).ToList());
        }

        Draft FinishLine(List<Request> jobs, Need finalStage, List<Circuit> feeds, double peak=1)
        {
            var blueprint = Finish(jobs, false);
            OrientLine(blueprint);
            if(s.SizeModulePorts){
                if(finalStage.InstalledMinimum>0)peak=Math.Max(peak,finalStage.Capacity/finalStage.Rate);
                SizeOutputStacks(blueprint,peak);
            }
            // The belts of a shop are labelled with quantities, not rates.
            if(!s.IntegratedMall)TowerTrips.Fit(blueprint.buildings,s.Facilities);
            var record = new StripInfo
            {
                Orders = jobs,
                Form = 7
            };
            foreach (var feed in feeds)
                Plan.Add(record.InputRates, feed.Id, feed.Rate);
            if (ink)
                Plan.Add(record.InputRates, one.Drug, one.Bottles);
            record.Feeds = record.InputRates.Keys.ToArray();
            DescribeLine(blueprint, finalStage, feeds);
            var draft = new Draft
            {
                Bill = s.Used,
                Short = s.Miss
            };
            draft.Pages.Add(blueprint);
            draft.Strips.Add(record);
            draft.Delivery.Add(false);
            if (s.Limit > 0 && blueprint.buildings.Length > s.Limit)
                one.Constraints.Add("超出蓝图上限 " + s.Limit + " 件，可多选外接料");
            return draft;
        }
    }
}
