// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Geometry.OCCT;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary>
    /// The native build can return the outside of the model as a cell with a negative volume. It is not a room (SAM-BIM/SAM_OCCT#93).
    /// </summary>
    public class OutsideCellTests
    {
        /// <summary>A result whose cells have two faces each: one shared with the next cell and one of their own.</summary>
        private static OcctCellComplexResult Result(params double[] volumes)
        {
            OcctCellComplexResult result = new OcctCellComplexResult();
            for (int i = 0; i < volumes.Length; i++)
            {
                List<OcctCellFace> faces = new List<OcctCellFace> { new OcctCellFace(TestGeometry.CreateUnitQuadFace(), 1), new OcctCellFace(TestGeometry.CreateUnitQuadFace(), 10 + i) };
                result.AddCell(new OcctCell(new Shell(faces.Select(x => x.Face3D).ToList()), volumes[i], null, faces, new Point3D(i, 0, 0)));
            }

            result.BuildFaceAdjacencies();
            return result;
        }

        [Fact]
        public void RemoveOutsideCell_NegativeSumOfTheRooms_LeavesTheRoomsTheirAdjacencyAndHistory()
        {
            // Arrange: the volumes agree within 0.1 %, as after sewing. The outside is the second cell; its faces have the ordinals 2 and 3.
            OcctCellComplexResult result = Result(10, -30.0002, 20);
            result.History = new OcctHistory(3, new[] { 2 }, new[] { new[] { 0, 2, 4 }, new[] { 3, 5 }, new int[0] });

            // Act
            bool removed = result.RemoveOutsideCell(out double volume);

            // Assert
            Assert.True(removed);
            Assert.Equal(-30.0002, volume);
            Assert.Equal(new double[] { 10, 20 }, result.Cells.Select(x => x.Volume));
            OcctCellFaceAdjacency adjacency = Assert.Single(result.FaceAdjacencies);
            Assert.Equal(new[] { 0, 1 }, new[] { adjacency.CellIndex1, adjacency.CellIndex2 });
            Assert.Equal(new[] { 0, 2 }, result.History.ModifiedOrdinals(0));
            Assert.Equal(new[] { 3 }, result.History.ModifiedOrdinals(1));
            Assert.True(result.History.IsDeleted(2));
        }

        [Fact]
        public void RemoveOutsideCell_InvertedRoomBesideARoomOfTheSameSize_KeepsBoth()
        {
            // Arrange: the volumes cancel, but the inverted cell does not enclose the other one.
            OcctCellComplexResult result = new OcctCellComplexResult();
            result.AddCell(new OcctCell(new Shell(new List<Face3D> { Square(0) }), 10));
            result.AddCell(new OcctCell(new Shell(new List<Face3D> { Square(5) }), -10));

            // Act & Assert
            Assert.False(result.RemoveOutsideCell(out _));
            Assert.Equal(2, result.Cells.Count);
        }

        private static Face3D Square(double x)
        {
            return TestGeometry.CreatePlanarFace(new Point3D(x, 0, 0), new Point3D(x + 5, 0, 0), new Point3D(x + 5, 5, 0), new Point3D(x, 5, 0));
        }

        [Theory]
        [InlineData(new double[] { 10, 20 })]
        [InlineData(new double[] { -30 })]
        [InlineData(new double[] { 10, -27.679, 20 })] // an inverted room or a partial envelope: a fault, not the outside
        [InlineData(new double[] { 10, -5, -5 })]
        [InlineData(new double[] { 10, -10, 0 })]
        public void RemoveOutsideCell_AnythingElse_KeepsEveryCell(double[] volumes)
        {
            // Arrange
            OcctCellComplexResult result = Result(volumes);

            // Act & Assert
            Assert.False(result.RemoveOutsideCell(out _));
            Assert.Equal(volumes, result.Cells.Select(x => x.Volume));
        }
    }
}
