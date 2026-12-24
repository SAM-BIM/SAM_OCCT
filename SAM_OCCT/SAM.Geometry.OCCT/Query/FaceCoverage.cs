// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
using SAM.Geometry.Planar;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SAM.Geometry.OCCT
{
    public static partial class Query
    {
        /// <summary>
        /// Measures how the input faces of a cell-complex build are represented by the built cells. Pure managed;
        /// no native call.
        /// <para>
        /// For each input face (area at least <paramref name="minArea"/>), the covered region is the part of the
        /// face that coincides with coplanar cell faces. Coplanar means normals are parallel in either orientation
        /// within <paramref name="angleTolerance"/> and the plane offset is at most <paramref name="tolerance"/>.
        /// Coverage is measured by area, so a face split into many cell faces still counts as fully covered.
        /// </para>
        /// <para>
        /// Each uncovered piece is classified at an internal point offset by a small distance to both sides of the face:
        /// <list type="bullet">
        /// <item>both sides outside every cell: legitimate trimming (eaves, flaps past a junction), except for a part of the
        /// piece that runs across a cell from boundary to boundary: that part is interior;</item>
        /// <item>both sides inside the same cell: the face cuts through the cell without bounding it, the under-split
        /// signature;</item>
        /// <item>anything else: an unresolved inconsistency.</item>
        /// </list>
        /// </para>
        /// <para>
        /// A dangling partition stub that legitimately stops inside a room is also reported as interior. Callers
        /// compare candidate complexes rather than treating interior area as an error on its own.
        /// </para>
        /// </summary>
        /// <param name="inputFaces">The faces that were handed to the build, in input order.</param>
        /// <param name="cells">The closed cell shells the build produced.</param>
        /// <param name="minArea">Faces below this area are not evaluated.</param>
        /// <param name="tolerance">Distance tolerance (plane offset, polygon booleans).</param>
        /// <param name="fuzzyTolerance">Silver spacing used for the point-in-cell tests.</param>
        /// <param name="angleTolerance">Angle tolerance (radians) for parallel normals.</param>
        public static FaceCoverageReport FaceCoverage(IEnumerable<Face3D> inputFaces, IEnumerable<Shell> cells, double minArea = Tolerance.MacroDistance, double tolerance = Tolerance.Distance, double fuzzyTolerance = Tolerance.MacroDistance, double angleTolerance = Tolerance.Angle)
        {
            return FaceCoverage(inputFaces, cells, null, minArea, tolerance, fuzzyTolerance, angleTolerance);
        }

        /// <summary>
        /// As the public overload, with the evidence that tells an extension apart from a partition: when
        /// <paramref name="authoredFaces"/> (the faces before the build input was extended) is given, an uncovered part inside a
        /// cell is an overshoot past a junction, not an interior area, if it lies outside every coplanar authored face and has a
        /// free edge inside that cell, so it cannot divide it. No width limit is applied. Every piece is divided along the cell
        /// boundaries and every other part inside a cell is interior, wherever the internal point of the piece lies.
        /// </summary>
        internal static FaceCoverageReport FaceCoverage(IEnumerable<Face3D> inputFaces, IEnumerable<Shell> cells, IEnumerable<Face3D> authoredFaces, double minArea, double tolerance, double fuzzyTolerance, double angleTolerance)
        {
            List<Shell> shells = cells?.Where(x => x != null).ToList() ?? new List<Shell>();
            List<CoverageCellFace> authored = authoredFaces?
                .Where(x => x?.GetPlane() != null && x.GetBoundingBox(tolerance) != null)
                .Select(x => new CoverageCellFace(x, x.GetPlane(), x.GetBoundingBox(tolerance))).ToList();
            List<CoverageCellFace> pool = new List<CoverageCellFace>();
            List<BoundingBox3D> shellBoxes = new List<BoundingBox3D>();
            foreach (Shell shell in shells)
            {
                shellBoxes.Add(shell.GetBoundingBox(fuzzyTolerance));
                foreach (Face3D face3D in shell.Face3Ds ?? new List<Face3D>())
                {
                    Plane plane = face3D?.GetPlane();
                    BoundingBox3D boundingBox3D = face3D?.GetBoundingBox(tolerance);
                    if (plane != null && boundingBox3D != null)
                    {
                        pool.Add(new CoverageCellFace(face3D, plane, boundingBox3D));
                    }
                }
            }

            double cosAngle = System.Math.Cos(angleTolerance);
            // OCCT glues faces within the fuzzy tolerance, so geometry closer than it is the same geometry.
            double band = System.Math.Max(tolerance, fuzzyTolerance);
            double offset = System.Math.Max(10 * tolerance, 2 * fuzzyTolerance);
            List<FaceCoverageEntry> entries = new List<FaceCoverageEntry>();

            int index = -1;
            foreach (Face3D face3D in inputFaces ?? Enumerable.Empty<Face3D>())
            {
                index++;
                if (face3D == null)
                {
                    continue;
                }

                double area = face3D.GetArea();
                if (double.IsNaN(area) || area < minArea || area <= 0)
                {
                    continue;
                }

                Plane plane = face3D.GetPlane();
                Face2D face2D = plane?.Convert(face3D);
                if (face2D == null)
                {
                    continue;
                }

                // A piece of remainder smaller than a tolerance-wide strip along the boundary is numerical noise.
                double sliverArea = System.Math.Max(4 * band * System.Math.Sqrt(area), band * band);

                BoundingBox3D faceBox = face3D.GetBoundingBox(tolerance);
                List<Face2D> Coplanar(List<CoverageCellFace> cellFaces)
                {
                    List<Face2D> result = new List<Face2D>();
                    foreach (CoverageCellFace cellFace in cellFaces)
                    {
                        if (!faceBox.InRange(cellFace.BoundingBox3D, band))
                        {
                            continue;
                        }

                        double dot = System.Math.Abs(plane.Normal.DotProduct(cellFace.Plane.Normal));
                        if (dot < cosAngle || plane.Distance(cellFace.Plane.Origin) > band)
                        {
                            continue;
                        }

                        Face2D candidate = plane.Convert(cellFace.Face3D);
                        if (candidate != null)
                        {
                            result.Add(candidate);
                        }
                    }

                    return result;
                }

                List<Face2D> candidates = Coplanar(pool);
                List<Face2D> authoredCandidates = null;
                CellSections sections = null;

                List<Face2D> remainder;
                if (candidates.Count == 0)
                {
                    remainder = new List<Face2D> { face2D };
                }
                else
                {
                    remainder = face2D.Difference(candidates, tolerance) ?? new List<Face2D>();
                }

                double remainderArea = remainder.Sum(x => x?.GetArea() ?? 0);
                double coveredArea = System.Math.Max(0, area - remainderArea);
                double interiorArea = 0, exteriorArea = 0, unresolvedArea = 0, overshootArea = 0;

                double uncoverable = Uncoverable(coveredArea, candidates.Sum(x => x.GetArea()), sliverArea);
                coveredArea -= uncoverable;
                unresolvedArea += uncoverable;

                foreach (Face2D piece in remainder)
                {
                    double pieceArea = piece?.GetArea() ?? 0;
                    if (pieceArea < sliverArea)
                    {
                        continue;
                    }

                    Point3D point3D = plane.Convert(piece)?.GetInternalPoint3D(tolerance);
                    if (point3D == null)
                    {
                        unresolvedArea += pieceArea;
                        continue;
                    }

                    Vector3D normal = plane.Normal;
                    Point3D above = new Point3D(point3D.X + normal.X * offset, point3D.Y + normal.Y * offset, point3D.Z + normal.Z * offset);
                    Point3D below = new Point3D(point3D.X - normal.X * offset, point3D.Y - normal.Y * offset, point3D.Z - normal.Z * offset);
                    int cellAbove = ContainingCell(shells, shellBoxes, above, fuzzyTolerance, tolerance);
                    int cellBelow = ContainingCell(shells, shellBoxes, below, fuzzyTolerance, tolerance);

                    bool insideAtPoint = cellAbove >= 0 && cellAbove == cellBelow;
                    if (authored == null && (cellAbove >= 0 || cellBelow >= 0))
                    {
                        // No evidence to judge the piece by: what its internal point shows holds for all of it.
                        if (insideAtPoint)
                        {
                            interiorArea += pieceArea;
                        }
                        else
                        {
                            unresolvedArea += pieceArea;
                        }

                        continue;
                    }

                    sections = sections ?? new CellSections(shells, shellBoxes, plane, offset, tolerance);
                    List<(int Cell, Face2D Part)> interior = sections.Interior(piece, sliverArea, out double oneSided);
                    double inside = interior.Sum(x => x.Part.GetArea());

                    if (authored == null)
                    {
                        // The internal point lies outside, but one piece can run from outside into a room. A part that reaches the
                        // cell boundary all around is a partition the cell should have been divided by; a part that ends inside
                        // the cell is the flap of the piece past its junction.
                        double dividing = interior.Where(x => !sections.HasFreeEdge(x.Cell, x.Part, 2 * band)).Sum(x => x.Part.GetArea());
                        interiorArea += dividing;
                        exteriorArea += pieceArea - dividing;
                        continue;
                    }

                    // The internal point is an independent sample: a section that contradicts it could not be computed.
                    if ((insideAtPoint && inside == 0) || (cellAbove != cellBelow && oneSided == 0))
                    {
                        interiorArea += insideAtPoint ? pieceArea : 0;
                        unresolvedArea += insideAtPoint ? 0 : pieceArea;
                        continue;
                    }

                    foreach ((int cell, Face2D part) in interior)
                    {
                        authoredCandidates = authoredCandidates ?? Coplanar(authored);
                        List<Face2D> generated = authoredCandidates.Count == 0 ? new List<Face2D> { part } : part.Difference(authoredCandidates, tolerance) ?? new List<Face2D>();
                        double overshoot = generated.Where(x => x != null && sections.HasFreeEdge(cell, x, 2 * band)).Sum(x => x.GetArea());
                        double rest = System.Math.Max(0, part.GetArea() - overshoot);
                        overshootArea += overshoot;
                        interiorArea += rest < sliverArea ? 0 : rest;
                    }

                    unresolvedArea += oneSided;
                    exteriorArea += System.Math.Max(0, pieceArea - inside - oneSided);
                }

                bool hasCover = coveredArea >= sliverArea;
                FaceCoverageVerdict verdict;
                if (interiorArea == 0 && exteriorArea == 0 && unresolvedArea == 0 && overshootArea == 0)
                {
                    verdict = FaceCoverageVerdict.Covered;
                }
                else if (interiorArea > 0)
                {
                    verdict = hasCover ? FaceCoverageVerdict.Partial : FaceCoverageVerdict.Missing;
                }
                else if (unresolvedArea > 0)
                {
                    verdict = FaceCoverageVerdict.Unresolved;
                }
                else
                {
                    verdict = hasCover ? FaceCoverageVerdict.Trimmed : FaceCoverageVerdict.Unused;
                }

                entries.Add(new FaceCoverageEntry(index, area, coveredArea, interiorArea, exteriorArea, unresolvedArea, verdict) { OvershootArea = overshootArea });
            }

            return new FaceCoverageReport(entries, shells.Count);
        }

        /// <summary>
        /// Coverage of a decoded <see cref="OcctCellComplexResult"/> using the build's own tolerances.
        /// </summary>
        public static FaceCoverageReport FaceCoverage(IEnumerable<Face3D> inputFaces, OcctCellComplexResult cellComplexResult, Core.OCCT.OcctBuildOptions options, double minArea = Tolerance.MacroDistance)
        {
            options = options ?? new Core.OCCT.OcctBuildOptions();
            IEnumerable<Shell> shells = cellComplexResult?.Cells?.Select(x => x?.Shell) ?? Enumerable.Empty<Shell>();
            return FaceCoverage(inputFaces, shells, minArea, options.Tolerance, options.FuzzyTolerance);
        }

        /// <summary>
        /// The part of <paramref name="coveredArea"/> that cannot be coverage. A face cannot be covered by more area than the
        /// cell faces on its plane have: more than that, beyond <paramref name="noise"/>, means the subtraction failed and gave
        /// back too little.
        /// </summary>
        internal static double Uncoverable(double coveredArea, double candidateArea, double noise)
        {
            return coveredArea - candidateArea > noise ? coveredArea - candidateArea : 0;
        }

        private static int ContainingCell(List<Shell> shells, List<BoundingBox3D> shellBoxes, Point3D point3D, double fuzzyTolerance, double tolerance)
        {
            for (int i = 0; i < shells.Count; i++)
            {
                if (shellBoxes[i] != null && !shellBoxes[i].Inside(point3D, true, tolerance))
                {
                    continue;
                }

                if (shells[i].Inside(point3D, fuzzyTolerance, tolerance))
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>
        /// The sections of the cells by the two planes a small distance to either side of one face, in the coordinates of the face
        /// plane. Computed when first asked for.
        /// </summary>
        private sealed class CellSections
        {
            private readonly List<Shell> shells;
            private readonly List<BoundingBox3D> shellBoxes;
            private readonly Plane plane;
            private readonly double offset;
            private readonly double tolerance;
            private readonly Dictionary<(int Cell, bool Above), List<Face2D>> sections = new Dictionary<(int Cell, bool Above), List<Face2D>>();

            public CellSections(List<Shell> shells, List<BoundingBox3D> shellBoxes, Plane plane, double offset, double tolerance)
            {
                this.shells = shells;
                this.shellBoxes = shellBoxes;
                this.plane = plane;
                this.offset = offset;
                this.tolerance = tolerance;
            }

            /// <summary>
            /// The parts of <paramref name="piece"/> with one cell on both sides, and the area with a cell on one side only or a
            /// different cell on each side. Parts below <paramref name="minArea"/> are left out.
            /// </summary>
            public List<(int Cell, Face2D Part)> Interior(Face2D piece, double minArea, out double oneSided)
            {
                List<(int Cell, Face2D Part)> result = new List<(int Cell, Face2D Part)>();
                List<Face2D> above = new List<Face2D>(), below = new List<Face2D>(), same = new List<Face2D>();
                BoundingBox3D pieceBox = plane.Convert(piece)?.GetBoundingBox(offset);
                for (int i = 0; i < shells.Count; i++)
                {
                    if (pieceBox == null || shellBoxes[i] == null || !shellBoxes[i].InRange(pieceBox, tolerance))
                    {
                        continue;
                    }

                    List<Face2D> partsAbove = Common(piece, Section(i, true));
                    List<Face2D> partsBelow = Common(piece, Section(i, false));
                    List<Face2D> partsSame = partsAbove.SelectMany(x => Common(x, partsBelow)).ToList();
                    above.AddRange(partsAbove);
                    below.AddRange(partsBelow);
                    same.AddRange(partsSame);
                    result.AddRange(partsSame.Where(x => x.GetArea() >= minArea).Select(x => (i, x)));
                }

                // Counted once each: a cell on one side only, or one cell above and another below.
                double different = above.Sum(x => Common(x, below).Sum(y => y.GetArea())) - same.Sum(x => x.GetArea());
                oneSided = above.Sum(x => x.GetArea()) + below.Sum(x => x.GetArea()) - 2 * same.Sum(x => x.GetArea()) - different;
                oneSided = oneSided < minArea ? 0 : oneSided;
                return result;
            }

            /// <summary>True when an edge of <paramref name="part"/> runs through the inside of the cell, farther than
            /// <paramref name="clearance"/> from its boundary: the part ends there and cannot divide the cell.</summary>
            public bool HasFreeEdge(int cell, Face2D part, double clearance)
            {
                List<Face2D> section = Section(cell, true);
                List<Segment2D> boundary = section.SelectMany(Segments).ToList();
                foreach (Segment2D segment in Segments(part))
                {
                    Point2D mid = segment.Mid();
                    if (segment.GetLength() > clearance && section.Any(x => x.Inside(mid, tolerance)) && boundary.All(x => x.Distance(mid) > clearance))
                    {
                        return true;
                    }
                }

                return false;
            }

            private List<Face2D> Section(int cell, bool above)
            {
                if (!sections.TryGetValue((cell, above), out List<Face2D> result))
                {
                    Plane moved = plane.GetMoved(plane.Normal * (above ? offset : -offset)) as Plane;
                    result = shells[cell].Section(moved)?.Select(x => plane.Convert(plane.Project(x))).Where(x => x != null).ToList() ?? new List<Face2D>();
                    sections[(cell, above)] = result;
                }

                return result;
            }

            private List<Face2D> Common(Face2D face2D, List<Face2D> others)
            {
                return others.SelectMany(x => Planar.Query.Intersection(face2D, x, tolerance) ?? new List<Face2D>()).Where(x => x != null && x.GetArea() > tolerance).ToList();
            }

            private static IEnumerable<Segment2D> Segments(Face2D face2D)
            {
                return (face2D?.Edge2Ds ?? new List<IClosed2D>()).SelectMany(x => (x as ISegmentable2D)?.GetSegments() ?? new List<Segment2D>());
            }
        }

        private sealed class CoverageCellFace
        {
            public CoverageCellFace(Face3D face3D, Plane plane, BoundingBox3D boundingBox3D)
            {
                Face3D = face3D;
                Plane = plane;
                BoundingBox3D = boundingBox3D;
            }

            public Face3D Face3D { get; }

            public Plane Plane { get; }

            public BoundingBox3D BoundingBox3D { get; }
        }
    }
}
