using UnityEngine;
using MaverickFresh.Combat.Targeting;
using MaverickFresh.FlightDynamics;
using MaverickFresh.FlightDynamics.F16Nesc;

namespace MaverickFresh
{
    /// <summary>
    /// The NESC F-16's game session in <c>Mav_InGame</c>: centres the mouse aim once the aircraft has started, reports the
    /// start status (a refused start arms nothing and is shown in red), ends the sortie on a crash (the landing gear's
    /// crash detection, a structural failure, being shot down, or - without a gear model - the old 2 m floor) by freezing
    /// the game, and restarts: R where the last sortie started, F9 on the runway, F10 in the air. Stopped on the runway
    /// for a few seconds, the aircraft is rearmed and repaired (no fuel model) (the War Thunder airfield loop).
    /// Touches no physics; time scale is restored when it is destroyed.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MavF16NescGameSession : MonoBehaviour
    {
        public const float GroundImpactAltitudeM = 2f;
        public const float RearmStopSeconds = 3f;

        /// <summary>Where the next sortie starts (kept across the scene reload of a restart).</summary>
        public static bool NextStartOnRunway;

        public MavF16NescPilotRig rig;
        public MavF16NescRenderPoseFollower follower;
        public MavMouseFlightRig aimRig;
        public MavF16NescMouseAimPilotCommandSource source;
        public MavTrackLockController lockController;
        public MavEngagementView engagementView;
        public MavWtPlayerWeapons weapons;
        public MavWtCombatant playerCombatant;
        public MavAircraftDamageState playerDamage;
        public MavWtCombatScenario scenario;
        public MavF16NescGEffectsOverlay gEffects;

        public KeyCode restartKey = KeyCode.R;
        public KeyCode restartOnRunwayKey = KeyCode.F9;
        public KeyCode restartInAirKey = KeyCode.F10;

        [Header("State")]
        public bool aimCentred;
        [Tooltip("The sortie has ended (crash, structural failure, shot down); the game is frozen until a restart.")]
        public bool groundImpact;
        public string crashReason = "";
        public string airToAirStatus = "installed";
        public string airfieldStatus = "";
        public int rearmCount;

        private float savedTimeScale = 1f;
        private bool timeFrozen;
        private float stoppedSeconds;
        private bool rearmedThisStop;

        public bool Started
        {
            get { return rig != null && rig.debugStartSucceeded; }
        }

        public bool StartRefused
        {
            get { return rig != null && rig.debugStarted && !rig.debugStartSucceeded; }
        }

        private void Update()
        {
            if (!aimCentred && aimRig != null && follower != null && follower.hasPose)
            {
                aimRig.CenterAim();
                aimCentred = true;
            }

            if (!groundImpact && Started)
            {
                string reason = CrashReason();
                if (reason != null)
                    EndSortie(reason);
            }

            if (!groundImpact && Started)
                AirfieldLoop(Time.deltaTime);

            if (MavFreshInput.GetKeyDown(restartOnRunwayKey))
            {
                NextStartOnRunway = true;
                Restart();
            }
            else if (MavFreshInput.GetKeyDown(restartInAirKey))
            {
                NextStartOnRunway = false;
                Restart();
            }
            else if (groundImpact && MavFreshInput.GetKeyDown(restartKey))
            {
                Restart();
            }
        }

        /// <summary>Why the sortie must end now, or null.</summary>
        public string CrashReason()
        {
            if (rig == null)
                return null;
            if (rig.landingGear != null && rig.landingGear.crashed)
                return "CRASH: " + rig.landingGear.crashReason;
            if (rig.pilotState != null && rig.pilotState.StructuralFailure)
                return "STRUCTURAL FAILURE: " + rig.pilotState.airframe.failureReason;
            if (playerDamage != null && playerDamage.destroyed)
                return "SHOT DOWN by " + playerDamage.lastHitSource;
            if (rig.landingGear == null && rig.transform.position.y < GroundImpactAltitudeM)
                return "GROUND IMPACT";
            return null;
        }

        private void EndSortie(string reason)
        {
            groundImpact = true;
            crashReason = reason;
            savedTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            timeFrozen = true;
        }

        /// <summary>Stopped on the wheels for a few seconds: rearm and repair once per stop.</summary>
        private void AirfieldLoop(float dt)
        {
            MavF16NescLandingGear gear = rig.landingGear;
            if (gear == null || rig.body == null)
                return;
            Vector3 v = rig.body.debugState.worldVelocityMps;
            float groundSpeed = new Vector2(v.x, v.z).magnitude;
            if (gear.WeightOnWheels && groundSpeed < 1f)
            {
                stoppedSeconds += dt;
                if (!rearmedThisStop && stoppedSeconds >= RearmStopSeconds)
                {
                    Rearm();
                    rearmedThisStop = true;
                }
            }
            else
            {
                stoppedSeconds = 0f;
                if (groundSpeed > 5f)
                    rearmedThisStop = false;
            }
        }

        public void Rearm()
        {
            if (weapons != null)
            {
                weapons.missiles = 4;
                weapons.flares = 30;
                if (weapons.gun != null)
                    weapons.gun.rounds = 511;
            }
            if (playerDamage != null)
                playerDamage.ResetDamage();
            if (rig.pilotState != null)
                rig.pilotState.ResetPilotAndAirframe();
            if (rig.landingGear != null)
                rig.landingGear.gearOverspeedDamage01 = 0f;
            rearmCount++;
            airfieldStatus = "REARMED AND REPAIRED (" + rearmCount + ")";
        }

        public void Restart()
        {
            RestoreTime();
            MavSceneLoader.LoadSceneSafe(MavSceneNames.InGame);
        }

        private void RestoreTime()
        {
            if (timeFrozen)
            {
                Time.timeScale = savedTimeScale > 0f ? savedTimeScale : 1f;
                timeFrozen = false;
            }
        }

        private void OnDestroy()
        {
            RestoreTime();
        }
    }
}
