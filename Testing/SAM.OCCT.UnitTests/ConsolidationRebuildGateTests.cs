// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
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
        // The appended set decodes to nothing, or to fewer rooms than were resolved (#93): a closed rebuild that keeps the resolved rooms replaces it.
        [InlineData(528, 30, true, 0, 30, true)]
        [InlineData(528, 31, true, 0, 30, true)]
        [InlineData(528, 42, true, 19, 42, true)]
        [InlineData(528, 42, true, 41, 42, true)]
        // A lost room, an open cell, no face or no cell is never adopted.
        [InlineData(528, 29, true, 0, 30, false)]
        [InlineData(528, 30, false, 0, 30, false)]
        [InlineData(0, 30, true, 0, 30, false)]
        [InlineData(528, 0, true, 0, 0, false)]
        [InlineData(528, 41, true, 19, 42, false)]
        [InlineData(528, 42, false, 19, 42, false)]
        // A fallback that keeps the rooms is defended by the ordinary rule only.
        [InlineData(528, 30, true, 30, 30, false)]
        public void AcceptRebuildOfLossySet_Cases_AcceptsOnlyAClosedBuildThatKeepsTheRooms(int faces, int cells, bool closed, int appendedCells, int resolvedCells, bool expected)
        {
            Assert.Equal(expected, Panel3DSnapSolver.AcceptRebuildOfLossySet(faces, cells, closed, appendedCells, resolvedCells));
        }

        [Theory]
        [InlineData(new[] { 617.0, 75.0, 61.0 }, false)]
        [InlineData(new[] { 61.0, 617.0, 75.1 }, false)]        // the same rooms in another order
        [InlineData(new[] { 75.0, 61.0 }, true)]                // a room lost
        [InlineData(new[] { 3747.0, 75.0, 61.0 }, true)]        // a room lost and the envelope of several counted instead
        [InlineData(new[] { 617.0, 40.0, 35.0, 61.0 }, false)]  // a retained face divides a room
        public void LosesClosedRooms_DecodeWithRetainedFaces_ComparesCountAndVolumes(double[] appended, bool expected)
        {
            Assert.Equal(expected, Panel3DSnapSolver.LosesClosedRooms(new List<double> { 75, 617, 61 }, new List<double>(appended)));
        }

        [Theory]
        [InlineData(4.0, 0.0, 4.0, false)] // the east wall of the room
        [InlineData(4.0, 0.0, 5.0, false)] // the same wall, running on 1 m outside: the build trims that part
        [InlineData(2.0, 1.0, 3.0, true)]  // a wall standing free in the middle of the room
        [InlineData(6.0, 0.0, 4.0, true)]  // a wall beside the room
        public void AnyLoose_RetainedWall_IsLooseWhenItBoundsNoRoom(double x, double start, double end, bool loose)
        {
            // Arrange: a room of 4 x 4 x 3 m.
            Point3D P(double px, double py, double pz) => new Point3D(px, py, pz);
            Face3D Quad(Point3D a, Point3D b, Point3D c, Point3D d) => TestGeometry.CreatePlanarFace(a, b, c, d);
            Shell room = new Shell(new List<Face3D>
            {
                Quad(P(0, 0, 0), P(4, 0, 0), P(4, 4, 0), P(0, 4, 0)),
                Quad(P(0, 0, 3), P(4, 0, 3), P(4, 4, 3), P(0, 4, 3)),
                Quad(P(0, 0, 0), P(4, 0, 0), P(4, 0, 3), P(0, 0, 3)),
                Quad(P(0, 4, 0), P(4, 4, 0), P(4, 4, 3), P(0, 4, 3)),
                Quad(P(0, 0, 0), P(0, 4, 0), P(0, 4, 3), P(0, 0, 3)),
                Quad(P(4, 0, 0), P(4, 4, 0), P(4, 4, 3), P(4, 0, 3)),
            });
            Face3D wall = Quad(P(x, start, 0), P(x, end, 0), P(x, end, 3), P(x, start, 3));

            // Act
            bool result = Panel3DSnapSolver.AnyLoose(new List<Face3D> { wall }, new List<SolverCell> { new SolverCell(0, 48, room.GetBoundingBox().GetCentroid(), room) }, new OcctBuildOptions());

            // Assert
            Assert.Equal(loose, result);
        }

        [Theory]
        [InlineData(4.0, 0.0, 4.0, false)] // the east wall of the room: the rooms already have it
        [InlineData(2.0, 1.0, 3.0, true)]  // a wall standing free in the middle of the room
        [InlineData(2.0, 0.0, 3.0, true)]  // a wall from the south wall of the room that ends inside it
        [InlineData(6.0, 0.0, 4.0, false)] // a wall beside the room
        public void InsideARoom_RetainedWall_IsFoundWhenItStandsInTheRoomWithoutBoundingIt(double x, double start, double end, bool inside)
        {
            // Arrange: a room of 4 x 4 x 3 m.
            Point3D P(double px, double py, double pz) => new Point3D(px, py, pz);
            Face3D Quad(Point3D a, Point3D b, Point3D c, Point3D d) => TestGeometry.CreatePlanarFace(a, b, c, d);
            Shell room = new Shell(new List<Face3D>
            {
                Quad(P(0, 0, 0), P(4, 0, 0), P(4, 4, 0), P(0, 4, 0)),
                Quad(P(0, 0, 3), P(4, 0, 3), P(4, 4, 3), P(0, 4, 3)),
                Quad(P(0, 0, 0), P(4, 0, 0), P(4, 0, 3), P(0, 0, 3)),
                Quad(P(0, 4, 0), P(4, 4, 0), P(4, 4, 3), P(0, 4, 3)),
                Quad(P(0, 0, 0), P(0, 4, 0), P(0, 4, 3), P(0, 0, 3)),
                Quad(P(4, 0, 0), P(4, 4, 0), P(4, 4, 3), P(4, 0, 3)),
            });
            Face3D wall = Quad(P(x, start, 0), P(x, end, 0), P(x, end, 3), P(x, start, 3));

            // Act
            List<int> result = Panel3DSnapSolver.InsideARoom(new List<Face3D> { wall }, new List<SolverCell> { new SolverCell(0, 48, room.GetBoundingBox().GetCentroid(), room) }, new OcctBuildOptions());

            // Assert
            Assert.Equal(inside ? new[] { 0 } : new int[0], result);
        }

        [Fact]
        public void AnyLoose_NoRetainedFace_IsFalse()
        {
            Assert.False(Panel3DSnapSolver.AnyLoose(new List<Face3D>(), new List<SolverCell>(), new OcctBuildOptions()));
        }
    }
}
