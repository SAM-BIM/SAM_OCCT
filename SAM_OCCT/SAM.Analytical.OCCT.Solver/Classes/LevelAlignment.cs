// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical.Solver;
using SAM.Core;
using SAM.Geometry.OCCT;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using M = System.Math;

namespace SAM.Analytical.OCCT.Solver
{
    // bucketBetweenLevels for room skins. Floors and ceilings are read from the recovered rooms and moved before OCCT splits
    // the shared faces, so a merged level needs no later repair.
    internal sealed partial class StoreyAlignment
    {
        private sealed class Cap
        {
            internal LevelEnd End;
            internal List<Face3D> Faces;
            internal bool Up, Low, High, Slab;
            internal double Area => End.Area;
        }

        private readonly double bucket;
        private readonly List<string> merged = new List<string>();
        private readonly List<string> kept = new List<string>();
        private readonly Dictionary<int, double> lowTargets = new Dictionary<int, double>();
        private readonly Dictionary<int, double> highTargets = new Dictionary<int, double>();
        private List<List<Cap>> caps;
        private int stampedCount;

        /// <summary>True when no two separate levels lie within the bucket, so there is nothing to decide.</summary>
        internal bool NothingToMerge { get; private set; }
        internal string StampNote => stampedCount == 0 ? "" : $" {stampedCount} stamped floor or ceiling levels stay as drawn.";
        /// <summary>Levels within the bucket that stay as drawn, with the reason.</summary>
        internal IReadOnlyList<string> Kept => kept;

        internal StoreyAlignment(List<Panel> input, double bucket)
        {
            this.input = input;
            this.bucket = bucket;
        }

        private string Local(double height) => FormattableString.Invariant($"{height - datum:F6}");

        private void MergeLevels(List<Shell> shells, List<List<Face3D>> originals, Dictionary<Face3D, int> indices,
            HashSet<(int a, int b, bool slab)> pairs, List<double> reaches)
        {
            datum = before.Min(b => b.low);
            ReadCaps(shells, originals, indices, pairs);
            var steps = shells.Select((s, i) => s.Face3Ds.SelectMany(Loop).Select(Height)
                .Where(z => !Near(z, before[i].low) && !Near(z, before[i].high)).ToList()).ToList();
            var levels = new LevelGroups(caps.SelectMany(c => c).Select(c => c.End),
                (end, target) => Blocked(end, target, originals, indices, reaches), after => Conflict(after, steps, pairs));

            foreach (var group in levels.Plan(bucket))
            {
                var heights = new List<double>();
                foreach (var end in group.Ends)
                    if (heights.Count == 0 || !Near(heights[heights.Count - 1], end.Height)) heights.Add(end.Height);
                if (group.Refusal != null)
                {
                    double works = levels.SmallestBucket(group.Ends[0], bucket);
                    kept.Add($"Kept levels {string.Join(", ", heights.Select(Local))} m as drawn: {group.Refusal}. " +
                        (double.IsNaN(works) ? "No larger bucketBetweenLevels_ merges them."
                            : FormattableString.Invariant($"The smallest bucketBetweenLevels_ that merges them is {works:F6} m.")));
                    continue;
                }
                var moving = new HashSet<LevelEnd>(group.Ends.Where(group.Moves));
                foreach (var cap in caps.SelectMany(c => c).Where(c => moving.Contains(c.End)))
                    (cap.Low ? lowTargets : highTargets).Add(cap.End.Room, group.Target);
                merged.Add($"Merged levels {string.Join(", ", heights.Select(Local))} m to {Local(group.Target)} m. " +
                    $"Moved {moving.Count} of {group.Ends.Count} floors and ceilings.");
            }
            NothingToMerge = merged.Count == 0 && kept.Count == 0;
            Check(merged.Count > 0, string.Join(" ", kept) + StampNote);
            MoveEnds(shells);
        }

        private void ReadCaps(List<Shell> shells, List<List<Face3D>> originals, Dictionary<Face3D, int> indices,
            HashSet<(int a, int b, bool slab)> pairs)
        {
            var block = Enumerable.Range(0, shells.Count).ToArray();
            int Root(int i) { while (block[i] != i) i = block[i]; return i; }
            foreach (var p in pairs) block[Root(p.a)] = Root(p.b);

            bool Level(Vector3D normal, List<double> heights) =>
                M.Abs(normal.DotProduct(up)) >= 1 - Tol && heights.All(z => Near(z, heights[0]));
            bool Kept(Panel p) => p.TryGetValue(SolverParameter.Weight, out double _) ||
                (p.TryGetValue(SolverParameter.MaxExtend, out double reach) && reach <= 0);

            caps = new List<List<Cap>>();
            for (int i = 0; i < shells.Count; i++)
            {
                var room = new List<Cap>();
                var slopes = new List<double>();
                var faces = shells[i].Face3Ds;
                for (int j = 0; j < faces.Count; j++)
                {
                    var normal = shells[i].Normal(j, true)?.Unit;
                    Check(normal != null, "Missing outward normal.");
                    var heights = Loop(faces[j]).Select(Height).ToList();
                    if (!Level(normal, heights))
                    {
                        // Anything neither level nor upright: a pitched roof, a ramp or a leaning wall.
                        if (M.Abs(normal.DotProduct(up)) > Tol) slopes.AddRange(heights);
                        continue;
                    }
                    bool upward = normal.DotProduct(up) > 0;
                    var cap = room.FirstOrDefault(c => c.Up == upward && Near(c.End.Height, heights[0]));
                    if (cap == null)
                        room.Add(cap = new Cap { Up = upward, Faces = new List<Face3D>(), Low = !upward && Near(heights[0], before[i].low),
                            High = upward && Near(heights[0], before[i].high),
                            End = new LevelEnd { Room = i, Block = Root(i), Height = heights[0] } });
                    cap.Faces.Add(faces[j]);
                    cap.End.Area += faces[j].GetArea();
                }
                foreach (var cap in room)
                {
                    cap.End.Fixed = !(cap.Low || cap.High) || slopes.Any(z => Near(z, cap.End.Height));
                    cap.End.Stamped = originals[i].Any(f => Kept(input[indices[f]]) &&
                        Level(f.GetPlane().Normal.Unit, Loop(f).Select(Height).ToList()) && Near(Height(Loop(f)[0]), cap.End.Height));
                }
                caps.Add(room);
            }
            foreach (var p in pairs.Where(p => p.slab))
                foreach (var a in caps[p.a])
                    foreach (var b in caps[p.b].Where(b => b.Up != a.Up && Near(a.End.Height, b.End.Height)))
                    {
                        // A shared slab stays the reference for its rooms even when it carries a stamp.
                        a.Slab = b.Slab = a.End.Fixed = b.End.Fixed = true;
                        a.End.Stamped = b.End.Stamped = false;
                    }
            foreach (var room in caps)
                foreach (var cap in room) cap.End.Anchored = room.Any(c => c != cap && c.Slab);
            stampedCount = caps.SelectMany(c => c).Count(c => c.End.Stamped);
        }

        // Every source panel that ends at the moving level is extended or trimmed by the full movement.
        private string Blocked(LevelEnd end, double target, List<List<Face3D>> originals, Dictionary<Face3D, int> indices, List<double> reaches)
        {
            foreach (var face in originals[end.Room])
            {
                var travel = Loop(face).Select(Height).Where(z => Near(z, end.Height)).Select(z => M.Abs(z - target)).ToList();
                if (travel.Count == 0) continue;
                int k = indices[face];
                if (input[k].TryGetValue(SolverParameter.Weight, out double _)) return $"panel {input[k].Guid} has an explicit Weight";
                double reach = input[k].TryGetValue(SolverParameter.MaxExtend, out double stamp) ? stamp : reaches[k];
                if (travel.Max() > reach + 1e-10)
                    return FormattableString.Invariant($"panel {input[k].Guid} would exceed its MaxExtend of {reach:0.######} m");
            }
            return null;
        }

        private (string, List<LevelEnd>) Conflict(Func<LevelEnd, double> after, List<List<double>> steps, HashSet<(int a, int b, bool slab)> pairs)
        {
            var bounds = caps.Select((room, i) => (
                low: room.Where(c => c.Low).Select(c => after(c.End)).DefaultIfEmpty(before[i].low).First(),
                high: room.Where(c => c.High).Select(c => after(c.End)).DefaultIfEmpty(before[i].high).First())).ToList();
            List<LevelEnd> Ends(params int[] rooms) => rooms.SelectMany(i => caps[i]).Select(c => c.End).ToList();
            for (int i = 0; i < bounds.Count; i++)
                if (bounds[i].high - bounds[i].low <= Tol || steps[i].Any(z => z <= bounds[i].low + Tol || z >= bounds[i].high - Tol))
                    return ("a room would lose its height or pass a step inside it", Ends(i));
            foreach (var p in pairs.Where(p => !p.slab))
                if (M.Min(bounds[p.a].high, bounds[p.b].high) - M.Max(bounds[p.a].low, bounds[p.b].low) <= Tol)
                    return ("two rooms would lose their shared wall", Ends(p.a, p.b));
            // A void between a ceiling and the floor above it is never closed or crossed.
            var all = caps.SelectMany(c => c).ToList();
            foreach (var ceiling in all.Where(c => c.Up))
                foreach (var floor in all.Where(c => !c.Up && c.End.Room != ceiling.End.Room))
                    if (floor.End.Height - ceiling.End.Height > Tol && after(floor.End) - after(ceiling.End) <= Tol && Overlap(ceiling, floor))
                        return ("a ceiling and the floor above it would meet", new List<LevelEnd> { ceiling.End, floor.End });
            return (null, null);
        }

        private readonly Dictionary<(Cap, Cap), bool> overlaps = new Dictionary<(Cap, Cap), bool>();
        private bool Overlap(Cap a, Cap b)
        {
            if (overlaps.TryGetValue((a, b), out bool found)) return found;
            var plane = a.Faces[0].GetPlane();
            found = a.Faces.Any(f => b.Faces.Any(g =>
            {
                var projected = plane.Project(g);
                Check(projected != null, "Cannot compare the plan of two rooms.");
                var common = Geometry.Planar.Query.Intersection(plane.Convert(plane.Project(f)), plane.Convert(projected), Tolerance.Distance);
                return common != null && common.Sum(c => c.GetArea()) > Tol;
            }));
            overlaps.Add((a, b), found);
            return found;
        }

        private void MoveEnds(List<Shell> shells)
        {
            for (int i = 0; i < shells.Count; i++)
            {
                var b = before[i];
                var point = shells[i].InternalPoint3D();
                Check(point != null, "Missing interior point.");
                points.Add(point);
                bool low = lowTargets.TryGetValue(i, out double bottom), high = highTargets.TryGetValue(i, out double top);
                after.Add((low ? bottom : b.low, high ? top : b.high));
                if (!low && !high) continue;
                selected.Add(i);
                Point3D Move(Point3D p)
                {
                    double z = Height(p);
                    double target = low && Near(z, b.low) ? bottom : high && Near(z, b.high) ? top : z;
                    if (target == z) return p;
                    maximum = M.Max(maximum, M.Abs(target - z));
                    return (Point3D)p.GetMoved(up * (target - z));
                }
                shells[i] = new Shell(shells[i].Face3Ds.Select(f => new Face3D(new Polygon3D(Loop(f).Select(Move).ToList()))).ToList());
                Check(shells[i].IsClosed(Tolerance.Distance), "Rebuilt room is open.");
            }
        }

        private double ExpectedVolume(int i, double volume)
        {
            double Area(bool low) => caps[i].Where(c => low ? c.Low : c.High).Sum(c => c.Area);
            return volume + Area(false) * (after[i].high - before[i].high) - Area(true) * (after[i].low - before[i].low);
        }

        // Rooms may now differ in height and shape, so shared walls are compared by their length in plan.
        private Dictionary<(int, int?, PanelType), (double size, double height)> LevelPairs(AdjacencyCluster cluster, Dictionary<Guid, int> ids)
        {
            var pairs = new Dictionary<(int, int?, PanelType), (double size, double height)>();
            var lines = new Dictionary<(int, int?, PanelType), List<(Vector3D normal, double offset, List<(double from, double to)> spans)>>();
            foreach (var panel in cluster.GetPanels())
            {
                var owners = cluster.GetSpaces(panel).Select(s => ids[s.Guid]).OrderBy(x => x).ToList();
                bool wall = panel.PanelType.PanelGroup() == PanelGroup.Wall;
                if (owners.Count == 1 && wall) continue;
                var key = (owners[0], owners.Count == 1 ? (int?)null : owners[1], panel.PanelType);
                var face = panel.GetFace3D();
                if (!wall)
                {
                    pairs.TryGetValue(key, out var previous);
                    double area = face.GetArea();
                    // The height of an outside floor or roof is checked with the room bounds. A shared slab must not move.
                    pairs[key] = (previous.size + area, owners.Count == 1 ? 0 : previous.height + area * (Height(face.GetCentroid()) - datum));
                    continue;
                }
                var normal = face.GetPlane().Normal.Unit;
                var loop = Loop(face);
                double Along(Vector3D v, Point3D p) => v.X * p.X + v.Y * p.Y + v.Z * p.Z;
                if (!lines.TryGetValue(key, out var found)) lines.Add(key, found = new List<(Vector3D, double, List<(double, double)>)>());
                int k = found.FindIndex(l => M.Abs(l.normal.DotProduct(normal)) >= 1 - Tol && Near(Along(l.normal, loop[0]), l.offset));
                if (k < 0) { k = found.Count; found.Add((normal, Along(normal, loop[0]), new List<(double, double)>())); }
                var direction = up.CrossProduct(found[k].normal).Unit;
                var along = loop.Select(p => Along(direction, p)).ToList();
                found[k].spans.Add((along.Min(), along.Max()));
            }
            foreach (var entry in lines)
            {
                double length = 0;
                foreach (var line in entry.Value)
                {
                    double end = double.NegativeInfinity;
                    foreach (var (from, to) in line.spans.OrderBy(s => s.from))
                    {
                        length += M.Max(0, to - M.Max(from, end));
                        end = M.Max(end, to);
                    }
                }
                pairs.Add(entry.Key, (length, 0));
            }
            return pairs;
        }

        private string VerifyLevels(AdjacencyCluster original, Dictionary<Guid, int> oldIds, AdjacencyCluster rebuilt, Dictionary<Guid, int> newIds, double delta)
        {
            var old = LevelPairs(original, oldIds);
            var current = LevelPairs(rebuilt, newIds);
            Check(old.Count == current.Count && old.All(p => current.TryGetValue(p.Key, out var x) &&
                Near(p.Value.size, x.size) && M.Abs(p.Value.height - x.height) <= Tol * M.Max(1, p.Value.size)),
                "Room ownership, exposure or ground contact, wall length or a shared slab would change.");
            return FormattableString.Invariant($"bucketBetweenLevels_ {bucket:0.######} m. {selected.Count} rooms changed, maximum movement {maximum:F6} m, volume change {delta:F5} m³. Levels in metres above the lowest recovered point.") +
                StampNote + "\n" + string.Join("\n", merged);
        }
    }
}
