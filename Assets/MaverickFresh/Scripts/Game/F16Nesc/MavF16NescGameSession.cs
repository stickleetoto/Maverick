using UnityEngine;
using MaverickFresh.Combat.Targeting;
using MaverickFresh.FlightDynamics;
using MaverickFresh.FlightDynamics.F16Nesc;

namespace MaverickFresh
{
    /// <summary>
    /// The NESC F-16's game session in <c>Mav_InGame</c>: centres the mouse aim once the aircraft has started, reports
    /// the start status (a refused start arms nothing and is shown in red), and handles ground impact - the aircraft
    /// has no collider and no ground model, so below <see cref="GroundImpactAltitudeM"/> the game freezes
    /// (Time.timeScale 0) and R reloads the scene. Touches no physics; time scale is restored when it is destroyed.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MavF16NescGameSession : MonoBehaviour
    {
        public const float GroundImpactAltitudeM = 2f;

        public MavF16NescPilotRig rig;
        public MavF16NescRenderPoseFollower follower;
        public MavMouseFlightRig aimRig;
        public MavF16NescMouseAimPilotCommandSource source;
        public MavTrackLockController lockController;
        public MavEngagementView engagementView;

        public KeyCode restartKey = KeyCode.R;

        [Header("State")]
        public bool aimCentred;
        public bool groundImpact;
        public string airToAirStatus = "installed";

        private float savedTimeScale = 1f;
        private bool timeFrozen;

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

            if (!groundImpact && Started && rig.transform.position.y < GroundImpactAltitudeM)
            {
                groundImpact = true;
                savedTimeScale = Time.timeScale;
                Time.timeScale = 0f;
                timeFrozen = true;
            }

            if (groundImpact && MavFreshInput.GetKeyDown(restartKey))
                Restart();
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
