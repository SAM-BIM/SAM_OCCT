// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Core;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>
    /// SAM-BIM/SAM_OCCT#93: the in-plane overlap gates of a cap read its footprint in frames along the caps' own edges, not
    /// on world-derived axes, so turning the model about a vertical axis no longer changes which caps overlap. On whole-level-towers turned by
    /// 45 degrees, Clean3D used to drop two caps (158 clean panels against 160 in place). Both now give 159: one of two duplicate walls at y -23.28 is gone, and every input is still covered. Clean3D is managed, so this runs
    /// without the native kernel.
    /// </summary>
    public class Clean3DCapFrameIntegrationTests
    {
        private static readonly string FixturesDirectory = Path.Combine(AppContext.BaseDirectory, "Fixtures");

        private readonly ITestOutputHelper output;

        public Clean3DCapFrameIntegrationTests(ITestOutputHelper output)
        {
            this.output = output;
        }

        private static List<Panel> LoadPanels(string fixture)
        {
            string path = Path.Combine(FixturesDirectory, fixture);
            Skip.IfNot(File.Exists(path), "Fixture not found: " + path);

            List<Panel> result = new List<Panel>();
            foreach (IJSAMObject sAMObject in SAM.Core.Convert.ToSAM(path) ?? new List<IJSAMObject>())
            {
                switch (sAMObject)
                {
                    case AnalyticalModel analyticalModel:
                        result.AddRange(analyticalModel.GetPanels() ?? new List<Panel>());
                        break;
                    case AdjacencyCluster adjacencyCluster:
                        result.AddRange(adjacencyCluster.GetPanels() ?? new List<Panel>());
                        break;
                    case Panel panel:
                        result.Add(panel);
                        break;
                }
            }

            return result
                .Where(x => x != null && x.PanelType != PanelType.Air && x.GetFace3D() != null && x.GetFace3D().IsValid())
                .ToList();
        }

        private static List<Panel> Clean(List<Panel> original, Transform3D motion)
        {
            List<Panel> input = original.Select(x => SAM.Analytical.Create.Panel(x)).ToList();
            if (motion != null)
            {
                input.ForEach(x => x.Transform(motion));
            }

            return input.Clean3D(out List<string> _, out Solve3DReport _);
        }

        [SkippableTheory]
        [InlineData(45.0)]
        public void Clean3D_TowersTurnedAboutZ_KeepsEveryCleanPanel(double degrees)
        {
            // Arrange
            List<Panel> original = LoadPanels("whole-level-towers.sam");
            Transform3D turn = Transform3D.GetRotation(new Point3D(1.0, -12.0, 0.0), Vector3D.WorldZ, degrees * System.Math.PI / 180.0);

            // Act
            List<Panel> reference = Clean(original, null);
            List<Panel> turned = Clean(original, turn);

            // Assert
            output.WriteLine("{0} input panels: {1} clean in place, {2} clean turned by {3} degrees", original.Count, reference.Count, turned.Count, degrees);
            Assert.Equal(159, reference.Count);
            Assert.Equal(159, turned.Count);
        }
    }
}
