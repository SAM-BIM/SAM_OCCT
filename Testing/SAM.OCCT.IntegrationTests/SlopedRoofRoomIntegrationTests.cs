// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>
    /// The managed route solves rooms under a sloping roof as drawn. The roof is larger than the floor, which must not tilt the frame the
    /// model is conditioned in (<see cref="LevelFrame.ModelUp"/>, SAM-BIM/SAM_OCCT#93). Native-gated.
    /// </summary>
    public class SlopedRoofRoomIntegrationTests
    {
        [SkippableTheory]
        [InlineData(1, 0.01, 0, 0)]
        [InlineData(1, 0.05, 30, 0)]
        [InlineData(1, 0.3, 0, 0)]
        [InlineData(1, 0.9, 0, 0)]
        [InlineData(1, 0.9, 30, 0)]
        [InlineData(1, 0.9, 0, 10)]
        [InlineData(1, 0.3, 30, 10)]
        [InlineData(2, 0.3, 0, 0)]
        [InlineData(2, 0.9, 30, 0)]
        [InlineData(2, 0.9, 0, 10)]
        public void Solve3D_RoomsUnderASlopingRoofManaged_AreSolvedAsDrawn(int rooms, double fall, double turn, double tilt)
        {
            // Arrange: rooms of 10 x 4 m side by side; the roof falls along the 10 m from 3 m
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            double a = turn * System.Math.PI / 180, b = tilt * System.Math.PI / 180, low = 3 - fall;
            Panel At(PanelType panelType, params double[] c)
            {
                return SAM.Analytical.Create.Panel(null, panelType, new Face3D(new Polygon3D(Enumerable.Range(0, c.Length / 3).Select(i =>
                {
                    double x = c[3 * i], y = c[3 * i + 1], z = c[3 * i + 2];
                    double u = x * System.Math.Cos(b) + z * System.Math.Sin(b);
                    return new Point3D(u * System.Math.Cos(a) - y * System.Math.Sin(a), u * System.Math.Sin(a) + y * System.Math.Cos(a), z * System.Math.Cos(b) - x * System.Math.Sin(b));
                }).ToList())));
            }

            List<Panel> panels = new List<Panel>();
            for (int i = 0; i <= rooms; i++)
            {
                double y = 4 * i;
                panels.Add(At(PanelType.Wall, 0, y, 0, 10, y, 0, 10, y, low, 0, y, 3));
                if (i < rooms)
                {
                    panels.Add(At(PanelType.Wall, 0, y, 0, 0, y + 4, 0, 0, y + 4, 3, 0, y, 3));
                    panels.Add(At(PanelType.Wall, 10, y, 0, 10, y + 4, 0, 10, y + 4, low, 10, y, low));
                    panels.Add(At(PanelType.Floor, 0, y, 0, 10, y, 0, 10, y + 4, 0, 0, y + 4, 0));
                    panels.Add(At(PanelType.Roof, 0, y, 3, 10, y, low, 10, y + 4, low, 0, y + 4, 3));
                }
            }

            // Act
            panels.Solve3D(out _, out _, out _, out Solve3DReport report, forceManagedPipeline: true);

            // Assert
            Assert.Equal(rooms, report.Cells.Count);
            Assert.All(report.Cells, x => Assert.Equal(40 * (3 - 0.5 * fall), x.Volume, 2));
            Assert.Equal(0, report.Signature.ConformingFreeEdgeCount);
        }
    }
}
