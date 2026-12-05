using System;
using MaverickFresh.FlightDynamics.F16;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>
    /// The gate the NESC pilot F-16's runtime elements consult before acting on a body: its environment and
    /// its ownership grant. Grants exactly <see cref="MavF16NescPilotIdentity.ConfigurationId"/>, ordinally,
    /// and only when the body really flies the NESC pilot profile (its provider, on the same GameObject,
    /// built valid with that id). Granting is not arming.
    /// </summary>
    public static class MavF16NescPilotAuthority
    {
        public const string RequiredConfigurationId = MavF16NescPilotIdentity.ConfigurationId;
        public const string GrantedReason = "NESC F-16 pilot authority granted: " + RequiredConfigurationId;

        public static bool TryGrant(string configurationId, out string reason)
        {
            if (configurationId == null)
            {
                reason = "NESC F-16 pilot runtime refused: no configuration id";
                return false;
            }

            if (!string.Equals(configurationId, RequiredConfigurationId, StringComparison.Ordinal))
            {
                reason = "NESC F-16 pilot runtime refused: '" + configurationId + "' is not "
                    + RequiredConfigurationId + " (exact, ordinal match required)";
                return false;
            }

            reason = GrantedReason;
            return true;
        }

        public static bool TryGrant(MavSixDoFBody body, out string reason)
        {
            if (body == null)
            {
                reason = "NESC F-16 pilot runtime refused: no six-DoF body";
                return false;
            }

            MavF16NescPilotFlightDynamicsProfile pilot = body.profileProvider as MavF16NescPilotFlightDynamicsProfile;
            if (pilot == null)
            {
                reason = "NESC F-16 pilot runtime refused: the body's profile provider is "
                    + (body.profileProvider == null ? "missing" : body.profileProvider.GetType().Name)
                    + ", not the NESC pilot profile";
                return false;
            }

            if (pilot.gameObject != body.gameObject)
            {
                reason = "NESC F-16 pilot runtime refused: the NESC pilot profile is not on the body's GameObject";
                return false;
            }

            if (body.activeProfile == null || !body.debugProfileValid)
            {
                reason = "NESC F-16 pilot runtime refused: the body has no valid built profile";
                return false;
            }

            return TryGrant(body.activeProfile.profileId, out reason);
        }
    }

    /// <summary>
    /// The aircraft-layer half of the NESC pilot F-16 owner (<see cref="MavFlightPhysicsOwner.F16NescPilotControlled"/>).
    /// The Core authority checks the id, the governed body, the environment and that nothing else is armed; this
    /// adds what only the aircraft layer can check: the stack is exactly NESC aero + NESC thrust + the F-16 actuator
    /// + the one NESC pilot law, with nothing of the frozen Morelli/TP-1538 F-16 or the gameplay auto-setup mixed in.
    ///
    /// Mach is deliberately NOT a grant condition: a fault in flight would leave the aircraft with no physics.
    /// The Mach limit is protected by the pilot law's governor and reported, not enforced by withdrawing physics.
    /// </summary>
    public sealed class MavF16NescPilotOwnershipGrant : IMavResearchOwnershipGrant
    {
        public static readonly MavF16NescPilotOwnershipGrant Instance = new MavF16NescPilotOwnershipGrant();

        public string ResearchConfigurationId
        {
            get { return MavF16NescPilotIdentity.ConfigurationId; }
        }

        /// <summary>
        /// The body's aerodynamics are the NESC F-16 model on this aircraft: the NESC model itself, or the game's wrapper
        /// (<see cref="MavF16NescGameAeroModel"/>), which is that same NESC model plus provisional increments above Mach 0.6
        /// and is accepted only when the NESC model it wraps sits on the same aircraft.
        /// </summary>
        public static bool IsNescAerodynamics(MavSixDoFBody body)
        {
            if (body == null || body.aerodynamicModel == null || body.aerodynamicModel.gameObject != body.gameObject)
                return false;
            if (body.aerodynamicModel is MavF16NescAeroModel)
                return true;
            MavF16NescGameAeroModel game = body.aerodynamicModel as MavF16NescGameAeroModel;
            return game != null && game.nesc != null && game.nesc.gameObject == body.gameObject;
        }

        public bool TryGrantResearchOwnership(MavSixDoFBody body, out string reason)
        {
            if (!MavF16NescPilotAuthority.TryGrant(body, out reason))
                return false;

            if (!IsNescAerodynamics(body))
            {
                reason = "the aerodynamic model is not the NESC F-16 model on the aircraft";
                return false;
            }

            if (body.GetComponent<MavF16AeroModel>() != null)
            {
                reason = "the frozen Morelli F-16 aerodynamic model is on the aircraft; exactly one aerodynamic model may exist";
                return false;
            }

            if (!(body.propulsionModel is MavF16NescThrustModel) || body.propulsionModel.gameObject != body.gameObject)
            {
                reason = "the propulsion model is not the NESC F-16 thrust on the aircraft";
                return false;
            }

            if (body.GetComponent<MavF16PropulsionSystem>() != null || body.GetComponent<MavF16Tp1538ThrustDeck>() != null
                || body.GetComponent<MavF16EnginePowerModel>() != null)
            {
                reason = "a frozen F-16 propulsion component (TP-1538 / Garza-Morelli) is on the aircraft; exactly one thrust may exist";
                return false;
            }

            if (!(body.controlSurfaceActuator is MavF16ControlActuator) || body.controlSurfaceActuator.gameObject != body.gameObject)
            {
                reason = "no F-16 control actuator on the aircraft owns the surfaces";
                return false;
            }

            MavF16NescPilotControlLaw law = body.controlLaw as MavF16NescPilotControlLaw;
            if (law == null || !law.enabled || law.gameObject != body.gameObject)
            {
                reason = "the bound control law is not the enabled NESC pilot control law on the aircraft";
                return false;
            }

            MavFlightControlLawBase[] laws = body.GetComponents<MavFlightControlLawBase>();
            for (int i = 0; i < laws.Length; i++)
            {
                if (laws[i] != null && laws[i] != law && laws[i].enabled)
                {
                    reason = "a second enabled control law (" + laws[i].GetType().Name + ") is on the aircraft; exactly one may request surfaces";
                    return false;
                }
            }

            if (body.GetComponent<MavF16SelectionAutoSetup>() != null || body.GetComponent<MavF16SelectionBinding>() != null
                || body.GetComponent<MavF16ReferencePhysicsRoot>() != null
                || body.GetComponent<MavF16ReferenceConfigurator>() != null)
            {
                reason = "a gameplay auto-setup or frozen F-16 reference component is on the aircraft";
                return false;
            }

            if (!body.applyBackendGyroscopicCompensation)
            {
                reason = "backend gyroscopic compensation is off; the body would integrate rotation without omega x I omega";
                return false;
            }

            MavFlightEnvironment environment = body.ResolveEnvironment(body.transform.position.y);
            if (!environment.valid || environment.densitySource != MavDensitySource.StandardAtmosphere
                || !environment.OwnsGravityThroughLoadSet
                || environment.loadSetGravityMps2 != MavFlightPhysicsOwnership.F16NescLoadSetGravityMps2)
            {
                reason = "standard-atmosphere density AND standard gravity through the load set are mandatory: " + environment.status;
                return false;
            }

            reason = "NESC F-16 pilot ownership granted: " + MavF16NescPilotIdentity.ConfigurationId
                + ", NESC aero + NESC thrust + Maverick pilot law, standard environment";
            return true;
        }
    }
}
