// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SAM.Analytical.OCCT.Solver
{
    /// <summary>
    /// Compares the closed volumes of the input as drawn with the rooms of a managed solve and names those that are missing or
    /// merged. A free-edge count cannot see either: the rooms that remain are closed. The check reads geometry and adds diagnostics;
    /// it never changes or refuses a result.
    /// </summary>
    /// <remarks>
    /// The matching is <see cref="SpaceMatcher"/>'s, as in <c>SAMOCCT.ValidateSpaces</c>. That component compares against the user's own
    /// Spaces. Here there are none, so every drawn volume gets a marker <see cref="Space"/>. A marker is a candidate, not an intended
    /// thermal space: a cavity and a shaft are closed volumes too. So the messages say "closed volume", and what one marker cannot
    /// decide is reported as ambiguous. The matcher's level spans are not used: they need vertical storeys, and a tilted model has none.
    /// </remarks>
    internal static class DrawnVolumeCheck
    {
        /// <summary>Volumes named in one message; the rest are counted.</summary>
        internal const int MaxNamed = 10;

        /// <summary>The part of a volume for which its marker's answer must hold. Below it, the volume is ambiguous.</summary>
        internal const double CertainShare = 2.0 / 3.0;

        internal const string ReasonNarrow = "no wider than the bucket size of its walls, so it may be a cavity or a shaft";
        internal const string ReasonPartial = "only part of it is in a room of the result";
        internal const string ReasonNoPoint = "no point inside it was found";

        /// <summary>A closed volume of the input as drawn.</summary>
        internal sealed class DrawnVolume
        {
            internal SolverCell Cell { get; set; }

            /// <summary>Points spread through the volume.</summary>
            internal List<Point3D> Points { get; set; }

            /// <summary>The point nearest to the middle: the marker's location and the position in the messages.</summary>
            internal Point3D Location { get; set; }

            /// <summary>The solved cell that holds the marker (<see cref="SpaceMatcher"/>), -1 for none.</summary>
            internal int Assigned { get; set; } = -1;

            /// <summary>Why the volume is ambiguous; null when it is not.</summary>
            internal string Reason { get; set; }
        }

        internal sealed class Result
        {
            /// <summary>Drawn volumes with no room in the result.</summary>
            internal List<DrawnVolume> Missing { get; } = new List<DrawnVolume>();

            /// <summary>Rooms of the result that hold two or more drawn volumes, with those volumes.</summary>
            internal List<(double Volume, List<DrawnVolume> Drawn)> Merged { get; } = new List<(double, List<DrawnVolume>)>();

            /// <summary>Drawn volumes that the capture settings closed.</summary>
            internal List<DrawnVolume> Consolidated { get; } = new List<DrawnVolume>();

            /// <summary>Drawn volumes that are not in the result as they were drawn, where the geometry does not show that a room was lost.</summary>
            internal List<DrawnVolume> Ambiguous { get; } = new List<DrawnVolume>();
        }

        /// <param name="drawn">The closed cells of the input as drawn.</param>
        /// <param name="solved">The cells of the solve.</param>
        /// <param name="minVolume">Drawn cells below this volume (m3) are modelling slivers.</param>
        /// <param name="capture">What the capture settings say about a drawn cell. Asked only for a cell that is not in the result as a
        /// room of its own.</param>
        internal static Result Compare(IEnumerable<SolverCell> drawn, IEnumerable<SolverCell> solved, double minVolume, Func<SolverCell, CaptureEvidence> capture = null)
        {
            // The matcher addresses cells by position.
            List<CellGeometry> cells = (solved ?? Enumerable.Empty<SolverCell>()).Where(x => x?.Shell != null)
                .Select((x, i) => new CellGeometry(i, x.Shell, x.Center ?? x.Shell.GetBoundingBox()?.GetCentroid(), x.Volume)).ToList();

            List<DrawnVolume> volumes = new List<DrawnVolume>();
            foreach (SolverCell cell in drawn ?? Enumerable.Empty<SolverCell>())
            {
                BoundingBox3D box = cell?.Shell?.GetBoundingBox();
                if (box == null || cell.Volume < minVolume)
                {
                    continue;
                }

                Point3D centre = box.GetCentroid();
                List<Point3D> points = InteriorPoints(cell.Shell).OrderBy(x => x.Distance(centre)).ToList();
                volumes.Add(new DrawnVolume { Cell = cell, Points = points, Location = points.FirstOrDefault() ?? centre, Reason = points.Count == 0 ? ReasonNoPoint : null });
            }

            // One order for markers and messages, whatever the order of the panels.
            volumes = volumes.OrderByDescending(x => System.Math.Round(x.Cell.Volume, 1)).ThenBy(x => System.Math.Round(x.Location.Z, 2))
                .ThenBy(x => System.Math.Round(x.Location.X, 2)).ThenBy(x => System.Math.Round(x.Location.Y, 2)).ToList();

            Match(volumes.Where(x => x.Reason == null).ToList(), cells);

            Result result = new Result();
            foreach (IGrouping<int, DrawnVolume> group in volumes.GroupBy(x => x.Reason == null ? x.Assigned : -1))
            {
                List<DrawnVolume> members = group.ToList();
                if (group.Key >= 0 && members.Count < 2)
                {
                    continue; // a room of its own
                }

                // What is not in the result as drawn: the settings may explain it, or the volume may be no room at all.
                List<DrawnVolume> lost = new List<DrawnVolume>();
                foreach (DrawnVolume volume in members)
                {
                    CaptureEvidence evidence = capture == null ? CaptureEvidence.None : capture(volume.Cell);
                    if (evidence == CaptureEvidence.Consolidated)
                    {
                        result.Consolidated.Add(volume);
                        continue;
                    }

                    volume.Reason = volume.Reason ?? (evidence == CaptureEvidence.WithinReach ? ReasonNarrow : null);
                    (volume.Reason == null ? lost : result.Ambiguous).Add(volume);
                }

                if (group.Key < 0)
                {
                    result.Missing.AddRange(lost);
                }
                else if (lost.Count > 1)
                {
                    result.Merged.Add((cells[group.Key].Volume, lost));
                }
            }

            return result;
        }

        /// <summary>Finds the room of each volume with <see cref="SpaceMatcher"/>, and checks the answer against the other points of the
        /// volume. One marker cannot tell a lost room from one whose wall was moved past the marker.</summary>
        private static void Match(List<DrawnVolume> volumes, List<CellGeometry> cells)
        {
            Dictionary<Guid, DrawnVolume> markers = new Dictionary<Guid, DrawnVolume>();
            List<Space> spaces = new List<Space>();
            foreach (DrawnVolume volume in volumes)
            {
                Space space = new Space(new Guid(spaces.Count + 1, 0, 0, new byte[8]), string.Format(CultureInfo.InvariantCulture, "Drawn volume {0}", spaces.Count + 1), volume.Location);
                spaces.Add(space);
                markers[space.Guid] = volume;
            }

            foreach (SpaceMatchRecord record in SpaceMatcher.Match(ExpectedSpaceSet.Create(spaces, null), cells).SpaceMatches)
            {
                markers[record.Guid].Assigned = record.CellIndices.Count == 0 ? -1 : record.CellIndices[0];
            }

            List<BoundingBox3D> boxes = cells.ConvertAll(x => x.Shell.GetBoundingBox());
            ILookup<int, DrawnVolume> assigned = volumes.ToLookup(x => x.Assigned);
            foreach (DrawnVolume volume in volumes)
            {
                // The same answer at another point: also in no room (missing), also in the shared room (merged), or in a room that no
                // other volume has (kept, also when the solve divided it).
                bool merged = volume.Assigned >= 0 && assigned[volume.Assigned].Count() > 1;
                int same = volume.Points.Select(x => cells.FindIndex(y => boxes[y.Index] != null && boxes[y.Index].InRange(x) && y.Shell.Inside(x)))
                    .Count(x => x == volume.Assigned || volume.Assigned >= 0 && !merged && x >= 0 && !assigned[x].Any());
                volume.Reason = same >= CertainShare * volume.Points.Count ? null : ReasonPartial;
            }
        }

        /// <summary>Missing and merged volumes are Warnings, one each per solve. What the settings closed and what is ambiguous is Info:
        /// neither shows that a room was lost.</summary>
        internal static void Report(Result result, SolverDiagnostics diagnostics)
        {
            if (result == null || diagnostics == null)
            {
                return;
            }

            if (result.Missing.Count > 0)
            {
                bool one = result.Missing.Count == 1;
                diagnostics.Add(SolverStage.Heal, DiagnosticCode.DrawnVolumeMissing, OcctDiagnosticSeverity.Warning,
                    string.Format(CultureInfo.InvariantCulture, "{0} closed {1} drawn in the input {2} no room in the result: {3}. If {4}, check the walls, floors and ceilings there.",
                        result.Missing.Count, one ? "volume" : "volumes", one ? "has" : "have", Names(result.Missing), one ? "it is a room" : "they are rooms"),
                    result.Missing.ConvertAll(x => x.Location));
            }

            if (result.Merged.Count > 0)
            {
                diagnostics.Add(SolverStage.Heal, DiagnosticCode.DrawnVolumesMerged, OcctDiagnosticSeverity.Warning,
                    string.Format(CultureInfo.InvariantCulture, "{0} closed volumes drawn separately in the input are merged in the result: {1}{2}. If they are separate rooms, check the partitions between them.",
                        result.Merged.Sum(x => x.Drawn.Count),
                        string.Join("; ", result.Merged.Take(MaxNamed).Select(x => string.Format(CultureInfo.InvariantCulture, "{0} became one room of {1:0.0} m3", Names(x.Drawn), x.Volume))),
                        More(result.Merged.Count)),
                    result.Merged.SelectMany(x => x.Drawn).Select(x => x.Location).ToList());
            }

            if (result.Consolidated.Count > 0)
            {
                bool one = result.Consolidated.Count == 1;
                diagnostics.Add(SolverStage.Snap, DiagnosticCode.DrawnVolumeConsolidated, OcctDiagnosticSeverity.Info,
                    string.Format(CultureInfo.InvariantCulture, "{0} narrow closed {1} drawn in the input {2} closed because the capture settings joined the facing sides: {3}. Reduce the bucket size there to keep {4}.",
                        result.Consolidated.Count, one ? "volume" : "volumes", one ? "was" : "were", Names(result.Consolidated), one ? "it" : "them"),
                    result.Consolidated.ConvertAll(x => x.Location));
            }

            if (result.Ambiguous.Count > 0)
            {
                diagnostics.Add(SolverStage.Heal, DiagnosticCode.DrawnVolumeAmbiguous, OcctDiagnosticSeverity.Info,
                    string.Format(CultureInfo.InvariantCulture, "{0} closed {1} drawn in the input {2} not in the result as drawn, but may not be a lost room: {3}{4}.",
                        result.Ambiguous.Count, result.Ambiguous.Count == 1 ? "volume" : "volumes", result.Ambiguous.Count == 1 ? "is" : "are",
                        string.Join("; ", result.Ambiguous.Take(MaxNamed).Select(x => string.Format(CultureInfo.InvariantCulture, "{0} ({1})", Name(x), x.Reason))), More(result.Ambiguous.Count)),
                    result.Ambiguous.ConvertAll(x => x.Location));
            }
        }

        private static string Name(DrawnVolume volume)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:0.0} m3 at ({1:0.00}, {2:0.00}, {3:0.00})", volume.Cell.Volume, volume.Location.X, volume.Location.Y, volume.Location.Z);
        }

        private static string Names(List<DrawnVolume> volumes)
        {
            return string.Join(", ", volumes.Take(MaxNamed).Select(Name)) + More(volumes.Count);
        }

        private static string More(int count)
        {
            return count > MaxNamed ? string.Format(CultureInfo.InvariantCulture, " and {0} more", count - MaxNamed) : string.Empty;
        }

        /// <summary>Points spread through the shell: a grid of its box, a finer one where the shape or a tilt leaves too few.</summary>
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

            List<Point3D> result = Grid(5);
            if (result.Count < 30)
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
