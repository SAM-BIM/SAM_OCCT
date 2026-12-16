// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
using SAM.Analytical.Solver;
using System.IO;
using System.Security.Cryptography;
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
            public string ApprovalKey { get; internal set; }
            public bool Supported { get; internal set; }
            public double? TrialBucket => Supported && !Covered ? M.Ceiling(Gap * 1000 - 1e-8) / 1000 : (double?)null;
        }

        public IReadOnlyList<Panel> PreparedPanels { get; private set; }
        public string ApplicationMessage { get; private set; }
        public int AppliedCount { get; private set; }

        private readonly List<Pair> pairs = new List<Pair>();
        public IReadOnlyList<Pair> Pairs => pairs;
        private readonly List<string> refusedTrials = new List<string>();
        /// <summary>Trials left open by <see cref="CloseTrials"/>, with the reason each was refused.</summary>
        public IReadOnlyList<string> RefusedTrials => refusedTrials;
        /// <summary>Largest trial applied, in metres. Zero when nothing was applied.</summary>
        public double LargestApplied { get; private set; }
        public int Skipped { get; private set; }
        public int Neighbours { get; private set; }
        public int Projections { get; private set; }
        public bool Truncated { get; private set; }
        /// <summary>True only when every supplied panel was screened and no limit stopped the scan. Zero pairs
        /// from an incomplete scan is not evidence that no gaps exist.</summary>
        public bool Complete { get; private set; }
        /// <summary>What the scan covered and, when incomplete, why.</summary>
        public string ScreeningMessage { get; private set; }

        private RoomSkinGapReview Stop(string limit)
        {
            Truncated = true;
            ScreeningMessage = $"Stopped at the {limit} limit after {Neighbours} neighbour checks, {Projections} projections and " +
                $"{pairs.Count} pairs. Unscreened panels may hide gaps.";
            return this;
        }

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

        // Stable under input list reorder. A change to either surface, stamp or trial invalidates approval.
        private static string Key(Skin a, Skin b, double trial)
        {
            using (var buffer = new MemoryStream())
            using (var writer = new BinaryWriter(buffer))
            using (var sha = SHA256.Create())
            {
                foreach (var s in new[] { a, b })
                {
                    writer.Write((int)s.Panel.PanelType);
                    writer.Write(s.Stamp);
                    writer.Write(s.Points.Count);
                    foreach (var p in s.Points) { writer.Write(p.X); writer.Write(p.Y); writer.Write(p.Z); }
                }
                writer.Write(trial);
                writer.Flush();
                string hash = BitConverter.ToString(sha.ComputeHash(buffer.ToArray()), 0, 12).Replace("-", "");
                return FormattableString.Invariant($"{a.Panel.Guid}/{b.Panel.Guid}@{trial:0.###}#{hash}");
            }
        }

        // A stamp is per panel, not per pair. Reject even partial overlaps with third parallel
        // faces inside the proposed band, including intervening and already matched neighbours.
        private static string Conflict(Skin a, Skin mate, double trial, Node tree, ref int remaining)
        {
            foreach (var b in tree.Find(new BoundingBox3D(a.Box, trial + Tolerance.Distance)))
            {
                if (--remaining < 0) return "Neighbour check limit reached.";
                if (b == mate || b == a) continue;
                var n = a.Normal;
                double dot = n.X * b.Normal.X + n.Y * b.Normal.Y + n.Z * b.Normal.Z;
                if (M.Abs(dot) < 1 - Tolerance.Angle) continue;
                var offsets = b.Points.Select(a.Offset).ToList();
                if (offsets.Min() > trial + Tolerance.Distance || offsets.Max() < -trial - Tolerance.Distance) continue;
                var projection = a.Plane.Project(b.Face);
                if (projection == null) return $"Cannot verify neighbour {b.Panel.Guid}.";
                var overlap = Geometry.Planar.Query.Intersection(a.Plane.Convert(a.Face), a.Plane.Convert(projection), Tolerance.Distance);
                if (overlap?.Any(f => f.GetArea() > Tolerance.Distance * Tolerance.Distance) == true)
                    return $"Panel {a.Panel.Guid} also overlaps {b.Panel.Guid} within the proposed range.";
            }
            return null;
        }

        // Strict (approved keys): any refusal applies nothing. Lenient (every trial, smallest gap first):
        // a refused trial stays open and is listed; the neighbour check limit still stops everything.
        private void Prepare(List<Panel> input, List<Skin> skins, Node tree, IEnumerable<string> approved, int remaining, bool lenient = false)
        {
            var keys = new HashSet<string>(approved.Select(s => s?.Trim()), StringComparer.OrdinalIgnoreCase);
            var selected = pairs.Where(p => p.ApprovalKey != null && keys.Contains(p.ApprovalKey)).ToList();
            if (lenient) selected = selected.OrderBy(p => p.Gap).ToList();
            if (selected.Count == 0) { ApplicationMessage = lenient ? "No trial gaps to close." : "No matching approved trial."; return; }
            var byId = skins.ToDictionary(s => s.Panel.Guid);
            var changes = new Dictionary<Guid, double>();
            int applied = 0;
            foreach (var p in selected)
            {
                var a = byId[p.First.Guid];
                var b = byId[p.Second.Guid];
                double value = p.TrialBucket.Value;
                if (changes.ContainsKey(a.Panel.Guid) || changes.ContainsKey(b.Panel.Guid))
                {
                    if (lenient) { refusedTrials.Add(FormattableString.Invariant($"{p.Gap:0.###} m: shares a panel with a closer gap.")); continue; }
                    ApplicationMessage = "Approved pairs share a panel. Review each separately.";
                    return;
                }
                var reason = Conflict(a, b, value, tree, ref remaining) ?? Conflict(b, a, value, tree, ref remaining);
                if (reason != null && lenient && remaining >= 0)
                {
                    refusedTrials.Add(FormattableString.Invariant($"{p.Gap:0.###} m: {reason}"));
                    continue;
                }
                if (reason != null)
                {
                    refusedTrials.Clear();
                    LargestApplied = 0;
                    ApplicationMessage = remaining < 0 ? "Stopped at the neighbour check limit while checking trials. No trials applied." : reason;
                    return;
                }
                changes.Add(a.Panel.Guid, value);
                changes.Add(b.Panel.Guid, value);
                LargestApplied = M.Max(LargestApplied, value);
                applied++;
            }
            if (applied == 0) { ApplicationMessage = $"No trial gap could be closed. {refusedTrials.Count} refused."; return; }
            var prepared = new List<Panel>(input.Count);
            foreach (var panel in input)
            {
                if (!changes.TryGetValue(panel.Guid, out double value)) { prepared.Add(panel); continue; }
                var copy = global::SAM.Analytical.Create.Panel(panel);
                if (copy == null || copy.Guid != panel.Guid || ReferenceEquals(copy, panel) ||
                    !copy.SetValue(SolverParameter.BucketSize, value))
                {
                    ApplicationMessage = $"Could not copy and stamp {panel.Guid}.";
                    return;
                }
                prepared.Add(copy);
            }
            PreparedPanels = prepared;
            AppliedCount = applied;
            ApplicationMessage = $"Applied {AppliedCount} {(lenient ? "trial" : "approved")} pairs on {changes.Count} copies. Verify Solve3D ownership, gaps and room counts.";
        }

        /// <summary>Scan, then apply every supported trial on panel copies, smallest gap first. A trial that
        /// shares a panel with a closer one or overlaps a third face is left open and listed in RefusedTrials.
        /// Unsupported or incomplete input applies nothing. Geometry cannot prove intent: verify the result.</summary>
        public static RoomSkinGapReview CloseTrials(IEnumerable<Panel> panels, double searchDistance = .75) =>
            Scan(panels, searchDistance, 500, 500000, 20000, false, null, true);

        /// <summary>Screen original planar room skins in metres. Limits reflect the default room-skin
        /// mode and positive panel stamps. Output is bounded even for dense coincident input.</summary>
        public static RoomSkinGapReview Scan(IEnumerable<Panel> panels, double searchDistance = .75,
            int maxPairs = 500, int maxNeighbours = 500000, int maxProjections = 20000, bool includeCovered = false,
            IEnumerable<string> approvedPairs = null) =>
            Scan(panels, searchDistance, maxPairs, maxNeighbours, maxProjections, includeCovered, approvedPairs, false);

        private static RoomSkinGapReview Scan(IEnumerable<Panel> panels, double searchDistance, int maxPairs, int maxNeighbours,
            int maxProjections, bool includeCovered, IEnumerable<string> approvedPairs, bool closeAll)
        {
            if (!(searchDistance > 0 && searchDistance < double.PositiveInfinity))
                throw new ArgumentOutOfRangeException(nameof(searchDistance));
            if (maxPairs < 1 || maxNeighbours < 1 || maxProjections < 1)
                throw new ArgumentException("All review limits must be positive.");

            var input = panels?.ToList() ?? throw new ArgumentNullException(nameof(panels));
            var result = new RoomSkinGapReview { PreparedPanels = input,
                ApplicationMessage = "Review incomplete or unsupported input. No trials applied.",
                ScreeningMessage = "Not screened." };
            var skins = new List<Skin>();
            var ids = new HashSet<Guid>();
            foreach (var panel in input)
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
            if (skins.Count < 2)
            {
                result.ScreeningMessage = $"Fewer than two supported panels among {input.Count}. {result.Skipped} unsupported. Nothing screened.";
                return result;
            }
            var stamps = Modify.ResolveConsolidationRanges(skins.Select(s => s.Panel).ToList());
            for (int i = 0; i < skins.Count; i++) skins[i].Stamp = stamps[i];
            var tree = new Node(skins.ToArray());
            int remaining = maxNeighbours;
            foreach (var a in skins.OrderBy(s => s.Panel.Guid))
            foreach (var b in tree.Find(new BoundingBox3D(a.Box, searchDistance + Tolerance.Distance)))
            {
                if (a.Panel.Guid.CompareTo(b.Panel.Guid) >= 0) continue;
                if (result.Neighbours >= maxNeighbours)
                    return result.Stop("neighbour");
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
                    return result.Stop("projection");
                result.Projections++;
                var projected = a.Plane.Project(b.Face);
                if (projected == null) { result.Skipped++; continue; }
                var overlap = Geometry.Planar.Query.Intersection(a.Plane.Convert(a.Face), a.Plane.Convert(projected), Tolerance.Distance);
                double fraction = (overlap?.Sum(f => f.GetArea()) ?? 0) / M.Min(a.Area, b.Area);
                if (!(fraction > .55)) continue;
                if (result.pairs.Count == maxPairs)
                    return result.Stop("pair");
                bool supported = Side(a, tree, ref remaining) == -M.Sign(offset) &&
                    Side(b, tree, ref remaining) == -M.Sign(b.Offset(a.Plane.Origin));
                if (remaining < 0) return result.Stop("edge support check");
                var pair = new Pair { Supported = supported, Covered = covered, First = a.Panel, Second = b.Panel, Gap = gap,
                    CurrentLimit = limit, OverlapFraction = M.Min(1, fraction) };
                if (pair.TrialBucket.HasValue) pair.ApprovalKey = Key(a, b, pair.TrialBucket.Value);
                result.pairs.Add(pair);
            }
            result.Complete = result.Skipped == 0;
            result.ScreeningMessage = result.Complete
                ? $"Screened all {input.Count} panels. {result.pairs.Count} candidate pairs."
                : $"Screened {skins.Count} of {input.Count} panels. Skipped {result.Skipped} unsupported panels or failed projections.";
            if (closeAll && result.Skipped == 0)
                result.Prepare(input, skins, tree, result.pairs.Where(p => p.ApprovalKey != null).Select(p => p.ApprovalKey).ToList(), maxNeighbours, true);
            else if (approvedPairs != null && result.Skipped == 0)
                result.Prepare(input, skins, tree, approvedPairs, maxNeighbours);
            return result;
        }
    }
}
