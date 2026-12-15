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
    /// Step X of SAM-BIM/SAM_OCCT#93, OD-5 (accepted by the owner on 15 December 2026): the cap overlap gates
    /// (<see cref="SnappedPanel.OverlapsInPlane"/>, <see cref="SnappedPanel.InPlaneOverlapRatio"/>,
    /// <see cref="SnappedPanel.InPlaneOverlapRatioVsSmaller"/>) read the exact overlap area of the two footprints, holes honoured,
    /// projected onto the pair's bisecting plane. Walls keep the #103/#104 footprint boxes.
    /// </summary>
    public class ExactCapOverlapTests
    {
        private static Face3D Quad(params Point3D[] points) => TestGeometry.CreatePlanarFace(points);

        /// <summary>Points (x, y) at elevation z turned by <paramref name="degrees"/> about the vertical axis through (1, -12) and
        /// moved by (dx, dy, dz).</summary>
        private static Point3D[] Place(double degrees, double dx, double dy, double dz, double z, params (double X, double Y)[] points)
        {
            double angle = degrees * System.Math.PI / 180.0, cos = System.Math.Cos(angle), sin = System.Math.Sin(angle);
            return points.Select(p => new Point3D(dx + 1 + ((p.X - 1) * cos) - ((p.Y + 12) * sin), dy - 12 + ((p.X - 1) * sin) + ((p.Y + 12) * cos), dz + z)).ToArray();
        }

        private static SnappedPanel Panel(int index, Face3D face)
        {
            return new SnappedPanel(index, face, 1.0, 0.3, 0.5);
        }

        public static IEnumerable<object[]> Presentations()
        {
            yield return new object[] { 0.0, 0.0, 0.0, 0.0 };
            yield return new object[] { 17.0, 0.0, 0.0, 0.0 };
            yield return new object[] { 45.0, 0.0, 0.0, 0.0 };
            yield return new object[] { 90.0, 0.0, 0.0, 0.0 };
            yield return new object[] { 0.0, 1234.5, -678.9, 12.0 };
            yield return new object[] { 30.0, -50000.25, 25000.75, 0.0 };
        }

        [Theory]
        [MemberData(nameof(Presentations))]
        public void InPlaneOverlapRatio_CapInsideTheNotchOfAnL_NoOverlapInEveryPresentation(double degrees, double dx, double dy, double dz)
        {
            // Arrange: an L-shaped cap (6 x 6 with the 3 x 3 north-east quarter cut away) and a 2.5 x 2.5 cap inside the notch,
            // 0.1 m above. Their boxes overlap in every frame of #104 (all edges orthogonal), but the footprints do not.
            SnappedPanel l = Panel(0, Quad(Place(degrees, dx, dy, dz, 3.0, (0, 0), (6, 0), (6, 3), (3, 3), (3, 6), (0, 6))));
            SnappedPanel square = Panel(1, Quad(Place(degrees, dx, dy, dz, 3.1, (3.25, 3.25), (5.75, 3.25), (5.75, 5.75), (3.25, 5.75))));

            // Act + Assert: both orders.
            foreach ((SnappedPanel first, SnappedPanel second) in new[] { (l, square), (square, l) })
            {
                Assert.False(first.OverlapsInPlane(second, 1e-6));
                Assert.Equal(0.0, first.InPlaneOverlapRatio(second));
                Assert.Equal(0.0, first.InPlaneOverlapRatioVsSmaller(second));
            }
        }

        [Theory]
        [MemberData(nameof(Presentations))]
        public void InPlaneOverlapRatio_CapOverHoleOfAnother_HoleIsHonouredInEveryPresentation(double degrees, double dx, double dy, double dz)
        {
            // Arrange: a 10 x 10 cap with a 4 x 4 hole (84 m2) and a full 10 x 10 cap 0.1 m above it.
            List<IClosedPlanar3D> loops = new List<IClosedPlanar3D>
            {
                new Polygon3D(Place(degrees, dx, dy, dz, 3.0, (0, 0), (10, 0), (10, 10), (0, 10)).ToList()),
                new Polygon3D(Place(degrees, dx, dy, dz, 3.0, (3, 3), (7, 3), (7, 7), (3, 7)).ToList()),
            };
            Face3D holed = Face3D.Create(loops);
            Assert.Single(holed.GetInternalEdge3Ds());
            SnappedPanel a = Panel(0, holed);
            SnappedPanel b = Panel(1, Quad(Place(degrees, dx, dy, dz, 3.1, (0, 0), (10, 0), (10, 10), (0, 10))));

            // Act + Assert: the overlap is 84 m2 (the hole is not shared): 0.84 of the larger, all of the smaller, in both orders.
            foreach ((SnappedPanel first, SnappedPanel second) in new[] { (a, b), (b, a) })
            {
                Assert.True(first.OverlapsInPlane(second, 1e-6));
                Assert.Equal(0.84, first.InPlaneOverlapRatio(second), 9);
                Assert.Equal(1.0, first.InPlaneOverlapRatioVsSmaller(second), 9);
            }
        }

        [Theory]
        [MemberData(nameof(Presentations))]
        public void InPlaneOverlapRatio_TrianglesOffset_ExactOverlapBitIdenticalInBothOrders(double degrees, double dx, double dy, double dz)
        {
            // Arrange: the #104 probe triangles (0,0)-(6,0)-(3,6) and the same offset by (1.4, 2.8), 0.1 m above. The overlap is
            // the triangle (1.4, 2.8)-(4.6, 2.8)-(3, 6), 5.12 m2 of 18 m2.
            SnappedPanel a = Panel(0, Quad(Place(degrees, dx, dy, dz, 0.0, (0, 0), (6, 0), (3, 6))));
            SnappedPanel b = Panel(1, Quad(Place(degrees, dx, dy, dz, 0.1, (1.4, 2.8), (7.4, 2.8), (4.4, 8.8))));

            // Act
            double ab = a.InPlaneOverlapRatio(b), ba = b.InPlaneOverlapRatio(a);

            // Assert
            Assert.Equal(5.12 / 18.0, ab, 9);
            Assert.Equal(ab, ba);
            Assert.Equal(a.InPlaneOverlapRatioVsSmaller(b), b.InPlaneOverlapRatioVsSmaller(a));
            Assert.True(a.OverlapsInPlane(b, 1e-6) && b.OverlapsInPlane(a, 1e-6));
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(30.0)]
        public void InPlaneOverlapRatio_ElongatedCapsWithOneShortDiagonalEdge_TrueOverlapNotTheF1Reading(double degrees)
        {
            // Arrange: review finding F1 of #104. Two 20 x 2 m caps, the second shifted 9.8 m, A with one 1.1e-6 m diagonal corner
            // edge: #104 read 0.3075; the true overlap is 51 %, above the 50 % co-parallel gate.
            double leg = 1.1e-6 / System.Math.Sqrt(2);
            SnappedPanel a = Panel(0, Quad(Place(degrees, 0, 0, 0, 0.0, (0, 0), (20 - leg, 0), (20, leg), (20, 2), (0, 2))));
            SnappedPanel b = Panel(1, Quad(Place(degrees, 0, 0, 0, 0.1, (9.8, 0), (29.8, 0), (29.8, 2), (9.8, 2))));

            // Act + Assert
            Assert.Equal(0.51, a.InPlaneOverlapRatio(b), 9);
            Assert.Equal(a.InPlaneOverlapRatio(b), b.InPlaneOverlapRatio(a));
            Assert.True(a.InPlaneOverlapRatio(b) >= Panel3DSnapSolver.COPARALLEL_SNAP_MIN_OVERLAP_RATIO);
        }

        [Theory]
        [MemberData(nameof(Presentations))]
        public void OverlapsInPlane_CapsSharingOnlyAnEdge_NoOverlapInEveryPresentation(double degrees, double dx, double dy, double dz)
        {
            // Arrange: two 4 x 3 caps meeting along x = 4, 0.1 m apart vertically.
            SnappedPanel a = Panel(0, Quad(Place(degrees, dx, dy, dz, 3.0, (0, 0), (4, 0), (4, 3), (0, 3))));
            SnappedPanel b = Panel(1, Quad(Place(degrees, dx, dy, dz, 3.1, (4, 0), (8, 0), (8, 3), (4, 3))));

            // Act + Assert
            Assert.False(a.OverlapsInPlane(b, 1e-6));
            Assert.False(b.OverlapsInPlane(a, 1e-6));
            Assert.True(a.InPlaneOverlapRatio(b) < 1e-9);
        }

        [Theory]
        [MemberData(nameof(Presentations))]
        public void InPlaneOverlapRatio_OpposedSlabSkins_FullOverlapInBothOrders(double degrees, double dx, double dy, double dz)
        {
            // Arrange: the two skins of a slab (opposite windings, so opposite normals), 0.2 m apart, one 1 % shorter.
            SnappedPanel top = Panel(0, Quad(Place(degrees, dx, dy, dz, 3.2, (0, 0), (8, 0), (8, 5), (0, 5))));
            SnappedPanel bottom = Panel(1, Quad(Place(degrees, dx, dy, dz, 3.0, (0, 0), (0, 5), (7.92, 5), (7.92, 0))));
            Assert.True(top.Plane.Normal.Unit.DotProduct(bottom.Plane.Normal.Unit) < -0.999);

            // Act + Assert
            Assert.Equal(0.99, top.InPlaneOverlapRatio(bottom), 9);
            Assert.Equal(top.InPlaneOverlapRatio(bottom), bottom.InPlaneOverlapRatio(top));
            Assert.Equal(1.0, bottom.InPlaneOverlapRatioVsSmaller(top), 9);
        }

        [Fact]
        public void InPlaneOverlapRatio_WallPair_StillReadsTheFootprintBoxes()
        {
            // Arrange: two opposed wall skins, the second with a door notch cut from its foot: its area is smaller, but its
            // footprint box is the same, so the wall reading stays 1.0 (the door-cut rule of SnapOpposedPartitions).
            SnappedPanel a = Panel(0, Quad(new Point3D(4, 0, 0), new Point3D(4, 5, 0), new Point3D(4, 5, 3), new Point3D(4, 0, 3)));
            SnappedPanel b = Panel(1, Quad(new Point3D(4.1, 0, 0), new Point3D(4.1, 0, 3), new Point3D(4.1, 5, 3), new Point3D(4.1, 5, 0),
                new Point3D(4.1, 3, 0), new Point3D(4.1, 3, 2.1), new Point3D(4.1, 2, 2.1), new Point3D(4.1, 2, 0)));

            // Act + Assert
            Assert.Equal(1.0, a.InPlaneOverlapRatio(b), 12);
            Assert.Equal(1.0, b.InPlaneOverlapRatio(a), 12);
        }
    }
}
