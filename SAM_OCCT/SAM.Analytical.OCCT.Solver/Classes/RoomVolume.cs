// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;
using M = System.Math;

namespace SAM.Analytical.OCCT.Solver
{
    /// <summary>
    /// Room volume that does not depend on where the building sits. SAM <c>Shell.Volume</c> triangulates and sums from the
    /// world origin, so its relative error grows from 8e-7 near the origin to 1e-2 at 500 km.
    /// </summary>
    internal static class RoomVolume
    {
        /// <summary>Divergence theorem on the polygon loops, measured from a corner of the room. NaN when a face has no outward side.</summary>
        internal static double Of(Shell shell)
        {
            var corner = shell?.Face3Ds?.Select(f => Points(f.GetExternalEdge3D())[0]).FirstOrDefault();
            var local = corner == null ? null : shell.GetMoved(new Vector3D(-corner.X, -corner.Y, -corner.Z)) as Shell;
            if (local == null) return double.NaN;
            double volume = 0;
            var faces = local.Face3Ds;
            for (int i = 0; i < faces.Count; i++)
            {
                var outward = local.Normal(i, true)?.Unit;
                if (outward == null) return double.NaN;
                var loop = Points(faces[i].GetExternalEdge3D());
                double area = Area(loop, outward) - (faces[i].GetInternalEdge3Ds()?.Sum(h => Area(Points(h), outward)) ?? 0);
                volume += area * loop.Average(p => outward.X * p.X + outward.Y * p.Y + outward.Z * p.Z) / 3;
            }
            return volume;
        }

        /// <summary>Face area measured from its own corner, so that it does not change with the position of the building.</summary>
        internal static double Area(Face3D face) => AreaVector(Points(face.GetExternalEdge3D())).Length -
            (face.GetInternalEdge3Ds()?.Sum(h => AreaVector(Points(h)).Length) ?? 0);

        /// <summary>Normal of a planar loop with the enclosed area as its length.</summary>
        internal static Vector3D AreaVector(List<Point3D> loop)
        {
            var sum = new Vector3D(0, 0, 0);
            for (int i = 1; i + 1 < loop.Count; i++)
                sum += new Vector3D(loop[0], loop[i]).CrossProduct(new Vector3D(loop[0], loop[i + 1]));
            return sum * .5;
        }

        private static List<Point3D> Points(IClosedPlanar3D edge) => ((ISegmentable3D)edge).GetPoints();

        private static double Area(List<Point3D> loop, Vector3D normal)
        {
            double sum = 0;
            for (int i = 1; i + 1 < loop.Count; i++)
                sum += new Vector3D(loop[0], loop[i]).CrossProduct(new Vector3D(loop[0], loop[i + 1])).DotProduct(normal);
            return M.Abs(sum) / 2;
        }
    }
}
