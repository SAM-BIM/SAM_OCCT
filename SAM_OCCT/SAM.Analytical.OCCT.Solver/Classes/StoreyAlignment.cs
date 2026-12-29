// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical.Solver;
using SAM.Core;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using M = System.Math;

namespace SAM.Analytical.OCCT.Solver
{
    public sealed partial class RoomWorkflow
    {
        private RoomWorkflow AlignStorey(List<Panel> input, string request) => Rebuild(input, new StoreyAlignment(input, request));

        /// <summary>Merges flat levels of connected rooms that are closer than the bucket.</summary>
        private RoomWorkflow AlignLevels(List<Panel> input, double bucket)
        {
            var levels = new StoreyAlignment(input, bucket) { Accept = (cluster, report, trial) => Accept(cluster, report, trial) };
            try
            {
                RoomWorkflow result;
                while (true)
                {
                    try { result = Rebuild(input, levels); break; }
                    // Only the groups that would lift a floor off the ground stay as drawn. The others are solved again.
                    catch (GroundLossException e) { levels = levels.Without(e); }
                }
                result.warnings.AddRange(levels.Kept);
                result.warnings.AddRange(levels.Notes);
                result.warnings.Add("Levels closer than bucketBetweenLevels_ were merged, including any deliberate step. Review each merge in Diagnostics. " +
                    "To keep a floor or ceiling at its drawn height, stamp Weight or MaxExtend 0 on its panels. Its neighbours can still move.");
                return result;
            }
            catch (InvalidOperationException) when (levels.NothingToMerge)
            {
                Alignment = FormattableString.Invariant($"bucketBetweenLevels_ {bucket:0.######} m. ") + levels.NothingNote + levels.StampNote;
                return this;
            }
        }

        private RoomWorkflow Rebuild(List<Panel> input, StoreyAlignment storey)
        {
            storey.alignSmallPieces = (Recovery as SkinDiagnostics)?.SmallPiecesAligned == true;
            var rebuilt = Create.RecoverRoomSkinsCore(Copy(input), out var report, storey);
            return Accept(rebuilt, report, storey);
        }

        // Every check a rebuilt result must pass. A suggested bucket is tried against the same checks.
        private RoomWorkflow Accept(AdjacencyCluster rebuilt, SolverDiagnostics report, StoreyAlignment storey)
        {
            Require(rebuilt != null, Refusal(report));
            var candidate = new RoomWorkflow(solvers) { Method = Method, Reason = Reason, Recovery = report };
            if (!candidate.Validate(rebuilt, RoomCount, out _))
                throw new InvalidOperationException(candidate.Failure ?? "Invalid rebuilt rooms.");
            candidate.Alignment = storey.Verify(Cluster, rebuilt);
            candidate.Cluster = rebuilt;
            candidate.warnings.AddRange(warnings);
            return candidate;
        }
    }

    // Operate on fresh, adjusted shells before OCCT splits walls and caps at shared
    // boundaries. Source membership comes from the same recovery, never a nearest face.
    internal sealed partial class StoreyAlignment
    {
        private const double Tol = 1e-6;
        private readonly List<Panel> input;
        private Vector3D up;
        private readonly string[] words;
        private readonly List<(double low, double high)> before = new List<(double, double)>();
        private readonly List<(double low, double high)> after = new List<(double, double)>();
        private readonly HashSet<int> selected = new HashSet<int>();
        private readonly List<Point3D> points = new List<Point3D>();
        private double datum, floor, ceiling, maximum;
        // The rooms being changed were recovered with their nearly equal faces aligned.
        internal bool alignSmallPieces;
        /// <summary>Largest corner movement of that alignment, in metres. Zero when nothing was aligned.</summary>
        internal double SmallPieceMovement { get; private set; }

        internal StoreyAlignment(List<Panel> input, string request)
        {
            this.input = input;
            Check(input.Any(p => p.PanelType.PanelGroup() == PanelGroup.Floor),
                "Storey alignment requires floor panels to define the building axis.");
            up = Modify.ResolveUp(input);
            words = request.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        }

        private static void Check(bool ok, string why)
        {
            if (!ok) throw new InvalidOperationException(why);
        }

        private double Height(Point3D p) => up.X*p.X + up.Y*p.Y + up.Z*p.Z;
        private static bool Near(double a, double b) => M.Abs(a-b) <= Tol;
        private static List<Point3D> Loop(Face3D face) => ((ISegmentable3D)face.GetExternalEdge3D()).GetPoints();
        private (double low, double high) Bounds(Shell shell)
        {
            var heights = shell.Face3Ds.SelectMany(Loop).Select(Height).ToList();
            return (heights.Min(), heights.Max());
        }

        private static double Number(string s)
        {
            Check(double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double n)
                && !double.IsNaN(n) && !double.IsInfinity(n), "Use finite numbers in metres.");
            return n;
        }

        /// <param name="pairs">Rooms that share a wall or slab, from the recovery.</param>
        /// <param name="axis">Building axis from the recovery. Used only to merge levels: explicit requests keep their own.</param>
        /// <param name="finish">Builds the rooms from adjusted shells, as the recovery does next. Used to try a suggested bucket.</param>
        internal void Apply(List<Shell> shells, List<List<Face3D>> originals, Dictionary<Face3D,int> indices,
            HashSet<(int a, int b, bool slab)> pairs = null, Vector3D axis = null, Func<List<Shell>, HashSet<(int a, int b, bool slab)>, SolverDiagnostics, AdjacencyCluster> finish = null)
        {
            var drawn = shells.ToList();
            if (alignSmallPieces)
            {
                var aligned = SmallPieceWeld.Weld(shells, Tolerance.MacroDistance, out double movement);
                Check(aligned != null, "Nearly equal faces could not be aligned again.");
                SmallPieceMovement = movement;
                for (int i = 0; i < shells.Count; i++) shells[i] = aligned[i];
            }
            if (bucket > 0) up = LevelAxis(originals, indices, axis);
            if (alignSmallPieces) (originals, indices) = Follow(drawn, shells, originals, indices);
            before.AddRange(shells.Select(Bounds));
            if (bucket > 0)
            {
                MergeLevels(shells, originals, indices, pairs, Modify.ResolveMaxExtends(null, input, out _), finish);
                return;
            }
            double limit = SelectRooms();
            var reaches = Modify.ResolveMaxExtends(null, input, out _);
            ApplyToRooms(shells, originals, indices, limit, reaches);
        }

        // Weight and MaxExtend are found by the height of the source panel. When the alignment moved a level, its
        // source panels take the new height, so a floor that must stay as drawn is still recognised.
        private (List<List<Face3D>>, Dictionary<Face3D, int>) Follow(List<Shell> drawn, List<Shell> aligned,
            List<List<Face3D>> originals, Dictionary<Face3D, int> indices)
        {
            var moved = new Dictionary<Face3D, int>();
            var rooms = originals.Select((faces, i) =>
            {
                var from = drawn[i].Face3Ds.SelectMany(Loop).Select(Height).ToList();
                var to = aligned[i].Face3Ds.SelectMany(Loop).Select(Height).ToList();
                double Shift(double z) => from.Any(h => Near(h, z)) ? to.OrderBy(h => M.Abs(h - z)).First() - z : 0;
                return faces.Select(face =>
                {
                    var points = Loop(face);
                    double tilt = M.Abs(face.GetPlane().Normal.Unit.DotProduct(up));
                    // Only level and upright faces stay flat when their corners move along the axis.
                    var next = tilt > Tol && tilt < 1 - Tol ? face :
                        new Face3D(new Polygon3D(points.Select(p => (Point3D)p.GetMoved(up * Shift(Height(p)))).ToList()));
                    moved.Add(next, indices[face]);
                    return next;
                }).ToList();
            }).ToList();
            return (rooms, moved);
        }

        private double SelectRooms()
        {
            datum = before.Min(b => b.low);
            if (words.Length == 1 && words[0] == "Storey")
            {
                var pairs = before.OrderBy(b => b.low).ThenBy(b => b.high)
                    .Select(b => FormattableString.Invariant($"{b.low-datum:F6}:{b.high-datum:F6}")).Distinct();
                throw new InvalidOperationException("Storey count maxMove floor ceiling low:high ... Local pairs in metres from the lowest point: " + string.Join(" ", pairs));
            }
            Check(words.Length >= 6 && words[0] == "Storey", "Use Storey count maxMove floor ceiling low:high ...");
            Check(int.TryParse(words[1], NumberStyles.None, CultureInfo.InvariantCulture, out int count),
                "Specify the number of approved rooms.");
            double limit = Number(words[2]);
            floor = datum + Number(words[3]);
            ceiling = datum + Number(words[4]);
            Check(count > 0 && limit > 0 && ceiling > floor + Tol && words.Length - 5 <= before.Count,
                "Invalid storey count, travel, height or source list.");
            foreach (var token in words.Skip(5))
            {
                var ends = token.Split(':');
                Check(ends.Length == 2, "List each approved floor:ceiling pair.");
                double low = datum + Number(ends[0]), high = datum + Number(ends[1]);
                int n = selected.Count;
                for (int i = 0; i < before.Count; i++)
                    if (Near(before[i].low, low) && Near(before[i].high, high))
                        Check(selected.Add(i), "Overlapping source pairs.");
                Check(selected.Count > n, $"Missing source pair {token}.");
            }
            Check(selected.Count == count, $"Selected {selected.Count} rooms, expected {count}.");
            // The approved group must occupy one common slice. A change to either end
            // cannot pass a different storey's opposite face, even through a void.
            Check(selected.Max(i => before[i].low) + Tol < selected.Min(i => before[i].high),
                "Separate non-overlapping storeys.");
            return limit;
        }

        private void ApplyToRooms(List<Shell> shells, List<List<Face3D>> originals, Dictionary<Face3D,int> indices,
            double limit, List<double> reaches)
        {
            for (int i = 0; i < shells.Count; i++)
            {
                var shell = shells[i];
                var b = before[i];
                var point = shell.InternalPoint3D();
                Check(point != null, "Missing interior point.");
                points.Add(point);
                after.Add(selected.Contains(i) ? (floor, ceiling) : b);
                if (!selected.Contains(i)) continue;
                // Measure every end, including any sub-tolerance differences within a cap.
                var loops = shell.Face3Ds.Select(f => (face: f, loop: Loop(f))).ToList();
                foreach (var (face, loop) in loops)
                {
                    var heights = loop.Select(Height).ToList();
                    bool cap = heights.All(z => Near(z,b.low)) || heights.All(z => Near(z,b.high));
                    Check(cap || (M.Abs(face.GetPlane().Normal.DotProduct(up)) <= Tol &&
                        heights.All(z => Near(z,b.low) || Near(z,b.high))), "Pitched roof, inclined wall or stepped room.");
                }
                double travel = loops.SelectMany(f => f.loop).Select(Height)
                    .Max(z => M.Abs(z - (Near(z, b.low) ? floor : ceiling)));
                maximum = M.Max(maximum, travel);
                Check(travel <= limit + 1e-10, $"Room {i} exceeds requested movement.");
                if (travel <= Tol) continue;
                Check(!before.Any(other =>
                    (floor < b.low - Tol && other.high <= b.low + Tol && other.high >= floor - Tol) ||
                    (ceiling > b.high + Tol && other.low >= b.high - Tol && other.low <= ceiling + Tol)),
                    "Movement could cross another storey.");
                foreach (var face in originals[i])
                {
                    int k = indices[face];
                    Check(travel <= reaches[k] + 1e-10 &&
                        (!input[k].TryGetValue(SolverParameter.MaxExtend, out double reach) || travel <= reach + 1e-10)
                        && !input[k].TryGetValue(SolverParameter.Weight, out double _),
                        $"Check MaxExtend or explicit weight on {input[k].Guid}.");
                }
                Point3D Move(Point3D p)
                {
                    double z = Height(p);
                    return (Point3D)p.GetMoved(up * ((Near(z, b.low) ? floor : ceiling) - z));
                }
                shells[i] = new Shell(loops.Select(f =>
                    new Face3D(new Polygon3D(f.loop.Select(Move).ToList()))).ToList());
                Check(shells[i].IsClosed(Tolerance.Distance), "Rebuilt room is open.");
            }
            Check(maximum > Tol, "Storey already aligned.");
        }

        internal string Verify(AdjacencyCluster original, AdjacencyCluster rebuilt)
        {
            Check(before.Count > 0, "Storey alignment requires closed source skins.");
            var oldIds = new Dictionary<Guid,int>();
            var newIds = new Dictionary<Guid,int>();
            Check(original.GetSpaces().Count == points.Count, "Incomplete room correspondence.");
            double delta = 0;
            for (int i = 0; i < points.Count; i++)
            {
                var a = original.GetSpaces(points[i], false);
                var b = rebuilt.GetSpaces(points[i], false);
                Check(a?.Count == 1 && b?.Count == 1, "Room correspondence failed." + (bucket > 0 ? FormattableString.Invariant(
                    $" The point ({points[i].X:0.00}, {points[i].Y:0.00}, {points[i].Z:0.00}) m lies in {a?.Count ?? 0} rooms before and {b?.Count ?? 0} after the merge.") : ""));
                oldIds.Add(a[0].Guid,i);
                newIds.Add(b[0].Guid,i);
                var shell = rebuilt.Shell(b[0]);
                var bounds = Bounds(shell);
                Check(Near(bounds.low, after[i].low) && Near(bounds.high, after[i].high), "Unexpected room elevation.");
                var prior = original.Shell(a[0]);
                var old = Bounds(prior);
                Check(Near(old.low, before[i].low) && Near(old.high, before[i].high), "Source elevations changed on replay.");
                double v = RoomVolume.Of(prior), volume = RoomVolume.Of(shell);
                double expected = bucket > 0 ? ExpectedVolume(i, v) : v * (after[i].high-after[i].low) / (before[i].high-before[i].low);
                Check(M.Abs(volume-expected) <= Tol * M.Max(1,expected), "Unexpected footprint or volume change." +
                    (bucket > 0 ? FormattableString.Invariant($" Room with floor at {Local(before[i].low)} m: {volume:F6} m³, expected {expected:F6} m³.") : ""));
                delta += volume - v;
            }
            if (bucket > 0) return VerifyLevels(original, oldIds, rebuilt, newIds, delta);

            // Compare wall lengths rather than areas because the approved heights change.
            Dictionary<(int, int?, PanelType), double> Pairs(AdjacencyCluster ac, Dictionary<Guid,int> ids,
                List<(double low,double high)> levels)
            {
                var pairs = new Dictionary<(int, int?, PanelType), double>();
                foreach (var panel in ac.GetPanels())
                {
                    var owners = ac.GetSpaces(panel);
                    if (owners.Count == 1)
                    {
                        // Compare external cap areas by owner and type, including ground contact.
                        int owner = ids[owners[0].Guid];
                        if (panel.PanelType.PanelGroup() != PanelGroup.Wall)
                        {
                            var exterior = (owner, (int?)null, panel.PanelType);
                            pairs.TryGetValue(exterior, out double area);
                            pairs[exterior] = area + panel.GetFace3D().GetArea();
                        }
                        continue;
                    }
                    int a = ids[owners[0].Guid], b = ids[owners[1].Guid];
                    bool wall = panel.PanelType.PanelGroup() == PanelGroup.Wall;
                    var key = (M.Min(a,b), (int?)M.Max(a,b), panel.PanelType);
                    double height = wall ? M.Min(levels[a].high,levels[b].high)-M.Max(levels[a].low,levels[b].low) : 1;
                    Check(height > Tol, "Invalid shared boundary.");
                    if (!wall)
                        Check(Near(M.Min(before[a].high,before[b].high), M.Min(after[a].high,after[b].high)),
                            "Cannot move a shared slab.");
                    pairs.TryGetValue(key, out double previous);
                    pairs[key] = previous + panel.GetFace3D().GetArea()/height;
                }
                return pairs;
            }
            var oldPairs = Pairs(original, oldIds, before);
            var newPairs = Pairs(rebuilt, newIds, after);
            Check(oldPairs.Count == newPairs.Count && oldPairs.All(p => newPairs.TryGetValue(p.Key,out double x)
                && Near(p.Value,x)), "Room ownership, exposure, wall length or slab area changed.");
            return FormattableString.Invariant($"Aligned Storey. {selected.Count} rooms, local floor {floor-datum:F6} m, ceiling {ceiling-datum:F6} m, maximum movement {maximum:F6} m, volume change {delta:F5} m³.");
        }
    }
}
