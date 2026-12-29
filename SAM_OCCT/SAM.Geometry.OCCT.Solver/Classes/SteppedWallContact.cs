// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using NetTopologySuite.Geometries;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SAM.Geometry.OCCT.Solver
{
    /// <summary>
    /// Restores the drawn contact of the low stretches of a stepped wall. Clean3D joins walls of different height into one wall
    /// whose top (or base) has steps. The extend to caps reads one height for the whole wall, its extreme; when that already
    /// meets the cap, the wall is left, and a stretch behind the step stays short of the floor or ceiling it was drawn against.
    /// The rooms on both sides are then open.
    /// <para>Each such stretch is taken to that cap plus the overshoot, and only there: a source wall of this wall must end on
    /// the stretch, on a source of that cap, in the drawing (<see cref="ResidualContactLineage.ContactSources"/>). A stretch
    /// drawn short of the cap, a door notch or a set-back is never extended. Without the drawn sources nothing changes.</para>
    /// <para>Where a crossing wall at the end of the contact was moved along the wall by Clean3D, the contact ends where that wall
    /// stands now. Distance alone proves nothing: a gap in the drawing stays open, however narrow.</para>
    /// </summary>
    internal static class SteppedWallContact
    {
        /// <summary>The <see cref="ExtendRecord.TargetKind"/> of a stretch extended here.</summary>
        internal const string TargetKind = "cap-source-contact";

        /// <summary>The largest distance (m) between a drawn wall edge and a drawn cap that still counts as contact.</summary>
        internal const double ContactTolerance = 0.01;

        private static readonly GeometryFactory factory = new GeometryFactory();

        /// <summary>A part [From, To] of a stretch and the elevation of the cap surface it was drawn against.</summary>
        private struct Column
        {
            internal double From, To, Z;
            internal int Cap;

            /// <summary>False when the edge already meets the cap: the part is taken, but not moved.</summary>
            internal bool Short;
        }

        internal static void Apply(List<SnappedPanel> panels, ResidualContactLineage lineage, double verticalAngleTolerance, double overshoot, double tolerance, List<ExtendRecord> records)
        {
            if (panels == null || lineage == null)
            {
                return;
            }

            List<int> caps = Enumerable.Range(0, panels.Count).Where(i => IsLevel(panels[i]?.Face3D, lineage.AngleTolerance)).ToList();
            for (int w = 0; w < panels.Count; w++)
            {
                if (panels[w]?.Face3D == null || !panels[w].IsVertical(verticalAngleTolerance))
                {
                    continue;
                }

                foreach (bool up in new[] { true, false })
                {
                    Extend(panels, w, caps, lineage, up, overshoot, tolerance, records);
                }
            }
        }

        private static void Extend(List<SnappedPanel> panels, int w, List<int> caps, ResidualContactLineage lineage, bool up, double overshoot, double tolerance, List<ExtendRecord> records)
        {
            SnappedPanel wall = panels[w];
            Vector3D normal = wall.Plane.Normal.Unit;
            Vector3D u = new Vector3D(-normal.Y, normal.X, 0).Unit;
            Vector3D rise = normal.CrossProduct(u);
            rise = new Vector3D(rise.X / rise.Z, rise.Y / rise.Z, 1); // in the wall's plane, one metre up

            List<Point3D> ring = SnappedPanel.BoundaryPoints(wall.Face3D);
            if (ring == null || ring.Count <= 4)
            {
                return; // no step
            }

            double extreme = up ? ring.Max(x => x.Z) : ring.Min(x => x.Z);
            List<int> low = LevelEdges(ring, u, up, tolerance).FindAll(i => (up ? extreme - ring[i].Z : ring[i].Z - extreme) > tolerance);
            if (low.Count == 0)
            {
                return;
            }

            Dictionary<int, List<Column>> columns = low.ToDictionary(i => i, i => Columns(panels, w, caps, lineage, up, ring[i], ring[(i + 1) % ring.Count], u, overshoot, tolerance));

            // The added strips together must leave a simple outline. If they do not, each edge is tried by itself, in order along the wall.
            List<int> edges = low.FindAll(x => columns[x].Count != 0).OrderBy(i => Along(Lerp(ring[i], ring[(i + 1) % ring.Count], 0.5), u)).ThenBy(i => ring[i].Z).ToList();
            if (edges.Count == 0)
            {
                return;
            }

            List<int> taken = edges;
            List<Point3D> Outline(List<int> indices, out double area, out List<(Point3D From, Point3D To, Column Column)> strips) =>
                Distinct(SnappedPanel.WithoutSpikes(Distinct(Raised(ring, columns, indices, u, rise, up, overshoot, out area, out strips), tolerance), tolerance), tolerance);
            bool IsSimple(List<int> indices) => wall.WithOutline(Outline(indices, out double area, out _), area, tolerance) != null;

            if (!IsSimple(edges))
            {
                taken = new List<int>();
                foreach (int i in edges)
                {
                    if (IsSimple(taken.Append(i).ToList()))
                    {
                        taken.Add(i);
                        continue;
                    }

                    Point3D at = Lerp(ring[i], ring[(i + 1) % ring.Count], 0.5);
                    lineage.Messages.Add(string.Format(CultureInfo.InvariantCulture,
                        "A stretch of a stepped wall (source {0}) at ({1:0.00}, {2:0.00}, {3:0.00}) m was drawn against z={4:0.###} but is left short of it: extended, the outline of the wall would cross itself.",
                        First(wall), at.X, at.Y, at.Z, columns[i][0].Z));
                }
            }

            if (taken.Count != 0 && wall.ReplaceOutline(Outline(taken, out double added, out List<(Point3D From, Point3D To, Column Column)> takenStrips), added, tolerance))
            {
                records?.AddRange(takenStrips.Select(x => Record(panels, w, x.From, x.To, x.Column, rise, up, overshoot)));
            }
        }

        /// <summary>The outline with the columns of the given edges added, and the area they add.</summary>
        private static List<Point3D> Raised(List<Point3D> ring, Dictionary<int, List<Column>> columns, List<int> indices, Vector3D u, Vector3D rise, bool up, double overshoot, out double area, out List<(Point3D, Point3D, Column)> strips)
        {
            List<Point3D> result = new List<Point3D>();
            strips = new List<(Point3D, Point3D, Column)>();
            area = 0;
            for (int i = 0; i < ring.Count; i++)
            {
                Point3D a = ring[i], b = ring[(i + 1) % ring.Count];
                result.Add(a);
                if (!indices.Contains(i))
                {
                    continue;
                }

                double ua = Along(a, u), ub = Along(b, u);
                foreach (Column column in ua < ub ? columns[i] : Enumerable.Reverse(columns[i]))
                {
                    double target = up ? column.Z + overshoot : column.Z - overshoot;
                    Point3D from = Lerp(a, b, ((ua < ub ? column.From : column.To) - ua) / (ub - ua));
                    Point3D to = Lerp(a, b, ((ua < ub ? column.To : column.From) - ua) / (ub - ua));
                    result.AddRange(new[] { from, Raise(from, rise, target), Raise(to, rise, target), to });
                    area += (column.To - column.From) * System.Math.Abs(target - 0.5 * (from.Z + to.Z)) * rise.Length;
                    strips.Add((from, to, column));
                }
            }

            return result;
        }

        private static ExtendRecord Record(List<SnappedPanel> panels, int w, Point3D from, Point3D to, Column column, Vector3D rise, bool up, double overshoot)
        {
            double target = up ? column.Z + overshoot : column.Z - overshoot;
            Point3D middle = Lerp(from, to, 0.5);
            return new ExtendRecord(w, First(panels[w]), up ? ExtendOperationKind.Top : ExtendOperationKind.Bottom, middle.Z, target, "elevation",
                middle, Raise(middle, rise, target), column.Cap, First(panels[column.Cap]), TargetKind,
                string.Format(CultureInfo.InvariantCulture, "stretch {0:0.###} m wide drawn against cap z={1:0.###}", column.To - column.From, column.Z), overshoot, false);
        }

        /// <summary>The parts of the level edge <paramref name="a"/>-<paramref name="b"/> of wall <paramref name="w"/> drawn against a cap
        /// that now lies beyond the edge, in order along the wall. The cap may be no farther than a level moves
        /// (<see cref="ResidualContactLineage.LevelReach"/>) from the edge and from the drawn height; the extend may already have moved the
        /// edge part of the way, to another level. A contact ends where the wall crossing it there stands now (<see cref="Moves"/>).</summary>
        private static List<Column> Columns(List<SnappedPanel> panels, int w, List<int> caps, ResidualContactLineage lineage, bool up, Point3D a, Point3D b, Vector3D u, double overshoot, double tolerance)
        {
            double from = System.Math.Min(Along(a, u), Along(b, u)), to = System.Math.Max(Along(a, u), Along(b, u)), z = 0.5 * (a.Z + b.Z);
            Point3D middle = Lerp(a, b, 0.5);

            List<(Point3D A, Point3D B)> drawnEdges = new List<(Point3D, Point3D)>();
            foreach (Face3D source in lineage.ContactSources(panels[w]))
            {
                List<Point3D> points = SnappedPanel.BoundaryPoints(source);
                if (points != null && source.GetPlane()?.Normal is Vector3D n && System.Math.Abs(n.Unit.Z) < 0.5)
                {
                    drawnEdges.AddRange(LevelEdges(points, u, up, ContactTolerance).Select(i => (points[i], points[(i + 1) % points.Count])));
                }
            }

            List<Column> contacts = new List<Column>();
            foreach (int c in drawnEdges.Count == 0 ? new List<int>() : caps)
            {
                double capZ = ElevationAt(panels[c].Plane, middle);
                double gap = up ? capZ - z : z - capZ;
                if (gap > lineage.LevelReach + tolerance || gap < -overshoot - tolerance)
                {
                    continue; // farther than a level moves, or passed by more than the overshoot: a floor across the wall
                }

                foreach (Face3D source in lineage.ContactSources(panels[c]).Where(x => IsLevel(x, lineage.AngleTolerance)))
                {
                    NetTopologySuite.Geometries.Geometry plan = null;
                    foreach ((Point3D p, Point3D q) in drawnEdges)
                    {
                        if (System.Math.Abs(capZ - p.Z) > lineage.LevelReach + tolerance || System.Math.Abs(ElevationAt(source.GetPlane(), p) - p.Z) > ContactTolerance + tolerance || System.Math.Abs(ElevationAt(source.GetPlane(), q) - q.Z) > ContactTolerance + tolerance)
                        {
                            continue;
                        }

                        plan = plan ?? ResidualContactClosure.PlanPolygon(source).Buffer(ContactTolerance + tolerance);
                        foreach (LineString line in Lines(plan.Intersection(factory.CreateLineString(new[] { new Coordinate(p.X, p.Y), new Coordinate(q.X, q.Y) }))))
                        {
                            List<double> us = line.Coordinates.Select(x => x.X * u.X + x.Y * u.Y).ToList();
                            Column contact = new Column { From = us.Min(), To = us.Max(), Z = capZ, Cap = c, Short = gap > tolerance };
                            if (contact.To - contact.From <= 2 * ContactTolerance)
                            {
                                continue; // no more than the tolerance on either side: the wall passes the cap
                            }

                            foreach ((double drawn, double now) in Moves(panels, w, lineage, p, q, middle, u, tolerance))
                            {
                                // The crossing wall ends the contact on this side: its room, and the cap, reach to where it stands now,
                                // and a wall that ends there passes it by the overshoot.
                                double end = System.Math.Abs(drawn - contact.From) <= System.Math.Abs(drawn - contact.To) ? contact.From : contact.To;
                                if (System.Math.Abs(drawn - end) > 2 * ContactTolerance)
                                {
                                    continue;
                                }

                                if (end == contact.From)
                                {
                                    double reach = now - from <= overshoot + 2 * ContactTolerance ? System.Math.Min(now, from) : now;
                                    contact.From = System.Math.Min(contact.From, reach);
                                }
                                else
                                {
                                    double reach = to - now <= overshoot + 2 * ContactTolerance ? System.Math.Max(now, to) : now;
                                    contact.To = System.Math.Max(contact.To, reach);
                                }
                            }

                            contact.From = System.Math.Max(from, contact.From);
                            contact.To = System.Math.Min(to, contact.To);
                            if (contact.To - contact.From > tolerance)
                            {
                                contacts.Add(contact);
                            }
                        }
                    }
                }
            }

            // Where the stretch was drawn against several caps (a floor and a ceiling, on either side), it reaches the farthest.
            List<Column> result = new List<Column>();
            List<double> breaks = contacts.SelectMany(x => new[] { x.From, x.To }).OrderBy(x => x).ToList();
            for (int i = 0; i + 1 < breaks.Count; i++)
            {
                double middleU = 0.5 * (breaks[i] + breaks[i + 1]);
                List<Column> here = contacts.FindAll(x => x.From < middleU && x.To > middleU);
                if (breaks[i + 1] - breaks[i] <= tolerance || here.Count == 0)
                {
                    continue;
                }

                Column column = (up ? here.OrderByDescending(x => x.Z) : here.OrderBy(x => x.Z)).ThenBy(x => x.Cap).First();
                column.From = breaks[i];
                column.To = breaks[i + 1];
                Column last = result.LastOrDefault();
                if (result.Count != 0 && column.From - last.To <= 2 * ContactTolerance)
                {
                    column.From = last.To;
                    if (System.Math.Abs(last.Z - column.Z) <= tolerance)
                    {
                        column = new Column { From = last.From, To = column.To, Z = last.Z, Cap = last.Cap, Short = last.Short };
                        result.RemoveAt(result.Count - 1);
                    }
                }

                result.Add(column);
            }

            if (result.Count != 0)
            {
                Column first = result[0];
                first.From = first.From - from <= 2 * ContactTolerance ? from : first.From;
                result[0] = first;
                Column last = result[result.Count - 1];
                last.To = to - last.To <= 2 * ContactTolerance ? to : last.To;
                result[result.Count - 1] = last;
            }

            return result.FindAll(x => x.Short);
        }

        /// <summary>Where the walls that crossed the drawn edge <paramref name="p"/>-<paramref name="q"/> stood along it, and where each
        /// of them stands now. A crossing wall was drawn up to the edge, at its height, and moved no farther than Clean3D moves a wall
        /// (<see cref="ResidualContactLineage.MaxCapture"/>).</summary>
        private static List<(double Drawn, double Now)> Moves(List<SnappedPanel> panels, int w, ResidualContactLineage lineage, Point3D p, Point3D q, Point3D wall, Vector3D u, double tolerance)
        {
            List<(double, double)> result = new List<(double, double)>();
            for (int c = 0; c < panels.Count; c++)
            {
                if (c == w || !(Crossing(panels[c]?.Face3D, wall, u) is double now))
                {
                    continue;
                }

                foreach (Face3D source in lineage.ContactSources(panels[c]))
                {
                    BoundingBox3D box = source?.GetBoundingBox();
                    if (box == null || box.Min.Z > p.Z + ContactTolerance + tolerance || box.Max.Z < p.Z - ContactTolerance - tolerance
                        || !(Crossing(source, p, u) is double drawn) || System.Math.Abs(now - drawn) > lineage.MaxCapture + tolerance)
                    {
                        continue;
                    }

                    // It came up to the edge: walls are drawn to a face or to the axis of the wall they meet.
                    LineString line = factory.CreateLineString(SnappedPanel.BoundaryPoints(source).Select(x => new Coordinate(x.X, x.Y)).ToArray());
                    double along = drawn - Along(p, u);
                    if (line.Distance(factory.CreatePoint(new Coordinate(p.X + along * u.X, p.Y + along * u.Y))) <= lineage.MaxCapture + tolerance)
                    {
                        result.Add((drawn, now));
                    }
                }
            }

            return result;
        }

        /// <summary>The coordinate along <paramref name="u"/> at which an upright face crosses the plan line through
        /// <paramref name="point"/>; null for a cap or a face nearly parallel to that line.</summary>
        private static double? Crossing(Face3D face3D, Point3D point, Vector3D u)
        {
            Plane plane = face3D?.GetPlane();
            Vector3D normal = plane?.Normal?.Unit;
            double slope = normal == null ? 0 : normal.X * u.X + normal.Y * u.Y;
            if (normal == null || System.Math.Abs(normal.Z) > 0.5 || System.Math.Abs(slope) < 0.5)
            {
                return null;
            }

            double distance = normal.X * (plane.Origin.X - point.X) + normal.Y * (plane.Origin.Y - point.Y) + normal.Z * (plane.Origin.Z - point.Z);
            return Along(point, u) + distance / slope;
        }

        /// <summary>The level edges (by their first vertex) that close the outline from above, or from below.</summary>
        private static List<int> LevelEdges(List<Point3D> ring, Vector3D u, bool up, double tolerance)
        {
            double area = 0;
            for (int i = 0; i < ring.Count; i++)
            {
                Point3D a = ring[i], b = ring[(i + 1) % ring.Count];
                area += Along(a, u) * b.Z - Along(b, u) * a.Z;
            }

            // Counter-clockwise in (u, z) the material is on the left: an edge running towards -u has it below.
            return Enumerable.Range(0, ring.Count).Where(i =>
            {
                Point3D a = ring[i], b = ring[(i + 1) % ring.Count];
                double run = Along(b, u) - Along(a, u);
                return System.Math.Abs(run) > tolerance && System.Math.Abs(a.Z - b.Z) <= tolerance && (run < 0 == area > 0) == up;
            }).ToList();
        }

        private static bool IsLevel(Face3D face3D, double angleTolerance)
        {
            Vector3D normal = face3D?.GetPlane()?.Normal?.Unit;
            return normal != null && System.Math.Abs(normal.Z) >= System.Math.Cos(angleTolerance);
        }

        private static IEnumerable<LineString> Lines(NetTopologySuite.Geometries.Geometry geometry)
        {
            return Enumerable.Range(0, geometry.NumGeometries).Select(geometry.GetGeometryN).OfType<LineString>().Where(x => !x.IsEmpty);
        }

        /// <summary>The closed loop without repeated points.</summary>
        private static List<Point3D> Distinct(List<Point3D> points, double tolerance)
        {
            List<Point3D> result = new List<Point3D>();
            foreach (Point3D point in points)
            {
                if (result.Count == 0 || result[result.Count - 1].Distance(point) > tolerance)
                {
                    result.Add(point);
                }
            }

            while (result.Count > 1 && result[0].Distance(result[result.Count - 1]) <= tolerance)
            {
                result.RemoveAt(result.Count - 1);
            }

            return result;
        }

        private static double ElevationAt(Plane plane, Point3D point)
        {
            Vector3D normal = plane.Normal.Unit;
            return plane.Origin.Z - (normal.X * (point.X - plane.Origin.X) + normal.Y * (point.Y - plane.Origin.Y)) / normal.Z;
        }

        private static int First(SnappedPanel panel) => panel?.SourceIndices != null && panel.SourceIndices.Count != 0 ? panel.SourceIndices[0] : -1;

        private static double Along(Point3D p, Vector3D u) => p.X * u.X + p.Y * u.Y;

        private static Point3D Lerp(Point3D a, Point3D b, double t) => t <= 0 ? a : t >= 1 ? b : new Point3D(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);

        private static Point3D Raise(Point3D p, Vector3D rise, double z) => new Point3D(p.X + rise.X * (z - p.Z), p.Y + rise.Y * (z - p.Z), z);
    }
}
