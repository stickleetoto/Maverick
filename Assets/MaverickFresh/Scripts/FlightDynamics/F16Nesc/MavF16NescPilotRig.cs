using UnityEngine;
using MaverickFresh.FlightDynamics.F16;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>Which pilot-command source the NESC pilot rig wires.</summary>
    public enum MavF16NescCommandSourceKind
    {
        /// <summary>A human at the keyboard (<see cref="MavKeyboardPilotCommandSource"/>).</summary>
        Keyboard = 0,

        /// <summary>A scripted source (<see cref="MavManualPilotCommandSource"/>), declared operational - tests.</summary>
        Scripted = 1,

        /// <summary>The game's mouse aim with key override (<see cref="MavF16NescMouseAimPilotCommandSource"/>).</summary>
        MouseAim = 2
    }

    /// <summary>
    /// The NESC-configuration pilot-controlled F-16 as ONE rig: the component stack, its wiring, the trimmed
    /// start and the ownership entry, so the aircraft a human flies and the aircraft the Play Mode validation
    /// flies are built by the same code.
    ///
    /// STACK (all on this GameObject, whose origin is the CG): Rigidbody -> <see cref="MavF16NescPilotFlightDynamicsProfile"/>
    /// -> <see cref="MavF16NescAeroModel"/> -> pilot command source -> <see cref="MavF16NescPilotControlLaw"/>
    /// (Mach governor + Maverick F-16 law v0.1) -> <see cref="MavF16ControlActuator"/> (NESC mixer limits, no
    /// rate limit: the NESC model has no actuators) -> <see cref="MavF16NescThrustModel"/> -> <see cref="MavSixDoFBody"/>.
    /// One actual-surface owner, one aerodynamic model, one thrust, one load application.
    ///
    /// START, on the first physics step (execution order -500): the NESC spawn trim is solved
    /// (<see cref="MavF16NescTrimReference.SolveSpawnTrim"/>); the pose and motion are put on the Rigidbody
    /// through the body's own initializer before any gate exists; surfaces and the law's pitch integrator are
    /// set to the trim elevator and the throttle to the trim throttle; then the ownership authority is attached
    /// with the NESC safety hold released for THIS rig and the NESC pilot owner is entered. Refused anywhere:
    /// nothing is armed, and the status says why.
    /// </summary>
    [DefaultExecutionOrder(-500)]
    [DisallowMultipleComponent]
    public sealed class MavF16NescPilotRig : MonoBehaviour
    {
        [Header("Rig")]
        public MavF16NescCommandSourceKind commandSourceKind = MavF16NescCommandSourceKind.Keyboard;

        [Tooltip("Start from the NESC spawn trim and enter the NESC pilot owner on the first physics step.")]
        public bool startOnFirstPhysicsStep = true;

        [Tooltip("Released ONLY on this rig's own ownership authority, when it is created at start.")]
        public bool releaseNescPilotSafetyHold = true;

        [Tooltip("Heading at the start, degrees (0 = Unity +Z).")]
        public float startHeadingDeg = 0f;

        [Tooltip("Off: start at the NESC case-11 condition (the default, unchanged). On: start straight and level at the altitude and true airspeed below, refused unless inside the game spawn envelope.")]
        public bool useConfiguredStartCondition;
        public float startAltitudeM = MavF16NescTrimReference.Case11AltitudeM;
        public float startTrueAirspeedMps = MavF16NescTrimReference.Case11TrueAirspeedMps;

        [Header("Game simulation layers (all OFF by default: the standalone pilot aircraft is unchanged)")]
        [Tooltip("Pilot G tolerance (grey-out, blackout, redout, G-LOC) and airframe structural limits.")]
        public bool withPilotState;
        [Tooltip("Landing gear as a ground-reaction model (taxi, take-off, landing, crash detection).")]
        public bool withLandingGear;
        [Tooltip("PROVISIONAL Mach model above Mach 0.6 and the supersonic Mach governor.")]
        public bool provisionalMachModel;
        [Tooltip("Start at rest on the ground (gear down, idle, parking brake) instead of the airborne trim.")]
        public bool startOnRunway;
        /// <summary>The game's V01 measured-load-factor margin gain (MAVERICK_TUNING; V01's default is 1).</summary>
        public const float GameMeasuredMarginGain = 8f;

        [Tooltip("Height of the centre of mass above the ground at a runway start, m (struts near static compression).")]
        public float runwayRestHeightM = 1.8f;

        [Tooltip("Render-only pose follower carrying the visual and camera; snapped to the physics pose when the start succeeds.")]
        public MavF16NescRenderPoseFollower renderFollower;

        [Header("Wired Stack (filled by EnsureStack)")]
        public Rigidbody body3d;
        public MavF16NescPilotFlightDynamicsProfile profile;
        public MavF16NescAeroModel aero;
        public MavPilotCommandSourceBase commandSource;
        public MavF16NescPilotControlLaw law;
        public MavF16ControlActuator actuator;
        public MavF16NescThrustModel thrust;
        public MavSixDoFBody body;
        public MavFlightPhysicsOwnership ownership;
        public MavF16NescPilotState pilotState;
        public MavF16NescLandingGear landingGear;
        public MavF16NescGameAeroModel gameAero;

        [Header("Debug")]
        public bool debugStarted;
        public bool debugStartSucceeded;
        public string debugStartStatus = "not started";
        public MavTrimResult debugSpawnTrim;

        /// <summary>
        /// Builds a rig on a new GameObject, configured BEFORE its stack is built (the object is created inactive,
        /// so Awake runs only on activation). Used by validation, which drives the start itself.
        /// </summary>
        public static MavF16NescPilotRig Create(string name, MavF16NescCommandSourceKind sourceKind, bool startOnFirstPhysicsStep)
        {
            GameObject go = new GameObject(name);
            go.SetActive(false);
            MavF16NescPilotRig rig = go.AddComponent<MavF16NescPilotRig>();
            rig.commandSourceKind = sourceKind;
            rig.startOnFirstPhysicsStep = startOnFirstPhysicsStep;
            go.SetActive(true);
            return rig;
        }

        private void Awake()
        {
            EnsureStack();
        }

        private void FixedUpdate()
        {
            if (startOnFirstPhysicsStep && !debugStarted)
                StartFromTrim();
        }

        /// <summary>
        /// Adds whatever part of the stack is missing and wires all of it. Idempotent: a prefab that already
        /// carries the components is only wired.
        /// </summary>
        public void EnsureStack()
        {
            // No interpolation: MavSixDoFBody builds its flight state from the Transform, which must be the
            // physics pose, never an interpolated render pose.
            body3d = Get<Rigidbody>();
            body3d.interpolation = RigidbodyInterpolation.None;
            body3d.collisionDetectionMode = CollisionDetectionMode.Discrete;
            body3d.useGravity = false;

            profile = Get<MavF16NescPilotFlightDynamicsProfile>();
            aero = Get<MavF16NescAeroModel>();
            commandSource = ResolveCommandSource();
            law = Get<MavF16NescPilotControlLaw>();
            actuator = Get<MavF16ControlActuator>();
            thrust = Get<MavF16NescThrustModel>();
            body = Get<MavSixDoFBody>();

            // The NESC model has no actuator dynamics; the actuator only bounds the command.
            actuator.elevatorRateLimitDegSec = 0f;
            actuator.aileronRateLimitDegSec = 0f;
            actuator.rudderRateLimitDegSec = 0f;
            actuator.leadingEdgeFlapRateLimitDegSec = 0f;

            body.profileProvider = profile;
            body.aerodynamicModel = aero;
            body.controlSurfaceActuator = actuator;
            body.pilotCommandSource = commandSource;
            body.propulsionModel = thrust;
            body.controlLaw = law;
            body.autoApplyProfileConfiguration = true;
            body.applyMassPropertiesOnEnable = true;
            body.zeroUnityDampingWhenEnabled = true;

            // The NESC thrust is authoritative: nothing non-authoritative needs to be accepted.
            body.acceptNonAuthoritativePropulsion = false;
            body.requireOperationalReadinessForLoadApplication = true;
            body.allowStructuralOnlyLoadApplication = false;
            body.applyBackendGyroscopicCompensation = true;

            law.sixDoFBody = body;
            law.actuator = actuator;
            law.commandSource = commandSource;
            law.driveActuatorInFixedUpdate = true;
            law.enabled = true;
            actuator.sixDoFBody = body;

            MavF16NescMouseAimPilotCommandSource mouseSource = commandSource as MavF16NescMouseAimPilotCommandSource;
            if (mouseSource != null)
            {
                mouseSource.body = body;
                mouseSource.law = law;
            }

            WireGameLayers(mouseSource);

            body.ApplyConfiguredProfile(true);
            body.NotifyOwnershipChanged();
        }

        /// <summary>The optional game layers. Each is added and wired only when its switch is on.</summary>
        private void WireGameLayers(MavF16NescMouseAimPilotCommandSource mouseSource)
        {
            if (withPilotState)
            {
                pilotState = Get<MavF16NescPilotState>();
                pilotState.body = body;
                if (mouseSource != null)
                    mouseSource.pilot = pilotState;
            }

            if (withLandingGear)
            {
                landingGear = Get<MavF16NescLandingGear>();
                landingGear.body = body;
                body.groundReactionModel = landingGear;
                law.landingGear = landingGear;
                if (mouseSource != null)
                    mouseSource.landingGear = landingGear;
            }

            if (provisionalMachModel)
            {
                gameAero = Get<MavF16NescGameAeroModel>();
                gameAero.nesc = aero;
                gameAero.referenceGeometry = aero.referenceGeometry;
                gameAero.provisionalMachEffects = true;
                body.aerodynamicModel = gameAero;
                law.machGovernor = MavF16NescMachGovernorSettings.ProvisionalSupersonic();
                law.machGainSchedule = true;
                // Game feel (MAVERICK_TUNING): V01's measured-load-factor ceiling at gain 1 settles a wings-level pull
                // near 5 g; at 8 it settles near 8 g, closer to the 9 g the aircraft is cleared to.
                law.loadFactorLimiter.measuredMarginGain = GameMeasuredMarginGain;
            }
        }

        /// <summary>
        /// Puts the aircraft at the NESC spawn trim and hands it to the NESC pilot owner. Returns false, arming
        /// nothing, when any step is refused; <see cref="debugStartStatus"/> says which.
        /// </summary>
        public bool StartFromTrim()
        {
            debugStarted = true;
            debugStartSucceeded = false;

            if (body == null)
                EnsureStack();

            if (startOnRunway)
                return StartOnRunway();
            if (landingGear != null)
                landingGear.SetUp();

            string reason;
            float altitudeM = MavF16NescTrimReference.Case11AltitudeM;
            float tasMps = MavF16NescTrimReference.Case11TrueAirspeedMps;
            if (useConfiguredStartCondition)
            {
                if (!MavF16NescTrimReference.IsInsideGameSpawnEnvelope(startAltitudeM, startTrueAirspeedMps, out reason))
                    return Fail("start condition refused: " + reason);
                altitudeM = startAltitudeM;
                tasMps = startTrueAirspeedMps;
                debugSpawnTrim = MavF16NescTrimReference.SolveSpawnTrim(altitudeM, tasMps);
            }
            else
            {
                debugSpawnTrim = MavF16NescTrimReference.SolveSpawnTrim();
            }

            if (!MavF16NescTrimReference.IsUsableForSpawn(debugSpawnTrim, out reason))
                return Fail("spawn trim refused: " + reason);

            float thetaDeg = debugSpawnTrim.pitchAttitudeDeg;
            Quaternion attitude = Quaternion.Euler(-thetaDeg, startHeadingDeg, 0f);
            Vector3 heading = Quaternion.Euler(0f, startHeadingDeg, 0f) * Vector3.forward;
            Vector3 startPosition = new Vector3(transform.position.x, altitudeM, transform.position.z);
            Vector3 startVelocityMps = heading * tasMps;

            if (!body.TryApplyInitialKinematicState(startPosition, attitude, startVelocityMps, Vector3.zero, out reason))
                return Fail(reason);

            // Surfaces and the law at the trim before the first armed step, so the first loads are the trim loads.
            float trimThrottle = debugSpawnTrim.throttle01;
            actuator.SetCommand(new MavControlInput { throttle01 = trimThrottle, elevatorDeg = debugSpawnTrim.elevatorDeg });
            actuator.SnapToBoundedCommand();
            law.PresetTrimElevator(debugSpawnTrim.elevatorDeg);
            SetSourceThrottle(trimThrottle);

            ownership = GetComponent<MavFlightPhysicsOwnership>();
            if (ownership == null)
                ownership = gameObject.AddComponent<MavFlightPhysicsOwnership>();
            ownership.allowF16NescPilotControlledOwnership = releaseNescPilotSafetyHold;
            body.physicsOwnership = ownership;
            ownership.AttachGovernedBody(body);
            body.NotifyOwnershipChanged();

            if (!ownership.TryEnterF16NescPilotControlledOwnership(body, MavF16NescPilotOwnershipGrant.Instance, out reason))
                return Fail(reason);

            debugStartSucceeded = true;
            if (renderFollower != null)
            {
                if (renderFollower.physicsTarget == null)
                    renderFollower.physicsTarget = transform;
                renderFollower.Snap();
            }

            debugStartStatus = "STARTED at the " + (useConfiguredStartCondition ? "configured" : "NESC case-11") + " trim ("
                + altitudeM.ToString("F0") + " m, " + tasMps.ToString("F1") + " m/s; alpha " + debugSpawnTrim.alphaDeg.ToString("F2")
                + " deg, elevator " + debugSpawnTrim.elevatorDeg.ToString("F2") + " deg, throttle "
                + trimThrottle.ToString("F3") + "); " + MavF16NescPilotIdentity.ConfigurationId + " is the sole live owner";
            return true;
        }

        /// <summary>
        /// A start at rest on the ground: on the current x/z, centre of mass at the rest height above the static ground,
        /// heading <see cref="startHeadingDeg"/>, wings and nose level, zero velocity; gear down and locked, surfaces
        /// neutral, idle, parking brake set. Needs the landing gear.
        /// </summary>
        public bool StartOnRunway()
        {
            if (landingGear == null)
                return Fail("a runway start needs the landing gear (withLandingGear)");

            string reason;
            Vector3 p = transform.position;
            float groundY = MaverickFresh.FlightDynamics.Sim.MavGroundProbe.GroundHeightBelow(new Vector3(p.x, p.y + 50f, p.z));
            Vector3 startPosition = new Vector3(p.x, groundY + runwayRestHeightM, p.z);
            Quaternion attitude = Quaternion.Euler(0f, startHeadingDeg, 0f);
            if (!body.TryApplyInitialKinematicState(startPosition, attitude, Vector3.zero, Vector3.zero, out reason))
                return Fail(reason);

            landingGear.SetDownAndLocked();
            actuator.SetCommand(new MavControlInput { throttle01 = 0f });
            actuator.SnapToBoundedCommand();
            law.PresetTrimElevator(0f);
            SetSourceThrottle(0f);
            MavF16NescMouseAimPilotCommandSource mouse = commandSource as MavF16NescMouseAimPilotCommandSource;
            if (mouse != null)
                mouse.parkingBrake = true;

            if (!EnterOwnership(out reason))
                return Fail(reason);

            debugStartSucceeded = true;
            SnapFollower();
            debugStartStatus = "STARTED on the ground at rest (gear down, idle, parking brake; " + MavF16NescLandingGear.ProvisionalLabel + "); "
                + MavF16NescPilotIdentity.ConfigurationId + " is the sole live owner";
            return true;
        }

        private bool EnterOwnership(out string reason)
        {
            ownership = GetComponent<MavFlightPhysicsOwnership>();
            if (ownership == null)
                ownership = gameObject.AddComponent<MavFlightPhysicsOwnership>();
            ownership.allowF16NescPilotControlledOwnership = releaseNescPilotSafetyHold;
            body.physicsOwnership = ownership;
            ownership.AttachGovernedBody(body);
            body.NotifyOwnershipChanged();
            return ownership.TryEnterF16NescPilotControlledOwnership(body, MavF16NescPilotOwnershipGrant.Instance, out reason);
        }

        private void SnapFollower()
        {
            if (renderFollower != null)
            {
                if (renderFollower.physicsTarget == null)
                    renderFollower.physicsTarget = transform;
                renderFollower.Snap();
            }
        }

        private void SetSourceThrottle(float throttle01)
        {
            MavKeyboardPilotCommandSource keyboard = commandSource as MavKeyboardPilotCommandSource;
            if (keyboard != null)
                keyboard.throttle01 = throttle01;

            MavManualPilotCommandSource scripted = commandSource as MavManualPilotCommandSource;
            if (scripted != null)
                scripted.command.throttle01 = throttle01;

            MavF16NescMouseAimPilotCommandSource mouse = commandSource as MavF16NescMouseAimPilotCommandSource;
            if (mouse != null)
                mouse.leverPercent = MavF16NescThrottleLever.FromThrottle01(throttle01);
        }

        private bool Fail(string reason)
        {
            debugStartStatus = "START REFUSED (nothing armed): " + reason;
            Debug.LogWarning("[Maverick/F-16 NESC pilot] " + debugStartStatus, this);
            return false;
        }

        private MavPilotCommandSourceBase ResolveCommandSource()
        {
            MavPilotCommandSourceBase chosen;
            if (commandSourceKind == MavF16NescCommandSourceKind.Scripted)
            {
                MavManualPilotCommandSource scripted = Get<MavManualPilotCommandSource>();
                scripted.treatAsOperationalSource = true;
                scripted.commandAvailable = true;
                chosen = scripted;
            }
            else if (commandSourceKind == MavF16NescCommandSourceKind.MouseAim)
            {
                MavF16NescMouseAimPilotCommandSource mouse = Get<MavF16NescMouseAimPilotCommandSource>();
                chosen = mouse;
            }
            else
            {
                chosen = Get<MavKeyboardPilotCommandSource>();
            }

            // Exactly one enabled source on the aircraft: any other (e.g. a prefab's keyboard source) is disabled.
            MavPilotCommandSourceBase[] all = GetComponents<MavPilotCommandSourceBase>();
            for (int i = 0; i < all.Length; i++)
                if (all[i] != null)
                    all[i].enabled = all[i] == chosen;
            return chosen;
        }

        private T Get<T>() where T : Component
        {
            T c = GetComponent<T>();
            return c != null ? c : gameObject.AddComponent<T>();
        }
    }
}
