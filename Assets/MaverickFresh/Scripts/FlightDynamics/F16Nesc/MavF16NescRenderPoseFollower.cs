using UnityEngine;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>
    /// A render-only pose that follows the NESC F-16's physics body smoothly.
    ///
    /// The six-DoF body runs without Rigidbody interpolation (it builds its flight state from the Transform, which
    /// therefore has to be the physics pose). Rendering that pose - or hanging a camera on it - steps once per
    /// 50 Hz physics tick and judders against any other display rate; a rigidly parented chase camera makes the
    /// whole world appear to shake. So the visual and the camera target live on this separate object: it records
    /// the body's pose at every physics step and, each frame, interpolates between the last two.
    ///
    /// Runs its frame update at execution order -900, BEFORE the camera rig (order 0) reads it, so the camera always
    /// sees this frame's pose. It only READS the body's Transform; it writes only its own Transform. Nothing here
    /// touches physics.
    /// </summary>
    [DefaultExecutionOrder(-900)]
    [DisallowMultipleComponent]
    public sealed class MavF16NescRenderPoseFollower : MonoBehaviour
    {
        public Transform physicsTarget;

        [Tooltip("Unparent this object on Awake (prefab use: authored as a child of the physics root, rendered free of it).")]
        public bool detachOnAwake;

        [Tooltip("Hide child renderers until the first physics pose, so the aircraft never shows at a pre-start pose.")]
        public bool hideUntilFirstPose = true;

        [Tooltip("True once a physics pose has been recorded.")]
        public bool hasPose;

        private Vector3 olderPosition, previousPosition, currentPosition;
        private Quaternion olderRotation = Quaternion.identity, previousRotation = Quaternion.identity, currentRotation = Quaternion.identity;

        [Tooltip("(now - last fixed time)/dt before clamping, last frame. Negative when the fixed clock runs ahead of the frame clock.")]
        public float debugRawFraction;

        [Tooltip("Physics steps recorded since the pose was snapped (diagnostics).")]
        public int debugFixedStepCount;
        private float currentFixedTime;
        private Renderer[] renderers;

        /// <summary>Rate of change of the rendered pose, m/s (camera effects only).</summary>
        public Vector3 RenderSpeedVector { get; private set; }

        private void Awake()
        {
            if (detachOnAwake && transform.parent != null)
            {
                if (physicsTarget == null)
                    physicsTarget = transform.parent;
                transform.SetParent(null, true);
            }

            if (hideUntilFirstPose && !hasPose)
                SetVisible(false);
        }

        public void Bind(Transform target)
        {
            physicsTarget = target;
            hasPose = false;
            if (hideUntilFirstPose)
                SetVisible(false);
        }

        /// <summary>Starts following from the target's current pose with no interpolation history.</summary>
        public void Snap()
        {
            if (physicsTarget == null)
                return;
            olderPosition = previousPosition = currentPosition = physicsTarget.position;
            olderRotation = previousRotation = currentRotation = physicsTarget.rotation;
            currentFixedTime = Time.fixedTime;
            transform.SetPositionAndRotation(currentPosition, currentRotation);
            RenderSpeedVector = Vector3.zero;
            hasPose = true;
            SetVisible(true);
        }

        private void FixedUpdate()
        {
            if (physicsTarget == null)
            {
                Destroy(gameObject);
                return;
            }

            if (!hasPose)
                return;

            debugFixedStepCount++;
            olderPosition = previousPosition;
            olderRotation = previousRotation;
            previousPosition = currentPosition;
            previousRotation = currentRotation;
            currentPosition = physicsTarget.position;
            currentRotation = physicsTarget.rotation;
            currentFixedTime = Time.fixedTime;
            float dt = Time.fixedDeltaTime;
            RenderSpeedVector = dt > 0f ? (currentPosition - previousPosition) / dt : Vector3.zero;
        }

        private void Update()
        {
            if (physicsTarget == null || !hasPose)
                return;

            float dt = Time.fixedDeltaTime;
            debugRawFraction = dt > 0f ? (Time.time - currentFixedTime) / dt : 1f;
            bool older;
            float t = SegmentFraction(debugRawFraction, out older);
            if (older)
                transform.SetPositionAndRotation(
                    Vector3.LerpUnclamped(olderPosition, previousPosition, t),
                    Quaternion.SlerpUnclamped(olderRotation, previousRotation, t));
            else
                transform.SetPositionAndRotation(
                    Vector3.LerpUnclamped(previousPosition, currentPosition, t),
                    Quaternion.SlerpUnclamped(previousRotation, currentRotation, t));
        }

        /// <summary>
        /// Which recorded segment to render and where in it, from the raw fraction r = (now - last fixed time)/dt.
        /// r in [0, 1): between the previous and the current pose (the fixed clock is behind the frame clock).
        /// r in [-1, 0): between the older and the previous pose (the fixed clock has run ahead of the frame clock, as
        /// Unity's catch-up can leave it) - without this the pose would freeze at a clamped 0 and then jump, which is
        /// judder. Either way the rendered pose moves continuously, one or two physics steps behind.
        /// </summary>
        public static float SegmentFraction(float raw, out bool olderSegment)
        {
            if (float.IsNaN(raw))
            {
                olderSegment = false;
                return 1f;
            }

            if (raw < 0f)
            {
                olderSegment = true;
                return Mathf.Clamp01(raw + 1f);
            }

            olderSegment = false;
            return Mathf.Clamp01(raw);
        }

        /// <summary>The interpolation fraction between the last two recorded poses: (now - last fixed time) / dt, clamped 0..1.</summary>
        public static float InterpolationFraction(float now, float lastFixedTime, float fixedDeltaTime)
        {
            return fixedDeltaTime > 0f ? Mathf.Clamp01((now - lastFixedTime) / fixedDeltaTime) : 1f;
        }

        private void SetVisible(bool visible)
        {
            if (renderers == null || renderers.Length == 0)
                renderers = GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                    renderers[i].enabled = visible;
            }
        }
    }
}
