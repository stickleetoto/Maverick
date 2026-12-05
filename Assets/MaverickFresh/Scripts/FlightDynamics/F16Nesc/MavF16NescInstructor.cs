using System;
using UnityEngine;
using MaverickFresh.FlightDynamics.F16;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>
    /// Settings of the Maverick mouse-aim instructor. MAVERICK_TUNED_NON_AUTHORITATIVE game assists, in the spirit of the
    /// War Thunder style mouse-aim instructor (direction-commanding, with protections). Not the F-16 FLCS and not the
    /// F-16 Auto-GCAS: the real aircraft's own limiters live in the control law; these act on the pilot's command only.
    /// </summary>
    [Serializable]
    public struct MavF16NescInstructorSettings
    {
        [Tooltip("Hold the commanded G at what the pilot can sustain once his vision reserve runs low.")]
        public bool gProtection;
        [Tooltip("Reserve (min of vision and consciousness) at and above which the full G range is allowed.")]
        public float fullRangeReserve01;
        [Tooltip("Reserve at and below which the command is held at the sustainable G.")]
        public float sustainableOnlyReserve01;

        [Tooltip("Roll wings level and pull when a descent would reach the ground before a recovery could be flown.")]
        public bool groundAvoidance;
        public float groundAvoidanceMaxAglM;
        public float recoveryLoadFactorG;
        [Tooltip("Margin factor on the estimated recovery time.")]
        public float recoveryTimeMargin;

        [Tooltip("Off-axis angles, degrees, over which the aim mapping blends into lift-vector steering (roll the lift vector onto the aim, then pull).")]
        public float liftVectorBlendStartDeg, liftVectorBlendEndDeg;
        [Tooltip("Roll stick per radian of lift-vector error.")]
        public float liftVectorRollPerRad;
        [Tooltip("Within this many degrees of directly opposite, the roll direction is held (no flip-flop when the aim is straight behind).")]
        public float rollDirectionHoldDeg;

        public static MavF16NescInstructorSettings V1()
        {
            return new MavF16NescInstructorSettings
            {
                gProtection = true,
                fullRangeReserve01 = 0.85f,
                sustainableOnlyReserve01 = 0.4f,
                groundAvoidance = true,
                groundAvoidanceMaxAglM = 6000f,
                recoveryLoadFactorG = 6f,
                recoveryTimeMargin = 1.5f,
                liftVectorBlendStartDeg = 35f,
                liftVectorBlendEndDeg = 70f,
                liftVectorRollPerRad = 1.6f,
                rollDirectionHoldDeg = 25f
            };
        }
    }

    /// <summary>Pure instructor functions. They shape a pilot command; none of them touches physics.</summary>
    public static class MavF16NescInstructor
    {
        /// <summary>The neutral-stick load factor of the Maverick law (level-turn compensated), g.</summary>
        public static float NeutralLoadFactor(float cosBank, MavF16ControlLawGains gains)
        {
            bool applied;
            return gains.turnCompensationEnabled
                ? MavAttitudeMath.LevelTurnLoadFactor(cosBank, gains.minimumCosBankForTurnCompensation, gains.maxTurnCompensationG, out applied)
                : 1f;
        }

        /// <summary>The pitch stick that commands <paramref name="loadFactorG"/> (inverse of the law's stick-to-g map).</summary>
        public static float StickForLoadFactor(float loadFactorG, float neutralG, MavF16ControlLawGains gains)
        {
            if (loadFactorG >= neutralG)
            {
                float span = gains.commandedLoadFactorAtFullAftStickG - neutralG;
                return span > 1e-3f ? Mathf.Clamp((loadFactorG - neutralG) / span, 0f, 1f) : 0f;
            }

            float spanDown = neutralG - gains.commandedLoadFactorAtFullForwardStickG;
            return spanDown > 1e-3f ? Mathf.Clamp(-(neutralG - loadFactorG) / spanDown, -1f, 0f) : 0f;
        }

        /// <summary>
        /// The most G the instructor lets the pilot command: the full limit while the reserve is high, falling to the
        /// sustainable G as it drains.
        /// </summary>
        public static float ProtectedLoadFactor(float reserve01, float sustainableG, float fullG, MavF16NescInstructorSettings k)
        {
            float w = Mathf.InverseLerp(k.sustainableOnlyReserve01, k.fullRangeReserve01, reserve01);
            float low = Mathf.Min(sustainableG, fullG);
            return Mathf.Lerp(low, fullG, w);
        }

        /// <summary>
        /// Lift-vector steering for an aim far off the nose: roll so the aim lies in the lift plane above the canopy,
        /// then pull. <paramref name="heldRollSign"/> keeps the roll direction when the aim is nearly straight behind.
        /// Returns the roll stick; <paramref name="pullWeight01"/> is how much of the full pull to apply (cosine of the
        /// lift-vector error, zero beyond 90 degrees).
        /// </summary>
        public static float LiftVectorRoll(Vector3 d, ref float heldRollSign, MavF16NescInstructorSettings k, out float pullWeight01)
        {
            float phi = Mathf.Atan2(d.x, d.y);
            float holdRad = Mathf.Clamp(k.rollDirectionHoldDeg, 0f, 90f) * Mathf.Deg2Rad;
            if (Mathf.Abs(phi) > Mathf.PI - holdRad && heldRollSign != 0f && Mathf.Sign(phi) != heldRollSign)
                phi = heldRollSign * Mathf.Abs(phi);
            if (Mathf.Abs(phi) > 1e-3f)
                heldRollSign = Mathf.Sign(phi);
            pullWeight01 = Mathf.Clamp01(Mathf.Cos(phi));
            return Mathf.Clamp(k.liftVectorRollPerRad * phi, -1f, 1f);
        }

        /// <summary>
        /// Whether a ground-avoidance recovery is needed: descending, below the arming height, and the time to impact
        /// is shorter than the estimated recovery time (roll level, then pull the flight path up) times the margin.
        /// </summary>
        public static bool GroundAvoidanceNeeded(float aglM, float verticalSpeedMps, float trueAirspeedMps, float bankDeg,
            MavF16NescInstructorSettings k, out float timeToImpactS, out float recoveryTimeS)
        {
            timeToImpactS = float.PositiveInfinity;
            recoveryTimeS = 0f;
            if (!k.groundAvoidance || aglM > k.groundAvoidanceMaxAglM || verticalSpeedMps > -1f || trueAirspeedMps < 20f)
                return false;

            timeToImpactS = Mathf.Max(0f, aglM) / -verticalSpeedMps;
            float gamma = Mathf.Asin(Mathf.Clamp(verticalSpeedMps / trueAirspeedMps, -1f, 1f));
            float rollTime = Mathf.Abs(bankDeg) / 150f;
            float pullG = Mathf.Max(1.5f, k.recoveryLoadFactorG) - 1f;
            float pullTime = Mathf.Abs(gamma) * trueAirspeedMps / (MavControlLawProtections.StandardGravityMps2 * pullG);
            recoveryTimeS = (0.5f + rollTime + pullTime) * Mathf.Max(1f, k.recoveryTimeMargin);
            return timeToImpactS < recoveryTimeS;
        }

        /// <summary>The recovery command: wings toward level (the short way), and a pull once nearly upright.</summary>
        public static void GroundAvoidanceCommand(float bankDeg, float neutralG, MavF16ControlLawGains gains,
            MavF16NescInstructorSettings k, out float pitchStick, out float rollStick)
        {
            // Positive roll stick rolls right; a right bank (positive) needs a left roll.
            rollStick = Mathf.Clamp(-bankDeg / 30f, -1f, 1f);
            float upright = Mathf.InverseLerp(75f, 30f, Mathf.Abs(bankDeg));
            float pull = StickForLoadFactor(k.recoveryLoadFactorG, neutralG, gains);
            pitchStick = Mathf.Lerp(0f, pull, upright);
        }
    }
}
