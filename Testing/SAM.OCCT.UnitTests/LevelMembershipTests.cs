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
    /// Which level a cap is normalized onto (SAM-BIM/SAM_OCCT#93): the level its own frame was grouped into, and never a level it
    /// only reaches through the thickness of a slab.
    /// </summary>
    public class LevelMembershipTests
    {
        private static SnappedPanel Cap(int index, double x0, double x1, double y1, double z, bool down = false)
        {
            Point3D[] points = { new Point3D(x0, 0, z), new Point3D(x1, 0, z), new Point3D(x1, y1, z), new Point3D(x0, y1, z) };
            return new SnappedPanel(index, TestGeometry.CreatePlanarFace(down ? points.Reverse().ToArray() : points), 1, 0.3, 0.5);
        }

        private static double Z(SnappedPanel panel)
        {
            return panel.GetBoundingBox().GetCentroid().Z;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Clean_LevelsAroundASlabWithinTheBandOfItsSkins_StaySeparate(bool reversed)
        {
            // Arrange: a 200 mm slab around zero and levels at -0.29, +0.29 and +0.58 m. Each of the two next to the slab is 0.19 m
            // from a skin, within the 0.21 m band, but they are 0.58 m from each other.
            List<SnappedPanel> panels = new List<SnappedPanel>
            {
                Cap(0, 0, 10, 10, -0.1, down: true),
                Cap(1, 0, 10, 10, 0.1),
                Cap(2, 12, 16, 4, -0.29),
                Cap(3, 18, 22, 4, 0.29),
                Cap(4, 24, 28, 4, 0.58),
            };
            List<SnappedPanel> input = reversed ? Enumerable.Reverse(panels).ToList() : panels.ToList();

            // Act
            SnapStage.Result result = SnapStage.Clean(input, new ToleranceBudget(), 0.3, 0.3, bucketBetweenLevels: 0.21);

            // Assert
            Assert.Equal(4, result.LevelGroups.Count);
            Assert.Equal(new[] { 0.0, 0.0, -0.29, 0.29, 0.58 }, panels.Select(x => System.Math.Round(Z(x), 6)));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Clean_CapNearerToTheNextLevelThanItsOwn_FollowsItsFrame(bool reversed)
        {
            // Arrange: two storey datums 0.403 m apart. The frame at 0.184 belongs to the lower one (0.219 from the upper, outside
            // the 0.21 m band); its second cap, 0.022 m above the frame, is nearer to the upper datum.
            List<SnappedPanel> panels = new List<SnappedPanel>
            {
                Cap(0, 0, 10, 10, 0),
                Cap(1, 12, 21, 9, 0.402691),
                Cap(2, 23, 27, 4, 0.184305),
                Cap(3, 29, 31, 2, 0.206755),
            };
            List<SnappedPanel> input = reversed ? Enumerable.Reverse(panels).ToList() : panels.ToList();

            // Act
            SnapStage.Result result = SnapStage.Clean(input, new ToleranceBudget(), 0.3, 0.3, bucketBetweenLevels: 0.21);

            // Assert: one level, one datum.
            Assert.Equal(2, result.LevelGroups.Count);
            Assert.Equal(new[] { 0.0, 0.402691, 0.0, 0.0 }, panels.Select(x => System.Math.Round(Z(x), 6)));
        }

        [Fact]
        public void Clean_RaisedFloorAndRampBeyondTheBand_KeepTheirPlanes()
        {
            // Arrange: a floor, a step 0.25 m up, and a ramp from the floor steeper than the 5 degrees within which a cap
            // counts as level.
            SnappedPanel floor = Cap(0, 0, 10, 10, 0);
            SnappedPanel step = Cap(1, 10, 14, 10, 0.25);
            SnappedPanel ramp = new SnappedPanel(2, TestGeometry.CreatePlanarFace(new Point3D(0, 10, 0), new Point3D(6, 10, 0), new Point3D(6, 16, 0.6), new Point3D(0, 16, 0.6)), 1, 0.3, 0.5);
            Vector3D slope = ramp.Plane.Normal.Unit;

            // Act
            SnapStage.Clean(new List<SnappedPanel> { floor, step, ramp }, new ToleranceBudget(), 0.3, 0.3, bucketBetweenLevels: 0.21);

            // Assert
            Assert.Equal(0, Z(floor), 6);
            Assert.Equal(0.25, Z(step), 6);
            Assert.Equal(1, System.Math.Abs(ramp.Plane.Normal.Unit.DotProduct(slope)), 9);
        }
    }
}
