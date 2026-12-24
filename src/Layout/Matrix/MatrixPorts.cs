using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass
{
    internal sealed partial class Layout
    {
        // A gate is on the first coated consumer's horizontal run. The
        // material remains on the floor. Only the drug crosses at level one.
        List<int> matrixGates;
        int matrixDrugColumn;

        void MatrixGate(int column, int y, int dir)
        {
            if (matrixGates == null) matrixGates = new List<int>();
            if (dir != 1 || matrixGates.Count > 0 && matrixDrugColumn != column ||
                matrixGates.Contains(y))
                throw new InvalidOperationException("喷涂入口方向或间距冲突");
            matrixDrugColumn = column;
            matrixGates.Add(y);
        }

        void MatrixCoat(double doses)
        {
            ink = matrixGates != null && matrixGates.Count > 0;
            if (ink != (doses > 0)) throw new InvalidDataException("喷涂入口与耗药量不符");
            if (!ink) return;
            one.Drug = GameIds.Proliferator(s.Grade);
            if (!s.Unlocked(one.Drug) || !s.Unlocked(GameIds.SprayCoater))
                throw new InvalidOperationException("喷涂机或增产剂尚未解锁");
            one.PlainBottles = doses / Math.Max(1, s.Doses);
            one.Bottles = doses / s.NetDoses;
            if (one.Bottles > bandwidth) throw new InvalidOperationException("增产剂超过单带运力");
            int x = matrixDrugColumn;
            var gates = new Dictionary<int,BlueprintBuilding>();
            foreach (var b in parts)
            {
                if (!Stock.IsBelt(b.itemId) || b.localOffset_x != x-1 || b.localOffset_z != 0) continue;
                int row = (int)b.localOffset_y;
                if (gates.ContainsKey(row)) throw new InvalidDataException("喷涂地面入口重叠");
                gates.Add(row,b);
            }
            foreach (int y in matrixGates)
            {
                BlueprintBuilding cell;
                gates.TryGetValue(y, out cell);
                // Both sides of the coater housing require a straight run.
                for (int dx = -1; dx <= 3; dx++)
                {
                    if (cell == null || !Stock.IsBelt(cell.itemId) || cell.localOffset_y != y ||
                        cell.localOffset_z != 0 || cell.localOffset_x != x + dx)
                        throw new InvalidDataException("喷涂机进出带缺少地面直段");
                    cell = cell.outputObj;
                }
                var gate = Piece(s.Take(new[] { GameIds.SprayCoater }), x+1, y, 90);
                gate.inputFromSlot = gate.outputFromSlot = 15;
                gate.inputToSlot = gate.outputToSlot = 14;
            }
            one.Coaters = matrixGates.Count;
            // Leave room for the ramp below the lowest intersecting lane.
            // Self-coating uses the existing verified ground-level return.
            int low = (int)parts.Where(b => b.localOffset_x <= x + (s.SelfSpray ? 3 : 0))
                .Min(b => b.localOffset_y);
            int start = low - (s.SelfSpray ? 1 : 2), last = matrixGates.Max() + 1;
            var link = s.SelfSpray ? SelfSprayLoop(x, start, one.Drug, true) : null;
            for (int y = start; y <= last; y++)
            {
                link = FeedCell(link, x, y, s.SelfSpray ? 1f : Math.Min(1f, (y-start)*.5f));
                if (y == start && !s.SelfSpray)
                    link.parameters = new[] { one.Drug, (int)Math.Ceiling(one.Bottles-1e-7) };
            }
        }

        sealed class MatrixPort
        {
            internal BlueprintBuilding Head, Stub;
            internal int Item, Rate, Row, Origin, Turn;
            internal bool Return, Box, Station;
        }

        // Moving an endpoint moves both its visible item marker and the
        // simulation's exit identity. A box-fed lane loses the marker.
        void MatrixMovePort(MatrixPort p, BlueprintBuilding next)
        {
            next.parameters = p.Head.parameters;
            p.Head.parameters = NoParameters;
            if (p.Return)
            {
                var map = one.Discharge.ContainsKey(p.Head.index) ? one.Discharge : one.SideOutlets;
                map.Remove(p.Head.index);
                map.Add(next.index, p.Item);
            }
        }

        void MatrixBox(MatrixPort p, int x)
        {
            var fleet = one.BoxSupplies[p.Item];
            var box = Store(x-2, p.Origin, p.Item, true, true);
            var dispenser = parts.Last();
            dispenser.parameters[0] = dispenser.parameters[3] = 0;
            Arm(new End(box, 1, 0), new End(p.Stub, x), p.Item);
            if (ArmTransport.Rate(s, parts.Last()) + 1e-6 < p.Rate)
                throw new InvalidOperationException(s.Name(p.Item) + " 需求箱出料不足，请升级分拣器或改用带或塔");
            // Shops add the fleet once in ChainSheets.Audit, alongside the
            // advice for that demand box. Lines add it during construction.
            if (!s.ExternalSender && !s.IntegratedMall)
            {
                s.Take(new[] { GameIds.LogisticsBot }, fleet.Count);
                one.Couriers += fleet.Count;
            }
            p.Head.parameters = NoParameters;
        }

        // Select monotonically ordered rows for free heads and depots.
        // Reserve every projected tower lead, including the fractional
        // socket. Bellman state is the last occupied row. Prefix minima
        // make the allocation linear in port count times bank height.
        static void MatrixRowsAtBank(MatrixPort[] free, List<BlueprintBuilding> bank)
        {
            int n = free.Length;
            var blocked = new HashSet<int>();
            var boxBlocked = new HashSet<int>();
            int lo = free.First().Row, hi = free.Last().Row;
            foreach (var part in bank)
            {
                int y = (int)Math.Round(part.localOffset_y);
                int r = Tower(part.itemId) ? 3 : 0;
                lo = Math.Min(lo, y-r);
                hi = Math.Max(hi, y+r);
                for (int i = y-r; i <= y+r; i++) blocked.Add(i);
                for (int i = y-r-1; i <= y+r+1; i++) boxBlocked.Add(i);
            }
            int offset = lo - 4*n - 2, size = hi + 4*n + 3 - offset;
            var previous = new int[n,size];
            var cost = new int[size];
            for (int i = 0; i < n; i++)
            {
                int gap = i == 0 ? 0 : free[i].Box && free[i-1].Box ? 4 :
                    free[i].Box || free[i-1].Box ? 2 : 1;
                var reserved = free[i].Box ? boxBlocked : blocked;
                var next = new int[size];
                int best = -1;
                for (int j = 0; j < size; j++)
                {
                    if (j >= gap && (best < 0 || cost[j-gap] < cost[best])) best = j-gap;
                    int y = j + offset;
                    next[j] = int.MaxValue;
                    if (best < 0 || cost[best] == int.MaxValue || reserved.Contains(y)) continue;
                    previous[i,j] = best;
                    next[j] = cost[best] + Math.Abs(y-free[i].Row) +
                        2 * Math.Max(0, Math.Max(lo-y, y-hi));
                }
                cost = next;
            }
            int k = Array.IndexOf(cost, cost.Min());
            if (cost[k] == int.MaxValue) throw new InvalidOperationException("端头入口间距不足");
            for (int i = n-1; i >= 0; i--)
            {
                free[i].Origin = k + offset;
                k = previous[i,k];
            }
            var turns = ShopTurns(free.Select(p => p.Origin).ToArray(), free.Select(p => p.Row).ToArray());
            for (int i = 0; i < n; i++) free[i].Turn = turns[i];
        }

        void MatrixBank(MatrixPort[] stations, int edge)
        {
            int dock = s.Dock;
            bool west = s.WestBank, narrow = s.Narrow;
            try
            {
                if (s.Dock == 0) s.Dock = s.Unlocked(GameIds.PLS) ? 1 : 2;
                // Three stations are enough for a mixed set: go interstellar
                // once planetary ones can no longer hold it.
                if (s.IntegratedMall && dock == 0 && stations.Length > 12
                    && s.Unlocked(GameIds.ILS)) s.Dock = 2;
                int tower = s.Dock == 1 ? GameIds.PLS : GameIds.ILS;
                if (!s.Unlocked(tower)) throw new InvalidOperationException("未解锁所需物流塔");
                s.WestBank = true;
                // The shop's switch requests conservative spacing. West
                // banks take the inverse flag (opt in to compact pitch).
                if (s.IntegratedMall) s.Narrow = !narrow;
                var lanes = stations.Select(p => new TowerLane { End = p.Stub, Target = p.Row,
                    Material = p.Item, Return = p.Return }).ToArray();
                bool reserve = s.Dock == 2 && s.DockWarper;
                var packs = SharedBank(lanes, s.Dock == 1 || reserve ? 4 : 5, reserve);
                if (s.IntegratedMall && packs.Count > s.StationLimit)
                    throw new InvalidOperationException("进料超过 "+s.StationLimit+" 座塔的货槽上限。"+ShopPlanner.GroupAdvice);
                if (s.InGame && s.Left(tower) < packs.Count)
                    one.NoteTowerStock("要 " + packs.Count + " 座" + s.Name(tower) + "，背包里不够");
                Mount(lanes, packs, edge, -1);
            }
            finally
            {
                s.WestBank = west;
                s.Dock = dock;
                s.Narrow = narrow;
            }
        }

        void MatrixPorts(double doses)
        {
            MatrixCoat(doses);
            one.HasMixedPorts = s.Inlets != null;
            if (!one.HasMixedPorts && s.Dock == 0) return;
            var ports = new List<MatrixPort>();
            var exits = new HashSet<int>(one.Discharge.Keys.Concat(one.SideOutlets.Keys));
            foreach (var b in parts)
            {
                if (!Stock.IsBelt(b.itemId) || b.parameters.Length < 2 || b.parameters[0] <= 0) continue;
                bool exit = exits.Contains(b.index);
                if (!exit && (b.outputObj == null || b.inputObj != null)) continue;
                var kind = exit ? (s.Dock != 0 && s.DockSide != 1 ? InletKind.Station : InletKind.Belt)
                    : InletPolicy.Kind(s, b.parameters[0]);
                // Free eastern endpoints never pass through the west bank.
                if (kind == InletKind.Belt && b.localOffset_x >= 0) continue;
                ports.Add(new MatrixPort { Head = b, Item = b.parameters[0],
                    Rate = Math.Max(1, b.parameters[1]), Row = (int)b.localOffset_y, Return = exit,
                    Box = kind == InletKind.Box, Station = kind == InletKind.Station });
            }
            ConnectWestBank(ports);
        }

        // Shop belt markers carry the whole refill batch. Size a box from
        // the recipe's import rate, preserving the label on exposed heads.
        void ShopInlets(List<BlueprintBuilding> heads, SupplyChain plan, ChainSheets sheets)
        {
            one = sheets;
            var ports = heads.Select(b => {
                int id = b.parameters[0];
                var kind = InletPolicy.Kind(s, id);
                return new MatrixPort { Head = b, Item = id, Row = (int)b.localOffset_y,
                    Rate = Math.Max(1, (int)Math.Ceiling(plan.Nodes[id].Import - 1e-7)),
                    Box = kind == InletKind.Box, Station = kind == InletKind.Station };
            }).ToList();
            one.Bots = ports.Any(p => p.Box);
            shortShop = ports.Any(p => !p.Box && !p.Station);
            ConnectWestBank(ports);
        }

        void ConnectWestBank(List<MatrixPort> ports)
        {
            var stations = ports.Where(p => p.Station).OrderBy(p => p.Row).ToArray();
            var free = ports.Where(p => !p.Station).OrderBy(p => p.Row).ToArray();
            one.TowerIn = stations.Any(p => !p.Return);
            one.TowerOut = stations.Any(p => p.Return);
            if (stations.Length == 0 && !free.Any(p => p.Box)) return;
            foreach (var group in free.Where(p => p.Box).GroupBy(p => p.Item))
                // Blocks of one shop share the entry. It holds the whole demand.
                one.BoxSupplies[group.Key] = BoxSupply.Size(s, group.Key, group.Max(p => p.Rate));

            int west = (int)Math.Floor(parts.Min(b => b.localOffset_x));
            if (ports.Select(p => p.Row).Distinct().Count() != ports.Count)
                throw new InvalidOperationException("端头进出料重叠");
            foreach (var p in ports)
            {
                if (p.Head.localOffset_z != 0) throw new InvalidOperationException("端头必须在地面接入");
                if (p.Head.localOffset_x == west) continue;
                BlueprintBuilding end;
                if (p.Return)
                    end = ShopRun(p.Head, west, p.Row);
                else
                {
                    end = FeedCell(null, west, p.Row);
                    ShopRun(end, (int)p.Head.localOffset_x, p.Row, p.Head);
                }
                MatrixMovePort(p, end);
                p.Head = end;
            }

            // A homogeneous bank connects straight into the ribbon ends.
            // For mixed inputs, project its real sockets before assigning
            // depot rows. Move the bank as a rigid body by the exact width
            // of the required turns and lift just the intersected leads.
            int first = parts.Count;
            foreach (var p in stations)
            {
                p.Stub = free.Length == 0 ? p.Head : FeedCell(null, west-1, p.Row);
                if (free.Length > 0) MatrixMovePort(p, p.Stub);
            }
            if (stations.Length > 0) MatrixBank(stations, west - (free.Length == 0 ? 0 : 1));
            if (free.Length == 0) return;
            var bank = parts.GetRange(first, parts.Count-first);
            MatrixRowsAtBank(free, bank);
            var raised = new HashSet<MatrixPort>(stations.Where(t => free.Any(p =>
                Math.Min(p.Row, p.Origin) < t.Row && Math.Max(p.Row, p.Origin) > t.Row)));
            int pad = raised.Count == 0 ? 0 : 1;
            int depth = 1 + 2*pad + free.Max(p => p.Turn);
            int left = west-depth;
            foreach (var b in bank) b.localOffset_x = b.localOffset_x2 = b.localOffset_x + 1 - depth;
            foreach (var p in stations)
            {
                var tip = p.Return ? p.Head : p.Stub;
                for (int j = 1; j < depth; j++)
                {
                    float z = raised.Contains(p) ? Math.Min(1f, .5f*Math.Min(j, depth-j)) : 0;
                    tip = FeedCell(tip, p.Return ? west-j : left+j, p.Row, z);
                }
                Wire(tip, p.Return ? p.Stub : p.Head);
            }
            foreach (var p in free)
            {
                p.Stub = FeedCell(null, left, p.Origin);
                if (p.Box) MatrixBox(p, left); else MatrixMovePort(p, p.Stub);
                var tip = p.Return ? p.Head : p.Stub;
                var end = p.Return ? p.Stub : p.Head;
                if (p.Turn > 0)
                {
                    int turn = left+pad+p.Turn;
                    tip = ShopRun(tip, turn, (int)tip.localOffset_y);
                    tip = ShopRun(tip, turn, (int)end.localOffset_y);
                }
                ShopRun(tip, (int)end.localOffset_x, (int)end.localOffset_y, end);
            }
        }
    }
}
