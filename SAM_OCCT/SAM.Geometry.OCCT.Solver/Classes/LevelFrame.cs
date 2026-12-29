// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core.OCCT;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SAM.Geometry.OCCT.Solver
{
    /// <summary>
    /// One analytical level datum: a canonical plane (an <see cref="Origin"/> point and a
    /// <c>+Z</c>-hemisphere unit <see cref="Normal"/> up-axis) grouping the cap (floor/roof) faces that
    /// share an orientation and an elevation - the Phase 6 replacement for the solver's single global
    /// <c>Up</c> and world-frame verticality (docs/TRUE_3D_PANEL_SOLVER_IMPLEMENTATION_PLAN.md §E Phase 6).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A <see cref="LevelFrame"/> is produced by <see cref="Cluster"/>, which groups near-coplanar,
    /// co-elevation caps the way <see cref="Panel3DSnapSolver.NormalizeCaps(System.Collections.Generic.List{SnappedPanel}, double, double, double, double)"/> already groups a level's
    /// tiles - dominant-area-first, by normal cone plus a perpendicular elevation band - but formalises the
    /// grouping into a data structure with its own frame instead of snapping planes. Because the datum plane
    /// carries an up-axis, later sub-phases evaluate verticality / cap classification (6b) and run cap
    /// normalization and extend/fill (6c) <em>in the frame</em>, so a tilted or stacked level is no longer
    /// bound to world Z or the 20° world-frame tilt ceiling.
    /// </para>
    /// <para>
    /// This class is a pure-managed, native-free foundation (6a): it introduces the type, the clustering and
    /// the assignment helpers, and does NOT change any solver geometry behaviour - nothing in the solver
    /// pipeline consumes it yet. A floor of level N and the ceiling of level N-1 fall into the same datum
    /// (they are within a slab thickness of one another), which is exactly the shared inter-storey interface
    /// 6d builds on; two genuinely stacked floors, a roof, or a split-level landing each fall into their own
    /// frame because they are more than the elevation band apart.
    /// </para>
    /// </remarks>
    public class LevelFrame
    {
        /// <summary>Default half-angle (radians) of the normal cone within which two caps count as the same
        /// orientation - ~5° (docs plan §E Phase 6, §M "Cluster angles"). Anti-parallel caps (a floor's
        /// up-normal and a ceiling's down-normal) count as the same orientation; the elevation band then
        /// separates them.</summary>
        public const double DEFAULT_NormalConeTolerance = 5.0 * (System.Math.PI / 180.0);

        /// <summary>
        /// Default perpendicular band (metres) within which two same-orientation caps share one level datum.
        /// Deliberately below a typical deliberate split-level step (~0.25 m and up) so a landing is NEVER
        /// merged away into the main floor, yet above the millimetre-to-centimetre import/tile noise a single
        /// slab carries; strictly tighter than the legacy <see cref="Panel3DSnapSolver.NormalizeCapOffset"/>
        /// (0.3 m), which the plan flags as wide enough to eat a split-level landing (docs plan §E Phase 6,
        /// Risk 5). A floor and the ceiling above it are metres apart, so they always land in separate frames.
        /// </summary>
        public const double DEFAULT_ElevationBand = 0.15;

        /// <summary>Default half-angle (radians) within which a face normal counts as perpendicular to the
        /// frame up-axis, so the face is a wall - ~20°, matching the solver's
        /// <see cref="Panel3DSnapSolver.VerticalAngleTolerance"/>. A cap is anything not vertical (its normal
        /// carries a significant up-component), matching the pipeline's binary wall/cap split.</summary>
        public const double DEFAULT_VerticalAngleTolerance = 20.0 * (System.Math.PI / 180.0);

        private Transform3D toFrame;
        private Transform3D fromFrame;
        private bool transformsBuilt;

        /// <summary>The frame's up-axis: a unit vector in the <c>+Z</c> hemisphere (a floor and a ceiling both
        /// yield an upward axis). World Z for a flat level; the level normal for a tilted one.</summary>
        public Vector3D Normal { get; }

        /// <summary>A point on the datum plane - the dominant (largest-area) member cap's plane origin when
        /// built by <see cref="Cluster"/>.</summary>
        public Point3D Origin { get; }

        /// <summary>The canonical datum plane (<see cref="Origin"/>, <see cref="Normal"/>).</summary>
        public Plane Plane { get; }

        /// <summary>Signed perpendicular offset of <see cref="Origin"/> from the world origin along
        /// <see cref="Normal"/> (<c>Normal·Origin</c>) - the frame's elevation, and the deterministic sort key
        /// <see cref="Cluster"/> orders the returned frames by. Equals <c>Origin.Z</c> for a flat level.</summary>
        public double Elevation { get; }

        /// <summary>Angle (radians) between <see cref="Normal"/> and world Z: 0 for a flat level, the tilt for a
        /// sloped one. Diagnostic/reporting aid (and the signal 6b uses to decide whether to rotate).</summary>
        public double TiltAngle { get; }

        /// <summary>Indices (into the list handed to <see cref="Cluster"/>) of the member cap faces, ascending
        /// for determinism. Empty for a frame built directly from a known up-axis.</summary>
        public IReadOnlyList<int> CapIndices { get; }

        /// <summary>Largest member cap area (m²) - the dominant cap that seeded the frame; 0 for a
        /// directly-constructed frame. Used as a deterministic tie-break when assigning an ambiguous face.</summary>
        public double DominantArea { get; }

        /// <summary>
        /// Half the authored thickness (metres) of the slab on this datum when its two skins were collapsed onto their midplane
        /// (<see cref="SnappedPanel.CollapsedHalfThickness"/>); 0 when the datum is an authored face.
        /// </summary>
        internal double HalfThickness { get; set; }

        /// <summary>
        /// Builds a level frame from a known up-axis and datum point (no member caps) - the forward-useful
        /// entry point for a caller that already knows the level (e.g. the legacy single <c>Up</c>). The
        /// normal is unit-ised and collapsed to the <c>+Z</c> hemisphere so the frame's up-axis points up
        /// regardless of the source face winding.
        /// </summary>
        public LevelFrame(Vector3D normal, Point3D origin)
            : this(normal, origin, new List<int>(), 0.0)
        {
        }

        private LevelFrame(Vector3D normal, Point3D origin, IReadOnlyList<int> capIndices, double dominantArea)
        {
            if (normal == null)
            {
                throw new System.ArgumentNullException(nameof(normal));
            }

            if (origin == null)
            {
                throw new System.ArgumentNullException(nameof(origin));
            }

            Vector3D unit = normal.Unit;
            if (unit.Z < 0)
            {
                unit = unit.GetNegated(); // axis only: keep the up-axis in the +Z hemisphere
            }

            Normal = unit;
            Origin = origin;
            Plane = new Plane(origin, unit);
            Elevation = unit.X * origin.X + unit.Y * origin.Y + unit.Z * origin.Z;
            TiltAngle = unit.SmallestAngle(new Vector3D(0, 0, 1));
            CapIndices = capIndices ?? new List<int>();
            DominantArea = dominantArea;
        }

        /// <summary>This frame moved by a rigid motion, member caps included.</summary>
        internal LevelFrame Moved(Transform3D transform3D)
        {
            Plane moved = Plane.Transform(transform3D);
            return new LevelFrame(moved.Normal, Origin.Transform(transform3D), CapIndices, DominantArea) { HalfThickness = HalfThickness };
        }

        /// <summary>
        /// Signed perpendicular offset (metres) of <paramref name="worldPoint"/> from this datum plane, along
        /// <see cref="Normal"/>: positive above the datum, negative below, ~0 on it. The measure that decides
        /// cap-band membership (<see cref="ContainsCap"/>) and the frames a wall spans
        /// (<see cref="AssignWallToFrames"/>). <see cref="double.NaN"/> for a null point.
        /// </summary>
        public double SignedElevation(Point3D worldPoint)
        {
            if (worldPoint == null)
            {
                return double.NaN;
            }

            return Normal.X * (worldPoint.X - Origin.X)
                + Normal.Y * (worldPoint.Y - Origin.Y)
                + Normal.Z * (worldPoint.Z - Origin.Z);
        }

        /// <summary>
        /// True when <paramref name="cap"/> belongs to this datum: its supporting plane is parallel within
        /// <paramref name="coneTolerance"/> (anti-parallel included) AND its centroid lies within
        /// <paramref name="elevationBand"/> perpendicular of the datum plane.
        /// </summary>
        public bool ContainsCap(Face3D cap, double coneTolerance = DEFAULT_NormalConeTolerance, double elevationBand = DEFAULT_ElevationBand)
        {
            Plane plane = cap?.GetPlane();
            Point3D centroid = TieBreak.Centroid(cap);
            if (plane == null || centroid == null)
            {
                return false;
            }

            if (System.Math.Abs(plane.Normal.Unit.DotProduct(Normal)) < System.Math.Cos(coneTolerance))
            {
                return false;
            }

            return System.Math.Abs(SignedElevation(centroid)) <= elevationBand;
        }

        /// <summary>
        /// Frame-aware verticality: true when <paramref name="face"/>'s normal is (near) perpendicular to this
        /// frame's up-axis - a wall <em>of this level</em>. Unlike the world-Z
        /// <see cref="SnappedPanel.IsVertical(double)"/>, this measures against the level up-axis, so a wall on
        /// a tilted level (whose normal is tilted away from horizontal in world Z) is still recognised as a
        /// wall past the 20° world-frame ceiling. Reduces to the world-Z test for a flat frame.
        /// </summary>
        public bool IsVertical(Face3D face, double verticalAngleTolerance = DEFAULT_VerticalAngleTolerance)
        {
            Plane plane = face?.GetPlane();
            if (plane == null)
            {
                return false;
            }

            return System.Math.Abs(plane.Normal.Unit.DotProduct(Normal)) <= System.Math.Sin(verticalAngleTolerance);
        }

        /// <summary>Frame-aware wall test - an alias of <see cref="IsVertical(Face3D, double)"/> (a wall is a
        /// vertical panel), named for call sites that read in terms of walls.</summary>
        public bool IsWall(Face3D face, double verticalAngleTolerance = DEFAULT_VerticalAngleTolerance)
        {
            return IsVertical(face, verticalAngleTolerance);
        }

        /// <summary>
        /// Frame-aware cap test: true when <paramref name="face"/> is NOT vertical in this frame - its normal
        /// carries a significant component along the level up-axis, so it is a floor/roof of this level. The
        /// exact complement of <see cref="IsWall(Face3D, double)"/> for a valid face (a null/degenerate face is
        /// neither), preserving the pipeline's binary wall/cap partition but measured in-frame.
        /// </summary>
        public bool IsCap(Face3D face, double verticalAngleTolerance = DEFAULT_VerticalAngleTolerance)
        {
            Plane plane = face?.GetPlane();
            if (plane == null)
            {
                return false;
            }

            return System.Math.Abs(plane.Normal.Unit.DotProduct(Normal)) > System.Math.Sin(verticalAngleTolerance);
        }

        /// <summary>World→frame transform: maps <see cref="Normal"/> onto world Z and the datum plane onto the
        /// XY plane through the world origin, so in-frame Z is the signed elevation above the datum. Reuses the
        /// same <c>GetOriginToPlane</c> machinery the solver already uses for the single tilted <c>Up</c>.</summary>
        public Transform3D ToFrame
        {
            get
            {
                EnsureTransforms();
                return toFrame;
            }
        }

        /// <summary>Frame→world transform: the inverse of <see cref="ToFrame"/>.</summary>
        public Transform3D FromFrame
        {
            get
            {
                EnsureTransforms();
                return fromFrame;
            }
        }

        /// <summary>Expresses <paramref name="worldPoint"/> in this frame's coordinates (its Z is the signed
        /// elevation above the datum). Null for a null input.</summary>
        public Point3D ToFrameCoordinates(Point3D worldPoint)
        {
            return worldPoint?.Transform(ToFrame);
        }

        /// <summary>Maps <paramref name="framePoint"/> from this frame's coordinates back to world space -
        /// the inverse of <see cref="ToFrameCoordinates"/>. Null for a null input.</summary>
        public Point3D FromFrameCoordinates(Point3D framePoint)
        {
            return framePoint?.Transform(FromFrame);
        }

        private void EnsureTransforms()
        {
            if (transformsBuilt)
            {
                return;
            }

            Plane framePlane = new Plane(Origin, Normal);
            toFrame = Transform3D.GetOriginToPlane(framePlane);
            fromFrame = Transform3D.GetPlaneToOrigin(framePlane);
            transformsBuilt = true;
        }

        /// <summary>
        /// Clusters cap faces into level frames, dominant-area-first: the largest not-yet-assigned cap seeds a
        /// frame (its plane becomes the datum), then every remaining cap that is parallel within
        /// <paramref name="coneTolerance"/> and whose centroid is within <paramref name="elevationBand"/>
        /// perpendicular of that datum joins it. Membership is tested against the seed datum only (not
        /// transitively), so a datum is anchored by its dominant cap and cannot chain across a wide span; a
        /// cap more than the band from every existing datum seeds its own frame. Deterministic: the seed order
        /// (area ↓, elevation ↑, centroid, index) is independent of input order, so the same caps form the
        /// same frames, and the returned list is sorted by <see cref="Elevation"/> ascending. Mirrors
        /// <see cref="Panel3DSnapSolver.NormalizeCaps(System.Collections.Generic.List{SnappedPanel}, double, double, double, double)"/>'s grouping without moving any geometry.
        /// </summary>
        /// <param name="caps">Candidate cap (floor/roof, non-vertical) faces; the caller filters walls out.</param>
        /// <param name="coneTolerance">Half-angle of the same-orientation normal cone (radians).</param>
        /// <param name="elevationBand">Perpendicular band that groups caps onto one datum (metres).</param>
        /// <param name="diagnostics">Optional sink for the frame-count summary.</param>
        public static List<LevelFrame> Cluster(
            IReadOnlyList<Face3D> caps,
            double coneTolerance = DEFAULT_NormalConeTolerance,
            double elevationBand = DEFAULT_ElevationBand,
            SolverDiagnostics diagnostics = null)
        {
            List<LevelFrame> frames = new List<LevelFrame>();
            if (caps == null || caps.Count == 0)
            {
                return frames;
            }

            // Snapshot each valid cap's geometry once, collapsing its normal to the +Z hemisphere so a floor
            // and a ceiling of the same slab share an orientation (the elevation band then separates them).
            List<Candidate> candidates = new List<Candidate>();
            for (int i = 0; i < caps.Count; i++)
            {
                Face3D cap = caps[i];
                Plane plane = cap?.GetPlane();
                Point3D centroid = TieBreak.Centroid(cap);
                if (plane == null || centroid == null || !cap.IsValid())
                {
                    continue;
                }

                Vector3D normal = plane.Normal.Unit;
                if (normal.Z < 0)
                {
                    normal = normal.GetNegated();
                }

                double elevation = normal.X * plane.Origin.X + normal.Y * plane.Origin.Y + normal.Z * plane.Origin.Z;
                candidates.Add(new Candidate(i, plane.Origin, centroid, normal, cap.GetArea(), elevation));
            }

            if (candidates.Count == 0)
            {
                return frames;
            }

            // Deterministic seed order, independent of the caller's input order: the dominant (largest-area)
            // cap seeds first (mirrors NormalizeCaps), ties broken by elevation, then distance from the caps' centroid, then index.
            // Every key is compared within a tolerance and measured relative to the model, so neither floating-point noise nor
            // where the model stands picks the seed, whose plane becomes the level datum (SAM-BIM/SAM_OCCT#93).
            Dictionary<int, Point3D> vertexCentroids = candidates.ToDictionary(x => x.Index, x => TieBreak.Centroid(caps[x.Index]) ?? x.Centroid);
            Point3D reference = TieBreak.WeightedCentroid(candidates.Select(x => (vertexCentroids[x.Index], x.Area)));
            List<Candidate> ordered = TieBreak.Order(candidates, new[]
            {
                new TieBreak.RankKey<Candidate>(x => x.Area, true, TieBreak.AreaTolerance),
                new TieBreak.RankKey<Candidate>(x => TieBreak.RelativeElevation(x.Normal, x.Origin, reference), false, TieBreak.LengthTolerance),
                new TieBreak.RankKey<Candidate>(x => TieBreak.Distance(vertexCentroids[x.Index], reference), true, TieBreak.LengthTolerance),
            }, x => x.Index);

            double minDot = System.Math.Cos(coneTolerance);
            bool[] assigned = new bool[ordered.Count];

            for (int i = 0; i < ordered.Count; i++)
            {
                if (assigned[i])
                {
                    continue;
                }

                Candidate seed = ordered[i];
                assigned[i] = true;

                List<int> members = new List<int> { seed.Index };
                double dominantArea = seed.Area;

                for (int j = i + 1; j < ordered.Count; j++)
                {
                    if (assigned[j])
                    {
                        continue;
                    }

                    Candidate other = ordered[j];
                    if (System.Math.Abs(seed.Normal.DotProduct(other.Normal)) < minDot)
                    {
                        continue; // a different orientation - not this level's cap
                    }

                    // Perpendicular offset of the candidate's centroid from the SEED datum (signed distance
                    // along the seed normal); within the band => same datum.
                    double perpendicular = seed.Normal.X * (other.Centroid.X - seed.Origin.X)
                        + seed.Normal.Y * (other.Centroid.Y - seed.Origin.Y)
                        + seed.Normal.Z * (other.Centroid.Z - seed.Origin.Z);
                    if (System.Math.Abs(perpendicular) > elevationBand)
                    {
                        continue;
                    }

                    assigned[j] = true;
                    members.Add(other.Index);
                }

                members.Sort();
                frames.Add(new LevelFrame(seed.Normal, seed.Origin, members, dominantArea));
            }

            // Deterministic output order: by elevation along each frame's own normal, then dominant area, then distance from the
            // caps' centroid - so the frame list is identical regardless of the caller's input order. The elevation is measured from
            // the caps' centroid: measured from the world origin, the order of differently tilted frames (the two slopes of a roof)
            // changed when the model was translated (SAM-BIM/SAM_OCCT#93). Parallel frames keep their plain elevation order.
            frames = TieBreak.Order(frames, new[]
            {
                new TieBreak.RankKey<LevelFrame>(x => TieBreak.RelativeElevation(x.Normal, x.Origin, reference), false, TieBreak.LengthTolerance),
                new TieBreak.RankKey<LevelFrame>(x => x.DominantArea, true, TieBreak.AreaTolerance),
                new TieBreak.RankKey<LevelFrame>(x => TieBreak.Distance(x.Origin, reference), false, TieBreak.LengthTolerance),
            }, x => x.CapIndices.Min());

            diagnostics?.Add(SolverStage.Snap, DiagnosticCode.AdoptedLevel, OcctDiagnosticSeverity.Info,
                string.Format("LevelFrame clustering: {0} cap(s) grouped into {1} level frame(s).", candidates.Count, frames.Count));

            return frames;
        }

        /// <summary>
        /// Second-stage grouping (P2, docs/CONTROLLED_WORKFLOW_PLAN.md §4.1): merges the raw
        /// <see cref="Cluster"/> frames into <see cref="LevelGroup"/>s over the user's <paramref name="band"/>
        /// (<c>bucketBetweenLevels</c>), so the several near-coplanar slab-skin datums a single physical floor
        /// was imported as (e.g. the fixture's 12.240 m and 12.436 m frames) collapse onto one storey datum for
        /// cap normalization and wall-to-cap extension. The raw <see cref="Cluster"/> band (0.15 m) is UNCHANGED
        /// - this is a strictly wider optional grouping ON TOP of the frames, never a wider raw band, so a
        /// deliberate ~0.25 m split-level landing still survives as its own frame unless the user opts to merge it.
        /// <para>
        /// Dominant-area-first and seed-anchored, identical in spirit to <see cref="Cluster"/>: the largest-area
        /// not-yet-assigned frame seeds a group (its datum becomes the group datum), then every remaining frame
        /// parallel within <paramref name="coneTolerance"/> whose datum is within <paramref name="band"/>
        /// perpendicular of the SEED datum joins it. Membership is tested against the seed only (NON-transitive),
        /// so a group is anchored by its dominant frame and cannot chain across a wide span. Deterministic: the
        /// seed order (area ↓, elevation ↑, origin, index) is independent of input order, and the returned list
        /// is sorted by <see cref="LevelGroup.Elevation"/> ascending.
        /// </para>
        /// <para>
        /// When <paramref name="band"/> &lt;= 0 the grouping is the IDENTITY (one group per frame), so the default
        /// (<c>bucketBetweenLevels = 0</c>) is byte-identical to the raw frames. A near-miss (a frame just outside
        /// the band of a group datum, <c>band &lt; d &lt;= 2×band</c>) is reported via
        /// <see cref="DiagnosticCode.LevelBandNearMiss"/> stating the <c>bucketBetweenLevels</c> value that would
        /// merge it - never silent (capped at <see cref="NearMissDiagnosticCap"/> lines).
        /// </para>
        /// </summary>
        /// <param name="frames">The raw level frames (typically <see cref="Cluster"/>'s output).</param>
        /// <param name="band">The <c>bucketBetweenLevels</c> merge band (metres); &lt;= 0 groups ≡ frames (identity).</param>
        /// <param name="coneTolerance">Half-angle of the same-orientation normal cone (radians).</param>
        /// <param name="diagnostics">Optional sink for the group-count summary and near-miss lines.</param>
        public static List<LevelGroup> GroupFrames(
            IReadOnlyList<LevelFrame> frames,
            double band,
            double coneTolerance = DEFAULT_NormalConeTolerance,
            SolverDiagnostics diagnostics = null)
        {
            List<LevelGroup> groups = new List<LevelGroup>();
            if (frames == null || frames.Count == 0)
            {
                return groups;
            }

            // band <= 0: identity - one group per frame (default bucketBetweenLevels = 0 stays == the raw frames).
            if (band <= 0)
            {
                for (int i = 0; i < frames.Count; i++)
                {
                    LevelFrame frame = frames[i];
                    if (frame?.Normal == null)
                    {
                        continue;
                    }

                    groups.Add(new LevelGroup(frame, new List<int> { i }, new List<double> { frame.Elevation }, frame.CapIndices?.Count ?? 0));
                }

                groups = OrderGroups(groups);
                diagnostics?.Add(SolverStage.Snap, DiagnosticCode.AdoptedLevel, OcctDiagnosticSeverity.Info,
                    string.Format("LevelFrame grouping: {0} level frame(s) -> {1} level group(s) (bucketBetweenLevels={2:0.###} m, identity).", frames.Count, groups.Count, band));
                return groups;
            }

            // Deterministic seed order, independent of input order and of where the model stands: the dominant (largest-area) frame
            // seeds first (mirrors Cluster), ties - within a tolerance - broken by elevation, then by the distance of the frame
            // origin from the frames' mean origin, then index (SAM-BIM/SAM_OCCT#93).
            List<int> valid = Enumerable.Range(0, frames.Count).Where(i => frames[i]?.Normal != null).ToList();
            Point3D reference = TieBreak.WeightedCentroid(valid.Select(i => (frames[i].Origin, 1.0)));
            List<int> ordered = TieBreak.Order(valid, new[]
            {
                new TieBreak.RankKey<int>(i => frames[i].DominantArea, true, TieBreak.AreaTolerance),
                new TieBreak.RankKey<int>(i => TieBreak.RelativeElevation(frames[i].Normal, frames[i].Origin, reference), false, TieBreak.LengthTolerance),
                new TieBreak.RankKey<int>(i => TieBreak.Distance(frames[i].Origin, reference), true, TieBreak.LengthTolerance),
            }, i => i);

            double minDot = System.Math.Cos(coneTolerance);
            HashSet<int> assigned = new HashSet<int>();

            foreach (int seedIndex in ordered)
            {
                if (assigned.Contains(seedIndex))
                {
                    continue;
                }

                LevelFrame seed = frames[seedIndex];
                assigned.Add(seedIndex);

                List<int> members = new List<int> { seedIndex };
                List<double> memberElevations = new List<double> { seed.Elevation };
                int capCount = seed.CapIndices?.Count ?? 0;

                // Same orientation (parallel/anti-parallel within the cone) as the seed datum, and a perpendicular offset of the
                // candidate frame's datum from the SEED datum (measured against the seed only - non-transitive) within the band =>
                // the same storey datum. Measured between the authored skins: a slab collapsed onto its midplane is no farther
                // away for it.
                List<int> near = ordered.Where(i => !assigned.Contains(i)
                    && System.Math.Abs(seed.Normal.DotProduct(frames[i].Normal)) >= minDot
                    && SkinDistance(seed, frames[i]) <= band).ToList();

                // Only one skin of a slab can be the storey datum. Levels that reach it through opposite skins are farther apart
                // from each other than either is from the slab: they are separate levels, and none of them joins it.
                List<int> throughSkin = near.Where(i => System.Math.Abs(seed.SignedElevation(frames[i].Origin)) > band).ToList();
                if (throughSkin.Select(i => seed.SignedElevation(frames[i].Origin) > 0).Distinct().Count() > 1)
                {
                    near = near.Except(throughSkin).ToList();
                }

                foreach (int otherIndex in near)
                {
                    LevelFrame other = frames[otherIndex];
                    assigned.Add(otherIndex);
                    members.Add(otherIndex);
                    memberElevations.Add(other.Elevation);
                    capCount += other.CapIndices?.Count ?? 0;
                }

                members.Sort();
                groups.Add(new LevelGroup(seed, members, memberElevations, capCount));
            }

            groups = OrderGroups(groups);

            diagnostics?.Add(SolverStage.Snap, DiagnosticCode.AdoptedLevel, OcctDiagnosticSeverity.Info,
                string.Format("LevelFrame grouping: {0} level frame(s) -> {1} level group(s) (bucketBetweenLevels={2:0.###} m).", frames.Count, groups.Count, band));

            EmitNearMissDiagnostics(frames, groups, band, minDot, diagnostics);
            EmitOverMergeDiagnostics(groups, diagnostics);

            return groups;
        }

        /// <summary>
        /// Perpendicular distance (metres) between two parallel datums, measured between the nearest authored skins of the
        /// slabs on them (<see cref="HalfThickness"/>); the plain datum distance when neither is a collapsed slab.
        /// </summary>
        private static double SkinDistance(LevelFrame seed, LevelFrame other)
        {
            return System.Math.Max(0, System.Math.Abs(seed.SignedElevation(other.Origin)) - seed.HalfThickness - other.HalfThickness);
        }

        /// <summary>
        /// Sets <see cref="HalfThickness"/> of each frame from the caps it was clustered from: the thickest collapsed slab
        /// lying on the frame's datum. A cap merely near the datum does not count.
        /// </summary>
        internal static void AssignHalfThickness(IReadOnlyList<LevelFrame> frames, IReadOnlyList<SnappedPanel> caps, double tolerance)
        {
            foreach (LevelFrame frame in frames)
            {
                frame.HalfThickness = frame.CapIndices
                    .Select(i => caps[i])
                    .Where(x => x.CollapsedHalfThickness > 0 && System.Math.Abs(frame.SignedElevation(x.Plane.Origin)) <= tolerance)
                    .Select(x => x.CollapsedHalfThickness)
                    .DefaultIfEmpty(0)
                    .Max();
            }
        }

        /// <summary>Spread (m) above which a <see cref="LevelGroup"/>'s member frames are wide enough apart that
        /// <c>bucketBetweenLevels</c> may be eating a genuine split-level landing rather than merging a single
        /// physical floor's slab-skin datums (docs plan §5 risk #3). The fixture's intended merge (0.196 m) sits
        /// comfortably below this; a band pushed to merge frames 0.25 m or more apart gets a Clean-side warning,
        /// never a rejection.</summary>
        public const double OverMergeSpreadWarning = 0.25;

        /// <summary>Emits a <see cref="DiagnosticCode.LevelGroupOverMerge"/> warning for every multi-frame group
        /// whose <see cref="LevelGroup.Spread"/> is at or above <see cref="OverMergeSpreadWarning"/> - visibility
        /// on a wide merge, never a block.</summary>
        private static void EmitOverMergeDiagnostics(List<LevelGroup> groups, SolverDiagnostics diagnostics)
        {
            if (diagnostics == null)
            {
                return;
            }

            for (int g = 0; g < groups.Count; g++)
            {
                LevelGroup group = groups[g];
                if (group.FrameIndices.Count < 2 || group.Spread < OverMergeSpreadWarning)
                {
                    continue;
                }

                diagnostics.Add(SolverStage.Snap, DiagnosticCode.LevelGroupOverMerge, OcctDiagnosticSeverity.Warning,
                    string.Format(CultureInfo.InvariantCulture,
                        "group {0}: member frames span {1:0.000} m (>= {2:0.000} m) - this may be merging a genuine split-level landing rather than one floor's slab-skin noise; review bucketBetweenLevels.",
                        g, group.Spread, OverMergeSpreadWarning),
                    point3Ds: new List<Point3D> { group.Origin }, toleranceUsed: group.Spread);
            }
        }

        /// <summary>Upper bound on the number of <see cref="DiagnosticCode.LevelBandNearMiss"/> lines
        /// <see cref="GroupFrames"/> emits per call (docs plan §4.5), so a pathological model cannot flood the
        /// report.</summary>
        public const int NearMissDiagnosticCap = 20;

        /// <summary>Emits a <see cref="DiagnosticCode.LevelBandNearMiss"/> line for each frame whose datum sits
        /// just OUTSIDE a group datum's band (<c>band &lt; d &lt;= 2×band</c>) - it did not merge but nearly did -
        /// stating the exact <c>bucketBetweenLevels</c> value that would merge it. Capped at
        /// <see cref="NearMissDiagnosticCap"/>.</summary>
        private static void EmitNearMissDiagnostics(IReadOnlyList<LevelFrame> frames, List<LevelGroup> groups, double band, double minDot, SolverDiagnostics diagnostics)
        {
            if (diagnostics == null || band <= 0)
            {
                return;
            }

            int emitted = 0;
            for (int g = 0; g < groups.Count && emitted < NearMissDiagnosticCap; g++)
            {
                LevelGroup group = groups[g];
                for (int f = 0; f < frames.Count && emitted < NearMissDiagnosticCap; f++)
                {
                    LevelFrame frame = frames[f];
                    if (frame?.Normal == null || (group.FrameIndices != null && group.FrameIndices.Contains(f)))
                    {
                        continue; // a member of this group, or an unusable frame
                    }

                    if (System.Math.Abs(group.Normal.DotProduct(frame.Normal)) < minDot)
                    {
                        continue; // different orientation - not a candidate for this datum at all
                    }

                    double datumDistance = System.Math.Abs(group.Plane.Distance(frame.Origin));
                    double distance = System.Math.Max(0, datumDistance - group.HalfThickness - frame.HalfThickness);
                    if (distance <= band)
                    {
                        distance = datumDistance; // reached only through a skin and not merged (see above)
                    }

                    if (distance <= band || distance > 2.0 * band)
                    {
                        continue; // merged already, or too far to be a near-miss
                    }

                    diagnostics.Add(SolverStage.Snap, DiagnosticCode.LevelBandNearMiss, OcctDiagnosticSeverity.Info,
                        string.Format(CultureInfo.InvariantCulture,
                            "cap {0:0.000} m from group {1} datum (band {2:0.000}) - excluded; raise bucketBetweenLevels to >= {0:0.000} to merge.",
                            distance, g, band),
                        point3Ds: new List<Point3D> { frame.Origin }, toleranceUsed: band);
                    emitted++;
                }
            }
        }

        /// <summary>
        /// Assigns a single cap face to the level frame it belongs to and returns that frame's index in
        /// <paramref name="frames"/>, or -1 when no frame matches (the caller may then seed a new frame). A cap
        /// matches a frame when it is parallel within <paramref name="coneTolerance"/> and its centroid is
        /// within <paramref name="elevationBand"/> of the datum. When a cap matches more than one frame (its
        /// centroid falls in the band of two nearby datums) the assignment is ambiguous: it is resolved
        /// deterministically to the nearest datum (ties broken toward the wider frame - more member caps, then
        /// larger dominant area, then lower index) and an <see cref="DiagnosticCode.AmbiguousLevelFrame"/>
        /// warning records the choice - never silent (docs plan §E Phase 6, "ambiguous level membership →
        /// diagnostic + widest-frame fallback").
        /// </summary>
        public static int AssignCapToFrame(
            Face3D cap,
            IReadOnlyList<LevelFrame> frames,
            double coneTolerance = DEFAULT_NormalConeTolerance,
            double elevationBand = DEFAULT_ElevationBand,
            SolverDiagnostics diagnostics = null)
        {
            if (frames == null || frames.Count == 0)
            {
                return -1;
            }

            Plane plane = cap?.GetPlane();
            Point3D centroid = TieBreak.Centroid(cap);
            if (plane == null || centroid == null)
            {
                return -1;
            }

            Vector3D normal = plane.Normal.Unit;
            double minDot = System.Math.Cos(coneTolerance);

            int matchCount = 0;
            int best = -1;
            double bestDistance = double.MaxValue;
            int bestMembers = -1;
            double bestArea = double.MinValue;

            for (int i = 0; i < frames.Count; i++)
            {
                LevelFrame frame = frames[i];
                if (frame?.Normal == null)
                {
                    continue;
                }

                if (System.Math.Abs(normal.DotProduct(frame.Normal)) < minDot)
                {
                    continue;
                }

                double distance = System.Math.Abs(frame.SignedElevation(centroid));
                if (distance > elevationBand)
                {
                    continue;
                }

                matchCount++;

                // Nearest datum wins; ties break toward the wider (dominant) frame, then the lower index -
                // deterministic, and the "widest-frame fallback" the plan calls for.
                bool better = best < 0
                    || distance < bestDistance - Core.Tolerance.Distance
                    || (System.Math.Abs(distance - bestDistance) <= Core.Tolerance.Distance
                        && (frame.CapIndices.Count > bestMembers
                            || (frame.CapIndices.Count == bestMembers && frame.DominantArea > bestArea)));
                if (better)
                {
                    best = i;
                    bestDistance = distance;
                    bestMembers = frame.CapIndices.Count;
                    bestArea = frame.DominantArea;
                }
            }

            if (matchCount > 1 && diagnostics != null)
            {
                diagnostics.Add(SolverStage.Snap, DiagnosticCode.AmbiguousLevelFrame, OcctDiagnosticSeverity.Warning,
                    string.Format("Cap lies within the elevation band of {0} level frames; assigned to frame {1} (nearest datum).", matchCount, best),
                    point3Ds: new List<Point3D> { centroid }, face3D: cap, toleranceUsed: elevationBand);
            }

            return best;
        }

        /// <summary>
        /// Assigns a wall (a vertical, non-cap face) to the one or more level frames it spans - every frame
        /// whose datum lies between the wall's lowest and highest points (± <paramref name="elevationBand"/>),
        /// measured in that frame. A storey-height wall reaches both the floor datum below and the ceiling
        /// datum above; a wall passing a mid-level landing reaches that datum too. Returns the matching frame
        /// indices ascending. When a wall spans no datum at all (a floating fragment) it is resolved to the
        /// nearest frame by its centroid and an <see cref="DiagnosticCode.AmbiguousLevelFrame"/> warning
        /// records the fallback - never silent.
        /// </summary>
        public static IReadOnlyList<int> AssignWallToFrames(
            Face3D wall,
            IReadOnlyList<LevelFrame> frames,
            double elevationBand = DEFAULT_ElevationBand,
            SolverDiagnostics diagnostics = null)
        {
            List<int> result = new List<int>();
            if (wall == null || frames == null || frames.Count == 0)
            {
                return result;
            }

            List<Point3D> points = (wall.GetExternalEdge3D() as ISegmentable3D)?.GetPoints();
            if (points == null || points.Count == 0)
            {
                return result;
            }

            for (int i = 0; i < frames.Count; i++)
            {
                LevelFrame frame = frames[i];
                if (frame?.Normal == null)
                {
                    continue;
                }

                double minElevation = double.MaxValue;
                double maxElevation = double.MinValue;
                foreach (Point3D point in points)
                {
                    double elevation = frame.SignedElevation(point);
                    if (elevation < minElevation)
                    {
                        minElevation = elevation;
                    }

                    if (elevation > maxElevation)
                    {
                        maxElevation = elevation;
                    }
                }

                // The wall spans this datum when its [min, max] elevation interval straddles 0 (within band):
                // the datum plane passes between the wall's foot and top.
                if (minElevation <= elevationBand && maxElevation >= -elevationBand)
                {
                    result.Add(i);
                }
            }

            if (result.Count == 0)
            {
                // No datum falls within the wall's span: a floating fragment. Fall back to the nearest frame
                // by the wall centroid, and record the ambiguity - never drop the wall silently.
                Point3D centroid = TieBreak.Centroid(wall);
                int nearest = -1;
                double nearestDistance = double.MaxValue;
                if (centroid != null)
                {
                    for (int i = 0; i < frames.Count; i++)
                    {
                        LevelFrame frame = frames[i];
                        if (frame?.Normal == null)
                        {
                            continue;
                        }

                        double distance = System.Math.Abs(frame.SignedElevation(centroid));
                        if (distance < nearestDistance)
                        {
                            nearestDistance = distance;
                            nearest = i;
                        }
                    }
                }

                if (nearest >= 0)
                {
                    result.Add(nearest);
                    diagnostics?.Add(SolverStage.Snap, DiagnosticCode.AmbiguousLevelFrame, OcctDiagnosticSeverity.Warning,
                        string.Format("Wall spans no level frame's datum; assigned to nearest frame {0}.", nearest),
                        face3D: wall, toleranceUsed: elevationBand);
                }
            }

            return result;
        }

        /// <summary>
        /// Classifies <paramref name="face"/> as a <see cref="FaceRole.Wall"/> or <see cref="FaceRole.Cap"/>
        /// against the most relevant level frame, and reports which frame via <paramref name="frameIndex"/>.
        /// The relevant frame is the one the face geometrically belongs to: the datum a cap sits on
        /// (<see cref="AssignCapToFrame"/>), else a datum a wall spans (<see cref="AssignWallToFrames"/>), else
        /// the nearest datum by centroid; the binary wall/cap decision (<see cref="IsWall(Face3D, double)"/>)
        /// is then made <em>in that frame</em>. When no frames exist the classification falls back to the
        /// world-Z test (the pre-Phase-6 behaviour), so a single-frame / no-frame model is unchanged. A
        /// diagnostic naming the frame is emitted only when the chosen frame is meaningfully tilted (where the
        /// frame-aware answer can differ from world Z) - "diagnostics identify the frame used where useful".
        /// </summary>
        public static FaceRole ClassifyFace(
            Face3D face,
            IReadOnlyList<LevelFrame> frames,
            out int frameIndex,
            double verticalAngleTolerance = DEFAULT_VerticalAngleTolerance,
            SolverDiagnostics diagnostics = null,
            double elevationBand = DEFAULT_ElevationBand)
        {
            frameIndex = -1;
            Plane plane = face?.GetPlane();
            if (plane == null)
            {
                return FaceRole.Cap; // undefined input: default to the non-wall role (never extended as a wall)
            }

            if (frames == null || frames.Count == 0)
            {
                return WorldZClassification(plane, verticalAngleTolerance); // fallback: no frames -> world Z
            }

            // A cap sits on (and parallel to) a datum; AssignCapToFrame naturally rejects a wall (whose normal
            // is perpendicular to every datum, failing the parallel cone). The elevationBand is forwarded (P2,
            // docs plan §4.2) so a cap up to bucketBetweenLevels from a merged group datum is still claimed by
            // that datum rather than falling to the nearest-datum ambiguity fallback.
            int capFrame = AssignCapToFrame(face, frames, DEFAULT_NormalConeTolerance, elevationBand, diagnostics);
            if (capFrame >= 0)
            {
                frameIndex = capFrame;
                return RoleInFrame(frames[capFrame], face, verticalAngleTolerance, diagnostics);
            }

            // Otherwise a wall spans one or more datums (its foot-to-top range straddles them).
            IReadOnlyList<int> spanned = AssignWallToFrames(face, frames, elevationBand, diagnostics);
            if (spanned.Count > 0)
            {
                frameIndex = spanned[0];
                return RoleInFrame(frames[spanned[0]], face, verticalAngleTolerance, diagnostics);
            }

            // Neither cleanly a cap nor a spanning wall: use the nearest datum's up-axis.
            int nearest = NearestFrameByCentroid(face, frames);
            if (nearest >= 0)
            {
                frameIndex = nearest;
                return RoleInFrame(frames[nearest], face, verticalAngleTolerance, diagnostics);
            }

            return WorldZClassification(plane, verticalAngleTolerance);
        }

        /// <summary>The binary wall/cap decision for <paramref name="face"/> in <paramref name="frame"/>, with
        /// an Info diagnostic naming the frame when it is meaningfully tilted (so the frame-aware result can
        /// differ from world Z) - flat frames stay quiet.</summary>
        private static FaceRole RoleInFrame(LevelFrame frame, Face3D face, double verticalAngleTolerance, SolverDiagnostics diagnostics)
        {
            FaceRole role = frame.IsWall(face, verticalAngleTolerance) ? FaceRole.Wall : FaceRole.Cap;
            if (diagnostics != null && frame.TiltAngle > Core.Tolerance.Angle)
            {
                diagnostics.Add(SolverStage.Snap, DiagnosticCode.AdoptedLevel, OcctDiagnosticSeverity.Info,
                    string.Format("LevelFrame: classified face as {0} in a tilted level frame (tilt {1:0.#}°) - frame-aware, not world-Z.",
                        role, frame.TiltAngle * (180.0 / System.Math.PI)),
                    face3D: face);
            }

            return role;
        }

        /// <summary>Index of the frame whose datum is nearest <paramref name="face"/>'s centroid (perpendicular
        /// offset), or -1 when the centroid or every frame is unusable - the last-resort frame pick.</summary>
        private static int NearestFrameByCentroid(Face3D face, IReadOnlyList<LevelFrame> frames)
        {
            Point3D centroid = TieBreak.Centroid(face);
            if (centroid == null)
            {
                return -1;
            }

            int best = -1;
            double bestDistance = double.MaxValue;
            for (int i = 0; i < frames.Count; i++)
            {
                LevelFrame frame = frames[i];
                if (frame?.Normal == null)
                {
                    continue;
                }

                double distance = System.Math.Abs(frame.SignedElevation(centroid));
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = i;
                }
            }

            return best;
        }

        /// <summary>
        /// The rotation that brings the levels of a tilted model back to horizontal (<see cref="ModelUp"/> onto world Z), or null
        /// when they already are.
        /// </summary>
        internal static Transform3D Upright(IEnumerable<Face3D> face3Ds)
        {
            return Upright(ModelUp(face3Ds));
        }

        /// <summary>The rotation, about the world origin and without turning the plan, that brings <paramref name="up"/> onto world
        /// Z. Null for a null direction.</summary>
        internal static Transform3D Upright(Vector3D up)
        {
            if (up == null)
            {
                return null;
            }

            Vector3D axisY = up.CrossProduct(new Vector3D(1, 0, 0)).Unit;
            return Transform3D.GetPlaneToPlane(new Plane(Point3D.Zero, axisY.CrossProduct(up).Unit, axisY), Plane.WorldXY);
        }

        /// <summary>
        /// The up direction of a tilted model: a direction shared by its caps, within <paramref name="toleranceAngle"/>, to which its
        /// walls stand upright. Of the directions the walls fit equally, the one with the largest cap area is taken. World Z is kept when
        /// the walls fit it as well: a roof over a room, larger than the floor below it, does not tilt the model, and neither does a ramp.
        /// Null when the direction is world Z, or when no face is a cap. Without walls the cap area alone decides.
        /// </summary>
        internal static Vector3D ModelUp(IEnumerable<Face3D> face3Ds, double verticalAngleTolerance = 20 * System.Math.PI / 180, double toleranceAngle = 0.0349066)
        {
            List<(Vector3D Normal, double Area)> caps = new List<(Vector3D, double)>(), walls = new List<(Vector3D, double)>();
            foreach (Face3D face3D in face3Ds ?? Enumerable.Empty<Face3D>())
            {
                Vector3D normal = face3D?.GetPlane()?.Normal?.Unit;
                if (normal != null && System.Math.Abs(normal.Z) >= System.Math.Cos(verticalAngleTolerance))
                {
                    caps.Add((normal.Z < 0 ? normal.GetNegated() : normal, face3D.GetArea()));
                }
                else if (normal != null && System.Math.Abs(normal.Z) <= System.Math.Sin(verticalAngleTolerance) + toleranceUpright)
                {
                    walls.Add((normal, face3D.GetArea()));
                }
            }

            if (caps.Count == 0)
            {
                return null;
            }

            // The lean of the walls against a direction, by area: 0 when every wall stands upright to it.
            double wallArea = walls.Sum(x => x.Area);
            double Lean(Vector3D up) => wallArea <= 0 ? 0 : walls.Sum(x => x.Area * System.Math.Abs(x.Normal.DotProduct(up))) / wallArea;

            // Each cap proposes the mean of the caps near it and, for a floor beside an almost level roof, the direction it has itself.
            List<(Vector3D Up, double Area, double Lean, int Index)> directions = new List<(Vector3D, double, double, int)>();
            for (int i = 0; i < caps.Count; i++)
            {
                double area = 0;
                foreach (double angle in new[] { toleranceAngle, toleranceLean })
                {
                    // |a - b| instead of the cosine, which cannot tell small angles apart
                    double chord = 2 * System.Math.Sin(0.5 * angle);
                    List<(Vector3D Normal, double Area)> level = caps.FindAll(x => (x.Normal - caps[i].Normal).Length <= chord);
                    Vector3D mean = new Vector3D(level.Sum(x => x.Area * x.Normal.X), level.Sum(x => x.Area * x.Normal.Y), level.Sum(x => x.Area * x.Normal.Z)).Unit;
                    area = System.Math.Max(area, level.Sum(x => x.Area));
                    directions.Add((mean, area, Lean(mean), directions.Count));
                }
            }

            // Ties go to the direction nearest world Z, then to the mean of more caps.
            (Vector3D Up, double Area, double Lean, int Index) best = TieBreak.Order(directions, new[]
            {
                new TieBreak.RankKey<(Vector3D Up, double Area, double Lean, int Index)>(x => x.Lean, false, toleranceLean),
                new TieBreak.RankKey<(Vector3D Up, double Area, double Lean, int Index)>(x => x.Area, true, TieBreak.AreaTolerance),
                new TieBreak.RankKey<(Vector3D Up, double Area, double Lean, int Index)>(x => x.Index % 2, false, 0.5),
                new TieBreak.RankKey<(Vector3D Up, double Area, double Lean, int Index)>(x => x.Up.Z, true, TieBreak.LengthTolerance),
            }, x => x.Index)[0];

            bool upright = walls.Count != 0 && Lean(Vector3D.WorldZ) <= best.Lean + toleranceUpright;
            return upright || best.Up.CrossProduct(Vector3D.WorldZ).Length <= toleranceUpright ? null : best.Up;
        }

        /// <summary>
        /// As <see cref="ModelUp(IEnumerable{Face3D}, double, double)"/>, for a model tilted further than
        /// <paramref name="verticalAngleTolerance"/>, whose caps cannot be told from its walls by world Z: they are told apart by
        /// <paramref name="reference"/>, the floor direction of the caller. Null when the other faces stand upright to world Z as well as
        /// to that direction: a steep ramp does not tilt the model.
        /// </summary>
        internal static Vector3D ModelUp(IEnumerable<Face3D> face3Ds, Vector3D reference, double verticalAngleTolerance = 20 * System.Math.PI / 180)
        {
            List<Face3D> faces = face3Ds?.Where(x => x?.GetPlane()?.Normal != null).ToList() ?? new List<Face3D>();
            Vector3D up = reference == null || reference.Length <= toleranceUpright ? null : reference.Unit;
            if (up != null && up.Z < 0)
            {
                up = up.GetNegated();
            }

            if (up == null || up.Z >= System.Math.Cos(verticalAngleTolerance))
            {
                return ModelUp(faces, verticalAngleTolerance);
            }

            double Lean(Vector3D direction) => faces.Where(x => System.Math.Abs(x.GetPlane().Normal.Unit.DotProduct(up)) < System.Math.Cos(verticalAngleTolerance))
                .Sum(x => x.GetArea() * System.Math.Abs(x.GetPlane().Normal.Unit.DotProduct(direction)));
            if (Lean(Vector3D.WorldZ) <= Lean(up) + toleranceUpright)
            {
                return null;
            }

            Transform3D toUpright = Upright(up);
            Transform3D fromUpright = new Transform3D(toUpright);
            fromUpright.Inverse();
            return ModelUp(faces.Select(x => x.Transform(toUpright)), verticalAngleTolerance)?.Transform(fromUpright)?.Unit ?? up;
        }

        /// <summary>Difference in the lean of the walls (rad) below which two directions fit them equally: 0.3 mm over a storey.</summary>
        private const double toleranceLean = 1e-4;

        /// <summary>Tilt (rad) below which a model counts as upright: one tenth of a millimetre over a hundred metres.</summary>
        private const double toleranceUpright = 1e-6;

        /// <summary>The pre-Phase-6 world-Z wall/cap decision - the fallback when no level frames exist.</summary>
        private static FaceRole WorldZClassification(Plane plane, double verticalAngleTolerance)
        {
            bool wall = System.Math.Abs(plane.Normal.Unit.Z) <= System.Math.Sin(verticalAngleTolerance);
            return wall ? FaceRole.Wall : FaceRole.Cap;
        }

        /// <summary>Orders <paramref name="groups"/> by elevation along each group's own normal, measured from the mean of the group
        /// origins rather than from the world origin, so differently tilted groups keep their order when the model is translated
        /// (SAM-BIM/SAM_OCCT#93); then by distance of the group origin from that mean, then by the lowest frame index.</summary>
        private static List<LevelGroup> OrderGroups(List<LevelGroup> groups)
        {
            Point3D reference = TieBreak.WeightedCentroid(groups.Select(x => (x.Origin, 1.0)));
            return TieBreak.Order(groups, new[]
            {
                new TieBreak.RankKey<LevelGroup>(x => TieBreak.RelativeElevation(x.Normal, x.Origin, reference), false, TieBreak.LengthTolerance),
                new TieBreak.RankKey<LevelGroup>(x => TieBreak.Distance(x.Origin, reference), false, TieBreak.LengthTolerance),
            }, x => x.FrameIndices.Min());
        }

        /// <summary>An input cap's geometry, snapshotted once for <see cref="Cluster"/> (normal collapsed to
        /// the +Z hemisphere).</summary>
        private readonly struct Candidate
        {
            public int Index { get; }

            public Point3D Origin { get; }

            public Point3D Centroid { get; }

            public Vector3D Normal { get; }

            public double Area { get; }

            public double Elevation { get; }

            public Candidate(int index, Point3D origin, Point3D centroid, Vector3D normal, double area, double elevation)
            {
                Index = index;
                Origin = origin;
                Centroid = centroid;
                Normal = normal;
                Area = area;
                Elevation = elevation;
            }
        }
    }
}
