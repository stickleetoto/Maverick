using UnityEngine;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>
    /// Unity-facing NASA NESC F-16 propulsion (<see cref="MavF16NescThrust"/>): steady thrust from
    /// throttle, altitude and Mach, along +X body through the CG, no moment.
    ///
    /// NO ENGINE LAG. The NESC model has none (thrust follows PWR instantly); none is invented here. The
    /// Garza/Morelli power dynamics elsewhere in the repository belong to a different configuration and
    /// are not mixed in.
    ///
    /// Authoritative: the tables are hash-pinned NASA data and holding at the table edge is the source's
    /// own rule, so this model is acceptable for live flight on the NESC pilot aircraft.
    /// Altitude for the table is the body's geometric world height (the same altitude the shared
    /// atmosphere uses).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MavF16NescThrustModel : MavPropulsionModelBase
    {
        public const double NewtonsPerPoundForce = 4.4482216152605;
        public const double MetersPerFoot = 0.3048;

        [Header("Debug")]
        public float debugThrottle01;
        public float debugPwrPercent;
        public float debugThrustLbf;
        public float debugAltitudeFt;
        public float debugMach;
        public bool debugOutsideTables;

        public override string PropulsionModelName
        {
            get { return "NASA NESC F-16 steady thrust (F16_prop.dml, SHA-256 " + MavF16NescTables.PropDmlSha256.Substring(0, 8) + "..., no engine lag)"; }
        }

        public override bool HasAuthoritativeData
        {
            get { return true; }
        }

        public override bool IsAcceptableForLiveFlight
        {
            get { return true; }
        }

        public override string ThrustDataStatus
        {
            get { return "authoritative: NASA NESC F16_prop.dml T_IDLE/T_MIL/T_MAX, held at the table edges as the source specifies"; }
        }

        public override MavPropulsiveLoads Evaluate(
            MavFlightState state,
            MavAtmosphereSample atmosphere,
            float throttle01,
            float deltaTime)
        {
            return ComputeLoads(state.worldPositionM.y, state.mach, throttle01, this);
        }

        public override void ResetEngineState(float throttle01)
        {
            // The NESC engine has no state.
        }

        /// <summary>Steady propulsive loads; pure apart from the optional debug sink.</summary>
        public static MavPropulsiveLoads ComputeLoads(float altitudeM, float mach, float throttle01, MavF16NescThrustModel debugSink)
        {
            double pwr = MavF16NescThrust.ThrottleToPwr(throttle01);
            double altitudeFt = altitudeM / MetersPerFoot;
            double thrustLbf = MavF16NescThrust.SteadyThrustLbf(pwr, altitudeFt, mach);
            double thrustN = thrustLbf * NewtonsPerPoundForce;

            if (debugSink != null)
            {
                debugSink.debugThrottle01 = throttle01;
                debugSink.debugPwrPercent = (float)pwr;
                debugSink.debugThrustLbf = (float)thrustLbf;
                debugSink.debugAltitudeFt = (float)altitudeFt;
                debugSink.debugMach = mach;
                debugSink.debugOutsideTables = MavF16NescThrust.OutsideTables(altitudeFt, mach);
            }

            MavPropulsiveLoads loads = new MavPropulsiveLoads();
            loads.forceAeroBodyN = new Vector3((float)thrustN, 0f, 0f);
            loads.momentAeroBodyNm = Vector3.zero;
            loads.reportedThrustN = (float)thrustN;
            loads.powerState01 = Mathf.Clamp01(throttle01);
            loads.powerStateSpread01 = 0f;
            loads.contributingEngineCount = 1;
            loads.hasAuthoritativeData = true;
            return loads;
        }
    }
}
