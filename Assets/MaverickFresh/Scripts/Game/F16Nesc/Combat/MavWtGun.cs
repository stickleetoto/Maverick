using System.Collections.Generic;
using UnityEngine;

namespace MaverickFresh
{
    /// <summary>
    /// A rotary cannon. Rate, muzzle speed and load are public M61A1 figures (6 000 rounds/min, about 1 050 m/s, 511
    /// rounds in the F-16); dispersion, drag and damage per round are MAVERICK_TUNING.
    ///
    /// Rounds are plain data stepped every physics step with gravity and drag; each step's segment is tested against
    /// every enemy <see cref="MavWtCombatant"/>'s motion over the same step (swept closest approach), so nothing tunnels.
    /// Every fifth round is drawn as a tracer. The gun owns no Rigidbody and applies no force: recoil is not modelled.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MavWtGun : MonoBehaviour
    {
        private struct Round
        {
            public Vector3 p, v;
            public float age;
            public bool tracer;
        }

        public MavWtCombatant owner;
        [Tooltip("Transform the gun fires along (the physics body, never the render pose).")]
        public Transform frame;
        public Vector3 muzzleOffsetLocal = new Vector3(-0.9f, 0.4f, 4f);

        public float roundsPerSecond = 100f;
        public float muzzleSpeedMps = 1050f;
        public int rounds = 511;
        public float damagePerRound = 9f;
        public float dispersionMrad = 2.5f;
        [Tooltip("0.5 rho Cd A / m at sea level, 1/m (MAVERICK_TUNING for a 20 mm round).")]
        public float dragKPerM = 0.00045f;
        public float maxRoundLifeS = 3.5f;
        public int tracerEvery = 5;

        [Header("Trigger")]
        public bool triggerHeld;

        [Header("Debug")]
        public int debugRoundsFired;
        public int debugHits;
        public string debugLastHit = "";

        private readonly List<Round> active = new List<Round>(512);
        private float fireAccumulator;
        private int sequence;
        private readonly List<LineRenderer> tracerPool = new List<LineRenderer>();
        private Material tracerMaterial;
        private GameObject tracerRoot;

        public int ActiveRoundCount { get { return active.Count; } }

        private void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            Transform f = frame != null ? frame : transform;
            bool alive = owner == null || owner.Alive;

            if (triggerHeld && rounds > 0 && alive)
            {
                fireAccumulator += roundsPerSecond * dt;
                Vector3 shooterVel = owner != null ? owner.VelocityMps : Vector3.zero;
                while (fireAccumulator >= 1f && rounds > 0)
                {
                    fireAccumulator -= 1f;
                    rounds--;
                    sequence++;
                    debugRoundsFired++;
                    Vector2 jitter = Random.insideUnitCircle * dispersionMrad * 0.001f;
                    Vector3 dir = (f.forward + f.right * jitter.x + f.up * jitter.y).normalized;
                    Round r = new Round
                    {
                        p = f.TransformPoint(muzzleOffsetLocal),
                        v = shooterVel + dir * muzzleSpeedMps,
                        age = Random.value * dt,
                        tracer = tracerEvery > 0 && sequence % tracerEvery == 0
                    };
                    active.Add(r);
                }
            }
            else
            {
                fireAccumulator = 0f;
            }

            for (int i = active.Count - 1; i >= 0; i--)
            {
                Round r = active[i];
                Vector3 p0 = r.p;
                MavWtWeaponMath.StepRound(ref r.p, ref r.v, dt, dragKPerM);
                r.age += dt;
                if (r.age > maxRoundLifeS || r.p.y < 0f || HitTest(p0, r.p))
                {
                    active.RemoveAt(i);
                    continue;
                }

                active[i] = r;
            }
        }

        private bool HitTest(Vector3 p0, Vector3 p1)
        {
            int ownTeam = owner != null ? owner.team : -1;
            List<MavWtCombatant> all = MavWtCombatant.All;
            for (int i = 0; i < all.Count; i++)
            {
                MavWtCombatant c = all[i];
                if (c == null || c == owner || c.team == ownTeam || !c.Alive)
                    continue;
                float t;
                float d = MavWtWeaponMath.ClosestApproach(p0, p1, c.PreviousPosition, c.CurrentPosition, out t);
                if (d <= c.hitRadiusM)
                {
                    debugHits++;
                    debugLastHit = c.displayName;
                    c.ApplyDamage(damagePerRound, (owner != null ? owner.displayName : "gun") + " cannon", Vector3.Lerp(p0, p1, t));
                    return true;
                }
            }

            return false;
        }

        private void LateUpdate()
        {
            EnsureTracerResources();
            int used = 0;
            for (int i = 0; i < active.Count; i++)
            {
                Round r = active[i];
                if (!r.tracer)
                    continue;
                if (used >= tracerPool.Count)
                    tracerPool.Add(NewTracer());
                LineRenderer lr = tracerPool[used++];
                lr.enabled = true;
                Vector3 back = r.v.sqrMagnitude > 1f ? r.v.normalized * 28f : Vector3.zero;
                lr.SetPosition(0, r.p - back);
                lr.SetPosition(1, r.p);
            }

            for (int i = used; i < tracerPool.Count; i++)
                tracerPool[i].enabled = false;
        }

        private void EnsureTracerResources()
        {
            if (tracerRoot == null)
                tracerRoot = new GameObject(name + " tracers");
            if (tracerMaterial == null)
            {
                Shader shader = Shader.Find("Sprites/Default");
                if (shader == null) shader = Shader.Find("Unlit/Color");
                tracerMaterial = new Material(shader);
            }
        }

        private LineRenderer NewTracer()
        {
            GameObject go = new GameObject("tracer");
            go.transform.SetParent(tracerRoot.transform, false);
            LineRenderer lr = go.AddComponent<LineRenderer>();
            lr.positionCount = 2;
            lr.useWorldSpace = true;
            lr.material = tracerMaterial;
            lr.startWidth = 0.35f;
            lr.endWidth = 0.18f;
            Color hot = owner != null && owner.team == 0 ? new Color(1f, 0.85f, 0.35f, 1f) : new Color(1f, 0.35f, 0.25f, 1f);
            lr.startColor = new Color(hot.r, hot.g, hot.b, 0f);
            lr.endColor = hot;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            return lr;
        }

        private void OnDestroy()
        {
            if (tracerRoot != null)
                Destroy(tracerRoot);
        }
    }
}
