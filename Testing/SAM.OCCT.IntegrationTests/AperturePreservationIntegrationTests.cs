// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Analytical.Solver;
using SAM.Core;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>
    /// Phase 4 acceptance (docs/TRUE_3D_PANEL_SOLVER_IMPLEMENTATION_PLAN.md): a solved panel keeps its
    /// source's Guid, parameters and construction, and re-hosts its trimmed aperture, on the simplest
    /// case a native resolve can produce - a single sealed room with no split or merge (the raw-first
    /// path adopts the input as-is, watertight with zero naked edges). Split/merge Guid policy is
    /// exercised without native geometry in <c>PanelReconstructionTests</c> (unit); this test locks the
    /// end-to-end wiring through the real kernel. Native-gated.
    /// </summary>
    public class AperturePreservationIntegrationTests
    {
        private static Face3D Rect(Point3D a, Point3D b, Point3D c, Point3D d)
        {
            return TestGeometry.CreatePlanarFace(a, b, c, d);
        }

        /// <summary>4x4x3 m sealed room: 4 walls + floor + roof, all coplanar-clean and gap-free so the
        /// raw-first path adopts it directly with zero naked edges (no split/merge expected).</summary>
        private static List<Panel> SealedRoomPanels(Construction wallConstruction, out Panel windowWall)
        {
            List<Panel> panels = new List<Panel>
            {
                global::SAM.Analytical.Create.Panel(new Construction("Floor"), PanelType.Floor, Rect(new Point3D(0, 0, 0), new Point3D(4, 0, 0), new Point3D(4, 4, 0), new Point3D(0, 4, 0))),
                global::SAM.Analytical.Create.Panel(new Construction("Roof"), PanelType.Roof, Rect(new Point3D(0, 0, 3), new Point3D(4, 0, 3), new Point3D(4, 4, 3), new Point3D(0, 4, 3))),
                global::SAM.Analytical.Create.Panel(wallConstruction, PanelType.Wall, Rect(new Point3D(0, 4, 0), new Point3D(4, 4, 0), new Point3D(4, 4, 3), new Point3D(0, 4, 3))), // y=4
                global::SAM.Analytical.Create.Panel(wallConstruction, PanelType.Wall, Rect(new Point3D(0, 0, 0), new Point3D(0, 4, 0), new Point3D(0, 4, 3), new Point3D(0, 0, 3))), // x=0
                global::SAM.Analytical.Create.Panel(wallConstruction, PanelType.Wall, Rect(new Point3D(4, 0, 0), new Point3D(4, 4, 0), new Point3D(4, 4, 3), new Point3D(4, 0, 3))), // x=4
            };

            // The window wall (y=0) gets built separately so its Guid/aperture can be tracked below.
            Panel wall = global::SAM.Analytical.Create.Panel(wallConstruction, PanelType.Wall, Rect(new Point3D(0, 0, 0), new Point3D(4, 0, 0), new Point3D(4, 0, 3), new Point3D(0, 0, 3)));

            ApertureConstruction windowConstruction = new ApertureConstruction("Test Window", ApertureType.Window);
            Aperture window = new Aperture(windowConstruction, new Polygon3D(new List<Point3D>
            {
                new Point3D(1, 0, 1), new Point3D(2, 0, 1), new Point3D(2, 0, 2), new Point3D(1, 0, 2)
            }));

            windowWall = global::SAM.Analytical.Create.Panel(wall.Guid, wall, wall.GetFace3D(), new[] { window }, true, Tolerance.MacroDistance, Tolerance.MacroDistance);
            panels.Add(windowWall);

            return panels;
        }

        [SkippableFact]
        public void Solve3D_SealedRoomWithWindow_PreservesGuidConstructionParametersAndAperture()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            Construction wallConstruction = new Construction("Test Wall");
            List<Panel> input = SealedRoomPanels(wallConstruction, out Panel windowWall);

            Assert.NotEmpty(windowWall.Apertures); // sanity: the aperture attached to the source itself

            List<Panel> solved = input.Solve3D(out List<Point3D> nakedPoint3Ds, out List<string> diagnostics, out List<OrphanedAperture> orphanedApertures);

            Assert.NotNull(solved);
            Assert.NotEmpty(solved);
            Assert.Empty(orphanedApertures); // nothing should have failed to re-host on a clean sealed box

            // The window wall should map 1:1 (a closed, gap-free box gives the raw path nothing to split or
            // merge), so it keeps the source's own Guid rather than a fresh one.
            Panel resolvedWindowWall = solved.FirstOrDefault(x => x.Guid == windowWall.Guid);
            Assert.NotNull(resolvedWindowWall);
            Assert.Equal(wallConstruction.Guid, resolvedWindowWall.Construction.Guid);
            Assert.Equal(PanelType.Wall, resolvedWindowWall.PanelType);

            List<Aperture> resolvedApertures = resolvedWindowWall.Apertures;
            Assert.NotNull(resolvedApertures);
            Aperture resolvedWindow = Assert.Single(resolvedApertures);
            Assert.Equal(windowWall.Apertures[0].Guid, resolvedWindow.Guid);

            // The window's own geometry survives essentially unchanged (no trimming was needed on an
            // already-closed box), confirming the re-host was not a fabricated/degenerate stand-in.
            Assert.True(resolvedWindow.GetFace3D().GetArea() > 0.9); // the original 1x1 m window, minus float noise

            // Parameter round-trip: the source's own bucket/weight/max-extend stamps (default-derived, since
            // none were supplied here) survive reconstruction, matching the 2D output contract.
            Assert.True(resolvedWindowWall.TryGetValue(SolverParameter.Weight, out double _));
        }

        [SkippableTheory]
        [InlineData(false, false, false, false)]
        [InlineData(true, true, false, false)]
        [InlineData(false, false, true, false)]
        [InlineData(true, true, true, false)]
        [InlineData(false, false, true, true)]
        public void Solve3D_OpposedPartitionCopies_KeepRoomConstructionsAndApertures(bool reverse, bool secondOpening, bool managed, bool rotated)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            var roomA = new Construction("Room A");
            var roomB = new Construction("Room B");
            var roomC = new Construction("Room C");
            List<Panel> BuildRoom(double x, double y, double width, double depth, Construction construction)
            {
                var centre = new Point3D(x + width / 2, y + depth / 2, 1.5);
                var shell = TestGeometry.CreateBox(x, y, 0, width, depth, 3);
                IEnumerable<Face3D> faces = rotated ? OrderedRoomFaces(x, y, x + width, y + depth) : shell.Face3Ds;
                return faces.Select(face =>
                {
                    Plane plane = face.GetPlane();
                    Vector3D inward = new Vector3D(plane.Origin, centre);
                    Vector3D outward = plane.Normal.DotProduct(inward) < 0 ? plane.Normal : plane.Normal * -1;
                    PanelType type = outward.Z > 0.9 ? PanelType.Roof : outward.Z < -0.9 ? PanelType.Floor : PanelType.Wall;
                    Panel panel = global::SAM.Analytical.Create.Panel(construction, type, face);
                    if (plane.Normal.DotProduct(inward) > 0)
                    {
                        panel.FlipNormal(false);
                    }

                    return panel;
                }).ToList();
            }

            var panels = BuildRoom(0, 0, 4, 10, roomA);
            panels.AddRange(BuildRoom(4, 1, 3, 3.5, roomB));
            panels.AddRange(BuildRoom(4, 5, 3, 3.5, roomC));
            List<Aperture> AddWindows(Construction owner, bool envelope = false)
            {
                int index = panels.FindIndex(panel => panel.Construction.Guid == owner.Guid
                    && System.Math.Abs(panel.GetFace3D().GetPlane().Normal.Unit.X) > 0.99
                    && System.Math.Abs(panel.GetFace3D().GetPlane().Origin.X - 4) < Tolerance.Distance);
                Assert.True(index >= 0);
                Panel wall = panels[index];
                Aperture Opening(double low, double high) =>
                    new Aperture(new ApertureConstruction(owner.Name + " window", ApertureType.Window),
                        new Polygon3D(new List<Point3D>
                        {
                            new Point3D(4, low, 1), new Point3D(4, high, 1),
                            new Point3D(4, high, 1.6), new Point3D(4, low, 1.6)
                        }));
                var openings = new List<Aperture> { Opening(1.5, 2) };
                if (envelope)
                {
                    openings.Add(Opening(0.25, 0.75));
                }

                panels[index] = global::SAM.Analytical.Create.Panel(wall.Guid, wall, wall.GetFace3D(), openings,
                    true, Tolerance.MacroDistance, Tolerance.MacroDistance);
                Assert.Equal(openings.Count, panels[index].Apertures.Count);
                return panels[index].Apertures;
            }

            List<Aperture> windowsA = AddWindows(roomA, rotated);
            List<Aperture> windowsB = secondOpening ? AddWindows(roomB) : new List<Aperture>();
            var pivot = new Point3D(1, -12, 0);
            Transform3D inverse = null;
            if (rotated)
            {
                Transform3D rotation = Transform3D.GetRotation(pivot, Vector3D.WorldZ, System.Math.PI / 4);
                inverse = Transform3D.GetRotation(pivot, Vector3D.WorldZ, -System.Math.PI / 4);
                panels.ForEach(panel => panel.Transform(rotation));
            }
            if (reverse)
            {
                panels.Reverse();
            }

            List<Panel> result = panels.Solve3D(out var naked, out var diagnostics, out var orphaned, out Solve3DReport report,
                forceManagedPipeline: managed);
            Assert.Equal(!managed, report.RawAdopted);
            Assert.Equal(3, report.Cells.Count);
            Assert.Empty(naked);
            Assert.Empty(orphaned);
            Assert.Equal(result.Count, result.Select(panel => panel.Guid).Distinct().Count());

            Construction ExpectedConstruction(Point3D location)
            {
                Point3D point = inverse == null ? location : location.GetTransformed(inverse) as Point3D;
                return point.X < 4 ? roomA : point.Y < 4.5 ? roomB : roomC;
            }

            if (managed)
            {
                if (rotated)
                {
                    // #95: this case used to adopt a post-merge that fused faces of different rooms, gap-fill it and run the
                    // consolidation rebuild. The cross-room groups are now reverted, so the three closed rooms are kept as decoded.
                    Assert.Contains(diagnostics, message => message.Contains("CoplanarMergeRestricted"));
                }

                // Consolidation also returns its fabricated air patch as a separate panel.
                List<Panel> boundaries = rotated ? result.Where(panel => panel.PanelType != PanelType.Air).ToList() : result;
                Assert.Equal(22, boundaries.Count);
                var ownedFaces = boundaries.Select(panel =>
                {
                    Face3D face = panel.GetFace3D();
                    Plane plane = face.GetPlane();
                    Point3D point = face.GetInternalPoint3D(Tolerance.Distance);
                    Point3D sample = point.GetMoved(plane.Normal.Unit * -0.002) as Point3D;
                    var owner = Assert.Single(report.Cells, cell => cell.Shell.Inside(sample, Tolerance.MacroDistance, Tolerance.Distance));
                    Assert.Equal(ExpectedConstruction(owner.Center).Guid, panel.Construction.Guid);
                    return (Face: face, Owner: owner.Index);
                }).ToList();
                int sharedCopies = 0;
                for (int i = 0; i < ownedFaces.Count; i++)
                {
                    Face3D first = ownedFaces[i].Face;
                    Plane plane = first.GetPlane();
                    for (int j = i + 1; j < ownedFaces.Count; j++)
                    {
                        Face3D second = ownedFaces[j].Face;
                        Plane other = second.GetPlane();
                        double dot = plane.Normal.Unit.DotProduct(other.Normal.Unit);
                        if (System.Math.Abs(dot) < 0.999 || System.Math.Abs(plane.Distance(other.Origin)) > Tolerance.MacroDistance)
                        {
                            continue;
                        }

                        double area = global::SAM.Geometry.Planar.Query.Intersection(plane.Convert(first), plane.Convert(second))
                            ?.Sum(face => face.GetArea()) ?? 0;
                        if (area <= 1e-4)
                        {
                            continue;
                        }

                        Assert.NotEqual(ownedFaces[i].Owner, ownedFaces[j].Owner);
                        Assert.True(dot < -0.999);
                        Assert.Equal(first.GetArea(), area, 4);
                        Assert.Equal(second.GetArea(), area, 4);
                        sharedCopies++;
                    }
                }

                Assert.Equal(2, sharedCopies);
            }
            else
            {
                Assert.Equal(2, report.ResolvedCellComplex.Faces.Count(face => face.OwnerCellIndices.Count == 2));
                Assert.Equal(result.Count, report.ResolvedCellComplex.Faces.Sum(face => face.FlatOrdinals.Count));
                foreach (var face in report.ResolvedCellComplex.Faces)
                {
                    for (int i = 0; i < face.FlatOrdinals.Count; i++)
                    {
                        Point3D location = report.Cells[face.OwnerCellIndices[i]].Center;
                        Construction expected = ExpectedConstruction(location);
                        Assert.Equal(expected.Guid, result[face.FlatOrdinals[i]].Construction.Guid);
                    }
                }
            }

            void AssertHost(Aperture aperture, Construction expected)
            {
                Panel host = Assert.Single(result, panel => panel.Apertures?.Any(value => value.Guid == aperture.Guid) == true);
                Assert.Equal(expected.Guid, host.Construction.Guid);
                Aperture hosted = Assert.Single(host.Apertures, value => value.Guid == aperture.Guid);
                Assert.Equal(0.3, hosted.GetFace3D().GetArea(), 6);
            }

            windowsA.ForEach(window => AssertHost(window, roomA));
            windowsB.ForEach(window => AssertHost(window, roomB));
            Assert.Equal(windowsA.Count + windowsB.Count, result.Sum(panel => panel.Apertures?.Count ?? 0));
        }

        private static IEnumerable<Face3D> OrderedRoomFaces(double x0, double y0, double x1, double y1)
        {
            Face3D Quad(params (double X, double Y, double Z)[] points) => new Face3D(
                new Polygon3D(points.Select(point => new Point3D(point.X, point.Y, point.Z)).ToList()));

            yield return Quad((x0, y0, 0), (x0, y1, 0), (x1, y1, 0), (x1, y0, 0));
            yield return Quad((x0, y0, 3), (x1, y0, 3), (x1, y1, 3), (x0, y1, 3));
            yield return Quad((x0, y0, 0), (x1, y0, 0), (x1, y0, 3), (x0, y0, 3));
            yield return Quad((x0, y1, 0), (x0, y1, 3), (x1, y1, 3), (x1, y1, 0));
            yield return Quad((x0, y0, 0), (x0, y0, 3), (x0, y1, 3), (x0, y1, 0));
            yield return Quad((x1, y0, 0), (x1, y1, 0), (x1, y1, 3), (x1, y0, 3));
        }
    }
}
