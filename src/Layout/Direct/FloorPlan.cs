using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass
{
    // A site is a *group* of identical machines. Coordinates describe the
    // centres of buildings, never shifted colliders. Material nets are routed
    // after placement, so unrelated groups can occupy the same row.
    internal sealed partial class FloorPlan
    {
        internal sealed class Group
        {
            internal Need Stage;
            internal int X, Y, Depth, Count, Pitch, Radius;
            internal int Width { get { return (Count - 1) * Pitch; } }
            internal int Mid { get { return X + Width / 2; } }
            internal int At(int i) { return X + i * Pitch; }
            internal double Share(int i) { return (double)Math.Min(Depth, Stage.Machines.Count - i * Depth) / Stage.Machines.Count; }
            internal Group Copy() { return (Group)MemberwiseClone(); }
        }

        internal sealed class Link
        {
            internal int From, To, Side;
            internal double Rate;
        }

        internal sealed class Lane
        {
            internal int Item, Level, Start, End;
            internal bool Vertical, Input, Output;
            internal double Rate;
            internal readonly List<Tap> Taps = new List<Tap>();
            internal int Cost { get { return Math.Abs(End - Start) + 1; } }
        }

        internal struct Tap
        {
            internal int Index, Side, Shift, Along, Ports;
            internal double Rate;
            internal bool Supply;
        }

        internal Group[] Groups;
        internal Link[] Links;
        internal Lane[] Lanes;
        internal int Cost;

        internal static List<FloorPlan> Search(SupplyChain plan, Stock stock, Func<bool> stop)
        {
            var result = new List<FloorPlan>();
            if (stock.IntegratedMall || stock.Dock != 0 || stock.Outlet != 0 || stock.Spray != 0 ||
                stock.Routing > 1 || stock.RowPolicy != 0 || stock.RowSpan != 0 || stock.PreferHistory) return result;
            var steps = plan.Steps.ToList();
            if (steps.Count == 0 || steps.Count > 9 || steps.Count(n => n.IsFinal) != 1 ||
                steps.Any(n => n.Kind < 0 || n.Kind > 2 || n.Machines.Count == 0 || n.Recipe.In.Length > 3 ||
                    n.Recipe.Out.Length != 1 || n.Recipe.Out[0] != n.Id || n.Import > 0 || n.Gain != 1)) return result;
            var groups = new List<Group>();
            // Consumers precede suppliers. A shared supplier is placed only
            // when all the workshops that need it have known positions.
            while (steps.Count > 0)
            {
                var n = steps.FirstOrDefault(t => !steps.Any(c => c.Recipe.In.Contains(t.Id)));
                if (n == null || (groups.Count == 0) != n.IsFinal) return result;
                steps.Remove(n);
                int depth = 1;
                if (n.Kind == 2)
                {
                    var machine = plan.Data.Machines[n.Recipe.Type].FirstOrDefault(m => m.Id == n.Machines[0].FixedMachine);
                    if (machine == null) return result;
                    depth = Math.Max(1, ArmTransport.LabHeight(stock,n,machine));
                }
                groups.Add(new Group { Stage = n, Depth = depth, Count = (n.Machines.Count + depth - 1) / depth,
                    Pitch = n.Kind == 1 ? 3 : n.Kind == 2 ? 6 : 4, Radius = n.Kind == 2 ? 2 : 1 });
            }
            if (groups.Count==1 && groups[0].Count>1)
            {
                var fold=Fold(groups[0],plan,stock);
                if(fold!=null)result.Add(fold);
                return result;
            }
            if (groups.Sum(g => g.Count) > 20) return result;
            new Packing(plan,stock,groups.ToArray(),result,stop).Run();
            return result;
        }

        // Fold long homogeneous rows around a common intake. Opposite
        // pickups alternate sockets, never the same conveyor cell. Keep
        // separate straight outlets so no forced merge needs a bridge.
        static FloorPlan Fold(Group a,SupplyChain plan,Stock stock)
        {
            var n=a.Stage;
            if(a.Count<6 || a.Count>48 || a.Depth!=1 || a.Radius!=1 ||
                n.Recipe.In.Length!=1 || n.Machines.Any(m=>m.FixedMachine!=n.Machines[0].FixedMachine))return null;
            var raw=plan.Nodes[n.Recipe.In[0]];
            var trial=stock.Fresh();
            double belt=ArmTransport.Belt(trial.Take(Stock.Belts));
            int arm=trial.Take(Stock.Arms);
            double feed=n.Capacity*n.Recipe.Qty[0]/n.Recipe.Yield[0];
            if(raw.Recipe!=null || feed>=.99*belt || feed/a.Count>ArmTransport.Rate(stock,arm,1)+1e-6 ||
                n.Capacity/a.Count>ArmTransport.Rate(stock,arm,1,true)+1e-6 || n.Capacity>belt)return null;
            var top=a.Copy();top.Count=(a.Count+1)/2;top.Y=2;
            var lower=a.Copy();lower.Count=a.Count/2;lower.Y=-2;
            var groups=new[]{top,lower};
            var intake=new Lane{Item=raw.Id,Input=true,Rate=raw.Import,Start=-2,End=Math.Max(top.Width-1,lower.Width+1)};
            var lanes=new List<Lane>{intake};
            int k=0;
            for(int row=0;row<2;row++){
                var g=groups[row];
                int dy=row==0?1:-1;
                var outlet=new Lane{Item=n.Id,Output=true,Level=dy*4,Start=0,End=g.Width+1,Rate=n.Rate*g.Count/a.Count};
                lanes.Add(outlet);
                for(int j=0;j<g.Count;j++,k++){
                    intake.Taps.Add(new Tap{Index=k,Side=row==0?2:0,Along=g.At(j)-dy,Shift=1,Rate=feed/a.Count});
                    outlet.Taps.Add(new Tap{Index=k,Side=row==0?0:2,Along=g.At(j),Supply=true,Rate=n.Capacity/a.Count});
                }
            }
            return new FloorPlan{Groups=groups,Links=new Link[0],Lanes=lanes.ToArray()};
        }

        sealed class Packing
        {
            readonly Group[] g;
            readonly int[][] consumers;
            readonly List<FloorPlan> best;
            readonly Func<bool> stop;
            readonly int speed;
            readonly Stock stock;
            readonly SupplyChain plan;
            int probes, nodes;
            readonly HashSet<string> visited = new HashSet<string>();
            readonly HashSet<int> solid = new HashSet<int>();
            readonly List<Link> links = new List<Link>();
            readonly List<Lane> lanes = new List<Lane>();
            readonly List<List<Lane>> options = new List<List<Lane>>();
            int minX, minY, maxX, maxY;

            internal Packing(SupplyChain plan, Stock stock, Group[] groups, List<FloorPlan> best, Func<bool> stop)
            {
                this.plan = plan; this.stock = stock; g = groups; this.best = best; this.stop = stop;
                speed = stock.Fresh().Take(Stock.Arms);
                consumers = g.Select(a => Enumerable.Range(0,g.Length)
                    .Where(i => g[i].Stage.Recipe.In.Contains(a.Stage.Id)).ToArray()).ToArray();
            }

            internal void Run()
            {
                // Place a level at a time, alternating the side of shared
                // intermediates. Wide groups use short centred corridors.
                for (int mode = 0; mode < 6; ++mode)
                {
                    for (int i = 1; i < g.Length; ++i)
                    {
                        var p = consumers[i];
                        if (p.Length == 0) return;
                        var a = g[i]; var parent = g[p[0]];
                        a.Y = p.Max(j => g[j].Y + g[j].Radius) + a.Radius + 2 + mode / 3;
                        a.X = (int)Math.Round(p.Average(j => g[j].Mid)) - a.Width / 2;
                        int dir = mode % 2 == 0 ? 1 : -1;
                        if (mode % 3 == 2) a.X = parent.X;
                        for (int k = 0; k < i; ++k)
                            if (Overlap(a,g[k]))
                            {
                                var b = g[k];
                                int gap = b.Radius + a.Radius + 2;
                                a.X = dir > 0 ? b.X + b.Width + gap : b.X - gap - a.Width;
                                k = -1;
                            }
                    }
                    Route();
                }
                // Also grow the placement sideways along dependency edges.
                // Bound work per process, independent of machine speed.
                Place(1);
            }

            static bool Overlap(Group a, Group b)
            {
                int gap = a.Radius + b.Radius + 2;
                return Math.Abs(a.Y - b.Y) < gap && a.X - b.X - b.Width < gap && b.X - a.X - a.Width < gap;
            }

            void Place(int i)
            {
                if (++nodes > 640) return;
                if (i == g.Length) { Route(); return; }
                var a = g[i]; var parent = g[consumers[i][0]];
                int gap = a.Radius + parent.Radius + 2;
                int dy = parent.Y + gap;
                int centre = parent.Mid - a.Width / 2;
                for (int k = 0; k < 6 && probes < 140; k++)
                {
                    a.X = k == 1 ? parent.X - gap - a.Width : k == 2 ? parent.X + parent.Width + gap :
                        k == 3 ? centre - 2 : k == 4 ? centre + 2 : centre;
                    a.Y = k == 1 || k == 2 ? parent.Y : k == 5 ? parent.Y - gap : dy;
                    int j = 0;
                    while (j < i && !Overlap(g[j],a)) ++j;
                    if (j < i) continue;
                    if (i == 1 && k == 5) continue;
                    Place(i + 1);
                }
            }

            static int Key(int x, int y) { return (x << 16) ^ (y & 65535); }
            static int Cell(bool vertical, int along, int level) { return vertical ? Key(level,along) : Key(along,level); }
            double Demand(int i, int item)
            {
                var n = g[i].Stage;
                return n.Rate * n.Recipe.Qty[Array.IndexOf(n.Recipe.In,item)] / n.Recipe.Amount(n.Id);
            }

            bool Direct(int i)
            {
                var a = g[i];
                int start = links.Count;
                foreach (int j in consumers[i])
                {
                    var b = g[j];
                    int gap = a.Radius + b.Radius + 2;
                    if (a.Count != b.Count || (a.Count > 1 && a.Pitch != b.Pitch)) break;
                    int side = a.X == b.X && Math.Abs(a.Y - b.Y) == gap ? (a.Y < b.Y ? 0 : 2) :
                        a.Count == 1 && a.Y == b.Y && Math.Abs(a.X - b.X) == gap ? (a.X < b.X ? 1 : 3) : -1;
                    if (side < 0) break;
                    double rate = Demand(j,a.Stage.Id);
                    if (rate / a.Count > 3 * ArmTransport.Rate(stock,speed,2) + 1e-6) break;
                    links.Add(new Link { From=i, To=j, Side=side, Rate=rate });
                }
                if (links.Count - start != consumers[i].Length)
                {
                    links.RemoveRange(start,links.Count-start);
                    return false;
                }
                for (int j = start; j < links.Count; j++)
                {
                    int side = links[j].Side;
                    for (int u = 0; u < a.Count; u++)
                        solid.Add(Key(a.At(u) + (side == 1 ? 1 : side == 3 ? -1 : 0) * (a.Radius+1),
                            a.Y + (side == 0 ? 1 : side == 2 ? -1 : 0) * (a.Radius+1)));
                }
                return true;
            }

            void Route()
            {
                if (stop()) throw new OperationCanceledException();
                ++probes;
                if (!visited.Add(string.Join(",",g.Select(a => Key(a.X,a.Y).ToString()).ToArray()))) return;
                solid.Clear(); links.Clear(); options.Clear();
                minX = g.Min(a => a.X - a.Radius); maxX = g.Max(a => a.X + a.Width + a.Radius);
                minY = g.Min(a => a.Y - a.Radius); maxY = g.Max(a => a.Y + a.Radius);
                int area = (maxX-minX+1)*(maxY-minY+1);
                if (best.Count >= 8 && area > best.Last().Cost / 10) return;
                foreach (var a in g)
                    for (int j = 0; j < a.Count; j++)
                        for (int x = -a.Radius; x <= a.Radius; ++x)
                            for (int y = -a.Radius; y <= a.Radius; ++y)
                                solid.Add(Key(a.At(j)+x,a.Y+y));
                var shared = new List<int>();
                for (int i = 1; i < g.Length; i++) if (!Direct(i)) shared.Add(i);
                foreach (int i in shared)
                    if (!Tracks(i,g[i].Stage.Id,g[i].Stage.Rate,consumers[i])) return;
                foreach (var raw in plan.Active.Where(n => n.Recipe == null && n.Import > 1e-7).OrderBy(n => n.Id))
                {
                    var users = Enumerable.Range(0,g.Length).Where(i => g[i].Stage.Recipe.In.Contains(raw.Id)).ToArray();
                    if (users.Length == 0 || !Tracks(-1,raw.Id,raw.Import,users)) return;
                }
                if (!Tracks(0,g[0].Stage.Id,g[0].Stage.Rate,new int[0])) return;
                options.Sort((a,b) => a.Count.CompareTo(b.Count));
                budget = 90;
                Assign(0);
            }
            bool Tracks(int source, int item, double rate, int[] users)
            {
                var list = new List<Lane>();
                int first = source >= 0 ? source : users[0];
                var origin = g[first];
                var ids = source < 0 ? users : new[]{source}.Concat(users).ToArray();
                for (int axis = 0; axis < 2; ++axis)
                {
                    bool vertical = axis != 0;
                    if (vertical && ids.Any(i => g[i].Count != 1)) continue;
                    for (int sign = 1; sign >= -1; sign -= 2)
                    for (int distance = 1; distance <= 3; ++distance)
                    {
                        int level = (vertical ? origin.X : origin.Y) + sign * (origin.Radius + distance);
                        for (int dir = 1; dir >= -1; dir -= 2)
                        {
                            var lane = new Lane { Item=item, Rate=rate, Vertical=vertical, Level=level,
                                Input=source<0, Output=users.Length==0 };
                            bool ok = true;
                            int lo = int.MaxValue, hi = int.MinValue;
                            int last = int.MinValue;
                            foreach (int i in ids)
                            {
                                var a = g[i];
                                int delta = level - (vertical ? a.X : a.Y);
                                int span = Math.Abs(delta) - a.Radius;
                                if (span < 1 || span > 3) { ok = false; break; }
                                int side = vertical ? (delta > 0 ? 1 : 3) : (delta > 0 ? 0 : 2);
                                if (links.Any(l => l.From == i && l.Side == side || l.To == i && (l.Side+2)%4 == side))
                                { ok=false; break; }
                                double per = i == source ? rate : Demand(i,item);
                                int index = 0;
                                for (int z = 0; z < i; ++z) index += g[z].Count;
                                for (int u = 0; u < a.Count; ++u)
                                {
                                    int at = vertical ? a.Y : a.At(u);
                                    double flow = per * a.Share(u);
                                    int ports = Math.Max(1,(int)Math.Ceiling((flow-1e-7)/ArmTransport.Rate(stock,speed,span,i==source)));
                                    if (ports > 3) { ok=false; break; }
                                    int shift = 0;
                                    if (source >= 0 && users.Length != 0 && ports == 1)
                                        shift = i == source ? -dir : dir;
                                    if (ports > 1 && span > 1 && a.Count > 1 && a.Pitch == 3) { ok=false; break; }
                                    for (int p=0;p<ports;p++)
                                    {
                                        int dx = p==0 ? shift : p==1 ? -1 : 1;
                                        int pos = at + dx;
                                        if (i == source) last = Math.Max(last,dir*pos);
                                        else if (dir*pos <= last) { ok=false; break; }
                                        if (lane.Taps.Any(t=>t.Along==pos)) { ok=false;break; }
                                        if (span > 1)
                                            for (int h = 1; h < span; ++h)
                                                if (solid.Contains(Cell(vertical,pos,level-Math.Sign(delta)*h))) ok=false;
                                        if (!ok) break;
                                        lo=Math.Min(lo,pos);hi=Math.Max(hi,pos);
                                        lane.Taps.Add(new Tap { Index=index+u, Side=side, Along=pos, Supply=i==source,
                                            Shift=(side==0 || side==3) ? dx : -dx, Rate=flow/ports, Ports=ports });
                                    }
                                    if (!ok) break;
                                }
                                if (!ok) break;
                            }
                            if (!ok) continue;
                            lane.Start=dir>0?lo:hi;
                            lane.End=dir>0?hi:lo;
                            if (lane.Input) lane.Start-=dir;
                            if (lane.Output) lane.End+=dir;
                            int edge = vertical ? (dir>0 ? minY : maxY) : (dir>0 ? minX : maxX);
                            if (lane.Output) edge=vertical?(dir>0?maxY:minY):(dir>0?maxX:minX);
                            int a0 = lane.Input ? Math.Min(lane.Start*dir,edge*dir) : lane.Start*dir;
                            int a1 = lane.Output ? Math.Max(lane.End*dir,edge*dir) : lane.End*dir;
                            for (int x=a0;x<=a1 && ok;++x) ok=!solid.Contains(Cell(vertical,x*dir,level));
                            if (ok) list.Add(lane);
                        }
                    }
                }
                if (list.Count==0) return false;
                // Stable sorting keeps identical topologies reproducible.
                options.Add(list.OrderBy(l=>l.Cost*4 + (l.Vertical?3:0) + (l.Start>l.End?1:0) +
                    l.Taps.Sum(t=>Math.Abs(l.Level-(l.Vertical?Site(t.Index).X:Site(t.Index).Y)))).ToList());
                return true;
            }

            Group Site(int index)
            {
                foreach(var a in g) { if (index<a.Count) return a; index-=a.Count; }
                throw new InvalidOperationException("无效的设备位置");
            }

            static bool Conflict(Lane a, Lane b)
            {
                int lo = Math.Min(a.Start,a.End), hi = Math.Max(a.Start,a.End);
                if (a.Input && a.Start < a.End || a.Output && a.Start > a.End) lo=int.MinValue;
                if (a.Input && a.Start > a.End || a.Output && a.Start < a.End) hi=int.MaxValue;
                if (a.Vertical != b.Vertical)
                    return b.Level>=lo && b.Level<=hi && a.Level>=Math.Min(b.Start,b.End) && a.Level<=Math.Max(b.Start,b.End);
                // Intermediate runs may share a track only when their closed
                // intervals and their connector clearances do not overlap.
                return a.Level == b.Level && Math.Min(b.Start,b.End)-1<=hi && Math.Max(b.Start,b.End)+1>=lo;
            }

            // A drop arm from the north and a pickup from the south can
            // point the same way and still overlap between two distinct
            // belts. Reserve the whole span, not only its machine socket.
            bool TapConflict(Lane a, Lane b)
            {
                if (a.Vertical!=b.Vertical) return false;
                foreach (var x in a.Taps)
                foreach (var y in b.Taps)
                {
                    if (x.Index==y.Index && x.Side==y.Side && x.Shift==y.Shift) return true;
                    if (x.Along!=y.Along || (x.Side+2)%4!=y.Side) continue;
                    var left=Site(x.Index);
                    var right=Site(y.Index);
                    int from=a.Vertical?left.At(0):left.Y;
                    int to=b.Vertical?right.At(0):right.Y;
                    if(Math.Min(from,a.Level)<=Math.Max(to,b.Level) &&
                        Math.Min(to,b.Level)<=Math.Max(from,a.Level)) return true;
                }
                return false;
            }

            int budget;
            bool Assign(int i)
            {
                if (--budget < 0) return false;
                if (i == options.Count)
                {
                    int l=minX, r=maxX, bottom=minY, top=maxY, length=0;
                    foreach (var lane in lanes)
                    {
                        int low=Math.Min(lane.Start,lane.End), high=Math.Max(lane.Start,lane.End);
                        l=Math.Min(l,lane.Vertical?lane.Level:low); r=Math.Max(r,lane.Vertical?lane.Level:high);
                        bottom=Math.Min(bottom,lane.Vertical?low:lane.Level); top=Math.Max(top,lane.Vertical?high:lane.Level);
                        length+=lane.Cost;
                    }
                    int cost=(r-l+1)*(top-bottom+1)*10 + 18*length + Math.Abs(r-l-top+bottom)*4;
                    if (best.Count<10 || cost<best.Last().Cost)
                    {
                        var map = new FloorPlan { Groups=g.Select(t=>t.Copy()).ToArray(), Links=links.ToArray(),
                            Lanes=lanes.ToArray(), Cost=cost };
                        int pos=best.FindIndex(t=>t.Cost>cost);
                        best.Insert(pos<0?best.Count:pos,map);
                        if (best.Count>10) best.RemoveAt(10);
                    }
                    return true;
                }
                foreach (var l in options[i])
                {
                    bool ok=true;
                    foreach (var b in lanes)
                    {
                        if (Conflict(l,b)||Conflict(b,l)||TapConflict(l,b))
                        {ok=false;break;}
                    }
                    if (!ok) continue;
                    lanes.Add(l);
                    bool found=Assign(i+1);
                    lanes.RemoveAt(lanes.Count-1);
                    if (found || budget<0) return found;
                }
                return false;
            }
        }
    }

    internal sealed partial class Layout
    {
        // Limited to one ProbeBank (same process, inventory, grid and tech).
        // A change of belt/sorter grade often leaves the entire site unchanged.
        // Compare the actual ordered coordinates, not just a shape hash. The
        // stored snapshot precedes the translation performed by FinishLine.
        internal PowerMemo Coverage;
        internal sealed class PowerMemo
        {
            struct Position
            {
                internal float X,Y,U,V;
                internal int Type, Next;
                internal Position(BlueprintBuilding b)
                {
                    X=b.localOffset_x;Y=b.localOffset_y;
                    U=b.localOffset_x2;V=b.localOffset_y2;
                    Type=Stock.Belts.Contains(b.itemId)?-1:Stock.Arms.Contains(b.itemId)?-2:
                        b.recipeId>0?b.itemId+65536:b.itemId;
                    Next=b.outputObj==null?-1:b.outputObj.index;
                }
                internal bool Same(Position q)
                {
                    return X==q.X && Y==q.Y && U==q.U && V==q.V && Type==q.Type && Next==q.Next;
                }
            }
            sealed class Entry
            {
                internal Position[] Cells, Poles;
            }
            readonly Dictionary<int,List<Entry>> shapes=new Dictionary<int,List<Entry>>();
            int cells;
            internal void Apply(Layout layout)
            {
                var parts=layout.parts;
                int n=parts.Count;
                Entry[] known=null;
                lock(shapes){
                    List<Entry> group;
                    if(shapes.TryGetValue(n,out group))known=group.ToArray();
                }
                if(known!=null){
                    foreach(var entry in known){
                        int i=0;
                        while(i<n && entry.Cells[i].Same(new Position(parts[i])))i++;
                        if(i!=n)continue;
                        foreach(var pole in entry.Poles)
                            layout.Piece(layout.s.Take(new[]{pole.Type}),pole.X,pole.Y);
                        return;
                    }
                }
                layout.GridPower();
                lock(shapes){
                    if(cells+n>32000)return;
                    List<Entry> group;
                    if(!shapes.TryGetValue(n,out group))shapes.Add(n,group=new List<Entry>());
                    group.Add(new Entry{Cells=parts.Take(n).Select(b=>new Position(b)).ToArray(),
                        Poles=parts.Skip(n).Select(b=>new Position(b)).ToArray()});
                    cells+=n;
                }
            }
        }

        internal Draft FloorLine(FloorPlan map, ChainSheets set)
        {
            one=set;
            one.FloorMap=map;
            one.Planar=true;
            one.Routing=s.Routing;
            var machines=new List<BlueprintBuilding>();
            var starts=new List<int>();
            foreach (var a in map.Groups)
            {
                starts.Add(machines.Count);
                int offset=map.Groups.Take(starts.Count-1).Where(g=>g.Stage==a.Stage).Sum(g=>g.Count*g.Depth);
                for(int i=0;i<a.Count*a.Depth && i+offset<a.Stage.Machines.Count;i++)
                {
                    var b=Machine(a.Stage.Machines[i+offset],a.At(i/a.Depth),a.Y);
                    if(i%a.Depth==0)machines.Add(b);
                    else OnTop(b,parts[parts.Count-2],3);
                }
            }
            foreach(var link in map.Links)
            {
                var a=map.Groups[link.From];
                for(int u=0;u<a.Count;u++)
                {
                    double need=link.Rate*map.Groups[link.To].Share(u);
                    foreach(int shift in new[]{0,-1,1})
                    {
                        Arm(new End(machines[starts[link.From]+u],link.Side,shift),
                            new End(machines[starts[link.To]+u],(link.Side+2)%4,-shift),a.Stage.Id);
                        one.Linked++;
                        need-=ArmTransport.Rate(s,parts.Last());
                        if(need<1e-6)break;
                    }
                    if(need>1e-6)throw new InvalidOperationException("工序间直连运力不足");
                }
            }

            var feeds=new List<Circuit>();
            foreach(var lane in map.Lanes)
            {
                var cells=new Dictionary<int,BlueprintBuilding>();
                BlueprintBuilding tail=null;
                for(int p=lane.Start;;p+=Math.Sign(lane.End-lane.Start))
                {
                    tail=FeedCell(tail,lane.Vertical?lane.Level:p,lane.Vertical?p:lane.Level);
                    if(ArmTransport.Belt(tail.itemId)+1e-7<lane.Rate)throw new InvalidOperationException("走廊带速不足");
                    cells.Add(p,tail);
                    if(p==lane.End)break;
                }
                if(lane.Input)
                {
                    cells[lane.Start].parameters=new[]{lane.Item,(int)Math.Ceiling(lane.Rate-1e-7)};
                    feeds.Add(new Circuit{Id=lane.Item,Rate=lane.Rate});
                }
                if(lane.Output)
                {
                    one.RawOutlets++;
                    SendOut(tail,lane.Item,lane.Rate);
                }
                foreach(var t in lane.Taps)
                {
                    var port=new End(machines[t.Index],t.Side,t.Shift);
                    var belt=new End(cells[t.Along],port.X);
                    if(lane.Vertical){belt.X=lane.Level;belt.Y=port.Y;}
                    if(t.Supply)Arm(port,belt,lane.Item);
                    else Arm(belt,port,lane.Item);
                    if(ArmTransport.Rate(s,parts.Last())+1e-6<t.Rate)
                        throw new InvalidOperationException("工序分拣运力不足");
                }
            }
            StretchLines();
            shortShop=true;
            GridPower(compactEnds:true);
            var final=map.Groups[0].Stage;
            return FinishLine(final.Machines,final,feeds);
        }
    }
}
