using UnityEngine;
using MaverickFresh.FlightDynamics.Sim;

namespace MaverickFresh
{
    /// <summary>
    /// A runway drawn at runtime on the scene's existing ground (no scene asset is changed): a 3 000 m x 45 m strip with
    /// centreline dashes and threshold bars, lying on the static ground found below it. Visual only - it has no collider;
    /// the landing gear rolls on the scene's own ground surface underneath.
    /// </summary>
    public static class MavWtAirfield
    {
        public const string RootName = "Mav_WT_Airfield";
        public const float LengthM = 3000f;
        public const float WidthM = 45f;

        /// <summary>Builds the runway centred at <paramref name="centre"/> (x/z) along <paramref name="headingDeg"/>.</summary>
        public static GameObject Build(Vector3 centre, float headingDeg)
        {
            GameObject existing = GameObject.Find(RootName);
            if (existing != null)
                Object.Destroy(existing);

            float groundY = MavGroundProbe.GroundHeightBelow(new Vector3(centre.x, centre.y + 100f, centre.z));
            GameObject root = new GameObject(RootName);
            root.transform.SetPositionAndRotation(new Vector3(centre.x, groundY, centre.z), Quaternion.Euler(0f, headingDeg, 0f));

            Material asphalt = MakeMaterial(new Color(0.18f, 0.18f, 0.19f, 1f));
            Material paint = MakeMaterial(new Color(0.92f, 0.92f, 0.88f, 1f));

            Strip(root.transform, "Runway", new Vector3(0f, 0.03f, 0f), new Vector3(WidthM, 0.02f, LengthM), asphalt);
            for (float z = -LengthM * 0.5f + 120f; z < LengthM * 0.5f - 120f; z += 60f)
                Strip(root.transform, "Centreline", new Vector3(0f, 0.05f, z), new Vector3(0.9f, 0.02f, 30f), paint);
            for (int end = -1; end <= 1; end += 2)
            {
                for (int i = 0; i < 8; i++)
                {
                    float x = -WidthM * 0.5f + 4f + i * ((WidthM - 8f) / 7f);
                    Strip(root.transform, "Threshold", new Vector3(x, 0.05f, end * (LengthM * 0.5f - 40f)), new Vector3(1.8f, 0.02f, 40f), paint);
                }
            }

            return root;
        }

        /// <summary>The take-off position: on the centreline, 200 m in from the approach end, facing down the runway.</summary>
        public static Vector3 TakeOffPoint(Vector3 centre, float headingDeg)
        {
            Vector3 along = Quaternion.Euler(0f, headingDeg, 0f) * Vector3.forward;
            return centre - along * (LengthM * 0.5f - 200f);
        }

        private static void Strip(Transform parent, string name, Vector3 localPos, Vector3 size, Material m)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Collider c = go.GetComponent<Collider>();
            if (c != null)
                Object.Destroy(c);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = size;
            Renderer r = go.GetComponent<Renderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static Material MakeMaterial(Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            Material m = new Material(shader);
            m.color = color;
            if (m.HasProperty("_BaseColor"))
                m.SetColor("_BaseColor", color);
            return m;
        }
    }
}
