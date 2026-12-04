using UnityEngine;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>
    /// How the NESC F-16's visual model is attached under its render pose: a plain copy of an existing model, with
    /// every collider and Rigidbody stripped, and its renderer-bounds centre placed at the parent's origin (the 25 %
    /// MAC CG). VISUAL MAPPING: an asset convention, not a measurement. Shared by the editor prefab builder and the
    /// game-scene takeover so both place the model the same way. Touches no physics body.
    /// </summary>
    public static class MavF16NescVisualMapping
    {
        /// <summary>Instantiates a copy of <paramref name="source"/> under <paramref name="parent"/>; returns the copy or null.</summary>
        public static GameObject AttachCopy(GameObject source, Transform parent, string name)
        {
            if (source == null || parent == null)
                return null;

            GameObject visual = Object.Instantiate(source);
            visual.name = name;
            visual.SetActive(true);
            visual.transform.SetParent(parent, false);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            StripPhysics(visual);
            CentreBoundsOnParent(visual, parent);
            return visual;
        }

        /// <summary>Removes every collider and Rigidbody below <paramref name="visual"/>: a visual collides with nothing.</summary>
        public static void StripPhysics(GameObject visual)
        {
            foreach (Collider c in visual.GetComponentsInChildren<Collider>(true))
                DestroyNow(c);
            foreach (Rigidbody rb in visual.GetComponentsInChildren<Rigidbody>(true))
                DestroyNow(rb);
        }

        /// <summary>Moves <paramref name="visual"/> so its combined renderer bounds are centred on the parent's origin.</summary>
        public static bool CentreBoundsOnParent(GameObject visual, Transform parent)
        {
            Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
                return false;

            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                b.Encapsulate(renderers[i].bounds);
            visual.transform.position -= b.center - parent.position;
            return true;
        }

        private static void DestroyNow(Object o)
        {
            if (o == null)
                return;
            if (Application.isPlaying)
                Object.Destroy(o);
            else
                Object.DestroyImmediate(o);
        }
    }
}
