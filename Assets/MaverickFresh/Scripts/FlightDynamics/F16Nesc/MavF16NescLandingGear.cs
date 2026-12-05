using UnityEngine;
using MaverickFresh.FlightDynamics.Sim;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>
    /// Tricycle landing gear for the NESC F-16, as a ground-reaction model of <see cref="MavSixDoFBody"/>: the body
    /// evaluates it every step and its loads join the single load set and the single application.
    ///
    /// Per wheel (method after AGARD-AG-333 and NASA TR R-64; no WheelCollider, which would push on the Rigidbody behind
    /// the load boundary): a ray along the strut finds the static ground (<see cref="MavGroundProbe"/>); compression s and
    /// its rate give a spring-damper strut force along the ground normal (never pulling); the tyre resists rolling,
    /// braking (mains) and side slip with friction regularised at low slip speed, so a parked jet does not chatter;
    /// the nosewheel steers with the pedal axis, its authority fading with ground speed. Moments are r x F about the
    /// centre of mass. The rigid tyre is folded into the strut, so the stiffest element stays stable at 50 Hz.
    ///
    /// Geometry: wheelbase about 4.0 m and track about 2.37 m (secondary public sources; PROVISIONAL). Heights, strut
    /// rates, friction, steering, gear timing and the 300 KCAS gear limit (community-reported) are MAVERICK_TUNING.
    ///
    /// It also watches the airframe's other low points (nose, belly, wingtips, nozzle): any of them touching the ground
    /// is a crash, as is a touchdown sinking faster than the gear can take or a strut driven past its stroke.
    /// It returns loads only; it never writes the Rigidbody.
    /// </summary>
    [DefaultExecutionOrder(-150)]
    [DisallowMultipleComponent]
    public sealed class MavF16NescLandingGear : MavGroundReactionModelBase
    {
        public const string ProvisionalLabel = "PROVISIONAL gear (Maverick tuning; geometry from secondary public sources)";

        [Header("Geometry (Unity local, m, relative to the centre of mass)")]
        public Vector3 noseAttachLocal = new Vector3(0f, -0.85f, 3.4f);
        public Vector3 leftMainAttachLocal = new Vector3(-1.185f, -0.85f, -0.6f);
        public Vector3 rightMainAttachLocal = new Vector3(1.185f, -0.85f, -0.6f);
        [Tooltip("Attach point to tyre contact at zero compression, m.")]
        public float freeLengthM = 1.05f;
        public float strokeM = 0.40f;

        [Header("Struts")]
        public float mainStiffnessNPerM = 260000f;
        public float mainDampingNsPerM = 42000f;
        public float noseStiffnessNPerM = 95000f;
        public float noseDampingNsPerM = 15000f;

        [Header("Tyres")]
        public float rollingFriction = 0.02f;
        public float maxBrakeFriction = 0.45f;
        public float sideFriction = 0.7f;
        [Tooltip("Slip speed for full side friction, m/s (regularisation).")]
        public float sideSlipReferenceMps = 0.6f;
        [Tooltip("Slip speed for full rolling/brake friction, m/s (regularisation).")]
        public float longSlipReferenceMps = 0.25f;

        [Header("Nosewheel steering")]
        public float maxSteerDeg = 32f;
        public float steerFadeStartMps = 10f;
        public float steerAtFadeEndDeg = 6f;
        public float steerFadeEndMps = 40f;

        [Header("Crash limits")]
        public float maxTouchdownSinkMps = 4.5f;
        public Vector3[] airframePointsLocal =
        {
            new Vector3(0f, -0.2f, 7.5f),     // nose tip / radome
            new Vector3(0f, -1.05f, 0.5f),    // belly
            new Vector3(-4.75f, -0.25f, -1.5f), // left wingtip
            new Vector3(4.75f, -0.25f, -1.5f),  // right wingtip
            new Vector3(0f, -0.35f, -7.2f)    // nozzle / tail (a gentle touch is a tail scrape, not a crash)
        };

        [Header("Gear handle and limits")]
        public bool handleDown = true;
        [Range(0f, 1f)] public float extended01 = 1f;
        public float transitSeconds = 6f;
        public float gearLimitKcas = 300f;
        public bool gearFailed;
        public float gearOverspeedDamage01;

        [Header("Commands (set by the pilot command source)")]
        [Range(0f, 1f)] public float brakeCommand01;
        [Range(-1f, 1f)] public float steeringCommand01;

        [Header("Wiring")]
        public MavSixDoFBody body;

        [Header("State")]
        public bool weightOnWheels;
        public int wheelsInContact;
        public bool crashed;
        public string crashReason = "";
        public float lastTouchdownSinkMps;
        public bool tailScrape;
        public float debugSteerDeg;
        public string debugGroundCollider = "";
        public readonly float[] wheelCompressionM = new float[3];
        public readonly float[] wheelLoadN = new float[3];

        private readonly bool[] wasInContact = new bool[3];
        private Rigidbody cachedBody;

        public override string GroundReactionModelName
        {
            get { return "F-16 tricycle landing gear (" + ProvisionalLabel + ")"; }
        }

        public bool GearDownAndLocked
        {
            get { return !gearFailed && extended01 >= 0.999f; }
        }

        /// <summary>True when the gear is down and the aircraft is low enough that ground avoidance must stand aside.</summary>
        public bool AnyWheelNearGround
        {
            get { return GearDownAndLocked && MavGroundProbe.AboveGroundLevel(transform.position) < 60f; }
        }

        public bool WeightOnWheels
        {
            get { return weightOnWheels; }
        }

        public void ToggleHandle()
        {
            if (gearFailed)
                return;
            if (handleDown && weightOnWheels)
                return; // retraction is inhibited with weight on wheels
            handleDown = !handleDown;
        }

        /// <summary>Gear down and locked at once (a start on the runway).</summary>
        public void SetDownAndLocked()
        {
            handleDown = true;
            extended01 = 1f;
            gearFailed = false;
            gearOverspeedDamage01 = 0f;
            crashed = false;
            crashReason = "";
            for (int i = 0; i < 3; i++)
                wasInContact[i] = true;
        }

        /// <summary>Gear up at once (an air start).</summary>
        public void SetUp()
        {
            handleDown = false;
            extended01 = 0f;
            crashed = false;
            crashReason = "";
            for (int i = 0; i < 3; i++)
                wasInContact[i] = false;
        }

        private void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            if (!gearFailed)
            {
                float rate = transitSeconds > 0.01f ? dt / transitSeconds : 1f;
                extended01 = Mathf.MoveTowards(extended01, handleDown ? 1f : 0f, rate);
            }

            if (body == null)
                body = GetComponent<MavSixDoFBody>();
            if (body != null && extended01 > 0.001f && !gearFailed && !weightOnWheels)
            {
                float kcas = MavAirDataMath.CalibratedAirspeedKnots(body.debugState.mach, body.debugAtmosphere.pressurePa);
                float over = gearLimitKcas > 1f ? kcas / gearLimitKcas - 1f : 0f;
                if (over > 0f)
                {
                    gearOverspeedDamage01 += (over / 0.1f) * dt / 2f;
                    if (gearOverspeedDamage01 >= 1f)
                    {
                        gearFailed = true;
                        extended01 = 0f;
                        handleDown = false;
                    }
                }
            }
        }

        public override MavGroundReactionLoads Evaluate(MavFlightState state, float deltaTime)
        {
            MavGroundReactionLoads loads = MavGroundReactionLoads.Zero;
            weightOnWheels = false;
            wheelsInContact = 0;
            for (int i = 0; i < 3; i++)
            {
                wheelCompressionM[i] = 0f;
                wheelLoadN[i] = 0f;
            }

            if (cachedBody == null)
                cachedBody = GetComponent<Rigidbody>();

            CheckAirframePoints(state.worldVelocityMps.y);
            if (!GearDownAndLocked || cachedBody == null)
            {
                for (int i = 0; i < 3; i++)
                    wasInContact[i] = false;
                return loads;
            }

            Vector3 com = cachedBody.worldCenterOfMass;
            Vector3 sumF = Vector3.zero, sumM = Vector3.zero;
            float groundSpeed = new Vector2(state.worldVelocityMps.x, state.worldVelocityMps.z).magnitude;
            debugSteerDeg = SteerAngleDeg(steeringCommand01, groundSpeed);

            for (int i = 0; i < 3; i++)
            {
                bool nose = i == 0;
                Vector3 attachLocal = nose ? noseAttachLocal : (i == 1 ? leftMainAttachLocal : rightMainAttachLocal);
                Vector3 attach = transform.TransformPoint(attachLocal);
                Vector3 down = -transform.up;
                RaycastHit hit;
                if (!MavGroundProbe.Raycast(attach, down, freeLengthM + 0.5f, out hit))
                {
                    wasInContact[i] = false;
                    continue;
                }

                float s = freeLengthM - hit.distance;
                if (s <= 0f)
                {
                    wasInContact[i] = false;
                    continue;
                }

                Vector3 n = hit.normal;
                Vector3 contact = hit.point;
                debugGroundCollider = hit.collider != null ? hit.collider.name + " @ y " + hit.point.y.ToString("F3") : "";
                Vector3 vPoint = cachedBody.GetPointVelocity(contact);
                float sRate = -Vector3.Dot(vPoint, n);
                if (!wasInContact[i])
                {
                    lastTouchdownSinkMps = Mathf.Max(0f, sRate);
                    if (sRate > maxTouchdownSinkMps)
                        Crash("hard landing: touchdown at " + sRate.ToString("F1") + " m/s sink (gear limit " + maxTouchdownSinkMps.ToString("F1") + ")");
                }
                wasInContact[i] = true;

                if (s > strokeM + 0.15f)
                    Crash("gear collapsed: strut driven past its stroke");

                float k = nose ? noseStiffnessNPerM : mainStiffnessNPerM;
                float c = nose ? noseDampingNsPerM : mainDampingNsPerM;
                float fn = k * s + c * sRate;
                if (s > strokeM)
                    fn += 10f * k * (s - strokeM);
                fn = Mathf.Max(0f, fn);

                Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, n);
                if (fwd.sqrMagnitude < 1e-6f)
                    fwd = Vector3.ProjectOnPlane(transform.up, n);
                fwd.Normalize();
                if (nose && Mathf.Abs(debugSteerDeg) > 1e-3f)
                    fwd = Quaternion.AngleAxis(debugSteerDeg, n) * fwd;
                Vector3 lat = Vector3.Cross(n, fwd);

                float vLong = Vector3.Dot(vPoint, fwd);
                float vLat = Vector3.Dot(vPoint, lat);
                float muLong = rollingFriction + (nose ? 0f : Mathf.Clamp01(brakeCommand01) * maxBrakeFriction);
                float fLong = -muLong * fn * Mathf.Clamp(vLong / Mathf.Max(0.01f, longSlipReferenceMps), -1f, 1f);
                float fLat = -sideFriction * fn * Mathf.Clamp(vLat / Mathf.Max(0.01f, sideSlipReferenceMps), -1f, 1f);

                Vector3 fWheel = n * fn + fwd * fLong + lat * fLat;
                sumF += fWheel;
                sumM += Vector3.Cross(contact - com, fWheel);

                wheelCompressionM[i] = s;
                wheelLoadN[i] = fn;
                wheelsInContact++;
                if (!nose)
                    weightOnWheels = true;
            }

            Vector3 fLocal = transform.InverseTransformDirection(sumF);
            Vector3 mLocal = transform.InverseTransformDirection(sumM);
            loads.forceAeroBodyN = MavFlightDynamicsMath.UnityLocalVectorToAeroBody(fLocal);
            loads.momentAeroBodyNm = UnityLocalMomentToAeroBody(mLocal);
            loads.wheelsInContact = wheelsInContact;
            loads.weightOnWheels = weightOnWheels;
            return loads;
        }

        /// <summary>Axial-vector conversion, the inverse of <see cref="MavFlightDynamicsMath.AeroBodyMomentToUnityLocal"/>.</summary>
        public static Vector3 UnityLocalMomentToAeroBody(Vector3 unityLocalMomentNm)
        {
            return new Vector3(-unityLocalMomentNm.z, -unityLocalMomentNm.x, unityLocalMomentNm.y);
        }

        /// <summary>Nosewheel angle, degrees (positive steers right), from the pedal axis and ground speed.</summary>
        public float SteerAngleDeg(float command, float groundSpeedMps)
        {
            float authority;
            if (groundSpeedMps <= steerFadeStartMps)
                authority = maxSteerDeg;
            else if (groundSpeedMps >= steerFadeEndMps)
                authority = 0f;
            else
                authority = Mathf.Lerp(maxSteerDeg, steerAtFadeEndDeg, (groundSpeedMps - steerFadeStartMps) / Mathf.Max(0.01f, steerFadeEndMps - steerFadeStartMps));
            return Mathf.Clamp(command, -1f, 1f) * authority;
        }

        private void CheckAirframePoints(float verticalSpeedMps)
        {
            tailScrape = false;
            if (crashed || airframePointsLocal == null)
                return;
            if (MavGroundProbe.AboveGroundLevel(transform.position) > 25f)
                return;
            for (int i = 0; i < airframePointsLocal.Length; i++)
            {
                Vector3 p = transform.TransformPoint(airframePointsLocal[i]);
                float groundY = MavGroundProbe.GroundHeightBelow(p);
                if (p.y <= groundY)
                {
                    if (i == 4 && GearDownAndLocked && verticalSpeedMps > -2f)
                    {
                        tailScrape = true;
                        continue;
                    }

                    string part = i == 0 ? "nose" : i == 1 ? "belly" : i == 2 ? "left wingtip" : i == 3 ? "right wingtip" : "tail";
                    Crash(part + " struck the ground" + (GearDownAndLocked ? "" : " (gear not down)"));
                    return;
                }
            }
        }

        private void Crash(string why)
        {
            if (crashed)
                return;
            crashed = true;
            crashReason = why;
        }
    }
}
