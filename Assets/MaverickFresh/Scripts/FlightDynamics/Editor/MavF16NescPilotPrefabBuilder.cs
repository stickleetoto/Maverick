using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using MaverickFresh.FlightDynamics.F16Nesc;
using Object = UnityEngine.Object;

namespace MaverickFresh.FlightDynamics.EditorTools
{
    /// <summary>
    /// Builds the NESC-configuration pilot-controlled F-16 prefab and its dedicated flight scene.
    ///
    /// Prefab (<see cref="PrefabPath"/>): <see cref="MavF16NescPilotRig"/> with its whole stack serialized (keyboard
    /// pilot source), <see cref="MavF16NescPilotHud"/>, a chase camera, and a visual: a plain copy of the existing
    /// <c>Assets/F16.prefab</c> model as a child, with any collider stripped (primitive shapes if that asset is
    /// missing). VISUAL MAPPING (asset convention, not measured): the model's renderer-bounds centre is placed at the
    /// rig origin, which is the 25 % MAC CG. The existing F16.prefab, scenes and game content are not modified.
    ///
    /// Scene (<see cref="ScenePath"/>): a new scene with a directional light, an unlit reference ground plane (no
    /// collider) and one prefab instance. It is NOT added to Build Settings.
    ///
    /// To fly it: open the scene and press Play (or Maverick / F-16 NESC / Place In Scene in an empty scene).
    /// Headless (pass -quit): -executeMethod MaverickFresh.FlightDynamics.EditorTools.MavF16NescPilotPrefabBuilder.BuildAllBatch
    /// </summary>
    public static class MavF16NescPilotPrefabBuilder
    {
        public const string PrefabFolder = "Assets/MaverickFresh/Prefabs/F16Nesc";
        public const string PrefabPath = PrefabFolder + "/F16_NescPilotControlled_V1.prefab";
        public const string RootName = "F16_NescPilotControlled_V1";
        public const string SceneFolder = "Assets/MaverickFresh/Scenes/F16Nesc";
        public const string ScenePath = SceneFolder + "/F16Nesc_PilotFlight.unity";
        public const string VisualSourcePath = "Assets/F16.prefab";

        [MenuItem("Maverick/F-16 NESC/Build Pilot-Controlled Prefab")]
        public static void BuildFromMenu()
        {
            string status;
            bool ok = BuildPrefab(out status);
            Debug.Log("[Maverick/F-16 NESC pilot] " + status);
            if (ok)
                Selection.activeObject = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        }

        [MenuItem("Maverick/F-16 NESC/Create Flight Scene")]
        public static void CreateSceneFromMenu()
        {
            string status;
            bool ok = BuildScene(out status);
            Debug.Log("[Maverick/F-16 NESC pilot] " + status);
            if (!ok)
                Debug.LogError("[Maverick/F-16 NESC pilot] " + status);
        }

        [MenuItem("Maverick/F-16 NESC/Place Pilot-Controlled F-16 In Scene")]
        public static void PlaceInScene()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null)
            {
                string status;
                if (!BuildPrefab(out status))
                {
                    Debug.LogError("[Maverick/F-16 NESC pilot] " + status);
                    return;
                }

                prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            Undo.RegisterCreatedObjectUndo(instance, "Place NESC pilot F-16");
            Selection.activeGameObject = instance;
            EditorSceneManager.MarkSceneDirty(instance.scene);
        }

        /// <summary>Batch entry: builds the prefab, then the scene.</summary>
        public static void BuildAllBatch()
        {
            string status;
            if (!BuildPrefab(out status))
                throw new InvalidOperationException(status);
            Debug.Log("[Maverick/F-16 NESC pilot] " + status);
            if (!BuildScene(out status))
                throw new InvalidOperationException(status);
            Debug.Log("[Maverick/F-16 NESC pilot] " + status);
        }

        public static bool BuildPrefab(out string status)
        {
            EnsureFolder("Assets/MaverickFresh", "Prefabs");
            EnsureFolder("Assets/MaverickFresh/Prefabs", "F16Nesc");

            GameObject root = new GameObject(RootName);
            try
            {
                MavF16NescPilotRig rig = root.AddComponent<MavF16NescPilotRig>();
                rig.commandSourceKind = MavF16NescCommandSourceKind.Keyboard;
                rig.startOnFirstPhysicsStep = true;
                rig.releaseNescPilotSafetyHold = true;

                // Edit mode calls no Awake: build and wire the stack now so the prefab carries it serialized.
                rig.EnsureStack();

                MavF16NescPilotHud hud = root.AddComponent<MavF16NescPilotHud>();
                hud.rig = rig;

                // The visual and the chase camera ride a render-only pose, never the 50 Hz physics root: a camera
                // rigidly parented to the uninterpolated physics body makes the whole view judder.
                GameObject renderPose = new GameObject("Render Pose (interpolated visual + camera)");
                renderPose.transform.SetParent(root.transform, false);
                MavF16NescRenderPoseFollower follower = renderPose.AddComponent<MavF16NescRenderPoseFollower>();
                follower.physicsTarget = root.transform;
                follower.detachOnAwake = true;
                rig.renderFollower = follower;

                string visualStatus = BuildVisual(renderPose.transform);
                BuildCamera(renderPose.transform);

                bool saved;
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out saved);
                status = saved
                    ? "built " + PrefabPath + " (" + MavF16NescPilotIdentity.ConfigurationId + "; visual: " + visualStatus + ")"
                    : "could not save " + PrefabPath;
                return saved;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        public static bool BuildScene(out string status)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null && !BuildPrefab(out status))
                return false;
            prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);

            EnsureFolder("Assets/MaverickFresh", "Scenes");
            EnsureFolder("Assets/MaverickFresh/Scenes", "F16Nesc");

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            GameObject light = new GameObject("Directional Light");
            Light l = light.AddComponent<Light>();
            l.type = LightType.Directional;
            l.intensity = 1.1f;
            light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            // A visual reference for the horizon only: no collider, the aircraft has none either.
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Reference Ground (visual only, no collider)";
            Collider gc = ground.GetComponent<Collider>();
            if (gc != null)
                Object.DestroyImmediate(gc);
            ground.transform.localScale = new Vector3(4000f, 1f, 4000f);

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            instance.transform.position = new Vector3(0f, MavF16NescTrimReference.Case11AltitudeM, 0f);

            bool saved = EditorSceneManager.SaveScene(scene, ScenePath);
            status = saved ? "built " + ScenePath + " (not in Build Settings)" : "could not save " + ScenePath;
            return saved;
        }

        /// <summary>A plain copy of the existing F-16 model, colliders stripped, bounds centre at the CG origin.</summary>
        private static string BuildVisual(Transform parent)
        {
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(VisualSourcePath);
            if (source != null)
            {
                MavF16NescVisualMapping.AttachCopy(source, parent, "Visual (F16.prefab copy, no collider)");
                return "copy of " + VisualSourcePath + ", bounds centre at the CG origin (asset mapping, not measured), under the render pose";
            }

            GameObject visual;
            string label;
            {
                visual = new GameObject("Visual (primitive shapes, no collider)");
                Part(visual.transform, "Fuselage", Vector3.zero, new Vector3(1.6f, 1.6f, 15f));
                Part(visual.transform, "Wing", new Vector3(0f, 0f, -1f), new Vector3(9.1f, 0.2f, 3.5f));
                Part(visual.transform, "Tail", new Vector3(0f, 0f, -6f), new Vector3(5.5f, 0.2f, 2f));
                Part(visual.transform, "Fin", new Vector3(0f, 1.8f, -6f), new Vector3(0.2f, 3f, 2.5f));
                label = "primitive shapes (" + VisualSourcePath + " not found)";
            }

            visual.transform.SetParent(parent, false);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;

            foreach (Collider c in visual.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(c);
            foreach (Rigidbody rb in visual.GetComponentsInChildren<Rigidbody>(true))
                Object.DestroyImmediate(rb);

            Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length > 0)
            {
                Bounds b = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++)
                    b.Encapsulate(renderers[i].bounds);
                visual.transform.position -= b.center - parent.position;
                label += ", bounds centre at the CG origin (asset mapping, not measured)";
            }

            return label;
        }

        private static void Part(Transform parent, string name, Vector3 position, Vector3 scale)
        {
            GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.name = name;
            Collider c = part.GetComponent<Collider>();
            if (c != null)
                Object.DestroyImmediate(c);
            part.transform.SetParent(parent, false);
            part.transform.localPosition = position;
            part.transform.localScale = scale;
        }

        private static void BuildCamera(Transform parent)
        {
            GameObject cam = new GameObject("Chase Camera");
            cam.transform.SetParent(parent, false);
            cam.transform.localPosition = new Vector3(0f, 4f, -24f);
            cam.transform.localRotation = Quaternion.Euler(6f, 0f, 0f);
            Camera camera = cam.AddComponent<Camera>();
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 60000f;
            cam.AddComponent<AudioListener>();
        }

        private static void EnsureFolder(string parent, string child)
        {
            if (!AssetDatabase.IsValidFolder(parent + "/" + child))
                AssetDatabase.CreateFolder(parent, child);
        }
    }
}
