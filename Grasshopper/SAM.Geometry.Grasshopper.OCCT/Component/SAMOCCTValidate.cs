// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using Grasshopper.Kernel;
using Grasshopper.Kernel.Types;
using SAM.Core;
using SAM.Core.Grasshopper;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SAM.Geometry.Grasshopper.OCCT
{
    public class SAMOCCTValidate : GH_SAMVariableOutputParameterComponent
    {
        public override Guid ComponentGuid => new Guid("2c7e9d14-8a35-4f6b-9c0e-71d5b8e3a4f2");

        public override string LatestComponentVersion => "0.2.0";

        public override GH_Exposure Exposure => GH_Exposure.secondary;

        protected override System.Drawing.Bitmap Icon => SAMOCCTIcon.SAM_GH_FaceValidate;

        public SAMOCCTValidate()
          : base("SAMOCCT.Validate", "SAMOCCT.Validate", "Validate boundary geometry with OCCT (BRepCheck_Analyzer + ShapeAnalysis_FreeBounds + optional BOPAlgo_ArgumentAnalyzer) and locate why it does not close: naked (open) edges, self-intersections and small/invalid faces, each with an XYZ location. Each shell is validated on its own, so rooms that share a wall do not count against each other; loose faces are validated together as one set. Use it to find the gap before SAMOCCT.CreateShells fails to build a watertight volume (issue #37).", "SAM", "OCCT")
        {
        }

        protected override GH_SAMParam[] Inputs
        {
            get
            {
                List<GH_SAMParam> result = new List<GH_SAMParam>();

                result.Add(new GH_SAMParam(new global::Grasshopper.Kernel.Parameters.Param_GenericObject() { Name = "_geometry", NickName = "_geometry", Description = "Geometry to validate. Each Shell (SAM Shell, Brep or polysurface with two or more faces) is validated on its own. Loose SAM Face3Ds, panels, single-face surfaces and mesh triangles are validated together as one set. Each set is sewn before the kernel analysers run.", Access = GH_ParamAccess.list }, ParamVisibility.Binding));

                global::Grasshopper.Kernel.Parameters.Param_Boolean checkSelfIntersections = new global::Grasshopper.Kernel.Parameters.Param_Boolean() { Name = "checkSelfIntersections_", NickName = "checkSelfIntersections_", Description = "When true (default) the costly BOPAlgo_ArgumentAnalyzer self-intersection / small-edge test runs in addition to the validity and watertightness checks.", Access = GH_ParamAccess.item };
                checkSelfIntersections.SetPersistentData(true);
                result.Add(new GH_SAMParam(checkSelfIntersections, ParamVisibility.Voluntary));

                global::Grasshopper.Kernel.Parameters.Param_Number tolerance = new global::Grasshopper.Kernel.Parameters.Param_Number() { Name = "tolerance_", NickName = "tolerance_", Description = "OCCT tolerance used by the analysers (also the small-face area threshold).", Access = GH_ParamAccess.item };
                tolerance.SetPersistentData(Tolerance.Distance);
                result.Add(new GH_SAMParam(tolerance, ParamVisibility.Voluntary));

                global::Grasshopper.Kernel.Parameters.Param_Boolean run = new global::Grasshopper.Kernel.Parameters.Param_Boolean() { Name = "_run", NickName = "_run", Description = "Run", Access = GH_ParamAccess.item };
                run.SetPersistentData(false);
                result.Add(new GH_SAMParam(run, ParamVisibility.Binding));

                return result.ToArray();
            }
        }

        protected override GH_SAMParam[] Outputs
        {
            get
            {
                List<GH_SAMParam> result = new List<GH_SAMParam>();
                result.Add(new GH_SAMParam(new global::Grasshopper.Kernel.Parameters.Param_Boolean() { Name = "IsValid", NickName = "IsValid", Description = "True when every shell or face set is topologically valid (no invalid faces / self-intersections). False if any one is not, or could not be validated.", Access = GH_ParamAccess.item }, ParamVisibility.Binding));
                result.Add(new GH_SAMParam(new global::Grasshopper.Kernel.Parameters.Param_Boolean() { Name = "IsWatertight", NickName = "IsWatertight", Description = "True when no shell or face set has naked (free) boundary edges, i.e. no gaps. False if any one has, or could not be validated.", Access = GH_ParamAccess.item }, ParamVisibility.Binding));
                result.Add(new GH_SAMParam(new global::Grasshopper.Kernel.Parameters.Param_GenericObject() { Name = "IssueLocations", NickName = "IssueLocations", Description = "A representative point for each located issue (naked edge midpoint, face centroid, etc.).", Access = GH_ParamAccess.list }, ParamVisibility.Binding));
                result.Add(new GH_SAMParam(new global::Grasshopper.Kernel.Parameters.Param_String() { Name = "Issues", NickName = "Issues", Description = "A description of each located issue (category, size and location), aligned with IssueLocations. With more than one shell or face set, each line starts with the _geometry item it came from, e.g. Input 2:.", Access = GH_ParamAccess.list }, ParamVisibility.Binding));
                result.Add(new GH_SAMParam(new global::Grasshopper.Kernel.Parameters.Param_String() { Name = "Diagnostics", NickName = "Diagnostics", Description = "OCCT diagnostics. With more than one shell or face set, each message names the _geometry item it came from.", Access = GH_ParamAccess.list }, ParamVisibility.Binding));
                result.Add(new GH_SAMParam(new global::Grasshopper.Kernel.Parameters.Param_Boolean() { Name = "Successful", NickName = "Successful", Description = "True when validation completed for every shell and face set. It does not mean the geometry is valid: read IsValid and IsWatertight.", Access = GH_ParamAccess.item }, ParamVisibility.Binding));
                return result.ToArray();
            }
        }

        protected override void SolveInstance(IGH_DataAccess dataAccess)
        {
            int index_Successful = Params.IndexOfOutputParam("Successful");
            if (index_Successful != -1)
            {
                dataAccess.SetData(index_Successful, false);
            }

            int index;

            bool run = false;
            index = Params.IndexOfInputParam("_run");
            if (index == -1 || !dataAccess.GetData(index, ref run) || !run)
            {
                return;
            }

            List<GH_ObjectWrapper> objectWrappers = new List<GH_ObjectWrapper>();
            index = Params.IndexOfInputParam("_geometry");
            if (index == -1 || !dataAccess.GetDataList(index, objectWrappers) || objectWrappers == null)
            {
                AddRuntimeMessage(GH_RuntimeMessageLevel.Error, "Invalid data");
                return;
            }

            bool checkSelfIntersections = true;
            index = Params.IndexOfInputParam("checkSelfIntersections_");
            if (index != -1)
            {
                dataAccess.GetData(index, ref checkSelfIntersections);
            }

            double tolerance = Tolerance.Distance;
            index = Params.IndexOfInputParam("tolerance_");
            if (index != -1)
            {
                dataAccess.GetData(index, ref tolerance);
            }

            Outcome outcome = Validate(Group(objectWrappers), (List<Face3D> face3Ds, out OcctValidationReport report, out OcctCellComplexResult result) =>
                Geometry.OCCT.Query.Validate(face3Ds, out report, out result, new OcctBuildOptions { Tolerance = tolerance }, checkSelfIntersections));

            index = Params.IndexOfOutputParam("IsValid");
            if (index != -1)
            {
                dataAccess.SetData(index, outcome.IsValid);
            }

            index = Params.IndexOfOutputParam("IsWatertight");
            if (index != -1)
            {
                dataAccess.SetData(index, outcome.IsWatertight);
            }

            index = Params.IndexOfOutputParam("IssueLocations");
            if (index != -1)
            {
                dataAccess.SetDataList(index, outcome.IssueLocations);
            }

            index = Params.IndexOfOutputParam("Issues");
            if (index != -1)
            {
                dataAccess.SetDataList(index, outcome.Issues);
            }

            index = Params.IndexOfOutputParam("Diagnostics");
            if (index != -1)
            {
                dataAccess.SetDataList(index, outcome.Diagnostics);
            }

            if (index_Successful != -1)
            {
                dataAccess.SetData(index_Successful, outcome.Successful);
            }

            foreach (string diagnostic in outcome.Diagnostics)
            {
                AddRuntimeMessage(GH_RuntimeMessageLevel.Remark, diagnostic);
            }

            foreach (string label in outcome.Failed)
            {
                AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, string.Format("{0} could not be validated, so IsValid and IsWatertight are False. See Diagnostics.", label));
            }
        }

        /// <summary>One set of faces that is sewn and validated on its own.</summary>
        internal sealed class ValidationGroup
        {
            public ValidationGroup(string label, List<Face3D> face3Ds)
            {
                Label = label;
                Face3Ds = face3Ds;
            }

            public string Label { get; }

            public List<Face3D> Face3Ds { get; }
        }

        internal sealed class Outcome
        {
            public bool Successful { get; set; } = true;

            public bool IsValid { get; set; } = true;

            public bool IsWatertight { get; set; } = true;

            public List<Point3D> IssueLocations { get; } = new List<Point3D>();

            public List<string> Issues { get; } = new List<string>();

            public List<string> Diagnostics { get; } = new List<string>();

            public List<string> Failed { get; } = new List<string>();
        }

        internal delegate bool Validator(List<Face3D> face3Ds, out OcctValidationReport report, out OcctCellComplexResult result);

        /// <summary>
        /// One group per supplied shell, in input order, then one group for all loose faces. A one-face "shell" is how a
        /// loose Face3D, panel or single surface converts: it cannot bound a volume, so it belongs to the loose faces.
        /// </summary>
        internal static List<ValidationGroup> Group(IList<GH_ObjectWrapper> objectWrappers)
        {
            List<ValidationGroup> result = new List<ValidationGroup>();
            List<Face3D> looseFace3Ds = new List<Face3D>();
            List<int> looseInputs = new List<int>();
            for (int i = 0; i < objectWrappers.Count; i++)
            {
                List<Face3D> loose = new List<Face3D>();
                if (Query.TryGetSAMGeometries(objectWrappers[i], out List<Shell> shells) && shells != null)
                {
                    List<List<Face3D>> closable = new List<List<Face3D>>();
                    foreach (Shell shell in shells)
                    {
                        List<Face3D> face3Ds = shell?.Face3Ds;
                        if (face3Ds == null)
                        {
                            continue;
                        }

                        if (face3Ds.Count > 1)
                        {
                            closable.Add(face3Ds);
                        }
                        else
                        {
                            loose.AddRange(face3Ds);
                        }
                    }

                    for (int j = 0; j < closable.Count; j++)
                    {
                        string label = closable.Count == 1 ? string.Format("Input {0}", i) : string.Format("Input {0}, shell {1}", i, j);
                        result.Add(new ValidationGroup(label, closable[j]));
                    }
                }
                else if (Query.TryGetSAMGeometries(objectWrappers[i], out List<Face3D> face3Ds) && face3Ds != null)
                {
                    loose.AddRange(face3Ds);
                }

                if (loose.Count != 0)
                {
                    looseFace3Ds.AddRange(loose);
                    looseInputs.Add(i);
                }
            }

            if (looseFace3Ds.Count != 0)
            {
                result.Add(new ValidationGroup(string.Format("Loose faces (input {0})", string.Join(", ", looseInputs)), looseFace3Ds));
            }

            return result;
        }

        /// <summary>
        /// Validates each group and combines the reports. Lines name their group only when there is more than one, so a
        /// single shell or face set reports exactly as before.
        /// </summary>
        internal static Outcome Validate(List<ValidationGroup> groups, Validator validator)
        {
            // Nothing usable: one empty set lets the query report SAM_OCCT_VALIDATE_INPUT_EMPTY.
            if (groups.Count == 0)
            {
                groups = new List<ValidationGroup> { new ValidationGroup(string.Empty, new List<Face3D>()) };
            }

            Outcome outcome = new Outcome();
            foreach (ValidationGroup group in groups)
            {
                string prefix = groups.Count == 1 ? string.Empty : group.Label + ": ";
                bool success = validator(group.Face3Ds, out OcctValidationReport report, out OcctCellComplexResult result) && report != null;

                if (result?.Diagnostics != null)
                {
                    outcome.Diagnostics.AddRange(result.Diagnostics.Select(x => new OcctDiagnostic(x.Severity, x.Code, prefix + x.Message, x.SourceIndex).ToString()));
                }

                if (!success)
                {
                    outcome.Successful = false;
                    outcome.IsValid = false;
                    outcome.IsWatertight = false;
                    if (prefix.Length != 0)
                    {
                        outcome.Failed.Add(group.Label);
                    }

                    continue;
                }

                outcome.IsValid &= report.IsValid;
                outcome.IsWatertight &= report.IsWatertight;
                foreach (OcctValidationIssue issue in report.Issues)
                {
                    outcome.IssueLocations.Add(issue.Location);
                    outcome.Issues.Add(prefix + issue);
                }
            }

            return outcome;
        }
    }
}
