using UnityEngine;

namespace MaverickFresh
{
    /// <summary>
    /// Weapons for an AI aircraft (its flying is the existing enemy brain's): fires the gun when its nose is on the lead
    /// point inside gun range, launches an infrared missile when the target is in its forward cone and the seeker
    /// locks, and drops flares while a missile is guiding on it. MAVERICK_TUNING throughout. No physics.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MavWtAiWeapons : MonoBehaviour
    {
        public MavWtCombatant owner;
        public MavWtCombatant target;
        public MavWtGun gun;

        public bool weaponsFree = true;
        public float gunRangeM = 900f;
        public float gunConeDeg = 1.8f;
        public MavWtMissileSpec missileSpec = MavWtMissileSpec.ShortRangeIr();
        public int missiles = 2;
        public float missileMinRangeM = 1200f;
        public float missileMaxRangeM = 5000f;
        public float missileConeDeg = 15f;
        public float missileCooldownS = 20f;
        public float firstMissileDelayS = 12f;
        public int flares = 20;
        public float flareIntervalS = 0.7f;
        public float flareReactRangeM = 3500f;

        [Header("Debug")]
        public int debugMissilesLaunched;
        public int debugFlaresDropped;
        public float debugRangeM;
        public float debugNoseToLeadDeg;

        private float nextMissileTime;
        private float nextFlareTime;
        private float spawnTime;

        private void OnEnable()
        {
            spawnTime = Time.time;
            nextMissileTime = Time.time + firstMissileDelayS;
        }

        private void Update()
        {
            if (owner == null || !owner.Alive)
            {
                if (gun != null) gun.triggerHeld = false;
                return;
            }

            if (target == null || !target.Alive)
                target = MavWtCombatant.FindPlayer();

            bool canShoot = weaponsFree && target != null && target.Alive && target.team != owner.team;
            Transform f = transform;

            bool trigger = false;
            if (canShoot)
            {
                Vector3 toTarget = target.transform.position - f.position;
                debugRangeM = toTarget.magnitude;
                float tof;
                Vector3 lead = MavWtWeaponMath.GunLeadPoint(f.position, owner.VelocityMps, target.transform.position, target.VelocityMps,
                    gun != null ? gun.muzzleSpeedMps : 1000f, out tof);
                debugNoseToLeadDeg = MavWtWeaponMath.AngleDeg(f.forward, lead - f.position);
                trigger = gun != null && gun.rounds > 0 && debugRangeM < gunRangeM && debugNoseToLeadDeg < gunConeDeg;

                if (missiles > 0 && Time.time >= nextMissileTime && debugRangeM > missileMinRangeM && debugRangeM < missileMaxRangeM
                    && MavWtWeaponMath.AngleDeg(f.forward, toTarget) < missileConeDeg)
                {
                    MavWtCombatant locked;
                    if (MavWtMissileSystem.TryAcquire(f.position, f.forward, owner.team, target, missileSpec, out locked))
                    {
                        MavWtMissileSystem.Instance.Launch(missileSpec, owner, locked, f.TransformPoint(new Vector3(0f, -1f, 1f)), owner.VelocityMps, f.forward);
                        missiles--;
                        debugMissilesLaunched++;
                        nextMissileTime = Time.time + missileCooldownS;
                    }
                }
            }

            if (gun != null)
                gun.triggerHeld = trigger;

            if (flares > 0 && Time.time >= nextFlareTime && MavWtMissileSystem.Exists)
            {
                float nearest;
                if (MavWtMissileSystem.Instance.CountGuidingOn(owner, out nearest) > 0 && nearest < flareReactRangeM)
                {
                    MavWtMissileSystem.Instance.DropFlare(owner);
                    flares--;
                    debugFlaresDropped++;
                    nextFlareTime = Time.time + flareIntervalS;
                }
            }
        }
    }
}
