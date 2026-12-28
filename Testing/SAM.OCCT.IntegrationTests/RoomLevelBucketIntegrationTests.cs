// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Analytical.Solver;
using SAM.Core;
using SAM.Geometry.OCCT;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using M = System.Math;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>bucketBetweenLevels_ on SolveRooms: levels of connected rooms closer than the bucket become one level, or all stay.</summary>
    public class RoomLevelBucketIntegrationTests
    {
        private static Point3D P(double x, double y, double z) => new Point3D(x, y, z);
        private static Panel Face(PanelType type, params Point3D[] points) =>
            Analytical.Create.Panel((Construction)null, type, new Face3D(new Polygon3D(points)));
        private static List<Point3D> Points(Panel panel) => ((ISegmentable3D)panel.GetFace3D().GetExternalEdge3D()).GetPoints();
        private static List<Panel> Pose(IEnumerable<Panel> panels, Func<Point3D, Point3D> pose) =>
            panels.Select(p => Analytical.Create.Panel(p.Guid, p, new Face3D(new Polygon3D(Points(p).Select(pose).ToList())))).ToList();

        // A box with separate floor heights along y (ramp) and roof heights along x (mono-pitch). Panels: floor, roof, four walls.
        private static List<Panel> Box(double a, double b, double c, double d, double low, double top, double pitch = 0, double ramp = 0) => new List<Panel>
        {
            Face(PanelType.FloorExposed, P(a,c,low), P(a,d,low+ramp), P(b,d,low+ramp), P(b,c,low)),
            Face(PanelType.Roof, P(a,c,top), P(b,c,top+pitch), P(b,d,top+pitch), P(a,d,top)),
            Face(PanelType.WallExternal, P(a,c,low), P(b,c,low), P(b,c,top+pitch), P(a,c,top)),
            Face(PanelType.WallExternal, P(b,d,low+ramp), P(a,d,low+ramp), P(a,d,top), P(b,d,top+pitch)),
            Face(PanelType.WallExternal, P(a,d,low+ramp), P(a,c,low), P(a,c,top), P(a,d,top)),
            Face(PanelType.WallExternal, P(b,c,low), P(b,d,low+ramp), P(b,d,top+pitch), P(b,c,top+pitch))
        };

        private static List<Panel> Gable(double a, double b, double c, double d, double low, double eave, double ridge)
        {
            double m = (c + d) / 2;
            return new List<Panel>
            {
                Face(PanelType.FloorExposed, P(a,c,low), P(a,d,low), P(b,d,low), P(b,c,low)),
                Face(PanelType.Roof, P(a,c,eave), P(b,c,eave), P(b,m,ridge), P(a,m,ridge)),
                Face(PanelType.Roof, P(a,m,ridge), P(b,m,ridge), P(b,d,eave), P(a,d,eave)),
                Face(PanelType.WallExternal, P(a,c,low), P(b,c,low), P(b,c,eave), P(a,c,eave)),
                Face(PanelType.WallExternal, P(b,d,low), P(a,d,low), P(a,d,eave), P(b,d,eave)),
                Face(PanelType.WallExternal, P(a,d,low), P(a,c,low), P(a,c,eave), P(a,m,ridge), P(a,d,eave)),
                Face(PanelType.WallExternal, P(b,c,low), P(b,d,low), P(b,d,eave), P(b,m,ridge), P(b,c,eave))
            };
        }

        // Five lower rooms in a row. Rooms above the outer two fix 10 and 13.05 m through their shared slabs.
        private static List<Panel> Row(double[] floors, double[] tops = null, int above = 2, double upperPitch = 0, double upperDrift = 0)
        {
            var panels = new List<Panel>();
            for (int i = 0; i < 5; i++)
                panels.AddRange(Box(4.2 * i, 4.2 * i + 4, 0, 3, 10 + floors[i], 13 + (tops ?? floors)[i]));
            panels.AddRange(Box(0, 4, 0, 3, 13.1, 16.1, upperPitch));
            if (above > 1) panels.AddRange(Box(16.8, 20.8, 0, 3, 13.1 + upperDrift, 16.1 + upperDrift));
            return panels;
        }

        private static List<Panel> Load(string name) => SAM.Core.Convert.ToSAM(System.IO.Path.Combine(
            AppContext.BaseDirectory, "Fixtures", name)).OfType<Panel>().ToList();

        private sealed class Reading
        {
            internal List<(double Low, double High, double Volume)> Rooms;
            internal HashSet<(int, int)> Walls = new HashSet<(int, int)>(), Slabs = new HashSet<(int, int)>();
        }

        // Rooms are matched by the interior points of the unmerged result, never by order.
        private static Reading Read(AdjacencyCluster cluster, List<Point3D> seeds, Func<Point3D, double> height)
        {
            Assert.Equal(seeds.Count, cluster.GetSpaces().Count);
            var spaces = seeds.Select(p => Assert.Single(cluster.GetSpaces(p, false))).ToList();
            var ids = spaces.Select((s, i) => (s.Guid, i)).ToDictionary(x => x.Guid, x => x.i);
            Assert.Equal(seeds.Count, ids.Count);
            var reading = new Reading { Rooms = spaces.Select(s =>
            {
                var shell = cluster.Shell(s);
                Assert.True(shell.IsClosed(Tolerance.Distance));
                var z = shell.Face3Ds.SelectMany(f => ((ISegmentable3D)f.GetExternalEdge3D()).GetPoints()).Select(height).ToList();
                return (z.Min(), z.Max(), RoomVolume.Of(shell));
            }).ToList() };
            foreach (var panel in cluster.GetPanels())
            {
                var owners = cluster.GetSpaces(panel).Select(s => ids[s.Guid]).OrderBy(i => i).ToList();
                if (owners.Count == 2)
                    (panel.PanelType.PanelGroup() == PanelGroup.Wall ? reading.Walls : reading.Slabs).Add((owners[0], owners[1]));
            }
            return reading;
        }

        // Solves twice and checks what holds for every accepted or refused merge.
        private static (RoomWorkflow Result, Reading Before, Reading After, List<Point3D> Seeds) Solve(List<Panel> input, double bucket, Func<Point3D, double> height = null)
        {
            height = height ?? (p => p.Z);
            var snapshot = input.Select(p => p.ToJsonObject().ToString()).ToArray();
            var off = RoomWorkflow.SolveAligned(input, RoomMethod.RoomSkins, 0, false, null, 0);
            Assert.True(off.Cluster != null, off.Failure);
            Assert.Null(off.Alignment);
            var seeds = off.Cluster.GetSpaces().Select(s => off.Cluster.Shell(s).InternalPoint3D()).ToList();
            var before = Read(off.Cluster, seeds, height);

            var result = RoomWorkflow.SolveAligned(input, RoomMethod.RoomSkins, 0, false, null, bucket);

            Assert.True(result.Cluster != null, result.Failure);
            var after = Read(result.Cluster, seeds, height);
            Assert.True(before.Walls.SetEquals(after.Walls));
            Assert.True(before.Slabs.SetEquals(after.Slabs));
            Assert.Equal(snapshot, input.Select(p => p.ToJsonObject().ToString()).ToArray());
            return (result, before, after, seeds);
        }

        private static void AssertKept((RoomWorkflow Result, Reading Before, Reading After, List<Point3D> Seeds) solve, string reason)
        {
            Assert.Null(solve.Result.Alignment);
            Assert.Contains(solve.Result.Warnings, w => w.StartsWith("Skipped alignment 'bucketBetweenLevels_'. Kept original result.") && w.Contains(reason));
            for (int i = 0; i < solve.Before.Rooms.Count; i++)
            {
                Assert.Equal(solve.Before.Rooms[i].Low, solve.After.Rooms[i].Low, 6);
                Assert.Equal(solve.Before.Rooms[i].High, solve.After.Rooms[i].High, 6);
                Assert.Equal(solve.Before.Rooms[i].Volume, solve.After.Rooms[i].Volume, 6);
            }
        }

        [SkippableTheory]
        [InlineData(.15, false)]
        [InlineData(.2133, false)]
        [InlineData(.2134, true)]
        [InlineData(.37, true)]
        public void SolveAligned_BucketOnTiltedMovedRow_MergesTheWholeGroupOrNothing(double bucket, bool merged)
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            // Arrange: tilted, moved and reversed, with a pitched roof upstairs.
            double c = M.Cos(.32), s = M.Sin(.32);
            var input = Pose(Row(new[] { 0, .0672, .0876, .2134, 0 }, upperPitch: .12), p => P(c*p.X + s*p.Z + 41, p.Y - 13, c*p.Z - s*p.X + 11));
            input.Reverse();
            double Height(Point3D p) => s*(p.X - 41) + c*(p.Z - 11);

            // Act
            var solve = Solve(input, bucket, Height);

            // Assert
            if (!merged)
            {
                AssertKept(solve, "The smallest bucketBetweenLevels_ that merges them is 0.213400 m.");
                return;
            }
            Assert.StartsWith("bucketBetweenLevels_ ", solve.Result.Alignment);
            Assert.Contains("Merged levels 0.000000, 0.067200, 0.087600, 0.213400 m to 0.000000 m. Moved 3 of 5", solve.Result.Alignment);
            Assert.Contains("Merged levels 3.050000, 3.067200, 3.087600, 3.213400 m to 3.050000 m. Moved 3 of 7", solve.Result.Alignment);
            Assert.All(solve.After.Rooms.Where(r => r.Low < 12), r => { Assert.Equal(10, r.Low, 6); Assert.Equal(13.05, r.High, 6); });
            Assert.Equal(solve.Before.Rooms.Where(r => r.Low > 12).Select(r => (M.Round(r.Low, 6), M.Round(r.High, 6), M.Round(r.Volume, 6))),
                solve.After.Rooms.Where(r => r.Low > 12).Select(r => (M.Round(r.Low, 6), M.Round(r.High, 6), M.Round(r.Volume, 6))));
        }

        [SkippableTheory]
        [InlineData("one room")]
        [InlineData("equal drift")]
        [InlineData("floors only")]
        [InlineData("ceilings only")]
        [InlineData("one room already level")]
        [InlineData("whole millimetres")]
        [InlineData("micrometre noise")]
        [InlineData("step within bucket")]
        [InlineData("one room above")]
        [InlineData("single neighbour")]
        [InlineData("detached annex")]
        [InlineData("detached deeper room")]
        [InlineData("detached gable")]
        [InlineData("mono-pitch")]
        [InlineData("eave near flat ceiling")]
        [InlineData("higher flat roof")]
        [InlineData("double height")]
        [InlineData("ramp")]
        public void SolveAligned_BucketOnDriftedRow_AlignsRowAndKeepsOtherShapes(string scenario)
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            var drift = new[] { 0, .0672, .0876, .2134, 0 };
            List<Panel> extra = null;
            var input = Row(drift);
            switch (scenario)
            {
                case "one room": input = Row(new[] { 0, 0, .0273, 0, 0 }); break;
                case "equal drift": input = Row(new[] { 0, .0273, .0273, .0273, 0 }); break;
                case "floors only": input = Row(new[] { 0, .0273, .0512, .0131, 0 }, new double[5]); break;
                case "ceilings only": input = Row(new double[5], new[] { 0, .0273, .0512, .0131, 0 }); break;
                case "one room already level": input = Row(new[] { 0, 0, .0672, .2134, 0 }); break;
                case "whole millimetres": input = Row(new[] { 0, .067, .088, .213, 0 }); break;
                case "micrometre noise": input = Row(new[] { 0, .0672, .217202, .3134, 0 }); break;
                case "step within bucket": input = Row(new[] { 0, .15, .15, .3, 0 }); break;
                case "one room above": input = Row(drift, above: 1); break;
                case "single neighbour": input.AddRange(Box(4.2, 8.2, 3.2, 6, 10.0672, 13.0672)); break;
                case "detached annex": extra = Box(30, 34, 0, 3, 10.1, 13.1); break;
                case "detached deeper room": extra = Box(30, 34, 0, 3, 8.5, 13); break;
                case "detached gable": extra = Gable(30, 34, 0, 3, 10, 13, 14); break;
                case "mono-pitch": extra = Box(4.2, 8.2, 3.2, 6, 10, 13, 1); break;
                case "eave near flat ceiling": extra = Box(4.2, 8.2, 3.2, 6, 10, 13.0273, .6); break;
                case "higher flat roof": extra = Box(4.2, 8.2, 3.2, 6, 10, 13.6); break;
                case "double height": extra = Box(21, 25, 0, 3, 10, 16.1); break;
                case "ramp": extra = Box(4.2, 8.2, 3.2, 6, 10, 13.05, ramp: .3); break;
            }
            if (extra != null) input.AddRange(extra);

            var solve = Solve(input, .37);

            Assert.True(solve.Result.Alignment != null, string.Join(" ", solve.Result.Warnings));
            var seeds = Enumerable.Range(0, 5).Select(i => P(4.2 * i + 2, 1.5, 11.5)).ToList();
            foreach (var seed in seeds)
            {
                var box = solve.Result.Cluster.Shell(Assert.Single(solve.Result.Cluster.GetSpaces(seed, false))).GetBoundingBox();
                Assert.Equal(10, box.Min.Z, 6);
                Assert.Equal(13.05, box.Max.Z, 6);
            }
            if (extra == null) return;
            // The other room keeps every height it had without the bucket.
            var centre = P(extra.SelectMany(Points).Average(p => p.X), extra.SelectMany(Points).Average(p => p.Y), 11.5);
            int kept = solve.Seeds.FindIndex(p => p.Distance(centre) < 3);
            Assert.Equal(solve.Before.Rooms[kept].Low, solve.After.Rooms[kept].Low, 6);
            Assert.Equal(solve.Before.Rooms[kept].High, solve.After.Rooms[kept].High, 6);
            Assert.Equal(solve.Before.Rooms[kept].Volume, solve.After.Rooms[kept].Volume, 4);
        }

        [SkippableTheory]
        [InlineData("terrace", .37, "0.900200 m of movement is needed. No larger")]
        [InlineData("beyond a storey", 5, "two levels of the same room")]
        [InlineData("closed void", .37, "a ceiling and the floor above it would meet")]
        [InlineData("reach", .37, "MaxExtend of 0.21 m")]
        [InlineData("weight on wall", .37, "explicit Weight")]
        public void SolveAligned_BucketCannotMergeSafely_KeepsEveryRoom(string scenario, double bucket, string reason)
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            var input = Row(new[] { 0, .0672, .0876, .2134, 0 });
            if (scenario == "terrace") input = Row(new[] { 0, .3003, .6007, .9002, 0 });
            // The ceiling below the void would have to rise from 13 to 13.25 m, past the floor at 13.2 m.
            if (scenario == "closed void")
                input = Box(0, 4, 0, 3, 10, 13).Concat(Box(4.2, 12, 0, 3, 10, 13.25)).Concat(Box(0, 4, 0, 3, 13.2, 16)).ToList();
            if (scenario == "reach") Assert.True(input[18].SetValue(SolverParameter.MaxExtend, .21));
            if (scenario == "weight on wall") Assert.True(input[20].SetValue(SolverParameter.Weight, 1d));

            AssertKept(Solve(input, bucket), reason);
        }

        [SkippableTheory]
        [InlineData(0, 0, 10, 10, 0)]
        [InlineData(0, 0, 100, 0, 100)]
        [InlineData(0, 0, 1000, -2000, 50)]
        [InlineData(0, 0, 500000, 200000, 0)]
        [InlineData(0, 23, 0, 0, 0)]
        [InlineData(9.4, 0, 10, 10, 20)]
        [InlineData(9.4, 0, 100, 0, 100)]
        [InlineData(9.4, 0, 1000, -2000, 50)]
        [InlineData(9.4, 0, 500000, 200000, 0)]
        [InlineData(9.4, 37, 500000, 200000, 20)]
        public void SolveAligned_TowersFixtureElsewhere_GivesTheSameMerge(double tilt, double turn, double x, double y, double z)
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            // Arrange: tilt about y, turn in plan, then move.
            double c = M.Cos(tilt * M.PI / 180), s = M.Sin(tilt * M.PI / 180), k = M.Cos(turn * M.PI / 180), n = M.Sin(turn * M.PI / 180);
            Point3D Place(Point3D p)
            {
                double u = c*p.X + s*p.Z;
                return P(k*u - n*p.Y + x, n*u + k*p.Y + y, c*p.Z - s*p.X + z);
            }
            var input = Pose(Load("whole-level-towers.sam"), Place);

            // Act
            var solve = Solve(input, .37, p => s*(k*(p.X - x) + n*(p.Y - y)) + c*(p.Z - z));

            // Assert
            Assert.True(solve.Result.Alignment != null, string.Join(" ", solve.Result.Warnings));
            double datum = solve.Before.Rooms.Min(r => r.Low);
            Assert.Equal(22, solve.After.Rooms.Count(r => M.Abs(r.Low - datum) < 1e-6 && M.Abs(r.High - datum - 3.01) < 1e-6));
            Assert.Equal(29.613, solve.After.Rooms.Sum(r => r.Volume) - solve.Before.Rooms.Sum(r => r.Volume), 2);
        }

        [SkippableFact]
        public void SolveAligned_SharedSlabAlmostFlat_KeepsEveryRoomAndNamesTheSlab()
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            // The only fixed level is a slab that is 1.5 micrometres out of level. Without it the ceilings would merge elsewhere.
            var input = Row(new[] { 0, .0672, .0876, .2134, .2134 }, above: 1, upperPitch: .12);
            input = input.Select((p, i) => i > 5 && i < 30 ? p : Pose(new[] { p }, q => q.Z < 12.9 || q.Z > 13.11 ? q : P(q.X, q.Y, q.Z + 1.5e-6 * q.X / 4))[0]).ToList();
            var solve = Solve(input, .37);
            AssertKept(solve, "the slab shared by two rooms");
            Assert.Contains(solve.Result.Warnings, w => w.Contains("is not flat"));
        }

        [SkippableFact]
        public void SolveAligned_SuggestedBucketFailsTheFullSolve_SaysSo()
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            var solve = Solve(Box(0, 4, 0, 3, 0, 3).Concat(Box(4.2, 8, 0, 3, .15, 3)).Concat(Box(8.2, 16, 0, 3, .3, 3)).ToList(), .16);
            AssertKept(solve, "but the full solve refuses that value: the floor at 0.000000 m is on or below the ground");
            Assert.DoesNotContain(solve.Result.Warnings, w => w.Contains("The smallest bucketBetweenLevels_ that merges them is"));
        }

        private static List<PanelType> OutsideFloors(RoomWorkflow result) => result.Cluster.GetPanels()
            .Where(p => p.PanelType.PanelGroup() == PanelGroup.Floor && result.Cluster.GetSpaces(p).Count == 1).Select(p => p.PanelType).ToList();

        // The wide room has most floor area, so its level is the target.
        [SkippableTheory]
        [InlineData("down to the ground", 0, .05, true, PanelType.SlabOnGrade)]
        [InlineData("off the ground", .05, 0, false, PanelType.SlabOnGrade)]
        [InlineData("down through zero", -.05, .05, true, PanelType.UndergroundSlab)]
        [InlineData("up through zero", .05, -.05, false, PanelType.UndergroundSlab)]
        public void SolveAligned_FloorsNearTheGround_MayReachItButNeverLeaveIt(string scenario, double wide, double narrow, bool merged, PanelType ground)
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            var solve = Solve(Box(0, 8, 0, 3, wide, 3).Concat(Box(8.2, 12, 0, 3, narrow, 3)).ToList(), .21);
            var types = OutsideFloors(solve.Result);
            Assert.Equal(2, types.Count);
            if (!merged)
            {
                AssertKept(solve, $"{scenario}|m is on or below the ground and would become exposed to air at".Split('|')[1]);
                Assert.Contains(solve.Result.Warnings, w => w.Contains("Kept levels 0.000000"));
                Assert.Equal(new[] { PanelType.FloorExposed, ground }.OrderBy(t => t), types.OrderBy(t => t));
                return;
            }
            Assert.All(types, t => Assert.Equal(ground, t));
            Assert.Contains($"now 0.000000 m: FloorExposed to {ground}", solve.Result.Alignment);
        }

        [SkippableFact]
        public void SolveAligned_SeveralStoreys_RefusesOnlyTheGroundGroup()
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            var input = Box(0, 3, 0, 3, 0, 3).Concat(Box(3.2, 12, 0, 3, .05, 3)).Concat(Box(0, 3, 0, 3, 3.1, 6.1)).Concat(Box(3.2, 12, 0, 3, 3.1, 6.15)).ToList();
            var solve = Solve(input, .21);
            Assert.Contains("Merged levels 6.100000, 6.150000 m to 6.150000 m.", solve.Result.Alignment);
            var kept = Assert.Single(solve.Result.Warnings, w => w.StartsWith("Kept levels"));
            Assert.StartsWith("Kept levels 0.000000, 0.050000 m as drawn: the floor at 0.000000 m is on or below the ground", kept);
            Assert.Equal(new[] { 0, .05 }, solve.After.Rooms.Select(r => M.Round(r.Low, 6)).Where(z => z < 1).OrderBy(z => z));
        }

        [SkippableFact]
        public void SolveAligned_StampedFloorOnTheGround_StaysAsDrawn()
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            var input = Box(0, 8, 0, 3, 0, 3).Concat(Box(8.2, 12, 0, 3, .05, 3)).Concat(Box(12.2, 16, 0, 3, .1, 3)).ToList();
            Assert.True(input[0].SetValue(SolverParameter.MaxExtend, 0d));
            var solve = Solve(input, .21);
            Assert.Equal(new[] { 0, .05, .05 }, solve.After.Rooms.Select(r => M.Round(r.Low, 6)).OrderBy(z => z));
            Assert.Single(OutsideFloors(solve.Result), t => t == PanelType.SlabOnGrade);
        }

        // Tilted, so that the ground crosses the floors. The drifted rooms move down in the first case and up in the second.
        [SkippableTheory]
        [InlineData(1, true)]
        [InlineData(-1, false)]
        public void SolveAligned_TiltedStoreyCrossingTheGround_NeverExposesAFloor(int direction, bool merged)
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            double c = M.Cos(.05), s = M.Sin(.05);
            var drift = new[] { 0, .0672, .0876, .2134, 0 }.Select(z => z * direction).ToArray();
            var input = Pose(Row(drift, new double[5]), p => P(c*(p.X - 9) + s*(p.Z - 10), p.Y, c*(p.Z - 10) - s*(p.X - 9)));
            double Ground(AdjacencyCluster cluster) => cluster.GetPanels()
                .Where(p => p.PanelType == PanelType.SlabOnGrade || p.PanelType == PanelType.UndergroundSlab).Sum(p => p.GetFace3D().GetArea());

            var solve = Solve(input, .37, p => c*p.Z + s*p.X);

            var before = RoomWorkflow.SolveAligned(input, RoomMethod.RoomSkins, 0, false, null, 0).Cluster;
            Assert.True(Ground(before) > 0 && Ground(before) < 5 * 12);
            Assert.True(Ground(solve.Result.Cluster) >= Ground(before) - 1e-6);
            if (!merged) { AssertKept(solve, "is on or below the ground and would become exposed to air"); return; }
            Assert.Contains("SAM ground types changed", solve.Result.Alignment);
            Assert.All(solve.After.Rooms.Where(r => r.Low < 1), r => Assert.Equal(0, r.Low, 6));
        }

        [SkippableFact]
        public void SolveAligned_RampFootBesideMergedFloor_ReportsTheWiderStep()
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            var ramp = Box(8.2, 12, 3.2, 6, 10.14, 13, ramp: .1);
            var solve = Solve(Box(0, 8, 0, 3, 10, 13).Concat(Box(8.2, 12, 0, 3, 10.14, 13)).Concat(ramp).ToList(), .21);
            Assert.NotNull(solve.Result.Alignment);
            var note = Assert.Single(solve.Result.Warnings, w => w.StartsWith("The merge widens the step beside 1 sloped"));
            Assert.Contains(ramp[0].Guid.ToString(), note);
            Assert.Contains("mm", note);
        }

        [SkippableFact]
        public void SolveAligned_MergedFloorPassesUnusedSurface_NamesIt()
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            var input = Row(new[] { 0, .0672, .0876, .2134, 0 });
            var passed = Face(PanelType.Roof, P(4.6, .4, 10.03), P(7.8, .4, 10.03), P(7.8, 2.6, 10.03), P(4.6, 2.6, 10.03));
            var clear = Face(PanelType.Roof, P(8.8, .4, 9.9), P(12, .4, 9.9), P(12, 2.6, 9.9), P(8.8, 2.6, 9.9));
            input.AddRange(new[] { passed, clear });
            var solve = Solve(input, .37);
            var note = Assert.Single(solve.Result.Warnings, w => w.StartsWith("Merged floors or ceilings now pass 1 supplied surfaces"));
            Assert.Contains(passed.Guid.ToString(), note);
            Assert.DoesNotContain(clear.Guid.ToString(), note);
            Assert.Contains("up to 30 mm", note);
        }

        [SkippableFact]
        public void SolveAligned_RoomsWithoutSharedWall_SaysTheyAreNotConnected()
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            var solve = Solve(Box(0, 4, 0, 3, 10, 13).Concat(Box(5, 9, 0, 3, 10.05, 13.05)).ToList(), .21);
            Assert.Contains("No separate levels of connected rooms", solve.Result.Alignment);
            Assert.Contains("2 separate blocks", solve.Result.Alignment);
        }

        // Rooms whose outside edges already meet take the outline route of the recovery.
        [SkippableTheory]
        [InlineData(null)]
        [InlineData(SolverParameter.Weight)]
        [InlineData(SolverParameter.MaxExtend)]
        public void SolveAligned_OutlineRouteSplitLevel_FollowsTheSameRules(SolverParameter? stamp)
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            // Two rooms with floors at 10 and 10.15 m. Only the two skins of their common wall are 0.2 m apart.
            var input = Box(0, 4, 0, 4, 10, 13).Take(5).Concat(Box(4, 8, 0, 4, 10.15, 13).Where((p, i) => i != 4)).ToList();
            input.Add(Face(PanelType.WallExternal, P(4,0,10), P(4,4,10), P(4,4,10.15), P(4,0,10.15)));
            input.Add(Face(PanelType.WallInternal, P(3.9,0,10.15), P(3.9,4,10.15), P(3.9,4,13), P(3.9,0,13)));
            input.Add(Face(PanelType.WallInternal, P(4.1,4,10.15), P(4.1,0,10.15), P(4.1,0,13), P(4.1,4,13)));
            var raised = input[5];
            if (stamp == SolverParameter.Weight) Assert.True(raised.SetValue(SolverParameter.Weight, 1d));
            if (stamp == SolverParameter.MaxExtend) Assert.True(raised.SetValue(SolverParameter.MaxExtend, .1));

            var solve = Solve(input, .21);

            if (stamp == SolverParameter.MaxExtend) { AssertKept(solve, "MaxExtend of 0.1 m"); return; }
            Assert.Equal(stamp == null ? 10 : 10.15, solve.After.Rooms.Max(r => r.Low), 6);
            if (stamp == null) Assert.Contains("Merged levels 0.000000, 0.150000 m to 0.000000 m.", solve.Result.Alignment);
            else Assert.Contains("1 stamped floor or ceiling levels stay as drawn.", solve.Result.Alignment);
        }

        [SkippableFact]
        public void SolveAligned_TwoSharedSlabLevels_KeepsThatStoreyAndMergesTheRoofs()
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            var solve = Solve(Row(new[] { 0, .0672, .0876, .2134, 0 }, upperDrift: .0373), .37);
            Assert.Contains("Merged levels 6.100000, 6.137300 m", solve.Result.Alignment);
            Assert.Contains(solve.Result.Warnings, w => w.StartsWith("Kept levels 3.050000") && w.Contains("two levels that cannot move"));
            Assert.Contains(solve.Result.Warnings, w => w.StartsWith("Kept levels 0.000000") && w.Contains("other end of a room"));
            for (int i = 0; i < solve.Before.Rooms.Count; i++)
            {
                Assert.Equal(solve.Before.Rooms[i].Low, solve.After.Rooms[i].Low, 6);
                if (solve.Before.Rooms[i].Low < 12.5) Assert.Equal(solve.Before.Rooms[i].High, solve.After.Rooms[i].High, 6);
                else Assert.Equal(16.1, solve.After.Rooms[i].High, 6);
            }
        }

        [SkippableFact]
        public void SolveAligned_HalfLevel_StaysWhileSmallDriftMerges()
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            var solve = Solve(Row(new[] { 0, .0273, 1.5, 1.5, 0 }), .37);
            Assert.NotNull(solve.Result.Alignment);
            Assert.Equal(3, solve.After.Rooms.Count(r => M.Abs(r.Low - 10) < 1e-6));
            Assert.Equal(2, solve.After.Rooms.Count(r => M.Abs(r.Low - 11.5) < 1e-6 && M.Abs(r.High - 14.5) < 1e-6));
        }

        [SkippableTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void SolveAligned_StampedPlatform_StaysWhileNeighboursMerge(bool weight)
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            var input = Row(new[] { 0, .0672, .15, .0876, 0 });
            foreach (var panel in input.Skip(12).Take(2)) // floor and roof of the middle room
                Assert.True(weight ? panel.SetValue(SolverParameter.Weight, 1d) : panel.SetValue(SolverParameter.MaxExtend, 0d));

            var solve = Solve(input, .37);

            Assert.Contains("2 stamped floor or ceiling levels stay as drawn.", solve.Result.Alignment);
            Assert.Equal(4, solve.After.Rooms.Count(r => M.Abs(r.Low - 10) < 1e-6 && M.Abs(r.High - 13.05) < 1e-6));
            Assert.Single(solve.After.Rooms, r => M.Abs(r.Low - 10.15) < 1e-6 && M.Abs(r.High - 13.15) < 1e-6);
        }

        [SkippableFact]
        public void SolveAligned_NoLevelsWithinBucket_ReturnsOriginalWithoutWarning()
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            var solve = Solve(Row(new double[5], new[] { 0, .05, .05, .05, 0 }), .21);
            Assert.Contains("No separate levels lie within this distance.", solve.Result.Alignment);
            Assert.DoesNotContain(solve.Result.Warnings, w => w.Contains("bucketBetweenLevels_"));
        }

        [SkippableFact]
        public void SolveAligned_BucketWithAlignmentText_KeepsOriginal()
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            var result = RoomWorkflow.SolveAligned(Row(new[] { 0, .0672, .0876, .2134, 0 }), RoomMethod.RoomSkins, 0, false, "Storey", .37);
            Assert.NotNull(result.Cluster);
            Assert.Null(result.Alignment);
            Assert.Contains(result.Warnings, w => w.Contains("Use either bucketBetweenLevels_ or _alignment_"));
        }

        [SkippableTheory]
        [InlineData("as drawn", .22, false)]
        [InlineData("as drawn", .363, true)]
        [InlineData("whole millimetres", .37, true)]
        [InlineData("tilted and shuffled", .37, true)]
        public void SolveAligned_TowersFixture_GivesOneLowerLevelOnlyWithSufficientBucket(string scenario, double bucket, bool merged)
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            // Arrange: the repository fixture keeps one extra cavity, so 32 rooms, 26 wall pairs and 10 slab pairs.
            var input = Load("whole-level-towers.sam");
            Func<Point3D, double> height = null;
            if (scenario == "whole millimetres")
                input = Pose(input, p => P(M.Round(p.X, 3), M.Round(p.Y, 3), M.Round(p.Z, 3)));
            if (scenario == "tilted and shuffled")
            {
                double c = M.Cos(.3), s = M.Sin(.3);
                var random = new Random(47);
                input = Pose(input, p => P(c*p.X + s*p.Z, p.Y, c*p.Z - s*p.X)).OrderBy(_ => random.Next()).ToList();
                height = p => s*p.X + c*p.Z;
            }

            // Act
            var solve = Solve(input, bucket, height);

            // Assert
            Assert.Equal(32, solve.After.Rooms.Count);
            Assert.Equal(26, solve.After.Walls.Count);
            Assert.Equal(10, solve.After.Slabs.Count);
            if (!merged) { AssertKept(solve, "is 0.362691 m."); return; }
            double datum = solve.Before.Rooms.Min(r => r.Low);
            Assert.Equal(22, solve.After.Rooms.Count(r => M.Abs(r.Low - datum) < 1e-6 && M.Abs(r.High - datum - 3.01) < 1e-6));
            for (int i = 0; i < 32; i++)
                if (solve.Before.Rooms[i].Low > datum + 1)
                    Assert.Equal(solve.Before.Rooms[i].Volume, solve.After.Rooms[i].Volume, 4);
            Assert.Equal(29.613, solve.After.Rooms.Sum(r => r.Volume) - solve.Before.Rooms.Sum(r => r.Volume), 2);
        }

        [SkippableFact]
        public void SolveAligned_Face3DHome_StatesThatStandardIsUnsupported()
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            var result = RoomWorkflow.SolveAligned(Load("Face3D-home.sam"), RoomMethod.Auto, 0, false, null, .37);
            Assert.Equal(RoomMethod.Standard, result.Method);
            Assert.Equal(20, result.RoomCount);
            Assert.NotNull(result.Cluster);
            Assert.Null(result.Alignment);
            Assert.Contains(result.Warnings, w => w.Contains("Requires a passing RoomSkins result."));
        }
    }
}
