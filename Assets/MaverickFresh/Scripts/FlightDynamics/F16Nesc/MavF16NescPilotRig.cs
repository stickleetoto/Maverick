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

            body.ApplyConfiguredProfile(true);
            body.NotifyOwnershipChanged();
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
