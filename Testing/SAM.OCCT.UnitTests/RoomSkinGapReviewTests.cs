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
    }
}
