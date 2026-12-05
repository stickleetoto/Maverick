using System;
using UnityEngine;

namespace MaverickFresh.FlightDynamics.Sim
{
    /// <summary>
    /// Settings of the pilot G-tolerance model. The STRUCTURE follows the FAA CAMI "CGEM" model (Copeland,
    /// DOT/FAA/AM-23/5, 2021, US Government public domain): perfusion pressure at an organ is
    /// P_heart - (hydrostatic gradient x height above the heart x Gz) - the local back-pressure, and oxygen "reserve
    /// banks" drain while perfusion is below demand, so symptoms arrive seconds after the G does.
    ///
    /// CGEM-derived values: the hydrostatic gradient 0.7335 mmHg/cm per g, intraocular pressure 22 mmHg, intracranial
    /// pressure 9 mmHg, the 1.4 G heart-response threshold, the 5 s push-pull window and the 7.1 s default consciousness
    /// reserve. Everything else (heart pressure, reflex size, anti-G protection, retina reserve, the demand fraction,
    /// the minimum G-LOC time and the redout curve) is MAVERICK_TUNING, chosen so the model reproduces two published
    /// anchors: a relaxed threshold near 4.7 G (Whinnery &amp; Forster 2013) and a G-LOC about 9 s after a rapid onset to
    /// 9 G (their mean 9.1 s). It is a game model, not a medical one.
    /// </summary>
    [Serializable]
    public struct MavPilotGToleranceSettings
    {
        [Tooltip("Mean arterial pressure at heart level at rest, mmHg (tuning).")]
        public float heartPressureMmHg;
        [Tooltip("Hydrostatic pressure gradient, mmHg per cm per g (CGEM).")]
        public float hydrostaticMmHgPerCmPerG;
        [Tooltip("Eye height above the heart, cm (tuning).")]
        public float eyeHeightCm;
        [Tooltip("Brain height above the heart, cm (tuning).")]
        public float brainHeightCm;
        [Tooltip("Intraocular back-pressure, mmHg (CGEM).")]
        public float intraocularMmHg;
        [Tooltip("Intracranial back-pressure, mmHg (CGEM).")]
        public float intracranialMmHg;
        [Tooltip("Gz above which the heart response builds (CGEM: 1.4).")]
        public float reflexOnsetG;
        [Tooltip("Full heart-response pressure rise, mmHg (tuning).")]
        public float reflexMmHg;
        [Tooltip("Heart-response time constant, s (CGEM: 2-3 s).")]
        public float reflexTimeConstantS;
        [Tooltip("Anti-G suit and straining protection at full effect, mmHg (tuning).")]
        public float protectionMmHg;
        [Tooltip("Gz at which the protection starts and reaches full effect (suit inflation + straining).")]
        public float protectionStartG, protectionFullG;
        [Tooltip("After negative G, the heart response is suppressed for this long, s (CGEM push-pull window: 5 s).")]
        public float pushPullWindowS;
        [Tooltip("Pressure lost while the push-pull penalty lasts, mmHg (tuning).")]
        public float pushPullPenaltyMmHg;
        [Tooltip("Seconds of vision reserve with zero retinal flow (tuning).")]
        public float retinaReserveS;
        [Tooltip("Seconds of consciousness reserve with zero brain flow (CGEM default 7.1 s).")]
        public float consciousnessReserveS;
        [Tooltip("Flow, as a fraction of 1 g flow, that exactly balances demand (tuning).")]
        public float demandFraction;
        [Tooltip("Shortest G-LOC, s; recovery also needs the consciousness reserve full (tuning).")]
        public float minimumGlocS;
        [Tooltip("Gz at which redout begins and is total (negative), and its time constant, s (tuning).")]
        public float redoutOnsetG, redoutFullG, redoutTimeConstantS;

        public static MavPilotGToleranceSettings Default()
        {
            return new MavPilotGToleranceSettings
            {
                heartPressureMmHg = 100f,
                hydrostaticMmHgPerCmPerG = 0.7335f,
                eyeHeightCm = 30f,
                brainHeightCm = 30f,
                intraocularMmHg = 22f,
                intracranialMmHg = 9f,
                reflexOnsetG = 1.4f,
                reflexMmHg = 25f,
                reflexTimeConstantS = 2.5f,
                protectionMmHg = 90f,
                protectionStartG = 1.5f,
                protectionFullG = 3f,
                pushPullWindowS = 5f,
                pushPullPenaltyMmHg = 15f,
                retinaReserveS = 5f,
                consciousnessReserveS = 7.1f,
                demandFraction = 0.5f,
                minimumGlocS = 6f,
                redoutOnsetG = -2f,
                redoutFullG = -3.5f,
                redoutTimeConstantS = 1.5f
            };
        }
    }

    /// <summary>The pilot's physiological state (all 0..1 levels are "how much is left" unless named otherwise).</summary>
    [Serializable]
    public struct MavPilotGToleranceState
    {
        public float retinaReserve01;
        public float consciousnessReserve01;
        public float reflexMmHg;
        public float pushPullTimerS;
        public float redout01;
        public bool gloc;
        public float glocTimerS;
        public float lastGz;
        public float eyeFlow01;
        public float brainFlow01;

        public static MavPilotGToleranceState Rested()
        {
            return new MavPilotGToleranceState
            {
                retinaReserve01 = 1f,
                consciousnessReserve01 = 1f,
                lastGz = 1f,
                eyeFlow01 = 1f,
                brainFlow01 = 1f
            };
        }

        /// <summary>Peripheral vision loss ("grey-out"), 0 none .. 1 tunnel.</summary>
        public float Greyout01 { get { return Mathf.InverseLerp(0.75f, 0.35f, retinaReserve01); } }

        /// <summary>Central vision loss ("blackout"), 0 none .. 1 black.</summary>
        public float Blackout01 { get { return Mathf.InverseLerp(0.35f, 0.05f, retinaReserve01); } }
    }

    /// <summary>
    /// Pure stepping of <see cref="MavPilotGToleranceState"/> from the pilot-seat load factor. Presentation and
    /// instructor layers read it; it never produces a force.
    /// </summary>
    public static class MavPilotGTolerance
    {
        public static void Step(ref MavPilotGToleranceState s, float gz, float dt, MavPilotGToleranceSettings k)
        {
            if (float.IsNaN(gz) || float.IsInfinity(gz))
                gz = s.lastGz;
            dt = Mathf.Max(0f, dt);
            s.lastGz = gz;

            // Push-pull: negative G suppresses the heart response for a while.
            if (gz < 0f)
                s.pushPullTimerS = k.pushPullWindowS;
            else
                s.pushPullTimerS = Mathf.Max(0f, s.pushPullTimerS - dt);

            float reflexTarget = gz > k.reflexOnsetG && s.pushPullTimerS <= 0f ? k.reflexMmHg : 0f;
            float pushPull = s.pushPullTimerS > 0f ? k.pushPullPenaltyMmHg : 0f;
            if (reflexTarget > s.reflexMmHg)
            {
                float tau = Mathf.Max(0.05f, k.reflexTimeConstantS);
                s.reflexMmHg += (reflexTarget - s.reflexMmHg) * (1f - Mathf.Exp(-dt / tau));
            }
            else
            {
                // CGEM resets the response below the threshold.
                s.reflexMmHg = reflexTarget;
            }

            s.eyeFlow01 = Flow01(gz, k.eyeHeightCm, k.intraocularMmHg, s.reflexMmHg - pushPull, k);
            s.brainFlow01 = Flow01(gz, k.brainHeightCm, k.intracranialMmHg, s.reflexMmHg - pushPull, k);

            s.retinaReserve01 = Bank(s.retinaReserve01, s.eyeFlow01, k.retinaReserveS, dt, k);
            s.consciousnessReserve01 = Bank(s.consciousnessReserve01, s.brainFlow01, k.consciousnessReserveS, dt, k);

            if (!s.gloc && s.consciousnessReserve01 <= 0f)
            {
                s.gloc = true;
                s.glocTimerS = 0f;
            }
            else if (s.gloc)
            {
                s.glocTimerS += dt;
                if (s.glocTimerS >= k.minimumGlocS && s.consciousnessReserve01 >= 1f)
                    s.gloc = false;
            }

            float redoutTarget = Mathf.InverseLerp(k.redoutOnsetG, k.redoutFullG, gz);
            float rtau = Mathf.Max(0.05f, k.redoutTimeConstantS);
            s.redout01 += (redoutTarget - s.redout01) * (1f - Mathf.Exp(-dt / rtau));
        }

        /// <summary>Perfusion at an organ as a fraction of the relaxed 1 g value (clamped 0..3).</summary>
        public static float Flow01(float gz, float heightCm, float backPressureMmHg, float extraMmHg, MavPilotGToleranceSettings k)
        {
            float reference = k.heartPressureMmHg - k.hydrostaticMmHgPerCmPerG * heightCm - backPressureMmHg;
            if (reference <= 1f)
                return 1f;
            float pp = PerfusionMmHg(gz, heightCm, backPressureMmHg, extraMmHg, k);
            return Mathf.Clamp(pp / reference, 0f, 3f);
        }

        /// <summary>Perfusion pressure, mmHg. Negative G raises it (the column pushes the other way).</summary>
        public static float PerfusionMmHg(float gz, float heightCm, float backPressureMmHg, float extraMmHg, MavPilotGToleranceSettings k)
        {
            return k.heartPressureMmHg + extraMmHg + Protection(gz, k)
                - k.hydrostaticMmHgPerCmPerG * heightCm * gz - backPressureMmHg;
        }

        public static float Protection(float gz, MavPilotGToleranceSettings k)
        {
            return k.protectionMmHg * Mathf.InverseLerp(k.protectionStartG, k.protectionFullG, gz);
        }

        /// <summary>
        /// The highest Gz the eye can hold indefinitely with the heart response settled and full protection: flow equal
        /// to demand. The instructor's G protection holds the pilot at or below it once the reserve runs low.
        /// </summary>
        public static float SustainableG(MavPilotGToleranceSettings k)
        {
            float reference = k.heartPressureMmHg - k.hydrostaticMmHgPerCmPerG * k.eyeHeightCm - k.intraocularMmHg;
            float needed = k.demandFraction * reference;
            float slope = k.hydrostaticMmHgPerCmPerG * k.eyeHeightCm;
            if (slope <= 1e-4f)
                return 9f;
            return (k.heartPressureMmHg + k.reflexMmHg + k.protectionMmHg - k.intraocularMmHg - needed) / slope;
        }

        private static float Bank(float level, float flow01, float reserveS, float dt, MavPilotGToleranceSettings k)
        {
            float demand = Mathf.Clamp(k.demandFraction, 0.05f, 0.95f);
            float tau = Mathf.Max(0.1f, reserveS) * demand;
            return Mathf.Clamp01(level + (flow01 - demand) / tau * dt);
        }
    }
}
