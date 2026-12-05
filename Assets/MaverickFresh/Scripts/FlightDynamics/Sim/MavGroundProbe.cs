using UnityEngine;

namespace MaverickFresh.FlightDynamics.Sim
{
    /// <summary>
    /// Ground queries for the landing gear, crash detection and the instructor. "Ground" is static scene geometry: a
    /// collider with no attached Rigidbody. Aircraft colliders (which carry a Rigidbody) are skipped, so another aircraft
    /// passing below is never mistaken for the runway. Triggers are ignored. Read-only.
    /// </summary>
    public static class MavGroundProbe
    {
        private static readonly RaycastHit[] Hits = new RaycastHit[16];

        public static bool Raycast(Vector3 origin, Vector3 direction, float maxDistance, out RaycastHit ground)
        {
            ground = new RaycastHit();
            if (direction.sqrMagnitude < 1e-9f || !(maxDistance > 0f))
                return false;
            int n = Physics.RaycastNonAlloc(origin, direction.normalized, Hits, maxDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float best = float.PositiveInfinity;
            bool found = false;
            for (int i = 0; i < n; i++)
            {
                Collider c = Hits[i].collider;
                if (c == null || c.attachedRigidbody != null)
                    continue;
                if (Hits[i].distance < best)
                {
                    best = Hits[i].distance;
                    ground = Hits[i];
                    found = true;
                }
            }

            return found;
        }

        /// <summary>Height of the ground surface below <paramref name="position"/> (probing from 2 km above it), or 0 when none is found.</summary>
        public static float GroundHeightBelow(Vector3 position)
        {
            RaycastHit hit;
            Vector3 top = position + Vector3.up * 2000f;
            return Raycast(top, Vector3.down, 40000f, out hit) ? hit.point.y : 0f;
        }

        /// <summary>Height above the ground directly below, m.</summary>
        public static float AboveGroundLevel(Vector3 position)
        {
            return position.y - GroundHeightBelow(position);
        }
    }
}
