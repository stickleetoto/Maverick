using System;
using UnityEngine;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>
    /// Settings of the Maverick Mach governor. MAVERICK_TUNED_NON_AUTHORITATIVE: none of these numbers is F-16
    /// data. They exist because the public NESC model carries no Mach effects, so the aircraft is kept at or below
    /// Mach 0.6 by its own controls rather than flown where the model has no basis.
    /// </summary>
    [Serializable]
    public struct MavF16NescMachGovernorSettings
    {
        [Tooltip("Below this Mach the throttle is not limited.")]
        public float throttleFadeStartMach;

        [Tooltip("At and above this Mach the throttle ceiling is idle (0).")]
        public float throttleIdleMach;

        [Tooltip("Above this Mach the governor raises the pitch command (nose-up) to bleed speed.")]
        public float overspeedMach;

        [Tooltip("Nose-up pitch command per Mach above overspeedMach (stick fraction per Mach).")]
        public float overspeedPitchPerMach;

        [Tooltip("Largest nose-up pitch command the governor may impose (stick fraction).")]
        public float maxOverspeedPitch;

        [Tooltip("Mach above which the aircraft is beyond its model. 0: the NESC model's own Mach 0.6.")]
        public float modelMachLimit;

        public static MavF16NescMachGovernorSettings V1()
        {
            return new MavF16NescMachGovernorSettings
            {
                throttleFadeStartMach = 0.55f,
                throttleIdleMach = 0.60f,
                overspeedMach = 0.60f,
                overspeedPitchPerMach = 15f,
                maxOverspeedPitch = 0.3f
            };
        }

        /// <summary>
        /// The game's governor with the PROVISIONAL Mach model: the aircraft may fly to about Mach 2 (the USAF fact sheet's
        /// "Mach 2 at altitude"); above that the same throttle fade and nose-up demand keep it inside the provisional model.
        /// </summary>
        public static MavF16NescMachGovernorSettings ProvisionalSupersonic()
        {
            return new MavF16NescMachGovernorSettings
            {
                throttleFadeStartMach = 1.95f,
                throttleIdleMach = 2.05f,
                overspeedMach = 2.05f,
                overspeedPitchPerMach = 3f,
                maxOverspeedPitch = 0.3f,
                modelMachLimit = 2.1f
            };
        }
    }

    /// <summary>What the governor did on one evaluation.</summary>
    [Serializable]
    public struct MavF16NescMachGovernorDebug
    {
        public float mach;
        public float throttleCeiling01;
        public bool throttleLimited;
        public float overspeedPitchFloor;
        public bool pitchRaised;
        public bool beyondModelMach;
    }

    /// <summary>
    /// The Maverick Mach governor: a memoryless function of (pilot command, Mach) that keeps the NESC F-16 at
    /// or below the model's Mach 0.6 limit using the aircraft's own controls only.
    ///
    ///   throttle : ceiling 1 below <c>throttleFadeStartMach</c>, falling linearly to idle at
    ///              <c>throttleIdleMach</c>; the result is min(pilot, ceiling), never more than the pilot set.
    ///   pitch    : above <c>overspeedMach</c>, pitch = max(pilot, min(maxOverspeedPitch,
    ///              overspeedPitchPerMach * (Mach - overspeedMach))) - a nose-up demand through the control law.
    ///   roll, yaw: untouched.
    ///
    /// It adds no force, no drag and no damping; it only shapes the command. It cannot guarantee Mach 0.6 in a
    /// steep dive: past the limit the HUD and telemetry flag it (<see cref="MavF16NescMachGovernorDebug.beyondModelMach"/>).
    /// No memory, so it cannot chatter or wind up.
    /// </summary>
    public static class MavF16NescMachGovernor
    {
        public static MavPilotCommand Apply(MavPilotCommand pilot, float mach, MavF16NescMachGovernorSettings s,
            out MavF16NescMachGovernorDebug debug)
        {
            debug = new MavF16NescMachGovernorDebug();
            debug.mach = mach;
            MavPilotCommand c = pilot;

            float m = float.IsNaN(mach) ? 0f : mach;
            debug.throttleCeiling01 = ThrottleCeiling(m, s);
            if (c.throttle01 > debug.throttleCeiling01)
            {
                c.throttle01 = debug.throttleCeiling01;
                debug.throttleLimited = true;
            }

            debug.overspeedPitchFloor = m > s.overspeedMach
                ? Mathf.Min(Mathf.Max(0f, s.maxOverspeedPitch), Mathf.Max(0f, s.overspeedPitchPerMach) * (m - s.overspeedMach))
                : 0f;
            if (m > s.overspeedMach && c.pitch < debug.overspeedPitchFloor)
            {
                c.pitch = debug.overspeedPitchFloor;
                debug.pitchRaised = true;
            }

            debug.beyondModelMach = m > (s.modelMachLimit > 0f ? s.modelMachLimit : MavF16NescPilotIdentity.ModelMachLimit);
            return c;
        }

        /// <summary>The throttle ceiling at Mach <paramref name="mach"/>: 1, a linear fade, then idle (0).</summary>
        public static float ThrottleCeiling(float mach, MavF16NescMachGovernorSettings s)
        {
            if (mach <= s.throttleFadeStartMach)
                return 1f;
            if (mach >= s.throttleIdleMach || s.throttleIdleMach <= s.throttleFadeStartMach)
                return 0f;
            return 1f - (mach - s.throttleFadeStartMach) / (s.throttleIdleMach - s.throttleFadeStartMach);
        }
    }
}
