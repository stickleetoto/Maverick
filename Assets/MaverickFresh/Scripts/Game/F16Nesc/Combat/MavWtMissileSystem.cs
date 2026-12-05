using System.Collections.Generic;
using UnityEngine;

namespace MaverickFresh
{
    /// <summary>A decoy flare: a hot point that falls and decelerates fast, burning out in a few seconds (MAVERICK_TUNING).</summary>
    public sealed class MavWtFlare
    {
        public Vector3 p, v;
        public float age;
        public float burnTimeS = 4f;
        public float initialHeat = 2.5f;
        public int team;
        public GameObject visual;

        public float Heat
        {
            get { return age < burnTimeS ? initialHeat * Mathf.Exp(-age / 1.8f) : 0f; }
        }

        public bool Burning
        {
            get { return age < burnTimeS; }
        }
    }

    /// <summary>One missile in flight (runtime state; stepped by <see cref="MavWtMissileSystem"/>).</summary>
    public sealed class MavWtMissile
    {
        public MavWtMissileSpec spec;
        public MavWtCombatant shooter;
        public int team;
        public Vector3 p, v, lateralAccel;
        public float age, massKg;
        public MavWtCombatant trackedCombatant;
        public MavWtFlare trackedFlare;
        public bool alive = true;
        public string outcome = "in flight";
        public float lastLosRateDegS;
        public readonly HashSet<MavWtFlare> seenFlares = new HashSet<MavWtFlare>();
        public readonly HashSet<MavWtFlare> rejectedFlares = new HashSet<MavWtFlare>();
        public GameObject visual;

        public bool HasTrack { get { return trackedCombatant != null || trackedFlare != null; } }
        public bool Decoyed { get { return trackedFlare != null; } }
    }

    /// <summary>
    /// Steps every missile and flare once per physics step with their own light integrator - missiles never touch an
    /// aircraft's load boundary. Missiles: motor, Mach-dependent drag with induced drag from the lateral acceleration,
    /// lift- and structure-limited turning through a first-order autopilot, proportional navigation, and an infrared
    /// seeker with gimbal, field of view, track-rate limit, flare discrimination and a counter-countermeasure rejection
    /// chance; a swept proximity fuze. Flares: gravity and heavy drag, exponentially fading heat.
    /// </summary>
    public sealed class MavWtMissileSystem : MonoBehaviour
    {
        private static MavWtMissileSystem instance;

        public readonly List<MavWtMissile> missiles = new List<MavWtMissile>();
        public readonly List<MavWtFlare> flares = new List<MavWtFlare>();

        [Header("Debug")]
        public int debugLaunched;
        public int debugHits;
        public int debugDecoyed;
        public int debugFlaresDropped;
        public string debugLastOutcome = "";

        private Material visualMaterial;

        public static MavWtMissileSystem Instance
        {
            get
            {
                if (instance == null)
                {
                    GameObject go = new GameObject("Mav_WT_MissileSystem");
                    instance = go.AddComponent<MavWtMissileSystem>();
                }
                return instance;
            }
        }

        public static bool Exists { get { return instance != null; } }

        private void OnDestroy()
        {
            if (instance == this)
                instance = null;
        }

        // ------------------------------------------------------------------ launch / flares

        public MavWtMissile Launch(MavWtMissileSpec spec, MavWtCombatant shooter, MavWtCombatant target, Vector3 position, Vector3 shooterVel, Vector3 forward)
        {
            MavWtMissile m = new MavWtMissile
            {
                spec = spec,
                shooter = shooter,
                team = shooter != null ? shooter.team : -1,
                p = position,
                v = shooterVel + forward.normalized * 15f,
                massKg = spec.launchMassKg,
                trackedCombatant = target
            };
            m.visual = CreateVisual(true, shooter != null && shooter.team == 0);
            missiles.Add(m);
            debugLaunched++;
            return m;
        }

        public MavWtFlare DropFlare(MavWtCombatant from)
        {
            if (from == null)
                return null;
            Transform t = from.transform;
            MavWtFlare f = new MavWtFlare
            {
                p = t.position - t.up * 1.2f - t.forward * 3f,
                v = from.VelocityMps - t.up * 25f + Random.insideUnitSphere * 8f,
                team = from.team
            };
            f.visual = CreateVisual(false, false);
            flares.Add(f);
            debugFlaresDropped++;
            return f;
        }

        /// <summary>
        /// Seeker acquisition before launch. Slaved to <paramref name="preferred"/> (e.g. the radar lock) when it is
        /// within the gimbal and detectable; otherwise looks along <paramref name="boresight"/> for the strongest
        /// detectable enemy inside the acquisition cone.
        /// </summary>
        public static bool TryAcquire(Vector3 seekerPos, Vector3 boresight, int ownTeam, MavWtCombatant preferred, MavWtMissileSpec spec, out MavWtCombatant locked)
        {
            locked = null;
            float slaveLimit = spec.seekerGimbalLimitDeg * 0.6f;
            if (preferred != null && preferred.team != ownTeam && preferred.Alive)
            {
                Vector3 los = preferred.transform.position - seekerPos;
                if (MavWtWeaponMath.AngleDeg(los, boresight) <= slaveLimit
                    && MavWtWeaponMath.InfraredSignal(seekerPos, preferred.transform.position, preferred.VelocityMps, preferred.HeatIntensity, spec) >= 1f)
                {
                    locked = preferred;
                    return true;
                }
            }

            float best = 1f;
            List<MavWtCombatant> all = MavWtCombatant.All;
            for (int i = 0; i < all.Count; i++)
            {
                MavWtCombatant c = all[i];
                if (c == null || c.team == ownTeam || !c.Alive)
                    continue;
                Vector3 los = c.transform.position - seekerPos;
                if (MavWtWeaponMath.AngleDeg(los, boresight) > spec.acquisitionConeDeg)
                    continue;
                float signal = MavWtWeaponMath.InfraredSignal(seekerPos, c.transform.position, c.VelocityMps, c.HeatIntensity, spec);
                if (signal >= best)
                {
                    best = signal;
                    locked = c;
                }
            }

            return locked != null;
        }

        /// <summary>How many live, still-tracking enemy missiles are guiding on <paramref name="target"/>, and the nearest's range.</summary>
        public int CountGuidingOn(MavWtCombatant target, out float nearestRangeM)
        {
            nearestRangeM = float.PositiveInfinity;
            int n = 0;
            for (int i = 0; i < missiles.Count; i++)
            {
                MavWtMissile m = missiles[i];
                if (!m.alive || m.trackedCombatant != target || target == null)
                    continue;
                n++;
                nearestRangeM = Mathf.Min(nearestRangeM, (m.p - target.transform.position).magnitude);
            }
            return n;
        }

        // ------------------------------------------------------------------ stepping

        private void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            StepFlares(dt);
            for (int i = missiles.Count - 1; i >= 0; i--)
            {
                MavWtMissile m = missiles[i];
                if (m.alive)
                    StepMissile(m, dt);
                if (!m.alive)
                {
                    if (m.visual != null)
                        DetachTrailAndDestroy(m.visual);
                    missiles.RemoveAt(i);
                }
            }
        }

        private void StepFlares(float dt)
        {
            for (int i = flares.Count - 1; i >= 0; i--)
            {
                MavWtFlare f = flares[i];
                f.age += dt;
                float k = 0.02f;
                Vector3 a = new Vector3(0f, -MavWtWeaponMath.G0, 0f) - k * f.v.magnitude * f.v;
                f.v += a * dt;
                f.p += f.v * dt;
                if (!f.Burning || f.p.y < 0f)
                {
                    if (f.visual != null)
                        DetachTrailAndDestroy(f.visual);
                    flares.RemoveAt(i);
                }
            }
        }

        public void StepMissile(MavWtMissile m, float dt)
        {
            MavWtMissileSpec s = m.spec;
            m.age += dt;
            bool burning = m.age < s.burnTimeS;
            m.massKg = s.launchMassKg - s.propellantKg * Mathf.Clamp01(m.age / Mathf.Max(0.01f, s.burnTimeS));

            float speed = m.v.magnitude;
            float rho = MavWtWeaponMath.Density(m.p.y);
            float mach = speed / MavWtWeaponMath.SpeedOfSound(m.p.y);
            float q = 0.5f * rho * speed * speed;

            UpdateSeeker(m);

            Vector3 command = Vector3.zero;
            if (m.HasTrack && m.age >= s.guidanceDelayS)
            {
                Vector3 tp = m.trackedCombatant != null ? m.trackedCombatant.transform.position : m.trackedFlare.p;
                Vector3 tv = m.trackedCombatant != null ? m.trackedCombatant.VelocityMps : m.trackedFlare.v;
                float losRate;
                command = MavWtWeaponMath.ProportionalNavigation(m.p, m.v, tp, tv, s.navigationRatio, float.PositiveInfinity, out losRate);
                m.lastLosRateDegS = losRate * Mathf.Rad2Deg;
                if (m.lastLosRateDegS > s.seekerTrackRateLimitDegS)
                    LoseTrack(m, "the seeker could not follow the line-of-sight rate");
            }

            float maxA = MavWtWeaponMath.MaxLateralAccel(q, m.massKg, s);
            float blend = 1f - Mathf.Exp(-dt / Mathf.Max(0.02f, s.autopilotTimeConstantS));
            m.lateralAccel += (command - m.lateralAccel) * blend;
            Vector3 along = speed > 1f ? m.v / speed : Vector3.forward;
            m.lateralAccel -= Vector3.Dot(m.lateralAccel, along) * along;
            if (m.lateralAccel.magnitude > maxA)
                m.lateralAccel = m.lateralAccel.normalized * maxA;

            float thrust = burning ? s.thrustN : 0f;
            float cn = q > 1f ? m.massKg * m.lateralAccel.magnitude / (q * s.referenceAreaM2) : 0f;
            float cd = MavWtWeaponMath.MissileZeroLiftDrag(mach, burning) + s.inducedDragFactor * cn * cn;
            float drag = q * s.referenceAreaM2 * cd;
            Vector3 acc = along * ((thrust - drag) / Mathf.Max(1f, m.massKg)) + m.lateralAccel + new Vector3(0f, -MavWtWeaponMath.G0, 0f);

            Vector3 p0 = m.p;
            m.v += acc * dt;
            m.p += m.v * dt;

            if (TryFuze(m, p0, m.p))
                return;

            if (m.p.y < 0f)
                Finish(m, "hit the ground");
            else if (m.age > s.lifetimeS)
                Finish(m, "self-destructed (end of flight time)");
        }

        private void UpdateSeeker(MavWtMissile m)
        {
            MavWtMissileSpec s = m.spec;
            if (!m.HasTrack)
                return;

            Vector3 trackPos = m.trackedCombatant != null ? m.trackedCombatant.transform.position : m.trackedFlare.p;
            Vector3 los = trackPos - m.p;
            Vector3 axis = m.v.sqrMagnitude > 1f ? m.v : los;
            if (MavWtWeaponMath.AngleDeg(los, axis) > s.seekerGimbalLimitDeg)
            {
                LoseTrack(m, "the target left the seeker gimbal");
                return;
            }

            float trackSignal = m.trackedCombatant != null
                ? (m.trackedCombatant.Alive ? MavWtWeaponMath.InfraredSignal(m.p, trackPos, m.trackedCombatant.VelocityMps, m.trackedCombatant.HeatIntensity, s) : 0f)
                : MavWtWeaponMath.InfraredSignal(m.p, trackPos, Vector3.zero, m.trackedFlare.Heat, s);

            // Flares inside the field of view compete with the track (each is accepted or rejected once).
            MavWtFlare bestFlare = null;
            float bestFlareSignal = trackSignal;
            for (int i = 0; i < flares.Count; i++)
            {
                MavWtFlare f = flares[i];
                if (f.team == m.team || f == m.trackedFlare || m.rejectedFlares.Contains(f))
                    continue;
                if (MavWtWeaponMath.AngleDeg(f.p - m.p, los) > s.seekerFieldOfViewDeg)
                    continue;
                if (!m.seenFlares.Contains(f))
                {
                    m.seenFlares.Add(f);
                    if (Random.value < s.flareRejection)
                    {
                        m.rejectedFlares.Add(f);
                        continue;
                    }
                }

                float signal = MavWtWeaponMath.InfraredSignal(m.p, f.p, Vector3.zero, f.Heat, s);
                if (signal > bestFlareSignal)
                {
                    bestFlareSignal = signal;
                    bestFlare = f;
                }
            }

            if (bestFlare != null)
            {
                if (m.trackedCombatant != null)
                {
                    debugDecoyed++;
                    m.outcome = "decoyed by a flare";
                }
                m.trackedCombatant = null;
                m.trackedFlare = bestFlare;
                return;
            }

            if (trackSignal < 1f)
                LoseTrack(m, m.trackedFlare != null ? "the flare burned out" : "the target's signature faded below the seeker's threshold");
        }

        private void LoseTrack(MavWtMissile m, string why)
        {
            m.trackedCombatant = null;
            m.trackedFlare = null;
            if (m.outcome == "in flight")
                m.outcome = "lost track: " + why;
        }

        private bool TryFuze(MavWtMissile m, Vector3 p0, Vector3 p1)
        {
            if (m.age < m.spec.guidanceDelayS)
                return false;
            List<MavWtCombatant> all = MavWtCombatant.All;
            for (int i = 0; i < all.Count; i++)
            {
                MavWtCombatant c = all[i];
                if (c == null || c.team == m.team || !c.Alive)
                    continue;
                float t;
                float d = MavWtWeaponMath.ClosestApproach(p0, p1, c.PreviousPosition, c.CurrentPosition, out t);
                if (d <= m.spec.fuzeRadiusM + c.hitRadiusM * 0.5f)
                {
                    Vector3 burst = Vector3.Lerp(p0, p1, t);
                    Detonate(m, burst);
                    return true;
                }
            }

            if (m.trackedFlare != null && (m.trackedFlare.p - p1).magnitude < 6f)
            {
                Finish(m, "detonated on a flare");
                SpawnFlash(p1, 6f);
                return true;
            }

            return false;
        }

        private void Detonate(MavWtMissile m, Vector3 burst)
        {
            List<MavWtCombatant> all = MavWtCombatant.All;
            bool hitAny = false;
            for (int i = all.Count - 1; i >= 0; i--)
            {
                MavWtCombatant c = i < all.Count ? all[i] : null;
                if (c == null || c.team == m.team || !c.Alive)
                    continue;
                float d = (c.transform.position - burst).magnitude - c.hitRadiusM;
                if (d > m.spec.lethalRadiusM)
                    continue;
                float fraction = d <= m.spec.fuzeRadiusM ? 1f : Mathf.InverseLerp(m.spec.lethalRadiusM, m.spec.fuzeRadiusM, d);
                c.ApplyDamage(m.spec.damage * Mathf.Max(0.2f, fraction), (m.shooter != null ? m.shooter.displayName : "missile") + " " + m.spec.name, burst);
                hitAny = true;
            }

            if (hitAny)
                debugHits++;
            Finish(m, hitAny ? "proximity burst: hit" : "proximity burst: no target in range");
            SpawnFlash(burst, 9f);
        }

        private void Finish(MavWtMissile m, string outcome)
        {
            m.alive = false;
            m.outcome = outcome;
            debugLastOutcome = outcome;
        }

        // ------------------------------------------------------------------ visuals

        private void LateUpdate()
        {
            for (int i = 0; i < missiles.Count; i++)
            {
                MavWtMissile m = missiles[i];
                if (m.visual == null)
                    continue;
                m.visual.transform.position = m.p;
                if (m.v.sqrMagnitude > 1f)
                    m.visual.transform.rotation = Quaternion.LookRotation(m.v);
            }

            for (int i = 0; i < flares.Count; i++)
                if (flares[i].visual != null)
                    flares[i].visual.transform.position = flares[i].p;
        }

        private Material VisualMaterial()
        {
            if (visualMaterial == null)
            {
                Shader shader = Shader.Find("Sprites/Default");
                if (shader == null) shader = Shader.Find("Unlit/Color");
                visualMaterial = new Material(shader);
            }
            return visualMaterial;
        }

        private GameObject CreateVisual(bool missile, bool friendly)
        {
            GameObject go = GameObject.CreatePrimitive(missile ? PrimitiveType.Capsule : PrimitiveType.Sphere);
            go.name = missile ? "Mav_WT_Missile" : "Mav_WT_Flare";
            Collider col = go.GetComponent<Collider>();
            if (col != null)
                Destroy(col);
            go.transform.localScale = missile ? new Vector3(0.25f, 1.4f, 0.25f) : Vector3.one * 0.9f;
            Renderer r = go.GetComponent<Renderer>();
            r.sharedMaterial = VisualMaterial();
            r.material.color = missile ? new Color(0.9f, 0.9f, 0.9f, 1f) : new Color(1f, 0.95f, 0.6f, 1f);
            if (missile)
            {
                // The capsule's long axis is Y; a child holds it along the parent's Z (flight direction).
                GameObject holder = new GameObject("Mav_WT_Missile");
                go.transform.SetParent(holder.transform, false);
                go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                go = holder;
            }

            TrailRenderer trail = go.AddComponent<TrailRenderer>();
            trail.material = VisualMaterial();
            trail.time = missile ? 3f : 1.2f;
            trail.startWidth = missile ? 1.2f : 1.5f;
            trail.endWidth = missile ? 4f : 0.3f;
            Color c0 = missile ? new Color(0.95f, 0.95f, 0.95f, 0.85f) : new Color(1f, 0.9f, 0.5f, 0.9f);
            trail.startColor = c0;
            trail.endColor = new Color(c0.r, c0.g, c0.b, 0f);
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        private static void DetachTrailAndDestroy(GameObject go)
        {
            Destroy(go, 0.05f);
        }

        private void SpawnFlash(Vector3 point, float size)
        {
            GameObject fx = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            fx.name = "Mav_WT_Burst";
            Collider col = fx.GetComponent<Collider>();
            if (col != null)
                Destroy(col);
            fx.transform.position = point;
            fx.transform.localScale = Vector3.one * size;
            Renderer r = fx.GetComponent<Renderer>();
            r.sharedMaterial = VisualMaterial();
            r.material.color = new Color(1f, 0.55f, 0.1f, 0.9f);
            Destroy(fx, 0.3f);
        }
    }
}
