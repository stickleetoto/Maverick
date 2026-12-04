#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using MaverickFresh.FlightDynamics.F16;
using MaverickFresh.FlightDynamics.F16Nesc;

namespace MaverickFresh.FlightDynamics.Validation
{
    /// <summary>
    /// Edit-mode validation of the NESC F-16's game-scene integration pieces (no scene is loaded):
    ///   [G1] the takeover decision (F-16C in Mav_InGame only)
    ///   [G2] the throttle lever mapping (0-100 % -> 0-0.5 MIL, 100-110 % -> MAX)
    ///   [G3] the mouse-aim mapping: signs, zero on the nose, magnitudes, limits, no mouse yaw
    ///   [G4] key override and the blend back to the mouse
    ///   [G5] the mouse source's contract (operational, neutral on signal loss, lever throttle)
    ///   [G6] a MouseAim rig carries exactly one enabled command source, wired to its body and law
    ///   [G7] the game spawn trim and envelope; the case-11 spawn unchanged
    ///   [G8] the render follower's interpolation fraction
    ///   [G9] the standalone prefab: no camera or renderer on the physics root (judder fix)
    /// </summary>
    public static class MavF16NescGameIntegrationValidation
    {
        private static int passed, failed;
        private static StringBuilder report;

        /// <summary>
        /// Loads the standalone NESC prefab for [G9]. Set by the editor-only
        /// <c>MavF16NescGameIntegrationValidationMenu</c> ([InitializeOnLoad]), so this runtime-assembly file never
        /// references UnityEditor (Baseline v1 U-003g checks the compiled runtime assembly for that).
        /// </summary>
        public static Func<GameObject> PrefabLoader;

        public static string RunAll(out int passedCount, out int failedCount)
        {
            passed = failed = 0;
            report = new StringBuilder(8192);
            report.AppendLine("NESC F-16 game integration - edit-mode validation");
            try
            {
                TakeoverDecision();
                Lever();
                MouseMapping();
                KeyOverride();
                SourceContract();
                MouseAimRig();
                SpawnTrim();
                Follower();
                PrefabStructure();
            }
            catch (Exception ex)
            {
                Check(false, "EXC", "unexpected exception: " + ex);
            }

            report.AppendLine();
            report.AppendLine("RESULT: " + (failed == 0 ? "PASS" : "FAIL") + " passed=" + passed + " failed=" + failed);
            passedCount = passed;
            failedCount = failed;
            return report.ToString();
        }

        // ------------------------------------------------------------------ [G1]

        private static void TakeoverDecision()
        {
            report.AppendLine();
            report.AppendLine("[G1] Takeover decision");
            bool onlyF16 = true;
            foreach (MavAircraftKind k in (MavAircraftKind[])Enum.GetValues(typeof(MavAircraftKind)))
                onlyF16 &= MavF16NescGameEntry.ShouldTakeOver(MavSceneNames.InGame, true, true, k) == (k == MavAircraftKind.F16C);
            Check(onlyF16, "G1", "in Mav_InGame with a selection, exactly the F-16C is taken over (F-15E, FA-18E, F-22A, F-35A stay legacy)");
            Check(!MavF16NescGameEntry.ShouldTakeOver(MavSceneNames.InGame, true, false, MavAircraftKind.F16C), "G1", "no selection: legacy");
            Check(!MavF16NescGameEntry.ShouldTakeOver(MavSceneNames.InGame, false, true, MavAircraftKind.F16C), "G1", "bootstrap with setupOnAwake off: legacy (nothing taken over)");
            Check(!MavF16NescGameEntry.ShouldTakeOver("Mav_Hangar", true, true, MavAircraftKind.F16C)
                  && !MavF16NescGameEntry.ShouldTakeOver("", true, true, MavAircraftKind.F16C)
                  && !MavF16NescGameEntry.ShouldTakeOver(null, true, true, MavAircraftKind.F16C), "G1", "any other scene (hangar, untitled, null): legacy");
        }

        // ------------------------------------------------------------------ [G2]

        private static void Lever()
        {
            report.AppendLine();
            report.AppendLine("[G2] Throttle lever");
            float[] p = { 0f, 50f, 100f, 105f, 110f };
            float[] t = { 0f, 0.25f, 0.5f, 0.75f, 1f };
            bool points = true;
            for (int i = 0; i < p.Length; i++)
                points &= Mathf.Abs(MavF16NescThrottleLever.ToThrottle01(p[i]) - t[i]) < 1e-6f;
            Check(points, "G2", "lever 0/50/100/105/110 % -> throttle 0/0.25/0.5 (MIL)/0.75/1.0 (MAX)");
            bool monotone = true, roundTrip = true;
            float prev = -1f;
            for (int i = 0; i <= 1100; i++)
            {
                float lever = i * 0.1f;
                float th = MavF16NescThrottleLever.ToThrottle01(lever);
                if (th < prev) monotone = false;
                prev = th;
                if (Mathf.Abs(MavF16NescThrottleLever.FromThrottle01(th) - lever) > 1e-3f) roundTrip = false;
            }
            Check(monotone && roundTrip, "G2", "monotone over 0..110 % and the inverse round-trips");
            Check(MavF16NescThrottleLever.ToThrottle01(float.NaN) == 0f && MavF16NescThrottleLever.ToThrottle01(-20f) == 0f
                  && MavF16NescThrottleLever.ToThrottle01(500f) == 1f, "G2", "NaN and below-range give idle, above-range gives MAX");
            Check(MavF16NescThrottleLever.IsAfterburner(101f) && !MavF16NescThrottleLever.IsAfterburner(100f), "G2", "afterburner is lever above 100 %");
        }

        // ------------------------------------------------------------------ [G3]

        private static MavPilotCommand Mouse(Vector3 aimLocal, float rightWingUp, float v)
        {
            return MavF16NescMouseAimPilotCommandSource.MouseCommand(aimLocal, rightWingUp, v, 1f,
                MavF16ControlLawGains.Default, MavF16NescMouseAimSettings.V1());
        }

        private static void MouseMapping()
        {
            report.AppendLine();
            report.AppendLine("[G3] Mouse-aim mapping (MAVERICK_TUNED_NON_AUTHORITATIVE)");
            MavPilotCommand nose = Mouse(new Vector3(0f, 0f, 1000f), 0f, 170f);
            Check(Mathf.Abs(nose.pitch) < 1e-4f && Mathf.Abs(nose.roll) < 1e-4f && nose.yaw == 0f, "G3",
                "aim on the nose, wings level: zero stick (pitch " + F(nose.pitch) + ", roll " + F(nose.roll) + ")");

            Vector3 up5 = new Vector3(0f, Mathf.Tan(5f * Mathf.Deg2Rad), 1f) * 1000f;
            MavPilotCommand up = Mouse(up5, 0f, 170f);
            double e = 5.0 * Math.PI / 180.0;
            double q = Math.Min(2.5 * e, 0.6);
            double expect = Math.Min(1.0, 170.0 * q / 9.80665 / (9.0 - 1.0));
            Check(up.pitch > 0f && Math.Abs(up.pitch - expect) < 1e-4, "G3",
                "aim 5 deg up: nose-up stick " + F(up.pitch) + " = V*q/g0 / (9 g - 1 g) with q = 2.5*e (" + F((float)expect) + ")");
            MavPilotCommand down = Mouse(new Vector3(0f, -Mathf.Tan(30f * Mathf.Deg2Rad), 1f) * 1000f, 0f, 170f);
            Check(down.pitch < 0f && down.pitch >= -0.5f - 1e-6f, "G3", "aim 30 deg down: nose-down stick, limited to -0.5 (" + F(down.pitch) + ")");
            MavPilotCommand far = Mouse(new Vector3(0f, 1f, 0.2f) * 1000f, 0f, 400f);
            Check(far.pitch <= 1f && far.pitch > 0.9f, "G3", "large aim error at speed saturates at full aft stick (" + F(far.pitch) + ")");

            MavPilotCommand right = Mouse(new Vector3(0.4f, 0f, 1f) * 1000f, 0f, 170f);
            MavPilotCommand left = Mouse(new Vector3(-0.4f, 0f, 1f) * 1000f, 0f, 170f);
            Check(right.roll > 0f && left.roll < 0f && Mathf.Abs(right.roll + left.roll) < 1e-6f, "G3",
                "aim right -> roll right (" + F(right.roll) + "), aim left -> roll left (" + F(left.roll) + "), symmetric");
            Check(right.roll <= 0.6f + 1e-6f, "G3", "mouse roll limited to 0.6 stick (about 160 deg/s)");
            MavPilotCommand bankedRight = Mouse(new Vector3(0f, 0f, 1000f), -0.5f, 170f);
            MavPilotCommand bankedLeft = Mouse(new Vector3(0f, 0f, 1000f), 0.5f, 170f);
            Check(bankedRight.roll < 0f && bankedLeft.roll > 0f, "G3",
                "aim on the nose: banked right -> roll left to level (" + F(bankedRight.roll) + "), banked left -> roll right (" + F(bankedLeft.roll) + ")");
            bool noYaw = true;
            System.Random rng = new System.Random(77);
            for (int i = 0; i < 200; i++)
            {
                MavPilotCommand c = Mouse(new Vector3((float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1)) * 1000f,
                    (float)(rng.NextDouble() * 2 - 1), (float)(50 + 300 * rng.NextDouble()));
                noYaw &= c.yaw == 0f && c.pitch >= -0.5f - 1e-6f && c.pitch <= 1f && Mathf.Abs(c.roll) <= 0.6f + 1e-6f
                         && !float.IsNaN(c.pitch) && !float.IsNaN(c.roll);
            }
            Check(noYaw, "G3", "200 random aims: no mouse yaw, pitch within [-0.5, 1], |roll| <= 0.6, finite");
            MavPilotCommand degenerate = Mouse(Vector3.zero, 0f, 170f);
            Check(degenerate.pitch == 0f && degenerate.roll == 0f, "G3", "a degenerate (zero) aim gives neutral stick");
        }

        // ------------------------------------------------------------------ [G4] / [G5]

        private static MavF16NescMouseAimPilotCommandSource ProbeSource(List<GameObject> created)
        {
            GameObject go = new GameObject("g-mouse-source");
            go.hideFlags = HideFlags.HideAndDontSave;
            created.Add(go);
            MavF16NescMouseAimPilotCommandSource s = go.AddComponent<MavF16NescMouseAimPilotCommandSource>();
            s.injectAim = true;
            s.injectedAimWorldPoint = new Vector3(0f, 0f, 1000f);
            s.injectKeys = true;
            return s;
        }

        private static void KeyOverride()
        {
            report.AppendLine();
            report.AppendLine("[G4] Key override and blend back");
            List<GameObject> created = new List<GameObject>();
            try
            {
                MavF16NescMouseAimPilotCommandSource s = ProbeSource(created);
                MavPilotCommand c;
                s.injectedPitchKeyAxis = 1f;
                for (int i = 0; i < 50; i++) s.StepKeysAndLever(0.02f);
                s.TryGetCommand(out c);
                Check(c.pitch > 0.99f && s.debugKeyWeights.x > 0.99f, "G4", "W held 1 s: the key owns pitch (" + F(c.pitch) + ")");
                s.injectedPitchKeyAxis = 0f;
                s.injectedRollKeyAxis = -1f;
                for (int i = 0; i < 50; i++) s.StepKeysAndLever(0.02f);
                s.TryGetCommand(out c);
                Check(Mathf.Abs(c.pitch) < 1e-3f && c.roll < -0.99f, "G4", "W released, A held: pitch back to the mouse (" + F(c.pitch) + "), roll left from the key (" + F(c.roll) + ")");
                s.injectedRollKeyAxis = 0f;
                s.injectedYawKeyAxis = 1f;
                for (int i = 0; i < 50; i++) s.StepKeysAndLever(0.02f);
                s.TryGetCommand(out c);
                Check(c.yaw > 0.99f && Mathf.Abs(c.roll) < 1e-3f, "G4", "E held: pedal right from the key (" + F(c.yaw) + "); roll back to the mouse");
            }
            finally
            {
                Destroy(created);
            }
        }

        private static void SourceContract()
        {
            report.AppendLine();
            report.AppendLine("[G5] Mouse source contract");
            List<GameObject> created = new List<GameObject>();
            try
            {
                MavF16NescMouseAimPilotCommandSource s = ProbeSource(created);
                Check(s.IsOperationalCommandSource && s.SignalLossPolicy == MavCommandSignalLossPolicy.NeutralCommand, "G5",
                    "declared operational; signal loss -> neutral command");
                s.leverPercent = 105f;
                MavPilotCommand c;
                s.TryGetCommand(out c);
                Check(Mathf.Abs(c.throttle01 - 0.75f) < 1e-6f, "G5", "the command's throttle is the lever mapping (105 % -> 0.75)");
                s.enabled = false;
                Check(!s.HasCommandSignal, "G5", "disabled: no command signal");
            }
            finally
            {
                Destroy(created);
            }
        }

        // ------------------------------------------------------------------ [G6]

        private static void MouseAimRig()
        {
            report.AppendLine();
            report.AppendLine("[G6] MouseAim rig wiring");
            List<GameObject> created = new List<GameObject>();
            try
            {
                MavF16NescPilotRig rig = MavF16NescPilotRig.Create("g6-rig", MavF16NescCommandSourceKind.MouseAim, false);
                rig.gameObject.hideFlags = HideFlags.HideAndDontSave;
                created.Add(rig.gameObject);
                rig.gameObject.AddComponent<MavKeyboardPilotCommandSource>();
                rig.EnsureStack();
                int enabledSources = 0;
                foreach (MavPilotCommandSourceBase src in rig.GetComponents<MavPilotCommandSourceBase>())
                    if (src.enabled) enabledSources++;
                MavF16NescMouseAimPilotCommandSource mouse = rig.commandSource as MavF16NescMouseAimPilotCommandSource;
                Check(mouse != null && enabledSources == 1 && rig.body.pilotCommandSource == mouse && rig.law.commandSource == mouse,
                    "G6", "exactly one enabled command source (a stray keyboard source is disabled); body and law read the mouse source");
                Check(mouse != null && mouse.body == rig.body && mouse.law == rig.law, "G6", "the mouse source reads its own body and law");
            }
            finally
            {
                Destroy(created);
            }
        }

        // ------------------------------------------------------------------ [G7]

        private static void SpawnTrim()
        {
            report.AppendLine();
            report.AppendLine("[G7] Game spawn trim and envelope");
            string reason;
            bool inside = MavF16NescTrimReference.IsInsideGameSpawnEnvelope(MavF16NescGameEntry.SpawnAltitudeM, MavF16NescGameEntry.SpawnTrueAirspeedMps, out reason);
            MavTrimResult trim = MavF16NescTrimReference.SolveSpawnTrim(MavF16NescGameEntry.SpawnAltitudeM, MavF16NescGameEntry.SpawnTrueAirspeedMps);
            string usable;
            bool ok = MavF16NescTrimReference.IsUsableForSpawn(trim, out usable);
            Check(inside && ok, "G7", "1 500 m / 165 m/s is inside the envelope (" + reason + ") and trims: alpha " + F(trim.alphaDeg)
                + " deg, elevator " + F(trim.elevatorDeg) + " deg, throttle " + F(trim.throttle01) + " (" + usable + ")");
            string r1, r2, r3;
            Check(!MavF16NescTrimReference.IsInsideGameSpawnEnvelope(1500f, 200f, out r1)
                  && !MavF16NescTrimReference.IsInsideGameSpawnEnvelope(0f, 165f, out r2)
                  && !MavF16NescTrimReference.IsInsideGameSpawnEnvelope(16000f, 165f, out r3), "G7",
                "refused: Mach above 0.55, altitude at the ground, altitude above the thrust tables");
            MavTrimResult a = MavF16NescTrimReference.SolveSpawnTrim();
            MavTrimResult b = MavF16NescTrimReference.SolveStraightAndLevel(MavF16NescTrimReference.Case11AltitudeM, MavF16NescTrimReference.Case11TrueAirspeedMps);
            Check(a.alphaDeg == b.alphaDeg && a.elevatorDeg == b.elevatorDeg && a.throttle01 == b.throttle01, "G7",
                "the default case-11 spawn trim is unchanged (bit-identical to the explicit case-11 solve)");
        }

        // ------------------------------------------------------------------ [G8]

        private static void Follower()
        {
            report.AppendLine();
            report.AppendLine("[G8] Render follower interpolation");
            Check(MavF16NescRenderPoseFollower.InterpolationFraction(1f, 1f, 0.02f) == 0f
                  && Mathf.Abs(MavF16NescRenderPoseFollower.InterpolationFraction(1.01f, 1f, 0.02f) - 0.5f) < 1e-4f
                  && MavF16NescRenderPoseFollower.InterpolationFraction(1.05f, 1f, 0.02f) == 1f
                  && MavF16NescRenderPoseFollower.InterpolationFraction(0.9f, 1f, 0.02f) == 0f
                  && MavF16NescRenderPoseFollower.InterpolationFraction(1f, 1f, 0f) == 1f, "G8",
                "fraction = (now - last fixed time)/dt clamped to 0..1 (0 at the step, 0.5 half way, 1 at and past dt; dt 0 -> 1)");
            bool o1, o2, o3;
            float a = MavF16NescRenderPoseFollower.SegmentFraction(0.25f, out o1);
            float b = MavF16NescRenderPoseFollower.SegmentFraction(-0.25f, out o2);
            float c = MavF16NescRenderPoseFollower.SegmentFraction(-0.999f, out o3);
            Check(!o1 && Mathf.Abs(a - 0.25f) < 1e-6f && o2 && Mathf.Abs(b - 0.75f) < 1e-6f && o3 && c < 0.01f, "G8",
                "a fixed clock ahead of the frame clock (raw < 0) renders the older segment at raw + 1, so the pose never freezes and jumps");
        }

        // ------------------------------------------------------------------ [G9]

        private static void PrefabStructure()
        {
            report.AppendLine();
            report.AppendLine("[G9] Standalone prefab structure (judder fix)");
            GameObject prefab = PrefabLoader != null ? PrefabLoader() : null;
            if (prefab == null)
            {
                Check(false, "G9", "the NESC prefab was not found");
                return;
            }

            MavF16NescPilotRig rig = prefab.GetComponent<MavF16NescPilotRig>();
            MavF16NescRenderPoseFollower follower = prefab.GetComponentInChildren<MavF16NescRenderPoseFollower>(true);
            Check(rig != null && follower != null && rig.renderFollower == follower && follower.detachOnAwake
                  && follower.physicsTarget == prefab.transform, "G9", "the rig snaps a detaching render follower that targets the physics root");
            bool outside = false;
            foreach (Camera c in prefab.GetComponentsInChildren<Camera>(true))
                outside |= !c.transform.IsChildOf(follower.transform);
            foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true))
                outside |= !r.transform.IsChildOf(follower.transform);
            Check(!outside && prefab.GetComponentsInChildren<Camera>(true).Length == 1, "G9",
                "the one camera and every renderer sit under the render follower, none on the 50 Hz physics root");
        }

        // ------------------------------------------------------------------ helpers

        private static void Destroy(List<GameObject> created)
        {
            for (int i = created.Count - 1; i >= 0; i--)
                if (created[i] != null)
                    UnityEngine.Object.DestroyImmediate(created[i]);
        }

        private static string F(float v)
        {
            return v.ToString("F4", CultureInfo.InvariantCulture);
        }

        private static void Check(bool ok, string tag, string message)
        {
            if (ok) passed++; else failed++;
            report.AppendLine("  " + (ok ? "PASS" : "FAIL") + " [" + tag + "] " + message);
        }
    }
}
#endif
