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
        // Open exports can already have analytical outlines on the adjacent panels.
        // Match opposing full polygons in projection. Their common plane must also
        // close the original edge network without stretching any of the outlines.
        private static AdjacencyCluster RecoverSupportedOutlines(List<Panel> input, Dictionary<Guid, Face3D> source,
            List<double> ranges, List<double> weights, List<ParameterProvenance> origins,
            double wallGap, double slabGap, OcctBuildOptions options, SolverDiagnostics diagnostics, StoreyAlignment storey, Vector3D vertical)
        {
            var faces = input.Select(p => source[p.Guid]).ToList();
            var planes = faces.Select(f => f.GetPlane()).ToList();
            var candidates = new List<(int A, int B, double Gap)>();
            for (int i = 0; i < faces.Count; i++)
            for (int j = i + 1; j < faces.Count; j++)
            {
                var n = planes[i].Normal.Unit;
                if (Dot(n, planes[j].Normal.Unit) > -1 + Tolerance.Angle)
                    continue;
                double gap = Dot(n, new Vector3D(planes[i].Origin, planes[j].Origin));
                double range = M.Max(ranges[i], ranges[j]);
                if (range == 0)
                    range = M.Abs(Dot(n, vertical)) < .5 ? wallGap : slabGap;
                if (gap < -Tolerance.Distance || gap > range + Tolerance.Distance)
                    continue;
                if (SameBoundary((Face3D)faces[i].GetMoved(n * gap), faces[j]))
                    candidates.Add((i, j, gap));
            }

            var used = new HashSet<int>();
            var physical = new List<Boundary>();
            foreach (var pair in candidates.OrderBy(p => p.Gap))
            {
                int i = pair.A, j = pair.B;
                if (used.Contains(i) || used.Contains(j)) continue;
                if (candidates.Any(p => (p.A != i || p.B != j) && !used.Contains(p.A) && !used.Contains(p.B) &&
                    (p.A == i || p.A == j || p.B == i || p.B == j) && M.Abs(p.Gap - pair.Gap) <= Tolerance.Distance))
                    return RefuseRecovery(diagnostics, $"Ambiguous opposing skins at {input[i].Guid}.");

                bool weighted = origins[i] == ParameterProvenance.Stamped || origins[j] == ParameterProvenance.Stamped;
                double offset = !weighted || weights[i] == weights[j] ? pair.Gap / 2 : weights[i] > weights[j] ? 0 : pair.Gap;
                physical.Add(new Boundary
                {
                    Source = input[i], Opposite = input[j].Guid, Owners = 2, Offset = offset,
                    Face = (Face3D)faces[i].GetMoved(planes[i].Normal.Unit * offset)
                });
                used.Add(i);
                used.Add(j);
            }
            for (int i = 0; i < input.Count; i++)
            {
                if (used.Contains(i)) continue;
                var panel = input[i];
                if (panel.PanelType == PanelType.WallInternal || panel.PanelType == PanelType.FloorInternal)
                    return RefuseRecovery(diagnostics, $"Internal panel {panel.Guid} has no compatible opposite skin within its bucket.");
                physical.Add(new Boundary { Source = panel, Face = faces[i], Owners = 1 });
            }

            var corrected = CorrectBoundaries(physical, diagnostics);
            if (corrected == null) return null;
            for (int i = 0; i < physical.Count; i++)
                if (physical[i].Opposite.HasValue && !SameBoundary(physical[i].Face, corrected[i].Face))
                    return RefuseRecovery(diagnostics, $"Panel {physical[i].Source.Guid} conflicts with the adjoining outlines.");
            // The rooms are closed only after this build, so levels are merged on the result and the rooms are built again.
            bool merge = storey?.MergesLevels == true;
            var first = merge ? new SolverDiagnostics() : diagnostics;
            var cluster = BuildBoundaries(corrected, first);
            if (merge && cluster == null)
                return RefuseRecovery(diagnostics, first.All.LastOrDefault()?.Message);
            if (merge)
                cluster = MergeOutlines(cluster, physical, corrected, input, options, diagnostics, storey, vertical);
            if (cluster != null)
                diagnostics.Add(SolverStage.Resolve, DiagnosticCode.PanelRecoveryMove, OcctDiagnosticSeverity.Warning,
                    $"Recovered {used.Count / 2} shared polygons from facing skins and adjacent edges. " +
                    "No lateral extension. Verify exposure, ground and construction assignments.");
            return cluster;
        }

        // Same input for the level rules as the closed routes: one shell per room, its own source panels and the shared pairs.
        // BuildBoundaries has already matched every panel of the cluster to one boundary.
        private static AdjacencyCluster MergeOutlines(AdjacencyCluster cluster, List<Boundary> physical, List<Boundary> corrected,
            List<Panel> input, OcctBuildOptions options, SolverDiagnostics diagnostics, StoreyAlignment storey, Vector3D vertical)
        {
            bool IsCap(Vector3D n) => M.Abs(Dot(n, vertical)) >= .5;
            var byId = input.Select((panel, i) => (panel.Guid, i)).ToDictionary(x => x.Guid, x => x.i);
            var spaces = cluster.GetSpaces();
            var ids = spaces.Select((s, i) => (s.Guid, i)).ToDictionary(x => x.Guid, x => x.i);
            var expected = new HashSet<(int, int, bool)>();
            foreach (var panel in cluster.GetPanels())
            {
                var owners = cluster.GetSpaces(panel).Select(s => ids[s.Guid]).OrderBy(i => i).ToList();
                if (owners.Count == 2) expected.Add((owners[0], owners[1], IsCap(panel.Normal.Unit)));
            }
            var shells = spaces.Select(s => cluster.Shell(s)).ToList();
            var seeds = new List<Point3D>();
            var faces = new List<List<Face3D>>();
            var indices = new Dictionary<Face3D, int>();
            foreach (var shell in shells)
            {
                var seed = shell.InternalPoint3D();
                if (seed == null)
                    return RefuseRecovery(diagnostics, "A room has no reliable interior point.");
                seeds.Add(seed);
                var own = new List<Face3D>();
                for (int j = 0; j < shell.Face3Ds.Count; j++)
                {
                    int k = corrected.FindIndex(b => SameBoundary(b.Face, shell[j]));
                    var outward = shell.Normal(j, true);
                    if (k < 0 || outward == null)
                        return RefuseRecovery(diagnostics, "A room face lost its source panel.");
                    // Facing skins point away from their own rooms, so the outward side tells which of the two belongs here.
                    var opposite = physical[k].Opposite;
                    var source = opposite.HasValue && Dot(outward, physical[k].Face.GetPlane().Normal) < 0 ? opposite.Value : physical[k].Source.Guid;
                    var face = shell[j];
                    own.Add(face);
                    indices.Add(face, byId[source]);
                }
                faces.Add(own);
            }
            AdjacencyCluster Finish(List<Shell> built, HashSet<(int, int, bool)> pairs, SolverDiagnostics log) =>
                FinishRooms(built, seeds, pairs, vertical, IsCap, false, options, log, storey?.SmallPieceMovement ?? 0);
            storey.Apply(shells, faces, indices, expected, vertical, Finish);
            return Finish(shells, storey.Shared, diagnostics);
        }

        private sealed class Facet
        {
            internal Face3D Face;
            internal Vector3D Normal;
            internal List<Point3D> Points;
            internal int Room, Source;
            internal double Shift;
            internal double Limit = double.PositiveInfinity;
        }

        // For closed polyhedra use each face's own normal, without imposing a common
        // frame. Compute the overlap on finite polygons, including concave outlines.
        private static AdjacencyCluster RecoverPolyhedra(List<Shell> shells, List<List<Face3D>> faces,
            Dictionary<Face3D, int> indices, List<Panel> input, List<double> ranges, List<double> reaches,
            List<double> weights, List<ParameterProvenance> origins, double wallGap, double slabGap,
            OcctBuildOptions options, SolverDiagnostics diagnostics, StoreyAlignment storey, Vector3D vertical)
        {
            // Caps lie within 60 degrees of level in the building frame, so a tilt cannot turn a wall into a slab.
            bool IsCap(Vector3D n) => M.Abs(Dot(n, vertical)) >= .5;
            var seeds = new List<Point3D>();
            var facets = new List<Facet>();
            for (int i = 0; i < shells.Count; i++)
            {
                var seed = shells[i].InternalPoint3D();
                if (seed == null)
                    return RefuseRecovery(diagnostics, $"Room {i} has no reliable interior point.");
                seeds.Add(seed);
                for (int j = 0; j < faces[i].Count; j++)
                {
                    var face = faces[i][j];
                    var n = shells[i].Normal(j, true);
                    var pts = (face.GetExternalEdge3D() as ISegmentable3D)?.GetPoints();
                    if (n == null || pts == null || pts.Count < 3)
                        return RefuseRecovery(diagnostics, $"Room {i} has an invalid polygon or outward normal.");
                    facets.Add(new Facet { Face = face, Points = pts, Normal = n.Unit, Room = i, Source = indices[face] });
                }
            }

            var links = new List<(Facet A, Facet B, double Gap, double Limit)>();
            for (int i = 0; i < facets.Count; i++)
            for (int j = i + 1; j < facets.Count; j++)
            {
                var a = facets[i];
                var b = facets[j];
                if (a.Room == b.Room || Dot(a.Normal, b.Normal) > -1 + Tolerance.Angle)
                    continue;
                double gap = Dot(a.Normal, new Vector3D(a.Points[0], b.Points[0]));
                double range = M.Max(ranges[a.Source], ranges[b.Source]);
                if (range == 0) range = IsCap(a.Normal) ? slabGap : wallGap;
                if (gap < -Tolerance.Distance || gap > range + Tolerance.Distance ||
                    b.Points.Any(p => M.Abs(Dot(a.Normal, new Vector3D(b.Points[0], p))) > Tolerance.Distance))
                    continue;

                var plane = a.Face.GetPlane();
                var projected = plane.Project(b.Face);
                if (projected == null) continue;
                var overlap = Geometry.Planar.Query.Intersection(plane.Convert(a.Face), plane.Convert(projected), Tolerance.Distance);
                if (overlap != null && overlap.Sum(f => f.GetArea()) > .55 * M.Min(a.Face.GetArea(), b.Face.GetArea()))
                    links.Add((a, b, gap, range));
            }

            var groups = new List<HashSet<Facet>>();
            var expected = new HashSet<(int, int, bool)>();
            foreach (var link in links)
            {
                var a = link.A;
                var b = link.B;
                // Discard a longer match when a thinner real cell separates the pair.
                if (links.Any(p => p.Gap < link.Gap && (p.A == a || p.B == a) &&
                    links.Any(q => q.Gap < link.Gap && (q.A == b || q.B == b) &&
                        (p.A == a ? p.B : p.A).Room == (q.A == b ? q.B : q.A).Room)))
                    continue;
                expected.Add((a.Room, b.Room, IsCap(a.Normal)));
                a.Limit = M.Min(a.Limit, link.Limit);
                b.Limit = M.Min(b.Limit, link.Limit);
                var group = new HashSet<Facet> { a, b };
                foreach (var old in groups.Where(g => g.Overlaps(group)).ToList())
                {
                    group.UnionWith(old);
                    groups.Remove(old);
                }
                groups.Add(group);
            }
            foreach (var group in groups)
            {
                var axis = group.First().Normal;
                double D(Facet f) => Dot(axis, new Vector3D(f.Points[0]));
                bool weighted = group.Any(f => origins[f.Source] == ParameterProvenance.Stamped);
                double top = group.Max(f => weights[f.Source]);
                var anchors = group.Where(f => !weighted || weights[f.Source] == top).ToList();
                double target = (anchors.Max(D) + anchors.Min(D)) / 2;
                foreach (var f in group)
                {
                    double shift = (target - D(f)) * M.Sign(Dot(axis, f.Normal));
                    if (shift < -Tolerance.Distance || shift > f.Limit + Tolerance.Distance)
                        return RefuseRecovery(diagnostics, $"Conflicting targets for panel {input[f.Source].Guid}.");
                    f.Shift = shift;
                    diagnostics.Add(SolverStage.Snap, DiagnosticCode.PanelRecoveryMove, OcctDiagnosticSeverity.Info,
                        $"Polygon {input[f.Source].Guid}, outward shift {shift:G6} m.");
                }
            }

            var adjusted = new List<Shell>();
            for (int i = 0; i < shells.Count; i++)
            {
                var room = facets.Where(f => f.Room == i).ToList();
                var rebuilt = new List<Face3D>();
                foreach (var f in room)
                {
                    var corners = new List<Point3D>();
                    foreach (var p in f.Points)
                    {
                        var incident = room.Where(g => g.Points.Any(q => q.Distance(p) <= Tolerance.Distance)).ToList();
                        var next = ShiftVertex(p, incident);
                        if (next == null)
                            return RefuseRecovery(diagnostics, $"Incompatible corner at panel {input[f.Source].Guid}.");
                        corners.Add(next);
                    }
                    for (int j = 0; j < corners.Count; j++)
                    {
                        int k = (j + 1) % corners.Count;
                        var edge = new Vector3D(f.Points[j], f.Points[k]).Unit;
                        var across = edge.CrossProduct(f.Normal);
                        if (Dot(edge, new Vector3D(corners[j], corners[k])) <= Tolerance.Distance ||
                            M.Abs(Dot(across, new Vector3D(f.Points[j], corners[j]))) > reaches[f.Source] + Tolerance.Distance ||
                            M.Abs(Dot(across, new Vector3D(f.Points[k], corners[k]))) > reaches[f.Source] + Tolerance.Distance)
                            return RefuseRecovery(diagnostics, $"Panel {input[f.Source].Guid} lost an edge or exceeded MaxExtend.");
                    }
                    var face = new Face3D(new Polygon3D(corners));
                    if (!face.IsValid() || face.GetArea() < f.Face.GetArea() - Tolerance.Distance)
                        return RefuseRecovery(diagnostics, $"Panel {input[f.Source].Guid} lost its original polygon.");
                    rebuilt.Add(face);
                }
                adjusted.Add(new Shell(rebuilt));
            }
            AdjacencyCluster Finish(List<Shell> built, HashSet<(int, int, bool)> pairs, SolverDiagnostics log) =>
                FinishRooms(built, seeds, pairs, vertical, IsCap, false, options, log, storey?.SmallPieceMovement ?? 0);
            storey?.Apply(adjusted, faces, indices, expected, vertical, Finish);
            return Finish(adjusted, storey?.Shared ?? expected, diagnostics);
        }

        private static Point3D ShiftVertex(Point3D point, List<Facet> incident)
        {
            if (incident.All(f => f.Shift == 0)) return point;
            // Solve for displacement relative to the original vertex. A ridge or apex
            // with more than three incident faces must satisfy every plane.
            for (int i = 0; i < incident.Count; i++)
            for (int j = i + 1; j < incident.Count; j++)
            for (int k = j + 1; k < incident.Count; k++)
            {
                var a = incident[i];
                var b = incident[j];
                var c = incident[k];
                var bc = b.Normal.CrossProduct(c.Normal);
                double det = Dot(a.Normal, bc);
                if (M.Abs(det) < Tolerance.Angle) continue;
                var delta = (bc * a.Shift + c.Normal.CrossProduct(a.Normal) * b.Shift +
                    a.Normal.CrossProduct(b.Normal) * c.Shift) / det;
                if (incident.All(f => M.Abs(Dot(delta, f.Normal) - f.Shift) <= Tolerance.Distance))
                    return point.GetMoved(delta) as Point3D;
            }
            return null;
        }
    }
}
