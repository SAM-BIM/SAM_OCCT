// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary>The room volume must not depend on position or rotation.</summary>
    public class RoomVolumeTests
    {
        private static Shell Prism(double[][] plan, double height, double[][] shaft, Func<Point3D, Point3D> pose)
        {
            List<Point3D> Loop(double[][] p, double z) => p.Select(q => pose(new Point3D(q[0], q[1], z))).ToList();
            Face3D Cap(double z)
            {
                var edges = new List<IClosedPlanar3D> { new Polygon3D(Loop(plan, z)) };
                if (shaft != null) edges.Add(new Polygon3D(Loop(shaft, z)));
                return Face3D.Create(edges);
            }
            var faces = new List<Face3D> { Cap(0), Cap(height) };
            foreach (var p in new[] { plan, shaft }.Where(p => p != null))
                for (int i = 0; i < p.Length; i++)
                {
                    var q = new[] { p[i], p[(i + 1) % p.Length] };
                    List<Point3D> low = Loop(q, 0), high = Loop(q, height);
                    faces.Add(new Face3D(new Polygon3D(new[] { low[0], low[1], high[1], high[0] })));
                }
            return new Shell(faces);
        }

        [Theory]
        [InlineData(0, 0, 0, 0)]
        [InlineData(10, 10, 0, .4)]
        [InlineData(1000, -2000, 50, .4)]
        [InlineData(500000, 200000, 0, 0)]
        [InlineData(500000, 200000, 100, .4)]
        public void Of_ConcaveRoomWithShaft_IsExactAnywhere(double x, double y, double z, double turn)
        {
            var plan = new[] { new[] { 0.0, 0 }, new[] { 8.0, 0 }, new[] { 8.0, 3 }, new[] { 4.0, 3 }, new[] { 4.0, 6 }, new[] { 0.0, 6 } };
            var shaft = new[] { new[] { 1.0, 1 }, new[] { 2.0, 1 }, new[] { 2.0, 2 }, new[] { 1.0, 2 } };
            double c = Math.Cos(turn), s = Math.Sin(turn);
            Point3D Pose(Point3D p)
            {
                double u = c * p.X + s * p.Z, w = c * p.Z - s * p.X; // tilt, then turn
                return new Point3D(c * u - s * p.Y + x, s * u + c * p.Y + y, w + z);
            }

            Assert.Equal(35 * 3.1, RoomVolume.Of(Prism(plan, 3.1, shaft, Pose)), 6);
            Assert.Equal(36 * 3.1, RoomVolume.Of(Prism(plan, 3.1, null, Pose)), 6);
        }
    }
}
