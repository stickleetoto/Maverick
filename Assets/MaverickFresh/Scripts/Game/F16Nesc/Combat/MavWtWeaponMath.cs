using System;
using UnityEngine;

namespace MaverickFresh
{
    /// <summary>
    /// A generic short-range infrared air-to-air missile. MAVERICK_TUNING with public, order-of-magnitude anchors for an
    /// AIM-9-class weapon (about 85 kg, 0.127 m body, a few seconds of boost, Mach 2+); it does not claim to be any real
    /// missile. Guidance is textbook proportional navigation (Zarchan; Palumbo et al., JHU APL Tech. Digest 29(1), 2010).
    /// </summary>
    [Serializable]
    public struct MavWtMissileSpec
    {
        public string name;
        public float launchMassKg, propellantKg, burnTimeS, thrustN;
        public float referenceAreaM2;
        public float maxNormalForceCoefficient, inducedDragFactor;
        public float maxLoadFactorG;
        public float autopilotTimeConstantS;
        public float navigationRatio;
        public float guidanceDelayS;
        public float seekerGimbalLimitDeg, seekerTrackRateLimitDegS, seekerFieldOfViewDeg;
        [Tooltip("Lock cone for acquisition before launch, half-angle degrees.")]
        public float acquisitionConeDeg;
        [Tooltip("Rear-aspect detection range of a military-power jet, m.")]
        public float detectionRangeM;
        [Tooltip("Detection range multiplier head-on (all-aspect capability).")]
        public float headOnRangeFactor;
        [Tooltip("Probability that a flare entering the seeker's view is rejected (counter-countermeasures).")]
        public float flareRejection;
        public float fuzeRadiusM, lethalRadiusM, damage;
        public float lifetimeS;

        public static MavWtMissileSpec ShortRangeIr()
        {
            return new MavWtMissileSpec
            {
                name = "SRM-IR",
                launchMassKg = 86f,
                propellantKg = 27f,
                burnTimeS = 5f,
                thrustN = 11000f,
                referenceAreaM2 = 0.01267f,
                maxNormalForceCoefficient = 18f,
                inducedDragFactor = 0.25f,
                maxLoadFactorG = 35f,
                autopilotTimeConstantS = 0.2f,
                navigationRatio = 4f,
                guidanceDelayS = 0.35f,
                seekerGimbalLimitDeg = 40f,
                seekerTrackRateLimitDegS = 45f,
                seekerFieldOfViewDeg = 2.5f,
                acquisitionConeDeg = 2.5f,
                detectionRangeM = 7000f,
                headOnRangeFactor = 0.45f,
                flareRejection = 0.35f,
                fuzeRadiusM = 9f,
                lethalRadiusM = 18f,
                damage = 150f,
                lifetimeS = 40f
            };
        }
    }

    /// <summary>Pure weapon math: ballistics, swept hit tests, proportional navigation, missile aerodynamics, IR seeker.</summary>
    public static class MavWtWeaponMath
    {
        public const float G0 = 9.80665f;

        /// <summary>Exponential standard-ish density for weapons (they need no more), kg/m^3.</summary>
        public static float Density(float altitudeM)
        {
            return 1.225f * Mathf.Exp(-Mathf.Max(0f, altitudeM) / 8500f);
        }

        public static float SpeedOfSound(float altitudeM)
        {
            float t = Mathf.Max(216.65f, 288.15f - 0.0065f * Mathf.Max(0f, altitudeM));
            return Mathf.Sqrt(1.4f * 287.05f * t);
        }

        /// <summary>One semi-implicit step of a gun round with gravity and quadratic drag (k = 0.5 rho Cd A / m at sea level).</summary>
        public static void StepRound(ref Vector3 p, ref Vector3 v, float dt, float dragKPerM)
        {
            float k = dragKPerM * Density(p.y) / 1.225f;
            Vector3 a = new Vector3(0f, -G0, 0f) - k * v.magnitude * v;
            v += a * dt;
            p += v * dt;
        }

        /// <summary>
        /// Closest approach of two points each moving linearly over one step (a0->a1, b0->b1). Returns the distance and
        /// the step fraction t (0..1) where it happens. A swept test: no fast object can tunnel through a target.
        /// </summary>
        public static float ClosestApproach(Vector3 a0, Vector3 a1, Vector3 b0, Vector3 b1, out float t)
        {
            Vector3 r0 = a0 - b0;
            Vector3 dr = (a1 - a0) - (b1 - b0);
            float dd = Vector3.Dot(dr, dr);
            t = dd > 1e-9f ? Mathf.Clamp01(-Vector3.Dot(r0, dr) / dd) : 0f;
            return (r0 + dr * t).magnitude;
        }

        /// <summary>
        /// 3-D proportional navigation: a = N' Vc (Omega x u_los), Omega = (r x v_rel)/|r|^2, Vc = closing speed.
        /// Returned perpendicular to the missile's velocity, with gravity compensation, limited to <paramref name="maxAccel"/>.
        /// </summary>
        public static Vector3 ProportionalNavigation(Vector3 missilePos, Vector3 missileVel, Vector3 targetPos, Vector3 targetVel,
            float navigationRatio, float maxAccel, out float losRateRadS)
        {
            Vector3 r = targetPos - missilePos;
            Vector3 vRel = targetVel - missileVel;
            float r2 = Mathf.Max(1f, r.sqrMagnitude);
            Vector3 omega = Vector3.Cross(r, vRel) / r2;
            losRateRadS = omega.magnitude;
            Vector3 u = r.normalized;
            float closing = Mathf.Max(0f, -Vector3.Dot(u, vRel));
            Vector3 a = navigationRatio * closing * Vector3.Cross(omega, u);
            a += new Vector3(0f, G0, 0f);
            Vector3 along = missileVel.sqrMagnitude > 1f ? missileVel.normalized : u;
            a -= Vector3.Dot(a, along) * along;
            if (a.magnitude > maxAccel)
                a = a.normalized * maxAccel;
            return a;
        }

        /// <summary>Zero-lift drag coefficient of the generic missile body vs Mach, motor burning or not.</summary>
        public static float MissileZeroLiftDrag(float mach, bool motorBurning)
        {
            float cd;
            if (mach < 0.8f) cd = 0.35f;
            else if (mach < 1.1f) cd = Mathf.Lerp(0.35f, 0.65f, (mach - 0.8f) / 0.3f);
            else if (mach < 2f) cd = Mathf.Lerp(0.65f, 0.45f, (mach - 1.1f) / 0.9f);
            else cd = Mathf.Lerp(0.45f, 0.38f, Mathf.Clamp01((mach - 2f) / 1f));
            return motorBurning ? Mathf.Max(0.1f, cd - 0.1f) : cd;
        }

        /// <summary>The most lateral acceleration the missile can pull: lift-limited (q S CNmax / m) and structure-limited.</summary>
        public static float MaxLateralAccel(float dynamicPressurePa, float massKg, MavWtMissileSpec s)
        {
            float lift = dynamicPressurePa * s.referenceAreaM2 * s.maxNormalForceCoefficient / Mathf.Max(1f, massKg);
            return Mathf.Min(lift, s.maxLoadFactorG * G0);
        }

        /// <summary>
        /// Apparent infrared signal of a source to a seeker, relative to the detection threshold (1 = just detectable).
        /// Aspect: from behind (looking up the tailpipe) the full range; head-on the reduced all-aspect range.
        /// </summary>
        public static float InfraredSignal(Vector3 seekerPos, Vector3 sourcePos, Vector3 sourceForward, float heat, MavWtMissileSpec s)
        {
            Vector3 toSeeker = seekerPos - sourcePos;
            float range = Mathf.Max(1f, toSeeker.magnitude);
            float cosAspect = sourceForward.sqrMagnitude > 1e-6f ? Vector3.Dot(sourceForward.normalized, toSeeker / range) : -1f;
            float aspect = Mathf.Lerp(1f, s.headOnRangeFactor, (cosAspect + 1f) * 0.5f);
            float r0 = s.detectionRangeM * aspect;
            return Mathf.Max(0f, heat) * (r0 * r0) / (range * range);
        }

        /// <summary>Angle between two directions, degrees.</summary>
        public static float AngleDeg(Vector3 a, Vector3 b)
        {
            if (a.sqrMagnitude < 1e-9f || b.sqrMagnitude < 1e-9f)
                return 180f;
            return Vector3.Angle(a, b);
        }

        /// <summary>
        /// The gun's aim point for a target: where to put the pipper so a round fired now meets it (own-velocity
        /// inheritance, flight time from range and muzzle speed, gravity drop). Two fixed-point iterations.
        /// </summary>
        public static Vector3 GunLeadPoint(Vector3 shooterPos, Vector3 shooterVel, Vector3 targetPos, Vector3 targetVel, float muzzleSpeed, out float timeOfFlightS)
        {
            float tof = 0f;
            Vector3 predicted = targetPos;
            for (int i = 0; i < 3; i++)
            {
                Vector3 rel = predicted - shooterPos;
                tof = rel.magnitude / Mathf.Max(1f, muzzleSpeed * 0.9f);
                predicted = targetPos + (targetVel - shooterVel) * tof;
            }

            timeOfFlightS = tof;
            return predicted + new Vector3(0f, 0.5f * G0 * tof * tof, 0f);
        }
    }
}
