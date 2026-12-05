#if UNITY_EDITOR
using System;
using System.Collections;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using MaverickFresh.FlightDynamics.F16Nesc;

namespace MaverickFresh.FlightDynamics.Validation
{
    /// <summary>
    /// Play Mode test of the War-Thunder-style simulation layers on the NESC F-16 in the real <c>Mav_InGame</c> scene.
    /// Air start: [S] census of the layers, [P] pilot model live, G-LOC releases the controls, G protection caps the
    /// command, [B] gun hits, missile kill, flare decoy, an enemy F-15 armed and shot down, missile and radar warnings,
    /// [M] level supersonic acceleration in afterburner (provisional Mach model), a high-G pull with the protection off,
    /// [A] ground avoidance in a dive. Runway start: [G] parked stability, take-off roll and rotation, gear retraction,
    /// approach, touchdown, braking to a stop and the rearm. Inputs are injected (batch mode has no cursor or keys);
    /// enemies are spawned only when a check asks for one.
    /// </summary>
    public sealed class MavF16WtSimSceneValidationRunner : MonoBehaviour
    {
        public static bool Finished;
        public static int Passed;
        public static int Failed;
        public static string Report = "";

        private readonly StringBuilder report = new StringBuilder(8192);
        private MavAircraftKind savedAircraft;
        private bool savedHasSelection;

        private MavF16NescPilotRig rig;
        private MavF16NescMouseAimPilotCommandSource source;
        private MavF16NescGameSession session;
        private MavF16NescGameHud hud;
        private bool holdLevelAim;
        private Vector3? fixedAimPoint;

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
            DontDestroyOnLoad(gameObject);
            savedAircraft = MavGameSession.SelectedAircraft;
            savedHasSelection = MavGameSession.HasSelection;
            UnityEngine.Random.InitState(12345);
        }

        private void Start()
        {
            StartCoroutine(RunAll());
        }

        private void Update()
        {
            if (source == null)
                return;
            source.injectAim = true;
            source.injectKeys = true;
            if (fixedAimPoint.HasValue)
                source.injectedAimWorldPoint = fixedAimPoint.Value;
            else if (holdLevelAim && rig != null)
                source.injectedAimWorldPoint = AimAtFlightPath(0f);
        }

        /// <summary>The aim that holds a flight-path angle of <paramref name="gammaDeg"/> on the current heading (nose alpha above the path).</summary>
        private Vector3 AimAtFlightPath(float gammaDeg)
        {
            Vector3 fwd = rig.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            float alpha = rig.body != null ? Mathf.Clamp(rig.body.debugState.alphaRad, -0.2f, 0.35f) : 0f;
            float e = gammaDeg * Mathf.Deg2Rad + alpha;
            Vector3 dir = (fwd * Mathf.Cos(e) + Vector3.up * Mathf.Sin(e)).normalized;
            return rig.transform.position + dir * 1000f;
        }

        private IEnumerator RunAll()
        {
            report.AppendLine("NESC F-16 War-Thunder-style simulation layers - Play Mode test in " + MavSceneNames.InGame);
            report.AppendLine("Unity " + Application.unityVersion + ", fixedDeltaTime " + Time.fixedDeltaTime.ToString("R", CultureInfo.InvariantCulture));
            MavWtCombatScenario.SpawnEnemiesOnStart = false;

            IEnumerator[] parts = { AirScenario(), RunwayScenario() };
            foreach (IEnumerator part in parts)
            {
                while (true)
                {
                    object current;
                    try
                    {
                        if (!part.MoveNext())
                            break;
                        current = part.Current;
                    }
                    catch (Exception e)
                    {
                        Check(false, "EXC", "exception: " + e.GetType().Name + ": " + e.Message + " " + e.StackTrace);
                        break;
                    }

                    yield return current;
                }
            }

            Time.captureDeltaTime = 0f;
            MavWtCombatScenario.SpawnEnemiesOnStart = true;
            MavF16NescGameSession.NextStartOnRunway = false;
            MavGameSession.SelectedAircraft = savedAircraft;
            MavGameSession.HasSelection = savedHasSelection;
            report.AppendLine();
            report.AppendLine("RESULT: " + (Failed == 0 ? "PASS" : "FAIL") + " passed=" + Passed + " failed=" + Failed);
            Report = report.ToString();
            Finished = true;
        }

        private IEnumerator LoadAndStart(bool onRunway, string label)
        {
            report.AppendLine();
            report.AppendLine("[" + label + "]");
            source = null;
            rig = null;
            session = null;
            fixedAimPoint = null;
            holdLevelAim = true;
            MavGameSession.SelectedAircraft = MavAircraftKind.F16C;
            MavGameSession.HasSelection = true;
            MavF16NescGameSession.NextStartOnRunway = onRunway;
            Time.captureDeltaTime = 1f / 50f;
            SceneManager.LoadScene(MavSceneNames.InGame);
            yield return null;

            float waited = 0f;
            while (waited < 6f)
            {
                session = UnityEngine.Object.FindFirstObjectByType<MavF16NescGameSession>();
                if (session != null && session.rig != null)
                {
                    rig = session.rig;
                    source = session.source;
                    hud = session.GetComponent<MavF16NescGameHud>();
                    if (session.Started || session.StartRefused)
                        break;
                }
                waited += Time.deltaTime;
                yield return null;
            }
        }

        // ================================================================== air

        private IEnumerator AirScenario()
        {
            yield return LoadAndStart(false, "air start: pilot, instructor, combat, supersonic");
            bool started = session != null && session.Started;
            Check(started, "S", "the F-16C started in the air (" + (rig != null ? Shorten(rig.debugStartStatus) : "no rig") + ")");
            if (!started)
                yield break;
            for (int i = 0; i < 10; i++) yield return null;

            // ---------------- census
            MavSixDoFBody body = rig.body;
            Check(rig.pilotState != null && source.pilot == rig.pilotState && session.gEffects != null && session.gEffects.pilot == rig.pilotState, "S",
                "pilot state installed and wired to the command source and the G-effects overlay");
            Check(rig.landingGear != null && body.groundReactionModel == rig.landingGear && rig.law.landingGear == rig.landingGear
                  && source.landingGear == rig.landingGear && rig.landingGear.extended01 == 0f && !rig.landingGear.WeightOnWheels, "S",
                "landing gear installed as the body's ground-reaction model, gear up in the air start");
            Check(rig.gameAero != null && body.aerodynamicModel == rig.gameAero && rig.gameAero.nesc == rig.aero && rig.law.machGovernor.modelMachLimit > 2f, "S",
                "game aero model (NESC + provisional Mach) is the body's aero model; supersonic governor");
            int armed = 0;
            foreach (MavSixDoFBody b in UnityEngine.Object.FindObjectsByType<MavSixDoFBody>(FindObjectsSortMode.None))
                if (b.ArmedForLiveFlight) armed++;
            Check(armed == 1 && body.ArmedForLiveFlight && rig.GetComponent<Collider>() == null, "S", "one armed six-DoF body; the physics aircraft still has no collider");
            Check(session.weapons != null && session.weapons.gun != null && session.playerCombatant != null && MavWtCombatant.FindPlayer() == session.playerCombatant
                  && session.playerDamage != null && session.scenario != null && !session.scenario.spawnEnemies, "S",
                "combat loop installed (gun, weapons, combatant, damage, scenario with enemies held for the test)");
            Check(GameObject.Find(MavWtAirfield.RootName) != null, "S", "the runtime airfield exists");

            // ---------------- pilot
            for (int i = 0; i < 100; i++) yield return null;
            MavF16NescPilotState pilot = rig.pilotState;
            Check(pilot.debugSteps > 50 && Mathf.Abs(pilot.debugGz - 1f) < 0.25f && pilot.pilot.retinaReserve01 == 1f && !pilot.pilot.gloc, "P",
                "pilot model live on the body's specific force: gz " + F(pilot.debugGz) + ", reserves full");

            source.injectedPitchKeyAxis = 1f;
            pilot.pilot.gloc = true;
            pilot.pilot.consciousnessReserve01 = 0f;
            pilot.pilot.glocTimerS = 0f;
            yield return null;
            yield return null;
            MavPilotCommand underGloc = source.debugCommand;
            string glocHud = MavF16NescGameHud.Format(hud.Gather());
            Check(source.debugIncapacitated && underGloc.pitch == 0f && underGloc.roll == 0f && underGloc.yaw == 0f && session.gEffects.DebugBlackout >= 1f && glocHud.Contains("G-LOC"), "P",
                "G-LOC (forced): W held, yet the command is hands-off; screen black; HUD G-LOC");
            pilot.ResetPilotAndAirframe();
            source.injectedPitchKeyAxis = 0f;
            for (int i = 0; i < 100; i++) yield return null;

            source.injectedPitchKeyAxis = 1f;
            for (int i = 0; i < 30; i++)
            {
                pilot.pilot.retinaReserve01 = 0.3f;
                yield return null;
            }
            float cap = MavF16NescInstructor.StickForLoadFactor(pilot.SustainableG,
                MavF16NescInstructor.NeutralLoadFactor(MavAttitudeMath.SafeCosBank(body.debugState.attitude), rig.law.gains), rig.law.gains);
            Check(source.debugGLimited && Mathf.Abs(source.debugAllowedLoadFactorG - pilot.SustainableG) < 0.3f && source.debugCommand.pitch <= cap + 0.02f, "P",
                "G protection with a low reserve: W capped at " + F(source.debugAllowedLoadFactorG) + " g (sustainable " + F(pilot.SustainableG) + ")");
            source.injectedPitchKeyAxis = 0f;
            pilot.ResetPilotAndAirframe();
            for (int i = 0; i < 150; i++) yield return null;

            // ---------------- gun
            MavWtCombatant gunTarget = MakeDummy("f16wt-gun-target", 1, 100f);
            MavWtPlayerWeapons w = session.weapons;
            w.injectInputs = true;
            w.injectedTrigger = true;
            int roundsBefore = w.gun.rounds;
            for (int i = 0; i < 70; i++)
            {
                PlaceOnNose(gunTarget, 400f);
                yield return null;
            }
            w.injectedTrigger = false;
            for (int i = 0; i < 30; i++)
            {
                PlaceOnNose(gunTarget, 400f);
                yield return null;
            }
            MavAircraftDamageState gunDamage = gunTarget.GetComponent<MavAircraftDamageState>();
            report.AppendLine("  REPORT gun: fired " + (roundsBefore - w.gun.rounds) + ", hits " + w.gun.debugHits + ", target health " + F(gunDamage.health));
            Check(roundsBefore - w.gun.rounds > 50 && w.gun.debugHits > 10 && gunDamage.health < 100f, "B", "gun: rounds fired at 100/s, swept hits on a target 400 m ahead");
            Destroy(gunTarget.gameObject);
            yield return null;

            // ---------------- missile
            MavWtMissileSystem ms = MavWtMissileSystem.Instance;
            MavWtCombatant mTarget = MakeDummy("f16wt-missile-target", 1, 100f);
            mTarget.baseHeat = 1.6f;
            bool locked = false;
            for (int i = 0; i < 100 && !locked; i++)
            {
                PlaceAhead(mTarget, 3000f, 0f);
                yield return null;
                locked = w.seekerTarget == mTarget;
            }
            string lockText = MavF16NescGameHud.Format(hud.Gather());
            Check(locked && lockText.Contains("LOCK"), "B", "seeker locks the target 3 km ahead (tail aspect); HUD shows LOCK");
            int launchedBefore = w.missilesLaunched;
            w.injectedLaunch = true;
            MavAircraftDamageState mDamage = mTarget.GetComponent<MavAircraftDamageState>();
            float flight = 0f;
            while (flight < 20f && !mDamage.destroyed)
            {
                PlaceAhead(mTarget, 3000f, 0f);
                yield return null;
                flight += Time.deltaTime;
            }
            report.AppendLine("  REPORT missile: launched " + (w.missilesLaunched - launchedBefore) + ", time " + F(flight) + " s, outcome \"" + ms.debugLastOutcome + "\"");
            Check(w.missilesLaunched == launchedBefore + 1 && mDamage.destroyed, "B", "missile launched on Space and the proximity burst destroyed the target in " + F(flight) + " s");
            Destroy(mTarget.gameObject);
            yield return null;

            // ---------------- flares decoy a missile
            MavWtCombatant fTarget = MakeDummy("f16wt-flare-target", 1, 100f);
            fTarget.baseHeat = 1.6f;
            for (int i = 0; i < 100 && w.seekerTarget != fTarget; i++)
            {
                PlaceAhead(fTarget, 3000f, 0f);
                yield return null;
            }
            int decoyedBefore = ms.debugDecoyed;
            w.injectedLaunch = true;
            float flareClock = 0f, fFlight = 0f;
            MavAircraftDamageState fDamage = fTarget.GetComponent<MavAircraftDamageState>();
            while (fFlight < 20f && !fDamage.destroyed && (ms.missiles.Count > 0 || fFlight < 1f))
            {
                PlaceAhead(fTarget, 3000f, 0f);
                yield return null;
                fFlight += Time.deltaTime;
                flareClock += Time.deltaTime;
                if (fFlight > 0.5f && flareClock > 0.25f)
                {
                    flareClock = 0f;
                    ms.DropFlare(fTarget);
                }
            }
            report.AppendLine("  REPORT flares: decoyed " + (ms.debugDecoyed - decoyedBefore) + ", target destroyed " + fDamage.destroyed + ", outcome \"" + ms.debugLastOutcome + "\"");
            Check(ms.debugDecoyed > decoyedBefore && !fDamage.destroyed, "B", "flares dropped by the target decoy the missile; the target survives");
            Destroy(fTarget.gameObject);
            yield return null;

            // ---------------- enemy F-15
            GameObject enemy = session.scenario.SpawnEnemy(new Vector3(0f, 150f, 2500f));
            yield return null;
            yield return null;
            MavWtCombatant ec = enemy != null ? enemy.GetComponent<MavWtCombatant>() : null;
            MavWtAiWeapons ai = enemy != null ? enemy.GetComponent<MavWtAiWeapons>() : null;
            if (ai != null) ai.weaponsFree = false;
            armed = 0;
            foreach (MavSixDoFBody b in UnityEngine.Object.FindObjectsByType<MavSixDoFBody>(FindObjectsSortMode.None))
                if (b.ArmedForLiveFlight) armed++;
            Check(enemy != null && ec != null && ec.team == 1 && enemy.GetComponent<MavWtGun>() != null && ai != null && ai.target == session.playerCombatant
                  && enemy.GetComponent<MavWtEnemyMarker>() != null && enemy.GetComponent<Rigidbody>() != rig.body3d && armed == 1, "B",
                "an enemy F-15 spawns on its own AI stack and Rigidbody, armed with gun and AI weapons; the player's body is still the only armed six-DoF body");
            if (ec != null)
            {
                ec.ApplyDamage(500f, "test", ec.transform.position);
                for (int i = 0; i < 3; i++) yield return null;
            }
            Check(session.scenario.kills == 1 && session.scenario.status.StartsWith("splash", StringComparison.Ordinal), "B", "the enemy is shot down and counted (" + session.scenario.status + ")");
            for (int i = 0; i < 10; i++) yield return null;

            // ---------------- missile and radar warning
            MavWtCombatant shooter = MakeDummy("f16wt-enemy-shooter", 1, 100f);
            Vector3 behind = rig.transform.position - FlatForward() * 3000f;
            shooter.transform.SetPositionAndRotation(behind, Quaternion.LookRotation(rig.transform.position - behind));
            yield return null;
            yield return null;
            MavWtMissile incoming = ms.Launch(MavWtMissileSpec.ShortRangeIr(), shooter, session.playerCombatant, behind + FlatForward() * 20f, rig.body3d.linearVelocity, FlatForward());
            yield return null;
            yield return null;
            string warnText = MavF16NescGameHud.Format(hud.Gather());
            Check(w.incomingMissiles >= 1 && warnText.Contains(MavF16NescGameHud.MissileWarningText) && w.rwr.Count >= 1 && warnText.Contains("RWR"), "B",
                "an enemy missile guiding on the player: HUD MISSILE warning; the enemy behind pointing at us shows on the RWR");
            int flaresBefore = w.flaresDropped;
            w.injectedFlare = true;
            for (int i = 0; i < 20; i++) yield return null;
            Check(w.flaresDropped == flaresBefore + 2, "B", "F drops a pair of flares (" + (w.flaresDropped - flaresBefore) + ")");
            incoming.alive = false;
            Destroy(shooter.gameObject);
            for (int i = 0; i < 50; i++) yield return null;
            w.injectInputs = false;
            w.injectedTrigger = false;

            // ---------------- supersonic
            source.leverPercent = 110f;
            float peakMach = 0f, t = 0f;
            bool provisionalShown = false, finite = true;
            while (t < 90f && peakMach < 1.05f && !session.groundImpact)
            {
                yield return null;
                t += Time.deltaTime;
                peakMach = Mathf.Max(peakMach, body.debugState.mach);
                finite &= !float.IsNaN(body.debugState.mach) && !float.IsNaN(rig.transform.position.y);
                if (body.debugState.mach > 0.62f)
                    provisionalShown |= MavF16NescGameHud.Format(hud.Gather()).Contains(MavF16NescGameHud.ProvisionalMachText);
            }
            report.AppendLine("  REPORT level AB acceleration: peak Mach " + F(peakMach) + " after " + F(t) + " s at " + F(rig.transform.position.y) + " m, "
                + F(pilot.debugKcas) + " KCAS, provisional lift-slope factor " + F(rig.gameAero.debugLiftSlopeFactor) + ", dCD0 " + F(rig.gameAero.debugDeltaCd0));
            Check(peakMach >= 1.0f && finite && provisionalShown && !session.groundImpact, "M",
                "level afterburner flight goes supersonic (peak Mach " + F(peakMach) + "), the HUD labels the PROVISIONAL Mach model, all finite");

            // ---------------- high-G pull with the instructor protections off
            source.instructorProtections = false;
            source.injectedPitchKeyAxis = 1f;
            float peakNz = 0f, peakGrey = 0f;
            t = 0f;
            while (t < 4f)
            {
                yield return null;
                t += Time.deltaTime;
                if (body.debugState.specificForceValid)
                    peakNz = Mathf.Max(peakNz, body.debugState.LoadFactorNz);
                peakGrey = Mathf.Max(peakGrey, pilot.pilot.Greyout01);
                if (Mathf.Abs(t - 0.5f) < 0.011f || Mathf.Abs(t - 1.5f) < 0.011f || Mathf.Abs(t - 2.9f) < 0.011f)
                    report.AppendLine("  REPORT pull t=" + F(t) + ": nz " + F(body.debugState.LoadFactorNz) + "; " + LawDiag());
            }
            source.injectedPitchKeyAxis = 0f;
            source.instructorProtections = true;
            report.AppendLine("  REPORT protections-off pull: peak nz " + F(peakNz) + " g, peak grey-out " + F(peakGrey) + ", airframe damage " + F(pilot.airframe.damage01));
            Check(peakNz > 6f && !pilot.StructuralFailure, "P", "fast, protections off, full aft stick: " + F(peakNz) + " g (peak grey-out " + F(peakGrey) + "); the law's limiter keeps the airframe intact");
            source.leverPercent = 60f;
            yield return Settle(8f);

            // ---------------- ground avoidance
            float minAgl = float.PositiveInfinity;
            bool engaged = false;
            t = 0f;
            holdLevelAim = false;
            while (t < 25f && !session.groundImpact)
            {
                Vector3 down = (FlatForward() * Mathf.Cos(45f * Mathf.Deg2Rad) - Vector3.up * Mathf.Sin(45f * Mathf.Deg2Rad));
                fixedAimPoint = rig.transform.position + down * 1000f;
                yield return null;
                t += Time.deltaTime;
                if (source.debugGroundAvoidance && !engaged)
                    report.AppendLine("  REPORT avoidance engaged at " + F(MaverickFresh.FlightDynamics.Sim.MavGroundProbe.AboveGroundLevel(rig.transform.position)) + " m AGL, vz " + F(body.debugState.worldVelocityMps.y) + ", tti " + F(source.debugTimeToImpactS) + "; " + LawDiag());
                engaged |= source.debugGroundAvoidance;
                minAgl = Mathf.Min(minAgl, MaverickFresh.FlightDynamics.Sim.MavGroundProbe.AboveGroundLevel(rig.transform.position));
            }
            fixedAimPoint = null;
            holdLevelAim = true;
            report.AppendLine("  REPORT ground avoidance: engaged " + engaged + ", lowest " + F(minAgl) + " m AGL");
            Check(engaged && minAgl > 50f && !session.groundImpact, "A", "aim held 45 deg down for 25 s: the instructor's ground avoidance pulls out every time (lowest " + F(minAgl) + " m)");
            Check(!session.groundImpact && body.ArmedForLiveFlight, "S", "after the air scenario: still flying and armed (" + session.crashReason + ")");
        }

        // ================================================================== runway

        private IEnumerator RunwayScenario()
        {
            yield return LoadAndStart(true, "runway start: taxi, take-off, landing, rearm");
            bool started = session != null && session.Started;
            Check(started && rig.debugStartStatus.Contains("on the ground"), "G", "the F-16C started on the runway (" + (rig != null ? Shorten(rig.debugStartStatus) : "no rig") + ")");
            if (!started)
                yield break;

            MavF16NescLandingGear gear = rig.landingGear;
            MavSixDoFBody body = rig.body;
            Vector3 runwayDir = FlatForward();
            Vector3 p0 = rig.transform.position;
            holdLevelAim = false;
            fixedAimPoint = p0 + runwayDir * 3000f;
            for (int i = 0; i < 50; i++) yield return null;
            Vector3 pRest = rig.transform.position;
            float heightMin = float.PositiveInfinity, heightMax = 0f;
            for (int i = 0; i < 250; i++)
            {
                yield return null;
                float agl = MaverickFresh.FlightDynamics.Sim.MavGroundProbe.AboveGroundLevel(rig.transform.position);
                heightMin = Mathf.Min(heightMin, agl);
                heightMax = Mathf.Max(heightMax, agl);
            }
            float drift = Vector3.ProjectOnPlane(rig.transform.position - pRest, Vector3.up).magnitude;
            float pitch = PitchDeg(rig.transform);
            report.AppendLine("  REPORT parked 5 s: drift " + F(drift) + " m, CG height above ground " + F(heightMin) + ".." + F(heightMax) + " m, pitch " + F(pitch)
                + " deg, wheel loads " + F(gear.wheelLoadN[0]) + " / " + F(gear.wheelLoadN[1]) + " / " + F(gear.wheelLoadN[2]) + " N; ground hit " + gear.debugGroundCollider);
            Check(gear.WeightOnWheels && gear.wheelsInContact == 3 && source.parkingBrake && gear.GearDownAndLocked, "G", "on three wheels, gear down and locked, parking brake set");
            Check(drift < 0.5f && heightMin > 1.55f && heightMax < 1.9f && Mathf.Abs(pitch) < 1.5f && !session.groundImpact, "G",
                "parked at idle for 5 s: settled and still (drift " + F(drift) + " m, pitch " + F(pitch) + " deg)");

            // take-off
            source.leverPercent = 110f;
            float t = 0f, maxDev = 0f, liftoffSpeed = 0f, liftoffTime = -1f;
            while (t < 60f && !session.groundImpact)
            {
                float gs = GroundSpeed();
                Vector3 ahead = rig.transform.position + runwayDir * 3000f;
                ahead = new Vector3(ahead.x, rig.transform.position.y, ahead.z);
                // steer toward the centreline far point; rotate at 75 m/s
                Vector3 lateral = Vector3.ProjectOnPlane(rig.transform.position - p0, runwayDir);
                lateral.y = 0f;
                Vector3 aim = ahead - lateral;
                if (gs > 75f)
                    aim += Vector3.up * Mathf.Tan(8f * Mathf.Deg2Rad) * 3000f;
                fixedAimPoint = aim;
                yield return null;
                t += Time.deltaTime;
                if (gear.WeightOnWheels)
                    maxDev = Mathf.Max(maxDev, lateral.magnitude);
                if (liftoffTime < 0f && !gear.WeightOnWheels && t > 1f)
                {
                    liftoffTime = t;
                    liftoffSpeed = body.debugState.trueAirspeedMps;
                }
                if (liftoffTime > 0f && t > liftoffTime + 2f)
                    break;
            }
            report.AppendLine("  REPORT take-off: lift-off after " + F(liftoffTime) + " s at " + F(liftoffSpeed) + " m/s (" + F(liftoffSpeed / 0.514444f) + " kt), centreline deviation " + F(maxDev) + " m");
            Check(liftoffTime > 0f && liftoffTime < 45f && maxDev < 15f && !session.groundImpact, "G",
                "take-off roll in afterburner, rotation at 75 m/s, lift-off after " + F(liftoffTime) + " s, within " + F(maxDev) + " m of the centreline, no strike");

            gear.ToggleHandle();
            fixedAimPoint = null;
            holdLevelAim = false;
            t = 0f;
            while (t < 12f && !session.groundImpact)
            {
                fixedAimPoint = AimAtFlightPath(8f);
                yield return null;
                t += Time.deltaTime;
            }
            Check(gear.extended01 == 0f && !gear.handleDown && !session.groundImpact, "G", "gear retracted after take-off (G)");

            // climb to about 300 m, then level
            t = 0f;
            source.leverPercent = 90f;
            while (t < 30f && MaverickFresh.FlightDynamics.Sim.MavGroundProbe.AboveGroundLevel(rig.transform.position) < 300f && !session.groundImpact)
            {
                fixedAimPoint = AimAtFlightPath(6f);
                yield return null;
                t += Time.deltaTime;
            }

            // slow down level at idle, gear down below 100 m/s (gear limit 300 KCAS), then approach at about 85 m/s, -3 deg, flare at 12 m
            source.leverPercent = 0f;
            t = 0f;
            while (t < 90f && body.debugState.trueAirspeedMps > 100f && !session.groundImpact)
            {
                fixedAimPoint = AimAtFlightPath(0f);
                yield return null;
                t += Time.deltaTime;
            }
            report.AppendLine("  REPORT slowed to " + F(body.debugState.trueAirspeedMps) + " m/s in " + F(t) + " s at " + F(MaverickFresh.FlightDynamics.Sim.MavGroundProbe.AboveGroundLevel(rig.transform.position)) + " m AGL");
            gear.ToggleHandle();
            float touchdownSink = -1f;
            t = 0f;
            bool flared = false;
            while (t < 150f && !session.groundImpact && !gear.WeightOnWheels)
            {
                float agl = MaverickFresh.FlightDynamics.Sim.MavGroundProbe.AboveGroundLevel(rig.transform.position);
                float v = body.debugState.trueAirspeedMps;
                source.leverPercent = Mathf.Clamp(55f + 4f * (85f - v), 0f, 100f);
                flared |= agl < 12f;
                fixedAimPoint = AimAtFlightPath(flared ? -0.8f : -3f);
                yield return null;
                t += Time.deltaTime;
            }
            touchdownSink = gear.lastTouchdownSinkMps;
            report.AppendLine("  REPORT approach: touchdown after " + F(t) + " s at " + F(body.debugState.trueAirspeedMps) + " m/s, sink " + F(touchdownSink) + " m/s, "
                + (session.groundImpact ? session.crashReason : "no crash"));
            Check(gear.WeightOnWheels && !session.groundImpact && touchdownSink < gear.maxTouchdownSinkMps, "G",
                "gear down, stabilised approach and flare: touchdown at " + F(touchdownSink) + " m/s sink, no crash");

            // roll-out and stop
            source.leverPercent = 0f;
            source.injectedBrake01 = 1f;
            t = 0f;
            while (t < 60f && !session.groundImpact && GroundSpeed() > 0.5f)
            {
                Vector3 fwd = FlatForward();
                fixedAimPoint = rig.transform.position + fwd * 3000f;
                yield return null;
                t += Time.deltaTime;
            }
            float stopTime = t;
            t = 0f;
            while (t < 6f && session.rearmCount == 0)
            {
                yield return null;
                t += Time.deltaTime;
            }
            source.injectedBrake01 = 0f;
            report.AppendLine("  REPORT roll-out: stopped after " + F(stopTime) + " s braking; rearm count " + session.rearmCount + " (" + session.airfieldStatus + ")");
            Check(GroundSpeed() < 1f && !session.groundImpact, "G", "brakes stop the aircraft on its wheels");
            Check(session.rearmCount >= 1 && MavF16NescGameHud.Format(hud.Gather()).Contains("REARMED"), "G", "stopped for 3 s: rearmed and repaired, shown on the HUD");
        }

        // ================================================================== helpers

        private MavWtCombatant MakeDummy(string name, int team, float health)
        {
            GameObject go = new GameObject(name);
            MavAircraftDamageState dmg = go.AddComponent<MavAircraftDamageState>();
            dmg.displayName = name;
            dmg.team = team;
            dmg.maxHealth = health;
            dmg.health = health;
            dmg.spawnDebugExplosion = false;
            MavWtCombatant c = go.AddComponent<MavWtCombatant>();
            c.team = team;
            c.displayName = name;
            c.hitRadiusM = 6f;
            c.damageReceiver = dmg;
            PlaceAhead(c, 400f, 0f);
            return c;
        }

        private void PlaceAhead(MavWtCombatant c, float range, float up)
        {
            Vector3 fwd = FlatForward();
            c.transform.SetPositionAndRotation(rig.transform.position + fwd * range + Vector3.up * up, Quaternion.LookRotation(fwd));
        }

        private void PlaceOnNose(MavWtCombatant c, float range)
        {
            c.transform.SetPositionAndRotation(rig.transform.position + rig.transform.forward * range, Quaternion.LookRotation(FlatForward()));
        }

        private string LawDiag()
        {
            MaverickFresh.FlightDynamics.F16.MavF16ControlLawDebug d = rig.law.debugLaw;
            return "cmd pitch " + F(source.debugCommand.pitch) + ", nz cmd " + F(d.commandedLoadFactorG) + ", q cmd raw/limited " + F(d.rawPitchRateCommandRadSec) + "/" + F(d.limitedPitchRateCommandRadSec)
                + ", alpha/g limiter " + d.alphaLimiterBinding + "/" + d.loadFactorLimiterBinding + ", surface demand " + F(d.pitchSurfaceDemandDeg) + " sat " + d.elevatorSaturated
                + ", elevator " + F(rig.actuator.actual.elevatorDeg) + ", alpha " + F(rig.body.debugState.AlphaDeg) + ", Mach " + F(rig.body.debugState.mach)
                + ", gain scale " + F(d.gainScale) + ", ground law " + rig.law.debugGroundLaw + ", ctrl eff " + F(rig.gameAero.debugControlEffectiveness);
        }

        private Vector3 FlatForward()
        {
            Vector3 fwd = rig.transform.forward;
            fwd.y = 0f;
            return fwd.sqrMagnitude > 1e-4f ? fwd.normalized : Vector3.forward;
        }

        private float GroundSpeed()
        {
            Vector3 v = rig.body.debugState.worldVelocityMps;
            return new Vector2(v.x, v.z).magnitude;
        }

        private IEnumerator Settle(float seconds)
        {
            fixedAimPoint = null;
            holdLevelAim = true;
            float t = 0f;
            while (t < seconds)
            {
                yield return null;
                t += Time.deltaTime;
            }
        }

        private static float PitchDeg(Transform t)
        {
            return Mathf.Asin(Mathf.Clamp(t.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        }

        private void Check(bool ok, string tag, string message)
        {
            if (ok) Passed++; else Failed++;
            report.AppendLine("  " + (ok ? "PASS" : "FAIL") + " [" + tag + "] " + message);
        }

        private static string F(float v)
        {
            return v.ToString("F3", CultureInfo.InvariantCulture);
        }

        private static string Shorten(string s)
        {
            return string.IsNullOrEmpty(s) ? "" : (s.Length <= 200 ? s : s.Substring(0, 200) + "...");
        }
    }
}
#endif
