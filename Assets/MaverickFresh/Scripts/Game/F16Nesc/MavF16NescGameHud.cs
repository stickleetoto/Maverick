using System.Globalization;
using System.Text;
using UnityEngine;
using MaverickFresh.FlightDynamics;
using MaverickFresh.FlightDynamics.F16Nesc;

namespace MaverickFresh
{
    /// <summary>What the NESC F-16 game HUD shows, gathered once per frame (pure data, so the text is testable).</summary>
    public struct MavF16NescGameHudData
    {
        public bool started;
        public bool startRefused;
        public string startStatus;
        public float trueAirspeedMps;
        public float densityKgM3;
        public float calibratedKnots;
        public float mach;
        public float altitudeM;
        public float loadFactorG;
        public bool loadFactorValid;
        public float alphaDeg;
        public float leverPercent;
        public float thrustLbf;
        public bool throttleLimited;
        public bool pitchRaised;
        public bool beyondModelMach;
        public bool provisionalMach;
        public string lockLine;
        public bool groundImpact;
        public string crashReason;
        public string airToAirStatus;

        // pilot / airframe / instructor
        public bool hasPilot;
        public float greyout01, blackout01, redout01;
        public bool gloc;
        public bool overG;
        public bool overspeed;
        public float structuralDamage01;
        public bool instructorOn;
        public bool gLimited;
        public float allowedG;
        public bool groundAvoidance;

        // gear
        public bool hasGear;
        public float gearExtended01;
        public bool gearHandleDown;
        public bool gearFailed;
        public bool weightOnWheels;
        public float brake01;
        public bool tailScrape;
        public string airfieldStatus;

        // weapons
        public bool hasWeapons;
        public int gunRounds;
        public string seekerStatus;
        public int flares;
        public int incomingMissiles;
        public float nearestMissileRangeM;
        public int rwrContacts;
        public string rwrText;
        public int kills;
        public string scenarioStatus;
    }

    /// <summary>
    /// The game HUD for the NESC F-16 (OnGUI; F12 hides it): speed (KTAS/KEAS/KCAS), Mach, altitude, G, AoA, throttle
    /// with AB; the Mach governor and provisional-Mach notices; pilot and airframe warnings (G-LIMIT, OVER-G, OVERSPEED,
    /// damage, PULL UP); gear, brakes and the airfield; weapons (gun rounds, missile seeker, flares), MISSILE and radar
    /// warnings, kills; the lock line; and boresight / aim / flight-path / seeker / gun-lead markers at the render pose.
    /// Read-only: it changes nothing on the aircraft.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MavF16NescGameHud : MonoBehaviour
    {
        public const string MachLimitText = "MACH LIMIT";
        public const string BeyondModelMachText = "BEYOND MODEL MACH - OUTSIDE THE FLIGHT MODEL";
        public const string ProvisionalMachText = "PROVISIONAL MACH MODEL (above M0.6: no public F-16 transonic data)";
        public const string GroundImpactText = "SORTIE OVER - R restart, F9 runway, F10 air";
        public const string MissileWarningText = "MISSILE";
        public const string PullUpText = "PULL UP";
        public const string OverGText = "OVER-G";

        public MavF16NescGameSession session;
        public bool show = true;
        public KeyCode toggleKey = KeyCode.F12;
        public float markerDistanceM = 800f;

        public string debugLastText = "";

        private GUIStyle box, big, warn, danger, centerWarn;

        private void Update()
        {
            if (MavFreshInput.GetKeyDown(toggleKey))
                show = !show;
        }

        public MavF16NescGameHudData Gather()
        {
            MavF16NescGameHudData d = new MavF16NescGameHudData();
            if (session == null || session.rig == null)
                return d;

            MavF16NescPilotRig rig = session.rig;
            d.started = session.Started;
            d.startRefused = session.StartRefused;
            d.startStatus = rig.debugStartStatus;
            d.groundImpact = session.groundImpact;
            d.crashReason = session.crashReason;
            d.airToAirStatus = session.airToAirStatus;
            d.airfieldStatus = session.airfieldStatus;

            if (rig.body != null)
            {
                MavFlightState s = rig.body.debugState;
                d.trueAirspeedMps = s.trueAirspeedMps;
                d.densityKgM3 = rig.body.debugAtmosphere.densityKgM3;
                d.calibratedKnots = MaverickFresh.FlightDynamics.Sim.MavAirDataMath.CalibratedAirspeedKnots(s.mach, rig.body.debugAtmosphere.pressurePa);
                d.mach = s.mach;
                d.altitudeM = rig.transform.position.y;
                d.loadFactorValid = s.specificForceValid;
                d.loadFactorG = s.specificForceValid ? s.LoadFactorNz : 1f;
                d.alphaDeg = s.AlphaDeg;
            }

            if (session.source != null)
            {
                d.leverPercent = session.source.leverPercent;
                d.instructorOn = session.source.instructorProtections;
                d.gLimited = session.source.debugGLimited;
                d.allowedG = session.source.debugAllowedLoadFactorG;
                d.groundAvoidance = session.source.debugGroundAvoidance;
                d.brake01 = session.source.debugBrake01;
            }
            if (rig.thrust != null)
                d.thrustLbf = rig.thrust.debugThrustLbf;
            if (rig.law != null)
            {
                d.throttleLimited = rig.law.debugGovernor.throttleLimited;
                d.pitchRaised = rig.law.debugGovernor.pitchRaised;
                d.beyondModelMach = rig.law.debugGovernor.beyondModelMach;
            }
            d.provisionalMach = rig.gameAero != null && rig.gameAero.debugMachEffectsActive;

            if (rig.pilotState != null)
            {
                MavF16NescPilotState p = rig.pilotState;
                d.hasPilot = true;
                d.greyout01 = p.gEffectsEnabled ? p.pilot.Greyout01 : 0f;
                d.blackout01 = p.gEffectsEnabled ? p.pilot.Blackout01 : 0f;
                d.redout01 = p.gEffectsEnabled ? p.pilot.redout01 : 0f;
                d.gloc = p.Incapacitated;
                d.overG = p.airframe.overG;
                d.overspeed = p.airframe.overspeed;
                d.structuralDamage01 = p.airframe.damage01;
            }

            if (rig.landingGear != null)
            {
                MavF16NescLandingGear g = rig.landingGear;
                d.hasGear = true;
                d.gearExtended01 = g.extended01;
                d.gearHandleDown = g.handleDown;
                d.gearFailed = g.gearFailed;
                d.weightOnWheels = g.WeightOnWheels;
                d.tailScrape = g.tailScrape;
            }

            if (session.weapons != null)
            {
                MavWtPlayerWeapons w = session.weapons;
                d.hasWeapons = true;
                d.gunRounds = w.gun != null ? w.gun.rounds : 0;
                d.seekerStatus = w.seekerStatus;
                d.flares = w.flares;
                d.incomingMissiles = w.incomingMissiles;
                d.nearestMissileRangeM = w.nearestMissileRangeM;
                d.rwrContacts = w.rwr.Count;
                StringBuilder r = new StringBuilder();
                for (int i = 0; i < w.rwr.Count && i < 3; i++)
                {
                    if (i > 0) r.Append("  ");
                    r.Append(w.rwr[i].name).Append(' ').Append(Mathf.RoundToInt(w.rwr[i].bearingDeg).ToString(CultureInfo.InvariantCulture))
                     .Append("deg ").Append((w.rwr[i].rangeM / 1000f).ToString("F0", CultureInfo.InvariantCulture)).Append("km");
                }
                d.rwrText = r.ToString();
            }

            if (session.scenario != null)
            {
                d.kills = session.scenario.kills;
                d.scenarioStatus = session.scenario.status;
            }

            d.lockLine = session.lockController != null
                ? MavLockHudPresentation.FormatPlayerLine(session.lockController, session.engagementView)
                : string.Empty;
            return d;
        }

        /// <summary>The HUD text (pure).</summary>
        public static string Format(MavF16NescGameHudData d)
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            StringBuilder t = new StringBuilder(512);
            if (d.startRefused)
            {
                t.Append("F-16 NESC: START REFUSED (nothing armed)\n").Append(d.startStatus);
                return t.ToString();
            }

            if (!d.started)
                return "F-16 NESC: starting...";

            float ktas = d.trueAirspeedMps / 0.514444f;
            float keas = d.densityKgM3 > 0f ? ktas * Mathf.Sqrt(d.densityKgM3 / 1.225f) : 0f;
            t.Append("F-16 (NASA NESC model)\n");
            t.Append(ktas.ToString("F0", ci)).Append(" KTAS   ").Append(keas.ToString("F0", ci)).Append(" KEAS   ")
             .Append(d.calibratedKnots.ToString("F0", ci)).Append(" KCAS   M ").Append(d.mach.ToString("F2", ci)).Append('\n');
            t.Append("ALT ").Append((d.altitudeM / 0.3048f).ToString("F0", ci)).Append(" ft   G ")
             .Append(d.loadFactorG.ToString("F1", ci)).Append("   AOA ").Append(d.alphaDeg.ToString("F1", ci)).Append('\n');
            t.Append("THR ").Append(d.leverPercent.ToString("F0", ci)).Append(" %");
            if (MavF16NescThrottleLever.IsAfterburner(d.leverPercent))
                t.Append(" AB");
            t.Append("   ").Append(d.thrustLbf.ToString("F0", ci)).Append(" lbf\n");

            if (d.beyondModelMach)
                t.Append(BeyondModelMachText).Append('\n');
            else if (d.throttleLimited || d.pitchRaised)
                t.Append(MachLimitText).Append('\n');
            if (d.provisionalMach)
                t.Append(ProvisionalMachText).Append('\n');

            if (d.hasPilot)
            {
                t.Append("INSTR ").Append(d.instructorOn ? "ON" : "OFF");
                if (d.gLimited)
                    t.Append("  G-LIMIT ").Append(d.allowedG.ToString("F1", ci));
                if (d.structuralDamage01 > 0.001f)
                    t.Append("  AIRFRAME DMG ").Append((d.structuralDamage01 * 100f).ToString("F0", ci)).Append('%');
                t.Append('\n');
                if (d.overG) t.Append(OverGText).Append('\n');
                if (d.overspeed) t.Append("OVERSPEED").Append('\n');
                if (d.gloc) t.Append("G-LOC").Append('\n');
            }
            if (d.groundAvoidance)
                t.Append(PullUpText).Append('\n');

            if (d.hasGear)
            {
                t.Append("GEAR ");
                if (d.gearFailed) t.Append("LOST");
                else if (d.gearExtended01 >= 0.999f) t.Append("DOWN");
                else if (d.gearExtended01 <= 0.001f) t.Append("UP");
                else t.Append(d.gearHandleDown ? "LOWERING" : "RAISING");
                if (d.weightOnWheels) t.Append("  WOW");
                if (d.brake01 > 0.01f) t.Append("  BRAKES");
                if (d.tailScrape) t.Append("  TAIL SCRAPE");
                t.Append('\n');
                if (!string.IsNullOrEmpty(d.airfieldStatus) && d.weightOnWheels)
                    t.Append(d.airfieldStatus).Append('\n');
            }

            if (d.hasWeapons)
            {
                t.Append("GUN ").Append(d.gunRounds.ToString(ci)).Append("   ").Append(d.seekerStatus).Append("   FLR ").Append(d.flares.ToString(ci)).Append('\n');
                if (d.incomingMissiles > 0)
                    t.Append(MissileWarningText).Append(" x").Append(d.incomingMissiles.ToString(ci)).Append("  ")
                     .Append((d.nearestMissileRangeM / 1000f).ToString("F1", ci)).Append(" km\n");
                if (d.rwrContacts > 0)
                    t.Append("RWR ").Append(d.rwrText).Append('\n');
                t.Append("KILLS ").Append(d.kills.ToString(ci));
                if (!string.IsNullOrEmpty(d.scenarioStatus))
                    t.Append("   ").Append(d.scenarioStatus);
                t.Append('\n');
            }

            if (!string.IsNullOrEmpty(d.lockLine))
                t.Append(d.lockLine).Append('\n');
            if (d.groundImpact)
                t.Append(string.IsNullOrEmpty(d.crashReason) ? "GROUND IMPACT" : d.crashReason).Append('\n').Append(GroundImpactText).Append('\n');
            return t.ToString();
        }

        private void OnGUI()
        {
            if (!show || session == null)
                return;

            EnsureStyles();
            MavF16NescGameHudData d = Gather();
            debugLastText = Format(d);

            bool danger_ = d.startRefused || d.beyondModelMach || d.groundImpact || d.overG || d.gloc || d.incomingMissiles > 0 || d.groundAvoidance;
            GUIStyle style = danger_ ? danger : (d.throttleLimited || d.pitchRaised || d.gLimited || d.provisionalMach ? warn : box);
            GUI.Box(new Rect(10f, 10f, 520f, 300f), debugLastText, style);

            if (d.groundImpact)
                GUI.Label(new Rect(Screen.width * 0.5f - 350f, Screen.height * 0.35f, 700f, 70f),
                    (string.IsNullOrEmpty(d.crashReason) ? "" : d.crashReason + "\n") + GroundImpactText, big);
            else if (d.incomingMissiles > 0)
                GUI.Label(new Rect(Screen.width * 0.5f - 150f, Screen.height * 0.22f, 300f, 40f), MissileWarningText, centerWarn);
            else if (d.groundAvoidance)
                GUI.Label(new Rect(Screen.width * 0.5f - 150f, Screen.height * 0.22f, 300f, 40f), PullUpText, centerWarn);

            DrawMarkers();
        }

        private void DrawMarkers()
        {
            Camera cam = session.aimRig != null && session.aimRig.playerCamera != null ? session.aimRig.playerCamera : Camera.main;
            if (cam == null || session.follower == null || !session.follower.hasPose)
                return;

            Transform pose = session.follower.transform;
            DrawMarker(cam, pose.position + pose.forward * markerDistanceM, "+");
            if (session.aimRig != null)
                DrawMarker(cam, session.aimRig.MouseAimPos, "o");
            Vector3 speed = session.follower.RenderSpeedVector;
            if (speed.sqrMagnitude > 1f)
                DrawMarker(cam, pose.position + speed.normalized * markerDistanceM, "(-)");

            MavWtPlayerWeapons w = session.weapons;
            if (w == null)
                return;
            if (w.seekerTarget != null)
                DrawMarker(cam, w.seekerTarget.transform.position, "[ ]");
            MavWtCombatant locked = w.RadarLockedCombatant();
            if (locked != null && w.owner != null && w.gun != null)
            {
                float tof;
                Vector3 lead = MavWtWeaponMath.GunLeadPoint(w.owner.transform.position, w.owner.VelocityMps, locked.transform.position, locked.VelocityMps, w.gun.muzzleSpeedMps, out tof);
                if (tof < 3f)
                    DrawMarker(cam, pose.position + (lead - w.owner.transform.position), "<>");
            }
        }

        private void DrawMarker(Camera cam, Vector3 world, string glyph)
        {
            Vector3 s = cam.WorldToScreenPoint(world);
            if (s.z <= 0f)
                return;
            GUI.Label(new Rect(s.x - 20f, Screen.height - s.y - 12f, 40f, 24f), glyph, big);
        }

        private void EnsureStyles()
        {
            if (box != null)
                return;
            box = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 14, wordWrap = true };
            warn = new GUIStyle(box);
            warn.normal.textColor = new Color(1f, 0.75f, 0.2f);
            danger = new GUIStyle(box);
            danger.normal.textColor = new Color(1f, 0.3f, 0.3f);
            big = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 20, fontStyle = FontStyle.Bold };
            big.normal.textColor = Color.green;
            centerWarn = new GUIStyle(big) { fontSize = 30 };
            centerWarn.normal.textColor = new Color(1f, 0.25f, 0.2f);
        }
    }
}
