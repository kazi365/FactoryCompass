using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass
{
    internal sealed partial class Layout
    {
        // Band is a production segment, not a physical row. A block contains
        // one segment or a chain of adjacent machine-to-machine transfers.
        sealed class Block
        {
            internal readonly List<Band> Stages = new List<Band>();
            internal int Width, Level, Top, Bottom, X, Y;
            internal int Height { get { return Top + Bottom + 1; } }
            internal void Size()
            {
                Width = 0;
                Band last = null;
                foreach (var b in Stages)
                {
                    if (last != null) Width++;
                    b.Offset = Width + HalfWidth(b);
                    Width = b.Offset + b.Width + HalfWidth(b) + 1;
                    last = b;
                }
                Level = Stages.Max(b => b.N.Level);
                Top = Stages.Max(b => b.Top);
                Bottom = Stages.Max(b => b.Bottom);
            }
        }

        sealed class Shelf
        {
            internal readonly List<Block> Blocks = new List<Block>();
            internal int Width, Top, Bottom;
        }

        static int HalfWidth(Band b)
        {
            switch (b.N.Kind)
            {
                case 2: return 2;
                case 3: case 5: return 3;
                case 4: return 5;
                default: return 1;
            }
        }

        int targetSpan;
        int ShelfSpan(SupplyChain plan)
        {
            int cells = plan.Steps.Sum(n => (Pitch(n.Kind) * n.Machines.Count + 3) *
                (PadY(n.Kind) * 2 + Math.Max(1,n.Recipe.In.Length)));
            double aspect = s.Shelves % 3 == 1 ? 1.1 : s.Shelves % 3 == 2 ? 1.65 : .78;
            return Math.Max(9, (int)Math.Round(Math.Max(Math.Sqrt(cells * aspect), cells / 43.0)));
        }

        List<Block> Blocks()
        {
            var map = rows.ToDictionary(b => b, b => new Block());
            foreach (var b in rows) { map[b].Stages.Add(b); map[b].Size(); }
            // A single-consumer, unsprayed connection can own a horizontal
            // pair of sockets. Never bypass a coater or split a shared feed.
            foreach (var c in paths.Where(c => c.Sources.Count == 1 && c.Sinks.Count == 1 &&
                !c.Finish && !c.External && !c.Byproduct && !c.Sinks[0].Spray).ToList())
            {
                var a = c.Sources[0].Row; var b = c.Sinks[0].Row;
                var left = map[a]; var right = map[b];
                if (a.N.Kind > 1 || b.N.Kind > 1 || a.Jobs.Count != 1 || b.Jobs.Count != 1 ||
                    left == right || left.Width + right.Width + 1 > targetSpan) continue;
                if (left.Stages.Last() == a && right.Stages.First() == b)
                    left.Stages.AddRange(right.Stages);
                else if (left.Stages.First() == a && right.Stages.Last() == b)
                    left.Stages.InsertRange(0,right.Stages);
                else continue;
                foreach (var stage in right.Stages) map[stage] = left;
                left.Size();
                joinsDirect.Add(c);
                paths.Remove(c);
            }
            return rows.Select(b => map[b]).Distinct().ToList();
        }

        // Fill a shelf by height and waste, breaking ties by graph affinity.
        // Alternate the sweep so an unfinished dependency stays at the fold.
        List<Shelf> Shelves(List<Block> blocks, int width, int gap)
        {
            var owner = new Dictionary<Band, Block>();
            foreach (var block in blocks) foreach (var b in block.Stages) owner[b] = block;
            var near = blocks.ToDictionary(b => b, b => new HashSet<Block>());
            foreach (var c in paths)
            {
                var users = c.Sources.Concat(c.Sinks).Where(p=>owner.ContainsKey(p.Row)).Select(p => owner[p.Row]).ToArray();
                foreach (var a in users) foreach (var b in users) if (a != b) near[a].Add(b);
            }
            var todo = blocks.OrderByDescending(b => b.Level).ThenByDescending(b => b.Width).ToList();
            var result = new List<Shelf>();
            Block prev = null;
            while (todo.Count > 0)
            {
                var line = new Shelf();
                while (true)
                {
                    var next = todo.Where(b => line.Width == 0 || line.Width + gap + b.Width <= width)
                        .OrderBy(b => (prev != null && near[prev].Contains(b) ? -6 : 0) +
                            (line.Width == 0 ? 0 : Math.Abs(line.Top - b.Top) + Math.Abs(line.Bottom - b.Bottom)) -
                            2 * b.Level - (s.Shelves % 2 == 0 ? .25 * b.Width : 0)).FirstOrDefault();
                    if (next == null) break;
                    todo.Remove(next);
                    if (line.Width > 0) line.Width += gap;
                    line.Width += next.Width;
                    line.Blocks.Add(next);
                    line.Top = Math.Max(line.Top,next.Top);
                    line.Bottom = Math.Max(line.Bottom,next.Bottom);
                    prev = next;
                }
                if (result.Count % 2 != 0) line.Blocks.Reverse();
                result.Add(line);
            }
            return result;
        }

        // Coated inputs cross the central spine. A weighted two-colouring
        // keeps producers and their consumers on opposite panels; balancing
        // the panels bounds height when a recipe graph is not bipartite.
        IEnumerable<Block>[] Colour(List<Block> blocks)
        {
            var links = new int[blocks.Count,blocks.Count];
            foreach (var c in paths)
                foreach (var from in c.Sources)
                    foreach (var to in c.Sinks)
                    {
                        int a = blocks.FindIndex(b=>b.Stages.Contains(from.Row));
                        int b2 = blocks.FindIndex(b=>b.Stages.Contains(to.Row));
                        links[a,b2] += to.Spray ? 4 : -2;
                        links[b2,a] += to.Spray ? 4 : -2;
                    }
            int[] panel = new int[blocks.Count];
            int balance = 0;
            for (int pass = 0; pass < 4; pass++)
            for (int j = 0; j < blocks.Count; j++)
            {
                int i = s.Shelves % 2 == 0 ? j : blocks.Count-1-j;
                int area = (blocks[i].Width+2)*blocks[i].Height;
                balance -= area * panel[i];
                double score = balance / 85.0;
                for (int k = 0; k < blocks.Count; ++k) score += links[i,k] * panel[k];
                panel[i] = score <= 0 ? 1 : -1;
                balance += area * panel[i];
            }
            return new[]{blocks.Where((b,i)=>panel[i]==1),blocks.Where((b,i)=>panel[i]==-1)};
        }

        // A tower-fed short chain can give each stage a slot on one
        // coater spine. In this case the west-facing spray inlet and the
        // sorter run are the same belt, with no intervening connector.
        bool aligned;
        bool CloseFeed { get { return aligned && !s.SelfSpray && (s.Shelves==1 || rows.Count==1); } }
        void PlaceSpine(List<Block> blocks)
        {
            drugColumn = drugLeft = s.Shelves == 1 || blocks.Count==1 ? 2 : 3;
            int y = 1;
            boardWidth = 0;
            foreach (var block in blocks.OrderBy(b=>b.Level))
            {
                block.X = drugColumn + 3;
                block.Y = y + block.Bottom;
                boardWidth = Math.Max(boardWidth,block.X + block.Width + 1);
                y += block.Height + s.Shelves - 1;
            }
            boardTop = y + 1;
        }

        int drugColumn, boardTop, boardWidth;
        void PlaceShelves(List<Block> blocks, int marginX, int marginY)
        {
            int gap = s.Shelves>=7 ? 3 + (s.Shelves % 3) : s.Shelves>=5 ? 5 : 2 + (s.Shelves % 2);
            if (s.TightShelves && !ink) gap = s.Shelves%2==0 ? 1 : 2;
            if (s.NarrowCoating) gap = Math.Min(gap,3);
            int across = Math.Max(blocks.Max(b => b.Width), ink ? targetSpan / 2 : targetSpan);
            var halves = ink ? Colour(blocks) : new[] { blocks.AsEnumerable() };
            var panels = new[] { new List<Shelf>(), new List<Shelf>() };
            int[] heights = new int[2], widths = new int[2];
            int aisle = s.Shelves>=5 ? 3 : s.Shelves % 3 == 0 ? 2 : 1;
            if (s.TightShelves && !ink) aisle = s.Shelves <= 2 ? 0 : 1;
            for (int side=0;side<halves.Length;++side)
            foreach (var line in Shelves(halves[side].ToList(),across,gap))
            {
                panels[side].Add(line);
                heights[side] += line.Top + line.Bottom + 1 + aisle;
                widths[side] = Math.Max(widths[side],line.Width);
            }
            int space = s.Shelves>=5 ? 13 : s.Shelves <= 2 ? 7 : 10;
            if (s.NarrowCoating) space = Math.Max(6,space-3);
            drugColumn = marginX + widths[0] + space;
            boardWidth = 2 * marginX + widths.Sum() + (ink ? space*2+1 : 0);
            boardTop = Math.Max(heights.Max() - aisle + 2 * marginY, 2 * coatCount + 3);
            for (int side = 0; side < panels.Length; ++side)
            {
                int y = boardTop - 1 - marginY;
                foreach (var line in panels[side])
                {
                    int slack = widths[side] - line.Width;
                    int x = side == 1 ? drugColumn + space + 1 : marginX;
                    if (!s.WestBank) x += slack / 2;
                    y -= line.Top;
                    foreach (var block in line.Blocks)
                    {
                        block.X = x; block.Y = y;
                        x += block.Width + gap;
                    }
                    y -= line.Bottom + 1 + aisle;
                }
            }
        }

        // At most two deterministic passes. Swap comparable rectangles
        // only if their incident flow paths get shorter. The two panels of
        // the drug spine keep their colour and every slot keeps its bounds.
        void ImproveBlocks(List<Block> blocks)
        {
            if (blocks.Count > 64 || aligned) return;
            var owner = blocks.SelectMany(block=>block.Stages.Select(b=>new { b,block }))
                .ToDictionary(pair=>pair.b,pair=>pair.block);
            var links = blocks.ToDictionary(b=>b,b=>new List<Block>());
            foreach (var net in paths)
            {
                var ports = net.Sources.Concat(net.Sinks).Select(r=>owner[r.Row]).Distinct().ToArray();
                for (int i=0;i<ports.Length;i++)
                    for (int j=0;j<i;j++)
                    {
                        links[ports[i]].Add(ports[j]); links[ports[j]].Add(ports[i]);
                    }
            }
            Func<Block,int> length = a => links[a].Sum(b =>
                Math.Abs(a.X-b.X+(a.Width-b.Width)/2) + Math.Abs(a.Y-b.Y));
            for (int pass=0;pass<2;pass++)
                for (int i=0;i<blocks.Count;i++)
                    for (int j=0;j<i;j++)
                    {
                        var a=blocks[i]; var b=blocks[j];
                        if (a.Width!=b.Width || a.Top!=b.Top || a.Bottom!=b.Bottom ||
                            ink && (a.X<drugColumn)!=(b.X<drugColumn)) continue;
                        int before=length(a)+length(b), x=a.X, y=a.Y;
                        a.X=b.X; a.Y=b.Y; b.X=x; b.Y=y;
                        if (length(a)+length(b) < before) continue;
                        b.X=a.X; b.Y=a.Y; a.X=x; a.Y=y;
                    }
        }

        void PlaceMachines(Block block, PatchBoard board)
        {
            foreach (var row in block.Stages)
            {
                row.Y = block.Y;
                row.Offset += block.X;
                for (int i = 0; i < row.Jobs.Count; i++)
                {
                    int x = row.Offset + i / row.Layers * row.Pitch;
                    var machine = Machine(row.Jobs[i], x, row.Y);
                    if (i % row.Layers != 0) { OnTop(machine,parts[parts.Count - 2],3); continue; }
                    if (row.N.Kind == 5) machine.yaw = machine.yaw2 = 90;
                    row.Units.Add(machine);
                    int half = row.N.Kind == 4 ? 4 : HalfWidth(row);
                    int bottom = row.N.Kind == 3 ? 1 : PadY(row.N.Kind)-1;
                    for (int u = x-half; u <= x+half; ++u)
                        for (int v = row.Y-bottom; v < row.Y+PadY(row.N.Kind); ++v)
                            board.Reserve(board.At(u,v),true);
                }
            }
        }

        sealed class TapRun
        {
            internal Route Tap;
            internal int Lo, Hi, First, Last;
            internal PatchBoard.Gap Lead;
            internal bool Makeup;
        }
        sealed class NetRun
        {
            internal Circuit Net;
            internal List<TapRun> Tracks = new List<TapRun>();
            internal PatchBoard.Gap Exit;
        }

        TapRun TapSpan(Route tap, PatchBoard board)
        {
            var b = tap.Row;
            if (tap.Dy == 0) throw new InvalidOperationException("侧向研究站出带");
            int side = tap.Dy > 0 ? 0 : 2;
            int x = (int)Math.Round(Position(b,b.Units.First(),side,tap.Port).X);
            int end = x + b.Width;
            if (aligned && tap.Spray)
            {
                x = drugColumn-1;
                tap.Dir=1;
                SprayAt(tap);
                for (int i=drugColumn;i<=drugColumn+2;++i) board.Roof(board.At(i,tap.Y));
            }
            for (int i = x; i <= end; i++) board.Reserve(board.At(i,tap.Y));
            return new TapRun { Tap = tap, Lo = board.At(x,tap.Y), Hi = board.At(end,tap.Y) };
        }

        // Pass each material through a single coater after its plain
        // consumers, before any coated consumer. The elevated drug spine is
        // shared by both panels, with no perimeter return path.
        Dictionary<Circuit,TapRun> PaintGates(PatchBoard board)
        {
            var gates = new Dictionary<Circuit,TapRun>();
            if (!ink) return gates;
            var coated = paths.Where(c => c.Sinks.Any(r => r.Spray))
                .OrderBy(c => c.Sources.Concat(c.Sinks).Average(r => r.Y)).ToArray();
            coatCount = coated.Length;
            int last = 0;
            for (int i = 0; i < coated.Length; i++)
            {
                var c = coated[i];
                int y = Math.Min(boardTop - 1 - 2 * (coated.Length-i),
                    Math.Max(last + 2,(int)Math.Round(c.Sources.Concat(c.Sinks).Average(r => r.Y))));
                last = y;
                int sign = c.Sinks.Where(r=>r.Spray).Average(r=>r.Row.Offset) < drugColumn ? -1 : 1;
                for (int k = -2; k <= 3; k++) board.Reserve(board.At(drugColumn+k*sign,y),k>=0);
                var spray = Piece(s.Take(new[] { GameIds.SprayCoater }),drugColumn + sign,y,sign == 1 ? 90 : 270);
                spray.inputFromSlot = spray.outputFromSlot = 15;
                spray.inputToSlot = spray.outputToSlot = 14;
                gates[c] = new TapRun { Lo = board.At(drugColumn-2*sign,y), Hi = board.At(drugColumn+3*sign,y) };
            }
            one.Drug = GameIds.Proliferator(s.Grade);
            if (!s.Unlocked(one.Drug) || !s.Unlocked(GameIds.SprayCoater))
                throw new InvalidOperationException("喷涂机或增产剂尚未解锁");
            one.Coaters = coatCount;
            one.PlainBottles = doseCount / Math.Max(1,s.Doses);
            one.Bottles = doseCount / s.NetDoses;
            if (one.Bottles > bandwidth) throw new InvalidOperationException("增产剂超过单带运力");
            BlueprintBuilding tip = s.SelfSpray ? SelfSprayLoop(drugColumn,0,one.Drug,true) : null;
            for (int y = s.SelfSpray ? 0 : -3; y <= last+1; ++y)
            {
                if (y >= 0) board.Roof(board.At(drugColumn,y));
                tip = FeedCell(tip,drugColumn,y,Math.Min(1,(y+3)*.5f));
                if (y == -3) tip.parameters = new[] { one.Drug,(int)Math.Ceiling(one.Bottles-1e-7) };
            }
            return gates;
        }

        // Pick each span's direction together, rather than independently
        // snaking every net around an outer corridor. The two states are
        // entry from left and entry from right. Gates are one-way.
        static void OrientSpans(NetRun run, PatchBoard board)
        {
            var c = run.Net; var tracks = run.Tracks;
            int n = tracks.Count;
            var cost = new int[n,2]; var prev = new int[n,2];
            for (int i = 0; i < n; i++)
            {
                var t = tracks[i];
                for (int dir = 0; dir < 2; dir++)
                {
                    int first = dir == 0 ? t.Lo : t.Hi;
                    int last = dir == 0 ? t.Hi : t.Lo;
                    int value = 0;
                    if (i > 0)
                    {
                        int a = cost[i-1,0] + board.Estimate(tracks[i-1].Hi,first);
                        int b = cost[i-1,1] + board.Estimate(tracks[i-1].Lo,first);
                        prev[i,dir] = a <= b ? 0 : 1;
                        value = Math.Min(a,b);
                    }
                    else if (c.External && !c.Trunk) value = board.Estimate(0,first);
                    if (i == n-1 && c.Finish) value += board.Estimate(last,0);
                    cost[i,dir] = (t.Tap == null || t.Tap.Dir==1) && dir == 1 ? 1000000 : value;
                }
            }
            int pick = cost[n-1,0] <= cost[n-1,1] ? 0 : 1;
            for (int i = n-1; i >= 0; i--)
            {
                var t = tracks[i];
                t.First = pick == 0 ? t.Lo : t.Hi;
                t.Last = pick == 0 ? t.Hi : t.Lo;
                pick = prev[i,pick];
            }
            int prior = 0;
            foreach (var t in tracks)
            {
                if (prior != 0 || c.External && !c.Trunk) t.Lead = board.Join(prior,t.First);
                prior = t.Last;
            }
            if (c.Finish) run.Exit = board.Join(prior,0);
        }

        NetRun ConnectNet(Circuit c, PatchBoard board, Dictionary<Circuit,TapRun> gates)
        {
            if ((c.Trunk && !c.Byproduct) || c.Stacked) throw new InvalidOperationException("优先分流保留干线");
            var run = new NetRun { Net = c };
            bool merge = c.Trunk;
            foreach (var group in new[] { c.Sources, c.Sinks.Where(t => !t.Spray).ToList(), c.Sinks.Where(t => t.Spray).ToList() })
            {
                if (group.Count == 0) continue;
                if (merge && group != c.Sources)
                {
                    // Reserve a flat priority splitter at the west rim.
                    // Only the short makeup head is externally supplied.
                    int mid = boardTop/2;
                    for (int x=0;x<=2;++x) for (int y=mid-1;y<=mid+1;++y)
                        board.Reserve(board.At(x,y),true);
                    run.Tracks.Add(new TapRun { Makeup=true, Lo=board.At(1,mid+1), Hi=board.At(2,mid) });
                    merge=false;
                }
                if (!aligned && group[0].Spray) run.Tracks.Add(gates[c]);
                var pending = group.Select(t => TapSpan(t,board)).ToList();
                while (pending.Count > 0)
                {
                    TapRun prior = run.Tracks.LastOrDefault();
                    var next = s.Shelves >= 7 ?
                        pending.OrderBy(t => s.Shelves % 3 == 1 ? -t.Tap.Rate :
                            s.Shelves % 3 == 2 ? t.Tap.Y : -t.Tap.Y).First() :
                        group == c.Sources || s.Shelves % 2 == 1 ?
                        pending.OrderBy(t=>t.Tap.Rate / Math.Max(1e-5,t.Tap.Row.N.Load)).First() : pending.OrderBy(t =>
                        prior == null ? board.Estimate(0,t.Lo) :
                        Math.Min(board.Estimate(prior.Lo,t.Lo),board.Estimate(prior.Hi,t.Hi))).First();
                    pending.Remove(next);
                    run.Tracks.Add(next);
                }
            }
            c.Segments = run.Tracks.Where(t=>t.Tap!=null).Select(t=>t.Tap).ToList();
            OrientSpans(run,board);
            return run;
        }

        void EmitRun(NetRun run, PatchBoard board)
        {
            BlueprintBuilding head = null, tip = null;
            Func<int,BlueprintBuilding> emit = p => {
                tip = FeedCell(tip,board.X(p),board.Y(p),board.Z(p));
                if (head == null) head = tip;
                return tip;
            };
            foreach (var t in run.Tracks)
            {
                if (t.Lead != null) foreach (int p in t.Lead.Cells) emit(p);
                if (t.Makeup)
                {
                    int mid = boardTop/2;
                    var unit = JunctionAt(Splitter,1,mid);
                    one.FeedSplitters++;
                    var makeup = FeedCell(null,0,mid);
                    makeup.parameters = new[] { run.Net.Id,(int)Math.Ceiling(run.Net.Rate-1e-7) };
                    Port(unit,3,makeup);
                    Port(unit,0,emit(t.First));
                    unit.parameters[0] = 1;
                    unit.parameters[4] = 1;
                    tip = Port(unit,1);
                    continue;
                }
                var taps = new Dictionary<int,BlueprintBuilding>();
                for (int p = t.First;; p += Math.Sign(t.Last-t.First))
                {
                    taps[board.X(p)] = emit(p);
                    if (p == t.Last) break;
                }
                if (t.Tap != null) Attach(t.Tap,taps);
            }
            if (run.Exit != null) foreach (int p in run.Exit.Cells) emit(p);
            var net = run.Net;
            if (net.External && !net.Trunk) head.parameters = new[] { net.Id,(int)Math.Ceiling(net.Rate-1e-7) };
            if (net.Finish) RecordOutput(net,tip);
        }

        void PackLine()
        {
            ink = coatCount > 0;
            var blocks = Blocks();
            aligned = ink && s.WestBank && s.Shelves<=2;
            if (!aligned) coatCount = paths.Count(c => c.Sinks.Any(r=>r.Spray));
            int border = s.WestBank && s.Shelves <= 2 ? 1 : s.Shelves <= 2 ? 2 : 4;
            if (s.TightShelves && !ink) border = s.Shelves%3==0 ? 2 : 1;
            if (aligned) PlaceSpine(blocks);
            else PlaceShelves(blocks,paths.Any(c=>c.Trunk)?5:border,border);
            if (s.TightShelves || !ink && s.Shelves >= 5) ImproveBlocks(blocks);
            if (boardWidth * boardTop > 30000) throw new InvalidOperationException("混排超出搜索范围");
            var board = new PatchBoard(boardWidth,boardTop,s.WestBank);
            foreach (var block in blocks) PlaceMachines(block,board);
            foreach (var c in joinsDirect)
            {
                var a = c.Sources[0].Row; var b = c.Sinks[0].Row;
                int side = a.Offset < b.Offset ? 1 : 3;
                Arm(new End(a.Units[0],side,0),new End(b.Units[0],4-side,0),c.Id);
                one.Linked++;
            }
            if (aligned)
            {
                for (int y=0;y<boardTop;y++) board.Roof(board.At(drugColumn,y));
                if (CloseFeed)
                {
                    // The tower can feed the ramp next to the lowest
                    // sprayer. Reserve the approach before routing outputs.
                    int feed = rows.SelectMany(b=>b.Positions).Where(r=>r.Spray).Min(r=>r.Y)-3;
                    for (int x=0;x<=drugColumn;x++) board.Reserve(board.At(x,feed));
                    board.Reserve(board.At(drugColumn,feed+1));
                }
            }
            var gates = aligned ? null : PaintGates(board);
            var nets = paths.Select(c => ConnectNet(c,board,gates)).ToList();
            board.Connect();
            foreach (var run in nets) EmitRun(run,board);
            if (aligned) Coating();
            one.Perimeter = true;
        }
    }
}
