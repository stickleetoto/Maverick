using System;
using UnityEngine;
using MaverickFresh.FlightDynamics.F16;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>Tuning of the mouse-aim mapping. MAVERICK_TUNED_NON_AUTHORITATIVE: game feel, not F-16 data.</summary>
    [Serializable]
    public struct MavF16NescMouseAimSettings
    {
        [Tooltip("Pitch rate demanded per radian of aim elevation error, 1/s.")]
        public float pitchRatePerRadOfAimError;

        [Tooltip("Largest pitch rate the mouse may demand, rad/s.")]
        public float maxMousePitchRateRadSec;

        [Tooltip("Most forward stick the mouse may command (keys can still give full forward).")]
        public float minMousePitchStick;

        [Tooltip("Roll stick per unit of lateral aim offset (local x of the unit aim direction).")]
        public float rollPerLateralAim;

        [Tooltip("Roll stick per unit of right-wing height (wings-levelling when the aim is on the nose).")]
        public float rollPerWingTilt;

        [Tooltip("Off-axis angle, degrees, over which roll blends from wings-levelling to banking toward the aim.")]
        public float rollBlendAngleDeg;

        [Tooltip("Largest roll stick the mouse may command (keys can still give full roll).")]
        public float maxMouseRollStick;

        [Tooltip("How fast a held key takes over its axis from the mouse, and gives it back after release, per second.")]
        public float keyOverrideRatePerSec;

        public static MavF16NescMouseAimSettings V1()
        {
            return new MavF16NescMouseAimSettings
            {
                pitchRatePerRadOfAimError = 2.5f,
                maxMousePitchRateRadSec = 0.6f,
                minMousePitchStick = -0.5f,
                rollPerLateralAim = 4f,
                rollPerWingTilt = 2f,
                rollBlendAngleDeg = 10f,
                maxMouseRollStick = 0.6f,
                keyOverrideRatePerSec = 6f
            };
        }
    }

    /// <summary>
    /// Mouse-aim pilot command source for the NESC F-16 in the game scene: the player points the game's existing
    /// mouse-aim reticle (<see cref="MavMouseFlightRig.MouseAimPos"/>) and this source turns the aim into the stick
    /// demands the Maverick F-16 law understands - pitch stick = load-factor demand, roll stick = roll-rate demand -
    /// with W/S/A/D/Q/E taking over an axis while held, and a throttle lever (0-110 %, <see cref="MavF16NescThrottleLever"/>).
    ///
    /// Mapping (all pure static functions below), from the aim direction d in the aircraft's local frame
    /// (x right, y up, z forward):
    ///   pitch: elevation error e = atan2(d.y, d.z); pitch-rate demand q = clamp(K*e, +-qMax); load-factor increment
    ///          dn = V*q/g0; stick = dn / (law's load-factor span on that side of the neutral-stick level-turn value),
    ///          so an aim on the nose gives exactly zero stick; clamped to [minMousePitchStick, 1].
    ///   roll:  blend, by off-axis angle over rollBlendAngleDeg, from wings-levelling (right-wing height) to banking
    ///          toward the aim (lateral offset d.x); limited to maxMouseRollStick.
    ///   yaw:   0 from the mouse (pedal = sideslip demand; only Q/E).
    ///
    /// It is an operational source (signal loss -> neutral) and touches NO physics: no Rigidbody, force, surface or
    /// law state. MAVERICK_TUNED_NON_AUTHORITATIVE. Not the legacy instructor (which is on the body's deny list).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MavF16NescMouseAimPilotCommandSource : MavPilotCommandSourceBase
    {
        [Header("Wiring")]
        public MavMouseFlightRig aimRig;
        public MavSixDoFBody body;
        public MavF16NescPilotControlLaw law;

        [Header("Mapping (MAVERICK TUNING)")]
        public MavF16NescMouseAimSettings settings = MavF16NescMouseAimSettings.V1();

        [Header("Keys")]
        public KeyCode pitchUpKey = KeyCode.W;
        public KeyCode pitchDownKey = KeyCode.S;
        public KeyCode rollLeftKey = KeyCode.A;
        public KeyCode rollRightKey = KeyCode.D;
        public KeyCode yawLeftKey = KeyCode.Q;
        public KeyCode yawRightKey = KeyCode.E;
        public KeyCode throttleUpKey = KeyCode.LeftShift;
        public KeyCode throttleDownKey = KeyCode.LeftControl;
        [Min(0.01f)] public float keyAxisRiseRatePerSec = 2.5f;
        [Min(0.01f)] public float keyAxisReturnRatePerSec = 4f;
        [Min(0f)] public float throttleLeverRatePercentPerSec = 35f;
        [Min(0f)] public float throttleLeverPercentPerWheelNotch = 5f;

        [Header("Instructor (MAVERICK game assists; I toggles the protections)")]
        public MavF16NescInstructorSettings instructor = MavF16NescInstructorSettings.V1();
        public bool instructorProtections = true;
        public KeyCode instructorToggleKey = KeyCode.I;
        [Tooltip("Pilot G tolerance and airframe limits; a G-LOC'd pilot flies hands-off. Optional.")]
        public MavF16NescPilotState pilot;

        [Header("Ground handling (with a landing gear)")]
        public MavF16NescLandingGear landingGear;
        public KeyCode gearToggleKey = KeyCode.G;
        public KeyCode brakeKey = KeyCode.B;
        [Tooltip("Mouse elevation, degrees from the nose, for full pitch stick on the ground (rotation).")]
        [Min(0.5f)] public float groundPitchFullScaleDeg = 8f;
        [Tooltip("Mouse azimuth, degrees from the nose, for full steering on the ground.")]
        [Min(0.5f)] public float groundSteerFullScaleDeg = 20f;
        [Tooltip("Parking brake: held until the lever is advanced past this percentage.")]
        public bool parkingBrake;
        public float parkingBrakeReleaseLeverPercent = 15f;

        [Header("Throttle lever, % (0 idle, 100 MIL, 110 MAX)")]
        [Range(0f, 110f)] public float leverPercent = 100f;

        [Header("Validation injection (OFF in play; tests only)")]
        public bool injectAim;
        public Vector3 injectedAimWorldPoint;
        public bool injectKeys;
        public float injectedPitchKeyAxis, injectedRollKeyAxis, injectedYawKeyAxis;
        public float injectedBrake01;

        [Header("Debug")]
        public MavPilotCommand debugMouseCommand;
        public MavPilotCommand debugCommand;
        public Vector3 debugKeyWeights;
        public bool debugGroundMode;
        public bool debugLiftVectorSteering;
        public bool debugGroundAvoidance;
        public float debugTimeToImpactS = float.PositiveInfinity;
        public float debugAllowedLoadFactorG = 9f;
        public bool debugGLimited;
        public bool debugIncapacitated;
        public float debugBrake01;

        private float heldRollSign;
        private bool groundAvoidLatched;

        private Vector3 keyAxes;      // shaped key axes (pitch, roll, yaw)
        private Vector3 keyWeights;   // per-axis override weight 0..1

        public override string CommandSourceName
        {
            get { return "NESC F-16 mouse-aim command source (Maverick mapping; keys override)"; }
        }

        public override bool IsOperationalCommandSource
        {
            get { return true; }
        }

        public override bool HasCommandSignal
        {
            get { return isActiveAndEnabled; }
        }

        public override MavCommandSignalLossPolicy SignalLossPolicy
        {
            get { return MavCommandSignalLossPolicy.NeutralCommand; }
        }

        public float Throttle01
        {
            get { return MavF16NescThrottleLever.ToThrottle01(leverPercent); }
        }

        private void OnEnable()
        {
            keyAxes = Vector3.zero;
            keyWeights = Vector3.zero;
        }

        private void Update()
        {
            float dt = Mathf.Max(0f, Time.deltaTime);
            StepKeysAndLever(dt);
            if (!injectKeys)
            {
                if (MavFreshInput.GetKeyDown(instructorToggleKey))
                    instructorProtections = !instructorProtections;
                if (landingGear != null && MavFreshInput.GetKeyDown(gearToggleKey))
                    landingGear.ToggleHandle();
            }
        }

        /// <summary>Advances the key axes, the override weights and the throttle lever by <paramref name="dt"/>.</summary>
        public void StepKeysAndLever(float dt)
        {
            Vector3 targets;
            bool pitchHeld, rollHeld, yawHeld;
            if (injectKeys)
            {
                targets = new Vector3(injectedPitchKeyAxis, injectedRollKeyAxis, injectedYawKeyAxis);
                pitchHeld = Mathf.Abs(injectedPitchKeyAxis) > 1e-6f;
                rollHeld = Mathf.Abs(injectedRollKeyAxis) > 1e-6f;
                yawHeld = Mathf.Abs(injectedYawKeyAxis) > 1e-6f;
            }
            else
            {
                targets = new Vector3(
                    MavKeyboardPilotCommandSource.Axis(MavFreshInput.GetKey(pitchUpKey), MavFreshInput.GetKey(pitchDownKey)),
                    MavKeyboardPilotCommandSource.Axis(MavFreshInput.GetKey(rollRightKey), MavFreshInput.GetKey(rollLeftKey)),
                    MavKeyboardPilotCommandSource.Axis(MavFreshInput.GetKey(yawRightKey), MavFreshInput.GetKey(yawLeftKey)));
                pitchHeld = targets.x != 0f;
                rollHeld = targets.y != 0f;
                yawHeld = targets.z != 0f;

                if (MavFreshInput.GetKey(throttleUpKey))
                    leverPercent += throttleLeverRatePercentPerSec * dt;
                if (MavFreshInput.GetKey(throttleDownKey))
                    leverPercent -= throttleLeverRatePercentPerSec * dt;
                float wheel = MavFreshInput.GetMouseScrollDelta();
                if (Mathf.Abs(wheel) > 1e-4f)
                    leverPercent += Mathf.Sign(wheel) * throttleLeverPercentPerWheelNotch;
            }

            leverPercent = Mathf.Clamp(float.IsNaN(leverPercent) ? 0f : leverPercent, MavF16NescThrottleLever.MinPercent, MavF16NescThrottleLever.MaxPercent);

            keyAxes.x = MavKeyboardPilotCommandSource.Shape(keyAxes.x, targets.x, keyAxisRiseRatePerSec, keyAxisReturnRatePerSec, dt);
            keyAxes.y = MavKeyboardPilotCommandSource.Shape(keyAxes.y, targets.y, keyAxisRiseRatePerSec, keyAxisReturnRatePerSec, dt);
            keyAxes.z = MavKeyboardPilotCommandSource.Shape(keyAxes.z, targets.z, keyAxisRiseRatePerSec, keyAxisReturnRatePerSec, dt);

            float r = Mathf.Max(0f, settings.keyOverrideRatePerSec) * dt;
            keyWeights.x = Mathf.MoveTowards(keyWeights.x, pitchHeld ? 1f : 0f, r);
            keyWeights.y = Mathf.MoveTowards(keyWeights.y, rollHeld ? 1f : 0f, r);
            // In the air the pedal has no mouse counterpart (the yaw axis is the key axis); on the wheels the mouse
            // steers and a held Q/E takes over like the other axes.
            keyWeights.z = debugGroundMode ? Mathf.MoveTowards(keyWeights.z, yawHeld ? 1f : 0f, r) : 1f;
            debugKeyWeights = keyWeights;

            if (parkingBrake && leverPercent > parkingBrakeReleaseLeverPercent)
                parkingBrake = false;
            float brake = injectKeys ? Mathf.Clamp01(injectedBrake01) : (MavFreshInput.GetKey(brakeKey) ? 1f : 0f);
            debugBrake01 = parkingBrake ? 1f : brake;
            if (landingGear != null)
                landingGear.brakeCommand01 = debugBrake01;
        }

        public override bool TryGetCommand(out MavPilotCommand command)
        {
            debugGroundMode = landingGear != null && landingGear.WeightOnWheels;
            MavPilotCommand mouse = ComputeMouseCommand();
            debugMouseCommand = mouse;
            command = Blend(mouse, keyAxes, keyWeights);

            debugIncapacitated = pilot != null && pilot.Incapacitated;
            if (debugIncapacitated)
            {
                // G-LOC: the pilot's hands are off the stick and pedals; the throttle stays where it was.
                command.pitch = 0f;
                command.roll = 0f;
                command.yaw = 0f;
            }

            ApplyInstructor(ref command);
            command.throttle01 = Throttle01;
            command = command.Clamped();
            if (landingGear != null)
                landingGear.steeringCommand01 = command.yaw;
            debugCommand = command;
            return isActiveAndEnabled;
        }

        /// <summary>The instructor's protections, applied to the final command (mouse or keys) in the air.</summary>
        private void ApplyInstructor(ref MavPilotCommand command)
        {
            debugGroundAvoidance = false;
            debugGLimited = false;
            debugTimeToImpactS = float.PositiveInfinity;
            debugAllowedLoadFactorG = instructor.gProtection ? 9f : float.PositiveInfinity;
            if (!instructorProtections || debugGroundMode || body == null)
            {
                groundAvoidLatched = false;
                return;
            }

            MavFlightState s = body.debugState;
            MavF16ControlLawGains gains = law != null ? law.gains : MavF16ControlLawGains.Default;
            float neutral = MavF16NescInstructor.NeutralLoadFactor(MavAttitudeMath.SafeCosBank(s.attitude), gains);
            float bankDeg = BankDeg(body.transform);

            float agl = AboveGroundLevel(body.transform.position);
            float recovery;
            bool clearOfRunway = landingGear == null || !landingGear.AnyWheelNearGround;
            bool needed = MavF16NescInstructor.GroundAvoidanceNeeded(agl, s.worldVelocityMps.y, s.trueAirspeedMps, bankDeg, instructor, out debugTimeToImpactS, out recovery);
            // Once a recovery starts it is held until the aircraft is actually climbing with the wings near level, so a
            // mouse still aimed at the ground cannot push it back down half-way through.
            if (!instructor.groundAvoidance || debugIncapacitated || !clearOfRunway)
                groundAvoidLatched = false;
            else if (needed)
                groundAvoidLatched = true;
            else if (groundAvoidLatched && s.worldVelocityMps.y > 5f && Mathf.Abs(bankDeg) < 30f)
                groundAvoidLatched = false;

            if (groundAvoidLatched)
            {
                float p, r;
                MavF16NescInstructor.GroundAvoidanceCommand(bankDeg, neutral, gains, instructor, out p, out r);
                command.pitch = p;
                command.roll = r;
                debugGroundAvoidance = true;
            }

            if (instructor.gProtection && pilot != null && pilot.gEffectsEnabled)
            {
                debugAllowedLoadFactorG = MavF16NescInstructor.ProtectedLoadFactor(pilot.Reserve01, pilot.SustainableG,
                    gains.commandedLoadFactorAtFullAftStickG, instructor);
                float cap = MavF16NescInstructor.StickForLoadFactor(debugAllowedLoadFactorG, neutral, gains);
                if (command.pitch > cap)
                {
                    command.pitch = cap;
                    debugGLimited = true;
                }
            }
        }

        /// <summary>Bank angle, degrees, -180..180, right wing down positive.</summary>
        public static float BankDeg(Transform t)
        {
            return Mathf.Atan2(-t.right.y, t.up.y) * Mathf.Rad2Deg;
        }

        /// <summary>Height above the static ground below (aircraft colliders are skipped).</summary>
        public static float AboveGroundLevel(Vector3 position)
        {
            return MaverickFresh.FlightDynamics.Sim.MavGroundProbe.AboveGroundLevel(position);
        }

        private MavPilotCommand ComputeMouseCommand()
        {
            Transform aircraft = body != null ? body.transform : transform;
            Vector3 aimWorld;
            if (injectAim)
                aimWorld = injectedAimWorldPoint;
            else if (aimRig != null)
                aimWorld = aimRig.MouseAimPos;
            else
                return MavPilotCommand.Neutral;

            Vector3 local = aircraft.InverseTransformPoint(aimWorld);
            Vector3 rightWingWorld = aircraft.right;

            MavFlightState s = body != null ? body.debugState : new MavFlightState();
            float speed = s.trueAirspeedMps;
            float cosBank = MavAttitudeMath.SafeCosBank(s.attitude);

            MavF16ControlLawGains gains = law != null ? law.gains : MavF16ControlLawGains.Default;
            if (debugGroundMode)
                return GroundCommand(local, groundPitchFullScaleDeg, groundSteerFullScaleDeg);

            MavPilotCommand c = MouseCommand(local, rightWingWorld.y, speed, cosBank, gains, settings);
            debugLiftVectorSteering = false;
            if (local.sqrMagnitude > 1e-6f)
            {
                Vector3 d = local.normalized;
                float offAxisDeg = Mathf.Acos(Mathf.Clamp(d.z, -1f, 1f)) * Mathf.Rad2Deg;
                float w = Mathf.InverseLerp(instructor.liftVectorBlendStartDeg, instructor.liftVectorBlendEndDeg, offAxisDeg);
                if (w > 0f)
                {
                    float pullWeight;
                    float roll = MavF16NescInstructor.LiftVectorRoll(d, ref heldRollSign, instructor, out pullWeight);
                    float fullPull = PitchStick(Vector3.up, speed, cosBank, gains, settings);
                    c.roll = Mathf.Lerp(c.roll, roll, w);
                    c.pitch = Mathf.Lerp(c.pitch, fullPull * pullWeight, w);
                    debugLiftVectorSteering = true;
                }
                else
                {
                    heldRollSign = 0f;
                }
            }

            return c;
        }

        /// <summary>
        /// On the wheels: mouse elevation gives a direct pitch stick (rotation), mouse azimuth steers (nosewheel and
        /// rudder through the pedal axis), ailerons neutral.
        /// </summary>
        public static MavPilotCommand GroundCommand(Vector3 aimLocal, float pitchFullScaleDeg, float steerFullScaleDeg)
        {
            MavPilotCommand c = MavPilotCommand.Neutral;
            if (aimLocal.sqrMagnitude < 1e-6f || float.IsNaN(aimLocal.x))
                return c;
            Vector3 d = aimLocal.normalized;
            float elevationDeg = Mathf.Atan2(d.y, Mathf.Max(1e-4f, new Vector2(d.x, d.z).magnitude)) * Mathf.Rad2Deg;
            float azimuthDeg = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            c.pitch = Mathf.Clamp(elevationDeg / Mathf.Max(0.5f, pitchFullScaleDeg), -1f, 1f);
            c.roll = 0f;
            c.yaw = Mathf.Clamp(azimuthDeg / Mathf.Max(0.5f, steerFullScaleDeg), -1f, 1f);
            return c;
        }

        /// <summary>
        /// The pure mouse mapping. <paramref name="aimLocal"/> is the aim point in the aircraft's local frame (any
        /// length); <paramref name="rightWingUp"/> is the world-up component of the right wing (positive = right wing
        /// high = banked left).
        /// </summary>
        public static MavPilotCommand MouseCommand(
            Vector3 aimLocal, float rightWingUp, float trueAirspeedMps, float cosBank,
            MavF16ControlLawGains gains, MavF16NescMouseAimSettings k)
        {
            MavPilotCommand c = MavPilotCommand.Neutral;
            if (aimLocal.sqrMagnitude < 1e-6f || float.IsNaN(aimLocal.x) || float.IsNaN(aimLocal.y) || float.IsNaN(aimLocal.z))
                return c;

            Vector3 d = aimLocal.normalized;
            c.pitch = PitchStick(d, trueAirspeedMps, cosBank, gains, k);
            c.roll = RollStick(d, rightWingUp, k);
            c.yaw = 0f;
            return c;
        }

        /// <summary>Pitch stick from the aim elevation; zero for an aim on the nose.</summary>
        public static float PitchStick(Vector3 d, float trueAirspeedMps, float cosBank, MavF16ControlLawGains gains, MavF16NescMouseAimSettings k)
        {
            float elevation = Mathf.Atan2(d.y, Mathf.Max(1e-4f, d.z));
            float q = Mathf.Clamp(k.pitchRatePerRadOfAimError * elevation, -k.maxMousePitchRateRadSec, k.maxMousePitchRateRadSec);
            float speed = Mathf.Max(Mathf.Max(1f, gains.minimumControlSpeedMps), float.IsNaN(trueAirspeedMps) ? 0f : trueAirspeedMps);
            float dn = speed * q / MavControlLawProtections.StandardGravityMps2;

            bool applied;
            float neutral = gains.turnCompensationEnabled
                ? MavAttitudeMath.LevelTurnLoadFactor(cosBank, gains.minimumCosBankForTurnCompensation, gains.maxTurnCompensationG, out applied)
                : 1f;

            float stick;
            if (dn >= 0f)
            {
                float span = gains.commandedLoadFactorAtFullAftStickG - neutral;
                stick = span > 1e-3f ? dn / span : 0f;
            }
            else
            {
                float span = neutral - gains.commandedLoadFactorAtFullForwardStickG;
                stick = span > 1e-3f ? dn / span : 0f;
            }

            return Mathf.Clamp(stick, k.minMousePitchStick, 1f);
        }

        /// <summary>Roll stick: wings-levelling near the nose, banking toward the aim when it is off-axis.</summary>
        public static float RollStick(Vector3 d, float rightWingUp, MavF16NescMouseAimSettings k)
        {
            float offAxisDeg = Mathf.Acos(Mathf.Clamp(d.z, -1f, 1f)) * Mathf.Rad2Deg;
            float bankToward = Mathf.Clamp(k.rollPerLateralAim * d.x, -1f, 1f);
            float level = Mathf.Clamp(k.rollPerWingTilt * rightWingUp, -1f, 1f);
            float w = k.rollBlendAngleDeg > 1e-3f ? Mathf.InverseLerp(0f, k.rollBlendAngleDeg, offAxisDeg) : 1f;
            return Mathf.Clamp(Mathf.Lerp(level, bankToward, w), -1f, 1f) * Mathf.Clamp01(k.maxMouseRollStick);
        }

        /// <summary>Per-axis blend: weight 1 gives the key axis, weight 0 the mouse.</summary>
        public static MavPilotCommand Blend(MavPilotCommand mouse, Vector3 keyAxes, Vector3 keyWeights)
        {
            MavPilotCommand c = mouse;
            c.pitch = Mathf.Lerp(mouse.pitch, keyAxes.x, Mathf.Clamp01(keyWeights.x));
            c.roll = Mathf.Lerp(mouse.roll, keyAxes.y, Mathf.Clamp01(keyWeights.y));
            c.yaw = Mathf.Lerp(mouse.yaw, keyAxes.z, Mathf.Clamp01(keyWeights.z));
            return c;
        }
    }
}
