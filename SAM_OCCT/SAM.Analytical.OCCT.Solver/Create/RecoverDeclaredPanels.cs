// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SAM.Analytical.OCCT.Solver
{
    public static partial class Create
    {
        /// <summary>
        /// Opt-in geometry candidate for finite, polygonal panels with declared surface positions.
        /// RoomSideSurface normals must point out of the room into the partition. Opposite skins
        /// must describe the same partition after offset. Returns null on ambiguous or incomplete
        /// recovery. Produces new spaces and default constructions, not a model metadata transfer.
        /// Does not run Solve3D, sew, infer ground position or force connectivity.
        /// </summary>
        public static AdjacencyCluster RecoverDeclaredPanels(IEnumerable<Panel> panels, out SolverDiagnostics diagnostics)
        {
            diagnostics = new SolverDiagnostics();
            List<Boundary> boundaries = PrepareBoundaries(panels, diagnostics);
            if (boundaries == null)
                return null;

            return BuildBoundaries(boundaries, diagnostics);
        }

        private static AdjacencyCluster BuildBoundaries(List<Boundary> boundaries, SolverDiagnostics diagnostics)
        {
            var options = new OcctBuildOptions
            {
                AvoidInternalShapes = false,
                SewBeforeBuild = false,
                FuzzyTolerance = Tolerance.Distance
            };
            var shells = Geometry.OCCT.Create.Shells(boundaries.Select(b => b.Face), out var result, options);
            using (result)
            {
                if (result?.Success != true || shells == null || shells.Count == 0 || shells.Count != result.Cells.Count)
                    return RefuseRecovery(diagnostics, "OCCT could not form closed cells. Check native availability and panel closure.");
            }

            var cluster = global::SAM.Analytical.OCCT.Create.AdjacencyCluster(shells, null, out var rebuilt, options: options);
            using (rebuilt)
            {
                if (rebuilt?.Success != true || rebuilt.Cells.Count != shells.Count || cluster == null)
                    return RefuseRecovery(diagnostics, "The adjacency build failed or changed the number of cells.");
            }

            var spaces = cluster.GetSpaces();
            var output = cluster.GetPanels();
            if (spaces?.Count != shells.Count || output?.Count != boundaries.Count)
                return RefuseRecovery(diagnostics, "Space or panel count differs from the recovered physical boundaries.");

            // Counts alone can hide a lost wall, a duplicate or a spurious room. Require a bijection.
            var remaining = new List<Panel>(output);
            foreach (Boundary boundary in boundaries)
            {
                var matches = remaining.Where(p => SameBoundary(boundary.Face, p.GetFace3D())).ToList();
                if (matches.Count != 1 || cluster.GetSpaces(matches[0])?.Count != boundary.Owners)
                    return RefuseRecovery(diagnostics, $"Panel {boundary.Source.Guid} lost its geometry or expected ownership.");
                remaining.Remove(matches[0]);
            }
            if (spaces.Any(s => cluster.Shell(s)?.IsClosed(Tolerance.Distance) != true))
                return RefuseRecovery(diagnostics, "A reconstructed space is not enclosed.");

            var vertical = BuildingUp(boundaries.Select(b => (b.Face.GetPlane().Normal, b.Source.PanelType)));
            if (vertical != Vector3D.WorldZ && !TypeByBuildingAxis(cluster, vertical))
                return RefuseRecovery(diagnostics, "Failed to assign recovered panel types.");
            return FinishRecovery(cluster, diagnostics);
        }

        /// <summary>
        /// The adjacency build reads wall, floor and roof from the world vertical, with its 5 degree wall limit, so it
        /// turns the walls of a tilted building into floors and roofs. Repeats the same rule about the building's own
        /// vertical, then the same ground convention and default constructions.
        /// </summary>
        private static bool TypeByBuildingAxis(AdjacencyCluster cluster, Vector3D vertical)
        {
            const double wallLimit = 0.0872664626; // cosine, the maxAngle default of Create.AdjacencyCluster
            var grounded = new List<Guid>();
            foreach (var panel in cluster.GetPanels())
            {
                bool shared = cluster.GetSpaces(panel).Count == 2;
                var normal = panel.Normal.Unit; // outward where one room owns the panel
                double rise = Dot(normal, vertical);
                bool wall = System.Math.Abs(rise) <= wallLimit;
                PanelType type = wall ? (shared ? PanelType.WallInternal : PanelType.Wall)
                    : shared ? PanelType.FloorInternal
                    : rise < 0 ? PanelType.FloorExposed : PanelType.Roof;
                var typed = global::SAM.Analytical.Create.Panel(panel, type);
                if (typed?.Guid != panel.Guid || !cluster.AddObject(typed))
                    return false;
                // The ground convention reads the world normal again. Leave out a cap that the tilt has turned past
                // vertical, which it would read as the opposite cap.
                if (wall || rise * normal.Z > 0)
                    grounded.Add(panel.Guid);
            }
            ApplyGroundConvention(cluster, grounded);
            foreach (var panel in cluster.GetPanels())
            {
                var typed = global::SAM.Analytical.Create.Panel(panel, global::SAM.Analytical.Query.DefaultConstruction(panel.PanelType));
                if (typed?.Guid != panel.Guid || !cluster.AddObject(typed))
                    return false;
            }
            return true;
        }

        // A bounding-box centre can sit on the re-entrant edge of a concave room.
        // Preserve the space identity and relations, but never export a boundary seed.
        internal static AdjacencyCluster EnsureInteriorLocations(AdjacencyCluster cluster, SolverDiagnostics diagnostics)
        {
            foreach (var space in cluster.GetSpaces())
            {
                var shell = cluster.Shell(space);
                bool Interior(Point3D p) => p != null && !shell.On(p, Tolerance.Distance) && shell.Inside(p);
                if (Interior(space.Location)) continue;
                var point = shell.InternalPoint3D();
                if (!Interior(point))
                {
                    point = null;
                    foreach (var face in shell.Face3Ds.OrderByDescending(f => f.GetArea()))
                    {
                        var origin = face.InternalPoint3D();
                        if (origin == null) continue;
                        var n = face.GetPlane().Normal.Unit * Tolerance.MacroDistance;
                        var a = origin.GetMoved(n) as Point3D;
                        var b = origin.GetMoved(-n) as Point3D;
                        if (Interior(a)) point = a;
                        else if (Interior(b)) point = b;
                        if (point != null) break;
                    }
                }
                if (point == null || !cluster.AddObject(new Space(space.Guid, space, space.Name, point)))
                    return RefuseRecovery(diagnostics, $"Space {space.Guid} has no reliable interior location.");
                diagnostics.Add(SolverStage.Resolve, DiagnosticCode.PanelRecoveryMove, OcctDiagnosticSeverity.Info,
                    $"Replaced the boundary location of space {space.Guid} with a verified interior point.");
            }
            return cluster;
        }

        private static AdjacencyCluster RefuseRecovery(SolverDiagnostics diagnostics, string message)
        {
            diagnostics.Add(SolverStage.Resolve, DiagnosticCode.PanelRecoveryRefused, OcctDiagnosticSeverity.Error, message);
            return null;
        }

        private sealed class Boundary
        {
            internal Panel Source;
            internal Face3D Face;
            internal double Offset;
            internal int Owners;
            internal Guid? Opposite;
        }

        private static List<Boundary> PrepareBoundaries(IEnumerable<Panel> panels, SolverDiagnostics diagnostics)
        {
            List<Boundary> Fail(string message)
            {
                diagnostics.Add(SolverStage.Snap, DiagnosticCode.PanelRecoveryRefused, OcctDiagnosticSeverity.Error, message);
                return null;
            }

            var inputs = new List<Boundary>();
            var ids = new HashSet<Guid>();
            foreach (Panel panel in panels ?? Enumerable.Empty<Panel>())
            {
                if (panel == null || panel.Guid == Guid.Empty || !ids.Add(panel.Guid))
                    return Fail("Supply distinct, non-null panels.");
                Face3D face = panel.GetFace3D();
                if (face == null || !face.IsValid() || !(face.GetArea() > Tolerance.MacroDistance) ||
                    !(face.GetExternalEdge3D() is Polygon3D) || face.GetInternalEdge3Ds()?.Count > 0 ||
                    panel.Apertures?.Count > 0 || panel.PanelType == PanelType.Air || panel.PanelType == PanelType.Shade ||
                    panel.PanelType == PanelType.Undefined)
                    return Fail($"Panel {panel.Guid} must be a physical polygon without openings.");

                var positions = panel.GetParameterSets()?.Where(s => s != null && s.Contains("SurfacePosition"))
                    .Select(s => s.ToString("SurfacePosition")?.Trim()).Distinct().ToList();
                string position = positions?.Count == 1 ? positions[0] : null;
                double offset = 0;
                if (position == "RoomSideSurface" || position?.StartsWith("RoomSideSurface (", StringComparison.Ordinal) == true)
                {
                    var layers = panel.Construction?.ConstructionLayers;
                    if (layers == null || layers.Count == 0 || layers.Any(l => l == null || !(l.Thickness > 0) || double.IsInfinity(l.Thickness)))
                        return Fail($"Panel {panel.Guid} needs known, positive construction layer thicknesses.");
                    offset = layers.Sum(l => l.Thickness) / 2;
                    if (!(offset > 0) || double.IsInfinity(offset) || panel.PanelType != PanelType.WallInternal)
                        return Fail($"Panel {panel.Guid} needs an internal wall construction of known positive thickness.");
                    face = (Face3D)face.GetMoved(face.GetPlane().Normal.Unit * offset);
                }
                else if (position != "AnalyticalBoundary" && position != "AnalyticalReferencePlane" && position != "AnalyticalPlane+Error")
                    return Fail($"Panel {panel.Guid} has missing, conflicting or unknown SurfacePosition.");

                int owners = panel.PanelType == PanelType.WallInternal || panel.PanelType == PanelType.FloorInternal ? 2 : 1;
                inputs.Add(new Boundary { Source = panel, Face = face, Offset = offset, Owners = owners });
            }
            if (inputs.Count == 0)
                return Fail("Supply panels with declared surface positions.");

            // Collapse only paired, facing skins that agree on a complete analytical wall.
            // Sorting makes the representative stable when source order changes.
            var physical = new List<Boundary>();
            foreach (Boundary item in inputs.OrderBy(b => b.Source.Guid))
            {
                var same = inputs.Where(b => b != item && SameBoundary(item.Face, b.Face)).ToList();
                if (item.Offset > 0)
                {
                    if (same.Count != 1 || same[0].Offset <= 0 || System.Math.Abs(item.Offset - same[0].Offset) > Tolerance.Distance ||
                        Dot(item.Face.GetPlane().Normal.Unit, same[0].Face.GetPlane().Normal.Unit) > -1 + Tolerance.Angle)
                        return Fail($"Panel {item.Source.Guid} needs one matching opposite skin. Check thickness and outward normals.");
                    if (!CompatibleLayers(item.Source, same[0].Source))
                        return Fail($"Panels {item.Source.Guid} and {same[0].Source.Guid} have inconsistent construction layers.");
                    item.Opposite = same[0].Source.Guid;
                    if (physical.Contains(same[0]))
                        continue;
                }
                else if (same.Count != 0)
                    return Fail($"Panel {item.Source.Guid} duplicates an analytical boundary.");
                physical.Add(item);
            }

            return CorrectBoundaries(physical, diagnostics);
        }

        private static List<Boundary> CorrectBoundaries(List<Boundary> physical, SolverDiagnostics diagnostics)
        {
            // Evaluate against one immutable snapshot so earlier moves cannot influence later decisions.
            var corrected = new List<Boundary>();
            foreach (Boundary item in physical)
            {
                if (!TryBoundaryShift(item, physical, out double shift))
                {
                    if (diagnostics is SkinDiagnostics skin) skin.MissingEdgeSupport = true;
                    RefuseRecovery(diagnostics, $"Panel {item.Source.Guid} lacks consistent neighbouring edge support.");
                    return null;
                }
                Face3D face = shift == 0 ? item.Face : (Face3D)item.Face.GetMoved(item.Face.GetPlane().Normal.Unit * shift);
                corrected.Add(new Boundary { Source = item.Source, Face = face, Owners = item.Owners });
                if (shift != 0 || item.Offset != 0)
                {
                    string source = item.Opposite.HasValue ? $"Skins {item.Source.Guid} and {item.Opposite}" : $"Panel {item.Source.Guid}";
                    diagnostics.Add(SolverStage.Snap, DiagnosticCode.PanelRecoveryMove, OcctDiagnosticSeverity.Info,
                        $"{source}: normal offset {item.Offset:G6} m, edge correction {shift:G6} m.", face3D: face);
                }
            }
            return corrected;
        }

        private static bool CompatibleLayers(Panel a, Panel b)
        {
            var first = a.Construction.ConstructionLayers;
            var second = b.Construction.ConstructionLayers;
            bool Same(ConstructionLayer x, ConstructionLayer y) =>
                x.Name == y.Name && System.Math.Abs(x.Thickness - y.Thickness) <= Tolerance.Distance;
            return first.Count == second.Count &&
                (first.Zip(second, Same).All(equal => equal) || first.Zip(second.AsEnumerable().Reverse(), Same).All(equal => equal));
        }

        private static double Dot(Vector3D a, Vector3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        private static bool SameBoundary(Face3D a, Face3D b)
        {
            if (a == null || b == null || b.GetInternalEdge3Ds()?.Count > 0 ||
                System.Math.Abs(a.GetArea() - b.GetArea()) > Tolerance.Distance * System.Math.Max(1, a.GetArea()))
                return false;
            return OnBoundary(a, b) && OnBoundary(b, a);
        }

        private static bool OnBoundary(Face3D a, Face3D b)
        {
            var plane = b.GetPlane();
            var points = ((ISegmentable3D)a.GetExternalEdge3D()).GetPoints();
            var other = ((ISegmentable3D)b.GetExternalEdge3D()).GetPoints();
            for (int i = 0; i < points.Count; ++i)
            {
                var start = points[i];
                var edge = new Vector3D(start, points[(i + 1) % points.Count]);
                if (plane.Distance(start) > Tolerance.Distance || edge.Length <= Tolerance.Distance ||
                    SupportedLength(start, edge.Unit, edge.Length, other, plane.Normal.Unit, Tolerance.Distance) < edge.Length - Tolerance.Distance)
                    return false;
            }
            return true;
        }

        // Only the overlapping part of a parallel perimeter segment contributes. An edge that
        // merely crosses a face or continues far outside it cannot vote with its whole length.
        private static double SupportedLength(Point3D start, Vector3D axis, double length,
            List<Point3D> perimeter, Vector3D normal, double lateralTolerance)
        {
            var lateral = normal.CrossProduct(axis);
            double supported = 0;
            for (int i = 0; i < perimeter.Count; i++)
            {
                var a = new Vector3D(start, perimeter[i]);
                var b = new Vector3D(start, perimeter[(i + 1) % perimeter.Count]);
                if (System.Math.Abs(Dot(lateral, a)) > lateralTolerance ||
                    System.Math.Abs(Dot(lateral, b)) > lateralTolerance)
                    continue;
                double u = Dot(axis, a);
                double v = Dot(axis, b);
                double overlap = System.Math.Min(length, System.Math.Max(u, v)) - System.Math.Max(0, System.Math.Min(u, v));
                supported += System.Math.Max(0, overlap);
            }
            return System.Math.Min(supported, length);
        }

        private static bool TryBoundaryShift(Boundary target, List<Boundary> faces, out double shift)
        {
            const double search = 0.03; // metres; only for residual edge noise, never for inferring a partition
            shift = 0;
            var plane = target.Face.GetPlane();
            var normal = plane.Normal.Unit;
            var perimeter = ((ISegmentable3D)target.Face.GetExternalEdge3D()).GetPoints();
            var support = new List<(double Offset, double Length, Vector3D Direction)>();
            foreach (var other in faces)
            {
                if (other == target || System.Math.Abs(Dot(normal, other.Face.GetPlane().Normal.Unit)) >= 1 - Tolerance.Angle)
                    continue;
                var points = ((ISegmentable3D)other.Face.GetExternalEdge3D()).GetPoints();
                for (int i = 0; i < points.Count; ++i)
                {
                    var start = points[i];
                    var end = points[(i + 1) % points.Count];
                    var edge = new Vector3D(start, end);
                    double distance = Dot(normal, new Vector3D(plane.Origin, start));
                    if (edge.Length <= Tolerance.Distance || System.Math.Abs(distance) > search ||
                        System.Math.Abs(Dot(normal, edge)) > Tolerance.Distance)
                        continue;
                    double length = SupportedLength(start, edge.Unit, edge.Length, perimeter, normal, 0.02);
                    if (length > Tolerance.Distance)
                        support.Add((System.Math.Round(distance, 6), length, edge.Unit));
                }
            }

            if (support.Count == 0)
                return false;
            // Exact edge evidence protects close but separate buildings. Otherwise require
            // both a strict length majority and support in two independent directions.
            if (support.Any(s => s.Offset == 0))
                return true;

            var best = support.GroupBy(s => s.Offset).OrderByDescending(g => g.Sum(s => s.Length)).First();
            if (best.Sum(s => s.Length) <= support.Sum(s => s.Length) / 2 + Tolerance.Distance ||
                !best.Any(s => best.Any(t => System.Math.Abs(Dot(s.Direction, t.Direction)) < 1 - Tolerance.Angle)))
                return false;
            shift = best.Key;
            return true;
        }
    }
}
