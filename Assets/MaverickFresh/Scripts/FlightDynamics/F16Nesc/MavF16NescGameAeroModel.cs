using UnityEngine;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>
    /// The game's aerodynamic model for the NESC F-16: the unchanged NESC model (<see cref="MavF16NescAeroModel"/>) and,
    /// above Mach 0.6 only, the PROVISIONAL compressibility increments of <see cref="MavF16NescMachEffects"/>. At or below
    /// Mach 0.6 (and with the Mach effects off) it returns the NESC coefficients exactly - one call, nothing added.
    /// Like every aero model it returns coefficients; <see cref="MavSixDoFBody"/> dimensionalises and applies them once.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MavF16NescGameAeroModel : MavAerodynamicModelBase
    {
        public MavF16NescAeroModel nesc;
        [Tooltip("Apply the provisional Mach model above Mach 0.6. Off: the plain NESC model at every Mach.")]
        public bool provisionalMachEffects = true;

        [Header("Debug")]
        public bool debugMachEffectsActive;
        public float debugLiftSlopeFactor = 1f;
        public float debugDeltaCd0;
        public float debugControlEffectiveness = 1f;

        public override MavAeroCoefficients Evaluate(MavFlightState state, MavControlInput input, MavAtmosphereSample atmosphere)
        {
            if (nesc == null)
                nesc = GetComponent<MavF16NescAeroModel>();
            referenceGeometry = nesc.referenceGeometry;

            debugMachEffectsActive = provisionalMachEffects && MavF16NescMachEffects.Active(state.mach);
            if (!debugMachEffectsActive)
            {
                debugLiftSlopeFactor = 1f;
                debugDeltaCd0 = 0f;
                debugControlEffectiveness = 1f;
                return nesc.Evaluate(state, input, atmosphere);
            }

            MavControlInput clean = input;
            clean.elevatorDeg = 0f;
            clean.aileronDeg = 0f;
            clean.rudderDeg = 0f;
            MavAeroCoefficients cleanCoefficients = nesc.Evaluate(state, clean, atmosphere);
            MavAeroCoefficients full = nesc.Evaluate(state, input, atmosphere);
            debugLiftSlopeFactor = MavF16NescMachEffects.LiftSlope(state.mach);
            debugDeltaCd0 = MavF16NescMachEffects.ZeroLiftDragIncrement(state.mach);
            debugControlEffectiveness = MavF16NescMachEffects.ControlEffectiveness(state.mach);
            return MavF16NescMachEffects.Apply(full, cleanCoefficients, state.mach, state.alphaRad);
        }
    }
}
