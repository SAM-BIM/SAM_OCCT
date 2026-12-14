// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using GeometryQuery = SAM.Geometry.OCCT.Query;

namespace SAM.OCCT.UnitTests
{
    /// <summary>
    /// Issue #102: the order- and rigid-motion-independent free-edge measure
    /// (<c>Query.ConformingFreeEdges</c>) and its additive slot in <see cref="ClosureSignature3D"/>.
    /// Pure managed; no native library.
    /// </summary>
    public class ConformingFreeEdgesTests
    {
        private static readonly OcctBuildOptions Options = new OcctBuildOptions { SewingTolerance = 0.01 };

        // The rigid motion applied to every quad corner (identity by default); see the invariance theory.
        private static Func<double[], double[]> motion = x => x;

        private static Face3D Quad(double[] a, double[] b, double[] c, double[] d)
        {
            Point3D P(double[] p)
            {
                double[] q = motion(p);
                return new Point3D(q[0], q[1], q[2]);
            }

            return TestGeometry.CreatePlanarFace(P(a), P(b), P(c), P(d));
        }

        // A rotation by angle about the unit axis (x, y, z) through the origin, then a translation.
        private static Func<double[], double[]> Rigid(double[] axis, double angle, double[] translation)
        {
            double length = System.Math.Sqrt(axis[0] * axis[0] + axis[1] * axis[1] + axis[2] * axis[2]);
            double ux = axis[0] / length, uy = axis[1] / length, uz = axis[2] / length;
            double c = System.Math.Cos(angle), s = System.Math.Sin(angle), t = 1 - c;
            return p => new[]
            {
                (t * ux * ux + c) * p[0] + (t * ux * uy - s * uz) * p[1] + (t * ux * uz + s * uy) * p[2] + translation[0],
                (t * ux * uy + s * uz) * p[0] + (t * uy * uy + c) * p[1] + (t * uy * uz - s * ux) * p[2] + translation[1],
                (t * ux * uz - s * uy) * p[0] + (t * uy * uz + s * ux) * p[1] + (t * uz * uz + c) * p[2] + translation[2]
            };
        }

        private static List<Face3D> TwoRooms(bool gappy)
        {
            List<Face3D> faces = TwoRooms();
            if (gappy)
            {
                faces[9] = Quad(new[] { 1.0, 0, 0.05 }, new[] { 1.0, 1, 0.05 }, new[] { 1.0, 1, 1.05 }, new[] { 1.0, 0, 1.05 });
            }

            return faces;
        }

        // Two unit rooms side by side along x, sharing ONE wall face at x = 1. The floor and ceiling
        // edges under/over the shared wall are used by three faces (floor A, floor B, wall).
        private static List<Face3D> TwoRooms()
        {
            List<Face3D> faces = new List<Face3D>();
            for (int room = 0; room < 2; room++)
            {
                double x0 = room;
                double x1 = room + 1;
                faces.Add(Quad(new[] { x0, 0, 0.0 }, new[] { x1, 0, 0.0 }, new[] { x1, 1, 0.0 }, new[] { x0, 1, 0.0 }));
                faces.Add(Quad(new[] { x0, 0, 1.0 }, new[] { x1, 0, 1.0 }, new[] { x1, 1, 1.0 }, new[] { x0, 1, 1.0 }));
                faces.Add(Quad(new[] { x0, 0, 0.0 }, new[] { x1, 0, 0.0 }, new[] { x1, 0, 1.0 }, new[] { x0, 0, 1.0 }));
                faces.Add(Quad(new[] { x0, 1, 0.0 }, new[] { x1, 1, 0.0 }, new[] { x1, 1, 1.0 }, new[] { x0, 1, 1.0 }));
            }

            faces.Add(Quad(new[] { 0.0, 0, 0 }, new[] { 0.0, 1, 0 }, new[] { 0.0, 1, 1 }, new[] { 0.0, 0, 1 }));
            faces.Add(Quad(new[] { 1.0, 0, 0 }, new[] { 1.0, 1, 0 }, new[] { 1.0, 1, 1 }, new[] { 1.0, 0, 1 }));
            faces.Add(Quad(new[] { 2.0, 0, 0 }, new[] { 2.0, 1, 0 }, new[] { 2.0, 1, 1 }, new[] { 2.0, 0, 1 }));
            return faces;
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

        private static int Free(IEnumerable<Face3D> faces, out int nonManifold)
        {
            GeometryQuery.ConformingFreeEdges(faces, Options, out _, out int free, out nonManifold);
            return free;
        }

        [Fact]
        public void ConformingFreeEdges_ClosedBox_ReportsNoFreeEdge()
        {
            // Arrange
            List<Face3D> faces = TestGeometry.CreateClosedBoxFaces();

            // Act
            bool analysed = GeometryQuery.ConformingFreeEdges(faces, Options, out int edgeCount, out int freeEdgeCount, out int nonManifoldEdgeCount);

            // Assert
            Assert.True(analysed);
            Assert.Equal(12, edgeCount);
            Assert.Equal(0, freeEdgeCount);
            Assert.Equal(0, nonManifoldEdgeCount);
        }

        [Fact]
        public void ConformingFreeEdges_OpenBox_ReportsTheFourRimEdges()
        {
            // Arrange
            List<Face3D> faces = TestGeometry.CreateOpenBoxFaces();

            // Act
            GeometryQuery.ConformingFreeEdges(faces, Options, out _, out int freeEdgeCount, out _, out List<Segment3D> freeEdges);

            // Assert
            Assert.Equal(4, freeEdgeCount);
            Assert.Equal(4, freeEdges.Count);
            Assert.All(freeEdges, x => Assert.Equal(1.0, x[0].Z, 6));
        }

        [Fact]
        public void ConformingFreeEdges_EdgeSharedByThreeFaces_IsNonManifoldNotFree()
        {
            // Arrange - two closed rooms on one shared wall face.
            List<Face3D> faces = TwoRooms();

            // Act
            int free = Free(faces, out int nonManifold);

            // Assert - the four edges of the shared wall are each used by three faces.
            Assert.Equal(0, free);
            Assert.Equal(4, nonManifold);
        }

        [Fact]
        public void ConformingFreeEdges_TJunction_ConformsTheLongEdge()
        {
            // Arrange - a 2 x 1 x 1 box whose floor is two 1 x 1 quads: the long front, back and
            // ceiling-side edges meet the floor split vertex at x = 1 (a T-junction).
            List<Face3D> faces = new List<Face3D>
            {
                Quad(new[] { 0.0, 0, 0 }, new[] { 1.0, 0, 0 }, new[] { 1.0, 1, 0 }, new[] { 0.0, 1, 0 }),
                Quad(new[] { 1.0, 0, 0 }, new[] { 2.0, 0, 0 }, new[] { 2.0, 1, 0 }, new[] { 1.0, 1, 0 }),
                Quad(new[] { 0.0, 0, 1 }, new[] { 2.0, 0, 1 }, new[] { 2.0, 1, 1 }, new[] { 0.0, 1, 1 }),
                Quad(new[] { 0.0, 0, 0 }, new[] { 2.0, 0, 0 }, new[] { 2.0, 0, 1 }, new[] { 0.0, 0, 1 }),
                Quad(new[] { 0.0, 1, 0 }, new[] { 2.0, 1, 0 }, new[] { 2.0, 1, 1 }, new[] { 0.0, 1, 1 }),
                Quad(new[] { 0.0, 0, 0 }, new[] { 0.0, 1, 0 }, new[] { 0.0, 1, 1 }, new[] { 0.0, 0, 1 }),
                Quad(new[] { 2.0, 0, 0 }, new[] { 2.0, 1, 0 }, new[] { 2.0, 1, 1 }, new[] { 2.0, 0, 1 })
            };

            // Act
            int free = Free(faces, out _);

            // Assert - the welded-grid count sees two unmatched long floor edges; the conforming one does not.
            Assert.Equal(0, free);
            Assert.True(GeometryQuery.Watertightness(faces, Options, out _, out int welded, out _) && welded > 0);
        }

        [Fact]
        public void ConformingFreeEdges_VerticesWithinTolerance_AreJoined()
        {
            // Arrange - the closed box with one face's corner moved by less than the tolerance.
            List<Face3D> faces = TestGeometry.CreateClosedBoxFaces();
            faces[1] = TestGeometry.CreatePlanarFace(new Point3D(0.004, -0.004, 1.003), new Point3D(1, 0, 1), new Point3D(1, 1, 1), new Point3D(0, 1, 1));

            // Act
            int free = Free(faces, out _);

            // Assert
            Assert.Equal(0, free);
        }

        [Fact]
        public void ConformingFreeEdges_GapLargerThanTolerance_ReportsFreeEdges()
        {
            // Arrange - the shared wall of the two rooms is lifted 5 cm, opening a gap on both sides.
            List<Face3D> faces = TwoRooms();
            faces[9] = Quad(new[] { 1.0, 0, 0.05 }, new[] { 1.0, 1, 0.05 }, new[] { 1.0, 1, 1.05 }, new[] { 1.0, 0, 1.05 });

            // Act
            int free = Free(faces, out _);

            // Assert
            Assert.True(free > 0);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ConformingFreeEdges_AnyFaceOrderAndRigidMotion_GivesTheSameCounts(bool gappy)
        {
            // Arrange - closed (0 free) and gappy (lifted wall) two-room sets.
            List<Face3D> faces = TwoRooms(gappy);

            GeometryQuery.ConformingFreeEdges(faces, Options, out int expectedEdges, out int expectedFree, out int expectedNonManifold);
            List<Func<double[], double[]>> motions = new List<Func<double[], double[]>>
            {
                Rigid(new[] { 0.0, 0, 1 }, 0, new[] { 123.4, -56.7, 7.8 }),
                Rigid(new[] { 0.0, 0, 1 }, 0, new[] { 0, 0, 7.8 }),
                Rigid(new[] { 0.0, 0, 1 }, System.Math.PI / 4, new[] { 1.0, -12, 0 }),
                Rigid(new[] { 0.0, 0, 1 }, System.Math.PI / 2, new[] { 1.0, -12, 0 }),
                Rigid(new[] { 1.0, 2, 3 }, 0.7, new[] { 0.3, 0.2, 0.1 })
            };

            // Act / Assert - reversed, seeded shuffles, and each motion in two orders.
            List<List<Face3D>> presentations = new List<List<Face3D>> { Enumerable.Reverse(faces).ToList() };
            for (int seed = 1; seed <= 5; seed++)
            {
                presentations.Add(Shuffle(faces, seed));
            }

            try
            {
                foreach (Func<double[], double[]> rigid in motions)
                {
                    motion = rigid;
                    List<Face3D> moved = TwoRooms(gappy);
                    presentations.Add(moved);
                    presentations.Add(Shuffle(moved, 7));
                }
            }
            finally
            {
                motion = x => x;
            }

            foreach (List<Face3D> presentation in presentations)
            {
                GeometryQuery.ConformingFreeEdges(presentation, Options, out int edges, out int free, out int nonManifold);
                Assert.Equal(expectedEdges, edges);
                Assert.Equal(expectedFree, free);
                Assert.Equal(expectedNonManifold, nonManifold);
            }

            Assert.Equal(gappy, expectedFree > 0);
        }

        // The independent review's four-face probe (PR #103). p and q lie 7.5 mm either side of edge a-b at the
        // same position along it: each is within the 10 mm tolerance of the edge but not of the other, so the
        // split of a-b is ambiguous. rotation = -1 is a 180 degree rotation about X; reverseSecond flips one loop.
        private static List<Face3D> FourFaces(int rotation, bool reverseSecond, Func<double[], double[]> rigid = null)
        {
            Point3D P(double x, double y, double z = 0)
            {
                double[] q = (rigid ?? (v => v))(new[] { x, rotation * y, rotation * z });
                return new Point3D(q[0], q[1], q[2]);
            }

            Point3D a = P(0, 0), b = P(1, 0), p = P(0.5, -0.0075), q = P(0.5, 0.0075), d = P(0, 0, -1);
            return new List<Face3D>
            {
                TestGeometry.CreatePlanarFace(a, b, P(0, 0, 1)),
                reverseSecond ? TestGeometry.CreatePlanarFace(b, a, d) : TestGeometry.CreatePlanarFace(a, b, d),
                TestGeometry.CreatePlanarFace(a, p, P(-1, -1)),
                TestGeometry.CreatePlanarFace(q, P(0.5, 1), P(1, 1))
            };
        }

        public static IEnumerable<object[]> FourFacePresentations()
        {
            yield return new object[] { "original", 1, false, false, 0 };
            yield return new object[] { "face order reversed", 1, false, true, 0 };
            yield return new object[] { "180 degree rotation about X", -1, false, false, 0 };
            yield return new object[] { "second loop reversed", 1, true, false, 0 };
            yield return new object[] { "rotated, second loop reversed, face order reversed", -1, true, true, 0 };
            yield return new object[] { "oblique rigid motion", 1, false, false, 1 };
            yield return new object[] { "oblique rigid motion, shuffled, second loop reversed", 1, true, false, 2 };
        }

        [Theory]
        [MemberData(nameof(FourFacePresentations))]
        public void ConformingFreeEdges_AmbiguousSplitAtOnePosition_SameCountsInEveryPresentation(string presentation, int rotation, bool reverseSecond, bool reverseOrder, int variant)
        {
            // Arrange - edge a-b is split by the group {p, q}; the group is joined to a and to b without ordering
            // p and q, so a-p, a-q, p-b and q-b are each used by the two triangles on a-b, and a-p also by the
            // third face. The remaining 9 sub-edges (the other triangle sides) are used once.
            List<Face3D> faces = FourFaces(rotation, reverseSecond, variant == 0 ? null : Rigid(new[] { 1.0, 2, 3 }, 0.7, new[] { 123.4, -56.7, 7.8 }));
            if (reverseOrder)
            {
                faces.Reverse();
            }

            if (variant == 2)
            {
                faces = Shuffle(faces, 11);
            }

            // Act
            GeometryQuery.ConformingFreeEdges(faces, Options, out int edges, out int free, out int nonManifold);

            // Assert
            Assert.True(edges == 13, presentation + ": edges " + edges);
            Assert.True(free == 9, presentation + ": free " + free);
            Assert.True(nonManifold == 1, presentation + ": non-manifold " + nonManifold);
        }

        [Fact]
        public void ConformingFreeEdges_LooseFaceNarrowerThanTolerance_IsOneFreeEdge()
        {
            // Arrange - the independent review's 5 mm wide loose face: at 10 mm its corners cluster in pairs and both
            // long sides collapse onto one segment.
            List<Face3D> faces = new List<Face3D>
            {
                TestGeometry.CreatePlanarFace(new Point3D(0, 0, 0), new Point3D(1, 0, 0), new Point3D(1, 0.005, 0), new Point3D(0, 0.005, 0))
            };

            // Act
            GeometryQuery.ConformingFreeEdges(faces, Options, out int edges, out int free, out int nonManifold, out List<Segment3D> freeEdges);

            // Assert - the one face uses the surviving segment once: one free edge, not a non-manifold one.
            Assert.Equal(1, edges);
            Assert.Equal(1, free);
            Assert.Equal(0, nonManifold);
            Assert.Single(freeEdges);
            Assert.Equal(1.0, freeEdges[0].GetLength(), 3);
        }

        [Fact]
        public void ConformingFreeEdges_DuplicateFace_CountsAsASeparateFace()
        {
            // Arrange - a closed box plus a duplicate of its bottom face: per-face counting still counts two
            // distinct faces on one sub-edge twice (only one face's repeated use collapses).
            List<Face3D> faces = TestGeometry.CreateClosedBoxFaces();
            faces.Add(TestGeometry.CreatePlanarFace(new Point3D(0, 0, 0), new Point3D(1, 0, 0), new Point3D(1, 1, 0), new Point3D(0, 1, 0)));

            // Act
            GeometryQuery.ConformingFreeEdges(faces, Options, out _, out int free, out int nonManifold);

            // Assert - the bottom rim is now used by three faces (bottom, its copy, the side): non-manifold, not free.
            Assert.Equal(0, free);
            Assert.Equal(4, nonManifold);
        }

        [Fact]
        public void ConformingFreeEdges_NullOrEmptyInput_ReturnsFalse()
        {
            Assert.False(GeometryQuery.ConformingFreeEdges(null, Options, out int edges, out int free, out int nonManifold));
            Assert.Equal(0, edges + free + nonManifold);
            Assert.False(GeometryQuery.ConformingFreeEdges(new List<Face3D>(), null, out edges, out free, out nonManifold));
            Assert.Equal(0, edges + free + nonManifold);
        }

        [Fact]
        public void ClosureSignature3D_LegacyConstructor_LeavesConformingCountUnmeasured()
        {
            // Arrange / Act
            ClosureSignature3D signature = new ClosureSignature3D(2, new[] { 1.0, 1.0 }, 3, 11, 0, 0);

            // Assert
            Assert.Equal(-1, signature.ConformingFreeEdgeCount);
            Assert.Equal(3, signature.NakedEdgeCount);
        }

        [Fact]
        public void ClosureSignature3D_ConformingCount_IsObservationalOnly()
        {
            // Arrange - identical signatures except for the conforming count.
            ClosureSignature3D legacy = new ClosureSignature3D(2, new[] { 1.0, 1.0 }, 3, 11, 0, 0);
            ClosureSignature3D measured = new ClosureSignature3D(2, new[] { 1.0, 1.0 }, 3, 11, 0, 0, 9);
            ClosureSignature3D clean = new ClosureSignature3D(2, new[] { 1.0, 1.0 }, 3, 11, 0, 0, 0);

            // Assert - recorded, but neither regression nor ToString reads it.
            Assert.Equal(9, measured.ConformingFreeEdgeCount);
            Assert.False(measured.IsRegressionOf(clean));
            Assert.False(clean.IsRegressionOf(measured));
            Assert.Equal(legacy.ToString(), measured.ToString());
        }
    }
}
