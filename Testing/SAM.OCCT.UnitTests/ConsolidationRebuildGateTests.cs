// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Geometry.OCCT.Solver;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary>
    /// Truth table for <see cref="Panel3DSnapSolver.AcceptConsolidationRebuild"/> - the consolidation-rebuild
    /// acceptance rule hardened in P4 (docs/CELLCOMPLEX_FIRST_HANDOVER.md). Pure and native-free.
    /// The regression baseline is the APPENDED set's own decoded cell/naked counts (the fallback the rebuild
    /// would replace), not the lower pre-append resolve count that previously let a separator-dissolving
    /// rebuild through.
    /// </summary>
    public class ConsolidationRebuildGateTests
    {
        [Fact]
        public void AcceptConsolidationRebuild_KeepsCellsAndNaked_Accepts()
        {
            // The rebuild imprints the separators cleanly: same cells, same (zero) naked as the fallback.
            Assert.True(Panel3DSnapSolver.AcceptConsolidationRebuild(
                rebuiltFaceCount: 40, rebuiltCellCount: 2, rebuiltNakedEdgeCount: 0, appendedCellCount: 2, appendedNakedEdgeCount: 0));
        }

        [Fact]
        public void AcceptConsolidationRebuild_ImprovesCellsAndNaked_Accepts()
        {
            // A strict improvement (more cells formed, fewer naked edges) is of course accepted.
            Assert.True(Panel3DSnapSolver.AcceptConsolidationRebuild(
                rebuiltFaceCount: 60, rebuiltCellCount: 3, rebuiltNakedEdgeCount: 0, appendedCellCount: 2, appendedNakedEdgeCount: 4));
        }

        [Fact]
        public void AcceptConsolidationRebuild_DissolvesSeparator_RejectsFewerCellsThanAppended()
        {
            // The shared-separator-dissolved case: the direct rebuild dissolves a shared separator, forming FEWER cells than the
            // appended fallback (2 rooms -> 1). It must be rejected so the appended set (which keeps both rooms)
            // is retained. Pre-fix this compared against the lower pre-append count and was wrongly accepted.
            Assert.False(Panel3DSnapSolver.AcceptConsolidationRebuild(
                rebuiltFaceCount: 30, rebuiltCellCount: 1, rebuiltNakedEdgeCount: 0, appendedCellCount: 2, appendedNakedEdgeCount: 0));
        }

        [Fact]
        public void AcceptConsolidationRebuild_OpensNakedEdges_Rejects()
        {
            // Same cells but the rebuild opened new naked edges versus the fallback: a regression, rejected.
            Assert.False(Panel3DSnapSolver.AcceptConsolidationRebuild(
                rebuiltFaceCount: 40, rebuiltCellCount: 2, rebuiltNakedEdgeCount: 6, appendedCellCount: 2, appendedNakedEdgeCount: 0));
        }

        [Fact]
        public void AcceptConsolidationRebuild_NoFaces_Rejects()
        {
            // An empty rebuild (native produced nothing usable) is never adopted.
            Assert.False(Panel3DSnapSolver.AcceptConsolidationRebuild(
                rebuiltFaceCount: 0, rebuiltCellCount: 5, rebuiltNakedEdgeCount: 0, appendedCellCount: 2, appendedNakedEdgeCount: 0));
        }

        [Theory]
        // The appended set decodes to nothing (#93): a closed rebuild that keeps the resolved rooms replaces it.
        [InlineData(528, 30, true, 0, 30, true)]
        [InlineData(528, 31, true, 0, 30, true)]
        // A lost room, an open cell, no face or no cell is never adopted.
        [InlineData(528, 29, true, 0, 30, false)]
        [InlineData(528, 30, false, 0, 30, false)]
        [InlineData(0, 30, true, 0, 30, false)]
        [InlineData(528, 0, true, 0, 0, false)]
        // A fallback that has rooms is defended by the ordinary rule only.
        [InlineData(528, 30, true, 1, 30, false)]
        public void AcceptRebuildOfUndecodedSet_Cases_AcceptsOnlyAClosedBuildThatKeepsTheRooms(int faces, int cells, bool closed, int appendedCells, int resolvedCells, bool expected)
        {
            Assert.Equal(expected, Panel3DSnapSolver.AcceptRebuildOfUndecodedSet(faces, cells, closed, appendedCells, resolvedCells));
        }
    }
}
