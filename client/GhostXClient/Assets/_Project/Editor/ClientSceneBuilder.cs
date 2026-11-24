using System.IO;
using System.Linq;
using GhostX.Client.Town;
using GhostX.Client.UI;
using GhostX.Rendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace GhostX.EditorTools
{
    /// <summary>
    /// GhostX/Client/씬 만들기 — Boot(로그인·캐릭터 선택) + Town(마을) 씬을 코드로 만들고 Build Settings 에 등록.
    /// 마을: GhostX/Map/마을 조립 으로 만든 원작 쇼핑타운(map_120) 프리팹이 있으면 그것, 없으면 바닥 판 + 원점 표시.
    /// 렌더는 룩뎁 확정 프로파일(StreamingAssets render_profile.json).
    /// 캐릭터 모델은 룩뎁 샘플(Art/LookdevSamples, 리포 밖)이 있으면 연결, 없으면 실행 중 캡슐.
    /// </summary>
    public static class ClientSceneBuilder
    {
        const string Root = LookdevSceneBuilder.Root;
        public const string BootPath = Root + "/Scenes/Boot.unity";
        public const string TownPath = Root + "/Scenes/Town.unity";
        public const string DungeonPath = Root + "/Scenes/Dungeon.unity";
        const string MatDir = Root + "/Scenes/ClientMaterials";
        const string UiDir = Root + "/Scripts/Client/UI";
        const string ThemePath = UiDir + "/ClientTheme.tss";
        const string PanelSettingsPath = UiDir + "/ClientPanelSettings.asset";
        const string MalePath = Root + "/Art/LookdevSamples/Models/Characters/male_base.glb";
        const string FemalePath = Root + "/Art/LookdevSamples/Models/Characters/female_base.glb";

        [MenuItem("GhostX/Client/씬 만들기", priority = 1)]
        public static void Build()
        {
            if (EditorApplication.isPlaying)
            {
                EditorUtility.DisplayDialog("GhostX 클라", "플레이 모드를 끄고 다시 실행하세요.", "확인");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if ((File.Exists(BootPath) || File.Exists(TownPath)) &&
                !EditorUtility.DisplayDialog("GhostX 클라", "Boot / Town 씬이 이미 있습니다. 새로 만들까요? (덮어씀)", "새로 만들기", "취소"))
                return;

            LookdevSceneBuilder.EnsureFolder(MatDir);
            LookdevSceneBuilder.EnsureFolder(UiDir);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(LookdevSceneBuilder.ShaderPath);
            if (shader == null)
            {
                EditorUtility.DisplayDialog("GhostX 클라", $"셰이더를 찾을 수 없습니다: {LookdevSceneBuilder.ShaderPath}", "확인");
                return;
            }
            SsaoSetup.EnsureSsaoOnActiveRenderers(log: false);
            var panel = LoadOrCreatePanelSettings();

            BuildBoot(panel);
            BuildTown(panel, shader);
            BuildDungeon(panel, shader);

            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(BootPath, true),
                new EditorBuildSettingsScene(TownPath, true),
                new EditorBuildSettingsScene(DungeonPath, true),
            };
            RenderProfileExporter.EnsureStreamingCopy();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            EditorSceneManager.OpenScene(BootPath, OpenSceneMode.Single);
            var models = File.Exists(MalePath) && File.Exists(FemalePath) ? "룩뎁 샘플 남·여 모델 연결" : "샘플 모델 없음 → 캡슐로 표시";
            var mobs = MobModelImporter.Load() != null ? "몹 모델 카탈로그 연결" : "몹 모델 없음 → 캡슐 (메뉴 '몹 모델 반입' 후 다시)";
            Debug.Log($"[GhostX] 클라 씬 생성: {BootPath}, {TownPath}, {DungeonPath} ({models}, {mobs})");
            EditorUtility.DisplayDialog("GhostX 클라",
                $"Boot·Town·Dungeon 씬을 만들고 Build Settings 에 등록했습니다.\n캐릭터: {models}\n몬스터: {mobs}\n\nAPI·게임 서버를 켠 뒤 Boot 씬에서 Play ▶", "확인");
        }

        // ------------------------------------------------------------------

        static void BuildBoot(PanelSettings panel)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.10f, 0.11f, 0.14f);

            var ui = new GameObject("Boot UI (로그인·캐릭터)");
            var doc = ui.AddComponent<UIDocument>();
            doc.panelSettings = panel;
            ui.AddComponent<BootUI>();

            EditorSceneManager.SaveScene(scene, BootPath);
        }

        static void BuildTown(PanelSettings panel, Shader shader) => BuildField(panel, shader, dungeon: false);

        /// <summary>던전 씬: 원작 던전 맵은 아직 미조립 → 임시 바닥 (spawns.csv 일자 던전 z 0~100 이 들어가게)</summary>
        static void BuildDungeon(PanelSettings panel, Shader shader) => BuildField(panel, shader, dungeon: true);

        static void BuildField(PanelSettings panel, Shader shader, bool dungeon)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var profile = AssetDatabase.LoadAssetAtPath<RenderProfile>(LookdevSceneBuilder.StandardProfilePath);
            var std = profile != null ? profile.data : RenderProfileData.CreateStandard();

            // 주광 (룩뎁과 같은 설정, 값은 시작 시 프로파일이 덮어씀)
            var lightGo = new GameObject("Main Light (주광)");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.shadows = LightShadows.Soft;
            lightGo.transform.rotation = Quaternion.Euler(std.lighting.mainLightEuler);
            light.GetUniversalAdditionalLightData();
            RenderSettings.sun = light;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = Color.black;
            RenderSettings.skybox = null;

            // 카메라 + 추적
            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = std.camera.background;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 500f;
            camGo.AddComponent<AudioListener>();
            cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            var follow = camGo.AddComponent<FollowCamera>();
            follow.Cam = cam;

            // 렌더 프로파일 적용기 + Volume
            var renderGo = new GameObject("GX Render (프로파일 적용)");
            var volume = renderGo.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 100f;
            var applier = renderGo.AddComponent<RenderProfileApplier>();
            applier.profileAsset = profile;
            applier.mainLight = light;
            applier.volume = volume;
            applier.targetCamera = cam;
            applier.rampOriginal = AssetDatabase.LoadAssetAtPath<Texture2D>(LookdevSceneBuilder.RampOriginalPath);
            applier.rampDark = AssetDatabase.LoadAssetAtPath<Texture2D>(LookdevSceneBuilder.RampDarkPath);

            if (dungeon)
            {
                BuildFlatGround(shader, dungeon: true);
            }
            else
            {
                // 원작 마을 (메뉴 GhostX/Map/마을 조립 결과) 이 있으면 그것, 없으면 임시 평지
                var mapPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(MapAssembler.PrefabPath(MapAssembler.TownMapId));
                if (mapPrefab != null)
                {
                    var mapGo = (GameObject)PrefabUtility.InstantiatePrefab(mapPrefab);
                    mapGo.name = $"Map {MapAssembler.TownMapId} (원작 쇼핑타운)";
                }
                else BuildFlatGround(shader, dungeon: false);
            }

            // HUD + 필드 진행 (마을·던전 같은 컨트롤러)
            BuildHudAndController(panel, shader, cam, follow);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, dungeon ? DungeonPath : TownPath);
        }

        static void BuildFlatGround(Shader shader, bool dungeon)
        {
            // 임시 평지 (200m × 200m) + 원점 표시 — 원작 맵 조립 전. 던전은 일자 던전(z 0~100) 가운데로
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = dungeon ? "Ground (임시 던전 바닥 — 원작 던전 조립 전)" : "Ground (임시 평지 — L2 맵 조립 전)";
            ground.transform.localScale = new Vector3(20f, 1f, 20f);
            if (dungeon) ground.transform.position = new Vector3(0f, 0f, 50f);
            ground.GetComponent<Renderer>().sharedMaterial = dungeon
                ? Mat(shader, "GX_DungeonGround", new Color(0.30f, 0.28f, 0.34f), outline: false)
                : Mat(shader, "GX_Ground", new Color(0.42f, 0.45f, 0.40f), outline: false);
            var marker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            marker.name = "Origin (원점·입장 위치)";
            marker.transform.localScale = new Vector3(1.2f, 0.05f, 1.2f);
            marker.transform.position = new Vector3(0f, 0.05f, 0f);
            Object.DestroyImmediate(marker.GetComponent<Collider>());
            marker.GetComponent<Renderer>().sharedMaterial = Mat(shader, "GX_Origin", new Color(0.85f, 0.75f, 0.35f), outline: true);
            for (int i = 0; i < 8; i++)
            {
                // 방향감을 주는 기둥 (20m 원 위)
                var a = i * Mathf.PI / 4f;
                var pillar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                pillar.name = $"Pillar_{i + 1}";
                pillar.transform.position = new Vector3(Mathf.Sin(a) * 20f, 1.5f, Mathf.Cos(a) * 20f);
                pillar.transform.localScale = new Vector3(1.5f, 3f, 1.5f);
                pillar.GetComponent<Renderer>().sharedMaterial = Mat(shader, "GX_Pillar", new Color(0.60f, 0.50f, 0.40f), outline: true);
            }
        }

        static void BuildHudAndController(PanelSettings panel, Shader shader, Camera cam, FollowCamera follow)
        {
            var hudGo = new GameObject("Town HUD (채팅·이름표)");
            var doc = hudGo.AddComponent<UIDocument>();
            doc.panelSettings = panel;
            var hud = hudGo.AddComponent<TownHud>();
            hud.Cam = cam;

            var ctrlGo = new GameObject("Town Controller");
            var ctrl = ctrlGo.AddComponent<TownController>();
            ctrl.ToonShader = shader;
            ctrl.MalePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(MalePath);
            ctrl.FemalePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(FemalePath);
            ctrl.MobCatalog = MobModelImporter.Load();
            ctrl.WeaponCatalog = WeaponModelImporter.Load();
            ctrl.FollowCam = follow;
            ctrl.Hud = hud;
        }

        static Material Mat(Shader shader, string name, Color color, bool outline)
        {
            var path = $"{MatDir}/{name}.mat";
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

        static PanelSettings LoadOrCreatePanelSettings()
        {
            var ps = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            if (ps == null)
            {
                ps = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(ps, PanelSettingsPath);
            }
            AssetDatabase.ImportAsset(ThemePath, ImportAssetOptions.ForceUpdate);
            ps.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
            if (ps.themeStyleSheet == null) Debug.LogWarning($"[GhostX] 클라 UI 테마를 찾지 못함: {ThemePath}");
            ps.scaleMode = PanelScaleMode.ConstantPixelSize;
            ps.scale = 1f;
            EditorUtility.SetDirty(ps);
            return ps;
        }
    }
}
