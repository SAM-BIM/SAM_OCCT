// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary>
    /// Which contributor gives an output face its type and construction, independent of the input order (SAM-BIM/SAM_OCCT#93).
    /// </summary>
    public class SourceRankTests
    {
        private static Panel Panel(int id, PanelType type, double z, double width = 4)
        {
            Face3D face3D = TestGeometry.CreatePlanarFace(new Point3D(0, 0, z), new Point3D(width, 0, z), new Point3D(width, 5, z), new Point3D(0, 5, z));
            return global::SAM.Analytical.Create.Panel(new Guid(id, 0, 0, new byte[8]), global::SAM.Analytical.Create.Panel(new Construction(type.ToString()), type, face3D), face3D);
        }

        private static List<Panel> InEveryOrder(params Panel[] panels)
        {
            List<Panel> result = new List<Panel>();
            for (int seed = 0; seed < 20; seed++)
            {
                Random random = new Random(836 + seed);
                List<Panel> shuffled = panels.OrderBy(_ => random.Next()).ToList();
                result.Add(shuffled[SourceRank.Dominant(Enumerable.Range(0, shuffled.Count), shuffled)]);
            }

            return result;
        }

        [Fact]
        public void Dominant_SkinsOfEqualArea_SameTypeInEveryOrder()
        {
            // Act
            List<Panel> dominant = InEveryOrder(Panel(1, PanelType.Ceiling, 0), Panel(2, PanelType.FloorInternal, 0.3));

            // Assert
            Assert.Single(dominant.Select(x => x.PanelType).Distinct());
        }

        [Fact]
        public void Dominant_LargerPanel_WinsWhateverItsType()
        {
            // Act
            List<Panel> dominant = InEveryOrder(Panel(1, PanelType.Ceiling, 0), Panel(2, PanelType.FloorInternal, 0.3), Panel(3, PanelType.Roof, 0.1, 4.1));

            // Assert
            Assert.All(dominant, x => Assert.Equal(PanelType.Roof, x.PanelType));
        }

        [Fact]
        public void Dominant_TwoPanelsWithOneId_SamePanelInEveryOrder()
        {
            // Arrange: two walls that share an identity, at different distances from the third contributor.
            List<Panel> dominant = InEveryOrder(Panel(1, PanelType.Roof, 0), Panel(1, PanelType.Roof, 0.5), Panel(2, PanelType.Ceiling, 0.6, 3));

            // Assert: told apart by where they stand.
            Assert.All(dominant, x => Assert.Equal(0.5, x.GetFace3D().GetBoundingBox().Min.Z, 9));
        }

        [Fact]
        public void Dominant_NoUsableSource_IsMinusOne()
        {
            Assert.Equal(-1, SourceRank.Dominant(new[] { 3, -1 }, new List<Panel> { null }));
        }
    }
}
