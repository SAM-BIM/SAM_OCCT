// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using M = System.Math;

namespace SAM.Analytical.OCCT.Solver
{
    public static partial class Create
    {
        /// <summary>
        /// Explicit geometric assumption: narrow clearances between opposing room faces
        /// represent solid partitions. Supply planar polygonal room boundaries in metres.
        /// Separate intentional joints before calling. Produces a new geometry candidate.
        /// </summary>
        public static AdjacencyCluster RecoverRoomSkins(IEnumerable<Panel> panels, out SolverDiagnostics diagnostics,
            double maxWallGap = .50, double maxSlabGap = .15)
            => RecoverRoomSkinsCore(panels, out diagnostics, null, maxWallGap, maxSlabGap);

        internal static AdjacencyCluster RecoverRoomSkinsCore(IEnumerable<Panel> panels, out SolverDiagnostics diagnostics,
            StoreyAlignment storey, double maxWallGap = .50, double maxSlabGap = .15)
        {
            diagnostics = new SkinDiagnostics();
            if (!(maxWallGap >= 0 && maxWallGap < double.PositiveInfinity &&
                  maxSlabGap >= 0 && maxSlabGap < double.PositiveInfinity))
                return RefuseRecovery(diagnostics, "Supply finite non-negative partition limits in metres.");

            var input = panels?.ToList() ?? new List<Panel>();
            var source = new Dictionary<Guid, Face3D>();
            var roofs = new HashSet<Guid>();
            foreach (var panel in input)
            {
                var face = panel?.GetFace3D();
                if (face == null || !face.IsValid() || panel.Guid == Guid.Empty || source.ContainsKey(panel.Guid) ||
                    !(face.GetExternalEdge3D() is Polygon3D) || face.GetInternalEdge3Ds()?.Count > 0 ||
                    panel.Apertures?.Count > 0 || panel.PanelType == PanelType.Air ||
                    panel.PanelType == PanelType.Shade || panel.PanelType == PanelType.Undefined)
                    return RefuseRecovery(diagnostics, "Supply distinct polygonal room skins without openings.");
                if (panel.GetParameterSets()?.Any(s => s != null && s.Contains("SurfacePosition")) == true)
                    return RefuseRecovery(diagnostics, "SurfacePosition is already declared. Disable room-skin joining and check the declarations.");
                source.Add(panel.Guid, face);
                if (panel.PanelType == PanelType.Roof)
                    roofs.Add(panel.Guid);
            }
            if (source.Count < 4)
                return RefuseRecovery(diagnostics, "Supply at least one closed room.");

            // Use the same SAM_Solver stamps and precedence as the managed Solve3D stages.
            var ranges = Modify.ResolveConsolidationRanges(input);
            var reaches = Modify.ResolveMaxExtends(null, input, out var reachOrigins);
            var weights = Modify.ResolveWeights(null, input, out var origins);
            var byId = input.Select((panel, i) => (panel.Guid, i)).ToDictionary(x => x.Guid, x => x.i);
            if (ranges.Concat(reaches).Concat(weights).Any(double.IsInfinity))
                return RefuseRecovery(diagnostics, "SolverProperties must contain finite values.");

            var report = diagnostics;
            var options = new OcctBuildOptions { AvoidInternalShapes = false, SewBeforeBuild = false, FuzzyTolerance = Tolerance.Distance };
            AdjacencyCluster Outlines() => RecoverSupportedOutlines(input, source, ranges, weights, origins,
                maxWallGap, maxSlabGap, options, report, storey, BuildingUp(input.Select(p => (source[p.Guid].GetPlane().Normal, p.PanelType))));

            var shells = Geometry.OCCT.Create.Shells(source.OrderBy(p => p.Key).Select(p => p.Value), out var result, options);
            using (result)
            {
                if (result?.Success != true || shells == null || shells.Count == 0 || shells.Count != result.Cells.Count)
                    return Outlines();
            }

            var roomFaces = shells.Select(s => s.Face3Ds).ToList();
            var faces = roomFaces.SelectMany(f => f).ToList();
            var indicesByFace = new Dictionary<Face3D, int>();
            var unused = new HashSet<Guid>(source.Keys);
            foreach (var face in faces)
            {
                var id = unused.FirstOrDefault(key => SameBoundary(source[key], face));
                if (!unused.Remove(id))
                    return Outlines();
                indicesByFace.Add(face, byId[id]);
            }
            if (!unused.IsSubsetOf(roofs))
                return Outlines();
            diagnostics.Add(SolverStage.Snap, DiagnosticCode.PanelRecoveryMove, OcctDiagnosticSeverity.Warning,
                $"Room skins. Default gaps {maxWallGap} m walls, {maxSlabGap} m slabs. " +
                $"SolverProperties overrides on {ranges.Count(v => v > 0)} buckets, {origins.Count(v => v == ParameterProvenance.Stamped)} weights, {reachOrigins.Count(v => v == ParameterProvenance.Stamped)} extensions. " +
                $"Excluded {unused.Count} roof-typed panels that bound no closed room (see PanelRecoveryExcluded). Review joints, voids and ground conditions.");

            // Exclusions stay exclusions. Each one is reported with the rooms above it once they exist.
            var excluded = input.Where(p => unused.Contains(p.Guid)).ToList();
            AdjacencyCluster Excluded(AdjacencyCluster cluster, Vector3D frame = null)
            {
                ReportExcluded(cluster, excluded, report, frame);
                return cluster;
            }

            // Infer the building frame from the most supported cap and wall planes.
            // Axis sign and swapping the horizontal axes have no effect on matching.
            // Caps and walls are sought around the building's own vertical, so a tilt cannot hide them.
            var normals = faces.Select(f => f.GetPlane().Normal.Unit).ToList();
            var vertical = BuildingUp(faces.Select((f, i) => (normals[i], input[indicesByFace[f]].PanelType)));
            Vector3D Dominant(double min, double max) => normals.Where(n => M.Abs(Dot(n, vertical)) >= min && M.Abs(Dot(n, vertical)) <= max)
                .OrderByDescending(n => normals.Count(v => M.Abs(Dot(v, n)) > 1 - 1e-10)).FirstOrDefault();
            AdjacencyCluster Polyhedra() => Excluded(RecoverPolyhedra(shells, roomFaces, indicesByFace, input,
                ranges, reaches, weights, origins, maxWallGap, maxSlabGap, options, report, storey, vertical), vertical);
            // No upper bound: the cosine of a parallel pair can round to just above 1.
            var up = Dominant(.94, double.PositiveInfinity);
            var wall = Dominant(0, .34);
            if (up == null || wall == null)
                return Polyhedra();
            var y = up.CrossProduct(wall).Unit;
            var axes = new[] { y.CrossProduct(up).Unit, y, up };
            var rooms = roomFaces.Select(f => SkinRoom.Read(f, axes, indicesByFace)).ToList();
            if (rooms.Any(r => r == null))
                return Polyhedra();

            var expected = new HashSet<(int, int, bool)>();
            for (int k = 0; k < 3; k++)
            {
                double fallback = k == 2 ? maxSlabGap : maxWallGap;
                var pairs = new HashSet<(int A, int B)>();
                for (int i = 0; i < rooms.Count; i++)
                for (int j = 0; j < rooms.Count; j++)
                {
                    if (i == j) continue;
                    var left = rooms[i].Sides[k, 1];
                    var right = rooms[j].Sides[k, 0];
                    double gap = right.Offset - left.Offset;
                    double range = M.Max(ranges[left.Source], ranges[right.Source]);
                    double limit = range > 0 ? range : fallback;
                    if (gap >= -Tolerance.Distance && gap <= limit + Tolerance.Distance &&
                        rooms[i].Matches(rooms[j], (k + 1) % 3) && rooms[i].Matches(rooms[j], (k + 2) % 3))
                        pairs.Add((i, j));
                }

                // Never bridge an intervening room. A single long wall can face multiple
                // shorter ones, so solve all connected sides on one common plane.
                var groups = new List<HashSet<SkinSide>>();
                foreach (var pair in pairs)
                {
                    int i = pair.A, j = pair.B;
                    if (pairs.Any(p => p.A == i && pairs.Contains((p.B, j)))) continue;
                    expected.Add((M.Min(i, j), M.Max(i, j), k == 2));
                    var left = rooms[i].Sides[k, 1];
                    var right = rooms[j].Sides[k, 0];
                    double range = M.Max(ranges[left.Source], ranges[right.Source]);
                    double limit = range > 0 ? range : fallback;
                    left.Limit = M.Min(left.Limit, limit);
                    right.Limit = M.Min(right.Limit, limit);
                    var group = new HashSet<SkinSide> { left, right };
                    foreach (var existing in groups.Where(g => g.Overlaps(group)).ToList())
                    {
                        group.UnionWith(existing);
                        groups.Remove(existing);
                    }
                    groups.Add(group);
                }
                foreach (var group in groups)
                {
                    // Equal priority is intentional for unstamped room skins. A stamped
                    // weight enables normal Solve3D priority, including derived peer weights.
                    bool weighted = group.Any(s => origins[s.Source] == ParameterProvenance.Stamped);
                    double top = group.Max(s => weights[s.Source]);
                    var anchors = weighted ? group.Where(s => weights[s.Source] == top).ToList() : group.ToList();
                    double mid = (anchors.Min(s => s.Offset) + anchors.Max(s => s.Offset)) / 2;
                    foreach (var side in group)
                    {
                        double move = side.Points.Max(p => M.Abs(Dot(axes[k], new Vector3D(p)) - mid));
                        double travel = anchors.Count == group.Count ? side.Limit / 2 : side.Limit;
                        if (move > travel + Tolerance.Distance)
                            return Excluded(RefuseRecovery(diagnostics, $"Conflicting targets require a corner movement of {move} m."), up);
                        side.Normal = axes[k];
                        side.Distance = mid;
                        diagnostics.Add(SolverStage.Snap, DiagnosticCode.PanelRecoveryMove, OcctDiagnosticSeverity.Info,
                            $"Panel {input[side.Source].Guid}, axis {k}, range {side.Limit} m, weight {(weighted ? weights[side.Source] : 1)}, offset {side.Offset} to {mid} m, maximum movement {move} m.");
                    }
                }
            }

            var adjusted = new List<Shell>();
            foreach (var room in rooms)
            {
                var shell = room.Build(reaches, out int blocked);
                if (shell == null)
                    return Excluded(RefuseRecovery(diagnostics, $"Panel {input[blocked].Guid} would exceed MaxExtend {reaches[blocked]} m. Review the intended partition or adjust SolverProperties."), up);
                adjusted.Add(shell);
            }
            AdjacencyCluster Finish(List<Shell> built, HashSet<(int, int, bool)> pairs, SolverDiagnostics log) =>
                FinishRooms(built, rooms.Select(r => r.Seed).ToList(), pairs, vertical, n => M.Abs(Dot(n, up)) > .9999, true, options, log, storey?.SmallPieceMovement ?? 0);
            storey?.Apply(adjusted, roomFaces, indicesByFace, expected, vertical, Finish);
            return Excluded(Finish(adjusted, storey?.Shared ?? expected, diagnostics), up);
        }

        /// <summary>
        /// The direction that separates caps from walls: world Z for an upright building, else the normal shared by
        /// most floor panels (roof panels when there are no floors). The declared panel types decide, so the result
        /// follows any tilt below 90 degrees. World Z is kept unless the declared walls are measurably closer to
        /// parallel to the floor normal, so vertical walls over ramped floors or pitched roofs stay upright.
        /// The result points up in world terms.
        /// </summary>
        internal static Vector3D BuildingUp(IEnumerable<(Vector3D Normal, PanelType Type)> panels)
        {
            var input = panels.Select(p => (Normal: p.Normal.Unit, Group: p.Type.PanelGroup())).ToList();
            List<Vector3D> Normals(PanelGroup group) => input.Where(p => p.Group == group).Select(p => p.Normal).ToList();
            var caps = Normals(PanelGroup.Floor);
            if (caps.Count == 0)
                caps = Normals(PanelGroup.Roof);
            var walls = Normals(PanelGroup.Wall);
            var cap = caps.OrderByDescending(n => caps.Count(v => M.Abs(Dot(v, n)) > 1 - 1e-10)).FirstOrDefault();
            // Mean |cosine| between the walls and the axis. Zero when every wall is parallel to the axis.
            double Lean(Vector3D axis) => walls.Average(n => M.Abs(Dot(n, axis)));
            if (cap == null || walls.Count == 0 || M.Abs(cap.Z) > 1 - 1e-10 || Lean(cap) > Lean(Vector3D.WorldZ) - Tolerance.MacroDistance)
                return Vector3D.WorldZ;
            return cap.Z < 0 ? cap.GetNegated() : cap;
        }

        /// <summary>
        /// Builds the recovered rooms with every piece of their boundary. The native build can cut a face into a piece
        /// below the default minimum panel area. Dropping it would leave a hole in the room. A piece at least 1 mm wide
        /// is a real step and is kept. A narrower one comes from faces that miss each other: those faces are aligned
        /// instead, and only when the rooms need it.
        /// </summary>
        /// <param name="alignedMovement">Largest corner movement of an alignment already applied to these rooms, in
        /// metres. A level merge or storey alignment repeats it, and it must still be reported.</param>
        private static AdjacencyCluster FinishRooms(List<Shell> adjusted, List<Point3D> seeds,
            HashSet<(int, int, bool)> expected, Vector3D vertical, Func<Vector3D, bool> isCap, bool convex,
            OcctBuildOptions options, SolverDiagnostics diagnostics, double alignedMovement)
        {
            const double limit = Tolerance.MacroDistance;
            AdjacencyCluster Build(List<Shell> rooms, double minArea, out SkinDiagnostics log, out bool pieces) =>
                BuildRooms(rooms, seeds, expected, vertical, isCap, convex, options, minArea, log = new SkinDiagnostics(), out pieces);
            List<Panel> Narrow(AdjacencyCluster c) => c.GetPanels().Where(p => p.GetFace3D().GetArea() < limit &&
                (!TryMeasureWidth(p.GetFace3D(), out double width, out _) || width < limit)).ToList();

            var cluster = Build(adjusted, 0, out var report, out bool small);
            if (small)
            {
                // Rooms that pass without the small pieces need no change, also when a small piece made the first
                // build fail. Without small pieces both builds are the same, so there is nothing more to try.
                var closed = Build(adjusted, limit, out var known, out _);
                if (closed != null)
                {
                    cluster = closed;
                    report = known;
                    small = false;
                }
            }
            if (cluster == null || small && Narrow(cluster).Count > 0)
            {
                var welded = SmallPieceWeld.Weld(adjusted, limit, out double movement);
                SkinDiagnostics log = null;
                var aligned = welded == null ? null : Build(welded, 0, out log, out _);
                if (aligned != null && (cluster == null || Narrow(aligned).Count < Narrow(cluster).Count))
                {
                    cluster = aligned;
                    report = log;
                    alignedMovement = M.Max(alignedMovement, movement);
                }
                // A narrow piece of floor or ceiling is a second level inside one surface.
                if (cluster != null && Narrow(cluster).Any(p => isCap(p.Normal.Unit)))
                    return RefuseRecovery(diagnostics, "Floors or ceilings less than 1 mm apart could not be aligned. Draw them on one level.");
            }
            // A refused build keeps its own reason as the last message.
            if (cluster != null && alignedMovement > 0)
            {
                report.Add(SolverStage.Snap, DiagnosticCode.PanelRecoveryMove, OcctDiagnosticSeverity.Warning,
                    FormattableString.Invariant($"Room faces less than {limit * 1000:0.###} mm apart were aligned to close the rooms. Largest corner movement {alignedMovement * 1000:0.###} mm."));
                if (diagnostics is SkinDiagnostics skin)
                    skin.SmallPiecesAligned = true;
            }
            foreach (var item in report.All)
                diagnostics.Add(item);
            return cluster;
        }

        private static AdjacencyCluster BuildRooms(List<Shell> adjusted, List<Point3D> seeds,
            HashSet<(int, int, bool)> expected, Vector3D vertical, Func<Vector3D, bool> isCap, bool convex,
            OcctBuildOptions options, double minArea, SolverDiagnostics diagnostics, out bool small)
        {
            var cluster = global::SAM.Analytical.OCCT.Create.AdjacencyCluster(adjusted, null, out var rebuilt, options: options, minArea: minArea);
            small = cluster?.GetPanels()?.Any(p => p.GetFace3D().GetArea() < Tolerance.MacroDistance) == true;
            using (rebuilt)
            {
                if (rebuilt?.Success != true || rebuilt.Cells.Count != seeds.Count || cluster?.GetSpaces()?.Count != seeds.Count)
                    return RefuseRecovery(diagnostics, "Rebuilding the partitions changed the room count or failed.");
            }
            var indices = new Dictionary<Guid, int>();
            for (int i = 0; i < seeds.Count; i++)
            {
                var matches = cluster.GetSpaces(seeds[i], false);
                bool found = matches?.Count == 1 && !indices.ContainsKey(matches[0].Guid);
                if (!found || cluster.Shell(matches[0])?.IsClosed(Tolerance.Distance) != true)
                    return RefuseRecovery(diagnostics, FormattableString.Invariant($"Room {i} at ({seeds[i].X:0.00}, {seeds[i].Y:0.00}, {seeds[i].Z:0.00}) m lost its {(found ? "enclosure" : "unique interior point")}."));
                indices.Add(matches[0].Guid, i);
            }
            var missing = new HashSet<PanelType>();
            var actual = new HashSet<(int, int, bool)>();
            foreach (var panel in cluster.GetPanels())
            {
                var owners = cluster.GetSpaces(panel);
                if (owners == null || owners.Count < 1 || owners.Count > 2)
                    return RefuseRecovery(diagnostics, "Ambiguous face ownership.");
                bool shared = owners.Count == 2;
                var n = panel.Normal.Unit;
                bool cap = isCap(n);
                if (shared)
                {
                    int a = indices[owners[0].Guid], b = indices[owners[1].Guid];
                    actual.Add((M.Min(a, b), M.Max(a, b), cap));
                }
                // The room frame decides wall, floor and roof. Ground contact is left to the SAM convention below,
                // so an unshared wall stays the generic Wall that UpdatePanelTypes resolves.
                var outward = new Vector3D(seeds[indices[owners[0].Guid]], panel.GetFace3D().GetCentroid());
                PanelType type;
                if (!cap)
                    type = shared ? PanelType.WallInternal : PanelType.Wall;
                else if (shared)
                    type = PanelType.FloorInternal;
                else
                    type = Dot(outward, n) * Dot(n, vertical) > 0 ? PanelType.Roof : PanelType.FloorExposed;
                var typed = global::SAM.Analytical.Create.Panel(panel, type);
                // The SAM inside test can misread a face of a tilted room, and the ground convention reads an
                // inward roof as a floor. A convex room gives the outward side directly.
                if (convex && !shared && Dot(outward, n) < 0)
                    typed?.FlipNormal(false, false);
                if (typed?.Guid != panel.Guid || !cluster.AddObject(typed))
                    return RefuseRecovery(diagnostics, "Failed to assign recovered panel type.");
            }
            if (!actual.SetEquals(expected))
                return RefuseRecovery(diagnostics, $"Unexpected room adjacency. Expected {expected.Count} pairs, found {actual.Count}.");

            // One ground convention for every recovery path (the outline and declared paths receive the same call
            // from Analytical.OCCT.Create.AdjacencyCluster): SAM UpdatePanelTypes at the z = 0 m datum.
            ApplyGroundConvention(cluster, cluster.GetPanels().Select(p => p.Guid));
            foreach (var panel in cluster.GetPanels())
            {
                var construction = global::SAM.Analytical.Query.DefaultConstruction(panel.PanelType);
                if (construction == null && missing.Add(panel.PanelType))
                    diagnostics.Add(SolverStage.Resolve, DiagnosticCode.PanelRecoveryMove, OcctDiagnosticSeverity.Warning,
                        $"No default construction available for {panel.PanelType}. Assign one before simulation.");
                var typed = global::SAM.Analytical.Create.Panel(panel, construction);
                if (typed?.Guid != panel.Guid || !cluster.AddObject(typed))
                    return RefuseRecovery(diagnostics, "Failed to assign recovered panel construction.");
            }
            return FinishRecovery(cluster, diagnostics);
        }

        private sealed class SkinSide
        {
            internal int Source;
            internal double Limit = double.PositiveInfinity;
            internal List<Point3D> Points;
            internal Vector3D Normal;
            internal double Offset;
            internal double Distance;
        }

        private sealed class SkinRoom
        {
            internal readonly SkinSide[,] Sides = new SkinSide[3, 2];
            internal Point3D Seed;

            internal static SkinRoom Read(List<Face3D> faces, Vector3D[] axes, Dictionary<Face3D, int> indices)
            {
                var room = new SkinRoom();
                if (faces.Count != 6) return null;
                var centres = faces.Select(f => f.GetCentroid()).ToList();
                room.Seed = new Point3D(centres.Average(p => p.X), centres.Average(p => p.Y), centres.Average(p => p.Z));
                foreach (var face in faces)
                {
                    var n = face.GetPlane().Normal.Unit;
                    int k = Array.FindIndex(axes, a => M.Abs(Dot(a, n)) >= .9999);
                    var points = (face.GetExternalEdge3D() as ISegmentable3D)?.GetPoints();
                    if (k < 0 || points?.Count != 4) return null;
                    double offset = points.Average(p => Dot(axes[k], new Vector3D(p)));
                    int side = offset > Dot(axes[k], new Vector3D(room.Seed)) ? 1 : 0;
                    if (room.Sides[k, side] != null) return null;
                    room.Sides[k, side] = new SkinSide
                    {
                        Source = indices[face], Normal = n, Offset = offset, Points = points, Distance = Dot(n, new Vector3D(points[0]))
                    };
                }
                return room;
            }

            internal bool Matches(SkinRoom other, int axis)
            {
                double a = Sides[axis, 0].Offset, b = Sides[axis, 1].Offset;
                double c = other.Sides[axis, 0].Offset, d = other.Sides[axis, 1].Offset;
                return M.Min(b, d) - M.Max(a, c) > .55 * M.Min(b - a, d - c);
            }

            internal Shell Build(List<double> reaches, out int blocked)
            {
                blocked = -1;
                // Three-plane intersection retains the original slopes on unmatched sides.
                var corners = new Point3D[8];
                for (int i = 0; i < 8; i++)
                {
                    var a = Sides[0, i & 1];
                    var b = Sides[1, (i >> 1) & 1];
                    var c = Sides[2, i >> 2];
                    var bc = b.Normal.CrossProduct(c.Normal);
                    corners[i] = (bc * a.Distance + c.Normal.CrossProduct(a.Normal) * b.Distance +
                        a.Normal.CrossProduct(b.Normal) * c.Distance) / Dot(a.Normal, bc);
                }
                // MaxExtend bounds lateral growth across each original edge. Translation
                // normal to a panel and trimming its footprint consume no lateral reach.
                for (int k = 0; k < 3; k++)
                for (int sign = 0; sign < 2; sign++)
                {
                    var side = Sides[k, sign];
                    var pts = side.Points;
                    var normal = new Vector3D(pts[0], pts[1]).CrossProduct(new Vector3D(pts[1], pts[2])).Unit;
                    for (int e = 0; e < 4; e++)
                    {
                        var outward = new Vector3D(pts[e], pts[(e + 1) % 4]).CrossProduct(normal).Unit;
                        for (int i = 0; i < 8; i++)
                        {
                            if (((i >> k) & 1) != sign) continue;
                            if (Dot(outward, new Vector3D(pts[e], corners[i])) > reaches[side.Source] + Tolerance.Distance)
                            {
                                blocked = side.Source;
                                return null;
                            }
                        }
                    }
                }
                var loops = new[] { new[] { 0, 2, 3, 1 }, new[] { 4, 5, 7, 6 }, new[] { 0, 1, 5, 4 },
                    new[] { 1, 3, 7, 5 }, new[] { 3, 2, 6, 7 }, new[] { 2, 0, 4, 6 } };
                return new Shell(loops.Select(loop => new Face3D(new Polygon3D(loop.Select(i => corners[i]).ToList()))).ToList());
            }
        }
    }
}
