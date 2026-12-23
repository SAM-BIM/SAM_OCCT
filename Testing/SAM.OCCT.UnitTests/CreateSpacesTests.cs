// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical.OCCT.Solver;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary>
    /// Truth table for <see cref="Create.ShouldRefuseSpaces"/> - the Phase 7c closure-gate decision rule
    /// (docs/P6_ARCHITECTURE_REVIEW.md §P sub-step 7c). Pure and native-free: no OCCT DLL required.
    /// </summary>
    public class CreateSpacesTests
    {
        [Fact]
        public void ShouldRefuseSpaces_ZeroNakedEdges_ReturnsFalse()
        {
            Assert.False(Create.ShouldRefuseSpaces(0));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(29)]
        public void ShouldRefuseSpaces_NakedEdgesPresent_ReturnsTrue(int nakedEdgeCount)
        {
            Assert.True(Create.ShouldRefuseSpaces(nakedEdgeCount));
        }

        /// <summary>
        /// The native count sews the faces in list order, so rounding noise alone moves it on a closed building. A zero
        /// order-independent count on the same faces shows the building is closed.
        /// </summary>
        [Theory]
        [InlineData(1)]
        [InlineData(4)]
        [InlineData(29)]
        public void ShouldRefuseSpaces_NativeCountButNoConformingFreeEdge_ReturnsFalse(int nakedEdgeCount)
        {
            Assert.False(Create.ShouldRefuseSpaces(nakedEdgeCount, 0));
        }

        /// <summary>Both measures find free edges: the model is open.</summary>
        [Theory]
        [InlineData(1, 1)]
        [InlineData(4, 1)]
        [InlineData(8, 55)]
        public void ShouldRefuseSpaces_BothCountsPresent_ReturnsTrue(int nakedEdgeCount, int conformingFreeEdgeCount)
        {
            Assert.True(Create.ShouldRefuseSpaces(nakedEdgeCount, conformingFreeEdgeCount));
        }

        /// <summary>A conforming count that was not measured (-1) proves nothing, so the native count decides alone.</summary>
        [Theory]
        [InlineData(1)]
        [InlineData(29)]
        public void ShouldRefuseSpaces_NativeCountAndUnknownConformingCount_ReturnsTrue(int nakedEdgeCount)
        {
            Assert.True(Create.ShouldRefuseSpaces(nakedEdgeCount, -1));
        }

        /// <summary>
        /// The conforming count never refuses on its own: it also counts loose retained faces that bound no room (raw route:
        /// whole-level-flat 64, whole-level-towers 92, both with every room closed).
        /// </summary>
        [Theory]
        [InlineData(-1)]
        [InlineData(0)]
        [InlineData(64)]
        [InlineData(92)]
        public void ShouldRefuseSpaces_NoNativeCount_ReturnsFalseWhateverTheConformingCount(int conformingFreeEdgeCount)
        {
            Assert.False(Create.ShouldRefuseSpaces(0, conformingFreeEdgeCount));
        }
    }
}
