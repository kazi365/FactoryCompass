using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass
{
    internal sealed partial class Layout
    {
        // Run after tower wiring and junction clearance. Neither the centreline
        // nor its vertical profile changes. Keep both ends of every 3-cell
        // replacement on the original grid, including after a page rotation.
        void StretchLines()
        {
            if (s.KeepLanes || s.IntegratedMall) return;
            int count = parts.Count;
            var previous = new BlueprintBuilding[count];
            var fixedNode = new bool[count];
            var protectedCells = new HashSet<int>();
            foreach (var p in parts)
            {
                if (Stock.IsArm(p.itemId))
                {
                    fixedNode[p.inputObj.index] = fixedNode[p.outputObj.index] = true;
                    continue;
                }
                if (Junction(p.itemId) || p.itemId == GameIds.SprayCoater || Tower(p.itemId))
                {
                    int radius = Tower(p.itemId) ? 3 : p.itemId == Tank ? 2 : 1;
                    for (int dx = -radius; dx <= radius; dx++)
                        for (int dy = -radius; dy <= radius; dy++)
                            protectedCells.Add(GridKey((int)p.localOffset_x + dx, (int)p.localOffset_y + dy));
                }
                if (!Stock.IsBelt(p.itemId) || p.outputObj == null) continue;
                int target = p.outputObj.index;
                if (previous[target] != null) fixedNode[target] = true;
                previous[target] = p;
            }

            // Only unmarked, straight, flat cells between two identical
            // belts are removable. Protect connections and machine sockets.
            var free = new bool[count];
            foreach (var p in parts)
            {
                var a = previous[p.index];
                var b = p.outputObj;
                if (a == null || b == null || p.inputObj != null || fixedNode[p.index] ||
                    p.parameters.Length != 0 || !Stock.IsBelt(p.itemId) ||
                    a.itemId != p.itemId || b.itemId != p.itemId ||
                    p.localOffset_z != a.localOffset_z || p.localOffset_z != b.localOffset_z) continue;
                int x = (int)p.localOffset_x, y = (int)p.localOffset_y;
                if (x != p.localOffset_x || y != p.localOffset_y || protectedCells.Contains(GridKey(x, y))) continue;
                float dx = x - a.localOffset_x, dy = y - a.localOffset_y;
                free[p.index] = (dx == 0 || dy == 0) && Math.Abs(dx) + Math.Abs(dy) == 1 &&
                    b.localOffset_x == x + dx && b.localOffset_y == y + dy;
            }

            var removed = new bool[count];
            int saved = 0;
            // A three-cell flat interval needs only its two interior
            // nodes to be movable. Existing turns and taps can be fixed
            // endpoints. Do not touch slopes, ports or device stubs.
            bool anchored = s.Shelves > 0 || Refinement!=0;
            foreach (var a in parts)
            {
                if (removed[a.index] || !Stock.IsBelt(a.itemId) || a.outputObj == null ||
                    (!anchored && !free[a.index])) continue;
                var b = a.outputObj;
                if (!free[b.index] || previous[b.index] != a) continue;
                var c = b.outputObj;
                if (!free[c.index]) continue;
                var d = c.outputObj;
                if (!anchored && !free[d.index]) continue;
                if (anchored && (protectedCells.Contains(GridKey((int)a.localOffset_x,(int)a.localOffset_y)) ||
                    protectedCells.Contains(GridKey((int)d.localOffset_x,(int)d.localOffset_y)))) continue;
                b.localOffset_x = b.localOffset_x2 = (a.localOffset_x + d.localOffset_x) * .5f;
                b.localOffset_y = b.localOffset_y2 = (a.localOffset_y + d.localOffset_y) * .5f;
                b.outputObj = d;
                free[b.index] = free[c.index] = false;
                if (anchored) free[a.index] = free[d.index] = false;
                removed[c.index] = true;
                saved++;
            }
            if (saved != 0) RemoveBeltCells(removed);
        }

        // All references and the bill must follow the same deletion map.
        void RemoveBeltCells(bool[] removed)
        {
            foreach (var p in parts)
                if (removed[p.index]) s.Used[p.itemId]--;
            var newId = new int[removed.Length];
            parts.RemoveAll(p => removed[p.index]);
            for (int i = 0; i < parts.Count; i++)
            {
                newId[parts[i].index] = i;
                parts[i].index = i;
            }
            foreach (var p in parts)
            {
                if (p.inputObj != null) p.tempInputObjIdx = p.inputObj.index;
                if (p.outputObj != null) p.tempOutputObjIdx = p.outputObj.index;
            }
            foreach (var ports in new[] { one.Discharge, one.SideOutlets })
            {
                var before = new Dictionary<int, int>(ports);
                ports.Clear();
                foreach (var entry in before) ports.Add(newId[entry.Key], entry.Value);
            }
        }
    }
}
