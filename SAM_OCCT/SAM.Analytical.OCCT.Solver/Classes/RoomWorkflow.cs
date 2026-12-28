// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors


using SAM.Analytical.Solver;
using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using M = System.Math;

namespace SAM.Analytical.OCCT.Solver
{
    public enum RoomMethod { Auto, RoomSkins, Standard, Prepared, Construction, Declared, Snapped }

    internal sealed class SkinDiagnostics : SolverDiagnostics
    {
        internal bool MissingEdgeSupport;
        /// <summary>Faces less than a tolerance apart were aligned, so a later rebuild must start from the same faces.</summary>
        internal bool SmallPiecesAligned;
    }

    /// <summary>Native operations behind <see cref="RoomWorkflow"/>. Unit tests substitute managed clusters
    /// so routing, retries and validation can be checked without OCCT.</summary>
    internal class RoomSolvers
    {
        internal static readonly RoomSolvers Native = new RoomSolvers();

        internal virtual AdjacencyCluster RoomSkins(List<Panel> panels, out SolverDiagnostics report) =>
            Create.RecoverRoomSkins(panels, out report);

        internal virtual AdjacencyCluster Declared(List<Panel> panels, out SolverDiagnostics report) =>
            Create.RecoverDeclaredPanels(panels, out report);

        internal virtual AdjacencyCluster Standard(List<Panel> panels, out string failure, List<string> warnings, bool reverseUnion = false)
        {
            failure = null;
            // Exercise the downstream solver in the opposite order too, even if both
            // input orders produced exactly the same deterministic projection groups.
            List<Face3D> Project(List<Face3D> faces, double tolerance)
            {
                var merged = global::SAM.Geometry.OCCT.Solver.SnapStage.UnionByPlane(faces, tolerance);
                if (reverseUnion) merged.Reverse();
                return merged;
            }
            const double minBucket = .4, thicknessFactor = .6;
            var solved = Modify.Solve3DCore(panels, out _, out _, out _, out var report,
                panels.Count <= RoomWorkflow.ReverseLimit ? new System.Func<List<Face3D>, double, List<Face3D>>(Project) : null,
                minBucketSize: minBucket, thicknessFactor: thicknessFactor, bucketBetweenLevels: .21, classifyCells: false);
            var cells = report?.ResolvedCellComplex;
            if (!reverseUnion) AddClosures(warnings, report?.DiagnosticRecords.Select(r => r.Text)); // the reverse check closes the same gaps
            if (!reverseUnion) AddDrawnVolumes(warnings, report?.Diagnostics);
            if (solved == null || cells == null || cells.Cells.Count == 0) return null;
            // Closed cells can represent only the lower part of a building in both orders.
            // Check the cleaned envelope along the same up direction used by Solve3D.
            if (!report.RawAdopted && report.Signature?.DroppedCount > 0 && report.CleanFace3Ds?.Count > 0)
            {
                var sources = report.Sources.ToList();
                var up = Modify.ResolveUp(sources);
                double reach = sources.Max(p => Modify.BucketSize(p, minBucket, thicknessFactor));
                if (!CoversHeight(report.CleanFace3Ds, cells.Faces.Select(f => f.Face3D), up, reach))
                {
                    failure = $"Incomplete vertical coverage. {report.Signature.DroppedCount} of {sources.Count} sources have no resolved face. Check missing storeys and boundaries.";
                    return null;
                }
            }
            CellComplexHandoff.StampSolveId(solved, cells.SolveId);
            cells = cells.WithPanelGuids(solved.Select(p => p.Guid));
            if (!CellComplexHandoff.TryDirectConsume(solved, cells, out var why))
            { failure = $"Cannot verify resolved panel ownership. {why}"; return null; }
            var cluster = global::SAM.Analytical.OCCT.Create.AdjacencyCluster(solved, cells, out List<string> _);
            if (cluster?.GetSpaces()?.Count != cells.Cells.Count)
            { failure = "Resolved cells and generated rooms differ."; return null; }
            return panels.Count <= RoomWorkflow.ReverseLimit
                ? RepairRoomVertices.TryRepair(cluster, cells, panels, warnings) : cluster;
        }

        internal static bool CoversHeight(IEnumerable<Face3D> clean, IEnumerable<Face3D> resolved, Vector3D up, double reach)
        {
            IEnumerable<double> Heights(IEnumerable<Face3D> faces) => faces
                .SelectMany(f => ((ISegmentable3D)f.GetExternalEdge3D()).GetPoints())
                .Select(p => p.X * up.X + p.Y * up.Y + p.Z * up.Z);
            var heights = Heights(resolved).ToList();
            if (heights.Count == 0) return false;
            double low = heights.Min() - reach - Tolerance.Distance;
            double high = heights.Max() + reach + Tolerance.Distance;
            return Heights(clean).All(z => z >= low && z <= high);
        }

        /// <summary>Adds the lines that report a closed floor or roof gap, each once: a real opening may be among them.</summary>
        internal static void AddClosures(List<string> warnings, IEnumerable<string> diagnostics)
        {
            foreach (string line in diagnostics ?? Enumerable.Empty<string>())
                if (CapOpenings.IsClosure(line) && !warnings.Contains(line)) warnings.Add(line);
        }

        /// <summary>Adds the warnings about drawn volumes that the solve lost or merged: the rooms that remain look complete.</summary>
        internal static void AddDrawnVolumes(List<string> warnings, SolverDiagnostics diagnostics)
        {
            foreach (var line in diagnostics?.All ?? Enumerable.Empty<SolverDiagnostic>())
                if (DrawnVolumeCheck.IsCode(line.Code) && line.Severity == Core.OCCT.OcctDiagnosticSeverity.Warning) warnings.Add(line.Message);
        }

        /// <param name="extend">Clean and extend before building. False builds the panels as supplied.</param>
        /// <param name="snap">Snap junctions at 0.30 m before cleaning. Used only with <paramref name="extend"/>.</param>
        internal virtual AdjacencyCluster Build(List<Panel> panels, bool extend, bool snap, List<string> warnings,
            out string failure, out SolverDiagnostics recovery)
        {
            failure = null;
            recovery = null;
            if (extend)
            {
                var snapped = snap ? panels.SnapToJunctions(new Diagnostics(DiagnosticDetail.Standard), .3) : panels;
                if (snapped == null || snapped.Count == 0) return null;
                var clean = Modify.Clean3D(snapped, out List<string> cleanDiagnostics, bucketBetweenLevels: .21);
                AddClosures(warnings, cleanDiagnostics);
                if (clean == null || clean.Count == 0) return null;
                panels = Modify.Extend3D(clean, out List<string> extendDiagnostics, fillMargin: .5, bucketBetweenLevels: .21,
                    inputAlreadyClean: true, directionalCapGrow: true);
                AddClosures(warnings, extendDiagnostics);
                if (panels == null || panels.Count == 0) return null;
                warnings.Add($"Construction used {(snap ? "0.30 m junction snap" : "original junctions")} and 0.50 m extension margin. Review joints and {panels.Count} extended panels.");
            }
            var options = new OcctBuildOptions { Tolerance = Tolerance.Distance, FuzzyTolerance = Tolerance.MacroDistance,
                AvoidInternalShapes = false, SewBeforeBuild = true, SewingTolerance = .01, ValidateSewCoverage = true };
            var cluster = global::SAM.Analytical.OCCT.Create.AdjacencyCluster(new List<Space>(), panels, out var result, new Log(), options);
            using (result)
            {
                if (result?.Success != true || cluster?.GetSpaces()?.Count != result.Cells.Count) return null;
                if (panels.Count(p => p.PanelType == PanelType.Air) > cluster.GetPanels().Count(p => p.PanelType == PanelType.Air))
                { failure = "Air partitions were lost. Check prepared boundaries."; return null; }
                recovery = new SolverDiagnostics();
                var verified = Create.EnsureInteriorLocations(cluster, recovery);
                if (verified != null && recovery.All.Count > 0)
                    warnings.Add($"Replaced {recovery.All.Count} boundary locations with verified interior points.");
                return verified;
            }
        }
    }

    /// <summary>One building in metres. Only validated geometry is published.
    /// No source files are edited. Gap trials are applied only when requested and only to panel copies.</summary>
    public sealed partial class RoomWorkflow
    {
        public RoomMethod Method { get; private set; }
        public AdjacencyCluster Cluster { get; private set; }
        public int RoomCount { get; private set; }
        public int SharedWalls { get; private set; }
        public string Reason { get; private set; }
        public string Failure { get; private set; }
        public SolverDiagnostics Recovery { get; private set; }
        private readonly List<string> warnings = new List<string>();
        public IReadOnlyList<string> Warnings => warnings;
        internal const int ReverseLimit = 500;

        private const string StampHint = " Solver settings do not prove the boundaries were extended: Clean3D output carries them too. " +
            "For unextended boundaries choose Construction (4), Snapped (6) or Standard (2).";

        private const string Unverified = " Room identity, volumes, topology and joint intent were not verified. " +
            "Inspect each trial joint and shaft: a deliberate joint or shaft must stay open.";

        private readonly RoomSolvers solvers;
        private bool openShell;
        private int sharedPanels;

        // Routing state, decided once from the original input before any trial stamp. Only a routed input
        // may be retried with gap trials: a refusal before routing completes is never retried.
        private bool routed, auto, stampedAuto, localBucket;
        // Fallback warnings that explain the resolved method. A gap-trial retry carries them forward.
        private readonly List<string> provenance = new List<string>();

        private RoomWorkflow(RoomSolvers solvers) { this.solvers = solvers; }

        public static RoomWorkflow Solve(IEnumerable<Panel> panels, RoomMethod method = RoomMethod.Auto, int expectedRooms = 0) =>
            Solve(panels, method, expectedRooms, false, RoomSolvers.Native);

        /// <summary>As Solve. With closeTrialGaps and an input that passed the input and routing checks, every supported
        /// ReviewRoomSkinGaps trial is applied as a bucket stamp on panel copies and the rooms are solved again with the
        /// resolved method, its Auto provenance and its guards. A passing original is replaced only if the retry passes
        /// with the same room count and more shared walls. A failed original is replaced if the retry passes.
        /// Input, preparation and routing refusals are never retried. Only counts are compared: room identity,
        /// volumes, topology and joint intent are not verified.</summary>
        public static RoomWorkflow Solve(IEnumerable<Panel> panels, RoomMethod method, int expectedRooms, bool closeTrialGaps) =>
            Solve(panels, method, expectedRooms, closeTrialGaps, RoomSolvers.Native);

        internal static RoomWorkflow Solve(IEnumerable<Panel> panels, RoomMethod method, int expectedRooms, RoomSolvers solvers) =>
            Solve(panels, method, expectedRooms, false, solvers);

        internal static RoomWorkflow Solve(IEnumerable<Panel> panels, RoomMethod method, int expectedRooms, bool closeTrialGaps, RoomSolvers solvers)
        {
            var input = panels?.ToList();
            return SolveCore(ref input, method, expectedRooms, closeTrialGaps, solvers);
        }

        private static RoomWorkflow SolveCore(ref List<Panel> input, RoomMethod method, int expectedRooms, bool closeTrialGaps, RoomSolvers solvers)
        {
            var result = new RoomWorkflow(solvers ?? RoomSolvers.Native) { Method = method };
            if (result.Route(input, expectedRooms)) result.Execute(input, expectedRooms, true);
            return closeTrialGaps ? result.CloseTrialGaps(ref input, expectedRooms) : result;
        }

        // Geometry cannot tell a missing partition from a deliberate joint. Keep a trial result only when it adds
        // shared walls at the same room count, or when the routed original failed and the retry passes.
        private RoomWorkflow CloseTrialGaps(ref List<Panel> input, int expected)
        {
            if (!routed)
            {
                warnings.Add("Gap closing not attempted. The input was refused before solving. " +
                    "Bucket trials cannot resolve an input, preparation or routing refusal.");
                return this;
            }
            RoomSkinGapReview review;
            try { review = RoomSkinGapReview.CloseTrials(input); }
            catch (ArgumentException e) { warnings.Add($"Gap closing not attempted: {e.Message}"); return this; }
            string refused = review.RefusedTrials.Count == 0 ? "" : $" Left open: {string.Join(" ", review.RefusedTrials)}";
            if (!review.Complete)
            {
                warnings.Add($"Gap closing not attempted. Screening incomplete: {review.ScreeningMessage} No trials applied. " +
                    "An incomplete screen is not evidence that no gaps exist.");
                return this;
            }
            if (review.AppliedCount == 0)
            {
                warnings.Add((review.Pairs.Count == 0 ? $"Gap closing: complete scan, no candidate gaps. {review.ScreeningMessage}" :
                    $"Gap closing: complete scan, none of {review.Pairs.Count} candidate pairs applied. {review.ApplicationMessage}") + refused);
                return this;
            }
            string applied = FormattableString.Invariant(
                $"Applied {review.AppliedCount} bucket trial{(review.AppliedCount == 1 ? "" : "s")} up to {review.LargestApplied:0.###} m on panel copies");
            var prepared = review.PreparedPanels.ToList();
            var closed = Retry(prepared, expected);

            if (closed.Cluster != null && Cluster == null)
            {
                closed.warnings.Insert(0, $"{applied} and solved again with {closed.Method}. The original solve failed: {Failure} " +
                    $"The trial solve passed{(expected > 0 ? $" with the expected {expected} rooms" : "")}. No passing original to compare." +
                    Unverified + refused);
                input = prepared;
                return closed;
            }
            if (closed.Cluster != null && closed.RoomCount == RoomCount && closed.SharedWalls > SharedWalls)
            {
                closed.warnings.Insert(0, $"{applied} and solved again with {closed.Method}. Room count compared: {RoomCount} before and after. " +
                    $"Shared walls {SharedWalls} to {closed.SharedWalls}." + Unverified + refused);
                input = prepared;
                return closed;
            }
            string why = closed.Cluster == null ? closed.Failure :
                closed.RoomCount != RoomCount ? $"{closed.RoomCount} rooms instead of {RoomCount}." :
                $"Shared walls {closed.SharedWalls}, not more than {SharedWalls}.";
            warnings.Add($"Kept the original result. {applied} with {closed.Method} did not improve it: {why}" + refused);
            return this;
        }

        // A comparable retry: the resolved method, its provenance and guards, with no re-routing or further fallback.
        // Routing flags come from the original input, so trial stamps cannot reclassify the source.
        private RoomWorkflow Retry(List<Panel> panels, int expected)
        {
            var retry = new RoomWorkflow(solvers) { Method = Method, Reason = Reason, routed = true,
                auto = auto, stampedAuto = stampedAuto, localBucket = localBucket };
            retry.provenance.AddRange(provenance);
            retry.warnings.AddRange(provenance);
            retry.Execute(panels, expected, false);
            return retry;
        }

        private static List<Panel> Copy(IEnumerable<Panel> panels) => panels.Select(p => global::SAM.Analytical.Create.Panel(p)).ToList();

        private static string Refusal(SolverDiagnostics report) => report?.All.LastOrDefault()?.Message ?? "No reason was reported.";

        private void Note(string warning) { warnings.Add(warning); provenance.Add(warning); }

        /// <summary>Checks the original input and selects the method. False leaves the refusal in Failure.</summary>
        private bool Route(List<Panel> input, int expected)
        {
            if (!Enum.IsDefined(typeof(RoomMethod), Method) || expected < 0)
            { Failure = "Choose workflow 0 to 6 and a non-negative expected room count."; return false; }
            if (input == null || input.Count < 4)
            { Failure = "Connect at least four boundary panels from one building."; return false; }

            var ids = new HashSet<Guid>();
            int declared = 0, physical = 0, stamped = 0, solid = 0;
            bool preparedTypes = true, openings = false;
            foreach (var p in input)
            {
                var face = p?.GetFace3D();
                if (face == null || !face.IsValid() || !(face.GetExternalEdge3D() is Polygon3D) ||
                    p.PanelType == PanelType.Shade || p.PanelType == PanelType.Undefined)
                { Failure = "Supply valid polygonal building boundaries. Separate shades and classify undefined panels."; return false; }
                if (p.Guid == Guid.Empty || !ids.Add(p.Guid))
                { Failure = $"Missing or duplicate panel ID {p.Guid}. Check the source list."; return false; }
                if (p.Apertures?.Count > 0)
                { Failure = "Apertures require a separate transfer workflow. Supply boundaries before adding windows."; return false; }
                if (p.GetParameterSets()?.Any(s => s != null && s.Contains("SurfacePosition")) == true) declared++;
                if (face.GetInternalEdge3Ds()?.Count > 0 || p.PanelType == PanelType.Air) openings = true;
                if (p.PanelType == PanelType.Air) continue;
                solid++;
                preparedTypes &= p.PanelType == PanelType.Wall || p.PanelType == PanelType.Floor;
                if (p.TryGetValue(PanelSourceParameter.PhysicalThickness, out double t) && t > 0 && !double.IsInfinity(t)) physical++;
                if (p.TryGetValue(SolverParameter.BucketSize, out double bucket) && bucket > 0 && !double.IsInfinity(bucket))
                {
                    localBucket = true;
                    if (p.TryGetValue(SolverParameter.Weight, out double _) &&
                        p.TryGetValue(SolverParameter.MaxExtend, out double _)) stamped++;
                }
            }

            auto = Method == RoomMethod.Auto;
            // Clean3D, Extend3D and Solve3D outputs carry complete solver settings, and SolverProperties stamps
            // room-skin inputs with the same settings. Stamps alone cannot tell prepared boundaries from skins.
            if (auto)
            {
                if (declared > 0) Select(RoomMethod.Declared, "Source panels declare surface positions.");
                else if (solid > 0 && stamped == solid && preparedTypes)
                {
                    stampedAuto = true;
                    if (openings) Select(RoomMethod.Prepared, "Stamped wall and floor boundaries with Air or internal loops. Treated as prepared boundaries.");
                    else Select(RoomMethod.RoomSkins, "Stamped wall and floor boundaries. Checking separate room skins before prepared boundaries.");
                }
                else if (physical == input.Count && !openings && !localBucket)
                    Select(RoomMethod.Construction, "All panels carry physical element thickness.");
                else if (openings || physical > 0)
                { Failure = "Ambiguous preparation stage. Check holes, Air and physical sources. Choose Prepared only for finished boundaries."; return false; }
                else Select(RoomMethod.RoomSkins, "Check polygonal boundaries for closed individual rooms.");
            }
            else Reason = "Selected by user.";

            if (declared > 0 && Method != RoomMethod.Declared)
            { Failure = "Use Declared to respect SurfacePosition."; return false; }
            if (openings && Method != RoomMethod.Prepared)
            { Failure = "Only Prepared accepts Air or internal loops. Verify the input stage."; return false; }
            if ((Method == RoomMethod.Construction || Method == RoomMethod.Snapped) && physical != input.Count)
            { Failure = "Construction requires physical thickness on every panel."; return false; }
            return routed = true;
        }

        /// <summary>Solves and validates with the selected method. With fallbacks, Auto may move on to Prepared, Standard
        /// or Snapped as routed. Without, the method is fixed and only its guards apply.</summary>
        private void Execute(List<Panel> input, int expected, bool fallbacks)
        {
            AdjacencyCluster candidate = null;
            string failure = null;
            if (Method == RoomMethod.RoomSkins || Method == RoomMethod.Declared)
            {
                candidate = Method == RoomMethod.Declared ? solvers.Declared(Copy(input), out var report)
                    : solvers.RoomSkins(Copy(input), out report);
                if (candidate == null && fallbacks && stampedAuto)
                {
                    Note($"Room skins refused: {Refusal(report)} Built the stamped boundaries as prepared.");
                    Select(RoomMethod.Prepared, "Stamped boundaries do not form separate room skins. Treated as prepared boundaries.");
                }
                else if (candidate == null && fallbacks && auto && !localBucket && report is SkinDiagnostics skin && skin.MissingEdgeSupport)
                {
                    Note($"Room skins refused: {Refusal(report)}");
                    Select(RoomMethod.Standard, "Edges do not support separate skins. Solve the partition network.");
                }
                else Recovery = report;
            }
            if (Method == RoomMethod.Standard)
                candidate = solvers.Standard(Copy(input), out failure, warnings);
            if (Method == RoomMethod.Construction || Method == RoomMethod.Prepared || Method == RoomMethod.Snapped)
            {
                candidate = solvers.Build(Copy(input), Method != RoomMethod.Prepared, Method == RoomMethod.Construction,
                    warnings, out failure, out var recovery);
                Recovery = recovery ?? Recovery;
            }
            bool stampedPrepared = stampedAuto && Method == RoomMethod.Prepared;
            if (candidate == null)
            {
                Failure = (failure ?? "No reliable rooms. Check the workflow and boundary diagnostics.") + (stampedPrepared ? StampHint : "");
                return;
            }

            if (!Validate(candidate, expected, out var forwardRooms))
            {
                if (stampedPrepared) Failure += StampHint;
                // Junction snapping is not idempotent. Only retry an open shell on the original
                // physical panels. Never retry a count mismatch or search for a larger count.
                if (!fallbacks || !auto || Method != RoomMethod.Construction || !openShell) return;
                var retry = Solve(input, RoomMethod.Snapped, expected, solvers);
                Note($"After junction snapping {Failure} Retried without snapping.");
                warnings.AddRange(retry.Warnings.Except(warnings).ToList());
                Select(RoomMethod.Snapped, "Original physical boundaries may already meet at junctions.");
                RoomCount = retry.RoomCount;
                SharedWalls = retry.SharedWalls;
                Failure = retry.Failure;
                Recovery = retry.Recovery;
                Cluster = retry.Cluster;
                return;
            }
            // Separate room skins built as one network enclose each room alone. Adjacent rooms must share a boundary.
            if (stampedPrepared && RoomCount > 1 && sharedPanels == 0)
            {
                Failure = $"{RoomCount} rooms share no wall or slab. Stamped boundaries may be room skins that did not pair. " +
                    "Review gaps with ReviewRoomSkinGaps or choose a workflow explicitly.";
                return;
            }
            if (Method == RoomMethod.Standard)
            {
                if (input.Count <= ReverseLimit)
                {
                    var reverseWarnings = new List<string>();
                    var reverse = solvers.Standard(Copy(input.AsEnumerable().Reverse()), out var reverseFailure, reverseWarnings, reverseUnion: true);
                    warnings.AddRange(reverseWarnings.Select(message => "Reverse check. " + message));
                    var check = new RoomWorkflow(solvers);
                    if (reverse == null || !check.Validate(reverse, RoomCount, out var other) ||
                        check.SharedWalls != SharedWalls || !SameRooms(candidate, forwardRooms, reverse, other))
                    {
                        Failure = $"Order-sensitive solve. Forward {RoomCount} rooms, reversed {check.RoomCount}. " +
                            (check.Failure ?? reverseFailure ?? (check.SharedWalls != SharedWalls
                                ? $"Shared walls changed from {SharedWalls} to {check.SharedWalls}."
                                : "Room locations, volumes or shared boundaries differ beyond the order check tolerance."));
                        return;
                    }
                }
                else warnings.Add($"Reverse verification skipped above {ReverseLimit} inputs. Verify room topology independently.");
            }
            Cluster = candidate;
        }

        private void Select(RoomMethod method, string reason) { Method = method; Reason = reason; }

        private sealed class CheckedRoom
        {
            internal Shell shell;
            internal BoundingBox3D box;
            internal Space space;
            internal double volume;
        }

        // Sorting volumes loses the association between each room and its neighbours.
        // Match by physical space before comparing volumes and shared panel owners.
        private static bool SameRooms(AdjacencyCluster forward, List<CheckedRoom> rooms,
            AdjacencyCluster reverse, List<CheckedRoom> other)
        {
            var indices = new Dictionary<Guid, int>();
            var mapped = new Dictionary<Guid, int>();
            int remaining = 1000000;
            var ordered = other.OrderBy(r => r.box.Min.X).ToList();
            var active = new List<CheckedRoom>();
            int next = 0;
            foreach (var a in rooms.OrderBy(r => r.space.Location.X))
            {
                int i = indices.Count;
                var point = a.space.Location;
                while (next < ordered.Count && ordered[next].box.Min.X <= point.X + Tolerance.Distance)
                    active.Add(ordered[next++]);
                active.RemoveAll(r => r.box.Max.X < point.X - Tolerance.Distance);
                CheckedRoom match = null;
                foreach (var b in active)
                {
                    if (--remaining < 0) return false;
                    if (!b.box.Inside(point, true, Tolerance.Distance)) continue;
                    if (b.shell.On(point, Tolerance.Distance)) return false;
                    if (!b.shell.Inside(point)) continue;
                    if (match != null) return false;
                    match = b;
                }
                if (match == null || mapped.ContainsKey(match.space.Guid) ||
                    !a.shell.Inside(match.space.Location) || a.shell.On(match.space.Location, Tolerance.Distance) ||
                    M.Abs(a.volume - match.volume) > 1e-6 * M.Max(a.volume, 1)) return false;
                indices.Add(a.space.Guid, i);
                mapped.Add(match.space.Guid, i);
            }

            IEnumerable<(int, int, PanelGroup)> Boundaries(AdjacencyCluster cluster, Dictionary<Guid, int> ids)
            {
                foreach (var panel in cluster.GetPanels())
                {
                    var owners = cluster.GetSpaces(panel);
                    if (owners.Count != 2) continue;
                    int x = ids[owners[0].Guid], y = ids[owners[1].Guid];
                    yield return (M.Min(x, y), M.Max(x, y), panel.PanelType.PanelGroup());
                }
            }
            return Boundaries(forward, indices).OrderBy(x => x).SequenceEqual(Boundaries(reverse, mapped).OrderBy(x => x));
        }

        private bool Validate(AdjacencyCluster cluster, int expected, out List<CheckedRoom> rooms)
        {
            rooms = new List<CheckedRoom>();
            double smallest = double.PositiveInfinity;
            var spaces = cluster.GetSpaces();
            RoomCount = spaces?.Count ?? 0;
            if (RoomCount == 0 || expected > 0 && RoomCount != expected)
            { Failure = $"Found {RoomCount} rooms. Expected {(expected > 0 ? expected.ToString() : "at least one")}. Check cavities and missing partitions."; return false; }

            foreach (var space in spaces)
            {
                var shell = cluster.Shell(space);
                if (shell?.IsClosed(Tolerance.Distance) != true)
                { openShell = true; Failure = $"Open room {space.Name} ({space.Guid}). Inspect boundary edges."; return false; }
                double v = shell.Volume();
                var point = space.Location;
                if (!(v > 0 && v < double.PositiveInfinity) || point == null || shell.On(point, Tolerance.Distance) || !shell.Inside(point))
                { Failure = $"Invalid volume or interior location in {space.Name} ({space.Guid})."; return false; }
                smallest = M.Min(smallest, v);
                rooms.Add(new CheckedRoom { shell = shell, box = shell.GetBoundingBox(), space = space, volume = v });
            }
            if (smallest < .1) warnings.Add($"Smallest room {smallest:G4} m³. Check for a cavity or sliver. No rooms removed.");

            // Sweep room bounds once. Limit dense overlapping inputs before expensive point containment.
            var ordered = rooms.OrderBy(r => r.box.Min.X).ToList();
            int next = 0, remaining = 1000000;
            var active = new List<CheckedRoom>();
            foreach (var room in rooms.OrderBy(r => r.space.Location.X))
            {
                var p = room.space.Location;
                while (next < ordered.Count && ordered[next].box.Min.X <= p.X + Tolerance.Distance)
                    active.Add(ordered[next++]);
                active.RemoveAll(r => r.box.Max.X < p.X - Tolerance.Distance);
                foreach (var r in active)
                {
                    if (--remaining < 0) { Failure = "Ownership check limit reached. Split independent buildings."; return false; }
                    if (r.space.Guid == room.space.Guid || !r.box.Inside(p, true, Tolerance.Distance)) continue;
                    if (r.shell.On(p, Tolerance.Distance) || r.shell.Inside(p))
                    { Failure = $"Ambiguous location between {room.space.Name} and {r.space.Name}."; return false; }
                }
            }
            foreach (var panel in cluster.GetPanels())
            {
                var owners = cluster.GetSpaces(panel);
                if (owners == null || owners.Count < 1 || owners.Count > 2)
                { Failure = $"Panel {panel.Guid} must belong to one or two rooms."; return false; }
                if (owners.Count < 2) continue;
                sharedPanels++;
                if (panel.PanelType.PanelGroup() == PanelGroup.Wall) SharedWalls++;
            }
            return true;
        }
    }
}
