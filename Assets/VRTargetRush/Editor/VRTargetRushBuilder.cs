using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace VRTargetRush.EditorTools
{
    /// <summary>
    /// Builds the complete VR Target Rush scene (materials, prefabs, arena, XR rig, UI, game systems).
    /// Re-running it regenerates the scene and assets under Assets/VRTargetRush; nothing else is touched.
    /// </summary>
    public static class VRTargetRushBuilder
    {
        const string Root = "Assets/VRTargetRush";
        const string MatDir = Root + "/Materials";
        const string PrefabDir = Root + "/Prefabs";
        const string SceneDir = Root + "/Scenes";
        public const string ScenePath = SceneDir + "/VRTargetRush.unity";
        const string XriSamples = "Assets/Samples/XR Interaction Toolkit/2.6.5";
        const string SetupPrefabPath = XriSamples + "/Starter Assets/Prefabs/XR Interaction Setup.prefab";
        const string SimulatorPrefabPath = XriSamples + "/XR Device Simulator/XR Device Simulator.prefab";
        const string FontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";
        const int TeleportInteractionLayer = 31;

        static readonly Color Cyan = new Color(0.1f, 0.85f, 1f);
        static readonly Color DimText = new Color(0.65f, 0.8f, 0.9f, 0.85f);
        static readonly Color Magenta = new Color(1f, 0.25f, 0.75f);
        static readonly Color PanelBg =new Color(0.004f, 0.008f, 0.016f, 1f);

        static Dictionary<string, Material> mats;
        static TMP_FontAsset font;
        static Sprite uiSprite;
        static int targetLayer;

        [MenuItem("VR Target Rush/Build Game Scene")]
        static void BuildFromMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Build();
        }

        public static string Build()
        {
            // Create the scene first: opening a new single scene unloads unused assets, which would
            // invalidate references to materials/prefabs created before it.
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            EnsureFolders();
            targetLayer = EnsureLayer("Target");
            EnsureTeleportInteractionLayerName();
            font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
            if (font == null) font = TMP_Settings.defaultFontAsset;
            uiSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
            CreateMaterials();

            var targetPrefabs = new Dictionary<TargetType, Target>
            {
                { TargetType.Normal, BuildTargetPrefab(TargetType.Normal) },
                { TargetType.Precision, BuildTargetPrefab(TargetType.Precision) },
                { TargetType.Bonus, BuildTargetPrefab(TargetType.Bonus) },
                { TargetType.Penalty, BuildTargetPrefab(TargetType.Penalty) },
            };
            var blasterPrefab = BuildBlasterPrefab();

            ConfigureRenderSettings();
            BuildLighting();
            BuildEnvironment();
            var station = BuildStation(out Transform leftDock, out Transform rightDock);
            var rig = BuildXRRig(out Camera xrCamera);

            // ---- Game systems
            var systems = new GameObject("Game Systems");
            var gm = systems.AddComponent<GameManager>();
            var score = systems.AddComponent<ScoreManager>();
            var audio = systems.AddComponent<AudioManager>();
            var ui = systems.AddComponent<GameUIManager>();

            var effects = BuildEffects(systems.transform, xrCamera.transform);
            var spawner = BuildSpawner(systems.transform, targetPrefabs, gm, score, effects);

            // Dual wielding: one blaster docked on each side of the console. Element 0 = left, 1 = right.
            var blasters = new[]
            {
                SpawnBlaster(blasterPrefab, "Blaster Left", leftDock, effects, audio),
                SpawnBlaster(blasterPrefab, "Blaster Right", rightDock, effects, audio),
            };

            // ---- Beat Rush (rhythm mode) systems
            var beatGo = new GameObject("Beat Rush");
            beatGo.transform.SetParent(systems.transform, false);
            var music = beatGo.AddComponent<AudioSource>();
            music.playOnAwake = false;
            music.spatialBlend = 0f;
            var beatManager = beatGo.AddComponent<BeatManager>();
            var library = beatGo.AddComponent<SongLibrary>();
            var rhythm = beatGo.AddComponent<RhythmScoring>();
            var beatRush = beatGo.AddComponent<BeatRushController>();
            var beatMenu = beatGo.AddComponent<BeatRushMenu>();
            var visualizer = beatGo.AddComponent<BeatVisualizer>();
            SetRefs(beatManager, ("musicSource", music));
            SetRefs(rhythm, ("beatManager", beatManager), ("scoreManager", score));
            SetRefs(beatRush, ("gameManager", gm), ("beatManager", beatManager), ("spawner", spawner), ("rhythmScoring", rhythm));
            SetArray(beatRush, "blasters", blasters);
            foreach (var b in blasters) SetRefs(b, ("rhythmScoring", rhythm));

            SetRefs(gm, ("scoreManager", score), ("targetSpawner", spawner), ("beatRush", beatRush));
            SetArray(gm, "blasters", blasters);
            SetRefs(ui, ("beatRush", beatRush), ("rhythmScoring", rhythm));

            BuildUI(ui, gm, score, blasters, audio, xrCamera, out GameObject mainMenuPanel, out Button beatRushButton, out Transform hudCanvas);
            var beatStrips = BuildBeatStrips();
            BuildBeatRushSetup(beatMenu, gm, beatManager, beatRush, library, audio, xrCamera, mainMenuPanel, beatRushButton, out Image previewDot);
            var beatBar = BuildHudBeatBar(hudCanvas, out Image[] beatDots);
            SetRefs(visualizer, ("beatManager", beatManager), ("gameManager", gm), ("hudBeatBar", beatBar), ("previewDot", previewDot));
            SetArray(visualizer, "beatDots", beatDots);
            SetArray(visualizer, "arenaPulseRenderers", beatStrips);
            var debugOverlay = BuildBeatDebugOverlay(beatGo, beatManager, beatRush, rhythm, gm, xrCamera);
            SetRefs(beatMenu, ("debugOverlay", debugOverlay));

            ConfigureDeviceSimulator();

            EditorSceneManager.SaveScene(scene, ScenePath);
            AddSceneToBuildSettings();
            AssetDatabase.SaveAssets();
            return "Built " + ScenePath;
        }

        // ------------------------------------------------------------------ project setup

        static void EnsureFolders()
        {
            foreach (var dir in new[] { Root, MatDir, PrefabDir, SceneDir })
            {
                if (AssetDatabase.IsValidFolder(dir)) continue;
                var parent = System.IO.Path.GetDirectoryName(dir).Replace('\\', '/');
                AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(dir));
            }
        }

        static int EnsureLayer(string name)
        {
            int existing = LayerMask.NameToLayer(name);
            if (existing >= 0) return existing;
            var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers = tagManager.FindProperty("layers");
            for (int i = 8; i < layers.arraySize; i++)
            {
                var sp = layers.GetArrayElementAtIndex(i);
                if (string.IsNullOrEmpty(sp.stringValue))
                {
                    sp.stringValue = name;
                    tagManager.ApplyModifiedPropertiesWithoutUndo();
                    return i;
                }
            }
            Debug.LogError("[VRTargetRush] No free layer for " + name);
            return 0;
        }

        static void EnsureTeleportInteractionLayerName()
        {
            var settings = AssetDatabase.LoadMainAssetAtPath("Assets/XRI/Settings/Resources/InteractionLayerSettings.asset");
            if (settings == null) return;
            var so = new SerializedObject(settings);
            var names = so.FindProperty("m_LayerNames");
            if (names == null || names.arraySize <= TeleportInteractionLayer) return;
            var el = names.GetArrayElementAtIndex(TeleportInteractionLayer);
            if (el.stringValue != "Teleport")
            {
                el.stringValue = "Teleport";
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        static void ConfigureDeviceSimulator()
        {
            var settings = AssetDatabase.LoadMainAssetAtPath("Assets/XRI/Settings/Resources/XRDeviceSimulatorSettings.asset");
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(SimulatorPrefabPath);
            if (settings == null || prefab == null) return;
            var so = new SerializedObject(settings);
            so.FindProperty("m_AutomaticallyInstantiateSimulatorPrefab").boolValue = true;
            so.FindProperty("m_AutomaticallyInstantiateInEditorOnly").boolValue = true;
            so.FindProperty("m_SimulatorPrefab").objectReferenceValue = prefab;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void AddSceneToBuildSettings()
        {
            var list = EditorBuildSettings.scenes.Where(s => s.path != ScenePath).ToList();
            list.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
        }

        // ------------------------------------------------------------------ materials

        static void CreateMaterials()
        {
            mats = new Dictionary<string, Material>();
            Std("Floor", new Color(0.07f, 0.08f, 0.1f), 0.6f, 0.55f);
            Std("Wall", new Color(0.09f, 0.1f, 0.13f), 0.4f, 0.35f);
            Std("Panel", new Color(0.15f, 0.17f, 0.21f), 0.7f, 0.6f);
            Std("NeonCyan", Color.black, 0f, 0.5f, new Color(0f, 0.85f, 1f) * 2.2f);
            Std("NeonBlue", Color.black, 0f, 0.5f, new Color(0.1f, 0.3f, 1f) * 1.6f);
            Std("BeatNeon", Color.black, 0f, 0.5f, new Color(1f, 0.2f, 0.7f) * 1.3f);
            Std("NeonDim",Color.black, 0f, 0.5f, new Color(0.05f, 0.35f, 0.55f) * 1.0f);
            Std("TargetCyan", new Color(0f, 0.7f, 1f), 0.2f, 0.6f, new Color(0f, 0.55f, 0.85f) * 0.8f);
            Std("TargetWhite", new Color(0.95f, 0.97f, 1f), 0.1f, 0.6f, new Color(1f, 1f, 1f) * 0.8f);
            Std("TargetOrange", new Color(1f, 0.45f, 0.05f), 0.2f, 0.6f, new Color(1f, 0.4f, 0f) * 0.9f);
            Std("TargetGold", new Color(1f, 0.78f, 0.1f), 0.85f, 0.85f, new Color(1f, 0.7f, 0.1f) * 1.4f);
            Std("TargetRed", new Color(0.9f, 0.04f, 0.04f), 0.2f, 0.5f, new Color(1f, 0f, 0f) * 1.1f);
            Std("TargetDark", new Color(0.04f, 0.04f, 0.06f), 0.6f, 0.5f);
            Std("BlasterBody", new Color(0.85f, 0.87f, 0.9f), 0.6f, 0.7f);
            Std("BlasterDark", new Color(0.11f, 0.12f, 0.14f), 0.7f, 0.6f);
            Std("BlasterGlow", Color.black, 0f, 0.5f, new Color(0.1f, 0.9f, 1f) * 2.5f);
            Std("MuzzleFlash", Color.white, 0f, 0f, new Color(0.6f, 0.95f, 1f) * 5f);

            var line = GetOrCreateMat("Line", Shader.Find("Sprites/Default"));
            line.color = Color.white;
            mats["Line"] = line;

            var particle = GetOrCreateMat("Particle", Shader.Find("Legacy Shaders/Particles/Additive"));
            particle.SetTexture("_MainTex", AssetDatabase.GetBuiltinExtraResource<Texture2D>("Default-Particle.psd"));
            particle.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
            mats["Particle"] = particle;
        }

        static Material GetOrCreateMat(string name, Shader shader)
        {
            string path = MatDir + "/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader);
                AssetDatabase.CreateAsset(m, path);
            }
            else m.shader = shader;
            return m;
        }

        static void Std(string name, Color albedo, float metallic, float smoothness, Color? emission = null)
        {
            var m = GetOrCreateMat(name, Shader.Find("Standard"));
            m.color = albedo;
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Glossiness", smoothness);
            if (emission.HasValue)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission.Value);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            else
            {
                m.DisableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", Color.black);
            }
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            mats[name] = m;
        }

        // ------------------------------------------------------------------ geometry helpers

        static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 euler, Vector3 scale,
            string mat, bool keepCollider = false)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localEulerAngles = euler;
            go.transform.localScale = scale;
            if (!keepCollider) Object.DestroyImmediate(go.GetComponent<Collider>());
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mats[mat];
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = keepCollider; // only large static surfaces receive shadows
            return go;
        }

        /// <summary>Flat disc facing +Z (towards the player) at depth z.</summary>
        static GameObject Disc(string name, Transform parent, float diameter, float thickness, float z, string mat)
            => Prim(PrimitiveType.Cylinder, name, parent, new Vector3(0f, 0f, z), new Vector3(90f, 0f, 0f),
                new Vector3(diameter, thickness * 0.5f, diameter), mat);

        static GameObject Empty(string name, Transform parent, Vector3 pos, Vector3 euler = default)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localEulerAngles = euler;
            return go;
        }

        static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayerRecursive(c.gameObject, layer);
        }

        static void MarkStatic(GameObject go)
        {
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
            foreach (Transform c in go.transform) MarkStatic(c.gameObject);
        }

        static void SetRefs(Object target, params (string field, Object value)[] refs)
        {
            var so = new SerializedObject(target);
            foreach (var (field, value) in refs)
            {
                var p = so.FindProperty(field);
                if (p == null) { Debug.LogError($"[VRTargetRush] {target.GetType().Name} has no field '{field}'"); continue; }
                p.objectReferenceValue = value;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ------------------------------------------------------------------ prefabs

        static Target BuildTargetPrefab(TargetType type)
        {
            var root = new GameObject("Target_" + type);
            var visual = Empty("Visual", root.transform, Vector3.zero).transform;
            Transform spinner = null;
            float spin = 0f;
            int score;
            Color fx;

            switch (type)
            {
                case TargetType.Normal:
                    score = 10; fx = new Color(0.2f, 0.85f, 1f);
                    Disc("Back", visual, 0.54f, 0.04f, 0f, "TargetDark");
                    Disc("Ring Outer", visual, 0.5f, 0.02f, 0.02f, "TargetCyan");
                    Disc("Ring Mid", visual, 0.34f, 0.02f, 0.03f, "TargetWhite");
                    Disc("Bullseye", visual, 0.17f, 0.02f, 0.04f, "TargetCyan");
                    var sc = root.AddComponent<SphereCollider>(); sc.radius = 0.27f; sc.center = new Vector3(0, 0, 0.02f);
                    break;
                case TargetType.Precision:
                    score = 25; fx = new Color(1f, 0.55f, 0.1f);
                    Disc("Back", visual, 0.31f, 0.04f, 0f, "TargetDark");
                    Disc("Ring Outer", visual, 0.27f, 0.02f, 0.02f, "TargetOrange");
                    Disc("Ring Mid", visual, 0.17f, 0.02f, 0.03f, "TargetWhite");
                    Disc("Bullseye", visual, 0.07f, 0.02f, 0.04f, "TargetOrange");
                    // crosshair ticks make the precision target recognisable by shape as well as colour
                    for (int i = 0; i < 4; i++)
                    {
                        float a = i * 90f;
                        var dir = Quaternion.Euler(0, 0, a) * Vector3.up;
                        Prim(PrimitiveType.Cube, "Tick " + i, visual, dir * 0.21f + new Vector3(0, 0, 0.01f), new Vector3(0, 0, a),
                            new Vector3(0.025f, 0.09f, 0.02f), "TargetWhite");
                    }
                    var ps = root.AddComponent<SphereCollider>(); ps.radius = 0.16f; ps.center = new Vector3(0, 0, 0.02f);
                    break;
                case TargetType.Bonus:
                    score = 50; fx = new Color(1f, 0.8f, 0.15f);
                    Disc("Back", visual, 0.5f, 0.04f, 0f, "TargetDark");
                    Disc("Gold", visual, 0.46f, 0.02f, 0.02f, "TargetGold");
                    Disc("Ring Mid", visual, 0.27f, 0.02f, 0.03f, "TargetWhite");
                    Disc("Core", visual, 0.13f, 0.02f, 0.04f, "TargetGold");
                    spinner = Empty("Star Ring", visual, Vector3.zero).transform;
                    for (int i = 0; i < 6; i++)
                    {
                        var dir = Quaternion.Euler(0, 0, i * 60f) * Vector3.up;
                        Prim(PrimitiveType.Cube, "Star " + i, spinner, dir * 0.34f, new Vector3(0, 0, i * 60f + 45f),
                            new Vector3(0.07f, 0.07f, 0.05f), "TargetGold");
                    }
                    spin = 140f;
                    var bs = root.AddComponent<SphereCollider>(); bs.radius = 0.3f; bs.center = new Vector3(0, 0, 0.02f);
                    break;
                default: // Penalty: square plate with an X - clearly different shape from the round positive targets
                    score = -20; fx = new Color(1f, 0.15f, 0.1f);
                    Prim(PrimitiveType.Cube, "Back", visual, Vector3.zero, Vector3.zero, new Vector3(0.46f, 0.46f, 0.04f), "TargetDark");
                    Prim(PrimitiveType.Cube, "Plate", visual, new Vector3(0, 0, 0.02f), Vector3.zero, new Vector3(0.42f, 0.42f, 0.03f), "TargetRed");
                    Prim(PrimitiveType.Cube, "X1", visual, new Vector3(0, 0, 0.045f), new Vector3(0, 0, 45f), new Vector3(0.44f, 0.07f, 0.02f), "TargetDark");
                    Prim(PrimitiveType.Cube, "X2", visual, new Vector3(0, 0, 0.045f), new Vector3(0, 0, -45f), new Vector3(0.44f, 0.07f, 0.02f), "TargetDark");
                    for (int i = 0; i < 4; i++)
                    {
                        var corner = Quaternion.Euler(0, 0, 45f + i * 90f) * Vector3.up * 0.33f;
                        Prim(PrimitiveType.Cube, "Spike " + i, visual, corner, new Vector3(0, 0, 45f + i * 90f), new Vector3(0.06f, 0.1f, 0.03f), "TargetRed");
                    }
                    var bc = root.AddComponent<BoxCollider>(); bc.size = new Vector3(0.46f, 0.46f, 0.08f); bc.center = new Vector3(0, 0, 0.02f);
                    break;
            }

            var rb = root.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;

            var target = root.AddComponent<Target>();
            var so = new SerializedObject(target);
            so.FindProperty("type").enumValueIndex = (int)type;
            so.FindProperty("scoreValue").intValue = score;
            so.FindProperty("visualRoot").objectReferenceValue = visual;
            so.FindProperty("spinner").objectReferenceValue = spinner;
            so.FindProperty("spinSpeed").floatValue = spin;
            so.FindProperty("effectColor").colorValue = fx;
            // Beat Rush approach ring (a closed circle at the target's edge, scaled down to 1 on the hit beat).
            // Penalty targets never get one: they are not meant to be shot.
            if (type != TargetType.Penalty)
            {
                float radius = type == TargetType.Precision ? 0.17f : type == TargetType.Bonus ? 0.27f : 0.29f;
                var ringGo = new GameObject("Approach Ring");
                ringGo.transform.SetParent(root.transform, false);
                ringGo.transform.localPosition = new Vector3(0, 0, 0.06f);
                var ring = ringGo.AddComponent<LineRenderer>();
                ring.useWorldSpace = false;
                ring.loop = true;
                const int segments = 40;
                ring.positionCount = segments;
                for (int i = 0; i < segments; i++)
                {
                    float a = i * Mathf.PI * 2f / segments;
                    ring.SetPosition(i, new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, 0f));
                }
                ring.startWidth = ring.endWidth = 0.025f;
                ring.sharedMaterial = mats["Line"];
                ring.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                ring.receiveShadows = false;
                ring.startColor = ring.endColor = Magenta;
                ring.enabled = false;
                so.FindProperty("approachRing").objectReferenceValue = ring;
            }
            so.ApplyModifiedPropertiesWithoutUndo();

            SetLayerRecursive(root, targetLayer);
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabDir + "/Target_" + type + ".prefab");
            Object.DestroyImmediate(root);
            return prefab.GetComponent<Target>();
        }

        static BlasterController BuildBlasterPrefab()
        {
            var root = new GameObject("Blaster");
            var t = root.transform;

            Prim(PrimitiveType.Cube, "Body", t, new Vector3(0, 0, 0.05f), Vector3.zero, new Vector3(0.07f, 0.085f, 0.24f), "BlasterBody");
            Prim(PrimitiveType.Cube, "Top Rail", t, new Vector3(0, 0.052f, 0.04f), Vector3.zero, new Vector3(0.03f, 0.02f, 0.18f), "BlasterDark");
            Prim(PrimitiveType.Cube, "Side Glow", t, new Vector3(0, -0.012f, 0.06f), Vector3.zero, new Vector3(0.074f, 0.012f, 0.17f), "BlasterGlow");
            Prim(PrimitiveType.Cube, "Back Cap", t, new Vector3(0, 0, -0.075f), Vector3.zero, new Vector3(0.06f, 0.07f, 0.02f), "BlasterDark");
            Prim(PrimitiveType.Cylinder, "Barrel", t, new Vector3(0, 0.005f, 0.23f), new Vector3(90, 0, 0), new Vector3(0.04f, 0.07f, 0.04f), "BlasterDark");
            Prim(PrimitiveType.Cylinder, "Emitter Ring", t, new Vector3(0, 0.005f, 0.295f), new Vector3(90, 0, 0), new Vector3(0.055f, 0.008f, 0.055f), "BlasterGlow");
            Prim(PrimitiveType.Cube, "Grip", t, new Vector3(0, -0.085f, -0.035f), new Vector3(15, 0, 0), new Vector3(0.045f, 0.12f, 0.055f), "BlasterDark");
            Prim(PrimitiveType.Cube, "Trigger", t, new Vector3(0, -0.055f, 0.015f), new Vector3(15, 0, 0), new Vector3(0.012f, 0.03f, 0.012f), "BlasterGlow");

            var ammoGo = new GameObject("Ammo Display");
            ammoGo.transform.SetParent(t, false);
            ammoGo.transform.localPosition = new Vector3(0, 0.075f, -0.05f);
            ammoGo.transform.localEulerAngles = new Vector3(30, 0, 0);
            var ammo = ammoGo.AddComponent<TextMeshPro>();
            ammo.font = font;
            ammo.fontSize = 0.4f;
            ammo.fontStyle = FontStyles.Bold;
            ammo.alignment = TextAlignmentOptions.Center;
            ammo.text = "10";
            ammo.color = Cyan;
            ammo.rectTransform.sizeDelta = new Vector2(0.12f, 0.05f);

            var muzzle = Empty("Muzzle", t, new Vector3(0, 0.005f, 0.31f)).transform;
            var flash = Prim(PrimitiveType.Sphere, "Muzzle Flash", muzzle, new Vector3(0, 0, 0.03f), Vector3.zero, new Vector3(0.06f, 0.06f, 0.11f), "MuzzleFlash");
            var light = flash.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(0.4f, 0.9f, 1f);
            light.range = 1.5f;
            light.intensity = 3f;
            light.shadows = LightShadows.None;
            flash.SetActive(false);

            var tracer = CreateLine("Tracer", t, 0.012f, 0.004f);
            tracer.startColor = new Color(0.6f, 1f, 1f, 1f);
            tracer.endColor = new Color(0.2f, 0.85f, 1f, 0.15f);
            tracer.enabled = false;
            var laser = CreateLine("Laser Sight", t, 0.003f, 0.0015f);
            laser.enabled = false;

            var attach = Empty("Grip Attach", t, new Vector3(0, -0.05f, -0.03f)).transform;

            var col = root.AddComponent<BoxCollider>();
            col.center = new Vector3(0, -0.02f, 0.06f);
            col.size = new Vector3(0.075f, 0.17f, 0.34f);

            var rb = root.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.interpolation = RigidbodyInterpolation.None;

            var grab = root.AddComponent<XRGrabInteractable>();
            grab.attachTransform = attach;
            grab.movementType = XRBaseInteractable.MovementType.Instantaneous;
            grab.throwOnDetach = false;
            grab.useDynamicAttach = false;
            grab.smoothPosition = false;
            grab.smoothRotation = false;

            var blaster = root.AddComponent<BlasterController>();
            var so = new SerializedObject(blaster);
            so.FindProperty("muzzle").objectReferenceValue = muzzle;
            so.FindProperty("muzzleFlash").objectReferenceValue = flash;
            so.FindProperty("tracer").objectReferenceValue = tracer;
            so.FindProperty("laserSight").objectReferenceValue = laser;
            so.FindProperty("ammoDisplay").objectReferenceValue = ammo;
            so.FindProperty("hitMask").intValue = (1 << 0) | (1 << targetLayer);
            so.ApplyModifiedPropertiesWithoutUndo();

            root.AddComponent<BlasterDock>();

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabDir + "/Blaster.prefab");
            Object.DestroyImmediate(root);
            return prefab.GetComponent<BlasterController>();
        }

        static LineRenderer CreateLine(string name, Transform parent, float startWidth, float endWidth)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = 2;
            lr.startWidth = startWidth;
            lr.endWidth = endWidth;
            lr.sharedMaterial = mats["Line"];
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.numCapVertices = 2;
            return lr;
        }

        // ------------------------------------------------------------------ scene

        static void ConfigureRenderSettings()
        {
            RenderSettings.skybox = null;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.2f, 0.23f, 0.3f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.02f, 0.03f, 0.05f);
            RenderSettings.fogStartDistance = 18f;
            RenderSettings.fogEndDistance = 50f;
        }

        static void BuildLighting()
        {
            var go = new GameObject("Directional Light");
            go.transform.rotation = Quaternion.Euler(55f, -25f, 0f);
            var l = go.AddComponent<Light>();
            l.type = LightType.Directional;
            l.color = new Color(0.75f, 0.85f, 1f);
            l.intensity = 0.7f;
            l.shadows = LightShadows.Hard;
            l.shadowStrength = 0.5f;
        }

        static void BuildEnvironment()
        {
            var env = new GameObject("Environment").transform;

            Prim(PrimitiveType.Cube, "Floor", env, new Vector3(0, -0.05f, 8f), Vector3.zero, new Vector3(24f, 0.1f, 34f), "Floor", true);
            Prim(PrimitiveType.Cube, "Back Wall", env, new Vector3(0, 4.5f, 17f), Vector3.zero, new Vector3(24f, 9f, 0.4f), "Wall", true);
            Prim(PrimitiveType.Cube, "Rear Wall", env, new Vector3(0, 4.5f, -9f), Vector3.zero, new Vector3(24f, 9f, 0.4f), "Wall", true);
            Prim(PrimitiveType.Cube, "Left Wall", env, new Vector3(-12f, 4.5f, 4f), Vector3.zero, new Vector3(0.4f, 9f, 26f), "Wall", true);
            Prim(PrimitiveType.Cube, "Right Wall", env, new Vector3(12f, 4.5f, 4f), Vector3.zero, new Vector3(0.4f, 9f, 26f), "Wall", true);
            Prim(PrimitiveType.Cube, "Ceiling", env, new Vector3(0, 9f, 4f), Vector3.zero, new Vector3(24f, 0.3f, 26f), "Panel", true);

            var neon = new GameObject("Neon").transform;
            neon.SetParent(env, false);
            // floor grid
            for (int i = 0; i < 4; i++)
                Prim(PrimitiveType.Cube, "Floor Line Z" + i, neon, new Vector3(0, 0.003f, 3f + i * 4f), Vector3.zero, new Vector3(23.5f, 0.006f, 0.04f), "NeonDim");
            foreach (float x in new[] { -8f, -4f, 4f, 8f })
                Prim(PrimitiveType.Cube, "Floor Line X" + x, neon, new Vector3(x, 0.003f, 6f), Vector3.zero, new Vector3(0.04f, 0.006f, 21.5f), "NeonDim");
            Prim(PrimitiveType.Cube, "Range Line", neon, new Vector3(0, 0.004f, 4.5f), Vector3.zero, new Vector3(14f, 0.008f, 0.08f), "NeonCyan");
            // back wall trim
            Prim(PrimitiveType.Cube, "Back Trim Low", neon, new Vector3(0, 0.35f, 16.78f), Vector3.zero, new Vector3(23.6f, 0.06f, 0.04f), "NeonCyan");
            Prim(PrimitiveType.Cube, "Back Trim High", neon, new Vector3(0, 7.6f, 16.78f), Vector3.zero, new Vector3(23.6f, 0.06f, 0.04f), "NeonCyan");
            foreach (float x in new[] { -6.5f, 6.5f })
                Prim(PrimitiveType.Cube, "Back Trim V" + x, neon, new Vector3(x, 2.4f, 16.78f), Vector3.zero, new Vector3(0.06f, 4.1f, 0.04f), "NeonBlue");
            // ceiling strips
            foreach (float x in new[] { -5f, 0f, 5f })
                Prim(PrimitiveType.Cube, "Ceiling Strip" + x, neon, new Vector3(x, 8.84f, 4f), Vector3.zero, new Vector3(0.15f, 0.03f, 24f), "NeonCyan");
            // side pillars
            foreach (float side in new[] { -1f, 1f })
                foreach (float z in new[] { -4f, 1f, 6f, 11f, 16f })
                {
                    Prim(PrimitiveType.Cube, "Pillar", env, new Vector3(side * 11.55f, 4.5f, z), Vector3.zero, new Vector3(0.7f, 9f, 0.7f), "Panel", true);
                    Prim(PrimitiveType.Cube, "Pillar Glow", neon, new Vector3(side * 11.18f, 4.5f, z), Vector3.zero, new Vector3(0.04f, 8.2f, 0.06f), "NeonBlue");
                }

            MarkStatic(env.gameObject);
        }

        static BlasterController SpawnBlaster(BlasterController prefab, string name, Transform dock, EffectsManager effects, AudioManager audio)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab.gameObject);
            go.name = name;
            go.transform.SetPositionAndRotation(dock.position, dock.rotation);
            var blaster = go.GetComponent<BlasterController>();
            SetRefs(blaster, ("effects", effects), ("audioManager", audio));
            SetRefs(go.GetComponent<BlasterDock>(), ("dockPoint", dock));
            return blaster;
        }

        static void SetArray(Object target, string field, Object[] values)
        {
            var so = new SerializedObject(target);
            var p = so.FindProperty(field);
            if (p == null) { Debug.LogError($"[VRTargetRush] {target.GetType().Name} has no field '{field}'"); return; }
            p.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static GameObject BuildStation(out Transform leftDock, out Transform rightDock)
        {
            var st = new GameObject("Shooting Station").transform;

            var platform = Prim(PrimitiveType.Cube, "Platform", st, new Vector3(0, 0.075f, 0f), Vector3.zero, new Vector3(4f, 0.15f, 2.4f), "Panel", true);
            var area = platform.AddComponent<TeleportationArea>();
            area.interactionLayers = 1 << TeleportInteractionLayer;

            Prim(PrimitiveType.Cube, "Platform Edge Front", st, new Vector3(0, 0.152f, 1.19f), Vector3.zero, new Vector3(4f, 0.01f, 0.04f), "NeonCyan");
            Prim(PrimitiveType.Cube, "Platform Edge Back", st, new Vector3(0, 0.152f, -1.19f), Vector3.zero, new Vector3(4f, 0.01f, 0.04f), "NeonCyan");
            Prim(PrimitiveType.Cube, "Platform Edge L", st, new Vector3(-1.99f, 0.152f, 0), Vector3.zero, new Vector3(0.04f, 0.01f, 2.4f), "NeonCyan");
            Prim(PrimitiveType.Cube, "Platform Edge R", st, new Vector3(1.99f, 0.152f, 0), Vector3.zero, new Vector3(0.04f, 0.01f, 2.4f), "NeonCyan");

            // console in front of the player
            Prim(PrimitiveType.Cube, "Console", st, new Vector3(0, 0.55f, 0.82f), Vector3.zero, new Vector3(1.3f, 0.8f, 0.36f), "Panel", true);
            Prim(PrimitiveType.Cube, "Console Glow", st, new Vector3(0, 0.95f, 0.64f), Vector3.zero, new Vector3(1.3f, 0.015f, 0.025f), "NeonCyan");
            Prim(PrimitiveType.Cube, "Console Front Panel", st, new Vector3(0, 0.55f, 0.638f), Vector3.zero, new Vector3(1.1f, 0.55f, 0.01f), "BlasterDark");

            // blaster cradles (left + right)
            Prim(PrimitiveType.Cube, "Blaster Cradle L", st, new Vector3(-0.38f, 0.965f, 0.8f), Vector3.zero, new Vector3(0.16f, 0.03f, 0.3f), "NeonBlue");
            Prim(PrimitiveType.Cube, "Blaster Cradle R", st, new Vector3(0.38f, 0.965f, 0.8f), Vector3.zero, new Vector3(0.16f, 0.03f, 0.3f), "NeonBlue");
            leftDock = Empty("Blaster Dock Point L", st, new Vector3(-0.38f, 1.13f, 0.78f)).transform;
            rightDock = Empty("Blaster Dock Point R", st, new Vector3(0.38f, 1.13f, 0.78f)).transform;
            var dockL = leftDock; var dockR = rightDock;

            // rails
            foreach (float side in new[] { -1f, 1f })
            {
                float x = side * 1.95f;
                Prim(PrimitiveType.Cube, "Rail", st, new Vector3(x, 1.0f, 0f), Vector3.zero, new Vector3(0.05f, 0.05f, 2.2f), "BlasterDark");
                Prim(PrimitiveType.Cube, "Rail Glow", st, new Vector3(x, 0.97f, 0f), Vector3.zero, new Vector3(0.052f, 0.01f, 2.2f), "NeonCyan");
                Prim(PrimitiveType.Cube, "Post F", st, new Vector3(x, 0.575f, 1.0f), Vector3.zero, new Vector3(0.05f, 0.85f, 0.05f), "BlasterDark");
                Prim(PrimitiveType.Cube, "Post B", st, new Vector3(x, 0.575f, -1.0f), Vector3.zero, new Vector3(0.05f, 0.85f, 0.05f), "BlasterDark");
            }

            foreach (Transform c in st)
                if (c != dockL && c != dockR) MarkStatic(c.gameObject);
            return st.gameObject;
        }

        static GameObject BuildXRRig(out Camera cam)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(SetupPrefabPath);
            var setup = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            setup.transform.position = Vector3.zero;
            setup.transform.rotation = Quaternion.identity;

            cam = setup.GetComponentInChildren<Camera>(true);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.02f, 0.03f, 0.05f);
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 80f;

            // Stationary shooting range: left stick teleports (within the station), right stick snap-turns.
            foreach (var mb in setup.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null || mb.GetType().Name != "ActionBasedControllerManager") continue;
                var so = new SerializedObject(mb);
                so.FindProperty("m_SmoothMotionEnabled").boolValue = false;
                so.FindProperty("m_SmoothTurnEnabled").boolValue = false;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            // Ray grabs pull the blaster straight into the hand (force grab) and the thumbstick can no longer
            // push / pull / rotate a held blaster (anchor control off).
            foreach (var ray in setup.GetComponentsInChildren<XRRayInteractor>(true))
            {
                if (ray is XRGazeInteractor) continue; // head gaze is not a hand ray
                ray.allowAnchorControl = false;
                ray.useForceGrab = true;
                EditorUtility.SetDirty(ray);
                PrefabUtility.RecordPrefabInstancePropertyModifications(ray);
            }
            return setup;
        }

        static EffectsManager BuildEffects(Transform parent, Transform viewer)
        {
            var go = new GameObject("Effects");
            go.transform.SetParent(parent, false);
            var fx = go.AddComponent<EffectsManager>();

            var psGo = new GameObject("Burst Particles");
            psGo.transform.SetParent(go.transform, false);
            var ps = psGo.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.7f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.08f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = 0.5f;
            main.maxParticles = 300;
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.08f;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.5f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.2f));
            var psr = psGo.GetComponent<ParticleSystemRenderer>();
            psr.sharedMaterial = mats["Particle"];
            psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            psr.receiveShadows = false;

            var popGo = new GameObject("Score Popup Template");
            popGo.transform.SetParent(go.transform, false);
            var tmp = popGo.AddComponent<TextMeshPro>();
            tmp.font = font;
            tmp.fontSize = 2.6f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableWordWrapping = false;
            tmp.rectTransform.sizeDelta = new Vector2(2f, 1f);
            tmp.text = "+10";
            popGo.SetActive(false);

            var so = new SerializedObject(fx);
            so.FindProperty("burstParticles").objectReferenceValue = ps;
            so.FindProperty("popupTemplate").objectReferenceValue = tmp;
            so.FindProperty("viewer").objectReferenceValue = viewer;
            so.ApplyModifiedPropertiesWithoutUndo();
            return fx;
        }

        static TargetSpawner BuildSpawner(Transform parent, Dictionary<TargetType, Target> prefabs, GameManager gm, ScoreManager score, EffectsManager fx)
        {
            var go = new GameObject("Target Spawner");
            go.transform.SetParent(parent, false);
            var spawner = go.AddComponent<TargetSpawner>();

            var pointsRoot = new GameObject("Spawn Points").transform;
            var positions = new List<Vector3>
            {
                // near band
                new Vector3(-3f, 1.3f, 6f), new Vector3(-1f, 2.1f, 6f), new Vector3(1f, 1.3f, 6f), new Vector3(3f, 2.1f, 6f),
                // middle band
                new Vector3(-4.5f, 2.0f, 8.5f), new Vector3(-2.2f, 1.1f, 8.5f), new Vector3(0f, 2.7f, 8.5f), new Vector3(2.2f, 1.1f, 8.5f), new Vector3(4.5f, 2.0f, 8.5f),
                // far band
                new Vector3(-5f, 3.0f, 11f), new Vector3(-2.6f, 2.2f, 11f), new Vector3(0f, 1.5f, 11f), new Vector3(2.6f, 2.2f, 11f), new Vector3(5f, 3.0f, 11f),
                new Vector3(-1.3f, 3.6f, 11f), new Vector3(1.3f, 3.6f, 11f),
            };
            var points = new Transform[positions.Count];
            for (int i = 0; i < positions.Count; i++)
                points[i] = Empty("Spawn Point " + (i + 1).ToString("00"), pointsRoot, positions[i]).transform;

            var facePoint = Empty("Target Face Point", pointsRoot, new Vector3(0, 1.6f, 0f)).transform;

            var so = new SerializedObject(spawner);
            so.FindProperty("gameManager").objectReferenceValue = gm;
            so.FindProperty("scoreManager").objectReferenceValue = score;
            so.FindProperty("effects").objectReferenceValue = fx;
            so.FindProperty("facePoint").objectReferenceValue = facePoint;
            var sp = so.FindProperty("spawnPoints");
            sp.arraySize = points.Length;
            for (int i = 0; i < points.Length; i++) sp.GetArrayElementAtIndex(i).objectReferenceValue = points[i];

            var entries = new (TargetType type, int prewarm)[] { (TargetType.Normal, 8), (TargetType.Precision, 6), (TargetType.Bonus, 3), (TargetType.Penalty, 4) };
            var tp = so.FindProperty("targetPrefabs");
            tp.arraySize = entries.Length;
            for (int i = 0; i < entries.Length; i++)
            {
                var e = tp.GetArrayElementAtIndex(i);
                e.FindPropertyRelative("type").enumValueIndex = (int)entries[i].type;
                e.FindPropertyRelative("prefab").objectReferenceValue = prefabs[entries[i].type];
                e.FindPropertyRelative("prewarm").intValue = entries[i].prewarm;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            return spawner;
        }

        // ------------------------------------------------------------------ UI

        static void BuildUI(GameUIManager ui, GameManager gm, ScoreManager score, BlasterController[] blasters, AudioManager audio, Camera cam,
            out GameObject mainMenuPanel, out Button beatRushButton, out Transform hudCanvasOut)
        {
            SetArray(ui, "blasters", blasters);
            var refs = new Dictionary<string, Object>
            {
                { "gameManager", gm }, { "scoreManager", score }, { "audioManager", audio },
            };

            // ---------------- menu canvas (start / countdown / game over)
            var menu = CreateWorldCanvas("Menu Canvas", new Vector3(0, 1.5f, 1.9f), Vector3.zero, new Vector2(1100, 760), 0.001f, cam);

            var start = Panel(menu, "Start Panel", Vector2.zero, new Vector2(1100, 760), PanelBg, true);
            Text(start, "Title", "VR TARGET RUSH", 92, new Vector2(0, 280), new Vector2(1040, 120), Cyan, FontStyles.Bold);
            var sub = Text(start, "Subtitle", "FUTURISTIC ARCADE SHOOTING RANGE", 26, new Vector2(0, 205), new Vector2(1040, 40), DimText);
            sub.characterSpacing = 12;
            Panel(start, "Divider", new Vector2(0, 175), new Vector2(720, 4), Cyan, false);
            Text(start, "Instructions",
                "Grab a blaster in each hand. Aim at targets and shoot to score.\nHit bonus targets for extra points. Avoid penalty targets.\n<color=#3FE6FF><b>CLASSIC</b></color> 60 s  |  <color=#FFC733><b>ENDURANCE</b></color> 3 min  |  <color=#FF5CC8><b>BEAT RUSH</b></color> shoot to your music",
                36, new Vector2(0, 95), new Vector2(1040, 150), Color.white);
            Text(start, "Legend",
                "<color=#33D9FF>● NORMAL +10</color>     <color=#FF8C1A>● PRECISION +25</color>     <color=#FFD02A>● BONUS +50</color>     <color=#FF3B30>X PENALTY -20</color>",
                30, new Vector2(0, -5), new Vector2(1080, 50), Color.white);
            Text(start, "Combo", "5 hits in a row = <color=#FFC733>+25 COMBO BONUS</color>.  Missing resets the combo.", 26,
                new Vector2(0, -55), new Vector2(1040, 40), DimText);
            Text(start, "Controls",
                "<b>GRIP</b> grab   <b>TRIGGER</b> fire   <b>A/B · X/Y</b> reload   <b>R-STICK</b> turn   <b>L-STICK</b> teleport",
                26, new Vector2(0, -110), new Vector2(1080, 40), DimText);
            var classicBtn = MakeButton(start, "Classic Button", "CLASSIC\n<size=60%>60 SECONDS</size>", new Vector2(-350, -250), new Vector2(320, 130), Cyan, new Color(0.02f, 0.05f, 0.08f), 40);
            var enduranceBtn = MakeButton(start, "Endurance Button", "ENDURANCE\n<size=60%>3 MIN - INTENSE</size>", new Vector2(0, -250), new Vector2(320, 130), new Color(1f, 0.72f, 0.15f), new Color(0.08f, 0.04f, 0f), 40);
            beatRushButton = MakeButton(start, "Beat Rush Button", "BEAT RUSH\n<size=60%>YOUR MUSIC</size>", new Vector2(350, -250), new Vector2(320, 130), Magenta, new Color(0.08f, 0f, 0.05f), 40);
            mainMenuPanel = start.gameObject;

            var countdown = new GameObject("Countdown Panel", typeof(RectTransform));
            countdown.transform.SetParent(menu, false);
            var countdownText = Text(countdown.transform, "Countdown Text", "3", 320, Vector2.zero, new Vector2(900, 500), Cyan, FontStyles.Bold);
            countdown.SetActive(false);

            var over = Panel(menu, "Game Over Panel", Vector2.zero, new Vector2(1100, 760), PanelBg, true);
            Text(over, "Title", "GAME OVER", 84, new Vector2(0, 300), new Vector2(1000, 100), new Color(1f, 0.35f, 0.3f), FontStyles.Bold);
            var finalLabel = Text(over, "Final Label", "FINAL SCORE", 26, new Vector2(0, 232), new Vector2(900, 40), DimText);
            finalLabel.characterSpacing = 6;
            var finalScore = Text(over, "Final Score", "0", 120, new Vector2(0, 160), new Vector2(700, 120), Cyan, FontStyles.Bold);
            var rank = Text(over, "Rank", "RANK C", 40, new Vector2(0, 88), new Vector2(600, 56), new Color(1f, 0.8f, 0.25f), FontStyles.Bold);
            var results = Text(over, "Results", "", 26, new Vector2(0, -60), new Vector2(640, 232), Color.white);
            results.alignment = TextAlignmentOptions.Left;
            var best = Text(over, "Best", "", 28, new Vector2(0, -205), new Vector2(800, 40), DimText);
            var againBtn = MakeButton(over, "Play Again Button", "PLAY AGAIN", new Vector2(-140, -280), new Vector2(380, 100), Cyan, new Color(0.02f, 0.05f, 0.08f));
            var menuBtn = MakeButton(over, "Menu Button", "MENU", new Vector2(200, -280), new Vector2(240, 100), new Color(0.12f, 0.16f, 0.22f), Color.white);
            over.gameObject.SetActive(false);

            // ---------------- station HUD (below eye line, tilted towards the player)
            var hudCanvas = CreateWorldCanvas("HUD Canvas", new Vector3(0, 1.16f, 0.99f), new Vector3(35f, 0, 0), new Vector2(1000, 280), 0.001f, cam);
            hudCanvasOut = hudCanvas;
            var hud = Panel(hudCanvas, "HUD Panel", Vector2.zero, new Vector2(1000, 280), PanelBg, true);
            string[] labels = { "SCORE", "TIME", "AMMO", "COMBO", "ACCURACY" };
            var values = new TextMeshProUGUI[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                float x = -400 + i * 200;
                Text(hud, labels[i] + " Label", labels[i], 24, new Vector2(x, 95), new Vector2(190, 36), DimText).characterSpacing = 6;
                values[i] = Text(hud, labels[i] + " Value", "0", 64, new Vector2(x, 30), new Vector2(190, 80), Color.white, FontStyles.Bold);
                values[i].enableAutoSizing = true; // "10 | 10" ammo and "3:00" time must fit the column
                values[i].fontSizeMin = 30;
                values[i].fontSizeMax = 64;
                values[i].enableWordWrapping = false;
                if (i > 0) Panel(hud, "Sep " + i, new Vector2(x - 100, 50), new Vector2(2, 140), new Color(0.1f, 0.85f, 1f, 0.35f), false);
            }
            var hint = Text(hud, "Hint", "", 26, new Vector2(0, -95), new Vector2(960, 44), DimText);
            hud.gameObject.SetActive(false);

            // ---------------- wall scoreboard
            var wall = CreateWorldCanvas("Wall Scoreboard", new Vector3(0, 6.1f, 16.7f), Vector3.zero, new Vector2(1000, 300), 0.01f, cam);
            Panel(wall, "Board", Vector2.zero, new Vector2(1000, 300), new Color(0.004f, 0.008f, 0.016f, 1f), true);
            Text(wall, "Time Label", "TIME", 34, new Vector2(-370, 95), new Vector2(240, 50), DimText).characterSpacing = 10;
            var wallTime = Text(wall, "Time Value", "60", 130, new Vector2(-360, -15), new Vector2(270, 160), Color.white, FontStyles.Bold);
            wallTime.enableWordWrapping = false;
            Text(wall, "Score Label", "SCORE", 34, new Vector2(370, 95), new Vector2(240, 50), DimText).characterSpacing = 10;
            var wallScore = Text(wall, "Score Value", "0", 130, new Vector2(360, -15), new Vector2(280, 160), Cyan, FontStyles.Bold);
            wallScore.enableWordWrapping = false; // 4-digit Beat Rush scores used to wrap onto two lines
            wallScore.enableAutoSizing = true;
            wallScore.fontSizeMin = 60;
            wallScore.fontSizeMax = 130;
            var wallMsg = Text(wall, "Message", "", 72, new Vector2(0, 0), new Vector2(440, 260), Cyan, FontStyles.Bold);
            wallMsg.enableAutoSizing = true;
            wallMsg.fontSizeMin = 40;
            wallMsg.fontSizeMax = 72;

            refs["startPanel"] = start.gameObject;
            refs["countdownPanel"] = countdown;
            refs["countdownText"] = countdownText;
            refs["gameOverPanel"] = over.gameObject;
            refs["finalScoreText"] = finalScore;
            refs["resultsText"] = results;
            refs["rankText"] = rank;
            refs["bestScoreText"] = best;
            refs["classicButton"] = classicBtn;
            refs["enduranceButton"] = enduranceBtn;
            refs["finalLabelText"] = finalLabel;
            refs["playAgainButton"] = againBtn;
            refs["menuButton"] = menuBtn;
            refs["hudRoot"] = hud.gameObject;
            refs["scoreText"] = values[0];
            refs["timeText"] = values[1];
            refs["ammoText"] = values[2];
            refs["comboText"] = values[3];
            refs["accuracyText"] = values[4];
            refs["hintText"] = hint;
            refs["wallTimeText"] = wallTime;
            refs["wallScoreText"] = wallScore;
            refs["wallMessageText"] = wallMsg;
            SetRefs(ui, refs.Select(kv => (kv.Key, kv.Value)).ToArray());
        }

        // ------------------------------------------------------------------ Beat Rush

        /// <summary>Non-static neon strips around the wall scoreboard that pulse on the beat (runtime material instance).</summary>
        static Renderer[] BuildBeatStrips()
        {
            var root = new GameObject("Beat Strips").transform;
            var list = new List<Renderer>();
            list.Add(Prim(PrimitiveType.Cube, "Beat Strip Low", root, new Vector3(0, 4.3f, 16.76f), Vector3.zero, new Vector3(11f, 0.08f, 0.04f), "BeatNeon").GetComponent<Renderer>());
            list.Add(Prim(PrimitiveType.Cube, "Beat Strip High", root, new Vector3(0, 7.9f, 16.76f), Vector3.zero, new Vector3(11f, 0.08f, 0.04f), "BeatNeon").GetComponent<Renderer>());
            list.Add(Prim(PrimitiveType.Cube, "Beat Strip L", root, new Vector3(-5.5f, 6.1f, 16.76f), Vector3.zero, new Vector3(0.08f, 3.6f, 0.04f), "BeatNeon").GetComponent<Renderer>());
            list.Add(Prim(PrimitiveType.Cube, "Beat Strip R", root, new Vector3(5.5f, 6.1f, 16.76f), Vector3.zero, new Vector3(0.08f, 3.6f, 0.04f), "BeatNeon").GetComponent<Renderer>());
            list.Add(Prim(PrimitiveType.Cube, "Beat Floor Line", root, new Vector3(0, 0.005f, 5.2f), Vector3.zero, new Vector3(12f, 0.008f, 0.06f), "BeatNeon").GetComponent<Renderer>());
            return list.ToArray();
        }

        static GameObject BuildHudBeatBar(Transform hudCanvas, out Image[] dots)
        {
            var bar = Panel(hudCanvas, "Beat Bar", new Vector2(0, 178), new Vector2(340, 56), PanelBg, true);
            Text(bar, "Label", "BEAT", 24, new Vector2(-118, 0), new Vector2(90, 40), new Color(1f, 0.45f, 0.85f), FontStyles.Bold).characterSpacing = 6;
            var knob = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
            dots = new Image[4];
            for (int i = 0; i < 4; i++)
            {
                var d = new GameObject("Dot " + (i + 1), typeof(RectTransform), typeof(Image));
                var rt = (RectTransform)d.transform;
                rt.SetParent(bar, false);
                rt.anchoredPosition = new Vector2(-40 + i * 52, 0);
                rt.sizeDelta = new Vector2(34, 34);
                var img = d.GetComponent<Image>();
                img.sprite = knob;
                img.color = new Color(1f, 1f, 1f, 0.15f);
                img.raycastTarget = false;
                dots[i] = img;
            }
            bar.gameObject.SetActive(false);
            return bar.gameObject;
        }

        static void BuildBeatRushSetup(BeatRushMenu menu, GameManager gm, BeatManager beatManager, BeatRushController beatRush,
            SongLibrary library, AudioManager audio, Camera cam, GameObject mainMenuPanel, Button openButton, out Image previewDot)
        {
            var canvas = CreateWorldCanvas("Beat Rush Setup Canvas", new Vector3(0, 1.45f, 1.95f), Vector3.zero, new Vector2(1500, 900), 0.001f, cam);
            var root = Panel(canvas, "Setup Panel", Vector2.zero, new Vector2(1500, 900), PanelBg, true);
            var btnText = new Color(0.02f, 0.05f, 0.08f);
            var stepBg = new Color(0.12f, 0.16f, 0.22f);

            Text(root, "Title", "BEAT RUSH", 64, new Vector2(0, 405), new Vector2(800, 70), Magenta, FontStyles.Bold);
            Text(root, "Subtitle", "SONG SETUP", 24, new Vector2(0, 345), new Vector2(600, 30), DimText).characterSpacing = 14;

            // preview beat dot (pulses while previewing)
            var knob = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
            Text(root, "Beat Label", "BEAT", 22, new Vector2(600, 405), new Vector2(90, 30), DimText);
            var dotGo = new GameObject("Preview Beat Dot", typeof(RectTransform), typeof(Image));
            var dotRt = (RectTransform)dotGo.transform;
            dotRt.SetParent(root, false);
            dotRt.anchoredPosition = new Vector2(675, 405);
            dotRt.sizeDelta = new Vector2(44, 44);
            previewDot = dotGo.GetComponent<Image>();
            previewDot.sprite = knob;
            previewDot.raycastTarget = false;
            previewDot.color = new Color(1f, 1f, 1f, 0.15f);

            // ---------------- left column: songs
            Text(root, "Songs Header", "1. CHOOSE A SONG", 30, new Vector2(-385, 300), new Vector2(700, 40), Cyan, FontStyles.Bold);
            var view = Panel(root, "Song List", new Vector2(-385, 70), new Vector2(700, 400), new Color(0.01f, 0.02f, 0.04f, 1f), true);
            view.gameObject.AddComponent<RectMask2D>();
            var scroll = view.gameObject.AddComponent<ScrollRect>();
            var content = new GameObject("Content", typeof(RectTransform)).GetComponent<RectTransform>();
            content.SetParent(view, false);
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(0.5f, 1);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;
            var vlg = content.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(10, 10, 10, 10);
            vlg.spacing = 6;
            vlg.childControlHeight = true;
            vlg.childControlWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childForceExpandWidth = true;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.content = content;
            scroll.viewport = view;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 25f;

            var row = MakeButton(content, "Song Row Template", "Song", Vector2.zero, new Vector2(660, 58), new Color(0.08f, 0.12f, 0.18f), Color.white, 26);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 58;
            var rowLabel = row.GetComponentInChildren<TextMeshProUGUI>();
            var lrt = rowLabel.rectTransform;
            lrt.anchorMin = Vector2.zero;
            lrt.anchorMax = Vector2.one;
            lrt.offsetMin = new Vector2(20, 0);
            lrt.offsetMax = new Vector2(-20, 0);
            rowLabel.alignment = TextAlignmentOptions.Left;
            rowLabel.enableWordWrapping = false;
            rowLabel.overflowMode = TextOverflowModes.Ellipsis;
            rowLabel.fontStyle = FontStyles.Normal;

            var folder = Text(root, "Folder Hint", "", 19, new Vector2(-385, -195), new Vector2(700, 100), DimText);
            folder.alignment = TextAlignmentOptions.TopLeft;
            var previewBtn = MakeButton(root, "Preview Button", "PREVIEW", new Vector2(-620, -285), new Vector2(200, 64), Magenta, btnText, 28);
            var stopBtn = MakeButton(root, "Stop Button", "STOP", new Vector2(-410, -285), new Vector2(180, 64), stepBg, Color.white, 28);
            var refreshBtn = MakeButton(root, "Refresh Button", "REFRESH", new Vector2(-210, -285), new Vector2(200, 64), stepBg, Color.white, 28);
            var status = Text(root, "Status", "", 24, new Vector2(-385, -342), new Vector2(700, 40), Color.white);
            status.alignment = TextAlignmentOptions.Left;
            status.overflowMode = TextOverflowModes.Ellipsis;
            status.enableWordWrapping = false;
            var testPreset = MakeButton(root, "Test Preset Button", "TEST PRESET\n<size=60%>120 BPM BEAT TEST</size>", new Vector2(-600, -405), new Vector2(260, 62), new Color(1f, 0.72f, 0.15f), new Color(0.08f, 0.04f, 0f), 24);
            var debugBtn = MakeButton(root, "Debug Toggle", "DEBUG: OFF", new Vector2(-340, -405), new Vector2(220, 62), stepBg, Color.white, 24);

            // ---------------- right column: settings
            Text(root, "Settings Header", "2. TUNE THE LEVEL", 30, new Vector2(390, 300), new Vector2(700, 40), Cyan, FontStyles.Bold);
            float[] rowsY = { 238, 166, 94, 22, -50, -122, -194 };

            TextMeshProUGUI RowLabel(string text, float y)
            {
                var l = Text(root, text + " Label", text, 26, new Vector2(110, y), new Vector2(150, 50), DimText, FontStyles.Bold);
                l.alignment = TextAlignmentOptions.Left;
                l.enableWordWrapping = false;
                l.enableAutoSizing = true; // "DIFFICULTY" shrinks to fit instead of wrapping
                l.fontSizeMin = 16;
                l.fontSizeMax = 26;
                return l;
            }
            Button Step(string name, string label, float x, float y, float w = 72) =>
                MakeButton(root, name, label, new Vector2(x, y), new Vector2(w, 62), stepBg, Color.white, 26);
            TextMeshProUGUI Value(string name, float y, float w)
            {
                var v = Text(root, name, "-", 34, new Vector2(410, y), new Vector2(w, 60), Color.white, FontStyles.Bold);
                v.enableWordWrapping = false;
                v.enableAutoSizing = true;
                v.fontSizeMin = 18;
                v.fontSizeMax = 34;
                return v;
            }

            RowLabel("BPM", rowsY[0]);
            var bpmM5 = Step("BPM -5", "-5", 225, rowsY[0]);
            var bpmM1 = Step("BPM -1", "-1", 302, rowsY[0]);
            var bpmValue = Value("BPM Value", rowsY[0], 130);
            var bpmP1 = Step("BPM +1", "+1", 518, rowsY[0]);
            var bpmP5 = Step("BPM +5", "+5", 595, rowsY[0]);
            var tap = MakeButton(root, "Tap Tempo", "TAP", new Vector2(690, rowsY[0]), new Vector2(100, 62), Magenta, btnText, 26);

            RowLabel("OFFSET", rowsY[1]);
            var offM50 = Step("Offset -50", "-50", 225, rowsY[1]);
            var offM10 = Step("Offset -10", "-10", 302, rowsY[1]);
            var offValue = Value("Offset Value", rowsY[1], 130);
            offValue.fontSize = 30;
            var offP10 = Step("Offset +10", "+10", 518, rowsY[1]);
            var offP50 = Step("Offset +50", "+50", 595, rowsY[1]);
            var metro = MakeButton(root, "Metronome Toggle", "CLICK OFF", new Vector2(690, rowsY[1]), new Vector2(100, 62), stepBg, Color.white, 18);

            Button denP, denN, difP, difN, lifP, lifN, durP, durN;
            RowLabel("DENSITY", rowsY[2]);
            denP = Step("Density Prev", "<", 225, rowsY[2]); denN = Step("Density Next", ">", 595, rowsY[2]);
            var denValue = Value("Density Value", rowsY[2], 290); denValue.fontSize = 30;
            RowLabel("DIFFICULTY", rowsY[3]);
            difP = Step("Difficulty Prev", "<", 225, rowsY[3]); difN = Step("Difficulty Next", ">", 595, rowsY[3]);
            var difValue = Value("Difficulty Value", rowsY[3], 290); difValue.fontSize = 30;
            RowLabel("LIFETIME", rowsY[4]);
            lifP = Step("Lifetime Prev", "<", 225, rowsY[4]); lifN = Step("Lifetime Next", ">", 595, rowsY[4]);
            var lifValue = Value("Lifetime Value", rowsY[4], 290); lifValue.fontSize = 30;
            RowLabel("LENGTH", rowsY[5]);
            durP = Step("Duration Prev", "<", 225, rowsY[5]); durN = Step("Duration Next", ">", 595, rowsY[5]);
            var durValue = Value("Duration Value", rowsY[5], 290); durValue.fontSize = 30;
            RowLabel("LEAD", rowsY[6]);
            var leadP = Step("Lead Prev", "<", 225, rowsY[6]); var leadN = Step("Lead Next", ">", 595, rowsY[6]);
            var leadValue = Value("Lead Value", rowsY[6], 290); leadValue.fontSize = 30;

            var summary = Text(root, "Summary", "", 20, new Vector2(390, -272), new Vector2(700, 76), DimText);
            var back = MakeButton(root, "Back Button", "BACK", new Vector2(180, -380), new Vector2(220, 90), stepBg, Color.white, 34);
            var create = MakeButton(root, "Create Level Button", "CREATE LEVEL", new Vector2(520, -380), new Vector2(400, 100), Magenta, btnText, 38);

            var so = new SerializedObject(menu);
            void S(string field, Object v) => so.FindProperty(field).objectReferenceValue = v;
            S("gameManager", gm); S("beatManager", beatManager); S("beatRush", beatRush); S("library", library); S("audioManager", audio);
            S("mainMenuPanel", mainMenuPanel); S("setupRoot", canvas.gameObject); S("openButton", openButton); S("backButton", back); S("createButton", create);
            S("listContent", content); S("rowTemplate", row); S("folderText", folder); S("statusText", status);
            S("refreshButton", refreshBtn); S("previewButton", previewBtn); S("stopButton", stopBtn);
            S("bpmText", bpmValue); S("bpmMinus5", bpmM5); S("bpmMinus1", bpmM1); S("bpmPlus1", bpmP1); S("bpmPlus5", bpmP5); S("tapButton", tap);
            S("offsetText", offValue); S("offsetMinus50", offM50); S("offsetMinus10", offM10); S("offsetPlus10", offP10); S("offsetPlus50", offP50); S("metronomeButton", metro);
            S("densityText", denValue); S("densityPrev", denP); S("densityNext", denN);
            S("difficultyText", difValue); S("difficultyPrev", difP); S("difficultyNext", difN);
            S("lifetimeText", lifValue); S("lifetimePrev", lifP); S("lifetimeNext", lifN);
            S("durationText", durValue); S("durationPrev", durP); S("durationNext", durN);
            S("summaryText", summary);
            S("leadText", leadValue); S("leadPrev", leadP); S("leadNext", leadN);
            S("debugButton", debugBtn); S("testPresetButton", testPreset);
            so.ApplyModifiedPropertiesWithoutUndo();

            canvas.gameObject.SetActive(false);
        }

        /// <summary>Beat Test / debug panel to the player's left, angled towards them. Hidden unless DEBUG is on.</summary>
        static BeatDebugOverlay BuildBeatDebugOverlay(GameObject host, BeatManager beatManager, BeatRushController beatRush,
            RhythmScoring rhythm, GameManager gm, Camera cam)
        {
            var canvas = CreateWorldCanvas("Beat Debug Canvas", new Vector3(-1.15f, 1.45f, 1.25f), new Vector3(0, -38f, 0), new Vector2(760, 720), 0.001f, cam);
            var panel = Panel(canvas, "Debug Panel", Vector2.zero, new Vector2(760, 720), new Color(0.004f, 0.008f, 0.016f, 1f), true);
            Text(panel, "Metronome Label", "METRONOME", 22, new Vector2(-250, 318), new Vector2(200, 30), DimText).characterSpacing = 6;
            var knob = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
            var dotGo = new GameObject("Metronome Dot", typeof(RectTransform), typeof(Image));
            var dotRt = (RectTransform)dotGo.transform;
            dotRt.SetParent(panel, false);
            dotRt.anchoredPosition = new Vector2(-250, 255);
            dotRt.sizeDelta = new Vector2(80, 80);
            var dot = dotGo.GetComponent<Image>();
            dot.sprite = knob;
            dot.raycastTarget = false;
            dot.color = new Color(1f, 1f, 1f, 0.12f);
            Text(panel, "Beat Label", "BEAT #", 22, new Vector2(120, 318), new Vector2(300, 30), DimText).characterSpacing = 6;
            var beatNum = Text(panel, "Beat Number", "-", 80, new Vector2(120, 255), new Vector2(400, 90), Cyan, FontStyles.Bold);

            var stats = Text(panel, "Stats", "", 21, new Vector2(0, 10), new Vector2(720, 380), Color.white);
            stats.alignment = TextAlignmentOptions.TopLeft;
            stats.enableWordWrapping = false;
            var log = Text(panel, "Beat Log", "", 19, new Vector2(0, -268), new Vector2(720, 170), new Color(0.75f, 0.9f, 1f));
            log.alignment = TextAlignmentOptions.TopLeft;
            log.enableWordWrapping = false;

            var overlay = host.AddComponent<BeatDebugOverlay>();
            SetRefs(overlay, ("beatManager", beatManager), ("beatRush", beatRush), ("rhythmScoring", rhythm), ("gameManager", gm),
                ("panelRoot", canvas.gameObject), ("statsText", stats), ("logText", log), ("metronomeDot", dot), ("beatNumberText", beatNum));
            canvas.gameObject.SetActive(false);
            return overlay;
        }

        static Transform CreateWorldCanvas(string name, Vector3 pos, Vector3 euler, Vector2 size, float scale, Camera cam)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.position = pos;
            rt.eulerAngles = euler;
            rt.sizeDelta = size;
            rt.localScale = Vector3.one * scale;
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = cam;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 4f;
            go.AddComponent<TrackedDeviceGraphicRaycaster>(); // XR controller rays
            go.AddComponent<GraphicRaycaster>();              // mouse in the editor
            return rt;
        }

        static RectTransform Panel(Transform parent, string name, Vector2 pos, Vector2 size, Color color, bool outline)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var img = go.GetComponent<Image>();
            img.sprite = uiSprite;
            img.type = Image.Type.Sliced;
            img.color = color;
            img.raycastTarget = outline; // full panels block rays so clicks don't pass through
            if (outline)
            {
                var o = go.AddComponent<Outline>();
                o.effectColor = new Color(0.1f, 0.85f, 1f, 0.8f);
                o.effectDistance = new Vector2(3, -3);
            }
            return rt;
        }

        static TextMeshProUGUI Text(Transform parent, string name, string text, float size, Vector2 pos, Vector2 box, Color color,
            FontStyles style = FontStyles.Normal)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = box;
            var tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.font = font;
            tmp.text = text;
            tmp.fontSize = size;
            tmp.color = color;
            tmp.fontStyle = style;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableWordWrapping = true;
            tmp.raycastTarget = false;
            return tmp;
        }

        static Button MakeButton(Transform parent, string name, string label, Vector2 pos, Vector2 size, Color bg, Color textColor, float fontSize = 44)
        {
            var rt = Panel(parent, name, pos, size, bg, false);
            var img = rt.GetComponent<Image>();
            img.raycastTarget = true;
            var btn = rt.gameObject.AddComponent<Button>();
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.25f, 1.25f, 1.25f);
            colors.pressedColor = new Color(0.7f, 0.7f, 0.7f);
            colors.selectedColor = Color.white;
            colors.fadeDuration = 0.08f;
            btn.colors = colors;
            var o = rt.gameObject.AddComponent<Outline>();
            o.effectColor = new Color(0.6f, 0.95f, 1f, 0.9f);
            o.effectDistance = new Vector2(3, -3);
            Text(rt, "Label", label, fontSize, Vector2.zero, size, textColor, FontStyles.Bold);
            return btn;
        }
    }
}
