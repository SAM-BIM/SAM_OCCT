// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core.OCCT;
using SAM.Geometry.OCCT.Native;
using SAM.Geometry.Spatial;
using System.Collections.Generic;

namespace SAM.Geometry.OCCT
{
    public static partial class Query
    {
        /// <summary>
        /// Order-independent free-edge measure of a face soup (issue #102). Vertices closer than
        /// <see cref="OcctBuildOptions.EffectiveSewingTolerance"/> are clustered, every loop edge is
        /// split at the clusters lying on it (so T-junctions conform), and each conforming sub-edge
        /// counts the faces that use it. A sub-edge used by exactly one face is <b>free</b>.
        /// <para>
        /// Unlike the naked-edge count of <see cref="Validate(IEnumerable{Face3D}, out OcctValidationReport, out OcctCellComplexResult, OcctBuildOptions, bool)"/>,
        /// which sews the faces pairwise in list order, the result depends only on the face set:
        /// the same faces in any order, translation or rotation give the same counts. Unlike
        /// <see cref="Watertightness"/>, it does not round vertices to a fixed grid and it pairs a
        /// long edge with the shorter edges facing it. Edges shared by three or more faces (walls
        /// meeting between adjacent rooms) are non-manifold, not free. Pure managed; no native library.
        /// </para>
        /// </summary>
        /// <param name="face3Ds">The faces to analyse.</param>
        /// <param name="options">Build options; <see cref="OcctBuildOptions.EffectiveSewingTolerance"/> is the vertex clustering distance (the same distance the native validator sews at). Null uses defaults.</param>
        /// <param name="edgeCount">Number of distinct conforming sub-edges.</param>
        /// <param name="freeEdgeCount">Sub-edges used by exactly one face. Zero means every edge is shared.</param>
        /// <param name="nonManifoldEdgeCount">Sub-edges used by more than two faces.</param>
        /// <returns>True when there were edges to analyse (<paramref name="edgeCount"/> &gt; 0).</returns>
        public static bool ConformingFreeEdges(this IEnumerable<Face3D> face3Ds, OcctBuildOptions options, out int edgeCount, out int freeEdgeCount, out int nonManifoldEdgeCount)
        {
            bool result = ConformingFreeEdges(face3Ds, options, out edgeCount, out freeEdgeCount, out nonManifoldEdgeCount, out _);
            return result;
        }

        /// <summary>
        /// As <see cref="ConformingFreeEdges(IEnumerable{Face3D}, OcctBuildOptions, out int, out int, out int)"/>,
        /// also returning the free sub-edges (between the clustered vertex positions) in a canonical order.
        /// </summary>
        public static bool ConformingFreeEdges(this IEnumerable<Face3D> face3Ds, OcctBuildOptions options, out int edgeCount, out int freeEdgeCount, out int nonManifoldEdgeCount, out List<Segment3D> freeEdges)
        {
            edgeCount = 0;
            freeEdgeCount = 0;
            nonManifoldEdgeCount = 0;
            freeEdges = new List<Segment3D>();

            if (face3Ds == null)
            {
                return false;
            }

            OcctBuildOptions options_Temp = options ?? new OcctBuildOptions();
            OcctEdgeConformity.ConformitySummary summary = OcctEdgeConformity.Analyze(face3Ds, options_Temp.EffectiveSewingTolerance, out freeEdges);
            edgeCount = summary.EdgeCount;
            freeEdgeCount = summary.FreeEdgeCount;
            nonManifoldEdgeCount = summary.NonManifoldEdgeCount;

            return edgeCount > 0;
        }
    }
}
