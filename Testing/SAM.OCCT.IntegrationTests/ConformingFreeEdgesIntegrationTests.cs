// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using GeometryQuery = SAM.Geometry.OCCT.Query;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>
    /// #102 regressions: the free-edge count of the same published faces must not depend on their order or on a rigid
    /// motion. The native <c>Query.Validate</c> count sews the faces pairwise in list order, so on Face3D-home the same 20
    /// closed rooms measured 0 to 35 depending on order and motion. The conforming count
    /// (<c>Query.ConformingFreeEdges</c>, recorded in <c>ClosureSignature3D.ConformingFreeEdgeCount</c>) is the same in
    /// every presentation. The solver's native <c>NakedEdgeCount</c> and every decision that reads it are unchanged.
    /// Native-gated (the solves need the kernel; the measure itself is managed).
    /// </summary>
    public class ConformingFreeEdgesIntegrationTests
    {
        // The sewing tolerance the measurements of the #95 record used.
        private static readonly OcctBuildOptions Options = new OcctBuildOptions { AvoidInternalShapes = false, SewBeforeBuild = false, SewingTolerance = 0.01, FuzzyTolerance = 0.001 };

        private static readonly string FixturesDirectory = Path.Combine(AppContext.BaseDirectory, "Fixtures");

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

        private static List<Face3D> Shuffle(List<Face3D> faces, int seed)
        {
            Random random = new Random(seed);
            List<Face3D> result = faces.ToList();
            for (int i = result.Count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                Face3D swap = result[i];
                result[i] = result[j];
                result[j] = swap;
            }

            return result;
        }

        private static List<Face3D> Solve(string fixture, string motion, bool reverse, out Solve3DReport report)
        {
            List<Panel> panels = LoadPanels(fixture);
            Transform3D transform = Motion(motion);
            if (transform != null)
            {
                panels.ForEach(panel => panel.Transform(transform));
            }

            if (reverse)
            {
                panels.Reverse();
            }

            List<Panel> output = panels.Solve3D(out _, out _, out _, out report);
            return output.Where(x => x.PanelType != PanelType.Air).Select(x => x.GetFace3D()).Where(x => x != null && x.IsValid()).ToList();
        }

        // The published faces in reversed order, three seeded shuffles, and each rigid motion in two orders.
        private static IEnumerable<KeyValuePair<string, List<Face3D>>> Presentations(List<Face3D> faces)
        {
            yield return new KeyValuePair<string, List<Face3D>>("published", faces);
            yield return new KeyValuePair<string, List<Face3D>>("reversed", Enumerable.Reverse(faces).ToList());
            for (int seed = 1; seed <= 3; seed++)
            {
                yield return new KeyValuePair<string, List<Face3D>>("shuffle" + seed, Shuffle(faces, seed));
            }

            foreach (string motion in new[] { "T", "Tz", "R45", "R90" })
            {
                Transform3D transform = Motion(motion);
                List<Face3D> moved = faces.Select(x => x.Transform(transform)).ToList();
                yield return new KeyValuePair<string, List<Face3D>>(motion, moved);
                yield return new KeyValuePair<string, List<Face3D>>(motion + " reversed", Enumerable.Reverse(moved).ToList());
            }
        }

        private static void AssertSameCountsInEveryPresentation(List<Face3D> faces, int expectedFree)
        {
            GeometryQuery.ConformingFreeEdges(faces, Options, out int expectedEdges, out int free, out int expectedNonManifold);
            Assert.Equal(expectedFree, free);
            foreach (KeyValuePair<string, List<Face3D>> presentation in Presentations(faces))
            {
                GeometryQuery.ConformingFreeEdges(presentation.Value, Options, out int edges, out free, out int nonManifold);
                Assert.True(expectedFree == free, string.Format("{0}: expected {1} free edge(s), got {2}", presentation.Key, expectedFree, free));
                Assert.True(expectedEdges == edges, string.Format("{0}: expected {1} edge(s), got {2}", presentation.Key, expectedEdges, edges));
                Assert.True(expectedNonManifold == nonManifold, string.Format("{0}: expected {1} non-manifold edge(s), got {2}", presentation.Key, expectedNonManifold, nonManifold));
            }
        }

        [SkippableTheory]
        [InlineData("none", false)]
        [InlineData("none", true)]
        [InlineData("T", false)]
        [InlineData("Tz", false)]
        [InlineData("R45", false)]
        [InlineData("R90", false)]
        public void ConformingFreeEdges_Face3DHomePublishedFaces_ZeroInEveryOrderAndMotion(string motion, bool reverse)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange / Act
            List<Face3D> faces = Solve("Face3D-home.sam", motion, reverse, out Solve3DReport report);

            // Assert - the 20 closed rooms (#101) measure 0 conforming free edges however the faces are presented,
            // and the solver records the same figure beside its native count.
            Assert.Equal(20, report.Cells.Count);
            Assert.Equal(0, report.Signature.ConformingFreeEdgeCount);
            AssertSameCountsInEveryPresentation(faces, 0);
        }

        [SkippableFact]
        public void Solve3D_Face3DHomeAsStored_KeepsTheZeroConformingFreeEdgeGuarantee()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange / Act
            List<Face3D> faces = Solve("Face3D-home.sam", "none", false, out Solve3DReport report);

            // Assert - the as-stored guarantee: 20 rooms, 163 non-Air faces, no conforming free edge. The native count is not pinned: it changes when the same model is turned (#93).
            Assert.Equal(20, report.Cells.Count);
            Assert.Equal(163, faces.Count);
            Assert.Equal(0, report.Signature.ConformingFreeEdgeCount);
        }

        [SkippableFact]
        public void ConformingFreeEdges_Face3DHomeWithARemovedFace_ReportsTheSameGapInEveryOrderAndMotion()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange - drop the largest published face: a real hole.
            List<Face3D> faces = Solve("Face3D-home.sam", "none", false, out _);
            faces.Remove(faces.OrderByDescending(x => x.GetArea()).First());
            GeometryQuery.ConformingFreeEdges(faces, Options, out _, out int free, out _);

            // Act / Assert
            Assert.True(free > 0);
            AssertSameCountsInEveryPresentation(faces, free);
        }

        [SkippableTheory]
        [InlineData("Revit-home-panels.sam", "none", false)]
        [InlineData("Revit-home-panels.sam", "none", true)]
        [InlineData("whole-level-towers.sam", "none", false)]
        [InlineData("whole-level-towers.sam", "R90", false)]
        public void ConformingFreeEdges_FixturePublishedFaces_SameCountInEveryOrderAndMotion(string fixture, string motion, bool reverse)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange
            List<Face3D> faces = Solve(fixture, motion, reverse, out Solve3DReport report);

            // Act / Assert - whatever the count is, it is a property of the face set (towers: the loose retained roof
            // faces the native sew leaves out of every shell are counted, in every presentation).
            Assert.True(report.Signature.ConformingFreeEdgeCount >= 0);
            AssertSameCountsInEveryPresentation(faces, report.Signature.ConformingFreeEdgeCount);
        }
    }
}
