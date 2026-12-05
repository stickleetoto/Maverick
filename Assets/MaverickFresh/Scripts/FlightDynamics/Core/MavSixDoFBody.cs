using UnityEngine;

namespace MaverickFresh.FlightDynamics
{
    /// <summary>
    /// SI-unit six-DoF flight-dynamics boundary and the single final Rigidbody load-application
    /// owner for the new FDM path. simulationEnabled remains OFF by default.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody))]
    public class MavSixDoFBody : MonoBehaviour, IMavArmableFlightBody
    {
        [Header("Safety")]
        [Tooltip("Master gate for new-FDM load application. OFF by default; legacy flight keeps ownership until this is deliberately armed.")]
        public bool simulationEnabled = false;
        public bool applyMassPropertiesOnEnable = false;
        public bool zeroUnityDampingWhenEnabled = true;

        [Tooltip("When true (default), loads are applied only at OPERATIONALLY_LIVE_READY.")]
        public bool requireOperationalReadinessForLoadApplication = true;

        [Tooltip("Explicit operator override for isolated structural bench testing.")]
        public bool allowStructuralOnlyLoadApplication = false;

        [Tooltip("Deliberate acknowledgement that non-authoritative propulsion may be used. OFF by default.")]
        public bool acceptNonAuthoritativePropulsion = false;

        [Tooltip("Supply the rigid-body inertial coupling moment -w x (I w) as part of the applied torque, because the measured Unity Rigidbody angular integration on this project omits it. Phase 5C-R measured w_dot = I^-1 M with zero coupling on Unity 6000.3.16f1. Turning this off returns the aircraft to that backend behaviour, which does NOT satisfy Euler's equation whenever w != 0.")]
        public bool applyBackendGyroscopicCompensation = true;

        [Tooltip("Deliberate acknowledgement that the aircraft may run with INCOMPLETE angular dynamics - the naive I^-1 M the backend integrates, without the w x (I w) coupling. OFF by default, and required before readiness will accept a body whose gyroscopic compensation is switched off. It exists so A/B validation is possible; it is not a configuration option for flying.")]
        public bool acknowledgeIncompleteAngularDynamicsForTesting = false;

        /// <summary>
        /// Whether this body's rotational dynamics satisfy Euler's equation, or someone has explicitly
        /// accepted that they do not.
        ///
        /// The Euler correction is MANDATORY for the replacement FDM, so an unticked checkbox must not
        /// be enough to reach the naive dynamics. Readiness consumes this, and refuses when it is
        /// false - the same shape as propulsion, where non-authoritative output has to be accepted on
        /// purpose rather than merely tolerated.
        /// </summary>
        public bool AngularDynamicsAcceptable
        {
            get
            {
                return applyBackendGyroscopicCompensation
                       || acknowledgeIncompleteAngularDynamicsForTesting;
            }
        }

        public static readonly string[] DefaultConflictingLegacyPhysicsComponents =
        {
            "MavAeroBody",
            "MavAtmosphericEngine",
            "MavMouseFlightJet",
            "MavInstructorController",
            "MavThrustVectorControl"
        };

        [Tooltip("Legacy component type names that own aircraft physics.")]
        public string[] conflictingLegacyPhysicsComponents =
            (string[])DefaultConflictingLegacyPhysicsComponents.Clone();

        [Header("Physical Profile")]
        public MavFlightDynamicsProfileProvider profileProvider;
        public bool autoApplyProfileConfiguration = true;
        public MavFlightDynamicsProfile activeProfile;

        [Header("Physics Models")]
        public MavAerodynamicModelBase aerodynamicModel;
        public MavPropulsionModelBase propulsionModel;
        [Tooltip("Optional ground reaction (landing gear). None: the aircraft has no ground contact, exactly as before.")]
        public MavGroundReactionModelBase groundReactionModel;
        public MavMassProperties massProperties = new MavMassProperties();

        [Header("Control Path")]
        public MavFlightControlLawBase controlLaw;
        public MavControlSurfaceActuatorBase controlSurfaceActuator;
        public MavPilotCommandSourceBase pilotCommandSource;

        [Header("Control Input")]
        public MavControlInput controlInput;

        [Header("Telemetry")]
        public MavFlightDynamicsTelemetry telemetry;

        [Header("Debug / State")]
        public bool debugProfileValid;
        public bool debugInsideProfileEnvelope;
        public string debugProfileStatus = "unconfigured";
        public MavAtmosphereSample debugAtmosphere;
        public MavFlightState debugState;
        public MavAeroCoefficients debugCoefficients;

        [Header("Debug / Loads")]
        public MavFlightDynamicsLoadSet debugLoadSet;
        public MavAerodynamicLoads debugLoads;
        public Vector3 debugUnityLocalForceN;
        public Vector3 debugUnityLocalTorqueNm;

        [Header("Moment Split (aero body axes, diagnostic only - one application)")]
        [Tooltip("Aerodynamic + propulsive moment, i.e. what actually acts on the aircraft.")]
        public Vector3 debugExternalMomentAeroBodyNm;

        [Tooltip("The inertial coupling correction -w x (I w) added to compensate for the backend integrator.")]
        public Vector3 debugGyroscopicMomentAeroBodyNm;

        [Tooltip("What is handed to the load-application boundary: external + gyroscopic. Applied ONCE.")]
        public Vector3 debugFinalMomentAeroBodyNm;

        [Tooltip("Whether the gyroscopic correction was computed and added this step.")]
        public bool debugGyroscopicApplied;

        [Tooltip("Why the gyroscopic correction was not applied, when it was not.")]
        public string debugGyroscopicStatus = "not evaluated";
        public int debugPhysicsStepIndex;
        public int debugLoadApplications;
        public int debugRejectedDuplicateApplications;
        public int debugRejectedNonFiniteApplications;

        [Header("Debug / Environment")]
        [Tooltip("The environment the last step ran in: where density and gravity came from. Standard atmosphere and Unity project gravity unless the profile provider is a research configuration that explicitly opted in.")]
        public MavFlightEnvironment debugEnvironment;

        [Tooltip("Steps on which nothing was computed or applied because the profile provider refused its own environment request. A refused override never falls back to the standard atmosphere.")]
        public int debugRejectedEnvironmentSteps;

        [Tooltip("Steps refused by the gravity-ownership guard: Unity gravity still on while the environment owns gravity through the load set (duplicate), or off after the environment handed it back (none).")]
        public int debugRejectedGravityOwnershipSteps;

        public string debugGravityStatus = "not evaluated";

        [Header("Debug / Initial State")]
        [Tooltip("How many times an initial pose and motion were set through TryApplyInitialKinematicState. Only possible while the body is not armed.")]
        public int debugInitialStateApplications;

        public string debugInitialStateStatus = "none";

        [Header("Debug / Readiness")]
        public bool debugReadyForLiveFdm;
        public string debugReadinessReason = "not evaluated";
        public MavFlightDynamicsReadinessReport debugReadiness;
        public MavFlightDynamicsReadinessInputs debugReadinessInputs;
        public string debugLegacyPhysicsOwner = "none";
        public int debugRejectedNotLiveReadyApplications;

        /// <summary>
        /// Name for the ownership authority's diagnostics.
        /// </summary>
        public string ArmableBodyName { get { return "MavSixDoFBody"; } }

        /// <summary>
        /// Arming, expressed as the ownership authority's contract.
        ///
        /// simulationEnabled remains the underlying flag - existing scenes, the Phase 2/3 suites and the
        /// readiness gate all still read it - but the SETTER is how the single arming authority moves it.
        /// Nothing else in the runtime sets it true.
        /// </summary>
        public bool ArmedForLiveFlight
        {
            get { return simulationEnabled; }
            set { simulationEnabled = value; }
        }

        [Header("Phase 5A Ownership / Shadow")]
        [Tooltip("The Phase 5 ownership gate. When present it decides whether this body may apply loads. Absent gate falls back to simulationEnabled alone, which is the pre-Phase-5 behaviour.")]
        public MavFlightPhysicsOwnership physicsOwnership;

        [Tooltip("Physics steps this body has computed in shadow mode without applying anything.")]
        public int debugShadowComputeSteps;

        [Tooltip("Load applications refused because the ownership gate did not grant the replacement stack physics ownership.")]
        public int debugRejectedNotOwnerApplications;

        [Tooltip("Whether the most recent shadow computation produced a finite load set. Readiness reads this rather than trusting that the pipeline is merely wired.")]
        public bool debugShadowLoadSetFinite;

        private Rigidbody rb;
        private bool ownershipInitialized;
        private float lastAppliedFixedTime = float.NegativeInfinity;
        private bool loggedDuplicateRejection;
        private bool loggedNonFiniteRejection;
        private bool loggedNotLiveReadyRejection;
        private bool loggedStructuralOnlyOverride;
        private int lastReadinessMask = -1;
        private bool readinessEvaluatedOnce;
        private bool gravityHandedToLoadSetAtInitialization;
        private bool loggedGravityOwnershipRejection;

        private const int LegacyOwnershipScanIntervalSteps = 25;
        private const int ShadowReadinessRefreshIntervalSteps = 10;

        private readonly System.Collections.Generic.List<MonoBehaviour> behaviourScratch =
            new System.Collections.Generic.List<MonoBehaviour>(32);
        private int legacyOwnershipScanCountdown;
        private int shadowReadinessRefreshCountdown;
        private bool cachedLegacyOwnershipConflict;
        private string cachedLegacyOwnerName = "none";

        private void Awake()
        {
            Resolve();
            if (autoApplyProfileConfiguration)
                ApplyConfiguredProfile(false);
        }

        private void OnEnable()
        {
            Resolve();

            if (autoApplyProfileConfiguration)
                ApplyConfiguredProfile(false);

            if (simulationEnabled)
            {
                EvaluateReadinessReport();
                if (IsLoadApplicationPermitted())
                    InitializePhysicsOwnership();
            }
        }

        private void FixedUpdate()
        {
            StepPhysicsCore(Time.fixedDeltaTime, Time.fixedTime);
        }

#if UNITY_EDITOR
        /// <summary>
        /// Editor-only deterministic seam for component integration validation. Player/runtime code
        /// cannot supply its own physics-step token; production load application is owned solely by
        /// FixedUpdate and therefore uses Unity's authoritative Time.fixedTime.
        /// </summary>
        public bool StepPhysicsForValidation(float fixedDeltaTime, float fixedTime)
        {
            return StepPhysicsCore(fixedDeltaTime, fixedTime);
        }
#endif

        private bool StepPhysicsCore(float fixedDeltaTime, float fixedTime)
        {
            Resolve();
            debugPhysicsStepIndex++;

            // Resolve shadow ownership before readiness work so the expensive pipeline snapshot can
            // be sampled at a diagnostic cadence in Shadow. The actual FDM below still runs on every
            // physics step; only readiness/component discovery is throttled.
            bool shadowComputeOnly = IsShadowComputeOnly();

            UpdateStateAndAtmosphere();
            UpdateProfileDebug();
            UpdateReadinessDebug(shadowComputeOnly);

            debugLoadSet.BeginStep(debugPhysicsStepIndex);

            // Shadow is a compute permission, not an arming permission. The Phase 5 ownership
            // authority deliberately keeps simulationEnabled false while owner == Shadow, but the
            // replacement pipeline still has to execute so its telemetry can prove that it is finite.
            // Live load application remains impossible because the shadow branch below returns before
            // TryApplyLoadSet, and InitializePhysicsOwnership (which mutates Rigidbody settings) is
            // also skipped while shadowing.
            if ((!simulationEnabled && !shadowComputeOnly) || rb == null || aerodynamicModel == null)
            {
                ClearLoadDebug();
                PublishTelemetry(false);
                return false;
            }

            // A profile provider that refused its own environment request (a research override it
            // may not honour) gets nothing computed and nothing applied. Falling back to the
            // standard atmosphere here would fly a model in air it was never meant to see.
            if (!debugEnvironment.valid)
            {
                debugRejectedEnvironmentSteps++;
                if (shadowComputeOnly)
                    debugShadowLoadSetFinite = false;
                ClearLoadDebug();
                PublishTelemetry(false);
                return false;
            }

            // A shadow run may be operationally blocked by the legacy owner by design: legacy MUST
            // remain active while the replacement observes. It still has to be structurally complete
            // before we execute it. The normal live path keeps the full operational readiness gate.
            if (shadowComputeOnly)
            {
                if (!debugReadiness.structurallyPrepared)
                {
                    debugShadowLoadSetFinite = false;
                    ClearLoadDebug();
                    PublishTelemetry(false);
                    return false;
                }
            }
            else if (!IsLoadApplicationPermitted())
            {
                ClearLoadDebug();
                PublishTelemetry(false);
                return false;
            }

            if (!shadowComputeOnly && !ownershipInitialized)
                InitializePhysicsOwnership();

            MavControlInput boundedInput = controlInput;
            if (activeProfile != null && debugProfileValid)
                boundedInput = activeProfile.controlSurfaceLimits.Clamp(controlInput);

            debugCoefficients = aerodynamicModel.Evaluate(
                debugState,
                boundedInput,
                debugAtmosphere
            );

            debugLoads = MavFlightDynamicsMath.Dimensionalize(
                debugCoefficients,
                aerodynamicModel.referenceGeometry,
                debugState.dynamicPressurePa
            );

            debugLoadSet.AddAerodynamic(debugLoads);

            if (propulsionModel != null)
            {
                MavPropulsiveLoads propulsive = propulsionModel.Evaluate(
                    debugState,
                    debugAtmosphere,
                    boundedInput.throttle01,
                    fixedDeltaTime
                );

                debugLoadSet.AddPropulsive(propulsive);
            }

            // GROUND REACTION, when a landing-gear model is assigned: struts and tyres, summed into the same load set
            // and applied through the same single application. Without a model nothing is added.
            if (groundReactionModel != null && groundReactionModel.isActiveAndEnabled)
                debugLoadSet.AddGroundReaction(groundReactionModel.Evaluate(debugState, fixedDeltaTime));

            // GRAVITY, when - and only when - the environment owns it through the load set. It
            // leaves through the same single application as everything else; Unity's own gravity is
            // off in that case, so the aircraft feels it exactly once.
            if (!TryAddEnvironmentGravity(shadowComputeOnly))
            {
                debugRejectedGravityOwnershipSteps++;
                if (shadowComputeOnly)
                    debugShadowLoadSetFinite = false;
                ClearLoadDebug();
                PublishTelemetry(false);
                return false;
            }

            // RIGID-BODY INERTIAL COUPLING.
            //
            // Added to the SAME load set the aerodynamic and propulsive moments went into, so it
            // leaves through the one existing application in TryApplyLoadSet. No second AddTorque
            // exists, and MavSixDoFBody remains the aircraft's only physical writer.
            //
            // It is a moment only - the coupling term produces no force - so specific force below is
            // unaffected, which is correct: an accelerometer does not feel it.
            ApplyGyroscopicCompensation();

            PublishSpecificForce();

            debugExternalMomentAeroBodyNm = debugLoadSet.ExternalMomentAeroBodyNm;
            debugGyroscopicMomentAeroBodyNm = debugLoadSet.inertialCorrectionMomentAeroBodyNm;
            debugFinalMomentAeroBodyNm = debugLoadSet.totalMomentAeroBodyNm;

            // ---- SHADOW: compute everything, apply nothing -------------------------------------
            //
            // Everything above this line is pure computation - state extraction, atmosphere, aero
            // coefficients, dimensionalisation, propulsion, specific force - and touches no Rigidbody.
            // The single write is TryApplyLoadSet below, so shadow mode is implemented by returning
            // before it rather than by disabling parts of the pipeline. That matters: a shadow path
            // that skipped stages would be validating something other than what replacement mode will
            // eventually run.
            //
            // InitializePhysicsOwnership, which writes Rigidbody damping and gravity flags, is also
            // already behind the live-only branch above and is not reached in shadow mode.
            if (shadowComputeOnly)
            {
                debugShadowComputeSteps++;
                debugShadowLoadSetFinite = debugLoadSet.IsFinite();
                PublishTelemetry(false);
                return false;
            }

            bool applied = TryApplyLoadSet(fixedTime);
            PublishTelemetry(applied);
            return applied;
        }

        /// <summary>
        /// Whether this step must compute without applying anything.
        ///
        /// Answered from the ownership gate, not from a local flag, so there is one authority for the
        /// question. With no gate present the answer is false and the body behaves exactly as it did
        /// before Phase 5A.
        /// </summary>
        public bool IsShadowComputeOnly()
        {
            ResolvePhysicsOwnership();
            return physicsOwnership != null && physicsOwnership.ReplacementShadowComputeRequested;
        }

        /// <summary>
        /// Whether the ownership gate grants the replacement stack permission to write physics.
        /// An absent gate means the pre-Phase-5 behaviour: simulationEnabled and the readiness report
        /// are the only authorities.
        /// </summary>
        public bool ReplacementOwnershipGranted()
        {
            ResolvePhysicsOwnership();
            return physicsOwnership == null || physicsOwnership.ReplacementPhysicsAllowed;
        }

        private void ResolvePhysicsOwnership()
        {
            if (physicsOwnership == null)
                physicsOwnership = GetComponent<MavFlightPhysicsOwnership>();
        }

        public void SetControlInput(MavControlInput input)
        {
            controlInput = input;
        }

        private bool TryApplyLoadSet(float fixedTime)
        {
            // The gate has the final word on whether this stack owns physics. Checked here, at the one
            // place that actually writes, so no future caller can reach the Rigidbody around it.
            if (!ReplacementOwnershipGranted())
            {
                debugRejectedNotOwnerApplications++;
                ClearUnityLoadDebug();
                return false;
            }

            if (ShouldRejectDuplicateApplication(lastAppliedFixedTime, fixedTime))
            {
                debugRejectedDuplicateApplications++;
                if (!loggedDuplicateRejection)
                {
                    loggedDuplicateRejection = true;
                    Debug.LogError(
                        "[Maverick/FDM] Refused a second load application within one physics step. "
                        + "Something other than MavSixDoFBody.FixedUpdate is driving load application.",
                        this
                    );
                }
                return false;
            }

            if (!debugLoadSet.IsFinite())
            {
                debugRejectedNonFiniteApplications++;
                if (!loggedNonFiniteRejection)
                {
                    loggedNonFiniteRejection = true;
                    Debug.LogError(
                        "[Maverick/FDM] Refused a non-finite load set (NaN/Infinity). Rigidbody state was left untouched.",
                        this
                    );
                }
                ClearUnityLoadDebug();
                return false;
            }

            string reason;
            if (!debugLoadSet.TryMarkApplied(out reason))
            {
                debugRejectedDuplicateApplications++;
                if (!loggedDuplicateRejection)
                {
                    loggedDuplicateRejection = true;
                    Debug.LogError("[Maverick/FDM] Load application refused: " + reason, this);
                }
                ClearUnityLoadDebug();
                return false;
            }

            // AppliedForceAeroBodyN is totalForceAeroBodyN, bit for bit, unless the environment owns
            // gravity through the load set - then it also carries that gravity, applied here once.
            debugUnityLocalForceN = MavFlightDynamicsMath.AeroBodyVectorToUnityLocal(
                debugLoadSet.AppliedForceAeroBodyN
            );
            debugUnityLocalTorqueNm = MavFlightDynamicsMath.AeroBodyMomentToUnityLocal(
                debugLoadSet.totalMomentAeroBodyNm
            );

            rb.AddRelativeForce(debugUnityLocalForceN, ForceMode.Force);
            rb.AddRelativeTorque(debugUnityLocalTorqueNm, ForceMode.Force);

            lastAppliedFixedTime = fixedTime;
            debugLoadApplications++;
            return true;
        }

        public static bool ShouldRejectDuplicateApplication(float lastAppliedFixedTime, float currentFixedTime)
        {
            if (float.IsNegativeInfinity(lastAppliedFixedTime))
                return false;

            return lastAppliedFixedTime == currentFixedTime;
        }

        public bool IsReadyForLiveFdm(out string reason)
        {
            Resolve();

            return EvaluateReadiness(
                rb != null,
                activeProfile != null && debugProfileValid,
                aerodynamicModel != null,
                controlSurfaceActuator != null,
                controlLaw != null,
                propulsionModel != null,
                out reason
            );
        }

        public static bool EvaluateReadiness(
            bool hasRigidbody,
            bool hasValidProfile,
            bool hasAerodynamicModel,
            bool hasControlSurfaceActuator,
            bool hasControlLaw,
            bool hasPropulsionModel,
            out string reason)
        {
            MavFlightDynamicsReadinessInputs inputs = new MavFlightDynamicsReadinessInputs();
            inputs.hasRigidbody = hasRigidbody;
            inputs.hasValidProfile = hasValidProfile;
            inputs.hasAerodynamicModel = hasAerodynamicModel;
            inputs.hasControlSurfaceActuator = hasControlSurfaceActuator;
            inputs.hasControlLaw = hasControlLaw;
            inputs.hasPropulsionModel = hasPropulsionModel;

            bool structural = MavFlightDynamicsReadiness.EvaluateStructural(inputs, out reason);
            if (structural)
                reason = "READY";

            return structural;
        }

        public bool ApplyConfiguredProfile(bool applyMassNow)
        {
            Resolve();

            if (profileProvider == null)
            {
                activeProfile = null;
                debugProfileValid = false;
                debugProfileStatus = "No flight-dynamics profile provider.";
                return false;
            }

            activeProfile = profileProvider.BuildProfile();
            if (activeProfile == null)
            {
                debugProfileValid = false;
                debugProfileStatus = "Profile provider returned null.";
                return false;
            }

            string reason;
            debugProfileValid = activeProfile.IsValid(out reason);
            debugProfileStatus = activeProfile.profileId + ": " + reason;
            if (!debugProfileValid)
                return false;

            massProperties = activeProfile.massProperties;

            if (aerodynamicModel != null)
                aerodynamicModel.referenceGeometry = activeProfile.referenceGeometry;

            if (applyMassNow)
                ApplyConfiguredMassProperties();

            return true;
        }

        public void ApplyConfiguredMassProperties()
        {
            Resolve();
            if (rb != null && massProperties != null)
                massProperties.ApplyTo(rb);
        }

        private void Resolve()
        {
            if (rb == null)
                rb = GetComponent<Rigidbody>();

            if (aerodynamicModel == null)
                aerodynamicModel = GetComponent<MavAerodynamicModelBase>();

            if (profileProvider == null)
                profileProvider = GetComponent<MavFlightDynamicsProfileProvider>();

            if (propulsionModel == null)
                propulsionModel = GetComponent<MavPropulsionModelBase>();

            if (controlLaw == null)
                controlLaw = GetComponent<MavFlightControlLawBase>();

            if (controlSurfaceActuator == null)
                controlSurfaceActuator = GetComponent<MavControlSurfaceActuatorBase>();

            if (pilotCommandSource == null)
                pilotCommandSource = GetComponent<MavPilotCommandSourceBase>();

            if (telemetry == null)
                telemetry = GetComponent<MavFlightDynamicsTelemetry>();
        }

        private void InitializePhysicsOwnership()
        {
            if (rb == null)
                return;

            if (autoApplyProfileConfiguration)
                ApplyConfiguredProfile(false);

            if (applyMassPropertiesOnEnable && massProperties != null)
                massProperties.ApplyTo(rb);

            bool zeroLinearDamping = zeroUnityDampingWhenEnabled;
            bool zeroAngularDamping = zeroUnityDampingWhenEnabled;
            bool useGravity = true;

            if (activeProfile != null && debugProfileValid)
            {
                zeroLinearDamping = activeProfile.zeroUnityLinearDamping;
                zeroAngularDamping = activeProfile.zeroUnityAngularDamping;
                useGravity = activeProfile.useGravity;
            }

            if (zeroLinearDamping)
                rb.linearDamping = 0f;
            if (zeroAngularDamping)
                rb.angularDamping = 0f;

            // The environment decides WHO applies gravity - Unity, or this body through the load
            // set - never both. Resolved here as well as in the step, because this can run from
            // OnEnable before any step has resolved it.
            debugEnvironment = ResolveEnvironment(transform.position.y);
            gravityHandedToLoadSetAtInitialization =
                useGravity && debugEnvironment.valid && debugEnvironment.OwnsGravityThroughLoadSet;
            if (gravityHandedToLoadSetAtInitialization)
                useGravity = false;

            rb.useGravity = useGravity;

            if (propulsionModel != null)
                propulsionModel.ResetEngineState(controlInput.throttle01);

            ownershipInitialized = true;
        }

        private void UpdateStateAndAtmosphere()
        {
            if (rb == null)
                return;

            float altitudeM = transform.position.y;
            debugEnvironment = ResolveEnvironment(altitudeM);
            debugAtmosphere = debugEnvironment.atmosphere;

            Vector3 worldVelocity = rb.linearVelocity;
            Vector3 unityLocalVelocity = transform.InverseTransformDirection(worldVelocity);
            Vector3 unityLocalAngularRate = transform.InverseTransformDirection(rb.angularVelocity);

            debugState = BuildFlightState(
                transform.position,
                worldVelocity,
                unityLocalVelocity,
                unityLocalAngularRate,
                transform.forward,
                transform.up,
                transform.right,
                debugAtmosphere
            );
        }

        /// <summary>
        /// The environment for a step at <paramref name="altitudeM"/>: the shared standard
        /// atmosphere, handed to the profile provider, which returns it unchanged unless it is a
        /// research configuration that explicitly opted into its own source environment.
        /// </summary>
        public MavFlightEnvironment ResolveEnvironment(float altitudeM)
        {
            MavAtmosphereSample standard = MavAtmosphereModel.Sample(altitudeM);
            return profileProvider != null
                ? profileProvider.ResolveEnvironment(this, standard, altitudeM)
                : MavFlightEnvironment.Standard(standard, altitudeM);
        }

        /// <summary>
        /// Adds gravity to the load set when the environment owns it, and enforces that exactly one
        /// party applies gravity. Returns false - and the step then applies nothing - when:
        ///   - the environment owns gravity but Unity's gravity is still on (it would be applied
        ///     twice), or
        ///   - gravity was handed to the load set at initialization and the environment no longer
        ///     owns it, while Unity's gravity is still off (it would not be applied at all).
        /// Shadow steps apply nothing anyway and leave Rigidbody.useGravity to the legacy owner, so
        /// only the load set is filled for observation there.
        /// </summary>
        private bool TryAddEnvironmentGravity(bool shadowComputeOnly)
        {
            if (!debugEnvironment.OwnsGravityThroughLoadSet)
            {
                if (!shadowComputeOnly && ownershipInitialized
                    && gravityHandedToLoadSetAtInitialization && !rb.useGravity)
                {
                    debugGravityStatus =
                        "REFUSED: gravity was handed to the load set at initialization, the environment "
                        + "no longer owns it, and Rigidbody.useGravity is off - no gravity would be applied";
                    LogGravityOwnershipRejection();
                    return false;
                }

                debugGravityStatus = rb.useGravity
                    ? "Unity project gravity (Rigidbody.useGravity); not part of the load set"
                    : "no gravity applied by Unity (Rigidbody.useGravity off); not part of the load set";
                return true;
            }

            if (activeProfile != null && debugProfileValid && !activeProfile.useGravity)
            {
                debugGravityStatus = "the profile disables gravity; none added";
                return true;
            }

            if (!shadowComputeOnly && rb.useGravity)
            {
                debugGravityStatus =
                    "REFUSED: the environment owns gravity through the load set but Rigidbody.useGravity "
                    + "is on - gravity would be applied twice";
                LogGravityOwnershipRejection();
                return false;
            }

            Vector3 gravityAeroBody = ComputeGravitationalForceAeroBody(
                transform.InverseTransformDirection(Vector3.down),
                rb.mass,
                debugEnvironment.loadSetGravityMps2);

            if (!debugLoadSet.AddGravitational(gravityAeroBody))
            {
                debugGravityStatus = "REFUSED: gravity was already added to this step's load set";
                return false;
            }

            // Built only when the value changes, so a research body does not allocate every step.
            if (cachedGravityStatus == null || cachedGravityStatusMps2 != debugEnvironment.loadSetGravityMps2)
            {
                cachedGravityStatusMps2 = debugEnvironment.loadSetGravityMps2;
                cachedGravityStatus = "environment gravity " + cachedGravityStatusMps2.ToString("F7")
                    + " m/s^2 through the load set, applied once; Rigidbody.useGravity off";
            }

            debugGravityStatus = cachedGravityStatus;
            return true;
        }

        private float cachedGravityStatusMps2;
        private string cachedGravityStatus;

        private void LogGravityOwnershipRejection()
        {
            if (loggedGravityOwnershipRejection)
                return;

            loggedGravityOwnershipRejection = true;
            Debug.LogError("[Maverick/FDM] Load application refused by the gravity-ownership guard: "
                + debugGravityStatus, this);
        }

        /// <summary>
        /// Weight in aero body axes: world down, carried into Unity local by the caller's transform,
        /// then across the single Unity-to-aero boundary, times m * g. A true vector, so the
        /// true-vector conversion applies.
        /// </summary>
        public static Vector3 ComputeGravitationalForceAeroBody(
            Vector3 unityLocalDownUnit, float massKg, float gravityMps2)
        {
            return MavFlightDynamicsMath.UnityLocalVectorToAeroBody(unityLocalDownUnit) * (massKg * gravityMps2);
        }

        /// <summary>
        /// Puts the Rigidbody in a given pose and motion - the one sanctioned way for anything but
        /// the physics itself to set the aircraft's state, so a research initializer never needs a
        /// Rigidbody write of its own.
        ///
        /// INITIALIZATION ONLY. Refused while the body is armed, while it is only shadowing, and
        /// while an ownership gate has not granted the replacement stack physics, so it can never
        /// become a per-step state override. Nothing is applied unless every input is finite and
        /// the rotation is a unit quaternion.
        /// </summary>
        public bool TryApplyInitialKinematicState(
            Vector3 worldPositionM,
            Quaternion worldRotation,
            Vector3 worldVelocityMps,
            Vector3 worldAngularVelocityRadSec,
            out string reason)
        {
            Resolve();

            if (rb == null)
                reason = "no Rigidbody";
            else if (simulationEnabled)
                reason = "the body is armed; an initial state is set only before arming";
            else if (IsShadowComputeOnly())
                reason = "the body is shadowing a legacy owner, which owns the Rigidbody";
            else if (!ReplacementOwnershipGranted())
                reason = "the ownership gate has not granted the replacement stack physics";
            else if (!IsFiniteVector(worldPositionM) || !IsFiniteVector(worldVelocityMps)
                     || !IsFiniteVector(worldAngularVelocityRadSec)
                     || !IsFiniteQuaternion(worldRotation))
                reason = "a non-finite position, rotation, velocity or angular velocity";
            else if (Mathf.Abs(Mathf.Sqrt(worldRotation.x * worldRotation.x + worldRotation.y * worldRotation.y
                         + worldRotation.z * worldRotation.z + worldRotation.w * worldRotation.w) - 1f) > 1e-4f)
                reason = "the rotation is not a unit quaternion";
            else
                reason = null;

            if (reason != null)
            {
                reason = "initial state refused: " + reason;
                debugInitialStateStatus = reason;
                return false;
            }

            transform.SetPositionAndRotation(worldPositionM, worldRotation);
            rb.position = worldPositionM;
            rb.rotation = worldRotation;
            rb.linearVelocity = worldVelocityMps;
            rb.angularVelocity = worldAngularVelocityRadSec;

            debugInitialStateApplications++;
            reason = "initial state applied (not armed; no load applied)";
            debugInitialStateStatus = reason;
            return true;
        }

        private static bool IsFiniteVector(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsInfinity(v.x)
                && !float.IsNaN(v.y) && !float.IsInfinity(v.y)
                && !float.IsNaN(v.z) && !float.IsInfinity(v.z);
        }

        private static bool IsFiniteQuaternion(Quaternion q)
        {
            return !float.IsNaN(q.x) && !float.IsInfinity(q.x)
                && !float.IsNaN(q.y) && !float.IsInfinity(q.y)
                && !float.IsNaN(q.z) && !float.IsInfinity(q.z)
                && !float.IsNaN(q.w) && !float.IsInfinity(q.w);
        }

        public static MavFlightState BuildFlightState(
            Vector3 worldPositionM,
            Vector3 worldVelocityMps,
            Vector3 unityLocalVelocityMps,
            Vector3 unityLocalAngularRateRadSec,
            Vector3 forwardWorld,
            Vector3 upWorld,
            Vector3 rightWorld,
            MavAtmosphereSample atmosphere)
        {
            Vector3 aeroBodyVelocity =
                MavFlightDynamicsMath.UnityLocalVectorToAeroBody(unityLocalVelocityMps);
            Vector3 aeroBodyRates =
                MavFlightDynamicsMath.UnityLocalAngularRateToAeroBody(unityLocalAngularRateRadSec);

            float tas = worldVelocityMps.magnitude;
            float speedOfSound = Mathf.Max(1f, atmosphere.speedOfSoundMps);
            float q = 0.5f * atmosphere.densityKgM3 * tas * tas;

            MavFlightState state = new MavFlightState();
            state.worldPositionM = worldPositionM;
            state.worldVelocityMps = worldVelocityMps;
            state.aeroBodyVelocityMps = aeroBodyVelocity;
            state.aeroBodyRatesRadSec = aeroBodyRates;
            state.trueAirspeedMps = tas;
            state.mach = tas / speedOfSound;
            state.dynamicPressurePa = q;
            state.alphaRad = MavFlightDynamicsMath.ComputeAlphaRad(aeroBodyVelocity);
            state.betaRad = MavFlightDynamicsMath.ComputeBetaRad(aeroBodyVelocity);
            state.attitude = MavAttitudeMath.FromWorldBasis(
                forwardWorld, upWorld, rightWorld, worldVelocityMps);
            state.specificForceAeroBodyG = Vector3.zero;
            state.specificForceValid = false;
            return state;
        }

        private void UpdateProfileDebug()
        {
            if (activeProfile == null || !debugProfileValid)
            {
                debugInsideProfileEnvelope = false;
                return;
            }

            debugInsideProfileEnvelope = activeProfile.envelope.Contains(debugState);
        }

        private void UpdateReadinessDebug(bool shadowComputeOnly)
        {
            // Readiness discovery walks component bindings and legacy ownership state. That is useful
            // for safety/diagnostics but needlessly expensive at physics rate while Shadow is only
            // observing. Sample it every ten shadow steps (~5 Hz at the default 50 Hz fixed step).
            // Live/non-shadow retains the original every-step behavior.
            if (shadowComputeOnly && readinessEvaluatedOnce)
            {
                shadowReadinessRefreshCountdown--;
                if (shadowReadinessRefreshCountdown > 0)
                    return;
            }

            shadowReadinessRefreshCountdown = shadowComputeOnly
                ? ShadowReadinessRefreshIntervalSteps
                : 0;

            debugReadinessInputs = BuildReadinessInputs();

            int mask = debugReadinessInputs.ToBitmask();
            if (mask == lastReadinessMask && readinessEvaluatedOnce)
                return;

            lastReadinessMask = mask;
            readinessEvaluatedOnce = true;
            debugReadiness = MavFlightDynamicsReadiness.Evaluate(debugReadinessInputs);
            debugReadyForLiveFdm = debugReadiness.structurallyPrepared;
            debugReadinessReason = debugReadiness.structurallyPrepared
                ? debugReadiness.operationalReason
                : debugReadiness.structuralReason;
        }

        public MavFlightDynamicsReadinessInputs BuildReadinessInputs()
        {
            return MavFlightDynamicsReadiness.BuildInputs(CapturePipelineSnapshot());
        }

        public MavPipelineSnapshot CapturePipelineSnapshot()
        {
            MavPipelineSnapshot snapshot = new MavPipelineSnapshot();

            snapshot.body = this;
            snapshot.hasRigidbody = rb != null;
            snapshot.hasValidProfile = activeProfile != null && debugProfileValid;
            snapshot.aerodynamicModel = aerodynamicModel != null ? aerodynamicModel : null;
            snapshot.propulsionModel = propulsionModel != null ? propulsionModel : null;

            snapshot.aerodynamicGeometryMatchesProfile =
                aerodynamicModel != null
                && activeProfile != null
                && debugProfileValid
                && GeometryMatches(aerodynamicModel.referenceGeometry, activeProfile.referenceGeometry);

            snapshot.controlLaw = controlLaw != null ? controlLaw : null;
            snapshot.controlLawEnabled = controlLaw != null && controlLaw.isActiveAndEnabled;
            snapshot.controlLawDrivesActuatorEachStep =
                controlLaw != null && controlLaw.driveActuatorInFixedUpdate;
            snapshot.controlLawActuator =
                controlLaw != null && controlLaw.actuator != null ? controlLaw.actuator : null;
            snapshot.controlLawBody =
                controlLaw != null && controlLaw.sixDoFBody != null ? controlLaw.sixDoFBody : null;
            snapshot.controlLawCommandSource =
                controlLaw != null && controlLaw.commandSource != null ? controlLaw.commandSource : null;
            snapshot.observedSourceSignalThisStep =
                controlLaw != null
                && controlLaw.debugCommandResolution
                    == MavFlightControlLawBase.MavCommandResolution.SourceSignal;
            snapshot.enabledControlLawCount = CountEnabledControlLaws();

            snapshot.actuator = controlSurfaceActuator != null ? controlSurfaceActuator : null;
            snapshot.actuatorEnabled =
                controlSurfaceActuator != null && controlSurfaceActuator.isActiveAndEnabled;
            snapshot.actuatorBoundBody =
                controlSurfaceActuator != null && controlSurfaceActuator.BoundBody != null
                    ? controlSurfaceActuator.BoundBody
                    : null;

            MavPilotCommandSourceBase bodySource = ResolveCommandSource();
            snapshot.bodyCommandSource = bodySource != null ? bodySource : null;
            snapshot.commandSourceEnabled = bodySource != null && bodySource.isActiveAndEnabled;
            snapshot.commandSourceDeclaresOperational =
                bodySource != null && bodySource.IsOperationalCommandSource;

            snapshot.propulsionAcceptableForLiveFlight =
                propulsionModel != null
                && (propulsionModel.IsAcceptableForLiveFlight || acceptNonAuthoritativePropulsion);

            snapshot.angularDynamicsAcceptable = AngularDynamicsAcceptable;

            snapshot.legacyOwnerActive = HasLegacyPhysicsOwnerConflict();
            debugLegacyPhysicsOwner = cachedLegacyOwnerName;

            return snapshot;
        }

        public int CountEnabledControlLaws()
        {
            behaviourScratch.Clear();
            GetComponents(behaviourScratch);

            int count = 0;
            for (int i = 0; i < behaviourScratch.Count; i++)
            {
                MavFlightControlLawBase law = behaviourScratch[i] as MavFlightControlLawBase;
                if (law != null && law.enabled)
                    count++;
            }

            return count;
        }

        private bool HasLegacyPhysicsOwnerConflict()
        {
            legacyOwnershipScanCountdown--;

            if (!ShouldRescanLegacyOwnership(simulationEnabled, legacyOwnershipScanCountdown))
                return cachedLegacyOwnershipConflict;

            legacyOwnershipScanCountdown = LegacyOwnershipScanIntervalSteps;
            RefreshLegacyPhysicsOwner();
            return cachedLegacyOwnershipConflict;
        }

        public static bool ShouldRescanLegacyOwnership(bool loadApplicationArmed, int scanCountdown)
        {
            if (loadApplicationArmed)
                return true;

            return scanCountdown <= 0;
        }

        public void NotifyOwnershipChanged()
        {
            RefreshLegacyPhysicsOwner();
            legacyOwnershipScanCountdown = 0;
            shadowReadinessRefreshCountdown = 0;
            readinessEvaluatedOnce = false;
            lastReadinessMask = -1;
        }

        public void RefreshLegacyPhysicsOwner()
        {
            string offender;
            cachedLegacyOwnershipConflict = TryFindLegacyPhysicsOwner(out offender);
            cachedLegacyOwnerName = cachedLegacyOwnershipConflict ? offender : "none";
        }

        public MavFlightDynamicsReadinessReport EvaluateReadinessReport()
        {
            Resolve();
            if (autoApplyProfileConfiguration && activeProfile == null)
                ApplyConfiguredProfile(false);

            RefreshLegacyPhysicsOwner();
            legacyOwnershipScanCountdown = LegacyOwnershipScanIntervalSteps;
            shadowReadinessRefreshCountdown = 0;

            debugReadinessInputs = BuildReadinessInputs();
            debugReadiness = MavFlightDynamicsReadiness.Evaluate(debugReadinessInputs);

            lastReadinessMask = debugReadinessInputs.ToBitmask();
            readinessEvaluatedOnce = true;
            debugReadyForLiveFdm = debugReadiness.structurallyPrepared;
            debugReadinessReason = debugReadiness.structurallyPrepared
                ? debugReadiness.operationalReason
                : debugReadiness.structuralReason;

            return debugReadiness;
        }

        public bool IsOperationallyLiveReady(out string reason)
        {
            MavFlightDynamicsReadinessReport report = EvaluateReadinessReport();
            reason = report.operationallyLiveReady ? report.operationalReason : report.summary;
            return report.operationallyLiveReady;
        }

        private bool IsLoadApplicationPermitted()
        {
            if (!requireOperationalReadinessForLoadApplication)
                return true;

            if (debugReadiness.operationallyLiveReady)
                return true;

            if (debugReadiness.structurallyPrepared && allowStructuralOnlyLoadApplication)
            {
                if (!loggedStructuralOnlyOverride)
                {
                    loggedStructuralOnlyOverride = true;
                    Debug.LogWarning(
                        "[Maverick/FDM] Applying loads at STRUCTURALLY_PREPARED because "
                        + "allowStructuralOnlyLoadApplication is set. Operational readiness is not met: "
                        + debugReadiness.operationalReason,
                        this
                    );
                }
                return true;
            }

            debugRejectedNotLiveReadyApplications++;
            if (!loggedNotLiveReadyRejection)
            {
                loggedNotLiveReadyRejection = true;
                Debug.LogError(
                    "[Maverick/FDM] simulationEnabled is set but the stack is not operationally "
                    + "live-ready, so no loads were applied. " + debugReadiness.summary,
                    this
                );
            }
            return false;
        }

        /// <summary>
        /// Computes -w x (I w) for this step and adds it to the load set.
        ///
        /// The rate comes from <c>debugState.aeroBodyRatesRadSec</c>, which the state builder already
        /// produced by taking Rigidbody.angularVelocity (WORLD), converting it to Unity local through
        /// the transform, and then to aero body axes. That is the single frame boundary; this method
        /// adds none of its own, and the resulting moment is summed in aero body axes with the other
        /// moments and crosses back to Unity exactly once in TryApplyLoadSet.
        ///
        /// Fails closed and says why. A step with no valid tensor contributes no correction rather
        /// than a guess, and the reason is on the component for anyone reading the inspector.
        /// </summary>
        private void ApplyGyroscopicCompensation()
        {
            debugGyroscopicApplied = false;

            if (!applyBackendGyroscopicCompensation)
            {
                debugGyroscopicStatus =
                    "disabled: the backend's own angular integration is being used unmodified, which "
                    + "omits w x (I w) on the measured path";
                return;
            }

            if (rb == null)
            {
                debugGyroscopicStatus = "no Rigidbody";
                return;
            }

            if (!TryResolveAeroBodyInertia())
            {
                debugGyroscopicStatus =
                    "the Rigidbody inertia tensor could not be resolved into aero body axes, so no "
                    + "correction was applied";
                return;
            }

            Vector3 moment;
            if (!MavGyroscopicMoment.TryCompute(
                    cachedAeroBodyInertia, debugState.aeroBodyRatesRadSec, out moment))
            {
                debugGyroscopicStatus = "non-finite angular rate or tensor: correction refused";
                return;
            }

            if (!debugLoadSet.AddInertialCorrection(moment))
            {
                debugGyroscopicStatus = "refused: an inertial correction was already added this step";
                return;
            }

            debugGyroscopicApplied = true;
            debugGyroscopicStatus = "applied";
        }

        /// <summary>
        /// Rebuilds the aero-body inertia matrix only when the Rigidbody's tensor actually changes.
        ///
        /// Mass properties are a spawn-time configuration and do not move during flight, so
        /// recomputing a reconstruction and a congruence every physics step would be work with a
        /// constant answer. The cache is keyed on the values themselves rather than on a dirty flag,
        /// so anything that changes them - including code this class does not know about - is picked
        /// up on the next step instead of being missed.
        /// </summary>
        private bool TryResolveAeroBodyInertia()
        {
            Vector3 principal = rb.inertiaTensor;
            Quaternion rotation = rb.inertiaTensorRotation;

            // Compared component by component, deliberately. Unity's Vector3 and Quaternion equality
            // operators are APPROXIMATE - Quaternion == is a dot-product test with a tolerance - and a
            // cache key wants exact identity, not "close enough". Writing it out also keeps this file
            // free of an operator the offline harness stub does not define.
            if (inertiaCacheValid
                && principal.x == cachedPrincipalMoments.x
                && principal.y == cachedPrincipalMoments.y
                && principal.z == cachedPrincipalMoments.z
                && rotation.x == cachedPrincipalRotation.x
                && rotation.y == cachedPrincipalRotation.y
                && rotation.z == cachedPrincipalRotation.z
                && rotation.w == cachedPrincipalRotation.w)
                return true;

            if (!MavGyroscopicMoment.TryAeroBodyInertiaFromRigidbody(
                    principal, rotation, out cachedAeroBodyInertia))
            {
                inertiaCacheValid = false;
                return false;
            }

            cachedPrincipalMoments = principal;
            cachedPrincipalRotation = rotation;
            inertiaCacheValid = true;
            return true;
        }

        private MavInertiaMatrix cachedAeroBodyInertia;
        private Vector3 cachedPrincipalMoments;
        private Quaternion cachedPrincipalRotation;
        private bool inertiaCacheValid;

        private void PublishSpecificForce()
        {
            float massKg = rb != null
                ? rb.mass
                : (massProperties != null ? massProperties.massKg : 0f);

            debugState = PublishSpecificForce(debugState, debugLoadSet, massKg);
        }

        public static MavFlightState PublishSpecificForce(
            MavFlightState state,
            MavFlightDynamicsLoadSet loadSet,
            float massKg)
        {
            if (!loadSet.IsFinite() || massKg <= 0f)
            {
                state.specificForceAeroBodyG = Vector3.zero;
                state.specificForceValid = false;
                return state;
            }

            state.specificForceAeroBodyG = ComputeSpecificForceG(loadSet.totalForceAeroBodyN, massKg);
            state.specificForceValid = true;
            return state;
        }

        public static Vector3 ComputeSpecificForceG(Vector3 totalForceAeroBodyN, float massKg)
        {
            if (massKg <= 0f)
                return Vector3.zero;

            float scale = 1f / (massKg * MavControlLawProtections.StandardGravityMps2);
            return totalForceAeroBodyN * scale;
        }

        public static bool IsLegacyOwnershipConflict(
            string componentTypeName,
            bool componentEnabled,
            string[] denyList)
        {
            if (!componentEnabled || denyList == null || string.IsNullOrEmpty(componentTypeName))
                return false;

            for (int i = 0; i < denyList.Length; i++)
            {
                if (string.Equals(componentTypeName, denyList[i], System.StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        public bool TryFindLegacyPhysicsOwner(out string offenderName)
        {
            offenderName = "none";
            if (conflictingLegacyPhysicsComponents == null || conflictingLegacyPhysicsComponents.Length == 0)
                return false;

            behaviourScratch.Clear();
            GetComponents(behaviourScratch);

            for (int i = 0; i < behaviourScratch.Count; i++)
            {
                MonoBehaviour behaviour = behaviourScratch[i];
                if (behaviour == null || !behaviour.enabled)
                    continue;

                string typeName = behaviour.GetType().Name;
                if (IsLegacyOwnershipConflict(typeName, behaviour.enabled, conflictingLegacyPhysicsComponents))
                {
                    offenderName = typeName;
                    return true;
                }
            }

            return false;
        }

        private MavPilotCommandSourceBase ResolveCommandSource()
        {
            if (pilotCommandSource == null)
                pilotCommandSource = GetComponent<MavPilotCommandSourceBase>();

            return pilotCommandSource;
        }

        public static bool IdentityMatches(object expected, object actual)
        {
            if (expected == null || actual == null)
                return false;

            return ReferenceEquals(expected, actual);
        }

        private static bool GeometryMatches(MavAeroReferenceGeometry a, MavAeroReferenceGeometry b)
        {
            const float relativeTolerance = 1e-4f;
            return NearlyEqual(a.wingAreaM2, b.wingAreaM2, relativeTolerance)
                && NearlyEqual(a.wingSpanM, b.wingSpanM, relativeTolerance)
                && NearlyEqual(a.meanAerodynamicChordM, b.meanAerodynamicChordM, relativeTolerance);
        }

        private static bool NearlyEqual(float a, float b, float relativeTolerance)
        {
            float scale = Mathf.Max(1f, Mathf.Max(Mathf.Abs(a), Mathf.Abs(b)));
            return Mathf.Abs(a - b) <= relativeTolerance * scale;
        }

        private void PublishTelemetry(bool loadsApplied)
        {
            if (telemetry == null)
                return;

            MavFlightDynamicsTelemetrySample sample = new MavFlightDynamicsTelemetrySample();
            sample.timeSeconds = Time.fixedTime;
            // A research source-density sample is labelled with the altitude its density belongs
            // to, not where the body is; telemetry reports where the body is.
            sample.altitudeM = debugEnvironment.OverridesDensity
                ? debugEnvironment.geometricAltitudeM
                : debugAtmosphere.altitudeM;
            sample.trueAirspeedMps = debugState.trueAirspeedMps;
            sample.mach = debugState.mach;
            sample.dynamicPressurePa = debugState.dynamicPressurePa;
            sample.alphaDeg = debugState.AlphaDeg;
            sample.betaDeg = debugState.BetaDeg;
            sample.loadFactorNz = debugState.specificForceValid ? debugState.LoadFactorNz : 0f;

            sample.rollRateDegSec = debugState.aeroBodyRatesRadSec.x * Mathf.Rad2Deg;
            sample.pitchRateDegSec = debugState.aeroBodyRatesRadSec.y * Mathf.Rad2Deg;
            sample.yawRateDegSec = debugState.aeroBodyRatesRadSec.z * Mathf.Rad2Deg;

            sample.commandedSurfaces = controlLaw != null ? controlLaw.debugLastOutput : controlInput;
            sample.actualSurfaces = controlSurfaceActuator != null
                ? controlSurfaceActuator.ActualSurfaceState
                : controlInput;

            sample.coefficients = debugCoefficients;
            sample.aeroForceAeroBodyN = debugLoadSet.aerodynamic.forceAeroBodyN;
            sample.aeroMomentAeroBodyNm = debugLoadSet.aerodynamic.momentAeroBodyNm;
            sample.propulsionForceAeroBodyN = debugLoadSet.propulsive.forceAeroBodyN;
            sample.propulsionMomentAeroBodyNm = debugLoadSet.propulsive.momentAeroBodyNm;
            sample.totalForceAeroBodyN = debugLoadSet.totalForceAeroBodyN;
            sample.totalMomentAeroBodyNm = debugLoadSet.totalMomentAeroBodyNm;

            sample.profileValid = debugProfileValid;
            sample.insideEnvelope = debugInsideProfileEnvelope;
            sample.loadsApplied = loadsApplied;
            sample.propulsionDataAuthoritative =
                propulsionModel != null && propulsionModel.HasAuthoritativeData;
            sample.aerodynamicContributions = debugLoadSet.aerodynamicContributions;
            sample.propulsiveContributions = debugLoadSet.propulsiveContributions;
            sample.readinessLevel = (int)debugReadiness.level;

            telemetry.Capture(sample);
        }

        private void ClearLoadDebug()
        {
            debugCoefficients = MavAeroCoefficients.Zero;
            debugLoads = MavAerodynamicLoads.Zero;
            debugState.specificForceAeroBodyG = Vector3.zero;
            debugState.specificForceValid = false;

            // The moment split is cleared with everything else, so a step that applied nothing cannot
            // leave last step's correction on display and read as though it had.
            debugExternalMomentAeroBodyNm = Vector3.zero;
            debugGyroscopicMomentAeroBodyNm = Vector3.zero;
            debugFinalMomentAeroBodyNm = Vector3.zero;
            debugGyroscopicApplied = false;

            ClearUnityLoadDebug();
        }

        private void ClearUnityLoadDebug()
        {
            debugUnityLocalForceN = Vector3.zero;
            debugUnityLocalTorqueNm = Vector3.zero;
        }
    }
}
