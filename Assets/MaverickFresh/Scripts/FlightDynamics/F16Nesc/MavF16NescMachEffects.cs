using UnityEngine;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>
    /// PROVISIONAL compressibility increments for the NESC F-16 above Mach 0.6.
    ///
    /// THERE IS NO PUBLIC F-16 TRANSONIC DATA. The NESC/NASA TP-1538 tables are valid below about Mach 0.6 and carry no
    /// Mach terms; the only public F-16C supersonic anchors found are plots at Mach 1.6+ in NASA TP-3355 (Fox &amp; Forrest
    /// 1993), not digitised here. These curves are therefore MAVERICK_PROVISIONAL shapes from linear aerodynamic theory and
    /// generic fighter behaviour, chosen so the aircraft can go supersonic in the game with plausible trends:
    ///   lift slope   : Prandtl-Glauert rise toward Mach 0.9, a transonic peak, then the supersonic fall (Ackeret-like);
    ///   zero-lift drag: a transonic drag rise from about Mach 0.85, peaking near Mach 1.1, easing toward Mach 2;
    ///   pitch        : the aerodynamic centre moves aft through Mach 1 (more nose-down moment per unit lift);
    ///   controls     : surface effectiveness falls transonically and supersonically.
    /// Every function returns the identity at and below <see cref="OnsetMach"/>, so the NESC model below it is untouched.
    /// None of it is F-16 data; nothing here may be quoted as F-16 performance.
    /// </summary>
    public static class MavF16NescMachEffects
    {
        public const float OnsetMach = 0.6f;
        public const string ProvisionalLabel = "PROVISIONAL Mach model above M0.6 (Maverick shapes; no public F-16 transonic data)";

        private static readonly float[] MachPts = { 0.6f, 0.8f, 0.9f, 0.95f, 1.0f, 1.1f, 1.2f, 1.5f, 2.0f, 2.5f };
        private static readonly float[] LiftSlopeFactor = { 1.00f, 1.10f, 1.18f, 1.20f, 1.16f, 1.05f, 0.97f, 0.80f, 0.62f, 0.52f };
        private static readonly float[] DeltaCd0 = { 0.000f, 0.001f, 0.004f, 0.010f, 0.019f, 0.026f, 0.025f, 0.022f, 0.018f, 0.016f };
        private static readonly float[] AcShiftMac = { 0.00f, 0.00f, 0.02f, 0.04f, 0.08f, 0.13f, 0.15f, 0.17f, 0.18f, 0.18f };
        private static readonly float[] ControlFactor = { 1.00f, 0.97f, 0.92f, 0.86f, 0.78f, 0.70f, 0.66f, 0.58f, 0.48f, 0.42f };

        public static bool Active(float mach)
        {
            return mach > OnsetMach;
        }

        public static float LiftSlope(float mach) { return Lookup(LiftSlopeFactor, mach); }
        public static float ZeroLiftDragIncrement(float mach) { return Lookup(DeltaCd0, mach); }
        public static float AerodynamicCentreShiftMac(float mach) { return Lookup(AcShiftMac, mach); }
        public static float ControlEffectiveness(float mach) { return Lookup(ControlFactor, mach); }

        private static float Lookup(float[] values, float mach)
        {
            if (float.IsNaN(mach) || mach <= MachPts[0])
                return values[0];
            int last = MachPts.Length - 1;
            if (mach >= MachPts[last])
                return values[last];
            for (int i = 0; i < last; i++)
            {
                if (mach <= MachPts[i + 1])
                    return Mathf.Lerp(values[i], values[i + 1], (mach - MachPts[i]) / (MachPts[i + 1] - MachPts[i]));
            }
            return values[last];
        }

        /// <summary>
        /// Applies the increments to body-axis coefficients about the CG.
        /// <paramref name="full"/> is the NESC result at the commanded surfaces, <paramref name="cleanSurfaces"/> the same
        /// state with the stabilator, ailerons and rudder at zero, so the surface contribution (full - clean) can be scaled
        /// by the control effectiveness. Lift and drag are rotated out of body axes with alpha, scaled/incremented, and
        /// rotated back; with every factor at its identity the result equals <paramref name="full"/> exactly.
        /// </summary>
        public static MavAeroCoefficients Apply(MavAeroCoefficients full, MavAeroCoefficients cleanSurfaces, float mach, float alphaRad)
        {
            if (!Active(mach))
                return full;

            float kc = ControlEffectiveness(mach);
            MavAeroCoefficients c = full;
            c.cx = cleanSurfaces.cx + kc * (full.cx - cleanSurfaces.cx);
            c.cy = cleanSurfaces.cy + kc * (full.cy - cleanSurfaces.cy);
            c.cz = cleanSurfaces.cz + kc * (full.cz - cleanSurfaces.cz);
            c.cl = cleanSurfaces.cl + kc * (full.cl - cleanSurfaces.cl);
            c.cm = cleanSurfaces.cm + kc * (full.cm - cleanSurfaces.cm);
            c.cn = cleanSurfaces.cn + kc * (full.cn - cleanSurfaces.cn);

            float ca = Mathf.Cos(alphaRad), sa = Mathf.Sin(alphaRad);
            float lift = -c.cz * ca + c.cx * sa;
            float drag = -c.cx * ca - c.cz * sa;
            float liftNew = lift * LiftSlope(mach);
            float dragNew = drag + ZeroLiftDragIncrement(mach);
            c.cx = -dragNew * ca + liftNew * sa;
            c.cz = -liftNew * ca - dragNew * sa;
            c.cm -= AerodynamicCentreShiftMac(mach) * liftNew;
            return c;
        }
    }
}
