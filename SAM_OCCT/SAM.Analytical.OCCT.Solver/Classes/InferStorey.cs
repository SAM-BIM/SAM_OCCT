// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;
using M = System.Math;

namespace SAM.Analytical.OCCT.Solver
{
    internal sealed partial class StoreyAlignment
    {
        private int lowerCount, anchorCount;

        // Use the partition schedule from the same recovery, before any movement.
        // Establish one band independently of the user's limit, including rooms
        // outside that limit. A wide limit must never pull in the next storey.
        private double InferStorey(List<List<Face3D>> originals, HashSet<(int a, int b, bool slab)> pairs)
        {
            var slabs = pairs.Where(p => p.slab).ToList();
            Check(slabs.Count > 0, "No shared slab to establish a lower storey.");
            datum = floor = before.Min(b => b.low);
            ceiling = slabs.Min(p => M.Min(before[p.a].high, before[p.b].high));
            var lower = Enumerable.Range(0, before.Count).Where(i => before[i].low < ceiling - Tol).ToList();
            var anchors = new HashSet<int>();
            foreach (var p in slabs)
            {
                int i = before[p.a].low < before[p.b].low ? p.a : p.b;
                if (before[i].low >= ceiling - Tol) continue;
                Check(Near(before[i].low, floor) && Near(before[i].high, ceiling),
                    "Conflicting lower levels at shared slabs.");
                anchors.Add(i);
            }
            Check(anchors.Count >= 2, "Need two lower rooms with the same floor and shared ceiling.");
            anchorCount = anchors.Count;
            lowerCount = lower.Count;

            // Pairing displaces the shared ceiling to the slab centre. Compare
            // clear heights on the original skins, not the adjusted anchor rooms.
            var clear = new List<double>();
            foreach (int i in lower)
            {
                var loops = originals[i].Select(f => Loop(f).Select(Height).ToList()).ToList();
                double lo = loops.Min(z => z.Min()), hi = loops.Max(z => z.Max());
                Check(loops.All(z => z.All(h => Near(h, lo) || Near(h, hi))) &&
                    loops.Count(z => z.All(h => Near(h, lo))) == 1 && loops.Count(z => z.All(h => Near(h, hi))) == 1,
                    "Pitched or stepped lower room.");
                Check(Near(lo, before[i].low) && (anchors.Contains(i) || Near(hi, before[i].high)),
                    "Adjusted caps outside the shared slab anchors.");
                clear.Add(hi - lo);
            }
            Check(Near(clear.Min(), clear.Max()) && lower.Max(i => before[i].low) + Tol < lower.Min(i => before[i].high),
                "Different clear heights or separate lower storeys.");
            var walls = lower.ToDictionary(i => i, i => new HashSet<int>());
            foreach (var p in pairs.Where(p => !p.slab))
            {
                if (!walls.ContainsKey(p.a) || !walls.ContainsKey(p.b)) continue;
                walls[p.a].Add(p.b);
                walls[p.b].Add(p.a);
            }
            CheckSupport(walls, anchors);

            foreach (int i in lower)
            {
                var b = before[i];
                if (M.Max(M.Abs(b.low - floor), M.Abs(b.high - ceiling)) <= maxMovement + 1e-10)
                    selected.Add(i);
            }
            Check(selected.Count > anchorCount, "No additional room has both ends within _maxMovement_.");
            return maxMovement;
        }

        private static bool WholeMillimetres(double offset) => Near(offset, M.Round(offset * 1000) / 1000);

        private void CheckSupport(Dictionary<int, HashSet<int>> walls, HashSet<int> anchors)
        {
            // Each run must be bracketed by distinct anchors. Remove each room
            // in turn: a spur, even a loop on a single junction, loses support.
            foreach (int omitted in walls.Keys)
            {
                var visited = new HashSet<int>(anchors) { omitted };
                var queue = new Queue<int>(anchors.Where(i => i != omitted));
                while (queue.Count > 0)
                    foreach (int next in walls[queue.Dequeue()])
                        if (visited.Add(next)) queue.Enqueue(next);
                Check(visited.Count == walls.Count, "A lower room lacks independent wall paths to two slab anchors.");
            }

            // Test each run separately so a noisy wing cannot authorise an
            // unrelated step. A set-out dimension is a veto, never permission.
            var seen = new HashSet<int>(anchors);
            foreach (int start in walls.Keys)
            {
                if (!seen.Add(start)) continue;
                var queue = new Queue<int>();
                queue.Enqueue(start);
                var offsets = new List<double>();
                while (queue.Count > 0)
                {
                    int i = queue.Dequeue();
                    double offset = before[i].low - floor;
                    Check(!WholeMillimetres(offset) && !walls[i].Any(j =>
                        !Near(before[i].low, before[j].low) && WholeMillimetres(before[i].low - before[j].low)),
                        "Possible deliberate split at a whole-millimetre floor offset from the datum or a neighbour.");
                    offsets.Add(offset);
                    foreach (int next in walls[i])
                        if (seen.Add(next)) queue.Enqueue(next);
                }
                offsets.Sort();
                var rises = new List<double>();
                double last = 0;
                foreach (double offset in offsets)
                    if (!Near(last, offset))
                    {
                        rises.Add(offset - last);
                        last = offset;
                    }
                Check(rises.Count >= 3 && !Near(rises.Skip(1).Min(), rises.Skip(1).Max()),
                    "Possible split level or regular steps. No irregular series of floor offsets between anchors.");
            }
        }
    }
}
