using UnityEngine;
using MaverickFresh.FlightDynamics.F16;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>
    /// The NESC pilot F-16's control law: the Maverick Mach governor (<see cref="MavF16NescMachGovernor"/>) in
    /// front of the existing Maverick F-16 control law v0.1, called through its public static
    /// <see cref="MavF16ControlLawV01.Compute"/> - the V01 source is not changed.
    ///
    /// MAVERICK_TUNED_NON_AUTHORITATIVE. This is NOT the F-16 FLCS. The gains and protections are the V01
    /// defaults, held here as this law's own copies; any retune for the NESC aircraft is made in this law, as a
    /// separately labelled gain set, never by editing V01's defaults.
    ///
    /// Surface signs: V01 produces the NESC convention (elevator trailing edge down +, aileron + rolls left,
    /// rudder trailing edge left +), validated against the NESC aerodynamics.
    /// </summary>
    [DefaultExecutionOrder(-300)]
    [DisallowMultipleComponent]
    public sealed class MavF16NescPilotControlLaw : MavFlightControlLawBase
    {
        [Header("Control law v0.1 (ALL MAVERICK TUNING - none of it is F-16 source data)")]
        public MavF16ControlLawGains gains = MavF16ControlLawGains.Default;
        public MavAngleOfAttackLimiterSettings angleOfAttackLimiter = MavAngleOfAttackLimiterSettings.Default;
        public MavLoadFactorLimiterSettings loadFactorLimiter = MavLoadFactorLimiterSettings.Default;
        public MavRollRateLimiterSettings rollRateLimiter = MavRollRateLimiterSettings.Default;

        [Header("Mach governor (MAVERICK TUNING)")]
        public MavF16NescMachGovernorSettings machGovernor = MavF16NescMachGovernorSettings.V1();

        [Header("Fallback Limits (used only when no valid physical profile is available)")]
        public MavControlSurfaceLimits fallbackLimits = new MavControlSurfaceLimits
        {
            elevatorMinDeg = -5f,
            elevatorMaxDeg = 5f,
            aileronMinDeg = -5f,
            aileronMaxDeg = 5f,
            rudderMinDeg = -5f,
            rudderMaxDeg = 5f,
            leadingEdgeFlapMinDeg = 0f,
            leadingEdgeFlapMaxDeg = 0f
        };

        [Header("Law State / Debug")]
        public MavF16ControlLawState lawState = MavF16ControlLawState.Zero;
        public MavF16ControlLawDebug debugLaw;
        public MavF16NescMachGovernorDebug debugGovernor;
        public MavPilotCommand debugGovernedCommand;

        [Tooltip("Peak Mach seen since the law was enabled, and time spent beyond the model's Mach limit.")]
        public float debugPeakMach;
        public float debugSecondsBeyondModelMach;

        public override string ControlLawName
        {
            get { return "Maverick Mach governor + Maverick F-16 control law v0.1 on the NESC F-16 (Maverick tuning; NOT the F-16 FLCS)"; }
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            ResetLawState();
        }

        public void ResetLawState()
        {
            lawState = MavF16ControlLawState.Zero;
            debugPeakMach = 0f;
            debugSecondsBeyondModelMach = 0f;
        }

        /// <summary>
        /// Starts the pitch integrator at a trim elevator so the first armed step holds the trim. V01's elevator is
        /// sign(surfaceSignElevator) * demand, so the integral equals elevator * sign(surfaceSignElevator).
        /// </summary>
        public void PresetTrimElevator(float elevatorDeg)
        {
            lawState = MavF16ControlLawState.Zero;
            lawState.pitchIntegralDeg = elevatorDeg * Mathf.Sign(gains.surfaceSignElevator);
        }

        public override MavControlInput Evaluate(
            MavFlightState state,
            MavAtmosphereSample atmosphere,
            MavPilotCommand command,
            MavFlightDynamicsProfile profile,
            float deltaTime)
        {
            MavControlSurfaceLimits limits = profile != null ? profile.controlSurfaceLimits : fallbackLimits;

            debugGovernedCommand = MavF16NescMachGovernor.Apply(command, state.mach, machGovernor, out debugGovernor);
            debugPeakMach = Mathf.Max(debugPeakMach, state.mach);
            if (debugGovernor.beyondModelMach)
                debugSecondsBeyondModelMach += Mathf.Max(0f, deltaTime);

            return MavF16ControlLawV01.Compute(
                debugGovernedCommand,
                state,
                limits,
                gains,
                angleOfAttackLimiter,
                loadFactorLimiter,
                rollRateLimiter,
                ref lawState,
                deltaTime,
                out debugLaw);
        }
    }
}
