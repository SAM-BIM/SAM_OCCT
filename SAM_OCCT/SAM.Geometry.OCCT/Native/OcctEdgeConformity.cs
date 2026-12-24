// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SAM.Geometry.OCCT.Native
{
    /// <summary>
    /// Order- and rigid-motion-independent free-edge measure (issue #102). The native
    /// <c>Query.Validate</c> count sews the flat face list with <c>BRepBuilderAPI_Sewing</c>,
    /// which pairs coincident edges two at a time: where three or more faces of a multi-room
    /// complex meet on one edge, which copy stays "free" depends on the order the faces are
    /// added, so the same closed rooms can report different counts. The welded-grid count of
    /// <see cref="OcctOpenShellAnalysis"/> is order-free but rounds vertices to a grid anchored at
    /// the origin (so a rigid motion can move a vertex pair across a cell boundary) and cannot see
    /// T-junctions. This measure instead:
    /// <list type="number">
    /// <item>clusters every loop vertex with every other vertex within the tolerance (the connected
    /// components of the "closer than tolerance" graph, independent of input order and placement);</item>
    /// <item>splits every loop edge, in a canonical direction, at each vertex cluster lying on it within
    /// the tolerance (edge conformity, so a long edge facing several short ones pairs with each of them).
    /// Splits whose positions along the edge are within the tolerance of each other form one
    /// <i>ambiguous</i> group; consecutive groups are joined completely (every member to every member of
    /// the next), so no order is invented inside a group;</item>
    /// <item>counts the faces using each conforming sub-edge, each face once however many of its loop
    /// edges map onto that sub-edge. A sub-edge used by exactly one face is free; one used by more than
    /// two faces is non-manifold (expected between adjacent rooms).</item>
    /// </list>
    /// The result is a function of the face set alone: face order, loop direction, coordinate sort
    /// order and rigid motion do not change it (up to positions lying exactly at the tolerance).
    /// Clustering is transitive, so one cluster can span more than one tolerance. Observational: no
    /// solver decision reads it.
    /// </summary>
    internal static class OcctEdgeConformity
    {
        internal struct ConformitySummary
        {
            public int EdgeCount { get; set; }

            public int FreeEdgeCount { get; set; }

            public int NonManifoldEdgeCount { get; set; }

            public double FreeEdgeLength { get; set; }
        }

        private sealed class Vertex
        {
            public double X;
            public double Y;
            public double Z;
            public int Parent;
        }

        public static ConformitySummary Analyze(IEnumerable<Face3D> face3Ds, double tolerance)
        {
            return Analyze(face3Ds, tolerance, out _);
        }

        public static ConformitySummary Analyze(IEnumerable<Face3D> face3Ds, double tolerance, out List<Segment3D> freeEdges)
        {
            return Analyze(face3Ds, tolerance, out freeEdges, out _);
        }

        /// <param name="detachedFaces">The indices, among the non-null faces, of those that share no edge with another face.
        /// The native check looks for free edges in shells, so it does not count the edges of such a face.</param>
        public static ConformitySummary Analyze(IEnumerable<Face3D> face3Ds, double tolerance, out List<Segment3D> freeEdges, out List<int> detachedFaces)
        {
            ConformitySummary summary = new ConformitySummary();
            freeEdges = new List<Segment3D>();
            detachedFaces = new List<int>();

            List<Face3D> face3DList = face3Ds?.Where(x => x != null).ToList();
            if (face3DList == null || face3DList.Count == 0)
            {
                return summary;
            }

            double snap = tolerance > 0 ? tolerance : 1e-6;

            // 1) Collect every loop as a vertex-index ring.
            List<Vertex> vertices = new List<Vertex>();
            List<List<int>> loops = new List<List<int>>();
            List<int> loopFaces = new List<int>();
            for (int faceIndex = 0; faceIndex < face3DList.Count; faceIndex++)
            {
                foreach (List<Point3D> points in OcctOpenShellAnalysis.GetLoops(face3DList[faceIndex]))
                {
                    List<int> loop = new List<int>(points.Count);
                    foreach (Point3D point3D in points)
                    {
                        loop.Add(vertices.Count);
                        vertices.Add(new Vertex { X = point3D.X, Y = point3D.Y, Z = point3D.Z, Parent = vertices.Count });
                    }

                    loops.Add(loop);
                    loopFaces.Add(faceIndex);
                }
            }

            if (vertices.Count == 0)
            {
                return summary;
            }

            // 2) Cluster vertices closer than the tolerance (union-find over an x-sorted sweep). The
            //    components are the same whatever order the vertices arrived in.
            int[] byX = Enumerable.Range(0, vertices.Count).OrderBy(i => vertices[i].X).ToArray();
            double snapSquared = snap * snap;
            for (int a = 0; a < byX.Length; a++)
            {
                Vertex va = vertices[byX[a]];
                for (int b = a + 1; b < byX.Length; b++)
                {
                    Vertex vb = vertices[byX[b]];
                    if (vb.X - va.X > snap)
                    {
                        break;
                    }

                    double dy = vb.Y - va.Y;
                    double dz = vb.Z - va.Z;
                    double dx = vb.X - va.X;
                    if (dx * dx + dy * dy + dz * dz <= snapSquared)
                    {
                        Union(vertices, byX[a], byX[b]);
                    }
                }
            }

            // Cluster representatives: the mean of the members, summed in a canonical order, and
            // cluster ids numbered by that position so ties never depend on face order.
            Dictionary<int, List<int>> members = new Dictionary<int, List<int>>();
            for (int i = 0; i < vertices.Count; i++)
            {
                int root = Find(vertices, i);
                if (!members.TryGetValue(root, out List<int> list))
                {
                    list = new List<int>();
                    members[root] = list;
                }

                list.Add(i);
            }

            List<double[]> representatives = new List<double[]>(members.Count);
            foreach (List<int> list in members.Values)
            {
                List<Vertex> sorted = list.Select(i => vertices[i]).OrderBy(v => v.X).ThenBy(v => v.Y).ThenBy(v => v.Z).ToList();
                double x = 0, y = 0, z = 0;
                foreach (Vertex vertex in sorted)
                {
                    x += vertex.X;
                    y += vertex.Y;
                    z += vertex.Z;
                }

                representatives.Add(new double[] { x / sorted.Count, y / sorted.Count, z / sorted.Count });
            }

            List<int> clusterOrder = Enumerable.Range(0, representatives.Count)
                .OrderBy(i => representatives[i][0]).ThenBy(i => representatives[i][1]).ThenBy(i => representatives[i][2])
                .ToList();
            double[][] clusters = clusterOrder.Select(i => representatives[i]).ToArray();
            int[] rootToCluster = new int[vertices.Count];
            List<int> roots = members.Keys.ToList();
            for (int k = 0; k < clusterOrder.Count; k++)
            {
                rootToCluster[roots[clusterOrder[k]]] = k;
            }

            double[] clusterX = clusters.Select(c => c[0]).ToArray();

            // 3) Walk every loop edge between clusters, split it at clusters lying on it, and collect the
            //    conforming sub-edges each FACE uses. A face counts once per sub-edge however many of its
            //    loop edges (or loops) map onto it - e.g. a face narrower than the tolerance whose two long
            //    sides collapse onto one segment uses that segment once, so it is free, not non-manifold.
            List<HashSet<long>> faceEdges = face3DList.Select(x => new HashSet<long>()).ToList();
            for (int loopIndex = 0; loopIndex < loops.Count; loopIndex++)
            {
                List<int> loop = loops[loopIndex];
                HashSet<long> edgesOfFace = faceEdges[loopFaces[loopIndex]];
                List<int> ring = new List<int>(loop.Count);
                foreach (int index in loop)
                {
                    int cluster = rootToCluster[Find(vertices, index)];
                    if (ring.Count == 0 || ring[ring.Count - 1] != cluster)
                    {
                        ring.Add(cluster);
                    }
                }

                while (ring.Count > 1 && ring[0] == ring[ring.Count - 1])
                {
                    ring.RemoveAt(ring.Count - 1);
                }

                if (ring.Count < 2)
                {
                    continue;
                }

                for (int i = 0; i < ring.Count; i++)
                {
                    int start = ring[i];
                    int end = ring[(i + 1) % ring.Count];
                    if (start == end)
                    {
                        continue;
                    }

                    // Split in a canonical direction (low cluster id to high), so a loop traversing the edge
                    // either way yields the same sub-edges. Consecutive split groups are joined completely
                    // (every member of one group to every member of the next): within a group the order is
                    // ambiguous at the tolerance, and no order is chosen.
                    int low = Math.Min(start, end);
                    int high = Math.Max(start, end);
                    List<int> previousGroup = new List<int> { low };
                    foreach (List<int> group in SplitGroups(clusters, clusterX, low, high, snap))
                    {
                        AddAll(edgesOfFace, previousGroup, group);
                        previousGroup = group;
                    }

                    AddAll(edgesOfFace, previousGroup, new List<int> { high });
                }
            }

            Dictionary<long, int> uses = new Dictionary<long, int>();
            foreach (HashSet<long> edgesOfFace in faceEdges)
            {
                foreach (long key in edgesOfFace)
                {
                    uses.TryGetValue(key, out int count);
                    uses[key] = count + 1;
                }
            }

            detachedFaces.AddRange(Enumerable.Range(0, faceEdges.Count).Where(i => faceEdges[i].Count != 0 && faceEdges[i].All(key => uses[key] == 1)));

            summary.EdgeCount = uses.Count;
            foreach (KeyValuePair<long, int> keyValuePair in uses.OrderBy(x => x.Key))
            {
                if (keyValuePair.Value == 1)
                {
                    int a = (int)(keyValuePair.Key / clusters.Length);
                    int b = (int)(keyValuePair.Key % clusters.Length);
                    Point3D start = new Point3D(clusters[a][0], clusters[a][1], clusters[a][2]);
                    Point3D end = new Point3D(clusters[b][0], clusters[b][1], clusters[b][2]);
                    summary.FreeEdgeCount++;
                    summary.FreeEdgeLength += start.Distance(end);
                    freeEdges.Add(new Segment3D(start, end));
                }
                else if (keyValuePair.Value > 2)
                {
                    summary.NonManifoldEdgeCount++;
                }
            }

            return summary;

            void AddAll(HashSet<long> set, List<int> from, List<int> to)
            {
                foreach (int a in from)
                {
                    foreach (int b in to)
                    {
                        if (a != b)
                        {
                            set.Add(a < b ? (long)a * clusters.Length + b : (long)b * clusters.Length + a);
                        }
                    }
                }
            }
        }

        // The clusters strictly inside the segment start->end and within the tolerance of it, grouped
        // by their position along the segment: a split whose position is within the tolerance of the
        // previous split's joins that split's group (chained). Groups are returned from start to end.
        // A group of more than one cluster is an ambiguous split - several vertices meet the edge at
        // the same place to within the tolerance (e.g. two corners either side of the edge) - and the
        // caller joins it to its neighbours without ordering its members. The groups depend only on the
        // set of along-edge positions, so neither coordinate sort order nor traversal order shapes them.
        private static IEnumerable<List<int>> SplitGroups(double[][] clusters, double[] clusterX, int start, int end, double snap)
        {
            double[] a = clusters[start];
            double[] b = clusters[end];
            double dx = b[0] - a[0];
            double dy = b[1] - a[1];
            double dz = b[2] - a[2];
            double lengthSquared = dx * dx + dy * dy + dz * dz;
            if (lengthSquared <= snap * snap)
            {
                yield break;
            }

            double minX = Math.Min(a[0], b[0]) - snap;
            double maxX = Math.Max(a[0], b[0]) + snap;
            double minY = Math.Min(a[1], b[1]) - snap;
            double maxY = Math.Max(a[1], b[1]) + snap;
            double minZ = Math.Min(a[2], b[2]) - snap;
            double maxZ = Math.Max(a[2], b[2]) + snap;

            int first = LowerBound(clusterX, minX);
            List<KeyValuePair<double, int>> splits = null;
            double snapSquared = snap * snap;
            for (int k = first; k < clusters.Length && clusterX[k] <= maxX; k++)
            {
                if (k == start || k == end)
                {
                    continue;
                }

                double[] c = clusters[k];
                if (c[1] < minY || c[1] > maxY || c[2] < minZ || c[2] > maxZ)
                {
                    continue;
                }

                double t = ((c[0] - a[0]) * dx + (c[1] - a[1]) * dy + (c[2] - a[2]) * dz) / lengthSquared;
                if (t <= 0 || t >= 1)
                {
                    continue;
                }

                double px = a[0] + t * dx - c[0];
                double py = a[1] + t * dy - c[1];
                double pz = a[2] + t * dz - c[2];
                if (px * px + py * py + pz * pz > snapSquared)
                {
                    continue;
                }

                // A cluster within the tolerance of an end is that end, not a split.
                double along = t * Math.Sqrt(lengthSquared);
                if (along <= snap || Math.Sqrt(lengthSquared) - along <= snap)
                {
                    continue;
                }

                (splits ?? (splits = new List<KeyValuePair<double, int>>())).Add(new KeyValuePair<double, int>(along, k));
            }

            if (splits == null)
            {
                yield break;
            }

            List<int> group = null;
            double previousAlong = double.NegativeInfinity;
            foreach (KeyValuePair<double, int> split in splits.OrderBy(x => x.Key))
            {
                if (group != null && split.Key - previousAlong > snap)
                {
                    yield return group;
                    group = null;
                }

                (group ?? (group = new List<int>())).Add(split.Value);
                previousAlong = split.Key;
            }

            if (group != null)
            {
                yield return group;
            }
        }

        private static int LowerBound(double[] sorted, double value)
        {
            int low = 0;
            int high = sorted.Length;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (sorted[middle] < value)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }

            return low;
        }

        private static int Find(List<Vertex> vertices, int index)
        {
            while (vertices[index].Parent != index)
            {
                vertices[index].Parent = vertices[vertices[index].Parent].Parent;
                index = vertices[index].Parent;
            }

            return index;
        }

        private static void Union(List<Vertex> vertices, int a, int b)
        {
            int rootA = Find(vertices, a);
            int rootB = Find(vertices, b);
            if (rootA == rootB)
            {
                return;
            }

            // Smaller root index wins: the component is the same either way.
            if (rootA < rootB)
            {
                vertices[rootB].Parent = rootA;
            }
            else
            {
                vertices[rootA].Parent = rootB;
            }
        }
    }
}
