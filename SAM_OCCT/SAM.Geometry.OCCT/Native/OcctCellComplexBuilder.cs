// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core.OCCT;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace SAM.Geometry.OCCT.Native
{
    internal static class OcctCellComplexBuilder
    {
        public static bool TryIntersection(IEnumerable<Shell> shells, IEnumerable<Shell> toolShells, OcctBuildOptions options, OcctCellComplexResult result)
        {
            if (!OcctNativeInputBuilder.TryBuild(shells, options, result, "SAM_OCCT_INTERSECTION_TARGET_EMPTY", "No serializable target shell geometry was found.", out OcctNativeInput targetInput))
            {
                return false;
            }

            if (!OcctNativeInputBuilder.TryBuild(toolShells, options, result, "SAM_OCCT_INTERSECTION_TOOL_EMPTY", "No serializable tool shell geometry was found.", out OcctNativeInput toolInput))
            {
                return false;
            }

            IntPtr resultHandle = IntPtr.Zero;
            try
            {
                int status = OcctNativeMethods.sam_occt_shells_intersection(
                    targetInput.Coordinates,
                    targetInput.Coordinates.Length / 3,
                    targetInput.LoopPointCounts,
                    targetInput.LoopPointCounts.Length,
                    targetInput.FaceLoopCounts,
                    targetInput.FaceCount,
                    targetInput.ShellFaceCounts,
                    targetInput.ShellCount,
                    toolInput.Coordinates,
                    toolInput.Coordinates.Length / 3,
                    toolInput.LoopPointCounts,
                    toolInput.LoopPointCounts.Length,
                    toolInput.FaceLoopCounts,
                    toolInput.FaceCount,
                    toolInput.ShellFaceCounts,
                    toolInput.ShellCount,
                    options.Tolerance,
                    options.FuzzyTolerance,
                    options.RunParallel ? 1 : 0,
                    out resultHandle);

                result.NativeAvailable = true;
                result.NativeVersion = OcctNativeMethods.AbiVersionString;

                if (status != 0)
                {
                    result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_INTERSECTION_NATIVE_FAILED", string.Format("Native OCCT intersection returned status {0}.", status));
                    return false;
                }

                return DecodeResult(resultHandle, result);
            }
            catch (DllNotFoundException exception)
            {
                result.NativeAvailable = false;
                result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_NATIVE_MISSING", string.Format("Native OCCT library '{0}' was not found. {1}", global::SAM.Core.OCCT.Query.NativeLibraryName(), exception.Message));
                return false;
            }
            catch (EntryPointNotFoundException exception)
            {
                result.NativeAvailable = false;
                result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_NATIVE_ENTRYPOINT_MISSING", exception.Message);
                return false;
            }
            finally
            {
                if (resultHandle != IntPtr.Zero)
                {
                    try
                    {
                        OcctNativeMethods.sam_occt_free_result(resultHandle);
                    }
                    catch
                    {
                    }
                }
            }
        }

        public static bool TryUnion(IEnumerable<Shell> shells, OcctBuildOptions options, OcctCellComplexResult result)
        {
            if (!OcctNativeInputBuilder.TryBuild(shells, options, result, "SAM_OCCT_UNION_INPUT_EMPTY", "No serializable shell geometry was found.", out OcctNativeInput input))
            {
                return false;
            }

            IntPtr resultHandle = IntPtr.Zero;
            try
            {
                int status = OcctNativeMethods.sam_occt_shells_union(
                    input.Coordinates,
                    input.Coordinates.Length / 3,
                    input.LoopPointCounts,
                    input.LoopPointCounts.Length,
                    input.FaceLoopCounts,
                    input.FaceCount,
                    input.ShellFaceCounts,
                    input.ShellCount,
                    options.Tolerance,
                    options.FuzzyTolerance,
                    options.RunParallel ? 1 : 0,
                    out resultHandle);

                result.NativeAvailable = true;
                result.NativeVersion = OcctNativeMethods.AbiVersionString;

                if (status != 0)
                {
                    result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_UNION_NATIVE_FAILED", string.Format("Native OCCT union returned status {0}.", status));
                    return false;
                }

                return DecodeResult(resultHandle, result);
            }
            catch (DllNotFoundException exception)
            {
                result.NativeAvailable = false;
                result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_NATIVE_MISSING", string.Format("Native OCCT library '{0}' was not found. {1}", global::SAM.Core.OCCT.Query.NativeLibraryName(), exception.Message));
                return false;
            }
            catch (EntryPointNotFoundException exception)
            {
                result.NativeAvailable = false;
                result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_NATIVE_ENTRYPOINT_MISSING", exception.Message);
                return false;
            }
            finally
            {
                if (resultHandle != IntPtr.Zero)
                {
                    try
                    {
                        OcctNativeMethods.sam_occt_free_result(resultHandle);
                    }
                    catch
                    {
                    }
                }
            }
        }

        public static bool TryRepair(IEnumerable<Shell> shells, OcctBuildOptions options, double minArea, OcctCellComplexResult result)
        {
            if (!OcctNativeInputBuilder.TryBuild(shells, options, result, "SAM_OCCT_REPAIR_INPUT_EMPTY", "No serializable shell geometry was found.", out OcctNativeInput input))
            {
                return false;
            }

            IntPtr resultHandle = IntPtr.Zero;
            try
            {
                int status = OcctNativeMethods.sam_occt_shells_repair(
                    input.Coordinates,
                    input.Coordinates.Length / 3,
                    input.LoopPointCounts,
                    input.LoopPointCounts.Length,
                    input.FaceLoopCounts,
                    input.FaceCount,
                    input.ShellFaceCounts,
                    input.ShellCount,
                    options.Tolerance,
                    options.FuzzyTolerance,
                    options.RunParallel ? 1 : 0,
                    minArea,
                    out resultHandle);

                result.NativeAvailable = true;
                result.NativeVersion = OcctNativeMethods.AbiVersionString;

                if (status != 0)
                {
                    result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_REPAIR_NATIVE_FAILED", string.Format("Native OCCT repair returned status {0}.", status));
                    return false;
                }

                return DecodeResult(resultHandle, result);
            }
            catch (DllNotFoundException exception)
            {
                result.NativeAvailable = false;
                result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_NATIVE_MISSING", string.Format("Native OCCT library '{0}' was not found. {1}", global::SAM.Core.OCCT.Query.NativeLibraryName(), exception.Message));
                return false;
            }
            catch (EntryPointNotFoundException exception)
            {
                result.NativeAvailable = false;
                result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_NATIVE_ENTRYPOINT_MISSING", exception.Message);
                return false;
            }
            finally
            {
                if (resultHandle != IntPtr.Zero)
                {
                    try
                    {
                        OcctNativeMethods.sam_occt_free_result(resultHandle);
                    }
                    catch
                    {
                    }
                }
            }
        }

        public static bool TryDifference(IEnumerable<Shell> shells, IEnumerable<Shell> cutterShells, OcctBuildOptions options, OcctCellComplexResult result)
        {
            if (!OcctNativeInputBuilder.TryBuild(shells, options, result, "SAM_OCCT_DIFFERENCE_TARGET_EMPTY", "No serializable target shell geometry was found.", out OcctNativeInput targetInput))
            {
                return false;
            }

            if (!OcctNativeInputBuilder.TryBuild(cutterShells, options, result, "SAM_OCCT_DIFFERENCE_CUTTER_EMPTY", "No serializable cutter shell geometry was found.", out OcctNativeInput cutterInput))
            {
                return false;
            }

            IntPtr resultHandle = IntPtr.Zero;
            try
            {
                int status = OcctNativeMethods.sam_occt_shells_difference(
                    targetInput.Coordinates,
                    targetInput.Coordinates.Length / 3,
                    targetInput.LoopPointCounts,
                    targetInput.LoopPointCounts.Length,
                    targetInput.FaceLoopCounts,
                    targetInput.FaceCount,
                    targetInput.ShellFaceCounts,
                    targetInput.ShellCount,
                    cutterInput.Coordinates,
                    cutterInput.Coordinates.Length / 3,
                    cutterInput.LoopPointCounts,
                    cutterInput.LoopPointCounts.Length,
                    cutterInput.FaceLoopCounts,
                    cutterInput.FaceCount,
                    cutterInput.ShellFaceCounts,
                    cutterInput.ShellCount,
                    options.Tolerance,
                    options.FuzzyTolerance,
                    options.RunParallel ? 1 : 0,
                    out resultHandle);

                result.NativeAvailable = true;
                result.NativeVersion = OcctNativeMethods.AbiVersionString;

                if (status != 0)
                {
                    result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_DIFFERENCE_NATIVE_FAILED", string.Format("Native OCCT difference returned status {0}.", status));
                    return false;
                }

                return DecodeResult(resultHandle, result);
            }
            catch (DllNotFoundException exception)
            {
                result.NativeAvailable = false;
                result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_NATIVE_MISSING", string.Format("Native OCCT library '{0}' was not found. {1}", global::SAM.Core.OCCT.Query.NativeLibraryName(), exception.Message));
                return false;
            }
            catch (EntryPointNotFoundException exception)
            {
                result.NativeAvailable = false;
                result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_NATIVE_ENTRYPOINT_MISSING", exception.Message);
                return false;
            }
            finally
            {
                if (resultHandle != IntPtr.Zero)
                {
                    try
                    {
                        OcctNativeMethods.sam_occt_free_result(resultHandle);
                    }
                    catch
                    {
                    }
                }
            }
        }

        public static bool TryBuild(IEnumerable<Face3D> face3Ds, OcctBuildOptions options, OcctCellComplexResult result)
        {
            // Materialise once so the watertightness fallback can re-read the
            // same faces after a native failure without re-enumerating a lazy source.
            List<Face3D> face3DList = face3Ds?.ToList();

            if (!OcctNativeInputBuilder.TryBuild(face3DList, options, result, out OcctNativeInput input))
            {
                return false;
            }

            // issue #37 follow-on: BOP glue path. Glue is a throughput win on cell
            // complexes with many coincident shared walls but corrupts merely-near-
            // coincident faces, so it runs only when a watertightness pre-check
            // reports no gaps (naked edges); otherwise it degrades to the glue-off
            // path below (and likewise when the native build predates the glue ABI).
            if (options.GlueMode != OcctGlueMode.Off && TryGluedBuild(face3DList, options, result))
            {
                return true;
            }

            // issue #37: optionally heal the face soup into a watertight shell
            // BEFORE MakerVolume, so triangulated / near-touching faces close
            // first instead of relying on MakerVolume's fuzzy-tolerance guesswork.
            if (options.SewBeforeBuild && CanAttemptSew(face3DList, options, result))
            {
                // Build the sew candidate in isolation so its coverage can be checked before it is adopted:
                // manifold sewing can drop T-junction partitions without any error (an under-split).
                OcctCellComplexResult sewCandidate = new OcctCellComplexResult();
                if (TrySewThenMakeVolume(face3DList, options, sewCandidate))
                {
                    DirectBuild directBuild = (OcctCellComplexResult candidate, out bool decoded) =>
                        TryDirectBuild(input, options, candidate, out decoded);
                    OcctCellComplexResult recovered = TryRecoverPartitionSew(face3DList, options, sewCandidate,
                        directBuild, out bool validateLegacy);
                    if (recovered != null)
                    {
                        int before = sewCandidate.Cells.Count;
                        sewCandidate.Dispose();
                        sewCandidate = recovered;
                        if (recovered.Cells.Count > before)
                        {
                            result.AddDiagnostic(OcctDiagnosticSeverity.Info, "SAM_OCCT_SEW_PARTITIONS_RECOVERED", string.Format(
                                "Face-preserving sewing recovered room boundaries ({0} to {1} cells) and passed closure, refinement and face-coverage checks.",
                                before, recovered.Cells.Count));
                        }
                    }

                    // False only when the guard proved the sew build invalid and found no acceptable replacement:
                    // fail closed instead of falling through to another build. With coverage checking off, the
                    // validated adoption still runs when the partition retry asks for it or when the cheap screen finds
                    // an inverted cell, a face cutting through a cell (issue #94) or an unused input face (#95). The
                    // screen covers every public caller. The solver's internal face-preserving builds
                    // (PreserveFacesInRawSew: the raw route, which has its own adoption gate, and the classifier's
                    // deliberate outer envelope, whose single
                    // merged cell is the intended result) are left unchanged, as the partition retry already leaves them.
                    bool validate = !options.ValidateSewCoverage
                        && (validateLegacy || (!options.PreserveFacesInRawSew && SewBuildNeedsValidation(face3DList, options, sewCandidate)));
                    OcctBuildOptions adoptionOptions = validate
                        ? new OcctBuildOptions(options) { ValidateSewCoverage = true }
                        : options;
                    return AdoptSewCandidate(face3DList, adoptionOptions, sewCandidate, directBuild, result);
                }

                result.NativeAvailable = sewCandidate.NativeAvailable;
                result.NativeVersion = sewCandidate.NativeVersion;
                sewCandidate.Dispose();
            }

            try
            {
                int status = TryDirectBuild(input, options, result, out bool decoded);
                if (status != 0)
                {
                    // issue #37: on a hard close failure (MakerVolume reported
                    // errors or produced no closed solid) attempt one sew-then-
                    // rebuild before giving up - this recovers the triangulated /
                    // near-touching face soups that defeat a direct MakerVolume.
                    // Skipped when SewBeforeBuild already tried (and failed) above.
                    if ((status == 30 || status == 40)
                        && !options.SewBeforeBuild
                        && CanAttemptSew(face3DList, options, result)
                        && TrySewThenMakeVolume(face3DList, options, result))
                    {
                        result.AddDiagnostic(OcctDiagnosticSeverity.Info, "SAM_OCCT_SEW_SUCCESS", string.Format("MakerVolume returned status {0} ({1}); recovered via native sew-and-heal retry.", status, OcctOpenShellAnalysis.DescribeBuildStatus(status)));
                        return true;
                    }

                    result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_NATIVE_FAILED", string.Format("Native OCCT builder returned status {0} ({1}).", status, OcctOpenShellAnalysis.DescribeBuildStatus(status)));

                    // The faces did not bound a volume; report where the shell is
                    // open so the failure is actionable instead of an opaque code.
                    ReportInputDiagnostics(face3DList, options, result);
                    return false;
                }

                if (decoded && result.RemoveOutsideCell(out double outsideVolume))
                {
                    result.AddDiagnostic(OcctDiagnosticSeverity.Info, "SAM_OCCT_OUTSIDE_CELL_REMOVED", string.Format(
                        "The native build returned the outside of the model as a cell ({0:0.###} m3, minus the sum of the {1} other cells). It is not a room and was removed.",
                        outsideVolume, result.Cells.Count));
                }

                return decoded;
            }
            catch (DllNotFoundException exception)
            {
                result.NativeAvailable = false;
                result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_NATIVE_MISSING", string.Format("Native OCCT library '{0}' was not found. {1}", global::SAM.Core.OCCT.Query.NativeLibraryName(), exception.Message));
                return false;
            }
            catch (EntryPointNotFoundException exception)
            {
                result.NativeAvailable = false;
                result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_NATIVE_ENTRYPOINT_MISSING", exception.Message);
                return false;
            }
        }

        /// <summary>
        /// The plain native MakerVolume build: returns the native status and, when it is 0, decodes the cells
        /// (and the ABI v4 history) into <paramref name="result"/>. Native-missing exceptions propagate.
        /// </summary>
        private static int TryDirectBuild(OcctNativeInput input, OcctBuildOptions options, OcctCellComplexResult result, out bool decoded)
        {
            decoded = false;
            IntPtr resultHandle = IntPtr.Zero;
            try
            {
                int status = OcctNativeMethods.sam_occt_build_cell_complex(
                    input.Coordinates,
                    input.Coordinates.Length / 3,
                    input.LoopPointCounts,
                    input.LoopPointCounts.Length,
                    input.FaceLoopCounts,
                    input.FaceCount,
                    options.Tolerance,
                    options.FuzzyTolerance,
                    options.RunParallel ? 1 : 0,
                    options.AvoidInternalShapes ? 1 : 0,
                    out resultHandle);

                result.NativeAvailable = true;
                result.NativeVersion = OcctNativeMethods.AbiVersionString;

                if (status != 0)
                {
                    return status;
                }

                decoded = DecodeResult(resultHandle, result);

                // ABI v4 (observational): snapshot the MakerVolume BRepTools_History
                // while the handle is alive, so the solver can compose an exact
                // source->output map instead of the geometric NearestSourceIndex
                // heuristic. Null on a pre-v4 native or when history is unavailable.
                if (decoded)
                {
                    result.History = OcctHistory.Capture(resultHandle);
                }

                return status;
            }
            finally
            {
                if (resultHandle != IntPtr.Zero)
                {
                    try
                    {
                        OcctNativeMethods.sam_occt_free_result(resultHandle);
                    }
                    catch
                    {
                    }
                }
            }
        }

        /// <summary>
        /// The volume common to two closed shells beyond the glue band, by the native boolean Common behind
        /// <see cref="TryIntersection"/> (sam_occt_shells_intersection), measured by the sew guard's one glue-band
        /// policy (<see cref="OcctUnderSplitGuard.CheckDisjoint"/>): each common piece is classified by
        /// <see cref="OcctUnderSplitGuard.ExceedsBand"/>, and only pieces holding a ball thicker than the band count.
        /// <para>
        /// The kernel runs with a fine fuzzy value, a tenth of the band, and a decode threshold far below the volume
        /// of a band-wide ball, so that no compact piece thicker than the band is lost: at the band itself the kernel
        /// also glues away compact pieces up to a few bands wide, depending on their orientation, and the decoder
        /// drops solids whose volume is below Tolerance (in m3). A piece that the managed tests can neither place in
        /// a band-thin slab nor show to hold a band-wide ball (e.g. an L-shaped seam, or a compact piece whose
        /// candidate points all lie too near its boundary) is decided on the two cells themselves by
        /// <see cref="OcctGlueBandProof"/>. Whether the kernel at a coarser fuzzy value still finds the piece is not
        /// evidence: a 2 mm triangular prism holding a 1.17 mm ball vanishes at fuzzy = band.
        /// </para>
        /// 0 when nothing beyond the band is common; null when it cannot be decided (shell not serializable, kernel
        /// error, native library missing, or a piece that neither test can classify). Used by the sew guard's overlap
        /// test only. Self-contained: it frees its own result handles and touches no build or retained topology.
        /// proofBudget: the work budget of the proof per piece (tests lower it).
        /// </summary>
        internal static double? CommonVolume(Shell first, Shell second, OcctBuildOptions options, int proofBudget = OcctGlueBandProof.DefaultBudget)
        {
            options = options ?? new OcctBuildOptions();
            double band = OcctUnderSplitGuard.GlueBand(options);
            double fuzzyTolerance = System.Math.Max(options.Tolerance, band / 10);
            List<OcctCell> pieces = CommonPieces(first, second, options, fuzzyTolerance);
            if (pieces == null)
            {
                return null;
            }

            double volume = 0;
            bool undecided = false;
            foreach (OcctCell piece in pieces)
            {
                double pieceVolume = System.Math.Abs(piece?.Volume ?? double.NaN);
                if (double.IsNaN(pieceVolume) || double.IsInfinity(pieceVolume))
                {
                    return null;
                }

                // The proof covers the piece enlarged by the kernel's fuzzy value: the decoded piece may differ from
                // the exact common region by that much.
                bool? exceeds = OcctUnderSplitGuard.ExceedsBand(piece.Shell, piece.Center, options)
                    ?? OcctGlueBandProof.Exceeds(first, second, piece.Shell, fuzzyTolerance + options.Tolerance, options, proofBudget);
                if (exceeds == true)
                {
                    volume += pieceVolume;
                }
                else if (exceeds == null)
                {
                    undecided = true;
                }
            }

            if (volume > 0)
            {
                return volume;
            }

            return undecided ? (double?)null : 0;
        }

        // The decoded pieces of the native Common of two shells at the given fuzzy value (empty for status 40, no
        // common solid), or null when the kernel cannot decide. The decode threshold (native tolerance, applied to
        // solid volumes) is kept below a thousandth of the volume of a band-wide cube.
        private static List<OcctCell> CommonPieces(Shell first, Shell second, OcctBuildOptions options, double fuzzyTolerance)
        {
            OcctCellComplexResult scratch = new OcctCellComplexResult();
            IntPtr resultHandle = IntPtr.Zero;
            try
            {
                if (first == null || second == null
                    || !OcctNativeInputBuilder.TryBuild(new[] { first }, options, scratch, "SAM_OCCT_INTERSECTION_TARGET_EMPTY", "No serializable target shell geometry was found.", out OcctNativeInput firstInput)
                    || !OcctNativeInputBuilder.TryBuild(new[] { second }, options, scratch, "SAM_OCCT_INTERSECTION_TOOL_EMPTY", "No serializable tool shell geometry was found.", out OcctNativeInput secondInput))
                {
                    return null;
                }

                double band = OcctUnderSplitGuard.GlueBand(options);
                int status = OcctNativeMethods.sam_occt_shells_intersection(
                    firstInput.Coordinates,
                    firstInput.Coordinates.Length / 3,
                    firstInput.LoopPointCounts,
                    firstInput.LoopPointCounts.Length,
                    firstInput.FaceLoopCounts,
                    firstInput.FaceCount,
                    firstInput.ShellFaceCounts,
                    firstInput.ShellCount,
                    secondInput.Coordinates,
                    secondInput.Coordinates.Length / 3,
                    secondInput.LoopPointCounts,
                    secondInput.LoopPointCounts.Length,
                    secondInput.FaceLoopCounts,
                    secondInput.FaceCount,
                    secondInput.ShellFaceCounts,
                    secondInput.ShellCount,
                    System.Math.Min(options.Tolerance, 1e-3 * band * band * band),
                    fuzzyTolerance,
                    options.RunParallel ? 1 : 0,
                    out resultHandle);

                if (status == 40)
                {
                    return new List<OcctCell>();
                }

                if (status != 0 || !DecodeResult(resultHandle, scratch))
                {
                    return null;
                }

                return scratch.Cells.ToList();
            }
            catch (DllNotFoundException)
            {
                return null;
            }
            catch (EntryPointNotFoundException)
            {
                return null;
            }
            finally
            {
                if (resultHandle != IntPtr.Zero)
                {
                    try
                    {
                        OcctNativeMethods.sam_occt_free_result(resultHandle);
                    }
                    catch
                    {
                    }
                }

                scratch.Dispose();
            }
        }

        /// <summary>The isolated direct MakerVolume build used as the sew guard's alternative (see <see cref="TryDirectBuild"/>).</summary>
        internal delegate int DirectBuild(OcctCellComplexResult candidate, out bool decoded);

        /// <summary>
        /// Adopts a successful sew-then-MakerVolume candidate. With <see cref="OcctBuildOptions.ValidateSewCoverage"/>
        /// it is first checked against a direct MakerVolume build made in isolation:
        /// <list type="bullet">
        /// <item>A sew build with a non-finite or non-positive signed cell volume, or with cells that are not shown
        /// disjoint (<see cref="OcctUnderSplitGuard.CheckOverlap"/>, always run), is invalid. The direct build
        /// replaces it only if it passes its own cell and coverage checks
        /// (<see cref="OcctUnderSplitGuard.EvaluateReplacement"/>); otherwise the build fails closed with an Error and
        /// no cells.</item>
        /// <item>A valid sew build whose coverage shows faces cutting through a cell or unused, or whose total volume
        /// disagrees with the direct build, is suspect. The direct build replaces it only when
        /// <see cref="OcctUnderSplitGuard.Evaluate"/> proves it a valid, strictly better refinement. When the sew
        /// build is both suspect and in volume conflict (not a pure under-split), or has input faces cutting through
        /// its cells that the direct build does not exactly refine (issue #94), a direct build that passes
        /// <see cref="OcctUnderSplitGuard.EvaluateReplacement"/> on its own may also replace it. Otherwise the valid sew
        /// build is kept with a Warning.</item>
        /// </list>
        /// The direct build is made on every validated call, so a volume disagreement is found even when the sew
        /// coverage looks clean (an inverted or duplicated envelope cell covers every face).
        /// Under RetainTopology a direct build that passed these checks is adopted only as a live handle that
        /// reproduces its rooms one-to-one (<see cref="AdoptVerifiedDirect"/>); otherwise the build fails closed.
        /// With coverage checking off, <see cref="TryBuild"/> still routes a public caller's sew build here, validated,
        /// when <see cref="SewBuildNeedsValidation"/> finds an inverted cell, a face cutting through a cell (issue #94) or an unused input face (#95).
        /// Returns false only when the build failed closed.
        /// </summary>
        internal static bool AdoptSewCandidate(List<Face3D> face3Ds, OcctBuildOptions options, OcctCellComplexResult sewCandidate, DirectBuild directBuild, OcctCellComplexResult result, RetainedDirectBuild retainedDirectBuild = null)
        {
            const string sewSuccess = "Built the cell complex via native sew-and-heal before MakerVolume (SewBeforeBuild).";
            double minArea = global::SAM.Core.Tolerance.MacroDistance;

            if (!options.ValidateSewCoverage)
            {
                result.AdoptFrom(sewCandidate);
                sewCandidate.Dispose();
                result.AddDiagnostic(OcctDiagnosticSeverity.Info, "SAM_OCCT_SEW_SUCCESS", sewSuccess);
                return true;
            }

            OcctCellComplexResult directCandidate = new OcctCellComplexResult();
            try
            {
                FaceCoverageReport sewCoverage = null;
                try
                {
                    sewCoverage = Query.FaceCoverage(face3Ds, sewCandidate.Cells.Select(x => x?.Shell), minArea, options.Tolerance, options.FuzzyTolerance);
                }
                catch (Exception exception)
                {
                    result.AddDiagnostic(OcctDiagnosticSeverity.Warning, "SAM_OCCT_COVERAGE_UNAVAILABLE", string.Format("Input-face coverage of the sew build could not be measured ({0}); only its cell volumes and overlaps were checked.", exception.Message));
                }

                // Intrinsic invalidity first: it needs no alternative and is never hidden by clean coverage.
                List<string> invalidity = OcctUnderSplitGuard.CheckSignedVolumes(sewCandidate.Cells, "sew cell", options.Tolerance);

                // The direct build is the volume reference and supplies probe points for the overlap check. It is not
                // trusted because it is different: it must pass its own checks before it can be adopted.
                List<string> directFailures = new List<string>();
                try
                {
                    int status = directBuild(directCandidate, out bool decoded);
                    if (status != 0 || !decoded)
                    {
                        directFailures.Add(string.Format("direct build returned status {0} ({1})", status, OcctOpenShellAnalysis.DescribeBuildStatus(status)));
                    }
                    else if (directCandidate.Cells.Count == 0)
                    {
                        directFailures.Add("direct build produced no cells");
                    }
                }
                catch (DllNotFoundException exception)
                {
                    directFailures.Add(string.Format("direct build unavailable ({0})", exception.Message));
                }
                catch (EntryPointNotFoundException exception)
                {
                    directFailures.Add(string.Format("direct build unavailable ({0})", exception.Message));
                }

                IReadOnlyList<OcctCell> directCells = directFailures.Count == 0 ? directCandidate.Cells : null;
                if (directCells != null)
                {
                    directFailures.AddRange(OcctUnderSplitGuard.CheckSignedVolumes(directCells, "direct cell", options.Tolerance));
                }

                string volumeConflict = null;
                if (invalidity.Count == 0 && directFailures.Count == 0)
                {
                    double inputArea = face3Ds.Sum(x => { double area = x?.GetArea() ?? 0; return double.IsNaN(area) ? 0 : area; });
                    volumeConflict = OcctUnderSplitGuard.CheckVolumeAgreement(sewCandidate.Cells, directCells, inputArea, options);
                }

                bool suspect = OcctUnderSplitGuard.IsSuspect(sewCoverage);

                // Disjointness of the sew cells, always: clean coverage and an agreeing total volume prove nothing
                // (both builds can hold the same duplicated cells). A pair that cannot be shown disjoint makes the sew
                // build invalid.
                if (invalidity.Count == 0)
                {
                    IEnumerable<Point3D> probes = directCells == null ? null : OcctUnderSplitGuard.InternalPoints(directCells, options);
                    invalidity.AddRange(OcctUnderSplitGuard.CheckOverlap(sewCandidate.Cells, probes, options, "sew cells"));
                }

                if (invalidity.Count != 0)
                {
                    return ReplaceInvalidSew(face3Ds, options, sewCandidate, directCandidate, directCells, invalidity, directFailures, minArea, retainedDirectBuild, result);
                }

                if (!suspect && volumeConflict == null)
                {
                    result.AdoptFrom(sewCandidate);
                    result.AddDiagnostic(OcctDiagnosticSeverity.Info, "SAM_OCCT_SEW_SUCCESS", sewSuccess);
                    return true;
                }

                bool interior = sewCoverage != null && sewCoverage.InteriorArea > 0;
                if (interior)
                {
                    List<FaceCoverageEntry> suspects = sewCoverage.Entries.Where(x => x.InteriorArea > 0).OrderByDescending(x => x.InteriorArea).ToList();
                    result.AddDiagnostic(OcctDiagnosticSeverity.Warning, "SAM_OCCT_SEW_UNDER_SPLIT_SUSPECTED", string.Format(
                        "The sew build left {0} input face(s) ({1:0.###} area) cutting through a cell instead of bounding it - a likely under-split (merged spaces). Faces: {2}{3}. Coverage: {4}.",
                        suspects.Count, sewCoverage.InteriorArea, string.Join("; ", suspects.Take(10).Select(x => x.ToString())), suspects.Count > 10 ? "; ..." : string.Empty, sewCoverage.Summary()));
                }

                // RetainTopology is judged like any other request (issue #94): a verified direct alternative is adopted
                // only when it can be rebuilt as a live handle (AdoptVerifiedDirect), otherwise the build fails closed.
                OcctUnderSplitGuard.Evaluation evaluation;
                if (directFailures.Count != 0)
                {
                    evaluation = new OcctUnderSplitGuard.Evaluation(false, directFailures, sewCoverage, null);
                }
                else
                {
                    try
                    {
                        evaluation = OcctUnderSplitGuard.Evaluate(face3Ds, sewCandidate.Cells, directCells, options, minArea, sewCoverage);
                    }
                    catch (Exception exception)
                    {
                        evaluation = new OcctUnderSplitGuard.Evaluation(false, new List<string> { string.Format("evaluation failed ({0})", exception.Message) }, sewCoverage, null);
                    }
                }

                if (evaluation.Adopt)
                {
                    if (!AdoptVerifiedDirect(face3Ds, options, sewCandidate, directCandidate, retainedDirectBuild, result))
                    {
                        return false;
                    }

                    result.AddDiagnostic(OcctDiagnosticSeverity.Warning, "SAM_OCCT_BUILD_FALLBACK_DIRECT", string.Format(
                        "Adopted the direct MakerVolume build instead of the sew build: {0} cell(s) instead of {1}, and it passed the closure, overlap, refinement and coverage checks. Sew coverage: {2}. Direct coverage: {3}.",
                        directCandidate.Cells.Count, sewCandidate.Cells.Count, evaluation.SewCoverage?.Summary(), evaluation.DirectCoverage?.Summary()));
                    return true;
                }

                // Incomplete coverage AND a total-volume conflict: the sew build lost or gained volume, so it is not a
                // pure under-split (merging rooms keeps the volume) and refining it proves nothing. Likewise input faces
                // cutting through a sew cell that the direct build does not exactly refine (issue #94: a reversed
                // Face3D-home rebuild merged rooms into 13 sew cells, one not partitioned by the 20 direct rooms): the
                // sew build is a demonstrably incomplete reference. In both cases the direct build may still replace
                // it, but only on its own merits, exactly as for an invalid sew build.
                if ((interior || (suspect && volumeConflict != null)) && directFailures.Count == 0)
                {
                    OcctUnderSplitGuard.Evaluation replacement;
                    try
                    {
                        replacement = OcctUnderSplitGuard.EvaluateReplacement(face3Ds, directCells, options, minArea);
                    }
                    catch (Exception exception)
                    {
                        replacement = new OcctUnderSplitGuard.Evaluation(false, new List<string> { string.Format("evaluation failed ({0})", exception.Message) }, null, null);
                    }

                    if (replacement.Adopt)
                    {
                        string reason = volumeConflict != null
                            ? string.Format("the sew build's coverage is incomplete and its volume disagrees ({0}), so it is not an under-split to refine", volumeConflict)
                            : string.Format("input faces cut through the sew build's {0} cell(s) and the direct build is not an exact refinement of them ({1}), so the sew build is not a valid reference", sewCandidate.Cells.Count, string.Join("; ", evaluation.Failures.Take(4)));
                        if (!AdoptVerifiedDirect(face3Ds, options, sewCandidate, directCandidate, retainedDirectBuild, result))
                        {
                            return false;
                        }

                        result.AddDiagnostic(OcctDiagnosticSeverity.Warning, "SAM_OCCT_BUILD_FALLBACK_DIRECT", string.Format(
                            "Adopted the direct MakerVolume build instead of the sew build: {0}. The direct build ({1} cell(s)) passed the closure, positive-volume, sliver, overlap and complete-coverage checks on its own. Sew coverage: {2}. Direct coverage: {3}.",
                            reason, directCandidate.Cells.Count, sewCoverage?.Summary(), replacement.DirectCoverage?.Summary()));
                        return true;
                    }

                    evaluation.Failures.AddRange(replacement.Failures.Select(x => "as a replacement: " + x));
                }

                result.AdoptFrom(sewCandidate);
                result.AddDiagnostic(OcctDiagnosticSeverity.Info, "SAM_OCCT_SEW_SUCCESS", sewSuccess);
                if (interior)
                {
                    result.AddDiagnostic(OcctDiagnosticSeverity.Warning, "SAM_OCCT_BUILD_UNRELIABLE", string.Format(
                        "The sew build is suspected of under-splitting and the direct alternative was rejected ({0}). The sew build was kept; check the space count against the expected rooms.",
                        string.Join("; ", evaluation.Failures.Take(8))));
                }
                else if (suspect)
                {
                    result.AddDiagnostic(OcctDiagnosticSeverity.Info, "SAM_OCCT_SEW_UNUSED_FACES", string.Format(
                        "{0:0.###} area of input faces bounds no cell and lies outside every cell; a direct build did not use them either ({1}). Coverage: {2}.",
                        sewCoverage.UnusedArea, string.Join("; ", evaluation.Failures.Take(4)), sewCoverage.Summary()));
                }

                AddVolumeConflict(volumeConflict, string.Format("the direct alternative was rejected: {0}", string.Join("; ", evaluation.Failures.Take(4))), result);
                return true;
            }
            finally
            {
                sewCandidate.Dispose();
                directCandidate.Dispose();
            }
        }

        /// <summary>
        /// The sew build is demonstrably invalid. Adopts the direct build when it passes its own cell and coverage
        /// checks; otherwise fails closed: an Error, no cells and false, so no downstream cluster is built from it.
        /// The caller disposes both candidates, including the sew build's retained topology.
        /// </summary>
        private static bool ReplaceInvalidSew(List<Face3D> face3Ds, OcctBuildOptions options, OcctCellComplexResult sewCandidate, OcctCellComplexResult directCandidate, IReadOnlyList<OcctCell> directCells, List<string> invalidity, List<string> directFailures, double minArea, RetainedDirectBuild retainedDirectBuild, OcctCellComplexResult result)
        {
            result.AddDiagnostic(OcctDiagnosticSeverity.Warning, "SAM_OCCT_SEW_BUILD_INVALID", string.Format(
                "The sew build failed validation and cannot be used: {0}{1}. Sew: {2} cell(s), total volume {3:0.###} m3.",
                string.Join("; ", invalidity.Take(8)), invalidity.Count > 8 ? "; ..." : string.Empty, sewCandidate.Cells.Count, OcctUnderSplitGuard.TotalVolume(sewCandidate.Cells)));

            List<string> failures = new List<string>(directFailures);
            OcctUnderSplitGuard.Evaluation evaluation = null;
            if (failures.Count == 0)
            {
                try
                {
                    evaluation = OcctUnderSplitGuard.EvaluateReplacement(face3Ds, directCells, options, minArea);
                    failures.AddRange(evaluation.Failures);
                }
                catch (Exception exception)
                {
                    failures.Add(string.Format("evaluation failed ({0})", exception.Message));
                }
            }

            if (failures.Count == 0 && evaluation != null && evaluation.Adopt)
            {
                if (!AdoptVerifiedDirect(face3Ds, options, sewCandidate, directCandidate, retainedDirectBuild, result))
                {
                    return false;
                }

                result.AddDiagnostic(OcctDiagnosticSeverity.Warning, "SAM_OCCT_BUILD_FALLBACK_DIRECT", string.Format(
                    "Adopted the direct MakerVolume build instead of the invalid sew build: {0} cell(s), total volume {1:0.###} m3. It passed the closure, positive-volume, sliver, overlap and complete-coverage checks; refinement of the sew build and coverage gain were not required because the sew build is not a valid reference. Direct coverage: {2}.",
                    directCandidate.Cells.Count, OcctUnderSplitGuard.TotalVolume(directCandidate.Cells), evaluation.DirectCoverage?.Summary()));
                return true;
            }

            result.NativeAvailable = sewCandidate.NativeAvailable;
            result.NativeVersion = sewCandidate.NativeVersion;
            result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_BUILD_REJECTED", string.Format(
                "The sew build is invalid and no acceptable replacement exists ({0}{1}). No cells were returned.",
                string.Join("; ", failures.Take(8)), failures.Count > 8 ? "; ..." : string.Empty));
            return false;
        }

        /// <summary>
        /// A direct MakerVolume build made as a live topology handle: decodes its cells into
        /// <paramref name="candidate"/> and returns the handle, or null (with the reason in the candidate's
        /// diagnostics). Production uses <see cref="RetainDirectTopology"/>; tests pass a stand-in.
        /// </summary>
        internal delegate OcctTopology RetainedDirectBuild(OcctCellComplexResult candidate);

        /// <summary>
        /// Adopts a direct build that already passed the replacement checks. Without RetainTopology that is the
        /// isolated direct build itself. RetainTopology needs a live handle, which the isolated build frees, so the same
        /// faces are built again as a handle (<see cref="OcctShapeBuilder.TryCreateTopology(IEnumerable{Face3D}, OcctBuildOptions, OcctCellComplexResult, out OcctTopology)"/>)
        /// and adopted only when its rooms match the verified direct rooms one-to-one at the glue band
        /// (<see cref="MatchesRoomGeometry"/>). Otherwise the build fails closed (issue #94): an Error, no cells, no
        /// handle and false, never the sew build that the checks rejected.
        /// </summary>
        private static bool AdoptVerifiedDirect(List<Face3D> face3Ds, OcctBuildOptions options, OcctCellComplexResult sewCandidate, OcctCellComplexResult directCandidate, RetainedDirectBuild retainedDirectBuild, OcctCellComplexResult result)
        {
            if (!options.RetainTopology)
            {
                result.AdoptFrom(directCandidate);
                return true;
            }

            string failure;
            OcctCellComplexResult retained = new OcctCellComplexResult();
            try
            {
                RetainedDirectBuild build = retainedDirectBuild ?? (candidate => RetainDirectTopology(face3Ds, options, candidate));
                OcctTopology topology = build(retained);
                retained.Topology = topology;
                if (topology == null || topology.IsInvalid || topology.IsClosed)
                {
                    OcctDiagnostic error = retained.Diagnostics.FirstOrDefault(x => x.Severity == OcctDiagnosticSeverity.Error);
                    failure = string.Format("the faces could not be built as a live topology handle{0}", error == null ? string.Empty : string.Format(" ({0}: {1})", error.Code, error.Message));
                }
                else if (!MatchesRoomGeometry(directCandidate.Cells, retained.Cells, OcctUnderSplitGuard.GlueBand(options)))
                {
                    failure = string.Format("the live-handle build ({0} cell(s)) did not reproduce the {1} verified rooms one-to-one", retained.Cells.Count, directCandidate.Cells.Count);
                }
                else
                {
                    // Only the verified cells and the handle move: the rebuild's own diagnostics add nothing.
                    OcctCellComplexResult adopted = new OcctCellComplexResult { NativeAvailable = retained.NativeAvailable, NativeVersion = retained.NativeVersion };
                    foreach (OcctCell cell in retained.Cells)
                    {
                        adopted.AddCell(cell);
                    }

                    adopted.Topology = retained.Topology;
                    retained.Topology = null;
                    result.AdoptFrom(adopted);
                    return true;
                }
            }
            catch (Exception exception)
            {
                failure = string.Format("the live-handle build failed ({0})", exception.Message);
            }
            finally
            {
                retained.Dispose();
            }

            result.NativeAvailable = sewCandidate.NativeAvailable;
            result.NativeVersion = sewCandidate.NativeVersion;
            result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_BUILD_REJECTED", string.Format(
                "The sew build was rejected and a direct build of {0} cell(s) passed the replacement checks, but RetainTopology requires a live topology handle and {1}. No cells were returned. Build again with RetainTopology off to receive the verified direct build, or with SewBeforeBuild off.",
                directCandidate.Cells.Count, failure));
            return false;
        }

        /// <summary>The direct MakerVolume build as a live handle (sam_occt_shape_create_cell_complex), decoded.</summary>
        private static OcctTopology RetainDirectTopology(List<Face3D> face3Ds, OcctBuildOptions options, OcctCellComplexResult candidate)
        {
            if (!OcctShapeBuilder.TryCreateTopology(face3Ds, options, candidate, out OcctTopology topology))
            {
                return null;
            }

            if (!OcctShapeBuilder.TryDecode(topology, options, candidate))
            {
                topology.Dispose();
                return null;
            }

            return topology;
        }

        /// <summary>
        /// With coverage checking off, a cheap managed screen of the sew build (issue #94): any non-positive signed
        /// cell volume (<see cref="OcctUnderSplitGuard.CheckSignedVolumes"/>), input face cutting through a cell, or
        /// input face the build does not use at all
        /// (<see cref="Query.FaceCoverage(IEnumerable{Face3D}, IEnumerable{Shell}, double, double, double, double)"/>)
        /// means the full validated adoption must run, so an inverted, under-split or room-dropping build (SAM_OCCT
        /// #95) is never returned unchecked. Unused faces are not screened on the solver's managed conditioning
        /// decodes (<c>SkipTighterPartitionSew</c>).
        /// A screen that cannot be completed also asks for validation.
        /// </summary>
        internal static bool SewBuildNeedsValidation(List<Face3D> face3Ds, OcctBuildOptions options, OcctCellComplexResult sewCandidate)
        {
            if (OcctUnderSplitGuard.CheckSignedVolumes(sewCandidate.Cells, "sew cell", options.Tolerance).Count != 0)
            {
                return true;
            }

            try
            {
                // A face cutting through a cell is an under-split. A whole input face that bounds no cell and lies
                // outside every cell can be a room the sew dropped: SAM_OCCT #95's Revit-home-panels rebuild kept 4 of 7
                // closed rooms and reported success with interior 0. Unused faces are checked only on an independent
                // rebuild of finished boundaries, the same split as the tighter partition retry. The solver's managed
                // conditioning decodes (SkipTighterPartitionSew) carry fabricated and retained faces that may
                // legitimately bound no cell, and the solver judges them with its own gates.
                FaceCoverageReport coverage = Query.FaceCoverage(face3Ds, sewCandidate.Cells.Select(x => x?.Shell), global::SAM.Core.Tolerance.MacroDistance, options.Tolerance, options.FuzzyTolerance);
                return coverage == null || coverage.InteriorArea > 0 || (!options.SkipTighterPartitionSew && coverage.UnusedArea > 0);
            }
            catch (Exception)
            {
                return true;
            }
        }

        private static void AddVolumeConflict(string volumeConflict, string reason, OcctCellComplexResult result)
        {
            if (volumeConflict == null)
            {
                return;
            }

            result.AddDiagnostic(OcctDiagnosticSeverity.Warning, "SAM_OCCT_SEW_VOLUME_CONFLICT", string.Format(
                "The sew build was kept although its volume disagrees with a direct build ({0}); {1}. Its cells are valid, so the disagreement does not show which build is right: check the spaces.",
                volumeConflict, reason));
        }

        internal static bool CanAttemptSew(List<Face3D> face3Ds, OcctBuildOptions options, OcctCellComplexResult result = null)
        {
            int maxSewFaceCount = options?.MaxSewFaceCount ?? new OcctBuildOptions().MaxSewFaceCount;
            int faceCount = face3Ds?.Count ?? 0;

            if (maxSewFaceCount <= 0 || faceCount <= maxSewFaceCount)
            {
                return true;
            }

            result?.AddDiagnostic(
                OcctDiagnosticSeverity.Warning,
                "SAM_OCCT_SEW_SKIPPED_LARGE_INPUT",
                string.Format("Skipped native sew-and-heal for {0} face(s) because MaxSewFaceCount is {1}. Large analytical panel soups can exhaust the host stack in OCCT sewing; building directly instead.", faceCount, maxSewFaceCount));
            return false;
        }

        /// <summary>
        /// The native sew-then-MakerVolume recovery (issue #37): heal the face
        /// soup into a (possibly still open) shell with BRepBuilderAPI_Sewing +
        /// ShapeFix, then close it with MakerVolume. Runs in an isolated result so
        /// a failed attempt leaves no Error diagnostics on the caller's result
        /// (which would otherwise make a later success read as a failure); only a
        /// fully successful recovery is merged back into <paramref name="result"/>.
        /// </summary>
        private static bool TrySewThenMakeVolume(List<Face3D> face3Ds, OcctBuildOptions options, OcctCellComplexResult result)
        {
            OcctCellComplexResult sewResult = new OcctCellComplexResult();

            OcctTopology sewn = null;
            OcctTopology volume = null;
            try
            {
                if (!OcctShapeBuilder.TrySewFacesToTopology(face3Ds, false, options, sewResult, out sewn)
                    || !OcctShapeBuilder.TryMakeVolume(sewn, options, sewResult, out volume)
                    || !OcctShapeBuilder.TryDecode(volume, options, sewResult))
                {
                    // Propagate only the native availability so the caller's
                    // graceful-degradation reporting stays accurate.
                    result.NativeAvailable = sewResult.NativeAvailable;
                    result.NativeVersion = sewResult.NativeVersion;
                    return false;
                }

                result.NativeAvailable = true;
                result.NativeVersion = sewResult.NativeVersion;
                foreach (OcctCell cell in sewResult.Cells)
                {
                    result.AddCell(cell);
                }

                if (options.RetainTopology)
                {
                    result.Topology = volume;
                    volume = null; // ownership transferred to the caller's result
                }

                result.BuildFaceAdjacencies();
                return true;
            }
            finally
            {
                sewn?.Dispose();
                volume?.Dispose();
                sewResult.Dispose();
            }
        }

        private static OcctCellComplexResult TryRecoverPartitionSew(List<Face3D> faces, OcctBuildOptions options,
            OcctCellComplexResult legacy, DirectBuild directBuild, out bool validateLegacy)
        {
            validateLegacy = false;
            if (options.AvoidInternalShapes || options.PreserveFacesInRawSew || OcctNativeMethods.AbiVersion < 5)
            {
                return null;
            }

            OcctCellComplexResult retry = null;
            bool adopt = false;
            try
            {
                if (!HasOpposedCoincidentFaces(faces, options.Tolerance))
                {
                    return null;
                }

                var retryOptions = new OcctBuildOptions(options) { PreserveFacesInRawSew = true };
                retry = new OcctCellComplexResult();
                if (TrySewThenMakeVolume(faces, retryOptions, retry) && retry.Cells.Count > legacy.Cells.Count)
                {
                    // A count gain warrants checking the legacy result, even if the retry
                    // itself fails the geometric checks. Use the existing direct-build guard.
                    validateLegacy = true;
                    adopt = OcctUnderSplitGuard.Evaluate(faces, legacy.Cells, retry.Cells, options,
                        global::SAM.Core.Tolerance.MacroDistance).Adopt;
                    validateLegacy = !adopt;
                }

                if (adopt || validateLegacy)
                {
                    return adopt ? retry : null;
                }

                return TryTighterPartitionSew(faces, options, legacy, directBuild);
            }
            catch (Exception)
            {
                // This optional retry must leave the already successful sew available.
                return null;
            }
            finally
            {
                if (!adopt)
                {
                    retry?.Dispose();
                }
            }
        }

        private static OcctCellComplexResult TryTighterPartitionSew(List<Face3D> faces, OcctBuildOptions options,
            OcctCellComplexResult legacy, DirectBuild directBuild)
        {
            double closureTolerance = OcctUnderSplitGuard.GlueBand(options);
            double retryTolerance = 3 * closureTolerance;
            if (options.SkipTighterPartitionSew || closureTolerance <= 0 || retryTolerance >= options.EffectiveSewingTolerance
                || legacy.Cells.All(cell => cell.Shell.IsClosed(closureTolerance)))
            {
                return null;
            }

            var retryOptions = new OcctBuildOptions(options) { SewingTolerance = retryTolerance };
            var retry = new OcctCellComplexResult();
            bool adopt = false;
            try
            {
                if (!TrySewThenMakeVolume(faces, retryOptions, retry) || retry.Cells.Count != legacy.Cells.Count
                    || retry.Cells.Any(cell => cell.Shell == null || !cell.Shell.IsClosed(closureTolerance)))
                {
                    return null;
                }

                using (var reference = new OcctCellComplexResult())
                {
                    // A count-preserving retry must reproduce the independently decoded
                    // rooms before it can replace the original sewn result.
                    if (directBuild(reference, out bool decoded) != 0 || !decoded
                        || !MatchesRoomGeometry(reference.Cells, retry.Cells, closureTolerance)
                        || !OcctUnderSplitGuard.EvaluateReplacement(faces, retry.Cells, options,
                            global::SAM.Core.Tolerance.MacroDistance).Adopt)
                    {
                        return null;
                    }
                }

                retry.AddDiagnostic(OcctDiagnosticSeverity.Info, "SAM_OCCT_SEW_CLOSURE_RECOVERED", string.Format(
                    "Retried sewing at {0:0.######} m after shell closure failed at {1:0.######} m. All {2} rooms closed and matched the direct build.",
                    retryTolerance, closureTolerance, retry.Cells.Count));
                adopt = true;
                return retry;
            }
            finally
            {
                if (!adopt)
                {
                    retry.Dispose();
                }
            }
        }

        private static bool MatchesRoomGeometry(IReadOnlyList<OcctCell> reference, IReadOnlyList<OcctCell> sewn, double tolerance)
        {
            const double volumeTolerance = 1e-3;
            if (reference.Count != sewn.Count)
            {
                return false;
            }

            var unused = sewn.ToList();
            foreach (OcctCell cell in reference)
            {
                BoundingBox3D bounds = cell.Shell?.GetBoundingBox();
                if (bounds == null || cell.Center == null)
                {
                    return false;
                }

                var matching = unused.Where(candidate => candidate.Center != null
                        && candidate.Center.Distance(cell.Center) <= tolerance
                        && Math.Abs(candidate.Volume - cell.Volume) <= volumeTolerance)
                    .Where(candidate =>
                    {
                        BoundingBox3D candidateBounds = candidate.Shell?.GetBoundingBox();
                        return candidateBounds != null && bounds.Min.Distance(candidateBounds.Min) <= tolerance
                            && bounds.Max.Distance(candidateBounds.Max) <= tolerance;
                    }).Take(2).ToList();
                if (matching.Count != 1)
                {
                    return false;
                }

                unused.Remove(matching[0]);
            }

            return true;
        }

        private static bool HasOpposedCoincidentFaces(List<Face3D> faces, double tolerance)
        {
            double distance = Math.Max(global::SAM.Core.Tolerance.Distance, Math.Min(tolerance, global::SAM.Core.Tolerance.MacroDistance));
            const double areaTolerance = global::SAM.Core.Tolerance.MacroDistance * global::SAM.Core.Tolerance.MacroDistance;
            var boundaries = faces.Where(face => face != null && face.IsValid())
                .Select(face => (Face: face, Plane: face.GetPlane(), Bounds: face.GetBoundingBox()))
                .Where(face => face.Plane != null && face.Bounds != null)
                .OrderBy(face => face.Bounds.Min.X).ToList();
            for (int i = 0; i < boundaries.Count; i++)
            {
                var a = boundaries[i];
                for (int j = i + 1; j < boundaries.Count && boundaries[j].Bounds.Min.X <= a.Bounds.Min.X + distance; j++)
                {
                    var b = boundaries[j];
                    if (a.Bounds.Min.Distance(b.Bounds.Min) > distance || a.Bounds.Max.Distance(b.Bounds.Max) > distance
                        || a.Plane.Normal.Unit.DotProduct(b.Plane.Normal.Unit) > -0.99
                        || Math.Abs(a.Plane.Distance(b.Plane.Origin)) > distance)
                    {
                        continue;
                    }

                    double areaA = a.Face.GetArea();
                    double areaB = b.Face.GetArea();
                    if (areaA <= areaTolerance || Math.Abs(areaA - areaB) > areaTolerance)
                    {
                        continue;
                    }

                    double common = Geometry.Planar.Query.Intersection(a.Plane.Convert(a.Face), a.Plane.Convert(b.Face), distance)
                        ?.Sum(face => face.GetArea()) ?? 0;
                    if (common >= areaA - areaTolerance && common >= areaB - areaTolerance)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// The glue gate (issue #37 follow-on): glue is safe only on gap-free
        /// input (near-coincident faces beyond tolerance show up as gaps). Prefers
        /// the native validation report - the safety net this feature is built on -
        /// and falls back to the pure-managed naked-edge check when the native
        /// validator is unavailable. Non-manifold (shared-wall) edges, which are
        /// exactly what glue accelerates, never block it. Adds a Warning (not an
        /// Error, so the glue-off success still reads as success) when it skips.
        /// </summary>
        private static bool IsInputCleanForGlue(List<Face3D> face3Ds, OcctBuildOptions options, OcctCellComplexResult result)
        {
            // Native gate: sew the soup and run the kernel watertightness check.
            OcctCellComplexResult validateResult = new OcctCellComplexResult();
            try
            {
                if (OcctShapeBuilder.TryValidateFaces(face3Ds, true, options, validateResult, out OcctValidationReport report) && report != null)
                {
                    if (report.IsWatertight)
                    {
                        return true;
                    }

                    result.AddDiagnostic(
                        OcctDiagnosticSeverity.Warning,
                        "SAM_OCCT_GLUE_SKIPPED",
                        string.Format("BOP glue ({0}) was requested but native validation found {1} naked (free) edge(s); building without glue to avoid corrupting near-coincident faces.", options.GlueMode, report.CountOf(OcctValidationIssueCategory.NakedEdge)));
                    return false;
                }
            }
            finally
            {
                validateResult.Dispose();
            }

            // Managed fallback (no native validator): the welded-edge naked-edge check.
            OcctOpenShellAnalysis.WatertightnessSummary summary = OcctOpenShellAnalysis.AnalyzeWatertightness(face3Ds, options);
            if (summary.IsCleanForGlue)
            {
                return true;
            }

            result.AddDiagnostic(
                OcctDiagnosticSeverity.Warning,
                "SAM_OCCT_GLUE_SKIPPED",
                string.Format("BOP glue ({0}) was requested but the input has {1} naked (free) edge(s); building without glue to avoid corrupting near-coincident faces.", options.GlueMode, summary.NakedEdgeCount));
            return false;
        }

        /// <summary>
        /// The BOP-glue cell-complex build (issue #37 follow-on). Gated on a clean
        /// watertightness report (glue corrupts merely-near-coincident
        /// faces), then run natively via the _ex entry point in an isolated result
        /// so a degrade (dirty input, glued build failure, or a native build
        /// predating the glue ABI) leaves no Error diagnostics on the caller's
        /// result; only a fully successful glued build is merged back and only
        /// then is <c>true</c> returned, so the caller falls through to the
        /// glue-off path otherwise.
        /// </summary>
        private static bool TryGluedBuild(List<Face3D> face3Ds, OcctBuildOptions options, OcctCellComplexResult result)
        {
            // Gate: glue corrupts merely-near-coincident faces, so it must run only
            // on input with no gaps (naked edges). Non-manifold edges - the shared
            // walls glue exists to accelerate - are fine and do NOT block it.
            if (!IsInputCleanForGlue(face3Ds, options, result))
            {
                return false;
            }

            OcctCellComplexResult glueResult = new OcctCellComplexResult();
            OcctTopology topology = null;
            try
            {
                if (!OcctShapeBuilder.TryCreateCellComplexGlued(face3Ds, options.GlueMode, options, glueResult, out topology)
                    || !OcctShapeBuilder.TryDecode(topology, options, glueResult))
                {
                    // Propagate native availability so graceful-degradation
                    // reporting stays accurate, then degrade with a Warning (not
                    // an Error, which would make the later glue-off success read
                    // as a failure).
                    result.NativeAvailable = glueResult.NativeAvailable;
                    result.NativeVersion = glueResult.NativeVersion;
                    result.AddDiagnostic(
                        OcctDiagnosticSeverity.Warning,
                        "SAM_OCCT_GLUE_DEGRADED",
                        string.Format("BOP glue ({0}) did not complete (the native build may predate the glue ABI v3); building without glue.", options.GlueMode));
                    return false;
                }

                result.NativeAvailable = true;
                result.NativeVersion = glueResult.NativeVersion;
                foreach (OcctCell cell in glueResult.Cells)
                {
                    result.AddCell(cell);
                }

                if (options.RetainTopology)
                {
                    result.Topology = topology;
                    topology = null; // ownership transferred to the caller's result
                }

                result.BuildFaceAdjacencies();
                result.AddDiagnostic(
                    OcctDiagnosticSeverity.Info,
                    "SAM_OCCT_GLUE_SUCCESS",
                    string.Format("Built the cell complex with BOP glue ({0}) on validated-clean input.", options.GlueMode));
                return true;
            }
            finally
            {
                topology?.Dispose();
                glueResult.Dispose();
            }
        }

        /// <summary>
        /// Reports why a cell-complex build failed to close (issue #37 follow-on).
        /// When <c>ValidateInput</c> is set and the native library is available,
        /// the input face soup is sewn and validated so the diagnostics carry
        /// kernel-grade located issues (naked edges with XYZ, self-intersections) -
        /// the teeth behind <c>ValidateInput</c>. Falls back to the pure-managed
        /// naked-edge analysis when native validation is unavailable or disabled.
        /// </summary>
        private static void ReportInputDiagnostics(List<Face3D> face3Ds, OcctBuildOptions options, OcctCellComplexResult result)
        {
            if (options.ValidateInput)
            {
                OcctCellComplexResult validateResult = new OcctCellComplexResult();
                try
                {
                    if (OcctShapeBuilder.TryValidateFaces(face3Ds, true, options, validateResult, out OcctValidationReport report) && report != null)
                    {
                        EmitValidationDiagnostics(report, result);
                        return;
                    }
                }
                finally
                {
                    validateResult.Dispose();
                }
            }

            // Managed fallback: the welded-edge naked-edge analysis, which needs
            // no native library.
            OcctOpenShellAnalysis.Report(face3Ds, options, result);
        }

        private static void EmitValidationDiagnostics(OcctValidationReport report, OcctCellComplexResult result)
        {
            if (report.IsWatertight && report.IsValid)
            {
                result.AddDiagnostic(
                    OcctDiagnosticSeverity.Info,
                    "SAM_OCCT_VALIDATE_SUCCESS",
                    "Native validation found the sewn input valid and watertight, so OCCT failed to close it for another reason (e.g. a sliver below tolerance).");
                return;
            }

            int nakedCount = report.CountOf(OcctValidationIssueCategory.NakedEdge);
            OcctValidationIssue sample = report.IssuesOf(OcctValidationIssueCategory.NakedEdge).FirstOrDefault();
            Point3D location = sample?.Location;
            int selfIntersections = report.CountOf(OcctValidationIssueCategory.SelfIntersection);

            result.AddDiagnostic(
                OcctDiagnosticSeverity.Warning,
                "SAM_OCCT_VALIDATE_INPUT",
                string.Format(
                    "Native validation of the input: {0}, {1}; {2} naked edge(s){3}, {4} self-intersection(s). This is why OCCT could not build a closed volume.",
                    report.IsValid ? "valid" : "INVALID",
                    report.IsWatertight ? "watertight" : "NOT watertight",
                    nakedCount,
                    location == null ? string.Empty : string.Format(" (e.g. near ({0:0.###}, {1:0.###}, {2:0.###}))", location.X, location.Y, location.Z),
                    selfIntersections));
        }

        public static bool TryTriangulate(IEnumerable<Face3D> face3Ds, OcctBuildOptions options, double linearDeflection, double angularDeflection, bool relativeDeflection, OcctCellComplexResult result, out List<Triangle3D> triangles)
        {
            triangles = new List<Triangle3D>();

            if (!OcctNativeInputBuilder.TryBuild(face3Ds, options, result, out OcctNativeInput input))
            {
                return false;
            }

            return TryTriangulateCore(input, options, linearDeflection, angularDeflection, relativeDeflection, result, out triangles);
        }

        public static bool TryTriangulate(IEnumerable<IReadOnlyList<Point3D>> boundaryLoops, OcctBuildOptions options, double linearDeflection, double angularDeflection, bool relativeDeflection, OcctCellComplexResult result, out List<Triangle3D> triangles)
        {
            triangles = new List<Triangle3D>();

            if (!OcctNativeInputBuilder.TryBuild(boundaryLoops, options, result, out OcctNativeInput input))
            {
                return false;
            }

            return TryTriangulateCore(input, options, linearDeflection, angularDeflection, relativeDeflection, result, out triangles);
        }

        private static bool TryTriangulateCore(OcctNativeInput input, OcctBuildOptions options, double linearDeflection, double angularDeflection, bool relativeDeflection, OcctCellComplexResult result, out List<Triangle3D> triangles)
        {
            triangles = new List<Triangle3D>();

            IntPtr resultHandle = IntPtr.Zero;
            try
            {
                int status = OcctNativeMethods.sam_occt_triangulate(
                    input.Coordinates,
                    input.Coordinates.Length / 3,
                    input.LoopPointCounts,
                    input.LoopPointCounts.Length,
                    input.FaceLoopCounts,
                    input.FaceCount,
                    linearDeflection,
                    angularDeflection,
                    relativeDeflection ? 1 : 0,
                    options.Tolerance,
                    out resultHandle);

                result.NativeAvailable = true;
                result.NativeVersion = OcctNativeMethods.AbiVersionString;

                if (status != 0)
                {
                    result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_TRIANGULATE_NATIVE_FAILED", string.Format("Native OCCT triangulation returned status {0}.", status));
                    return false;
                }

                int cellCount = OcctNativeMethods.sam_occt_result_cell_count(resultHandle);
                for (int cellIndex = 0; cellIndex < cellCount; cellIndex++)
                {
                    triangles.AddRange(DecodeTriangle3Ds(resultHandle, cellIndex));
                }

                if (triangles.Count == 0)
                {
                    result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_TRIANGULATE_NO_FACES", "Native OCCT triangulation did not return any planar triangles.");
                    return false;
                }

                result.AddDiagnostic(OcctDiagnosticSeverity.Info, "SAM_OCCT_TRIANGULATE_SUCCESS", string.Format("Decoded {0} planar triangle(s).", triangles.Count));
                return true;
            }
            catch (DllNotFoundException exception)
            {
                result.NativeAvailable = false;
                result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_NATIVE_MISSING", string.Format("Native OCCT library '{0}' was not found. {1}", global::SAM.Core.OCCT.Query.NativeLibraryName(), exception.Message));
                return false;
            }
            catch (EntryPointNotFoundException exception)
            {
                result.NativeAvailable = false;
                result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_NATIVE_ENTRYPOINT_MISSING", exception.Message);
                return false;
            }
            finally
            {
                if (resultHandle != IntPtr.Zero)
                {
                    try
                    {
                        OcctNativeMethods.sam_occt_free_result(resultHandle);
                    }
                    catch
                    {
                    }
                }
            }
        }

        public static bool TryMergeCoplanar(IEnumerable<Face3D> face3Ds, OcctBuildOptions options, double angularTolerance, OcctCellComplexResult result, out List<Face3D> merged)
        {
            merged = new List<Face3D>();

            if (!OcctNativeInputBuilder.TryBuild(face3Ds, options, result, out OcctNativeInput input))
            {
                return false;
            }

            IntPtr resultHandle = IntPtr.Zero;
            try
            {
                int status = OcctNativeMethods.sam_occt_merge_coplanar(
                    input.Coordinates,
                    input.Coordinates.Length / 3,
                    input.LoopPointCounts,
                    input.LoopPointCounts.Length,
                    input.FaceLoopCounts,
                    input.FaceCount,
                    options.Tolerance,
                    angularTolerance,
                    out resultHandle);

                result.NativeAvailable = true;
                result.NativeVersion = OcctNativeMethods.AbiVersionString;

                if (status != 0)
                {
                    result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_MERGE_COPLANAR_NATIVE_FAILED", string.Format("Native OCCT coplanar merge returned status {0}.", status));
                    return false;
                }

                int cellCount = OcctNativeMethods.sam_occt_result_cell_count(resultHandle);
                for (int cellIndex = 0; cellIndex < cellCount; cellIndex++)
                {
                    List<OcctCellFace> faces = DecodeFaces(resultHandle, cellIndex, result);
                    if (faces == null)
                    {
                        continue;
                    }

                    foreach (OcctCellFace face in faces)
                    {
                        if (face?.Face3D != null)
                        {
                            merged.Add(face.Face3D);
                        }
                    }
                }

                if (merged.Count == 0)
                {
                    result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_MERGE_COPLANAR_NO_FACES", "Native OCCT coplanar merge did not return any faces.");
                    return false;
                }

                // ABI v4 (observational): snapshot the merge history (hand-built sew map
                // merged with UnifySameDomain::History) while the handle is alive. The
                // merged faces were decoded above in the same cell-major/face-minor order
                // the history's output ordinals index.
                result.History = OcctHistory.Capture(resultHandle);

                result.AddDiagnostic(OcctDiagnosticSeverity.Info, "SAM_OCCT_MERGE_COPLANAR_SUCCESS", string.Format("Merged into {0} face(s).", merged.Count));
                return true;
            }
            catch (DllNotFoundException exception)
            {
                result.NativeAvailable = false;
                result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_NATIVE_MISSING", string.Format("Native OCCT library '{0}' was not found. {1}", global::SAM.Core.OCCT.Query.NativeLibraryName(), exception.Message));
                return false;
            }
            catch (EntryPointNotFoundException exception)
            {
                result.NativeAvailable = false;
                result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_NATIVE_ENTRYPOINT_MISSING", exception.Message);
                return false;
            }
            finally
            {
                if (resultHandle != IntPtr.Zero)
                {
                    try
                    {
                        OcctNativeMethods.sam_occt_free_result(resultHandle);
                    }
                    catch
                    {
                    }
                }
            }
        }

        internal static bool DecodeResult(IntPtr resultHandle, OcctCellComplexResult result)
        {
            int cellCount = OcctNativeMethods.sam_occt_result_cell_count(resultHandle);
            if (cellCount <= 0)
            {
                result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_NO_CELLS", "Native OCCT result did not contain any cells.");
                return false;
            }

            for (int cellIndex = 0; cellIndex < cellCount; cellIndex++)
            {
                List<OcctCellFace> faces = DecodeFaces(resultHandle, cellIndex, result);
                if (faces == null || faces.Count == 0)
                {
                    result.AddDiagnostic(OcctDiagnosticSeverity.Warning, "SAM_OCCT_CELL_NO_FACES", "Native OCCT cell did not contain any decodable faces.", cellIndex);
                    continue;
                }

                List<Face3D> face3Ds = faces.ConvertAll(x => x.Face3D);
                Shell shell = new Shell(face3Ds);
                double volume = OcctNativeMethods.sam_occt_result_cell_volume(resultHandle, cellIndex);
                Point3D center = DecodeCellCenter(resultHandle, cellIndex);
                result.AddCell(new OcctCell(shell, volume, null, faces, center));
            }

            if (result.Cells.Count == 0)
            {
                result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_NO_SHELLS", "Native OCCT cells could not be converted to SAM shells.");
                return false;
            }

            result.BuildFaceAdjacencies();
            result.AddDiagnostic(OcctDiagnosticSeverity.Info, "SAM_OCCT_SUCCESS", string.Format("Decoded {0} OCCT cell(s).", result.Cells.Count));
            result.AddDiagnostic(OcctDiagnosticSeverity.Info, "SAM_OCCT_TOPOLOGY", string.Format("Decoded {0} shared OCCT face adjacency relation(s).", result.FaceAdjacencies.Count));
            result.AddDiagnostic(OcctDiagnosticSeverity.Info, "SAM_OCCT_CELL_CENTERS", string.Format("Decoded {0} OCCT cell center candidate(s).", result.Cells.Count(x => x.Center != null)));
            return true;
        }

        private static Point3D DecodeCellCenter(IntPtr resultHandle, int cellIndex)
        {
            int success = OcctNativeMethods.sam_occt_result_cell_center(resultHandle, cellIndex, out double x, out double y, out double z);
            if (success == 0 || double.IsNaN(x) || double.IsNaN(y) || double.IsNaN(z))
            {
                return null;
            }

            return new Point3D(x, y, z);
        }

        private static List<Triangle3D> DecodeTriangle3Ds(IntPtr resultHandle, int cellIndex)
        {
            int faceCount = OcctNativeMethods.sam_occt_result_cell_face_count(resultHandle, cellIndex);
            List<Triangle3D> triangle3Ds = new List<Triangle3D>();

            for (int faceIndex = 0; faceIndex < faceCount; faceIndex++)
            {
                // Each triangulated face is a single loop of three points.
                int pointCount = OcctNativeMethods.sam_occt_result_loop_point_count(resultHandle, cellIndex, faceIndex, 0);
                if (pointCount < 3)
                {
                    continue;
                }

                List<Point3D> points = new List<Point3D>();
                for (int pointIndex = 0; pointIndex < 3; pointIndex++)
                {
                    if (OcctNativeMethods.sam_occt_result_point(resultHandle, cellIndex, faceIndex, 0, pointIndex, out double x, out double y, out double z) != 0)
                    {
                        points.Add(new Point3D(x, y, z));
                    }
                }

                if (points.Count != 3)
                {
                    continue;
                }

                try
                {
                    triangle3Ds.Add(new Triangle3D(points[0], points[1], points[2]));
                }
                catch
                {
                    // Skip degenerate (collinear/coincident) triangles.
                }
            }

            return triangle3Ds;
        }

        private static List<OcctCellFace> DecodeFaces(IntPtr resultHandle, int cellIndex, OcctCellComplexResult result)
        {
            int faceCount = OcctNativeMethods.sam_occt_result_cell_face_count(resultHandle, cellIndex);
            List<OcctCellFace> faces = new List<OcctCellFace>();

            for (int faceIndex = 0; faceIndex < faceCount; faceIndex++)
            {
                List<IClosedPlanar3D> loops = DecodeLoops(resultHandle, cellIndex, faceIndex, out var ring);
                if (loops == null || loops.Count == 0)
                {
                    continue;
                }

                Face3D face3D = Face3D.Create(loops);
                if (face3D == null)
                {
                    result.AddDiagnostic(OcctDiagnosticSeverity.Warning, "SAM_OCCT_FACE_DECODE_FAILED", "OCCT face loops could not be converted to a SAM Face3D.", cellIndex);
                    continue;
                }

                int topologyKey = OcctNativeMethods.sam_occt_result_face_key(resultHandle, cellIndex, faceIndex);
                faces.Add(new OcctCellFace(face3D, topologyKey) { NativeRing = ring });
            }

            if (faces.Count != faceCount)
                foreach (var face in faces) face.NativeRing = null;
            return faces;
        }

        private static List<IClosedPlanar3D> DecodeLoops(IntPtr resultHandle, int cellIndex, int faceIndex, out List<Point3D> ring)
        {
            ring = null;
            int loopCount = OcctNativeMethods.sam_occt_result_face_loop_count(resultHandle, cellIndex, faceIndex);
            List<IClosedPlanar3D> loops = new List<IClosedPlanar3D>();

            for (int loopIndex = 0; loopIndex < loopCount; loopIndex++)
            {
                int pointCount = OcctNativeMethods.sam_occt_result_loop_point_count(resultHandle, cellIndex, faceIndex, loopIndex);
                if (pointCount < 3)
                {
                    continue;
                }

                List<Point3D> points = new List<Point3D>();
                for (int pointIndex = 0; pointIndex < pointCount; pointIndex++)
                {
                    int success = OcctNativeMethods.sam_occt_result_point(resultHandle, cellIndex, faceIndex, loopIndex, pointIndex, out double x, out double y, out double z);
                    if (success == 0)
                    {
                        continue;
                    }

                    points.Add(new Point3D(x, y, z));
                }

                if (points.Count >= 3)
                {
                    if (loopCount == 1 && points.Count == pointCount) ring = points;
                    loops.Add(new Polygon3D(points));
                }
            }

            return loops.Where(x => x != null).ToList();
        }
    }
}
