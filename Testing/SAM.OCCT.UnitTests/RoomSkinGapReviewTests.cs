// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Analytical.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    public class RoomSkinGapReviewTests
    {
        private static Panel Wall(double x, double y = 0, double z = 0, bool flip = false)
        {
            var points = new[] { new Point3D(x,y,z), new Point3D(x,y+4,z),
                new Point3D(x,y+4,z+3), new Point3D(x,y,z+3) };
            if (flip) Array.Reverse(points);
            return Analytical.Create.Panel(new Construction("Test"), PanelType.Wall, new Face3D(new Polygon3D(points)));
        }

        private static Panel Cap(double x, double end, double z)
        {
            var points = new[] { new Point3D(x,0,z), new Point3D(x,4,z),
                new Point3D(end,4,z), new Point3D(end,0,z) };
            return Analytical.Create.Panel(new Construction("Test"), PanelType.Floor, new Face3D(new Polygon3D(points)));
        }

        [Fact]
        public void Scan_OpposingBoundaries_SuggestsOnlyWithSupportingEdges()
        {
            var panels = new[] { Wall(0), Wall(.5312), Cap(0,-2,0), Cap(0,-2,3), Cap(.5312,2,0), Cap(.5312,2,3) };
            var candidate = Assert.Single(RoomSkinGapReview.Scan(panels).Pairs);
            Assert.Equal(.532, candidate.TrialBucket.Value, 8);
            panels[0].SetValue(SolverParameter.BucketSize, .6);
            Assert.Empty(RoomSkinGapReview.Scan(panels).Pairs);
            var pair = Assert.Single(RoomSkinGapReview.Scan(panels, includeCovered:true).Pairs);
            Assert.True(pair.Covered);
            Assert.Null(pair.TrialBucket);
        }

        [Fact]
        public void Scan_NarrowRoom_NeverSuggestsBridgingItsInterior()
        {
            var panels = new[] { Wall(0), Wall(.6), Cap(0,.6,0), Cap(0,.6,3) };
            Assert.Null(Assert.Single(RoomSkinGapReview.Scan(panels).Pairs).TrialBucket);
        }

        private static Panel[] Partition(double x) => new[] { Wall(x), Wall(x+.5312), Cap(x,x-2,0), Cap(x,x-2,3),
            Cap(x+.5312,x+2,0), Cap(x+.5312,x+2,3) };

        [Fact]
        public void Scan_ApprovedPair_CopiesOnlySelectedPanelsAndPreservesIntentionalTwin()
        {
            var a = Partition(0);
            var input = a.Concat(Partition(8)).Reverse().ToArray();
            a[0].SetValue(SolverParameter.Weight, 2.0);
            var key = Assert.Single(RoomSkinGapReview.Scan(a).Pairs).ApprovalKey;
            Assert.NotNull(key);
            var result = RoomSkinGapReview.Scan(input, approvedPairs: new[] { key });
            Assert.Equal(1, result.AppliedCount);
            Assert.Equal(input.Select(p => p.Guid), result.PreparedPanels.Select(p => p.Guid));
            for (int i = 0; i < input.Length; i++)
            {
                if (input[i] != a[0] && input[i] != a[1]) { Assert.Same(input[i], result.PreparedPanels[i]); continue; }
                Assert.NotSame(input[i], result.PreparedPanels[i]);
                Assert.False(input[i].TryGetValue(SolverParameter.BucketSize, out double _));
                Assert.True(result.PreparedPanels[i].TryGetValue(SolverParameter.BucketSize, out double stamp));
                Assert.Equal(.532, stamp);
            }
            Assert.True(result.PreparedPanels.Last().TryGetValue(SolverParameter.Weight, out double weight));
            Assert.Equal(2, weight);
            Assert.Single(RoomSkinGapReview.Scan(result.PreparedPanels).Pairs);
            Assert.Equal(0, RoomSkinGapReview.Scan(input, approvedPairs: new[] { "0", "all" }).AppliedCount);
            Assert.Equal(0, RoomSkinGapReview.Scan(input, maxPairs: 1, approvedPairs: new[] { key }).AppliedCount);
            Assert.Equal(0, RoomSkinGapReview.Scan(input.Append(null), approvedPairs: new[] { key }).AppliedCount);
            a[0].SetValue(SolverParameter.BucketSize, .41);
            Assert.Equal(0, RoomSkinGapReview.Scan(input, approvedPairs: new[] { key }).AppliedCount);
        }

        [Theory]
        [InlineData(.3)]
        [InlineData(.5318)]
        public void Scan_ThirdPanelEvenOutsideSearchRadius_BlocksLocalChange(double other)
        {
            var panels = Partition(0);
            var key = Assert.Single(RoomSkinGapReview.Scan(panels).Pairs).ApprovalKey;
            var input = panels.Append(Wall(other, 3.5)).ToArray();
            var result = RoomSkinGapReview.Scan(input, .5313, approvedPairs: new[] { key });
            Assert.Equal(0, result.AppliedCount);
            Assert.Contains("overlaps", result.ApplicationMessage);
            Assert.Equal(input, result.PreparedPanels);
        }

        [Theory]
        [InlineData(.5, false)]
        [InlineData(.5312, true)]
        [InlineData(.8, false)]
        public void Scan_WallBand_UsesLocalLimits(double gap, bool found)
        {
            var a = Wall(0);
            var b = Wall(gap, flip:true);
            var review = RoomSkinGapReview.Scan(new[] { a, b });
            Assert.Equal(found, review.Pairs.Any());
            if (!found) return;
            var pair = Assert.Single(review.Pairs);
            Assert.Null(pair.TrialBucket);
            Assert.Equal(1, pair.OverlapFraction, 6);
            Assert.Same(pair.First, Assert.Single(RoomSkinGapReview.Scan(new[] { b, a }).Pairs).First);
            a.SetValue(SolverParameter.BucketSize, .6);
            Assert.Empty(RoomSkinGapReview.Scan(new[] { a, b }).Pairs);
        }

        [Fact]
        public void Scan_ObliqueParallelCaps_UsesPlaneDistance()
        {
            Panel Cap(double d)
            {
                var pts = new[] { (0,0), (4,0), (3,3), (0,3) }
                    .Select(p => new Point3D(100 + p.Item1 - .6*d, p.Item2, 20 + .75*p.Item1 + .8*d));
                return Analytical.Create.Panel(new Construction("Test"), PanelType.Floor, new Face3D(new Polygon3D(pts)));
            }
            var pair = Assert.Single(RoomSkinGapReview.Scan(new[] { Cap(0), Cap(.22) }).Pairs);
            Assert.Equal(.22, pair.Gap, 6);
            Assert.Equal(.15, pair.CurrentLimit);
        }

        [Fact]
        public void Scan_PartialOverlapAndInvalidInput_NoSpuriousMatch()
        {
            var a = Wall(0);
            var report = RoomSkinGapReview.Scan(new[] { null, a, Wall(.6, 2) });
            Assert.Empty(report.Pairs);
            Assert.Equal(1, report.Skipped);
            Assert.Throws<ArgumentException>(() => RoomSkinGapReview.Scan(new[] { a, a }));
            Assert.Throws<ArgumentOutOfRangeException>(() => RoomSkinGapReview.Scan(new[] { a }, double.NaN));
        }

        [Fact]
        public void Scan_StackedStoreys_OnlyChecksLocalPairs()
        {
            var panels = Enumerable.Range(0, 1000).SelectMany(i => new[] { Wall(0,0,5*i), Wall(.57,0,5*i) }).ToArray();
            var review = RoomSkinGapReview.Scan(panels, maxPairs: 1000);
            Assert.Equal(1000, review.Pairs.Count);
            Assert.Equal(1000, review.Neighbours);
            Assert.False(review.Truncated);
        }

        [Fact]
        public void Scan_DenseInputs_ReportsIncompleteSearch()
        {
            var panels = new[] { Wall(0), Wall(.6), Wall(.61), Wall(.62) };
            Assert.True(RoomSkinGapReview.Scan(panels, maxPairs: 1).Truncated);
            Assert.True(RoomSkinGapReview.Scan(panels, maxNeighbours: 1).Truncated);
            Assert.True(RoomSkinGapReview.Scan(panels, maxProjections: 1).Truncated);
        }

        [Fact]
        public void CloseTrials_SupportedAndBlockedTrials_ClosesOnlySupported()
        {
            var a = Partition(0);
            var b = Partition(8);
            var input = a.Concat(b).Append(Wall(8.3, 3.5)).ToArray();
            var result = RoomSkinGapReview.CloseTrials(input);
            Assert.Equal(1, result.AppliedCount);
            Assert.Equal(.532, result.LargestApplied);
            Assert.Contains("overlaps", Assert.Single(result.RefusedTrials));
            for (int i = 0; i < input.Length; i++)
            {
                bool closed = input[i] == a[0] || input[i] == a[1];
                Assert.Equal(closed, result.PreparedPanels[i].TryGetValue(SolverParameter.BucketSize, out double _));
                Assert.False(input[i].TryGetValue(SolverParameter.BucketSize, out double _));
            }
            Assert.Equal(0, RoomSkinGapReview.Scan(input).AppliedCount);
        }

        [Fact]
        public void CloseTrials_NoTrialOrUnsupportedInput_AppliesNothing()
        {
            var narrow = new[] { Wall(0), Wall(.6), Cap(0,.6,0), Cap(0,.6,3) };
            var result = RoomSkinGapReview.CloseTrials(narrow);
            Assert.Equal(0, result.AppliedCount);
            Assert.Equal("No trial gaps to close.", result.ApplicationMessage);
            var skipped = RoomSkinGapReview.CloseTrials(Partition(0).Append(null));
            Assert.Equal(0, skipped.AppliedCount);
            Assert.Equal(0, skipped.LargestApplied);
        }

        [Theory]
        [InlineData("pair", "Stopped at the pair limit")]
        [InlineData("neighbour", "Stopped at the neighbour limit")]
        [InlineData("projection", "Stopped at the projection limit")]
        [InlineData("skipped", "Screened 4 of 5 panels. Skipped 1 unsupported panels or failed projections.")]
        [InlineData("single", "Fewer than two supported panels among 2. 1 unsupported. Nothing screened.")]
        public void Scan_IncompleteScreen_ReportsScopeAndReason(string kind, string message)
        {
            // Arrange
            var panels = new[] { Wall(0), Wall(.6), Wall(.61), Wall(.62) };

            // Act
            var review = kind == "pair" ? RoomSkinGapReview.Scan(panels, maxPairs: 1)
                : kind == "neighbour" ? RoomSkinGapReview.Scan(panels, maxNeighbours: 1)
                : kind == "projection" ? RoomSkinGapReview.Scan(panels, maxProjections: 1)
                : kind == "skipped" ? RoomSkinGapReview.CloseTrials(panels.Append(null))
                : RoomSkinGapReview.CloseTrials(new[] { panels[0], null });

            // Assert
            Assert.False(review.Complete);
            Assert.StartsWith(message, review.ScreeningMessage);
            Assert.Equal(0, review.AppliedCount);
        }

        [Fact]
        public void Scan_CompleteScreenWithoutPairs_ReportsCompleteScope()
        {
            // Arrange: two partitions far apart and no opposing faces within the search distance.
            var panels = Partition(0).Take(1).Concat(Partition(8).Take(1)).ToArray();

            // Act
            var review = RoomSkinGapReview.CloseTrials(panels);

            // Assert
            Assert.True(review.Complete);
            Assert.Empty(review.Pairs);
            Assert.Equal("Screened all 2 panels. 0 candidate pairs.", review.ScreeningMessage);
        }
    }
}
