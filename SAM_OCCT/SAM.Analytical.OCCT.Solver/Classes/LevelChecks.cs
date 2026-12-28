// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
using SAM.Geometry.OCCT;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using M = System.Math;

namespace SAM.Analytical.OCCT.Solver
{
    /// <summary>A move that would lift a floor off the ground.</summary>
    internal sealed class GroundLoss
    {
        internal int Room;
        internal double Height, Target;
        internal string Reason;
        internal bool Matches(int room, double height, double target) => room == Room && M.Abs(height - Height) <= Tolerance.Distance && M.Abs(target - Target) <= Tolerance.Distance;
    }

    /// <summary>Raised by the check of the rebuilt rooms, so that only the groups with these moves are refused.</summary>
    internal sealed class GroundLossException : InvalidOperationException
    {
        internal readonly List<GroundLoss> Moves;
        internal GroundLossException(List<GroundLoss> moves) : base(string.Join("; ", moves.Select(m => m.Reason)) + ".") { Moves = moves; }
    }

    // Checks of the rebuilt rooms and notes about what a merge changes around them.
    internal sealed partial class StoreyAlignment
    {
        private double Target(Cap cap) => (cap.Low ? lowTargets : highTargets).TryGetValue(cap.End.Room, out double z) && (cap.Low || cap.High) ? z : cap.End.Height;
        private List<Cap> Moving() => caps.SelectMany(c => c).Where(c => !Near(Target(c), c.End.Height)).ToList();
        private static string Millimetres(double metres) => FormattableString.Invariant($"{metres * 1000:0.#}");

        // Slopes never move, so a level that leaves the foot of a ramp or an eave opens a step there.
        private void NoteSlopes(List<List<Face3D>> originals, Dictionary<Face3D, int> indices)
        {
            var wider = new SortedDictionary<string, (double Before, double After)>(StringComparer.Ordinal);
            foreach (var cap in Moving())
                foreach (var slope in sides.Where(s => s.Sloped && s.Up == cap.Up && s.Room != cap.End.Room))
                {
                    double target = Target(cap);
                    var steps = cap.Faces.SelectMany(f => JointHeights(Loop(f), Loop(slope.Face)))
                        .Select(z => (Before: M.Abs(cap.End.Height - z), After: M.Abs(target - z)))
                        .Where(s => s.Before <= bucket + Tol && s.After > s.Before + Tol).ToList();
                    if (steps.Count == 0) continue;
                    var worst = steps.OrderByDescending(s => s.After).First();
                    string panel = Source(slope.Room, slope.Face, originals, indices);
                    if (!wider.TryGetValue(panel, out var known) || known.After < worst.After) wider[panel] = worst;
                }
            if (wider.Count > 0)
                notes.Add($"The merge widens the step beside {wider.Count} sloped floors or roofs, which stay as drawn: " +
                    string.Join("; ", wider.Select(w => $"{w.Key} from {Millimetres(w.Value.Before)} to {Millimetres(w.Value.After)} mm")) +
                    ". To keep a joint, stamp the level beside it or use a smaller bucket.");
        }

        // Heights of the second loop where its edges run along an edge of the first in plan.
        private IEnumerable<double> JointHeights(List<Point3D> flat, List<Point3D> slope)
        {
            Vector3D Plan(Point3D from, Point3D to) { var v = new Vector3D(from, to); return v - up * v.DotProduct(up); }
            for (int i = 0; i < flat.Count; i++)
            {
                var along = Plan(flat[i], flat[(i + 1) % flat.Count]);
                double length = along.Length;
                if (length <= Tolerance.MacroDistance) continue;
                along = along.Unit;
                var across = up.CrossProduct(along);
                for (int j = 0; j < slope.Count; j++)
                {
                    Point3D p = slope[j], q = slope[(j + 1) % slope.Count];
                    Vector3D a = Plan(flat[i], p), b = Plan(flat[i], q);
                    if (M.Abs(a.DotProduct(across)) > Tolerance.MacroDistance || M.Abs(b.DotProduct(across)) > Tolerance.MacroDistance) continue;
                    double u = a.DotProduct(along), v = b.DotProduct(along);
                    double from = M.Max(0, M.Min(u, v)), to = M.Min(length, M.Max(u, v));
                    if (to - from <= Tolerance.MacroDistance) continue;
                    foreach (double t in new[] { from, to })
                        yield return Height(p) + (Height(q) - Height(p)) * (t - u) / (v - u);
                }
            }
        }

        // Supplied surfaces that bound no room are left out of the result. A moved floor can end up on their other side.
        private void NoteSurfaces(Dictionary<Face3D, int> indices)
        {
            var used = new HashSet<int>(indices.Values);
            var moving = Moving();
            var passed = new List<(Panel Panel, double Depth)>();
            for (int k = 0; k < input.Count; k++)
            {
                if (used.Contains(k)) continue;
                var face = input[k].GetFace3D();
                if (M.Abs(face.GetPlane().Normal.Unit.DotProduct(up)) <= Tol) continue;
                var heights = Loop(face).Select(Height).ToList();
                double bottom = heights.Min(), top = heights.Max(), depth = 0;
                foreach (var cap in moving)
                {
                    double from = cap.End.Height, to = Target(cap);
                    bool down = from >= top - Tol && to < top - Tol, upward = from <= bottom + Tol && to > bottom + Tol;
                    if ((down || upward) && cap.Faces.Any(f => Overlap(f, face))) depth = M.Max(depth, down ? top - to : to - bottom);
                }
                if (depth > 0) passed.Add((input[k], depth));
            }
            if (passed.Count > 0)
                notes.Add(FormattableString.Invariant($"Merged floors or ceilings now pass {passed.Count} supplied surfaces ({passed.Sum(p => p.Panel.GetFace3D().GetArea()):0.##} m²) that bound no room and are left out of the result, by up to {Millimetres(passed.Max(p => p.Depth))} mm. ") +
                    "Check that none of them is a real roof or floor: " + string.Join(", ", passed.OrderBy(p => p.Panel.Guid).Select(p => p.Panel.Guid)) + ".");
        }

        private sealed class Contacts
        {
            internal readonly Dictionary<(int a, int b), double> Walls = new Dictionary<(int, int), double>();
            internal readonly Dictionary<(int a, int b), (double Area, double Moment)> Slabs = new Dictionary<(int, int), (double, double)>();
            /// <summary>Outside areas by panel type: floors and roofs, and walls apart from them.</summary>
            internal readonly Dictionary<int, SortedDictionary<PanelType, double>> Outside = new Dictionary<int, SortedDictionary<PanelType, double>>();
            internal readonly Dictionary<int, SortedDictionary<PanelType, double>> OutsideWalls = new Dictionary<int, SortedDictionary<PanelType, double>>();
        }

        // Rooms may now differ in height and shape, so shared walls are compared by their length in plan.
        private Contacts ReadContacts(AdjacencyCluster cluster, Dictionary<Guid, int> ids)
        {
            var contacts = new Contacts();
            var lines = new Dictionary<(int, int), List<(Vector3D normal, double offset, List<(double from, double to)> spans)>>();
            // Measured from a point of the building: far from the origin a tiny difference between two normals would look like two walls.
            double Along(Vector3D v, Point3D p) => v.X * (p.X - points[0].X) + v.Y * (p.Y - points[0].Y) + v.Z * (p.Z - points[0].Z);
            foreach (var panel in cluster.GetPanels())
            {
                var owners = cluster.GetSpaces(panel).Select(s => ids[s.Guid]).OrderBy(x => x).ToList();
                bool wall = panel.PanelType.PanelGroup() == PanelGroup.Wall;
                var face = panel.GetFace3D();
                if (owners.Count == 1)
                {
                    var outside = wall ? contacts.OutsideWalls : contacts.Outside;
                    if (!outside.TryGetValue(owners[0], out var types)) outside.Add(owners[0], types = new SortedDictionary<PanelType, double>());
                    types.TryGetValue(panel.PanelType, out double previous);
                    types[panel.PanelType] = previous + face.GetArea();
                    continue;
                }
                var key = (owners[0], owners[1]);
                if (!wall)
                {
                    contacts.Slabs.TryGetValue(key, out var previous);
                    double area = face.GetArea();
                    contacts.Slabs[key] = (previous.Area + area, previous.Moment + area * (Height(face.GetCentroid()) - datum));
                    continue;
                }
                var normal = face.GetPlane().Normal.Unit;
                var loop = Loop(face);
                if (!lines.TryGetValue(key, out var found)) lines.Add(key, found = new List<(Vector3D, double, List<(double, double)>)>());
                int k = found.FindIndex(l => M.Abs(l.normal.DotProduct(normal)) >= 1 - Tol && Near(Along(l.normal, loop[0]), l.offset));
                if (k < 0) { k = found.Count; found.Add((normal, Along(normal, loop[0]), new List<(double, double)>())); }
                var direction = up.CrossProduct(found[k].normal).Unit;
                var along = loop.Select(p => Along(direction, p)).ToList();
                found[k].spans.Add((along.Min(), along.Max()));
            }
            foreach (var entry in lines)
            {
                double length = 0;
                foreach (var line in entry.Value)
                {
                    double end = double.NegativeInfinity;
                    foreach (var (from, to) in line.spans.OrderBy(s => s.from))
                    {
                        length += M.Max(0, to - M.Max(from, end));
                        end = M.Max(end, to);
                    }
                }
                contacts.Walls.Add(entry.Key, length);
            }
            return contacts;
        }

        private string VerifyLevels(AdjacencyCluster original, Dictionary<Guid, int> oldIds, AdjacencyCluster rebuilt, Dictionary<Guid, int> newIds, double delta)
        {
            var old = ReadContacts(original, oldIds);
            var current = ReadContacts(rebuilt, newIds);
            string Rooms((int a, int b) p) => $"the rooms with floors at {Local(before[p.a].low)} and {Local(before[p.b].low)} m";
            foreach (var p in old.Walls.Keys.Union(current.Walls.Keys))
            {
                old.Walls.TryGetValue(p, out double x);
                current.Walls.TryGetValue(p, out double y);
                Check(Near(x, y), FormattableString.Invariant($"The shared wall of {Rooms(p)} would change in length from {x:F6} to {y:F6} m."));
            }
            foreach (var p in old.Slabs.Keys.Union(current.Slabs.Keys))
            {
                old.Slabs.TryGetValue(p, out var x);
                current.Slabs.TryGetValue(p, out var y);
                Check(Near(x.Area, y.Area) && M.Abs(x.Moment - y.Moment) <= Tol * M.Max(1, x.Area),
                    FormattableString.Invariant($"The shared slab of {Rooms(p)} would move or change in area from {x.Area:F6} to {y.Area:F6} m²."));
            }
            var none = new SortedDictionary<PanelType, double>();
            var changed = new List<int>();
            foreach (int room in old.Outside.Keys.Union(current.Outside.Keys).OrderBy(i => before[i].low))
            {
                if (!old.Outside.TryGetValue(room, out var x)) x = none;
                if (!current.Outside.TryGetValue(room, out var y)) y = none;
                Check(Near(x.Values.Sum(), y.Values.Sum()), FormattableString.Invariant(
                    $"The outside floor and roof area of the room with floor at {Local(before[room].low)} m would change from {x.Values.Sum():F6} to {y.Values.Sum():F6} m²."));
                if (x.Count != y.Count || x.Any(t => !y.TryGetValue(t.Key, out double area) || !Near(t.Value, area))) changed.Add(room);
            }
            string ground = ReadGround(changed, old, current);
            return FormattableString.Invariant($"bucketBetweenLevels_ {bucket:0.######} m. {selected.Count} rooms changed, maximum movement {maximum:F6} m, volume change {delta:F5} m³. Levels in metres above the lowest recovered point.") +
                StampNote + "\n" + string.Join("\n", merged) + ground;
        }

        /// <summary>
        /// The ground rule, decided by the owner on 2026-12-28 and kept in one place. SAM types an outside face by its world z with the
        /// ground at 0 m. A merge may bring a floor down to the ground, but may never expose a floor or roof that was on or below it.
        /// Accepted changes are returned as text for Diagnostics. Walls follow the SAM typing and are only reported.
        /// </summary>
        private string ReadGround(List<int> changed, Contacts old, Contacts current)
        {
            var none = new SortedDictionary<PanelType, double>();
            SortedDictionary<PanelType, double> Types(Dictionary<int, SortedDictionary<PanelType, double>> all, int room) => all.TryGetValue(room, out var t) ? t : none;
            double Sum(SortedDictionary<PanelType, double> types, params PanelType[] wanted) => types.Where(t => wanted.Contains(t.Key)).Sum(t => t.Value);
            var lost = new List<GroundLoss>();
            var lines = new List<string>();
            foreach (int room in changed)
            {
                var x = Types(old.Outside, room);
                var y = Types(current.Outside, room);
                bool Less(params PanelType[] ground) => Sum(y, ground) < Sum(x, ground) - Tol;
                void Compare(bool low, string what, PanelType[] all, PanelType[] ground)
                {
                    if (all.All(t => Near(Sum(x, t), Sum(y, t)))) return;
                    double from = low ? before[room].low : before[room].high, to = low ? after[room].low : after[room].high;
                    if (Less(ground))
                    {
                        string reason = $"the {what} at {Local(from)} m is on or below the ground and would become exposed to air at {Local(to)} m. SAM places the ground at world z = 0 m";
                        Check(!Near(from, to), $"Ground contact would change without a move: {reason}.");
                        lost.Add(new GroundLoss { Room = room, Height = from, Target = to, Reason = reason });
                        return;
                    }
                    string Names(SortedDictionary<PanelType, double> types) => string.Join(" and ", types.Keys.Where(t => all.Contains(t)));
                    lines.Add($"{what} at {Local(from)} m, now {Local(to)} m: {Names(x)} to {Names(y)}");
                }
                Compare(true, "floor", new[] { PanelType.FloorExposed, PanelType.SlabOnGrade, PanelType.UndergroundSlab }, new[] { PanelType.SlabOnGrade, PanelType.UndergroundSlab });
                Compare(false, "ceiling", new[] { PanelType.Roof, PanelType.UndergroundCeiling }, new[] { PanelType.UndergroundCeiling });
            }
            if (lost.Count > 0) throw new GroundLossException(lost);
            foreach (int room in old.OutsideWalls.Keys.Union(current.OutsideWalls.Keys).OrderBy(i => before[i].low))
            {
                var x = Types(old.OutsideWalls, room);
                var y = Types(current.OutsideWalls, room);
                if (!x.Keys.SequenceEqual(y.Keys))
                    lines.Add($"outside walls of the room with floor at {Local(before[room].low)} m: {string.Join(" and ", x.Keys)} to {string.Join(" and ", y.Keys)}");
            }
            return lines.Count == 0 ? "" : $"\nSAM ground types changed, with the ground at world z = 0 m: {string.Join("; ", lines)}.";
        }
    }
}
