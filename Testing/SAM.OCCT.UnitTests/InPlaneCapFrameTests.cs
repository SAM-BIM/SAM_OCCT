// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary>
    /// The in-plane overlap gates of a cap are read in a frame along the cap's own longest edge, so they do not change when the
    /// model is turned about a vertical axis (SAM-BIM/SAM_OCCT#93). A wall keeps its existing footprint frame.
    /// </summary>
    public class InPlaneCapFrameTests
    {
        private static Face3D Quad(params Point3D[] points) => TestGeometry.CreatePlanarFace(points);

        /// <summary>A horizontal cap over the plan rectangle [x0, x1] x [y0, y1] at elevation z, turned by
        /// <paramref name="degrees"/> about the vertical axis through (1, -12).</summary>
        private static Face3D TurnedCap(double x0, double x1, double y0, double y1, double z, double degrees)
        {
            double angle = degrees * System.Math.PI / 180.0, cos = System.Math.Cos(angle), sin = System.Math.Sin(angle);
            Point3D Turn(double x, double y) => new Point3D(1 + ((x - 1) * cos) - ((y + 12) * sin), -12 + ((x - 1) * sin) + ((y + 12) * cos), z);
            return Quad(Turn(x0, y0), Turn(x1, y0), Turn(x1, y1), Turn(x0, y1));
        }

        private static SnappedPanel Panel(int index, Face3D face)
        {
            return new SnappedPanel(index, face, 1.0, 0.3, 0.5);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(1.0)]
        [InlineData(17.0)]
        [InlineData(45.0)]
        [InlineData(90.0)]
        [InlineData(180.0)]
        public void InPlaneOverlapRatio_CapsTurnedAboutZ_SameRatiosAsInPlace(double degrees)
        {
            // Arrange: two overlapping horizontal caps (6 x 2 m and 4 x 2.5 m), turned together about a vertical axis.
            SnappedPanel a = Panel(0, TurnedCap(0, 6, 0, 2, 3, degrees));
            SnappedPanel b = Panel(1, TurnedCap(1, 5, 0.5, 3, 3.1, degrees));

            // Act
            double ratio = a.InPlaneOverlapRatio(b);
            double ratioVsSmaller = a.InPlaneOverlapRatioVsSmaller(b);

            // Assert: the overlap is 4 x 1.5 m whatever the turn.
            Assert.Equal(6.0 / 12.0, ratio, 9);
            Assert.Equal(6.0 / 10.0, ratioVsSmaller, 9);
            Assert.True(a.OverlapsInPlane(b, 1e-6));
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(45.0)]
        public void OverlapsInPlane_CapsApartInPlan_NoOverlapWhateverTheTurn(double degrees)
        {
            // Arrange: two caps side by side with a 0.5 m plan gap; at 45 degrees their world-axis boxes would overlap.
            SnappedPanel a = Panel(0, TurnedCap(0, 6, 0, 2, 3, degrees));
            SnappedPanel b = Panel(1, TurnedCap(0, 6, 2.5, 4.5, 3, degrees));

            // Act + Assert
            Assert.False(a.OverlapsInPlane(b, 1e-6));
            Assert.Equal(0.0, a.InPlaneOverlapRatio(b), 9);
        }

        [Fact]
        public void InPlaneOverlapRatio_WallsUnchanged_FootprintFrameStillApplies()
        {
            // Arrange: two opposed wall skins in x = 4 and x = 4.1, the second 4.8 m of the first's 5 m.
            SnappedPanel a = Panel(0, Quad(new Point3D(4, 0, 0), new Point3D(4, 5, 0), new Point3D(4, 5, 3), new Point3D(4, 0, 3)));
            SnappedPanel b = Panel(1, Quad(new Point3D(4.1, 0, 0), new Point3D(4.1, 0, 3), new Point3D(4.1, 4.8, 3), new Point3D(4.1, 4.8, 0)));

            // Act + Assert
            Assert.Equal(4.8 / 5.0, a.InPlaneOverlapRatio(b), 9);
        }
    }
}
