// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using System;
using System.Collections.Generic;
using System.Linq;
using SAM.Geometry.Spatial;

namespace SAM.Geometry.OCCT.Solver
{
    /// <summary>
    /// Presentation-independent ranking for the area- and weight-ranked choices of Stage A (Clean3D), SAM-BIM/SAM_OCCT#93.
    /// <para>
    /// A ranking key computed from geometry (an area, a length-derived weight) carries floating-point noise that depends on where
    /// the model stands: the same wall can measure 18.045720000000003 m² in place and 18.04572 m² after a translation. Sorting on
    /// the raw value, with input order as the final fallback, lets that noise or the order of the input list pick the backer, the
    /// dominant wall or the surviving skin. Here a key is compared within a tolerance instead: values are sorted, and consecutive
    /// values closer than the tolerance form one band, which the next key orders. The keys after the primary one are geometric and
    /// rigid-motion invariant (distance of the panel from the model centroid, offset of its plane from that centroid). Only panels
    /// that tie on every key - mirror-symmetric twins - fall back to the lowest source index, and the callers resolve such exact
    /// ties symmetrically where the role matters (<see cref="SymmetricMidplane"/>).
    /// </para>
    /// <para>
    /// Where no two values lie within the tolerance the ranking is the previous raw-value order, so the change touches only ties.
    /// </para>
    /// </summary>
    internal static class TieBreak
    {
        /// <summary>Absolute tolerance (m²) within which two areas tie.</summary>
        public static readonly double AreaTolerance = System.Environment.GetEnvironmentVariable("SAMOCCT93_ATOL") != null ? double.Parse(System.Environment.GetEnvironmentVariable("SAMOCCT93_ATOL"), System.Globalization.CultureInfo.InvariantCulture) : 1e-6; // DEBUG-93 (remove)

        /// <summary>Absolute tolerance (m) within which two lengths or offsets tie.</summary>
        public const double LengthTolerance = 1e-6;

        /// <summary>Relative tolerance within which two values tie, for keys without a unit (weights) and large magnitudes.</summary>
        public static readonly double RelativeTolerance = System.Environment.GetEnvironmentVariable("SAMOCCT93_RTOL") != null ? double.Parse(System.Environment.GetEnvironmentVariable("SAMOCCT93_RTOL"), System.Globalization.CultureInfo.InvariantCulture) : 1e-9; // DEBUG-93 (remove)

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

        /// <summary>True when the two panels' areas tie within <see cref="AreaTolerance"/>.</summary>
        public static bool AreasTie(SnappedPanel a, SnappedPanel b)
        {
            return a != null && b != null && Ties(a.GetArea(), b.GetArea(), AreaTolerance);
        }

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

        /// <summary>
        /// The area-weighted centroid of <paramref name="panels"/>: the reference point of the positional tie keys. It moves with
        /// the model under a rigid motion. The contributions are summed in coordinate order, so a reordered input gives the same
        /// bits. Null when no panel has a measurable face.
        /// </summary>
        public static Point3D ModelCentroid(IEnumerable<SnappedPanel> panels)
        {
            List<(Point3D Point, double Area)> parts = new List<(Point3D, double)>();
            foreach (SnappedPanel panel in panels ?? Enumerable.Empty<SnappedPanel>())
            {
                Point3D centroid = Centroid(panel?.Face3D);
                double area = panel?.GetArea() ?? 0;
                if (centroid != null && area > 0)
                {
                    parts.Add((centroid, area));
                }
            }

            if (parts.Count == 0)
            {
                return null;
            }

            double x = 0, y = 0, z = 0, w = 0;
            foreach ((Point3D point, double area) in parts.OrderBy(p => p.Point.X).ThenBy(p => p.Point.Y).ThenBy(p => p.Point.Z).ThenBy(p => p.Area))
            {
                x += area * point.X;
                y += area * point.Y;
                z += area * point.Z;
                w += area;
            }

            return new Point3D(x / w, y / w, z / w);
        }

        /// <summary>Distance from <paramref name="reference"/> to the panel's centroid (0 when either is undefined).</summary>
        public static double DistanceFrom(SnappedPanel panel, Point3D reference)
        {
            Point3D centroid = Centroid(panel?.Face3D);
            return centroid == null || reference == null ? 0 : centroid.Distance(reference);
        }

        /// <summary>Unsigned distance from <paramref name="reference"/> to the panel's plane (0 when either is undefined).</summary>
        public static double PlaneOffsetFrom(SnappedPanel panel, Point3D reference)
        {
            return panel?.Plane == null || reference == null ? 0 : System.Math.Abs(panel.Plane.Distance(reference));
        }

        /// <summary>
        /// <paramref name="panels"/> by area, largest first, with ties broken by the positional keys relative to
        /// <paramref name="reference"/> (null: the centroid of <paramref name="panels"/>) and then by the lowest source index.
        /// </summary>
        public static List<SnappedPanel> ByAreaDescending(IEnumerable<SnappedPanel> panels, Point3D reference = null)
        {
            List<SnappedPanel> list = (panels ?? Enumerable.Empty<SnappedPanel>()).ToList();
            Point3D centre = reference ?? ModelCentroid(list);
            if (Bisect93.Off("srcidx"))
            {
                return Order<SnappedPanel>(list, new[]
                {
                    Key(x => x.GetArea(), descending: true, AreaTolerance),
                }, x => list.IndexOf(x));
            }
            return Order(list, new[]
            {
                Key(x => x.GetArea(), descending: true, AreaTolerance),
                Bisect93.Off("pos") ? Key(x => 0.0, true, 0.0) : Key(x => DistanceFrom(x, centre), descending: true, LengthTolerance),
                Bisect93.Off("pos") ? Key(x => 0.0, true, 0.0) : Key(x => PlaneOffsetFrom(x, centre), descending: true, LengthTolerance),
            });
        }

        /// <summary>
        /// The snap-priority order (<see cref="Panel3DSnapSolver.OrderForSnap"/>): weight, then bucket size, then area, all
        /// descending, each compared within a tolerance, then the positional keys relative to the centroid of
        /// <paramref name="panels"/>, then the lowest source index.
        /// </summary>
        public static List<SnappedPanel> BySnapPriority(IEnumerable<SnappedPanel> panels)
        {
            List<SnappedPanel> list = (panels ?? Enumerable.Empty<SnappedPanel>()).ToList();
            Point3D centre = ModelCentroid(list);
            return Order(list, new[]
            {
                Key(x => x.Weight, descending: true, 0.0),
                Key(x => x.BucketSize, descending: true, LengthTolerance),
                Key(x => x.GetArea(), descending: true, AreaTolerance),
                Bisect93.Off("pos") ? Key(x => 0.0, true, 0.0) : Key(x => DistanceFrom(x, centre), descending: true, LengthTolerance),
                Bisect93.Off("pos") ? Key(x => 0.0, true, 0.0) : Key(x => PlaneOffsetFrom(x, centre), descending: true, LengthTolerance),
            });
        }

        /// <summary>
        /// The plane midway between two near-parallel panels, the same whichever is passed first: its normal bisects the two normals
        /// (taken on the side of <paramref name="a"/>'s normal) and it passes through the midpoint of the two centroids. Null when
        /// either panel has no plane.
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

        /// <summary>One ranking key: the value, its direction and the tolerance within which two values tie.</summary>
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

namespace SAM.Geometry.OCCT.Solver
{
    // DEBUG-93 (remove): bisection switches, env SAMOCCT93_OFF = comma list.
    internal static class Bisect93
    {
        public static bool Off(string site)
        {
            string v = System.Environment.GetEnvironmentVariable("SAMOCCT93_OFF");
            return !string.IsNullOrEmpty(v) && ("," + v + ",").Contains("," + site + ",");
        }
    }
}
