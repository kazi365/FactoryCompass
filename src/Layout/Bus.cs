using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;

namespace FactoryCompass
{
    // One record per strip. Only the machines which unload into a finished-product
    // box are customer requests. The remaining machines are internal suppliers.
    public sealed class StripInfo
    {
        public bool Ore, Delivery;
        public List<Request> Orders;
        public int[] Feeds;
        public int Upstream, Form;
        internal readonly List<double> InletQuantities=new List<double>();
        public Dictionary<int, double> InputRates = new Dictionary<int, double>();
        // A shop in several blocks takes in one material at several places.
        // It stays one entry here, with the total quantity.
        internal void AddInlets(IEnumerable<int> ids, Dictionary<int, double> incoming)
        {
            var list = new List<int>(Feeds ?? new int[0]);
            foreach (int id in ids)
            {
                int i = list.IndexOf(id);
                if (i < 0)
                {
                    list.Add(id);
                    InletQuantities.Add(incoming[id]);
                }
                else InletQuantities[i] += incoming[id];
            }
            Feeds = list.ToArray();
        }
    }

    public sealed partial class Draft
    {
        public readonly List<StripInfo> Strips = new List<StripInfo>();
        static Draft CompactPlan(List<Request> jobs, Stock stock)
        {
            if (stock.Shape >= 2)
            {
                stock = stock.Fresh();
                stock.Feed = 2;
                if (stock.Shape == 3)
                    stock.Mode = 1;
            }

            bool canDeliver = stock.CanDeliver && stock.Unlocked(GameIds.Dispenser) && stock.Unlocked(GameIds.LogisticsBot);
            if (stock.Mode == 2 && !canDeliver)
                throw new InvalidOperationException("配送器还没有解锁，请选择传送带。");
            bool canUseOre = Layout.CanSmelt(jobs, stock);
            if (stock.Feed == 1 && !canUseOre)
                throw new InvalidOperationException("这组配方需要额外零件或尚未解锁冶炼。请切换到「统一零件」。");
            var candidates = new List<Draft>();
            string error = "";
            foreach (bool ore in new[]
            {
                true,
                false
            }

            )
            {
                if (ore && (!canUseOre || stock.Feed == 2) || !ore && stock.Feed == 1)
                    continue;
                foreach (bool delivery in new[]
                {
                    false,
                    true
                }

                )
                {
                    if (delivery && (!canDeliver || stock.Mode == 1 || !stock.InGame && stock.Mode == 0) || !delivery && stock.Mode == 2)
                        continue;
                    try
                    {
                        candidates.Add(StripsFor(jobs, stock.Fresh(), ore, delivery));
                    }
                    catch (InvalidOperationException ex)
                    {
                        error = ex.Message;
                    }
                }
            }

            if (candidates.Count == 0)
                throw new InvalidOperationException(error != "" ? error : "无法布置，请检查供料和设备等级。");
            // Prefer a buildable variant, then keep rows intact.
            return candidates.OrderBy(a => a.Short).ThenBy(a => a.Pages.Count)
                .ThenByDescending(a => a.Strips[0].Ore)
                .ThenByDescending(a => a.Strips[0].Delivery)
                .ThenBy(a => a.Pages.Sum(p => p.dragBoxSize_x * p.dragBoxSize_y))
                .ThenBy(a => a.Bill.Values.Sum()).First();
        }

        // Each row can reach three belts on one side and two on the other, with
        // one free sorter for its box. Six-input recipes use a side output instead.
        static List<Request> Group(List<Request> remaining, bool ore)
        {
            var first = remaining.OrderByDescending(q => q.Input.Length).ThenBy(q => q.Product).First();
            var pool = new List<Request>(remaining);
            pool.Remove(first);
            var row = new List<Request>
            {
                first
            };
            var materials = new HashSet<int>(first.Input);
            int max = first.Input.Length == 6 ? 6 : 5;
            while (pool.Count > 0 && row.Count < (max == 6 ? 8 : 15))
            {
                Request best = null;
                int score = int.MinValue;
                foreach (var job in pool)
                {
                    int overlap = job.Input.Count(materials.Contains);
                    int count = materials.Count + job.Input.Length - overlap;
                    if (count > max)
                        continue;
                    int value = 100 * overlap - 10 * (count - materials.Count) + job.Input.Length;
                    if (value > score || value == score && job.Product < best.Product)
                    {
                        score = value;
                        best = job;
                    }
                }

                if (best == null)
                    break;
                row.Add(best);
                pool.Remove(best);
                materials.UnionWith(best.Input);
            }

            return row;
        }

        static Draft StripsFor(List<Request> jobs, Stock inventory, bool ore, bool delivery)
        {
            var draft = new Draft();
            var left = new List<Request>(jobs);
            while (left.Count != 0)
            {
                var row = Group(left, ore);
                if (!ore && inventory.Variant >= 16)
                {
                    int firstProduct = row[0].Product;
                    var same = row.Where(t => t.Product == firstProduct);
                    int width = inventory.Variant <= 20 ? new[]
                    {
                        6,
                        5,
                        4,
                        3,
                        2
                    }[inventory.Variant - 16] : new[]
                    {
                        15,
                        12,
                        10,
                        9,
                        8,
                        6,
                        4,
                        3
                    }[(inventory.Variant - 21) % 8];
                    if (inventory.Variant >= 21 && !inventory.BeltOutputs && !inventory.SupplyOutputs)
                        width = 15;
                    row = same.Take(width).ToList();
                }
                else if (!ore && inventory.Variant > 0)
                    row = row.Take(inventory.Variant >= 10 ? new[] { 6, 4, 2 }[(inventory.Variant - 10) / 2 % 3] : new[] { 15, 12, 8, 6, 4 }[(inventory.Variant / 2) % 5]).ToList();
                // Trial placements must not consume inventory assigned to later pages.
                while (true)
                {
                    Stock best = null;
                    StripInfo info = null;
                    BlueprintData blueprint = null;
                    int cost = int.MaxValue;
                    foreach (int shape in ore ? new[]
                    {
                        1
                    }

                    : inventory.Shape == 0 ? new[]
                    {
                        1,
                        2
                    }

                    : inventory.Shape == 2 ? new[]
                    {
                        2,
                        1
                    }

                    : new[]
                    {
                        inventory.Shape
                    }

                    )
                    {
                        if (inventory.Shape == 2 && best != null)
                            break;
                        Stock trial = inventory.Fresh();
                        trial.Used = new Dictionary<int, int>(inventory.Used);
                        var builder = new Layout(trial);
                        var option = new StripInfo
                        {
                            Ore = ore,
                            Delivery = delivery,
                            Form = shape
                        };
                        var sample = builder.Strip(row, option);
                        if (sample == null || inventory.Limit > 0 && sample.buildings.Length > inventory.Limit)
                            continue;
                        int area = sample.dragBoxSize_x * sample.dragBoxSize_y;
                        int score = area + sample.buildings.Length;
                        if (best == null || trial.Miss < best.Miss || trial.Miss == best.Miss && score < cost)
                        {
                            cost = score;
                            best = trial;
                            info = option;
                            blueprint = sample;
                        }
                    }

                    if (blueprint == null && row.Count == 1 && delivery && inventory.Intermediate != null)
                    {
                        var trial = inventory.Fresh();
                        trial.Used = new Dictionary<int, int>(inventory.Used);
                        info = new StripInfo
                        {
                            Ore = false,
                            Delivery = true,
                            Form = 4,
                            Feeds = row[0].Input,
                            Orders = row
                        };
                        var cell = new Layout(trial);
                        var mini = cell.SmallDepot(row[0]);
                        if (inventory.Limit <= 0 || mini.buildings.Length <= inventory.Limit)
                        {
                            best = trial;
                            blueprint = mini;
                        }
                    }

                    if (blueprint != null)
                    {
                        inventory.Used = best.Used;
                        draft.Pages.Add(blueprint);
                        draft.Delivery.Add(delivery);
                        draft.Strips.Add(info);
                        foreach (var job in row)
                            left.Remove(job);
                        break;
                    }

                    if (row.Count == 1)
                        throw new InvalidOperationException("单组超过本档 " + inventory.Limit + " 件上限，请改用统一零件或传送带。");
                    row.RemoveAt(row.Count - 1);
                }
            }

            draft.CountFleet(inventory);
            draft.Bill = inventory.Used;
            draft.Short = inventory.Miss;
            draft.Reason = (ore ? "原矿加工" : "统一零件") + (delivery ? " · 集中配送" : " · 共用带");
            return draft;
        }
    }

    internal sealed partial class Layout
    {
        const int Iron = GameIds.IronIngot, Magnet = GameIds.Magnet, Copper = GameIds.CopperIngot, Gear = GameIds.Gear, Coil = GameIds.MagneticCoil, Board = GameIds.CircuitBoard;
        const int IronOre = GameIds.IronOre, CopperOre = GameIds.CopperOre, Stone = GameIds.Stone;
        static int Brick(Stock s)
        {
            Request f;
            return s.Prep.TryGetValue(4, out f) ? f.Product : -1;
        }

        internal static bool CanSmelt(IEnumerable<Request> requests, Stock s)
        {
            int brick = Brick(s);
            var allowed = new HashSet<int>
            {
                Iron,
                Board,
                Coil,
                Gear,
                brick
            };
            var inputs = requests.SelectMany(q => q.Input).Distinct().ToArray();
            if (!inputs.Contains(Iron) || inputs.Any(i => !allowed.Contains(i)))
                return false;
            var required = new List<int>
            {
                1
            };
            if (inputs.Contains(Gear))
                required.Add(5);
            if (inputs.Contains(brick))
                required.Add(4);
            if (inputs.Contains(Board))
                required.AddRange(new[] { 3, 50 });
            if (inputs.Contains(Coil))
                required.AddRange(new[] { 2, 3, 6 });
            return required.All(key => s.Prep.ContainsKey(key)) && Stock.Pools[1].Any(s.Unlocked);
        }

        // Every external material has exactly one marked entry per row. Internal
        // belts are deliberately unmarked so that only actual imports appear as ports.
        sealed class Tap
        {
            public End Port;
            public int X;
            public Tap(BlueprintBuilding b, int side, int slot = 0)
            {
                Port = new End(b, side, slot);
                X = (int)Math.Round(Port.X);
            }
        }

        sealed class Track
        {
            public int Item, Y;
            public bool FromRight;
            public List<Tap> From = new List<Tap>(), To = new List<Tap>();
            public Track(int id, int y)
            {
                Item = id;
                Y = y;
            }

            public void Load(BlueprintBuilding b, int side, int slot = 0)
            {
                To.Add(new Tap(b, side, slot));
            }

            public void Supply(BlueprintBuilding b, int side, int slot = 0)
            {
                From.Add(new Tap(b, side, slot));
            }
        }

        // Allocate the three sockets on each face together. Opposing sorters
        // must not occupy the same half-tile even when their building slots differ.
        sealed class Lane
        {
            public Track T;
            public bool External;
            public int First, Last, Dir, Min, Max;
        }

        sealed class Link
        {
            public Tap Tap;
            public End Start;
            public Lane Lane;
            public bool Source;
            public float Low, High;
        }

        readonly List<Lane> tracks = new List<Lane>();
        void Wire(Track t, int first, int last, bool external = false)
        {
            tracks.Add(new Lane { T = t, First = first, Last = last, External = external, Dir = first <= last ? 1 : -1 });
        }

        int effort;
        bool Assign(Link[] links, int index)
        {
            if (index == links.Length)
                return true;
            if (++effort > 8000)
                return false;
            var current = links[index];
            var lane = current.Lane;
            var face = current.Start.Slot / 3;
            int initial = current.Start.Slot % 3 - 1;
            for (int attempt = -1; attempt < 3; attempt++)
            {
                int shift = attempt < 0 ? initial : attempt == 0 ? 0 : attempt == 1 ? -1 : 1;
                if (attempt >= 0 && (initial == shift || current.Start.B.itemId == GameIds.SmallStorage))
                    continue;
                var port = new End(current.Start.B, face, shift);
                int x = (int)Math.Round(port.X);
                if (lane.External && x < lane.First)
                    continue;
                int minX = Math.Min(x, lane.Min), maxX = Math.Max(x, lane.Max);
                bool blocked = false;
                for (int previousIndex = index - 1; previousIndex >= 0; previousIndex--)
                {
                    var prior = links[previousIndex];
                    var priorLane = prior.Lane;
                    if (priorLane != lane && priorLane.T.Y == lane.T.Y && priorLane.Min <= maxX && priorLane.Max >= minX)
                    {
                        blocked = true;
                        break;
                    }

                    if (priorLane == lane &&
                        prior.Source != current.Source &&
                        !lane.External &&
                        lane.T.From.Count == 1 &&
                        (prior.Tap.X - x) * (current.Source ? 1 : -1) * lane.Dir < 0)
                    {
                        blocked = true;
                        break;
                    }

                    if (current.High + .70f > prior.Low && prior.High + .70f > current.Low && Math.Abs(prior.Tap.Port.X - port.X) < .71f)
                    {
                        blocked = true;
                        break;
                    }
                }

                if (blocked)
                    continue;
                int oldMin = lane.Min, oldMax = lane.Max;
                lane.Min = minX;
                lane.Max = maxX;
                current.Tap.Port = port;
                current.Tap.X = x;
                if (Assign(links, index + 1))
                    return true;
                lane.Min = oldMin;
                lane.Max = oldMax;
            }

            return false;
        }

        bool Connect(bool through, bool tight=false)
        {
            var links = new List<Link>();
            foreach (var piece in parts)
                if (Stock.Arms.Contains(piece.itemId) && Math.Abs(piece.localOffset_x2 - piece.localOffset_x) < .01f)
                {
                    var fixedTap = new Tap(piece, 0);
                    fixedTap.Port.X = piece.localOffset_x;
                    var placeholder = new Lane
                    {
                        Min = 999,
                        Max = -999,
                        T = new Track(0, -999)
                    };
                    links.Add(new Link { Lane = placeholder, Tap = fixedTap, Low = Math.Min(piece.localOffset_y, piece.localOffset_y2), High = Math.Max(piece.localOffset_y, piece.localOffset_y2) });
                }

            int locked = links.Count;
            var free = new List<Link>();
            foreach (var lane in tracks)
            {
                lane.Min = lane.External ? lane.First : 999;
                lane.Max = through ? lane.Last : lane.External ? lane.First : -999;
                foreach (bool source in new[]
                {
                    true,
                    false
                }

                )
                    foreach (var tap in source ? lane.T.From : lane.T.To)
                    {
                        free.Add(new Link { Lane = lane, Tap = tap, Start = tap.Port, Source = source, Low = Math.Min(lane.T.Y, tap.Port.Y), High = Math.Max(lane.T.Y, tap.Port.Y) });
                    }
            }

            var order = free.OrderBy(t => t.Start.B.localOffset_x).ThenBy(t => t.Start.B.localOffset_y).ThenBy(t => t.Start.Slot);
            // Reserve the contested faces between the two rows before
            // spending the search budget on unconstrained intake arms.
            if (tight)
            {
                var counts = free.GroupBy(t => new { t.Start.B, Face = t.Start.Slot / 3 })
                    .ToDictionary(g => g.Key, g => g.Count());
                links.AddRange(order.OrderBy(t => t.Lane.External)
                    .ThenByDescending(t => counts[new { t.Start.B, Face = t.Start.Slot / 3 }])
                    .ThenByDescending(t => t.Source));
            }
            else links.AddRange(order);
            var ports = links.ToArray();
            if (!Assign(ports, locked))
                return false;
            if (tight) TrimTrackEnds(ports, locked);
            foreach (var lane in tracks)
            {
                int first = lane.Dir > 0 ? lane.Min : lane.Max, last = lane.Dir > 0 ? lane.Max : lane.Min;
                if (!lane.External && !lane.T.From.Any(t => t.X == first))
                    return false;
                // Intake bounds are allocated left to right. Orient the
                // actual belt (including the marked head) only after trim.
                if (lane.External && lane.T.FromRight) DrawWire(lane.T, last, first, true);
                else DrawWire(lane.T, first, last, lane.External);
            }

            return true;
        }

        bool shortLinks;
        void DrawWire(Track track, int first, int last, bool external = false)
        {
            if (track.To.Count == 0 && !external)
                throw new InvalidDataException("空的供料线");
            int direction = first <= last ? 1 : -1;
            var line = new Dictionary<int, BlueprintBuilding>();
            BlueprintBuilding prior = null;
            // In a clear straight run two 1.5-grid links span three squares.
            // Keep every sorter tap on its exact integer square.
            var taps = new HashSet<int>(track.To.Concat(track.From).Select(a => a.X));
            for (int x = first;; x += direction)
            {
                var cell = Piece(s.Take(Stock.Belts), x, track.Y, direction > 0 ? 90 : 270);
                cell.inputToSlot = cell.outputToSlot = 1;
                if (prior != null)
                {
                    prior.outputObj = cell;
                    prior.tempOutputObjIdx = cell.index;
                }
                else if (external)
                    cell.parameters = new[]
                    {
                        track.Item,
                        0
                    };
                prior = cell;
                line[x] = cell;
                if (x == last)
                    break;
                if (shortLinks && Math.Abs(last - x) >= 3 && !taps.Contains(x + direction) && !taps.Contains(x + 2 * direction))
                {
                    var mid = Piece(s.Take(Stock.Belts), x + 1.5f * direction, track.Y, direction > 0 ? 90 : 270);
                    mid.inputToSlot = mid.outputToSlot = 1;
                    prior.outputObj = mid;
                    prior.tempOutputObjIdx = mid.index;
                    prior = mid;
                    x += 2 * direction;
                }
            }

            foreach (var tap in track.From)
                Arm(tap.Port, new End(line[tap.X], tap.Port.X), track.Item);
            foreach (var tap in track.To)
                Arm(new End(line[tap.X], tap.Port.X), tap.Port, track.Item);
        }

        void Intake(Track line, int left, bool delivery, int boxY = 0)
        {
            if (delivery)
            {
                var depot = Store(left, boxY, line.Item, true, true);
                int side = boxY < line.Y ? 0 : 2;
                line.Supply(depot, side);
                // A single Mk.I sorter can be fully consumed by the first machine.
                if (line.To.Count >= 2 || line.Item == CopperOre)
                    line.Supply(depot, side, side == 0 ? 1 : -1);
                if (line.To.Count >= 3)
                {
                    line.Supply(depot, side, side == 0 ? -1 : 1);
                    left--;
                }
            }

            Wire(line, left, line.To.Max(a => a.X), true);
        }

        // Two independent outputs where consumers lie on both sides of a producer.
        // This avoids an unsorted sushi belt or a splitter occupying the machine row.
        void Branch(Track track, BlueprintBuilding source)
        {
            int origin = (int)source.localOffset_x;
            foreach (int dir in new[]
            {
                -1,
                1
            }

            )
            {
                var arm = new Track(track.Item, track.Y);
                arm.To = track.To.Where(t => (t.X - origin) * dir > 0).ToList();
                if (arm.To.Count == 0)
                    continue;
                arm.Supply(source, 2, -dir);
                int end = dir == 1 ? arm.To.Max(t => t.X) : arm.To.Min(t => t.X);
                Wire(arm, origin + dir, end);
            }

            if (track.To.Any(t => t.X == origin))
                throw new InvalidDataException("内部材料未分配出口");
        }

        void Output(BlueprintBuilding machine, Request order, int side, int distance, bool freeSide = false)
        {
            var chest = Store((int)machine.localOffset_x + (side == 1 ? distance : 0), (int)machine.localOffset_y + (side == 0 ? distance : side == 2 ? -distance : 0), order.Product, false, s.SupplyOutputs);
            Arm(new End(machine, side, 0), new End(chest, (side + 2) % 4, 0), order.Product);
            if ((freeSide || distance == 4) && (s.SupplyOutputs && order.Kind == 1 || s.Variant >= 16 && side != 1))
            {
                Arm(new End(machine, side, 1), new End(chest, (side + 2) % 4, -1), order.Product);
            }

            // Upstream belt modules have an outgoing stub facing away from the
            // shared bus. Wide six-material rows use side boxes in a narrow gap.
            if (s.BeltOutputs && side != 1)
            {
                int dy = side == 0 ? 1 : -1;
                var head = Piece(s.Take(Stock.Belts), chest.localOffset_x, chest.localOffset_y + 2 * dy, side == 0 ? 0 : 180);
                var tail = Piece(s.Take(Stock.Belts), chest.localOffset_x, chest.localOffset_y + 3 * dy, side == 0 ? 0 : 180);
                head.inputToSlot = head.outputToSlot = tail.inputToSlot = tail.outputToSlot = 1;
                head.outputObj = tail;
                head.tempOutputObjIdx = tail.index;
                Arm(new End(chest, side, 0), new End(head, chest.localOffset_x), order.Product);
            }
        }

        internal BlueprintData SmallDepot(Request q)
        {
            DepotRow(new Run(q, true), 0);
            PowerStrip();
            return Finish(new List<Request> { q }, true);
        }

        internal BlueprintData Strip(List<Request> orders, StripInfo info)
        {
            var bridge = info.Ore && shopPlan==null ? Bridge(orders, s) : null;
            if (info.Ore &&
                !info.Delivery &&
                s.Shape == 0 &&
                orders.Count == 2 &&
                orders.Any(o => o.Recipe == RecipeIds.BasicBelt &&
                o.Product == GameIds.BeltI) &&
                orders.Any(o => o.Recipe == RecipeIds.BasicSorter &&
                o.Product == GameIds.SorterI))
            {
                info.Form = 5;
                StarterRow(orders, info);
            }
            else if (s.Balanced && info.Ore && orders.Count == 3)
                PriorityRow(orders, info);
            else if (info.Form == 3)
                Through(orders, info);
            else if (info.Form == 2)
            {
                var split = Pair(orders);
                if (split == null)
                {
                    if (s.Shape != 2)
                        return null;
                    info.Form = 1;
                    Components(orders, info);
                }
                else
                    TwoSides(split, info);
            }
            else if (bridge != null)
                BridgeRow(bridge, info);
            else if (info.Ore)
                OreRow(orders, info);
            else
                Components(orders, info);
            shortLinks = s.IntegratedMall || s.Balanced || info.Form == 5 || s.Variant % 2 == 1;
            if (!Connect(info.Form == 3))
                return null;
            if (info.Form == 3)
            {
                // A pole never occupies the right seam of an expansion module.
                for (int j = 0; j < orders.Count; j += 2)
                    Piece(s.Take(new[] { GameIds.TeslaTower }), 4 * j + (j + 1 < orders.Count ? 2 : -2), 0);
            }
            else
                PowerStrip();
            var data = Finish(info.Orders, info.Delivery);
            string inputs = string.Join("、", info.Feeds.Select(s.Name).ToArray());
            string products = string.Join("、", info.Orders.Select(o => s.Name(o.Product)).Distinct().ToArray());
            string desc = (info.Ore ? "原矿共线" : info.Form == 3 ? "五带续接" : info.Form == 2 ? "双排共线" : "单排共线") + "  ·  "
                + (info.Delivery ? "左端需求箱接外部供应，另补配送运输机。" : "左端按带头图标进料。")
                + "\n从上到下  " + inputs + "\n成品  " + products
                + "。成品箱限两格，请接电网。";
            if (info.Form == 3)
                desc = "续接时将左端五条带重叠到上一段最右一格。\n" + desc;
            data.desc = desc.Length <= 190 ? desc : desc.Substring(0, 189) + "…";
            info.Upstream = data.buildings.Count(b => b.recipeId > 0) - orders.Count;
            return data;
        }

        static int[] Materials(IEnumerable<Request> orders)
        {
            // Common and high-demand components get the closest ports.
            return orders.SelectMany(q => q.Input.Select((id, i) => new { Id = id, Qty = q.Qty[i] }))
                .GroupBy(q => q.Id)
                .OrderByDescending(g => g.Count())
                .ThenByDescending(g => g.Sum(q => q.Qty))
                .ThenBy(g => g.Key)
                .Select(g => g.Key).ToArray();
        }

        void Components(List<Request> orders, StripInfo info)
        {
            int[] mats = Materials(orders);
            if (s.Variant > 0 && s.Variant < 16)
                mats = mats.Skip((s.Variant / 2) % mats.Length).Concat(mats.Take((s.Variant / 2) % mats.Length)).ToArray();
            int materialCount = mats.Length;
            bool wide = materialCount == 6;
            int[] rows = wide ? new[]
            {
                2,
                -2,
                3,
                -3,
                4,
                -4
            }

            : new[]
            {
                2,
                3,
                4,
                -2,
                -3
            };
            int[] slots = wide ? new[]
            {
                0,
                0,
                -1,
                1,
                1,
                -1
            }

            : new[]
            {
                0,
                -1,
                1,
                1,
                -1
            };
            var tracks = mats.Select((id, i) => new Track(id, rows[i])).ToArray();
            // Removing a material from the tail shortens its belt by a whole pitch.
            // For each subset of the at most six live belts, find the least expensive
            // order in which to retire them. Compare exact costs including port offsets.
            var jobs = OrderComponents(orders, mats, wide ? 7 : 4);
            if (s.Variant % 4 == 2)
                jobs = jobs.OrderBy(q => s.Pattern(q.Product)).ToList();
            if (s.Variant % 4 == 3)
                jobs.Reverse();
            info.Orders = jobs;
            info.Feeds = tracks.OrderByDescending(f => f.Y).Select(f => f.Item).ToArray();
            int x = 0;
            foreach (var job in jobs)
            {
                var machine = Machine(job, x, 0);
                for (int i = 0; i < materialCount; i++)
                    if (job.Input.Contains(mats[i]))
                        tracks[i].Load(machine, rows[i] > 0 ? 0 : 2, slots[i]);
                Output(machine, job, wide ? 1 : 2, wide ? 4 : materialCount >= 5 ? 5 : 4, materialCount <= 3);
                x += wide ? 7 : 4;
            }

            int top = 0, bottom = 0;
            foreach (var track in tracks)
            {
                int port = track.Y > 0 ? top++ : bottom++;
                int chestY = track.Y > 0 ? (materialCount <= 2 ? 5 : 6) : wide ? -6 : -5;
                int start = info.Delivery ? -4 - 4 * port : -1;
                Intake(track, start, info.Delivery, chestY);
            }
        }

        static List<Request> OrderComponents(List<Request> orders, int[] items, int pitch)
        {
            int full = (1 << items.Length) - 1;
            int[] mask = orders.Select(q => q.Input.Sum(i => 1 << Array.IndexOf(items, i))).ToArray();
            int[] cost = new int[full + 1], choice = new int[full + 1];
            for (int used = full - 1; used >= 0; used--)
            {
                int live = mask.Count(bits => (bits & ~used) != 0);
                cost[used] = int.MaxValue;
                for (int j = 0; j < mask.Length; j++)
                {
                    int next = used | mask[j];
                    if (next == used)
                        continue;
                    int extra = 0;
                    for (int i = 0; i < items.Length; i++)
                        if (((next ^ used) & (1 << i)) != 0)
                            extra++;
                    int score = cost[next] + extra * (1 + (live - 1) * pitch);
                    if (score < cost[used])
                    {
                        cost[used] = score;
                        choice[used] = j;
                    }
                }
            }

            var result = new List<Request>();
            for (int used = 0; used != full;)
            {
                int j = choice[used], next = used | mask[j];
                result.Add(orders[j]);
                for (int i = 0; i < orders.Count; i++)
                    if (i != j && (mask[i] & ~used) != 0 && (mask[i] & ~next) == 0)
                        result.Add(orders[i]);
                used = next;
            }

            result.Reverse();
            return result;
        }

        // Rear bank makes plates, boards and coils. Two end machines feed the
        // short front segments. All finished items face the same aisle.
        void OreRow(List<Request> orders, StripInfo info)
        {
            int brick = Brick(s);
            Request wireless=shopPlan==null?null:orders.FirstOrDefault(q=>q.Product==GameIds.WirelessTower);
            bool glass=shopPlan!=null&&orders.Any(q=>q.Input.Contains(GameIds.Glass));
            var goods = new HashSet<int>(orders.SelectMany(j => j.Input));
            if(wireless!=null)goods.Add(Coil);
            bool stone = goods.Contains(brick), gears = goods.Contains(Gear), board = goods.Contains(Board), coil = goods.Contains(Coil);
            bool split = orders.Any(j => j.Input.Contains(brick) && j.Input.Contains(Gear));
            var jobs = orders.Where(q=>q!=wireless).OrderBy(q=>glass&&q.Input.Contains(GameIds.Glass)?-1:q.Input.Contains(brick) ? 0 : q.Input.Contains(Gear) ? 2 : 1)
                .ThenBy(q => q.Input.Contains(Board) ? 0 : q.Input.Contains(Coil) ? 1 : 2)
                .ThenBy(q => q.Product).ToList();
            info.Orders = jobs;
            var iron = new Track(Iron, 4);
            // When coils carry the heavier load, move that belt one tile
            // closer and let the two output arms feed opposite halves.
            var boards = new Track(Board, nearCoils ? 2 : 3);
            var coils = new Track(Coil, nearCoils ? 3 : 2);
            var bricks = new Track(brick, -2);
            var wheels = new Track(Gear, split ? -3 : -2);
            var ore = new Track(IronOre, 8);
            var copper = new Track(CopperOre, 9);
            int x = (stone ? 4 : 0) + (glass ? 4 : 0);
            BlueprintBuilding furnaceGlass=null;
            if(glass){
                furnaceGlass=ShopMachine(GameIds.Glass,x-4,0);
                var inbound=new Track(Stone,2);
                inbound.Load(furnaceGlass,0);
                Wire(inbound,x-7,x-4,true);
            }
            foreach (var job in jobs)
            {
                var machine = Machine(job, x, 0);
                if (job.Input.Contains(Iron))
                    iron.Load(machine, 0);
                if(glass&&job.Input.Contains(GameIds.Glass))
                    Arm(new End(furnaceGlass,1,0),new End(machine,3,0),GameIds.Glass);
                if (job.Input.Contains(Board))
                    boards.Load(machine, 0, -1);
                if (job.Input.Contains(Coil))
                    coils.Load(machine, 0, 1);
                if (job.Input.Contains(brick))
                    bricks.Load(machine, 2, 1);
                if (job.Input.Contains(Gear))
                    wheels.Load(machine, 2, -1);
                Output(machine, job, 2, split ? 5 : 4);
                x += 4;
            }

            if (stone)
            {
                var kiln = Machine(s.Prep[4], 0, 0);
                // Side transfer uses a belt endpoint directly west of the furnace.
                if (info.Delivery)
                {
                    var bin = Store(-4, 0, Stone, true, true);
                    Arm(new End(bin, 1, 0), new End(kiln, 3, 0), Stone);
                }
                else
                {
                    var entry = Piece(s.Take(Stock.Belts), -3, 0, 90);
                    var end = Piece(s.Take(Stock.Belts), -2, 0, 90);
                    entry.inputToSlot = entry.outputToSlot = end.inputToSlot = end.outputToSlot = 1;
                    entry.parameters = new[]
                    {
                        Stone,
                        0
                    };
                    entry.outputObj = end;
                    entry.tempOutputObjIdx = end.index;
                    Arm(new End(end, -2), new End(kiln, 3, 0), Stone);
                }

                bricks.Supply(kiln, 2);
                Wire(bricks, 0, bricks.To.Max(a => a.X));
            }

            if (gears)
            {
                var wheel = Machine(s.Prep[5], x, 0);
                iron.Load(wheel, 0);
                wheels.Supply(wheel, 2);
                Wire(wheels, x, wheels.To.Min(a => a.X));
            }

            if(wireless!=null){
                WirelessEnd(wireless,x+(gears?4:0),iron,coils);
                jobs.Add(wireless);
            }
            int plateCount = Math.Max(1, Math.Min(5, (orders.Count + 2) / 3));
            // Boards can draw every plate from a short single-furnace strip,
            // leaving the gear assembler dry until the board consumers fill.
            // Feed the shared belt again between the first two consumers.
            if (board && gears && (orders.Count <= 3 || shopPlan!=null&&shopPlan.Nodes[Iron].Rate>80))
                plateCount = Math.Max(plateCount, 3);
            int last = -1;
            for (int j = 0; j < plateCount; j++)
            {
                last = -1 + j * 3;
                if (last >= iron.To.Max(t => t.X) && j > 0)
                    break;
                var furnace = Machine(s.Prep[1], last, 6);
                ore.Load(furnace, 0);
                iron.Supply(furnace, 2, last % 4 == 0 ? 1 : 0);
            }

            int edge = (int)iron.From.Last().Port.B.localOffset_x;
            if (board)
            {
                int boxX = edge + (nearCoils ? 8 : 4);
                while (boxX % 4 != 1)
                    boxX++;
                var circuit = Machine(s.Prep[50], boxX, 6);
                iron.Load(circuit, 2);
                Branch(boards, circuit);
                var smelt = Machine(s.Prep[3], boxX + (coil ? 5 : 4), 6);
                copper.Load(smelt, 0);
                Arm(new End(smelt, 3, 0), new End(circuit, 1, 0), Copper);
                if (coil)
                    CoilPair(boxX + 10, smelt, ore, coils);
            }
            else if (coil)
            {
                int machineX = edge + 8;
                while (machineX % 4 != 3)
                    machineX++;
                var smelt = Machine(s.Prep[3], machineX - 4, 6);
                copper.Load(smelt, 0);
                CoilPair(machineX, smelt, ore, coils);
            }

            Wire(iron, iron.From.Min(t => t.X), iron.To.Max(t => t.X));
            Intake(ore, info.Delivery ? -5 : -3, info.Delivery, 6);
            if (board || coil)
                Intake(copper, info.Delivery ? -9 : -3, info.Delivery, 6);
            var feed = new List<int>();
            if (board || coil)
                feed.Add(CopperOre);
            feed.Add(IronOre);
            if (stone || glass || wireless!=null)
                feed.Add(Stone);
            info.Feeds = feed.ToArray();
        }

        void CoilPair(int x, BlueprintBuilding copper, Track ore, Track coils)
        {
            var coil = Machine(s.Prep[6], x, 6);
            var magnet = Machine(s.Prep[2], x + 4, 6);
            ore.Load(magnet, 0);
            Arm(new End(copper, 1, 0), new End(coil, 3, 0), Copper);
            Arm(new End(magnet, 3, 0), new End(coil, 1, 0), Magnet);
            if(shopPlan!=null&&shopPlan.Nodes[Magnet].Machines.Count>1){
                var supplement=Machine(s.Prep[2],x,10);
                ore.Load(supplement,2,1);
                Arm(new End(supplement,2,0),new End(coil,0,0),Magnet);
            }
            Branch(coils, coil);
        }

        // Search only vacant cells. Power is shared between rows. No pole is
        // put on a belt or inside a sorter path. Positions are integer grid cells.
        void PowerStrip()
        {
            var blocked = new HashSet<int>();
            var target = new List<float[]>();
            int left = 999, right = -999, bottom = 999, top = -999;
            foreach (var piece in parts)
            {
                int x = (int)Math.Round(piece.localOffset_x), y = (int)Math.Round(piece.localOffset_y);
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                bottom = Math.Min(bottom, y);
                top = Math.Max(top, y);
                if (Stock.Belts.Contains(piece.itemId))
                {
                    ReserveBelt(blocked, piece);
                    continue;
                }
                if (Stock.Arms.Contains((int)piece.itemId))
                {
                    float fromX = piece.localOffset_x, fromY = piece.localOffset_y, toX = piece.localOffset_x2, toY = piece.localOffset_y2;
                    for (int step = 0; step <= 12; step++)
                        blocked.Add(GridKey((int)Math.Round(fromX + (toX - fromX) * step / 12), (int)Math.Round(fromY + (toY - fromY) * step / 12)));
                    target.Add(new[] { (fromX + toX) * .5f, (fromY + toY) * .5f });
                }
                else
                {
                    if (piece.recipeId > 0 || piece.itemId == GameIds.Dispenser || piece.itemId == GameIds.SprayCoater || piece.itemId == Piler)
                        target.Add(new[] { piece.localOffset_x, piece.localOffset_y });
                    int pad = piece.recipeId > 0 || piece.itemId == GameIds.SmallStorage || Junction(piece.itemId) ? 1 : 0;
                    bool chemical = piece.itemId == GameIds.ChemicalPlant ||
                        piece.itemId == GameIds.QuantumChemicalPlant || piece.itemId == GameIds.Refinery;
                    bool lab = piece.itemId == GameIds.MatrixLab || piece.itemId == GameIds.SelfEvolutionLab;
                    int paddingX = piece.itemId == GameIds.ParticleCollider ? 4 : chemical ? 3 : lab ? 2 : pad;
                    int paddingY = paddingX > 1 && piece.itemId != GameIds.Refinery ? 2 : pad;
                    for (int i = x - paddingX; i <= x + paddingX; i++)
                        for (int j = y - paddingY; j <= y + paddingY; j++)
                            blocked.Add(GridKey(i, j));
                }
            }

            var sites = new List<int[]>();
            float stretch = s.Zone == null ? 1 : (float)(s.Zone.Widest / Latitude.Row);
            for (int x = left - 1; x <= right + 1; x++)
                for (int y = bottom; y <= top; y++)
                {
                    if (blocked.Contains(GridKey(x, y)))
                        continue;
                    var site = new List<int>
                    {
                        x,
                        y
                    };
                    for (int k = 0; k < target.Count; k++)
                    {
                        float dx = (target[k][0] - x) * stretch, dy = target[k][1] - y;
                        if (dx * dx + dy * dy <= 43.0f)
                            site.Add(k);
                    }

                    if (site.Count > 2)
                        sites.Add(site.ToArray());
                }

            var chosen = new List<int[]>();
            var seen = new bool[target.Count];
            int remaining = seen.Length;
            while (remaining > 0)
            {
                int[] best = null;
                int bestScore = 0;
                foreach (var candidate in sites)
                {
                    if (chosen.Any(k => (k[0] - candidate[0]) * (k[0] - candidate[0]) + (k[1] - candidate[1]) * (k[1] - candidate[1]) < 12))
                        continue;
                    int count = 0;
                    for (int j = 2; j < candidate.Length; j++)
                        if (!seen[candidate[j]])
                            count++;
                    if (count == 0)
                        continue;
                    int score = count * 100 - Math.Abs(candidate[1] - 1) - (candidate[0] < left || candidate[0] > right ? 35 : 0);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = candidate;
                    }
                }

                if (best == null)
                    throw new InvalidOperationException("供电范围不足，试试缩短这组产线。");
                chosen.Add(best);
                Piece(s.Take(new[] { GameIds.TeslaTower }), best[0], best[1]);
                for (int j = 2; j < best.Length; j++)
                    if (!seen[best[j]])
                    {
                        seen[best[j]] = true;
                        remaining--;
                    }
            }
        }
    }
}
