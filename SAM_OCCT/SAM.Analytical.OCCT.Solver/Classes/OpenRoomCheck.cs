// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SAM.Analytical.OCCT.Solver
{
    /// <summary>
    /// Names places that look like a room with a wall, floor or ceiling missing in the input. Such a room is no closed volume in
    /// the drawing, so <see cref="DrawnVolumeCheck"/> cannot miss it, and the rooms that remain are closed, so the closure gate passes.
    /// The check reads geometry and adds one Warning; it never changes or refuses a result.
    /// </summary>
    /// <remarks>
    /// A probe stands in front of each side of each panel, half-way to the panel opposite. A probe that lies in no room and in no drawn
    /// volume looks around. In a room with one side missing, everything open lies on that side, and the half of the view that faces away from
    /// it is full of panels. This holds however wide the missing side is. In the open air beside a building it does not. One probe can stand
    /// in a niche, so two that see each other are needed.
    /// <para>A recess in a facade is open on one side as well, but its panels bound the rooms behind them. So a place is named only when
    /// one of its panels bounds no room on either side, or when it is closed all but for a small opening (<see cref="ClosedShare"/>). A flat roof
    /// with parapets is open on one side too, but shallow: moved by <see cref="MinDepth"/> towards the open side, the probe must still have
    /// panels all around it.</para>
    /// <para>Not found: a room of which more than one side is missing, a missing partition (its two rooms become one closed room), and
    /// a space with less than <see cref="MinWidth"/> between its sides, which is a cavity, and one that is shallow towards its missing side, which is
    /// a niche. A loggia with panels of its own, or a deep courtyard with a floor, can be named, so the message says "if it is a room".</para>
    /// </remarks>
    internal static class OpenRoomCheck
    {
        /// <summary>The share of directions with a panel, in the half of the view that faces away from the open side.</summary>
        internal const double EnclosedShare = 0.95;

        /// <summary>The share of directions with a panel, in the whole view, at which a place needs no loose panel to be named.</summary>
        internal const double ClosedShare = 0.8;

        /// <summary>The distances (m) from a panel at which a room it bounds is looked for: the solve may have moved the wall.</summary>
        private static readonly double[] offsets = { 0.1, 0.3, 0.6 };

        /// <summary>The largest open share of the whole view: half of it, and the tolerance of the other half.</summary>
        private const double MaxOpenShare = 0.525;

        /// <summary>The smallest distance (m) between two facing panels with a probe between them.</summary>
        internal const double MinWidth = 0.6;

        /// <summary>How far (m) the sides of a place must go on from the probe towards the open side.</summary>
        internal const double MinDepth = 0.6;

        /// <summary>The largest distance (m) of a probe from its panel.</summary>
        private const double MaxOffset = 1.5;

        /// <summary>A panel farther away (m) does not enclose a probe.</summary>
        private const double MaxView = 50;

        private const int DirectionCount = 120;

        private const int AroundCount = 24;

        private static readonly List<Vector3D> directions = Enumerable.Range(0, DirectionCount).Select(Direction).ToList();

        /// <summary>A drawn face with what a ray needs of it.</summary>
        private sealed class Target
        {
            internal Face3D Face3D;
            internal Point3D Origin;
            internal Vector3D Normal;
            internal BoundingBox3D Box;
        }

        private sealed class Probe
        {
            internal Point3D Location;
            internal double Share;
            internal bool Loose;
            internal int Group;
        }

        /// <summary>The places, one point for each, in an order that does not depend on the order of the faces.</summary>
        /// <param name="drawn">The faces of the input.</param>
        /// <param name="rooms">The shells of the rooms of the result and of the closed volumes of the input: a place in one of them is known.</param>
        internal static List<Point3D> Find(IEnumerable<Face3D> drawn, IEnumerable<Shell> rooms)
        {
            List<Target> targets = (drawn ?? Enumerable.Empty<Face3D>()).Where(x => x?.GetPlane()?.Normal != null && x.IsValid()).Select(x => new Target
            {
                Face3D = x,
                Origin = x.GetPlane().Origin,
                Normal = x.GetPlane().Normal.Unit,
                Box = new BoundingBox3D(x.GetBoundingBox(), Tolerance.MacroDistance)
            }).ToList();
            List<(Shell Shell, BoundingBox3D Box)> known = (rooms ?? Enumerable.Empty<Shell>()).Where(x => x?.GetBoundingBox() != null).Select(x => (x, x.GetBoundingBox())).ToList();

            bool IsKnown(Point3D point) => known.Any(x => x.Box.InRange(point, Tolerance.MacroDistance) && (x.Shell.Inside(point) || x.Shell.On(point, Tolerance.MacroDistance)));

            List<Probe> probes = new List<Probe>();
            foreach (Target target in targets)
            {
                Point3D point = target.Face3D.GetInternalPoint3D();
                if (point == null)
                {
                    continue;
                }

                foreach (double sign in new[] { 1.0, -1.0 })
                {
                    Vector3D normal = target.Normal * sign;
                    double width = Distance(Move(point, normal, Tolerance.MacroDistance), normal, targets, true) ?? 2 * MaxOffset;
                    if (width < MinWidth)
                    {
                        continue;
                    }

                    Point3D location = Move(point, normal, System.Math.Min(0.5 * width, MaxOffset));
                    if (IsKnown(location))
                    {
                        continue;
                    }

                    if (IsEnclosed(location, targets, out double share, out Vector3D side) && (side == null || IsDeep(location, side, targets)))
                    {
                        bool loose = !offsets.SelectMany(x => new[] { x, -x }).Any(x => IsKnown(Move(point, normal, x)));
                        probes.Add(new Probe { Location = location, Share = share, Loose = loose, Group = probes.Count });
                    }
                }
            }

            for (int i = 0; i < probes.Count; i++)
            {
                for (int j = i + 1; j < probes.Count; j++)
                {
                    int from = probes[j].Group, to = probes[i].Group;
                    if (from != to && Sees(probes[i].Location, probes[j].Location, targets))
                    {
                        probes.FindAll(x => x.Group == from).ForEach(x => x.Group = to);
                    }
                }
            }

            return probes.GroupBy(x => x.Group).Where(x => Spread(x.ToList()) && (x.Any(y => y.Loose) || Spread(x.Where(y => y.Share >= ClosedShare).ToList())))
                .Select(x => x.OrderByDescending(y => System.Math.Round(y.Share, 2)).ThenBy(y => System.Math.Round(y.Location.Z, 2))
                    .ThenBy(y => System.Math.Round(y.Location.X, 2)).ThenBy(y => System.Math.Round(y.Location.Y, 2)).First().Location)
                .OrderBy(x => System.Math.Round(x.Z, 2)).ThenBy(x => System.Math.Round(x.X, 2)).ThenBy(x => System.Math.Round(x.Y, 2)).ToList();
        }

        /// <summary>Finds and reports. The solve is complete when this runs, so a failure here is reported and never thrown: the caller must
        /// get the result.</summary>
        internal static void Run(IEnumerable<Face3D> drawn, IEnumerable<SolverCell> solved, Func<IEnumerable<SolverCell>> drawnCells, SolverDiagnostics diagnostics)
        {
            List<SolverCell> cells = (solved ?? Enumerable.Empty<SolverCell>()).ToList();
            if (cells.Count == 0)
            {
                return; // nothing was solved, and that is reported elsewhere
            }

            try
            {
                Report(Find(drawn, cells.Concat(drawnCells() ?? Enumerable.Empty<SolverCell>()).Select(x => x?.Shell)), diagnostics);
            }
            catch (Exception exception) when (!(exception is OutOfMemoryException))
            {
                diagnostics?.Add(SolverStage.Heal, DiagnosticCode.DrawnVolumeCheckSkipped, OcctDiagnosticSeverity.Warning, string.Format(CultureInfo.InvariantCulture,
                    "The input was not checked for rooms with a missing side, so they are not reported ({0}: {1}). The solved geometry is not affected.",
                    exception.GetType().Name, exception.Message));
            }
        }

        internal static void Report(List<Point3D> places, SolverDiagnostics diagnostics)
        {
            if (places == null || places.Count == 0 || diagnostics == null)
            {
                return;
            }

            bool one = places.Count == 1;
            diagnostics.Add(SolverStage.Heal, DiagnosticCode.DrawnRoomOpen, OcctDiagnosticSeverity.Warning,
                string.Format(CultureInfo.InvariantCulture, "{0} {1} enclosed on most sides in the input, but in no room of the result: {2}{3}. If {4}, a wall, floor or ceiling is missing or too short there.",
                    places.Count, one ? "place is" : "places are",
                    string.Join(", ", places.Take(DrawnVolumeCheck.MaxNamed).Select(x => string.Format(CultureInfo.InvariantCulture, "({0:0.00}, {1:0.00}, {2:0.00}) m", x.X, x.Y, x.Z))),
                    places.Count > DrawnVolumeCheck.MaxNamed ? string.Format(CultureInfo.InvariantCulture, " and {0} more", places.Count - DrawnVolumeCheck.MaxNamed) : string.Empty,
                    one ? "it is a room" : "they are rooms"),
                places);
        }

        /// <summary>True when everything open lies on one side of the point: the half of the view that faces away from it has panels.</summary>
        /// <param name="share">The share of all directions with a panel.</param>
        /// <param name="side">The direction of the open side; null when nothing is open.</param>
        private static bool IsEnclosed(Point3D point, List<Target> targets, out double share, out Vector3D side)
        {
            share = 0;
            side = null;
            List<Vector3D> open = new List<Vector3D>();
            foreach (Vector3D direction in directions)
            {
                if (Distance(point, direction, targets, false) == null)
                {
                    open.Add(direction);
                    if (open.Count > MaxOpenShare * DirectionCount)
                    {
                        return false;
                    }
                }
            }

            share = 1 - (double)open.Count / DirectionCount;
            Vector3D sum = new Vector3D(open.Sum(x => x.X), open.Sum(x => x.Y), open.Sum(x => x.Z));
            if (sum.Length <= Tolerance.MacroDistance)
            {
                return open.Count == 0;
            }

            side = sum.Unit;
            int away = directions.Count(x => x.DotProduct(sum) < 0);
            return open.Count(x => x.DotProduct(sum) < 0) <= (1 - EnclosedShare) * away;
        }

        /// <summary>True when the sides of the place go on for <see cref="MinDepth"/> from the point towards the open side.</summary>
        private static bool IsDeep(Point3D point, Vector3D side, List<Target> targets)
        {
            // The mean of the open directions is a few degrees off; the panels give the direction itself.
            Vector3D axis = targets.SelectMany(x => new[] { x.Normal, x.Normal * -1.0 }).OrderByDescending(x => x.DotProduct(side)).First();
            axis = axis.DotProduct(side) > 0.9 ? axis : side;
            Vector3D first = axis.CrossProduct(System.Math.Abs(axis.Z) < 0.9 ? Vector3D.WorldZ : Vector3D.WorldX).Unit, second = axis.CrossProduct(first);
            Point3D moved = Move(point, axis, MinDepth);
            int around = Enumerable.Range(0, AroundCount).Select(x => (x + 0.5) * 2 * System.Math.PI / AroundCount)
                .Count(x => Distance(moved, first * System.Math.Cos(x) + second * System.Math.Sin(x), targets, false) != null);
            return around >= EnclosedShare * AroundCount;
        }

        /// <summary>The distance to a panel in a direction: the nearest, or any. Null when there is none within <see cref="MaxView"/>.</summary>
        private static double? Distance(Point3D point, Vector3D direction, List<Target> targets, bool nearest, double limit = MaxView)
        {
            double? result = null;
            foreach (Target target in targets)
            {
                double slope = target.Normal.DotProduct(direction);
                if (System.Math.Abs(slope) < 1e-6)
                {
                    continue;
                }

                double distance = target.Normal.DotProduct(new Vector3D(point, target.Origin)) / slope;
                if (distance <= 0 || distance >= (result ?? limit))
                {
                    continue;
                }

                Point3D hit = Move(point, direction, distance);
                if (target.Box.InRange(hit) && (target.Face3D.Inside(hit) || target.Face3D.OnEdge(hit)))
                {
                    result = distance;
                    if (!nearest)
                    {
                        return result;
                    }
                }
            }

            return result;
        }

        private static bool Sees(Point3D from, Point3D to, List<Target> targets)
        {
            double length = from.Distance(to);
            return length <= Tolerance.MacroDistance || Distance(from, new Vector3D(from, to).Unit, targets, false, length) == null;
        }

        /// <summary>True when the probes are not all at one point.</summary>
        private static bool Spread(List<Probe> probes)
        {
            return probes.Count > 1 && probes.Any(x => x.Location.Distance(probes[0].Location) > Tolerance.MacroDistance);
        }

        /// <summary>Directions spread evenly over the sphere.</summary>
        private static Vector3D Direction(int index)
        {
            double z = 1 - (2 * index + 1.0) / DirectionCount, angle = index * System.Math.PI * (3 - System.Math.Sqrt(5)), radius = System.Math.Sqrt(1 - z * z);
            return new Vector3D(radius * System.Math.Cos(angle), radius * System.Math.Sin(angle), z);
        }

        private static Point3D Move(Point3D point, Vector3D direction, double distance)
        {
            return new Point3D(point.X + distance * direction.X, point.Y + distance * direction.Y, point.Z + distance * direction.Z);
        }
    }
}
