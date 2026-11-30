using System;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>
    /// The NASA NESC F-16 steady-state thrust (F16_prop.dml, ANSI/AIAA S-119) as plain double-precision
    /// code, over the frozen T_IDLE / T_MIL / T_MAX tables in <see cref="MavF16NescTables"/>.
    ///
    /// The file's own formula (thrust along +X body, through the CG, no moment, no engine lag):
    ///   PWR &lt; MIL_PWR : FEX = T_IDLE + PWR*(T_MIL - T_IDLE)/MIL_PWR
    ///   otherwise     : FEX = T_MIL + (PWR - MIL_PWR)*(T_MAX - T_MIL)/(100 - MIL_PWR)
    /// with MIL_PWR = 50 and the tables interpolated over Mach (0..1) and altitude (0..50 000 ft), each
    /// held at its edge (extrapolate="neither"). The check-case controller maps throttle to PWR as
    /// 100*throttle (F16_control.dml mixer), so military power is throttle 0.5.
    ///
    /// Pure: no Unity objects, no state.
    /// </summary>
    public static class MavF16NescThrust
    {
        public const double PwrPerThrottle = 100.0;

        /// <summary>Steady thrust, lbf, for a power-lever setting PWR (percent, 0..100).</summary>
        public static double SteadyThrustLbf(double pwrPercent, double altitudeFt, double mach)
        {
            double tIdle = MavF16NescAero.Lookup2(MavF16NescTables.TIdle, MavF16NescTables.MachPts, mach, MavF16NescTables.AltPtsFt, altitudeFt);
            double tMil = MavF16NescAero.Lookup2(MavF16NescTables.TMil, MavF16NescTables.MachPts, mach, MavF16NescTables.AltPtsFt, altitudeFt);
            double tMax = MavF16NescAero.Lookup2(MavF16NescTables.TMax, MavF16NescTables.MachPts, mach, MavF16NescTables.AltPtsFt, altitudeFt);
            double mil = MavF16NescTables.MilPwr;

            if (pwrPercent < mil)
                return tIdle + pwrPercent * (tMil - tIdle) / mil;

            return tMil + (pwrPercent - mil) * (tMax - tMil) / (100.0 - mil);
        }

        /// <summary>The check-case controller's throttle-to-PWR mapping: PWR = 100*throttle, throttle clamped to 0..1.</summary>
        public static double ThrottleToPwr(double throttle01)
        {
            if (double.IsNaN(throttle01))
                return 0.0;
            return PwrPerThrottle * Math.Max(0.0, Math.Min(1.0, throttle01));
        }

        /// <summary>Whether Mach or altitude lies outside the thrust tables (the value is then held at the edge).</summary>
        public static bool OutsideTables(double altitudeFt, double mach)
        {
            double[] m = MavF16NescTables.MachPts;
            double[] h = MavF16NescTables.AltPtsFt;
            return mach < m[0] || mach > m[m.Length - 1] || altitudeFt < h[0] || altitudeFt > h[h.Length - 1];
        }
    }
}
