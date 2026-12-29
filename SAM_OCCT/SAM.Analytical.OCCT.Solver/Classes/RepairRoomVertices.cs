// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
using SAM.Analytical.Solver;
using SAM.Geometry.OCCT;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using M = System.Math;

namespace SAM.Analytical.OCCT.Solver
{
    internal static class RepairRoomVertices
    {
        internal static AdjacencyCluster TryRepair(AdjacencyCluster original, ResolvedCellComplex cells,
            List<Panel> input, List<string> warnings)
        {
            try
            {
                if (original.GetSpaces().All(s => original.Shell(s)?.IsClosed(Tolerance.Distance) == true)) return original;
                var repaired = SharedVertexRepair.Fit(cells, out double move);
                // Native vertices have no unambiguous per-source mapping after splitting.
                // A tighter explicit reach on any source therefore vetoes the whole retry.
                if (input.Any(p => p.TryGetValue(SolverParameter.MaxExtend, out double limit) && !(move <= limit)))
                    throw new InvalidOperationException("Movement exceeds a source MaxExtend.");
                var result = new AdjacencyCluster(original, true);
                var panels = result.GetPanels();
                if (panels.Count != repaired.Length || panels.Any(p => p.Apertures?.Count > 0))
                    throw new InvalidOperationException("Incomplete face roster or openings.");

                // Resolve the original generated panels before moving anything. Keep
                // their IDs, constructions and ownership rather than rematching sources.
                var remaining = panels.ToDictionary(p => p.Guid, p => p.GetFace3D());
                var byId = panels.ToDictionary(p => p.Guid);
                var centres = remaining.ToDictionary(p => p.Key, p => p.Value.GetCentroid());
                for (int i = 0; i < repaired.Length; i++)
                {
                    var before = cells.Faces[i].Face3D;
                    var centre = before.GetCentroid();
                    var matches = remaining.Keys.Where(key => centres[key].Distance(centre) < Tolerance.Distance
                        && SameVertices(remaining[key], before)).ToList();
                    if (matches.Count != 1) throw new InvalidOperationException("Ambiguous analytical face.");
                    var id = matches[0];
                    var panel = byId[id];
                    var face = repaired[i];
                    if (remaining[id].GetPlane().Normal.DotProduct(face.GetPlane().Normal) < 0) face.FlipNormal();
                    remaining.Remove(id);
                    var replacement = global::SAM.Analytical.Create.Panel(id, panel, face);
                    if (replacement == null || !result.AddObject(replacement))
                        throw new InvalidOperationException("Panel replacement failed.");
                }

                double maxDelta = 0;
                foreach (var space in result.GetSpaces())
                {
                    var shell = result.Shell(space);
                    if (!shell.IsClosed(Tolerance.Distance) ||
                        !global::SAM.Geometry.OCCT.Query.ConformingFreeEdges(shell.Face3Ds, null, out _, out int free, out int non) ||
                        free != 0 || non != 0)
                        throw new InvalidOperationException("Shell remains open or non-manifold.");
                    bool checkedShell = global::SAM.Geometry.OCCT.Query.Validate(new[] { shell }, out var validation, out var diagnostic);
                    using (diagnostic)
                    {
                        if (!checkedShell || validation == null || !validation.IsValid || !validation.IsWatertight || validation.Issues.Count != 0)
                            throw new InvalidOperationException("Native shell validation failed.");
                    }
                    double volume = shell.Volume();
                    if (!space.TryGetValue(SpaceParameter.Volume, out double native) || !(native > 0 && volume > 0))
                        throw new InvalidOperationException("Missing positive native volume.");
                    double delta = M.Abs(volume / native - 1);
                    if (!(delta <= 0.0001)) throw new InvalidOperationException($"Volume change {delta:P5} exceeds 0.01%.");
                    maxDelta = M.Max(maxDelta, delta);
                    if (!space.SetValue(SpaceParameter.Volume, volume) || !result.AddObject(space))
                        throw new InvalidOperationException("Could not update room volume.");
                    var previous = new HashSet<Guid>(original.GetPanels(space).Select(p => p.Guid));
                    if (!previous.SetEquals(result.GetPanels(space).Select(p => p.Guid)))
                        throw new InvalidOperationException("Panel ownership changed.");
                }
                result.UpdateFloorAreas(silverSpacing: Tolerance.MacroDistance, tolerance_Distance: Tolerance.Distance);
                warnings.Add($"Shared vertex repair closed the candidate. Maximum movement {move * 1000:G5} mm, maximum relative volume change {maxDelta:P5}. Verify room intent.");
                return result;
            }
            catch (Exception e)
            {
                warnings.Add($"Shared vertex repair withheld. {e.Message}");
                return original;
            }
        }

        private static bool SameVertices(Face3D a, Face3D b)
        {
            var x = ((ISegmentable3D)a.GetExternalEdge3D()).GetPoints();
            var y = ((ISegmentable3D)b.GetExternalEdge3D()).GetPoints();
            return x.Count == y.Count && x.All(p => y.Count(q => p.Distance(q) <= Tolerance.Distance) == 1);
        }
    }
}
