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
        bool SharedCoating {get{return Refinement>=5;}}
        int ShelfSpan(SupplyChain plan)
        {
            int cells = plan.Steps.Sum(n => (Pitch(n.Kind) * n.Machines.Count + 3) *
                (PadY(n.Kind) * 2 + Math.Max(1,n.Recipe.In.Length)));
            double aspect = s.Shelves % 3 == 1 ? 1.1 : s.Shelves % 3 == 2 ? 1.65 : .78;
            if(Refinement>=2){
                // Search around a square using the requested aspect when
                // bounded. OrientLine still enforces the actual final limits.
                if(s.SiteWidth>0 && s.SiteHeight>0)
                    aspect=Math.Max(.5,Math.Min(2,(double)s.SiteWidth/s.SiteHeight));
                aspect*=Refinement==2?.85:Refinement==3?1.25:1;
            }
            return Math.Max(9, (int)Math.Round(Math.Max(Math.Sqrt(cells * aspect), cells / 43.0)*(s.RowScale>0?s.RowScale:1)));
        }

        // Direct links use only lateral sockets. Remove their old belt
        // taps before choosing the nearest available rails and row height.
        static void ResetTaps(Band b)
        {
            int first=PadY(b.N.Kind);
            b.Top=b.Bottom=first-1;
            int up=0,down=0;
            foreach(var tap in b.Positions.OrderByDescending(t=>t.Rate)){
                bool north=tap.Dy>0;
                tap.Port=north?up++:down++;
                tap.Dy=(north?1:-1)*(first+tap.Port);
                b.Top=Math.Max(b.Top,tap.Dy);
                b.Bottom=Math.Max(b.Bottom,-tap.Dy);
            }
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
                if(s.FoldPorts && joinsDirect.Count>=s.FoldLinks)break;
                var a = c.Sources[0].Row; var b = c.Sinks[0].Row;
                var left = map[a]; var right = map[b];
                if (a.Lower != null || b.Lower != null || a.N.Kind > 1 || b.N.Kind > 1 || a.Jobs.Count != 1 || b.Jobs.Count != 1 ||
                    c.Sinks[0].Rate*Math.Max(a.Even,b.Even)>ArmTransport.Rate(s,s.Fresh().Take(Stock.Arms),2)+1e-7 ||
                    left == right || left.Width + right.Width + 1 > targetSpan) continue;
                if (left.Stages.Last() == a && right.Stages.First() == b)
                    left.Stages.AddRange(right.Stages);
                else if (left.Stages.First() == a && right.Stages.Last() == b)
                    left.Stages.InsertRange(0,right.Stages);
                else continue;
                foreach (var stage in right.Stages) map[stage] = left;
                a.Positions.Remove(c.Sources[0]);
                b.Positions.Remove(c.Sinks[0]);
                ResetTaps(a);ResetTaps(b);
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
            foreach (var block in blocks) foreach (var b in block.Stages)
            {
                owner[b] = block;
                if (b.Lower != null) owner[b.Lower] = block;
            }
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
                        int a = blocks.FindIndex(b=>b.Stages.Contains(from.Row.Upper??from.Row));
                        int b2 = blocks.FindIndex(b=>b.Stages.Contains(to.Row.Upper??to.Row));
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
        bool CloseFeed { get { return aligned && !s.SelfSpray && (s.Shelves==1 || s.Shelves==6 || rows.Count==1); } }
        void PlaceSpine(List<Block> blocks)
        {
            drugColumn = drugLeft = s.Shelves == 1 || s.Shelves==6 || blocks.Count==1 ? 2 : 3;
            int y = 1;
            boardWidth = 0;
            foreach (var block in blocks.OrderBy(b=>b.Level))
            {
                block.X = drugColumn + 3;
                block.Y = y + block.Bottom;
                boardWidth = Math.Max(boardWidth,block.X + block.Width + 1);
                y += block.Height + (s.Shelves==6 ? 0 : s.Shelves==7 ? 2 : s.Shelves - 1);
            }
            boardTop = y + 1;
        }

        readonly List<List<Rack>> racks=new List<List<Rack>>();
        int drugColumn, boardTop, boardWidth;
        internal static int ShelfGap(int mode){
            return mode>=7 ? 3 + mode%3 : mode>=5 ? 5 : 2 + mode%2;
        }
        internal static int ShelfAisle(int mode){
            return mode>=5 ? 3 : mode%3==0 ? 2 : 1;
        }
        internal static int CoatingSpace(int pass){
            return pass==5?7:4+pass%5;
        }

        void PlaceShelves(List<Block> blocks, int marginX, int marginY)
        {
            int gap = ShelfGap(s.Shelves);
            if (s.TightShelves && !ink) gap = s.Shelves%2==0 ? 1 : 2;
            if (s.NarrowCoating) gap = Math.Min(gap,3);
            // Leave enough free tracks to reach a common coater. The dense
            // uncoated pitch often blocks the approaches to both panels.
            if(SharedCoating)gap=3+Refinement%3;
            else if(Refinement>=2)gap=Refinement==3?2:1;
            int across = Math.Max(blocks.Max(b => b.Width), ink ? targetSpan / 2 : targetSpan);
            // A shorter packing window can leave enough space for a short
            // process next to a later row rather than on a shelf by itself.
            // Keep the original belt partition and the widest block intact.
            if (Fit==RowFit.ShorterRows)
            {
                gap=Math.Min(gap,3);
                across=Math.Max(blocks.Max(b=>b.Width),targetSpan-3*Pitch(1));
            }
            var halves = ink ? Colour(blocks) : new[] { blocks.AsEnumerable() };
            var panels = new[] { new List<Shelf>(), new List<Shelf>() };
            int[] heights = new int[2], widths = new int[2];
            int aisle = ShelfAisle(s.Shelves);
            if (s.TightShelves && !ink) aisle = s.Shelves <= 2 ? 0 : 1;
            if(SharedCoating)aisle=1+Refinement%3;
            else if(Refinement>=2)aisle=Refinement==2?1:0;
            for (int side=0;side<halves.Length;++side)
            foreach (var line in Shelves(halves[side].ToList(),across,gap))
            {
                panels[side].Add(line);
                heights[side] += line.Top + line.Bottom + 1 + aisle;
                widths[side] = Math.Max(widths[side],line.Width);
            }
            int space = s.Shelves>=5 ? 13 : s.Shelves <= 2 ? 7 : 10;
            if (s.NarrowCoating || s.WestBank && s.Shelves==8) space = Math.Max(4,space-5);
            if(SharedCoating)space=CoatingSpace(Refinement);
            else if(Refinement>=2)space=Refinement==4?6:4;
            drugColumn = marginX + widths[0] + space;
            boardWidth = 2 * marginX + widths.Sum() + (ink ? space*2+1 : 0);
            boardTop = Math.Max(heights.Max() - aisle + 2 * marginY, 2 * coatCount + 3);
            for (int side = 0; side < panels.Length; ++side)
            {
                var panel=new List<Rack>();
                racks.Add(panel);
                int y = boardTop - 1 - marginY;
                foreach (var line in panels[side])
                {
                    int slack = widths[side] - line.Width;
                    int x = side == 1 ? drugColumn + space + 1 : marginX;
                    if (!s.WestBank) x += slack / 2;
                    y -= line.Top;
                    panel.Add(new Rack {Left=x, Limit=widths[side]-(s.WestBank?0:slack/2),
                        Gap=gap, Top=line.Top, Bottom=line.Bottom, Y=y, Order=line.Blocks});
                    foreach (var block in line.Blocks)
                    {
                        block.X = x; block.Y = y;
                        x += block.Width + gap;
                    }
                    y -= line.Bottom + 1 + aisle;
                }
            }
        }

        // Each shelf owns a fixed vertical envelope. Reflow the horizontal
        // intervals after every trial, including transfers between shelves.
        // Unlike a swap of equal rectangles this can move an isolated machine
        // into residual space opposite its consumer.
        sealed class Rack
        {
            internal int Left, Limit, Top, Bottom, Y, Gap;
            internal List<Block> Order;
            internal void Place()
            {
                int x=Left;
                foreach(var b in Order){b.X=x;b.Y=Y;x+=b.Width+Gap;}
            }
        }

        sealed class SpanLink
        {
            internal Block A,B;
            internal Band From,To;
            internal int X1,X2,Y1,Y2;
            internal int Measure()
            {
                X1=A.X+From.Offset+From.Width/2;
                X2=B.X+To.Offset+To.Width/2;
                Y1=A.Y;Y2=B.Y;
                if(Y1>Y2){int x=X1;X1=X2;X2=x;int y=Y1;Y1=Y2;Y2=y;}
                return Math.Abs(X1-X2)+Y2-Y1;
            }
        }
        static int Wiring(List<SpanLink> edges)
        {
            int cost=0;
            for(int i=0;i<edges.Count;i++){
                var a=edges[i];cost+=a.Measure();
                if(a.Y1==a.Y2)continue;
                for(int j=0;j<i;j++){
                    var b=edges[j];
                    if(a.Y1==b.Y1 && a.Y2==b.Y2 && (a.X1-b.X1)*(a.X2-b.X2)<0)cost+=6;
                }
            }
            return cost;
        }

        void ImproveBlocks(List<Block> blocks)
        {
            if (blocks.Count>50 || aligned) return;
            var owner=blocks.SelectMany(b=>b.Stages.Select(r=>new { b,r }))
                .ToDictionary(p=>p.r,p=>p.b);
            foreach(var r in owner.Keys.Where(r=>r.Lower!=null).ToArray())owner[r.Lower]=owner[r];
            var edges=new List<SpanLink>();
            foreach(var net in paths)
            foreach(var a in net.Sources)
            foreach(var b in net.Sinks)
                if(owner[a.Row]!=owner[b.Row])edges.Add(new SpanLink{
                    A=owner[a.Row],B=owner[b.Row],From=a.Row.Upper??a.Row,To=b.Row.Upper??b.Row});
            if (edges.Count==0 || edges.Count>100)return;
            int best=Wiring(edges), budget=280;
            foreach(var panel in racks){
                for(int pass=0;pass<2;pass++){
                    foreach(var b in panel.SelectMany(r=>r.Order).ToArray()){
                        if(b.Stages.Count>1){
                            b.Stages.Reverse();b.Size();
                            int cost=Wiring(edges);
                            if(cost<best)best=cost;
                            else {b.Stages.Reverse();b.Size();}
                        }
                        var source=panel.First(r=>r.Order.Contains(b));
                        int old=source.Order.IndexOf(b);
                        source.Order.RemoveAt(old);source.Place();
                        var chosen=source;int position=old;
                        foreach(var dest in panel){
                            if(dest!=source && (source.Order.Count==0 ||
                                Math.Abs(panel.IndexOf(dest)-panel.IndexOf(source))>1 ||
                                b.Top>dest.Top || b.Bottom>dest.Bottom ||
                                dest.Order.Sum(t=>t.Width+dest.Gap)+b.Width>dest.Limit))continue;
                            for(int i=0;i<=dest.Order.Count && budget>0;i++){
                                if(dest==source && i==old)continue;
                                budget--;
                                dest.Order.Insert(i,b);dest.Place();
                                int score=Wiring(edges);
                                if(score<best){best=score;chosen=dest;position=i;}
                                dest.Order.RemoveAt(i);dest.Place();
                            }
                        }
                        chosen.Order.Insert(position,b);chosen.Place();
                        if(budget==0)return;
                    }
                }
            }
        }

        void PlaceMachines(Block block, PatchBoard board)
        {
            foreach (var row in block.Stages)
            {
                row.Y = block.Y;
                row.Offset += block.X;
                if (row.Lower == null) continue;
                row.Lower.Y = row.Y - row.Fold.Drop;
                row.Lower.Offset = row.Offset + row.Fold.Shift;
            }
            foreach (var row in block.Stages.SelectMany(b => b.Lower == null ? new[] { b } : new[] { b, b.Lower }))
            {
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
            internal bool Makeup, Tank;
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
            if (tap.Dy == 0) {
                // A six-input lab has no free north/south socket. Its dedicated
                // east sorter needs a real, reserved belt cell on the board.
                if(!s.FoldPorts || !tap.Out || b.N.Kind!=2 || b.Units.Count!=1)
                    throw new InvalidOperationException("侧向研究站出带");
                tap.Begin = tap.End = b.Offset + 3;
                int stub=board.At(tap.Begin,b.Y);
                board.Reserve(stub);
                return new TapRun{ Tap=tap,Lo=stub,Hi=stub };
            }
            if (tap.Lane >= 0)
            {
                var at = FoldTaps(tap).Select(p => (int)Math.Round(p.X)).ToArray();
                int lo = at.Min(), hi = at.Max();
                for (int i = lo; i <= hi; i++) board.Reserve(board.At(i,tap.Y));
                return new TapRun { Tap = tap, Lo = board.At(lo,tap.Y), Hi = board.At(hi,tap.Y) };
            }
            int side = tap.Dy > 0 ? 0 : 2;
            int x = (int)Math.Round(Position(b,b.Units.First(),side,tap.Port).X);
            int end = x + b.Width;
            // Attach puts more sorters beside one that is too slow. The belt
            // has to pass their sockets at both ends of the row as well.
            foreach(int port in SparePorts(tap,side)){
                int spare=(int)Math.Round(Position(b,b.Units.First(),side,port).X);
                x=Math.Min(x,spare);
                end=Math.Max(end,spare+b.Width);
            }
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

        // The sockets that Attach takes besides the regular one, in the same
        // order and up to the same number.
        IEnumerable<int> SparePorts(Route tap,int side)
        {
            var row=tap.Row;
            if(tap.Twin!=null || tap.Shared)yield break;
            double demand=tap.Rate/row.Units.Count;
            if(tap.Extra)demand=Math.Max(demand,ColliderSidePeak(tap));
            if(row.Layers>1)demand=tap.Rate*Math.Min(row.Layers,row.Jobs.Count)/row.Jobs.Count;
            demand*=row.Even;
            int arm=s.Fresh().Take(Stock.Arms),count=row.N.Kind==3?4:3;
            Func<int,double> rate=port=>ArmTransport.Rate(s,arm,
                (int)Math.Round(Math.Abs(tap.Y-Position(row,row.Units.First(),side,port).Y)),tap.Out);
            double supplied=rate(tap.Port);
            for(int port=0;port<count && demand>supplied+1e-6;port++){
                if(row.Positions.Any(q=>q.Dy*tap.Dy>0 && q.Port==port))continue;
                supplied+=rate(port);
                yield return port;
                if(row.N.Kind>=3)yield break;
            }
        }

        double GateTarget(Circuit c)
        {
            if(Joint!=null && Joint.FollowConsumer)return c.Sinks.First(r=>r.Spray).Y;
            if(!SharedCoating || Refinement%3!=0)return c.Sources.Concat(c.Sinks).Average(r=>r.Y);
            // Bias the gate towards the last production row. If there are
            // plain consumers they must see the output before it is coated.
            var from=c.Sinks.Where(t=>!t.Spray).ToList();
            if(from.Count==0)from=c.Sources;
            var to=c.Sinks.Where(r=>r.Spray);
            double y=to.Average(r=>r.Y);
            if(from.Count==0)return y;
            double exit=from.OrderBy(t=>Math.Abs(t.Y-y)).First().Y;
            return Refinement%2==0?exit:(2*exit+y)/3;
        }

        // Pass each material through a single coater after its plain
        // consumers, before any coated consumer. The elevated drug spine is
        // shared by both panels, with no perimeter return path.
        Dictionary<Circuit,TapRun> PaintGates(PatchBoard board)
        {
            var gates = new Dictionary<Circuit,TapRun>();
            if (!ink) return gates;
            var coated = paths.Where(c => c.Sinks.Any(r => r.Spray))
                .OrderBy(GateTarget).ToArray();
            coatCount = coated.Length;
            int last = 0;
            for (int i = 0; i < coated.Length; i++)
            {
                var c = coated[i];
                int y = Math.Min(boardTop - 1 - 2 * (coated.Length-i),
                    Math.Max(last + 2,(int)Math.Round(GateTarget(c))));
                last = y;
                int sign = c.Sinks.Where(r=>r.Spray).Average(r=>r.Row.Offset) < drugColumn ? -1 : 1;
                // The output needs two straight cells. A turn on the first
                // one overlaps the native coater, even on level ground.
                int lead=Joint==null?2:1;
                for (int k = -lead; k <= 3; k++) board.Reserve(board.At(drugColumn+k*sign,y),k>=0);
                var spray = Piece(s.Take(new[] { GameIds.SprayCoater }),drugColumn + sign,y,sign == 1 ? 90 : 270);
                spray.inputFromSlot = spray.outputFromSlot = 15;
                spray.inputToSlot = spray.outputToSlot = 14;
                gates[c] = new TapRun { Lo = board.At(drugColumn-lead*sign,y), Hi = board.At(drugColumn+3*sign,y) };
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
            if(!c.Trunk && c.Sinks.Count>1 &&
                Math.Max(c.Rate,Math.Max(c.Sources.Sum(r=>r.Rate),c.Sinks.Sum(r=>r.Rate)))>bandwidth*SerialFill+1e-7)
                throw new InvalidOperationException("共用干线余量不足，改走独立近带");
            var run = new NetRun { Net = c };
            bool merge = c.Trunk;
            foreach (var group in new[] { c.Sources, c.Sinks.Where(t => !t.Spray).ToList(), c.Sinks.Where(t => t.Spray).ToList() })
            {
                if (group.Count == 0) continue;
                if (merge && group != c.Sources)
                {
                    // Reserve a flat priority splitter at the west rim.
                    // Only the short makeup head is externally supplied.
                    // While the line fills, its consumers take only outside
                    // supply, and a by-product that finds the belts full stops
                    // the machines that have to feed those same consumers. A
                    // tank ahead of the splitter holds what they make meanwhile.
                    // Only long lines, those in sections, fill for so long.
                    bool tank = s.ExitLanes != null && s.Unlocked(Tank);
                    int mid = MergeRow(board,ref tank);
                    if (tank)
                    {
                        for (int x=0;x<=4;++x) for (int y=mid+3;y<=mid+7;++y)
                            board.Reserve(board.At(x,y),true);
                        run.Tracks.Add(new TapRun { Tank=true, Lo=board.At(2,mid+7), Hi=board.At(2,mid+3) });
                    }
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
            if(Sketch!=null && Sketch.Coupled && !ReplayTracks(run,Sketch.Priority) && Sketch.Mode<0) OrderTracks(run,board);
            OrientSpans(run,board);
            return run;
        }

        // The row of a priority splitter on the west rim, as near to the middle
        // as others allow, with five rows above it for the tank.
        int MergeRow(PatchBoard board,ref bool tank)
        {
            for (;;tank=false)
            {
                int above = tank ? 7 : 1, wide = tank ? 4 : 2, middle = boardTop/2;
                foreach (int mid in Enumerable.Range(1,Math.Max(0,boardTop-above-1)).OrderBy(y=>Math.Abs(y-middle)))
                {
                    bool free = true;
                    for (int x=0;x<=wide && free;++x) for (int y=mid-1;y<=mid+above && free;++y)
                        free = !board.Taken(board.At(x,y),false) && !board.Taken(board.At(x,y),true);
                    if (free) return mid;
                }
                if (!tank) throw new InvalidOperationException("副产回用没有位置");
            }
        }

        void EmitRun(NetRun run, PatchBoard board)
        {
            BlueprintBuilding head = null, tip = null;
            // The shared spray ramp extends three cells below the panel.
            // Bring other south-facing ports to the same boundary so that
            // they still have a clear approach after the layout is rotated.
            bool extend=SharedCoating && !s.SelfSpray && s.Dock==0 && ink;
            Func<int,BlueprintBuilding> emit = p => {
                if(extend && head==null && run.Net.External && !run.Net.Trunk &&
                    board.Y(p)==0 && board.X(p)!=drugColumn && board.Z(p)==0){
                    for(int y=-3;y<0;y++){
                        tip=FeedCell(tip,board.X(p),y);
                        if(head==null)head=tip;
                    }
                }
                tip = FeedCell(tip,board.X(p),board.Y(p),board.Z(p));
                if (head == null) head = tip;
                return tip;
            };
            foreach (var t in run.Tracks)
            {
                if (t.Lead != null) foreach (int p in t.Lead.Cells) emit(p);
                if (t.Tank)
                {
                    var tank = JunctionAt(Tank,board.X(t.Hi),board.Y(t.Hi)+2);
                    Port(tank,0,emit(t.First));
                    tip = Port(tank,2);
                    continue;
                }
                if (t.Makeup)
                {
                    int mid = board.Y(t.Hi);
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
            if(extend && net.Finish && tip.localOffset_y==0 && tip.localOffset_z==0 && tip.localOffset_x!=drugColumn)
                for(int y=-1;y>=-3;y--)tip=FeedCell(tip,(int)tip.localOffset_x,y);
            if (net.External && !net.Trunk) head.parameters = new[] { net.Id,(int)Math.Ceiling(net.Rate-1e-7) };
            if (net.Finish) RecordOutput(net,tip);
        }

        // Before the expensive negotiated routing, count only projections
        // ContractAxis must keep. Padding beyond the outermost rigid center
        // is excluded. Distinct tap runs reserve disjoint belt cells and each
        // base has an arm to a pinned belt. Gaps, power and towers cost zero
        // in this optimistic bound.
        void CheckShelfRoom(List<NetRun> nets)
        {
            var xs=new bool[boardWidth];
            var ys=new bool[boardTop];
            int left=xs.Length,right=-1,low=ys.Length,high=-1,bill=0;
            foreach(var b in parts){
                if(Stock.IsBelt(b.itemId))continue;
                bill++;
                if(Stock.IsArm(b.itemId))continue;
                int x=(int)b.localOffset_x,y=(int)b.localOffset_y;
                if(x<0 || x>=xs.Length || y<0 || y>=ys.Length || x!=b.localOffset_x || y!=b.localOffset_y)continue;
                left=Math.Min(left,x);right=Math.Max(right,x);
                low=Math.Min(low,y);high=Math.Max(high,y);
                int dx=FixedPadding(b,true),dy=FixedPadding(b,false);
                for(int i=Math.Max(0,x-dx);i<=Math.Min(xs.Length-1,x+dx);i++)xs[i]=true;
                for(int i=Math.Max(0,y-dy);i<=Math.Min(ys.Length-1,y+dy);i++)ys[i]=true;
            }
            foreach(var net in nets)
            foreach(var t in net.Tracks){
                if(t.Tap==null)continue;
                var row=t.Tap.Row;
                bill+=2*row.Units.Count;
                int y=t.Tap.Y;
                if(y<0 || y>=ys.Length || row.Y<0 || row.Y>=ys.Length)continue;
                low=Math.Min(low,y);high=Math.Max(high,y);
                for(int i=Math.Min(y,row.Y);i<=Math.Max(y,row.Y);i++)ys[i]=true;
            }
            int width=0,height=0;
            for(int i=left;i<=right;i++)if(xs[i])width++;
            for(int i=low;i<=high;i++)if(ys[i])height++;
            if(width*height>MaxArea || bill>MaxParts)
                throw new InvalidOperationException("固定设备和分拣接点已超过候选上限");
        }

        List<Block> PrepareShelves(bool blocksOnly=false)
        {
            ink = coatCount > 0;
            var blocks = Blocks();
            aligned = ink && s.WestBank && (s.Shelves<=2 || SeparateFolds);
            // Inline sprayers are only appropriate for one take-off. A
            // shared net needs a single gate ahead of the whole coated run.
            if(SharedCoating && paths.Any(c=>c.Sinks.Count(t=>t.Spray)>1))aligned=false;
            if (!aligned) coatCount = paths.Count(c => c.Sinks.Any(r=>r.Spray));
            int border = s.WestBank && s.Shelves <= 2 ? 1 : s.Shelves <= 2 ? 2 : 4;
            if (s.TightShelves && !ink) border = s.Shelves%3==0 ? 2 : 1;
            if (s.WestBank && s.Shelves==8) border=2;
            if(SharedCoating)border=s.WestBank?2:3+Refinement%2;
            else if(Refinement>=2)border=Refinement==2?1:2;
            if(blocksOnly)return blocks;
            if(Sketch!=null && Joint!=null){
                RestoreFold(blocks);
                return blocks;
            }
            if (s.FoldPorts && Joint!=null && !ink) new FoldRows(this,blocks,Joint.Seed).Place(this,blocks,Joint.Seed);
            else if (Joint!=null) new BatchOrder(this,blocks,Joint.Seed).Arrange(this,Joint.Seed);
            else if (aligned) PlaceSpine(blocks);
            else PlaceShelves(blocks,paths.Any(c=>c.Trunk)?5:border,border);
            if (s.TightShelves || s.Shelves >= 5 && (!ink || s.Shelves%2==0)) ImproveBlocks(blocks);
            if (Fit>=RowFit.Flush && !aligned) ReflowShelves(border);
            return blocks;
        }

        List<NetRun> PinShelves(out PatchBoard board)
        {
            var blocks=PrepareShelves();
            if (boardWidth * boardTop > 30000) throw new InvalidOperationException("混排超出搜索范围");
            board = new PatchBoard(boardWidth,boardTop,s.WestBank){Hug=s.ExitLanes!=null};
            foreach (var block in blocks) PlaceMachines(block,board);
            foreach (var c in joinsDirect)
            {
                var a = c.Sources[0].Row; var b = c.Sinks[0].Row;
                int side = a.Offset < b.Offset ? 1 : 3;
                Arm(new End(a.Units[0],side,0),new End(b.Units[0],4-side,0),c.Id);
                if (ArmTransport.Rate(s,parts.Last())+1e-7<c.Sinks[0].Rate)
                    throw new InvalidOperationException("直连分拣器运力不足");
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
            var nets = new List<NetRun>();
            foreach (var path in paths) nets.Add(ConnectNet(path,board,gates));
            if(MaxArea!=int.MaxValue || MaxParts!=int.MaxValue)CheckShelfRoom(nets);
            return nets;
        }

        void PackLine()
        {
            PatchBoard board;
            var nets=PinShelves(out board);
            board.Connect();
            foreach (var run in nets) EmitRun(run,board);
            // The blocks are made of whole rows. What follows counts the machines of both halves.
            rows.AddRange(rows.Where(r => r.Lower != null).Select(r => r.Lower).ToArray());
            if (aligned) Coating();
            one.Perimeter = true;
        }
    }
}
