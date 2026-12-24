// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>
    /// A model tilted so far that its floors lie more than 20 degrees off horizontal must keep the rooms it has as stored
    /// (SAM-BIM/SAM_OCCT#93). It was conditioned in world axes, and there two poses equal to 1e-14 m gave 41 rooms or 2.
    /// Native-gated.
    /// </summary>
    public class MotionSteepTiltIntegrationTests
    {
        private static readonly string FixturesDirectory = Path.Combine(System.AppContext.BaseDirectory, "Fixtures");
        private static readonly ConcurrentDictionary<string, System.Lazy<List<double>>> stored = new ConcurrentDictionary<string, System.Lazy<List<double>>>();

        [SkippableTheory]
        [InlineData("two-level-tilted.sam", 0, 20, 0, 0)]
        [InlineData("two-level-tilted.sam", 0, 20, 0, 0.21)]
        [InlineData("two-level-tilted.sam", 17, 20, 0, 0)]
        [InlineData("two-level-tilted.sam", 0, 40, 0, 0)]
        [InlineData("two-level-tilted.sam", 0, 0, 20, 0)]
        [InlineData("whole-level-tilted.sam", 0, 10, 0, 0)]
        [InlineData("whole-level-tilted.sam", 0, -10, 0, 0)]
        [InlineData("Revit-home-panels.sam", 0, 35, 0, 0)]
        [InlineData("Revit-home-panels.sam", 0, 0, 25, 0)]
        public void Solve3D_FloorsTiltedBeyondTheVerticalAngle_KeepsTheRoomsOfTheStoredModel(string fixture, double turnZ, double tiltX, double tiltY, double bucketBetweenLevels)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange
            List<double> expected = stored.GetOrAdd(fixture + bucketBetweenLevels, _ => new System.Lazy<List<double>>(() => Volumes(Load(fixture), bucketBetweenLevels))).Value;
            List<Panel> panels = Load(fixture);
            Rotate(panels, Point3D.Zero, turnZ, tiltX, tiltY);

            // Act
            List<double> actual = Volumes(panels, bucketBetweenLevels);

            // Assert
            Assert.Equal(expected.Count, actual.Count);
            Assert.All(expected.Zip(actual, (x, y) => (Stored: x, Tilted: y)), x => Assert.InRange(x.Tilted, x.Stored * (1 - 1e-3) - 1e-3, x.Stored * (1 + 1e-3) + 1e-3));
        }

        [SkippableFact]
        public void Spaces_TwoLevelTiltedTurnedAboutX_EveryRoomBecomesASpace()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange
            List<Panel> panels = Load("two-level-tilted.sam");
            Rotate(panels, RigidMotion.Pivot, 0, 20, 0);

            // Act
            panels.Solve3D(out _, out _, out _, out Solve3DReport report, forceManagedPipeline: true, bucketBetweenLevels: 0);
            AdjacencyCluster cluster = SAM.Analytical.OCCT.Solver.Create.Spaces(panels, out _, forceManagedPipeline: true);

            // Assert
            Assert.All(report.Cells, x => Assert.True(x.Volume > 0, $"cell of {x.Volume} m3"));
            Assert.Equal(report.Cells.Count, cluster?.GetSpaces()?.Count);
        }

        [SkippableFact]
        public void Shells_NativeBuildReturnsTheOutsideAsACell_OutsideRemovedAndRoomsKept()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange: the 187 faces for which the native build returned a cell of -6738 m3, minus the sum of the 42 rooms.
            // Stored as built, because rounding of 1e-14 m hides the fault.
            List<Face3D> faces = SAM.Core.Convert.ToSAM(Path.Combine(FixturesDirectory, "OutsideCell", "two-level-tilted-faces.sam")).OfType<Face3D>().ToList();
            OcctBuildOptions options = new OcctBuildOptions { AvoidInternalShapes = false, SewBeforeBuild = true, SewingTolerance = 0.01 };

            Assert.Equal(187, faces.Count);

            // Act
            SAM.Geometry.OCCT.Create.Shells(faces, out OcctCellComplexResult result, options);

            // Assert: the diagnostic proves that the native build still returns the outside for these faces.
            using (result)
            {
                Assert.Contains(result.Diagnostics, x => x.Code == "SAM_OCCT_OUTSIDE_CELL_REMOVED");
                Assert.Equal(42, result.Cells.Count);
                Assert.All(result.Cells, x => Assert.True(x.Volume > 0, $"cell of {x.Volume} m3"));
            }
        }

        private static List<double> Volumes(List<Panel> panels, double bucketBetweenLevels)
        {
            panels.Solve3D(out _, out _, out _, out Solve3DReport report, forceManagedPipeline: true, bucketBetweenLevels: bucketBetweenLevels);
            return report.Cells.Select(x => x.Volume).OrderBy(x => x).ToList();
        }

        private static void Rotate(List<Panel> panels, Point3D pivot, double turnZ, double tiltX, double tiltY)
        {
            foreach ((Vector3D axis, double degrees) in new[] { (Vector3D.WorldZ, turnZ), (Vector3D.WorldX, tiltX), (Vector3D.WorldY, tiltY) })
            {
                if (degrees == 0)
                {
                    continue; // a turn of 0 degrees still rounds the coordinates
                }

                Transform3D transform3D = Transform3D.GetRotation(pivot, axis, degrees * System.Math.PI / 180);
                panels.ForEach(x => x.Transform(transform3D));
            }
        }

        private static List<Panel> Load(string fixture)
        {
            string path = Path.Combine(FixturesDirectory, fixture);
            Skip.IfNot(File.Exists(path), "Fixture not found: " + path);
            return SAM.Core.Convert.ToSAM(path)
                .SelectMany(x => x is AdjacencyCluster cluster ? cluster.GetPanels() : x is AnalyticalModel model ? model.GetPanels() : x is Panel panel ? new List<Panel> { panel } : new List<Panel>())
                .Where(x => x?.GetFace3D()?.IsValid() == true && x.PanelType != PanelType.Air)
                .ToList();
        }
    }
}
