using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass
{
    internal sealed partial class Layout
    {
        // DSP 0.10.35.0, resources.assets / ModelProtoSet and the actual
        // SlotConfig.slotPoses arrays, in PrefabDesc.ReadPrefab port order.
        // The upper transform is 1.33333337 m above the lower transform.
        // BlueprintUtils.RefreshBuildPreview multiplies localOffset_z by 4/3.
        internal const short FlatSplit = 38, ParallelSplit = 39, CrossSplit = 40;
        static int PortFace(BlueprintBuilding machine, int slot)
        {
            int turns = ((int)Math.Round(machine.yaw / 90) + 4) % 4;
            if (machine.itemId == Piler) return (turns + 2 * slot) % 4;
            switch (machine.modelIndex)
            {
                case ParallelSplit: return (turns + (slot < 2 ? 0 : 2)) % 4;
                case CrossSplit:
                case FlatSplit: return (turns + slot) % 4;
                default: throw new InvalidDataException("未知四向分流器模型");
            }
        }

        static int PortLevel(BlueprintBuilding machine, int slot)
        {
            if (machine.itemId != Splitter) return 0;
            if (machine.modelIndex == ParallelSplit) return slot % 2;
            if (machine.modelIndex == CrossSplit) return 1 - slot % 2;
            return 0;
        }

        bool ElevatedPorts
        {
            get { return !s.KeepLanes && s.Version != null && s.Version.StartsWith("0.10.35.", StringComparison.Ordinal); }
        }

        static void CheckSorter(BlueprintBuilding b)
        {
            float dx = b.localOffset_x2 - b.localOffset_x;
            float dy = b.localOffset_y2 - b.localOffset_y;
            double distance = Math.Sqrt(dx * dx + dy * dy);
            if (b.inputObj.itemId == GameIds.ArcSmelter && b.outputObj.itemId == GameIds.ArcSmelter &&
                distance < 1.451)
                throw new InvalidDataException("熔炉直连分拣器的两端过近");
            if (!(distance >= .899 && distance <= 3.481) || b.parameters == null || b.parameters.Length == 0 ||
                b.parameters[0] < 1 || b.parameters[0] > 3 ||
                !SorterSlot(b.inputObj, b.inputFromSlot) || !SorterSlot(b.outputObj, b.outputToSlot))
                throw new InvalidDataException("分拣器跨度或接口不合法");
        }

        // Opposing pickups can collide even if they reference different
        // belt nodes. Mark the grid positions between each straight pickup
        // and its socket, including the grab point on the belt.
        static void CheckPickupPath(BlueprintBuilding arm, Dictionary<long,bool> occupied)
        {
            if (!Stock.Belts.Contains(arm.inputObj.itemId) || arm.outputObj.recipeId <= 0) return;
            bool vertical = arm.localOffset_x == arm.localOffset_x2;
            if (!vertical && arm.localOffset_y != arm.localOffset_y2) return;
            float from = vertical ? arm.localOffset_y : arm.localOffset_x;
            float to = vertical ? arm.localOffset_y2 : arm.localOffset_x2;
            float axis = vertical ? arm.localOffset_x : arm.localOffset_y;
            long key = ((long)Math.Round(axis * 128) * 2 + (vertical ? 1 : 0)) << 32;
            for (int i = (int)Math.Ceiling(Math.Min(from,to)); i <= Math.Max(from,to); i++)
            {
                bool direction;
                if (occupied.TryGetValue(key + i, out direction) && direction != (to > from))
                    throw new InvalidDataException("相向取料的分拣器路径重叠");
                occupied[key + i] = to > from;
            }
        }

        static bool SorterSlot(BlueprintBuilding item, int slot)
        {
            if (Stock.Belts.Contains(item.itemId)) return slot == -1;
            // SlotConfig.insertPoses lengths. A valid slot on a 12-port
            // assembler need not exist on an oil refinery or chemical plant.
            switch (item.itemId)
            {
                case GameIds.ThermalPlant:
                case GameIds.FusionPlant: return slot >= 0 && slot < 5;
                case GameIds.ArtificialStar: return slot >= 0 && slot < 4;
                case GameIds.RayReceiver: return false;
                case GameIds.ChemicalPlant:
                case GameIds.QuantumChemicalPlant: return slot >= 0 && slot < 8;
                case GameIds.Refinery:
                case GameIds.ParticleCollider:
                case GameIds.AnalysisBase: return slot >= 0 && slot < 9;
                default: return !Junction(item.itemId) && !Tower(item.itemId) && slot >= 0 && slot < 12;
            }
        }

        // Once all routes are known, remove a straight rise and fall on a
        // free end only if no other belt projects onto its full footprint.
        // Turns, machine taps and device stubs delimit the free approach.
        internal static int GroundOpenEnds(BlueprintData page)
        {
            var parts = page.buildings;
            if (!parts.Any(b => Stock.Belts.Contains(b.itemId) && b.localOffset_z > 0)) return 0;
            var previous = new BlueprintBuilding[parts.Length];
            var taps = new HashSet<int>();
            var space = new BeltSpace(parts.Length);
            foreach (var b in parts)
            {
                if (Stock.Arms.Contains(b.itemId))
                {
                    taps.Add(b.inputObj.index);
                    taps.Add(b.outputObj.index);
                }
                if (!Stock.Belts.Contains(b.itemId)) continue;
                space.Check(b);
                var next = b.outputObj;
                if (next == null || !Stock.Belts.Contains(next.itemId)) continue;
                if (previous[next.index] != null) return 0;
                previous[next.index] = b;
            }
            space.ProtectOpenPorts(parts);
            int lowered = 0;
            var ramp = new List<BlueprintBuilding>();
            foreach (var end in parts)
            {
                if (!Stock.Belts.Contains(end.itemId) || end.parameters == null || end.parameters.Length < 2 ||
                    end.parameters[0] <= 0 || end.localOffset_z != 0 || end.inputObj != null) continue;
                bool reverse = end.outputObj == null;
                if (!reverse && previous[end.index] != null) continue;
                ramp.Clear();
                var a = end;
                int dx = 0, dy = 0;
                while (a != null && !taps.Contains(a.index))
                {
                    var b = reverse ? previous[a.index] : a.outputObj;
                    if (b == null || !Stock.Belts.Contains(b.itemId) || b.inputObj != null || b.localOffset_z > 1) break;
                    int x = Math.Sign(b.localOffset_x - a.localOffset_x), y = Math.Sign(b.localOffset_y - a.localOffset_y);
                    if (a == end) { dx = x; dy = y; }
                    if (x != dx || y != dy || space.Crossed(a, b)) break;
                    if (b.localOffset_z > 0) ramp.Add(b);
                    else if (ramp.Count > 0)
                    {
                        foreach (var cell in ramp) cell.localOffset_z = cell.localOffset_z2 = 0;
                        lowered += ramp.Count;
                        break;
                    }
                    a = b;
                }
            }
            return lowered;
        }

        // Record the open edge as well as the node. Otherwise a 1.5-cell
        // straight span can pass through a perpendicular belt between nodes.
        // The half-cell raster and quarter-level bits are exact for straight
        // grid runs and half-height ramps. Fractional device stubs are not
        // snapped onto their parent building.
        sealed class BeltSpace
        {
            readonly Dictionary<long, ulong> occupied;
            internal BeltSpace(int count) { occupied = new Dictionary<long, ulong>(count * 2); }

            static long Key(float x, float y)
            {
                // Mix X before combining so grid diagonals don't all get
                // identical hashes from the default long comparer.
                // A floating-point cast directly to uint can saturate all
                // negative coordinates at zero on newer runtimes.
                uint u = unchecked((uint)(int)Math.Round(x * 512));
                uint v = unchecked((uint)(int)Math.Round(y * 512));
                return ((long)unchecked(u * 2654435761U) << 32) | v;
            }

            internal void Body(BlueprintBuilding b)
            {
                Reserve(b.localOffset_x, b.localOffset_y);
                if (b.recipeId <= 0) return;
                // Reserve interior grid cells under the machine in its own
                // coordinates. The chemical plant's southern face is inset
                // by one grid cell; the refinery's long axis rotates with it.
                int east = 1, west = 1, north = 1, south = 1;
                switch (b.itemId)
                {
                    case GameIds.ChemicalPlant:
                    case GameIds.QuantumChemicalPlant: east = west = 3; north = 2; break;
                    case GameIds.MatrixLab:
                    case GameIds.SelfEvolutionLab: east = west = north = south = 2; break;
                    case GameIds.ParticleCollider: east = west = 4; north = south = 2; break;
                    case GameIds.Refinery: north = south = 3; break;
                }
                int turn = ((int)Math.Round(b.yaw / 90) + 4) % 4;
                for (int x = -west; x <= east; ++x)
                    for (int y = -south; y <= north; ++y)
                        if (x != 0 || y != 0)
                            Reserve(b.localOffset_x + x * AxisY[turn] + y * AxisX[turn],
                                b.localOffset_y + y * AxisY[turn] - x * AxisX[turn]);
            }

            void Reserve(float x, float y)
            {
                long key = Key(x, y);
                ulong previous;
                if (occupied.TryGetValue(key, out previous) && previous != ulong.MaxValue)
                    throw new InvalidDataException("建筑与传送带位置冲突");
                occupied[key] = ulong.MaxValue;
            }

            void Mark(float x, float y, float z)
            {
                long key = Key(x, y);
                int level = (int)Math.Round(z * 4);
                ulong old;
                occupied.TryGetValue(key, out old);
                if ((old & (127UL << level)) != 0)
                    throw new InvalidDataException("传送带净空不足 @" + x + "," + y + "," + z);
                occupied[key] = old | (8UL << level);
            }

            // Each mark owns one bit per occupied level. Inspect the whole
            // edge, including the half-cell samples of stretched belts.
            // A lifted belt can legally pass above an unused splitter socket.
            // Keep the projection blocked only for the lowering pass.
            internal void ProtectOpenPorts(IEnumerable<BlueprintBuilding> parts)
            {
                var used = new Dictionary<int,int>();
                foreach (var b in parts)
                {
                    if (!Stock.Belts.Contains(b.itemId)) continue;
                    bool inlet = b.outputObj != null && b.outputObj.itemId == Splitter;
                    var splitter = inlet ? b.outputObj : b.inputObj;
                    if (splitter == null || splitter.itemId != Splitter) continue;
                    int mask;
                    used.TryGetValue(splitter.index, out mask);
                    used[splitter.index] = mask | (1 << (inlet ? b.outputToSlot : b.inputFromSlot));
                }
                foreach (var b in parts)
                {
                    if (b.itemId != Splitter) continue;
                    int mask;
                    used.TryGetValue(b.index, out mask);
                    for (int slot = 0; slot < 4; ++slot)
                    {
                        if ((mask & (1 << slot)) != 0 || PortLevel(b, slot) != 0) continue;
                        int face = PortFace(b, slot);
                        occupied[Key(b.localOffset_x + AxisX[face], b.localOffset_y + AxisY[face])] = ulong.MaxValue;
                    }
                }
            }

            internal bool Crossed(BlueprintBuilding a, BlueprintBuilding b)
            {
                float dx = b.localOffset_x - a.localOffset_x, dy = b.localOffset_y - a.localOffset_y;
                int steps = (int)Math.Round(2 * Math.Max(Math.Abs(dx), Math.Abs(dy)));
                if (steps < 2) return true;
                for (int i = 0; i <= steps; i++)
                {
                    ulong levels;
                    if (!occupied.TryGetValue(Key(a.localOffset_x + dx * i / steps, a.localOffset_y + dy * i / steps), out levels)
                        || (levels & (levels - 1)) != 0) return true;
                }
                return false;
            }

            internal void Check(BlueprintBuilding b)
            {
                float x = b.localOffset_x, y = b.localOffset_y, z = b.localOffset_z;
                if (!(z >= 0 && z <= 14) || Math.Abs(2 * z - Math.Round(2 * z)) > .001f)
                    throw new InvalidDataException("非法带层");
                Mark(x, y, z);
                var next = b.outputObj;
                if (next == null || !Stock.Belts.Contains(next.itemId)) return;
                float dx = next.localOffset_x - x, dy = next.localOffset_y - y, dz = next.localOffset_z - z;
                float length = Math.Max(Math.Abs(dx), Math.Abs(dy));
                if (Math.Abs(dz) > .501f || Math.Abs(dz) > .501f * length ||
                    length < .001f || length > 1.501f || Math.Min(Math.Abs(dx), Math.Abs(dy)) > .01f ||
                    length > 1.001f && Math.Abs(dz) > .001f)
                    throw new InvalidDataException("传送带长度或坡度不合法");
                int steps = (int)Math.Round(2 * length);
                if (Math.Abs(steps - 2 * length) > .001f) return; // device stub
                for (int i = 1; i < steps; i++)
                    Mark(x + dx * i / steps, y + dy * i / steps, z + dz * i / steps);
            }
        }
    }
}
