// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using System;
using System.Collections.Generic;
using SAM.Geometry.Spatial;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>
    /// The named rigid motions of the geometry-trust invariance suite (SAM-BIM/SAM_OCCT#92, #93). A rigid motion
    /// must not change which rooms a model has, which cell each room becomes, which rooms share a boundary, or a
    /// room's volume. Every motion has an exact inverse, so a moved result can be taken back and compared with the
    /// result in place. Rotations are about the world Z axis through <see cref="Pivot"/>, which is deliberately not
    /// the model centre, so a rotation also moves the model. The far translation uses a neutral 10 km offset (no
    /// real-world or national-grid coordinate).
    /// </summary>
    internal static class RigidMotion
    {
        public const string Translate = "translate";
        public const string TranslateFar = "translate far";
        public const string RotateZ1 = "rotate Z 1";
        public const string RotateZ45 = "rotate Z 45";
        public const string RotateZ90 = "rotate Z 90";
        public const string RotateZ180 = "rotate Z 180";

        /// <summary>The rotation pivot (m); the nine-space acceptance chain has always used it.</summary>
        public static readonly Point3D Pivot = new Point3D(1.0, -12.0, 0.0);

        /// <summary>Every motion of the suite, in report order.</summary>
        public static readonly IReadOnlyList<string> All = new[] { Translate, TranslateFar, RotateZ1, RotateZ45, RotateZ90, RotateZ180 };

        /// <summary>The forward transform of <paramref name="motion"/>.</summary>
        public static Transform3D Forward(string motion)
        {
            switch (motion)
            {
                case Translate:
                    return Transform3D.GetTranslation(123.4, -56.7, 7.8);
                case TranslateFar:
                    return Transform3D.GetTranslation(10000.0, 10000.0, 0.0);
                default:
                    return Transform3D.GetRotation(Pivot, Vector3D.WorldZ, Degrees(motion) * System.Math.PI / 180.0);
            }
        }

        /// <summary>The exact inverse of <see cref="Forward"/>.</summary>
        public static Transform3D Inverse(string motion)
        {
            switch (motion)
            {
                case Translate:
                    return Transform3D.GetTranslation(-123.4, 56.7, -7.8);
                case TranslateFar:
                    return Transform3D.GetTranslation(-10000.0, -10000.0, 0.0);
                default:
                    return Transform3D.GetRotation(Pivot, Vector3D.WorldZ, -Degrees(motion) * System.Math.PI / 180.0);
            }
        }

        private static double Degrees(string motion)
        {
            switch (motion)
            {
                case RotateZ1:
                    return 1.0;
                case RotateZ45:
                    return 45.0;
                case RotateZ90:
                    return 90.0;
                case RotateZ180:
                    return 180.0;
                default:
                    throw new ArgumentOutOfRangeException(nameof(motion), motion, "Unknown rigid motion.");
            }
        }
    }
}
