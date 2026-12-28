// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;
using SAM.Core.OCCT;
using SAM.Geometry.Grasshopper.OCCT;
using SAM.Geometry.OCCT;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;
using Recorder = SAM.OCCT.GrasshopperTests.CreateShellsSewGuardComponentTests.RecordingDataAccess;

namespace SAM.OCCT.GrasshopperTests
{
    /// <summary>
    /// SAMOCCT.Validate validates each supplied shell on its own and combines the reports, so rooms that share a wall are
    /// not reported as self-intersecting; loose faces stay one set.
    /// </summary>
    public class ValidateComponentTests
    {
        /// <summary>The six faces of the box x0..x0+1, 0..1, 0..1; without the lid when open.</summary>
        private static List<Face3D> Box(double x0, bool open = false)
        {
            double x1 = x0 + 1;
            List<Face3D> result = new List<Face3D>
            {
                NativeRuntime.Quad(x0, 0, 0, x1, 0, 0, x1, 1, 0, x0, 1, 0),
                NativeRuntime.Quad(x0, 0, 0, x1, 0, 0, x1, 0, 1, x0, 0, 1),
                NativeRuntime.Quad(x0, 1, 0, x1, 1, 0, x1, 1, 1, x0, 1, 1),
                NativeRuntime.Quad(x0, 0, 0, x0, 1, 0, x0, 1, 1, x0, 0, 1),
                NativeRuntime.Quad(x1, 0, 0, x1, 1, 0, x1, 1, 1, x1, 0, 1),
            };
            if (!open)
            {
                result.Add(NativeRuntime.Quad(x0, 0, 1, x1, 0, 1, x1, 1, 1, x0, 1, 1));
            }

            return result;
        }

        private static GH_ObjectWrapper Wrap(object value) => new GH_ObjectWrapper(value);

        // The component's grouping and aggregation are internal; InternalsVisibleTo on that assembly would make the
        // linked OcctDiagnosticReporter ambiguous with the analytical one, so they are reached by reflection.
        private static object Invoke(string name, params object[] args)
        {
            return typeof(SAMOCCTValidate).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, args);
        }

        private static dynamic Value(object target, string name) => target.GetType().GetProperty(name).GetValue(target);

        private static (string Label, List<Face3D> Face3Ds)[] Group(List<GH_ObjectWrapper> wrappers)
        {
            return ((System.Collections.IEnumerable)Invoke("Group", wrappers)).Cast<object>().Select(x => ((string)Value(x, "Label"), (List<Face3D>)Value(x, "Face3Ds"))).ToArray();
        }

        private static (bool Successful, bool IsValid, bool IsWatertight, List<Point3D> IssueLocations, List<string> Issues, List<string> Diagnostics, List<string> Failed) Aggregate(List<GH_ObjectWrapper> wrappers)
        {
            Type delegateType = typeof(SAMOCCTValidate).GetNestedType("Validator", BindingFlags.NonPublic);
            Delegate validator = Delegate.CreateDelegate(delegateType, typeof(ValidateComponentTests).GetMethod(nameof(Fake), BindingFlags.NonPublic | BindingFlags.Static));
            object outcome = Invoke("Validate", Invoke("Group", wrappers), validator);
            return (Value(outcome, "Successful"), Value(outcome, "IsValid"), Value(outcome, "IsWatertight"), Value(outcome, "IssueLocations"), Value(outcome, "Issues"), Value(outcome, "Diagnostics"), Value(outcome, "Failed"));
        }

        [Fact]
        public void Group_ShellsAndLooseFaces_OneGroupPerShellThenTheLooseSet()
        {
            // Arrange: two shells with a loose face between them
            List<GH_ObjectWrapper> wrappers = new List<GH_ObjectWrapper> { Wrap(new Shell(Box(0))), Wrap(Box(5)[0]), Wrap(new Shell(Box(1))) };

            // Act
            (string Label, List<Face3D> Face3Ds)[] groups = Group(wrappers);

            // Assert
            Assert.Equal(new[] { "Input 0", "Input 2", "Loose faces (input 1)" }, groups.Select(x => x.Label));
            Assert.Equal(new[] { 6, 6, 1 }, groups.Select(x => x.Face3Ds.Count));
        }

        [Fact]
        public void Group_LooseFacesOnly_AreOneSet()
        {
            // Arrange / Act
            (string Label, List<Face3D> Face3Ds)[] groups = Group(Box(0).Select(Wrap).ToList());

            // Assert
            Assert.Equal(6, Assert.Single(groups).Face3Ds.Count);
        }

        private static bool Fake(List<Face3D> face3Ds, out OcctValidationReport report, out OcctCellComplexResult result)
        {
            result = new OcctCellComplexResult();
            if (face3Ds.Count == 5)
            {
                report = null;
                result.AddDiagnostic(OcctDiagnosticSeverity.Error, "SAM_OCCT_VALIDATE_NATIVE_FAILED", "Failed.");
                return false;
            }

            report = new OcctValidationReport(true, true, new[] { new OcctValidationIssue(OcctValidationIssueCategory.SmallEdge, new Point3D(1, 2, 3), 0) });
            result.AddDiagnostic(OcctDiagnosticSeverity.Info, "SAM_OCCT_VALIDATE_SUCCESS", "Done.");
            return true;
        }

        [Fact]
        public void Validate_OneGroupFails_NotSuccessfulNotValidAndTheOthersStillReport()
        {
            // Arrange
            List<GH_ObjectWrapper> wrappers = new List<GH_ObjectWrapper> { Wrap(new Shell(Box(0, open: true))), Wrap(new Shell(Box(1))) };

            // Act
            var outcome = Aggregate(wrappers);

            // Assert
            Assert.False(outcome.Successful);
            Assert.False(outcome.IsValid);
            Assert.False(outcome.IsWatertight);
            Assert.Equal(new[] { "Input 0" }, outcome.Failed);
            Assert.StartsWith("Input 1: ", Assert.Single(outcome.Issues));
            Assert.Single(outcome.IssueLocations);
            Assert.Equal(new[] { "SAM_OCCT_VALIDATE_NATIVE_FAILED: Input 0: Failed.", "SAM_OCCT_VALIDATE_SUCCESS: Input 1: Done." }, outcome.Diagnostics);
        }

        [Fact]
        public void Validate_SingleGroup_LinesCarryNoInputPrefix()
        {
            // Arrange / Act
            var outcome = Aggregate(new List<GH_ObjectWrapper> { Wrap(new Shell(Box(0))) });

            // Assert
            Assert.True(outcome.Successful);
            Assert.StartsWith("Small / degenerate edge", Assert.Single(outcome.Issues));
            Assert.Equal("SAM_OCCT_VALIDATE_SUCCESS: Done.", Assert.Single(outcome.Diagnostics));
        }

        [SkippableFact]
        public void SolveInstance_AdjacentClosedShells_AreValidAndWatertight()
        {
            Skip.IfNot(NativeRuntime.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange / Act
            Dictionary<int, object> outputs = Run(new Shell(Box(0)), new Shell(Box(1)), new Shell(Box(2)));

            // Assert
            Assert.True((bool)outputs[0]);
            Assert.True((bool)outputs[1]);
            Assert.Empty((IEnumerable<string>)outputs[3]);
            Assert.True((bool)outputs[5]);
        }

        [SkippableFact]
        public void SolveInstance_OneOpenShellAmongClosed_ReportsItsInput()
        {
            Skip.IfNot(NativeRuntime.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange / Act
            Dictionary<int, object> outputs = Run(new Shell(Box(0)), new Shell(Box(1, open: true)));

            // Assert
            Assert.False((bool)outputs[1]);
            List<string> issues = ((IEnumerable<string>)outputs[3]).ToList();
            Assert.NotEmpty(issues);
            Assert.All(issues, x => Assert.StartsWith("Input 1: ", x));
            Assert.Equal(issues.Count, ((System.Collections.ICollection)outputs[2]).Count);
            Assert.True((bool)outputs[5]);
        }

        [SkippableFact]
        public void SolveInstance_LooseFacesOfOneBox_AreValidatedTogether()
        {
            Skip.IfNot(NativeRuntime.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange / Act
            Dictionary<int, object> closed = Run(Box(0).Cast<object>().ToArray());
            Dictionary<int, object> open = Run(Box(0, open: true).Cast<object>().ToArray());

            // Assert
            Assert.True((bool)closed[1]);
            Assert.False((bool)open[1]);
            Assert.NotEmpty((IEnumerable<string>)open[3]);
        }

        private static Dictionary<int, object> Run(params object[] geometry)
        {
            SAMOCCTValidate component = new SAMOCCTValidate();
            component.Params.Input[0].AddVolatileDataList(new GH_Path(0), geometry.Select(Wrap).ToList());
            int run = component.Params.IndexOfInputParam("_run");
            component.Params.Input[run].AddVolatileData(new GH_Path(0), 0, new GH_Boolean(true));

            Type iterator = typeof(GH_Component).GetNestedType("GH_StructureIterator", BindingFlags.NonPublic | BindingFlags.Public);
            IGH_DataAccess access = DispatchProxy.Create<IGH_DataAccess, Recorder>();
            Recorder recorder = (Recorder)(object)access;
            recorder.Inner = (IGH_DataAccess)Activator.CreateInstance(iterator, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance, null, new object[] { component }, null);
            typeof(SAMOCCTValidate).GetMethod("SolveInstance", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(component, new object[] { access });
            return recorder.Outputs;
        }
    }
}
