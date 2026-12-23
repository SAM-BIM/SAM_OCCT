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
    /// </summary>
    internal static class SteppedWallContact
    {
        /// <summary>The <see cref="ExtendRecord.TargetKind"/> of a stretch extended here.</summary>
        internal const string TargetKind = "cap-source-contact";

        private const double ContactTolerance = Panel3DSnapSolver.STACK_FOLLOW_END_TOLERANCE;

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
            List<Point3D> extended = new List<Point3D>();
            List<ExtendRecord> added = new List<ExtendRecord>();
            double area = 0;
            for (int i = 0; i < ring.Count; i++)
            {
                Point3D a = ring[i], b = ring[(i + 1) % ring.Count];
                extended.Add(a);
                if (!columns.TryGetValue(i, out List<Column> edge))
                {
                    continue;
                }

                double ua = Along(a, u), ub = Along(b, u);
                foreach (Column column in ua < ub ? edge : Enumerable.Reverse(edge))
                {
                    double target = up ? column.Z + overshoot : column.Z - overshoot;
                    Point3D from = Lerp(a, b, ((ua < ub ? column.From : column.To) - ua) / (ub - ua));
                    Point3D to = Lerp(a, b, ((ua < ub ? column.To : column.From) - ua) / (ub - ua));
                    extended.AddRange(new[] { from, Raise(from, rise, target), Raise(to, rise, target), to });
                    area += (column.To - column.From) * System.Math.Abs(target - 0.5 * (from.Z + to.Z)) * rise.Length;

                    Point3D middle = Lerp(from, to, 0.5);
                    added.Add(new ExtendRecord(w, First(wall), up ? ExtendOperationKind.Top : ExtendOperationKind.Bottom, middle.Z, target, "elevation",
                        middle, Raise(middle, rise, target), column.Cap, First(panels[column.Cap]), TargetKind,
                        string.Format(CultureInfo.InvariantCulture, "stretch {0:0.###} m wide drawn against cap z={1:0.###}", column.To - column.From, column.Z), overshoot, false));
                }
            }

            if (added.Count != 0 && wall.ReplaceOutline(Distinct(SnappedPanel.WithoutSpikes(Distinct(extended, tolerance), tolerance), tolerance), area, tolerance))
            {
                records?.AddRange(added);
            }
        }

        /// <summary>The parts of the level edge <paramref name="a"/>-<paramref name="b"/> of wall <paramref name="w"/> drawn against a cap
        /// that now lies beyond the edge, in order along the wall. The cap may be no farther than a level moves
        /// (<see cref="ResidualContactLineage.LevelReach"/>) from the edge and from the drawn height; the extend may already have moved the
        /// edge part of the way, to another level. The drawn walls and caps end where the walls crossing them stood, so a remainder no
        /// longer than Stage A's own moves (<see cref="ResidualContactLineage.MaxCapture"/>) goes with its neighbour.</summary>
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

            List<Column> contacts = new List<Column>(), beside = new List<Column>();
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
                        if (System.Math.Abs(capZ - p.Z) > lineage.LevelReach + tolerance || System.Math.Abs(ElevationAt(source.GetPlane(), p) - p.Z) > ContactTolerance || System.Math.Abs(ElevationAt(source.GetPlane(), q) - q.Z) > ContactTolerance)
                        {
                            continue;
                        }

                        plan = plan ?? ResidualContactClosure.PlanPolygon(source).Buffer(ContactTolerance);
                        foreach (LineString line in Lines(plan.Intersection(factory.CreateLineString(new[] { new Coordinate(p.X, p.Y), new Coordinate(q.X, q.Y) }))))
                        {
                            List<double> us = line.Coordinates.Select(x => x.X * u.X + x.Y * u.Y).ToList();
                            Column contact = new Column { From = us.Min(), To = us.Max(), Z = capZ, Cap = c, Short = gap > tolerance };
                            if (contact.To - contact.From <= ContactTolerance)
                            {
                                continue;
                            }

                            beside.Add(contact);
                            contact.From = System.Math.Max(from, contact.From);
                            contact.To = System.Math.Min(to, contact.To);
                            if (contact.To - contact.From > ContactTolerance)
                            {
                                contacts.Add(contact);
                            }
                        }
                    }
                }
            }

            if (contacts.Count == 0 && Nearest(beside, from, to, lineage.MaxCapture + tolerance, tolerance) is Column nearest)
            {
                contacts.Add(nearest);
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
                if (result.Count != 0 && column.From - last.To <= lineage.MaxCapture + tolerance)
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
                first.From = first.From - from <= lineage.MaxCapture + tolerance ? from : first.From;
                result[0] = first;
                Column last = result[result.Count - 1];
                last.To = to - last.To <= lineage.MaxCapture + tolerance ? to : last.To;
                result[result.Count - 1] = last;
            }

            return result.FindAll(x => x.Short);
        }

        /// <summary>The cap of an edge [<paramref name="from"/>, <paramref name="to"/>] no drawn contact lies on: the crossing wall at which
        /// a drawn wall ended was moved to the far end of the edge, and the room with it. It is the cap of the nearest contact, provided the
        /// whole edge lies within <paramref name="reach"/> of it. Two contacts as near, at different levels, decide nothing: null.</summary>
        private static Column? Nearest(List<Column> contacts, double from, double to, double reach, double tolerance)
        {
            List<(Column Contact, double Distance)> near = contacts
                .Where(x => from >= x.From - reach && to <= x.To + reach)
                .Select(x => (x, System.Math.Max(0, System.Math.Max(x.From - to, from - x.To))))
                .OrderBy(x => x.Item2).ThenBy(x => x.Item1.Cap).ToList();
            if (near.Count == 0 || near.Any(x => x.Distance <= near[0].Distance + ContactTolerance && System.Math.Abs(x.Contact.Z - near[0].Contact.Z) > tolerance))
            {
                return null;
            }

            Column result = near[0].Contact;
            result.From = from;
            result.To = to;
            return result;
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
