// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Core;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace SAM.OCCT.IntegrationTests
{
    public class SharedVertexIntegrationTests
    {
        private static List<Panel> Load(bool nine)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures",
                nine ? "ControlledWorkflow/Panels-9SpacesModel.sam" : "Face3D-home.sam");
            var panels = SAM.Core.Convert.ToSAM(path).OfType<Panel>().ToList();
            Assert.Equal(nine ? 66 : 124, panels.Count);
            if (!nine) return panels;

            // Two pairs of distinct walls share IDs. The production route must refuse
            // them. Re-key only the fixture copies to isolate closure from identity.
            var refusal = RoomWorkflow.Solve(panels);
            Assert.Null(refusal.Cluster);
            Assert.Contains("duplicate panel ID", refusal.Failure);
            var ids = new HashSet<Guid>();
            int collisions = 0;
            for (int i = 0; i < panels.Count; i++)
            {
                var panel = panels[i];
                if (ids.Add(panel.Guid)) continue;
                var first = panels.First(p => p.Guid == panel.Guid);
                Assert.True(first.GetFace3D().GetCentroid().Distance(panel.GetFace3D().GetCentroid()) > 1);
                var id = new Guid(++collisions, 0, 0, new byte[8]);
                panels[i] = Analytical.Create.Panel(id, panel, panel.GetFace3D());
            }
            Assert.Equal(2, collisions);
            return panels;
        }

        [SkippableTheory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void Standard_WarpedNativeLoops_ClosesBeforeOrderCheck(bool nine, bool reverse)
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            var panels = Load(nine);
            if (reverse) panels.Reverse();
            var warnings = new List<string>();

            var candidate = RoomSolvers.Native.Standard(panels, out var failure, warnings);

            Assert.True(candidate != null, failure);
            Assert.Contains(warnings, line => line.Contains("repair closed"));
            var spaces = candidate.GetSpaces();
            Assert.Equal(nine ? 10 : 20, spaces.Count);
            foreach (var space in spaces)
            {
                var shell = candidate.Shell(space);
                Assert.True(shell.IsClosed(Tolerance.Distance));
                Assert.True(shell.Volume() > 0);
                Assert.True(shell.Inside(space.Location));
                Assert.True(Geometry.OCCT.Query.ConformingFreeEdges(shell.Face3Ds, null, out _, out int free, out int non));
                Assert.Equal(0, free);
                Assert.Equal(0, non);
            }
            Assert.All(candidate.GetPanels(), p => Assert.InRange(candidate.GetSpaces(p).Count, 1, 2));
        }

        [SkippableFact]
        public void Solve_RepairedButOrderSensitive_StillWithholdsCluster()
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            var result = RoomWorkflow.Solve(Load(true), RoomMethod.Standard);
            Assert.Null(result.Cluster);
            Assert.Contains("Order-sensitive", result.Failure);
        }

        [SkippableFact]
        public void Solve_Home_PreservesClosedRoomsAcrossInputOrders()
        {
            Skip.IfNot(NativeProbe.Available, "Requires OCCT.");
            var source = Load(false);
            var orders = new List<IEnumerable<Panel>> { source, source.AsEnumerable().Reverse(),
                source.Skip(1).Concat(source.Take(1)), source.OrderBy(p => p.Guid) };
            foreach (int seed in new[] { 73, 219 })
            {
                var random = new Random(seed);
                orders.Add(source.OrderBy(p => random.Next()).ToList());
            }

            double[] baseline = null;
            foreach (var order in orders)
            {
                var result = RoomWorkflow.Solve(order, RoomMethod.Auto, 20);
                Assert.True(result.Cluster != null, result.Failure);
                Assert.Equal(33, result.SharedWalls);
                var cluster = result.Cluster;
                var volumes = cluster.GetSpaces().Select(space =>
                {
                    var shell = cluster.Shell(space);
                    Assert.True(shell.IsClosed(Tolerance.Distance));
                    Assert.True(shell.Inside(space.Location));
                    Assert.True(Geometry.OCCT.Query.ConformingFreeEdges(shell.Face3Ds, null, out _, out int free, out int non));
                    Assert.Equal(0, free);
                    Assert.Equal(0, non);
                    return shell.Volume();
                }).OrderBy(v => v).ToArray();
                Assert.Equal(20, volumes.Length);
                if (baseline == null) baseline = volumes;
                for (int i = 0; i < volumes.Length; i++)
                    Assert.InRange(System.Math.Abs(volumes[i] - baseline[i]), 0, 1e-6 * System.Math.Max(1, baseline[i]));
            }
        }
    }
}
