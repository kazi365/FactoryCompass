using System;
using System.IO;
using System.Linq;

namespace FactoryCompass
{
    internal sealed partial class Layout
    {
        bool PackingShape
        {
            get
            {
                return !s.KeepLanes && !s.IntegratedMall &&
                    (s.Routing == 3 || s.Routing == 0 && (s.Variant == 2 || s.Variant == 4 || s.Variant == 5)) &&
                    s.Unlocked(Piler) && s.Unlocked(Splitter);
            }
        }

        // Variant 5 only packs equal lanes already present in the graph.
        // Keep its original full-width product exits as a distinct option.
        bool DividePackedExits { get { return PackingShape && (s.Routing == 3 || s.Variant != 5); } }

        static int SetExtraClearance(Circuit circuit)
        {
            return circuit.PackedInputs == 4 ? 9 : circuit.Trunk ? 2 : 0;
        }

        static int StackSpace(Circuit circuit)
        {
            return circuit.PackedInputs == 4 ? 10 : circuit.Stacked ? 4 : 0;
        }

        void SelectPackedTrees(ref int splitters, ref int pilers)
        {
            // Each leaf serves exactly one row. Equal demand, a 10% reserve
            // at *every* merge and at most two levels of fan-out. Grouping
            // by material alone is unsafe for unequal downstream loads.
            var groups = paths.Where(p => !p.Finish && !p.Byproduct && !p.Trunk &&
                p.Sinks.Count == 1 && (p.External ? s.Dock == 0 || s.DockSide == 2 : p.Sources.Count == 1) &&
                p.Rate > bandwidth * .5 && p.Rate <= bandwidth * .9 + 1e-7 && p.Peak <= bandwidth * .9 + 1e-7)
                .GroupBy(p => new { p.Id, p.External, Rate = Math.Round(p.Rate, 6) })
                .OrderBy(g => g.Key.External).ThenByDescending(g => g.Count()).ToArray();
            bool westBank = false;
            foreach (var group in groups)
            {
                var lanes = group.ToArray();
                int n = lanes.Length >= 4 ? 4 : 2;
                if (lanes.Length < n || group.Key.External && westBank) continue;
                int need = 2 * (n - 1);
                if (pilers < need || splitters < need) continue;
                var trunk = lanes[0];
                trunk.Stacked = trunk.Trunk = true;
                trunk.PackedInputs = n;
                for (int i = 1; i < n; i++)
                {
                    trunk.Rate += lanes[i].Rate;
                    trunk.Sources.AddRange(lanes[i].Sources);
                    trunk.Sinks.AddRange(lanes[i].Sinks);
                    paths.Remove(lanes[i]);
                }
                westBank |= trunk.External;
                pilers -= need;
                splitters -= need;
            }
        }

        BlueprintBuilding WestPiler(Circuit net, int column, int y)
        {
            int start = net.Segments[0].Begin;
            var tip = FeedCell(null, start, y);
            tip.parameters = new[] { net.Id, (int)Math.Ceiling(net.Rate / net.PackedInputs - 1e-7) };
            for (int i = start + 1; i < column - 3; i++) tip = FeedCell(tip, i, y);
            var unit = Transfer(Piler, column - 3, y, net.Id);
            Port(unit, 3, tip);
            return FeedCell(Port(unit, 1), column - 1, y);
        }

        BlueprintBuilding PackedPair(Circuit net, int sign, int first, int top, out int bottom)
        {
            bool four = net.PackedInputs == 4;
            // Native preview rejects a piler and splitter sharing a single
            // port tile. Reserve two whole belt tiles between their stubs.
            int x = net.X - (four ? 6 * sign : 0);
            int y = net.External ? top - 4 * first : net.Segments[first].Y;
            bottom = net.External ? y - 4 : net.Segments[first + 1].Y;
            if (y - bottom < 4) throw new InvalidDataException("集装入口排距不足");
            var pair = new Circuit { X = x, Side = sign, Stacked = true };
            var a = net.External ? WestPiler(net, x, y) : Branch(pair, net.Segments[first], null);
            var b = net.External ? WestPiler(net, x, bottom) : Branch(pair, net.Segments[first + 1], null);
            a = FeedCell(a, x, y);
            for (int i = y - 1; i > bottom; i--) a = FeedCell(a, x, i);
            int inlet = sign > 0 ? 3 : 1;
            var merge = Transfer(Splitter, x, bottom, net.Id);
            Port(merge, 0, a);
            Port(merge, inlet, b);
            if (!four) return Port(merge, 2);
            var second = Transfer(Piler, x + 3 * sign, bottom, net.Id);
            second.yaw = second.yaw2 = sign > 0 ? 90 : 270;
            Port(second, inlet, FeedCell(Port(merge, 4 - inlet), x + 2 * sign, bottom));
            return FeedCell(Port(second, 4 - inlet), x + 5 * sign, bottom);
        }

        BlueprintBuilding DownTo(BlueprintBuilding tip, int y)
        {
            int x = (int)tip.localOffset_x;
            if (tip.localOffset_y <= y) throw new InvalidDataException("集装干线空间不足");
            for (int i = (int)tip.localOffset_y - 1; i > y; i--) tip = FeedCell(tip, x, i);
            return tip;
        }

        // Split 4 -> 2+2 -> 1+1/1+1. Never daisy-chain 1/2 + 1/4 + 1/8
        // taps: even with sufficient total bandwidth the final row can starve.
        BlueprintBuilding FanPair(Circuit net, Route hi, Route lo, BlueprintBuilding tip, bool first)
        {
            int sign = net.Side, x = net.X, inner = x - 5 * sign;
            int y = lo.Y + (hi.Y - lo.Y) / 2;
            if (hi.Y - lo.Y < 4) throw new InvalidDataException("集装分支排距不足");
            int face = sign > 0 ? 3 : 1;
            tip = DownTo(tip, y);
            BlueprintBuilding next = null;
            if (first)
            {
                var tap = Transfer(Splitter, x, y, net.Id);
                Port(tap, 0, tip);
                tip = Port(tap, face);
                next = Port(tap, 2);
            }
            else tip = FeedCell(FeedCell(tip, x, y), x - sign, y);
            for (int i = 2; i < 5; i++) tip = FeedCell(tip, x - i * sign, y);
            var fork = Transfer(Splitter, inner, y, net.Id);
            Port(fork, 4 - face, tip);
            var pair = new Circuit { X = inner, Side = sign };
            foreach (var branch in new[] { hi, lo })
            {
                int dy = branch == hi ? 1 : -1;
                var link = Port(fork, dy > 0 ? 0 : 2);
                for (int j = y + 2 * dy; j != branch.Y + dy; j += dy)
                    link = FeedCell(link, inner, j);
                Branch(pair, branch, FeedCell(link, inner - sign, branch.Y));
            }
            return next;
        }

        void PackedTrunk(Circuit net)
        {
            int sign = net.External ? 1 : net.Side;
            int top = net.External ? rows.Max(r => r.Y + r.Top) + 5 + (net.PackedInputs - 1) * 4 : 0;
            int y;
            var last = PackedPair(net, sign, 0, top, out y);
            var sinks = net.Segments.Where(r => !r.Out).ToArray();
            if (net.PackedInputs == 4)
            {
                last = FeedCell(last, net.X, y);
                var second = PackedPair(net, sign, 2, top, out y);
                var merge = Transfer(Splitter, net.X, y, net.Id);
                Port(merge, 0, DownTo(last, y));
                Port(merge, sign > 0 ? 3 : 1, second);
                last = FanPair(net, sinks[0], sinks[1], Port(merge, 2), true);
                FanPair(net, sinks[2], sinks[3], last, false);
            }
            else
            {
                var tap = Transfer(Splitter, net.X, sinks[0].Y, net.Id);
                Port(tap, 0, DownTo(last, sinks[0].Y));
                Branch(net, sinks[0], Port(tap, net.Side > 0 ? 3 : 1));
                last = DownTo(Port(tap, 2), sinks[1].Y);
                last = FeedCell(last, net.X, sinks[1].Y);
                Branch(net, sinks[1], FeedCell(last, net.X - net.Side, sinks[1].Y));
            }
        }
    }
}
