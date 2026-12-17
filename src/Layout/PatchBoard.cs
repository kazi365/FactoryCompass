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
        sealed class PatchBoard
        {
            internal sealed class Gap
            {
                internal int Source, Target;
                internal bool Reverse;
                internal readonly List<int> Cells = new List<int>();
            }

            readonly int width, height, stride, layer;
            readonly bool west;
            readonly int[] directions;
            readonly List<Gap> links = new List<Gap>();
            readonly int[] used, price, distance, parent, stamp;
            readonly bool[] fixedCell;
            int search, penalty;
            bool inlet;
            const int Wall = 10000000;
            struct Entry { internal int At, Cost, Score; }
            Entry[] queue;
            int count;

            internal PatchBoard(int w, int h, bool bank)
            {
                width = w; height = h; west = bank;
                stride = w + 10;
                layer = stride * (h + 10);
                directions = new[] { 1, stride, -1, -stride };
                int n = 2 * layer;
                fixedCell = new bool[n];
                used = new int[n]; price = new int[n]; distance = new int[n];
                stamp = new int[n]; parent = new int[n]; queue = new Entry[n];
                for (int i = 0; i < n; ++i)
                    fixedCell[i] = X(i) < 0 || X(i) >= w || Y(i) < 0 || Y(i) >= h;
            }

            internal int At(int x, int y) { return (y + 5) * stride + x + 5; }
            internal int X(int p) { return p % stride - 5; }
            internal int Y(int p) { return (p % layer) / stride - 5; }
            internal float Z(int p) { return p >= 2 * layer ? .5f : p >= layer ? 1f : 0; }
            internal void Reserve(int cell, bool up = false)
            {
                if (fixedCell[cell]) throw new InvalidOperationException("工序或接料位重叠");
                fixedCell[cell] = true;
                if (up) fixedCell[cell + layer] = true;
            }
            internal void Roof(int cell) { fixedCell[cell + layer] = true; }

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
                if (stamp[p] == search && distance[p] <= cost) return;
                distance[p] = cost; parent[p] = prev; stamp[p] = search;
                var next = new Entry { At = p, Cost = cost, Score = cost + 11 * Estimate(p, target) };
                if (++count == queue.Length) Array.Resize(ref queue, count * 2);
                int i = count;
                while (i > 1 && queue[i >> 1].Score > next.Score)
                {
                    queue[i] = queue[i >> 1]; i >>= 1;
                }
                queue[i] = next;
            }

            Entry Pop()
            {
                var first = queue[1]; var last = queue[count--];
                int i = 1;
                while (i * 2 <= count)
                {
                    int j = i * 2;
                    if (j < count && queue[j + 1].Score < queue[j].Score) j++;
                    if (last.Score <= queue[j].Score) break;
                    queue[i] = queue[j]; i = j;
                }
                queue[i] = last;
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
                return fixedCell[i] ? Wall : used[i] * penalty + price[i];
            }

            // Each ramp is an indivisible straight four-step move. Its
            // midpoint reserves BOTH decks. A flat lead and landing keep all
            // turns and sorter pickups off slopes.
            bool Find(Gap gap)
            {
                int target = gap.Target;
                inlet = gap.Reverse;
                search++; count = 0;
                Offer(gap.Source, 0, -1, target);
                while (count > 0)
                {
                    Entry e = Pop();
                    int i = e.At;
                    if (distance[i] != e.Cost) continue;
                    if (target == i || target == 0 && i < layer && Edge(i) == 0 && i != gap.Source &&
                        (west || NormalExit(i,parent[i])))
                    {
                        Trace(gap, i);
                        return true;
                    }
                    int dz = i >= layer ? -layer : layer;
                    foreach (int d in directions)
                    {
                        int next = i + d;
                        if (next == parent[i]) continue;
                        int flat = e.Cost + (i < layer ? 10 : 13);
                        if (i != gap.Source && (i - parent[i]) % layer != d) flat += 4;
                        if (next == target) { Offer(next, flat, i, target); continue; }
                        if (fixedCell[next]) continue;
                        flat += Fee(next);
                        Offer(next, flat, i, target);
                        int ramp = i + 2 * d, top = i + 3 * d + dz, land = top + d;
                        if (fixedCell[ramp] || fixedCell[ramp + dz] || fixedCell[top] ||
                            (land != target && fixedCell[land])) continue;
                        int cost = flat + 56 + Fee(ramp) + Fee(ramp + dz) + Fee(top);
                        if (land != target) cost += Fee(land);
                        Offer(land, cost, i, target);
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
                    int prev = parent[p];
                    if ((p < layer) != (prev < layer))
                    {
                        int d = (p % layer - prev % layer) / 4;
                        path.Add(p - d);
                        path.Add(p % layer - 2 * d + 2 * layer);
                        path.Add(prev + d);
                    }
                    p = prev;
                    if (p != g.Source) path.Add(p);
                }
                if (!g.Reverse) path.Reverse();
            }

            void Mark(Gap gap, int delta)
            {
                foreach (int p in gap.Cells)
                {
                    if (p < 2 * layer) used[p] += delta;
                    else { used[p - 2 * layer] += delta; used[p - layer] += delta; }
                }
            }

            bool Contested(Gap gap)
            {
                foreach (int p in gap.Cells)
                    if (p < 2 * layer ? used[p] > 1 : used[p - 2 * layer] > 1 || used[p - layer] > 1)
                        return true;
                return false;
            }

            // Deterministic negotiated congestion. Only contested connectors
            // are ripped up. A conflict after the budget rejects the entire
            // proposal before any belt is materialized.
            internal void Connect()
            {
                var order = links.OrderBy(g => g.Target == 0 ? Edge(g.Source) : Estimate(g.Source,g.Target)).ToArray();
                for (int pass = 0; pass < 18; ++pass)
                {
                    penalty = 28 + pass * 12;
                    foreach (var gap in order)
                    {
                        if (pass > 0 && !Contested(gap)) continue;
                        Mark(gap,-1); gap.Cells.Clear();
                        if (!Find(gap)) throw new InvalidOperationException("工序带口不通");
                        Mark(gap,1);
                    }
                    bool clear = true;
                    for (int p = 0; p < used.Length; p++)
                        if (used[p] > 1) { clear = false; price[p] += 36; }
                    if (clear) return;
                }
                throw new InvalidOperationException("局部通道冲突");
            }
        }
    }
}
