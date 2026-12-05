using System.Collections.Generic;
using UnityEngine;
using MaverickFresh.Combat;
using MaverickFresh.Combat.Targeting;
using MaverickFresh.FlightDynamics.F16Nesc;

namespace MaverickFresh
{
    /// <summary>One radar-warning contact: an enemy whose nose (and radar) points at the player.</summary>
    public struct MavWtRwrContact
    {
        public string name;
        public float bearingDeg;
        public float rangeM;
        public bool launch;
    }

    /// <summary>
    /// The player's weapons: gun on the left mouse button, infrared missiles on Space (with a seeker tone/lock that slaves
    /// to the radar lock when it can), flares on F, and the warning picture for the HUD - missile approach (a game assist;
    /// IR missiles give no radar warning) and a simple radar-warning receiver (an enemy within 40 km whose nose points
    /// within 60 degrees of the player). Weapons stop when the pilot is G-LOC'd or the aircraft is lost. No physics.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MavWtPlayerWeapons : MonoBehaviour
    {
        public MavWtCombatant owner;
        public MavWtGun gun;
        public Transform frame;
        public MavTrackLockController lockController;
        public MavF16NescPilotState pilot;

        public KeyCode gunKey = KeyCode.Mouse0;
        public KeyCode missileKey = KeyCode.Space;
        public KeyCode flareKey = KeyCode.F;

        public MavWtMissileSpec missileSpec = MavWtMissileSpec.ShortRangeIr();
        public int missiles = 4;
        public int flares = 30;
        public float missileIntervalS = 1f;
        public float rwrRangeM = 40000f;
        public float rwrConeDeg = 60f;

        [Header("Validation injection (OFF in play)")]
        public bool injectInputs;
        public bool injectedTrigger;
        public bool injectedLaunch;
        public bool injectedFlare;

        [Header("State")]
        public MavWtCombatant seekerTarget;
        public string seekerStatus = "SRM: -";
        public int incomingMissiles;
        public float nearestMissileRangeM = float.PositiveInfinity;
        public readonly List<MavWtRwrContact> rwr = new List<MavWtRwrContact>();
        public int missilesLaunched;
        public int flaresDropped;
        public string lastLaunchResult = "";

        private float nextMissileTime;
        private int wingtip;
        private float pendingFlareTime = -1f;

        private bool CanFight
        {
            get
            {
                if (owner == null || !owner.Alive)
                    return false;
                return pilot == null || (!pilot.Incapacitated && !pilot.StructuralFailure);
            }
        }

        private void Update()
        {
            Transform f = frame != null ? frame : transform;
            bool fight = CanFight;

            bool trigger = injectInputs ? injectedTrigger : MavFreshInput.GetKey(gunKey);
            bool launch = injectInputs ? injectedLaunch : MavFreshInput.GetKeyDown(missileKey);
            bool flare = injectInputs ? injectedFlare : MavFreshInput.GetKeyDown(flareKey);
            if (injectInputs)
            {
                injectedLaunch = false;
                injectedFlare = false;
            }

            if (gun != null)
                gun.triggerHeld = fight && trigger;

            UpdateSeeker(f);

            if (fight && launch)
                TryLaunch(f);

            if (fight && flare && flares > 0)
            {
                DropFlare();
                pendingFlareTime = Time.time + 0.2f;
            }

            if (pendingFlareTime > 0f && Time.time >= pendingFlareTime)
            {
                pendingFlareTime = -1f;
                if (fight && flares > 0)
                    DropFlare();
            }

            UpdateWarnings(f);
        }

        private void DropFlare()
        {
            flares--;
            flaresDropped++;
            MavWtMissileSystem.Instance.DropFlare(owner);
        }

        private void UpdateSeeker(Transform f)
        {
            if (missiles <= 0)
            {
                seekerTarget = null;
                seekerStatus = "SRM: none left";
                return;
            }

            MavWtCombatant preferred = RadarLockedCombatant();
            MavWtCombatant locked;
            if (MavWtMissileSystem.TryAcquire(f.position, f.forward, owner != null ? owner.team : 0, preferred, missileSpec, out locked))
            {
                seekerTarget = locked;
                seekerStatus = "SRM x" + missiles + ": LOCK " + locked.displayName;
            }
            else
            {
                seekerTarget = null;
                seekerStatus = "SRM x" + missiles + ": SEARCH";
            }
        }

        /// <summary>The combatant nearest the radar's locked track (within 300 m), if any.</summary>
        public MavWtCombatant RadarLockedCombatant()
        {
            MavTargetTrackData track;
            if (lockController == null || !lockController.TryGetLockedTrack(out track))
                return null;
            MavWtCombatant best = null;
            float bestD = 300f;
            List<MavWtCombatant> all = MavWtCombatant.All;
            for (int i = 0; i < all.Count; i++)
            {
                MavWtCombatant c = all[i];
                if (c == null || c == owner || !c.Alive)
                    continue;
                float d = (c.transform.position - track.position).magnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = c;
                }
            }
            return best;
        }

        public bool TryLaunch(Transform f)
        {
            if (missiles <= 0)
            {
                lastLaunchResult = "no missiles left";
                return false;
            }
            if (Time.time < nextMissileTime)
            {
                lastLaunchResult = "launcher cycling";
                return false;
            }
            if (seekerTarget == null)
            {
                lastLaunchResult = "no seeker lock";
                return false;
            }

            wingtip = 1 - wingtip;
            Vector3 rail = f.TransformPoint(new Vector3(wingtip == 0 ? -4.7f : 4.7f, -0.2f, 0.5f));
            MavWtMissileSystem.Instance.Launch(missileSpec, owner, seekerTarget, rail, owner != null ? owner.VelocityMps : Vector3.zero, f.forward);
            missiles--;
            missilesLaunched++;
            nextMissileTime = Time.time + missileIntervalS;
            lastLaunchResult = "launched at " + seekerTarget.displayName;
            return true;
        }

        private void UpdateWarnings(Transform f)
        {
            incomingMissiles = 0;
            nearestMissileRangeM = float.PositiveInfinity;
            if (MavWtMissileSystem.Exists)
                incomingMissiles = MavWtMissileSystem.Instance.CountGuidingOn(owner, out nearestMissileRangeM);

            rwr.Clear();
            List<MavWtCombatant> all = MavWtCombatant.All;
            for (int i = 0; i < all.Count; i++)
            {
                MavWtCombatant c = all[i];
                if (c == null || owner == null || c.team == owner.team || !c.Alive)
                    continue;
                Vector3 fromEnemy = f.position - c.transform.position;
                float range = fromEnemy.magnitude;
                if (range > rwrRangeM || MavWtWeaponMath.AngleDeg(c.transform.forward, fromEnemy) > rwrConeDeg)
                    continue;
                Vector3 toEnemy = -fromEnemy;
                Vector3 flatFwd = Vector3.ProjectOnPlane(f.forward, Vector3.up);
                Vector3 flatTo = Vector3.ProjectOnPlane(toEnemy, Vector3.up);
                float bearing = flatFwd.sqrMagnitude > 1e-4f && flatTo.sqrMagnitude > 1e-4f ? Vector3.SignedAngle(flatFwd, flatTo, Vector3.up) : 0f;
                MavWtRwrContact contact = new MavWtRwrContact { name = c.displayName, bearingDeg = bearing, rangeM = range };
                rwr.Add(contact);
            }
        }
    }
}
