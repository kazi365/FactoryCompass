using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;

namespace FactoryCompass
{
    public sealed partial class ChainSheets
    {
        public int FeedSplitters, FeedPilers, Routing;
        internal bool Repacked;
        public readonly HashSet<int> Branched = new HashSet<int>(), Packed = new HashSet<int>();
        // Follow only belt ports backwards from marked product tails. An arm
        // terminates the walk, so an intermediate splitter cannot become an outlet
        // after a saved layout is read back.
        public void RestorePorts(BlueprintData bp)
        {
            Discharge.Clear();
            SideOutlets.Clear();
            foreach (var tail in bp.buildings.Where(b => Stock.Belts.Contains(b.itemId) &&
                (b.outputObj == null || Layout.Tower(b.outputObj.itemId)) && !Layout.WarperPort(b) &&
                b.parameters != null &&
                b.parameters.Length > 0 &&
                b.parameters[0] > 0))
            {
                int id = tail.parameters[0];
                if (id == bp.icon0 || id == bp.icon1)
                    Discharge[tail.index] = id;
                else
                    SideOutlets[tail.index] = id;
            }

            ReadPorts(bp);
        }

        public void ReadPorts(BlueprintData bp)
        {
            var reverse = new Dictionary<int, List<int>>();
            foreach (var piece in bp.buildings.Where(o => Stock.Belts.Contains(o.itemId)))
            {
                if (piece.outputObj != null)
                {
                    int nextIndex = piece.outputObj.index;
                    if (!reverse.ContainsKey(nextIndex))
                        reverse[nextIndex] = new List<int>();
                    reverse[nextIndex].Add(piece.index);
                }

                if (piece.inputObj != null && (piece.inputObj.itemId == GameIds.Splitter || piece.inputObj.itemId == GameIds.Piler))
                {
                    if (!reverse.ContainsKey(piece.index))
                        reverse[piece.index] = new List<int>();
                    reverse[piece.index].Add(piece.inputObj.index);
                }
            }

            var outletPath = new HashSet<int>();
            var stack = new Stack<int>(Discharge.Keys);
            while (stack.Count > 0)
            {
                int next = stack.Pop();
                if (!outletPath.Add(next) || !reverse.ContainsKey(next))
                    continue;
                foreach (int prev in reverse[next])
                    stack.Push(prev);
            }

            FeedSplitters = Splitters = Pilers = FeedPilers = 0;
            foreach (var piece in bp.buildings)
            {
                if (piece.itemId == GameIds.Splitter)
                {
                    if (outletPath.Contains(piece.index))
                        Splitters++;
                    else
                        FeedSplitters++;
                }

                if (piece.itemId == GameIds.Piler)
                {
                    if (outletPath.Contains(piece.index))
                        Pilers++;
                    else
                        FeedPilers++;
                }
            }

            RawOutlets = Discharge.Count + (Pilers > 0 ? Splitters : -Splitters);
        }

        public int BillCount(int id)
        {
            int n;
            return Layouts.Bill.TryGetValue(id, out n) ? n : 0;
        }
    }

    internal sealed partial class Layout
    {
        // A trunk shares one vertical lane between several branches. Producers
        // precede consumers in topological order. Never mix different item IDs.
        void SelectTrunks()
        {
            if (s.Routing == 1 || !s.Unlocked(Splitter))
                return;
            // A last single-page attempt may plan purchases, but never
            // change unlocks, the inventory snapshot or the construction bill.
            bool onHand = s.InGame && !s.PlanMissingTrunks;
            int availableSplitters = onHand ? Math.Max(0, s.Left(Splitter)) : int.MaxValue;
            int availablePilers = onHand ? Math.Max(0, s.Left(Piler)) : int.MaxValue;
            if ((s.Routing == 0 || s.Routing == 3) && s.Unlocked(Piler))
            {
                if (PackingShape && !paths.Any(p => !p.External && !p.Finish && p.Rate <= bandwidth * .9 + 1e-7 &&
                    p.Peak > bandwidth * .9 + 1e-7))
                    SelectPackedTrees(ref availableSplitters, ref availablePilers);
                // Match equal demand and reserve 10% even at the rounded
                // installed capacity. Saturated lanes remain independent.
                foreach (var group in paths.Where(p => !p.Byproduct &&
                    !p.External &&
                    !p.Finish &&
                    p.Sources.Count == 1 &&
                    p.Sinks.Count == 1 &&
                    p.Rate > bandwidth * .5 && p.Peak <= bandwidth * .9 + 1e-7)
                    .GroupBy(p => new { p.Id, Rate = Math.Round(p.Rate, 6) }).ToArray())
                {
                    var lanes = group.ToArray();
                    for (int i = 0; i + 1 < lanes.Length && availableSplitters >= 2 && availablePilers >= 2; i += 2)
                    {
                        var firstLane = lanes[i];
                        var secondLane = lanes[i + 1];
                        firstLane.Stacked = firstLane.Trunk = true;
                        firstLane.Rate += secondLane.Rate;
                        firstLane.Sources.AddRange(secondLane.Sources);
                        firstLane.Sinks.AddRange(secondLane.Sinks);
                        paths.Remove(secondLane);
                        availablePilers -= 2;
                        availableSplitters -= 2;
                    }
                }
            }

            foreach (var circuit in paths.Where(q => !q.Byproduct && !q.Finish && !q.Trunk && q.Sinks.Count > 1)
                .OrderByDescending(q => q.Sinks.Count)
                .ThenByDescending(q => q.Rate))
            {
                if(SharedCoating && circuit.Sinks.Any(t=>t.Spray))continue;
                // One port feeds the first branch of an external line. Internal
                // producers can be combined only within the one-slot belt budget.
                int cost = Math.Max(0, circuit.Sources.Count - 1) + circuit.Sinks.Count - 1;
                double limit = circuit.External && s.Dock > 0 && s.DockSide != 2 ? bandwidth * Math.Max(1, s.StationStack) : bandwidth;
                // A binary splitter cascade at a fully occupied four-stack
                // port periodically starves its last branch. A straight
                // manifold keeps the original single port and all four layers.
                if(circuit.External&&circuit.Sinks.Count>=3&&
                    limit>bandwidth*3&&circuit.Rate>limit*.9)continue;
                if (cost > availableSplitters || circuit.Rate > limit + 1e-6)
                    continue;
                circuit.Trunk = true;
                availableSplitters -= cost;
            }
        }

        sealed class Corridor
        {
            internal Route A, B;
            internal Circuit Net;
            internal int Side, X, Z, Min, Max, Edge;
            internal int Branches { get { return Net.Trunk ? Net.Segments.Count : 2; } }
            // A piler bank is an obstacle on every deck. In side-local
            // coordinates the two merge stages reach inwards by 4/10
            // cells including the port stubs. The west makeup bank also
            // projects outwards, with its fan-out facing the machines.
            internal bool Bank { get { return Net.Stacked || Net.PackedInputs > 0; } }
            internal int BankReach { get { return Math.Max(SetExtraClearance(Net), StackSpace(Net)); } }
            internal int InnerLimit { get { return X * Side - BankReach - 5; } }
            internal int OuterLimit { get { return X * Side + (Net.External ? BankReach : 0) + 5; } }
            internal bool Overlap(Corridor c)
            {
                return Side == c.Side && Min <= c.Max && Max >= c.Min;
            }

            internal bool Crosses(int x, int y)
            {
                return Z == 0 && Min < y && Max > y && Side * x > Side * X;
            }
        }

        // Colour overlapping north/south runs. Reuse a column as soon as its
        // previous run ends. Only crossing approaches need raised belt segments.
        void AllocateLanes(List<Band> ordered)
        {
            var used = new List<Corridor>();
            foreach (var circuit in paths)
            {
                var consumers = circuit.Trunk
                    ? circuit.Sinks.OrderByDescending(r => r.Y)
                    : circuit.Sinks.OrderBy(r => s.Variant % 3 == 0
                        ? r.Rate / Math.Max(1e-5, r.Row.N.Load)
                        : s.Variant % 3 == 1 ? -r.Y : r.Y);
                if(SharedCoating && !circuit.Trunk && !circuit.Finish && !circuit.Stacked){
                    // One continuous run after all sources. Either keep the
                    // proven take-off order or place plain consumers first.
                    // Retain the full dose budget. A later take-off cannot
                    // strip coating from items still travelling down the belt.
                    var taps=ReplayCoating?consumers.ToArray():consumers.OrderBy(t=>t.Spray).ToArray();
                    foreach(var extra in taps.Where(t=>t.Spray).Skip(1)){
                        extra.Spray=false;
                        coatCount--;
                    }
                    circuit.Segments=circuit.Sources.OrderByDescending(r=>r.Y).Concat(taps).ToList();
                    continue;
                }
                circuit.Segments = circuit.Sources.OrderByDescending(r => r.Y).Concat(consumers).ToList();
            }

            var queue = paths.OrderByDescending(p => p.Stacked)
                .ThenByDescending(p => p.Trunk)
                .ThenByDescending(p => p.Segments.Max(r => r.Y) - p.Segments.Min(r => r.Y)).ToArray();
            foreach (var circuit in queue)
            {
                var segments = circuit.Segments;
                int start = circuit.External ? (circuit.Trunk ? -1 : 1) : circuit.Stacked ? 1 : circuit.Finish ? (segments.Count % 2 == 0 ? -1 : 1) : 1;
                if (circuit.Finish && s.WestBank)
                {
                    if (segments.Any(r => r.Dy == 0)) throw new InvalidOperationException("侧向带口需要独立通道");
                    start = -start;
                }
                var dirs = circuit.External || circuit.Finish ? new[]
                {
                    start
                }

                : new[]
                {
                    1,
                    -1
                };
                List<Corridor> bestPlan = null;
                int bestCost = int.MaxValue, first = 1;
                foreach (int side in dirs)
                {
                    int cost = 0, sign = side;
                    var trial = new List<Corridor>();
                    for (int i = 0; i < segments.Count - 1; i++)
                    {
                        var fromRoute = segments[i];
                        var toRoute = circuit.Trunk ? segments.Last() : segments[i + 1];
                        var corridor = new Corridor
                        {
                            A = fromRoute,
                            B = toRoute,
                            Net = circuit,
                            Min = Math.Min(fromRoute.Y, toRoute.Y),
                            Max = Math.Max(fromRoute.Y, toRoute.Y),
                            Side = sign
                        };
                        if (circuit.PackedInputs > 0 && circuit.External)
                            corridor.Max = ordered[0].Y + ordered[0].Top;
                        int edge = sign < 0 ? 0 : ink ? rightEdge : ordered
                            .Where(u => u.Y + u.Top >= corridor.Min && u.Y - u.Bottom <= corridor.Max).Max(u => u.Width);
                        int extra = SetExtraClearance(circuit);
                        int lane = edge + margin + extra;
                        var near = used.Concat(trial).Where(corridor.Overlap).OrderBy(u => u.X * sign).ToArray();
                        foreach (var neighbor in near)
                        {
                            int other = neighbor.X * sign;
                            int gap = 4 + (circuit.Trunk || neighbor.Net.Trunk ? 1 : 0);
                            if (lane <= other - gap - StackSpace(neighbor.Net))
                                break;
                            lane = Math.Max(lane, other + gap + StackSpace(circuit));
                        }

                        corridor.Edge = edge;
                        corridor.X = lane * sign;
                        trial.Add(corridor);
                        int extension = Math.Max(0, lane - (sign > 0 ? rightEdge : 0));
                        int length = lane * corridor.Branches - (sign < 0 ? 0 : circuit.Trunk ? segments.Sum(t => t.Row.Width) : fromRoute.Row.Width + toRoute.Row.Width);
                        cost += length + extension * (s.Variant % 3 == 1 ? 6 : 2);
                        if (circuit.Trunk)
                            break;
                        sign = -sign;
                    }

                    if (cost < bestCost)
                    {
                        bestCost = cost;
                        bestPlan = trial;
                        first = side;
                    }
                }

                used.AddRange(bestPlan);
                if (circuit.Trunk)
                {
                    circuit.X = bestPlan[0].X;
                    circuit.Side = first;
                    foreach (var route in segments)
                        route.Dir = route.Out ? first : -first;
                    continue;
                }

                int dir = circuit.External ? 1 : first;
                foreach (var route in segments)
                {
                    route.Dir = dir;
                    route.Begin = dir > 0 ? -2 : route.Row.Width + 2;
                    route.End = dir > 0 ? route.Row.Width + 2 : -2;
                    if (route.Out && route.Dy == 0)
                        route.Begin = PadY(route.Row.N.Kind);
                    dir = -dir;
                }
            }

            int west = -LayerSide(used, -1, PackSide(used, -1));
            foreach (var c in paths.Where(p => p.PackedInputs > 0 && p.External))
                west = Math.Min(west, c.X - (c.PackedInputs == 4 ? 12 : 6));
            int east = LayerSide(used, 1, PackSide(used, 1));
            foreach (var corridor in used)
            {
                if (corridor.Net.Trunk)
                    continue;
                var fromRoute = corridor.A;
                fromRoute.Next = corridor.B;
                fromRoute.Deck = corridor.Z;
                fromRoute.Join = fromRoute.End = corridor.B.Begin = corridor.X;
                fromRoute.Cross = used.Any(z => corridor.Overlap(z) && (z.Crosses(corridor.X, corridor.A.Y) || z.Crosses(corridor.X, corridor.B.Y)));
            }

            foreach (var circuit in paths)
            {
                if (circuit.External)
                {
                    var head=circuit.Segments[0];
                    head.Begin=west;
                    head.EntryCross=used.Any(c=>c.Side<0 && c.Net!=circuit &&
                        (c.Crosses(west,head.Y) || (c.Bank||c.Net.Trunk) && c.Min-2<=head.Y && head.Y<=c.Max+2));
                }
                if (circuit.Finish)
                {
                    var tail=circuit.Segments.Last();
                    tail.End=s.WestBank?west:east;
                    tail.ExitCross=used.Any(c=>c.Side==(s.WestBank?-1:1) && c.Net!=circuit &&
                        (c.Crosses(tail.End,tail.Y) || (c.Bank||c.Net.Trunk) && c.Min-2<=tail.Y && tail.Y<=c.Max+2));
                }
            }
        }

        static bool ClearDeck(Corridor[] inner, int x, int z, int sign)
        {
            foreach (var n in inner)
            {
                int gap = x - sign * n.X;
                if (n.Bank)
                {
                    if (x > n.InnerLimit && x < n.OuterLimit) return false;
                }
                else if (n.Net.Trunk)
                {
                    if (Math.Abs(gap) < 5) return false;
                }
                else if (n.Z == z)
                {
                    if (Math.Abs(gap) < (z == 3 ? 5 : 4)) return false;
                }
                // A level-3 approach needs five cells to clear a level-2
                // crossing. A shared turn column is clear at both elevations.
                else if (z == 3 && n.Z == 2 && gap > 0 && gap < 5 ||
                    z == 2 && n.Z == 3 && gap < 0 && gap > -5) return false;
            }
            return true;
        }

        // Preserve the 2-D packing as a feasible fallback. Placing in order
        // from the inmost column out and moving only towards the machines
        // guarantees a ground placement for all remaining runs. Leave piler
        // banks, splitter stubs and the protected sprayer strip untouched.
        int LayerSide(List<Corridor> all, int sign, int originalEdge)
        {
            if (s.KeepLanes) return originalEdge;
            var side = all.Where(c => c.Side == sign).OrderBy(c => c.X * sign).ToList();
            if (side.Count < 2 || side.All(c => c.Net.Trunk || c.Bank)) return originalEdge;
            var rowsWithBelts = new HashSet<int>(paths.SelectMany(p => p.Segments).Select(r => r.Y));
            var old = side.Select(c => c.X).ToArray();
            int edge = LayerPass(side, sign, rowsWithBelts, false);
            // Reserving enough run-up for z=3 at the second ground column
            // can collapse three lanes onto that column. Compare complete
            // envelopes, since on a sparse side the shorter ramp wins.
            if (side.Count >= 4)
            {
                var xs = side.Select(c => c.X).ToArray();
                var zs = side.Select(c => c.Z).ToArray();
                for (int i = 0; i < side.Count; ++i) { side[i].X = old[i]; side[i].Z = 0; }
                int stacked = LayerPass(side, sign, rowsWithBelts, true);
                if (stacked > edge || stacked == edge && sign * side.Sum(c => c.X) >= sign * xs.Sum())
                {
                    for (int i = 0; i < side.Count; ++i) { side[i].X = xs[i]; side[i].Z = zs[i]; }
                }
                else edge = stacked;
            }
            if (side.Where((c, i) => c.X != old[i]).Any()) one.Repacked = true;
            return edge;
        }

        int LayerPass(List<Corridor> side, int sign, HashSet<int> rowsWithBelts, bool aligned)
        {
            int reach = SprayReach;
            int bound = sign > 0 ? rightEdge + reach+1 : 0;
            for (int i = 0; i < side.Count; ++i)
            {
                var c = side[i];
                int old = sign * c.X, best = old;
                if (!c.Net.Trunk && !c.Bank)
                {
                    // Include fixed banks on both sides of this run, even
                    // before we visit their columns. Keep the original side
                    // of each bank so no new ramp traverses its machinery.
                    var overlap = side.Where((n, j) => (j < i || n.Bank) && c.Overlap(n)).ToArray();
                    int start = c.Edge + margin;
                    foreach (var bank in overlap)
                        if (bank.Bank && sign * bank.X <= old)
                            start = Math.Max(start, bank.OuterLimit);
                    for (int z = 0; z <= 3; ++z)
                    {
                        // Horizontal bridges travel at z=1. Reuse that level
                        // only when no branch crosses the open interval.
                        if (z == 1 && rowsWithBelts.Any(y => c.Min < y && y < c.Max)) continue;
                        // Two cells per level plus a flat lead before turning.
                        int climb = aligned && z == 2 ? 3 : z;
                        int first = Math.Max(start, c.Edge + reach + 2 * climb + 1);
                        for (int x = first; x < best; ++x)
                        {
                            if (!ClearDeck(overlap, x, z, sign)) continue;
                            best = x;
                            c.Z = z;
                            break;
                        }
                    }
                    c.X = sign * best;
                }
                bound = Math.Max(bound, LaneEdge(best, c.Net.Trunk));
            }
            return bound;
        }

        // Positive distance to the actual inlet/outlet, including the last
        // junction's port stub. A trunk can take over the outermost column.
        internal static int LaneEdge(int column, bool trunk)
        {
            return column + (trunk ? 5 : 4);
        }

        int PackSide(List<Corridor> used, int sign)
        {
            var side = used.Where(u => u.Side == sign).ToList();
            int border = SprayReach+1;
            if (s.WestBank && sign < 0 && side.Count == 0)
                border = ink ? 6 : rows.Any(b=>b.N.Kind==4) ? 3 : 2;
            int min = sign > 0 ? rightEdge + border : 0;
            if (side.Count == 0)
                return Math.Max(min, border);
            int before = Math.Max(min, side.Max(u => LaneEdge(u.X * sign, u.Net.Trunk)));
            if (s.KeepLanes || side.Count < 2)
                return before;

            // Repack intervals from their lower ends, keeping the chosen side.
            var lanes = new Dictionary<Corridor, int>();
            var placed = new List<Corridor>();
            foreach (var c in side.OrderBy(u => u.Min).ThenByDescending(u => u.Max))
            {
                int lane = c.Edge + margin + SetExtraClearance(c.Net);
                foreach (var neighbor in placed.Where(c.Overlap).OrderBy(u => lanes[u]))
                {
                    int other = lanes[neighbor];
                    int gap = 4 + (c.Net.Trunk || neighbor.Net.Trunk ? 1 : 0);
                    if (lane <= other - gap - StackSpace(neighbor.Net))
                        break;
                    lane = Math.Max(lane, other + gap + StackSpace(c.Net));
                }
                lanes[c] = lane;
                placed.Add(c);
            }

            int after = Math.Max(min, side.Max(u => LaneEdge(lanes[u], u.Net.Trunk)));
            if (after > before || after == before && side.Sum(u => (lanes[u] - u.X * sign) * u.Branches) >= 0)
                return before;
            foreach (var c in side)
            {
                c.X = lanes[c] * sign;
                if (c.Net.Trunk)
                    c.Net.X = c.X;
            }
            one.Repacked = true;
            return after;
        }

        BlueprintBuilding Transfer(int item, int x, int y, int material)
        {
            var device = JunctionAt(item, x, y);
            if (item == Piler)
            {
                one.Pilers--;
                one.FeedPilers++;
                one.Packed.Add(material);
            }
            else
            {
                one.Splitters--;
                one.FeedSplitters++;
                one.Branched.Add(material);
            }

            return device;
        }

        void SprayAt(Route route)
        {
            if (!route.Spray)
                return;
            int x = route.Dir == 1 ? drugLeft + 1 : drugRight - 1;
            var sprayer = Piece(s.Take(new[] { GameIds.SprayCoater }), x, route.Y, route.Dir == 1 ? 90 : 270);
            sprayer.inputFromSlot = sprayer.outputFromSlot = 15;
            sprayer.inputToSlot = sprayer.outputToSlot = 14;
        }

        // The inner end remains flat under the sorters. A branch can bridge
        // earlier columns. A cross splitter takes that bridge directly on
        // its upper floor, avoiding a descent and an immediate climb.
        BlueprintBuilding Branch(Circuit circuit, Route route, BlueprintBuilding link, bool upper = false)
        {
            int sign = circuit.Side, near = sign < 0 ? 0 : ink ? rightEdge : route.Row.Width;
            int turn = circuit.X - (circuit.Stacked && route.Out ? sign * 3 : 0);
            int from = route.Out ? (sign > 0 ? -2 : route.Row.Width + 2) : circuit.X - sign * 2;
            int to = route.Out ? turn - sign : sign < 0 ? route.Row.Width + 2 : -2;
            var cells = new Dictionary<int, BlueprintBuilding>();
            for (int x = from;; x += route.Dir)
            {
                int reach = sign * (x - near) - SprayReach;
                float height = reach <= 0 ? 0 : Math.Min(reach == 1 ? .5f : 1f, upper ? 1 : Lift(x, turn, sign));
                link = FeedCell(link, x, route.Y, height);
                cells[x] = link;
                if (x == to)
                    break;
            }

            SprayAt(route);
            Attach(route, cells);
            if (circuit.Stacked && route.Out)
            {
                var unit = Transfer(Piler, turn, route.Y, route.Id);
                unit.yaw = unit.yaw2 = sign > 0 ? 90 : 270;
                Port(unit, sign > 0 ? 3 : 1, link);
                link = Port(unit, sign > 0 ? 1 : 3);
                link = FeedCell(link, turn + sign * 2, route.Y);
            }

            return link;
        }

        void ClearTaps()
        {
            // A regular one-level bridge clears a belt, but clips the shoulder
            // of a port one tile away from a splitter. Raise only that crossing.
            var crossed = new HashSet<int>(parts.Where(b => Stock.Belts.Contains(b.itemId) && b.localOffset_z >= 1)
                .Select(b => GridKey((int)b.localOffset_x, (int)b.localOffset_y)));
            var ramps = new Dictionary<int, float>();
            foreach (var splitter in parts.Where(q => q.itemId == Splitter))
            {
                int x = (int)splitter.localOffset_x, y = (int)splitter.localOffset_y;
                for (int j = -1; j <= 1; j += 2)
                    if (crossed.Contains(GridKey(x, y + j)))
                        for (int k = -2; k <= 2; k++)
                        {
                            int key = GridKey(x + k, y + j);
                            float priorHeight;
                            ramps.TryGetValue(key, out priorHeight);
                            ramps[key] = Math.Max(priorHeight, 2f - .5f * Math.Abs(k));
                        }
            }

            foreach (var piece in parts)
            {
                if (piece.localOffset_z <= 0 || !Stock.Belts.Contains(piece.itemId))
                    continue;
                float z;
                if (ramps.TryGetValue(GridKey((int)piece.localOffset_x, (int)piece.localOffset_y), out z))
                    piece.localOffset_z = piece.localOffset_z2 = Math.Max(piece.localOffset_z, z);
            }

            foreach (var piece in parts)
            {
                if (piece.outputObj == null || !Stock.Belts.Contains(piece.itemId) || !Stock.Belts.Contains(piece.outputObj.itemId))
                    continue;
                if (Math.Abs(piece.localOffset_z - piece.outputObj.localOffset_z) > .501f)
                    throw new InvalidDataException("分流器旁没有足够的爬坡空间");
            }
        }

        void RouteTrunk(Circuit circuit)
        {
            if (circuit.PackedInputs > 0) { PackedTrunk(circuit); return; }
            var segments = circuit.Segments;
            int x = circuit.X, port = circuit.Side > 0 ? 3 : 1;
            BlueprintBuilding last = null;
            for (int i = 0; i < segments.Count; i++)
            {
                var route = segments[i];
                int y = route.Y;
                bool isLast = i == segments.Count - 1;
                if (i == 0 && !circuit.External)
                {
                    last = FeedCell(Branch(circuit, route, null), x, y);
                    continue;
                }

                if (i == 0)
                {
                    for (int k = route.Begin; k < x; k++)
                    {
                        int delta = Math.Min(k - route.Begin, x - k);
                        last = FeedCell(last, k, y, delta < 2 ? 0 : delta == 2 ? .5f : 1f);
                        if (k == route.Begin)
                            last.parameters = new[]
                            {
                                circuit.Id,
                                (int)Math.Ceiling(circuit.Rate - 1e-7)
                            };
                    }
                }
                else
                {
                    for (int k = (int)last.localOffset_y - 1; k > y; k--)
                        last = FeedCell(last, x, k);
                }

                if (isLast)
                {
                    last = FeedCell(last, x, y);
                    Branch(circuit, route, FeedCell(last, x - circuit.Side, y));
                    break;
                }

                var tap = Transfer(Splitter, x, y, route.Id);
                // In this orientation N/S are on the ground and E/W are
                // raised. Keep west-edge makeup, priority and piler stubs flat.
                bool upper = i > 0 && !circuit.Byproduct && !circuit.Stacked && ElevatedPorts;
                if (upper)
                {
                    tap.modelIndex = CrossSplit;
                    tap.yaw = tap.yaw2 = 90;
                }
                Port(tap, i == 0 ? 3 : 0, last);
                if (circuit.Byproduct && route.Out)
                {
                    // Prefer the internal stream to a constantly full makeup belt.
                    tap.parameters[port] = 1;
                    tap.parameters[4] = 1 << port;
                }

                if (route.Out)
                    Port(tap, port, Branch(circuit, route, null, upper), upper ? 1 : 0);
                else
                    Branch(circuit, route, Port(tap, port, null, upper ? 1 : 0), upper);
                last = Port(tap, 2);
            }
        }
    }
}
