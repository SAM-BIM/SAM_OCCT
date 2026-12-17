// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using M = System.Math;

namespace SAM.Geometry.OCCT
{
    /// <summary>Fit incident native loops together, only for a rejected Standard room
    /// candidate. One XYZ variable per exact native corner. No welding or topology edits.
    /// The local bounds restrict this retry and do not modify any solver tolerance.</summary>
    internal static class SharedVertexRepair
    {
        private const double Budget = 0.0005; // metres
        private const double MinNormalDot = 0.99998; // about 0.36 degrees
        private const double MaxRelativeAreaChange = 0.005;

        private sealed class Corner
        {
            internal Point3D Source, Point;
            internal int Id;
            internal Corner(Point3D p) { Source = Point = p; }
        }

        // Orthogonal projection in a local face frame. Subtract the best affine fit
        // from signed heights, then move the actual shared vertices by the residual.
        // All incident patches contribute to one correction per native XYZ.
        private sealed class Patch
        {
            internal readonly Corner[] Ring;
            private readonly Corner[] sorted;
            private readonly Vector3D normal, axisX, axisY;
            private readonly double[] x, y, z;

            internal Patch(Corner[] ring, Face3D face)
            {
                Ring = ring;
                sorted = ring.OrderBy(c => c.Id).ToArray();
                var plane = face.GetPlane();
                normal = plane.Normal;
                axisX = plane.AxisX;
                axisY = plane.AxisY;
                x = new double[ring.Length];
                y = new double[ring.Length];
                z = new double[ring.Length];
            }

            private static double Dot(Point3D p, Vector3D v) => p.X*v.X + p.Y*v.Y + p.Z*v.Z;
            private static void Centre(double[] a)
            {
                double mean = a.Average();
                for (int i = 0; i < a.Length; i++) a[i] -= mean;
            }

            private static void RemoveComponent(double[] a, double[] basis)
            {
                double length2 = 0, product = 0;
                for (int i = 0; i < a.Length; i++)
                {
                    length2 += basis[i]*basis[i];
                    product += basis[i]*a[i];
                }
                if (length2 <= Tolerance.Distance * Tolerance.Distance)
                    throw new InvalidOperationException("Degenerate face frame.");
                double scale = product / length2;
                for (int i = 0; i < a.Length; i++) a[i] -= scale*basis[i];
            }

            // The plane may tilt and translate. Remove those three degrees of
            // freedom from the heights before assembling the common correction.
            internal void Prepare()
            {
                for (int i = 0; i < sorted.Length; i++)
                {
                    x[i] = Dot(sorted[i].Point, axisX);
                    y[i] = Dot(sorted[i].Point, axisY);
                }
                Centre(x);
                Centre(y);
                RemoveComponent(y, x);
            }

            internal double Accumulate(double[] input, double[] output)
            {
                for (int i = 0; i < sorted.Length; i++)
                {
                    int j = 3 * sorted[i].Id;
                    z[i] = input == null ? -Dot(sorted[i].Point, normal)
                        : normal.X * input[j] + normal.Y * input[j+1] + normal.Z * input[j+2];
                }
                Centre(z);
                RemoveComponent(z, x);
                RemoveComponent(z, y);
                double largest = 0;
                for (int i = 0; i < sorted.Length; i++)
                {
                    largest = M.Max(largest, M.Abs(z[i]));
                    int j = 3 * sorted[i].Id;
                    output[j] += z[i] * normal.X;
                    output[j+1] += z[i] * normal.Y;
                    output[j+2] += z[i] * normal.Z;
                }
                return largest;
            }

            internal Face3D Build()
            {
                var face = new Face3D(new Polygon3D(Ring.Select(c => c.Point).ToList()));
                if (face.GetPlane().Normal.DotProduct(normal) < 0) face.FlipNormal();
                return face;
            }
        }

        private static double Dot(double[] a, double[] b)
        {
            double sum = 0;
            for (int i = 0; i < a.Length; i++) sum += a[i] * b[i];
            return sum;
        }

        // Matrix-free conjugate gradients on the sum of face residual projectors.
        // The zero initial displacement leaves unconstrained modes alone.
        private static double[] Step(List<Patch> patches, int size, out double error)
        {
            var r = new double[size];
            error = 0;
            foreach (var patch in patches)
            {
                patch.Prepare();
                error = M.Max(error, patch.Accumulate(null, r));
            }
            var p = (double[])r.Clone();
            var step = new double[size];
            var ap = new double[size];
            double norm = Dot(r, r);
            for (int k = 0; k < 256 && norm > 1e-22; k++)
            {
                Array.Clear(ap, 0, size);
                foreach (var patch in patches) patch.Accumulate(p, ap);
                double curvature = Dot(p, ap);
                if (curvature <= 1e-14 * norm) break;
                double alpha = norm / curvature;
                for (int i = 0; i < size; i++)
                {
                    step[i] += alpha * p[i];
                    r[i] -= alpha * ap[i];
                }
                double next = Dot(r, r);
                for (int i = 0; i < size; i++) p[i] = r[i] + next / norm * p[i];
                norm = next;
            }
            return step;
        }

        internal static bool SameRing(List<Point3D> a, List<Point3D> b)
        {
            if (a == null || b == null || a.Count != b.Count || a.Count < 3) return false;
            int start = b.FindIndex(p => p.Distance(a[0]) == 0);
            if (start < 0) return false;
            bool Matches(int step)
            {
                for (int i = 1; i < a.Count; i++)
                    if (a[i].Distance(b[(start + b.Count + step * i) % b.Count]) != 0) return false;
                return true;
            }
            return Matches(1) || Matches(-1);
        }

        // Every original edge must already have two uses in its own cell. No
        // tolerance-based identification of nearby vertices or missing boundaries.
        private static void CheckEdges(Corner[][] rings, IReadOnlyList<ResolvedCellFace> faces, int count)
        {
            var uses = new Dictionary<(int cell, int a, int b), int>();
            for (int i = 0; i < rings.Length; i++)
            {
                var owners = faces[i].OwnerCellIndices;
                if (owners.Count < 1 || owners.Count > 2 || owners.Distinct().Count() != owners.Count ||
                    rings[i].Distinct().Count() != rings[i].Length)
                    throw new InvalidOperationException("Ambiguous native face.");
                foreach (int owner in owners)
                {
                    if (owner < 0 || owner >= count) throw new InvalidOperationException("Unknown owner.");
                    int previous = rings[i].Last().Id;
                    foreach (var corner in rings[i])
                    {
                        var key = (owner, M.Min(previous, corner.Id), M.Max(previous, corner.Id));
                        uses.TryGetValue(key, out int n);
                        uses[key] = n + 1;
                        previous = corner.Id;
                    }
                }
            }
            if (uses.Values.Any(n => n != 2)) throw new InvalidOperationException("Native edge incidence is not closed.");
        }

        internal static Face3D[] Fit(ResolvedCellComplex complex, out double movement)
        {
            var faces = complex.Faces;
            if (complex.TopologyKeyZeroFaceCount != 0 || faces.Count == 0 ||
                faces.Any(f => f.NativeRing == null || f.NativeRing.Count < 3 || f.NativeRing.Count > 256 ||
                    f.Face3D.GetInternalEdge3Ds()?.Count > 0) || faces.Sum(f => (long)f.NativeRing.Count) > 16000)
                throw new InvalidOperationException("Requires complete, simple native rings within the repair limit.");
            var loops = faces.Select(f => f.NativeRing).ToList();
            var originals = faces.Select(f => f.Face3D).ToList();

            var corners = new Dictionary<(double,double,double),Corner>();
            Corner Get(Point3D p)
            {
                var key = (p.X,p.Y,p.Z);
                if (!corners.TryGetValue(key, out var c)) corners.Add(key, c = new Corner(p));
                return c;
            }
            var rings = loops.Select(l => l.Select(Get).ToArray()).ToArray();
            int id = 0;
            foreach (var pair in corners.OrderBy(k => k.Key)) pair.Value.Id = id++;
            CheckEdges(rings, faces, complex.Cells.Count);
            var patches = rings.Select((r,i) => new Patch(r, originals[i])).ToList();
            // Stable geometric order for accumulation, independent of input panel IDs.
            var ordered = patches.OrderBy(p => string.Join(",", p.Ring.Select(c => c.Id).OrderBy(n => n)), StringComparer.Ordinal).ToList();
            movement = 0;
            ordered.RemoveAll(p => p.Ring.Length == 3);
            for (int sweep = 0; sweep < 8; sweep++)
            {
                var correction = Step(ordered, corners.Count * 3, out double error);
                if (error < 1e-9) break;
                if (sweep == 7) throw new InvalidOperationException("Vertex fit did not converge.");
                foreach (var c in corners.Values)
                {
                    int j = 3 * c.Id;
                    c.Point = new Point3D(c.Point.X + correction[j], c.Point.Y + correction[j+1], c.Point.Z + correction[j+2]);
                }
                movement = corners.Values.Max(c => c.Source.Distance(c.Point));
                if (!(movement <= Budget)) throw new InvalidOperationException("Native corner movement exceeds 0.5 mm.");
            }
            // No collapsed or crossed narrow separations between distinct vertices.
            var vertices = corners.Values.OrderBy(c => c.Point.X).ToArray();
            for (int i = 0; i < vertices.Length; i++)
            {
                var a = vertices[i];
                for (int j = i + 1; j < vertices.Length; j++)
                {
                    var b = vertices[j];
                    if (b.Point.X - a.Point.X > 4 * movement + Tolerance.Distance) break;
                    if (a.Source.Distance(b.Source) <= a.Source.Distance(a.Point) + b.Source.Distance(b.Point) + Tolerance.Distance)
                        throw new InvalidOperationException("Movement could collapse a narrow separation.");
                }
            }
            var result = patches.Select(p => p.Build()).ToArray();
            for (int i = 0; i < patches.Count; i++)
            {
                var face = result[i];
                var old = originals[i];
                var points = ((ISegmentable3D)face.GetExternalEdge3D()).GetPoints();
                if (!face.IsValid() || points.Count != rings[i].Length ||
                    !(face.GetPlane().Normal.DotProduct(old.GetPlane().Normal) >= MinNormalDot) ||
                    !(M.Abs(face.GetArea() / old.GetArea() - 1) <= MaxRelativeAreaChange))
                    throw new InvalidOperationException("Face slope, vertices or area changed excessively.");
                foreach (var corner in rings[i])
                {
                    var matches = points.Where(p => p.Distance(corner.Point) <= Tolerance.Distance / 4).ToList();
                    if (matches.Count != 1)
                        throw new InvalidOperationException("Shared corner lost during reconstruction.");
                    // Polygon3D projects again. Include the emitted vertex in both movement vetoes.
                    movement = M.Max(movement, corner.Source.Distance(matches[0]));
                    if (!(movement <= Budget)) throw new InvalidOperationException("Native corner movement exceeds 0.5 mm.");
                }
            }
            return result;
        }
    }
}
