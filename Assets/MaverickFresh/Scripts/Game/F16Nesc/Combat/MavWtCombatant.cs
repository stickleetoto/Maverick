using System;
using System.Collections.Generic;
using UnityEngine;
using MaverickFresh.Combat;

namespace MaverickFresh
{
    /// <summary>
    /// An aircraft taking part in the War-Thunder-style air combat loop: team, hit radius, infrared signature, its
    /// damage receiver, and its motion over the last physics step (for swept hit tests). One registry of all of them,
    /// so guns, missiles and the HUD look in one place. Reads only; it never moves the aircraft.
    /// </summary>
    [DefaultExecutionOrder(-60)]
    [DisallowMultipleComponent]
    public sealed class MavWtCombatant : MonoBehaviour
    {
        public static readonly List<MavWtCombatant> All = new List<MavWtCombatant>();

        public int team;
        public string displayName = "Aircraft";
        public bool isPlayer;
        [Tooltip("Sphere radius used by the gun and fuze hit tests, m.")]
        public float hitRadiusM = 6f;
        [Tooltip("Infrared signature relative to a military-power jet (1).")]
        public float baseHeat = 1f;
        [Tooltip("Optional multiplier on the heat (e.g. afterburner).")]
        public Func<float> heatScale;
        public Rigidbody body;
        public MonoBehaviour damageReceiver;

        public Vector3 PreviousPosition { get; private set; }
        public Vector3 CurrentPosition { get; private set; }
        public Vector3 EstimatedVelocityMps { get; private set; }
        private bool hasSample;

        private void OnEnable()
        {
            if (!All.Contains(this))
                All.Add(this);
            hasSample = false;
        }

        private void OnDisable()
        {
            All.Remove(this);
        }

        private void FixedUpdate()
        {
            Vector3 p = transform.position;
            PreviousPosition = hasSample ? CurrentPosition : p;
            CurrentPosition = p;
            float dt = Time.fixedDeltaTime;
            EstimatedVelocityMps = hasSample && dt > 0f ? (CurrentPosition - PreviousPosition) / dt : Vector3.zero;
            hasSample = true;
        }

        public Vector3 VelocityMps
        {
            get { return body != null ? body.linearVelocity : EstimatedVelocityMps; }
        }

        public float HeatIntensity
        {
            get
            {
                float scale = 1f;
                if (heatScale != null)
                {
                    try { scale = heatScale(); } catch (Exception) { scale = 1f; }
                }
                return Mathf.Max(0f, baseHeat * scale);
            }
        }

        public IMavDamageReceiver Receiver
        {
            get { return damageReceiver as IMavDamageReceiver; }
        }

        public bool Alive
        {
            get
            {
                if (!isActiveAndEnabled)
                    return false;
                IMavDamageReceiver r = Receiver;
                return r == null || r.IsDamageReceiverAlive;
            }
        }

        public void ApplyDamage(float amount, string source, Vector3 point)
        {
            IMavDamageReceiver r = Receiver;
            if (r != null && amount > 0f)
                r.ReceiveDamage(MavDamageInfo.AtPoint(amount, source, point));
        }

        public static MavWtCombatant FindPlayer()
        {
            for (int i = 0; i < All.Count; i++)
                if (All[i] != null && All[i].isPlayer)
                    return All[i];
            return null;
        }
    }
}
