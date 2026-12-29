// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;

namespace SAM.Analytical.OCCT.Solver
{
    /// <summary>
    /// Chooses the one source panel that gives an output face its type, construction and parameters when several contributed to
    /// it. The two skins of a collapsed slab or partition have the same area, so taking the first largest one made the panel type
    /// depend on the input order (SAM-BIM/SAM_OCCT#93).
    /// </summary>
    internal static class SourceRank
    {
        /// <summary>
        /// The index in <paramref name="sources"/> of the dominant panel among <paramref name="indices"/>: the largest area, areas
        /// that tie by panel type, construction and position relative to the contributors, and only then by panel identity.
        /// Panels that tie on all of that are interchangeable; the lowest index is taken. -1 when no index is usable.
        /// </summary>
        public static int Dominant(IEnumerable<int> indices, IReadOnlyList<Panel> sources)
        {
            List<int> usable = (indices ?? Enumerable.Empty<int>()).Where(x => sources != null && x >= 0 && x < sources.Count && sources[x] != null).Distinct().ToList();
            if (usable.Count < 2)
            {
                return usable.Count == 0 ? -1 : usable[0];
            }

            Dictionary<int, double> areas = usable.ToDictionary(x => x, x => sources[x].GetFace3D()?.GetArea() ?? 0);
            double largest = areas.Values.Max();
            List<int> tied = usable.Where(x => TieBreak.Ties(areas[x], largest, TieBreak.AreaTolerance)).ToList();

            Dictionary<int, Point3D> centroids = usable.ToDictionary(x => x, x => TieBreak.Centroid(sources[x].GetFace3D()));
            Point3D reference = TieBreak.WeightedCentroid(usable.Select(x => (centroids[x], areas[x])));
            foreach (IGrouping<(PanelType Type, string Construction), int> group in tied
                .GroupBy(x => (Type: sources[x].PanelType, Construction: sources[x].Construction?.Name ?? string.Empty))
                .OrderBy(x => x.Key.Type).ThenBy(x => x.Key.Construction, System.StringComparer.Ordinal))
            {
                return TieBreak.Order(group.OrderBy(x => sources[x].Guid).ThenBy(x => x).Select((x, rank) => (Index: x, Rank: rank)), new[]
                {
                    new TieBreak.RankKey<(int Index, int Rank)>(x => TieBreak.Distance(centroids[x.Index], reference), false, TieBreak.LengthTolerance),
                }, x => x.Rank)[0].Index;
            }

            return -1;
        }
    }
}
