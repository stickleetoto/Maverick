using UnityEngine;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>
    /// Unity-facing NASA NESC F-16 aerodynamic model (<see cref="MavF16NescAero"/>). Returns
    /// dimensionless coefficients about the centre of mass; <see cref="MavSixDoFBody"/> owns
    /// dimensionalisation and the single load application.
    ///
    /// Conversions: true airspeed m/s -> ft/s; alpha, beta rad -> deg; body rates p, q, r taken from
    /// <c>state.aeroBodyRatesRadSec</c> (x, y, z) in rad/s; surface deflections pass through in degrees.
    /// Surface sign convention is the NESC file's (elevator trailing edge down +, aileron + rolls left,
    /// rudder trailing edge left +), which is the convention <c>MavF16ControlLawV01</c> already produces.
    ///
    /// Table inputs outside the published grid are held at the edge, as the source specifies; the debug
    /// flags report it. Nothing is clamped, tuned or blended beyond that.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MavF16NescAeroModel : MavAerodynamicModelBase
    {
        public const double MetersPerFoot = 0.3048;

        [Header("CG (NESC case configuration)")]
        [Tooltip("CG as a fraction of the MAC, aft positive. The NESC check cases fly 0.25; the tables are about 0.35.")]
        public double xcgFraction = MavF16NescMassReference.CgFractionOfMac;

        [Header("Debug")]
        public MavF16NescCoefficients debugAboutMrc;
        public MavF16NescCoefficients debugAboutCg;
        public MavF16NescEdgeHolds debugEdgeHolds;
        public float debugAlphaDeg;
        public float debugBetaDeg;
        public float debugAirspeedFtS;

        private void Reset()
        {
            referenceGeometry = MavF16NescMassReference.CreateReferenceGeometry();
        }

        private void Awake()
        {
            EnsureReferenceGeometry();
        }

        private void OnValidate()
        {
            EnsureReferenceGeometry();
        }

        public override MavAeroCoefficients Evaluate(
            MavFlightState state,
            MavControlInput input,
            MavAtmosphereSample atmosphere)
        {
            EnsureReferenceGeometry();

            double vtFtS = state.trueAirspeedMps / MetersPerFoot;
            double alphaDeg = state.alphaRad * (180.0 / System.Math.PI);
            double betaDeg = state.betaRad * (180.0 / System.Math.PI);

            MavF16NescAero.Evaluate(
                vtFtS, alphaDeg, betaDeg,
                state.aeroBodyRatesRadSec.x, state.aeroBodyRatesRadSec.y, state.aeroBodyRatesRadSec.z,
                input.elevatorDeg, input.aileronDeg, input.rudderDeg,
                xcgFraction,
                out debugAboutMrc, out debugAboutCg, out debugEdgeHolds);

            debugAlphaDeg = (float)alphaDeg;
            debugBetaDeg = (float)betaDeg;
            debugAirspeedFtS = (float)vtFtS;

            return ToFloat(debugAboutCg);
        }

        public static MavAeroCoefficients ToFloat(MavF16NescCoefficients c)
        {
            MavAeroCoefficients result = new MavAeroCoefficients();
            result.cx = (float)c.cx;
            result.cy = (float)c.cy;
            result.cz = (float)c.cz;
            result.cl = (float)c.cl;
            result.cm = (float)c.cm;
            result.cn = (float)c.cn;
            return result;
        }

        private void EnsureReferenceGeometry()
        {
            if (referenceGeometry.wingAreaM2 <= 0.01f
                || referenceGeometry.wingSpanM <= 0.01f
                || referenceGeometry.meanAerodynamicChordM <= 0.01f)
                referenceGeometry = MavF16NescMassReference.CreateReferenceGeometry();
        }
    }
}
