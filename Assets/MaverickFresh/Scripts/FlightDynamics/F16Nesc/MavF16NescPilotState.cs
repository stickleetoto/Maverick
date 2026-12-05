using UnityEngine;
using MaverickFresh.FlightDynamics.Sim;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>
    /// The pilot and the airframe as the game sees them: the pilot's G tolerance (<see cref="MavPilotGTolerance"/>:
    /// grey-out, blackout, redout, G-LOC) and the airframe's structural limits (<see cref="MavStructuralLimits"/>),
    /// stepped every physics step from the six-DoF body's published state - the pilot-seat load factor (specific force
    /// along body -Z, the same number an accelerometer reads), Mach and static pressure.
    ///
    /// READ-ONLY with respect to physics: it reads <see cref="MavSixDoFBody.debugState"/> and writes nothing on the
    /// body. The mouse-aim source reads <see cref="Incapacitated"/> (a G-LOC'd pilot flies hands-off) and the
    /// instructor's G protection reads the reserves; the game session ends the flight on structural failure.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    [DisallowMultipleComponent]
    public sealed class MavF16NescPilotState : MonoBehaviour
    {
        public MavSixDoFBody body;

        [Header("Pilot (G tolerance)")]
        public bool gEffectsEnabled = true;
        [Tooltip("A G-LOC'd pilot lets go of the controls (War Thunder Realistic style). Off: screen effects only.")]
        public bool glocRemovesControl = true;
        public MavPilotGToleranceSettings gTolerance = MavPilotGToleranceSettings.Default();
        public MavPilotGToleranceState pilot = MavPilotGToleranceState.Rested();

        [Header("Airframe (structural limits)")]
        public bool structuralLimitsEnabled = true;
        public MavStructuralLimitSettings structure = MavStructuralLimitSettings.F16();
        public MavStructuralState airframe = MavStructuralState.Intact();

        [Header("Debug")]
        public float debugGz = 1f;
        public float debugKcas;
        public int debugSteps;

        /// <summary>The pilot has G-LOC and the controls are released.</summary>
        public bool Incapacitated
        {
            get { return gEffectsEnabled && glocRemovesControl && pilot.gloc; }
        }

        /// <summary>The lower of the vision and consciousness reserves, 0..1.</summary>
        public float Reserve01
        {
            get { return gEffectsEnabled ? Mathf.Min(pilot.retinaReserve01, pilot.consciousnessReserve01) : 1f; }
        }

        public float SustainableG
        {
            get { return MavPilotGTolerance.SustainableG(gTolerance); }
        }

        public bool StructuralFailure
        {
            get { return structuralLimitsEnabled && airframe.failed; }
        }

        public void ResetPilotAndAirframe()
        {
            pilot = MavPilotGToleranceState.Rested();
            airframe = MavStructuralState.Intact();
        }

        private void FixedUpdate()
        {
            Step(Time.fixedDeltaTime);
        }

        /// <summary>One step from the body's published state (public so edit-mode validation can drive it).</summary>
        public void Step(float dt)
        {
            if (body == null)
                body = GetComponent<MavSixDoFBody>();
            if (body == null || !body.ArmedForLiveFlight)
                return;

            MavFlightState s = body.debugState;
            if (!s.specificForceValid)
                return;

            debugSteps++;
            debugGz = s.LoadFactorNz;
            debugKcas = MavAirDataMath.CalibratedAirspeedKnots(s.mach, body.debugAtmosphere.pressurePa);

            if (gEffectsEnabled)
                MavPilotGTolerance.Step(ref pilot, debugGz, dt, gTolerance);
            if (structuralLimitsEnabled)
                MavStructuralLimits.Step(ref airframe, debugGz, debugKcas, s.mach, dt, structure);
        }
    }
}
