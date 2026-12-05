using UnityEngine;
using MaverickFresh.FlightDynamics.F16Nesc;

namespace MaverickFresh
{
    /// <summary>
    /// Screen effects of the pilot's G state (<see cref="MavF16NescPilotState"/>): a grey vignette closing in as
    /// peripheral vision goes (grey-out), the whole view darkening as central vision goes (blackout), a red wash under
    /// negative G (redout), and black with "G-LOC" while the pilot is unconscious. Drawn over the HUD, as the pilot would
    /// lose it too. Presentation only.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MavF16NescGEffectsOverlay : MonoBehaviour
    {
        public const string GlocText = "G-LOC";

        public MavF16NescPilotState pilot;
        public bool show = true;

        private Texture2D vignette;
        private GUIStyle glocStyle;

        public float DebugGreyout { get { return pilot != null && pilot.gEffectsEnabled ? pilot.pilot.Greyout01 : 0f; } }
        public float DebugBlackout { get { return pilot != null && pilot.gEffectsEnabled ? (pilot.pilot.gloc ? 1f : pilot.pilot.Blackout01) : 0f; } }
        public float DebugRedout { get { return pilot != null && pilot.gEffectsEnabled ? pilot.pilot.redout01 : 0f; } }

        private void OnGUI()
        {
            if (!show || pilot == null || !pilot.gEffectsEnabled)
                return;
            if (Event.current.type != EventType.Repaint)
                return;

            EnsureResources();
            GUI.depth = -100;
            Color saved = GUI.color;
            Rect screen = new Rect(0f, 0f, Screen.width, Screen.height);

            float grey = pilot.pilot.Greyout01;
            if (grey > 0.001f)
            {
                float diag = Mathf.Sqrt(Screen.width * (float)Screen.width + Screen.height * (float)Screen.height);
                float size = diag * Mathf.Lerp(2.6f, 0.75f, grey);
                Rect r = new Rect(Screen.width * 0.5f - size * 0.5f, Screen.height * 0.5f - size * 0.5f, size, size);
                GUI.color = new Color(0.12f, 0.12f, 0.12f, Mathf.Clamp01(grey * 1.2f));
                GUI.DrawTexture(r, vignette);
                // Fill outside the vignette square so the corners never show through.
                GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Mathf.Max(0f, r.yMin)), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(0f, r.yMax, Screen.width, Mathf.Max(0f, Screen.height - r.yMax)), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(0f, 0f, Mathf.Max(0f, r.xMin), Screen.height), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(r.xMax, 0f, Mathf.Max(0f, Screen.width - r.xMax), Screen.height), Texture2D.whiteTexture);
            }

            float red = pilot.pilot.redout01;
            if (red > 0.001f)
            {
                GUI.color = new Color(0.55f, 0f, 0f, Mathf.Clamp01(red * 0.85f));
                GUI.DrawTexture(screen, Texture2D.whiteTexture);
            }

            float black = pilot.pilot.gloc ? 1f : pilot.pilot.Blackout01;
            if (black > 0.001f)
            {
                GUI.color = new Color(0f, 0f, 0f, Mathf.Clamp01(black));
                GUI.DrawTexture(screen, Texture2D.whiteTexture);
            }

            GUI.color = saved;
            if (pilot.pilot.gloc)
                GUI.Label(new Rect(Screen.width * 0.5f - 100f, Screen.height * 0.5f - 20f, 200f, 40f), GlocText, glocStyle);
        }

        private void EnsureResources()
        {
            if (vignette == null)
            {
                const int n = 128;
                vignette = new Texture2D(n, n, TextureFormat.RGBA32, false);
                vignette.wrapMode = TextureWrapMode.Clamp;
                Color[] px = new Color[n * n];
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                        float r = Mathf.Sqrt(dx * dx + dy * dy);
                        float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.25f, 0.95f, r));
                        px[y * n + x] = new Color(1f, 1f, 1f, a);
                    }
                }

                vignette.SetPixels(px);
                vignette.Apply();
            }

            if (glocStyle == null)
            {
                glocStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 22, fontStyle = FontStyle.Bold };
                glocStyle.normal.textColor = new Color(0.35f, 0.35f, 0.35f);
            }
        }
    }
}
