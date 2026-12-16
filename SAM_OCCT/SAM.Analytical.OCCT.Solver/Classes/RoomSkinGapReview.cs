// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using M = System.Math;

namespace SAM.Analytical.OCCT.Solver
{
    /// <summary>Read-only proximity screening. A pair is evidence of a gap, never evidence of design intent.</summary>
    public sealed class RoomSkinGapReview
    {
        public sealed class Pair
        {
            public Panel First { get; internal set; }
            public Panel Second { get; internal set; }
            public double Gap { get; internal set; }
            public double CurrentLimit { get; internal set; }
            public double OverlapFraction { get; internal set; }
            public bool Covered { get; internal set; }
            public bool Supported { get; internal set; }
            public double? TrialBucket => Supported && !Covered ? M.Ceiling(Gap * 1000 - 1e-8) / 1000 : (double?)null;
        }

        private readonly List<Pair> pairs = new List<Pair>();
        public IReadOnlyList<Pair> Pairs => pairs;
        public int Skipped { get; private set; }
        public int Neighbours { get; private set; }
        public int Projections { get; private set; }
        public bool Truncated { get; private set; }

        private sealed class Skin
        {
            internal Panel Panel;
            internal Face3D Face;
            internal Plane Plane;
            internal Vector3D Normal;
            internal BoundingBox3D Box;
            internal Point3D Centre;
            internal double Area, Stamp;
            internal List<Point3D> Points;
            internal int? InteriorSide;

            internal double Offset(Point3D p)
            {
                var origin = Plane.Origin;
                return (p.X - origin.X) * Normal.X + (p.Y - origin.Y) * Normal.Y + (p.Z - origin.Z) * Normal.Z;
            }
        }

        // Median splits on the longest axis keep stacked storeys separate as well as wings in plan.
        private sealed class Node
        {
            private readonly BoundingBox3D bounds;
            private readonly Node left, right;
            private readonly Skin[] leaf;

            internal Node(Skin[] items)
            {
                bounds = new BoundingBox3D(items.Select(s => s.Box));
                if (items.Length <= 8)
                {
                    leaf = items;
                    return;
                }
                double Axis(Skin s) => bounds.Height >= M.Max(bounds.Width, bounds.Depth) ? s.Centre.Z :
                    bounds.Width >= bounds.Depth ? s.Centre.X : s.Centre.Y;
                Array.Sort(items, (a, b) =>
                {
                    int order = Axis(a).CompareTo(Axis(b));
                    return order != 0 ? order : a.Panel.Guid.CompareTo(b.Panel.Guid);
                });
                int mid = items.Length / 2;
                left = new Node(items.Take(mid).ToArray());
                right = new Node(items.Skip(mid).ToArray());
            }

            internal IEnumerable<Skin> Find(BoundingBox3D search)
            {
                if (!bounds.Intersect(search)) yield break;
                if (leaf != null)
                {
                    foreach (var s in leaf)
                        if (s.Box.Intersect(search)) yield return s;
                    yield break;
                }
                foreach (var s in left.Find(search)) yield return s;
                foreach (var s in right.Find(search)) yield return s;
            }
        }

        // Two shared polygon edges must lead into the same half-space. Split or conflicting
        // edges are inconclusive. This is intentionally weaker than verifying a closed shell.
        private static int Side(Skin skin, Node tree, ref int remaining)
        {
            if (skin.InteriorSide.HasValue) return skin.InteriorSide.Value;
            var edges = new HashSet<int>();
            int side = 0;
            var points = skin.Points;
            foreach (var other in tree.Find(new BoundingBox3D(skin.Box, Tolerance.Distance)))
            {
                if (--remaining < 0) return 0;
                if (skin == other) continue;
                var adjacent = other.Points;
                for (int i = 0; i < points.Count; i++)
                {
                    var p = points[i];
                    var q = points[(i + 1) % points.Count];
                    int j = adjacent.FindIndex(v => v.AlmostEquals(p));
                    if (j < 0 || !(adjacent[(j + 1) % adjacent.Count].AlmostEquals(q) ||
                        adjacent[(j + adjacent.Count - 1) % adjacent.Count].AlmostEquals(q))) continue;
                    foreach (var v in adjacent)
                    {
                        double d = skin.Offset(v);
                        if (M.Abs(d) <= Tolerance.Distance) continue;
                        if (side != 0 && side != M.Sign(d))
                        {
                            skin.InteriorSide = 0;
                            return 0;
                        }
                        side = M.Sign(d);
                        edges.Add(i);
                    }
                }
            }
            skin.InteriorSide = edges.Count >= 2 ? side : 0;
            return skin.InteriorSide.Value;
        }

        /// <summary>Screen original planar room skins in metres. Limits reflect the default room-skin
        /// mode and positive panel stamps. Output is bounded even for dense coincident input.</summary>
        public static RoomSkinGapReview Scan(IEnumerable<Panel> panels, double searchDistance = .75,
            int maxPairs = 500, int maxNeighbours = 500000, int maxProjections = 20000, bool includeCovered = false)
        {
            if (!(searchDistance > 0 && searchDistance < double.PositiveInfinity))
                throw new ArgumentOutOfRangeException(nameof(searchDistance));
            if (maxPairs < 1 || maxNeighbours < 1 || maxProjections < 1)
                throw new ArgumentException("All review limits must be positive.");

            var result = new RoomSkinGapReview();
            var skins = new List<Skin>();
            var ids = new HashSet<Guid>();
            foreach (var panel in panels ?? throw new ArgumentNullException(nameof(panels)))
            {
                var face = panel?.GetFace3D();
                if (face == null || !face.IsValid() || !(face.GetExternalEdge3D() is Polygon3D) ||
                    face.GetInternalEdge3Ds()?.Count > 0 || panel.Apertures?.Count > 0 ||
                    panel.PanelType == PanelType.Air || panel.PanelType == PanelType.Shade ||
                    panel.PanelType == PanelType.Undefined || panel.Guid == Guid.Empty ||
                    panel.GetParameterSets()?.Any(s => s != null && s.Contains("SurfacePosition")) == true)
                {
                    result.Skipped++;
                    continue;
                }
                if (!ids.Add(panel.Guid))
                    throw new ArgumentException("Duplicate panel GUID " + panel.Guid + ". Supply unique source panels.");
                var plane = face.GetPlane();
                var box = face.GetBoundingBox();
                skins.Add(new Skin { Panel = panel, Face = face, Plane = plane, Normal = plane.Normal.Unit,
                    Points = ((Polygon3D)face.GetExternalEdge3D()).GetPoints(),
                    Box = box, Centre = box.GetCentroid(), Area = face.GetArea() });
            }
            if (skins.Count < 2) return result;
            var stamps = Modify.ResolveConsolidationRanges(skins.Select(s => s.Panel).ToList());
            for (int i = 0; i < skins.Count; i++) skins[i].Stamp = stamps[i];
            var tree = new Node(skins.ToArray());
            int remaining = maxNeighbours;
            foreach (var a in skins.OrderBy(s => s.Panel.Guid))
            foreach (var b in tree.Find(new BoundingBox3D(a.Box, searchDistance + Tolerance.Distance)))
            {
                if (a.Panel.Guid.CompareTo(b.Panel.Guid) >= 0) continue;
                if (result.Neighbours >= maxNeighbours)
                {
                    result.Truncated = true;
                    return result;
                }
                result.Neighbours++;
                var n = a.Normal;
                double dot = n.X * b.Normal.X + n.Y * b.Normal.Y + n.Z * b.Normal.Z;
                if (M.Abs(dot) < 1 - Tolerance.Angle) continue;
                double offset = a.Offset(b.Plane.Origin);
                double gap = M.Abs(offset);
                double limit = M.Max(a.Stamp, b.Stamp);
                double baseline = M.Abs(n.Z) < .5 ? .50 : .15;
                if (limit == 0) limit = baseline;
                bool covered = gap <= limit + Tolerance.Distance;
                if (gap > searchDistance + Tolerance.Distance ||
                    (covered && (!includeCovered || gap <= baseline + Tolerance.Distance))) continue;
                if (b.Points.Any(p => M.Abs(a.Offset(p) - offset) > Tolerance.Distance) ||
                    a.Points.Any(p => M.Abs(b.Offset(p) - b.Offset(a.Plane.Origin)) > Tolerance.Distance))
                    continue;
                if (result.Projections >= maxProjections)
                {
                    result.Truncated = true;
                    return result;
                }
                result.Projections++;
                var projected = a.Plane.Project(b.Face);
                if (projected == null) { result.Skipped++; continue; }
                var overlap = Geometry.Planar.Query.Intersection(a.Plane.Convert(a.Face), a.Plane.Convert(projected), Tolerance.Distance);
                double fraction = (overlap?.Sum(f => f.GetArea()) ?? 0) / M.Min(a.Area, b.Area);
                if (!(fraction > .55)) continue;
                if (result.pairs.Count == maxPairs)
                {
                    result.Truncated = true;
                    return result;
                }
                bool supported = Side(a, tree, ref remaining) == -M.Sign(offset) &&
                    Side(b, tree, ref remaining) == -M.Sign(b.Offset(a.Plane.Origin));
                if (remaining < 0) { result.Truncated = true; return result; }
                result.pairs.Add(new Pair { Supported = supported, Covered = covered, First = a.Panel, Second = b.Panel, Gap = gap,
                    CurrentLimit = limit, OverlapFraction = M.Min(1, fraction) });
            }
            return result;
        }
    }
}
