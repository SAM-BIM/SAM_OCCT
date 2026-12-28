// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical.OCCT.Solver;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary>Grouping rule of bucketBetweenLevels in SolveRooms. Pure heights, no geometry kernel.</summary>
    public class LevelGroupsTests
    {
        // Lower floors of the Tower example (m above the lowest room).
        private static readonly double[] Tower = { 0, .128156, .144305, .166755, .177728, .19965, .219266, .225801, .226334, .262751, .362691 };

        private static LevelEnd End(int room, double height, double area = 10, bool anchored = false, bool isFixed = false,
            bool stamped = false, int block = 0) =>
            new LevelEnd { Room = room, Height = height, Area = area, Anchored = anchored, Fixed = isFixed, Stamped = stamped, Block = block };

        private static List<LevelEnd> TowerFloors() => Tower.Select((z, i) => End(i, z, i == 5 ? 229 : 20, anchored: i == 0)).ToList();

        [Theory]
        [InlineData(.1, .163041)]
        [InlineData(.22, .362691)]
        [InlineData(.3626, .362691)]
        public void Plan_BucketTooSmall_KeepsWholeGroupAndReportsSmallestBucket(double bucket, double movement)
        {
            var levels = new LevelGroups(TowerFloors());

            var group = Assert.Single(levels.Plan(bucket));

            Assert.Contains(movement.ToString("F6", System.Globalization.CultureInfo.InvariantCulture), group.Refusal);
            double works = levels.SmallestBucket(group.Ends[0], bucket);
            Assert.Equal(.362691, works, 6);
            Assert.Null(Assert.Single(levels.Plan(works)).Refusal);
        }

        [Fact]
        public void Plan_TowerLevels_MergeOntoAnchoredRoomNotLargestLevel()
        {
            var group = Assert.Single(new LevelGroups(TowerFloors()).Plan(.37));

            Assert.Null(group.Refusal);
            Assert.Equal(0, group.Target);
            Assert.Equal(11, group.Ends.Count);
        }

        [Fact]
        public void Plan_ChainOfLevels_DiffersFromGroupFramesThatLeavesOneBehind()
        {
            // Arrange: the seed of GroupFrames is the largest level. The level outside its reach stays while its neighbour leaves.
            var heights = new[] { 0, .2, .4 };
            var areas = new[] { 30.0, 20, 10 };
            var frames = LevelFrame.Cluster(heights.Select((z, i) => new Face3D(new Polygon3D(new[] { new Point3D(0, i, z),
                new Point3D(areas[i], i, z), new Point3D(areas[i], i + 1, z), new Point3D(0, i + 1, z) }))).ToList());

            // Act
            var frameGroups = LevelFrame.GroupFrames(frames, .21);
            var group = Assert.Single(new LevelGroups(heights.Select((z, i) => End(i, z, areas[i]))).Plan(.21));

            // Assert
            Assert.Equal(2, frameGroups.Count);
            Assert.NotNull(group.Refusal);
        }

        [Fact]
        public void Plan_EqualAreas_TakesLowestLevel()
        {
            var group = Assert.Single(new LevelGroups(new[] { End(0, .1), End(1, 0) }).Plan(.2));
            Assert.Equal(0, group.Target);
        }

        [Fact]
        public void Plan_AreasEqualApartFromRounding_TakesLowestLevel()
        {
            var group = Assert.Single(new LevelGroups(new[] { End(0, .1, 20 + 5e-8), End(1, 0, 20) }).Plan(.2));
            Assert.Equal(0, group.Target);
        }

        [Fact]
        public void Plan_PanelCannotFollow_IsNamedEvenWhenTheBucketIsTooSmall()
        {
            var levels = new LevelGroups(new[] { End(0, 0, 100), End(1, .1), End(2, .2) }, (e, z) => e.Height > .15 ? "panel X would exceed its MaxExtend" : null);
            var group = Assert.Single(levels.Plan(.12));
            Assert.Equal("0.200000 m of movement is needed, but panel X would exceed its MaxExtend", group.Refusal);
            Assert.True(double.IsNaN(levels.SmallestBucket(group.Ends[0], .12)));
        }

        [Fact]
        public void Plan_FixedLevelsAlmostEqual_SaysTheyAreNotLevel()
        {
            var group = Assert.Single(new LevelGroups(new[] { End(0, 0, isFixed: true), End(1, .000002, isFixed: true), End(2, .1) }).Plan(.2));
            Assert.Contains("differ by 0.002 mm", group.Refusal);
        }

        [Fact]
        public void Plan_FixedLevel_IsTargetEvenWhenSmaller()
        {
            var group = Assert.Single(new LevelGroups(new[] { End(0, 0, 100), End(1, .1, 5, isFixed: true) }).Plan(.2));
            Assert.Null(group.Refusal);
            Assert.Equal(.1, group.Target);
        }

        [Fact]
        public void Plan_TwoFixedLevels_RefusesWithoutSuggestion()
        {
            var levels = new LevelGroups(new[] { End(0, 0, isFixed: true), End(1, .1), End(2, .15, isFixed: true) });
            var group = Assert.Single(levels.Plan(.2));
            Assert.Contains("cannot move", group.Refusal);
            Assert.True(double.IsNaN(levels.SmallestBucket(group.Ends[0], .2)));
        }

        [Fact]
        public void Plan_UnevenLevel_RefusesTheGroupWithItsReason()
        {
            var uneven = End(1, .1, isFixed: true);
            uneven.Uneven = "not flat";
            var levels = new LevelGroups(new[] { End(0, 0, 100), uneven, End(2, .15) });
            var group = Assert.Single(levels.Plan(.2));
            Assert.Equal("not flat", group.Refusal);
            Assert.True(double.IsNaN(levels.SmallestBucket(group.Ends[0], .2)));
        }

        [Fact]
        public void Plan_BucketBeyondRoomHeight_RefusesFloorAndCeilingOfOneRoom()
        {
            var levels = new LevelGroups(new[] { End(0, 0), End(0, 3), End(1, .1), End(1, 3.1) });
            Assert.Contains("same room", Assert.Single(levels.Plan(5)).Refusal);
            Assert.All(levels.Plan(.2), g => Assert.Null(g.Refusal));
        }

        [Fact]
        public void Plan_OneEndRefused_KeepsBothEndsOfTheRoom()
        {
            // Room 1 would move at both ends. Its ceiling cannot, so the floors stay too.
            var levels = new LevelGroups(new[] { End(0, 0, 50), End(0, 3, 50), End(1, .1), End(1, 3.1) },
                (end, target) => end.Height > 3 ? "blocked" : null);
            var groups = levels.Plan(.2);
            Assert.Equal(2, groups.Count);
            Assert.Contains("other end", groups[0].Refusal);
            Assert.Equal("blocked", groups[1].Refusal);
        }

        [Fact]
        public void Plan_FloorsOnly_MovesWithoutCeilings()
        {
            var group = Assert.Single(new LevelGroups(new[] { End(0, 0, 50), End(0, 3, 50), End(1, .1), End(1, 3) }).Plan(.2));
            Assert.Null(group.Refusal);
            Assert.Equal(0, group.Target);
        }

        [Fact]
        public void Plan_StampedAndDetachedLevels_DoNotTakePart()
        {
            var levels = new LevelGroups(new[] { End(0, 0, stamped: true), End(1, .1), End(2, .2, block: 1) });
            Assert.Empty(levels.Plan(.3));
        }

        [Fact]
        public void Plan_Conflict_RefusesOnlyTheGroupThatCausesIt()
        {
            var ends = new[] { End(0, 0, 50), End(1, .1), End(2, 5, 50), End(3, 5.1) };
            var levels = new LevelGroups(ends, null, after => after(ends[3]) < 5.05
                ? ("clash", new List<LevelEnd> { ends[3] }) : ((string)null, (List<LevelEnd>)null));
            var groups = levels.Plan(.2);
            Assert.Null(groups[0].Refusal);
            Assert.Equal("clash", groups[1].Refusal);
        }

        [Fact]
        public void Plan_RandomLevels_NeverSpreadsCloseLevelsAndIgnoresOrder()
        {
            var random = new Random(47);
            for (int run = 0; run < 400; run++)
            {
                double bucket = .05 + random.NextDouble() * .5;
                var ends = Enumerable.Range(0, 12).SelectMany(i =>
                {
                    double low = random.NextDouble();
                    bool anchored = random.Next(6) == 0;
                    return new[] { End(i, low, 1 + random.Next(4), anchored), End(i, 3 + random.NextDouble(), 1 + random.Next(4), isFixed: anchored) };
                }).ToList();
                string Blocked(LevelEnd e, double target) => Math.Abs(e.Height - target) > .4 ? "reach" : null;
                Dictionary<LevelEnd, double> After(IEnumerable<LevelEnd> input)
                {
                    var groups = new LevelGroups(input, Blocked).Plan(bucket);
                    var moved = groups.Where(g => g.Refusal == null).SelectMany(g => g.Ends.Select(e => (e, g.Target))).ToDictionary(x => x.e, x => x.Target);
                    return ends.ToDictionary(e => e, e => moved.TryGetValue(e, out double z) ? z : e.Height);
                }

                var after = After(ends);
                var shuffled = After(ends.OrderBy(_ => random.Next()).ToList());

                foreach (var a in ends)
                {
                    Assert.Equal(after[a], shuffled[a], 9);
                    Assert.True(Math.Abs(after[a] - a.Height) <= Math.Min(bucket, .4) + 1e-6);
                    if (a.Fixed) Assert.Equal(a.Height, after[a], 6);
                    foreach (var b in ends)
                        if (Math.Abs(a.Height - b.Height) <= bucket)
                            Assert.True(Math.Abs(after[a] - after[b]) <= Math.Abs(a.Height - b.Height) + 1e-6);
                }
            }
        }
    }
}
