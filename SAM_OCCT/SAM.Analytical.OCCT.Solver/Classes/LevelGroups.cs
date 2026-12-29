// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
using SAM.Geometry.OCCT.Solver;
using System;
using System.Collections.Generic;
using System.Linq;
using M = System.Math;

namespace SAM.Analytical.OCCT.Solver
{
    /// <summary>One flat floor or ceiling height of one room, measured along the building axis.</summary>
    internal sealed class LevelEnd
    {
        /// <summary>Rooms joined by shared walls or slabs have the same block. Blocks never influence each other's levels.</summary>
        internal int Room, Block;
        internal double Height, Area;
        /// <summary>A shared slab, a flat face that meets a slope or an intermediate flat face. It can be a target but never moves.</summary>
        internal bool Fixed;
        /// <summary>The room has a shared slab, so its other end is a better reference than that of a free room.</summary>
        internal bool Anchored;
        /// <summary>Why the end is fixed, for the refusal text.</summary>
        internal string Why;
        /// <summary>The face is almost flat, so no single height is safe. A group that contains it stays as drawn for this reason.</summary>
        internal string Uneven;
        /// <summary>Kept as drawn by an explicit stamp. Neither moves nor attracts other levels.</summary>
        internal bool Stamped;
    }

    /// <summary>
    /// The bucketBetweenLevels rule for recovered rooms: levels of one block that are closer than the bucket become one level.
    /// <para>
    /// LevelFrame.GroupFrames is not reused. It tests each level against the largest one only, so a level outside that reach stays
    /// behind while its neighbours move away from it, and it groups frames that already merged within a fixed 0.15 m. Here a group
    /// is every level reached in steps no larger than the bucket, and it moves as a whole or not at all. Two levels closer than the
    /// bucket therefore never end up further apart.
    /// </para>
    /// </summary>
    internal sealed class LevelGroups
    {
        private const double Tol = TieBreak.LengthTolerance;

        internal sealed class Group
        {
            internal List<LevelEnd> Ends;
            internal double Target;
            /// <summary>Why the group stays as drawn. Null when it is accepted.</summary>
            internal string Refusal;
            /// <summary>The next larger bucket that could change the decision. NaN when there is none.</summary>
            internal double Next = double.NaN;
            /// <summary>The refused group that holds the other end of a room. Null for any other refusal.</summary>
            internal Group Tied;
            internal double Low => Ends[0].Height;
            internal double High => Ends[Ends.Count - 1].Height;
            internal bool Moves(LevelEnd end) => M.Abs(end.Height - Target) > Tol;
            /// <summary>Distance to the closest level of the block outside the group. NaN when there is none.</summary>
            internal double Gap = double.NaN;
        }

        private readonly List<LevelEnd> ends;
        private readonly Func<LevelEnd, double, string> blocked;
        private readonly Func<Func<LevelEnd, double>, (string Reason, List<LevelEnd> Ends)> conflict;

        /// <param name="blocked">Reason why the source panels of an end cannot reach a height, else null.</param>
        /// <param name="conflict">First clash between the heights after the move with the ends involved. A null reason means none.</param>
        internal LevelGroups(IEnumerable<LevelEnd> ends, Func<LevelEnd, double, string> blocked = null,
            Func<Func<LevelEnd, double>, (string, List<LevelEnd>)> conflict = null)
        {
            this.ends = ends.Where(e => !e.Stamped).ToList();
            this.blocked = blocked ?? ((e, z) => null);
            this.conflict = conflict ?? (after => (null, null));
        }

        /// <summary>All groups with more than one level, lowest first. Refused groups stay exactly as drawn.</summary>
        internal List<Group> Plan(double bucket) => Solve(bucket).Where(g => g.High - g.Low > Tol).ToList();

        private List<Group> Solve(double bucket)
        {
            var groups = new List<Group>();
            foreach (var block in ends.GroupBy(e => e.Block))
            {
                Group current = null;
                foreach (var end in block.OrderBy(e => e.Height))
                {
                    double gap = current == null ? double.NaN : end.Height - current.High;
                    if (current == null || gap > bucket + Tol)
                    {
                        if (current != null) current.Gap = Smaller(current.Gap, gap);
                        current = new Group { Ends = new List<LevelEnd>(), Gap = gap };
                        groups.Add(current);
                    }
                    current.Ends.Add(end);
                }
            }
            groups = groups.OrderBy(g => g.Low).ThenBy(g => g.High).ToList();
            foreach (var group in groups) Judge(group, bucket);

            var owner = groups.SelectMany(g => g.Ends.Select(e => (e, g))).ToDictionary(x => x.e, x => x.g);
            double After(LevelEnd e) => owner.TryGetValue(e, out var g) && g.Refusal == null && g.Moves(e) ? g.Target : e.Height;
            // Refusals only accumulate, so this ends.
            while (true)
            {
                if (KeepRoomsTogether(groups)) continue;
                var (reason, involved) = conflict(After);
                if (reason == null) return groups;
                var clashing = involved.Where(e => owner.TryGetValue(e, out var g) && g.Refusal == null && g.Moves(e))
                    .Select(e => owner[e]).Distinct().ToList();
                if (clashing.Count == 0) throw new InvalidOperationException(reason);
                foreach (var g in clashing) Refuse(g, reason, g.Gap);
            }
        }

        private static double Smaller(double a, double b) => double.IsNaN(a) ? b : double.IsNaN(b) ? a : M.Min(a, b);

        private static void Refuse(Group group, string reason, double next)
        {
            group.Refusal = reason;
            group.Next = next;
        }

        private void Judge(Group group, double bucket)
        {
            var fixedLevels = Levels(group.Ends.Where(e => e.Fixed));
            group.Target = fixedLevels.Count > 0 ? fixedLevels[0].Height : Reference(group.Ends);
            if (group.High - group.Low <= Tol) return;
            var uneven = group.Ends.FirstOrDefault(e => e.Uneven != null);
            if (uneven != null) { Refuse(group, uneven.Uneven, double.NaN); return; }
            if (fixedLevels.Count > 1)
            {
                string Why(double z) => group.Ends.FirstOrDefault(e => e.Fixed && e.Why != null && M.Abs(e.Height - z) <= Tol)?.Why ?? "a fixed level";
                double low = fixedLevels[0].Height, high = fixedLevels[fixedLevels.Count - 1].Height;
                Refuse(group, high - low > Tolerance.MacroDistance ? $"they include two levels that cannot move ({Why(low)} and {Why(high)})"
                    : FormattableString.Invariant($"{Why(low)} and {Why(high)} are not quite level with each other. They differ by {(high - low) * 1000:0.######} mm. Make them level in the source model"), group.Gap);
                return;
            }
            if (group.Ends.GroupBy(e => e.Room).Any(r => r.Max(e => e.Height) - r.Min(e => e.Height) > Tol))
            { Refuse(group, "they include two levels of the same room", group.Gap); return; }
            double travel = group.Ends.Max(e => M.Abs(e.Height - group.Target));
            // A panel that cannot follow is named at once, also when the bucket is too small.
            string reason = group.Ends.Where(group.Moves).Select(end => blocked(end, group.Target)).FirstOrDefault(r => r != null);
            if (travel > bucket + Tol)
                Refuse(group, FormattableString.Invariant($"{travel:F6} m of movement is needed") + (reason == null ? "" : $", but {reason}"), Smaller(travel, group.Gap));
            else if (reason != null)
                Refuse(group, reason, group.Gap);
        }

        // A room that would move at both ends keeps its drawn height unless both groups are accepted.
        private static bool KeepRoomsTogether(List<Group> groups)
        {
            var refused = new Dictionary<int, Group>();
            foreach (var g in groups.Where(g => g.Refusal != null))
                foreach (var e in g.Ends.Where(e => !e.Fixed && g.Moves(e))) refused[e.Room] = g;
            var tied = groups.FirstOrDefault(g => g.Refusal == null && g.Ends.Any(e => g.Moves(e) && refused.ContainsKey(e.Room)));
            if (tied == null) return false;
            var other = refused[tied.Ends.First(e => tied.Moves(e) && refused.ContainsKey(e.Room)).Room];
            Refuse(tied, "the other end of a room stays as drawn", Smaller(tied.Gap, other.Next));
            tied.Tied = other;
            return true;
        }

        private static List<(double Height, double Area)> Levels(IEnumerable<LevelEnd> ends)
        {
            var levels = new List<(double Height, double Area)>();
            foreach (var end in ends.OrderBy(e => e.Height))
            {
                int last = levels.Count - 1;
                if (last >= 0 && end.Height - levels[last].Height <= Tol) levels[last] = (levels[last].Height, levels[last].Area + end.Area);
                else levels.Add((end.Height, end.Area));
            }
            return levels;
        }

        // The level with most area, preferably among rooms on a shared slab. Equal areas take the lowest level. Far from the origin
        // the coordinates themselves are rounded, so areas are equal within 1e-6 m².
        private static double Reference(List<LevelEnd> ends)
        {
            var levels = Levels(ends.Any(e => e.Anchored) ? ends.Where(e => e.Anchored) : ends);
            double most = levels.Max(l => l.Area);
            return levels.First(l => TieBreak.Ties(l.Area, most, Tol)).Height;
        }

        /// <summary>Smallest bucket above the given one that accepts the group containing this end. NaN when none does. A larger bucket
        /// can also enlarge the group, so the grouping is repeated for every value at which the decision can change.</summary>
        internal double SmallestBucket(LevelEnd end, double bucket)
        {
            while (true)
            {
                var group = Solve(bucket).Single(g => g.Ends.Contains(end));
                if (group.Refusal == null) return bucket;
                if (double.IsNaN(group.Next)) return double.NaN;
                bucket = group.Next;
            }
        }
    }
}
