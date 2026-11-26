using System.Collections.Generic;
using System.IO;
using GhostX.Lookdev;
using GhostX.Rendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace GhostX.EditorTools
{
    /// <summary>
    /// GhostX/Lookdev/씬 만들기 — Scenes/Dev/Lookdev.unity 를 코드로 만든다 (씬 YAML 을 손으로 쓰지 않음).
    /// 모델 반입 전이라 캐릭터·요괴병기·몬스터·NPC 자리는 기본 도형(GX_Toon 머티리얼)으로 채운다.
    /// 같은 이름의 "Slot_" 오브젝트 아래에 나중에 glb 모델을 넣으면 된다.
    /// </summary>
    public static class LookdevSceneBuilder
    {
        public const string Root = "Assets/_Project";
        public const string ScenePath = Root + "/Scenes/Dev/Lookdev.unity";
        public const string MaterialDir = Root + "/Scenes/Dev/LookdevMaterials";
        public const string ProfileDir = Root + "/Rendering/Profiles";
        public const string StandardProfilePath = ProfileDir + "/RenderProfile_Standard.asset";
        public const string OriginalProfilePath = ProfileDir + "/RenderProfile_Original2010.asset";
        public const string ShaderPath = Root + "/Rendering/Shaders/GX_Toon.shader";
        public const string RampOriginalPath = Root + "/Rendering/Ramps/cartoon.bmp";
        public const string RampDarkPath = Root + "/Rendering/Ramps/cartoon_dark.bmp";
        public const string UiDir = Root + "/Scripts/Dev/Lookdev/UI";
        public const string ThemePath = UiDir + "/LookdevTheme.tss";
        public const string PanelSettingsPath = UiDir + "/LookdevPanelSettings.asset";

        [MenuItem("GhostX/Lookdev/씬 만들기", priority = 1)]
        public static void BuildScene()
        {
            if (EditorApplication.isPlaying)
            {
                GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 룩뎁", "플레이 모드를 끄고 다시 실행하세요.", "확인");
                return;
            }
            if (!GhostX.EditorTools.GxDialog.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (File.Exists(ScenePath) &&
                !GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 룩뎁", $"{ScenePath} 가 이미 있습니다. 새로 만들까요? (기존 씬 덮어씀)", "새로 만들기", "취소"))
                return;

            EnsureFolder(Root + "/Scenes/Dev");
            EnsureFolder(MaterialDir);
            EnsureFolder(ProfileDir);
            EnsureFolder(UiDir);

            // 0) 준비물
            SsaoSetup.EnsureSsaoOnActiveRenderers(log: true);
            AssetDatabase.ImportAsset(RampOriginalPath, ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(RampDarkPath, ImportAssetOptions.ForceUpdate);
            var standard = LoadOrCreateProfile(StandardProfilePath, RenderProfileData.CreateStandard());
            LoadOrCreateProfile(OriginalProfilePath, RenderProfileData.CreateOriginal2010());
            var panelSettings = LoadOrCreatePanelSettings();
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if (shader == null)
            {
                GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 룩뎁", $"셰이더를 찾을 수 없습니다: {ShaderPath}\n(셰이더 컴파일 오류가 있는지 Console 확인)", "확인");
                return;
            }

            // 머티리얼 (자리 표시용 색)
            var mFloor = Mat(shader, "GX_Floor", new Color(0.42f, 0.45f, 0.40f), outline: false);
            var mSkin = Mat(shader, "GX_Skin", new Color(0.96f, 0.80f, 0.68f));
            var mClothM = Mat(shader, "GX_Cloth_M", new Color(0.25f, 0.35f, 0.70f));
            var mClothF = Mat(shader, "GX_Cloth_F", new Color(0.85f, 0.30f, 0.40f));
            var mWeapon = Mat(shader, "GX_Weapon", new Color(0.75f, 0.75f, 0.80f));
            var mYokai = Mat(shader, "GX_Yokai", new Color(0.55f, 0.35f, 0.75f));
            var mMob = Mat(shader, "GX_Monster", new Color(0.35f, 0.65f, 0.30f));
            var mElite = Mat(shader, "GX_Monster_Elite", new Color(0.80f, 0.45f, 0.15f));
            var mNpc = Mat(shader, "GX_Npc", new Color(0.90f, 0.80f, 0.35f));
            var mProp = Mat(shader, "GX_Prop", new Color(0.60f, 0.50f, 0.40f));

            // 1) 새 씬
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 주광
            var lightGo = new GameObject("Main Light (주광)");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.shadows = LightShadows.Soft;
            light.intensity = 1f;
            lightGo.transform.rotation = Quaternion.Euler(standard.data.lighting.mainLightEuler);
            light.GetUniversalAdditionalLightData();
            RenderSettings.sun = light;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = Color.black;
            RenderSettings.skybox = null;

            // 렌더 프로파일 적용기 + Volume
            var renderGo = new GameObject("GX Render (프로파일 적용)");
            var volume = renderGo.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 100f;
            var applier = renderGo.AddComponent<RenderProfileApplier>();
            applier.profileAsset = standard;
            applier.mainLight = light;
            applier.volume = volume;
            applier.rampOriginal = AssetDatabase.LoadAssetAtPath<Texture2D>(RampOriginalPath);
            applier.rampDark = AssetDatabase.LoadAssetAtPath<Texture2D>(RampDarkPath);

            // 카메라
            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = standard.data.camera.background;
            cam.fieldOfView = standard.data.camera.fov;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 500f;
            camGo.AddComponent<AudioListener>();
            var camData = cam.GetUniversalAdditionalCameraData();
            camData.renderPostProcessing = true;
            applier.targetCamera = cam;

            var rig = camGo.AddComponent<LookdevCameraRig>();
            rig.cam = cam;
            rig.gameViewPivot = Vector3.zero;
            rig.viewpoints = new List<LookdevCameraRig.Viewpoint>
            {
                new LookdevCameraRig.Viewpoint { name = "캐릭터", target = new Vector3(0f, 1.0f, 0f), yaw = 180f, pitch = 12f, distance = 5.5f },
                new LookdevCameraRig.Viewpoint { name = "요괴병기", target = new Vector3(0f, 1.0f, -4f), yaw = 180f, pitch = 18f, distance = 15f },
                new LookdevCameraRig.Viewpoint { name = "몬스터", target = new Vector3(7f, 1.2f, 1f), yaw = 180f, pitch = 15f, distance = 9f },
                new LookdevCameraRig.Viewpoint { name = "맵", target = new Vector3(0f, 0f, -3f), yaw = 180f, pitch = 45f, distance = 26f },
            };
            var c0 = standard.data.camera;
            rig.target = rig.gameViewPivot + Vector3.up * c0.targetHeight;
            rig.yaw = c0.yaw; rig.pitch = c0.pitch; rig.distance = c0.distance;
            rig.ApplyPose();

            // 바닥
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "Floor (바닥 판)";
            floor.transform.localScale = new Vector3(6f, 1f, 6f);
            floor.GetComponent<Renderer>().sharedMaterial = mFloor;

            // 2) 자리 표시 도형 (모델 반입 후 교체)
            var chars = Group("Characters (캐릭터)", RenderTargetCategory.Character);
            Humanoid(chars, "Slot_남캐_기본의상", new Vector3(-0.8f, 0f, 0f), 1.0f, mSkin, mClothM, mWeapon);
            Humanoid(chars, "Slot_여캐_기본의상", new Vector3(0.8f, 0f, 0f), 0.92f, mSkin, mClothF, mWeapon);
            string[] weapons = { "세검", "이도", "대검", "너클", "탑승" };
            for (int i = 0; i < weapons.Length; i++)
            {
                var w = Prim(PrimitiveType.Cube, chars, $"Slot_무기_{weapons[i]}", new Vector3(-2f + i * 1f, 0.6f, 2f), new Vector3(0.12f, 1.2f, 0.12f), mWeapon);
                w.transform.rotation = Quaternion.Euler(0f, 0f, 20f);
            }

            var yokai = Group("Yokai (요괴병기)", RenderTargetCategory.Yokai);
            string[] yokaiNames = { "두억시니", "요호", "켈베로스", "아마테라스", "네온스탤리언" };
            for (int i = 0; i < yokaiNames.Length; i++)
            {
                var slot = new GameObject($"Slot_요괴_{yokaiNames[i]}");
                slot.transform.SetParent(yokai.transform, false);
                slot.transform.localPosition = new Vector3(-6f + i * 3f, 0f, -4f);
                Prim(PrimitiveType.Sphere, slot, "Body", new Vector3(0f, 0.9f, 0f), new Vector3(1.4f, 1.2f, 1.8f), mYokai);
                Prim(PrimitiveType.Sphere, slot, "Head", new Vector3(0f, 1.6f, 0.9f), new Vector3(0.7f, 0.7f, 0.7f), mYokai);
            }

            var mobs = Group("Monsters (몬스터)", RenderTargetCategory.Monster);
            Monster(mobs, "Slot_일반몹_1", new Vector3(5f, 0f, 1f), 1.0f, mMob);
            Monster(mobs, "Slot_일반몹_2", new Vector3(7f, 0f, 1f), 1.1f, mMob);
            Monster(mobs, "Slot_정예몹", new Vector3(9.5f, 0f, 1f), 1.8f, mElite);

            var npcs = Group("NPC", RenderTargetCategory.Npc);
            Humanoid(npcs, "Slot_NPC", new Vector3(-5f, 0f, 1f), 1.0f, mSkin, mNpc, null);

            var props = Group("Map Props (맵 소품)", RenderTargetCategory.Map);
            for (int i = 0; i < 6; i++)
            {
                var type = i % 2 == 0 ? PrimitiveType.Cube : PrimitiveType.Cylinder;
                Prim(type, props, $"Prop_{i + 1}", new Vector3(-10f + i * 4f, 1f, -10f), new Vector3(2f, 2f + (i % 3), 2f), mProp);
            }

            // 추가 광원 시험용 (꺼둠)
            var pl = new GameObject("Point Light (추가 광원 시험, 꺼짐)");
            var plc = pl.AddComponent<Light>();
            plc.type = LightType.Point; plc.range = 6f; plc.intensity = 2f; plc.color = new Color(1f, 0.6f, 0.3f);
            pl.transform.position = new Vector3(2f, 2f, 2f);
            pl.SetActive(false);

            // 3) 룩뎁 UI
            var uiGo = new GameObject("Lookdev UI (패널·A/B·스크린샷·성능)");
            var doc = uiGo.AddComponent<UIDocument>();
            doc.panelSettings = panelSettings;
            var stats = uiGo.AddComponent<LookdevStats>();
            var shots = uiGo.AddComponent<LookdevScreenshots>();
            shots.rig = rig;
            var ab = uiGo.AddComponent<LookdevABSplit>();
            ab.applier = applier;
            ab.cameraA = cam;
            var panel = uiGo.AddComponent<LookdevPanel>();
            panel.applier = applier;
            panel.rig = rig;
            panel.abSplit = ab;
            panel.stats = stats;
            panel.screenshots = shots;

            // 4) 저장 + 게임용 JSON 복사본
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            RenderProfileExporter.EnsureStreamingCopy();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log($"[GhostX] 룩뎁 씬 생성 완료: {ScenePath} — Play 를 누르면 패널이 나옵니다.");
            GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 룩뎁",
                $"룩뎁 씬을 만들었습니다.\n{ScenePath}\n\nPlay ▶ 를 누르면 오른쪽에 조절 패널이 나옵니다.\n(H = 패널 숨기기, G = 게임 시점)", "확인");
        }

        // ---------------------------------------------------------------

        private static GameObject Group(string name, RenderTargetCategory cat)
        {
            var g = new GameObject(name);
            g.AddComponent<GXRenderTarget>().category = cat;
            return g;
        }

        private static GameObject Prim(PrimitiveType t, GameObject parent, string name, Vector3 localPos, Vector3 scale, Material m)
        {
            var go = GameObject.CreatePrimitive(t);
            go.name = name;
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = m;
            return go;
        }

        private static void Humanoid(GameObject parent, string name, Vector3 pos, float h, Material skin, Material cloth, Material weapon)
        {
            var slot = new GameObject(name);
            slot.transform.SetParent(parent.transform, false);
            slot.transform.localPosition = pos;
            Prim(PrimitiveType.Capsule, slot, "Body", new Vector3(0f, 0.75f * h, 0f), new Vector3(0.5f, 0.75f, 0.35f) * h, cloth);
            Prim(PrimitiveType.Sphere, slot, "Head", new Vector3(0f, 1.68f * h, 0f), Vector3.one * 0.36f * h, skin);
            if (weapon != null)
            {
                var w = Prim(PrimitiveType.Cube, slot, "Weapon", new Vector3(0.38f * h, 0.9f * h, 0.15f), new Vector3(0.06f, 1.0f, 0.06f) * h, weapon);
                w.transform.localRotation = Quaternion.Euler(25f, 0f, 0f);
            }
        }

        private static void Monster(GameObject parent, string name, Vector3 pos, float s, Material m)
        {
            var slot = new GameObject(name);
            slot.transform.SetParent(parent.transform, false);
            slot.transform.localPosition = pos;
            Prim(PrimitiveType.Capsule, slot, "Body", new Vector3(0f, 0.7f * s, 0f), new Vector3(0.9f, 0.7f, 0.9f) * s, m);
            Prim(PrimitiveType.Cube, slot, "Horn", new Vector3(0f, 1.5f * s, 0.2f * s), new Vector3(0.2f, 0.5f, 0.2f) * s, m);
        }

        private static Material Mat(Shader shader, string name, Color color, bool outline = true)
        {
            var path = $"{MaterialDir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(m, path);
            }
            m.shader = shader;
            m.SetColor("_BaseColor", color);
            m.SetFloat("_OutlineOn", outline ? 1f : 0f);
            EditorUtility.SetDirty(m);
            return m;
        }

        private static RenderProfile LoadOrCreateProfile(string path, RenderProfileData data)
        {
            var p = AssetDatabase.LoadAssetAtPath<RenderProfile>(path);
            if (p != null) return p;
            p = ScriptableObject.CreateInstance<RenderProfile>();
            p.data = data;
            AssetDatabase.CreateAsset(p, path);
            return p;
        }

        private static PanelSettings LoadOrCreatePanelSettings()
        {
            var ps = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            if (ps == null)
            {
                ps = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(ps, PanelSettingsPath);
            }
            AssetDatabase.ImportAsset(ThemePath, ImportAssetOptions.ForceUpdate);
            var theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
            if (theme == null) Debug.LogWarning($"[GhostX] UI 테마를 찾지 못함: {ThemePath} (패널 스타일이 비어 보일 수 있음)");
            ps.themeStyleSheet = theme;
            // 개발 패널은 화면 크기와 상관없이 실제 픽셀 크기 (화면 비례 축소 시 Game 창이 작으면 글자가 8px 까지 작아짐)
            ps.scaleMode = PanelScaleMode.ConstantPixelSize;
            ps.scale = 1f;
            EditorUtility.SetDirty(ps);
            return ps;
        }

        internal static void EnsureFolder(string path)
        {
            path = path.Replace('\\', '/');
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }

    /// <summary>SSAO 렌더러 기능이 활성 URP 렌더러에 있는지 확인하고 없으면 추가한다.</summary>
    public static class SsaoSetup
    {
        [MenuItem("GhostX/Lookdev/SSAO 확인·추가", priority = 20)]
        public static void MenuEnsure()
        {
            int added = EnsureSsaoOnActiveRenderers(log: true);
            GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 룩뎁", added > 0 ? $"SSAO 를 {added}개 렌더러에 추가했습니다." : "활성 렌더러에 SSAO 가 이미 있습니다 (또는 URP 에셋 없음 — Console 확인).", "확인");
        }

        public static int EnsureSsaoOnActiveRenderers(bool log)
        {
            var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null)
            {
                if (log) Debug.LogWarning("[GhostX] 활성 URP 에셋이 없습니다. Project Settings > Graphics/Quality 확인.");
                return 0;
            }
            int added = 0;
            var list = asset.rendererDataList;
            for (int i = 0; i < list.Length; i++)
            {
                var rd = list[i];
                if (rd == null || !(rd is UniversalRendererData)) continue;
                if (rd.TryGetRendererFeature<ScreenSpaceAmbientOcclusion>(out var existing))
                {
                    if (!existing.isActive) { existing.SetActive(true); EditorUtility.SetDirty(rd); }
                    if (log) Debug.Log($"[GhostX] SSAO 있음: {rd.name}");
                    continue;
                }
                AddSsao(rd);
                added++;
                if (log) Debug.Log($"[GhostX] SSAO 추가: {rd.name}");
            }
            if (added > 0) AssetDatabase.SaveAssets();
            return added;
        }

        private static void AddSsao(ScriptableRendererData rd)
        {
            var f = ScriptableObject.CreateInstance<ScreenSpaceAmbientOcclusion>();
            f.name = "ScreenSpaceAmbientOcclusion";
            AssetDatabase.AddObjectToAsset(f, rd);
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(f, out string _, out long localId);

            var so = new SerializedObject(rd);
            so.Update();
            var feats = so.FindProperty("m_RendererFeatures");
            var map = so.FindProperty("m_RendererFeatureMap");
            feats.arraySize++;
            feats.GetArrayElementAtIndex(feats.arraySize - 1).objectReferenceValue = f;
            if (map != null)
            {
                map.arraySize++;
                map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
            }
            so.ApplyModifiedProperties();
            rd.SetDirty();
            EditorUtility.SetDirty(rd);
        }
    }
}
