// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT;
using SAM.Geometry.OCCT.Native;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;

using GeometryQuery = SAM.Geometry.OCCT.Query;

namespace SAM.Analytical.OCCT.Solver
{
    /// <summary>
    /// The order-independent free-edge count of the published faces, without the faces that say nothing about the rooms.
    /// The solver publishes an input face that it could not use as a separate face, for example the second skin of a roof. When
    /// such a face touches nothing, the native check does not count its edges, because it looks for free edges in shells
    /// only. The conforming count includes them, so the two counts can be compared only without these faces.
    /// </summary>
    internal static class RoomClosure
    {
        /// <summary>
        /// The free edges of <paramref name="face3Ds"/> without the detached ones. A face is detached when it shares no edge with
        /// another face and lies outside every cell. A face with a part inside a cell always counts, and so do faces that
        /// hang together: they can be a room that leaks. When a cell is not closed, inside and outside are not known and every
        /// face counts.
        /// </summary>
        /// <param name="face3Ds">The published faces.</param>
        /// <param name="cells">The shells of the adopted cells.</param>
        /// <param name="options">The build options of the solve.</param>
        /// <param name="detachedFaces">The faces left out. They bound no room, but one can be what is left of a room that is open.</param>
        internal static int FreeEdgeCount(IEnumerable<Face3D> face3Ds, IEnumerable<Shell> cells, OcctBuildOptions options, out List<Face3D> detachedFaces)
        {
            detachedFaces = new List<Face3D>();
            List<Face3D> faces = face3Ds.Where(x => x != null && x.IsValid()).ToList();
            List<Shell> shells = cells?.ToList() ?? new List<Shell>();

            int freeEdgeCount = OcctEdgeConformity.Analyze(faces, options.EffectiveSewingTolerance, out _, out List<int> candidates).FreeEdgeCount;
            if (candidates.Count == 0 || shells.Count == 0 || shells.Any(x => !CellClassifier.IsClosed(x, options)))
            {
                return freeEdgeCount;
            }

            // Given as its own evidence, every part of a candidate inside a cell is interior, also one that only reaches into it.
            // A candidate too small to be measured has no entry and counts.
            List<Face3D> candidateFaces = candidates.ConvertAll(x => faces[x]);
            HashSet<int> detached = new HashSet<int>(GeometryQuery.FaceCoverage(candidateFaces, shells, candidateFaces, Tolerance.MacroDistance, options.Tolerance, options.FuzzyTolerance, Tolerance.Angle)
                .Entries.Where(x => x.Verdict == FaceCoverageVerdict.Unused).Select(x => candidates[x.FaceIndex]));
            if (detached.Count == 0)
            {
                return freeEdgeCount;
            }

            detachedFaces = detached.OrderBy(x => x).Select(x => faces[x]).ToList();
            return OcctEdgeConformity.Analyze(faces.Where((x, i) => !detached.Contains(i)), options.EffectiveSewingTolerance).FreeEdgeCount;
        }
    }
}
