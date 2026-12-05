using System;
using UnityEngine;
using MaverickFresh.Combat.Targeting;
using MaverickFresh.FlightDynamics;
using MaverickFresh.FlightDynamics.F16Nesc;
using Object = UnityEngine.Object;

namespace MaverickFresh
{
    /// <summary>
    /// Puts the NESC F-16 (<see cref="MavF16NescPilotRig"/>) into the game scene when the player chose the F-16C.
    ///
    /// Called from the very top of <see cref="MavFreshBootstrap"/>'s Awake: when it takes over, the bootstrap returns at
    /// once and the legacy stack is NEVER built - no jet, aero body, engine, instructor, Rigidbody rewrites or air start,
    /// and the scene's applier is never asked to apply the F-16C (so the frozen Morelli auto-setup builds nothing).
    /// Every other aircraft, and no selection, keeps the legacy path untouched.
    ///
    /// What it builds:
    ///   - the physics aircraft, named "Mav_Player" (player resolver, enemy AI and the air-to-air stack find it by that
    ///     name): the NESC rig with the mouse-aim command source, started at a configured trim (1 500 m, 165 m/s,
    ///     about Mach 0.49) on its first physics step under its own ownership authority;
    ///   - a render-only pose "Mav_Player_RenderPose" carrying a copy of the scene's F-16 visual; the scene's existing
    ///     mouse-flight camera rig is pointed at it, so the camera and model are interpolated, never stepped at 50 Hz;
    ///   - the game HUD and session (start status, ground impact, restart);
    ///   - the existing air-to-air stack (sensor suite, radar signature, track owner, radar, lock authority).
    /// The legacy "Mav_Player" is renamed and deactivated. Air-to-ground stays frozen.
    ///
    /// Fails closed BEFORE touching the legacy objects: if anything throws while building, what was built is destroyed
    /// and false is returned, so the bootstrap runs the legacy path as before.
    /// </summary>
    public static class MavF16NescGameEntry
    {
        public const string PlayerName = "Mav_Player";
        public const string LegacyRenamed = "Mav_Player (legacy, inactive: NESC F-16 flying)";
        public const string RenderPoseName = "Mav_Player_RenderPose";
        public const string SessionName = "Mav_F16Nesc_GameSession";
        public const string AirToAirHostName = "Mav_F16Nesc_AirToAir";
        public const string MouseRigName = "MaverickFresh_MouseFlightRig";

        /// <summary>Game spawn: straight and level at 1 500 m, 165 m/s true airspeed (about Mach 0.49).</summary>
        public const float SpawnAltitudeM = 1500f;
        public const float SpawnTrueAirspeedMps = 165f;

        /// <summary>The last takeover's outcome, for the HUD and tests.</summary>
        public static string LastStatus = "not attempted";

        /// <summary>Pure: whether the game scene should fly the NESC F-16 instead of the legacy stack.</summary>
        public static bool ShouldTakeOver(string sceneName, bool setupOnAwake, bool hasSelection, MavAircraftKind selected)
        {
            return string.Equals(sceneName, MavSceneNames.InGame, StringComparison.Ordinal)
                && setupOnAwake
                && hasSelection
                && selected == MavAircraftKind.F16C;
        }

        /// <summary>The bootstrap's hook. True: the NESC F-16 was built and the bootstrap must not build the legacy stack.</summary>
        public static bool TryTakeOver(MavFreshBootstrap bootstrap)
        {
            if (bootstrap == null)
                return false;

            if (!ShouldTakeOver(bootstrap.gameObject.scene.name, bootstrap.setupOnAwake,
                    MavGameSession.HasSelection, MavGameSession.SelectedAircraft))
                return false;

            BuiltObjects built = new BuiltObjects();
            try
            {
                Build(bootstrap, built);
                LastStatus = "NESC F-16 built; the legacy stack was not set up";
                return true;
            }
            catch (Exception e)
            {
                built.DestroyAll();
                LastStatus = "NESC takeover FAILED, legacy path used: " + e.GetType().Name + ": " + e.Message;
                Debug.LogError("[Maverick/F-16 NESC game] " + LastStatus + "\n" + e.StackTrace);
                return false;
            }
        }

        private sealed class BuiltObjects
        {
            public GameObject aircraft, renderPose, session, airToAir;

            public void DestroyAll()
            {
                GameObject airfield = GameObject.Find(MavWtAirfield.RootName);
                if (airfield != null) Object.Destroy(airfield);
                if (airToAir != null) Object.Destroy(airToAir);
                if (session != null) Object.Destroy(session);
                if (renderPose != null) Object.Destroy(renderPose);
                if (aircraft != null) Object.Destroy(aircraft);
            }
        }

        private static void Build(MavFreshBootstrap bootstrap, BuiltObjects built)
        {
            string playerName = string.IsNullOrEmpty(bootstrap.genericPlayerName) ? PlayerName : bootstrap.genericPlayerName;
            GameObject legacy = GameObject.Find(playerName);
            Vector3 start = legacy != null ? legacy.transform.position : Vector3.zero;
            float headingDeg = legacy != null ? legacy.transform.eulerAngles.y : 0f;

            // ---- physics aircraft (temporary name until the legacy object is out of the way)
            MavF16NescPilotRig rig = MavF16NescPilotRig.Create(PlayerName + " (NESC, building)", MavF16NescCommandSourceKind.MouseAim, true);
            built.aircraft = rig.gameObject;
            rig.transform.position = new Vector3(start.x, SpawnAltitudeM, start.z);
            rig.useConfiguredStartCondition = true;
            rig.startAltitudeM = SpawnAltitudeM;
            rig.startTrueAirspeedMps = SpawnTrueAirspeedMps;
            rig.startHeadingDeg = headingDeg;

            // ---- the War-Thunder-style layers: pilot G and airframe limits, landing gear, provisional Mach model.
            rig.withPilotState = true;
            rig.withLandingGear = true;
            rig.provisionalMachModel = true;
            rig.startOnRunway = MavF16NescGameSession.NextStartOnRunway;
            Vector3 airfieldCentre = new Vector3(start.x, 0f, start.z);
            MavWtAirfield.Build(airfieldCentre, headingDeg);
            if (rig.startOnRunway)
            {
                Vector3 takeOff = MavWtAirfield.TakeOffPoint(airfieldCentre, headingDeg);
                rig.transform.position = new Vector3(takeOff.x, 50f, takeOff.z);
            }
            rig.EnsureStack();

            // ---- render pose + visual
            GameObject renderPose = new GameObject(RenderPoseName);
            built.renderPose = renderPose;
            MavF16NescRenderPoseFollower follower = renderPose.AddComponent<MavF16NescRenderPoseFollower>();
            GameObject visualSource = null;
            MavAircraftVisualSwitcher switcher = legacy != null ? legacy.GetComponent<MavAircraftVisualSwitcher>() : null;
            if (switcher != null)
                visualSource = switcher.f16Visual;
            MavF16NescVisualMapping.AttachCopy(visualSource, renderPose.transform, "Visual (F-16, no collider)");
            follower.Bind(rig.transform);
            rig.renderFollower = follower;

            // ---- camera / aim rig (the scene's existing one; camera and aim only, no physics)
            MavMouseFlightRig aimRig = null;
            GameObject rigGo = GameObject.Find(MouseRigName);
            if (rigGo != null)
                aimRig = rigGo.GetComponent<MavMouseFlightRig>();
            if (aimRig == null)
            {
                rigGo = rigGo != null ? rigGo : new GameObject(MouseRigName);
                aimRig = rigGo.AddComponent<MavMouseFlightRig>();
            }

            aimRig.aircraft = renderPose.transform;
            aimRig.playerCamera = bootstrap.mainCamera != null ? bootstrap.mainCamera : Camera.main;
            aimRig.mouseSensitivity = bootstrap.mouseSensitivity;
            aimRig.aimDistance = bootstrap.aimDistance;
            aimRig.aimInputMode = bootstrap.aimInputMode;
            aimRig.showCursorInCursorMode = true;
            aimRig.cameraLooksAtAimWithoutFreeLook = false;

            MavF16NescMouseAimPilotCommandSource source = rig.commandSource as MavF16NescMouseAimPilotCommandSource;
            if (source == null)
                throw new InvalidOperationException("the NESC rig did not wire a mouse-aim command source");
            source.aimRig = aimRig;

            // ---- HUD + session
            GameObject session = new GameObject(SessionName);
            built.session = session;
            MavF16NescGameSession sessionComponent = session.AddComponent<MavF16NescGameSession>();
            sessionComponent.rig = rig;
            sessionComponent.follower = follower;
            sessionComponent.aimRig = aimRig;
            sessionComponent.source = source;
            MavF16NescGameHud hud = session.AddComponent<MavF16NescGameHud>();
            hud.session = sessionComponent;
            MavF16NescGEffectsOverlay gEffects = session.AddComponent<MavF16NescGEffectsOverlay>();
            gEffects.pilot = rig.pilotState;
            sessionComponent.gEffects = gEffects;

            // ---- the legacy player goes out of the way; the NESC aircraft takes its name
            if (legacy != null)
            {
                legacy.name = LegacyRenamed;
                legacy.SetActive(false);
            }

            rig.gameObject.name = PlayerName;

            foreach (MavFreshHud legacyHud in Object.FindObjectsByType<MavFreshHud>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                legacyHud.enabled = false;

            // ---- air-to-air (non-critical: a failure here is reported, the aircraft still flies)
            try
            {
                InstallAirToAir(rig.gameObject, built);
                sessionComponent.lockController = rig.GetComponent<MavTrackLockController>();
                sessionComponent.engagementView = rig.GetComponent<MavEngagementView>();
            }
            catch (Exception e)
            {
                sessionComponent.airToAirStatus = "air-to-air not installed: " + e.Message;
                Debug.LogWarning("[Maverick/F-16 NESC game] " + sessionComponent.airToAirStatus);
            }

            // ---- combat loop: damage, gun, missiles, flares, warnings, opponents (non-critical, like air-to-air)
            try
            {
                InstallCombat(rig, sessionComponent, switcher != null ? switcher.f15Visual : null);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Maverick/F-16 NESC game] combat loop not installed: " + e.Message);
            }
        }

        /// <summary>
        /// The player's side of the combat loop (damage state, combatant entry, gun, weapons) and the skirmish that brings
        /// opponents. The physics aircraft gains no collider, renderer or force: weapons are data stepped on their own.
        /// </summary>
        private static void InstallCombat(MavF16NescPilotRig rig, MavF16NescGameSession session, GameObject enemyVisual)
        {
            GameObject aircraft = rig.gameObject;
            MavAircraftDamageState damage = aircraft.GetComponent<MavAircraftDamageState>();
            if (damage == null)
                damage = aircraft.AddComponent<MavAircraftDamageState>();
            damage.displayName = "Player F-16";
            damage.team = 0;
            damage.maxHealth = 100f;
            damage.health = 100f;
            damage.disableOnDestroyed = false;

            MavWtCombatant me = aircraft.AddComponent<MavWtCombatant>();
            me.isPlayer = true;
            me.team = 0;
            me.displayName = "Player F-16";
            me.hitRadiusM = 5f;
            me.body = rig.body3d;
            me.damageReceiver = damage;
            MavF16NescMouseAimPilotCommandSource source = session.source;
            me.heatScale = () => source != null && MavF16NescThrottleLever.IsAfterburner(source.leverPercent) ? 2f : 1f;

            MavWtGun gun = aircraft.AddComponent<MavWtGun>();
            gun.owner = me;
            gun.frame = aircraft.transform;

            MavWtPlayerWeapons weapons = aircraft.AddComponent<MavWtPlayerWeapons>();
            weapons.owner = me;
            weapons.gun = gun;
            weapons.frame = aircraft.transform;
            weapons.lockController = session.lockController;
            weapons.pilot = rig.pilotState;

            MavWtCombatScenario scenario = session.gameObject.AddComponent<MavWtCombatScenario>();
            scenario.player = me;
            scenario.enemyVisualSource = enemyVisual;

            session.weapons = weapons;
            session.playerCombatant = me;
            session.playerDamage = damage;
            session.scenario = scenario;
        }

        private static void InstallAirToAir(GameObject aircraft, BuiltObjects built)
        {
            MavF22SensorSuite sensors = aircraft.GetComponent<MavF22SensorSuite>();
            if (sensors == null)
                sensors = aircraft.AddComponent<MavF22SensorSuite>();
            sensors.ownTeam = 0;

            MavRadarSignature signature = aircraft.GetComponent<MavRadarSignature>();
            if (signature == null)
                signature = aircraft.AddComponent<MavRadarSignature>();
            signature.team = 0;
            signature.displayName = "Player F-16 (NESC)";

            // Built inactive so its Awake does not run Setup before the aircraft is assigned.
            GameObject host = new GameObject(AirToAirHostName);
            host.SetActive(false);
            built.airToAir = host;
            MavCASStarterBootstrap starter = host.AddComponent<MavCASStarterBootstrap>();
            starter.setupOnAwake = false;
            starter.addRangeSpawner = false;
            starter.aircraftObject = aircraft;
            host.SetActive(true);
            starter.Setup();
        }
    }
}
