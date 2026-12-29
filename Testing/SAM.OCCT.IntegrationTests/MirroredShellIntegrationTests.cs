// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using Xunit;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>
    /// The OCCT volume builder can give a solid the reversed copy of its own outer shell as a hole. That solid encloses
    /// nothing, and healing it can build 2^n solids for the n faces the shells share, which practically never ends.
    /// The native library removes the false hole before healing (<c>remove_mirrored_shells</c>).
    /// </summary>
    public class MirroredShellIntegrationTests
    {
        /// <summary>The fixed calls take under 10 s. The unfixed ones run for many minutes or longer.</summary>
        private static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(60);

        /// <summary>A block 8.7 x 11.2 x 3 m of three wings, reduced from the envelope faces of <see cref="SixRooms"/>.</summary>
        private static readonly string[] Block =
        {
            "0.075 5.675 3, 0.075 0.075 3, 4.275 0.075 3, 4.275 5.675 3",
            "0.075 5.675 3, 0.075 5.675 0.02, 0.075 0.075 0.02, 0.075 0.075 3",
            "0.075 0.075 3, 0.075 0.075 0.02, 4.275 0.075 0.02, 4.275 0.075 3",
            "4.275 0.075 3, 4.35 0.075 3, 4.35 5.675 3, 4.275 5.675 3",
            "0.075 5.675 3, 4.275 5.675 3, 4.275 5.725 3, 0.075 5.725 3",
            "0.075 5.725 0.02, 0.075 5.675 0.02, 0.075 5.675 3, 0.075 5.725 3",
            "0.075 0.075 0.02, 0.075 5.675 0.02, 4.275 5.675 0.02, 4.275 0.075 0.02",
            "4.35 0.075 0.02, 4.35 0.075 3, 4.275 0.075 3, 4.275 0.075 0.02",
            "4.35 5.725 0.02, 4.35 5.725 3, 4.35 0.075 3, 4.35 0.075 0.02",
            "4.275 5.675 3, 4.35 5.675 3, 4.35 5.725 3, 4.275 5.725 3",
            "0.075 5.725 0.02, 0.075 5.725 3, 4.35 5.725 3, 4.35 5.725 0.02",
            "4.275 5.675 0.02, 0.075 5.675 0.02, 0.075 5.725 0.02, 4.275 5.725 0.02",
            "4.35 0.075 0.02, 4.275 0.075 0.02, 4.275 5.675 0.02, 4.35 5.675 0.02",
            "4.35 5.675 0.02, 4.275 5.675 0.02, 4.275 5.725 0.02, 4.35 5.725 0.02",
            "8.737 0.075 3, 8.737 5.675 3, 4.35 5.675 3, 4.35 0.075 3",
            "4.275 11.225 3, 4.275 5.725 3, 4.35 5.725 3, 4.35 5.675 3, 8.737 5.675 3, 8.737 11.225 3",
            "4.35 5.725 3, 4.35 5.725 0.02, 4.35 0.075 0.02, 4.35 0.075 3",
            "8.737 0.075 0.02, 8.737 0.075 3, 4.35 0.075 3, 4.35 0.075 0.02",
            "0.075 11.225 3, 0.075 5.725 3, 4.275 5.725 3, 4.275 11.225 3",
            "0.075 5.725 3, 0.075 5.725 0.02, 4.35 5.725 0.02, 4.35 5.725 3",
            "4.275 5.725 0.02, 4.275 11.225 0.02, 8.737 11.225 0.02, 8.737 5.675 0.02, 4.35 5.675 0.02, 4.35 5.725 0.02",
            "8.737 5.675 0.02, 8.737 0.075 0.02, 4.35 0.075 0.02, 4.35 5.675 0.02",
            "8.737 0.075 3, 8.737 0.075 0.02, 8.737 5.725 0.02, 8.737 5.725 3",
            "0.075 11.225 3, 0.075 11.225 0.02, 0.075 5.725 0.02, 0.075 5.725 3",
            "0.075 5.725 0.02, 0.075 11.225 0.02, 4.275 11.225 0.02, 4.275 5.725 0.02",
            "8.737 11.225 3, 8.737 11.225 0.02, 4.35 11.225 0.02, 4.35 11.225 3",
            "4.35 11.225 3, 4.35 11.225 0.02, 0.075 11.225 0.02, 0.075 11.225 3",
            "8.737 5.725 3, 8.737 5.725 0.02, 8.737 11.225 0.02, 8.737 11.225 3",
            "8.737 11.225 3, 8.737 11.225 0.02, 8.737 5.725 0.02, 8.737 5.725 3",
        };

        /// <summary>An order of <see cref="Block"/> (1-based, negative = points reversed) for which healing multiplies the
        /// solids: 14 shared faces.</summary>
        private static readonly int[] MultiplyingOrder =
        {
            23, 7, -1, -13, 29, -3, 28, -2, -10, 18, -16, 11, -20, -24, -22, 12, 6, -15, -19, 26, -8, 17, 14, -21, 4, 5, -9, -27, 25,
        };

        [SkippableFact]
        public void ClassifyCells_OuterShellMirroredAsHole_RoomsAreInterior()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange
            List<Face3D> face3Ds = Block.Select(x => Face(Points(x))).ToList();

            // Act
            IReadOnlyList<CellRole> roles = WithinTimeLimit(() => Classify(face3Ds, 0, 0));

            // Assert - without the fix the envelope has no volume and every role is Unknown.
            Assert.Equal(new[] { CellRole.Interior, CellRole.Interior, CellRole.Interior, CellRole.Interior, CellRole.Exterior }, roles);
        }

        [SkippableFact]
        public void ClassifyCells_MirroredShellThatMultipliesSolids_FinishesWithRoomsInterior()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange - the order and the position decide whether healing multiplies the solids.
            List<Face3D> face3Ds = MultiplyingOrder.Select(x =>
            {
                List<Point3D> points = Points(Block[System.Math.Abs(x) - 1]).Select(p => new Point3D(System.Math.Round(p.X + 2.1, 3), System.Math.Round(p.Y + 15, 3), p.Z)).ToList();
                if (x < 0)
                {
                    points.Reverse();
                }

                return Face(points);
            }).ToList();

            // Act
            IReadOnlyList<CellRole> roles = WithinTimeLimit(() => Classify(face3Ds, 2.1, 15));

            // Assert
            Assert.Equal(new[] { CellRole.Interior, CellRole.Interior, CellRole.Interior, CellRole.Interior, CellRole.Exterior }, roles);
        }

        [SkippableFact]
        public void Spaces_SixRoomsWithTwoDrawingFaults_Finishes()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange
            List<Panel> panels = SixRooms();

            // Act - without the fix the envelope heals into 2^25 solids.
            AdjacencyCluster adjacencyCluster = WithinTimeLimit(() => SAM.Analytical.OCCT.Solver.Create.Spaces(panels, out _, forceManagedPipeline: true));

            // Assert - a space for each of the 4 cells the solve finds.
            Assert.NotNull(adjacencyCluster);
            Assert.Equal(4, adjacencyCluster.GetSpaces()?.Count);
        }

        /// <summary>Three rooms by two. One wall stands 50 mm above its floor and one floor stops 12 mm short of its wall.
        /// The last digits are kept as drawn: with rounded coordinates the solve gives other faces.</summary>
        private static List<Panel> SixRooms()
        {
            double[][] rooms =
            {
                new[] { 0.075, 0.075, 4.325, 5.725, 0, 3 },
                new[] { 0.075, 5.875, 4.325, 11.225000000000001, 0.02, 3.04 },
                new[] { 4.4750000000000005, 0.075, 8.525, 5.725, 0.02, 3.02 },
                new[] { 4.4750000000000005, 5.875, 8.525, 11.225000000000001, 0.02, 3.04 },
                new[] { 8.674999999999999, 0.075, 14.425, 5.725, 0.02, 3 },
                new[] { 8.674999999999999, 5.875, 14.425, 11.225000000000001, 0, 3.04 },
            };

            List<Panel> panels = new List<Panel>();
            for (int i = 0; i < rooms.Length; i++)
            {
                double x0 = rooms[i][0], y0 = rooms[i][1], x1 = rooms[i][2], y1 = rooms[i][3], z0 = rooms[i][4], z1 = rooms[i][5];
                double[][] corners = { new[] { x0, y0 }, new[] { x1, y0 }, new[] { x1, y1 }, new[] { x0, y1 } };
                for (int k = 0; k < 4; k++)
                {
                    double[] a = corners[k], b = corners[(k + 1) % 4];
                    double bottom = i == 0 && k == 1 ? z0 + 0.05 : z0;
                    panels.Add(Panel(PanelType.WallInternal, new Point3D(a[0], a[1], bottom), new Point3D(b[0], b[1], bottom), new Point3D(b[0], b[1], z1), new Point3D(a[0], a[1], z1)));
                }

                double floorX0 = i == 2 ? 4.487 : x0;
                panels.Add(Panel(PanelType.Floor, new Point3D(floorX0, y0, z0), new Point3D(x1, y0, z0), new Point3D(x1, y1, z0), new Point3D(floorX0, y1, z0)));
                panels.Add(Panel(PanelType.Roof, new Point3D(x0, y0, z1), new Point3D(x1, y0, z1), new Point3D(x1, y1, z1), new Point3D(x0, y1, z1)));
            }

            return panels;
        }

        private static Panel Panel(PanelType panelType, params Point3D[] points)
        {
            return SAM.Analytical.Create.Panel(new Construction(panelType.ToString()), panelType, Face(points));
        }

        private static Face3D Face(IEnumerable<Point3D> points)
        {
            return new Face3D(new Polygon3D(points.ToList()));
        }

        private static List<Point3D> Points(string text)
        {
            return text.Split(',').Select(x => x.Trim().Split(' ').Select(y => double.Parse(y, CultureInfo.InvariantCulture)).ToArray())
                .Select(x => new Point3D(x[0], x[1], x[2])).ToList();
        }

        /// <summary>The roles of four points inside the block, one per quarter, and one point outside it.</summary>
        private static IReadOnlyList<CellRole> Classify(List<Face3D> face3Ds, double x, double y)
        {
            Point3D[] centres = { new Point3D(2, 3, 1.5), new Point3D(6.5, 3, 1.5), new Point3D(2, 8, 1.5), new Point3D(6.5, 8, 1.5), new Point3D(-5, 3, 1.5) };
            List<SolverCell> cells = centres.Select((p, i) => new SolverCell(i, 40, new Point3D(p.X + x, p.Y + y, p.Z), null)).ToList();
            return CellClassifier.ClassifyCells(cells, face3Ds, 0.05, new OcctBuildOptions { AvoidInternalShapes = false, SewBeforeBuild = true, SewingTolerance = 0.01 });
        }

        /// <summary>Runs <paramref name="func"/> and fails when it takes longer than <see cref="TimeLimit"/>. A native call cannot be
        /// stopped, so a late one keeps its background thread until the test process ends.</summary>
        private static T WithinTimeLimit<T>(Func<T> func)
        {
            T result = default;
            ExceptionDispatchInfo exception = null;
            Thread thread = new Thread(() =>
            {
                try
                {
                    result = func();
                }
                catch (Exception e)
                {
                    exception = ExceptionDispatchInfo.Capture(e);
                }
            })
            { IsBackground = true };
            thread.Start();

            Assert.True(thread.Join(TimeLimit), string.Format("The native build did not finish within {0} s.", TimeLimit.TotalSeconds));
            exception?.Throw();
            return result;
        }
    }
}
