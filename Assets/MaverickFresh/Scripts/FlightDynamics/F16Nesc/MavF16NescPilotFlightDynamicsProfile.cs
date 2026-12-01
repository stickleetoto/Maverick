using UnityEngine;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>
    /// Physical profile of the NESC-configuration pilot-controlled F-16
    /// (<see cref="MavF16NescPilotIdentity.ConfigurationId"/>).
    ///
    /// Geometry, mass and inertia are the NESC files' (<see cref="MavF16NescMassReference"/>); surface limits
    /// are the NESC check-case mixer's; the envelope is the tables' alpha/beta range and the Mach 0.6 limit.
    /// The rig's local origin is the centre of mass (25 % MAC) by construction.
    ///
    /// ENVIRONMENT, MANDATORY: density from the shared standard atmosphere at the body's altitude, and
    /// standard gravity g0 = 9.80665 m/s^2 carried once through the load set (Rigidbody.useGravity off) -
    /// the same constants the trim solver uses, so the spawn trim is the live aircraft's trim. Granted only
    /// when <see cref="MavF16NescPilotAuthority"/> grants the body; a refusal makes the body apply nothing,
    /// never a fallback.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MavF16NescPilotFlightDynamicsProfile : MavFlightDynamicsProfileProvider
    {
        public const string EnvironmentStatus =
            "NESC F-16 PILOT ENVIRONMENT (" + MavF16NescPilotIdentity.ConfigurationId
            + "): standard atmosphere at the body's altitude; standard gravity 9.80665 m/s^2 through the load set, "
            + "Rigidbody.useGravity off";

        [Header("Unity Asset Mapping")]
        [Tooltip("The rig's local origin is the CG (25 % MAC). Visual meshes are offset as children, never the physics origin.")]
        public Vector3 centerOfMassLocalM = Vector3.zero;

        [Header("Debug")]
        public MavFlightDynamicsProfile debugBuiltProfile;
        public string debugProfileStatus = "not built";
        public string debugEnvironmentStatus = "not resolved";

        public override MavFlightEnvironment ResolveEnvironment(
            MavSixDoFBody body, MavAtmosphereSample standardAtmosphere, float geometricAltitudeM)
        {
            MavFlightEnvironment environment = Resolve(this, body, standardAtmosphere, geometricAltitudeM);
            debugEnvironmentStatus = environment.status;
            return environment;
        }

        public static MavFlightEnvironment Resolve(
            MavF16NescPilotFlightDynamicsProfile profile,
            MavSixDoFBody body,
            MavAtmosphereSample standardAtmosphere,
            float geometricAltitudeM)
        {
            if (profile == null || body == null || !ReferenceEquals(body.profileProvider, profile))
            {
                return MavFlightEnvironment.Refused(standardAtmosphere, geometricAltitudeM, null,
                    "NESC F-16 environment requested by a profile that is not this body's provider");
            }

            string reason;
            if (!MavF16NescPilotAuthority.TryGrant(body, out reason))
            {
                return MavFlightEnvironment.Refused(standardAtmosphere, geometricAltitudeM,
                    body.activeProfile != null ? body.activeProfile.profileId : null, reason);
            }

            return new MavFlightEnvironment
            {
                valid = true,
                geometricAltitudeM = geometricAltitudeM,
                configurationId = MavF16NescPilotIdentity.ConfigurationId,
                atmosphere = standardAtmosphere,
                densitySource = MavDensitySource.StandardAtmosphere,
                // The only Core label for "gravity carried by the load set"; here it carries standard g0.
                gravitySource = MavGravitySource.ResearchSourceGravityThroughLoadSet,
                loadSetGravityMps2 = MavFlightPhysicsOwnership.F16NescLoadSetGravityMps2,
                status = EnvironmentStatus
            };
        }

        public override MavFlightDynamicsProfile BuildProfile()
        {
            MavFlightDynamicsProfile profile = new MavFlightDynamicsProfile();
            profile.profileId = MavF16NescPilotIdentity.ConfigurationId;
            profile.displayName = MavF16NescPilotIdentity.DisplayName;
            profile.description = "Physics: " + MavF16NescPilotIdentity.UnderlyingPhysics + ". Control: "
                + MavF16NescPilotIdentity.PilotControlLayer + ". " + MavF16NescPilotIdentity.NotClaimed + ".";

            profile.referenceGeometry = MavF16NescMassReference.CreateReferenceGeometry();
            profile.massProperties = MavF16NescMassReference.CreateUnityMassProperties(centerOfMassLocalM);
            profile.envelope = new MavFlightDynamicsEnvelope
            {
                alphaMinDeg = (float)MavF16NescTables.Alpha1Deg[0],
                alphaMaxDeg = (float)MavF16NescTables.Alpha1Deg[MavF16NescTables.Alpha1Deg.Length - 1],
                betaMinDeg = (float)MavF16NescTables.Beta2Deg[0],
                betaMaxDeg = (float)MavF16NescTables.Beta2Deg[MavF16NescTables.Beta2Deg.Length - 1],
                minMach = 0f,
                maxMach = MavF16NescPilotIdentity.ModelMachLimit
            };
            profile.controlSurfaceLimits = MavF16NescTrimReference.NescSurfaceLimits();

            // One total-aircraft thrust force through the CG; no engine-installation geometry is claimed.
            profile.propulsionInstallationId = "unspecified";
            profile.declaredEngineCount = 0;

            profile.useGravity = true;
            profile.zeroUnityLinearDamping = true;
            profile.zeroUnityAngularDamping = true;

            string reason;
            bool valid = profile.IsValid(out reason);
            debugProfileStatus = (valid ? "VALID: " : "INVALID: ") + reason;
            debugBuiltProfile = profile;
            return profile;
        }
    }
}
