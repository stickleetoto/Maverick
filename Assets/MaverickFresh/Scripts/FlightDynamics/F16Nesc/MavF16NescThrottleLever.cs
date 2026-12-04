using UnityEngine;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>
    /// The game's throttle lever for the NESC F-16, as a percentage the player knows from the legacy aircraft:
    /// 0 % idle, 100 % military power, 100-110 % afterburner. Mapped onto the NESC power lever, where military power
    /// is throttle 0.5 (PWR 50) and maximum is throttle 1.0 (PWR 100):
    ///
    ///   lever 0..100 %   -> throttle 0..0.5   (idle .. MIL)
    ///   lever 100..110 % -> throttle 0.5..1.0 (MIL .. MAX afterburner)
    ///
    /// Pure. MAVERICK_TUNED_NON_AUTHORITATIVE as a presentation of the throttle (the thrust itself is NASA's table).
    /// </summary>
    public static class MavF16NescThrottleLever
    {
        public const float MinPercent = 0f;
        public const float MilitaryPercent = 100f;
        public const float MaxPercent = 110f;
        public const float MilitaryThrottle01 = 0.5f;

        /// <summary>Lever percent (clamped 0..110, NaN = 0) to NESC throttle 0..1.</summary>
        public static float ToThrottle01(float leverPercent)
        {
            float p = float.IsNaN(leverPercent) ? 0f : Mathf.Clamp(leverPercent, MinPercent, MaxPercent);
            if (p <= MilitaryPercent)
                return MilitaryThrottle01 * p / MilitaryPercent;
            return MilitaryThrottle01 + (1f - MilitaryThrottle01) * (p - MilitaryPercent) / (MaxPercent - MilitaryPercent);
        }

        /// <summary>NESC throttle 0..1 (clamped, NaN = 0) to lever percent 0..110.</summary>
        public static float FromThrottle01(float throttle01)
        {
            float t = float.IsNaN(throttle01) ? 0f : Mathf.Clamp01(throttle01);
            if (t <= MilitaryThrottle01)
                return MilitaryPercent * t / MilitaryThrottle01;
            return MilitaryPercent + (MaxPercent - MilitaryPercent) * (t - MilitaryThrottle01) / (1f - MilitaryThrottle01);
        }

        /// <summary>Whether a lever position is in the afterburner range.</summary>
        public static bool IsAfterburner(float leverPercent)
        {
            return leverPercent > MilitaryPercent + 1e-3f;
        }
    }
}
