// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>
    /// The published faces of a managed solve must rebuild to the rooms the solve reports (SAM-BIM/SAM_OCCT#93): a caller only
    /// has the faces. Native-gated.
    /// </summary>
    public class MotionPublishedRoomsIntegrationTests
    {
        private static readonly string FixturesDirectory = Path.Combine(System.AppContext.BaseDirectory, "Fixtures");

        [SkippableTheory]
        [InlineData(0.0)]
        [InlineData(0.21)]
        public void Solve3D_TwoLevelTiltedManaged_PublishedFacesRebuildEveryRoomSewnAndUnsewn(double bucketBetweenLevels)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange: the retained input faces of this model decode to no room when they are appended without a rebuild.
            List<Panel> panels = Load("two-level-tilted.sam");

            // Act
            List<Panel> output = panels.Solve3D(out _, out _, out _, out Solve3DReport report, forceManagedPipeline: true, bucketBetweenLevels: bucketBetweenLevels);
            List<Face3D> faces = output.Where(x => x.PanelType != PanelType.Air).Select(x => x.GetFace3D()).Where(x => x != null && x.IsValid()).ToList();

            // Assert
            Assert.True(report.Cells.Count >= 29, $"solved rooms: {report.Cells.Count}");
            Assert.Equal(0, report.Signature.ConformingFreeEdgeCount);
            foreach (bool sew in new[] { true, false })
            {
                AssertRebuildsEveryRoom(report, faces, new OcctBuildOptions { AvoidInternalShapes = false, SewBeforeBuild = sew, SewingTolerance = 0.01 });
            }
        }

        [SkippableFact]
        public void Solve3D_TowersManagedBand021_CapFollowsItsOwnLevelAndLeavesNoVoid()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange: one ceiling of this model lies between two level datums, nearer to the one its level does not belong to.
            // Normalized there, it cut the 86.381 m3 room into 74.976 m3 and a void of 11.405 m3.
            List<Panel> panels = Load("whole-level-towers.sam");

            // Act
            panels.Solve3D(out _, out _, out _, out Solve3DReport report, forceManagedPipeline: true, bucketBetweenLevels: 0.21);

            // Assert
            var room = Assert.Single(report.Cells, x => x.Shell.Inside(new Point3D(22.80, -21.76, 13.7)));
            Assert.InRange(room.Volume, 86.381 - 0.01, 86.381 + 0.01);
            Assert.DoesNotContain(report.Cells, x => System.Math.Abs(x.Volume - 11.405) < 0.1);
            Assert.True(report.Cells.Count >= 27, $"solved rooms: {report.Cells.Count}");
            Assert.Equal(0, report.Signature.ConformingFreeEdgeCount);
        }

        private static void AssertRebuildsEveryRoom(Solve3DReport report, List<Face3D> faces, OcctBuildOptions options)
        {
            SAM.Geometry.OCCT.Create.Shells(faces, out OcctCellComplexResult result, options);
            using (result)
            {
                Assert.True(result.Success, string.Join("; ", result.Diagnostics));
                Assert.Equal(report.Cells.Count, result.Cells.Count);

                List<OcctCell> unmatched = result.Cells.ToList();
                foreach (var room in report.Cells)
                {
                    OcctCell cell = Assert.Single(unmatched, x => x.Center.Distance(room.Center) <= 0.01 && System.Math.Abs(x.Volume - room.Volume) <= 1e-4 * room.Volume);
                    Assert.True(cell.Volume > 0 && cell.Shell.IsClosed(options.FuzzyTolerance), $"room {room.Index} is open or empty");
                    unmatched.Remove(cell);
                }

                Assert.Empty(unmatched);
                Assert.Empty(SAM.Geometry.OCCT.Native.OcctUnderSplitGuard.CheckDisjoint(result.Cells, null, options, "room", null));
                Assert.True(SAM.Geometry.OCCT.Query.FaceCoverage(faces, result, options).IsClean, "The published faces are not all covered by the rooms.");
                Assert.Equal(Adjacencies(report.Cells.Select(x => x.Shell).ToList(), options), Adjacencies(Matched(report, result), options));
            }
        }

        /// <summary>The rebuilt shells in the order of the solved rooms.</summary>
        private static List<Shell> Matched(Solve3DReport report, OcctCellComplexResult result)
        {
            return report.Cells.Select(room => result.Cells.OrderBy(x => x.Center.Distance(room.Center)).First().Shell).ToList();
        }

        /// <summary>The room pairs that share a face (one face of each with the same centre and area).</summary>
        private static List<string> Adjacencies(List<Shell> shells, OcctBuildOptions options)
        {
            List<(int Room, Point3D Centre, double Area)> faces = shells
                .SelectMany((shell, i) => shell.Face3Ds.Select(x => (i, x.GetBoundingBox().GetCentroid(), x.GetArea())))
                .ToList();
            HashSet<string> result = new HashSet<string>();
            for (int i = 0; i < faces.Count; i++)
            {
                for (int j = i + 1; j < faces.Count; j++)
                {
                    if (faces[i].Room != faces[j].Room && faces[i].Centre.Distance(faces[j].Centre) <= 2 * options.FuzzyTolerance
                        && System.Math.Abs(faces[i].Area - faces[j].Area) <= 1e-3 * faces[i].Area + 1e-4)
                    {
                        result.Add(faces[i].Room + "|" + faces[j].Room);
                    }
                }
            }

            return result.OrderBy(x => x, System.StringComparer.Ordinal).ToList();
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
