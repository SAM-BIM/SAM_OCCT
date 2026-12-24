// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical.OCCT.Solver;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary><see cref="SamplePoints"/>: the answer of <see cref="DrawnVolumeCheck"/> does not depend on where a model stands. The
    /// room is 10 x 4 m with a level floor and a roof that falls 10 mm, so its largest face and its longest edge are not parallel.</summary>
    public class DrawnVolumeSamplingTests
    {
        private static readonly (double X, double Y)[] Room = { (0, 0), (10, 0), (10, 4), (0, 4) };
        private static readonly (double X, double Y)[] LShape = { (0, 0), (10, 0), (10, 2), (2, 2), (2, 8), (0, 8) };
        private static readonly (double X, double Y)[] UShape = { (0, 0), (10, 0), (10, 10), (9, 10), (9, 1), (1, 1), (1, 10), (0, 10) };

        /// <summary>Turns about the vertical, then tilts about the X axis, then moves.</summary>
        private static Func<double, double, double, Point3D> Pose(double turn, double tilt, double dx, double dy, double dz)
        {
            double a = turn * Math.PI / 180, b = tilt * Math.PI / 180;
            return (x, y, z) =>
            {
                double u = x * Math.Cos(a) - y * Math.Sin(a), v = x * Math.Sin(a) + y * Math.Cos(a);
                return new Point3D(dx + u, dy + v * Math.Cos(b) - z * Math.Sin(b), dz + v * Math.Sin(b) + z * Math.Cos(b));
            };
        }

        private static SolverCell Prism(Func<double, double, double, Point3D> pose, (double X, double Y)[] plan, Func<double, double> top, double volume, bool reversed = false)
        {
            Face3D Face(params (double X, double Y, double Z)[] c)
            {
                return new Face3D(new Polygon3D(c.Select(p => pose(p.X, p.Y, p.Z)).ToList()));
            }

            List<Face3D> face3Ds = plan.Select((p, i) => (A: p, B: plan[(i + 1) % plan.Length]))
                .Select(e => Face((e.A.X, e.A.Y, 0), (e.B.X, e.B.Y, 0), (e.B.X, e.B.Y, top(e.B.X)), (e.A.X, e.A.Y, top(e.A.X)))).ToList();
            face3Ds.Add(Face(plan.Select(p => (p.X, p.Y, 0.0)).ToArray()));
            face3Ds.Add(Face(plan.Select(p => (p.X, p.Y, top(p.X))).ToArray()));
            if (reversed)
            {
                face3Ds.Reverse();
            }

            return new SolverCell(0, volume, null, new Shell(face3Ds));
        }

        private static SolverCell ShallowRoof(Func<double, double, double, Point3D> pose, bool reversed = false)
        {
            return Prism(pose, Room, x => 3 - 0.001 * x, 119.8, reversed);
        }

        private static List<SolverDiagnostic> Report(SolverCell drawn, params SolverCell[] solved)
        {
            SolverDiagnostics diagnostics = new SolverDiagnostics();
            DrawnVolumeCheck.Report(DrawnVolumeCheck.Compare(new[] { drawn }, solved, 0.05), diagnostics);
            return diagnostics.All.ToList();
        }

        /// <summary>Intact, the lower 2.4 m (80 %), the lower 0.6 m (20 %) and nothing.</summary>
        private static void AssertAnswers(Func<double, double, double, Point3D> pose, bool reversed)
        {
            SolverCell drawn = ShallowRoof(pose, reversed);

            // Act
            List<SolverDiagnostic> intact = Report(drawn, ShallowRoof(pose));
            List<SolverDiagnostic> most = Report(drawn, Prism(pose, Room, x => 2.4, 96));
            List<SolverDiagnostic> little = Report(drawn, Prism(pose, Room, x => 0.6, 24));
            List<SolverDiagnostic> none = Report(drawn);

            // Assert
            Assert.Empty(intact);
            Assert.Empty(most);
            Assert.All(new[] { Assert.Single(little), Assert.Single(none) }, x =>
            {
                Assert.Equal(DiagnosticCode.DrawnVolumeMissing, x.Code);
                Assert.Equal(OcctDiagnosticSeverity.Warning, x.Severity);
                Assert.True(Assert.Single(x.Point3Ds).Distance(pose(5, 2, 1.5)) < 0.02);
            });
            Assert.Contains("(about 20 % of it is in a room)", little[0].Message);
            Assert.DoesNotContain("%", none[0].Message);
        }

        [Theory]
        [InlineData(0, 0, 0)]
        [InlineData(2000, 0, 0)]
        [InlineData(2350, 0, 0)]
        [InlineData(10000, 0, 0)]
        [InlineData(-2350, 0, 0)]
        [InlineData(-10000, -10000, -50)]
        [InlineData(512345.6, 187654.3, 95.4)]    // a national grid
        [InlineData(-512345.6, 5712345.6, -20)]
        public void Compare_ShallowRoofMoved_GivesTheSameAnswers(double dx, double dy, double dz)
        {
            AssertAnswers(Pose(0, 0, dx, dy, dz), false);
        }

        [Theory]
        [InlineData(0, 0, true)]
        [InlineData(45, 0, false)]
        [InlineData(90, 0, true)]
        [InlineData(200, 0, false)]
        [InlineData(0, 25, false)]
        [InlineData(30, 25, true)]
        [InlineData(0, 90, false)]
        [InlineData(135, 60, true)]
        public void Compare_ShallowRoofTurnedAndTilted_GivesTheSameAnswers(double turn, double tilt, bool reversed)
        {
            AssertAnswers(Pose(turn, tilt, 0, 0, 0), reversed);
            AssertAnswers(Pose(turn, tilt, 2350, 0, 0), reversed);
            AssertAnswers(Pose(turn, tilt, -10000, 512345.6, 95.4), reversed);
        }

        [Theory]
        [InlineData(0, 0, 0)]
        [InlineData(2350, 0, 0)]
        [InlineData(-10000, 0, 0)]
        [InlineData(512345.6, 187654.3, 95.4)]
        public void Inside_ShallowRoofMoved_FillsTheVolumeEvenly(double dx, double dy, double dz)
        {
            // Arrange
            List<Point3D> atOrigin = SamplePoints.Inside(ShallowRoof(Pose(0, 0, 0, 0, 0)).Shell, 100, out Point3D centreAtOrigin);

            // Act
            List<Point3D> points = SamplePoints.Inside(ShallowRoof(Pose(0, 0, dx, dy, dz)).Shell, 100, out Point3D centre);
            List<Point3D> local = points.ConvertAll(p => new Point3D(p.X - dx, p.Y - dy, p.Z - dz));

            // Assert: the same points in the room, about a quarter of them in each quarter of its length, depth and height
            Assert.Equal(100, points.Count);
            Assert.True(new Point3D(centre.X - dx, centre.Y - dy, centre.Z - dz).Distance(centreAtOrigin) < 1e-6);
            Assert.All(local.Zip(atOrigin, (p, q) => p.Distance(q)), distance => Assert.True(distance < 1e-6));
            foreach ((Func<Point3D, double> along, double size) in new (Func<Point3D, double>, double)[] { (p => p.X, 10), (p => p.Y, 4), (p => p.Z, 3) })
            {
                Assert.All(Enumerable.Range(0, 4), i => Assert.InRange(local.Count(p => along(p) >= size * i / 4 && along(p) < size * (i + 1) / 4), 19, 31));
            }
        }

        [Theory]
        [InlineData(false, 0, 0, 0)]
        [InlineData(false, 45, 0, 10000)]
        [InlineData(false, 0, 23, -2350)]
        [InlineData(true, 0, 0, 10000)]
        [InlineData(true, 45, 0, -2350)]
        [InlineData(true, 75, 23, 512345.6)]
        public void Compare_ConcaveRoomMoved_GivesTheSameAnswers(bool uShape, double turn, double tilt, double dx)
        {
            // Arrange: an L or a U under a shallow roof. The middle of the U is outside it.
            (double X, double Y)[] plan = uShape ? UShape : LShape;
            double area = uShape ? 28 : 32;
            Func<double, double, double, Point3D> pose = Pose(turn, tilt, dx, 0, 0);
            SolverCell drawn = Prism(pose, plan, x => 3 - 0.001 * x, area * 3);

            // Act
            List<SolverDiagnostic> intact = Report(drawn, drawn);
            List<SolverDiagnostic> most = Report(drawn, Prism(pose, plan, x => 2.4, area * 2.4));
            SolverDiagnostic little = Assert.Single(Report(drawn, Prism(pose, plan, x => 0.6, area * 0.6)));
            SolverDiagnostic none = Assert.Single(Report(drawn));

            // Assert
            Assert.Empty(intact);
            Assert.Empty(most);
            Assert.Equal(DiagnosticCode.DrawnVolumeMissing, little.Code);
            Assert.Contains("(about 20 % of it is in a room)", little.Message);
            Assert.Equal(DiagnosticCode.DrawnVolumeMissing, none.Code);
            Assert.True(drawn.Shell.Inside(Assert.Single(none.Point3Ds)));
        }
    }
}
