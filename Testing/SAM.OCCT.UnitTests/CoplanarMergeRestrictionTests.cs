// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Geometry.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary>
    /// Unit tests for the #95 cell-set restriction of the coplanar post-merge (<see cref="PostMergeGuard.RestrictToCellSets"/>):
    /// the room key of each pre-merge face read from the decode's flat ordinals, the selection of merge groups that combine
    /// faces of different rooms, and the in-place revert with its hop.
    /// <para>
    /// The model is room A (cell 0, x 0..2) with room B (cell 1, x 2..3, y 0..1) against A's east wall. Pre-merge faces:
    /// 0 = B's partition piece in A's block, 1 = the same piece in B's block, 2 = A's envelope strip next to the
    /// partition (x 2, y 1..2), 3 and 4 = A's floor in two pieces, 5 = B's floor.
    /// </para>
    /// </summary>
    public class CoplanarMergeRestrictionTests
    {
        private static Face3D Quad(Point3D a, Point3D b, Point3D c, Point3D d) { return TestGeometry.CreatePlanarFace(a, b, c, d); }

        private static Face3D WallX(double x, double y0, double y1) { return Quad(new Point3D(x, y0, 0), new Point3D(x, y1, 0), new Point3D(x, y1, 1), new Point3D(x, y0, 1)); }

        private static Face3D Floor(double x0, double x1, double y0, double y1) { return Quad(new Point3D(x0, y0, 0), new Point3D(x1, y0, 0), new Point3D(x1, y1, 0), new Point3D(x0, y1, 0)); }

        private static List<Face3D> PreMerge()
        {
            return new List<Face3D>
            {
                WallX(2, 0, 1), WallX(2, 0, 1), WallX(2, 1, 2),
                Floor(0, 1, 0, 2), Floor(1, 2, 0, 2), Floor(2, 3, 0, 1)
            };
        }

        private static ResolvedCellFace Face(int key, Face3D geometry, int[] owners, int[] flat) { return new ResolvedCellFace(geometry, key, owners, flat); }

        private static ResolvedCellComplex Complex(List<Face3D> pre, params ResolvedCellFace[] faces)
        {
            return new ResolvedCellComplex(
                Guid.Empty,
                new[] { new ResolvedCell(0, 4, new Point3D(1, 1, 0.5)), new ResolvedCell(1, 1, new Point3D(2.5, 0.5, 0.5)) },
                faces.Length != 0 ? faces : new[]
                {
                    Face(1, pre[0], new[] { 0, 1 }, new[] { 0, 1 }),
                    Face(2, pre[2], new[] { 0 }, new[] { 2 }),
                    Face(3, pre[3], new[] { 0 }, new[] { 3 }),
                    Face(4, pre[4], new[] { 0 }, new[] { 4 }),
                    Face(5, pre[5], new[] { 1 }, new[] { 5 })
                },
                new[] { new ResolvedFaceAdjacency(1, 0, 1) },
                null,
                0);
        }

        private static SourceMap Hop(params int[] output)
        {
            SourceMap hop = new SourceMap();
            for (int i = 0; i < output.Length; i++)
            {
                hop.Record(i, new FaceKey(output[i]), Provenance.Resolved);
            }

            return hop;
        }

        // ---- Room keys ----

        [Fact]
        public void TryCellSetKeys_PartitionCopyAndEnvelopeStrip_GetDifferentKeys()
        {
            // Arrange
            List<Face3D> pre = PreMerge();

            // Act
            bool available = PostMergeGuard.TryCellSetKeys(Complex(pre), pre.Count, out string[] keys);

            // Assert - A's partition copy, B's partition copy and A's envelope strip each bound a different cell set or owner.
            Assert.True(available);
            Assert.NotEqual(keys[0], keys[2]);
            Assert.NotEqual(keys[0], keys[1]);
            Assert.NotEqual(keys[1], keys[2]);
        }

        [Fact]
        public void TryCellSetKeys_SameCellSameCellSet_SameKey()
        {
            // Arrange
            List<Face3D> pre = PreMerge();

            // Act
            PostMergeGuard.TryCellSetKeys(Complex(pre), pre.Count, out string[] keys);

            // Assert - both floor pieces of A, and A's envelope strip, bound A alone; B's floor bounds B alone.
            Assert.Equal(keys[3], keys[4]);
            Assert.Equal(keys[2], keys[3]);
            Assert.NotEqual(keys[4], keys[5]);
        }

        [Fact]
        public void TryCellSetKeys_FaceNotAddressedByTheDecode_GetsAKeyOfItsOwn()
        {
            // Arrange - face 4 is not addressed by any cell face (a TopologyKey 0 face, for example).
            List<Face3D> pre = PreMerge();
            ResolvedCellComplex complex = Complex(pre,
                Face(1, pre[0], new[] { 0, 1 }, new[] { 0, 1 }),
                Face(2, pre[2], new[] { 0 }, new[] { 2 }),
                Face(3, pre[3], new[] { 0 }, new[] { 3 }),
                Face(5, pre[5], new[] { 1 }, new[] { 5 }));

            // Act
            bool available = PostMergeGuard.TryCellSetKeys(complex, pre.Count, out string[] keys);

            // Assert
            Assert.True(available);
            Assert.Equal(pre.Count, keys.Distinct().Count() + 1); // only the two A faces 2 and 3 share a key
            Assert.DoesNotContain(keys.Where((key, i) => i != 4), key => key == keys[4]);
        }

        [Theory]
        [InlineData(6)]  // past the pre-merge list
        [InlineData(3)]  // addressed twice
        public void TryCellSetKeys_InvalidFaceOrdinal_ClaimsNoLineage(int ordinal)
        {
            // Arrange
            List<Face3D> pre = PreMerge();
            ResolvedCellComplex complex = Complex(pre,
                Face(1, pre[0], new[] { 0, 1 }, new[] { 0, 1 }),
                Face(2, pre[2], new[] { 0 }, new[] { 2 }),
                Face(3, pre[3], new[] { 0 }, new[] { 3 }),
                Face(4, pre[4], new[] { 0 }, new[] { ordinal }),
                Face(5, pre[5], new[] { 1 }, new[] { 5 }));

            // Act
            bool available = PostMergeGuard.TryCellSetKeys(complex, pre.Count, out string[] keys);

            // Assert
            Assert.False(available);
            Assert.Null(keys);
        }

        [Fact]
        public void TryCellSetKeys_OwnersAndOrdinalsMisaligned_ClaimsNoLineage()
        {
            // Arrange
            List<Face3D> pre = PreMerge();
            ResolvedCellComplex complex = Complex(pre, Face(1, pre[0], new[] { 0, 1 }, new[] { 0 }));

            // Act / Assert
            Assert.False(PostMergeGuard.TryCellSetKeys(complex, pre.Count, out _));
        }

        [Fact]
        public void TryCellSetKeys_NegativeOrdinal_IsNotInTheFlattenAndIsSkipped()
        {
            // Arrange
            List<Face3D> pre = PreMerge();
            ResolvedCellComplex complex = Complex(pre,
                Face(1, pre[0], new[] { 0, 1 }, new[] { 0, -1 }),
                Face(2, pre[2], new[] { 0 }, new[] { 2 }));

            // Act
            bool available = PostMergeGuard.TryCellSetKeys(complex, pre.Count, out string[] keys);

            // Assert - face 1 is not addressed, so it keeps a key of its own.
            Assert.True(available);
            Assert.NotEqual(keys[0], keys[1]);
        }

        // ---- Group selection ----

        [Fact]
        public void CrossCellSetGroups_PartitionCopyAndEnvelope_IsSelected_SameRoomFloorIsNot()
        {
            // Arrange - merged 0 fuses A's partition copy with A's envelope strip; merged 2 fuses A's two floor pieces.
            List<Face3D> pre = PreMerge();
            PostMergeGuard.TryCellSetKeys(Complex(pre), pre.Count, out string[] keys);
            Dictionary<int, List<int>> inputsOf = PostMergeGuard.GroupsOf(Hop(0, 1, 0, 2, 2, 3));

            // Act
            HashSet<int> cross = PostMergeGuard.CrossCellSetGroups(inputsOf, keys);

            // Assert
            Assert.Equal(new[] { 0 }, cross.OrderBy(x => x));
        }

        [Fact]
        public void CrossCellSetGroups_FloorsOfTwoRooms_IsSelected()
        {
            // Arrange - merged 3 fuses A's floor piece 4 with B's floor 5.
            List<Face3D> pre = PreMerge();
            PostMergeGuard.TryCellSetKeys(Complex(pre), pre.Count, out string[] keys);
            Dictionary<int, List<int>> inputsOf = PostMergeGuard.GroupsOf(Hop(0, 1, 2, 3, 4, 4));

            // Act
            HashSet<int> cross = PostMergeGuard.CrossCellSetGroups(inputsOf, keys);

            // Assert
            Assert.Equal(new[] { 4 }, cross.OrderBy(x => x));
        }

        [Fact]
        public void CrossCellSetGroups_SingleInputGroupsAndNullInputs_SelectNothing()
        {
            // Arrange
            Dictionary<int, List<int>> inputsOf = PostMergeGuard.GroupsOf(Hop(0, 1, 2));

            // Act / Assert
            Assert.Empty(PostMergeGuard.CrossCellSetGroups(inputsOf, new[] { "a", "b", "c" }));
            Assert.Empty(PostMergeGuard.CrossCellSetGroups(null, new[] { "a" }));
            Assert.Empty(PostMergeGuard.CrossCellSetGroups(inputsOf, null));
        }

        // ---- Restriction ----

        [Fact]
        public void RestrictToCellSets_PartitionCopyFusedWithEnvelope_RevertsThatGroupInPlaceAndKeepsTheSameRoomFloor()
        {
            // Arrange - the kernel fused 0+2 (cross-room) and 3+4 (A's floor).
            List<Face3D> pre = PreMerge();
            Face3D partitionAndStrip = WallX(2, 0, 2);
            Face3D floorA = Floor(0, 2, 0, 2);
            List<Face3D> merged = new List<Face3D> { partitionAndStrip, pre[1], floorA, pre[5] };

            // Act
            PostMergeGuard.CellSetRestriction restriction = PostMergeGuard.RestrictToCellSets(pre, merged, Hop(0, 1, 0, 2, 2, 3), Complex(pre));

            // Assert - first appearance order: the reverted group's faces at its own position, the rest unchanged.
            Assert.True(restriction.LineageAvailable);
            Assert.Equal(2, restriction.GroupCount);
            Assert.Equal(1, restriction.RevertedGroupCount);
            Assert.Equal(1, restriction.RemainingGroupCount);
            Assert.Equal(new[] { pre[0], pre[2], pre[1], floorA, pre[5] }, restriction.Faces);
            Assert.Equal(new[] { 0 }, restriction.Hop.FacesOf(0).Select(x => x.Value));
            Assert.Equal(new[] { 2 }, restriction.Hop.FacesOf(1).Select(x => x.Value));
            Assert.Equal(new[] { 1 }, restriction.Hop.FacesOf(2).Select(x => x.Value));
            Assert.Equal(new[] { 3 }, restriction.Hop.FacesOf(3).Select(x => x.Value));
            Assert.Equal(new[] { 3 }, restriction.Hop.FacesOf(4).Select(x => x.Value));
            Assert.Equal(new[] { 4 }, restriction.Hop.FacesOf(5).Select(x => x.Value));
        }

        [Fact]
        public void RestrictToCellSets_Hop_CoversEveryPreMergeOrdinalExactlyOnce()
        {
            // Arrange
            List<Face3D> pre = PreMerge();
            List<Face3D> merged = new List<Face3D> { WallX(2, 0, 2), pre[1], Floor(0, 3, 0, 2) };

            // Act - 0+2 and 3+4+5 both cross rooms.
            PostMergeGuard.CellSetRestriction restriction = PostMergeGuard.RestrictToCellSets(pre, merged, Hop(0, 1, 0, 2, 2, 2), Complex(pre));

            // Assert
            Assert.Equal(0, restriction.RemainingGroupCount);
            Assert.Equal(pre.Count, restriction.Faces.Count);
            for (int i = 0; i < pre.Count; i++)
            {
                FaceKey key = Assert.Single(restriction.Hop.FacesOf(i));
                Assert.Same(pre[i], restriction.Faces[key.Value]);
            }
        }

        [Fact]
        public void RestrictToCellSets_EveryGroupWithinOneRoom_KeepsTheKernelMergeUnchanged()
        {
            // Arrange
            List<Face3D> pre = PreMerge();
            List<Face3D> merged = new List<Face3D> { pre[0], pre[1], pre[2], Floor(0, 2, 0, 2), pre[5] };
            SourceMap hop = Hop(0, 1, 2, 3, 3, 4);

            // Act
            PostMergeGuard.CellSetRestriction restriction = PostMergeGuard.RestrictToCellSets(pre, merged, hop, Complex(pre));

            // Assert
            Assert.True(restriction.LineageAvailable);
            Assert.Equal(0, restriction.RevertedGroupCount);
            Assert.Equal(1, restriction.RemainingGroupCount);
            Assert.Equal(merged, restriction.Faces);
            Assert.Same(hop, restriction.Hop);
        }

        [Fact]
        public void RestrictToCellSets_NoHistory_IsNotRestricted()
        {
            // Arrange
            List<Face3D> pre = PreMerge();
            List<Face3D> merged = new List<Face3D> { WallX(2, 0, 2), pre[1], Floor(0, 3, 0, 2) };

            // Act
            PostMergeGuard.CellSetRestriction restriction = PostMergeGuard.RestrictToCellSets(pre, merged, null, Complex(pre));

            // Assert
            Assert.False(restriction.LineageAvailable);
            Assert.Equal(merged, restriction.Faces);
            Assert.Null(restriction.Hop);
        }

        [Fact]
        public void RestrictToCellSets_MisalignedLineage_IsNotRestricted()
        {
            // Arrange
            List<Face3D> pre = PreMerge();
            List<Face3D> merged = new List<Face3D> { WallX(2, 0, 2), pre[1], pre[3], pre[4], pre[5] };
            ResolvedCellComplex misaligned = Complex(pre, Face(1, pre[0], new[] { 0, 1 }, new[] { 0 }));

            // Act
            PostMergeGuard.CellSetRestriction restriction = PostMergeGuard.RestrictToCellSets(pre, merged, Hop(0, 1, 0, 2, 3, 4), misaligned);

            // Assert
            Assert.False(restriction.LineageAvailable);
            Assert.Equal(1, restriction.GroupCount);
            Assert.Equal(0, restriction.RevertedGroupCount);
            Assert.Equal(merged, restriction.Faces);
        }

        [Fact]
        public void RestrictToCellSets_RevertedFaceAlsoFeedsAKeptFace_RevertsEveryGroup()
        {
            // Arrange - pre 2 feeds the cross-room group 0 (with pre 0) and the same-room group 2 (with pre 3).
            List<Face3D> pre = PreMerge();
            List<Face3D> merged = new List<Face3D> { WallX(2, 0, 2), pre[1], Floor(0, 1, 0, 2), pre[4], pre[5] };
            SourceMap hop = Hop(0, 1, 0, 2, 3, 4);
            hop.Record(2, new FaceKey(2), Provenance.Resolved);

            // Act
            PostMergeGuard.CellSetRestriction restriction = PostMergeGuard.RestrictToCellSets(pre, merged, hop, Complex(pre));

            // Assert
            Assert.True(restriction.LineageAvailable);
            Assert.Equal(restriction.GroupCount, restriction.RevertedGroupCount);
            Assert.Equal(0, restriction.RemainingGroupCount);
            Assert.Equal(pre, restriction.Faces);
        }

        [Fact]
        public void TryComposePostMerge_RestrictedHop_IsComposedInsteadOfTheKernelHistory()
        {
            // Arrange - an accepted guard has no repaired hop; the restriction's hop must be used.
            List<Face3D> pre = PreMerge();
            List<Face3D> merged = new List<Face3D> { WallX(2, 0, 2), pre[1], Floor(0, 2, 0, 2), pre[5] };
            PostMergeGuard.CellSetRestriction restriction = PostMergeGuard.RestrictToCellSets(pre, merged, Hop(0, 1, 0, 2, 2, 3), Complex(pre));
            PostMergeGuard.Result guard = new PostMergeGuard.Result { Faces = restriction.Faces, Outcome = PostMergeGuardOutcome.Accepted };
            SourceMap historyMap = PostMergeGuard.IdentityHop(pre.Count);
            double maxTolerance = 0;

            // Act
            bool usable = ResolveStage.TryComposePostMerge(guard, null, ref historyMap, ref maxTolerance, new SolverDiagnostics(), restriction.Hop);

            // Assert
            Assert.True(usable);
            Assert.Equal(new[] { 1 }, historyMap.FacesOf(2).Select(x => x.Value));
            Assert.Equal(new[] { 3 }, historyMap.FacesOf(4).Select(x => x.Value));
        }

        [Fact]
        public void DiagnosticCode_CoplanarMergeRestricted_IsAppendedAfterTheExistingCodes()
        {
            Assert.Equal(27, (int)DiagnosticCode.CoplanarMergeOwnershipUnverified);
            Assert.Equal(28, (int)DiagnosticCode.CoplanarMergeRestricted);
        }
    }
}
