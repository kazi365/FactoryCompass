using System;
using System.Linq;
using System.Collections.Generic;

namespace FactoryCompass
{
    // One-second fluid simulation. A contiguous belt is a finite store. Arms
    // detach only available units, can wait for room, and compete in belt order.
    // Factory time, transit delay and free space are evaluated independently.
    public sealed class FlowResult
    {
        public int Seconds = 240;
        public double Fulfilment = 1;
        // A separate late sample for lines still filling. Do not replace
        // the fixed benchmark window, inflate fulfilment, or change ranking.
        public double LateRate = -1;
        public int Worst, Waiting, SteadyWaiting;
        public const double Target = 1 - 1e-10;
        // Steady-window events only. Side stops are a subset of fatal
        // stops. Preserve total stop counts for older diagnostics.
        public int Backpressure, FatalBlocked, SteadySideBlocked;
        public int Blocked { get { return Backpressure + FatalBlocked; } }
        public int SideBlocked { get { return SteadySideBlocked; } }
        internal bool HasFatalStop { get { return FatalBlocked != 0 || SteadySideBlocked != 0; } }

        // Main-output stalls are provisional until delivery has been
        // measured. Extra integral machines may idle on any stage.
        internal void FinishWindow(int mainStops)
        {
            if (Fulfilment >= Target && !HasFatalStop) Backpressure += mainStops;
            else FatalBlocked += mainStops;
        }
        public readonly Dictionary<int, double> Vented = new Dictionary<int, double>();
        public readonly Dictionary<int, double> Made = new Dictionary<int, double>(), Rate = new Dictionary<int, double>(), Lost = new Dictionary<int, double>();
        public readonly Dictionary<int, int> First = new Dictionary<int, int>();
        // Finite bins only. A single early unit can mask a stalled branch.
        internal Dictionary<int,double> FirstTwoMinutes;
        public readonly Dictionary<int, double> Upper = new Dictionary<int, double>();
        public Dictionary<int, double> Delivered = new Dictionary<int, double>();
        public int Nodes;
        public readonly Dictionary<int, LoadInfo> Load = new Dictionary<int, LoadInfo>();
        // Limited-supply runs only. Blueprint building index -> missing input.
        internal Dictionary<int, int> Starved;
    }

    public sealed partial class ChainSheets
    {
        SupplyChain refining;
        sealed class Buffer
        {
            public double Qty, Room, Rate, Sent, Flow;
            public int Start;
            public bool Source, Sends;
            public double[] Arrivals;
            public double Taken;
            public int Id;
            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
            public double Move(Buffer destination, double limit)
            {
                // Rates are non-negative and finite (or unrestricted). A link
                // cannot change any state if either side has no capacity.
                if (Qty<=0 || Sent>=Rate || destination.Qty>=destination.Room || limit<=0) return 0;
                double supply=Qty<limit?Qty:limit;
                double space=destination.Room-destination.Qty, capacity=Rate-Sent;
                double allowed=space<capacity?space:capacity;
                double moved=supply<allowed?supply:allowed;
                Qty -= moved;
                Sent += moved;
                if (Arrivals != null) Taken += moved;
                destination.Qty += moved;
                return moved;
            }
        }

        sealed class FeedLink
        {
            public Buffer From, To;
            public double Speed, Share, Flow;
            public int Index = -1;
            public int Rank, Wait, Transit;
            // Where a sorter takes from a belt that serves several.
            public BeltStop Stop;
            public bool Half, Drain;
            public FeedLink OtherOutput;
        }

        // One place on a belt at which goods are taken. What was on the belt here
        // and stayed on it reaches the next place after the time between them.
        sealed class BeltStop
        {
            public BeltStop Before;
            public int Travel;
            public double Taken, Arrived;
            public double[] Passed;

            internal void Reach(int second, double[] entered)
            {
                // This second is only written down once it is over.
                int since = second - Math.Max(1, Travel);
                var history = Before == null ? entered : Before.Passed;
                Arrived = since < 0 ? 0 : history[since % history.Length];
            }

            // Goods that got here and that nobody took, here or further on.
            internal double Free(double taken)
            {
                double free = Arrived - taken;
                for (var stop = Before; stop != null; stop = stop.Before) free += stop.Taken;
                return free;
            }
        }

        sealed class Plant
        {
            public Need Item;
            public Buffer[] Input;
            public Buffer Output, Side;
            public double Yield, SideYield;
            public double Cycles, Made;
            public bool WholeBatches;
            public double Progress;
            public int Index;
            public double[] InputLoss;
            public Plant Total;
            public double Delivered;
        }

        // Resolve the outlet and its limits once per run. The result maps
        // are published after the last tick, including a rejected prefix.
        sealed class OutletMeter
        {
            internal Buffer Tank;
            internal int Item;
            internal double Reserved, Limit, Made, Rate;
            internal bool Started;
        }

        static void PublishMeters(FlowResult result, OutletMeter[] sinks, Plant[] units, bool measured)
        {
            foreach(var sink in sinks){
                result.Made[sink.Item]=sink.Made;
                result.Rate[sink.Item]=sink.Rate;
            }
            if(measured)
                foreach(var unit in units)
                    if(unit.Total==unit)result.Delivered.Add(unit.Item.Id,unit.Delivered);
        }

        // A cycle produces both goods atomically. Bound the number of
        // completed cycles before withdrawing any of the input materials.
        static void AdvancePlant(Plant plant, FlowResult result, int second, int measureFrom, double toMinute, ref int mainStops, bool passOnly)
        {
            int missing, stop;
            double possible = Turn(plant, out missing, out stop);
            if (stop != 0)
            {
                if (second > measureFrom)
                {
                    if (stop == SideFull)
                    {
                        result.SteadySideBlocked++;
                        result.FatalBlocked++;
                    }
                    else mainStops++;
                }
            }
            else if (!passOnly && missing >= 0 && second > 60)
            {
                result.Waiting++;
                double loss = 1 - possible / plant.Cycles;
                if(second>measureFrom)
                {
                    result.SteadyWaiting++;
                    if(plant.InputLoss!=null)plant.InputLoss[missing]+=loss;
                }
                Plan.Add(result.Lost, plant.Item.Recipe.In[missing], loss);
            }
            if (!passOnly && second > measureFrom)
            {
                plant.Made += possible * plant.Yield;
                // Preserve the exact interleaving of additions from machines
                // producing the same item. Summing per-machine totals changes FP.
                plant.Total.Delivered += possible * plant.Yield * toMinute;
            }
        }

        const int MainFull=1, SideFull=2;
        // One second of one machine. Returns the cycles it completes.
        static double Turn(Plant plant, out int missing, out int stop)
        {
            var needs = plant.Item.Recipe.Qty;
            var inputs = plant.Input;
            double possible = plant.Cycles + plant.Progress;
            missing = -1;
            stop = 0;
            for (int j = 0; j < inputs.Length; j++)
            {
                double inputCycles = inputs[j].Qty / needs[j];
                if (plant.WholeBatches) inputCycles = Math.Floor(inputCycles + 1e-8);
                if (inputCycles + 1e-8 < possible)
                {
                    possible = inputCycles;
                    missing = j;
                }
            }

            double yield = plant.Yield;
            double room = (plant.Output.Room - plant.Output.Qty) / yield;
            bool sideFull = false;
            if (plant.Side != null)
            {
                double spare = (plant.Side.Room - plant.Side.Qty) / plant.SideYield;
                sideFull = spare + 1e-8 < possible;
                room = Math.Min(room, spare);
            }

            if (plant.WholeBatches) room = Math.Floor(room + 1e-8);
            if (room + 1e-8 < possible)
            {
                possible = Math.Max(0, room);
                stop = sideFull ? SideFull : MainFull;
            }

            // A shelf maker cannot pass a fraction of a station to the next
            // recipe. Keep partial work on the machine until a batch finishes.
            if (plant.WholeBatches)
            {
                double complete = Math.Floor(possible + 1e-8);
                plant.Progress = Math.Max(0, possible - complete);
                possible = complete;
            }
            for (int j = 0; j < inputs.Length; j++){
                var bin=inputs[j];
                double left=bin.Qty-possible*needs[j];
                bin.Qty=left<0?0:left;
            }
            plant.Output.Qty += possible * yield;
            if (plant.Side != null)
                plant.Side.Qty += possible * plant.SideYield;
            return possible;
        }

        // A second that leaves every store as it found it repeats for good.
        // Run it once more and add up the rest, in the same order as the ticks
        // would have, so that the totals keep every bit.
        static void Replay(Plant[] units, OutletMeter[] meters, FlowResult result, int second, int measureFrom,
            double toMinute, ref int mainStops, Func<bool> cancel)
        {
            int ticks=result.Seconds-second, steady=result.Seconds-Math.Max(second,measureFrom);
            int counted=result.Seconds-Math.Max(second,60), late=result.Seconds-Math.Max(Math.Max(second,60),measureFrom);
            var lack=new List<KeyValuePair<int,double>>();
            var lost=new List<int>();
            var groups=new Dictionary<Plant,List<double>>();
            for(int i=0;i<units.Length;i++){
                var plant=units[i];
                int missing,stop;
                double possible=Turn(plant,out missing,out stop);
                if(stop==SideFull){result.SteadySideBlocked+=steady;result.FatalBlocked+=steady;}
                else if(stop!=0)mainStops+=steady;
                else if(missing>=0){
                    double loss=1-possible/plant.Cycles;
                    result.Waiting+=counted;result.SteadyWaiting+=late;
                    if(plant.InputLoss!=null){
                        double sum=plant.InputLoss[missing];
                        for(int n=0;n<late;n++)sum+=loss;
                        plant.InputLoss[missing]=sum;
                    }
                    int slot=lost.IndexOf(plant.Item.Recipe.In[missing]);
                    if(slot<0){slot=lost.Count;lost.Add(plant.Item.Recipe.In[missing]);}
                    lack.Add(new KeyValuePair<int,double>(slot,loss));
                }
                List<double> group;
                if(!groups.TryGetValue(plant.Total,out group))groups.Add(plant.Total,group=new List<double>());
                group.Add(possible*plant.Yield*toMinute);
            }
            foreach(var pair in groups){
                if(cancel!=null && cancel())throw new OperationCanceledException();
                double sum=pair.Key.Delivered;
                var parts=pair.Value.ToArray();
                for(int n=0;n<steady;n++)
                    for(int i=0;i<parts.Length;i++)sum+=parts[i];
                pair.Key.Delivered=sum;
            }
            for(int slot=0;slot<lost.Count && counted>0;slot++){
                var parts=lack.Where(p=>p.Key==slot).Select(p=>p.Value).ToArray();
                double sum;
                result.Lost.TryGetValue(lost[slot],out sum);
                for(int n=0;n<counted;n++)
                    for(int i=0;i<parts.Length;i++)sum+=parts[i];
                result.Lost[lost[slot]]=sum;
            }
            foreach(var meter in meters){
                double shipped=Ship(meter.Tank,meter.Reserved,meter.Limit);
                for(int n=1;n<=ticks;n++){
                    meter.Made+=shipped;
                    if(second+n>measureFrom)meter.Rate+=shipped*toMinute;
                    if(!meter.Started && meter.Made>=1){
                        result.First[meter.Item]=second+n;
                        meter.Started=true;
                    }
                }
            }
        }

        public FlowResult Forecast(SupplyChain plan, Stock inventory, Func<bool> cancel = null, bool inspect = false, int duration = 0, bool rejectBlocked = false)
        {
            var flow = SimulateFlow(plan, inventory, cancel, inspect, duration, rejectBlocked, null, coldStart: TimeWholeBatches);
            // Nobody knows whether a shelf or the next recipe is served first.
            if (!ByTurns(inventory) || Shelf.Count == 0 || !plan.Steps.Any(n => n.IsFinal && n.Input > 0)) return flow;
            return Later(flow, SimulateFlow(plan, inventory, cancel, inspect, duration, rejectBlocked, null, coldStart: TimeWholeBatches, shelvesFirst: true));
        }

        // Shops in sections are chosen so that either order does. In the others a
        // long belt to the next recipe may have to fill first, which took 99 minutes
        // in the game's own code. Their planner knows no way around it and would
        // turn the shop down, so they keep the even split (docs/KnownLimits.md).
        bool ByTurns(Stock inventory) { return IntegratedMall && (InSections || inventory.ShopClosed); }

        // The slower of two runs, and for every shelf the later first piece.
        static FlowResult Later(FlowResult a, FlowResult b)
        {
            bool second = a.HasFatalStop != b.HasFatalStop ? b.HasFatalStop :
                Math.Abs(a.Fulfilment - b.Fulfilment) > 1e-9 ? b.Fulfilment < a.Fulfilment : b.Seconds > a.Seconds;
            var slow = second ? b : a;
            var other = second ? a : b;
            foreach (int id in slow.First.Keys.ToArray())
            {
                int at;
                if (!other.First.TryGetValue(id, out at)) slow.First.Remove(id);
                else slow.First[id] = Math.Max(slow.First[id], at);
            }
            if (slow.FirstTwoMinutes != null && other.FirstTwoMinutes != null)
                foreach (int id in slow.FirstTwoMinutes.Keys.ToArray())
                    slow.FirstTwoMinutes[id] = Math.Min(slow.FirstTwoMinutes[id], PlantBalance.At(other.FirstTwoMinutes, id));
            return slow;
        }

        // Reuse the same finite inlet in planning, the inspector and after
        // equipment changes. A full-feed retry must not hide a failed target.
        internal FlowResult ForecastLine(SupplyChain plan,Stock stock,Func<bool> cancel=null,
            bool inspect=false,bool rejectBlocked=false,int duration=0){
            Need steel;
            if(plan!=null&&Single&&!IntegratedMall&&!SpecialLine&&stock.Spray==0&&stock.Dock==0&&
                plan.Nodes.TryGetValue(GameIds.Steel,out steel)&&steel.IsFinal&&
                NetInlets.Count==1&&NetInlets.ContainsKey(GameIds.IronOre))
                return ForecastSupply(plan,stock,NetInlets,cancel);
            var reference=Forecast(plan,stock,cancel,inspect,duration,rejectBlocked);
            // A priority merge can fill with outside makeup before the other
            // ingredients arrive. Then the co-product has nowhere to go and
            // its producer cannot make the missing ingredient. Full belts alone
            // miss this start-up deadlock. Reject blocked candidates, retaining
            // the original benchmark window for ordinary lines and survivors.
            if(plan!=null&&Single&&!IntegratedMall&&!SpecialLine&&AutoPlan.Safe(reference)&&
                Reuse.Keys.Any(id=>NetInlets.ContainsKey(id))){
                var limits=plan.Active.Where(n=>n.Recipe==null&&n.Import>0)
                    .ToDictionary(n=>n.Id,n=>n.Import);
                var limited=ForecastSupply(plan,stock,limits,cancel,7200);
                if(limited.SideBlocked>0&&limited.Fulfilment<FlowResult.Target)return limited;
            }
            return reference;
        }

        // A finite source is shared by all of its inlet belts. Unspecified
        // materials retain the full-feed assumption of the benchmark.
        internal FlowResult ForecastSupply(SupplyChain plan, Stock inventory,
            IDictionary<int, double> supplyPerMinute, Func<bool> cancel = null, int duration = 0, bool limitExports = false, int sampleSeconds = 0,
            IDictionary<int,double> headRates = null)
        {
            CheckSupply(plan,supplyPerMinute);
            var sample=SimulateFlow(plan, inventory, cancel, true, duration, false, supplyPerMinute, limitExports, sampleSeconds, headRates);
            if(duration>0)return sample;
            // With a small surplus beyond the first few machines' demand,
            // their input buffers may still be filling in the first window.
            // Confirm a shortfall over a late three-minute sample.
            if(sample.Fulfilment<FlowResult.Target && sample.SteadyWaiting>0 &&
                !sample.HasFatalStop && sample.Seconds<900)
                return SimulateFlow(plan, inventory, cancel, true, 900, false, supplyPerMinute, limitExports, sampleSeconds, headRates);
            return sample;
        }

        // A module acceptance sample still binds and propagates all material
        // labels. Only per-belt display statistics are unused by its caller.
        FlowResult ForecastModuleSample(SupplyChain plan,Stock stock,IDictionary<int,double> caps,
            Func<bool> cancel,bool limited)
        {
            CheckSupply(plan,caps);
            return SimulateFlow(plan,stock,cancel,true,SupplyWindow,false,caps,limited,SupplyWindow/2,omitLoads:true);
        }

        void CheckSupply(SupplyChain plan, IDictionary<int,double> supplyPerMinute)
        {
            if(!Single || IntegratedMall || SpecialLine || Layouts.Pages.Count!=1)
                throw new InvalidOperationException("限量供料试算需要单页普通产线");
            if(supplyPerMinute==null)throw new ArgumentNullException("supplyPerMinute");
            foreach(var entry in supplyPerMinute)
            {
                Need input;
                if(!plan.Nodes.TryGetValue(entry.Key,out input)||input.Recipe!=null||input.Import<=0)
                    throw new ArgumentException("请指定产线的外接原料","supplyPerMinute");
                if(entry.Value<0 || double.IsNaN(entry.Value) || double.IsInfinity(entry.Value))
                    throw new ArgumentOutOfRangeException("supplyPerMinute");
            }
        }

        // Search gate only. Keep the same material routing and observation
        // window as ForecastSupply, but do not build a per-device report.
        internal bool PassSupply(SupplyChain plan, Stock stock, IDictionary<int,double> feed,
            Func<bool> stop, int id, double rate)
        {
            CheckSupply(plan,feed);
            const int seconds = 6 * 60 * 60;
            var sample = SimulateFlow(plan,stock,stop,true,seconds,false,feed,false,seconds/2,null,true);
            if(!AutoPlan.Safe(sample) || !(PlantBalance.At(sample.Rate,id)>=rate*FlowResult.Target))return false;
            if(!plan.NeedsSorterTrial || feed.Count==0)return true;
            // A shared ingredient may take a different path at saturation.
            // Before accepting a re-packed sorter-limited row, require the
            // same late-window throughput with the source caps removed.
            var full=SimulateFlow(plan,stock,stop,true,seconds,false,
                new Dictionary<int,double>(),false,seconds/2,null,true);
            return AutoPlan.Safe(full) && PlantBalance.At(full.Rate,id)>=rate*FlowResult.Target;
        }

        static bool SameContents(Buffer[] cells, double[] previous)
        {
            for (int i = 0; i < cells.Length; i++)
                if (cells[i].Qty != previous[i]) return false;
            return true;
        }

        static double Change(Buffer[] cells, double[] before)
        {
            double most=0;
            for(int i=0;i<cells.Length;i++)most=Math.Max(most,Math.Abs(cells[i].Qty-before[i]));
            return most;
        }

        // Rounding alone moves a balanced store by some 1e-12 a second, so half
        // of the trials never repeat exactly. Two spans in a row must stay
        // within Still, and the second may not grow: a loop that slowly runs
        // dry, or a store that slowly fills, moves thousands of times more.
        const int StillSpan=1024;
        const double Still=1e-8;
        sealed class Calm
        {
            double[] mark;
            double last=double.PositiveInfinity;
            internal bool Check(Buffer[] cells, double[] previous)
            {
                double moved=mark==null?double.PositiveInfinity:Change(cells,mark);
                bool calm=moved<=Still && last<=Still && moved<=2*last+Still/100 && Change(cells,previous)<=Still/10;
                if(mark==null)mark=new double[cells.Length];
                for(int i=0;i<cells.Length;i++)mark[i]=cells[i].Qty;
                last=moved;
                return calm;
            }
        }

        static double Ship(Buffer tank, double reserved, double maximum)
        {
            double shipped = Math.Min(Math.Max(0, tank.Qty - reserved), maximum);
            tank.Qty -= shipped;
            return shipped;
        }

        // Replay uses the same timing model that accepted this layout.
        internal bool TimeWholeBatches;

        FlowResult SimulateFlow(SupplyChain plan, Stock inventory, Func<bool> cancel, bool inspect,
            int duration, bool rejectBlocked, IDictionary<int, double> supplyPerMinute, bool limitExports = false, int sampleSeconds = 0,
            IDictionary<int,double> headRates = null, bool passOnly = false, DeliveryReplay replay = null, bool omitLoads = false,
            int firstDeadline = 0, bool coldStart = false, bool shelvesFirst = false)
        {
            if(!coldStart&&Modular&&Trial!=null)return Trial;
            if(IsFractionator)return ForecastFraction(inventory,cancel);
            if(refining!=null)plan=refining;
            var result = new FlowResult();
            bool collectLoads=inspect && !passOnly && !omitLoads;
            var map = collectLoads ? new Dictionary<int, Buffer>() : null;
            var buffers = new List<Buffer>();
            var links = new List<FeedLink>();
            CourierTrip courier = null;
            var plants = new List<Plant>();
            var joins = new Dictionary<int, Buffer>();
            var byproductSinks = new Dictionary<int, Buffer>();
            // A mall fills finite bins. Keep their contents in the physical
            // buffers so a full product stops competing for shared inputs.
            bool refill = IntegratedMall && Shelf.Count>0;
            var bins = new List<Buffer>();
            Func<int, Buffer> vent = id =>
            {
                Buffer drainTarget;
                if (!byproductSinks.TryGetValue(id, out drainTarget))
                {
                    drainTarget = new Buffer
                    {
                        Id = id,
                        Room = double.PositiveInfinity,
                        Rate = double.PositiveInfinity
                    };
                    byproductSinks[id] = drainTarget;
                }

                return drainTarget;
            };
            Func<int, double, double, Buffer> add = (id, room, rate) =>
            {
                var b = new Buffer
                {
                    Id = id,
                    Room = room,
                    Rate = rate
                };
                buffers.Add(b);
                return b;
            };
            foreach (var stage in plan.Active)
            {
                // Final outlets drain every second. Their shared tally is not an extra
                // belt: each physical output track already has its own throughput limit.
                double room = stage.IsFinal ? double.PositiveInfinity : Math.Max(30, stage.Input);
                // Downstream modules withdraw only their requested exports.
                // A finite receiving buffer lets an overfed branch back up
                // instead of discarding the stock needed by its neighbours.
                if(limitExports && stage.IsFinal)room=Math.Max(1,stage.Rate/60);
                var tank = add(stage.Id, room, 1e6);
                joins.Add(stage.Id, tank);
                tank.Source = stage.Recipe == null;
                double supply;
                if(tank.Source && supplyPerMinute!=null && supplyPerMinute.TryGetValue(stage.Id,out supply))
                    tank.Rate = supply / 60;
            }

            var machines = plan.Steps.GroupBy(n => n.Recipe.Id).ToDictionary(g => g.Key, g => g.First());
            for (int page = 0; page < Layouts.Pages.Count; page++)
            {
                var parts = Layouts.Pages[page].buildings;
                var pageDemand = new Dictionary<int, double>();
                foreach (var part in parts.Where(b => b.recipeId > 0))
                {
                    Need stage;
                    if (!machines.TryGetValue(part.recipeId, out stage))
                        continue;
                    double ticks = plan.Data.Machines[stage.Recipe.Type].First(u => u.Id == part.itemId).Speed * 60 * stage.Speed * stage.Rate / (stage.Recipe.Ticks * Capacity[stage.Id]);
                    for (int j = 0; j < stage.Recipe.In.Length; j++)
                        Plan.Add(pageDemand, stage.Recipe.In[j], ticks * stage.Recipe.Qty[j]);
                }

                var lines = new Dictionary<int, Buffer>();
                var rank = new Dictionary<int, int>();
                var arrival = new Dictionary<int,int>();
                var makers = new Dictionary<int, Plant>();
                var stationStacks = new Dictionary<Buffer, int>();
                var depots = parts.Where(b => b.itemId == GameIds.Dispenser && b.inputObj != null).ToDictionary(b => b.inputObj.index);
                var incoming = new HashSet<int>(parts.Where(b => Stock.IsBelt(b.itemId) && b.outputObj != null)
                    .Select(b => b.outputObj.index));
                var taps = parts.Where(b => Stock.IsArm(b.itemId)).ToList();
                var injections = taps.Where(a => Stock.IsBelt(a.outputObj.itemId)).ToLookup(a => a.outputObj.index);
                foreach (var cell in parts.Where(b => Stock.IsBelt(b.itemId) && !incoming.Contains(b.index)))
                {
                    var track = add(0, 0, 30);
                    track.Start = cell.index;
                    bool supplied = false;
                    int discharge = 0, spill = 0, layers = 4;
                    double secondsToTap=0;
                    double entrySum=0;
                    int entries=0;
                    for (var piece = cell; piece != null && Stock.IsBelt(piece.itemId) && !lines.ContainsKey(piece.index); piece = piece.outputObj)
                    {
                        if ((Single || refill) && (piece.outputObj == null || Layout.Tower(piece.outputObj.itemId)))
                        {
                            Discharge.TryGetValue(piece.index, out discharge);
                            SideOutlets.TryGetValue(piece.index, out spill);
                        }

                        lines[piece.index] = track;
                        rank[piece.index] = (int)track.Room / 3;
                        // Capacity and arrival follow the length of the run,
                        // not the number of foundations. Two 1.5-cell edges
                        // carry the same nine slots as three ordinary edges.
                        if(coldStart){
                            // With several producers on one run, travel starts
                            // at their drop points, not the head of the belt.
                            foreach(var injector in injections[piece.index]){
                                entries++;
                                entrySum+=secondsToTap;
                            }
                            double distanceTime=secondsToTap-(entries>0?entrySum/entries:0);
                            arrival[piece.index]=(int)Math.Round(distanceTime);
                        }else if (Single || refill)
                            arrival[piece.index] = (int)Math.Ceiling(secondsToTap - 1e-8);
                        var next = piece.outputObj;
                        double distance = 1;
                        if (next != null && Stock.IsBelt(next.itemId))
                        {
                            double dx = next.localOffset_x - piece.localOffset_x;
                            double dy = next.localOffset_y - piece.localOffset_y;
                            distance = Math.Sqrt(dx * dx + dy * dy);
                            secondsToTap += distance * 180 / ArmTransport.Belt(piece.itemId);
                        }
                        track.Room += 3 * distance;
                        foreach (var arm in injections[piece.index])
                        {
                            supplied = true;
                            layers = Math.Min(layers, ArmTransport.Layers(inventory, arm.itemId));
                        }

                        track.Rate = Math.Min(track.Rate, ArmTransport.Belt(piece.itemId) / 60);
                    }

                    if (supplied)
                    {
                        track.Rate *= layers;
                        track.Room *= layers;
                    }
                    else if (cell.inputObj != null && Layout.Tower(cell.inputObj.itemId) && cell.inputObj.parameters != null && cell.inputObj.parameters.Length > 328)
                    {
                        int piler = Math.Max(1, Math.Min(4, cell.inputObj.parameters[328]));
                        if (piler > 1)
                        {
                            track.Rate *= piler;
                            track.Room *= piler;
                            stationStacks[track] = piler;
                        }
                    }

                    if (spill != 0)
                    {
                        track.Id = spill;
                        links.Add(new FeedLink { From = track, To = vent(spill), Drain = true, Rank = 10000 });
                    }

                    if (inspect && cell.parameters.Length > 0)
                        track.Id = cell.parameters[0];
                    if (Single||refill)
                        track.Room = Math.Max(track.Room, track.Rate);
                    if (discharge > 0)
                    {
                        track.Id = discharge;
                        links.Add(new FeedLink { From = track, To = joins[discharge], Drain = true, Rank = 10000 });
                    }

                    if (!supplied &&
                        (!Single || cell.inputObj == null || Layout.Tower(cell.inputObj.itemId)) &&
                        cell.parameters != null &&
                        cell.parameters.Length > 0 &&
                        joins.ContainsKey(cell.parameters[0]))
                    {
                        var source = joins[cell.parameters[0]];
                        track.Id = source.Id;
                        // A local delivery limit belongs to the inlet transfer,
                        // not the belt itself or the other inlets of this material.
                        double speed = track.Rate, head;
                        if (source.Source && headRates != null && headRates.TryGetValue(cell.index,out head))
                            speed = Math.Min(speed, head / 60);
                        links.Add(new FeedLink { From = source, To = track, Speed = speed, Share = PlantBalance.At(pageDemand, source.Id), Rank = -5, Wait = 1 });
                    }
                }

                // Port belts point at the device, not at a belt on the far side.
                // Only a belt leaving a station inherits its configured stack.
                // Piler and merge capacity on the receiving side follows the
                // actual belt graph below, even without station stack research.
                var devices = parts.Where(x => x.itemId == GameIds.Splitter || x.itemId == GameIds.Piler).OrderByDescending(x => x.itemId).ToArray();
                var inPorts=parts.Where(x=>x.outputObj!=null&&lines.ContainsKey(x.index)).ToLookup(x=>x.outputObj);
                var outPorts=parts.Where(x=>x.inputObj!=null&&lines.ContainsKey(x.index)).ToLookup(x=>x.inputObj);
                bool propagated = true;
                while (propagated)
                {
                    propagated = false;
                    foreach (var device in devices)
                    {
                        if (device.itemId != GameIds.Splitter)
                            continue;
                        var ins = inPorts[device].Select(x => lines[x.index]).ToArray();
                        var outs = outPorts[device].Select(x => lines[x.index]).ToArray();
                        int sf;
                        if (ins.Length == 1 && stationStacks.TryGetValue(ins[0], out sf) && sf > 1)
                        {
                            foreach (var o in outs)
                            {
                                if (stationStacks.ContainsKey(o))
                                    continue;
                                stationStacks[o] = sf;
                                o.Rate *= sf;
                                o.Room = Math.Max(o.Room, o.Rate);
                                propagated = true;
                            }
                        }
                    }
                }
                // Compute stack capacity in graph order, independently of
                // blueprint indices. Piling one lane alone cannot increase
                // supply. A merge needs two independently packed inputs.
                var packed=new Dictionary<Buffer,int>();
                bool changed=true;
                while(changed){
                    changed=false;
                    foreach(var device in devices){
                        var ins=inPorts[device].Select(x=>lines[x.index]).ToArray();
                        var outs=outPorts[device].Select(x=>lines[x.index]).ToArray();
                        // A binary fan-out after a packed merge needs half the
                        // inlet capacity on each leg. Each final leg returns
                        // to a one-belt rating, even when cargo remains stacked.
                        int packedIn;
                        if (device.itemId == GameIds.Splitter && ins.Length == 1 && outs.Length == 2 &&
                            packed.TryGetValue(ins[0], out packedIn))
                        {
                            foreach (var output in outs)
                            {
                                if (packed.ContainsKey(output)) continue;
                                int share = Math.Max(1, packedIn / 2);
                                packed[output] = share;
                                output.Rate *= share;
                                output.Room = Math.Max(output.Room, output.Rate);
                                changed = true;
                            }
                        }
                        if(outs.Length!=1||packed.ContainsKey(outs[0]))continue;
                        int layers;
                        if(device.itemId==GameIds.Piler&&ins.Length==1){
                            int before;
                            if(!packed.TryGetValue(ins[0],out before))before=1;
                            layers=Math.Min(4,before*2);
                            // A second-level piler is fed by the preceding merge.
                            if(before==1 && ins[0].Start>=0 && parts[ins[0].Start].inputObj!=null &&
                               parts[ins[0].Start].inputObj.itemId==GameIds.Splitter)continue;
                            outs[0].Rate*=before;
                        }else if(device.itemId==GameIds.Splitter&&ins.Length==2&&ins.All(packed.ContainsKey)){
                            layers=ins.Min(b=>packed[b]);outs[0].Rate*=layers;
                        }else continue;
                        packed[outs[0]]=layers;
                        outs[0].Room=Math.Max(outs[0].Room,outs[0].Rate);
                        changed=true;
                    }
                }
                // CargoTraffic takes from the rear of the inlet and fills the
                // outlet, whatever else happens, until 10000 are in the tank.
                foreach (var tank in parts.Where(x => x.itemId == GameIds.StorageTank))
                {
                    var from = lines[inPorts[tank].Single().index]; var to = lines[outPorts[tank].Single().index];
                    var held = add(0, 10000, 1e6);
                    links.Add(new FeedLink { From = from, To = held, Speed = from.Rate, Rank = 7999 });
                    links.Add(new FeedLink { From = held, To = to, Speed = to.Rate, Rank = 8000 });
                }
                foreach (var device in devices)
                {
                    var inputLanes = inPorts[device]
                        .OrderByDescending(x => device.itemId == GameIds.Splitter &&
                        device.parameters != null &&
                        x.outputToSlot >= 0 &&
                        x.outputToSlot < device.parameters.Length &&
                        device.parameters[x.outputToSlot] == 1)
                        .Select(x => lines[x.index]).ToArray();
                    var outputLanes = outPorts[device].Select(x => lines[x.index]).ToArray();
                    if (inputLanes.Length == 0 || outputLanes.Length == 0)
                        throw new InvalidOperationException("分流或集装端口缺少接线");
                    if (device.itemId == GameIds.Piler)
                    {
                        links.Add(new FeedLink { From = inputLanes[0], To = outputLanes[0], Speed = Math.Min(inputLanes[0].Rate, outputLanes[0].Rate), Rank = 8000 });
                    }
                    else if (inputLanes.Length == 2 && outputLanes.Length == 1)
                    {
                        outputLanes[0].Room = Math.Max(outputLanes[0].Room, outputLanes[0].Rate);
                        foreach (var lane in inputLanes)
                            links.Add(new FeedLink { From = lane, To = outputLanes[0], Speed = lane.Rate, Rank = 9000 });
                    }
                    else if (inputLanes.Length == 1 && outputLanes.Length == 2)
                    {
                        if(refining!=null&&device.parameters[0]==1){
                            // North is the return port in splitter coordinates,
                            // also after rotations. Seed once, fill the return
                            // belt first, and measure only the overflow outlet.
                            var back=lines[outPorts[device].Single(x=>x.inputFromSlot==0).index];
                            var surplus=outputLanes.Single(x=>x!=back);
                            var f=plan.Nodes[SpecialProduct].Recipe;
                            int i=Array.FindIndex(f.In,id=>f.Out.Contains(id));
                            back.Id=f.In[i];back.Qty=f.Qty[i];
                            links.Add(new FeedLink{From=inputLanes[0],To=back,Speed=back.Rate,Rank=9000});
                            links.Add(new FeedLink{From=inputLanes[0],To=surplus,Speed=surplus.Rate,Rank=9001});
                            continue;
                        }
                        // Divide available goods evenly. If either side backs up,
                        // let the open side take the remainder up to the inlet limit.
                        links.Add(new FeedLink { From = inputLanes[0], To = outputLanes[0], Speed = outputLanes[0].Rate, Half = true, Rank = 9000 });
                        links.Add(new FeedLink { From = inputLanes[0], To = outputLanes[1], Speed = outputLanes[1].Rate, Rank = 9001 });
                        links.Add(new FeedLink { From = inputLanes[0], To = outputLanes[0], Speed = outputLanes[0].Rate, Rank = 9002 });
                    }
                    else
                        throw new InvalidOperationException("分流方向异常");
                }

                int availableBots=replay==null?int.MaxValue:replay.Couriers;
            foreach (var piece in parts.Where(b => b.itemId == GameIds.SmallStorage && b.parameters.Length >= 11))
                {
                    int id = piece.parameters[10];
                    if (piece.localOffset_z > 1)
                        continue;
                    bool sideBin = taps.Any(a => a.outputObj == piece &&
                        a.inputObj.recipeId > 0 &&
                        machines.ContainsKey(a.inputObj.recipeId) &&
                        machines[a.inputObj.recipeId].Id != id);
                    if (!joins.ContainsKey(id) && !sideBin)
                        continue;
                    BlueprintBuilding depot;
                    bool enabled = depots.TryGetValue(piece.index, out depot);
                    bool demand = enabled && depot.parameters[1] == 2;
                    var box = add(id, Math.Max(1, 30 - piece.parameters[0]) * inventory.Stack(id), 1e6);
                    lines[piece.index] = box;
                    // Never short-circuit a physical flight via the virtual
                    // cross-page inventory or an unlimited external source.
                    if (enabled && (Single && !IntegratedMall || IntegratedMall && HasMixedPorts)){
                    if(HasMixedPorts){
                        BoxSupply flight;
                        if(!demand || !BoxSupplies.TryGetValue(id,out flight))
                            throw new System.IO.InvalidDataException("需求箱缺少配送计划");
                        int robots=Math.Min(flight.Count,availableBots);
                            availableBots-=robots;
                        links.Add(new FeedLink{From=joins[id],To=box,Speed=flight.PerSecond*robots/flight.Count,
                            Share=PlantBalance.At(pageDemand,id),Wait=flight.Delay,Rank=0});
                    }
                    continue;
                }
                    if(refill && !sideBin && Shelf.ContainsKey(id)){
                        // Storage stacks link down via inputObj. The lower
                        // box has no corresponding outputObj reference.
                        foreach(var upper in parts.Where(b=>b.itemId==GameIds.SmallStorage &&
                            b.localOffset_z>1 && b.localOffset_x==piece.localOffset_x &&
                            b.localOffset_y==piece.localOffset_y && b.parameters!=null && b.parameters.Length>=40))
                            box.Room+=Math.Max(1,30-upper.parameters[0])*inventory.Stack(id);
                        bins.Add(box);continue;
                    }
                    if (sideBin)
                    {
                        links.Add(new FeedLink { From = box, To = vent(id), Drain = true, Rank = 10000 });
                    }
                    else if (demand)
                    {
                        double per = Math.Max(.1, inventory.CourierSpeed) * Math.Max(1, inventory.Carry) / 60.0;
                        double load=DepotLoad(parts,inventory,id,plan.Nodes[id].Input,taps.Where(a=>a.inputObj==piece).ToList());
                        int number = Dispatch.Contains(id) ? 3 : Math.Min(10, Math.Max(inventory.Startup(false), (int)Math.Ceiling(load / (60 * per))));
                        links.Add(new FeedLink { From = joins[id], To = box, Speed = per * number, Share = PlantBalance.At(pageDemand, id), Wait = (int)Math.Ceiling(30 / Math.Max(.1, inventory.CourierSpeed)), Rank = 0 });
                    }
                    else if (Units.ContainsKey(id))
                    {
                        double rate = 1e6;
                        var arms = taps.Where(a => a.inputObj == piece).ToList();
                        if (arms.Count > 0)
                            rate = arms.Sum(a => ArmTransport.Rate(inventory, a) / 60);
                        // A continuously supplied mall has finite output
                        // buffers. Withdraw at the requested rate instead of
                        // emptying the fastest box every frame.
                        if(IntegratedMall && plan.Nodes[id].IsFinal)
                            rate=Math.Min(rate,plan.Nodes[id].Final/60/parts.Count(t=>t.itemId==GameIds.SmallStorage&&
                                t.localOffset_z<1&&t.parameters!=null&&t.parameters.Length>10&&t.parameters[10]==id));
                        links.Add(new FeedLink { From = box, To = joins[id], Speed = rate, Rank = 100 });
                    }
                }

                if (Single && !IntegratedMall && !HasMixedPorts && (depots.Count != 0 || Couriers > 0))
                    courier = PrepareCourier(parts, lines, inventory, plan, replay == null ? int.MaxValue : replay.Couriers);

                foreach (var piece in parts.Where(b => b.recipeId > 0))
                {
                    Need stage;
                    if (!machines.TryGetValue(piece.recipeId, out stage))
                        continue;
                    var recipe = stage.Recipe;
                    double speed = plan.Data.Machines[recipe.Type].First(x => x.Id == piece.itemId).Speed;
                    var plant = new Plant
                    {
                        Index = piece.index,
                        Item = stage,
                        WholeBatches = coldStart,
                        InputLoss = supplyPerMinute==null || passOnly ? null : new double[recipe.In.Length],
                        Yield = recipe.Amount(stage.Id) * stage.Gain,
                        Cycles = 60 * speed * stage.Speed / recipe.Ticks,
                        Output = add(stage.Id, Math.Max(10, 4 * recipe.Amount(stage.Id)), 1e6),
                        Input = recipe.In.Select((id, j) => add(id, Math.Max(8, 4 * recipe.Qty[j]), 1e6)).ToArray()
                    };
                    int other = recipe.Out.FirstOrDefault(id => id != stage.Id);
                    if (other > 0)
                    {
                        plant.SideYield = stage.Gain * recipe.Amount(other);
                        plant.Side = add(other, Math.Max(10, 4 * plant.SideYield), 1e6);
                    }

                    makers[piece.index] = plant;
                    plants.Add(plant);
                }

                foreach (var piece in parts.Where(b => b.recipeId > 0 && b.inputObj != null && b.inputObj.recipeId == b.recipeId))
                {
                    Plant parent, top;
                    if (makers.TryGetValue(piece.inputObj.index, out parent) && makers.TryGetValue(piece.index, out top))
                    {
                        top.Input = parent.Input;
                        top.Output = parent.Output;
                        top.Side = parent.Side;
                    }
                }

                foreach (var arm in taps)
                {
                    if (arm.inputObj.itemId == GameIds.SmallStorage &&
                        Stock.IsBelt(arm.outputObj.itemId) &&
                        !depots.ContainsKey(arm.inputObj.index))
                        continue;
                    Buffer fromBuffer, toBuffer;
                    Plant plant;
                    if (makers.TryGetValue(arm.inputObj.index, out plant))
                    {
                        fromBuffer = plant.Output.Id == arm.filterId ? plant.Output : plant.Side;
                        if (fromBuffer == null)
                            continue;
                    }
                    else if (!lines.TryGetValue(arm.inputObj.index, out fromBuffer))
                        continue;
                    if (makers.TryGetValue(arm.outputObj.index, out plant))
                        toBuffer = plant.Input.FirstOrDefault(x => x.Id == arm.filterId);
                    else if (!lines.TryGetValue(arm.outputObj.index, out toBuffer))
                        continue;
                    if (toBuffer == null || fromBuffer.Id != 0 && fromBuffer.Id != arm.filterId || toBuffer.Id != 0 && toBuffer.Id != arm.filterId)
                        continue;
                    int position;
                    rank.TryGetValue(arm.inputObj.index, out position);
                    if (inspect)
                    {
                        if (fromBuffer.Id == 0)
                            fromBuffer.Id = arm.filterId;
                        if (toBuffer.Id == 0)
                            toBuffer.Id = arm.filterId;
                    }

                    int wait=position/6;
                    int transit=0;
                    if ((Single || refill) && arrival.TryGetValue(arm.inputObj.index, out wait)){
                        if(coldStart && wait>0){
                            transit=wait;
                            if(fromBuffer.Arrivals==null||fromBuffer.Arrivals.Length<=wait)
                                fromBuffer.Arrivals=new double[wait+1];
                        }
                        else wait++;
                    }
                    links.Add(new FeedLink { Index = arm.index, From = fromBuffer, To = toBuffer, Speed = ArmTransport.Rate(inventory, arm) / 60, Rank = 1 + position, Wait = wait, Transit = transit });
                }

                if (inspect)
                {
                    if(collectLoads)
                        foreach (var pair in lines) map[pair.Key] = pair.Value;
                    bool again = true;
                    while (again)
                    {
                        again = false;
                        foreach (var link in links)
                        {
                            if (link.From.Id > 0 && link.To.Id == 0)
                            {
                                link.To.Id = link.From.Id;
                                again = true;
                            }

                            if (link.To.Id > 0 && link.From.Id == 0)
                            {
                                link.From.Id = link.To.Id;
                                again = true;
                            }
                        }
                    }
                }
            }

            result.Nodes = plants.Count;
            var borrowers = plan.Active.Where(stage => stage.Borrow > 0).ToArray();
            var sink = plan.Steps.Where(n => n.IsFinal).ToList();
            var shared = links.Where(l => joins.Values.Contains(l.From) && !l.From.Source).GroupBy(l => l.From).Where(g => g.Count() > 1).ToArray();
            foreach (var group in shared)
            {
                double desired = plan.Nodes[group.Key.Id].Input / 60, all = group.Sum(l => l.Share);
                if (all > 1e-9)
                    foreach (var link in group)
                        link.Speed = Math.Min(link.Speed, desired * link.Share / all);
            }

            bool turns=ByTurns(inventory);
            if(refill&&turns){
                // Of the sorters that wait at one machine the one that comes first
                // takes the product (FactorySystem.GameTickInserters goes by their
                // numbers, PlanetFactory.PickFrom hands out one piece). The numbers
                // depend on the order of building, so either may win every time: with
                // a belt to the next recipe, all 58 stations of a quarter of an hour
                // went there and none to the shelf. Forecast runs both orders.
                var handed=new HashSet<Buffer>(plants.Where(p=>p.Item.IsFinal&&p.Item.Input>0).Select(p=>p.Output));
                foreach(var link in links)
                    if(handed.Contains(link.From)&&bins.Contains(link.To))link.Rank=shelvesFirst?0:9999;
            }
            var ordered = links.OrderBy(x => x.Rank).ToArray();
            if(refill&&!turns){
                // An assembler can stock a building and feed an upgrade on
                // the same tick. Iteration order must not make the shelf
                // take every fractional cycle until it fills (e.g. Tesla towers).
                foreach(var plant in plants.Where(p=>p.Item.IsFinal&&p.Item.Input>0)){
                    var outlets=ordered.Where(link=>link.From==plant.Output).ToArray();
                    if(outlets.Length==2)outlets[0].OtherOutput=outlets[1];
                }
            }
            foreach (var stage in sink)
            {
                result.Made[stage.Id] = result.Rate[stage.Id] = 0;
                result.Upper[stage.Id] = Capacity[stage.Id];
            }

            // Long shared belts fill their upstream machine buffers first. Measure a
            // complete minute after warm-up. First arrival still uses the entire run.
            if (Single && plan.Stages > 2)
                result.Seconds = Math.Min(1800, Math.Max(360, 150 * plan.Stages));
            if(refining!=null)result.Seconds=720;
            if(IntegratedMall)result.Seconds=Math.Min(7200,Math.Max(1800,600000/Math.Max(1,plants.Count)));
            // Finite bins stop as soon as the last order is filled. A long
            // verification run may need more time than the preview budget.
            if(refill&&duration>result.Seconds)result.Seconds=Math.Min(duration,21600);
            if(duration>result.Seconds&&!refill&&(refining==null||supplyPerMinute!=null))result.Seconds=Math.Min(duration,supplyPerMinute==null?3600:86400);
            int window = supplyPerMinute!=null && result.Seconds>3600 ? 600 : result.Seconds > 360 ? 180 : 60;
            if(supplyPerMinute!=null && sampleSeconds>0){
                if(sampleSeconds>result.Seconds)throw new ArgumentOutOfRangeException("sampleSeconds");
                window=sampleSeconds;
            }
            int measureFrom = result.Seconds - window, mainStops = 0;
            var cells = buffers.ToArray();
            // Where several take from one belt, each waits for what has come as far
            // as its own place, less what others took on the way. On slow belts
            // hundreds of motors and turbines were under way in the game's own
            // code, and without them a shop was forecast 3.5 minutes too early.
            var stops=new List<KeyValuePair<Buffer,BeltStop[]>>();
            if(coldStart)foreach(var track in ordered.Where(x=>x.From.Arrivals!=null).GroupBy(x=>x.From)){
                if(track.Count()==1)continue;
                // Whatever takes the rest stands at the end of the belt.
                int end=track.Max(x=>x.Transit),before=0;
                BeltStop last=null;
                var line=new List<BeltStop>();
                foreach(var place in track.GroupBy(x=>x.Index<0?end:x.Transit).OrderBy(g=>g.Key)){
                    var stop=new BeltStop{Before=last,Travel=place.Key-before};
                    if(last!=null)last.Passed=new double[stop.Travel+1];
                    foreach(var link in place){link.Stop=stop;link.Transit=0;}
                    line.Add(stop);last=stop;before=place.Key;
                }
                stops.Add(new KeyValuePair<Buffer,BeltStop[]>(track.Key,line.ToArray()));
            }
            var travelling = cells.Where(b=>b.Arrivals!=null).ToArray();
            var units = plants.ToArray();
            // Sent is only read on withdrawal. Source.Sent is also observed
            // by the timed delivery replay before the next reset.
            foreach(var link in ordered)link.From.Sends=true;
            var reset=cells.Where(b=>b.Sends||b.Source).ToArray();
            var meters=new OutletMeter[refill || passOnly && sink.Count==1 ? 0 : sink.Count];
            for(int i=0;i<meters.Length;i++){
                var stage=sink[i];
                meters[i]=new OutletMeter{Item=stage.Id,Tank=joins[stage.Id],
                    Reserved=!IntegratedMall&&stage.Input>0?stage.Input/60:0,
                    Limit=limitExports?stage.Final/60:double.PositiveInfinity};
            }
            if(!passOnly){
                var first=new Dictionary<int,Plant>();
                foreach(var plant in units){
                    Plant lead;
                    if(!first.TryGetValue(plant.Item.Id,out lead))first.Add(plant.Item.Id,lead=plant);
                    plant.Total=lead;
                }
            }
            double toMinute=60.0/window;
            var terminal = passOnly && sink.Count == 1 ? sink[0] : null;
            var outlet = terminal == null ? null : joins[terminal.Id];
            double reserved = terminal != null && terminal.Input > 0 ? terminal.Input / 60 : 0;
            double rateSum = 0, increment = 0;
            // After all waits expire, quantities are the entire state of a
            // non-courier line. Sent resets each tick and vents are emptied.
            // Probe every 32 ticks. No epsilon here: tiny drift can starve a
            // tail. Calm looks at much longer spans instead. From then on every
            // later second is the same, and Replay adds up what is left.
            bool fixedInputs=omitLoads && !rejectBlocked && !passOnly && !refill && courier==null && replay==null &&
                byproductSinks.Count==0 && borrowers.Length==0;
            var afterLinks=fixedInputs ? new double[cells.Length] : null;
            var calm=fixedInputs ? new Calm() : null;
            var previous = (outlet != null && courier == null) || fixedInputs ? new double[cells.Length] : null;
            int lastWait = previous == null || ordered.Length == 0 ? 0 : ordered.Max(l => l.Wait);
            bool steady = false;
            if (replay != null) replay.Bind(joins);
            for (int second = 1; second <= result.Seconds; second++)
            {
                if ((second & 15) == 0 && cancel != null && cancel())
                    throw new OperationCanceledException();
                if (steady)
                {
                    if (second <= measureFrom) continue;
                    // A warm-up fixed point must run the first measured tick
                    // for main/side blockage. The decision needs only whether
                    // a stop occurred. Add each sample in original FP order.
                    if (second > measureFrom + 1)
                    {
                        rateSum += increment;
                        continue;
                    }
                }
                bool probe = previous != null && !steady && (second & 31) == 0 && second >= lastWait;
                if (probe)
                    for (int i = 0; i < cells.Length; i++) previous[i] = cells[i].Qty;
                // Read last tick's actual withdrawals before resetting Sent.
                if (replay != null) replay.Arrive(second);
                foreach (var buffer in reset)
                {
                    buffer.Sent = 0;
                    if (buffer.Source)
                        buffer.Qty = buffer.Room;
                }

                foreach (var stage in borrowers)
                {
                    var buffer = joins[stage.Id];
                    buffer.Qty = Math.Min(buffer.Room, buffer.Qty + stage.Borrow / 60);
                }

                foreach (var line in stops)
                    foreach (var stop in line.Value) stop.Reach(second, line.Key.Arrivals);

                bool measureLinks=collectLoads && second>measureFrom;
                foreach (var link in ordered)
                    if (second >= link.Wait)
                    {
                        double rate = link.Drain ? link.From.Rate : link.Speed;
                        // A pickup can only take units that had time to reach
                        // it. Subtract what upstream sorters already took.
                        if (link.Transit > 0)
                        {
                            var history = link.From.Arrivals;
                            double free = history[(second - link.Transit) % history.Length] - link.From.Taken;
                            if (free <= 0) continue;
                            rate = Math.Min(rate, free);
                        }
                        double there = link.From.Qty;
                        if (link.Stop != null)
                        {
                            there = Math.Min(there, link.Stop.Free(link.From.Taken));
                            if (there <= 0) continue;
                            rate = Math.Min(rate, there);
                        }
                        if (link.Half)
                            rate = Math.Min(rate, Math.Min(there, link.From.Rate - link.From.Sent) * .5);
                        if(link.OtherOutput!=null){
                            var other=link.OtherOutput;
                            double available=Math.Min(there,link.From.Rate-link.From.Sent);
                            double reserve=Math.Min(available*.5,Math.Min(other.Speed,other.To.Room-other.To.Qty));
                            rate=Math.Min(rate,available-Math.Max(0,reserve));
                        }
                        double sent = link.From.Move(link.To, rate);
                        if (link.Stop != null) link.Stop.Taken += sent;
                        if (measureLinks)
                        {
                            link.Flow += sent;
                            link.From.Flow += sent;
                        }
                    }

                foreach(var belt in travelling)
                    belt.Arrivals[second % belt.Arrivals.Length]=belt.Taken+belt.Qty;
                foreach (var line in stops)
                    foreach (var stop in line.Value)
                        if (stop.Passed != null) stop.Passed[second % stop.Passed.Length] = stop.Arrived - stop.Taken;
                if(probe && fixedInputs)
                    for(int i=0;i<cells.Length;i++)afterLinks[i]=cells[i].Qty;
                if (courier != null) courier.Tick(second);
                foreach (var plant in units)
                    AdvancePlant(plant, result, second, measureFrom, toMinute, ref mainStops, passOnly);

                // Only an irreversible side-output failure permits early exit.
                // An ordinary full buffer says nothing about final delivery.
                if(rejectBlocked && result.HasFatalStop){
                    PublishMeters(result,meters,units,!passOnly&&second>measureFrom);
                    result.Fulfilment=0;
                    result.Seconds=second;
                    return result;
                }

                if(byproductSinks.Count!=0)foreach (var side in byproductSinks)
                {
                    if (replay != null) replay.Export(second, side.Key, side.Value.Qty);
                    if (!passOnly && second > measureFrom)
                        Plan.Add(result.Vented, side.Key, side.Value.Qty * 60 / window);
                    side.Value.Qty = 0;
                }

                if(refill){
                    foreach(var item in sink)result.Made[item.Id]=0;
                    foreach(var bin in bins)result.Made[bin.Id]+=bin.Qty;
                    bool full=true;
                    foreach(var item in sink){
                        if(result.Made[item.Id]>=1-1e-7&&!result.First.ContainsKey(item.Id))
                            result.First[item.Id]=second;
                        if(result.Made[item.Id]+1e-6<Shelf[item.Id])full=false;
                    }
                    if(second==120||full&&second<120)
                        result.FirstTwoMinutes=new Dictionary<int,double>(result.Made);
                    if(full){result.Seconds=second;break;}
                    // Only an internal shelf layout trial sets this bound.
                    // A missed first arrival is irreversible. Never publish
                    // a partial forecast or shortcut the winning refill.
                    if(second==firstDeadline&&result.First.Count<sink.Count)return null;
                    continue;
                }
                if (outlet != null)
                {
                    double sent = Ship(outlet, reserved, double.PositiveInfinity);
                    if (second > measureFrom)
                    {
                        increment = sent * (60.0 / window);
                        rateSum += increment;
                    }
                    if (probe) steady = SameContents(cells,previous);
                    continue;
                }
                foreach (var meter in meters)
                {
                    double shipped=Ship(meter.Tank,meter.Reserved,meter.Limit);
                    if (replay != null) replay.Export(second, meter.Item, shipped);
                    meter.Made += shipped;
                    if (second > measureFrom)
                        meter.Rate += shipped * toMinute;
                    if (!meter.Started && meter.Made >= 1){
                        result.First[meter.Item]=second;
                        meter.Started=true;
                    }
                }
                if(probe && fixedInputs && (SameContents(cells,previous) ||
                    second%StillSpan==0 && calm.Check(cells,previous))){
                    if(second==result.Seconds)break;
                    for(int i=0;i<cells.Length;i++)cells[i].Qty=afterLinks[i];
                    Replay(units,meters,result,second,measureFrom,toMinute,ref mainStops,cancel);
                    break;
                }
            }

            if (outlet != null) result.Rate[terminal.Id] = rateSum;
            else PublishMeters(result,meters,units,!passOnly && result.Seconds>measureFrom);
            foreach (var stage in sink)
            {
                if(refill)result.Rate[stage.Id]=result.Made[stage.Id]*60/result.Seconds;
                double ratio = refill?result.Made[stage.Id]/Shelf[stage.Id]:result.Rate[stage.Id]/stage.Final;
                if (ratio < result.Fulfilment)
                {
                    result.Fulfilment = ratio;
                    result.Worst = stage.Id;
                }
            }

            if (passOnly)
            {
                result.FinishWindow(mainStops);
                return result;
            }
            if (collectLoads)
            {
                foreach (var entry in map)
                {
                    var buffer = entry.Value;
                    result.Load[entry.Key] = new LoadInfo(buffer.Id, buffer.Id == Drug &&
                        Coaters > 0 ? Bottles : buffer.Flow * 60 / window, buffer.Rate * 60, buffer.Start);
                }

                foreach (var arm in links.Where(u => u.Index >= 0))
                    result.Load[arm.Index] = new LoadInfo(arm.From.Id, arm.Flow * 60 / window, arm.Speed * 60, -1);
                foreach (var plant in plants)
                    result.Load[plant.Index] = new LoadInfo(plant.Item.Id, plant.Made * 60 / window, plant.Cycles * 60 * plant.Item.Recipe.Amount(plant.Item.Id) * plant.Item.Gain, -1);
            }

            if(refining!=null)result.Delivered[SpecialProduct]=result.Rate[SpecialProduct];
            if(supplyPerMinute!=null && collectLoads)
            {
                // A track is one reservoir, but each pickup sees only the
                // goods not taken farther upstream. Walk the actual links
                // (including a pickup on the very first tile) in belt order.
                var pieces=Layouts.Pages[0].buildings;
                var taken=new Dictionary<int,double>();
                foreach(var arm in links.Where(x=>x.Index>=0))
                    Plan.Add(taken,pieces[arm.Index].inputObj.index,result.Load[arm.Index].Rate);
                foreach(var inlet in links.Where(x=>x.From.Source && (supplyPerMinute.ContainsKey(x.From.Id) ||
                    headRates!=null && headRates.ContainsKey(x.To.Start))))
                {
                    int first=inlet.To.Start;
                    Buffer track;
                    if(!map.TryGetValue(first,out track)||track!=inlet.To)continue;
                    var cell=pieces[first];
                    if(!Stock.IsBelt(cell.itemId))continue;
                    double remaining=result.Load[first].Rate;
                    for(int i=0; i<pieces.Length && cell!=null && Stock.IsBelt(cell.itemId); i++,cell=cell.outputObj)
                    {
                        var load=result.Load[cell.index];
                        if(load.Line!=first)break;
                        load.Rate=remaining;
                        remaining=Math.Max(0,remaining-PlantBalance.At(taken,cell.index));
                    }
                }
            }
            if(supplyPerMinute!=null)
            {
                result.Starved=new Dictionary<int,int>();
                // Integral machine counts leave legitimate idle capacity. Only
                // report underfed machines on stages below the required rate.
                if(result.Fulfilment<FlowResult.Target)
                    foreach(var plant in plants)
                    {
                        if(PlantBalance.At(result.Delivered,plant.Item.Id)+1e-7>=plant.Item.Rate)continue;
                        double loss=plant.InputLoss.Max();
                        if(loss>1e-7)
                            result.Starved[plant.Index]=plant.Item.Recipe.In[Array.IndexOf(plant.InputLoss,loss)];
                    }
            }
            result.FinishWindow(mainStops);
            return result;
        }
    }
}
