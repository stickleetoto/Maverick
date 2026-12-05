#if UNITY_EDITOR
using System;
using System.Globalization;
using System.Text;
using UnityEngine;
using MaverickFresh.FlightDynamics.F16;
using MaverickFresh.FlightDynamics.F16Nesc;
using MaverickFresh.FlightDynamics.Sim;

namespace MaverickFresh.FlightDynamics.Validation
{
    /// <summary>
    /// Edit-mode validation of the War-Thunder-style simulation layers on the NESC F-16 (pure functions and small
    /// component seams; nothing is flown here - the Play Mode suite flies them):
    ///   [W1] pilot G tolerance   [W2] instructor           [W3] structural limits   [W4] air data (CAS)
    ///   [W5] provisional Mach    [W6] ground law            [W7] landing gear math   [W8] ground-reaction load channel
    ///   [W9] weapons math        [W10] Mach governor modes  [W11] ground mouse mapping
    /// </summary>
    public static class MavF16WtSimValidation
    {
        private static int passed, failed;
        private static StringBuilder report;

        public static string RunAll(out int passedCount, out int failedCount)
        {
            passed = failed = 0;
            report = new StringBuilder(8192);
            report.AppendLine("NESC F-16 War-Thunder-style simulation layers - edit-mode validation");
            Action[] parts = { GTolerance, Instructor, Structural, AirData, MachEffects, GroundLaw, GearMath, LoadChannel, WeaponsMath, Governor, GroundMouse };
            foreach (Action part in parts)
            {
                try { part(); }
                catch (Exception ex) { Check(false, "EXC", "unexpected exception in " + part.Method.Name + ": " + ex); }
            }

            report.AppendLine();
            report.AppendLine("RESULT: " + (failed == 0 ? "PASS" : "FAIL") + " passed=" + passed + " failed=" + failed);
            passedCount = passed;
            failedCount = failed;
            return report.ToString();
        }

        // ------------------------------------------------------------------ [W1]

        private static MavPilotGToleranceState Hold(MavPilotGToleranceState s, float gz, float seconds, MavPilotGToleranceSettings k)
        {
            int n = Mathf.RoundToInt(seconds / 0.02f);
            for (int i = 0; i < n; i++)
                MavPilotGTolerance.Step(ref s, gz, 0.02f, k);
            return s;
        }

        private static void GTolerance()
        {
            Section("[W1] Pilot G tolerance (CGEM structure; Maverick tuning)");
            MavPilotGToleranceSettings k = MavPilotGToleranceSettings.Default();

            MavPilotGToleranceState s = Hold(MavPilotGToleranceState.Rested(), 1f, 60f, k);
            Check(s.retinaReserve01 == 1f && s.consciousnessReserve01 == 1f && !s.gloc && s.Greyout01 == 0f, "W1", "60 s at 1 g: reserves stay full, no symptoms");

            s = Hold(MavPilotGToleranceState.Rested(), 6f, 60f, k);
            Check(s.Blackout01 == 0f && !s.gloc, "W1", "60 s at 6 g (suit and straining): no blackout, no G-LOC (retina " + F(s.retinaReserve01) + ")");

            float sustainable = MavPilotGTolerance.SustainableG(k);
            Check(Mathf.Abs(sustainable - 7.5f) < 0.15f, "W1", "sustainable G (flow = demand, full protection) " + F(sustainable) + " ~ 7.5 g");

            s = MavPilotGToleranceState.Rested();
            float tGrey = -1f, tBlack = -1f, tLoc = -1f;
            for (int i = 1; i <= 1500; i++)
            {
                MavPilotGTolerance.Step(ref s, 9f, 0.02f, k);
                float t = i * 0.02f;
                if (tGrey < 0f && s.Greyout01 > 0f) tGrey = t;
                if (tBlack < 0f && s.Blackout01 >= 1f) tBlack = t;
                if (tLoc < 0f && s.gloc) { tLoc = t; break; }
            }
            report.AppendLine("  REPORT rapid onset to 9 g: grey-out at " + F(tGrey) + " s, full blackout at " + F(tBlack) + " s, G-LOC at " + F(tLoc) + " s");
            Check(tGrey > 0f && tGrey < tBlack && tBlack < tLoc, "W1", "9 g: grey-out, then blackout, then G-LOC, in that order");
            Check(tLoc >= 6f && tLoc <= 14f, "W1", "9 g rapid onset: G-LOC after " + F(tLoc) + " s (Whinnery & Forster 2013 mean 9.1 s; gate 6..14 s)");

            float tWake = -1f;
            for (int i = 1; i <= 1500; i++)
            {
                MavPilotGTolerance.Step(ref s, 1f, 0.02f, k);
                if (!s.gloc) { tWake = i * 0.02f; break; }
            }
            Check(tWake >= k.minimumGlocS && tWake <= 12f, "W1", "back at 1 g the pilot recovers after " + F(tWake) + " s (minimum " + F(k.minimumGlocS) + " s, reserve refilled)");

            MavPilotGToleranceState relaxed = MavPilotGToleranceState.Rested();
            MavPilotGToleranceSettings noSuit = k;
            noSuit.protectionMmHg = 0f;
            float relaxedThreshold = 0f;
            for (float g = 2f; g <= 9f; g += 0.1f)
            {
                MavPilotGToleranceState r = Hold(MavPilotGToleranceState.Rested(), g, 60f, noSuit);
                if (r.Blackout01 >= 1f) { relaxedThreshold = g; break; }
            }
            Check(relaxedThreshold > 3f && relaxedThreshold < 5f, "W1", "without suit or straining, 60 s blackout first at " + F(relaxedThreshold) + " g (relaxed tolerance ~3.5-4.7 g)");

            s = Hold(MavPilotGToleranceState.Rested(), -3f, 3f, k);
            Check(s.redout01 > 0.5f && s.Blackout01 == 0f, "W1", "3 s at -3 g: redout " + F(s.redout01) + " > 0.5, no blackout");

            MavPilotGToleranceState push = Hold(MavPilotGToleranceState.Rested(), -2f, 2f, k);
            push = Hold(push, 6f, 4f, k);
            MavPilotGToleranceState noPush = Hold(MavPilotGToleranceState.Rested(), 6f, 4f, k);
            Check(push.retinaReserve01 < noPush.retinaReserve01, "W1", "push-pull: 6 g after -2 g drains the reserve more (" + F(push.retinaReserve01) + " < " + F(noPush.retinaReserve01) + ")");

            MavPilotGToleranceState bad = MavPilotGToleranceState.Rested();
            MavPilotGTolerance.Step(ref bad, float.NaN, 0.02f, k);
            Check(!float.IsNaN(bad.retinaReserve01) && bad.retinaReserve01 == 1f, "W1", "a NaN load factor is ignored (last value held)");
        }

        // ------------------------------------------------------------------ [W2]

        private static void Instructor()
        {
            Section("[W2] Mouse-aim instructor (Maverick game assists)");
            MavF16ControlLawGains g = MavF16ControlLawGains.Default;
            MavF16NescInstructorSettings k = MavF16NescInstructorSettings.V1();

            float s5 = MavF16NescInstructor.StickForLoadFactor(5f, 1f, g);
            float sNeg = MavF16NescInstructor.StickForLoadFactor(-1f, 1f, g);
            Check(Mathf.Abs(s5 - 0.5f) < 1e-5f && Mathf.Abs(sNeg + 0.5f) < 1e-5f, "W2", "stick for 5 g = 0.5 and for -1 g = -0.5 (inverse of the law's 9 g / -3 g map)");
            Check(MavF16NescInstructor.StickForLoadFactor(20f, 1f, g) == 1f, "W2", "stick is clamped to full aft");

            Check(MavF16NescInstructor.ProtectedLoadFactor(1f, 7.5f, 9f, k) == 9f && MavF16NescInstructor.ProtectedLoadFactor(0.3f, 7.5f, 9f, k) == 7.5f,
                "W2", "G protection: 9 g with a full reserve, the sustainable 7.5 g once it is low");

            float held = 0f, pull;
            float rollRight = MavF16NescInstructor.LiftVectorRoll(new Vector3(0.3f, 0f, -0.95f).normalized, ref held, k, out pull);
            Check(rollRight > 0f && held > 0f, "W2", "aim behind and to the right: roll right (" + F(rollRight) + ")");
            float rollAcross = MavF16NescInstructor.LiftVectorRoll(new Vector3(-0.02f, -0.3f, -0.95f).normalized, ref held, k, out pull);
            Check(rollAcross > 0f, "W2", "aim swinging just across straight-below-behind: roll direction held (no flip-flop)");
            float h2 = 0f;
            MavF16NescInstructor.LiftVectorRoll(new Vector3(0f, 1f, -0.2f).normalized, ref h2, k, out pull);
            Check(pull > 0.99f, "W2", "lift vector on the aim: full pull weight");

            float tti, rec;
            Check(MavF16NescInstructor.GroundAvoidanceNeeded(200f, -80f, 250f, 0f, k, out tti, out rec), "W2", "200 m AGL, descending 80 m/s: ground avoidance (impact in " + F(tti) + " s < recovery " + F(rec) + " s)");
            Check(!MavF16NescInstructor.GroundAvoidanceNeeded(200f, -2f, 250f, 0f, k, out tti, out rec), "W2", "shallow descent: no ground avoidance");
            Check(!MavF16NescInstructor.GroundAvoidanceNeeded(200f, 20f, 250f, 0f, k, out tti, out rec), "W2", "climbing: no ground avoidance");
            float p, r;
            MavF16NescInstructor.GroundAvoidanceCommand(120f, 1f, g, k, out p, out r);
            Check(r < 0f && p == 0f, "W2", "recovery from a 120 deg right bank: roll left first, no pull while inverted");
            MavF16NescInstructor.GroundAvoidanceCommand(5f, 1f, g, k, out p, out r);
            Check(Mathf.Abs(p - MavF16NescInstructor.StickForLoadFactor(k.recoveryLoadFactorG, 1f, g)) < 1e-5f, "W2", "nearly upright: pull to the recovery G");
        }

        // ------------------------------------------------------------------ [W3]

        private static void Structural()
        {
            Section("[W3] Structural limits");
            MavStructuralLimitSettings k = MavStructuralLimitSettings.F16();
            MavStructuralState s = MavStructuralState.Intact();
            for (int i = 0; i < 500; i++) MavStructuralLimits.Step(ref s, 9f, 500f, 0.8f, 0.02f, k);
            Check(!s.failed && s.damage01 == 0f && !s.overG, "W3", "10 s at the 9 g limit: no damage");
            s = MavStructuralState.Intact();
            for (int i = 0; i < 25; i++) MavStructuralLimits.Step(ref s, 10f, 500f, 0.8f, 0.02f, k);
            Check(!s.failed && s.damage01 > 0.3f && s.overG, "W3", "0.5 s at 10 g: over-G and damage " + F(s.damage01) + ", not failed");
            s = MavStructuralState.Intact();
            MavStructuralLimits.Step(ref s, 13.6f, 500f, 0.8f, 0.02f, k);
            Check(s.failed && s.failureReason.Contains("ultimate"), "W3", "13.6 g (> 1.5 x 9): immediate failure");
            s = MavStructuralState.Intact();
            for (int i = 0; i < 500; i++) MavStructuralLimits.Step(ref s, 1f, 790f, 1.1f, 0.02f, k);
            Check(!s.failed && s.damage01 == 0f, "W3", "790 KCAS: inside the limit");
            s = MavStructuralState.Intact();
            for (int i = 0; i < 1000 && !s.failed; i++) MavStructuralLimits.Step(ref s, 1f, 900f, 1.3f, 0.02f, k);
            Check(s.failed && s.failureReason.Contains("overspeed"), "W3", "900 KCAS held: the airframe fails (" + s.failureReason + ")");
        }

        // ------------------------------------------------------------------ [W4]

        private static void AirData()
        {
            Section("[W4] Calibrated airspeed");
            float a0 = MavAirDataMath.SeaLevelSpeedOfSoundMps;
            Check(Mathf.Abs(MavAirDataMath.CalibratedAirspeedMps(0.5f, MavAirDataMath.SeaLevelPressurePa) - 0.5f * a0) < 0.05f, "W4", "sea level Mach 0.5: CAS = TAS");
            Check(Mathf.Abs(MavAirDataMath.CalibratedAirspeedMps(1.5f, MavAirDataMath.SeaLevelPressurePa) - 1.5f * a0) < 0.05f, "W4", "sea level Mach 1.5: CAS = TAS (Rayleigh branch inverted)");
            float high = MavAirDataMath.CalibratedAirspeedKnots(0.8f, 26500f);
            Check(high > 250f && high < 320f, "W4", "Mach 0.8 at about 10 km: " + F(high) + " KCAS (expected ~285)");
            Check(MavAirDataMath.CalibratedAirspeedMps(float.NaN, 1f) == 0f, "W4", "NaN input gives 0");
        }

        // ------------------------------------------------------------------ [W5]

        private static void MachEffects()
        {
            Section("[W5] Provisional Mach model");
            MavAeroCoefficients full = new MavAeroCoefficients { cx = -0.03f, cy = 0.01f, cz = -0.6f, cl = 0.002f, cm = -0.01f, cn = 0.001f };
            MavAeroCoefficients clean = new MavAeroCoefficients { cx = -0.025f, cy = 0f, cz = -0.55f, cl = 0f, cm = 0.02f, cn = 0f };
            MavAeroCoefficients at = MavF16NescMachEffects.Apply(full, clean, 0.6f, 0.05f);
            Check(at.cx == full.cx && at.cz == full.cz && at.cm == full.cm && at.cl == full.cl, "W5", "at Mach 0.6 the coefficients are returned unchanged (bit-identical)");
            MavAeroCoefficients just = MavF16NescMachEffects.Apply(full, clean, 0.6001f, 0.05f);
            Check(Mathf.Abs(just.cz - full.cz) < 1e-3f && Mathf.Abs(just.cm - full.cm) < 1e-3f, "W5", "continuous just above Mach 0.6");
            Check(MavF16NescMachEffects.ZeroLiftDragIncrement(1.1f) > 0.02f && MavF16NescMachEffects.LiftSlope(2f) < 1f
                  && MavF16NescMachEffects.ControlEffectiveness(1.5f) < 0.7f && MavF16NescMachEffects.AerodynamicCentreShiftMac(1.2f) > 0.1f,
                "W5", "transonic drag rise, supersonic lift-slope fall, control-effectiveness loss, aft centre shift");
            MavAeroCoefficients sup = MavF16NescMachEffects.Apply(full, clean, 1.2f, 0.05f);
            float liftBase = -full.cz * Mathf.Cos(0.05f) + full.cx * Mathf.Sin(0.05f);
            float dragBase = -full.cx * Mathf.Cos(0.05f) - full.cz * Mathf.Sin(0.05f);
            float liftSup = -sup.cz * Mathf.Cos(0.05f) + sup.cx * Mathf.Sin(0.05f);
            float dragSup = -sup.cx * Mathf.Cos(0.05f) - sup.cz * Mathf.Sin(0.05f);
            report.AppendLine("  REPORT M1.2: lift " + F(liftBase) + " -> " + F(liftSup) + ", drag " + F(dragBase) + " -> " + F(dragSup) + ", Cm " + F(full.cm) + " -> " + F(sup.cm));
            Check(dragSup > dragBase && sup.cm < full.cm, "W5", "Mach 1.2: more drag and a nose-down pitching increment");

            // The game aero model is the NESC model, exactly, below Mach 0.6.
            GameObject go = new GameObject("wt-aero-check");
            go.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                MavF16NescAeroModel nesc = go.AddComponent<MavF16NescAeroModel>();
                nesc.referenceGeometry = MavF16NescMassReference.CreateReferenceGeometry();
                MavF16NescGameAeroModel game = go.AddComponent<MavF16NescGameAeroModel>();
                game.nesc = nesc;
                MavFlightState state = new MavFlightState { trueAirspeedMps = 160f, mach = 0.47f, alphaRad = 0.06f, betaRad = 0.01f, aeroBodyRatesRadSec = new Vector3(0.05f, 0.02f, -0.01f) };
                MavControlInput input = new MavControlInput { elevatorDeg = -3f, aileronDeg = 2f, rudderDeg = -1f, throttle01 = 0.3f };
                MavAeroCoefficients a = nesc.Evaluate(state, input, new MavAtmosphereSample());
                MavAeroCoefficients b = game.Evaluate(state, input, new MavAtmosphereSample());
                Check(a.cx == b.cx && a.cy == b.cy && a.cz == b.cz && a.cl == b.cl && a.cm == b.cm && a.cn == b.cn && !game.debugMachEffectsActive,
                    "W5", "game aero model at Mach 0.47 = NESC model, bit for bit");
                state.mach = 1.3f;
                state.trueAirspeedMps = 400f;
                MavAeroCoefficients c = game.Evaluate(state, input, new MavAtmosphereSample());
                Check(game.debugMachEffectsActive && IsFinite(c), "W5", "game aero model at Mach 1.3: provisional increments active, finite");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // ------------------------------------------------------------------ [W6]

        private static void GroundLaw()
        {
            Section("[W6] On-ground law");
            MavControlSurfaceLimits lim = MavF16NescTrimReference.NescSurfaceLimits();
            MavF16ControlLawGains g = MavF16ControlLawGains.Default;
            MavControlInput pull = MavF16NescPilotControlLaw.GroundLaw(new MavPilotCommand { pitch = 1f, throttle01 = 0.7f }, lim, g, 0.5f);
            MavControlInput push = MavF16NescPilotControlLaw.GroundLaw(new MavPilotCommand { pitch = -1f }, lim, g, 0.5f);
            Check(pull.elevatorDeg < 0f && Mathf.Abs(pull.elevatorDeg - lim.elevatorMinDeg) < 1e-4f && pull.throttle01 == 0.7f, "W6",
                "full aft stick: full trailing-edge-up stabilator (" + F(pull.elevatorDeg) + " deg, nose up in the NESC convention), throttle passed");
            Check(push.elevatorDeg > 0f, "W6", "forward stick: trailing edge down");
            MavControlInput yawR = MavF16NescPilotControlLaw.GroundLaw(new MavPilotCommand { yaw = 1f }, lim, g, 0.5f);
            Check(Mathf.Sign(yawR.rudderDeg) == Mathf.Sign(g.surfaceSignRudder), "W6", "right pedal gives the rudder sign V01 uses for nose right (" + F(yawR.rudderDeg) + ")");
            MavControlInput rollR = MavF16NescPilotControlLaw.GroundLaw(new MavPilotCommand { roll = 1f }, lim, g, 0.5f);
            Check(Mathf.Sign(rollR.aileronDeg) == Mathf.Sign(g.surfaceSignAileron) && Mathf.Abs(rollR.aileronDeg) <= Mathf.Abs(lim.aileronMaxDeg) * 0.5f + 1e-4f,
                "W6", "roll stick on the ground: half aileron authority, V01's sign");
        }

        // ------------------------------------------------------------------ [W7]

        private static void GearMath()
        {
            Section("[W7] Landing gear math (provisional)");
            GameObject go = new GameObject("wt-gear-check");
            go.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                MavF16NescLandingGear gear = go.AddComponent<MavF16NescLandingGear>();
                float wheelbase = gear.noseAttachLocal.z - gear.leftMainAttachLocal.z;
                float track = gear.rightMainAttachLocal.x - gear.leftMainAttachLocal.x;
                Check(Mathf.Abs(wheelbase - 4.0f) < 0.05f && Mathf.Abs(track - 2.37f) < 0.05f, "W7", "wheelbase " + F(wheelbase) + " m, track " + F(track) + " m (public secondary figures ~4.0 / 2.37)");
                float noseShare = -gear.leftMainAttachLocal.z / wheelbase;
                Check(noseShare > 0.08f && noseShare < 0.2f, "W7", "static nose-wheel share " + F(noseShare * 100f) + " % (centre of mass ahead of the mains)");
                float weight = (float)MavF16NescMassReference.MassKg * 9.80665f;
                float sMain = weight * (1f - noseShare) * 0.5f / gear.mainStiffnessNPerM;
                float sNose = weight * noseShare / gear.noseStiffnessNPerM;
                Check(Mathf.Abs(sMain - sNose) < 0.03f && sMain < gear.strokeM * 0.5f, "W7", "static compressions " + F(sMain) + " / " + F(sNose) + " m: level and well inside the stroke");
                float mEff = weight / 9.80665f * (1f - noseShare) * 0.5f;
                float stab = gear.mainDampingNsPerM / mEff * 0.02f + Mathf.Pow(Mathf.Sqrt(gear.mainStiffnessNPerM / mEff) * 0.02f, 2f);
                Check(stab < 0.5f, "W7", "strut explicit-integration factor at 50 Hz " + F(stab) + " < 0.5 (stable)");
                Check(Mathf.Abs(gear.SteerAngleDeg(1f, 5f) - 32f) < 1e-4f && gear.SteerAngleDeg(1f, 60f) == 0f && gear.SteerAngleDeg(-1f, 25f) < 0f, "W7", "nosewheel steering 32 deg slow, faded with speed, none at 60 m/s");
                Vector3 m = new Vector3(1.2f, -3.4f, 0.7f);
                Vector3 round = MavF16NescLandingGear.UnityLocalMomentToAeroBody(MavFlightDynamicsMath.AeroBodyMomentToUnityLocal(m));
                Check((round - m).sqrMagnitude < 1e-10f, "W7", "moment axis conversion is the exact inverse of the body's");
                gear.SetUp();
                gear.handleDown = false;
                Check(!gear.GearDownAndLocked, "W7", "gear up: no wheels");
                gear.SetDownAndLocked();
                Check(gear.GearDownAndLocked, "W7", "gear down and locked");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // ------------------------------------------------------------------ [W8]

        private static void LoadChannel()
        {
            Section("[W8] Ground-reaction load channel");
            MavFlightDynamicsLoadSet set = new MavFlightDynamicsLoadSet();
            set.BeginStep(1);
            set.AddAerodynamic(new MavAerodynamicLoads { forceAeroBodyN = new Vector3(1f, 2f, 3f), momentAeroBodyNm = new Vector3(4f, 5f, 6f) });
            bool first = set.AddGroundReaction(new MavGroundReactionLoads { forceAeroBodyN = new Vector3(10f, 0f, -90000f), momentAeroBodyNm = new Vector3(0f, 100f, 0f), weightOnWheels = true });
            Check(first && set.HasGroundReaction && set.totalForceAeroBodyN == new Vector3(11f, 2f, -89997f) && set.totalMomentAeroBodyNm == new Vector3(4f, 105f, 6f),
                "W8", "the ground reaction joins the force and moment totals once");
            bool second = set.AddGroundReaction(new MavGroundReactionLoads { forceAeroBodyN = Vector3.one });
            string reason;
            bool appliedDespite = set.TryMarkApplied(out reason);
            Check(!second && !set.HasSingleOwnerPerSource && !appliedDespite && reason.Contains("ground=2"), "W8", "a second ground contribution is refused and blocks application (" + reason + ")");
            set.BeginStep(2);
            Check(!set.HasGroundReaction && set.groundReactionContributions == 0 && set.groundReaction.forceAeroBodyN == Vector3.zero, "W8", "a new step clears the channel");
            MavFlightDynamicsLoadSet plain = new MavFlightDynamicsLoadSet();
            plain.BeginStep(3);
            plain.AddAerodynamic(new MavAerodynamicLoads { forceAeroBodyN = Vector3.one });
            Check(plain.TryMarkApplied(out reason) && reason == "OK", "W8", "without a ground model nothing changes (application OK)");
        }

        // ------------------------------------------------------------------ [W9]

        private static void WeaponsMath()
        {
            Section("[W9] Weapons math");
            float t;
            float d = MavWtWeaponMath.ClosestApproach(new Vector3(-30f, 0f, 0f), new Vector3(30f, 0f, 0f), new Vector3(0f, 2f, -5f), new Vector3(0f, 2f, 5f), out t);
            Check(Mathf.Abs(d - 2f) < 1e-4f && Mathf.Abs(t - 0.5f) < 1e-4f, "W9", "swept closest approach of two crossing segments: 2 m at mid-step (no tunnelling)");
            float los;
            Vector3 a = MavWtWeaponMath.ProportionalNavigation(Vector3.zero, new Vector3(0f, 0f, 600f), new Vector3(0f, 0f, 3000f), new Vector3(200f, 0f, 0f), 4f, 400f, out los);
            Check(a.x > 0f && Mathf.Abs(Vector3.Dot(a, Vector3.forward)) < 1e-3f && los > 0f, "W9", "PN: a crossing target to the right gives a rightward command perpendicular to the velocity");
            float lowAlt = MavWtWeaponMath.MaxLateralAccel(0.5f * 1.225f * 680f * 680f, 70f, MavWtMissileSpec.ShortRangeIr());
            float highAlt = MavWtWeaponMath.MaxLateralAccel(0.5f * 0.2f * 300f * 300f, 70f, MavWtMissileSpec.ShortRangeIr());
            Check(Mathf.Abs(lowAlt - 35f * MavWtWeaponMath.G0) < 1e-2f && highAlt < 15f * MavWtWeaponMath.G0, "W9", "missile turn: structure-limited low and fast, lift-limited high and slow (" + F(highAlt / MavWtWeaponMath.G0) + " g)");
            MavWtMissileSpec spec = MavWtMissileSpec.ShortRangeIr();
            float rear = MavWtWeaponMath.InfraredSignal(new Vector3(0f, 0f, -3000f), Vector3.zero, Vector3.forward, 1f, spec);
            float head = MavWtWeaponMath.InfraredSignal(new Vector3(0f, 0f, 3000f), Vector3.zero, Vector3.forward, 1f, spec);
            Check(rear > head && rear >= 1f, "W9", "IR signal from behind " + F(rear) + " > head-on " + F(head));
            float tof;
            Vector3 lead = MavWtWeaponMath.GunLeadPoint(Vector3.zero, Vector3.zero, new Vector3(0f, 0f, 500f), Vector3.zero, 1000f, out tof);
            Check(Mathf.Abs(lead.z - 500f) < 1e-3f && lead.y > 0f, "W9", "gun lead on a stationary target: on it, raised for the drop (" + F(lead.y) + " m)");
            Vector3 p = Vector3.zero, v = new Vector3(0f, 0f, 1000f);
            for (int i = 0; i < 50; i++) MavWtWeaponMath.StepRound(ref p, ref v, 0.02f, 0.00045f);
            Check(v.z < 1000f && v.y < 0f && p.z > 800f, "W9", "a round slows and drops (" + F(p.z) + " m in 1 s)");
        }

        // ------------------------------------------------------------------ [W10]

        private static void Governor()
        {
            Section("[W10] Mach governor modes");
            MavF16NescMachGovernorSettings v1 = MavF16NescMachGovernorSettings.V1();
            MavF16NescMachGovernorSettings sup = MavF16NescMachGovernorSettings.ProvisionalSupersonic();
            MavF16NescMachGovernorDebug dbg;
            MavPilotCommand full = new MavPilotCommand { throttle01 = 1f };
            MavF16NescMachGovernor.Apply(full, 0.61f, v1, out dbg);
            Check(v1.modelMachLimit == 0f && dbg.beyondModelMach && dbg.throttleLimited, "W10", "V1 (standalone) is unchanged: beyond the model at Mach 0.61");
            MavPilotCommand c = MavF16NescMachGovernor.Apply(full, 1.5f, sup, out dbg);
            Check(c.throttle01 == 1f && !dbg.beyondModelMach && !dbg.throttleLimited, "W10", "provisional supersonic: full throttle at Mach 1.5");
            MavF16NescMachGovernor.Apply(full, 2.0f, sup, out dbg);
            Check(dbg.throttleLimited, "W10", "provisional supersonic: throttle faded at Mach 2.0");

            MavF16ControlLawGains g0 = MavF16ControlLawGains.Default;
            float factor;
            MavF16ControlLawGains below = MavF16NescPilotControlLaw.MachScheduledGains(g0, 0.6f, 60000f, out factor);
            Check(factor == 1f && below.pitchRateIntegralGainDegPerRadSecPerSec == g0.pitchRateIntegralGainDegPerRadSecPerSec
                  && below.pitchRateGainDegPerRadSec == g0.pitchRateGainDegPerRadSec && below.pitchIntegralLimitDeg == g0.pitchIntegralLimitDeg, "W10", "Mach gain schedule is the identity at Mach 0.6");
            MavF16ControlLawGains above = MavF16NescPilotControlLaw.MachScheduledGains(g0, 1.2f, 66000f, out factor);
            float gs = MavControlLawProtections.DynamicPressureGainScale(66000f, g0.referenceDynamicPressurePa, g0.minimumGainScale, g0.maximumGainScale);
            float kiEff = above.pitchRateIntegralGainDegPerRadSecPerSec * gs;
            Check(Mathf.Abs(kiEff - MavF16NescPilotControlLaw.SupersonicIntegralGainDegPerRadSecPerSec) < 0.01f && above.pitchIntegralLimitDeg == 25f
                  && above.pitchRateGainDegPerRadSec > g0.pitchRateGainDegPerRadSec, "W10",
                "above Mach 1: effective integral gain " + F(kiEff) + " (x" + F(factor) + "), limit 25 deg, rate gains over the control effectiveness");
        }

        // ------------------------------------------------------------------ [W11]

        private static void GroundMouse()
        {
            Section("[W11] Mouse on the ground");
            MavPilotCommand up = MavF16NescMouseAimPilotCommandSource.GroundCommand(Quaternion.Euler(-8f, 0f, 0f) * Vector3.forward, 8f, 20f);
            MavPilotCommand right = MavF16NescMouseAimPilotCommandSource.GroundCommand(Quaternion.Euler(0f, 20f, 0f) * Vector3.forward, 8f, 20f);
            Check(Mathf.Abs(up.pitch - 1f) < 1e-3f && up.roll == 0f, "W11", "aim 8 deg up: full rotation stick, no aileron");
            Check(Mathf.Abs(right.yaw - 1f) < 1e-3f, "W11", "aim 20 deg right: full right steering");
        }

        // ------------------------------------------------------------------ helpers

        private static bool IsFinite(MavAeroCoefficients c)
        {
            return !(float.IsNaN(c.cx) || float.IsNaN(c.cy) || float.IsNaN(c.cz) || float.IsNaN(c.cl) || float.IsNaN(c.cm) || float.IsNaN(c.cn)
                     || float.IsInfinity(c.cx) || float.IsInfinity(c.cz) || float.IsInfinity(c.cm));
        }

        private static void Section(string title)
        {
            report.AppendLine();
            report.AppendLine(title);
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
