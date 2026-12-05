using System;
using UnityEngine;

namespace MaverickFresh.FlightDynamics.Sim
{
    /// <summary>
    /// Airframe limits for the structural-damage model.
    ///
    /// Sources: +9 g is the USAF F-16 fact sheet figure ("9 g with full internal fuel"). The 1.5 ultimate factor is the
    /// customary design safety factor (14 CFR 25.303 for civil aircraft; used here as a game rule, not an F-16 claim).
    /// -3 g, 800 KCAS and Mach 2.05 are COMMUNITY-REPORTED values: the flight manual is distribution-limited and no public
    /// primary source was found. The damage rates are MAVERICK_TUNING.
    /// </summary>
    [Serializable]
    public struct MavStructuralLimitSettings
    {
        public float limitLoadFactorG;
        public float negativeLimitLoadFactorG;
        public float ultimateFactor;
        [Tooltip("Seconds of overstress at the ultimate load that would fail the structure; damage grows with the excess.")]
        public float overstressSecondsAtUltimate;
        public float maxCalibratedAirspeedKnots;
        public float maxMach;
        [Tooltip("Overspeed tolerated before damage starts, as a fraction above the placard.")]
        public float overspeedMargin;
        [Tooltip("Seconds of overspeed at 10 % above (placard + margin) that would fail the structure.")]
        public float overspeedSecondsAtTenPercent;

        public static MavStructuralLimitSettings F16()
        {
            return new MavStructuralLimitSettings
            {
                limitLoadFactorG = 9f,
                negativeLimitLoadFactorG = -3f,
                ultimateFactor = 1.5f,
                overstressSecondsAtUltimate = 0.25f,
                maxCalibratedAirspeedKnots = 800f,
                maxMach = 2.05f,
                overspeedMargin = 0.03f,
                overspeedSecondsAtTenPercent = 3f
            };
        }
    }

    [Serializable]
    public struct MavStructuralState
    {
        public float damage01;
        public bool failed;
        public string failureReason;
        public bool overG;
        public bool overspeed;
        public float peakLoadFactorG;
        public float peakNegativeLoadFactorG;

        public static MavStructuralState Intact()
        {
            return new MavStructuralState { failureReason = "", peakLoadFactorG = 1f, peakNegativeLoadFactorG = 1f };
        }
    }

    /// <summary>
    /// Pure structural-damage stepping. Between the limit and the ultimate load the airframe accumulates damage in
    /// proportion to the excess; at the ultimate load it fails at once. Overspeed past the placard (plus a margin)
    /// accumulates damage the same way. A failed airframe is the game's to handle (the session ends the flight);
    /// nothing here touches physics.
    /// </summary>
    public static class MavStructuralLimits
    {
        public static void Step(ref MavStructuralState s, float gz, float kcas, float mach, float dt, MavStructuralLimitSettings k)
        {
            if (s.failed)
                return;
            dt = Mathf.Max(0f, dt);
            if (float.IsNaN(gz)) gz = 1f;
            s.peakLoadFactorG = Mathf.Max(s.peakLoadFactorG, gz);
            s.peakNegativeLoadFactorG = Mathf.Min(s.peakNegativeLoadFactorG, gz);

            float limit = k.limitLoadFactorG;
            float negLimit = k.negativeLimitLoadFactorG;
            float ultimate = limit * k.ultimateFactor;
            float negUltimate = negLimit * k.ultimateFactor;

            s.overG = gz > limit || gz < negLimit;
            float excess = 0f;
            if (gz > limit)
                excess = (gz - limit) / Mathf.Max(1e-3f, ultimate - limit);
            else if (gz < negLimit)
                excess = (negLimit - gz) / Mathf.Max(1e-3f, negLimit - negUltimate);

            if (excess >= 1f)
            {
                Fail(ref s, gz > 0f ? "wing failure: " + gz.ToString("F1") + " g exceeded the ultimate load"
                                    : "structural failure: " + gz.ToString("F1") + " g exceeded the negative ultimate load");
                return;
            }

            if (excess > 0f)
                s.damage01 += excess * dt / Mathf.Max(1e-3f, k.overstressSecondsAtUltimate);

            float kcasRatio = k.maxCalibratedAirspeedKnots > 1f ? kcas / k.maxCalibratedAirspeedKnots : 0f;
            float machRatio = k.maxMach > 0.01f ? mach / k.maxMach : 0f;
            float speedRatio = Mathf.Max(kcasRatio, machRatio);
            s.overspeed = speedRatio > 1f;
            float over = speedRatio - (1f + k.overspeedMargin);
            if (over > 0f)
                s.damage01 += (over / 0.1f) * dt / Mathf.Max(1e-3f, k.overspeedSecondsAtTenPercent);

            if (s.damage01 >= 1f)
                Fail(ref s, over > 0f ? "overspeed: the airframe broke up (" + kcas.ToString("F0") + " KCAS, Mach " + mach.ToString("F2") + ")"
                                     : "accumulated overstress: the airframe failed");
        }

        private static void Fail(ref MavStructuralState s, string reason)
        {
            s.failed = true;
            s.damage01 = 1f;
            s.failureReason = reason;
        }
    }
}
