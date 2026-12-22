// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using Xunit.Abstractions;
using Panel = SAM.Analytical.Panel;
using SolverParameter = SAM.Analytical.Solver.SolverParameter;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>
    /// The nine-space chain (Clean3D, Extend3D, native cells) in poses that also tilt or mirror the model, and in other input
    /// orders (SAM-BIM/SAM_OCCT#93). The clean faces, their panel types, the nine rooms, their volumes and their shared boundaries
    /// must be those of the model as stored. The rooms are compared directly, by their own boundaries taken back to the stored
    /// pose; the room matcher of the workflow works on level bands along world Z and does not apply to a tilted model.
    /// </summary>
    public class MotionTiltedNineSpaceIntegrationTests
    {
        /// <summary>Largest distance (m) of an input vertex from where it was, after the motion and its inverse.</summary>
        private const double InputTolerance = 1e-8;

        /// <summary>Largest distance (m) between the outlines of a clean face in two poses: the planar union rounds its coordinates
        /// to 1 um in the plane of the face, once in each pose.</summary>
        private const double CleanTolerance = 2e-6;

        private static readonly ConcurrentDictionary<double, Lazy<Run>> References = new ConcurrentDictionary<double, Lazy<Run>>();

        private readonly ITestOutputHelper output;

        public MotionTiltedNineSpaceIntegrationTests(ITestOutputHelper output)
        {
            this.output = output;
        }

        public static IEnumerable<object[]> Cases()
        {
            foreach (double capture in new[] { 0.45, 0.55, 0.65 })
            {
                yield return new object[] { capture, "tilt 0.05" };
                yield return new object[] { capture, "tilt 0.15" };
            }

            foreach (string motion in new[] { "reversed", "shuffled", "mirror", "turn 0.5", "turn 17", "turn 89.5", "turn 133", "move", "turn 17, move, shuffled" })
            {
                yield return new object[] { 0.55, motion };
            }
        }

        [SkippableTheory]
        [MemberData(nameof(Cases))]
        public void Chain_NineSpacesInAnotherPose_SameCleanFacesRoomsAndAdjacencies(double capture, string motion)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange
            Run reference = References.GetOrAdd(capture, x => new Lazy<Run>(() => new Run(x, "stored"))).Value;

            // Act
            Run moved = new Run(capture, motion);

            // Assert: the input is the same model, and the clean faces match one to one by their outlines, with the same panel types.
            Assert.True(moved.InputError <= InputTolerance, $"an input vertex moved by {moved.InputError:E2} m");
            Assert.Equal(reference.Clean.Count, moved.Clean.Count);
            List<(List<Point3D> Points, PanelType Type)> pool = moved.Clean.ToList();
            double largest = 0;
            foreach ((List<Point3D> Points, PanelType Type) face in reference.Clean)
            {
                (List<Point3D> Points, PanelType Type) nearest = pool.OrderBy(x => Distance(face.Points, x.Points)).First();
                largest = System.Math.Max(largest, Distance(face.Points, nearest.Points));
                Assert.Equal(face.Type, nearest.Type);
                pool.Remove(nearest);
            }

            output.WriteLine("input {0:E2} m, clean outlines {1:E2} m", moved.InputError, largest);
            Assert.True(largest <= CleanTolerance, $"a clean outline moved by {largest:E2} m");

            // Assert: nine rooms, matched one to one by where they are, with the same volumes and the same shared boundaries.
            Assert.Equal(9, reference.Rooms.Count);
            Assert.Equal(9, moved.Rooms.Count);
            List<int> counterparts = reference.Rooms.Select(x => Enumerable.Range(0, 9).OrderBy(i => moved.Rooms[i].Centre.Distance(x.Centre)).First()).ToList();
            Assert.Equal(9, counterparts.Distinct().Count());
            for (int i = 0; i < 9; i++)
            {
                Assert.InRange(moved.Rooms[counterparts[i]].Centre.Distance(reference.Rooms[i].Centre), 0, 0.001);
                Assert.InRange(moved.Rooms[counterparts[i]].Volume / reference.Rooms[i].Volume, 1 - 1e-4, 1 + 1e-4);
            }

            Assert.Equal(reference.Adjacencies.OrderBy(x => x), moved.Adjacencies.Select(x => Pair(counterparts.IndexOf(x.Item1), counterparts.IndexOf(x.Item2))).OrderBy(x => x));
        }

        private static (int, int) Pair(int a, int b)
        {
            return a < b ? (a, b) : (b, a);
        }

        /// <summary>The largest distance of a vertex of one closed outline from the other outline. Points on a straight edge do not
        /// count as a difference.</summary>
        private static double Distance(List<Point3D> a, List<Point3D> b)
        {
            return System.Math.Max(a.Max(x => ToOutline(x, b)), b.Max(x => ToOutline(x, a)));
        }

        private static double ToOutline(Point3D point, List<Point3D> outline)
        {
            double result = double.MaxValue;
            for (int i = 0; i < outline.Count; i++)
            {
                Vector3D edge = new Vector3D(outline[i], outline[(i + 1) % outline.Count]);
                double length = edge.DotProduct(edge);
                double t = length < 1e-18 ? 0 : System.Math.Max(0, System.Math.Min(1, new Vector3D(outline[i], point).DotProduct(edge) / length));
                result = System.Math.Min(result, point.Distance(new Point3D(outline[i].X + (t * edge.X), outline[i].Y + (t * edge.Y), outline[i].Z + (t * edge.Z))));
            }

            return result;
        }

        /// <summary>One run of the chain in a pose; everything it holds is taken back to the stored pose.</summary>
        private sealed class Run
        {
            public Run(double capture, string motion)
            {
                List<Panel> panels = SAM.Core.Convert.ToSAM(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ControlledWorkflow", "Panels-9SpacesModel.sam")).OfType<Panel>()
                    .Select(x => global::SAM.Analytical.Create.Panel(x)).ToList();
                foreach (Panel panel in panels.Where(x => System.Math.Abs(x.GetFace3D().GetPlane().Normal.Unit.Z) < System.Math.Sin(20 * System.Math.PI / 180)))
                {
                    panel.SetValue(SolverParameter.BucketSize, capture);
                }

                if (motion.Contains("reversed"))
                {
                    panels.Reverse();
                }

                if (motion.Contains("shuffled"))
                {
                    Random random = new Random(836);
                    panels = panels.OrderBy(_ => random.Next()).ToList();
                }

                List<Transform3D> forward = new List<Transform3D>();
                List<Transform3D> back = new List<Transform3D>();
                foreach (string part in motion.Split(new[] { ", " }, StringSplitOptions.None))
                {
                    string[] words = part.Split(' ');
                    double value = words.Length > 1 ? double.Parse(words[1], System.Globalization.CultureInfo.InvariantCulture) : 0;
                    switch (words[0])
                    {
                        case "tilt":
                            forward.Add(Transform3D.GetRotationX(value));
                            back.Insert(0, Transform3D.GetRotationX(-value));
                            break;
                        case "turn":
                            forward.Add(Transform3D.GetRotation(RigidMotion.Pivot, Vector3D.WorldZ, value * System.Math.PI / 180));
                            back.Insert(0, Transform3D.GetRotation(RigidMotion.Pivot, Vector3D.WorldZ, -value * System.Math.PI / 180));
                            break;
                        case "move":
                            forward.Add(Transform3D.GetTranslation(37, -54, 8));
                            back.Insert(0, Transform3D.GetTranslation(-37, 54, -8));
                            break;
                        case "mirror":
                            forward.Add(Transform3D.GetMirrorXZ());
                            back.Insert(0, Transform3D.GetMirrorXZ());
                            break;
                    }
                }

                Point3D Back(Point3D point) => back.Aggregate(point, (x, y) => x.Transform(y));
                List<Point3D> input = panels.SelectMany(Vertices).ToList();
                forward.ForEach(x => panels.ForEach(y => y.Transform(x)));
                InputError = panels.SelectMany(Vertices).Zip(input, (x, y) => Back(x).Distance(y)).Max();

                List<Panel> clean = panels.Clean3D(out List<string> _, out Solve3DReport _, bucketBetweenLevels: 0.21);
                List<Panel> extended = clean.Extend3D(out List<string> _, bucketBetweenLevels: 0.21, inputAlreadyClean: true, directionalCapGrow: true);
                Clean = clean.Select(x => (Vertices(x).Select(Back).ToList(), x.PanelType)).ToList();

                OcctBuildOptions options = new OcctBuildOptions { Tolerance = Tolerance.Distance, FuzzyTolerance = Tolerance.MacroDistance, AvoidInternalShapes = false, SewBeforeBuild = true, SewingTolerance = 0.01, MergeCoplanarBeforeBuild = true, ValidateSewCoverage = true };
                SAM.Geometry.OCCT.Create.Shells(extended.Select(x => x.GetFace3D()), out OcctCellComplexResult result, options);
                using (result)
                {
                    Rooms = result.Cells.Select(x => (Back(TieBreak.WeightedCentroid(x.Shell.Face3Ds.Select(y => (TieBreak.Centroid(y), y.GetArea())))), x.Volume)).ToList();
                    Adjacencies = result.Cells.SelectMany((x, i) => x.Faces.Select(y => (y.TopologyKey, Index: i))).GroupBy(x => x.TopologyKey)
                        .Select(x => x.Select(y => y.Index).Distinct().ToList()).Where(x => x.Count == 2).Select(x => Pair(x[0], x[1])).Distinct().ToList();
                }
            }

            private static List<Point3D> Vertices(Panel panel)
            {
                return ((ISegmentable3D)panel.GetFace3D().GetExternalEdge3D()).GetPoints();
            }

            public double InputError { get; }

            public List<(List<Point3D> Points, PanelType Type)> Clean { get; }

            public List<(Point3D Centre, double Volume)> Rooms { get; }

            public List<(int, int)> Adjacencies { get; }
        }
    }
}
