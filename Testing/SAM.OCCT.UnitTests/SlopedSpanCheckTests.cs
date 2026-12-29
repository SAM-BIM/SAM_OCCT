// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Core;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary>
    /// <see cref="SpaceMatcher"/> on rooms under a sloped roof, which a level datum (one height) cannot describe.
    /// The room is 4 x 4 m with a mono-pitch roof from 3 m at y = 0 to 4 m at y = 4. Pure managed.
    /// </summary>
    public class SlopedSpanCheckTests
    {
        private static Face3D Face(params Point3D[] points) =>
            Face3D.Create(new List<IClosedPlanar3D> { new Polygon3D(points.ToList()) });

        private static Point3D P(double x, double y, double z) => new Point3D(x, y, z);

        private static Face3D Level(double z) => Face(P(0, 0, z), P(4, 0, z), P(4, 4, z), P(0, 4, z));

        private static Face3D Roof(double low, double high) => Face(P(0, 0, low), P(4, 0, low), P(4, 4, high), P(0, 4, high));

        private static List<CellGeometry> Cells(Face3D roof, double low, double high)
        {
            Shell shell = new Shell(new List<Face3D>
            {
                Level(0),
                roof,
                Face(P(0, 0, 0), P(4, 0, 0), P(4, 0, low), P(0, 0, low)),
                Face(P(0, 4, 0), P(4, 4, 0), P(4, 4, high), P(0, 4, high)),
                Face(P(0, 0, 0), P(0, 4, 0), P(0, 4, high), P(0, 0, low)),
                Face(P(4, 0, 0), P(4, 4, 0), P(4, 4, high), P(4, 0, low))
            });

            return new List<CellGeometry> { new CellGeometry(0, shell, P(2, 2, high / 2), 16 * (low + high) / 2) };
        }

        private static List<Panel> Panels(params Face3D[] faces) =>
            faces.Select(x => global::SAM.Analytical.Create.Panel(new Construction("Test"), PanelType.Floor, x)).ToList();

        private static SpaceMatchReport Match(List<CellGeometry> cells, List<Panel> sourcePanels, params Face3D[] levelFaces)
        {
            Space space = new Space(Guid.NewGuid(), "Room", P(2, 2, 1));
            ExpectedSpaceSet set = ExpectedSpaceSet.Create(new[] { space }, sourcePanels ?? Panels(levelFaces));
            return SpaceMatcher.Match(set, cells, sourcePanels: sourcePanels);
        }

        [Theory]
        [InlineData(3, 4)]
        [InlineData(3, 7)] // 37 degrees: no level datum comes from a roof this steep
        public void Match_SlopedRoomAgreesWithSourcePanels_MatchesAndIsValid(double low, double high)
        {
            // Arrange
            List<Panel> sources = Panels(Level(0), Roof(low, high));

            // Act
            SpaceMatchReport report = Match(Cells(Roof(low, high), low, high), sources);

            // Assert
            Assert.Equal(SpaceMatchOutcome.Matched, report.SpaceMatches[0].Outcome);
            Assert.True(report.Valid);
        }

        [Fact]
        public void Match_SlopedRoomWithoutSourcePanels_IsNotVerifiableAndInvalid()
        {
            // Act
            SpaceMatchReport report = Match(Cells(Roof(3, 4), 3, 4), null, Level(0), Roof(3, 4));

            // Assert
            Assert.Equal(SpaceMatchOutcome.SpanNotVerifiable, report.SpaceMatches[0].Outcome);
            Assert.False(report.Valid);
            List<string> lines = report.ToLines();
            Assert.EndsWith("incorrect=0 extra=0 unverified=1", lines[0]);
            Assert.Contains(lines, x => x.StartsWith("SAM_OCCT_SPACEMATCH: UNVERIFIED "));
        }

        [Fact]
        public void Match_RoomCappedFlatBelowSourceRoof_IsIncorrectlyBounded()
        {
            // Act
            SpaceMatchReport report = Match(Cells(Level(3), 3, 3), Panels(Level(0), Roof(3, 4)));

            // Assert
            Assert.Equal(SpaceMatchOutcome.IncorrectlyBounded, report.SpaceMatches[0].Outcome);
            Assert.False(report.Valid);
        }

        [Fact]
        public void Match_SlopedRoomRoofAwayFromSourceRoof_IsIncorrectlyBounded()
        {
            // Act
            SpaceMatchReport report = Match(Cells(Roof(3, 4), 3, 4), Panels(Level(0), Roof(4, 5)));

            // Assert
            Assert.Equal(SpaceMatchOutcome.IncorrectlyBounded, report.SpaceMatches[0].Outcome);
            Assert.False(report.Valid);
        }

        [Fact]
        public void Match_SourceFloorCrossesSlopedRoom_IsIncorrectlyBounded()
        {
            // Act
            SpaceMatchReport report = Match(Cells(Roof(3, 4), 3, 4), Panels(Level(0), Level(1.8), Roof(3, 4)));

            // Assert
            Assert.Equal(SpaceMatchOutcome.IncorrectlyBounded, report.SpaceMatches[0].Outcome);
            Assert.Contains("crosses the room", report.SpaceMatches[0].Detail);
        }

        [Fact]
        public void Match_FlatRoomShortOfItsCeilingWithSourcePanels_IsStillIncorrectlyBounded()
        {
            // Arrange: flat rooms keep the level datum check.
            List<Panel> sources = Panels(Level(0), Level(3));

            // Act
            SpaceMatchReport report = Match(Cells(Level(2), 2, 2), sources);

            // Assert
            Assert.Equal(SpaceMatchOutcome.IncorrectlyBounded, report.SpaceMatches[0].Outcome);
            Assert.Contains("expected span", report.SpaceMatches[0].Detail);
        }

        [Theory]
        [InlineData(4, 5)] // the roof's plane is 1.46 m from the world origin along its normal, which is not a height
        [InlineData(4, 4.4)] // 2.96 m
        public void Match_FlatRoomWithSlopedSourceRoofElsewhere_IsMatched(double low, double high)
        {
            // Arrange
            Face3D roof = Face(P(0, 10, low), P(4, 10, low), P(4, 14, high), P(0, 14, high));
            List<Panel> sources = Panels(Level(0), Level(3.5), roof);

            // Act
            SpaceMatchReport report = Match(Cells(Level(3.5), 3.5, 3.5), sources);

            // Assert
            Assert.Equal(SpaceMatchOutcome.Matched, report.SpaceMatches[0].Outcome);
            Assert.Equal(new[] { 0.0, 3.5 }, report.LevelGroupDatums);
        }

        [Fact]
        public void Match_NearlyFlatRoofFarFromOrigin_IsMatched()
        {
            // Arrange: a roof fall of 0.1 m over 4 m, 200 m from the origin (plane offset -2 m).
            Vector3D move = new Vector3D(0, 200, 0);
            Shell shell = Cells(Roof(3, 3.1), 3, 3.1)[0].Shell.GetMoved(move) as Shell;
            List<Panel> sources = Panels(Level(0).GetMoved(move) as Face3D, Roof(3, 3.1).GetMoved(move) as Face3D);
            Space space = new Space(Guid.NewGuid(), "Room", P(2, 202, 1));

            // Act
            SpaceMatchReport report = SpaceMatcher.Match(ExpectedSpaceSet.Create(new[] { space }, sources),
                new List<CellGeometry> { new CellGeometry(0, shell, P(2, 202, 1.5), 48.8) }, sourcePanels: sources);

            // Assert
            Assert.Equal(SpaceMatchOutcome.Matched, report.SpaceMatches[0].Outcome);
        }

        [Fact]
        public void Create_RoomUnderSlopedRoofBesideFlatLevels_KeepsItsSpan()
        {
            // Arrange: the span only feeds the missing-wall evidence of a merged pair.
            Space space = new Space(Guid.NewGuid(), "Room", P(2, 2, 1));

            // Act
            ExpectedSpaceSet set = ExpectedSpaceSet.Create(new[] { space }, Panels(Level(0), Roof(3, 4)));

            // Assert
            Assert.Equal(0, set.LevelSpans[space.Guid][0], 3);
            Assert.Equal(2.910, set.LevelSpans[space.Guid][1], 3);
        }
    }
}
