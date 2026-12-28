// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical.Solver;
using SAM.Core;
using SAM.Geometry.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using M = System.Math;

namespace SAM.Analytical.OCCT.Solver
{
    // bucketBetweenLevels for room skins. Floors and ceilings are read from the recovered rooms and moved before OCCT splits
    // the shared faces, so a merged level needs no later repair.
    internal sealed partial class StoreyAlignment
    {
        private sealed class Cap
        {
            internal LevelEnd End;
            internal List<Face3D> Faces;
            internal bool Up, Low, High, Slab;
            internal double Area => End.Area;
        }

        // One floor, ceiling, roof or ramp face of a recovered room. Cap is set for a level face, End for an almost level one.
        private sealed class Side
        {
            internal int Room;
            internal Face3D Face;
            internal bool Up, Slab;
            internal double Bottom, Top;
            internal Cap Cap;
            internal LevelEnd End;
            internal bool Sloped => Cap == null && End == null;
            // Set for a face that the recovery itself reads as level (see SkinRoom.Read), although its corners differ by more than 1 mm.
            internal string NearlyLevel;
        }

        // Rebuilds tried before a suggested bucket is reported. Each costs about as much as the merge itself.
        private const int Trials = 2;

        private readonly double bucket;
        private readonly List<string> merged = new List<string>();
        private readonly List<string> kept = new List<string>();
        private readonly List<string> notes = new List<string>();
        private readonly Dictionary<int, double> lowTargets = new Dictionary<int, double>();
        private readonly Dictionary<int, double> highTargets = new Dictionary<int, double>();
        private readonly List<GroundLoss> grounded = new List<GroundLoss>();
        private readonly Dictionary<double, (StoreyAlignment Trial, string Reason)> tried = new Dictionary<double, (StoreyAlignment, string)>();
        private readonly HashSet<(int, double)> accepted = new HashSet<(int, double)>();
        private readonly Dictionary<(int, double), string> refusals = new Dictionary<(int, double), string>();
        private List<List<Cap>> caps;
        private List<Side> sides;
        private List<LevelEnd> ends;
        private int stampedCount;
        private List<Shell> joined;

        /// <summary>Rooms that share a wall or slab after the merge. Null when no level was merged.</summary>
        internal HashSet<(int a, int b, bool slab)> Shared { get; private set; }

        internal bool MergesLevels => bucket > 0;
        /// <summary>Validates rooms built with a suggested bucket and throws with the reason. Null in a trial, which tries nothing further.</summary>
        internal Action<AdjacencyCluster, SolverDiagnostics, StoreyAlignment> Accept;
        /// <summary>True when no two separate levels lie within the bucket, so there is nothing to decide.</summary>
        internal bool NothingToMerge { get; private set; }
        internal string NothingNote { get; private set; }
        internal string StampNote => stampedCount == 0 ? "" : $" {stampedCount} stamped floor or ceiling levels stay as drawn.";
        /// <summary>Levels within the bucket that stay as drawn, with the reason.</summary>
        internal IReadOnlyList<string> Kept => kept;
        /// <summary>Side effects of an accepted merge that need a look: wider steps beside slopes and passed surfaces.</summary>
        internal IReadOnlyList<string> Notes => notes;

        internal StoreyAlignment(List<Panel> input, double bucket)
        {
            this.input = input;
            this.bucket = bucket;
        }

        private string Local(double height) => FormattableString.Invariant($"{height - datum:F6}");

        // Long lists become the lowest and highest level with their count.
        private string Range(LevelGroups.Group group)
        {
            var heights = new List<double>();
            foreach (var end in group.Ends)
                if (heights.Count == 0 || !Near(heights[heights.Count - 1], end.Height)) heights.Add(end.Height);
            return heights.Count <= 4 ? $"levels {string.Join(", ", heights.Select(Local))} m"
                : $"levels ({heights.Count}) from {Local(heights[0])} to {Local(heights[heights.Count - 1])} m";
        }

        /// <summary>
        /// Axis for measuring levels: the mean normal, weighted by area, of the floors that share the most common plane direction.
        /// One small floor with rounding noise would tilt the axis enough to separate equal levels across a building. A slight tilt of
        /// the whole building is followed as well. World z stays when the walls are closer to it, so ramps never set the axis.
        /// </summary>
        private Vector3D LevelAxis(List<List<Face3D>> originals, Dictionary<Face3D, int> indices, Vector3D recovered)
        {
            var faces = originals.SelectMany(f => f).Select(f => (Area: RoomVolume.AreaVector(Loop(f)), Group: input[indices[f]].PanelType.PanelGroup())).ToList();
            var caps = faces.Where(f => f.Group == PanelGroup.Floor).Select(f => f.Area).ToList();
            if (caps.Count == 0) caps = faces.Where(f => f.Group == PanelGroup.Roof).Select(f => f.Area).ToList();
            var walls = faces.Where(f => f.Group == PanelGroup.Wall).Select(f => f.Area.Unit).ToList();
            if (caps.Count == 0 || walls.Count == 0) return recovered.Unit;
            var alike = caps.Select(n => caps.Where(v => M.Abs(v.Unit.DotProduct(n.Unit)) > 1 - 1e-10).ToList())
                .OrderByDescending(g => g.Count).ThenByDescending(g => g.Sum(v => v.Length)).First();
            var sum = new Vector3D(0, 0, 0);
            foreach (var v in alike) sum += v.DotProduct(alike[0]) < 0 ? v.GetNegated() : v;
            var axis = (sum.Z < 0 ? sum.GetNegated() : sum).Unit;
            double Lean(Vector3D a) => walls.Average(n => M.Abs(n.DotProduct(a)));
            return Lean(axis) < Lean(Vector3D.WorldZ) ? axis : Vector3D.WorldZ;
        }

        private void MergeLevels(List<Shell> shells, List<List<Face3D>> originals, Dictionary<Face3D, int> indices,
            HashSet<(int a, int b, bool slab)> pairs, List<double> reaches, Func<List<Shell>, HashSet<(int a, int b, bool slab)>, SolverDiagnostics, AdjacencyCluster> finish)
        {
            datum = before.Min(b => b.low);
            ReadCaps(shells, originals, indices, pairs);
            // A wall cut at a neighbour's level is one wall of this room. Only what is left after joining the pieces is a step inside it.
            joined = shells.Select(s => WallPieces.Join(s, up)).ToList();
            var steps = joined.Select((s, i) => s.Face3Ds.SelectMany(Loop).Select(Height)
                .Where(z => !Near(z, before[i].low) && !Near(z, before[i].high)).ToList()).ToList();
            var levels = new LevelGroups(ends, (end, target) => Blocked(end, target, originals, indices, reaches), after => Conflict(after, steps, pairs));

            var groups = levels.Plan(bucket);
            var needed = groups.Where(g => g.Refusal != null).ToDictionary(g => g, g => M.Round(levels.SmallestBucket(g.Ends[0], bucket), 6));
            if (Accept != null)
                foreach (double value in needed.Values.Where(v => !double.IsNaN(v) && !tried.ContainsKey(v)).Distinct().OrderBy(v => v).Take(M.Max(0, Trials - tried.Count)).ToList())
                    tried.Add(value, Try(value, shells, originals, indices, pairs, finish));
            foreach (var group in groups)
            {
                if (group.Refusal != null)
                {
                    kept.Add($"Kept {Range(group)} as drawn: {group.Refusal}{(group.Tied == null ? "" : $" ({Range(group.Tied)})")}. " + Suggest(group, needed[group]));
                    foreach (var end in group.Ends) refusals[(end.Room, end.Height)] = group.Refusal;
                    continue;
                }
                accepted.UnionWith(group.Ends.Select(e => (e.Room, e.Height)));
                var moving = new HashSet<LevelEnd>(group.Ends.Where(group.Moves));
                foreach (var cap in caps.SelectMany(c => c).Where(c => moving.Contains(c.End)))
                    (cap.Low ? lowTargets : highTargets).Add(cap.End.Room, group.Target);
                merged.Add($"Merged {Range(group)} to {Local(group.Target)} m. " +
                    $"Moved {moving.Count} of {group.Ends.Count} floors and ceilings.");
            }
            NothingToMerge = merged.Count == 0 && kept.Count == 0;
            if (NothingToMerge) NothingNote = Unconnected() ?? "No separate levels lie within this distance.";
            Check(merged.Count > 0, string.Join(" ", kept) + StampNote);
            if (Accept != null)
            {
                NoteSlopes(originals, indices);
                NoteSurfaces(indices);
            }
            MoveEnds(shells, pairs);
        }

        // The whole rebuild with a larger bucket, on the same recovered rooms.
        private (StoreyAlignment, string) Try(double value, List<Shell> shells, List<List<Face3D>> originals, Dictionary<Face3D, int> indices,
            HashSet<(int a, int b, bool slab)> pairs, Func<List<Shell>, HashSet<(int a, int b, bool slab)>, SolverDiagnostics, AdjacencyCluster> finish)
        {
            var trial = new StoreyAlignment(input, value);
            try
            {
                while (true)
                {
                    var moved = shells.ToList();
                    var log = new SolverDiagnostics();
                    trial.Apply(moved, originals, indices, pairs, up, finish);
                    try
                    {
                        Accept(finish(moved, trial.Shared, log), log, trial);
                        return (trial, null);
                    }
                    catch (GroundLossException e) { trial = trial.Without(e); }
                }
            }
            catch (Exception e)
            {
                return (trial, e.Message);
            }
        }

        /// <summary>The same request with these moves refused. Each call adds at least one, so a repeated solve ends.</summary>
        internal StoreyAlignment Without(GroundLossException loss)
        {
            var next = new StoreyAlignment(input, bucket) { Accept = Accept };
            next.grounded.AddRange(grounded);
            foreach (var move in loss.Moves)
            {
                Check(!grounded.Any(g => g.Matches(move.Room, move.Height, move.Target)), loss.Message);
                next.grounded.Add(move);
            }
            foreach (var trial in tried) next.tried.Add(trial.Key, trial.Value);
            return next;
        }

        private string Suggest(LevelGroups.Group group, double value)
        {
            if (double.IsNaN(value)) return "No larger bucketBetweenLevels_ merges them.";
            var first = (group.Ends[0].Room, group.Ends[0].Height);
            if (tried.TryGetValue(value, out var result) && result.Trial.refusals.TryGetValue(first, out string refusal))
                result.Reason = refusal + ".";
            else if (result.Trial == null || result.Reason == null && !result.Trial.accepted.Contains(first))
                return FormattableString.Invariant($"The grouping needs a bucketBetweenLevels_ of at least {value:F6} m. The full solve was not tried with it.");
            return result.Reason == null
                ? FormattableString.Invariant($"The smallest bucketBetweenLevels_ that merges them is {value:F6} m.")
                : FormattableString.Invariant($"The grouping needs a bucketBetweenLevels_ of at least {value:F6} m, but the full solve refuses that value: {result.Reason}");
        }

        private string Unconnected()
        {
            var free = ends.Where(e => !e.Stamped).OrderBy(e => e.Height).ToList();
            for (int i = 0; i < free.Count; i++)
                for (int j = i + 1; j < free.Count && free[j].Height - free[i].Height <= bucket + Tol; j++)
                    if (free[j].Block != free[i].Block && !Near(free[j].Height, free[i].Height))
                        return $"No separate levels of connected rooms lie within this distance. Rooms that share no wall or slab are never aligned with each other, and the {before.Count} rooms form {ends.Select(e => e.Block).Distinct().Count()} separate blocks.";
            return null;
        }

        private static bool KeptAsDrawn(Panel p) => p.TryGetValue(SolverParameter.Weight, out double _) ||
            (p.TryGetValue(SolverParameter.MaxExtend, out double reach) && reach <= 0);

        // Label only. A recovered face keeps close to its source panel.
        private string Source(int room, Face3D face, List<List<Face3D>> originals, Dictionary<Face3D, int> indices)
        {
            var normal = face.GetPlane().Normal.Unit;
            var centre = face.GetCentroid();
            return "panel " + input[indices[originals[room].OrderByDescending(f => M.Round(M.Abs(f.GetPlane().Normal.Unit.DotProduct(normal)), 3))
                .ThenBy(f => f.GetCentroid().Distance(centre)).First()]].Guid;
        }

        private void ReadCaps(List<Shell> shells, List<List<Face3D>> originals, Dictionary<Face3D, int> indices,
            HashSet<(int a, int b, bool slab)> pairs)
        {
            var block = Enumerable.Range(0, shells.Count).ToArray();
            int Root(int i) { while (block[i] != i) i = block[i]; return i; }
            foreach (var p in pairs) block[Root(p.a)] = Root(p.b);

            bool Level(Vector3D normal, List<double> heights) =>
                M.Abs(normal.DotProduct(up)) >= 1 - Tol && heights.All(z => Near(z, heights[0]));

            caps = new List<List<Cap>>();
            sides = new List<Side>();
            ends = new List<LevelEnd>();
            for (int i = 0; i < shells.Count; i++)
            {
                var room = new List<Cap>();
                var slopes = new List<(double Height, Face3D Face)>();
                var faces = shells[i].Face3Ds;
                for (int j = 0; j < faces.Count; j++)
                {
                    var normal = shells[i].Normal(j, true)?.Unit;
                    Check(normal != null, "Missing outward normal.");
                    double tilt = normal.DotProduct(up);
                    var heights = Loop(faces[j]).Select(Height).ToList();
                    var side = new Side { Room = i, Face = faces[j], Up = tilt > 0, Bottom = heights.Min(), Top = heights.Max() };
                    if (!Level(normal, heights))
                    {
                        // Anything neither level nor upright: a pitched roof, a ramp or a leaning wall.
                        if (M.Abs(tilt) > Tol) slopes.AddRange(heights.Select(z => (z, faces[j])));
                        if (M.Abs(tilt) < .5) continue; // a wall, as in the recovery
                        sides.Add(side);
                        if (side.Top - side.Bottom > Tolerance.MacroDistance)
                        {
                            if (M.Abs(tilt) >= .9999) side.NearlyLevel = Source(i, faces[j], originals, indices);
                            continue;
                        }
                        // Rounding noise, not a slope. It has no single height to merge, and leaving it out would hide a level.
                        ends.Add(side.End = new LevelEnd { Room = i, Block = Root(i), Height = (side.Bottom + side.Top) / 2, Area = RoomVolume.Area(faces[j]), Fixed = true,
                            Uneven = NotFlat(Source(i, faces[j], originals, indices), side.Bottom, side.Top),
                            Stamped = originals[i].Any(f => KeptAsDrawn(input[indices[f]]) && Loop(f).All(p => Height(p) >= side.Bottom - Tolerance.MacroDistance && Height(p) <= side.Top + Tolerance.MacroDistance)) });
                        continue;
                    }
                    var cap = room.FirstOrDefault(c => c.Up == side.Up && Near(c.End.Height, heights[0]));
                    if (cap == null)
                        room.Add(cap = new Cap { Up = side.Up, Faces = new List<Face3D>(), Low = !side.Up && Near(heights[0], before[i].low),
                            High = side.Up && Near(heights[0], before[i].high),
                            End = new LevelEnd { Room = i, Block = Root(i), Height = heights[0] } });
                    side.Cap = cap;
                    sides.Add(side);
                    cap.Faces.Add(faces[j]);
                    cap.End.Area += RoomVolume.Area(faces[j]);
                }
                foreach (var cap in room)
                {
                    var joint = slopes.Where(s => Near(s.Height, cap.End.Height)).Select(s => s.Face).FirstOrDefault();
                    cap.End.Fixed = !(cap.Low || cap.High) || joint != null;
                    if (cap.End.Fixed)
                        cap.End.Why = (joint == null ? "a step inside a room" : $"a joint with sloped or leaning {Source(i, joint, originals, indices)}") + $" at {Local(cap.End.Height)} m";
                    cap.End.Stamped = originals[i].Any(f => KeptAsDrawn(input[indices[f]]) &&
                        Level(f.GetPlane().Normal.Unit, Loop(f).Select(Height).ToList()) && Near(Height(Loop(f)[0]), cap.End.Height));
                }
                caps.Add(room);
            }
            foreach (var p in pairs.Where(p => p.slab)) ReadSlab(p.a, p.b, Root(p.a), originals, indices);
            foreach (var room in caps)
                foreach (var cap in room)
                    cap.End.Anchored = room.Any(c => c != cap && c.Slab) || sides.Any(s => s.Slab && s.Room == cap.End.Room);
            ends.AddRange(caps.SelectMany(c => c).Select(c => c.End));
            stampedCount = ends.Count(e => e.Stamped);
        }

        private string NotFlat(string what, double bottom, double top, string effect = "") =>
            FormattableString.Invariant($"{what} at {Local(bottom)} m is not flat. Its corners differ by {(top - bottom) * 1000:0.######} mm{effect}. Make it flat in the source model");

        // A shared slab stays the reference for its rooms even when it carries a stamp or is not level.
        private void ReadSlab(int a, int b, int block, List<List<Face3D>> originals, Dictionary<Face3D, int> indices)
        {
            foreach (var x in sides.Where(s => s.Room == a).ToList())
                foreach (var y in sides.Where(s => s.Room == b && s.Up != x.Up).ToList())
                {
                    if (x.Cap != null && y.Cap != null && Near(x.Cap.End.Height, y.Cap.End.Height))
                    {
                        x.Cap.Slab = y.Cap.Slab = x.Cap.End.Fixed = y.Cap.End.Fixed = true;
                        x.Cap.End.Stamped = y.Cap.End.Stamped = false;
                        x.Cap.End.Why = y.Cap.End.Why = $"a shared slab at {Local(x.Cap.End.Height)} m";
                        continue;
                    }
                    // The recovery joined these rooms, so both faces lie on one plane apart from rounding.
                    double bottom = M.Min(x.Bottom, y.Bottom), top = M.Max(x.Top, y.Top);
                    if (M.Max(x.Bottom, y.Bottom) - M.Min(x.Top, y.Top) > Tolerance.MacroDistance || !Overlap(x.Face, y.Face)) continue;
                    if (top - bottom <= Tolerance.MacroDistance)
                    {
                        foreach (var side in new[] { x, y })
                        {
                            var end = side.Cap?.End ?? side.End;
                            if (side.Cap != null) side.Cap.Slab = true; else side.Slab = true;
                            end.Fixed = true;
                            end.Stamped = false;
                            end.Uneven = NotFlat($"the slab shared by two rooms ({Source(side.Room, side.Face, originals, indices)})", bottom, top);
                        }
                        continue;
                    }
                    x.Slab = y.Slab = true;
                    foreach (double z in new[] { bottom, top })
                        ends.Add(new LevelEnd { Room = x.Room, Block = block, Height = z, Area = RoomVolume.Area(x.Face), Fixed = true,
                            Why = $"a sloped shared slab ({Source(x.Room, x.Face, originals, indices)}) at {Local(z)} m" });
                }
        }

        // Every source panel that ends at the moving level is extended or trimmed by the full movement.
        private string Blocked(LevelEnd end, double target, List<List<Face3D>> originals, Dictionary<Face3D, int> indices, List<double> reaches)
        {
            var loss = grounded.FirstOrDefault(g => g.Matches(end.Room, end.Height, target));
            if (loss != null) return loss.Reason;
            foreach (var face in originals[end.Room])
            {
                var travel = Loop(face).Select(Height).Where(z => Near(z, end.Height)).Select(z => M.Abs(z - target)).ToList();
                if (travel.Count == 0) continue;
                int k = indices[face];
                if (input[k].TryGetValue(SolverParameter.Weight, out double _)) return $"panel {input[k].Guid} has an explicit Weight";
                double reach = input[k].TryGetValue(SolverParameter.MaxExtend, out double stamp) ? stamp : reaches[k];
                if (travel.Max() > reach + 1e-10)
                    return FormattableString.Invariant($"panel {input[k].Guid} would exceed its MaxExtend of {reach:0.######} m");
            }
            return null;
        }

        private (string, List<LevelEnd>) Conflict(Func<LevelEnd, double> after, List<List<double>> steps, HashSet<(int a, int b, bool slab)> pairs)
        {
            var bounds = caps.Select((room, i) => (
                low: room.Where(c => c.Low).Select(c => after(c.End)).DefaultIfEmpty(before[i].low).First(),
                high: room.Where(c => c.High).Select(c => after(c.End)).DefaultIfEmpty(before[i].high).First())).ToList();
            List<LevelEnd> Ends(params int[] rooms) => rooms.SelectMany(i => caps[i]).Select(c => c.End).ToList();
            for (int i = 0; i < bounds.Count; i++)
            {
                if (Near(bounds[i].low, before[i].low) && Near(bounds[i].high, before[i].high)) continue;
                foreach (double z in steps[i])
                {
                    double off = M.Min(z - before[i].low, before[i].high - z);
                    if (off <= Tolerance.MacroDistance && (z <= bounds[i].low + Tol || z >= bounds[i].high - Tol))
                        return (FormattableString.Invariant($"a corner of the room with floor at {Local(before[i].low)} m is {off * 1000:0.######} mm off its floor or ceiling level. Make the room flat in the source model"), Ends(i));
                }
                if (bounds[i].high - bounds[i].low <= Tol || steps[i].Any(z => z <= bounds[i].low + Tol || z >= bounds[i].high - Tol))
                    return ($"a room would lose its height or pass a step inside it (floor at {Local(before[i].low)} m)", Ends(i));
            }
            foreach (var p in pairs.Where(p => !p.slab && !Strip(p.a, p.b, bounds)))
                if (M.Min(bounds[p.a].high, bounds[p.b].high) - M.Max(bounds[p.a].low, bounds[p.b].low) <= Tol)
                    return ($"two rooms would lose their shared wall (floors at {Local(before[p.a].low)} and {Local(before[p.b].low)} m)", Ends(p.a, p.b));
            var all = caps.SelectMany(c => c).ToList();
            // Leaving a nearly level floor behind would turn its small step into a large one. Real slopes are only reported.
            foreach (var side in sides.Where(s => s.NearlyLevel != null))
                foreach (var cap in all.Where(c => c.Up == side.Up && c.End.Room != side.Room && !Near(after(c.End), c.End.Height)))
                {
                    var step = Widened(cap, side, after(cap.End));
                    if (step != null)
                        return (NotFlat(side.NearlyLevel, side.Bottom, side.Top, $", and the merge would widen the step beside it from {Millimetres(step.Value.Before)} to {Millimetres(step.Value.After)} mm"), new List<LevelEnd> { cap.End });
                }
            // A void between a ceiling and the floor above it is never closed or crossed.
            foreach (var ceiling in all.Where(c => c.Up))
                foreach (var floor in all.Where(c => !c.Up && c.End.Room != ceiling.End.Room))
                    if (floor.End.Height - ceiling.End.Height > Tol && after(floor.End) - after(ceiling.End) <= Tol && Overlap(ceiling, floor))
                        return ($"a ceiling and the floor above it would meet ({Local(ceiling.End.Height)} and {Local(floor.End.Height)} m)", new List<LevelEnd> { ceiling.End, floor.End });
            return (null, null);
        }

        // A low strip between a ceiling and the floor of the room above it next door. It is the step that the merge removes, and the
        // recovery of closed skins never counts an overlap of 55 % or less of the lower room as a shared wall.
        private bool Strip(int a, int b, List<(double low, double high)> bounds)
        {
            double shared = M.Min(before[a].high, before[b].high) - M.Max(before[a].low, before[b].low);
            return shared <= .55 * M.Min(before[a].high - before[a].low, before[b].high - before[b].low) &&
                (Near(bounds[a].high, bounds[b].low) || Near(bounds[b].high, bounds[a].low));
        }

        private readonly Dictionary<(Cap, Cap), bool> overlaps = new Dictionary<(Cap, Cap), bool>();
        private bool Overlap(Cap a, Cap b)
        {
            if (overlaps.TryGetValue((a, b), out bool found)) return found;
            found = a.Faces.Any(f => b.Faces.Any(g => Overlap(f, g)));
            overlaps.Add((a, b), found);
            return found;
        }

        // Compared in plan, on a level plane through the first face.
        private bool Overlap(Face3D a, Face3D b)
        {
            var plane = new Plane(Loop(a)[0], up);
            Face3D first = plane.Project(a), second = plane.Project(b);
            Check(first != null && second != null, "Cannot compare the plan of two rooms.");
            var common = Geometry.Planar.Query.Intersection(plane.Convert(first), plane.Convert(second), Tolerance.Distance);
            return common != null && common.Sum(c => c.GetArea()) > Tol;
        }

        private void MoveEnds(List<Shell> shells, HashSet<(int a, int b, bool slab)> pairs)
        {
            bool Moves(int i) => lowTargets.ContainsKey(i) || highTargets.ContainsKey(i);
            // Neighbours of a moved room lose the old cut too. All other rooms stay exactly as recovered.
            foreach (int i in pairs.Where(p => !p.slab).SelectMany(p => new[] { (p.a, p.b), (p.b, p.a) }).Where(p => Moves(p.Item1)).Select(p => p.Item2).Distinct().Where(i => !Moves(i)).ToList())
                shells[i] = joined[i];
            for (int i = 0; i < shells.Count; i++)
            {
                var b = before[i];
                var point = shells[i].InternalPoint3D();
                Check(point != null, "Missing interior point.");
                points.Add(point);
                bool low = lowTargets.TryGetValue(i, out double bottom), high = highTargets.TryGetValue(i, out double top);
                after.Add((low ? bottom : b.low, high ? top : b.high));
                if (!low && !high) continue;
                selected.Add(i);
                Point3D Move(Point3D p)
                {
                    double z = Height(p);
                    double target = low && Near(z, b.low) ? bottom : high && Near(z, b.high) ? top : z;
                    if (target == z) return p;
                    maximum = M.Max(maximum, M.Abs(target - z));
                    return (Point3D)p.GetMoved(up * (target - z));
                }
                shells[i] = new Shell(joined[i].Face3Ds.Select(f => new Face3D(new Polygon3D(Loop(f).Select(Move).ToList()))).ToList());
                Check(shells[i].IsClosed(Tolerance.Distance), $"The room with floor at {Local(b.low)} m does not close at its new level.");
            }
            var strips = pairs.Where(p => !p.slab && Strip(p.a, p.b, after)).ToList();
            Shared = new HashSet<(int a, int b, bool slab)>(pairs.Except(strips));
            if (strips.Count > 0)
                merged.Add($"{strips.Count} low wall strips between a room and the storey above its neighbour close, because their levels are now equal.");
        }

        private double ExpectedVolume(int i, double volume)
        {
            double Area(bool low) => caps[i].Where(c => low ? c.Low : c.High).Sum(c => c.Area);
            return volume + Area(false) * (after[i].high - before[i].high) - Area(true) * (after[i].low - before[i].low);
        }

    }
}
