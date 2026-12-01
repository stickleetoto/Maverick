using System.Globalization;
using UnityEngine;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>
    /// On-screen readout for a human flying the NESC pilot F-16. Read-only: it shows what the body, the
    /// aerodynamic model, the thrust model and the control law report, and changes nothing on the aircraft.
    ///
    /// It says out loud what the model does not claim: a red line when the aircraft is beyond Mach 0.6 (the public
    /// model has no Mach effects), when the Mach governor is limiting throttle or raising the nose, and when an
    /// aerodynamic table input is held at the table edge.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MavF16NescPilotHud : MonoBehaviour
    {
        public MavF16NescPilotRig rig;
        public bool show = true;
        public KeyCode toggleKey = KeyCode.F1;

        private GUIStyle style;

        private const float MpsPerKnot = 0.514444f;
        private const float SeaLevelDensity = 1.225f;

        private void Update()
        {
            if (MavFreshInput.GetKeyDown(toggleKey))
                show = !show;
        }

        /// <summary>The HUD text for a rig; pure apart from reading the rig.</summary>
        public static string Format(MavF16NescPilotRig rig)
        {
            if (rig == null || rig.body == null)
                return "no NESC pilot rig";

            CultureInfo ci = CultureInfo.InvariantCulture;
            MavSixDoFBody body = rig.body;
            MavFlightState s = body.debugState;
            float rho = body.debugAtmosphere.densityKgM3;
            float keas = rho > 0f ? s.trueAirspeedMps * Mathf.Sqrt(rho / SeaLevelDensity) / MpsPerKnot : 0f;

            System.Text.StringBuilder t = new System.Text.StringBuilder(512);
            t.Append("F-16 (NASA NESC S-119 model) - pilot-controlled V1 | NOT the F-16 FLCS\n");
            t.Append("Mach ").Append(s.mach.ToString("F3", ci))
             .Append("   KEAS ").Append(keas.ToString("F0", ci))
             .Append("   TAS ").Append((s.trueAirspeedMps / 0.3048f).ToString("F0", ci)).Append(" ft/s")
             .Append("   alt ").Append((s.worldPositionM.y / 0.3048f).ToString("F0", ci)).Append(" ft\n");
            t.Append("alpha ").Append(s.AlphaDeg.ToString("F1", ci))
             .Append("   beta ").Append(s.BetaDeg.ToString("F1", ci))
             .Append("   nz ").Append((s.specificForceValid ? s.LoadFactorNz : 1f).ToString("F2", ci)).Append(" g\n");

            if (rig.actuator != null)
            {
                MavControlInput a = rig.actuator.actual;
                t.Append("elev ").Append(a.elevatorDeg.ToString("F1", ci))
                 .Append("  ail ").Append(a.aileronDeg.ToString("F1", ci))
                 .Append("  rud ").Append(a.rudderDeg.ToString("F1", ci))
                 .Append("  throttle ").Append(a.throttle01.ToString("F2", ci));
            }

            if (rig.thrust != null)
                t.Append("  PWR ").Append(rig.thrust.debugPwrPercent.ToString("F0", ci))
                 .Append("  thrust ").Append(rig.thrust.debugThrustLbf.ToString("F0", ci)).Append(" lbf");
            t.Append('\n');

            if (rig.law != null)
            {
                MavF16NescMachGovernorDebug g = rig.law.debugGovernor;
                if (g.beyondModelMach)
                    t.Append("<color=red>BEYOND MACH 0.6 - the NESC model has no Mach effects; values here are not validated</color>\n");
                if (g.throttleLimited)
                    t.Append("Mach governor: throttle limited to ").Append(g.throttleCeiling01.ToString("F2", ci)).Append('\n');
                if (g.pitchRaised)
                    t.Append("Mach governor: nose-up ").Append(g.overspeedPitchFloor.ToString("F2", ci)).Append(" stick\n");
                t.Append("peak Mach ").Append(rig.law.debugPeakMach.ToString("F3", ci))
                 .Append("   time beyond Mach 0.6 ").Append(rig.law.debugSecondsBeyondModelMach.ToString("F1", ci)).Append(" s\n");
            }

            if (rig.aero != null && rig.aero.debugEdgeHolds.Any)
            {
                t.Append("<color=red>aero table edge held:");
                if (rig.aero.debugEdgeHolds.alpha) t.Append(" alpha");
                if (rig.aero.debugEdgeHolds.beta) t.Append(" beta");
                if (rig.aero.debugEdgeHolds.elevator) t.Append(" elevator");
                t.Append("</color>\n");
            }

            t.Append("owner: ").Append(rig.ownership != null ? rig.ownership.owner.ToString() : "no authority")
             .Append(" | ").Append(rig.debugStartStatus).Append('\n');
            t.Append("keys: W/S pitch, A/D roll, Q/E yaw (arrows too), Shift/Ctrl throttle, F1 hide");
            return t.ToString();
        }

        private void OnGUI()
        {
            if (!show)
                return;

            if (rig == null)
                rig = GetComponent<MavF16NescPilotRig>();
            if (rig == null)
                return;

            if (style == null)
            {
                style = new GUIStyle(GUI.skin.box);
                style.alignment = TextAnchor.UpperLeft;
                style.fontSize = 13;
                style.wordWrap = true;
                style.richText = true;
            }

            GUI.Box(new Rect(10f, 10f, 660f, 230f), Format(rig), style);
        }
    }
}
