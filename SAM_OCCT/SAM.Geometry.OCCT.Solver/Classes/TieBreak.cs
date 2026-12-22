// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using System;
using System.Collections.Generic;
using System.Linq;
using SAM.Geometry.Spatial;

namespace SAM.Geometry.OCCT.Solver
{
    /// <summary>
    /// Presentation-independent ranking for the area-, weight- and elevation-ranked choices of Stage A (Clean3D), SAM-BIM/SAM_OCCT#93.
    /// <para>
    /// A ranking key computed from geometry (an area, a length-derived weight) carries floating-point noise that depends on where
    /// the model stands: the same wall can measure 18.045720000000003 m² in place and 18.04572 m² after a translation. Sorting on
    /// the raw value, with input order as the final fallback, lets that noise or the order of the input list pick the backer, the
    /// dominant wall or the surviving skin. Here a key is compared within a tolerance instead: values are sorted, and consecutive
    /// values closer than the tolerance form one band, which the next key orders. The keys after the primary one are geometric and
    /// rigid-motion invariant (distance of the panel from the model centroid, offset of its plane from that centroid). Only panels
    /// that tie on every key - mirror-symmetric twins - fall back to the lowest source index.
    /// </para>
    /// <para>
    /// The primary keys tie only within <see cref="RelativeTolerance"/>: accumulated rounding noise, never a real difference in
    /// size. Where no two values lie within the tolerance the ranking is the plain raw-value order, so the rule touches only ties.
    /// </para>
    /// </summary>
    internal static class TieBreak
    {
        /// <summary>Absolute tolerance (m²) within which two areas tie, on top of <see cref="RelativeTolerance"/>. Zero: areas tie
        /// only within the relative tolerance.</summary>
        public const double AreaTolerance = 0.0;

        /// <summary>Absolute tolerance (m) within which two lengths, elevations or positional offsets tie.</summary>
        public const double LengthTolerance = 1e-6;

        /// <summary>Relative tolerance within which two values tie: 1e-10 of the larger magnitude. The area of a wall recomputed after
        /// a 10 km translation differs from the original by up to about 1e-11 of its size; 1e-10 absorbs that and is still less than
        /// 0.01 mm² on a 100 m² slab (SAM-BIM/SAM_OCCT#93).</summary>
        public const double RelativeTolerance = 1e-10;

        /// <summary>True when <paramref name="a"/> and <paramref name="b"/> lie within <paramref name="absolute"/> of each other,
        /// or within <see cref="RelativeTolerance"/> of the larger magnitude.</summary>
        public static bool Ties(double a, double b, double absolute)
        {
            if (double.IsNaN(a) || double.IsNaN(b))
            {
                return false;
            }

            double magnitude = System.Math.Max(System.Math.Abs(a), System.Math.Abs(b));
            return System.Math.Abs(a - b) <= System.Math.Max(absolute, RelativeTolerance * magnitude);
        }

        /// <summary>True when the two panels' areas tie within <see cref="AreaTolerance"/> and <see cref="RelativeTolerance"/>:
        /// congruent skins, for the midplane survivor rule (OD-2).</summary>
        public static bool AreasTie(SnappedPanel a, SnappedPanel b)
        {
            return a != null && b != null && Ties(a.GetArea(), b.GetArea(), AreaTolerance);
        }

        /// <summary>
        /// The plane midway between two near-parallel panels, the same whichever is passed first: its normal bisects the two normals
        /// (taken on the side of <paramref name="a"/>'s normal) and it passes through the midpoint of the two centroids. Null when
        /// either panel has no plane. The midplane survivor of two congruent opposed skins (OD-2, SAM-BIM/SAM_OCCT#93).
        /// </summary>
        public static Plane SymmetricMidplane(SnappedPanel a, SnappedPanel b)
        {
            if (a?.Plane == null || b?.Plane == null)
            {
                return null;
            }

            Vector3D na = a.Plane.Normal.Unit;
            Vector3D nb = b.Plane.Normal.Unit;
            if (na.DotProduct(nb) < 0)
            {
                nb = nb.GetNegated();
            }

            Vector3D sum = new Vector3D(na.X + nb.X, na.Y + nb.Y, na.Z + nb.Z);
            if (sum.Length <= 1e-9)
            {
                return null;
            }

            Point3D ca = Centroid(a.Face3D) ?? a.Plane.Origin;
            Point3D cb = Centroid(b.Face3D) ?? b.Plane.Origin;
            return new Plane(new Point3D(0.5 * (ca.X + cb.X), 0.5 * (ca.Y + cb.Y), 0.5 * (ca.Z + cb.Z)), sum.Unit);
        }

        /// <summary>
        /// The mean plane of near-parallel panels, the generalisation of <see cref="SymmetricMidplane"/> to a stack: the mean of the
        /// normals (all taken on the side of the first) through the mean of the centroids. The same whatever the order of
        /// <paramref name="panels"/>, up to the sense of the normal. Null when undefined.
        /// </summary>
        public static Plane MeanPlane(IReadOnlyList<SnappedPanel> panels)
        {
            if (panels == null || panels.Count == 0 || panels.Any(x => x?.Plane == null))
            {
                return null;
            }

            Vector3D first = panels[0].Plane.Normal.Unit;
            List<Vector3D> normals = panels.Select(x => x.Plane.Normal.Unit).Select(x => x.DotProduct(first) < 0 ? x.GetNegated() : x).ToList();
            Vector3D sum = new Vector3D(normals.Sum(x => x.X), normals.Sum(x => x.Y), normals.Sum(x => x.Z));
            Point3D centre = WeightedCentroid(panels.Select(x => (Centroid(x.Face3D) ?? x.Plane.Origin, x.WallShare)));
            return sum.Length <= 1e-9 || centre == null ? null : new Plane(centre, sum.Unit);
        }

        /// <summary>
        /// The class of each item when the values that tie are chained: items whose sorted values tie one after the other share a
        /// class, exactly the bands <see cref="Order{T}"/> ranks them in. Deciding whether two items tie by their classes keeps
        /// that decision consistent with the ranking: compared pairwise, the ends of a chain A~B~C would rank as equal but not tie.
        /// </summary>
        internal static Dictionary<T, int> Classes<T>(IEnumerable<T> items, Func<T, double> value, double tolerance)
        {
            Dictionary<T, int> result = new Dictionary<T, int>();
            int current = 0;
            double? previous = null;
            foreach ((T item, double v) in (items ?? Enumerable.Empty<T>()).Select(x => (x, value(x))).OrderBy(x => x.Item2))
            {
                if (previous != null && !Ties(previous.Value, v, tolerance))
                {
                    current++;
                }

                previous = v;
                result[item] = current;
            }

            return result;
        }

        /// <summary>
        /// The reference point of the positional tie keys for each panel: the area-weighted centroid of the part of the model the
        /// panel belongs to. Panels belong together when their bounding spheres come within <paramref name="reach"/> of each other,
        /// directly or through others; a sphere does not change when the model is turned. A panel elsewhere, connected to nothing
        /// here, therefore has no say in how a tie is resolved.
        /// </summary>
        internal static Dictionary<SnappedPanel, Point3D> References(IReadOnlyList<SnappedPanel> panels, double reach = ReferenceReach)
        {
            List<(SnappedPanel Panel, Point3D Centre, double Radius)> spheres = new List<(SnappedPanel, Point3D, double)>();
            foreach (SnappedPanel panel in (panels ?? new List<SnappedPanel>()).Where(x => x != null).Distinct())
            {
                Face3D face3D = panel.SourceFace3Ds?.FirstOrDefault() ?? panel.Face3D;
                Point3D centre = Centroid(face3D);
                List<Point3D> points = (face3D?.GetExternalEdge3D() as ISegmentable3D)?.GetPoints();
                spheres.Add((panel, centre, centre == null || points == null ? 0 : points.Max(x => x.Distance(centre))));
            }

            int[] parent = Enumerable.Range(0, spheres.Count).ToArray();
            int Find(int i)
            {
                while (parent[i] != i)
                {
                    parent[i] = parent[parent[i]];
                    i = parent[i];
                }

                return i;
            }

            for (int i = 0; i < spheres.Count; i++)
            {
                for (int j = i + 1; j < spheres.Count; j++)
                {
                    int a = Find(i), b = Find(j);
                    if (a != b && spheres[i].Centre != null && spheres[j].Centre != null
                        && spheres[i].Centre.Distance(spheres[j].Centre) <= spheres[i].Radius + spheres[j].Radius + reach)
                    {
                        parent[b] = a;
                    }
                }
            }

            Dictionary<SnappedPanel, Point3D> result = new Dictionary<SnappedPanel, Point3D>();
            foreach (IGrouping<int, int> part in Enumerable.Range(0, spheres.Count).GroupBy(Find))
            {
                Point3D reference = ModelCentroid(part.Select(i => spheres[i].Panel));
                foreach (int i in part)
                {
                    result[spheres[i].Panel] = reference;
                }
            }

            return result;
        }

        /// <summary>Gap (m) between the bounding spheres of two panels up to which they belong to the same part of the model
        /// (<see cref="References"/>): wider than any capture range or wall thickness.</summary>
        internal const double ReferenceReach = 1.0;

        /// <summary>The mean of the external-boundary vertices of <paramref name="face3D"/>: a point that moves with the face under
        /// any rigid motion and does not depend on where the loop starts. Null when degenerate.</summary>
        public static Point3D Centroid(Face3D face3D)
        {
            List<Point3D> points = (face3D?.GetExternalEdge3D() as ISegmentable3D)?.GetPoints();
            if (points == null || points.Count == 0)
            {
                return null;
            }

            double x = 0, y = 0, z = 0;
            foreach (Point3D point in points)
            {
                x += point.X;
                y += point.Y;
                z += point.Z;
            }

            return new Point3D(x / points.Count, y / points.Count, z / points.Count);
        }

        /// <summary>A point of <paramref name="face3D"/>: its <see cref="Centroid"/> when that lies on the face, else (an L-shape, a
        /// face with an opening there) an internal point.</summary>
        public static Point3D InsidePoint(Face3D face3D, double tolerance)
        {
            Point3D centroid = Centroid(face3D);
            return centroid != null && face3D.Inside(centroid, tolerance) ? centroid : face3D?.GetInternalPoint3D(tolerance) ?? centroid;
        }

        /// <summary>
        /// The area-weighted centroid of <paramref name="panels"/>: the reference point of the positional tie keys. It moves with
        /// the model under a rigid motion. Null when no panel has a measurable face.
        /// </summary>
        public static Point3D ModelCentroid(IEnumerable<SnappedPanel> panels)
        {
            List<(Point3D Point, double Area)> parts = new List<(Point3D, double)>();
            foreach (SnappedPanel panel in panels ?? Enumerable.Empty<SnappedPanel>())
            {
                Point3D centroid = Centroid(panel?.SourceFace3Ds?.FirstOrDefault() ?? panel?.Face3D);
                double area = panel?.GetArea() ?? 0;
                if (centroid != null && area > 0)
                {
                    parts.Add((centroid, area));
                }
            }

            return WeightedCentroid(parts);
        }

        /// <summary>The weighted mean of <paramref name="points"/>, summed in coordinate order so that a reordered input gives the same
        /// bits. Null when no point has a positive weight.</summary>
        public static Point3D WeightedCentroid(IEnumerable<(Point3D Point, double Weight)> points)
        {
            double x = 0, y = 0, z = 0, w = 0;
            foreach ((Point3D point, double weight) in (points ?? Enumerable.Empty<(Point3D Point, double Weight)>())
                .Where(p => p.Point != null && p.Weight > 0)
                .OrderBy(p => p.Point.X).ThenBy(p => p.Point.Y).ThenBy(p => p.Point.Z).ThenBy(p => p.Weight))
            {
                x += weight * point.X;
                y += weight * point.Y;
                z += weight * point.Z;
                w += weight;
            }

            return w <= 0 ? null : new Point3D(x / w, y / w, z / w);
        }

        /// <summary>Signed distance of <paramref name="origin"/> from <paramref name="reference"/> along <paramref name="normal"/>: the
        /// elevation of a level measured from the model instead of from the world origin (0 when any of them is undefined).</summary>
        public static double RelativeElevation(Vector3D normal, Point3D origin, Point3D reference)
        {
            return normal == null || origin == null || reference == null
                ? 0
                : normal.X * (origin.X - reference.X) + normal.Y * (origin.Y - reference.Y) + normal.Z * (origin.Z - reference.Z);
        }

        /// <summary>Distance between two points (0 when either is undefined).</summary>
        public static double Distance(Point3D point, Point3D reference)
        {
            return point == null || reference == null ? 0 : point.Distance(reference);
        }

        /// <summary>Distance from <paramref name="reference"/> to the panel's centroid (0 when either is undefined).</summary>
        public static double DistanceFrom(SnappedPanel panel, Point3D reference)
        {
            Point3D centroid = Centroid(panel?.SourceFace3Ds?.FirstOrDefault() ?? panel?.Face3D);
            return Distance(centroid, reference);
        }

        /// <summary>Unsigned distance from <paramref name="reference"/> to the panel's plane (0 when either is undefined).</summary>
        public static double PlaneOffsetFrom(SnappedPanel panel, Point3D reference)
        {
            return panel?.Plane == null || reference == null ? 0 : System.Math.Abs(panel.Plane.Distance(reference));
        }

        /// <summary>
        /// <paramref name="panels"/> by area, largest first, with ties broken by the positional keys relative to
        /// <paramref name="reference"/> (null: <see cref="References"/>) and then by the lowest source index.
        /// </summary>
        public static List<SnappedPanel> ByAreaDescending(IEnumerable<SnappedPanel> panels, Point3D reference = null)
        {
            List<SnappedPanel> list = (panels ?? Enumerable.Empty<SnappedPanel>()).ToList();
            Dictionary<SnappedPanel, Point3D> references = reference == null ? References(list) : null;
            Point3D Centre(SnappedPanel panel) => reference ?? (panel != null && references.TryGetValue(panel, out Point3D point) ? point : null);
            return Order(list, new[]
            {
                Key(x => x.GetArea(), descending: true, AreaTolerance),
                Key(x => DistanceFrom(x, Centre(x)), descending: false, LengthTolerance),
                Key(x => PlaneOffsetFrom(x, Centre(x)), descending: true, LengthTolerance),
            });
        }

        /// <summary>
        /// The snap-priority order (<see cref="Panel3DSnapSolver.OrderForSnap"/>): weight, then bucket size, then area, all
        /// descending, each compared within a tolerance, then the positional keys relative to the centroid of the part of the model
        /// each panel belongs to (<see cref="References"/>), then the lowest source index.
        /// </summary>
        public static List<SnappedPanel> BySnapPriority(IEnumerable<SnappedPanel> panels)
        {
            List<SnappedPanel> list = (panels ?? Enumerable.Empty<SnappedPanel>()).ToList();
            Dictionary<SnappedPanel, Point3D> references = References(list);
            Point3D Centre(SnappedPanel panel) => panel != null && references.TryGetValue(panel, out Point3D point) ? point : null;
            return Order(list, new[]
            {
                Key(x => x.Weight, descending: true, 0.0),
                Key(x => x.BucketSize, descending: true, LengthTolerance),
                Key(x => x.GetArea(), descending: true, AreaTolerance),
                Key(x => DistanceFrom(x, Centre(x)), descending: false, LengthTolerance),
                Key(x => PlaneOffsetFrom(x, Centre(x)), descending: true, LengthTolerance),
            });
        }

        /// <summary>One ranking key: the value, its direction and the absolute tolerance within which two values tie (on top of
        /// <see cref="RelativeTolerance"/>).</summary>
        internal sealed class RankKey<T>
        {
            public RankKey(Func<T, double> value, bool descending, double tolerance)
            {
                Value = value;
                Descending = descending;
                Tolerance = tolerance;
            }

            public Func<T, double> Value { get; }

            public bool Descending { get; }

            public double Tolerance { get; }
        }

        internal static RankKey<SnappedPanel> Key(Func<SnappedPanel, double> value, bool descending, double tolerance)
        {
            return new RankKey<SnappedPanel>(value, descending, tolerance);
        }

        /// <summary>Orders panels by <paramref name="keys"/> (see <see cref="Order{T}"/>), panels that tie on every key by their
        /// lowest source index.</summary>
        internal static List<SnappedPanel> Order(IEnumerable<SnappedPanel> panels, IList<RankKey<SnappedPanel>> keys)
        {
            return Order(panels, keys, x => x?.SourceIndices == null || x.SourceIndices.Count == 0 ? int.MaxValue : x.SourceIndices.Min());
        }

        /// <summary>
        /// Orders <paramref name="items"/> by <paramref name="keys"/> lexicographically, each key compared within its tolerance:
        /// the items are sorted on the first key, consecutive values that tie form a band, and each band is ordered by the next key.
        /// Items that tie on every key are ordered by <paramref name="fallback"/>, then kept in input order. The bands depend only on
        /// the values, not on the input order.
        /// </summary>
        internal static List<T> Order<T>(IEnumerable<T> items, IList<RankKey<T>> keys, Func<T, int> fallback)
        {
            List<(T Item, double[] Values, int Index)> entries = new List<(T, double[], int)>();
            foreach (T item in items ?? Enumerable.Empty<T>())
            {
                double[] values = keys.Select(k => item == null ? double.NaN : k.Value(item)).ToArray();
                entries.Add((item, values, fallback(item)));
            }

            List<T> result = new List<T>(entries.Count);
            Append(entries, keys, 0, result);
            return result;
        }

        private static void Append<T>(List<(T Item, double[] Values, int Index)> entries, IList<RankKey<T>> keys, int level, List<T> result)
        {
            if (entries.Count == 0)
            {
                return;
            }

            if (entries.Count == 1)
            {
                result.Add(entries[0].Item);
                return;
            }

            if (level >= keys.Count)
            {
                result.AddRange(entries.OrderBy(x => x.Index).Select(x => x.Item));
                return;
            }

            RankKey<T> key = keys[level];
            List<(T Item, double[] Values, int Index)> sorted = key.Descending
                ? entries.OrderByDescending(x => Sortable(x.Values[level], true)).ToList()
                : entries.OrderBy(x => Sortable(x.Values[level], false)).ToList();

            int start = 0;
            for (int i = 1; i <= sorted.Count; i++)
            {
                if (i < sorted.Count && Ties(sorted[i - 1].Values[level], sorted[i].Values[level], key.Tolerance))
                {
                    continue;
                }

                Append(sorted.GetRange(start, i - start), keys, level + 1, result);
                start = i;
            }
        }

        private static double Sortable(double value, bool descending)
        {
            // An undefined value ranks last either way.
            return double.IsNaN(value) ? (descending ? double.NegativeInfinity : double.PositiveInfinity) : value;
        }
    }
}
