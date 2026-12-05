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

        [Header("Mach gain schedule (with the provisional Mach model; MAVERICK TUNING)")]
        [Tooltip("Above Mach 0.6 raise the pitch integrator (gain and limit) and compensate the surfaces' lost effectiveness, as the provisional Mach model stiffens the aircraft in pitch. Off: V01's gains at every Mach.")]
        public bool machGainSchedule;
        public float debugMachGainFactor = 1f;

        [Header("Ground handling (with a landing gear; MAVERICK TUNING)")]
        [Tooltip("With weight on the main wheels the g-command law is bypassed: stick and pedals drive the surfaces directly (rotation, steering), and the pitch integrator is held at the surface so lift-off is continuous.")]
        public MavF16NescLandingGear landingGear;
        [Range(0f, 1f)] public float groundAileronAuthority = 0.5f;
        public bool debugGroundLaw;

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

        /// <summary>
        /// The Mach gain schedule for the provisional Mach model (MAVERICK_TUNING, not an F-16 FLCS schedule). V01 scales
        /// its gains with 1/q, which assumes the surface power grows with q at a fixed pitch stiffness; above Mach 0.6 the
        /// provisional model lowers the surface effectiveness and moves the aerodynamic centre aft, so a pull needs more
        /// stabilator than V01's integrator can wind in. Between Mach 0.6 and 1.0 the effective integral gain (after V01's
        /// 1/q scaling) rises to 40 deg per rad/s per s and its limit to 25 deg, and every rate gain is divided by the control effectiveness. Identity at and below Mach 0.6.
        /// </summary>
        public static MavF16ControlLawGains MachScheduledGains(MavF16ControlLawGains gains, float mach, float dynamicPressurePa, out float integralFactor)
        {
            integralFactor = 1f;
            if (!(mach > MavF16NescMachEffects.OnsetMach))
                return gains;
            float w = Mathf.InverseLerp(MavF16NescMachEffects.OnsetMach, 1.0f, mach);
            float kc = Mathf.Max(0.2f, MavF16NescMachEffects.ControlEffectiveness(mach));
            float gainScale = gains.scheduleGainsWithDynamicPressure
                ? MavControlLawProtections.DynamicPressureGainScale(dynamicPressurePa, gains.referenceDynamicPressurePa, gains.minimumGainScale, gains.maximumGainScale)
                : 1f;
            float ki = Mathf.Max(1e-3f, gains.pitchRateIntegralGainDegPerRadSecPerSec * gainScale);
            float full = Mathf.Clamp(SupersonicIntegralGainDegPerRadSecPerSec / ki, 1f, 100f);
            MavF16ControlLawGains g = gains;
            integralFactor = Mathf.Lerp(1f, full, w);
            g.pitchRateIntegralGainDegPerRadSecPerSec *= integralFactor;
            g.pitchIntegralLimitDeg = Mathf.Lerp(gains.pitchIntegralLimitDeg, 25f, w);
            g.pitchRateGainDegPerRadSec /= kc;
            g.rollRateGainDegPerRadSec /= kc;
            g.sideslipGainDegPerDeg /= kc;
            g.yawDamperGainDegPerRadSec /= kc;
            return g;
        }

        /// <summary>Effective pitch integral gain (after V01's 1/q scaling) the schedule reaches at Mach 1, deg per rad/s per s.</summary>
        public const float SupersonicIntegralGainDegPerRadSecPerSec = 40f;

        /// <summary>
        /// The on-ground law: pitch stick straight to the stabilator (full aft = full trailing-edge-up), roll stick to a
        /// fraction of the ailerons, pedals to the rudder, in the same sign convention V01 produces. Pure.
        /// </summary>
        public static MavControlInput GroundLaw(MavPilotCommand c, MavControlSurfaceLimits limits, MavF16ControlLawGains gains, float aileronAuthority)
        {
            MavControlInput input = new MavControlInput();
            input.throttle01 = Mathf.Clamp01(c.throttle01);
            // Direction of the stabilator in the law's sign convention, scaled by the travel available that way.
            float raw = Mathf.Sign(gains.surfaceSignElevator) * Mathf.Clamp(c.pitch, -1f, 1f);
            input.elevatorDeg = raw < 0f ? raw * Mathf.Abs(limits.elevatorMinDeg) : raw * Mathf.Abs(limits.elevatorMaxDeg);
            float aileronSpan = Mathf.Min(Mathf.Abs(limits.aileronMinDeg), Mathf.Abs(limits.aileronMaxDeg));
            input.aileronDeg = Mathf.Sign(gains.surfaceSignAileron) * Mathf.Clamp(c.roll, -1f, 1f) * aileronSpan * Mathf.Clamp01(aileronAuthority);
            float rudderSpan = Mathf.Min(Mathf.Abs(limits.rudderMinDeg), Mathf.Abs(limits.rudderMaxDeg));
            input.rudderDeg = Mathf.Sign(gains.surfaceSignRudder) * Mathf.Clamp(c.yaw, -1f, 1f) * rudderSpan;
            input.elevatorDeg = Mathf.Clamp(input.elevatorDeg, limits.elevatorMinDeg, limits.elevatorMaxDeg);
            input.aileronDeg = Mathf.Clamp(input.aileronDeg, limits.aileronMinDeg, limits.aileronMaxDeg);
            input.rudderDeg = Mathf.Clamp(input.rudderDeg, limits.rudderMinDeg, limits.rudderMaxDeg);
            return input;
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

            debugGroundLaw = landingGear != null && landingGear.WeightOnWheels;
            if (debugGroundLaw)
            {
                MavControlInput ground = GroundLaw(debugGovernedCommand, limits, gains, groundAileronAuthority);
                PresetTrimElevator(ground.elevatorDeg);
                return ground;
            }

            MavF16ControlLawGains scheduled = machGainSchedule ? MachScheduledGains(gains, state.mach, state.dynamicPressurePa, out debugMachGainFactor) : gains;
            if (!machGainSchedule)
                debugMachGainFactor = 1f;

            return MavF16ControlLawV01.Compute(
                debugGovernedCommand,
                state,
                limits,
                scheduled,
                angleOfAttackLimiter,
                loadFactorLimiter,
                rollRateLimiter,
                ref lawState,
                deltaTime,
                out debugLaw);
        }
    }
}
