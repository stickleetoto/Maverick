using UnityEngine;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>
    /// Mass and inertia of the NESC-configuration F-16 (F16_inertia.dml): 637.1595 slug (20 500 lbm),
    /// Ixx 9 496, Iyy 55 814, Izz 63 100, Izx 982 slug-ft^2, products Ixy = Iyz = 0, CG at 25 % MAC.
    ///
    /// DISTINCT from the frozen Maverick F-16 reference (<c>MavF16MassReference</c>, TP-1538 Table I,
    /// 637.16 slug). NASA's own material carries a third value (Vol II Table 7: 637.26 slug); the
    /// normative DML value is used. The constants come from <see cref="MavF16NescTables"/>; nothing of
    /// the frozen class is reused.
    ///
    /// Body-axis tensor [Ix 0 -Ixz; 0 Iy 0; -Ixz 0 Iz] (x forward, y right, z down). In Unity local axes
    /// (x right, y up, z forward) it becomes [Iy 0 0; 0 Iz +Ixz; 0 +Ixz Ix], whose Y/Z block is
    /// diagonalised into the Rigidbody's principal moments and an inertiaTensorRotation about Unity X.
    /// </summary>
    public static class MavF16NescMassReference
    {
        public const double SlugToKg = 14.59390294;
        public const double SlugFt2ToKgM2 = 1.3558179483314;
        public const double FootToM = 0.3048;

        public const double CgFractionOfMac = 0.25;

        public static double MassKg
        {
            get { return MavF16NescTables.MassSlug * SlugToKg; }
        }

        public static double IxKgM2 { get { return MavF16NescTables.IxxSlugFt2 * SlugFt2ToKgM2; } }
        public static double IyKgM2 { get { return MavF16NescTables.IyySlugFt2 * SlugFt2ToKgM2; } }
        public static double IzKgM2 { get { return MavF16NescTables.IzzSlugFt2 * SlugFt2ToKgM2; } }
        public static double IxzKgM2 { get { return MavF16NescTables.IzxSlugFt2 * SlugFt2ToKgM2; } }

        /// <summary>
        /// Unity mass properties. The centre of mass position is supplied by the caller: the rig's local
        /// origin is the CG by construction (see <see cref="MavF16NescPilotFlightDynamicsProfile"/>).
        /// </summary>
        public static MavMassProperties CreateUnityMassProperties(Vector3 centerOfMassLocalM)
        {
            double a = IzKgM2;   // Unity local Y/Y
            double d = IxKgM2;   // Unity local Z/Z
            double b = IxzKgM2;  // Unity local Y/Z

            double halfTrace = 0.5 * (a + d);
            double halfDifference = 0.5 * (a - d);
            double root = System.Math.Sqrt(halfDifference * halfDifference + b * b);

            double principalY = halfTrace + root;
            double principalZ = halfTrace - root;
            double rotationAboutUnityXRad = 0.5 * System.Math.Atan2(2.0 * b, a - d);

            MavMassProperties properties = new MavMassProperties();
            properties.massKg = (float)MassKg;
            properties.centerOfMassLocalM = centerOfMassLocalM;
            properties.inertiaTensorKgM2 = new Vector3((float)IyKgM2, (float)principalY, (float)principalZ);
            properties.inertiaTensorRotationEulerDeg = new Vector3(
                (float)(rotationAboutUnityXRad * 180.0 / System.Math.PI), 0f, 0f);
            return properties;
        }

        /// <summary>Reference geometry in SI: S = 300 ft^2, b = 30 ft, cbar = 11.32 ft.</summary>
        public static MavAeroReferenceGeometry CreateReferenceGeometry()
        {
            return new MavAeroReferenceGeometry
            {
                wingAreaM2 = (float)(MavF16NescTables.SrefFt2 * FootToM * FootToM),
                wingSpanM = (float)(MavF16NescTables.BspanFt * FootToM),
                meanAerodynamicChordM = (float)(MavF16NescTables.CbarFt * FootToM)
            };
        }
    }
}
