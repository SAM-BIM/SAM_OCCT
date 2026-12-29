// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

// Expose internal helpers (e.g. OcctNativeInputBuilder) to the unit test assembly, and to the native integration
// tests (the sew guard's exact overlap test against the real kernel).
[assembly: InternalsVisibleTo("SAM.Analytical.OCCT.Solver")]
[assembly: InternalsVisibleTo("SAM.OCCT.UnitTests")]
[assembly: InternalsVisibleTo("SAM.OCCT.IntegrationTests")]
[assembly: AssemblyTitle("SAM.Geometry.OCCT")]
[assembly: AssemblyDescription("")]
[assembly: AssemblyConfiguration("")]
[assembly: AssemblyCompany("")]
[assembly: AssemblyProduct("SAM_OCCT")]
[assembly: AssemblyCopyright("Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors")]
[assembly: AssemblyTrademark("")]
[assembly: AssemblyCulture("")]
[assembly: ComVisible(false)]
[assembly: Guid("7d5909a0-bd80-47bc-935d-f0f412d9b8a7")]
[assembly: AssemblyVersion("1.0.*")]
#if !SAM_FILEVERSION_STAMPED
[assembly: AssemblyFileVersion("1.0.*")]
#endif
