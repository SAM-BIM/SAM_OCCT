// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Recovery = SAM.Analytical.OCCT.Solver.Create;

namespace SAM.OCCT.UnitTests
{
    /// <summary>The vertical that room-skin recovery uses to tell caps from walls.</summary>
    public class BuildingUpTests
    {
        private static Vector3D Slope(double degrees) =>
            new Vector3D(0, -System.Math.Sin(degrees * System.Math.PI / 180), System.Math.Cos(degrees * System.Math.PI / 180));

        // Rotation about world X, which takes world Z to Slope(degrees).
        private static Vector3D Tilt(Vector3D v, double degrees)
        {
            double c = System.Math.Cos(degrees * System.Math.PI / 180), s = System.Math.Sin(degrees * System.Math.PI / 180);
            return new Vector3D(v.X, c * v.Y - s * v.Z, s * v.Y + c * v.Z);
        }

        private static List<(Vector3D, PanelType)> Box(PanelType floor = PanelType.Floor, PanelType roof = PanelType.Roof) =>
            new List<(Vector3D, PanelType)>
            {
                (new Vector3D(0, 0, -1), floor), (new Vector3D(0, 0, 1), roof),
                (new Vector3D(1, 0, 0), PanelType.Wall), (new Vector3D(-1, 0, 0), PanelType.WallInternal),
                (new Vector3D(0, 1, 0), PanelType.WallExternal), (new Vector3D(0, -1, 0), PanelType.Wall)
            };

        private static void AssertAxis(Vector3D expected, Vector3D actual)
        {
            Assert.Equal(expected.X, actual.X, 9);
            Assert.Equal(expected.Y, actual.Y, 9);
            Assert.Equal(expected.Z, actual.Z, 9);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(19.9)]
        [InlineData(20.1)]
        [InlineData(45)]
        [InlineData(89)]
        [InlineData(-60)]
        public void BuildingUp_TiltedBox_FollowsTheFloors(double degrees)
        {
            var up = Recovery.BuildingUp(Box().Select(p => (Tilt(p.Item1, degrees), p.Item2)));

            AssertAxis(Slope(degrees), up);
        }

        [Fact]
        public void BuildingUp_UprightBox_IsExactlyWorldZ()
        {
            var up = Recovery.BuildingUp(Box());

            Assert.Equal((0d, 0d, 1d), (up.X, up.Y, up.Z));
        }

        [Fact]
        public void BuildingUp_VerticalWallsOverRampedFloor_StaysWorldZ()
        {
            var panels = Box();
            panels[0] = (Slope(35), PanelType.Floor);
            panels[1] = (Slope(35), PanelType.Roof);

            var up = Recovery.BuildingUp(panels);

            Assert.Equal((0d, 0d, 1d), (up.X, up.Y, up.Z));
        }

        [Fact]
        public void BuildingUp_PitchedRoofOverLevelFloor_StaysWorldZ()
        {
            var panels = Box();
            panels[1] = (Slope(50), PanelType.Roof);
            panels.Add((Slope(50), PanelType.Roof));

            var up = Recovery.BuildingUp(panels);

            Assert.Equal((0d, 0d, 1d), (up.X, up.Y, up.Z));
        }

        [Fact]
        public void BuildingUp_TiltedBoxWithoutFloorTypes_UsesTheRoofs()
        {
            var up = Recovery.BuildingUp(Box(floor: PanelType.Roof).Select(p => (Tilt(p.Item1, 40), p.Item2)));

            AssertAxis(Slope(40), up);
        }

        [Fact]
        public void BuildingUp_NoCapsOrNoWalls_StaysWorldZ()
        {
            var tilted = Box().Select(p => (Tilt(p.Item1, 40), p.Item2)).ToList();

            foreach (var panels in new[] { tilted.Take(2), tilted.Skip(2), tilted.Take(0) })
            {
                var up = Recovery.BuildingUp(panels);
                Assert.Equal((0d, 0d, 1d), (up.X, up.Y, up.Z));
            }
        }
    }
}
