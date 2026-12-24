// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
using SAM.Geometry.OCCT;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    public class SharedVertexTests
    {
        private static ResolvedCellComplex Box(double lift, bool reverse = false)
        {
            var bottom = new[] { new Point3D(0,0,0), new Point3D(4,0,0), new Point3D(4,3,0), new Point3D(0,3,0) };
            var top = bottom.Select((p,i) => new Point3D(p.X, p.Y, 3 + (i == 2 ? lift : 0))).ToArray();
            var rings = new List<Point3D[]> { bottom.AsEnumerable().Reverse().ToArray(), top };
            for (int i = 0; i < 4; i++)
            {
                int j = (i+1)%4;
                rings.Add(new[] { bottom[i], bottom[j], top[j], top[i] });
            }
            if (reverse) rings.Reverse();
            var faces = rings.Select((r,i) => new ResolvedCellFace(new Face3D(new Polygon3D(r)), i+1,
                new[] { 0 }, new[] { i }) { NativeRing = r.ToList() });
            return new ResolvedCellComplex(Guid.NewGuid(), new[] { new ResolvedCell(0,36,new Point3D(2,1,1)) },
                faces, null, null, 0);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Fit_WarpedNativeRing_ClosesWithoutMutatingSource(bool reverse)
        {
            var input = Box(.00004, reverse);
            var baseline = new Shell(input.Faces.Select(f => f.Face3D).ToList());
            Assert.False(baseline.IsClosed(Tolerance.Distance));
            var snapshot = input.ToJsonObject().ToString();

            var candidate = SharedVertexRepair.Fit(input, out double move);

            Assert.InRange(move, .000009, .000011);
            for (int i = 0; i < candidate.Length; i++)
            {
                var points = ((ISegmentable3D)candidate[i].GetExternalEdge3D()).GetPoints();
                foreach (var source in input.Faces[i].NativeRing)
                    Assert.InRange(points.Min(p => source.Distance(p)), 0, move);
            }
            var shell = new Shell(candidate.ToList());
            Assert.True(shell.IsClosed(Tolerance.Distance));
            Assert.Equal(36.00012, shell.Volume(), 6);
            Assert.Equal(snapshot, input.ToJsonObject().ToString());
            Assert.Equal(3.00004, input.Faces.SelectMany(f => f.NativeRing).Max(p => p.Z), 8);
        }

        [Fact]
        public void Fit_ExcessiveMovement_Refuses()
        {
            Assert.Throws<InvalidOperationException>(() => SharedVertexRepair.Fit(Box(.008), out _));
        }

        [Fact]
        public void Fit_RealGapEvenBelowBudget_DoesNotWeld()
        {
            var input = Box(.00004);
            input.Faces[0].NativeRing[0] = new Point3D(0,3,.00001);
            Assert.Throws<InvalidOperationException>(() => SharedVertexRepair.Fit(input, out _));
        }

        [Fact]
        public void Fit_SerializedComplexWithoutNativeEvidence_Refuses()
        {
            var input = new ResolvedCellComplex(Box(.00004).ToJsonObject());
            Assert.Throws<InvalidOperationException>(() => SharedVertexRepair.Fit(input, out _));
        }

        [Fact]
        public void SameRing_CyclicReversalAcceptedButDifferentCoordinatesRejected()
        {
            var a = Box(0).Faces[1].NativeRing;
            var b = a.Skip(1).Concat(a.Take(1)).Reverse().ToList();
            Assert.True(SharedVertexRepair.SameRing(a,b));
            b[0] = new Point3D(0,0,3.000001);
            Assert.False(SharedVertexRepair.SameRing(a,b));
        }

        [Fact]
        public void WithFlatOrdinals_FaceWithNativeRing_KeepsTheRing()
        {
            // Arrange: a re-ordered decode flatten dropped the ring, and the repair then refused every room (SAM-BIM/SAM_OCCT#93).
            var ring = new List<Point3D> { new Point3D(0, 0, 0), new Point3D(1, 0, 0), new Point3D(1, 1, 0) };
            var face = new ResolvedCellFace(new Face3D(new Polygon3D(ring)), 7, new[] { 0, 1 }, new[] { 3, 4 }) { NativeRing = ring };

            // Act
            var moved = face.WithFlatOrdinals(new[] { 9, 2 });

            // Assert
            Assert.Same(ring, moved.NativeRing);
            Assert.Equal(new[] { 9, 2 }, moved.FlatOrdinals);
            Assert.Equal(new[] { 0, 1 }, moved.OwnerCellIndices);
            Assert.Equal(7, moved.TopologyKey);
        }
    }
}
