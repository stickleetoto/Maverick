using UnityEngine;

namespace MaverickFresh.FlightDynamics.Sim
{
    /// <summary>
    /// Air-data relations for the HUD and the speed limits: calibrated airspeed from Mach and static pressure, through
    /// the impact pressure an ideal pitot would sense (isentropic below Mach 1, Rayleigh pitot formula above), then the
    /// sea-level-standard CAS that gives the same impact pressure. Standard textbook relations (gamma = 1.4); pure.
    /// Placard speeds (gear, overspeed) are in calibrated airspeed, never true airspeed.
    /// </summary>
    public static class MavAirDataMath
    {
        public const float SeaLevelPressurePa = 101325f;
        public const float SeaLevelSpeedOfSoundMps = 340.294f;
        public const float MetersPerSecondPerKnot = 0.514444f;

        /// <summary>Impact pressure ratio qc/p for Mach <paramref name="mach"/>.</summary>
        public static double ImpactPressureRatio(double mach)
        {
            mach = System.Math.Max(0.0, mach);
            if (mach <= 1.0)
                return System.Math.Pow(1.0 + 0.2 * mach * mach, 3.5) - 1.0;
            // Rayleigh pitot: p02/p1 = 166.9216 M^7 / (7 M^2 - 1)^2.5
            return 166.92158 * System.Math.Pow(mach, 7.0) / System.Math.Pow(7.0 * mach * mach - 1.0, 2.5) - 1.0;
        }

        /// <summary>The Mach whose impact-pressure ratio is <paramref name="ratio"/> (inverse of <see cref="ImpactPressureRatio"/>).</summary>
        public static double MachFromImpactPressureRatio(double ratio)
        {
            if (!(ratio > 0.0))
                return 0.0;
            double sonic = ImpactPressureRatio(1.0);
            if (ratio <= sonic)
                return System.Math.Sqrt(5.0 * (System.Math.Pow(ratio + 1.0, 2.0 / 7.0) - 1.0));
            double lo = 1.0, hi = 10.0;
            for (int i = 0; i < 60; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (ImpactPressureRatio(mid) < ratio) lo = mid; else hi = mid;
            }
            return 0.5 * (lo + hi);
        }

        /// <summary>Calibrated airspeed, m/s.</summary>
        public static float CalibratedAirspeedMps(float mach, float staticPressurePa)
        {
            if (float.IsNaN(mach) || float.IsNaN(staticPressurePa) || staticPressurePa <= 0f || mach <= 0f)
                return 0f;
            double qc = ImpactPressureRatio(mach) * staticPressurePa;
            double equivalentMach = MachFromImpactPressureRatio(qc / SeaLevelPressurePa);
            return (float)(equivalentMach * SeaLevelSpeedOfSoundMps);
        }

        public static float CalibratedAirspeedKnots(float mach, float staticPressurePa)
        {
            return CalibratedAirspeedMps(mach, staticPressurePa) / MetersPerSecondPerKnot;
        }
    }
}
