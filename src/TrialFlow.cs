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
        public int Worst, Waiting, Blocked, SideBlocked;
        public readonly Dictionary<int, double> Vented = new Dictionary<int, double>();
        public readonly Dictionary<int, double> Made = new Dictionary<int, double>(), Rate = new Dictionary<int, double>(), Lost = new Dictionary<int, double>();
        public readonly Dictionary<int, int> First = new Dictionary<int, int>();
        public readonly Dictionary<int, double> Upper = new Dictionary<int, double>();
        public Dictionary<int, double> Delivered = new Dictionary<int, double>();
        public int Nodes;
        public readonly Dictionary<int, LoadInfo> Load = new Dictionary<int, LoadInfo>();
    }

    public sealed partial class ChainSheets
    {
        sealed class Buffer
        {
            public double Qty, Room, Rate, Sent, Flow;
            public int Start;
            public bool Source;
            public int Id;
            public double Move(Buffer destination, double limit)
            {
                double moved = Math.Max(0, Math.Min(Math.Min(limit, Qty), Math.Min(destination.Room - destination.Qty, Rate - Sent)));
                Qty -= moved;
                Sent += moved;
                destination.Qty += moved;
                return moved;
            }
        }

        sealed class FeedLink
        {
            public Buffer From, To;
            public double Speed, Share, Flow;
            public int Index = -1;
            public int Rank, Wait;
            public bool Half, Drain;
        }

        sealed class Plant
        {
            public Need Item;
            public Buffer[] Input;
            public Buffer Output, Side;
            public double SideYield;
            public double Cycles, Made;
            public int Index;
        }

        // A cycle produces both goods atomically. Bound the number of
        // completed cycles before withdrawing any of the input materials.
        static void AdvancePlant(Plant plant, FlowResult result, int second, int measureFrom, int window)
        {
            var recipe = plant.Item.Recipe;
            double possible = plant.Cycles;
            int missingItem = 0;
            for (int j = 0; j < plant.Input.Length; j++)
            {
                double inputCycles = plant.Input[j].Qty / recipe.Qty[j];
                if (inputCycles + 1e-8 < possible)
                {
                    possible = inputCycles;
                    missingItem = recipe.In[j];
                }
            }

            double yield = recipe.Amount(plant.Item.Id) * plant.Item.Gain;
            double room = (plant.Output.Room - plant.Output.Qty) / yield;
            if (plant.Side != null)
            {
                double spare = (plant.Side.Room - plant.Side.Qty) / plant.SideYield;
                if (spare + 1e-8 < Math.Min(possible, room))
                    result.SideBlocked++;
                room = Math.Min(room, spare);
            }

            if (room + 1e-8 < possible)
            {
                possible = Math.Max(0, room);
                result.Blocked++;
            }
            else if (missingItem > 0 && second > 60)
            {
                result.Waiting++;
                Plan.Add(result.Lost, missingItem, 1 - possible / plant.Cycles);
            }

            for (int j = 0; j < plant.Input.Length; j++)
                plant.Input[j].Qty = Math.Max(0, plant.Input[j].Qty - possible * recipe.Qty[j]);
            plant.Output.Qty += possible * yield;
            if (plant.Side != null)
                plant.Side.Qty += possible * plant.SideYield;
            if (second > measureFrom)
            {
                plant.Made += possible * yield;
                Plan.Add(result.Delivered, plant.Item.Id, possible * yield * (60.0 / window));
            }
        }

        public FlowResult Forecast(SupplyChain plan, Stock inventory, Func<bool> cancel = null, bool inspect = false)
        {
            var result = new FlowResult();
            var map = new Dictionary<int, Buffer>();
            var buffers = new List<Buffer>();
            var links = new List<FeedLink>();
            var plants = new List<Plant>();
            var joins = new Dictionary<int, Buffer>();
            var byproductSinks = new Dictionary<int, Buffer>();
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
                var tank = add(stage.Id, room, 1e6);
                joins.Add(stage.Id, tank);
                tank.Source = stage.Recipe == null;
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
                var makers = new Dictionary<int, Plant>();
                var stationStacks = new Dictionary<Buffer, int>();
                var depots = parts.Where(b => b.itemId == GameIds.Dispenser && b.inputObj != null).ToDictionary(b => b.inputObj.index);
                var incoming = new HashSet<int>(parts.Where(b => Stock.Belts.Contains(b.itemId) && b.outputObj != null)
                    .Select(b => b.outputObj.index));
                var taps = parts.Where(b => Stock.Arms.Contains(b.itemId)).ToList();
                var injections = taps.Where(a => Stock.Belts.Contains(a.outputObj.itemId)).ToLookup(a => a.outputObj.index);
                foreach (var cell in parts.Where(b => Stock.Belts.Contains(b.itemId) && !incoming.Contains(b.index)))
                {
                    var track = add(0, 0, 30);
                    track.Start = cell.index;
                    bool supplied = false;
                    int discharge = 0, spill = 0, layers = 4;
                    for (var piece = cell; piece != null && Stock.Belts.Contains(piece.itemId) && !lines.ContainsKey(piece.index); piece = piece.outputObj)
                    {
                        if (Single && (piece.outputObj == null || Layout.Tower(piece.outputObj.itemId)))
                        {
                            Discharge.TryGetValue(piece.index, out discharge);
                            SideOutlets.TryGetValue(piece.index, out spill);
                        }

                        lines[piece.index] = track;
                        rank[piece.index] = (int)track.Room / 3;
                        track.Room += 3;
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
                    if (Single)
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
                        links.Add(new FeedLink { From = source, To = track, Speed = track.Rate, Share = PlantBalance.At(pageDemand, source.Id), Rank = -5, Wait = 1 });
                    }
                }

                // Port belts point at the device, not at a belt on the far side.
                // Keep each input's own speed. Only the last shared lane, downstream
                // of TWO pilers, can carry two cargo units per slot in this estimate.
                // Propagate station output stacking through downstream splitters.
                var devices = parts.Where(x => x.itemId == GameIds.Splitter || x.itemId == GameIds.Piler).OrderByDescending(x => x.itemId).ToArray();
                bool propagated = true;
                while (propagated)
                {
                    propagated = false;
                    foreach (var device in devices)
                    {
                        if (device.itemId != GameIds.Splitter)
                            continue;
                        var ins = parts.Where(x => x.outputObj == device && lines.ContainsKey(x.index)).Select(x => lines[x.index]).ToArray();
                        var outs = parts.Where(x => x.inputObj == device && lines.ContainsKey(x.index)).Select(x => lines[x.index]).ToArray();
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
                var stacked = new HashSet<Buffer>();
                foreach (var device in devices)
                {
                    var inputLanes = parts.Where(x => x.outputObj == device &&
                        lines.ContainsKey(x.index))
                        .OrderByDescending(x => device.itemId == GameIds.Splitter &&
                        device.parameters != null &&
                        x.outputToSlot >= 0 &&
                        x.outputToSlot < device.parameters.Length &&
                        device.parameters[x.outputToSlot] == 1)
                        .Select(x => lines[x.index]).ToArray();
                    var outputLanes = parts.Where(x => x.inputObj == device && lines.ContainsKey(x.index)).Select(x => lines[x.index]).ToArray();
                    if (inputLanes.Length == 0 || outputLanes.Length == 0)
                        throw new InvalidOperationException("分流或集装端口缺少接线");
                    if (device.itemId == GameIds.Piler)
                    {
                        stacked.Add(outputLanes[0]);
                        links.Add(new FeedLink { From = inputLanes[0], To = outputLanes[0], Speed = Math.Min(inputLanes[0].Rate, outputLanes[0].Rate), Rank = 8000 });
                    }
                    else if (inputLanes.Length == 2 && outputLanes.Length == 1)
                    {
                        if (inputLanes.All(stacked.Contains))
                            outputLanes[0].Rate *= 2;
                        outputLanes[0].Room = Math.Max(outputLanes[0].Room, outputLanes[0].Rate);
                        foreach (var lane in inputLanes)
                            links.Add(new FeedLink { From = lane, To = outputLanes[0], Speed = lane.Rate, Rank = 9000 });
                    }
                    else if (inputLanes.Length == 1 && outputLanes.Length == 2)
                    {
                        // Divide available goods evenly. If either side backs up,
                        // let the open side take the remainder up to the inlet limit.
                        links.Add(new FeedLink { From = inputLanes[0], To = outputLanes[0], Speed = outputLanes[0].Rate, Half = true, Rank = 9000 });
                        links.Add(new FeedLink { From = inputLanes[0], To = outputLanes[1], Speed = outputLanes[1].Rate, Rank = 9001 });
                        links.Add(new FeedLink { From = inputLanes[0], To = outputLanes[0], Speed = outputLanes[0].Rate, Rank = 9002 });
                    }
                    else
                        throw new InvalidOperationException("分流方向异常");
                }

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
                    if (sideBin)
                    {
                        links.Add(new FeedLink { From = box, To = vent(id), Drain = true, Rank = 10000 });
                    }
                    else if (demand)
                    {
                        double per = Math.Max(.1, inventory.CourierSpeed) * Math.Max(1, inventory.Carry) / 60.0;
                        int number = Dispatch.Contains(id) ? 3 : Math.Min(10, Math.Max(inventory.Startup(false), (int)Math.Ceiling(plan.Nodes[id].Input / (60 * per))));
                        links.Add(new FeedLink { From = joins[id], To = box, Speed = per * number, Share = PlantBalance.At(pageDemand, id), Wait = (int)Math.Ceiling(30 / Math.Max(.1, inventory.CourierSpeed)), Rank = 0 });
                    }
                    else if (Units.ContainsKey(id))
                    {
                        double rate = 1e6;
                        var arms = taps.Where(a => a.inputObj == piece).ToList();
                        if (arms.Count > 0)
                            rate = arms.Sum(a => ArmTransport.Rate(inventory, a) / 60);
                        links.Add(new FeedLink { From = box, To = joins[id], Speed = rate, Rank = 100 });
                    }
                }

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
                        Stock.Belts.Contains(arm.outputObj.itemId) &&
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

                    links.Add(new FeedLink { Index = arm.index, From = fromBuffer, To = toBuffer, Speed = ArmTransport.Rate(inventory, arm) / 60, Rank = 1 + position, Wait = position / 6 });
                }

                if (inspect)
                {
                    foreach (var pair in lines)
                        map[pair.Key] = pair.Value;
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
            var active = plan.Active.ToList();
            var sink = plan.Steps.Where(n => n.IsFinal).ToList();
            var shared = links.Where(l => joins.Values.Contains(l.From) && !l.From.Source).GroupBy(l => l.From).Where(g => g.Count() > 1).ToArray();
            foreach (var group in shared)
            {
                double desired = plan.Nodes[group.Key.Id].Input / 60, all = group.Sum(l => l.Share);
                if (all > 1e-9)
                    foreach (var link in group)
                        link.Speed = Math.Min(link.Speed, desired * link.Share / all);
            }

            var ordered = links.OrderBy(x => x.Rank).ToList();
            foreach (var stage in sink)
            {
                result.Made[stage.Id] = result.Rate[stage.Id] = 0;
                result.Upper[stage.Id] = Capacity[stage.Id];
            }

            // Long shared belts fill their upstream machine buffers first. Measure a
            // complete minute after warm-up. First arrival still uses the entire run.
            if (Single && plan.Stages > 2)
                result.Seconds = Math.Min(1800, Math.Max(360, 150 * plan.Stages));
            int window = result.Seconds > 360 ? 180 : 60;
            int measureFrom = result.Seconds - window;
            for (int second = 1; second <= result.Seconds; second++)
            {
                if ((second & 15) == 0 && cancel != null && cancel())
                    throw new OperationCanceledException();
                foreach (var buffer in buffers)
                {
                    buffer.Sent = 0;
                    if (buffer.Source)
                        buffer.Qty = buffer.Room;
                }

                foreach (var stage in active)
                    if (stage.Borrow > 0)
                    {
                        var buffer = joins[stage.Id];
                        buffer.Qty = Math.Min(buffer.Room, buffer.Qty + stage.Borrow / 60);
                    }

                foreach (var link in ordered)
                    if (second >= link.Wait)
                    {
                        double rate = link.Drain ? link.From.Rate : link.Speed;
                        if (link.Half)
                            rate = Math.Min(rate, Math.Min(link.From.Qty, link.From.Rate - link.From.Sent) * .5);
                        double sent = link.From.Move(link.To, rate);
                        if (inspect && second > measureFrom)
                        {
                            link.Flow += sent;
                            link.From.Flow += sent;
                        }
                    }

                foreach (var plant in plants)
                    AdvancePlant(plant, result, second, measureFrom, window);

                foreach (var side in byproductSinks)
                {
                    if (second > measureFrom)
                        Plan.Add(result.Vented, side.Key, side.Value.Qty * 60 / window);
                    side.Value.Qty = 0;
                }

                foreach (var stage in sink)
                {
                    var tank = joins[stage.Id];
                    double shipped = Math.Max(0, tank.Qty - (stage.Input > 0 ? stage.Input / 60 : 0));
                    tank.Qty -= shipped;
                    result.Made[stage.Id] += shipped;
                    if (second > measureFrom)
                        result.Rate[stage.Id] += shipped * (60.0 / window);
                    if (result.Made[stage.Id] >= 1 && !result.First.ContainsKey(stage.Id))
                        result.First[stage.Id] = second;
                }
            }

            foreach (var stage in sink)
            {
                double ratio = result.Rate[stage.Id] / stage.Final;
                if (ratio < result.Fulfilment)
                {
                    result.Fulfilment = ratio;
                    result.Worst = stage.Id;
                }
            }

            if (inspect)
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

            return result;
        }
    }
}
