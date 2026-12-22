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
    /// The presentation-independent ranking helper of Stage A (<see cref="TieBreak"/>, SAM-BIM/SAM_OCCT#93): keys compared within
    /// 1e-10 relative, ties broken by position relative to the model centroid, never by floating-point noise or input order.
    /// </summary>
    public class TieBreakTests
    {
        private static Face3D WallX(double x, double y0, double y1, double height = 3.0)
        {
            return TestGeometry.CreatePlanarFace(new Point3D(x, y0, 0), new Point3D(x, y1, 0), new Point3D(x, y1, height), new Point3D(x, y0, height));
        }

        private static SnappedPanel Panel(int index, Face3D face)
        {
            return new SnappedPanel(index, face, 1.0, 0.3, 0.5);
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
        [InlineData(1.0, 1.0 + 1e-14, true)]
        [InlineData(1.0, 1.0 + 1e-11, true)]
        [InlineData(1.0, 1.0 + 1e-9, false)]
        [InlineData(1e7, 1e7 + 1e-4, true)]
        [InlineData(1e7, 1e7 + 1e-2, false)]
        [InlineData(0.0, 1e-300, false)]
        public void Ties_ValuesWithinTheRelativeTolerance_TieOtherwiseDiffer(double a, double b, bool expected)
        {
            // Act
            bool ties = TieBreak.Ties(a, b, TieBreak.AreaTolerance);

            // Assert
            Assert.Equal(expected, ties);
            Assert.Equal(expected, TieBreak.Ties(b, a, TieBreak.AreaTolerance));
        }

        [Fact]
        public void Ties_NaN_NeverTies()
        {
            Assert.False(TieBreak.Ties(double.NaN, double.NaN, 1.0));
        }

        [Fact]
        public void ByAreaDescending_AreasEqualUpToNoise_SameOrderForEveryInputOrder()
        {
            // Arrange: four walls of one design area, one of them larger by floating-point noise (1e-13 m on 5 m), at different
            // distances from the centroid, and a clearly larger fifth wall.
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

            // Assert: the larger wall first, then the tied walls by distance from the centroid (nearest first), whatever the order.
            Assert.All(orders, order => Assert.Equal(orders[0], order));
            Assert.Equal(4, orders[0][0]);
            Assert.Equal(new[] { 2, 1, 0, 3 }, orders[0].Skip(1).ToArray());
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

        [Theory]
        [InlineData(0.0, 0.0, 0.0)]
        [InlineData(1000.0, -250.0, 12.5)]
        [InlineData(123456.789, 98765.4321, 0.0)]
        public void ByAreaDescending_TiedWallsTranslated_SameOrderAsInPlace(double dx, double dy, double dz)
        {
            // Arrange: three congruent walls, positioned asymmetrically, moved together.
            List<SnappedPanel> Build() => new List<SnappedPanel>
            {
                Panel(0, WallX(0 + dx, 0 + dy, 5 + dy)),
                Panel(1, WallX(3 + dx, 0 + dy, 5 + dy)),
                Panel(2, WallX(10 + dx, 0 + dy, 5 + dy)),
            };

            // Act
            List<int> order = TieBreak.ByAreaDescending(Build()).Select(x => x.SourceIndices[0]).ToList();

            // Assert: the same order as in place (nearest to the centroid first).
            Assert.Equal(new[] { 1, 0, 2 }, order);
        }

        [Fact]
        public void Order_EveryKeyTies_FallsBackToTheLowestIndex()
        {
            // Arrange
            List<int> items = new List<int> { 5, 3, 9 };

            // Act
            List<int> ordered = TieBreak.Order(items, new[] { new TieBreak.RankKey<int>(x => 1.0, true, 0.0) }, x => x);

            // Assert
            Assert.Equal(new[] { 3, 5, 9 }, ordered);
        }

        [Fact]
        public void SymmetricMidplane_SwappedArguments_SamePlane()
        {
            // Arrange: two skins 0.1 m apart, facing away from each other, 0.5 degrees out of parallel.
            SnappedPanel a = Panel(0, WallX(4.0, 0, 5));
            double lean = 5 * System.Math.Tan(0.5 * System.Math.PI / 180);
            SnappedPanel b = Panel(1, TestGeometry.CreatePlanarFace(new Point3D(4.1, 0, 0), new Point3D(4.1, 0, 3), new Point3D(4.1 + lean, 5, 3), new Point3D(4.1 + lean, 5, 0)));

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
        public void AreasTie_NoiseTiesRealDifferenceDoesNot()
        {
            SnappedPanel a = Panel(0, WallX(0, 0, 5));
            Assert.True(TieBreak.AreasTie(a, Panel(1, WallX(1, 0, 5 + 1e-13))));
            Assert.False(TieBreak.AreasTie(a, Panel(2, WallX(1, 0, 5 + 1e-8))));
        }
    }
}
