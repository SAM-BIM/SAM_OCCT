// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using System.Collections.Generic;

namespace SAM.Geometry.OCCT.Solver
{
    /// <summary>
    /// Stage B (conditioning half) - the managed fabrication passes that grow geometry so the kernel
    /// can close cells: extend walls sideways to meet each other (close the plan loop), extend walls
    /// up/down to their caps, then grow the caps out to the walls
    /// (docs/TRUE_3D_PANEL_SOLVER_IMPLEMENTATION_PLAN.md §D/§F). A thin orchestrator over the existing
    /// <see cref="Panel3DSnapSolver"/> extend/fill statics, run over a panel list whose per-panel
    /// <c>MaxExtend</c> was carried by source identity through <see cref="SnapStage"/> (so each wall's
    /// reach follows the source the caller set it on, not a list position).
    /// </summary>
    public static class ConditionStage
    {
        /// <summary>The conditioning flags/overshoots, mirroring the <see cref="Panel3DSnapSolver"/> properties.</summary>
        public class Settings
        {
            public bool ExtendWallsToWalls { get; set; } = true;

            public double WallExtendOvershoot { get; set; } = 0.05;

            public bool ExtendToCaps { get; set; } = true;

            public double ExtendOvershoot { get; set; } = 0.05;

            public double RoofOvershoot { get; set; } = 0.5;

            public bool ExtendToRoofs { get; set; } = true;

            public bool FillCapsToWalls { get; set; } = true;

            public double FillMargin { get; set; } = 0.5;

            public double FillOvershoot { get; set; } = 0.05;

            /// <summary>P3 §5.2-§5.3: per-edge evidence-based cap growth. See <see cref="Panel3DSnapSolver.DirectionalCapGrow"/>.</summary>
            public bool DirectionalCapGrow { get; set; } = false;

            /// <summary>How far level grouping may have moved a cap off the walls standing at it (<see cref="Panel3DSnapSolver.BucketBetweenLevels"/>);
            /// 0 (the default) when levels are not grouped.</summary>
            internal double LevelTravel { get; set; }

            /// <summary>Original-source lineage for the residual cap-edge closure and the stretches of stepped walls; null (the default) leaves both unchanged.
            /// Set by <see cref="Panel3DSnapSolver.Execute"/> on the one-step, untilted, uniform path only.</summary>
            internal ResidualContactLineage ResidualContactLineage { get; set; }

            /// <summary>Which floor/roof openings stay open, in the frame of the panels; null (the default) closes them all.</summary>
            internal CapOpenings CapOpenings { get; set; }
        }

        /// <summary>
        /// Runs the extend/fill passes over <paramref name="panels"/> in place, in the same order and with the
        /// same semantics as the pre-Phase-2 inline Step 2 (walls-to-walls, then walls-to-caps, then
        /// caps-to-walls). Expects <paramref name="panels"/> already in the canonical Z-up frame when the level
        /// is tilted (the façade handles the transform).
        /// </summary>
        /// <param name="extendRecords">Optional E3 observability sink: when non-null, each applied extend/fill
        /// mutation appends one <see cref="ExtendRecord"/> (which panel, which edge, from where to where,
        /// toward what target). Recording only - a null sink is byte-identical to the pre-E3 behaviour.</param>
        public static void Condition(List<SnappedPanel> panels, Settings settings, ToleranceBudget tolerances, List<ExtendRecord> extendRecords = null)
        {
            if (panels == null || panels.Count == 0)
            {
                return;
            }

            Settings s = settings ?? new Settings();
            ToleranceBudget tol = tolerances ?? new ToleranceBudget();

            // Walls first: close the plan loop.
            if (s.ExtendWallsToWalls)
            {
                Panel3DSnapSolver.ExtendWalls(panels, tol.VerticalAngle, s.WallExtendOvershoot, tol.Distance, extendRecords);
            }

            // Extend walls up to the floor/roof above and down to the floor below.
            if (s.ExtendToCaps)
            {
                Panel3DSnapSolver.Extend(panels, tol.VerticalAngle, s.ExtendOvershoot, tol.Distance, s.RoofOvershoot, s.ExtendToRoofs, extendRecords, System.Math.Max(0, s.LevelTravel));

                // That extend reads one height per wall: a stretch behind a step of a joined wall still needs its own cap.
                SteppedWallContact.Apply(panels, s.ResidualContactLineage, tol.VerticalAngle, s.ExtendOvershoot, tol.Distance, extendRecords);
            }

            // Then grow the caps out to the now-closed walls.
            if (s.FillCapsToWalls)
            {
                Panel3DSnapSolver.FillCore(panels, tol.VerticalAngle, s.FillMargin, tol.Distance, s.FillOvershoot, extendRecords, s.DirectionalCapGrow, s.ResidualContactLineage, s.CapOpenings);
            }
        }
    }
}
