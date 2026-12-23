// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SAM.Geometry.OCCT.Solver
{
    /// <summary>
    /// Compares the closed rooms of the input as drawn with the rooms of a managed solve, and names those that are missing or were
    /// joined. A free-edge count cannot see either: the rooms that remain are closed. The check reads geometry and adds diagnostics;
    /// it never changes a result.
    /// </summary>
    internal static class DrawnRoomCheck
    {
        /// <summary>Rooms named in one message; the rest are counted.</summary>
        internal const int MaxNamed = 10;

        /// <summary>A drawn room and points well inside it.</summary>
        private sealed class Room
        {
            internal SolverCell Cell;
            internal List<Point3D> Points;
            internal Point3D Location;
            internal int Owner = -1;
        }

        internal sealed class Result
        {
            /// <summary>Drawn rooms that no solved room contains.</summary>
            internal List<(double Volume, Point3D Location)> Missing { get; } = new List<(double, Point3D)>();

            /// <summary>Solved rooms that contain two or more drawn rooms, with those drawn rooms.</summary>
            internal List<(double Volume, List<(double Volume, Point3D Location)> Drawn)> Joined { get; } = new List<(double, List<(double, Point3D)>)>();

            /// <summary>Drawn spaces that are gone because the capture settings put their two facing sides on one plane.</summary>
            internal List<(double Volume, Point3D Location)> Closed { get; } = new List<(double, Point3D)>();

            /// <summary>Drawn rooms with no interior point to compare.</summary>
            internal int Unchecked { get; set; }
        }

        /// <param name="drawn">The closed cells of the input as drawn.</param>
        /// <param name="solved">The cells of the solve.</param>
        /// <param name="minVolume">Drawn cells below this volume (m3) are modelling slivers, not rooms.</param>
        /// <param name="closedByCapture">True when the capture settings closed the drawn cell. Asked only for a cell that is not in
        /// the result as a room of its own.</param>
        internal static Result Compare(IEnumerable<SolverCell> drawn, IEnumerable<SolverCell> solved, double minVolume, System.Func<SolverCell, bool> closedByCapture = null)
        {
            Result result = new Result();
            List<(SolverCell Cell, BoundingBox3D Box)> cells = (solved ?? Enumerable.Empty<SolverCell>())
                .Where(x => x?.Shell != null).Select(x => (x, x.Shell.GetBoundingBox())).Where(x => x.Item2 != null).ToList();

            List<Room> rooms = new List<Room>();
            foreach (SolverCell cell in drawn ?? Enumerable.Empty<SolverCell>())
            {
                if (cell?.Shell == null || cell.Volume < minVolume)
                {
                    continue;
                }

                Room room = new Room { Cell = cell, Points = InteriorPoints(cell.Shell) };
                if (room.Points.Count == 0)
                {
                    result.Unchecked++;
                    continue;
                }

                Point3D centre = cell.Shell.GetBoundingBox().GetCentroid();
                room.Location = room.Points.OrderBy(x => x.Distance(centre)).First();

                // The solved room holding most of the points. Walls move by up to the capture settings, so a few points may leave it.
                var owner = room.Points.Select(x => cells.FindIndex(y => y.Box.InRange(x) && y.Cell.Shell.Inside(x)))
                    .GroupBy(x => x).OrderByDescending(x => x.Count()).ThenByDescending(x => x.Key).First();
                room.Owner = owner.Key;
                rooms.Add(room);
            }

            // One order for the messages, whatever the order of the panels.
            rooms = rooms.OrderByDescending(x => System.Math.Round(x.Cell.Volume, 1)).ThenBy(x => System.Math.Round(x.Location.Z, 2))
                .ThenBy(x => System.Math.Round(x.Location.X, 2)).ThenBy(x => System.Math.Round(x.Location.Y, 2)).ToList();

            foreach (IGrouping<int, Room> group in rooms.GroupBy(x => x.Owner))
            {
                List<Room> members = group.ToList();
                if (group.Key >= 0 && members.Count < 2)
                {
                    continue; // a room of its own
                }

                List<Room> closed = closedByCapture == null ? new List<Room>() : members.Where(x => closedByCapture(x.Cell)).ToList();
                result.Closed.AddRange(closed.Select(Name));
                members = members.Except(closed).ToList();

                if (group.Key < 0)
                {
                    result.Missing.AddRange(members.Select(Name));
                }
                else if (members.Count > 1)
                {
                    result.Joined.Add((cells[group.Key].Cell.Volume, members.Select(Name).ToList()));
                }
            }

            return result;
        }

        /// <summary>
        /// True when two facing sides that enclose most of <paramref name="cell"/> lie on one plane after Stage A: the capture settings
        /// (bucket, step alignment, double-wall gap, level band) closed the space between them.
        /// </summary>
        /// <param name="cell">A cell of the input as drawn.</param>
        /// <param name="drawnFace3Ds">The input faces.</param>
        /// <param name="cleanFace3Ds">The faces after Stage A.</param>
        /// <param name="sourceIndicesPerCleanFace">For each clean face, the input faces in it.</param>
        /// <param name="toleranceMatch">How far a cell face may lie from the input face it was drawn as (the sewing tolerance).</param>
        internal static bool ClosedByCapture(SolverCell cell, IReadOnlyList<Face3D> drawnFace3Ds, IReadOnlyList<Face3D> cleanFace3Ds, IReadOnlyList<List<int>> sourceIndicesPerCleanFace, double toleranceMatch)
        {
            List<(Face3D Face, Plane Plane, Point3D Point, double Area)> sides = (cell?.Shell?.Face3Ds ?? new List<Face3D>())
                .Where(x => x != null && x.IsValid()).Select(x => (x, x.GetPlane(), x.GetInternalPoint3D(), x.GetArea()))
                .Where(x => x.Item2 != null && x.Item3 != null).ToList();
            List<Plane>[] cleanPlanes = new List<Plane>[sides.Count];

            List<Plane> CleanPlanes(int index)
            {
                if (cleanPlanes[index] == null)
                {
                    (Face3D _, Plane plane, Point3D point, double _) = sides[index];
                    List<int> sources = Enumerable.Range(0, drawnFace3Ds.Count).Where(i =>
                    {
                        Plane drawnPlane = drawnFace3Ds[i]?.GetPlane();
                        return drawnPlane != null && Parallel(drawnPlane, plane) && drawnPlane.Distance(point) <= toleranceMatch
                            && drawnFace3Ds[i].Inside(drawnPlane.Project(point), Tolerance.MacroDistance);
                    }).ToList();
                    cleanPlanes[index] = Enumerable.Range(0, System.Math.Min(cleanFace3Ds.Count, sourceIndicesPerCleanFace.Count))
                        .Where(i => sourceIndicesPerCleanFace[i] != null && sourceIndicesPerCleanFace[i].Intersect(sources).Any())
                        .Select(i => cleanFace3Ds[i]?.GetPlane()).Where(x => x != null).ToList();
                }

                return cleanPlanes[index];
            }

            for (int i = 0; i < sides.Count; i++)
            {
                for (int j = i + 1; j < sides.Count; j++)
                {
                    double separation = sides[j].Plane.Distance(sides[i].Point);
                    if (!Parallel(sides[i].Plane, sides[j].Plane) || separation <= Tolerance.MacroDistance
                        || separation * System.Math.Min(sides[i].Area, sides[j].Area) < 0.5 * cell.Volume)
                    {
                        continue;
                    }

                    if (CleanPlanes(i).Any(x => CleanPlanes(j).Any(y => Parallel(x, y) && y.Distance(x.Project(sides[i].Point)) <= Tolerance.MacroDistance)))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>Missing and joined rooms are Warnings, one each per solve. Spaces closed by the capture settings are what the
        /// settings asked for: Info.</summary>
        internal static void Report(Result result, SolverDiagnostics diagnostics)
        {
            if (result == null || diagnostics == null)
            {
                return;
            }

            if (result.Missing.Count > 0)
            {
                diagnostics.Add(SolverStage.Heal, DiagnosticCode.DrawnRoomLost, OcctDiagnosticSeverity.Warning,
                    string.Format(CultureInfo.InvariantCulture, "{0} closed {1} drawn in the input {2} missing from the result: {3}. Check the walls, floors and ceilings there.",
                        result.Missing.Count, result.Missing.Count == 1 ? "room" : "rooms", result.Missing.Count == 1 ? "is" : "are", Names(result.Missing)),
                    result.Missing.ConvertAll(x => x.Location));
            }

            if (result.Joined.Count > 0)
            {
                diagnostics.Add(SolverStage.Heal, DiagnosticCode.DrawnRoomsJoined, OcctDiagnosticSeverity.Warning,
                    string.Format(CultureInfo.InvariantCulture, "{0} rooms drawn as separate closed rooms were joined: {1}{2}. Check the partitions between them.",
                        result.Joined.Sum(x => x.Drawn.Count),
                        string.Join("; ", result.Joined.Take(MaxNamed).Select(x => string.Format(CultureInfo.InvariantCulture, "{0} became one room of {1:0.0} m3", Names(x.Drawn), x.Volume))),
                        More(result.Joined.Count)),
                    result.Joined.SelectMany(x => x.Drawn).Select(x => x.Location).ToList());
            }

            if (result.Closed.Count > 0)
            {
                diagnostics.Add(SolverStage.Snap, DiagnosticCode.DrawnSpaceClosed, OcctDiagnosticSeverity.Info,
                    string.Format(CultureInfo.InvariantCulture, "{0} narrow closed {1} drawn in the input {2} closed because the capture settings joined the facing sides: {3}. Reduce the bucket size there to keep {4}.",
                        result.Closed.Count, result.Closed.Count == 1 ? "space" : "spaces", result.Closed.Count == 1 ? "was" : "were", Names(result.Closed), result.Closed.Count == 1 ? "it" : "them"),
                    result.Closed.ConvertAll(x => x.Location));
            }

            if (result.Unchecked > 0)
            {
                diagnostics.Add(SolverStage.Heal, DiagnosticCode.DrawnSpaceClosed, OcctDiagnosticSeverity.Info,
                    string.Format(CultureInfo.InvariantCulture, "{0} closed {1} drawn in the input could not be compared with the result: no interior point was found.",
                        result.Unchecked, result.Unchecked == 1 ? "space" : "spaces"));
            }
        }

        private static (double, Point3D) Name(Room room)
        {
            return (room.Cell.Volume, room.Location);
        }

        private static string Names(List<(double Volume, Point3D Location)> rooms)
        {
            return string.Join(", ", rooms.Take(MaxNamed).Select(x => string.Format(CultureInfo.InvariantCulture, "{0:0.0} m3 at ({1:0.00}, {2:0.00}, {3:0.00})",
                x.Volume, x.Location.X, x.Location.Y, x.Location.Z))) + More(rooms.Count);
        }

        private static string More(int count)
        {
            return count > MaxNamed ? string.Format(CultureInfo.InvariantCulture, " and {0} more", count - MaxNamed) : string.Empty;
        }

        private static bool Parallel(Plane a, Plane b)
        {
            return System.Math.Abs(a.Normal.Unit.DotProduct(b.Normal.Unit)) > 1 - 1e-4;
        }

        /// <summary>Points spread through the shell: a coarse grid of its box, a finer one where the shape or a tilt leaves too few.</summary>
        private static List<Point3D> InteriorPoints(Shell shell)
        {
            BoundingBox3D box = shell.GetBoundingBox();
            if (box == null)
            {
                return new List<Point3D>();
            }

            List<Point3D> Grid(int count)
            {
                List<Point3D> points = new List<Point3D>();
                for (int i = 0; i < count; i++)
                {
                    for (int j = 0; j < count; j++)
                    {
                        for (int k = 0; k < count; k++)
                        {
                            Point3D point = new Point3D(
                                box.Min.X + (i + 0.5) / count * (box.Max.X - box.Min.X),
                                box.Min.Y + (j + 0.5) / count * (box.Max.Y - box.Min.Y),
                                box.Min.Z + (k + 0.5) / count * (box.Max.Z - box.Min.Z));
                            if (shell.Inside(point))
                            {
                                points.Add(point);
                            }
                        }
                    }
                }

                return points;
            }

            List<Point3D> result = Grid(3);
            if (result.Count < 6)
            {
                result = Grid(9);
            }

            if (result.Count == 0)
            {
                Point3D point = shell.InternalPoint3D();
                if (point != null)
                {
                    result.Add(point);
                }
            }

            return result;
        }
    }
}
