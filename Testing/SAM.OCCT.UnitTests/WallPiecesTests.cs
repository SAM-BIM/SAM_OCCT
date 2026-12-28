// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical.OCCT.Solver;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary>Joining wall pieces of one room before levels are merged.</summary>
    public class WallPiecesTests
    {
        private static readonly Vector3D Up = new Vector3D(0, 0, 1);
        private static Face3D Face(params double[] c) => new Face3D(new Polygon3D(
            Enumerable.Range(0, c.Length / 3).Select(i => new Point3D(c[3*i], c[3*i+1], c[3*i+2])).ToList()));
        private static List<Point3D> Points(Shell shell) => shell.Face3Ds.SelectMany(f => ((ISegmentable3D)f.GetExternalEdge3D()).GetPoints()).ToList();

        // 4 x 3 x 3 m room. The wall at x = 4 is given by the caller, the walls beside it with the points at its cuts.
        private static List<Face3D> Room(double cut) => new List<Face3D>
        {
            Face(0,0,0, 0,3,0, 4,3,0, 4,0,0), Face(0,0,3, 4,0,3, 4,3,3, 0,3,3), Face(0,3,0, 0,0,0, 0,0,3, 0,3,3),
            Face(0,0,0, 4,0,0, 4,0,cut, 4,0,3, 0,0,3), Face(4,3,0, 0,3,0, 0,3,3, 4,3,3, 4,3,cut)
        };

        [Fact]
        public void Join_StripBelowSharedWall_LeavesOneWallWithoutExtraPoints()
        {
            var faces = Room(.15);
            faces.Add(Face(4,0,0, 4,3,0, 4,3,.15, 4,0,.15));
            faces.Add(Face(4,0,.15, 4,3,.15, 4,3,3, 4,0,3));

            var joined = WallPieces.Join(new Shell(faces), Up);

            Assert.Equal(6, joined.Face3Ds.Count);
            Assert.Equal(24, Points(joined).Count);
            Assert.All(Points(joined), p => Assert.True(p.Z == 0 || p.Z == 3));
            Assert.Equal(36, RoomVolume.Of(joined), 9);
        }

        [Fact]
        public void Join_StripAroundNarrowerNeighbour_JoinsBothPieces()
        {
            // The neighbour covers y 0 to 2 above 0.15 m. The rest of the wall is one L-shaped piece.
            var faces = Room(.15);
            faces.Add(Face(4,0,0, 4,3,0, 4,3,3, 4,2,3, 4,2,.15, 4,0,.15));
            faces.Add(Face(4,0,.15, 4,2,.15, 4,2,3, 4,0,3));
            var joined = WallPieces.Join(new Shell(faces), Up);
            Assert.Equal(6, joined.Face3Ds.Count);
            Assert.Equal(36, RoomVolume.Of(joined), 9);
        }

        [Fact]
        public void Join_StepInsideTheRoom_KeepsItsCorners()
        {
            // The floor rises to 1 m between x = 2 and 4.
            var room = new Shell(new List<Face3D>
            {
                Face(0,0,0, 0,3,0, 2,3,0, 2,0,0), Face(2,0,1, 2,3,1, 4,3,1, 4,0,1), Face(2,0,0, 2,3,0, 2,3,1, 2,0,1),
                Face(0,0,3, 4,0,3, 4,3,3, 0,3,3), Face(0,3,0, 0,0,0, 0,0,3, 0,3,3), Face(4,0,1, 4,3,1, 4,3,3, 4,0,3),
                Face(0,0,0, 2,0,0, 2,0,1, 4,0,1, 4,0,3, 0,0,3), Face(2,3,0, 0,3,0, 0,3,3, 4,3,3, 4,3,1, 2,3,1)
            });
            Assert.Same(room, WallPieces.Join(room, Up));
        }

        [Fact]
        public void Join_WallsSideBySide_StaySeparate()
        {
            var faces = new List<Face3D>
            {
                Face(0,0,0, 0,3,0, 4,3,0, 4,1,0, 4,0,0), Face(0,0,3, 4,0,3, 4,1,3, 4,3,3, 0,3,3), Face(0,3,0, 0,0,0, 0,0,3, 0,3,3),
                Face(0,0,0, 4,0,0, 4,0,3, 0,0,3), Face(4,3,0, 0,3,0, 0,3,3, 4,3,3),
                Face(4,0,0, 4,1,0, 4,1,3, 4,0,3), Face(4,1,0, 4,3,0, 4,3,3, 4,1,3)
            };
            var room = new Shell(faces);
            Assert.Same(room, WallPieces.Join(room, Up));
        }
    }
}
