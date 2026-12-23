// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical.OCCT.Solver;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary><see cref="DrawnVolumeCapture"/>: a side of a cavity that partitions divide into several faces is judged as one side. The
    /// cavity is 0.15 m wide, 6 m long and 3 m high.</summary>
    public class DrawnVolumeSideTests
    {
        private const double Width = 0.15;

        private static readonly Func<double, double, double, Point3D> InPlace = (x, y, z) => new Point3D(x, y, z);

        private static readonly double[] Whole = { 0, 6 }, Halves = { 0, 3, 6 }, Thirds = { 0, 2, 4, 6 }, Quarters = { 0, 1.5, 3, 4.5, 6 }, Unequal = { 0, 0.1, 0.5, 4.1, 5.9, 6 },
            Many = Enumerable.Range(0, 41).Select(i => 0.15 * i).ToArray();

        private static double[] Cuts(string name)
        {
            return name == nameof(Halves) ? Halves : name == nameof(Thirds) ? Thirds : name == nameof(Quarters) ? Quarters : name == nameof(Unequal) ? Unequal : name == nameof(Many) ? Many : Whole;
        }

        private static Face3D Face(Func<double, double, double, Point3D> pose, params double[] c)
        {
            return new Face3D(new Polygon3D(Enumerable.Range(0, c.Length / 3).Select(i => pose(c[3 * i], c[3 * i + 1], c[3 * i + 2])).ToList()));
        }

        private static Face3D Wall(Func<double, double, double, Point3D> pose, double x, double y0, double y1, double z0 = 0, double z1 = 3)
        {
            return Face(pose, x, y0, z0, x, y1, z0, x, y1, z1, x, y0, z1);
        }

        private static List<Face3D> Walls(Func<double, double, double, Point3D> pose, double x, double[] cuts)
        {
            return Enumerable.Range(0, cuts.Length - 1).Select(i => Wall(pose, x, cuts[i], cuts[i + 1])).ToList();
        }

        private static List<Face3D> EndsAndCaps(Func<double, double, double, Point3D> pose)
        {
            return new List<Face3D>
            {
                Face(pose, 0, 0, 0, Width, 0, 0, Width, 0, 3, 0, 0, 3),
                Face(pose, 0, 6, 0, Width, 6, 0, Width, 6, 3, 0, 6, 3),
                Face(pose, 0, 0, 0, Width, 0, 0, Width, 6, 0, 0, 6, 0),
                Face(pose, 0, 0, 3, Width, 0, 3, Width, 6, 3, 0, 6, 3)
            };
        }

        /// <summary>The evidence for a cell whose faces are also the input faces.</summary>
        /// <param name="clean">The faces after Stage A with their sources; the input faces when null.</param>
        private static CaptureEvidence Evidence(double volume, List<Face3D> drawn, Func<int, double> bucket, params (Face3D Face3D, IEnumerable<int> Sources)[] clean)
        {
            if (clean.Length == 0)
            {
                clean = drawn.Select((x, i) => (x, (IEnumerable<int>)new[] { i })).ToArray();
            }

            return DrawnVolumeCapture.Evidence(new SolverCell(0, volume, null, new Shell(drawn)), drawn, drawn.Select((x, i) => bucket(i)).ToList(), clean.Select(x => x.Face3D).ToList(),
                clean.Select(x => x.Sources?.ToList()).ToList(), 0.01);
        }

        [Theory]
        [InlineData(nameof(Whole), nameof(Whole))]
        [InlineData(nameof(Whole), nameof(Halves))]
        [InlineData(nameof(Whole), nameof(Thirds))]
        [InlineData(nameof(Thirds), nameof(Whole))]
        [InlineData(nameof(Whole), nameof(Quarters))]
        [InlineData(nameof(Thirds), nameof(Quarters))]
        [InlineData(nameof(Unequal), nameof(Whole))]
        [InlineData(nameof(Halves), nameof(Unequal))]
        [InlineData(nameof(Many), nameof(Many))]
        public void Evidence_SidesDividedByPartitions_IsThatOfUndividedSides(string west, string east)
        {
            // Arrange: in place; turned and tilted; and far from the origin
            Func<double, double, double, Point3D>[] poses =
            {
                InPlace,
                (x, y, z) => new Point3D(0.8 * x - 0.6 * y, 0.8 * (0.6 * x + 0.8 * y) - 0.6 * z, 0.6 * (0.6 * x + 0.8 * y) + 0.8 * z),
                (x, y, z) => new Point3D(512345.6 + 0.8 * x - 0.6 * y, 187654.3 + 0.6 * x + 0.8 * y, 95.4 + z)
            };

            foreach (Func<double, double, double, Point3D> pose in poses)
            {
                foreach (bool reversed in new[] { false, true })
                {
                    List<Face3D> walls = Walls(pose, 0, Cuts(west)).Concat(Walls(pose, Width, Cuts(east))).ToList();
                    List<Face3D> drawn = walls.Concat(EndsAndCaps(pose)).ToList();
                    IEnumerable<int> sources = Enumerable.Range(0, walls.Count);
                    if (reversed)
                    {
                        drawn.Reverse();
                        sources = sources.Select(i => drawn.Count - 1 - i);
                    }

                    // Act
                    CaptureEvidence joined = Evidence(2.7, drawn, i => 0.2, (Wall(pose, Width, 0, 6), sources));
                    CaptureEvidence apart = Evidence(2.7, drawn, i => 0.2);
                    CaptureEvidence outOfReach = Evidence(2.7, drawn, i => 0.1);

                    // Assert
                    Assert.Equal(CaptureEvidence.Consolidated, joined);
                    Assert.Equal(CaptureEvidence.WithinReach, apart);
                    Assert.Equal(CaptureEvidence.None, outOfReach);
                }
            }
        }

        [Theory]
        [InlineData(0.0005)]
        [InlineData(0.002)]
        [InlineData(0.009)]
        public void Evidence_PartOfASideDrawnOutOfLine_IsStillOneSide(double step)
        {
            // Arrange: the middle third of the east wall is drawn a few millimetres off, less than the sewing tolerance
            List<Face3D> drawn = new List<Face3D> { Wall(InPlace, 0, 0, 6), Wall(InPlace, Width, 0, 2), Wall(InPlace, Width + step, 2, 4), Wall(InPlace, Width, 4, 6) };
            drawn.AddRange(EndsAndCaps(InPlace));

            // Act and Assert
            Assert.Equal(CaptureEvidence.Consolidated, Evidence(2.7, drawn, i => 0.2, (Wall(InPlace, 0, 0, 6), new[] { 0, 1, 2, 3 })));
            Assert.Equal(CaptureEvidence.WithinReach, Evidence(2.7, drawn, i => 0.2));
        }

        [Fact]
        public void Evidence_CellThinnerThanTheSewingTolerance_KeepsItsTwoSidesApart()
        {
            // Arrange: 8 mm wide, and both sides in thirds. The faces opposite each other are not steps of one side.
            Func<double, double, double, Point3D> thin = (x, y, z) => new Point3D(x * 0.008 / Width, y, z);
            List<Face3D> drawn = Walls(thin, 0, Thirds).Concat(Walls(thin, Width, Thirds)).Concat(EndsAndCaps(thin)).ToList();

            // Act and Assert
            Assert.Equal(CaptureEvidence.WithinReach, Evidence(0.144, drawn, i => 0.2));
        }

        [Theory]
        [InlineData(4.5, (int)CaptureEvidence.WithinReach)] // three quarters of the side
        [InlineData(3.0, (int)CaptureEvidence.None)]        // half of it
        public void Evidence_LargeBucketOnPartOfASide_CountsByArea(double length, int expected)
        {
            // Arrange: only the first of the unequal parts of the east wall reaches
            double[] cuts = { 0, length, length + 0.5, length + 1, 6 };
            List<Face3D> drawn = Walls(InPlace, Width, cuts).Concat(Walls(InPlace, 0, Whole)).Concat(EndsAndCaps(InPlace)).ToList();

            // Act and Assert
            Assert.Equal((CaptureEvidence)expected, Evidence(2.7, drawn, i => i == 0 || i == 4 ? 0.2 : 0.1));
        }

        [Fact]
        public void Evidence_LargeBucketsOnOneDividedSideOnly_IsNoEvidence()
        {
            // Arrange
            List<Face3D> drawn = Walls(InPlace, 0, Thirds).Concat(Walls(InPlace, Width, Thirds)).Concat(EndsAndCaps(InPlace)).ToList();

            // Act and Assert
            Assert.Equal(CaptureEvidence.None, Evidence(2.7, drawn, i => i < 3 ? 1 : 0.1));
        }

        [Fact]
        public void Evidence_OnlyOnePartOfADividedSideJoined_IsNotConsolidated()
        {
            // Arrange: Stage A moved the first third of the east wall onto the west wall and left the rest
            List<Face3D> drawn = Walls(InPlace, 0, Whole).Concat(Walls(InPlace, Width, Thirds)).Concat(EndsAndCaps(InPlace)).ToList();
            (Face3D, IEnumerable<int>)[] clean = { (Wall(InPlace, 0, 0, 6), new[] { 0, 1 }), (Wall(InPlace, Width, 2, 6), new[] { 2, 3 }) };

            // Act and Assert
            Assert.Equal(CaptureEvidence.None, Evidence(2.7, drawn, i => 0.1, clean));
        }

        [Fact]
        public void Evidence_DividedSidesStillWhereTheyWereDrawn_IsNotConsolidated()
        {
            // Arrange: a full face with all sources between the sides, but every drawn part is still there
            List<Face3D> drawn = Walls(InPlace, 0, Thirds).Concat(Walls(InPlace, Width, Quarters)).Concat(EndsAndCaps(InPlace)).ToList();
            List<(Face3D, IEnumerable<int>)> clean = drawn.Select((x, i) => (x, (IEnumerable<int>)new[] { i })).ToList();
            clean.Add((Wall(InPlace, 0.07, 0, 6), Enumerable.Range(0, 7)));

            // Act and Assert
            Assert.Equal(CaptureEvidence.None, Evidence(2.7, drawn, i => 0.1, clean.ToArray()));
        }

        [Theory]
        [InlineData(0.0, 0.1, (int)CaptureEvidence.Consolidated)] // each part is joined, on planes that are not in line
        [InlineData(0.0, null, (int)CaptureEvidence.None)]        // the other half is still open
        public void Evidence_PartsOfASideOnDifferentPlanes_AreJudgedPlaceByPlace(double first, double? second, int expected)
        {
            // Arrange
            List<Face3D> drawn = Walls(InPlace, 0, Halves).Concat(Walls(InPlace, Width, Halves)).Concat(EndsAndCaps(InPlace)).ToList();
            List<(Face3D, IEnumerable<int>)> clean = new List<(Face3D, IEnumerable<int>)> { (Wall(InPlace, first, 0, 3), new[] { 0, 2 }) };
            clean.AddRange(second == null ? new (Face3D, IEnumerable<int>)[] { (drawn[1], new[] { 1 }), (drawn[3], new[] { 3 }) } : new (Face3D, IEnumerable<int>)[] { (Wall(InPlace, second.Value, 3, 6), new[] { 1, 3 }) });

            // Act and Assert
            Assert.Equal((CaptureEvidence)expected, Evidence(2.7, drawn, i => 0.1, clean.ToArray()));
        }

        [Fact]
        public void Evidence_JoinedFaceWithGuessedSources_IsNotUsedForDividedSides()
        {
            // Arrange
            List<Face3D> drawn = Walls(InPlace, 0, Thirds).Concat(Walls(InPlace, Width, Thirds)).Concat(EndsAndCaps(InPlace)).ToList();

            // Act and Assert
            Assert.Equal(CaptureEvidence.None, Evidence(2.7, drawn, i => 0.1, (Wall(InPlace, Width, 0, 6), null)));
        }

        [Fact]
        public void Evidence_WallsInOnePlaneThatDoNotMeet_AreNotOneSide()
        {
            // Arrange: two bays of 3 x 1 m open to a 0.1 m passage behind them, 9 m long. The fronts of the bays are in one plane, 3 m
            // apart. Together they would enclose most of the volume with the back wall, each alone does not.
            (double X, double Y)[] plan = { (0, 0), (3, 0), (3, 1), (6, 1), (6, 0), (9, 0), (9, 1.1), (0, 1.1) };
            List<Face3D> drawn = plan.Select((p, i) => (A: p, B: plan[(i + 1) % plan.Length])).Select(e => Face(InPlace, e.A.X, e.A.Y, 0, e.B.X, e.B.Y, 0, e.B.X, e.B.Y, 3, e.A.X, e.A.Y, 3)).ToList();
            drawn.Add(Face(InPlace, plan.SelectMany(p => new[] { p.X, p.Y, 0 }).ToArray()));
            drawn.Add(Face(InPlace, plan.SelectMany(p => new[] { p.X, p.Y, 3 }).ToArray()));

            // Act and Assert
            Assert.Equal(CaptureEvidence.None, Evidence(20.7, drawn, i => 1.2));
        }

        [Fact]
        public void Evidence_WallsThatMeetInACornerOnly_AreNotOneSide()
        {
            // Arrange: two of the four quarters of the west side, diagonal to each other. The rest of that side is not given.
            List<Face3D> drawn = new List<Face3D> { Wall(InPlace, 0, 0, 3, 0, 1.5), Wall(InPlace, 0, 3, 6, 1.5, 3), Wall(InPlace, Width, 0, 6) };

            // Act and Assert: together they are half of the side, which would be enough
            Assert.Equal(CaptureEvidence.None, Evidence(2.6, drawn, i => 0.2));
        }

        [Fact]
        public void Evidence_ParallelWallsThatBarelyFaceEachOther_AreNotFacingSides()
        {
            // Arrange: a Z-shaped cavity. The outer walls are large enough together with their distance, but only 0.2 m of them face.
            (double X, double Y)[] plan = { (0, 0), (0.15, 0), (0.15, 2.9), (0.3, 2.9), (0.3, 6), (0.15, 6), (0.15, 3.1), (0, 3.1) };
            List<Face3D> drawn = plan.Select((p, i) => (A: p, B: plan[(i + 1) % plan.Length])).Select(e => Face(InPlace, e.A.X, e.A.Y, 0, e.B.X, e.B.Y, 0, e.B.X, e.B.Y, 3, e.A.X, e.A.Y, 3)).ToList();

            // Act and Assert
            Assert.Equal(CaptureEvidence.None, Evidence(2.79, drawn, i => 0.35));
        }

        [Fact]
        public void Evidence_FacesThatOverlap_CountOnce()
        {
            // Arrange: the west side is 2 m long and given three times. Its real area does not enclose half of the volume.
            List<Face3D> drawn = new List<Face3D> { Wall(InPlace, 0, 0, 2), Wall(InPlace, 0, 0, 2), Wall(InPlace, 0, 0, 2), Wall(InPlace, Width, 0, 6) };

            // Act and Assert
            Assert.Equal(CaptureEvidence.None, Evidence(2.7, drawn, i => 0.2));
        }

        [Theory]
        [InlineData(true, (int)CaptureEvidence.WithinReach)]
        [InlineData(false, (int)CaptureEvidence.None)]
        public void Evidence_OpeningInASide_IsPartOfItOnlyWhenAFaceFillsIt(bool filled, int expected)
        {
            // Arrange: the west wall has a 4 x 2.4 m opening, and two faces fill it or not
            Polygon3D Loop(Face3D face3D) => (Polygon3D)face3D.GetExternalEdge3D();
            Face3D west = Face3D.Create(new IClosedPlanar3D[] { Loop(Wall(InPlace, 0, 0, 6)), Loop(Wall(InPlace, 0, 1, 5, 0.3, 2.7)) });
            Assert.Equal(8.4, west.GetArea(), 6);
            List<Face3D> drawn = new List<Face3D> { west, Wall(InPlace, Width, 0, 6) };
            if (filled)
            {
                drawn.Add(Wall(InPlace, 0, 1, 3, 0.3, 2.7));
                drawn.Add(Wall(InPlace, 0, 3, 5, 0.3, 2.7));
            }

            // Act and Assert
            Assert.Equal((CaptureEvidence)expected, Evidence(2.7, drawn, i => 0.2));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Evidence_ConcaveSide_IsTheSameWholeAndDivided(bool divided)
        {
            // Arrange: both sides without their upper corner (3 x 1.5 m). A clean face over the missing corner only is no join.
            List<Face3D> drawn = new List<Face3D>();
            foreach (double x in new[] { 0, Width })
            {
                drawn.AddRange(divided ? new[] { Wall(InPlace, x, 0, 3, 0, 3), Wall(InPlace, x, 3, 4, 0, 1.5), Wall(InPlace, x, 4, 6, 0, 1.5) }
                    : new[] { Face(InPlace, x, 0, 0, x, 6, 0, x, 6, 1.5, x, 3, 1.5, x, 3, 3, x, 0, 3) });
            }

            int[] sources = Enumerable.Range(0, drawn.Count).ToArray();

            // Act and Assert
            Assert.Equal(CaptureEvidence.WithinReach, Evidence(2.025, drawn, i => 0.2));
            Assert.Equal(CaptureEvidence.Consolidated, Evidence(2.025, drawn, i => 0.2, (Wall(InPlace, Width, 0, 6), sources)));
            Assert.Equal(CaptureEvidence.WithinReach, Evidence(2.025, drawn, i => 0.2, (Wall(InPlace, Width, 3, 6), sources)));
        }

        /// <summary>A 72 m3 room, the cavity and a 72 m3 room. Partitions divide the sides of the cavity.</summary>
        [Theory]
        [InlineData(0.15, false, DiagnosticCode.DrawnVolumeConsolidated)] // Stage A joined the sides of the cavity
        [InlineData(4, true, DiagnosticCode.DrawnVolumesMerged)]          // a wall between two rooms is gone
        public void Compare_VolumeWithDividedSidesGone_TellsACavityFromARoom(double width, bool isRoom, DiagnosticCode code)
        {
            // Arrange
            Func<double, double, double, Point3D> pose = (x, y, z) => new Point3D(x * width / Width, y, z);
            List<Face3D> second = Walls(pose, 0, Thirds).Concat(Walls(pose, Width, Quarters)).Concat(EndsAndCaps(pose)).ToList();
            SolverCell Room(double x0, double x1) => new SolverCell(0, (x1 - x0) * 18, null, new Shell(new List<Face3D>
            {
                Wall(InPlace, x0, 0, 6), Wall(InPlace, x1, 0, 6), Face(InPlace, x0, 0, 0, x1, 0, 0, x1, 0, 3, x0, 0, 3), Face(InPlace, x0, 6, 0, x1, 6, 0, x1, 6, 3, x0, 6, 3),
                Face(InPlace, x0, 0, 0, x1, 0, 0, x1, 6, 0, x0, 6, 0), Face(InPlace, x0, 0, 3, x1, 0, 3, x1, 6, 3, x0, 6, 3)
            }));
            SolverCell[] drawn = { Room(-4, 0), new SolverCell(1, width * 18, null, new Shell(second)) };
            List<Face3D> clean = isRoom ? second.Skip(3).ToList() : new List<Face3D> { Wall(InPlace, Width, 0, 6) };
            List<List<int>> sources = isRoom ? Enumerable.Range(3, second.Count - 3).Select(i => new List<int> { i }).ToList() : new List<List<int>> { Enumerable.Range(0, 7).ToList() };

            // Act
            SolverDiagnostics diagnostics = new SolverDiagnostics();
            DrawnVolumeCheck.Report(DrawnVolumeCheck.Compare(drawn, new[] { Room(-4, width) }, 0.05,
                x => x.Index == 0 ? CaptureEvidence.None : DrawnVolumeCapture.Evidence(x, second, second.ConvertAll(y => 0.2), clean, sources, 0.01)), diagnostics);

            // Assert
            Assert.Equal(code, Assert.Single(diagnostics.All).Code);
        }

        [Fact]
        public void Evidence_HundredsOfFacesPerSide_IsFoundInReasonableTime()
        {
            // Arrange: 20 x 20 faces on each side
            List<Face3D> drawn = new[] { 0, Width }.SelectMany(x => Enumerable.Range(0, 400).Select(i => Wall(InPlace, x, 0.3 * (i % 20), 0.3 * (i % 20 + 1), 0.15 * (i / 20), 0.15 * (i / 20 + 1)))).ToList();
            drawn.AddRange(EndsAndCaps(InPlace));
            System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();

            // Act
            CaptureEvidence apart = Evidence(2.7, drawn, i => 0.2);
            CaptureEvidence joined = Evidence(2.7, drawn, i => 0.2, (Wall(InPlace, Width, 0, 6), Enumerable.Range(0, 800)));

            // Assert: about 0.1 s; the limit is wide because build machines are busy
            Assert.Equal(CaptureEvidence.WithinReach, apart);
            Assert.Equal(CaptureEvidence.Consolidated, joined);
            Assert.True(stopwatch.Elapsed.TotalSeconds < 10, stopwatch.Elapsed.ToString());
        }
    }
}
