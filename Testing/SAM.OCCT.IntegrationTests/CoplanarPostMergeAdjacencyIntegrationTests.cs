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
    /// #95 regressions for the managed coplanar post-merge, through the public <see cref="Modify.Solve3D"/> on Face3D-home.
    /// The raw route rejects this fixture (an input partition inside a raw cell), so it runs the managed pipeline. Before the
    /// fix the kernel's global post-merge fused faces of different rooms in every presentation; the ownership guard kept the
    /// decoded room faces only when that cross-room merge happened to be watertight. Otherwise the cross-room merge was
    /// adopted: reversed, translated (T, Tz) and rotated (R45, R90) inputs gained gap-patch Air panels, R45 decoded 25 cells
    /// instead of 20, and R90 published overlapping coplanar faces. The merge now keeps only groups whose faces bound the
    /// same cell set. Native-gated.
    /// </summary>
    public class CoplanarPostMergeAdjacencyIntegrationTests
    {
        private const double DistanceTolerance = 0.001;
        private const double AreaTolerance = 0.0001;

        private static readonly string FixturesDirectory = Path.Combine(System.AppContext.BaseDirectory, "Fixtures");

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

        private static Transform3D Motion(string name)
        {
            Point3D pivot = new Point3D(1, -12, 0);
            switch (name)
            {
                case "T":
                    return Transform3D.GetTranslation(123.4, -56.7, 7.8);
                case "Tz":
                    return Transform3D.GetTranslation(0, 0, 7.8);
                case "R45":
                    return Transform3D.GetRotation(pivot, Vector3D.WorldZ, System.Math.PI / 4);
                case "R90":
                    return Transform3D.GetRotation(pivot, Vector3D.WorldZ, System.Math.PI / 2);
                default:
                    return null;
            }
        }

        private static double CoplanarOverlap(Face3D face, Face3D other)
        {
            Plane plane = face.GetPlane();
            Plane otherPlane = other.GetPlane();
            if (System.Math.Abs(plane.Normal.Unit.DotProduct(otherPlane.Normal.Unit)) <= 0.999
                || System.Math.Abs(plane.Distance(otherPlane.Origin)) >= DistanceTolerance)
            {
                return 0;
            }

            return SAM.Geometry.Planar.Query.Intersection(plane.Convert(face), plane.Convert(other))?.Sum(piece => piece.GetArea()) ?? 0;
        }

        [SkippableTheory]
        [InlineData("none", false)]
        [InlineData("none", true)]
        [InlineData("T", false)]
        [InlineData("Tz", false)]
        [InlineData("R45", false)]
        [InlineData("R90", false)]
        public void Solve3D_Face3DHomeAnyPresentation_KeepsTheTwentyClosedRoomsWithoutCrossRoomFaces(string motion, bool reverse)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange
            List<Panel> panels = LoadPanels("Face3D-home.sam");
            Transform3D transform = Motion(motion);
            if (transform != null)
            {
                panels.ForEach(panel => panel.Transform(transform));
            }

            if (reverse)
            {
                panels.Reverse();
            }

            // Act
            List<Panel> output = panels.Solve3D(out _, out List<string> diagnostics, out _, out Solve3DReport report);

            // Assert - the same 20 rooms, each closed on its own, with no gap patch fabricated between them.
            Assert.False(report.RawAdopted);
            Assert.Equal(20, report.Cells.Count);
            Assert.All(report.Cells, cell => Assert.True(cell.Shell.IsClosed(DistanceTolerance), "A room boundary is open."));
            Assert.DoesNotContain(output, panel => panel.PanelType == PanelType.Air);
            Assert.Contains(diagnostics, message => message.Contains("CoplanarMergeRestricted") || message.Contains("CoplanarMergeOwnershipUnverified"));

            // No output face overlaps another coplanar output face, except the two room-side copies of a shared face.
            List<Face3D> faces = output.Select(panel => panel.GetFace3D()).ToList();
            for (int i = 0; i < faces.Count; i++)
            {
                for (int j = i + 1; j < faces.Count; j++)
                {
                    double overlap = CoplanarOverlap(faces[i], faces[j]);
                    if (overlap <= AreaTolerance)
                    {
                        continue;
                    }

                    bool coincident = System.Math.Abs(faces[i].GetArea() - overlap) <= AreaTolerance
                        && System.Math.Abs(faces[j].GetArea() - overlap) <= AreaTolerance;
                    bool opposed = faces[i].GetPlane().Normal.Unit.DotProduct(faces[j].GetPlane().Normal.Unit) < -0.999;
                    Assert.True(coincident && opposed,
                        string.Format("Output faces {0} ({1:0.###} m2) and {2} ({3:0.###} m2) overlap by {4:0.###} m2.",
                            i, faces[i].GetArea(), j, faces[j].GetArea(), overlap));
                }
            }
        }

        [SkippableFact]
        public void Solve3D_Face3DHomeAsStored_KeepsTheDecodedFacesAndClosesThePublishedOrder()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange
            List<Panel> panels = LoadPanels("Face3D-home.sam");

            // Act
            List<Panel> output = panels.Solve3D(out _, out List<string> diagnostics, out _, out Solve3DReport report);

            // Assert - #94/#99 guarantee: 20 rooms, 163 non-Air faces, no conforming free edge. The native count is not pinned: it changes when the same model is turned (#93).
            Assert.Equal(20, report.Cells.Count);
            Assert.Equal(163, output.Count(panel => panel.PanelType != PanelType.Air));
            Assert.Equal(0, report.Signature.ConformingFreeEdgeCount);
            Assert.DoesNotContain(diagnostics, message => message.Contains("CoplanarMergeOwnershipUnverified"));
        }

        [SkippableFact]
        public void Solve3D_RevitHomePanelsWorkflowA_RebuildsEverySolvedRoom()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange - WorkflowParity's workflow A: the solved non-Air faces, rebuilt with a coverage-off sewn build.
            // On the #95 output the sew kept the four western rooms (84.2 of 158.2 m3) and reported success: the
            // three dropped rooms' faces lay outside every cell, unused, and the screen checked only interior area.
            List<Panel> panels = LoadPanels("Revit-home-panels.sam");
            List<Panel> output = panels.Solve3D(out _, out _, out _, out Solve3DReport report);
            List<Panel> nonAir = output.Where(panel => panel != null && panel.PanelType != PanelType.Air && panel.GetFace3D() != null && panel.GetFace3D().IsValid()).ToList();
            OcctBuildOptions options = new OcctBuildOptions { AvoidInternalShapes = false, SewBeforeBuild = true, SewingTolerance = 0.01 };

            // Act
            AdjacencyCluster cluster = SAM.Analytical.OCCT.Create.AdjacencyCluster(null, nonAir, out OcctCellComplexResult result, null, options);

            // Assert - every solved room comes back, closed, with the same boundary and the same total volume.
            using (result)
            {
                Assert.Equal(7, report.Cells.Count);
                Assert.NotNull(cluster);
                Assert.Equal(7, cluster.GetSpaces()?.Count);
                Assert.Equal(7, result.Cells.Count);
                Assert.All(result.Cells, cell => Assert.True(cell.Shell.IsClosed(DistanceTolerance), "A rebuilt room boundary is open."));
                foreach (var room in report.Cells)
                {
                    Assert.Single(result.Cells, cell => cell.Center.Distance(room.Center) <= 0.01
                        && System.Math.Abs(cell.Volume - room.Volume) <= 0.001 * room.Volume);
                }

                double solvedVolume = report.Cells.Sum(cell => cell.Volume);
                Assert.Equal(solvedVolume, result.Cells.Sum(cell => cell.Volume), 0.001 * solvedVolume);
                Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == OcctDiagnosticSeverity.Error);
            }
        }
    }
}
