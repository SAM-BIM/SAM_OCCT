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
    /// Ranking rules of SAM-BIM/SAM_OCCT#93 (owner decisions of 15 December 2026): the greedy choices of Stage A (snap order and the
    /// weight-tie guard, the opposed-collapse order, the wall-stack and cap dominant, the level-frame seed) must not be decided by
    /// floating-point noise in a ranking key or by the order of the input list. Only the public solver entry points are used, so
    /// these cases also run against the code before the fix.
    /// </summary>
    public class RankingPresentationTests
    {
        private const double Angle = 5 * System.Math.PI / 180;
        private const double VerticalAngle = 20 * System.Math.PI / 180;
        private const double Distance = 1e-6;

        private static Face3D Quad(params Point3D[] points) => TestGeometry.CreatePlanarFace(points);

        /// <summary>A vertical wall in the plane x = <paramref name="x"/>, y from y0 to y1, z from 0 to height.</summary>
        private static Face3D WallX(double x, double y0, double y1, double height = 3.0)
        {
            return Quad(new Point3D(x, y0, 0), new Point3D(x, y1, 0), new Point3D(x, y1, height), new Point3D(x, y0, height));
        }

        /// <summary>A vertical wall in the plane x = <paramref name="x"/> facing the other way (reversed winding).</summary>
        private static Face3D WallXReversed(double x, double y0, double y1, double height = 3.0)
        {
            return Quad(new Point3D(x, y0, 0), new Point3D(x, y0, height), new Point3D(x, y1, height), new Point3D(x, y1, 0));
        }

        /// <summary>A horizontal cap at elevation z over the plan rectangle [x0, x1] x [y0, y1].</summary>
        private static Face3D Cap(double x0, double x1, double y0, double y1, double z)
        {
            return Quad(new Point3D(x0, y0, z), new Point3D(x1, y0, z), new Point3D(x1, y1, z), new Point3D(x0, y1, z));
        }

        private static SnappedPanel Panel(int index, Face3D face, double weight = 1.0, double bucket = 0.3, double range = 0.0)
        {
            return new SnappedPanel(index, face, weight, bucket, 0.5, range);
        }

        private static string Describe(SnappedPanel panel)
        {
            return string.Join(";", SnappedPanel.BoundaryPoints(panel.Face3D)
                .Select(p => string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.#########},{1:0.#########},{2:0.#########}", p.X, p.Y, p.Z))
                .OrderBy(x => x, System.StringComparer.Ordinal));
        }

        [Fact]
        public void OrderForSnap_WeightsEqualUpToNoise_LargerAreaFirstInEveryOrder()
        {
            // Arrange: two walls whose weights differ only in the last bit; the larger wall has the (noise-)lower weight.
            double weight = 0.4109125110244711;
            SnappedPanel large = Panel(0, WallX(0, 0, 4), weight);
            SnappedPanel small = Panel(1, WallX(0.1, 0, 3), System.Math.BitIncrement(weight));

            // Act
            List<SnappedPanel> forward = Panel3DSnapSolver.OrderForSnap(new[] { large, small });
            List<SnappedPanel> reverse = Panel3DSnapSolver.OrderForSnap(new[] { small, large });

            // Assert: the weights tie, so the larger area ranks first in both orders.
            Assert.Same(large, forward[0]);
            Assert.Same(large, reverse[0]);
        }

        [Fact]
        public void OrderForSnap_DistinctWeights_KeepsTheWeightOrder()
        {
            // Arrange: a real weight difference (1e-9 relative) is not noise.
            SnappedPanel light = Panel(0, WallX(0, 0, 4), 0.41);
            SnappedPanel heavy = Panel(1, WallX(0.1, 0, 3), 0.41 * (1 + 1e-9));

            // Act
            List<SnappedPanel> order = Panel3DSnapSolver.OrderForSnap(new[] { light, heavy });

            // Assert
            Assert.Same(heavy, order[0]);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Snap_CandidateHeavierOnlyByNoise_SnapsToTheMidplaneInEveryOrder(bool reversed)
        {
            // Arrange: as above; the noise-heavier wall sorted second and was refused as heavier than its backer.
            double weight = 0.4109125110244711;
            SnappedPanel large = Panel(0, WallX(0, 0, 4), weight);
            SnappedPanel small = Panel(1, WallX(0.1, 0, 3), System.Math.BitIncrement(weight));
            List<SnappedPanel> panels = reversed ? new List<SnappedPanel> { small, large } : new List<SnappedPanel> { large, small };

            // Act
            bool changed = Panel3DSnapSolver.Snap(panels, Angle, Angle, Distance, VerticalAngle, 0.3);

            // Assert: equal weights, so the equal-weight rule moves both onto the midplane x = 0.05.
            Assert.True(changed);
            Assert.All(SnappedPanel.BoundaryPoints(large.Face3D).Concat(SnappedPanel.BoundaryPoints(small.Face3D)), p => Assert.Equal(0.05, p.X, 9));
        }

        [Fact]
        public void SnapOpposedPartitions_CongruentSkinsBesideAnotherWall_SameResultInEveryOrder()
        {
            // Arrange: the two congruent skins of one partition (x = 4.0 and x = 4.1, facing apart) and an unrelated wall far to
            // the east, which makes the model asymmetric. Exactly equal areas: the base kept whichever skin was listed second.
            List<string> results = new List<string>();
            foreach (bool reversed in new[] { false, true })
            {
                SnappedPanel first = Panel(0, WallXReversed(4.0, 0, 5));
                SnappedPanel second = Panel(1, WallX(4.1, 0, 5));
                SnappedPanel other = Panel(2, WallX(20.0, 0, 2));
                List<SnappedPanel> panels = reversed ? new List<SnappedPanel> { other, second, first } : new List<SnappedPanel> { first, second, other };

                // Act
                Panel3DSnapSolver.SnapOpposedPartitions(panels, Angle, Distance);

                // Assert (below): the skins coincide, and the result does not depend on the order.
                Assert.Equal(Describe(first), Describe(second));
                results.Add(Describe(first));
            }

            Assert.Equal(results[0], results[1]);
        }

        [Fact]
        public void ConsolidateWallStacks_CongruentStackBesideAnotherWall_MeetsHalfwayInEveryOrder()
        {
            // Arrange: two congruent parallel walls 0.2 m apart (one stack) and an unrelated wall to the east. Exactly equal
            // areas: the base took whichever member was listed first as the dominant.
            List<string> results = new List<string>();
            foreach (bool reversed in new[] { false, true })
            {
                SnappedPanel a = Panel(0, WallX(4.0, 0, 5));
                SnappedPanel b = Panel(1, WallX(4.2, 0, 5));
                SnappedPanel other = Panel(2, WallX(20.0, 0, 2));
                List<SnappedPanel> panels = reversed ? new List<SnappedPanel> { other, b, a } : new List<SnappedPanel> { a, b, other };

                // Act
                int moved = Panel3DSnapSolver.ConsolidateWallStacks(panels, 0.4, Angle, Distance, VerticalAngle);

                // Assert (below): neither is the dominant one, so both moved half the distance (OD-2), in both orders.
                Assert.Equal(2, moved);
                Assert.Equal(4.1, a.GetBoundingBox().Min.X, 9);
                Assert.Equal(Describe(a), Describe(b));
                results.Add(Describe(a));
            }

            Assert.Equal(results[0], results[1]);
        }

        [Fact]
        public void NormalizeCaps_CongruentCapsBesideAnotherCap_SameBackerInEveryOrder()
        {
            // Arrange: two congruent caps of one level 0.05 m apart and a smaller cap of another level. Exactly equal areas: the
            // base took whichever cap was listed first as the backer.
            List<string> results = new List<string>();
            foreach (bool reversed in new[] { false, true })
            {
                SnappedPanel a = Panel(0, Cap(0, 4, 0, 3, 3.00));
                SnappedPanel b = Panel(1, Cap(5, 9, 0, 3, 3.05));
                SnappedPanel other = Panel(2, Cap(0, 2, 0, 2, 9.0));
                List<SnappedPanel> panels = reversed ? new List<SnappedPanel> { other, b, a } : new List<SnappedPanel> { a, b, other };

                // Act
                Panel3DSnapSolver.NormalizeCaps(panels, Angle, 0.1, Distance, VerticalAngle);

                // Assert (below): both caps on one level, the same level in both orders.
                Assert.Equal(a.GetBoundingBox().Min.Z, b.GetBoundingBox().Min.Z, 9);
                results.Add(Describe(a) + "|" + Describe(b));
            }

            Assert.Equal(results[0], results[1]);
        }

        [Fact]
        public void LevelFrameCluster_EqualAreaCapsDifferingOnlyByNoise_SeedIsTheLowerCapInEveryOrder()
        {
            // Arrange: two skins of one slab 0.1 m apart, the upper one larger by 1e-12 m2 (floating-point noise).
            Face3D lower = Cap(0, 5, 0, 4, 12.24);
            Face3D upper = Cap(0, 5 + 2.5e-13, 0, 4, 12.34);

            // Act
            LevelFrame forward = Assert.Single(LevelFrame.Cluster(new List<Face3D> { lower, upper }));
            LevelFrame reverse = Assert.Single(LevelFrame.Cluster(new List<Face3D> { upper, lower }));

            // Assert: the tie is broken by elevation, not by the noise.
            Assert.Equal(12.24, forward.Elevation, 9);
            Assert.Equal(12.24, reverse.Elevation, 9);
        }

        /// <summary>The two slopes of a gable (each its own level frame), ridge along Y at x = 5, moved by (dx, dy, dz).</summary>
        private static List<Face3D> Gable(double dx, double dy, double dz)
        {
            return new List<Face3D>
            {
                Quad(new Point3D(dx, dy, 3 + dz), new Point3D(5 + dx, dy, 6 + dz), new Point3D(5 + dx, 8 + dy, 6 + dz), new Point3D(dx, 8 + dy, 3 + dz)),
                Quad(new Point3D(5 + dx, dy, 6 + dz), new Point3D(10 + dx, dy, 4 + dz), new Point3D(10 + dx, 8 + dy, 4 + dz), new Point3D(5 + dx, 8 + dy, 6 + dz)),
            };
        }

        [Theory]
        [InlineData(100.0, 0.0, 0.0)]
        [InlineData(-100.0, 0.0, 0.0)]
        [InlineData(0.0, -5000.0, 40.0)]
        public void LevelFrameClusterAndGroupFrames_TiltedFramesTranslated_KeepTheirOrder(double dx, double dy, double dz)
        {
            // Arrange: an elevation measured from the world origin along each slope's own normal reorders the slopes when the model
            // is translated in plan.
            List<LevelFrame> frames = LevelFrame.Cluster(Gable(0, 0, 0));
            List<LevelFrame> moved = LevelFrame.Cluster(Gable(dx, dy, dz));

            // Act
            List<LevelGroup> groups = LevelFrame.GroupFrames(frames, 0.21);
            List<LevelGroup> movedGroups = LevelFrame.GroupFrames(moved, 0.21);

            // Assert: slope for slope the same order, for the frames and for their groups.
            Assert.Equal(2, frames.Count);
            Assert.Equal(frames.Select(x => System.Math.Round(x.Normal.X, 6)), moved.Select(x => System.Math.Round(x.Normal.X, 6)));
            Assert.Equal(groups.Select(x => System.Math.Round(x.Normal.X, 6)), movedGroups.Select(x => System.Math.Round(x.Normal.X, 6)));
        }
    }
}
