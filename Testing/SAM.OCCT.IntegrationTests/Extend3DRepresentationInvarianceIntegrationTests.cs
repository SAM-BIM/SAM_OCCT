// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT;
using SAM.Geometry.Planar;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using AnalyticalOcctCreate = SAM.Analytical.OCCT.Create;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>
    /// Session F (2026-12-09): Extend3D + cell build must give the same rooms under representation-only changes and rigid
    /// motions. Synthetic two-storey box 8 x 10 m, levels z = 0, 3, 6; a party wall at x = 4 spanning both storeys whose
    /// far end steps in by one 6-dp quantum (1e-6 m) at z = 3. Before the fix, Panel.Transform(identity) or a 90-degree
    /// rotation collapsed the party wall to its extension strip and merged the two ground-floor rooms (4 -> 3 cells).
    /// </summary>
    public class Extend3DRepresentationInvarianceIntegrationTests
    {
        private static double R6(double x) => System.Math.Round(x, 6, MidpointRounding.AwayFromZero);

        private static Face3D Rect(Point3D a, Point3D b, Point3D c, Point3D d) => TestGeometry.CreatePlanarFace(a, b, c, d);

        private static Face3D PartyWall()
        {
            Plane plane = new Plane(new Point3D(4, 3.1, 1.75), new Vector3D(0, 1, 0), new Vector3D(0, 0, -1));
            double oy = plane.Origin.Y, oz = plane.Origin.Z;
            double U(double y) => R6(y - oy);
            double V(double z) => R6(oz - z);
            double uEnd = U(10), uJog = R6(uEnd - 1e-6);
            List<Point2D> loop = new List<Point2D> { new Point2D(U(0), V(3)), new Point2D(U(0), V(0)), new Point2D(uEnd, V(0)), new Point2D(uEnd, V(3)), new Point2D(uJog, V(3)), new Point2D(uJog, V(6)), new Point2D(U(0), V(6)) };
            return Face3D.Create(plane, new Polygon2D(loop), null);
        }

        private static List<Panel> Model()
        {
            Construction c = new Construction("synthetic");
            List<Panel> panels = new List<Panel>();
            foreach (double z in new[] { 0.0, 3.0, 6.0 })
            {
                panels.Add(global::SAM.Analytical.Create.Panel(c, z == 6 ? PanelType.Roof : PanelType.Floor, Rect(new Point3D(0, 0, z), new Point3D(8, 0, z), new Point3D(8, 10, z), new Point3D(0, 10, z))));
            }

            panels.Add(global::SAM.Analytical.Create.Panel(c, PanelType.Wall, Rect(new Point3D(0, 0, 0), new Point3D(8, 0, 0), new Point3D(8, 0, 6), new Point3D(0, 0, 6))));
            panels.Add(global::SAM.Analytical.Create.Panel(c, PanelType.Wall, Rect(new Point3D(8, 0, 0), new Point3D(8, 10, 0), new Point3D(8, 10, 6), new Point3D(8, 0, 6))));
            panels.Add(global::SAM.Analytical.Create.Panel(c, PanelType.Wall, Rect(new Point3D(8, 10, 0), new Point3D(0, 10, 0), new Point3D(0, 10, 6), new Point3D(8, 10, 6))));
            panels.Add(global::SAM.Analytical.Create.Panel(c, PanelType.Wall, Rect(new Point3D(0, 10, 0), new Point3D(0, 0, 0), new Point3D(0, 0, 6), new Point3D(0, 10, 6))));
            panels.Add(global::SAM.Analytical.Create.Panel(c, PanelType.Wall, PartyWall()));
            return panels;
        }

        public static IEnumerable<object[]> Motions()
        {
            yield return new object[] { "none" };
            yield return new object[] { "identity" };
            yield return new object[] { "T0.01" };
            yield return new object[] { "T123.4,-56.7,7.8" };
            yield return new object[] { "T10000,10000,0" };
            yield return new object[] { "R1" };
            yield return new object[] { "R45" };
            yield return new object[] { "R90" };
            yield return new object[] { "R180" };
        }

        private static Transform3D Motion(string m)
        {
            switch (m)
            {
                case "none": return null;
                case "identity": return Transform3D.GetIdentity();
                case "T0.01": return Transform3D.GetTranslation(0.01, 0, 0);
                case "T123.4,-56.7,7.8": return Transform3D.GetTranslation(123.4, -56.7, 7.8);
                case "T10000,10000,0": return Transform3D.GetTranslation(10000, 10000, 0);
                default: return Transform3D.GetRotation(new Point3D(1, -12, 0), Vector3D.WorldZ, double.Parse(m.Substring(1), System.Globalization.CultureInfo.InvariantCulture) * System.Math.PI / 180);
            }
        }

        [SkippableTheory]
        [MemberData(nameof(Motions))]
        public void Extend3D_JoggedPartyWallUnderMotion_KeepsFourRooms(string motion)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange
            List<Panel> panels = Model();
            Transform3D t = Motion(motion);
            if (t != null)
            {
                panels.ForEach(p => p.Transform(t));
            }

            // Act
            List<Panel> extended = panels.Extend3D(out List<string> diagnostics, fillMargin: 0.5, bucketBetweenLevels: 0.21, inputAlreadyClean: true, directionalCapGrow: true);
            OcctBuildOptions options = new OcctBuildOptions { Tolerance = global::SAM.Core.Tolerance.Distance, FuzzyTolerance = global::SAM.Core.Tolerance.MacroDistance, AvoidInternalShapes = false, SewBeforeBuild = true, SewingTolerance = 0.01, MergeCoplanarBeforeBuild = false, ValidateSewCoverage = true };
            AdjacencyCluster adjacencyCluster = AnalyticalOcctCreate.AdjacencyCluster(new List<Space>(), extended, out OcctCellComplexResult result, null, options);

            // Assert
            Assert.NotNull(adjacencyCluster);
            List<double> volumes = adjacencyCluster.GetSpaces().Select(s => s.Volume(adjacencyCluster)).OrderBy(v => v).ToList();
            Assert.True(volumes.Count == 4, $"{motion}: {volumes.Count} rooms [{string.Join(", ", volumes)}]; {string.Join(" | ", diagnostics.Where(d => d.Contains("LEVEL_CLIP") || d.Contains("RISKY")))}");
            Assert.All(volumes, v => Assert.True(System.Math.Abs(v - 120) < 1e-3, $"{motion}: volume {v}"));
            Assert.DoesNotContain(diagnostics, d => d.Contains("refused"));

            Transform3D inverse = t == null ? null : new Transform3D(t);
            inverse?.Inverse();
            string Room(Space space)
            {
                Point3D location = inverse == null ? space.Location : space.Location.Transform(inverse);
                return (location.X < 4 ? "L" : "R") + (location.Z < 3 ? "0" : "1");
            }

            var spaceLabels = adjacencyCluster.GetSpaces().Select(Room).OrderBy(x => x, StringComparer.Ordinal).ToList();
            Assert.Equal(new[] { "L0", "L1", "R0", "R1" }, spaceLabels);
            var pairs = new HashSet<string>();
            foreach (Panel panel in adjacencyCluster.GetPanels())
            {
                List<Space> neighbours = adjacencyCluster.GetSpaces(panel);
                if (neighbours?.Count == 2)
                {
                    pairs.Add(string.Join("|", neighbours.Select(Room).OrderBy(x => x, StringComparer.Ordinal)));
                }
            }
            Assert.Equal(new[] { "L0|L1", "L0|R0", "L1|R1", "R0|R1" }, pairs.OrderBy(x => x, StringComparer.Ordinal));
        }
    }
}
