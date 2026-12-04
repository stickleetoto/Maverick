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
        public string lockLine;
        public bool groundImpact;
        public string airToAirStatus;
    }

    /// <summary>
    /// The game HUD for the NESC F-16 (OnGUI; F12 hides it): speed (KTAS/KEAS), Mach, altitude, G, AoA, throttle lever
    /// with AB, the Mach-limit warnings (amber MACH LIMIT while the governor limits throttle or raises the nose; red
    /// BEYOND MODEL MACH 0.6), the lock line from the existing lock authority, and boresight / aim / flight-path
    /// markers drawn at the render pose. Read-only: it changes nothing on the aircraft.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MavF16NescGameHud : MonoBehaviour
    {
        public const string MachLimitText = "MACH LIMIT";
        public const string BeyondModelMachText = "BEYOND MODEL MACH 0.6 - NO MACH EFFECTS IN THE F-16 MODEL";
        public const string GroundImpactText = "GROUND IMPACT - press R to restart";

        public MavF16NescGameSession session;
        public bool show = true;
        public KeyCode toggleKey = KeyCode.F12;
        public float markerDistanceM = 800f;

        public string debugLastText = "";

        private GUIStyle box, big, warn, danger;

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
            d.airToAirStatus = session.airToAirStatus;

            if (rig.body != null)
            {
                MavFlightState s = rig.body.debugState;
                d.trueAirspeedMps = s.trueAirspeedMps;
                d.densityKgM3 = rig.body.debugAtmosphere.densityKgM3;
                d.mach = s.mach;
                d.altitudeM = rig.transform.position.y;
                d.loadFactorValid = s.specificForceValid;
                d.loadFactorG = s.specificForceValid ? s.LoadFactorNz : 1f;
                d.alphaDeg = s.AlphaDeg;
            }

            if (session.source != null)
                d.leverPercent = session.source.leverPercent;
            if (rig.thrust != null)
                d.thrustLbf = rig.thrust.debugThrustLbf;
            if (rig.law != null)
            {
                d.throttleLimited = rig.law.debugGovernor.throttleLimited;
                d.pitchRaised = rig.law.debugGovernor.pitchRaised;
                d.beyondModelMach = rig.law.debugGovernor.beyondModelMach;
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
            StringBuilder t = new StringBuilder(256);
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
            t.Append(ktas.ToString("F0", ci)).Append(" KTAS   ").Append(keas.ToString("F0", ci)).Append(" KEAS   M ")
             .Append(d.mach.ToString("F2", ci)).Append('\n');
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
            if (!string.IsNullOrEmpty(d.lockLine))
                t.Append(d.lockLine).Append('\n');
            if (d.groundImpact)
                t.Append(GroundImpactText).Append('\n');
            return t.ToString();
        }

        private void OnGUI()
        {
            if (!show || session == null)
                return;

            EnsureStyles();
            MavF16NescGameHudData d = Gather();
            debugLastText = Format(d);

            GUIStyle style = d.startRefused || d.beyondModelMach || d.groundImpact ? danger
                : (d.throttleLimited || d.pitchRaised ? warn : box);
            GUI.Box(new Rect(10f, 10f, 420f, 150f), debugLastText, style);

            if (d.groundImpact)
                GUI.Label(new Rect(Screen.width * 0.5f - 250f, Screen.height * 0.4f, 500f, 40f), GroundImpactText, big);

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
        }

        private void DrawMarker(Camera cam, Vector3 world, string glyph)
        {
            Vector3 s = cam.WorldToScreenPoint(world);
            if (s.z <= 0f)
                return;
            GUI.Label(new Rect(s.x - 15f, Screen.height - s.y - 12f, 30f, 24f), glyph, big);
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
        }
    }
}
