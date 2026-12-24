// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary>
    /// Two rooms of different height drawn back to back: Clean3D joins their walls into one wall with a stepped top (or base).
    /// Every stretch of that wall must reach the ceiling (or floor) it was drawn against, and no stretch may grow where the
    /// drawing shows no contact. Run through <see cref="Panel3DSnapSolver.Execute"/> up to the extend stage; pure managed.
    /// </summary>
    [Collection(ExtendCensusCollection.Name)]
    public class SteppedWallContactTests
    {
        private const double Low = 3.0, High = 3.12, Level = 3.06, Wide = 6;

        /// <summary>Room A (y 1..5, <see cref="High"/>) and room B (y 0..6, <see cref="Low"/>) with their walls 0.07 m apart. A large hall
        /// farther off sets the storey level to <see cref="Level"/>, between the two.</summary>
        private static List<Face3D> Rooms(double ceilingB = Low, double lift = 0)
        {
            List<Face3D> result = new List<Face3D>();
            Room(result, 0, 4, 1, 5, High, High);
            Room(result, 4.07, 9, 0, Wide, Low, ceilingB);
            Room(result, 20, 40, 0, 20, Level, Level);
            return lift == 0 ? result : result.ConvertAll(x => Map(x, p => new Point3D(p.X, p.Y, lift - p.Z)));
        }

        private static void Room(List<Face3D> faces, double x0, double x1, double y0, double y1, double top, double ceiling)
        {
            faces.Add(Cap(x0, x1, y0, y1, 0));
            faces.Add(Cap(x0, x1, y0, y1, ceiling));
            faces.Add(Wall(x0, y0, x0, y1, top));
            faces.Add(Wall(x1, y0, x1, y1, top));
            faces.Add(Wall(x0, y0, x1, y0, top));
            faces.Add(Wall(x0, y1, x1, y1, top));
        }

        private static Face3D Cap(double x0, double x1, double y0, double y1, double z) => TestGeometry.CreatePlanarFace(
            new Point3D(x0, y0, z), new Point3D(x1, y0, z), new Point3D(x1, y1, z), new Point3D(x0, y1, z));

        private static Face3D Wall(double x0, double y0, double x1, double y1, double top) => TestGeometry.CreatePlanarFace(
            new Point3D(x0, y0, 0), new Point3D(x1, y1, 0), new Point3D(x1, y1, top), new Point3D(x0, y0, top));

        private static Face3D Map(Face3D face, Func<Point3D, Point3D> map) => TestGeometry.CreatePlanarFace(SnappedPanel.BoundaryPoints(face).Select(map).ToArray());

        private static Panel3DSnapSolver Extend(List<Face3D> faces, bool alreadyClean = false, Vector3D up = null, Action<Panel3DSnapSolver> set = null)
        {
            Panel3DSnapSolver solver = new Panel3DSnapSolver(faces, faces.Select(_ => 0.4), faces.Select(_ => 1.0))
            {
                StopAfterExtend = true, ForceManagedPipeline = true, AlignColinearOffset = 0.3, NormalizeCapOffset = 0.3, InputAlreadyClean = alreadyClean, Up = up,
            };
            set?.Invoke(solver);
            solver.Execute(null);
            return solver;
        }

        /// <summary>The wall between the rooms: the upright face near x = 4 that runs along y.</summary>
        private static Face3D Between(Panel3DSnapSolver solver, Func<Point3D, Point3D> back = null) => solver.ResolvedFace3Ds.Select(x => back == null ? x : Map(x, back))
            .Single(x => x.GetBoundingBox() is BoundingBox3D b && b.Max.X - b.Min.X < 0.01 && System.Math.Abs(b.Min.X - 4.03) < 0.1);

        /// <summary>The elevations at which <paramref name="wall"/> starts and ends at <paramref name="y"/>.</summary>
        private static (double Min, double Max) Span(Face3D wall, double y)
        {
            List<Point3D> points = SnappedPanel.BoundaryPoints(wall);
            List<double> z = new List<double>();
            for (int i = 0; i < points.Count; i++)
            {
                Point3D a = points[i], b = points[(i + 1) % points.Count];
                if ((a.Y - y) * (b.Y - y) < 0)
                {
                    z.Add(a.Z + (b.Z - a.Z) * (y - a.Y) / (b.Y - a.Y));
                }
            }

            return (z.Min(), z.Max());
        }

        private static double Ceiling(Panel3DSnapSolver solver) => solver.ResolvedFace3Ds.Select(x => x.GetBoundingBox())
            .Where(x => x.Max.Z - x.Min.Z < 0.001 && x.Min.Z > 1).Max(x => x.Max.Z);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Execute_LowStretchDrawnAgainstItsCeiling_ReachesThatCeiling(bool reversed)
        {
            // Arrange
            List<Face3D> faces = Rooms();
            if (reversed)
            {
                faces.Reverse();
            }

            // Act
            Panel3DSnapSolver solver = Extend(faces);

            // Assert: the ceiling lies between the two drawn heights, and the wall passes it along its whole run.
            double ceiling = Ceiling(solver);
            Assert.Equal(Level, ceiling, 6);
            Assert.All(new[] { 0.05, 0.5, 0.95, 3, 5.05, 5.5, 5.95 }, y => Assert.True(Span(Between(solver), y).Max > ceiling + 0.01, $"y {y}: {Span(Between(solver), y).Max} below {ceiling}"));
        }

        [Fact]
        public void Execute_LowStretchDrawnAgainstItsFloor_ReachesThatFloor()
        {
            // Arrange: the same rooms upside down, so the step is in the base.
            Panel3DSnapSolver solver = Extend(Rooms(lift: 10));

            // Act
            double floor = solver.ResolvedFace3Ds.Select(x => x.GetBoundingBox()).Where(x => x.Max.Z - x.Min.Z < 0.001).Min(x => x.Min.Z);

            // Assert
            Assert.Equal(10 - Level, floor, 6);
            Assert.All(new[] { 0.5, 3, 5.5 }, y => Assert.True(Span(Between(solver), y).Min < floor - 0.01));
        }

        [Fact]
        public void Execute_LowStretchDrawnShortOfTheCeiling_IsLeft()
        {
            // Arrange: room B's ceiling is drawn at 3.12, above its 3.0 walls. That gap is in the drawing.
            Panel3DSnapSolver solver = Extend(Rooms(ceilingB: High));

            // Act
            Face3D wall = Between(solver);

            // Assert
            Assert.Equal(Low, Span(wall, 0.5).Max, 6);
            Assert.DoesNotContain(solver.ExtendRecords, x => x.TargetKind == "cap-source-contact");
        }

        [Fact]
        public void Execute_CeilingCoversPartOfTheLowStretch_OnlyThatPartIsExtended()
        {
            // Arrange: room B runs on to y -4 without a ceiling there (a void over it).
            List<Face3D> faces = Rooms().Where(x => x.GetBoundingBox().Min.X < 4.05 || x.GetBoundingBox().Min.X > 15).ToList();
            faces.AddRange(new[] { Cap(4.07, 9, -4, Wide, 0), Cap(4.07, 9, -1, Wide, Low), Wall(4.07, -4, 4.07, Wide, Low), Wall(9, -4, 9, Wide, Low), Wall(4.07, -4, 9, -4, Low), Wall(4.07, Wide, 9, Wide, Low) });

            // Act
            Panel3DSnapSolver solver = Extend(faces);

            // Assert
            Face3D wall = Between(solver);
            Assert.Equal(Low, Span(wall, -3).Max, 6);
            Assert.Equal(Low, Span(wall, -1.5).Max, 6);
            Assert.All(new[] { -0.9, 0.5, 5.5 }, y => Assert.True(Span(wall, y).Max > Level + 0.01, $"y {y}: {Span(wall, y).Max}"));
        }

        [Theory]
        [InlineData(0.24, true)]
        [InlineData(0.30, false)] // not the area the new outline adds
        public void ReplaceOutline_FaceWithAnOpening_KeepsTheOpeningOrRefuses(double addedArea, bool expected)
        {
            // Arrange: Clean3D fills wall openings in this route, so the face with one is built here.
            Face3D face = Face3D.Create(new List<IClosedPlanar3D> { Wall(0, 0, 0, 4, Low).GetExternalEdge3D(), new Polygon3D(new List<Point3D> { new Point3D(0, 1, 1), new Point3D(0, 2, 1), new Point3D(0, 2, 2), new Point3D(0, 1, 2) }) });
            SnappedPanel panel = new SnappedPanel(0, face, 1, 0.4, 0.4);

            // Act
            bool replaced = panel.ReplaceOutline(SnappedPanel.BoundaryPoints(Wall(0, 0, 0, 4, Level)), addedArea, 1e-6);

            // Assert
            Assert.Equal(expected, replaced);
            Assert.Single(panel.Face3D.GetInternalEdge3Ds());
            Assert.Equal(expected ? 4 * Level - 1 : 4 * Low - 1, panel.Face3D.GetArea(), 6);
        }

        [Fact]
        public void Execute_DoorNotchInTheBase_IsNotFilled()
        {
            // Arrange: a door drawn as a notch in room B's wall, its head 2.1 m above the floor.
            List<Face3D> faces = Rooms();
            int index = faces.FindIndex(x => System.Math.Abs(x.GetBoundingBox().Max.X - 4.07) < 1e-6 && System.Math.Abs(x.GetBoundingBox().Min.X - 4.07) < 1e-6);
            faces[index] = TestGeometry.CreatePlanarFace(new Point3D(4.07, 0, 0), new Point3D(4.07, 5.2, 0), new Point3D(4.07, 5.2, 2.1), new Point3D(4.07, 5.8, 2.1), new Point3D(4.07, 5.8, 0), new Point3D(4.07, Wide, 0), new Point3D(4.07, Wide, Low), new Point3D(4.07, 0, Low));

            // Act
            Panel3DSnapSolver solver = Extend(faces);

            // Assert
            Assert.DoesNotContain(solver.ExtendRecords, x => x.TargetKind == "cap-source-contact" && x.Kind == ExtendOperationKind.Bottom);
            Assert.True(Span(Between(solver), 5.5).Max > Level + 0.01);
        }

        [Fact]
        public void Apply_StretchAlreadyLiftedToAnotherLevel_StillReachesTheCeilingItWasDrawnAgainst()
        {
            // Arrange: the low stretch (y 5..6) was drawn at 3.0 under its ceiling, which now lies at 3.2. The extend has lifted the
            // stretch to 3.08 only, past another level. The wall's highest part already passes the ceiling.
            Face3D stepped = TestGeometry.CreatePlanarFace(new Point3D(4, 0, 0), new Point3D(4, 6, 0), new Point3D(4, 6, 3.08), new Point3D(4, 5, 3.08), new Point3D(4, 5, 3.25), new Point3D(4, 0, 3.25));
            List<Face3D> drawn = new List<Face3D> { Wall(4, 0, 4, 5, 3.2), Wall(4, 0, 4, 6, 3.0), Cap(4, 9, 0, 6, 3.0) };
            List<SnappedPanel> panels = new List<SnappedPanel> { new SnappedPanel(0, stepped, 1, 0.4, 0.4), new SnappedPanel(1, Cap(4, 9, 0, 6, 3.2), 1, 0.4, 0.4) };
            ResidualContactLineage lineage = new ResidualContactLineage(drawn, new List<List<int>> { new List<int> { 0, 1 }, new List<int> { 2 } }, new List<bool> { true, true }, 0.3, 0.4, 0.05);

            // Act
            SteppedWallContact.Apply(panels, lineage, 0.05, 0.05, 1e-6, null);

            // Assert
            Assert.Equal(3.25, Span(panels[0].Face3D, 5.5).Max, 6);
            Assert.Equal(3.25, Span(panels[0].Face3D, 2).Max, 6);
        }

        [Theory]
        [InlineData(0.15)] // the ceiling moved 0.2 m, farther than a level moves here
        [InlineData(0.3)]
        public void Apply_CeilingMovedOffTheStretch_IsFollowedWithinTheLevelReachOnly(double levelReach)
        {
            // Arrange
            Face3D stepped = TestGeometry.CreatePlanarFace(new Point3D(4, 0, 0), new Point3D(4, 6, 0), new Point3D(4, 6, 3.0), new Point3D(4, 5, 3.0), new Point3D(4, 5, 3.25), new Point3D(4, 0, 3.25));
            List<Face3D> drawn = new List<Face3D> { Wall(4, 0, 4, 5, 3.2), Wall(4, 0, 4, 6, 3.0), Cap(4, 9, 0, 6, 3.0) };
            List<SnappedPanel> panels = new List<SnappedPanel> { new SnappedPanel(0, stepped, 1, 0.4, 0.4), new SnappedPanel(1, Cap(4, 9, 0, 6, 3.2), 1, 0.4, 0.4) };
            ResidualContactLineage lineage = new ResidualContactLineage(drawn, new List<List<int>> { new List<int> { 0, 1 }, new List<int> { 2 } }, new List<bool> { true, true }, levelReach, 0.4, 0.05);

            // Act
            SteppedWallContact.Apply(panels, lineage, 0.05, 0.05, 1e-6, null);

            // Assert
            Assert.Equal(levelReach < 0.2 ? 3.0 : 3.25, Span(panels[0].Face3D, 5.5).Max, 6);
        }

        [Theory]
        [InlineData(0.25, 0.1, true, true)]  // the crossing wall moved 0.25 m along: the strip belongs to the floor beside it
        [InlineData(0.25, 0.1, false, false)] // no wall moved: the strip was drawn off the floor
        [InlineData(0.5, 0.1, true, false)]  // wider than any move of the clean stage
        [InlineData(0.25, 0.4, true, false)] // farther from the floor than a level moves
        [InlineData(0.25, 2.1, true, false)] // a narrow door
        public void Apply_StripBesideTheDrawnContact_IsClosedWithinTheCleanMovesOnly(double width, double height, bool crossing, bool closed)
        {
            // Arrange: the wall drawn from y 5 stands on its floor and is extended through it; the strip before y 5 is not.
            // The crossing wall was drawn at y 5, the end of that floor, and stands at the start of the strip now.
            double y = 5 - width;
            Face3D stepped = TestGeometry.CreatePlanarFace(new Point3D(4, 0, -0.05), new Point3D(4, y, -0.05), new Point3D(4, y, height), new Point3D(4, 5, height), new Point3D(4, 5, -0.05), new Point3D(4, 9, -0.05), new Point3D(4, 9, 3), new Point3D(4, 0, 3));
            List<Face3D> drawn = new List<Face3D> { TestGeometry.CreatePlanarFace(new Point3D(4, 5, 0), new Point3D(4, 9, 0), new Point3D(4, 9, 3), new Point3D(4, 5, 3)), Cap(4, 9, 5, 9, 0) };
            List<SnappedPanel> panels = new List<SnappedPanel> { new SnappedPanel(0, stepped, 1, 0.4, 0.4), new SnappedPanel(1, Cap(4, 9, 4, 9, 0), 1, 0.4, 0.4) };
            List<List<int>> sources = new List<List<int>> { new List<int> { 0 }, new List<int> { 1 } };
            if (crossing)
            {
                AddCrossing(panels, drawn, sources, 5, y);
            }

            ResidualContactLineage lineage = new ResidualContactLineage(drawn, sources, sources.ConvertAll(_ => true), 0.3, 0.4, 0.05);

            // Act
            SteppedWallContact.Apply(panels, lineage, 0.05, 0.05, 1e-6, null);

            // Assert
            Assert.Equal(closed ? -0.05 : height, Span(panels[0].Face3D, 5 - width / 2).Min, 6);
        }

        [Theory]
        [InlineData(4.75, false, 0.2)] // nothing tells which floor the strip belongs to
        [InlineData(4.55, false, 0.2)] // nearer to the lower floor, but no wall moved: distance is no evidence
        [InlineData(4.55, true, -0.05)] // the wall at the end of the lower floor moved to the start of the strip
        public void Apply_StripBetweenTwoDrawnFloors_FollowsTheMovedWallOnly(double upperEnd, bool crossing, double expected)
        {
            // Arrange: Towers, a wall over a raised floor (y 0..upperEnd at 0.25) and a lower floor (y 5..9 at 0), the strip between them
            // at y 4.75..5. Taken to the lower floor in the tie, it closed a void under the raised floor and made a false room.
            Face3D stepped = TestGeometry.CreatePlanarFace(new Point3D(4, 0, 0.2), new Point3D(4, 4.75, 0.2), new Point3D(4, 4.75, 0.201), new Point3D(4, 5, 0.201), new Point3D(4, 5, -0.05), new Point3D(4, 9, -0.05), new Point3D(4, 9, 3), new Point3D(4, 0, 3));
            Face3D Drawn(double y0, double y1, double z) => TestGeometry.CreatePlanarFace(new Point3D(4, y0, z), new Point3D(4, y1, z), new Point3D(4, y1, 3), new Point3D(4, y0, 3));
            List<Face3D> drawn = new List<Face3D> { Drawn(0, upperEnd, 0.25), Drawn(5, 9, 0), Cap(4, 9, 0, upperEnd, 0.25), Cap(4, 9, 5, 9, 0) };
            List<SnappedPanel> panels = new List<SnappedPanel> { new SnappedPanel(0, stepped, 1, 0.4, 0.4), new SnappedPanel(1, Cap(4, 9, 0, upperEnd, 0.25), 1, 0.4, 0.4), new SnappedPanel(2, Cap(4, 9, 4.6, 9, 0), 1, 0.4, 0.4) };
            List<List<int>> sources = new List<List<int>> { new List<int> { 0, 1 }, new List<int> { 2 }, new List<int> { 3 } };
            if (crossing)
            {
                AddCrossing(panels, drawn, sources, 5, 4.75);
            }

            ResidualContactLineage lineage = new ResidualContactLineage(drawn, sources, sources.ConvertAll(_ => true), 0.3, 0.5, 0.05);

            // Act
            SteppedWallContact.Apply(panels, lineage, 0.05, 0.05, 1e-6, null);

            // Assert
            Assert.Equal(expected, Span(panels[0].Face3D, 4.875).Min, 2);
            Assert.Equal(0.2, Span(panels[0].Face3D, 2).Min, 6);
        }

        [Fact]
        public void Apply_HigherFloorOnTheOtherSide_DoesNotHoldTheStrip()
        {
            // Arrange: the strip (y 4.75..5, foot at 0.1) ends beside the floor at 0. Across the wall a floor at 0.25 runs the whole length;
            // the wall passes that one by 0.15, so the strip does not stand on it.
            Face3D stepped = TestGeometry.CreatePlanarFace(new Point3D(4, 0, -0.05), new Point3D(4, 4.75, -0.05), new Point3D(4, 4.75, 0.1), new Point3D(4, 5, 0.1), new Point3D(4, 5, -0.05), new Point3D(4, 9, -0.05), new Point3D(4, 9, 3), new Point3D(4, 0, 3));
            Face3D Drawn(double y0, double y1, double z) => TestGeometry.CreatePlanarFace(new Point3D(4, y0, z), new Point3D(4, y1, z), new Point3D(4, y1, 3), new Point3D(4, y0, 3));
            List<Face3D> drawn = new List<Face3D> { Drawn(0, 9, 0.25), Drawn(5, 9, 0), Cap(0, 4, 0, 9, 0.25), Cap(4, 9, 5, 9, 0) };
            List<SnappedPanel> panels = new List<SnappedPanel> { new SnappedPanel(0, stepped, 1, 0.4, 0.4), new SnappedPanel(1, Cap(0, 4, 0, 9, 0.25), 1, 0.4, 0.4), new SnappedPanel(2, Cap(4, 9, 4.6, 9, 0), 1, 0.4, 0.4) };
            List<List<int>> sources = new List<List<int>> { new List<int> { 0, 1 }, new List<int> { 2 }, new List<int> { 3 } };
            AddCrossing(panels, drawn, sources, 5, 4.75);
            ResidualContactLineage lineage = new ResidualContactLineage(drawn, sources, sources.ConvertAll(_ => true), 0.3, 0.4, 0.05);

            // Act
            SteppedWallContact.Apply(panels, lineage, 0.05, 0.05, 1e-6, null);

            // Assert
            Assert.Equal(-0.05, Span(panels[0].Face3D, 4.875).Min, 6);
        }

        /// <summary>A wall across the stepped one, on the room's side: drawn at <paramref name="from"/>, now at <paramref name="to"/>.</summary>
        private static void AddCrossing(List<SnappedPanel> panels, List<Face3D> drawn, List<List<int>> sources, double from, double to)
        {
            sources.Add(new List<int> { drawn.Count });
            drawn.Add(Wall(4, from, 9, from, 3));
            panels.Add(new SnappedPanel(panels.Count, Wall(4, to, 9, to, 3), 1, 0.4, 0.4));
        }

        [Theory]
        [InlineData(0.009, true)]
        [InlineData(0.010, true)]
        [InlineData(0.011, false)]
        [InlineData(0.015, false)]
        [InlineData(0.019, false)]
        [InlineData(0.020, false)]
        public void Execute_GapBetweenWallAndCeiling_IsContactUpToTenMillimetresOnly(double gap, bool contact)
        {
            foreach (double offset in new[] { 0.0, 1e3, 1e6 })
            {
                // Arrange
                List<Face3D> faces = Rooms(ceilingB: Low + gap).ConvertAll(x => Map(x, p => new Point3D(offset + p.X, offset + p.Y, offset + p.Z)));

                // Act
                Panel3DSnapSolver solver = Extend(faces);

                // Assert
                Assert.True(contact == solver.ExtendRecords.Any(x => x.TargetKind == "cap-source-contact"), $"gap {gap} at {offset}");
            }
        }

        [Theory]
        [InlineData(0.1)]
        [InlineData(0.25)]
        [InlineData(0.39)]
        public void Execute_CeilingDrawnShortOfTheCorner_LeavesTheGapOpen(double gap)
        {
            // Arrange: room B's ceiling starts at y = gap. No wall moves over that gap.
            List<Face3D> faces = Rooms();
            faces[7] = Cap(4.07, 9, gap, Wide, Low);

            // Act
            Face3D wall = Between(Extend(faces));

            // Assert
            Assert.Equal(Low, Span(wall, gap / 2).Max, 6);
            Assert.True(Span(wall, 0.7).Max > Level + 0.01);
        }

        [Theory]
        [InlineData(0.1)]
        [InlineData(0.25)]
        [InlineData(0.39)]
        public void Execute_ShaftInTheCeilingAtTheWall_IsNotBridged(double width)
        {
            // Arrange: a shaft in room B's ceiling, centred at y 0.5, touches the wall between two contacts.
            List<Face3D> faces = Rooms();
            double from = 0.5 - width / 2, to = 0.5 + width / 2;
            faces[7] = TestGeometry.CreatePlanarFace(new Point3D(4.07, 0, Low), new Point3D(9, 0, Low), new Point3D(9, Wide, Low), new Point3D(4.07, Wide, Low),
                new Point3D(4.07, to, Low), new Point3D(4.6, to, Low), new Point3D(4.6, from, Low), new Point3D(4.07, from, Low));

            // Act
            Face3D wall = Between(Extend(faces));

            // Assert
            Assert.Equal(Low, Span(wall, 0.5).Max, 6);
            Assert.All(new[] { from / 2, (to + 1) / 2 }, y => Assert.True(Span(wall, y).Max > Level + 0.01, $"y {y}"));
        }

        [Theory]
        [InlineData(0.39)]
        [InlineData(0.4)]
        public void Execute_ContactOfTheHigherRoomBesideTheStretch_IsNotBorrowed(double start)
        {
            // Arrange: room A runs from y = start, and room B's ceiling is drawn 0.05 m above its walls. The stretch before room A
            // is within reach of room A's contact, but it was drawn against no ceiling.
            List<Face3D> faces = Rooms(ceilingB: Low + 0.05);
            for (int i = 0; i < 6; i++)
            {
                faces[i] = Map(faces[i], p => new Point3D(p.X, p.Y < 3 ? start : Wide - start, p.Z));
            }

            // Act
            Panel3DSnapSolver solver = Extend(faces);

            // Assert
            Assert.DoesNotContain(solver.ExtendRecords, x => x.TargetKind == "cap-source-contact");
        }

        [Theory]
        [InlineData(2.98, 2, 0)]
        [InlineData(2.99, 1, 1)] // the lower stretch would touch the notch above it
        [InlineData(3.05, 1, 1)] // ... and cross it
        public void Apply_ExtendedOutlineWouldCrossItself_KeepsTheOtherStretchAndReportsIt(double cap, int extended, int refused)
        {
            // Arrange: two stretches at 2.9 below one ceiling. A slot in the wall starts 0.14 m above the first of them.
            Point3D P(double y, double z) => new Point3D(4, y, z);
            Face3D wall = TestGeometry.CreatePlanarFace(P(0, 0), P(6, 0), P(6, 3.3), P(5, 3.3), P(5, 2.9), P(4, 2.9), P(4, 3.3), P(0, 3.3), P(0, 3.04), P(2, 3.04), P(2, 2.9), P(0, 2.9));
            List<SnappedPanel> panels = new List<SnappedPanel> { new SnappedPanel(0, wall, 1, 0.4, 0.4), new SnappedPanel(1, Cap(4, 9, 0, 6, cap), 1, 0.4, 0.4) };
            ResidualContactLineage lineage = new ResidualContactLineage(new List<Face3D> { wall, Cap(4, 9, 0, 6, 2.9) }, new List<List<int>> { new List<int> { 0 }, new List<int> { 1 } }, new List<bool> { true, true }, 0.3, 0.4, 0.05);
            List<ExtendRecord> records = new List<ExtendRecord>();

            // Act
            SteppedWallContact.Apply(panels, lineage, 0.05, 0.05, 1e-6, records);

            // Assert
            List<Point3D> outline = SnappedPanel.BoundaryPoints(panels[0].Face3D);
            NetTopologySuite.Geometries.Coordinate[] ring = outline.Append(outline[0]).Select(x => new NetTopologySuite.Geometries.Coordinate(x.Y, x.Z)).ToArray();
            Assert.True(new NetTopologySuite.Geometries.GeometryFactory().CreatePolygon(ring).IsValid);
            Assert.Equal(extended, records.Count);
            Assert.Equal(refused, lineage.Messages.Count);
            Assert.Equal(cap + 0.05, Span(panels[0].Face3D, 4.5).Max, 6);
        }

        [Fact]
        public void Execute_InputAlreadyClean_HasNoDrawnContactAndIsLeft()
        {
            // Arrange: Extend3D on its own receives the cleaned wall, not the walls it was made from.
            Panel3DSnapSolver clean = Extend(Rooms(), set: x => { x.StopAfterClean = true; });

            // Act
            Panel3DSnapSolver solver = Extend(clean.CleanFace3Ds.ToList(), alreadyClean: true);

            // Assert
            Assert.DoesNotContain(solver.ExtendRecords, x => x.TargetKind == "cap-source-contact");
        }

        [Fact]
        public void Execute_TiltedModel_GivesTheSameWall()
        {
            // Arrange: the whole model turned 15 degrees about the y axis.
            double c = System.Math.Cos(System.Math.PI / 12), s = System.Math.Sin(System.Math.PI / 12);
            Point3D Turn(Point3D p) => new Point3D(c * p.X + s * p.Z, p.Y, c * p.Z - s * p.X);
            Point3D Back(Point3D p) => new Point3D(c * p.X - s * p.Z, p.Y, c * p.Z + s * p.X);

            // Act
            Face3D upright = Between(Extend(Rooms()));
            Face3D tilted = Between(Extend(Rooms().ConvertAll(x => Map(x, Turn)), up: new Vector3D(s, 0, c)), Back);

            // Assert
            Assert.All(new[] { 0.5, 3, 5.5 }, y =>
            {
                Assert.Equal(Span(upright, y).Min, Span(tilted, y).Min, 4);
                Assert.Equal(Span(upright, y).Max, Span(tilted, y).Max, 4);
            });
            Assert.True(Span(tilted, 0.5).Max > Low + 0.05);
        }

        [Fact]
        public void Execute_LowStretchExtended_IsRecordedWithItsCeiling()
        {
            // Act
            Panel3DSnapSolver solver = Extend(Rooms());

            // Assert: one record per stretch, naming the drawn height and the new one.
            List<ExtendRecord> records = solver.ExtendRecords.Where(x => x.TargetKind == "cap-source-contact").ToList();
            Assert.Equal(2, records.Count);
            Assert.All(records, x =>
            {
                Assert.Equal(ExtendOperationKind.Top, x.Kind);
                Assert.Equal(Low, x.FromValue, 6);
                Assert.Equal(Ceiling(solver) + 0.05, x.ToValue, 6);
                Assert.True(x.TargetPanelIndex >= 0);
            });
        }
    }
}
