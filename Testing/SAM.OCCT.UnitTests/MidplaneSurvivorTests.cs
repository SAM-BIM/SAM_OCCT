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
    /// SAM-BIM/SAM_OCCT#93, OD-2 (accepted by the owner on 15 December 2026): congruent opposed skins, whose areas tie
    /// within the tie tolerance, collapse onto their midplane, the centreline of the wall or slab; skins that are not congruent keep the
    /// larger-onto-smaller rule.
    /// </summary>
    public class MidplaneSurvivorTests
    {
        private const double Angle = 5 * System.Math.PI / 180;

        private static Face3D Quad(params Point3D[] points) => TestGeometry.CreatePlanarFace(points);

        private static Face3D WallX(double x, double y0, double y1, double height = 3.0)
        {
            return Quad(new Point3D(x, y0, 0), new Point3D(x, y1, 0), new Point3D(x, y1, height), new Point3D(x, y0, height));
        }

        private static Face3D WallXReversed(double x, double y0, double y1, double height = 3.0)
        {
            return Quad(new Point3D(x, y0, 0), new Point3D(x, y0, height), new Point3D(x, y1, height), new Point3D(x, y1, 0));
        }

        private static SnappedPanel Panel(int index, Face3D face)
        {
            return new SnappedPanel(index, face, 1.0, 0.3, 0.5);
        }

        private static IEnumerable<double> Xs(SnappedPanel panel) => SnappedPanel.BoundaryPoints(panel.Face3D).Select(p => p.X);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SnapOpposedPartitions_CongruentSkins_CollapseOntoTheMidplaneInEveryOrder(bool reversed)
        {
            // Arrange: two congruent skins of one partition, x = 4.0 (facing -X) and x = 4.1 (facing +X).
            SnappedPanel first = Panel(0, WallXReversed(4.0, 0, 5));
            SnappedPanel second = Panel(1, WallX(4.1, 0, 5));
            List<SnappedPanel> panels = reversed ? new List<SnappedPanel> { second, first } : new List<SnappedPanel> { first, second };
            List<CleanRecord> records = new List<CleanRecord>();

            // Act
            Panel3DSnapSolver.SnapOpposedPartitions(panels, Angle, 1e-6, null, records);

            // Assert: both on the centreline x = 4.05, one record, each skin moved half the separation.
            Assert.All(Xs(first).Concat(Xs(second)), x => Assert.Equal(4.05, x, 9));
            Assert.True(first.Snapped && second.Snapped);
            CleanRecord record = Assert.Single(records);
            Assert.Equal(CleanRecordKind.OpposedCollapsed, record.Kind);
            Assert.Equal(0.05, record.DistanceMoved, 9);
        }

        [Theory]
        [InlineData(0.0, 0.0)]
        [InlineData(1000.0, -2500.0)]
        public void SnapOpposedPartitions_CongruentSkinsUpToNoise_CollapseOntoTheMidplane(double dx, double dy)
        {
            // Arrange: as above, translated, with the second skin longer by 1e-13 m (last-bit noise in its area).
            SnappedPanel first = Panel(0, WallXReversed(4.0 + dx, dy, 5 + dy));
            SnappedPanel second = Panel(1, WallX(4.1 + dx, dy, 5 + dy + 1e-13));

            // Act
            Panel3DSnapSolver.SnapOpposedPartitions(new List<SnappedPanel> { first, second }, Angle, 1e-6);

            // Assert
            Assert.All(Xs(first).Concat(Xs(second)), x => Assert.Equal(4.05 + dx, x, 9));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SnapOpposedPartitions_CongruentSlabSkins_CollapseOntoTheMidplaneInEveryOrder(bool reversed)
        {
            // Arrange: the ceiling of the room below (z = 2.9, facing down) and the floor of the room above (z = 3.0, facing up).
            SnappedPanel ceiling = Panel(0, Quad(new Point3D(0, 0, 2.9), new Point3D(0, 4, 2.9), new Point3D(5, 4, 2.9), new Point3D(5, 0, 2.9)));
            SnappedPanel floor = Panel(1, Quad(new Point3D(0, 0, 3.0), new Point3D(5, 0, 3.0), new Point3D(5, 4, 3.0), new Point3D(0, 4, 3.0)));
            List<SnappedPanel> panels = reversed ? new List<SnappedPanel> { floor, ceiling } : new List<SnappedPanel> { ceiling, floor };

            // Act
            Panel3DSnapSolver.SnapOpposedPartitions(panels, Angle, 1e-6);

            // Assert
            Assert.All(SnappedPanel.BoundaryPoints(ceiling.Face3D).Concat(SnappedPanel.BoundaryPoints(floor.Face3D)), p => Assert.Equal(2.95, p.Z, 9));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SnapOpposedPartitions_SkinsOfUnequalArea_LargerCollapsesOntoTheSmallerInEveryOrder(bool reversed)
        {
            // Arrange: the second skin is 2 % shorter (footprint overlap 0.98, above the 0.97 gate): not congruent.
            SnappedPanel larger = Panel(0, WallXReversed(4.0, 0, 5));
            SnappedPanel smaller = Panel(1, WallX(4.1, 0, 4.9));
            List<SnappedPanel> panels = reversed ? new List<SnappedPanel> { smaller, larger } : new List<SnappedPanel> { larger, smaller };

            // Act
            Panel3DSnapSolver.SnapOpposedPartitions(panels, Angle, 1e-6);

            // Assert: the smaller (fragile) room's skin plane survives, as before.
            Assert.All(Xs(larger).Concat(Xs(smaller)), x => Assert.Equal(4.1, x, 9));
        }

        [Theory]
        [InlineData(0.44, 0.4, true)]
        [InlineData(0.46, 0.4, false)]
        public void Clean_FloorWithinBandOfSlabSkin_JoinsTheSlabLevel(double floorAboveLowerSkin, double band, bool joins)
        {
            // Arrange: a slab authored as two skins 0.05 m apart (collapsed onto the midplane, 0.025 m from either) and, beside
            // it, a raised floor. The band is measured from the slab's upper skin, not from the midplane.
            List<SnappedPanel> panels = new List<SnappedPanel>
            {
                new SnappedPanel(0, TestGeometry.CreatePlanarFace(new Point3D(0, 0, 0), new Point3D(0, 5, 0), new Point3D(5, 5, 0), new Point3D(5, 0, 0)), 1, 0.3, 0.5),
                new SnappedPanel(1, TestGeometry.CreatePlanarFace(new Point3D(0, 0, 0.05), new Point3D(5, 0, 0.05), new Point3D(5, 5, 0.05), new Point3D(0, 5, 0.05)), 1, 0.3, 0.5),
                new SnappedPanel(2, TestGeometry.CreatePlanarFace(new Point3D(6, 0, floorAboveLowerSkin), new Point3D(8, 0, floorAboveLowerSkin), new Point3D(8, 3, floorAboveLowerSkin), new Point3D(6, 3, floorAboveLowerSkin)), 1, 0.3, 0.5),
            };

            // Act
            SnapStage.Result result = SnapStage.Clean(panels, new ToleranceBudget(), 0.3, 0.3, bucketBetweenLevels: band);

            // Assert
            Assert.Equal(joins ? 1 : 2, result.LevelGroups.Count);
            Assert.Equal(joins ? 0.025 : floorAboveLowerSkin, panels[2].GetBoundingBox().GetCentroid().Z, 6);
        }

        [Fact]
        public void Snap_ThirdWallCapturedByCollapsedPair_KeepsThePairTogetherOnTheMeanPlane()
        {
            // Arrange: two opposed skins at y = 0 and 0.1 (collapsed onto 0.05) and a third equal wall at y = -0.19.
            SnappedPanel first = new SnappedPanel(0, TestGeometry.CreatePlanarFace(new Point3D(0, 0, 0), new Point3D(4, 0, 0), new Point3D(4, 0, 3), new Point3D(0, 0, 3)), 1, 0.3, 0.5);
            SnappedPanel second = new SnappedPanel(1, TestGeometry.CreatePlanarFace(new Point3D(0, 0.1, 0), new Point3D(0, 0.1, 3), new Point3D(4, 0.1, 3), new Point3D(4, 0.1, 0)), 1, 0.3, 0.5);
            SnappedPanel third = new SnappedPanel(2, TestGeometry.CreatePlanarFace(new Point3D(0, -0.19, 0), new Point3D(4, -0.19, 0), new Point3D(4, -0.19, 3), new Point3D(0, -0.19, 3)), 1, 0.3, 0.5);
            List<SnappedPanel> panels = new List<SnappedPanel> { first, second, third };
            Panel3DSnapSolver.SnapOpposedPartitions(panels, 5 * (System.Math.PI / 180), 1e-6);

            // Act
            Panel3DSnapSolver.Snap(panels, 5 * (System.Math.PI / 180), 1 * (System.Math.PI / 180), 1e-6, 20 * (System.Math.PI / 180), 0.3);

            // Assert: the collapsed pair is one wall at y = 0.05, not two; the three panels lie halfway between it and the third.
            foreach (SnappedPanel panel in panels)
            {
                Assert.Equal((0.05 - 0.19) / 2, panel.GetBoundingBox().GetCentroid().Y, 6);
            }
        }
    }
}
