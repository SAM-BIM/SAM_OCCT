// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical.Solver;
using SAM.Core;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using M = System.Math;

namespace SAM.Analytical.OCCT.Solver
{
    public sealed partial class RoomWorkflow
    {

        public string Alignment { get; private set; }

        /// <summary>One approved branch-wide group, e.g. Roof 13 13 13.008 (target then source elevations in m).</summary>
        public static RoomWorkflow SolveAligned(IEnumerable<Panel> panels, RoomMethod method, int expectedRooms,
            bool closeTrialGaps, string alignment) =>
            SolveAligned(panels, method, expectedRooms, closeTrialGaps, alignment, 0);

        /// <summary>As above. A positive bucketBetweenLevels (metres) merges flat levels of connected room skins that are closer than
        /// this into one level, as on Solve3D. Zero is off. It cannot be combined with an alignment text.</summary>
        public static RoomWorkflow SolveAligned(IEnumerable<Panel> panels, RoomMethod method, int expectedRooms,
            bool closeTrialGaps, string alignment, double bucketBetweenLevels)
        {
            var input = panels?.ToList();
            var baseline = SolveCore(ref input, method, expectedRooms, closeTrialGaps, RoomSolvers.Native);
            bool merge = bucketBetweenLevels != 0;
            if (!merge && string.IsNullOrWhiteSpace(alignment)) return baseline;
            try
            {
                Require(bucketBetweenLevels >= 0 && !double.IsInfinity(bucketBetweenLevels), "Use a finite non-negative bucketBetweenLevels_ in metres.");
                Require(!merge || string.IsNullOrWhiteSpace(alignment), "Use either bucketBetweenLevels_ or _alignment_. Clear one input.");
                Require(baseline.Cluster != null && baseline.Method == RoomMethod.RoomSkins, "Requires a passing RoomSkins result." +
                    (!merge ? "" : baseline.Cluster == null ? " The model gives no rooms before any level is merged."
                    : FormattableString.Invariant($" This result comes from {baseline.Method}, which does not use this input. When Standard cleans and extends panels, it merges levels within a fixed {SolverComponentDefaults.BucketBetweenLevels} m.")));
                if (merge) return baseline.AlignLevels(input, bucketBetweenLevels);
                if (alignment.TrimStart().StartsWith("Storey", StringComparison.Ordinal))
                    return baseline.AlignStorey(input, alignment);
                return baseline.Align(input, alignment);
            }
            catch (Exception e)
            {
                baseline.warnings.Add($"Skipped alignment '{(merge ? "bucketBetweenLevels_" : alignment)}'. Kept original result. {e.Message}");
                return baseline;
            }
        }

        private const double Epsilon = 1e-7;
        private static bool Same(double a, double b) => M.Abs(a - b) <= Epsilon;
        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static List<Point3D> Loop(Panel p)
        {
            var face = p.GetFace3D();
            Require(!(face.GetInternalEdge3Ds()?.Count > 0) && !(p.Apertures?.Count > 0)
                && face.GetExternalEdge3D() is Polygon3D, "Requires simple polygons without openings.");
            return ((Polygon3D)face.GetExternalEdge3D()).GetPoints();
        }

        private RoomWorkflow Align(List<Panel> input, string request)
        {
            var words = request.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            bool roof = words.Length > 0 && words[0] == "Roof";
            Require(words.Length >= 3 && (roof || words[0] == "Floor"), "Use Roof or Floor, target and source heights in metres.");
            var values = words.Skip(1).Select(w => double.Parse(w, NumberStyles.Float, CultureInfo.InvariantCulture)).ToList();
            double target = values[0];
            var levels = values.Skip(1).OrderBy(z => z).ToList();
            // Source matching tolerates small coordinate noise. Movement limits only allow
            // arithmetic roundoff when subtracting the elevations.
            const double roundoff = 1e-12;
            Require(levels.All(z => M.Abs(z - target) <= .05 + roundoff)
                && levels.Zip(levels.Skip(1), (a,b) => b - a).All(d => d > 2 * Epsilon),
                "Use distinct source heights within 50 mm of the target.");
            bool Selected(double z) => levels.Any(h => Same(h, z));
            var found = new List<double>();
            var edges = new List<(Point3D a, Point3D b)>();
            var ends = new List<(Point3D a, Point3D b)>();
            var edits = new List<string>();
            var copies = Copy(input);
            var reaches = Modify.ResolveMaxExtends(null, input, out _);
            for (int i = 0; i < input.Count; i++)
            {
                var panel = input[i];
                var points = Loop(panel);
                var end = points.Where(p => Selected(p.Z)).ToList();
                var zs = end.Select(p => p.Z).ToList();
                if (zs.Count == 0) continue;
                double from = zs[0];
                if (panel.PanelType.PanelGroup() == PanelGroup.Wall)
                {
                    Require(points.Count == 4 && zs.Count == 2 && zs.All(z => Same(z, from))
                        && points.All(p => roof ? p.Z <= from + Epsilon : p.Z >= from - Epsilon)
                        && points.All(p => points.Any(q => Same(q.X,p.X) && Same(q.Y,p.Y) && !Same(q.Z,p.Z))),
                        $"Ambiguous or inclined incident wall {panel.Guid}.");
                    ends.Add((end[0], end[1]));
                }
                else
                {
                    Require((roof ? panel.PanelType == PanelType.Roof : panel.PanelType.PanelGroup() == PanelGroup.Floor)
                        && points.All(p => Same(p.Z, from)), $"Wrong role or slope on {panel.Guid}.");
                    found.Add(from);
                    for (int j = 0; j < points.Count; j++) edges.Add((points[j], points[(j+1) % points.Count]));
                }
                if (Same(from, target)) continue;
                double move = zs.Max(z => M.Abs(target - z));
                Require(move <= .05 + roundoff && move <= reaches[i] + roundoff && !panel.TryGetValue(SolverParameter.Weight, out double _)
                    && (!panel.TryGetValue(SolverParameter.MaxExtend, out double limit) || move <= limit + roundoff),
                    $"Check MaxExtend or explicit weight on {panel.Guid}.");
                var face = new Face3D(new Polygon3D(points.Select(p => Same(p.Z, from)
                    ? new Point3D(p.X, p.Y, target) : p).ToList()));
                copies[i] = global::SAM.Analytical.Create.Panel(panel.Guid, panel, face);
                edits.Add($"{panel.Guid} {from:G12} to {target:G12} m ({move * 1000:G6} mm)");
            }
            Require(levels.All(h => found.Any(z => Same(z,h))) && edits.Count > 0, "Missing source height or already aligned.");
            // Every selected edge must have a unique incident wall, including the stationary anchors.
            Require(edges.Count == ends.Count, "Incomplete wall support.");
            foreach (var edge in edges)
            {
                Require(ends.RemoveAll(e => (e.a.Distance(edge.a) <= Epsilon && e.b.Distance(edge.b) <= Epsilon)
                    || (e.a.Distance(edge.b) <= Epsilon && e.b.Distance(edge.a) <= Epsilon)) == 1,
                    "Missing or ambiguous wall support.");
            }
            var candidate = Retry(copies, RoomCount);
            Require(candidate.Cluster != null, candidate.Failure ?? "Recovery failed.");
            var changes = CheckAlignment(candidate.Cluster, roof, Selected, target, found);
            candidate.warnings.InsertRange(0, warnings.Except(candidate.warnings));
            candidate.Alignment = $"Aligned {words[0]} to {target:G12} m. {changes}. Sources: " + string.Join(", ", edits);
            return candidate;
        }

        // Restrict comparison to vertical prisms. A constant footprint and a checked height
        // interval determine the solid, even if recovery splits a wall at a neighbouring cap.
        private sealed class Prism
        {
            internal Space Room;
            internal Panel Bottom, Top;
            internal double Low, High, Volume;
            internal Prism(AdjacencyCluster cluster, Space room)
            {
                Room = room;
                var shell = cluster.Shell(room);
                Volume = RoomVolume.Of(shell);
                var box = shell.GetBoundingBox();
                Low = box.Min.Z;
                High = box.Max.Z;
                foreach (var panel in cluster.GetPanels(room))
                {
                    var loop = Loop(panel);
                    if (loop.All(p => Same(p.Z, Low)) && Bottom == null) Bottom = panel;
                    else if (loop.All(p => Same(p.Z, High)) && Top == null) Top = panel;
                    else Require(M.Abs(panel.GetFace3D().GetPlane().Normal.Z) < Epsilon,
                        "Requires vertical walls and one horizontal cap per side.");
                }
                Require(Bottom != null && Top != null && SamePlan(Bottom, Top)
                    && M.Abs(Volume - Bottom.GetFace3D().GetArea() * (High - Low)) <= Volume * 1e-6, "Non-prismatic room or inconsistent volume.");
            }
        }

        private static bool SamePlan(Panel a, Panel b)
        {
            var x = Loop(a);
            var y = Loop(b);
            bool Matches(Point3D p, Point3D q) => Same(p.X,q.X) && Same(p.Y,q.Y);
            int start = y.FindIndex(q => Matches(x[0], q));
            return x.Count == y.Count && start >= 0 && new[] { 1, -1 }.Any(step =>
                x.Select((p,i) => Matches(p, y[(start + y.Count + step*i) % y.Count])).All(ok => ok));
        }

        private static Dictionary<(int,int,bool), double> Pairs(AdjacencyCluster cluster, List<Prism> rooms)
        {
            var ids = rooms.Select((r,i) => (r.Room.Guid,i)).ToDictionary(x => x.Guid, x => x.i);
            var pairs = new Dictionary<(int,int,bool), double>();
            foreach (var p in cluster.GetPanels())
            {
                var owners = cluster.GetSpaces(p);
                if (owners.Count != 2) continue;
                int a = ids[owners[0].Guid], b = ids[owners[1].Guid];
                bool wall = p.PanelType.PanelGroup() == PanelGroup.Wall;
                var key = (M.Min(a,b), M.Max(a,b), wall);
                double height = wall ? M.Min(rooms[a].High, rooms[b].High) - M.Max(rooms[a].Low, rooms[b].Low) : 1;
                Require(height > 0, "Invalid shared wall interval.");
                pairs.TryGetValue(key, out double previous);
                pairs[key] = previous + p.GetFace3D().GetArea() / height;
            }
            return pairs;
        }

        private string CheckAlignment(AdjacencyCluster after, bool roof, Func<double,bool> selected, double target, List<double> sources)
        {
            int count = sources.Count;
            var before = Cluster.GetSpaces().Select(s => new Prism(Cluster,s)).ToList();
            var matched = new List<Prism>();
            var group = new HashSet<int>();
            double delta = 0;
            foreach (var old in before)
            {
                var owners = after.GetSpaces(old.Room.Location, false);
                Require(owners?.Count == 1, "Room correspondence failed.");
                var next = new Prism(after, owners.Single());
                double z = roof ? old.High : old.Low;
                if (selected(z))
                {
                    Require(Cluster.GetSpaces(roof ? old.Top : old.Bottom).Count == 1, "Shared slab requires separate review.");
                    int source = sources.FindIndex(h => Same(h,z));
                    Require(source >= 0, "Source elevation lost in recovery.");
                    sources.RemoveAt(source);
                    // Unchanged footprints cannot create a new overlap unless a moving interval
                    // crosses another room's opposite cap. Refuse even a possible contact.
                    Require(!before.Any(other => roof
                        ? other.Low >= z - Epsilon && other.Low <= target + Epsilon
                        : other.High <= z + Epsilon && other.High >= target - Epsilon),
                        "Movement could cross another storey.");
                    group.Add(matched.Count);
                }
                Require(SamePlan(old.Bottom, next.Bottom) && old.Bottom.PanelType == next.Bottom.PanelType
                    && old.Top.PanelType == next.Top.PanelType
                    && Same(next.Low, !roof && selected(z) ? target : old.Low)
                    && Same(next.High, roof && selected(z) ? target : old.High),
                    "Footprint, exposure or elevation changed outside the approved group.");
                matched.Add(next);
                delta += next.Volume - old.Volume;
            }
            Require(group.Count == count && matched.Select(p => p.Room.Guid).Distinct().Count() == RoomCount,
                "Ambiguous source caps or room correspondence.");
            var pairs = Pairs(Cluster, before);
            var updated = Pairs(after, matched);
            Require(pairs.Count == updated.Count && pairs.All(p => updated.TryGetValue(p.Key, out double size)
                && Same(p.Value, size)), "Room adjacency, shared length or slab area changed.");
            var reached = new HashSet<int> { group.First() };
            int previous;
            do
            {
                previous = reached.Count;
                foreach (var (a,b,wall) in pairs.Keys)
                {
                    if (!wall) continue;
                    if (reached.Contains(a) && group.Contains(b)) reached.Add(b);
                    if (reached.Contains(b) && group.Contains(a)) reached.Add(a);
                }
            } while (previous != reached.Count);
            Require(reached.Count == count, "Split disconnected groups into separate branches.");
            return $"{count} caps, {pairs.Count} shared room pairs preserved, volume change {delta:G8} m³";
        }
    }
}
