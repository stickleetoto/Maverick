using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using MaverickFresh.FlightDynamics.F15;
using MaverickFresh.FlightDynamics.F16Nesc;
using Object = UnityEngine.Object;

namespace MaverickFresh.FlightDynamics.Validation
{
    /// <summary>
    /// NESC F-16 PILOT V1 - deterministic Play Mode flight test.
    ///
    /// Flies <see cref="MavF16NescPilotRig"/> - the rig a human flies - through real Unity physics from the NESC
    /// spawn trim, with scripted normalized pilot commands (no keyboard, camera or UI):
    ///   S1/S2  a 60-s hands-off hold, twice (mechanics every step; drift reported; the two runs bit-identical = S9)
    ///   HUMAN  the human prefab (keyboard source, no key pressed) holding the trim for 5 s
    ///   S3     pitch: +0.3 stick (about 3.4 g demanded) for 3 s and -0.15 stick for 2 s
    ///   S4     roll: +/-0.5 stick for 2 s, then release
    ///   S5     pedal: +0.5 for 2 s (nose-right, negative sideslip), then release
    ///   S6     throttle idle -> MIL -> MAX: thrust equals the NESC table at the actual throttle, same step
    ///   S7     Mach governor: MAX throttle level for 90 s, and a push-over dive at MAX
    ///   S8     tampering (a second aerodynamic model added in flight): Fault, no further loads
    ///   S10    an armed F-15 pilot rig blocks the NESC entry
    ///
    /// Gates are sign, finiteness, ownership, a single load application per step, decay after release, the
    /// table match and the governor's behaviour - never "looks right". Bounds that are not physics (hold drift,
    /// response magnitudes) are reported with the number, and gated only loosely as a sanity floor.
    ///
    /// NESC MODEL + MAVERICK CONTROL LAW. NOT the F-16 FLCS.
    ///
    /// DETERMINISM: Time.captureFramerate = 50, fixedDeltaTime 0.02, a fixed run order, a fresh rig per run built
    /// one physics step before it starts. Runs at -600, before the rig (-500), the ownership authority (-400), the
    /// law (-300), the actuator (-200) and the body (-100).
    /// </summary>
    [DefaultExecutionOrder(-600)]
    public sealed class MavF16NescPilotFlightValidationRunner : MonoBehaviour
    {
        public static bool Finished;
        public static int Passed;
        public static int Failed;
        public static string Report = "";

        /// <summary>The human prefab, handed over by the editor driver (statics do not survive the domain reload).</summary>
        public static GameObject PrefabToTest;
        public static string PrefabPath = "(none)";

        public const int CaptureFramerate = 50;
        public const float Dt = 0.02f;

        private enum Kind { Hold, HumanPrefab, Pulse, Throttle, MachLevel, Dive, Tamper, F15Block }

        private sealed class Run
        {
            public string id;
            public Kind kind;
            public int steps;
            public float pitch, roll, yaw;
            public float pulseFrom, pulseTo;
            public float pitch2, pulse2From, pulse2To;

            public MavF16NescPilotRig rig;
            public GameObject human;
            public MavF15PilotControlledRig f15;
            public int step;
            public bool started;
            public string failure;

            public int lastLoadApplications;
            public bool oneLoadPerStep = true;
            public bool finite = true;
            public bool ownerHeld = true;
            public bool gravityOk = true;
            public float trimThrottle;

            public Vector3 startPosition;
            public float startSpeed, startThetaDeg;
            public float maxNz = float.NegativeInfinity, minNz = float.PositiveInfinity, maxAlpha = float.NegativeInfinity;
            public float maxP = float.NegativeInfinity, minP = float.PositiveInfinity, minBeta = float.PositiveInfinity, maxBeta = float.NegativeInfinity;
            public float endNz, endP, endBeta, endPWindowMax, endBetaWindowMax, endNzWindowMax;
            public float peakMach, maxBank;
            public bool governorConsistent = true, thrustMatches = true, throttleLimitedSeen, pitchRaisedSeen;
            public float worstThrustRel;
            public int faultStep = -1, loadsAfterFault;
            public Vector3 finalPosition, finalVelocity;
            public Quaternion finalRotation;
            public string note = "";
        }

        private readonly List<Run> runs = new List<Run>();
        private readonly StringBuilder report = new StringBuilder(16384);
        private int runIndex, phase;
        private bool completeDone;
        private float savedFixedDeltaTime;
        private int savedCaptureFramerate;

        public static void Clear()
        {
            Finished = false;
            Passed = 0;
            Failed = 0;
            Report = "";
        }

        private void Awake()
        {
            Clear();
            savedFixedDeltaTime = Time.fixedDeltaTime;
            savedCaptureFramerate = Time.captureFramerate;
            Time.captureFramerate = CaptureFramerate;
            Time.fixedDeltaTime = Dt;

            runs.Add(new Run { id = "S1 HOLD 60 s (A)", kind = Kind.Hold, steps = Steps(60f) });
            runs.Add(new Run { id = "S9 HOLD 60 s (B, determinism)", kind = Kind.Hold, steps = Steps(60f) });
            runs.Add(new Run { id = "HUMAN PREFAB hold 5 s", kind = Kind.HumanPrefab, steps = Steps(5f) });
            runs.Add(new Run { id = "S3 PITCH +0.3 / -0.15", kind = Kind.Pulse, steps = Steps(16f), pitch = 0.3f, pulseFrom = 2f, pulseTo = 5f, pitch2 = -0.15f, pulse2From = 10f, pulse2To = 12f });
            runs.Add(new Run { id = "S4 ROLL +0.5", kind = Kind.Pulse, steps = Steps(10f), roll = 0.5f, pulseFrom = 2f, pulseTo = 4f });
            runs.Add(new Run { id = "S4 ROLL -0.5", kind = Kind.Pulse, steps = Steps(10f), roll = -0.5f, pulseFrom = 2f, pulseTo = 4f });
            runs.Add(new Run { id = "S5 PEDAL +0.5", kind = Kind.Pulse, steps = Steps(12f), yaw = 0.5f, pulseFrom = 2f, pulseTo = 4f });
            runs.Add(new Run { id = "S6 THROTTLE idle-MIL-MAX", kind = Kind.Throttle, steps = Steps(8f) });
            runs.Add(new Run { id = "S7 MACH GOVERNOR level MAX 90 s", kind = Kind.MachLevel, steps = Steps(90f) });
            runs.Add(new Run { id = "S7 MACH GOVERNOR dive at MAX", kind = Kind.Dive, steps = Steps(40f) });
            runs.Add(new Run { id = "S8 TAMPER (second aero model)", kind = Kind.Tamper, steps = Steps(3f) });
            runs.Add(new Run { id = "S10 ARMED F-15 BLOCKS ENTRY", kind = Kind.F15Block, steps = Steps(1f) });
        }

        private static int Steps(float seconds)
        {
            return Mathf.RoundToInt(seconds / Dt);
        }

        private void FixedUpdate()
        {
            if (completeDone)
                return;

            if (runIndex >= runs.Count)
            {
                completeDone = true;
                Complete();
                return;
            }

            Run run = runs[runIndex];
            try
            {
                if (phase == 0)
                {
                    Build(run);
                    phase = 1;
                    return;
                }

                if (phase == 1)
                {
                    // The F-15 rig starts itself on its own first physics step (after this runner's turn):
                    // the NESC entry is attempted one step later, when it is armed.
                    if (run.kind != Kind.F15Block)
                        Begin(run);
                    phase = 2;
                    if (run.failure != null)
                        FinishRun(run);
                    return;
                }

                if (run.kind == Kind.F15Block)
                {
                    Begin(run);
                    FinishRun(run);
                    return;
                }

                Continue(run);
            }
            catch (Exception e)
            {
                run.failure = "exception: " + e.GetType().Name + ": " + e.Message;
                FinishRun(run);
            }
        }

        private void Build(Run run)
        {
            if (run.kind == Kind.F15Block)
            {
                run.f15 = MavF15PilotControlledRig.Create("nesc-s10-f15", MavF15PilotCommandSourceKind.Scripted, true);
                return;
            }

            if (run.kind == Kind.HumanPrefab && PrefabToTest != null)
            {
                run.human = Instantiate(PrefabToTest);
                run.human.name = "nesc-human-prefab";
                run.rig = run.human.GetComponent<MavF16NescPilotRig>();
                run.rig.startOnFirstPhysicsStep = false;
                return;
            }

            run.rig = MavF16NescPilotRig.Create("nesc-" + runIndex, MavF16NescCommandSourceKind.Scripted, false);
        }

        private void Begin(Run run)
        {
            if (run.kind == Kind.F15Block)
            {
                // The F-15 rig started itself on the previous step; it must be armed now.
                bool f15Armed = run.f15 != null && run.f15.debugStartSucceeded && run.f15.body.ArmedForLiveFlight;
                MavF16NescPilotRig nesc = MavF16NescPilotRig.Create("nesc-s10", MavF16NescCommandSourceKind.Scripted, false);
                bool refused = !nesc.StartFromTrim();
                run.note = "F-15 armed " + f15Armed + "; NESC start refused " + refused + " (" + Shorten(nesc.debugStartStatus) + ")";
                if (!f15Armed || !refused || nesc.body.ArmedForLiveFlight)
                    run.failure = "an armed F-15 pilot rig did not block the NESC entry";
                Object.Destroy(nesc.gameObject);
                return;
            }

            if (run.rig == null)
            {
                run.failure = "no rig";
                return;
            }

            if (!run.rig.StartFromTrim())
            {
                run.failure = "start refused: " + run.rig.debugStartStatus;
                return;
            }

            run.started = true;
            run.trimThrottle = run.rig.debugSpawnTrim.throttle01;
            run.lastLoadApplications = run.rig.body.debugLoadApplications;
            run.startPosition = run.rig.transform.position;
            run.startSpeed = run.rig.body3d.linearVelocity.magnitude;
            run.startThetaDeg = PitchDeg(run.rig.transform.rotation);
            SetCommand(run, 0);
        }

        private void Continue(Run run)
        {
            MavF16NescPilotRig rig = run.rig;
            MavSixDoFBody body = rig.body;

            // What the previous step did.
            int loads = body.debugLoadApplications;
            bool faulted = run.faultStep >= 0;
            if (!faulted && loads - run.lastLoadApplications != 1)
                run.oneLoadPerStep = false;
            if (faulted)
                run.loadsAfterFault += loads - run.lastLoadApplications;
            run.lastLoadApplications = loads;

            if (!faulted && (rig.ownership == null || rig.ownership.owner != MavFlightPhysicsOwner.F16NescPilotControlled || !body.ArmedForLiveFlight))
                run.ownerHeld = false;
            if (!faulted && (rig.body3d.useGravity || !body.debugEnvironment.OwnsGravityThroughLoadSet
                             || body.debugEnvironment.loadSetGravityMps2 != 9.80665f
                             || rig.ownership.EffectiveGravityAccelerationWorld != Vector3.down * 9.80665f
                             || rig.body3d.linearDamping != 0f || rig.body3d.angularDamping != 0f))
                run.gravityOk = false;

            MavFlightState s = body.debugState;
            if (!Finite(rig.transform.position) || !Finite(rig.body3d.linearVelocity) || !Finite(rig.body3d.angularVelocity)
                || float.IsNaN(s.alphaRad) || float.IsNaN(s.mach))
                run.finite = false;

            float t = run.step * Dt;
            float nz = s.specificForceValid ? s.LoadFactorNz : 1f;
            float pDeg = s.aeroBodyRatesRadSec.x * Mathf.Rad2Deg;
            float betaDeg = s.BetaDeg;
            if (t > 0.5f)
            {
                run.maxNz = Mathf.Max(run.maxNz, nz);
                run.minNz = Mathf.Min(run.minNz, nz);
                run.maxAlpha = Mathf.Max(run.maxAlpha, s.AlphaDeg);
                run.maxP = Mathf.Max(run.maxP, pDeg);
                run.minP = Mathf.Min(run.minP, pDeg);
                run.minBeta = Mathf.Min(run.minBeta, betaDeg);
                run.maxBeta = Mathf.Max(run.maxBeta, betaDeg);
            }
            if (t >= run.steps * Dt - 1f)
            {
                run.endNzWindowMax = Mathf.Max(run.endNzWindowMax, Mathf.Abs(nz - 1f));
                run.endPWindowMax = Mathf.Max(run.endPWindowMax, Mathf.Abs(pDeg));
                run.endBetaWindowMax = Mathf.Max(run.endBetaWindowMax, Mathf.Abs(betaDeg));
            }
            run.peakMach = Mathf.Max(run.peakMach, s.mach);
            run.maxBank = Mathf.Max(run.maxBank, Mathf.Abs(BankDeg(rig.transform.rotation)));

            // Governor bookkeeping (the law's report of what it did this previous step).
            MavF16NescMachGovernorDebug g = rig.law.debugGovernor;
            if (g.throttleLimited) run.throttleLimitedSeen = true;
            if (g.pitchRaised) run.pitchRaisedSeen = true;
            if (g.beyondModelMach != (g.mach > MavF16NescPilotIdentity.ModelMachLimit))
                run.governorConsistent = false;
            if (g.mach > 0.55f + 1e-4f && (run.kind == Kind.MachLevel || run.kind == Kind.Dive) && !g.throttleLimited && rig.actuator.actual.throttle01 > g.throttleCeiling01 + 1e-5f)
                run.governorConsistent = false;

            // Thrust equals the NESC table at the actual throttle, altitude and Mach of the same step.
            if (!faulted && run.step > 0)
            {
                double expected = MavF16NescThrust.SteadyThrustLbf(rig.thrust.debugPwrPercent, rig.thrust.debugAltitudeFt, rig.thrust.debugMach);
                // Scale floor 1 000 lbf: NESC idle thrust passes through zero (the table has negative idle values),
                // where a pure relative measure of the float32 debug fields is meaningless. History: the first run
                // used max(1, T) and failed at 3.2e-5 near zero idle thrust; every other run was ~1e-7.
                double rel = Math.Abs(rig.thrust.debugThrustLbf - expected) / Math.Max(1000.0, Math.Abs(expected));
                run.worstThrustRel = Math.Max(run.worstThrustRel, (float)rel);
                if (rel > 1e-5 || Math.Abs(rig.thrust.debugPwrPercent - 100f * rig.actuator.actual.throttle01) > 1e-3f)
                    run.thrustMatches = false;
            }

            if (run.kind == Kind.Tamper && run.step == Steps(1f) && run.faultStep < 0)
            {
                rig.gameObject.AddComponent<F16.MavF16AeroModel>();
                run.faultStep = run.step;
            }

            run.step++;
            if (run.step >= run.steps)
            {
                run.finalPosition = rig.transform.position;
                run.finalVelocity = rig.body3d.linearVelocity;
                run.finalRotation = rig.transform.rotation;
                run.endNz = nz;
                run.endP = pDeg;
                run.endBeta = betaDeg;
                FinishRun(run);
                return;
            }

            SetCommand(run, run.step);
        }

        private void SetCommand(Run run, int stepIndex)
        {
            MavManualPilotCommandSource src = run.rig.commandSource as MavManualPilotCommandSource;
            if (src == null)
                return;   // the human prefab's keyboard source: no key pressed in batch

            float t = stepIndex * Dt;
            MavPilotCommand c = MavPilotCommand.Neutral;
            c.throttle01 = run.trimThrottle;
            switch (run.kind)
            {
                case Kind.Pulse:
                    if (t >= run.pulseFrom && t < run.pulseTo) { c.pitch = run.pitch; c.roll = run.roll; c.yaw = run.yaw; }
                    if (t >= run.pulse2From && t < run.pulse2To) c.pitch = run.pitch2;
                    break;
                case Kind.Throttle:
                    if (t >= 2f && t < 4f) c.throttle01 = 0f;
                    else if (t >= 4f && t < 6f) c.throttle01 = 0.5f;
                    else if (t >= 6f) c.throttle01 = 1f;
                    break;
                case Kind.MachLevel:
                    c.throttle01 = 1f;
                    break;
                case Kind.Dive:
                    c.throttle01 = 1f;
                    if (t >= 1f && t < 2.5f) c.pitch = -0.5f;
                    break;
            }

            src.command = c;
            src.commandAvailable = true;
        }

        private void FinishRun(Run run)
        {
            if (run.rig != null && run.rig.gameObject != null) Object.Destroy(run.rig.gameObject);
            if (run.human != null) Object.Destroy(run.human);
            if (run.f15 != null) Object.Destroy(run.f15.gameObject);
            runIndex++;
            phase = 0;
        }

        // ================================================================== results

        private void Complete()
        {
            report.AppendLine("NESC F-16 pilot-controlled V1 - Play Mode flight test (" + MavF16NescPilotIdentity.ConfigurationId + ")");
            report.AppendLine("Unity " + Application.unityVersion + ", fixedDeltaTime " + Dt.ToString("R", CultureInfo.InvariantCulture)
                + ", captureFramerate " + CaptureFramerate + "; human prefab: " + PrefabPath);
            report.AppendLine("NESC model + Maverick control law (MAVERICK_TUNED_NON_AUTHORITATIVE). NOT the F-16 FLCS.");
            report.AppendLine();

            foreach (Run r in runs)
            {
                report.AppendLine("[" + r.id + "]" + (r.failure != null ? " FAILURE: " + r.failure : ""));
                if (r.kind == Kind.F15Block)
                {
                    Check(r.failure == null, "S10", "an armed F-15 pilot-controlled rig blocks the NESC pilot entry; nothing armed (" + r.note + ")");
                    continue;
                }

                if (!r.started)
                {
                    Check(false, "M", r.id + ": did not start");
                    continue;
                }

                bool mech = r.oneLoadPerStep && r.finite && r.ownerHeld && r.gravityOk;
                if (r.kind != Kind.Tamper)
                    Check(mech, "M", r.id + ": owner F16NescPilotControlled and armed every step, exactly one load application per step, gravity g0 9.80665 in the load set once and the effective gravity equals it (Rigidbody gravity off), zero Unity damping, all finite");
                Check(r.thrustMatches, "T", r.id + ": thrust == NESC table at the actual throttle, altitude and Mach (worst |d| / max(1000 lbf, T) " + E(r.worstThrustRel) + ")");

                Vector3 dPos = r.finalPosition - r.startPosition;
                switch (r.kind)
                {
                    case Kind.Hold:
                        float dV = r.finalVelocity.magnitude - r.startSpeed;
                        float dTheta = PitchDeg(r.finalRotation) - r.startThetaDeg;
                        report.AppendLine("  REPORT hold 60 s: dV " + F(dV) + " m/s, dh " + F(dPos.y) + " m, dtheta " + F(dTheta) + " deg, max bank " + F(r.maxBank)
                            + " deg, nz " + F(r.minNz) + ".." + F(r.maxNz));
                        Check(Mathf.Abs(dV) < 10f && Mathf.Abs(dPos.y) < 150f && r.maxBank < 5f, "S2",
                            r.id + ": hands-off from the trim stays near it (|dV| < 10 m/s, |dh| < 150 m, bank < 5 deg - sanity floor, numbers above)");
                        break;
                    case Kind.HumanPrefab:
                        Check(PrefabToTest != null, "H", "the human prefab exists and was flown (" + PrefabPath + ")");
                        report.AppendLine("  REPORT human prefab 5 s: dh " + F(dPos.y) + " m, dV " + F(r.finalVelocity.magnitude - r.startSpeed) + " m/s");
                        break;
                    case Kind.Pulse:
                        if (r.pitch != 0f)
                        {
                            Check(r.maxNz > 2.0f && r.maxAlpha < 25f, "S3", r.id + ": +0.3 stick pulls (peak nz " + F(r.maxNz) + " g > 2) with alpha below 25 deg (peak " + F(r.maxAlpha) + ")");
                            Check(r.minNz < 0.8f, "S3", r.id + ": -0.15 stick pushes (min nz " + F(r.minNz) + " g < 0.8)");
                            Check(r.endNzWindowMax < 0.3f, "S3", r.id + ": back near 1 g after release (last second |nz - 1| <= " + F(r.endNzWindowMax) + ")");
                        }
                        else if (r.roll != 0f)
                        {
                            float peak = r.roll > 0f ? r.maxP : -r.minP;
                            Check(peak > 20f, "S4", r.id + ": rolls the commanded way (peak roll rate " + F(peak) + " deg/s in the stick direction > 20)");
                            Check(r.endPWindowMax < 5f, "S4", r.id + ": roll rate decays after release (last second |p| <= " + F(r.endPWindowMax) + " deg/s)");
                            report.AppendLine("  REPORT max bank " + F(r.maxBank) + " deg");
                        }
                        else
                        {
                            Check(r.minBeta < -1f, "S5", r.id + ": right pedal gives negative sideslip (min beta " + F(r.minBeta) + " deg < -1)");
                            Check(r.endBetaWindowMax < 1f, "S5", r.id + ": sideslip decays after release (last second |beta| <= " + F(r.endBetaWindowMax) + " deg)");
                        }
                        break;
                    case Kind.Throttle:
                        Check(r.thrustMatches, "S6", r.id + ": idle, MIL and MAX each produce the table thrust in the same step");
                        break;
                    case Kind.MachLevel:
                        report.AppendLine("  REPORT peak Mach " + F3(r.peakMach) + "; governor throttle limiting seen " + r.throttleLimitedSeen);
                        Check(r.peakMach <= 0.605f && r.throttleLimitedSeen && r.governorConsistent, "S7",
                            r.id + ": MAX throttle in level flight is held at or below Mach 0.605 by the governor (peak " + F3(r.peakMach) + ")");
                        break;
                    case Kind.Dive:
                        report.AppendLine("  REPORT dive at MAX: peak Mach " + F3(r.peakMach) + "; governor nose-up seen " + r.pitchRaisedSeen
                            + " (the governor cannot guarantee Mach 0.6 in a dive; the excess is flagged, not hidden)");
                        Check(r.governorConsistent && r.throttleLimitedSeen, "S7", r.id + ": governor limits throttle above Mach 0.55 and flags 'beyond Mach 0.6' exactly when Mach > 0.6");
                        break;
                    case Kind.Tamper:
                        Check(r.faultStep >= 0 && r.loadsAfterFault == 0, "S8",
                            r.id + ": after a second aerodynamic model appears the owner faults and the body applies no further load (" + r.loadsAfterFault + " after the tamper step)");
                        break;
                }
            }

            // S9: determinism, the two holds bit-identical.
            Run a = runs[0], b = runs[1];
            bool identical = a.started && b.started && a.finalPosition - a.startPosition == b.finalPosition - b.startPosition
                && a.finalVelocity == b.finalVelocity && a.finalRotation == b.finalRotation;
            Check(identical, "S9", "two 60-s holds from fresh rigs end bit-identical (relative position, velocity, rotation)");

            report.AppendLine();
            report.AppendLine("RESULT: " + (Failed == 0 ? "PASS" : "FAIL") + " passed=" + Passed + " failed=" + Failed);
            Report = report.ToString();

            Time.fixedDeltaTime = savedFixedDeltaTime;
            Time.captureFramerate = savedCaptureFramerate;
            Finished = true;
        }

        private void Check(bool ok, string tag, string message)
        {
            if (ok) Passed++; else Failed++;
            report.AppendLine("  " + (ok ? "PASS" : "FAIL") + " [" + tag + "] " + message);
        }

        private static float PitchDeg(Quaternion q)
        {
            Vector3 fwd = q * Vector3.forward;
            return Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg;
        }

        private static float BankDeg(Quaternion q)
        {
            Vector3 right = q * Vector3.right;
            return Mathf.Asin(Mathf.Clamp(-right.y, -1f, 1f)) * Mathf.Rad2Deg;
        }

        private static bool Finite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsInfinity(v.x) && !float.IsNaN(v.y) && !float.IsInfinity(v.y) && !float.IsNaN(v.z) && !float.IsInfinity(v.z);
        }

        private static string F(float v) { return v.ToString("F2", CultureInfo.InvariantCulture); }
        private static string F3(float v) { return v.ToString("F3", CultureInfo.InvariantCulture); }
        private static string E(float v) { return v.ToString("0.###E+0", CultureInfo.InvariantCulture); }

        private static string Shorten(string s)
        {
            return string.IsNullOrEmpty(s) ? "" : (s.Length <= 160 ? s : s.Substring(0, 160) + "...");
        }
    }
}
