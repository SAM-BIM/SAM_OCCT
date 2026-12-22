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
    /// Wall stacks give the same result in every input order, and the skins of one collapsed wall always move together
    /// (SAM-BIM/SAM_OCCT#93).
    /// </summary>
    public class WallStackOrderTests
    {
        private static SnappedPanel Wall(int index, double y, bool flip = false, double range = 0, double x1 = 6)
        {
            Point3D[] points = { new Point3D(0, y, 0), new Point3D(x1, y, 0), new Point3D(x1, y, 3), new Point3D(0, y, 3) };
            return new SnappedPanel(index, TestGeometry.CreatePlanarFace(flip ? points.Reverse().ToArray() : points), 1.0, 0.3, 0.5, range);
        }

        private static IEnumerable<List<int>> Permutations(List<int> items)
        {
            if (items.Count < 2)
            {
                yield return items;
                yield break;
            }

            foreach (int item in items)
            {
                foreach (List<int> rest in Permutations(items.Where(x => x != item).ToList()))
                {
                    yield return new[] { item }.Concat(rest).ToList();
                }
            }
        }

        /// <summary>The Y of every wall after the clean stage, by its own number, for every input order.</summary>
        private static List<double[]> CleanInEveryOrder(System.Func<List<SnappedPanel>> build, double doubleWallGap = 0)
        {
            List<double[]> results = new List<double[]>();
            foreach (List<int> order in Permutations(Enumerable.Range(0, build().Count).ToList()))
            {
                List<SnappedPanel> panels = build();
                SnapStage.Clean(order.Select(x => panels[x]).ToList(), new ToleranceBudget(), 0.3, 0.3, doubleWallGap: doubleWallGap);
                results.Add(panels.Select(x => System.Math.Round(x.GetBoundingBox().GetCentroid().Y, 6)).ToArray());
            }

            return results;
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(100.0)]
        [InlineData(-100.0)]
        public void Clean_TwoEqualWallsWithAFarPanel_MeetHalfwayInEveryOrder(double farY)
        {
            // Arrange: equal walls 0.35 m apart, a declared gap of 0.4 m, and a disconnected wall that moves the model centroid.
            List<SnappedPanel> Build()
            {
                List<SnappedPanel> panels = new List<SnappedPanel> { Wall(0, 0), Wall(1, 0.35) };
                if (!double.IsNaN(farY))
                {
                    panels.Add(Wall(2, farY));
                }

                return panels;
            }

            // Act
            List<double[]> results = CleanInEveryOrder(Build, 0.4);

            // Assert
            double[] expected = double.IsNaN(farY) ? new[] { 0.175, 0.175 } : new[] { 0.175, 0.175, farY };
            Assert.All(results, x => Assert.Equal(expected, x));
        }

        [Fact]
        public void Clean_NearTiesOfThreeWalls_SameResultInEveryOrder()
        {
            // Arrange: three walls 0.35 m apart whose areas differ by floating-point noise only.
            List<SnappedPanel> Build() => new List<SnappedPanel> { Wall(0, 0), Wall(1, 0.35, x1: 6 + 1e-12), Wall(2, 0.70, x1: 6 - 1e-12) };

            // Act
            List<double[]> results = CleanInEveryOrder(Build, 0.4);

            // Assert
            Assert.All(results, x => Assert.Equal(new[] { 0.35, 0.35, 0.35 }, x));
        }

        [Fact]
        public void Clean_FourWallStackWithACollapsedPair_SameResultInEveryOrder()
        {
            // Arrange: one wall drawn as two skins, and two more walls, each within 0.4 m of the next.
            List<SnappedPanel> Build() => new List<SnappedPanel> { Wall(0, 0), Wall(1, 0.2, flip: true), Wall(2, 0.5), Wall(3, 0.85, flip: true) };

            // Act
            List<double[]> results = CleanInEveryOrder(Build, 0.4);

            // Assert: the pair is one wall in every order. The last wall stays: the common plane of all four would be more than 0.4 m
            // from where the first skin was drawn.
            Assert.All(results, x => Assert.Equal(results[0], x));
            Assert.Equal(results[0][0], results[0][1]);
            Assert.Equal(0.85, results[0][3]);
        }

        [Theory]
        [InlineData(0.40, 0.275, 0.275)] // the third wall is 0.35 m from the collapsed pair: they meet halfway
        [InlineData(0.30, 0.10, 0.45)]   // out of its reach: the pair stays whole where it is
        public void Clean_CollapsedPairAndAThirdWall_ThePairMovesAsOneBody(double range, double pair, double third)
        {
            // Arrange
            List<SnappedPanel> Build() => new List<SnappedPanel> { Wall(0, 0, range: range), Wall(1, 0.20, flip: true, range: range), Wall(2, 0.45, range: range) };

            // Act
            List<double[]> results = CleanInEveryOrder(Build);

            // Assert
            Assert.All(results, x => Assert.Equal(new[] { pair, pair, third }, x));
        }

        [Fact]
        public void Clean_BodyMovedTwice_RecordsEveryMemberOfEachMove()
        {
            // Arrange
            List<SnappedPanel> panels = new List<SnappedPanel> { Wall(0, 0, range: 0.4), Wall(1, 0.20, flip: true, range: 0.4), Wall(2, 0.45, range: 0.4) };
            List<CleanRecord> records = new List<CleanRecord>();

            // Act
            SnapStage.Clean(panels, new ToleranceBudget(), 0.3, 0.3, cleanRecords: records);

            // Assert: both skins of the pair and the third wall are in the record of the move onto the common plane, each with
            // the distance it travelled then.
            List<CleanRecord> moves = records.Where(x => x.Kind == CleanRecordKind.StackConsolidated).OrderBy(x => x.SourceIndex).ToList();
            Assert.Equal(new[] { 0, 1, 2 }, moves.Select(x => x.SourceIndex));
            Assert.All(moves, x => Assert.Equal(0.175, x.DistanceMoved, 6));
        }
    }
}
