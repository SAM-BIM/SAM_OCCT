// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Core;
using SAM.Geometry.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using Xunit;
using Xunit.Abstractions;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>
    /// Geometry-trust invariance suite (SAM-BIM/SAM_OCCT#92, #93): <see cref="Modify.Solve3D"/> on the five reference
    /// fixtures must give the same rooms after a rigid motion. For each fixture, route and motion the input panels are
    /// moved, solved, and the result is taken back through the exact inverse motion and compared with the result in
    /// place:
    /// <list type="bullet">
    /// <item>room count (cell count);</item>
    /// <item>room-to-cell mapping: a one-to-one match of cells by centre within <see cref="MatchRadius"/> (lost or new
    /// rooms otherwise), and each matched centre within <see cref="CentreTolerance"/>;</item>
    /// <item>adjacency: the set of matched cell pairs that share a face;</item>
    /// <item>volume of every matched cell, within <see cref="BoundaryTolerance"/> times the cell's surface area (the
    /// volume a boundary displacement of that size can explain).</item>
    /// </list>
    /// Both the default route (raw-first, managed fallback) and the forced managed route (Clean3D / Extend3D, where
    /// the equal-area tie-break of #93 lives) are covered. Cases that fail at the tested commit are recorded as known
    /// failures in <c>native-test-baseline.json</c> with their issue; they are never skipped, so a fix that makes one
    /// pass shows as UNEXPECTED_PASS until its entry is removed. Expectations come from the solve in place, never
    /// from a pinned number, so the suite checks invariance only, not correctness of the room count itself.
    /// </summary>
    public class MotionInvarianceIntegrationTests
    {
        /// <summary>Largest distance (m) between the centre of a cell in place and its moved-and-returned match.</summary>
        public const double CentreTolerance = 0.005;

        /// <summary>Largest centre distance (m) at which a moved cell is still read as the same room (changed rather
        /// than lost); a room whose centre moved further has no match.</summary>
        public const double MatchRadius = 0.5;

        /// <summary>Boundary displacement (m) that may explain a volume difference: |dV| &lt;= tolerance x cell area.</summary>
        public const double BoundaryTolerance = 0.001;

        /// <summary>Environment variable naming an optional machine-local panels file (for example a confidential
        /// project model) that is run through the same comparison. Never committed; never set in hosted CI.</summary>
        public const string PrivateFixtureVariable = "SAM_OCCT_MOTION_PRIVATE_FIXTURE";

        private static readonly string FixturesDirectory = Path.Combine(AppContext.BaseDirectory, "Fixtures");

        private static readonly ConcurrentDictionary<string, Snapshot> References = new ConcurrentDictionary<string, Snapshot>(StringComparer.Ordinal);

        private readonly ITestOutputHelper output;

        public MotionInvarianceIntegrationTests(ITestOutputHelper output)
        {
            this.output = output;
        }

        /// <summary>The five reference fixtures of the golden-master lock.</summary>
        public static readonly IReadOnlyList<string> FixtureNames = new[]
        {
            "tilted-two-spaces.sam", "whole-level-flat.sam", "whole-level-tilted.sam", "two-level-tilted.sam", "whole-level-towers.sam",
        };

        public static IEnumerable<object[]> Cases()
        {
            foreach (string route in new[] { "default", "managed" })
            {
                foreach (string fixture in FixtureNames)
                {
                    foreach (string motion in RigidMotion.All)
                    {
                        yield return new object[] { fixture, route, motion };
                    }
                }
            }
        }

        [Fact]
        public void ReferenceBounds_RotatedLShape_RejectsActualDisplacementOnly()
        {
            // A world-aligned box changes under rotation even when the L-shaped floor does not.
            List<Point3D> floor = new List<Point3D>
            {
                new Point3D(0, 0, 0), new Point3D(6, 0, 0), new Point3D(6, 1, 0),
                new Point3D(1, 1, 0), new Point3D(1, 4, 0), new Point3D(0, 4, 0)
            };
            Transform3D rotation = RigidMotion.Forward(RigidMotion.RotateZ45);
            Transform3D inverse = RigidMotion.Inverse(RigidMotion.RotateZ45);
            List<Point3D> moved = floor.ConvertAll(p => p.Transform(rotation));
            Point3D centre = ReferenceBounds(floor, null).GetCentroid();
            Assert.True(centre.Distance(ReferenceBounds(moved, null).GetCentroid().Transform(inverse)) > MatchRadius);
            Assert.True(centre.Distance(ReferenceBounds(moved, inverse).GetCentroid()) < 1e-9);
            Transform3D displacement = Transform3D.GetTranslation(0.01, 0, 0);
            Assert.True(centre.Distance(ReferenceBounds(moved.Select(p => p.Transform(displacement)), inverse).GetCentroid()) > CentreTolerance);
        }

        // The native centre is the centre of the world-axis bounding box, which does not commute with
        // rotation. Transform the actual boundary back first, then measure both solves in the same frame.
        internal static BoundingBox3D ReferenceBounds(IEnumerable<Point3D> points, Transform3D inverse)
        {
            return new BoundingBox3D(points.Select(p => inverse == null ? p : p.Transform(inverse)).ToList());
        }

        [SkippableTheory]
        [MemberData(nameof(Cases))]
        public void Solve3D_RigidMotion_SameRoomsAfterInverseMotion(string fixture, string route, string motion)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange
            string path = Path.Combine(FixturesDirectory, fixture);
            Assert.True(File.Exists(path), "Fixture not found: " + path);
            bool managed = route == "managed";

            // Act
            Snapshot reference = References.GetOrAdd(fixture + "|" + route, key => Snapshot.Solve(path, managed, null, null));
            Snapshot moved = Snapshot.Solve(path, managed, RigidMotion.Forward(motion), RigidMotion.Inverse(motion));

            // Assert
            List<string> differences = Compare(reference, moved);
            output.WriteLine(Summary(fixture, route, motion, reference, moved, differences));
            foreach (string difference in differences)
            {
                output.WriteLine(difference);
            }

            Assert.True(differences.Count == 0, string.Format(CultureInfo.InvariantCulture, "{0} [{1}] {2}: {3}", fixture, route, motion, string.Join("; ", differences)));
        }

        /// <summary>
        /// The same comparison on an optional machine-local model named by <see cref="PrivateFixtureVariable"/>
        /// (default route). Not executed where the variable is unset, which includes hosted CI; the native baseline
        /// lists it as not run by design.
        /// </summary>
        [SkippableTheory]
        [InlineData(RigidMotion.TranslateFar)]
        [InlineData(RigidMotion.RotateZ1)]
        [InlineData(RigidMotion.RotateZ45)]
        [InlineData(RigidMotion.RotateZ90)]
        [InlineData(RigidMotion.RotateZ180)]
        public void Solve3D_MachineLocalModel_SameRoomsAfterInverseMotion(string motion)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            string path = Environment.GetEnvironmentVariable(PrivateFixtureVariable);
            Skip.If(string.IsNullOrWhiteSpace(path) || !File.Exists(path), PrivateFixtureVariable + " does not name a local panels file (machine-local model; not run in CI).");

            // Act
            Snapshot reference = References.GetOrAdd("private|" + path, key => Snapshot.Solve(path, false, null, null));
            Snapshot moved = Snapshot.Solve(path, false, RigidMotion.Forward(motion), RigidMotion.Inverse(motion));

            // Assert
            List<string> differences = Compare(reference, moved);
            output.WriteLine(Summary("machine-local", "default", motion, reference, moved, differences));
            foreach (string difference in differences)
            {
                output.WriteLine(difference);
            }

            Assert.True(differences.Count == 0, string.Join("; ", differences));
        }

        /// <summary>Every way <paramref name="moved"/> differs from <paramref name="reference"/>; empty when invariant.</summary>
        internal static List<string> Compare(Snapshot reference, Snapshot moved)
        {
            List<string> differences = new List<string>();
            if (reference.Cells.Count == 0)
            {
                differences.Add("the solve in place produced no cells");
                return differences;
            }

            if (reference.Cells.Count != moved.Cells.Count)
            {
                differences.Add(string.Format(CultureInfo.InvariantCulture, "rooms {0} vs {1}", reference.Cells.Count, moved.Cells.Count));
            }

            Dictionary<int, int> match = Match(reference, moved);
            HashSet<int> claimed = new HashSet<int>(match.Values);
            for (int i = 0; i < reference.Cells.Count; i++)
            {
                Cell a = reference.Cells[i];
                if (!match.TryGetValue(i, out int j))
                {
                    differences.Add(string.Format(CultureInfo.InvariantCulture, "room at {0} ({1:0.###} m3) lost: no moved room within {2} m", Format(a.Centre), a.Volume, MatchRadius));
                    continue;
                }

                Cell b = moved.Cells[j];
                double shift = a.Centre.Distance(b.Centre);
                if (shift > CentreTolerance)
                {
                    differences.Add(string.Format(CultureInfo.InvariantCulture, "room at {0}: centre moved {1:0.####} m", Format(a.Centre), shift));
                }

                if (a.Bounds != null && b.Bounds != null
                    && (a.Bounds.Min.Distance(b.Bounds.Min) > CentreTolerance || a.Bounds.Max.Distance(b.Bounds.Max) > CentreTolerance))
                {
                    differences.Add(string.Format(CultureInfo.InvariantCulture, "room at {0}: bounds changed from {1} to {2} vs {3} to {4}",
                        Format(a.Centre), Format(a.Bounds.Min), Format(a.Bounds.Max), Format(b.Bounds.Min), Format(b.Bounds.Max)));
                }

                double tolerance = BoundaryTolerance * a.Area;
                if (System.Math.Abs(a.Volume - b.Volume) > tolerance)
                {
                    differences.Add(string.Format(CultureInfo.InvariantCulture, "room at {0}: volume {1:0.###} vs {2:0.###} m3 (|dV| {3:0.####} > {4:0.####})", Format(a.Centre), a.Volume, b.Volume, System.Math.Abs(a.Volume - b.Volume), tolerance));
                }
            }

            for (int j = 0; j < moved.Cells.Count; j++)
            {
                if (!claimed.Contains(j))
                {
                    differences.Add(string.Format(CultureInfo.InvariantCulture, "moved room at {0} ({1:0.###} m3) is new: no room in place within {2} m", Format(moved.Cells[j].Centre), moved.Cells[j].Volume, MatchRadius));
                }
            }

            // Adjacency: compared over matched rooms only (an unmatched room is reported above already).
            Dictionary<int, int> back = match.ToDictionary(x => x.Value, x => x.Key);
            HashSet<string> adjacencyA = new HashSet<string>(reference.Adjacencies.Where(x => match.ContainsKey(x.Item1) && match.ContainsKey(x.Item2)).Select(x => Key(x.Item1, x.Item2)), StringComparer.Ordinal);
            HashSet<string> adjacencyB = new HashSet<string>(moved.Adjacencies.Where(x => back.ContainsKey(x.Item1) && back.ContainsKey(x.Item2)).Select(x => Key(back[x.Item1], back[x.Item2])), StringComparer.Ordinal);
            foreach (string missing in adjacencyA.Except(adjacencyB).OrderBy(x => x, StringComparer.Ordinal))
            {
                differences.Add("shared boundary lost: " + Describe(reference, missing));
            }

            foreach (string extra in adjacencyB.Except(adjacencyA).OrderBy(x => x, StringComparer.Ordinal))
            {
                differences.Add("shared boundary gained: " + Describe(reference, extra));
            }

            return differences;
        }

        /// <summary>Room-to-cell mapping: each reference cell takes the nearest unclaimed moved cell within
        /// <see cref="MatchRadius"/>, nearest pairs first, so the mapping does not depend on cell order.</summary>
        internal static Dictionary<int, int> Match(Snapshot reference, Snapshot moved)
        {
            Dictionary<int, int> match = new Dictionary<int, int>();
            List<Tuple<double, int, int>> pairs = new List<Tuple<double, int, int>>();
            for (int i = 0; i < reference.Cells.Count; i++)
            {
                for (int j = 0; j < moved.Cells.Count; j++)
                {
                    double distance = reference.Cells[i].Centre.Distance(moved.Cells[j].Centre);
                    if (distance <= MatchRadius)
                    {
                        pairs.Add(Tuple.Create(distance, i, j));
                    }
                }
            }

            HashSet<int> claimed = new HashSet<int>();
            foreach (Tuple<double, int, int> pair in pairs.OrderBy(x => x.Item1).ThenBy(x => x.Item2).ThenBy(x => x.Item3))
            {
                if (match.ContainsKey(pair.Item2) || claimed.Contains(pair.Item3))
                {
                    continue;
                }

                match[pair.Item2] = pair.Item3;
                claimed.Add(pair.Item3);
            }

            return match;
        }

        private static string Summary(string fixture, string route, string motion, Snapshot reference, Snapshot moved, List<string> differences)
        {
            Dictionary<int, int> match = Match(reference, moved);
            double worst = 0;
            int changed = 0;
            foreach (KeyValuePair<int, int> pair in match)
            {
                Cell a = reference.Cells[pair.Key];
                Cell b = moved.Cells[pair.Value];
                double dV = System.Math.Abs(a.Volume - b.Volume);
                worst = System.Math.Max(worst, dV);
                if (dV > BoundaryTolerance * a.Area || a.Centre.Distance(b.Centre) > CentreTolerance)
                {
                    changed++;
                }
            }

            return string.Format(CultureInfo.InvariantCulture,
                "INVARIANCE {0} | {1} | {2} | rooms {3} -> {4} | lost {5} new {6} changed {7} | max |dV| {8:0.####} m3 | adjacencies {9} -> {10} | raw {11} -> {12} | {13}",
                fixture, route, motion, reference.Cells.Count, moved.Cells.Count, reference.Cells.Count - match.Count, moved.Cells.Count - match.Count, changed, worst,
                reference.Adjacencies.Count, moved.Adjacencies.Count, reference.RawAdopted, moved.RawAdopted,
                differences.Count == 0 ? "INVARIANT" : differences.Count + " difference(s)");
        }

        private static string Describe(Snapshot snapshot, string key)
        {
            string[] parts = key.Split('|');
            return string.Join(" | ", parts.Select(x => Format(snapshot.Cells[int.Parse(x, CultureInfo.InvariantCulture)].Centre)));
        }

        private static string Key(int a, int b)
        {
            return a < b
                ? a.ToString(CultureInfo.InvariantCulture) + "|" + b.ToString(CultureInfo.InvariantCulture)
                : b.ToString(CultureInfo.InvariantCulture) + "|" + a.ToString(CultureInfo.InvariantCulture);
        }

        private static string Format(Point3D point)
        {
            return point == null ? "-" : string.Format(CultureInfo.InvariantCulture, "({0:0.###},{1:0.###},{2:0.###})", point.X, point.Y, point.Z);
        }

        private static List<Panel> LoadPanels(string path)
        {
            List<Panel> result = new List<Panel>();
            foreach (IJSAMObject sAMObject in SAM.Core.Convert.ToSAM(path) ?? new List<IJSAMObject>())
            {
                switch (sAMObject)
                {
                    case AnalyticalModel analyticalModel:
                        result.AddRange(analyticalModel.GetPanels() ?? new List<Panel>());
                        break;
                    case AdjacencyCluster adjacencyCluster:
                        result.AddRange(adjacencyCluster.GetPanels() ?? new List<Panel>());
                        break;
                    case Panel panel:
                        result.Add(panel);
                        break;
                }
            }

            return result.Where(x => x != null && x.PanelType != PanelType.Air && x.GetFace3D() != null && x.GetFace3D().IsValid()).ToList();
        }

        /// <summary>One room of a solve, in the reference frame.</summary>
        internal sealed class Cell
        {
            public Cell(Point3D centre, double volume, double area, BoundingBox3D bounds = null)
            {
                Bounds = bounds;
                Centre = centre;
                Volume = volume;
                Area = area;
            }

            public BoundingBox3D Bounds { get; }

            public Point3D Centre { get; }

            public double Volume { get; }

            public double Area { get; }
        }

        /// <summary>The rooms and shared boundaries of one solve, taken back to the reference frame.</summary>
        internal sealed class Snapshot
        {
            internal Snapshot(List<Cell> cells, List<Tuple<int, int>> adjacencies, bool rawAdopted)
            {
                Cells = cells;
                Adjacencies = adjacencies;
                RawAdopted = rawAdopted;
            }

            public List<Cell> Cells { get; }

            public List<Tuple<int, int>> Adjacencies { get; }

            public bool RawAdopted { get; }

            /// <summary>Solves the panels of <paramref name="path"/>, moved by <paramref name="forward"/> when given, and
            /// reads the cells and their face adjacencies back through <paramref name="inverse"/>.</summary>
            public static Snapshot Solve(string path, bool managed, Transform3D forward, Transform3D inverse)
            {
                List<Panel> panels = LoadPanels(path);
                Assert.NotEmpty(panels);
                if (forward != null)
                {
                    panels.ForEach(panel => panel.Transform(forward));
                }

                panels.Solve3D(out _, out _, out _, out Solve3DReport report, forceManagedPipeline: managed);
                Assert.NotNull(report);

                // The resolved cell complex is the solver's own final decode: its cells and face adjacencies share one
                // index. Shell areas come from the report's cells when they are the same cells (same index and centre);
                // otherwise the area of a cube of the same volume stands in (a slightly tighter tolerance).
                ResolvedCellComplex complex = report.ResolvedCellComplex;
                Assert.True(complex != null, "Solve3D returned no resolved cell complex; rooms and shared boundaries cannot be read.");
                Dictionary<int, SolverCell> solverCells = (report.Cells ?? new List<SolverCell>()).GroupBy(x => x.Index).ToDictionary(x => x.Key, x => x.First());
                ILookup<int, Face3D> faces = complex.Faces
                    .SelectMany(face => face.OwnerCellIndices.Select(index => new { index, face.Face3D }))
                    .ToLookup(x => x.index, x => x.Face3D);
                List<Cell> cells = new List<Cell>();
                List<Tuple<int, int>> adjacencies = new List<Tuple<int, int>>();
                Dictionary<int, int> position = new Dictionary<int, int>();
                foreach (ResolvedCell resolvedCell in complex.Cells)
                {
                    position[resolvedCell.Index] = cells.Count;
                    List<Point3D> points = faces[resolvedCell.Index]
                        .SelectMany(face => Assert.IsAssignableFrom<ISegmentable3D>(face.GetExternalEdge3D()).GetPoints()).ToList();
                    Assert.NotEmpty(points);
                    BoundingBox3D bounds = ReferenceBounds(points, inverse);
                    double area = 6.0 * System.Math.Pow(System.Math.Max(resolvedCell.Volume, 0.0), 2.0 / 3.0);
                    if (solverCells.TryGetValue(resolvedCell.Index, out SolverCell solverCell) && solverCell.Shell?.Face3Ds != null
                        && solverCell.Center != null && solverCell.Center.Distance(resolvedCell.Centre) < 1e-6)
                    {
                        area = solverCell.Shell.Face3Ds.Sum(x => x.GetArea());
                    }

                    cells.Add(new Cell(bounds.GetCentroid(), resolvedCell.Volume, area, bounds));
                }

                foreach (ResolvedFaceAdjacency adjacency in complex.Adjacencies ?? new List<ResolvedFaceAdjacency>())
                {
                    if (adjacency.CellIndex1 == adjacency.CellIndex2 || !position.TryGetValue(adjacency.CellIndex1, out int a) || !position.TryGetValue(adjacency.CellIndex2, out int b))
                    {
                        continue;
                    }

                    adjacencies.Add(a < b ? Tuple.Create(a, b) : Tuple.Create(b, a));
                }

                return new Snapshot(cells, adjacencies.Distinct().ToList(), report.RawAdopted);
            }
        }
    }
}
