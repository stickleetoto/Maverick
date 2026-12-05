using System;
using System.Collections;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using MaverickFresh.Combat.Sensors;
using MaverickFresh.Combat.Targeting;
using MaverickFresh.FlightDynamics.F16Nesc;
using Object = UnityEngine.Object;

namespace MaverickFresh.FlightDynamics.Validation
{
    /// <summary>
    /// NESC F-16 GAME INTEGRATION - Play Mode test in the real game scene <c>Mav_InGame</c>.
    ///
    /// Sets the session selection in memory (nothing is written to PlayerPrefs), loads the game scene, and checks:
    ///   [C]  census with the F-16C: one camera and listener, one armed body owned by the NESC owner, one operational
    ///        command source (the mouse source), no legacy writer / instructor / applier / F-16 binding active, the
    ///        legacy player inactive, the player resolver on the NESC aircraft, the legacy HUD off, interpolation None;
    ///   [J]  judder: at 144 fps the render pose moves at the physics speed every frame (+-5 %), while the raw physics
    ///        pose does not (proving the metric sees judder);
    ///   [F]  flight through the mouse source (injected aim) and keys: hands-off hold, aim up -> nz, aim right -> bank,
    ///        W -> nz, lever 105 % -> AB on the HUD;
    ///   [R]  radar: a team-1 target ahead is tracked and locked, and the HUD shows the lock line;
    ///   [M]  Mach governor in a dive at 110 % lever, with the HUD warning;
    ///   [L]  the legacy path is unchanged for the F-22A and for no selection.
    /// Restores the session selection afterwards. NESC model + Maverick control law; NOT the F-16 FLCS.
    /// </summary>
    public sealed class MavF16NescGameSceneValidationRunner : MonoBehaviour
    {
        public static bool Finished;
        public static int Passed;
        public static int Failed;
        public static string Report = "";

        private readonly StringBuilder report = new StringBuilder(8192);

        // While set, the mouse source's aim is held on a level point straight ahead every frame (batch mode has no real
        // cursor: its position reads (0,0), which would aim down-left). Cleared while a scenario sets its own aim.
        private MavF16NescPilotRig levelAimRig;
        private bool holdLevelAim;
        private MavAircraftKind savedAircraft;
        private bool savedHasSelection;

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
            // This suite checks the integration itself: no opponents, and the air start.
            MavWtCombatScenario.SpawnEnemiesOnStart = false;
            MavF16NescGameSession.NextStartOnRunway = false;
        }

        private void Start()
        {
            StartCoroutine(RunAll());
        }

        private void Update()
        {
            if (!holdLevelAim || levelAimRig == null)
                return;
            MavF16NescMouseAimPilotCommandSource source = levelAimRig.commandSource as MavF16NescMouseAimPilotCommandSource;
            if (source == null)
                return;
            source.injectAim = true;
            source.injectKeys = true;
            source.injectedAimWorldPoint = LevelFlightPathAim(levelAimRig);
        }

        /// <summary>
        /// The aim that keeps the flight path level: the nose (which the mouse aims) alpha above the horizon, on the
        /// current heading. Aiming the nose AT the horizon would hold a descending path of about -alpha.
        /// </summary>
        private static Vector3 LevelFlightPathAim(MavF16NescPilotRig rig)
        {
            Vector3 fwd = rig.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            float alpha = rig.body != null ? Mathf.Clamp(rig.body.debugState.alphaRad, -0.2f, 0.3f) : 0f;
            Vector3 dir = (fwd * Mathf.Cos(alpha) + Vector3.up * Mathf.Sin(alpha)).normalized;
            return rig.transform.position + dir * 1000f;
        }

        private IEnumerator RunAll()
        {
            report.AppendLine("NESC F-16 game integration - Play Mode test in " + MavSceneNames.InGame);
            report.AppendLine("Unity " + Application.unityVersion + ", fixedDeltaTime " + Time.fixedDeltaTime.ToString("R", CultureInfo.InvariantCulture));
            report.AppendLine();

            IEnumerator[] parts = { F16Scene(), LegacyScene(MavAircraftKind.F22A, true, "F-22A"), LegacyScene(MavAircraftKind.F16C, false, "no selection") };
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
                        Check(false, "EXC", "exception: " + e.GetType().Name + ": " + e.Message);
                        break;
                    }

                    yield return current;
                }
            }

            Time.captureDeltaTime = 0f;
            MavWtCombatScenario.SpawnEnemiesOnStart = true;
            MavGameSession.SelectedAircraft = savedAircraft;
            MavGameSession.HasSelection = savedHasSelection;
            report.AppendLine();
            report.AppendLine("RESULT: " + (Failed == 0 ? "PASS" : "FAIL") + " passed=" + Passed + " failed=" + Failed);
            Report = report.ToString();
            Finished = true;
        }

        // ================================================================== F-16C

        private IEnumerator F16Scene()
        {
            report.AppendLine("[F-16C in Mav_InGame]");
            MavGameSession.SelectedAircraft = MavAircraftKind.F16C;
            MavGameSession.HasSelection = true;
            Time.captureDeltaTime = 1f / 144f;
            SceneManager.LoadScene(MavSceneNames.InGame);
            yield return null;

            MavF16NescGameSession session = null;
            float waited = 0f;
            while (waited < 6f)
            {
                session = Object.FindFirstObjectByType<MavF16NescGameSession>();
                if (session != null && session.rig != null && levelAimRig == null)
                {
                    levelAimRig = session.rig;
                    holdLevelAim = true;
                }
                if (session != null && session.rig != null && (session.Started || session.StartRefused) && session.follower != null && session.follower.hasPose)
                    break;
                waited += Time.deltaTime;
                yield return null;
            }

            bool started = session != null && session.Started;
            Check(started, "C", "the F-16C selection built the NESC aircraft and it started from the game trim ("
                + (session != null && session.rig != null ? Shorten(session.rig.debugStartStatus) : MavF16NescGameEntry.LastStatus) + ")");
            if (!started)
                yield break;

            MavF16NescPilotRig rig = session.rig;
            MavF16NescMouseAimPilotCommandSource source = session.source;
            yield return null;

            Census(session);

            // ---------------- judder
            yield return Judder(rig, session.follower);

            // ---------------- flight
            source.injectAim = true;
            source.injectKeys = true;
            Vector3 p0 = rig.transform.position;
            float machMin = float.PositiveInfinity, machMax = 0f;
            holdLevelAim = true;
            float tHold = 0f;
            while (tHold < 10f)
            {
                yield return null;
                tHold += Time.deltaTime;
                machMin = Mathf.Min(machMin, rig.body.debugState.mach);
                machMax = Mathf.Max(machMax, rig.body.debugState.mach);
            }
            float dh = rig.transform.position.y - p0.y;
            Check(Mathf.Abs(dh) < 30f && machMin >= 0.45f && machMax <= 0.55f, "F",
                "10 s with the aim held on a level flight path: dh " + F(dh) + " m, Mach " + F(machMin) + ".." + F(machMax));

            float nzMax = 0f;
            yield return Fly(rig, source, 1f, 10f, 0f, (s) => { if (s.specificForceValid) nzMax = Mathf.Max(nzMax, s.LoadFactorNz); });
            Check(nzMax > 1.3f, "F", "aim 10 deg above the nose pulls: peak nz " + F(nzMax) + " g > 1.3");
            yield return Fly(rig, source, 4f, 0f, 0f, null);

            float bankMax = 0f;
            yield return Fly(rig, source, 1.5f, 0f, 30f, (s) => { bankMax = Mathf.Max(bankMax, BankDeg(rig.transform.rotation)); });
            Check(bankMax > 20f, "F", "aim 30 deg right banks right: peak bank " + F(bankMax) + " deg > 20");
            yield return LevelOut(rig, source, 6f);

            float nzKey = 0f;
            source.injectedPitchKeyAxis = 1f;
            yield return Fly(rig, source, 1f, 0f, 0f, (s) => { if (s.specificForceValid) nzKey = Mathf.Max(nzKey, s.LoadFactorNz); });
            source.injectedPitchKeyAxis = 0f;
            Check(nzKey > 1.5f, "F", "W (pitch key) overrides the mouse and pulls: peak nz " + F(nzKey) + " g > 1.5");
            yield return LevelOut(rig, source, 6f);

            MavF16NescGameHud hud = session.GetComponent<MavF16NescGameHud>();
            float savedLever = source.leverPercent;
            source.leverPercent = 105f;
            yield return LevelOut(rig, source, 0.2f);
            string abText = MavF16NescGameHud.Format(hud.Gather());
            Check(abText.Contains(" AB") && rig.actuator.actual.throttle01 > 0.5f, "F",
                "lever 105 %: the HUD shows AB and the actual throttle is above MIL (" + F(rig.actuator.actual.throttle01) + " at Mach " + F(rig.body.debugState.mach) + ")");
            source.leverPercent = savedLever;

            // ---------------- radar / lock
            yield return Radar(rig, session, hud);

            // ---------------- Mach in a dive: above Mach 0.6 the game flies the PROVISIONAL Mach model, labelled on the HUD
            source.leverPercent = 110f;
            float peakMach = 0f;
            bool provisional = false, labelled = false, beyond = false;
            yield return Fly(rig, source, 8f, -20f, 0f, (s) =>
            {
                peakMach = Mathf.Max(peakMach, s.mach);
                beyond |= rig.law.debugGovernor.beyondModelMach;
                if (s.mach > 0.62f)
                {
                    provisional |= rig.gameAero != null && rig.gameAero.debugMachEffectsActive;
                    labelled |= MavF16NescGameHud.Format(hud.Gather()).Contains(MavF16NescGameHud.ProvisionalMachText);
                }
            });
            report.AppendLine("  REPORT dive at 110 % lever: peak Mach " + F(peakMach) + ", provisional Mach model active " + provisional + ", HUD labelled " + labelled);
            Check(peakMach > 0.62f && provisional && labelled && !beyond, "M", "past Mach 0.6 the provisional Mach model takes over and the HUD says so; peak Mach " + F(peakMach) + ", inside the provisional envelope");
            source.leverPercent = savedLever;

            Check(!session.groundImpact && rig.ownership.owner == MavFlightPhysicsOwner.F16NescPilotControlled && rig.body.ArmedForLiveFlight, "C",
                "after the whole flight: still owned by the NESC owner and armed, no ground impact");
        }

        private void Census(MavF16NescGameSession session)
        {
            MavF16NescPilotRig rig = session.rig;
            int cameras = 0, listeners = 0;
            foreach (Camera c in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None))
                if (c.isActiveAndEnabled && c.targetTexture == null) cameras++;
            foreach (AudioListener l in Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None))
                if (l.isActiveAndEnabled) listeners++;
            Check(cameras == 1 && listeners == 1, "C", "one screen camera (" + cameras + ") and one audio listener (" + listeners + ")");

            int armed = 0;
            foreach (MavSixDoFBody b in Object.FindObjectsByType<MavSixDoFBody>(FindObjectsSortMode.None))
                if (b.ArmedForLiveFlight) armed++;
            Check(armed == 1 && rig.ownership != null && rig.ownership.owner == MavFlightPhysicsOwner.F16NescPilotControlled
                  && rig.ownership.debugF16NescPilotOwnershipStatus.StartsWith("GRANTED", StringComparison.Ordinal), "C",
                "one armed six-DoF body, owned by F16NescPilotControlled (" + Shorten(rig.ownership != null ? rig.ownership.debugF16NescPilotOwnershipStatus : "no authority") + ")");

            int enabledSources = 0;
            foreach (MavPilotCommandSourceBase s in Object.FindObjectsByType<MavPilotCommandSourceBase>(FindObjectsSortMode.None))
                if (s.isActiveAndEnabled) enabledSources++;
            Check(enabledSources == 1 && rig.body.pilotCommandSource == session.source && session.source.IsOperationalCommandSource
                  && session.source.aimRig != null, "C", "one enabled command source: the mouse-aim source, wired to the scene's aim rig");

            string legacyActive = ActiveLegacy();
            Check(legacyActive.Length == 0, "C", "no active legacy jet, aero body, engine, thrust vectoring, instructor, applier, visual switcher, WT polish or F-16 binding anywhere"
                + (legacyActive.Length > 0 ? " (found: " + legacyActive + ")" : ""));

            GameObject legacy = GameObject.Find(MavF16NescGameEntry.PlayerName);
            Check(legacy == rig.gameObject && MavPlayerResolver.FindPlayerObject() == rig.gameObject, "C",
                "\"Mav_Player\" and the player resolver are the NESC aircraft; the legacy player is inactive and renamed");

            bool legacyHudOff = true;
            foreach (MavFreshHud h in Object.FindObjectsByType<MavFreshHud>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                legacyHudOff &= !h.isActiveAndEnabled;
            Check(legacyHudOff && session.GetComponent<MavF16NescGameHud>() != null, "C", "the legacy HUD is off; the NESC game HUD is on");

            Check(rig.body3d.interpolation == RigidbodyInterpolation.None && !rig.body3d.useGravity && rig.GetComponent<Collider>() == null
                  && rig.GetComponentInChildren<Renderer>(true) == null && rig.GetComponentInChildren<Camera>(true) == null, "C",
                "physics body: interpolation None, Unity gravity off, no collider, no renderer, no camera (all visuals on the render pose)");

            Check(rig.GetComponent<MavCASWeaponSystem>() == null && rig.GetComponent<MavCASTargetingSystem>() == null, "C", "air-to-ground stays frozen (no CAS weapons or targeting)");
            Check(rig.GetComponent<MavTrackLockController>() != null && rig.GetComponent<MavF22SensorSuite>() != null, "C", "air-to-air stack installed on the NESC aircraft (" + session.airToAirStatus + ")");
        }

        private static string ActiveLegacy()
        {
            StringBuilder sb = new StringBuilder();
            Add<MavMouseFlightJet>(sb);
            Add<MavAeroBody>(sb);
            Add<MavAtmosphericEngine>(sb);
            Add<MavThrustVectorControl>(sb);
            Add<MavInstructorController>(sb);
            Add<MavAircraftProfileApplier>(sb);
            Add<MavAircraftVisualSwitcher>(sb);
            Add<MavWTFeelPolishController>(sb);
            Add<F16.MavF16SelectionBinding>(sb);
            return sb.ToString();
        }

        private static void Add<T>(StringBuilder sb) where T : Behaviour
        {
            foreach (T t in Object.FindObjectsByType<T>(FindObjectsSortMode.None))
            {
                if (t.isActiveAndEnabled)
                {
                    if (sb.Length > 0) sb.Append(", ");
                    sb.Append(typeof(T).Name).Append(" on ").Append(t.name);
                }
            }
        }

        private IEnumerator Judder(MavF16NescPilotRig rig, MavF16NescRenderPoseFollower follower)
        {
            Vector3 lastRender = follower.transform.position, lastRaw = rig.transform.position;
            // One second of warm-up after the spawn: the very first frames after the snap have no two-step history.
            for (int warm = 0; warm < 144; warm++)
                yield return null;
            float worstRender = 0f, worstRaw = 0f;
            float rawMin = float.PositiveInfinity, rawMax = float.NegativeInfinity;
            int frames = 0, badFrames = 0, worstFrame = -1, lastSteps = follower.debugFixedStepCount;
            string worstDetail = "";
            yield return null;
            lastRender = follower.transform.position;
            lastRaw = rig.transform.position;
            while (frames < 288)
            {
                yield return null;
                float dt = Time.deltaTime;
                float speed = rig.body3d.linearVelocity.magnitude;
                if (dt > 0f && speed > 10f)
                {
                    float renderRatio = (follower.transform.position - lastRender).magnitude / dt / speed;
                    float rawRatio = (rig.transform.position - lastRaw).magnitude / dt / speed;
                    float dev = Mathf.Abs(renderRatio - 1f);
                    if (dev > 0.05f) badFrames++;
                    if (dev > worstRender)
                    {
                        worstFrame = frames;
                        worstDetail = "frame " + frames + ": ratio " + F(renderRatio) + ", raw fraction " + F(follower.debugRawFraction)
                            + ", fixed steps this frame " + (follower.debugFixedStepCount - lastSteps) + ", dt " + F(dt) + ", fixedTime " + F(Time.fixedTime) + ", time " + F(Time.time);
                    }
                    worstRender = Mathf.Max(worstRender, dev);
                    worstRaw = Mathf.Max(worstRaw, Mathf.Abs(rawRatio - 1f));
                }
                lastRender = follower.transform.position;
                lastRaw = rig.transform.position;
                lastSteps = follower.debugFixedStepCount;
                rawMin = Mathf.Min(rawMin, follower.debugRawFraction);
                rawMax = Mathf.Max(rawMax, follower.debugRawFraction);
                frames++;
            }

            report.AppendLine("  REPORT judder window: raw interpolation fraction " + F(rawMin) + ".." + F(rawMax)
                + " ((now - last fixed time)/dt; negative = the fixed clock ran ahead of the frame clock); frames over 5 %: " + badFrames + " of " + frames
                + "; worst " + worstDetail);
            Check(worstRender <= 0.05f, "J", "at 144 fps the render pose moves at the physics speed every frame (worst deviation " + F(worstRender * 100f) + " %, gate 5 %)");
            Check(worstRaw > 0.5f, "J", "the raw 50 Hz physics pose does not (worst deviation " + F(worstRaw * 100f) + " %): the metric sees judder");
        }

        /// <summary>Flies with the aim held at (elevation, azimuth) degrees from the nose for <paramref name="seconds"/>.</summary>
        private IEnumerator Fly(MavF16NescPilotRig rig, MavF16NescMouseAimPilotCommandSource source, float seconds,
            float elevationDeg, float azimuthDeg, Action<MavFlightState> sample)
        {
            holdLevelAim = false;
            float t = 0f;
            while (t < seconds)
            {
                Quaternion offset = Quaternion.Euler(-elevationDeg, azimuthDeg, 0f);
                source.injectedAimWorldPoint = rig.transform.position + rig.transform.rotation * (offset * Vector3.forward) * 1000f;
                yield return null;
                t += Time.deltaTime;
                if (sample != null)
                    sample(rig.body.debugState);
            }

            holdLevelAim = true;
        }

        /// <summary>Aims at a level point ahead, so the mouse levels the wings and the nose.</summary>
        private IEnumerator LevelOut(MavF16NescPilotRig rig, MavF16NescMouseAimPilotCommandSource source, float seconds)
        {
            holdLevelAim = true;
            float t = 0f;
            while (t < seconds)
            {
                yield return null;
                t += Time.deltaTime;
            }
        }

        private IEnumerator Radar(MavF16NescPilotRig rig, MavF16NescGameSession session, MavF16NescGameHud hud)
        {
            GameObject target = new GameObject("f16ng-radar-target");
            MavRadarSignature sig = target.AddComponent<MavRadarSignature>();
            sig.team = 1;
            sig.isAirTarget = true;
            sig.displayName = "Test target";
            // A real air target carries a Rigidbody; the radar grades a track Tracked (lockable) only with one.
            Rigidbody targetBody = target.AddComponent<Rigidbody>();
            targetBody.isKinematic = true;
            targetBody.useGravity = false;
            MavTrackLockController lockController = session.lockController;
            holdLevelAim = false;
            bool locked = false;
            string line = "";
            // The radar scans on UNSCALED (real) time while the lock authority ages tracks on game time. With the
            // captured 144 fps batch clock game time outruns real time and every radar track looks stale to the lock,
            // so this section runs at real-time frame pacing, as in play. The wait is bounded by real time (8 s).
            float savedCapture = Time.captureDeltaTime;
            Time.captureDeltaTime = 0f;
            float t = 0f;
            float realStart = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - realStart < 8f && t < 120f)
            {
                Vector3 fwd = rig.transform.forward;
                fwd.y = 0f;
                target.transform.position = rig.transform.position + fwd.normalized * 4000f;
                session.source.injectedAimWorldPoint = LevelFlightPathAim(rig);
                yield return null;
                t += Time.deltaTime;
                if (lockController != null && lockController.LockedTrackId != 0)
                {
                    locked = true;
                    line = MavF16NescGameHud.Format(hud.Gather());
                    break;
                }
            }

            Time.captureDeltaTime = savedCapture;
            holdLevelAim = true;
            MavRadarSensor radar = rig.GetComponent<MavRadarSensor>();
            if (radar != null)
                report.AppendLine("  REPORT radar: candidates " + radar.debugCandidateCount + ", contacts " + radar.debugContactCount + ", scans " + radar.debugScanCount
                    + ", rescans " + radar.debugCandidateRescanCount + ", rejected range " + radar.debugRejectedRange + ", angle " + radar.debugRejectedAngle
                    + ", ownship " + radar.debugRejectedOwnship + ", line of sight " + radar.debugRejectedLineOfSight);
            Check(locked, "R", "a team-1 air target 4 km ahead is tracked and locked by the existing lock authority within 8 s of real time ("
                + (lockController != null ? lockController.debugLockedTrackName : "no lock controller") + ")");
            Check(locked && session.lockController != null
                  && !string.IsNullOrEmpty(MavLockHudPresentation.FormatPlayerLine(session.lockController, session.engagementView))
                  && line.Contains(MavLockHudPresentation.FormatPlayerLine(session.lockController, session.engagementView)), "R",
                "the HUD shows the lock line");
            Object.Destroy(target);
            yield return null;
        }

        // ================================================================== legacy

        private IEnumerator LegacyScene(MavAircraftKind kind, bool hasSelection, string label)
        {
            report.AppendLine();
            report.AppendLine("[legacy path: " + label + "]");
            MavGameSession.SelectedAircraft = kind;
            MavGameSession.HasSelection = hasSelection;
            Time.captureDeltaTime = 1f / 50f;
            SceneManager.LoadScene(MavSceneNames.InGame);
            for (int i = 0; i < 25; i++)
                yield return null;

            GameObject player = GameObject.Find(MavF16NescGameEntry.PlayerName);
            bool legacyStack = player != null && player.activeInHierarchy && player.GetComponent<MavMouseFlightJet>() != null
                && player.GetComponent<MavInstructorController>() != null && player.GetComponent<MavF16NescPilotRig>() == null;
            Check(legacyStack, "L", label + ": \"Mav_Player\" is the active legacy aircraft (jet + instructor), no NESC rig");
            bool noNesc = Object.FindFirstObjectByType<MavF16NescGameSession>() == null && Object.FindFirstObjectByType<MavF16NescPilotRig>() == null;
            Check(noNesc, "L", label + ": no NESC session or rig exists");
            MavFlightPhysicsOwnership own = player != null ? player.GetComponent<MavFlightPhysicsOwnership>() : null;
            Check(own != null && own.owner == MavFlightPhysicsOwner.Legacy, "L", label + ": physics ownership is Legacy");
        }

        // ================================================================== helpers

        private static float BankDeg(Quaternion q)
        {
            Vector3 right = q * Vector3.right;
            return Mathf.Asin(Mathf.Clamp(-right.y, -1f, 1f)) * Mathf.Rad2Deg;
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
            return string.IsNullOrEmpty(s) ? "" : (s.Length <= 180 ? s : s.Substring(0, 180) + "...");
        }
    }
}
