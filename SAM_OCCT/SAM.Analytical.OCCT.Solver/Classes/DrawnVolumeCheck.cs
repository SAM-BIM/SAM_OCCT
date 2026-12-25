// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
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
    /// thermal space: a cavity and a shaft are closed volumes too. So the messages say "closed volume".
    /// One point does not speak for a volume, so points spread through it (<see cref="SamplePoints"/>) choose the marker: it stands where
    /// at least two thirds of the volume are. A volume without such a place is divided or ambiguous and gets no marker. The matcher's level spans are not used: they need vertical storeys, and a tilted model has none.
    /// </remarks>
    internal static class DrawnVolumeCheck
    {
        /// <summary>Volumes named in one message; the rest are counted.</summary>
        internal const int MaxNamed = 10;

        /// <summary>The part of a volume for which its marker's answer must hold. Below it, the volume is ambiguous.</summary>
        internal const double CertainShare = 2.0 / 3.0;

        private const int PointsPerVolume = 100;

        /// <summary>With fewer points inside, a volume is not covered well enough for any answer.</summary>
        private const int MinPoints = 20;

        /// <summary>A point in no solved cell, and one on the boundary of a cell or in several.</summary>
        private const int Outside = -1, Undecided = -2;

        internal const string ReasonNarrow = "no wider than the bucket size of its facing sides, so it may be a cavity or a shaft";
        internal const string ReasonPartial = "only part of it is in a room of the result";
        internal const string ReasonNoPoint = "too few points inside it were found to compare it";

        /// <summary>A closed volume of the input as drawn.</summary>
        internal sealed class DrawnVolume
        {
            internal SolverCell Cell { get; set; }

            /// <summary>Points spread through the volume.</summary>
            internal List<Point3D> Points { get; set; }

            /// <summary>The middle, or the point nearest to it when the middle is outside: the position in the messages. It does not
            /// depend on the result.</summary>
            internal Point3D Location { get; set; }

            /// <summary>A point that speaks for the volume; null when none does.</summary>
            internal Point3D Marker { get; set; }

            /// <summary>The solved cell that holds the marker (<see cref="SpaceMatcher"/>), -1 for none.</summary>
            internal int Assigned { get; set; } = Outside;

            /// <summary>The solve divided the volume into rooms that no other volume has.</summary>
            internal bool Divided { get; set; }

            /// <summary>The part of the volume that is in a solved cell.</summary>
            internal double Kept { get; set; }

            /// <summary>Why the volume is ambiguous; null when it is not.</summary>
            internal string Reason { get; set; }
        }

        internal sealed class Result
        {
            /// <summary>Drawn volumes of which at least two thirds are in no room of the result.</summary>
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

                List<Point3D> points = SamplePoints.Inside(cell.Shell, PointsPerVolume, out Point3D centre);
                centre = centre ?? box.GetCentroid();
                points = points.OrderBy(x => x.Distance(centre)).ToList();
                volumes.Add(new DrawnVolume
                {
                    Cell = cell,
                    Points = points,
                    Location = points.Count == 0 || cell.Shell.Inside(centre) ? centre : points[0],
                    Reason = points.Count < MinPoints ? ReasonNoPoint : null
                });
            }

            // One order for markers and messages, whatever the order of the panels.
            volumes = volumes.OrderByDescending(x => System.Math.Round(x.Cell.Volume, 1)).ThenBy(x => System.Math.Round(x.Location.Z, 2))
                .ThenBy(x => System.Math.Round(x.Location.X, 2)).ThenBy(x => System.Math.Round(x.Location.Y, 2)).ToList();

            Match(volumes.Where(x => x.Reason == null).ToList(), cells);

            Result result = new Result();
            foreach (IGrouping<int, DrawnVolume> group in volumes.Where(x => !x.Divided).GroupBy(x => x.Reason == null ? x.Assigned : Outside))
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

                    if (volume.Reason == null && evidence == CaptureEvidence.WithinReach)
                    {
                        volume.Reason = group.Key < 0 ? ReasonNarrow : string.Format(CultureInfo.InvariantCulture, "{0}; now part of a room of {1:0.0} m3", ReasonNarrow, cells[group.Key].Volume);
                    }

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

        /// <summary>Finds the room of each volume with <see cref="SpaceMatcher"/>. The marker stands in the solved cell, or outside all
        /// of them, where at least <see cref="CertainShare"/> of the volume is, so the matcher's answer holds for the volume and does not
        /// depend on the order of the cells.</summary>
        private static void Match(List<DrawnVolume> volumes, List<CellGeometry> cells)
        {
            List<BoundingBox3D> boxes = cells.ConvertAll(x => x.Shell.GetBoundingBox());
            int Find(Point3D point)
            {
                List<int> indices = cells.FindAll(x => boxes[x.Index] != null && boxes[x.Index].InRange(point) && x.Shell.Inside(point)).ConvertAll(x => x.Index);
                return indices.Count == 0 ? Outside : indices.Count == 1 ? indices[0] : Undecided;
            }

            bool OnBoundary(Point3D point)
            {
                return cells.Any(x => boxes[x.Index] != null && boxes[x.Index].InRange(point, Tolerance.MacroDistance) && x.Shell.On(point, Tolerance.MacroDistance));
            }

            // How much of each volume is in which cell.
            Dictionary<DrawnVolume, List<int>> places = volumes.ToDictionary(x => x, x => x.Points.ConvertAll(Find));
            Dictionary<DrawnVolume, Dictionary<int, double>> shares = places.ToDictionary(x => x.Key, x => x.Value.GroupBy(y => y).ToDictionary(y => y.Key, y => (double)y.Count() / x.Value.Count));

            Dictionary<Guid, DrawnVolume> markers = new Dictionary<Guid, DrawnVolume>();
            List<Space> spaces = new List<Space>();
            HashSet<int> taken = new HashSet<int>();
            foreach (DrawnVolume volume in volumes)
            {
                volume.Kept = shares[volume].Where(x => x.Key >= 0).Sum(x => x.Value);
                List<int> certain = shares[volume].Where(x => x.Key != Undecided && x.Value >= CertainShare).Select(x => x.Key).ToList();
                if (certain.Count == 0)
                {
                    continue;
                }

                int place = certain[0];
                taken.Add(place);
                volume.Marker = Find(volume.Location) == place && !OnBoundary(volume.Location) ? volume.Location
                    : volume.Points.Where((x, i) => places[volume][i] == place).FirstOrDefault(x => !OnBoundary(x));
                if (volume.Marker == null)
                {
                    continue;
                }

                Space space = new Space(new Guid(spaces.Count + 1, 0, 0, new byte[8]), string.Format(CultureInfo.InvariantCulture, "Drawn volume {0}", spaces.Count + 1), volume.Marker);
                spaces.Add(space);
                markers[space.Guid] = volume;
            }

            foreach (SpaceMatchRecord record in SpaceMatcher.Match(ExpectedSpaceSet.Create(spaces, null), cells).SpaceMatches)
            {
                markers[record.Guid].Assigned = record.CellIndices.Count == 0 ? Outside : record.CellIndices[0];
            }

            // A volume without a marker is kept when the solve only divided it: enough of it is in cells that hold little of any other
            // volume. Otherwise part of it is gone or in a neighbour, and nothing shows which.
            Dictionary<int, double> drawnInCell = shares.SelectMany(x => x.Value.Select(y => (Cell: y.Key, Volume: y.Value * x.Key.Cell.Volume)))
                .GroupBy(x => x.Cell).ToDictionary(x => x.Key, x => x.Sum(y => y.Volume));
            foreach (DrawnVolume volume in volumes.Where(x => x.Marker == null))
            {
                double own = shares[volume].Where(x => x.Key >= 0 && !taken.Contains(x.Key) && x.Value * volume.Cell.Volume >= CertainShare * drawnInCell[x.Key]).Sum(x => x.Value);
                volume.Divided = own >= CertainShare;
                volume.Reason = volume.Divided ? null : ReasonPartial;
            }
        }

        /// <summary>Compares and reports. The solve is complete when this runs, so a failure here is reported and never thrown: the
        /// caller must get the result.</summary>
        /// <param name="drawn">Gets the closed cells of the input as drawn; none when there is nothing to compare.</param>
        internal static void Run(Func<IEnumerable<SolverCell>> drawn, IEnumerable<SolverCell> solved, double minVolume, Func<SolverCell, CaptureEvidence> capture, SolverDiagnostics diagnostics)
        {
            try
            {
                List<SolverCell> cells = drawn().ToList();
                if (cells.Count != 0)
                {
                    Report(Compare(cells, solved, minVolume, capture), diagnostics);
                }
            }
            catch (Exception exception) when (!(exception is OutOfMemoryException))
            {
                diagnostics?.Add(SolverStage.Heal, DiagnosticCode.DrawnVolumeCheckSkipped, OcctDiagnosticSeverity.Warning, string.Format(CultureInfo.InvariantCulture,
                    "The rooms were not compared with the input as drawn, so missing or merged rooms are not reported ({0}: {1}). The solved geometry is not affected.",
                    exception.GetType().Name, exception.Message));
            }
        }

        /// <summary>True for the messages of this check and of <see cref="OpenRoomCheck"/>.</summary>
        internal static bool IsCode(DiagnosticCode code)
        {
            return code >= DiagnosticCode.DrawnVolumeMissing && code <= DiagnosticCode.DrawnRoomOpen;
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
                    string.Format(CultureInfo.InvariantCulture, "{0} closed {1} drawn in the input {2} missing in the result: {3}. If {4}, check the walls, floors and ceilings there.",
                        result.Missing.Count, one ? "volume" : "volumes", one ? "is" : "are", string.Join(", ", result.Missing.Take(MaxNamed).Select(MissingName)) + More(result.Missing.Count), one ? "it is a room" : "they are rooms"),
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
                    string.Format(CultureInfo.InvariantCulture, "{0} narrow closed {1} drawn in the input {2} closed because the capture settings joined the facing sides: {3}. If {4} should stay open, check the bucket size and the alignment settings there.",
                        result.Consolidated.Count, one ? "volume" : "volumes", one ? "was" : "were", Names(result.Consolidated), one ? "it" : "they"),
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
            return string.Format(CultureInfo.InvariantCulture, "{0:0.0} m3 at ({1:0.00}, {2:0.00}, {3:0.00}) m", volume.Cell.Volume, volume.Location.X, volume.Location.Y, volume.Location.Z);
        }

        /// <summary>A volume of which a small part is left is a loss too, but not the same one. The points give that part to about 10 %.</summary>
        private static string MissingName(DrawnVolume volume)
        {
            double percent = 10 * System.Math.Round(10 * volume.Kept);
            return Name(volume) + (percent > 0 ? string.Format(CultureInfo.InvariantCulture, " (about {0:0} % of it is in a room)", percent) : string.Empty);
        }

        private static string Names(List<DrawnVolume> volumes)
        {
            return string.Join(", ", volumes.Take(MaxNamed).Select(Name)) + More(volumes.Count);
        }

        private static string More(int count)
        {
            return count > MaxNamed ? string.Format(CultureInfo.InvariantCulture, " and {0} more", count - MaxNamed) : string.Empty;
        }
    }
}
