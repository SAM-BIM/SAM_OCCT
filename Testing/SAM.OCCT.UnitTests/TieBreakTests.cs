// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary>
    /// The presentation-independent ranking of Stage A (SAM-BIM/SAM_OCCT#93): keys compared within a tolerance, ties broken by
    /// position relative to the model centroid, never by floating-point noise or input order; and the symmetric resolution of
    /// exact ties (opposed collapse midplane, equal-weight snap, cap gap closure, level-frame seeds).
    /// </summary>
    public class TieBreakTests
    {
        private static Face3D Quad(params Point3D[] points) => TestGeometry.CreatePlanarFace(points);

        /// <summary>A vertical wall in the plane x = <paramref name="x"/>, y from y0 to y1, z from 0 to height.</summary>
        private static Face3D WallX(double x, double y0, double y1, double height = 3.0)
        {
            return Quad(new Point3D(x, y0, 0), new Point3D(x, y1, 0), new Point3D(x, y1, height), new Point3D(x, y0, height));
        }

        /// <summary>A horizontal cap at elevation z over the plan rectangle [x0, x1] x [y0, y1].</summary>
        private static Face3D Cap(double x0, double x1, double y0, double y1, double z)
        {
            return Quad(new Point3D(x0, y0, z), new Point3D(x1, y0, z), new Point3D(x1, y1, z), new Point3D(x0, y1, z));
        }

        /// <summary><see cref="Cap"/> turned by <paramref name="degrees"/> about the vertical axis through (1, -12).</summary>
        private static Face3D TurnedCap(double x0, double x1, double y0, double y1, double z, double degrees)
        {
            double angle = degrees * System.Math.PI / 180.0, cos = System.Math.Cos(angle), sin = System.Math.Sin(angle);
            Point3D Turn(double x, double y) => new Point3D(1 + (x - 1) * cos - (y + 12) * sin, -12 + (x - 1) * sin + (y + 12) * cos, z);
            return Quad(Turn(x0, y0), Turn(x1, y0), Turn(x1, y1), Turn(x0, y1));
        }

        private static SnappedPanel Panel(int index, Face3D face, double weight = 1.0, double bucket = 0.3)
        {
            return new SnappedPanel(index, face, weight, bucket, 0.5);
        }

        private static IEnumerable<List<int>> Permutations(int count)
        {
            List<int> identity = Enumerable.Range(0, count).ToList();
            yield return identity;
            yield return Enumerable.Reverse(identity).ToList();
            for (int seed = 1; seed <= 4; seed++)
            {
                System.Random random = new System.Random(seed);
                List<int> shuffled = identity.ToList();
                for (int i = shuffled.Count - 1; i > 0; i--)
                {
                    int j = random.Next(i + 1);
                    (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
                }

                yield return shuffled;
            }
        }

        [Theory]
        [InlineData(18.045720000000003, 18.04572, true)]
        [InlineData(1.0, 1.0 + 5e-7, true)]
        [InlineData(1.0, 1.0 + 2e-6, false)]
        [InlineData(1e7, 1e7 + 1e-3, true)]
        [InlineData(1e7, 1e7 + 1.0, false)]
        public void Ties_ValuesWithinAbsoluteOrRelativeTolerance_TieOtherwiseDiffer(double a, double b, bool expected)
        {
            // Act
            bool ties = TieBreak.Ties(a, b, TieBreak.AreaTolerance);

            // Assert
            Assert.Equal(expected, ties);
            Assert.Equal(expected, TieBreak.Ties(b, a, TieBreak.AreaTolerance));
        }

        [Fact]
        public void ByAreaDescending_AreasEqualUpToNoise_SameOrderForEveryInputOrder()
        {
            // Arrange: four walls of one design area, one of them 1e-13 m2 larger by floating-point noise, at different distances
            // from the centroid, and a clearly larger fifth wall.
            List<SnappedPanel> panels = new List<SnappedPanel>
            {
                Panel(0, WallX(0, 0, 5)),
                Panel(1, WallX(2, 0, 5 + 1e-13)),
                Panel(2, WallX(7, 0, 5)),
                Panel(3, WallX(11, 0, 5)),
                Panel(4, WallX(5, 0, 6)),
            };

            // Act
            List<List<int>> orders = Permutations(panels.Count)
                .Select(p => TieBreak.ByAreaDescending(p.Select(i => panels[i])).Select(x => x.SourceIndices[0]).ToList())
                .ToList();

            // Assert: the larger wall first, then the tied walls by distance from the centroid (farthest first), whatever the order.
            Assert.All(orders, order => Assert.Equal(orders[0], order));
            Assert.Equal(4, orders[0][0]);
            Assert.Equal(new[] { 3, 0, 1, 2 }, orders[0].Skip(1).ToArray());
        }

        [Fact]
        public void ByAreaDescending_DistinctAreas_KeepsTheAreaOrder()
        {
            // Arrange
            List<SnappedPanel> panels = new List<SnappedPanel> { Panel(0, WallX(0, 0, 2)), Panel(1, WallX(1, 0, 4)), Panel(2, WallX(2, 0, 3)) };

            // Act
            List<int> order = TieBreak.ByAreaDescending(panels).Select(x => x.SourceIndices[0]).ToList();

            // Assert
            Assert.Equal(new[] { 1, 2, 0 }, order);
        }

        [Fact]
        public void OrderForSnap_WeightsEqualUpToNoise_SameOrderForEveryInputOrder()
        {
            // Arrange: two walls whose weights differ only in the last bit; the larger wall has the (noise-)lower weight.
            double weight = 0.4109125110244711;
            SnappedPanel large = Panel(0, WallX(0, 0, 4), weight);
            SnappedPanel small = Panel(1, WallX(0.1, 0, 3), System.Math.BitIncrement(weight));

            // Act
            List<SnappedPanel> forward = Panel3DSnapSolver.OrderForSnap(new[] { large, small });
            List<SnappedPanel> reverse = Panel3DSnapSolver.OrderForSnap(new[] { small, large });

            // Assert: equal weights, so the larger area ranks first in both orders.
            Assert.Same(large, forward[0]);
            Assert.Same(large, reverse[0]);
        }

        [Fact]
        public void Snap_CandidateHeavierOnlyByNoise_StillSnapsInEveryOrder()
        {
            // Arrange: as above; the noise-heavier wall sorts second and used to be refused as "heavier than its backer".
            double weight = 0.4109125110244711;
            foreach (bool reversed in new[] { false, true })
            {
                SnappedPanel large = Panel(0, WallX(0, 0, 4), weight, 0.3);
                SnappedPanel small = Panel(1, WallX(0.1, 0, 3), System.Math.BitIncrement(weight), 0.3);
                List<SnappedPanel> panels = reversed ? new List<SnappedPanel> { small, large } : new List<SnappedPanel> { large, small };

                // Act
                bool changed = Panel3DSnapSolver.Snap(panels, 5 * System.Math.PI / 180, 5 * System.Math.PI / 180, 1e-6, 20 * System.Math.PI / 180, 0.3);

                // Assert: equal weights, so both moved to the midplane x = 0.05.
                Assert.True(changed);
                Assert.All(BoundaryXs(large).Concat(BoundaryXs(small)), x => Assert.Equal(0.05, x, 9));
            }
        }

        [Fact]
        public void SymmetricMidplane_SwappedArguments_SamePlane()
        {
            // Arrange: two skins 0.1 m apart, facing away from each other, 0.5 degrees out of parallel.
            SnappedPanel a = Panel(0, WallX(4.0, 0, 5));
            Face3D tilted = Quad(new Point3D(4.1, 0, 0), new Point3D(4.1, 0, 3), new Point3D(4.1 + (5 * System.Math.Tan(0.5 * System.Math.PI / 180)), 5, 3), new Point3D(4.1 + (5 * System.Math.Tan(0.5 * System.Math.PI / 180)), 5, 0));
            SnappedPanel b = Panel(1, tilted);

            // Act
            Plane ab = TieBreak.SymmetricMidplane(a, b);
            Plane ba = TieBreak.SymmetricMidplane(b, a);

            // Assert: the same plane (the normal may point either way), through the midpoint of the two centroids.
            Assert.Equal(1.0, System.Math.Abs(ab.Normal.Unit.DotProduct(ba.Normal.Unit)), 12);
            Assert.Equal(0.0, ab.Distance(ba.Origin), 12);
            Assert.Equal(0.0, ba.Distance(ab.Origin), 12);
            Assert.InRange(ab.Origin.X, 4.05, 4.08);
        }

        [Fact]
        public void SnapOpposedPartitions_CongruentSkinsInEveryOrder_CollapseOntoTheSameMidplane()
        {
            foreach (bool reversed in new[] { false, true })
            {
                // Arrange: two congruent anti-parallel skins of one partition, x = 4.0 and x = 4.1.
                SnappedPanel first = Panel(0, WallX(4.0, 0, 5));
                SnappedPanel second = Panel(1, Quad(new Point3D(4.1, 0, 0), new Point3D(4.1, 0, 3), new Point3D(4.1, 5, 3), new Point3D(4.1, 5, 0)));
                List<SnappedPanel> panels = reversed ? new List<SnappedPanel> { second, first } : new List<SnappedPanel> { first, second };
                List<CleanRecord> records = new List<CleanRecord>();

                // Act
                Panel3DSnapSolver.SnapOpposedPartitions(panels, 5 * System.Math.PI / 180, 1e-6, null, records);

                // Assert: both on x = 4.05, one record, each skin moved half the separation.
                Assert.All(BoundaryXs(first).Concat(BoundaryXs(second)), x => Assert.Equal(4.05, x, 9));
                CleanRecord record = Assert.Single(records);
                Assert.Equal(CleanRecordKind.OpposedCollapsed, record.Kind);
                Assert.Equal(0.05, record.DistanceMoved, 9);
            }
        }

        [Fact]
        public void CloseCapGapsAtWalls_PartitionInGapBetweenTwoFloors_BothFacingEdgesCloseInEveryOrder()
        {
            foreach (List<int> order in Permutations(3))
            {
                // Arrange: floors of two rooms end 0.05 m either side of the snapped partition at x = 4.0.
                SnappedPanel west = Panel(0, Cap(0, 3.95, 0, 5, 0));
                SnappedPanel east = Panel(1, Cap(4.05, 8, 0, 5, 0));
                SnappedPanel wall = Panel(2, WallX(4.0, 0, 5));
                SnappedPanel[] all = { west, east, wall };

                // Act
                int moved = Panel3DSnapSolver.CloseCapGapsAtWalls(order.Select(i => all[i]).ToList(), 5 * System.Math.PI / 180, 1e-6);

                // Assert
                Assert.Equal(2, moved);
                Assert.Equal(4.0, west.GetBoundingBox().Max.X, 9);
                Assert.Equal(4.0, east.GetBoundingBox().Min.X, 9);
                Assert.Equal(0.0, west.GetBoundingBox().Min.X, 9);
                Assert.Equal(8.0, east.GetBoundingBox().Max.X, 9);
            }
        }

        [Theory]
        [InlineData("one side only")]
        [InlineData("gap wider than a wall")]
        [InlineData("other level")]
        [InlineData("already covered")]
        public void CloseCapGapsAtWalls_NotAPartitionGap_NothingMoves(string situation)
        {
            // Arrange
            List<SnappedPanel> panels = new List<SnappedPanel>();
            switch (situation)
            {
                case "one side only": // an external wall beside one floor
                    panels.Add(Panel(0, Cap(0, 3.95, 0, 5, 0)));
                    panels.Add(Panel(1, Cap(-6, -2, 0, 5, 0)));
                    break;
                case "gap wider than a wall": // a shaft: 0.2 m each side
                    panels.Add(Panel(0, Cap(0, 3.8, 0, 5, 0)));
                    panels.Add(Panel(1, Cap(4.2, 8, 0, 5, 0)));
                    break;
                case "other level": // the second cap is a storey up, beyond the vertical reach of either wall end
                    panels.Add(Panel(0, Cap(0, 3.95, 0, 5, 0)));
                    panels.Add(Panel(1, Cap(4.05, 8, 0, 5, 1.5)));
                    break;
                case "already covered": // one floor runs under the wall
                    panels.Add(Panel(0, Cap(0, 4.5, 0, 5, 0)));
                    panels.Add(Panel(1, Cap(4.05, 8, 0, 5, 0)));
                    break;
            }

            panels.Add(Panel(2, WallX(4.0, 0, 5)));
            List<string> before = panels.Select(x => Describe(x.GetBoundingBox())).ToList();

            // Act
            int moved = Panel3DSnapSolver.CloseCapGapsAtWalls(panels, 5 * System.Math.PI / 180, 1e-6);

            // Assert
            Assert.Equal(0, moved);
            Assert.Equal(before, panels.Select(x => Describe(x.GetBoundingBox())).ToList());
        }

        [Fact]
        public void LevelFrameCluster_EqualAreaCapsDifferingOnlyByNoise_SeedIsTheLowerCapInEveryOrder()
        {
            // Arrange: two skins of one slab 0.1 m apart, the upper one larger by 1e-12 m2 (floating-point noise).
            Face3D lower = Cap(0, 5, 0, 4, 12.24);
            Face3D upper = Cap(0, 5 + 2.5e-13, 0, 4, 12.34);

            // Act
            LevelFrame forward = Assert.Single(LevelFrame.Cluster(new List<Face3D> { lower, upper }));
            LevelFrame reverse = Assert.Single(LevelFrame.Cluster(new List<Face3D> { upper, lower }));

            // Assert: the tie is broken by elevation, not by the noise.
            Assert.Equal(12.24, forward.Elevation, 9);
            Assert.Equal(12.24, reverse.Elevation, 9);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(1.0)]
        [InlineData(17.0)]
        [InlineData(45.0)]
        [InlineData(90.0)]
        public void InPlaneOverlapRatio_CapsTurnedAboutZ_SameRatioAsInPlace(double degrees)
        {
            // Arrange: two overlapping horizontal caps, turned together about a vertical axis.
            SnappedPanel a = Panel(0, TurnedCap(0, 6, 0, 2, 3, degrees));
            SnappedPanel b = Panel(1, TurnedCap(1, 5, 0.5, 3, 3.1, degrees));
            SnappedPanel a0 = Panel(0, Cap(0, 6, 0, 2, 3));
            SnappedPanel b0 = Panel(1, Cap(1, 5, 0.5, 3, 3.1));

            // Act + Assert
            Assert.Equal(a0.InPlaneOverlapRatio(b0), a.InPlaneOverlapRatio(b), 9);
            Assert.Equal(a0.InPlaneOverlapRatioVsSmaller(b0), a.InPlaneOverlapRatioVsSmaller(b), 9);
            Assert.Equal(6.0 / 12.0, a.InPlaneOverlapRatio(b), 9);
        }

        private static IEnumerable<double> BoundaryXs(SnappedPanel panel)
        {
            return ((ISegmentable3D)panel.Face3D.GetExternalEdge3D()).GetPoints().Select(p => p.X);
        }

        private static string Describe(BoundingBox3D box)
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.######},{1:0.######},{2:0.######}|{3:0.######},{4:0.######},{5:0.######}", box.Min.X, box.Min.Y, box.Min.Z, box.Max.X, box.Max.Y, box.Max.Z);
        }
    }
}
