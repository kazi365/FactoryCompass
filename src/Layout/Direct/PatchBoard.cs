using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass
{
    internal sealed partial class Layout
    {
        // A net owns its fixed runs under the sorters. Only the gaps between
        // runs are routed. Distinct nets may use disjoint spans of the same
        // row or column; the allocator reserves cells, never entire tracks.
        sealed partial class PatchBoard
        {
            internal sealed class Gap
            {
                internal int Source, Target;
                internal bool Reverse;
                internal readonly List<int> Cells = new List<int>();
            }

            readonly int width, height, stride, layer;
            readonly bool west;
            readonly bool joined;
            readonly int[] directions;
            readonly List<Gap> links = new List<Gap>();
            int[] used, fee;
            struct Visit { internal int Stamp, Distance, Estimate, Parent; }
            Visit[] visits;
            readonly bool[] fixedCell;
            int search, penalty, goalX, goalY;
            bool inlet;

            struct Item { internal int At, Score; }
            Item[] queue;
            int count;

            internal PatchBoard(int w, int h, bool bank)
            {
                width = w; height = h; west = bank;
                stride = w + 10;
                layer = stride * (h + 10);
                directions = new[] { 1, stride, -1, -stride };
                joined=session!=null && session.Stop!=null;
                int n = (joined && session.Overflow ? 3 : 2) * layer;
                fixedCell = new bool[n];
                // Mark only the five-cell border and mirror it onto the roof.
                for(int p=0;p<5*stride;p++)fixedCell[p]=fixedCell[layer-1-p]=true;
                for(int row=5;row<h+5;row++)
                    for(int j=0;j<5;j++)fixedCell[row*stride+j]=fixedCell[(row+1)*stride-1-j]=true;
                Array.Copy(fixedCell,0,fixedCell,layer,layer);
            }

            internal int At(int x, int y) { return (y + 5) * stride + x + 5; }
            internal int X(int p) { return p % stride - 5; }
            internal int Y(int p) { return (p % layer) / stride - 5; }
            // Flat cells occupy contiguous planes. A half-height marker is
            // encoded after all the flat planes, indexed by its lower deck.
            internal float Z(int p) {
                return p<fixedCell.Length?p/layer:(p-fixedCell.Length)/layer+.5f;
            }
            internal void Reserve(int cell, bool up = false)
            {
                if (fixedCell[cell]) throw new InvalidOperationException("工序或接料位重叠");
                fixedCell[cell] = true;
                if (up) fixedCell[cell + layer] = true;
            }
            // Of two ways of the same length take the one beside the machines.
            // The other one runs along the rim and rings the bare ground at
            // the end of a short row.
            internal bool Hug;
            const int Beside=3;
            void PriceOpenGround()
            {
                var near = new int[layer];
                for (int y=0;y<height;y++) for (int x=0;x<width;x++)
                {
                    int cell = At(x,y);
                    if (!fixedCell[cell]) continue;
                    for (int v=Math.Max(0,y-Beside);v<=Math.Min(height-1,y+Beside);v++)
                        for (int u=Math.Max(0,x-Beside);u<=Math.Min(width-1,x+Beside);u++) near[At(u,v)] = 1;
                }
                for (int p=0;p<fee.Length;p++) if (near[p%layer]==0) fee[p] = 1;
            }
            internal void Roof(int cell) { fixedCell[cell + layer] = true; }
            internal bool Taken(int cell, bool up) { return fixedCell[up ? cell + layer : cell]; }

            // Takes over a way from an earlier board where the ground is free.
            internal void Keep(Gap gap, List<float[]> cells)
            {
                var path = new List<int>();
                foreach (var c in cells)
                {
                    int x = (int)c[0], y = (int)c[1];
                    if (x < 0 || y < 0 || x >= width || y >= height) return;
                    int p = At(x, y);
                    bool half = c[2] != (int)c[2];
                    if (half ? fixedCell[p] || fixedCell[p + layer] : fixedCell[p + (int)c[2] * layer]) return;
                    path.Add(p + (half ? fixedCell.Length : (int)c[2] * layer));
                }
                gap.Cells.AddRange(path);
            }

            // 0 denotes any reachable outer port. Search outwards for both
            // directions, preserving the direction of the complete belt.
            internal Gap Join(int a, int b)
            {
                var g = new Gap { Source = a == 0 ? b : a, Target = a == 0 ? 0 : b, Reverse = a == 0 };
                links.Add(g);
                return g;
            }

            internal int Estimate(int a, int b)
            {
                if (a == 0) return EdgeCost(b,true);
                if (b == 0) return EdgeCost(a,inlet);
                return Math.Abs(X(a) - X(b)) + Math.Abs(Y(a) - Y(b));
            }

            int Edge(int cell)
            {
                int x = X(cell), y = Y(cell);
                return west ? x : Math.Min(Math.Min(x, width - 1 - x), Math.Min(y, height - 1 - y));
            }

            int EdgeCost(int cell, bool feed)
            {
                if (west) return X(cell);
                int x = X(cell), y = Y(cell);
                int preferred = feed ? Math.Min(x,height-1-y) : Math.Min(width-1-x,y);
                return Math.Min(preferred,Edge(cell)+2);
            }

            void Offer(int p, int cost, int prev, int target)
            {
                bool seen=visits[p].Stamp==search;
                if(seen && visits[p].Distance<=cost)return;
                visits[p].Distance = cost; visits[p].Parent = prev; visits[p].Stamp = search;
                if (!seen)
                {
                    // Only ordinary cells enter the heap (ramps are atomic).
                    // Decode X and Y with one division, on either deck.
                    int pos=p>=layer?p-layer:p;
                    if(pos>=layer)pos-=layer;
                    int row=pos/stride,x=pos-row*stride-5,y=row-5;
                    int estimate;
                    if(target!=0)estimate=Math.Abs(x-goalX)+Math.Abs(y-goalY);
                    else if(west)estimate=x;
                    else{
                        int right=width-1-x,top=height-1-y;
                        int edge=Math.Min(Math.Min(x,right),Math.Min(y,top));
                        estimate=Math.Min(inlet?Math.Min(x,top):Math.Min(right,y),edge+2);
                    }
                    visits[p].Estimate=11*estimate;
                }
                var next = new Item { At = p, Score = cost + visits[p].Estimate };
                if (++count == queue.Length) Array.Resize(ref queue, count * 2);
                int i = count;
                while (i > 1 && queue[i >> 1].Score > next.Score)
                {
                    queue[i] = queue[i >> 1]; i >>= 1;
                }
                queue[i] = next;
            }

            Item Pop()
            {
                var heap=queue;
                var first = heap[1]; var last = heap[count--];
                int i = 1;
                int n=count;
                while (i * 2 <= n)
                {
                    int j = i * 2;
                    // The sign bit selects the right child only on a strict
                    // improvement. Widen before subtraction to avoid overflow.
                    if (j < n) j -= (int)(((long)heap[j+1].Score-heap[j].Score)>>63);
                    if (last.Score <= heap[j].Score) break;
                    heap[i] = heap[j]; i = j;
                }
                heap[i] = last;
                return first;
            }

            bool NormalExit(int p, int prior)
            {
                // The coating inlet may project beyond the board. A port
                // running tangent to its rim can then point into the plant.
                int delta = p - prior % layer;
                return Math.Abs(delta)<stride ?
                    delta>0 && X(p)==width-1 || delta<0 && X(p)==0 :
                    delta>0 && Y(p)==height-1 || delta<0 && Y(p)==0;
            }

            int Fee(int i)
            {
                // The caller has already checked all cells of this segment.
                return fee[i];
            }

            // Each ramp is an indivisible straight four-step move. Its
            // midpoint reserves BOTH decks. A flat lead and landing keep all
            // turns and sorter pickups off slopes.
            bool Find(Gap gap)
            {
                int target = gap.Target;
                inlet = gap.Reverse;
                goalX=X(target);goalY=Y(target);
                search++; count = 0;
                Offer(gap.Source, 0, -1, target);
                while (count > 0)
                {
                    var e = Pop();
                    int i = e.At;
                    int costHere = visits[i].Distance;
                    if (costHere + visits[i].Estimate != e.Score) continue;
                    if (target == i || target == 0 && i < layer && Edge(i) == 0 && i != gap.Source &&
                        (west || NormalExit(i,visits[i].Parent)))
                    {
                        Trace(gap, i);
                        return true;
                    }
                    int prior=visits[i].Parent,heading=i-prior;
                    // The parent of a landing is four steps and one deck
                    // away. The next step must not go back into its own
                    // slope. A price increase can never resolve a self-hit.
                    int back=joined && prior>=0 && Math.Abs(heading)>stride?
                        (prior%layer-i%layer)/4:0;
                    int step=costHere+(i<layer?10:13);
                    foreach (int d in directions)
                    {
                        int next = i + d;
                        if (next == prior || d==back) continue;
                        int flat = step;
                        // A ramp advances four cells across decks. Its
                        // displacement can never equal a one-cell step,
                        // with or without a reduction modulo layer.
                        if (i != gap.Source && heading != d) flat += 4;
                        if (next == target) { Offer(next, flat, i, target); continue; }
                        if (fixedCell[next]) continue;
                        flat += Fee(next);
                        Offer(next, flat, i, target);
                        int ramp=i+2*d;
                        if(fixedCell[ramp])continue;
                        for(int dz=i<layer?layer:-layer;dz<=layer && i+dz<fixedCell.Length;dz+=2*layer) {
                            int top=i+3*d+dz, land=top+d;
                            if(fixedCell[ramp+dz] || fixedCell[top] || land!=target && fixedCell[land])continue;
                            int cost=flat+56+Fee(ramp)+Fee(ramp+dz)+Fee(top);
                            if(land!=target)cost+=Fee(land);
                            if(i>=2*layer || land>=2*layer)cost+=24;
                            Offer(land,cost,i,target);
                        }
                    }
                }
                return false;
            }

            void Trace(Gap g, int p)
            {
                var path = g.Cells;
                if (g.Target == 0) path.Add(p);
                while (p != g.Source)
                {
                    int prev = visits[p].Parent;
                    if (Math.Abs(p-prev)>stride)
                    {
                        int d = (p % layer - prev % layer) / 4;
                        path.Add(p - d);
                        path.Add(p % layer - 2 * d + fixedCell.Length + Math.Min(p,prev)/layer*layer);
                        path.Add(prev + d);
                    }
                    p = prev;
                    if (p != g.Source) path.Add(p);
                }
                if (!g.Reverse) path.Reverse();
            }

            void Charge(int p,int delta)
            {
                used[p]+=delta;
                fee[p]+=delta*penalty;
            }
            void Mark(Gap gap, int delta)
            {
                foreach (int p in gap.Cells)
                {
                    if (p < fixedCell.Length) Charge(p,delta);
                    else { Charge(p-fixedCell.Length,delta); Charge(p-fixedCell.Length+layer,delta); }
                }
            }

            bool Contested(Gap gap)
            {
                foreach (int p in gap.Cells)
                    if (p < fixedCell.Length ? used[p] > 1 :
                            used[p-fixedCell.Length] > 1 || used[p-fixedCell.Length+layer] > 1)
                        return true;
                return false;
            }

            // The joined search periodically reopens a cut occupied by an
            // uncontested link. Otherwise that link can permanently lock a
            // required approach to the only available coater or inlet.
            // A shop with a hundred belts needs more rounds to sort them out,
            // and gets the same from the thirteenth round on.
            // Where many still cross after the usual number, more do not help.
            internal bool Patient;
            const int Rounds=18,PatientRounds=60;
            // Most cells still contested after a round, for every hundred belts.
            // Boards of 53 to 133 belts that came out had fewer by a third at
            // each of these rounds. Nine in ten of the others are given up
            // early, and those took four fifths of the time of a large shop.
            static readonly int[][] Hopeless={new[]{1,170},new[]{2,100},new[]{3,65},new[]{5,38},new[]{8,25},new[]{11,19},new[]{17,10},new[]{29,3}};
            // Belts that keep their ways settle sooner. Of 850 such boards that came
            // out, nine in ten had no more contested cells after each round. The
            // others took nine tenths of the time.
            internal bool Settled;
            static readonly int[] Settling={70,32,20,12,10,8,7,6,6,5,5,4,3,3,3,2,2,2};
            string RouteAll()
            {
                int n = fixedCell.Length;
                if(n>2*layer)Array.Copy(fixedCell,layer,fixedCell,2*layer,layer);
                used = new int[n]; fee = new int[n]; visits = new Visit[n];
                queue = new Item[Math.Min(n,256)];
                if (Hug) PriceOpenGround();
                penalty = joined?40:28;
                foreach (var gap in links) if (gap.Cells.Count > 0) Mark(gap,1);
                var order = links.OrderBy(g => g.Target == 0 ? Edge(g.Source) : Estimate(g.Source,g.Target)).ToArray();
                int rise=joined?6:12;
                for (int pass = 0; pass < (joined?58:Patient?PatientRounds:Rounds); ++pass)
                {
                    if(joined && session.Stop())throw new OperationCanceledException();
                    penalty = (joined?40:28) + pass * rise;
                    if(joined && pass%5==4)Array.Reverse(order);
                    foreach (var gap in order)
                    {
                        if (pass == 0 && gap.Cells.Count > 0 && !Contested(gap)) continue;
                        if (pass > 0 && (joined ? pass%7!=0 : !Patient || pass<13 || pass%7!=6) && !Contested(gap)) continue;
                        Mark(gap,-1); gap.Cells.Clear();
                        if (!Find(gap)) return "工序带口不通";
                        Mark(gap,1);
                    }
                    // At the next pass fee = used * penalty + historic price.
                    // Only occupied cells change when the penalty rises.
                    bool clear = true;
                    for (int p = 0; p < used.Length; p++)
                        if (used[p]>0) {
                            fee[p]+=rise*used[p];
                            if(used[p]>1) {clear=false;fee[p]+=36;}
                        }
                    if (clear) return null;
                    if(Settled&&pass<Settling.Length&&used.Count(u=>u>1)>Settling[pass])break;
                    if(!Patient)continue;
                    var most=Array.Find(Hopeless,h=>h[0]==pass);
                    if(most!=null&&used.Count(u=>u>1)>Math.Max(2,most[1]*links.Count/100))break;
                }
                return "局部通道冲突";
            }
        }
    }
}
