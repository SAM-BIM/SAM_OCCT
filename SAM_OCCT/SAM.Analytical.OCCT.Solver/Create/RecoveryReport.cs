// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Planar;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using M = System.Math;

namespace SAM.Analytical.OCCT.Solver
{
    public static partial class Create
    {
        /// <summary>
        /// Ground datum for every recovery path, in metres. It is the datum the ordinary Solve3D and
        /// CreateAdjacencyCluster builds pass to SAM <c>UpdatePanelTypes</c>, so a recovered floor is SlabOnGrade
        /// only within SAM's 1 mm tolerance of z = 0, UndergroundSlab below it and FloorExposed above it.
        /// </summary>
        internal const double RecoveryGroundElevation = 0;

        /// <summary>
        /// Unshared floors this close to the datum, but outside SAM's 1 mm ground tolerance, get a Warning. It is
        /// the residual-noise bound the recovery edge search already uses (30 mm).
        /// </summary>
        internal const double GroundReviewBand = 0.03;

        /// <summary>
        /// A recovered panel narrower than this, in metres, is reported as a sliver. It matches the 20 mm lateral
        /// support tolerance of the recovery edge check and the Solve3D <c>slitMinGap_</c> default, below which a
        /// gap is treated as noise rather than design.
        /// </summary>
        internal const double SliverWidth = 0.02;

        /// <summary>A sliver must also be at least this many times as long as it is wide.</summary>
        internal const double SliverAspect = 10;

        private static readonly HashSet<PanelType> UndergroundTypes = new HashSet<PanelType>
        {
            PanelType.UndergroundSlab, PanelType.UndergroundWall, PanelType.UndergroundCeiling
        };

        /// <summary>Every successful recovery path ends here: interior locations, then the ground and sliver reports.</summary>
        private static AdjacencyCluster FinishRecovery(AdjacencyCluster cluster, SolverDiagnostics diagnostics)
        {
            cluster = EnsureInteriorLocations(cluster, diagnostics);
            if (cluster == null)
                return null;
            ReportGround(cluster, diagnostics);
            ReportSlivers(cluster, diagnostics);
            return cluster;
        }

        /// <summary>
        /// Applies the SAM ground convention to the given panels, as the outline and declared paths receive it from
        /// <c>Analytical.OCCT.Create.AdjacencyCluster</c>. It only changes panel types; constructions follow the
        /// final type afterwards. SAM reads floors and roofs from the world normal, so a pitched roof that a tilted
        /// building turns past vertical would read as a floor. Such a cap is shown to it with its normal reversed and
        /// keeps its own geometry. No cap of an upright building is affected.
        /// </summary>
        private static void ApplyGroundConvention(AdjacencyCluster cluster, Vector3D vertical)
        {
            var panels = cluster.GetPanels();
            var turned = panels.Where(p => p.PanelType.PanelGroup() != PanelGroup.Wall && Dot(p.Normal, vertical) * p.Normal.Z < 0)
                .ToList();
            foreach (var panel in turned)
            {
                var reversed = global::SAM.Analytical.Create.Panel(panel, panel.PanelType);
                reversed.FlipNormal(false, false);
                cluster.AddObject(reversed);
            }
            global::SAM.Analytical.Modify.UpdatePanelTypes(cluster, RecoveryGroundElevation, panels.Select(p => p.Guid).ToList());
            var types = cluster.GetPanels().ToDictionary(p => p.Guid, p => p.PanelType);
            foreach (var panel in turned)
                cluster.AddObject(global::SAM.Analytical.Create.Panel(panel, types[panel.Guid]));
        }

        private static double MaxZ(Face3D face) => ((ISegmentable3D)face.GetExternalEdge3D()).GetPoints().Max(p => p.Z);

        private static string Metres(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        /// <summary>
        /// Reports the ground classification once (Info, Summary) and each unshared floor near the datum but outside
        /// SAM's tolerance (Warning). Reporting only: nothing is reclassified here.
        /// </summary>
        internal static void ReportGround(AdjacencyCluster cluster, SolverDiagnostics diagnostics)
        {
            var panels = cluster?.GetPanels() ?? new List<Panel>();
            int slab = panels.Count(p => p.PanelType == PanelType.SlabOnGrade);
            int underground = panels.Count(p => UndergroundTypes.Contains(p.PanelType));
            var exposed = panels.Where(p => p.PanelType == PanelType.FloorExposed).Select(p => MaxZ(p.GetFace3D())).ToList();
            string text = $"Ground uses the SAM datum z = {Metres(RecoveryGroundElevation)} m with the 1 mm tolerance of UpdatePanelTypes: " +
                $"{slab} SlabOnGrade and {underground} underground panels.";
            if (exposed.Count > 0)
                text += $" {exposed.Count} unshared floors above the datum stay FloorExposed, from z = {Metres(exposed.Min())} to {Metres(exposed.Max())} m.";
            if (slab + underground == 0)
                text += " No panel lies on or below the datum. If the building stands on ground or on a podium, set the ground downstream " +
                    "with UpdatePanelTypes or SetPanelType, then UpdateConstructionsByPanelType.";
            diagnostics.Add(SolverStage.Resolve, DiagnosticCode.PanelRecoveryGround, OcctDiagnosticSeverity.Info, text);

            foreach (var panel in panels.Where(p => p.PanelType.PanelGroup() == PanelGroup.Floor && cluster.GetSpaces(p)?.Count == 1).OrderBy(p => p.Guid))
            {
                double offset = MaxZ(panel.GetFace3D()) - RecoveryGroundElevation;
                if (M.Abs(offset) < Tolerance.MacroDistance || M.Abs(offset) > GroundReviewBand)
                    continue;
                diagnostics.Add(SolverStage.Resolve, DiagnosticCode.PanelRecoveryGround, OcctDiagnosticSeverity.Warning,
                    $"Floor {panel.Guid} lies {(offset * 1000).ToString("+0.#;-0.#", CultureInfo.InvariantCulture)} mm from the ground datum, outside the 1 mm tolerance, " +
                    $"and is {panel.PanelType}. Confirm whether it is in ground contact.", face3D: panel.GetFace3D());
            }
        }

        /// <summary>
        /// Minimum width and length of a planar polygon, in metres, from SAM's minimum-area rectangle of its convex
        /// hull (<c>Geometry.Planar.Create.Rectangle2D</c>). A non-convex outline also uses its mean width 2A/P, so a
        /// thin bent strip is not hidden by its hull. Returns false when the face has no valid outline.
        /// </summary>
        internal static bool TryMeasureWidth(Face3D face, out double width, out double length)
        {
            width = length = 0;
            var plane = face?.GetPlane();
            var points = (face?.GetExternalEdge3D() as ISegmentable3D)?.GetPoints();
            if (plane == null || points == null || points.Count < 3)
                return false;
            var flat = points.Select(p => plane.Convert(p)).ToList();
            var rectangle = Geometry.Planar.Create.Rectangle2D(flat);
            if (rectangle == null)
                return false;
            width = M.Min(rectangle.Width, rectangle.Height);
            length = M.Max(rectangle.Width, rectangle.Height);
            double area = face.GetArea();
            double perimeter = points.Select((p, i) => p.Distance(points[(i + 1) % points.Count])).Sum();
            var hull = Geometry.Planar.Query.ConvexHull(flat);
            double hullArea = hull?.Count >= 3 ? new Polygon2D(hull).GetArea() : area;
            if (perimeter > 0 && area < hullArea * (1 - 1e-6))
                width = M.Min(width, 2 * area / perimeter);
            return true;
        }

        /// <summary>A panel narrower than <see cref="SliverWidth"/> and at least <see cref="SliverAspect"/> times as long.</summary>
        internal static bool IsSliver(Face3D face, out double width, out double length) =>
            TryMeasureWidth(face, out width, out length) && width < SliverWidth && length >= SliverAspect * width;

        /// <summary>One Warning per recovered sliver. The panel is kept unchanged.</summary>
        internal static void ReportSlivers(AdjacencyCluster cluster, SolverDiagnostics diagnostics)
        {
            foreach (var panel in (cluster?.GetPanels() ?? new List<Panel>()).OrderBy(p => p.Guid))
            {
                var face = panel.GetFace3D();
                if (!IsSliver(face, out double width, out double length))
                    continue;
                var spaces = cluster.GetSpaces(panel)?.Select(s => $"'{s.Name}'").ToList() ?? new List<string>();
                diagnostics.Add(SolverStage.Resolve, DiagnosticCode.PanelRecoverySliver, OcctDiagnosticSeverity.Warning,
                    $"Panel {panel.Guid} ({panel.PanelType}, space {string.Join(" and ", spaces)}) is a sliver " +
                    $"{(width * 1000).ToString("0.##", CultureInfo.InvariantCulture)} mm wide and {Metres(length)} m long " +
                    $"({face.GetArea().ToString("0.####", CultureInfo.InvariantCulture)} m2). It is kept unchanged. " +
                    "Review it before simulation, because downstream tools may drop or reject it.", face3D: face);
            }
        }

        /// <summary>
        /// One Warning per excluded input panel, naming the recovered rooms directly above it. "Above" follows the
        /// building up axis the recovery inferred (world Z when it inferred none), so a rigidly tilted building gives
        /// the same associations as the upright one. Plan overlap is measured on the plane normal to that axis against
        /// each room's floor faces, nearest first, so a room is not credited with plan area already under a lower
        /// room. Overlaps below 1 % of the panel's plan area are ignored as edge contacts. The association is
        /// ambiguous when rooms cover less than 95 % of the panel's plan area. Exclusions are never reversed here.
        /// </summary>
        internal static void ReportExcluded(AdjacencyCluster cluster, IEnumerable<Panel> excluded, SolverDiagnostics diagnostics, Vector3D up = null)
        {
            var axis = up?.Unit ?? Vector3D.WorldZ;
            if (axis.Z < 0)
                axis = new Vector3D(-axis.X, -axis.Y, -axis.Z);
            bool world = axis.Z > 1 - Tolerance.Distance;
            var plan = world ? Plane.WorldXY : new Plane(new Point3D(0, 0, 0), axis);
            Face2D Plan(Face3D face) => plan.Convert(plan.Project(face));
            double Height(Point3D p) => axis.X * p.X + axis.Y * p.Y + axis.Z * p.Z;
            List<Point3D> Points(Face3D face) => ((ISegmentable3D)face.GetExternalEdge3D()).GetPoints();

            var floors = new List<(Space Space, Face2D Region, double Bottom)>();
            foreach (var space in cluster?.GetSpaces() ?? new List<Space>())
                foreach (var panel in cluster.GetPanels(space) ?? new List<Panel>())
                {
                    var face = panel.GetFace3D();
                    if (M.Abs(Dot(face.GetPlane().Normal.Unit, axis)) < .5 ||
                        (space.Location != null && Height(face.GetCentroid()) > Height(space.Location)))
                        continue;
                    var region = Plan(face);
                    if (region != null && region.GetArea() > Tolerance.MacroDistance)
                        floors.Add((space, region, Points(face).Min(Height)));
                }

            foreach (var panel in (excluded ?? Enumerable.Empty<Panel>()).Where(p => p != null).OrderBy(p => p.Guid))
            {
                var face = panel.GetFace3D();
                // The stored winding of an excluded panel is not checked by any room, so report inclination, not facing.
                double tilt = M.Acos(M.Min(1, M.Abs(Dot(face.GetPlane().Normal.Unit, axis)))) * 180 / M.PI;
                string facing = tilt < 2 ? "horizontal" : tilt > 88 ? "vertical" : $"inclined {tilt.ToString("0", CultureInfo.InvariantCulture)} degrees";
                double top = Points(face).Max(Height);
                string text = $"Excluded panel {panel.Guid} ({panel.PanelType}, {face.GetArea().ToString("0.###", CultureInfo.InvariantCulture)} m2, " +
                    $"{facing}, top {(world ? "z" : "height along the building up axis")} = {Metres(top)} m) bounds no closed room and was not used.";
                var region = Plan(face);
                double planArea = region?.GetArea() ?? 0;
                double minimumArea = M.Max(Tolerance.MacroDistance, .01 * planArea); // m2; ignores edge and corner contacts
                if (cluster == null)
                    text += " Rooms above: not assessed, because recovery did not complete.";
                else if (planArea <= Tolerance.MacroDistance)
                    text += " Rooms above: ambiguous, because the panel has no plan area.";
                else
                {
                    var claimed = new List<Face2D>();
                    var rooms = new Dictionary<Guid, (Space Space, double Area, double Gap)>();
                    foreach (var floor in floors.Select(f => (f.Space, f.Region, Gap: f.Bottom - top))
                        .Where(f => f.Gap >= -Tolerance.MacroDistance).OrderBy(f => f.Gap).ThenBy(f => f.Space.Guid))
                    {
                        var overlap = Geometry.Planar.Query.Intersection(region, floor.Region, Tolerance.Distance) ?? new List<Face2D>();
                        var visible = claimed.Count == 0 ? overlap
                            : overlap.SelectMany(o => Geometry.Planar.Query.Difference(o, claimed, Tolerance.Distance) ?? new List<Face2D>()).ToList();
                        double area = visible.Sum(v => v.GetArea());
                        if (area <= minimumArea)
                            continue;
                        claimed.AddRange(visible);
                        rooms[floor.Space.Guid] = rooms.TryGetValue(floor.Space.Guid, out var room)
                            ? (room.Space, room.Area + area, M.Min(room.Gap, floor.Gap))
                            : (floor.Space, area, floor.Gap);
                    }
                    double coverage = rooms.Values.Sum(r => r.Area) / planArea;
                    if (rooms.Count == 0)
                        text += " Rooms above: none.";
                    else
                    {
                        text += " Rooms above: " + string.Join(", ", rooms.Values.OrderByDescending(r => r.Area).ThenBy(r => r.Space.Guid).Select(r =>
                            $"'{r.Space.Name}' {r.Space.Guid} ({r.Area.ToString("0.###", CultureInfo.InvariantCulture)} m2, {Metres(r.Gap)} m above)")) +
                            $", covering {(M.Min(coverage, 1) * 100).ToString("0", CultureInfo.InvariantCulture)} % of its plan area.";
                        if (coverage < .95)
                            text += " The association is ambiguous: part of the panel lies under no recovered room.";
                    }
                }
                diagnostics.Add(SolverStage.Snap, DiagnosticCode.PanelRecoveryExcluded, OcctDiagnosticSeverity.Warning,
                    text + " Review it; recovery does not add it back.", face3D: face);
            }
        }
    }
}
