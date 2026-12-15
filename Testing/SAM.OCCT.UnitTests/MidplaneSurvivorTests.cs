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
    /// Step M of SAM-BIM/SAM_OCCT#93, OD-2 (accepted by the owner on 15 December 2026): congruent opposed skins, whose areas tie
    /// within the tie tolerance, collapse onto their midplane, the wall centreline; skins that are not congruent keep the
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
    }
}
