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
                GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 클라", "플레이 모드를 끄고 다시 실행하세요.", "확인");
                return;
            }
            if (!GhostX.EditorTools.GxDialog.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if ((File.Exists(BootPath) || File.Exists(TownPath)) &&
                !GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 클라", "Boot / Town 씬이 이미 있습니다. 새로 만들까요? (덮어씀)", "새로 만들기", "취소"))
                return;

            LookdevSceneBuilder.EnsureFolder(MatDir);
            LookdevSceneBuilder.EnsureFolder(UiDir);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(LookdevSceneBuilder.ShaderPath);
            if (shader == null)
            {
                GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 클라", $"셰이더를 찾을 수 없습니다: {LookdevSceneBuilder.ShaderPath}", "확인");
                return;
            }
            SsaoSetup.EnsureSsaoOnActiveRenderers(log: false);
            // QA 18: 씬이 카탈로그를 연결하기 전에 몹 · NPC · 요괴병기 모델 · 스킬 이펙트 반입 검사 → 빠진 것 자동 반입 (반입 못 한 것은 Error, 씬은 계속 만듦)
            var gate = ModelImportGate.EnsureAll("씬 만들기");
            var panel = LoadOrCreatePanelSettings();

            BuildBoot(panel);
            BuildTown(panel, shader);
            BuildDungeon(panel, shader);
            var indoor = BuildMapScenes(panel, shader);   // data/maps.csv 의 town · dungeon · field 행마다 씬 (2026-11-29 C3)

            var list = new System.Collections.Generic.List<EditorBuildSettingsScene>
            {
                new EditorBuildSettingsScene(BootPath, true),
                new EditorBuildSettingsScene(TownPath, true),
                new EditorBuildSettingsScene(DungeonPath, true),
            };
            foreach (var path in indoor) list.Add(new EditorBuildSettingsScene(path, true));
            foreach (var path in BuildStageScenes()) list.Add(new EditorBuildSettingsScene(path, true));   // 장면 전용 무대 맵 Stage_<id> (QA-40)
            EditorBuildSettings.scenes = list.ToArray();
            RenderProfileExporter.EnsureStreamingCopy();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            EditorSceneManager.OpenScene(BootPath, OpenSceneMode.Single);
            var models = File.Exists(MalePath) && File.Exists(FemalePath) ? "룩뎁 샘플 남·여 모델 연결" : "샘플 모델 없음 → 캡슐로 표시";
            var mobs = MobModelImporter.Load() != null ? "몹 모델 카탈로그 연결" : "몹 모델 없음 → 캡슐 (Console 의 모델 반입 검사 Error 확인)";
            Debug.Log($"[GhostX] 클라 씬 생성: {BootPath}, {TownPath}, {DungeonPath} ({models}, {mobs})");
            GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 클라",
                $"Boot·Town·Dungeon 씬을 만들고 Build Settings 에 등록했습니다.\n캐릭터: {models}\n몬스터: {mobs}\n{gate.Summary()}\n\nAPI·게임 서버를 켠 뒤 Boot 씬에서 Play ▶", "확인");
        }

        // ------------------------------------------------------------------

        /// <summary>원작 로비 맵 (캐릭터 선택 무대). 근거: map_1.xml = Map\lobby, 07-시작화면_진입흐름.md</summary>
        public const int LobbyMapId = 1;

        [MenuItem("GhostX/Map/로비 조립 (캐릭터 선택 map_1)", priority = 3)]
        public static void AssembleLobby() => MapAssembler.Assemble(LobbyMapId, interactive: true);

        /// <summary>
        /// Boot 씬 = 원작 시작화면 + 캐릭터 선택. 시작화면은 UI(동영상), 캐릭터 선택은 3D 로비 맵(map_1) 위에 원작 UI.
        /// 로비 맵 프리팹이 없으면 여기서 조립(map_1), 그래도 없으면 무대 없이 UI 만.
        /// </summary>
        static void BuildBoot(PanelSettings panel)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var profile = AssetDatabase.LoadAssetAtPath<RenderProfile>(LookdevSceneBuilder.StandardProfilePath);
            var std = profile != null ? profile.data : RenderProfileData.CreateStandard();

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

            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 500f;
            camGo.AddComponent<AudioListener>();
            cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;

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

            // 로비 맵 (원작 map_1)
            var lobbyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(MapAssembler.PrefabPath(LobbyMapId));
            if (lobbyPrefab == null && MapAssembler.Assemble(LobbyMapId, interactive: false))
                lobbyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(MapAssembler.PrefabPath(LobbyMapId));
            Transform mapRoot = null;
            if (lobbyPrefab != null)
            {
                var mapGo = (GameObject)PrefabUtility.InstantiatePrefab(lobbyPrefab);
                mapGo.name = "Map 1 (원작 로비 — 캐릭터 선택)";
                mapRoot = mapGo.transform;
                // 접속 후 카메라가 물러난 끝 화면까지 원작 바닥을 거울로 이어 깖 (CSEL 2026-11-28, 07-시작화면_진입흐름.md §8) → 겹친 면 검사
                if (LobbyFloorExtend.Apply(mapGo) > 0)
                    MapZFight.Report(mapGo, "map_1 로비 + 바닥 확장 (Boot 씬)");
            }

            var stageGo = new GameObject("Lobby Stage (캐릭터 선택 무대)");
            var stage = stageGo.AddComponent<LobbyStage>();
            stage.Cam = cam;
            stage.MapRoot = mapRoot;
            stage.ToonShader = AssetDatabase.LoadAssetAtPath<Shader>(LookdevSceneBuilder.ShaderPath);
            stage.MalePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(MalePath);
            stage.FemalePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(FemalePath);
            stage.WeaponCatalog = WeaponModelImporter.Load();   // 옆에 떠 있는 합체 전 요괴병기(xp)
            stage.CostumeCatalog = CostumeModelImporter.Load();   // 캐릭터마다 입은 의상 (2026-12-01) — 없으면 의상 입은 캐릭터마다 Error 로그 + 기본 옷

            var ui = new GameObject("Boot UI (시작화면·캐릭터 선택)");
            var doc = ui.AddComponent<UIDocument>();
            doc.panelSettings = FreshPanel(panel);
            ui.AddComponent<BootUI>();

            EditorSceneManager.SaveScene(scene, BootPath);
        }

        static void BuildTown(PanelSettings panel, Shader shader) => BuildField(panel, shader, dungeon: false);

        /// <summary>
        /// 게임 맵 씬 = data/maps.csv 행마다 하나 (2026-11-29 C3 — 예전 하드코딩 실내 마을 · 미궁 방 목록 대신, MapSceneList):
        /// town → Town_&lt;id&gt; · dungeon → Dungeon_&lt;id&gt; · field → Field_&lt;id&gt; (C7 필드 맵 — 마을과 같은 구성, dungeon:false).
        /// 120 · 10010004 는 기본 Town · Dungeon 씬(BuildTown · BuildDungeon)이라 뺌. 조립된 프리팹이 있는 맵만 — 이름 규칙은 NetPump.*SceneFor 와 같음
        /// </summary>
        static System.Collections.Generic.List<string> BuildMapScenes(PanelSettings panel, Shader shader)
        {
            var made = new System.Collections.Generic.List<string>();
            var missing = new System.Collections.Generic.List<string>();
            foreach (var r in MapSceneList.Rows())
            {
                if (r.Id == MapSceneList.MainTownMapId || r.Id == MapSceneList.MainDungeonMapId) continue;
                var name = MapSceneList.SceneName(r.Id, r.Kind);
                if (name == null) { Debug.LogError($"[GhostX] data/maps.csv 맵 {r.Id} {r.Name}: 모르는 종류 '{r.Kind}' → 씬을 만들지 않음 (town · dungeon · field 만)"); continue; }
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(MapAssembler.PrefabPath(r.Id));
                if (prefab == null) { missing.Add($"{r.Id} {r.Name}({r.Kind})"); continue; }
                var path = $"{Root}/Scenes/{name}.unity";
                BuildField(panel, shader, dungeon: r.Kind == "dungeon", mapId: r.Id, savePath: path);
                made.Add(path);
            }
            if (missing.Count > 0)
                Debug.LogError($"[GhostX] 씬 만들기: 조립된 프리팹이 없는 게임 맵 {missing.Count}개 → 씬을 안 만듦 (그 맵에 들어가면 기본 Town/Dungeon 지형으로 보임). 메뉴 GhostX/Map/맵 일괄 조립 (여러 맵)… 에서 game 조립 후 씬 만들기 다시: {string.Join(", ", missing)}");
            Debug.Log($"[GhostX] 씬 만들기: data/maps.csv 기준 맵 씬 {made.Count}개");
            return made;
        }

        /// <summary>
        /// 장면 전용 무대 맵 씬 Stage_&lt;id&gt; (QA-40, data/scene_stage_maps.csv): 맵 프리팹 하나만 — 빛 · 카메라 · HUD · 컨트롤러 없음(지금 씬 것을 씀),
        /// 클라 QuestFxStage 가 이벤트 장면 동안만 덧붙여(Additive) 불러옴. 프리팹이 없는 맵은 씬을 안 만들고 Error (클라는 Error + 지금 맵에서 틂)
        /// </summary>
        static System.Collections.Generic.List<string> BuildStageScenes()
        {
            var made = new System.Collections.Generic.List<string>();
            var missing = new System.Collections.Generic.List<int>();
            foreach (var id in MapSceneList.StageMapIds())
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(MapAssembler.PrefabPath(id));
                if (prefab == null) { missing.Add(id); continue; }
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var mapGo = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                mapGo.name = $"Stage {id} (장면 전용 무대 맵)";
                var path = $"{Root}/Scenes/{MapSceneList.StageSceneName(id)}.unity";
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene, path);
                made.Add(path);
            }
            if (missing.Count > 0)
                Debug.LogError($"[GhostX] 씬 만들기: 조립된 프리팹이 없는 장면 무대 맵 {missing.Count}개 → Stage 씬을 안 만듦 (그 장면은 Error 후 지금 맵에서 틂). 메뉴 GhostX/Map/맵 일괄 조립 (여러 맵)… 에 stage 조립 후 씬 만들기 다시: {string.Join(", ", missing)}");
            Debug.Log($"[GhostX] 씬 만들기: 장면 전용 무대 맵 씬 {made.Count}개");
            return made;
        }

        /// <summary>던전 씬: GhostX/Map/던전 조립 결과(map_10010004) 가 있으면 그것, 없으면 임시 바닥</summary>
        static void BuildDungeon(PanelSettings panel, Shader shader) => BuildField(panel, shader, dungeon: true);

        static void BuildField(PanelSettings panel, Shader shader, bool dungeon, int mapId = 0, string savePath = null)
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
                // 원작 악마의 발톱 보스 방 (메뉴 GhostX/Map/던전 조립 결과) 이 있으면 그것, 없으면 임시 평지
                int dungeonId = mapId != 0 ? mapId : DungeonMapMenu.DungeonMapId;   // 미궁 방 씬 Dungeon_<id> (MAPUI 2026-11-28)
                var dungeonPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(MapAssembler.PrefabPath(dungeonId));
                if (dungeonPrefab != null)
                {
                    var mapGo = (GameObject)PrefabUtility.InstantiatePrefab(dungeonPrefab);
                    mapGo.name = $"Map {dungeonId} (원작 던전{(dungeonId == DungeonMapMenu.DungeonMapId ? " · 악마의 발톱 보스 방" : "")})";
                }
                else BuildFlatGround(shader, dungeon: true);
            }
            else
            {
                // 원작 마을 (메뉴 GhostX/Map/마을 조립 결과) 이 있으면 그것, 없으면 임시 평지
                int townId = mapId != 0 ? mapId : MapAssembler.TownMapId;
                var mapPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(MapAssembler.PrefabPath(townId));
                if (mapPrefab != null)
                {
                    var mapGo = (GameObject)PrefabUtility.InstantiatePrefab(mapPrefab);
                    mapGo.name = $"Map {townId} (원작 마을)";
                }
                else BuildFlatGround(shader, dungeon: false);
            }

            // HUD + 필드 진행 (마을·던전 같은 컨트롤러)
            BuildHudAndController(panel, shader, cam, follow);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, savePath ?? (dungeon ? DungeonPath : TownPath));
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
            doc.panelSettings = FreshPanel(panel);
            var hud = hudGo.AddComponent<TownHud>();
            hud.Cam = cam;

            var ctrlGo = new GameObject("Town Controller");
            var ctrl = ctrlGo.AddComponent<TownController>();
            ctrl.ToonShader = shader;
            ctrl.MalePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(MalePath);
            ctrl.FemalePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(FemalePath);
            ctrl.MobCatalog = MobModelImporter.Load();
            ctrl.WeaponCatalog = WeaponModelImporter.Load();
            if (!CostumeModelImporter.UpToDate()) CostumeModelImporter.Import(silent: true);   // 씬 만들기가 반입보다 먼저 돌아도 연결이 비지 않게
            ctrl.CostumeCatalog = CostumeModelImporter.Load();   // 의상 부위 모델 (2026-11-30) — 없으면 의상을 입어도 기본 부위 (Error 로그)
            ctrl.NpcCatalog = NpcModelImporter.Load();   // 원작 NPC (제노바 등, npcs.csv) — 없으면 NPC 자리에 Error 로그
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

        /// <summary>
        /// 씬마다 PanelSettings 를 다시 읽어 넣는다. NewScene(Single) 이 열린 씬이 참조하지 않는 에셋을 내리므로,
        /// 처음 한 번 읽은 참조는 Boot 씬 저장 뒤 '가짜 null' 이 되어 Town·Dungeon·Town_* 의 HUD 가 PanelSettings 없이 저장됐음
        /// (→ 이름표·포털 이름·채팅 등 HUD 전체가 안 그려짐, 2026-11-25 사용자 신고)
        /// </summary>
        static PanelSettings FreshPanel(PanelSettings panel)
        {
            if (panel != null) return panel;
            var ps = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            if (ps == null) ps = LoadOrCreatePanelSettings();
            if (ps == null) Debug.LogError($"[GhostX] PanelSettings 를 읽지 못함: {PanelSettingsPath} → UI 가 안 그려짐");
            return ps;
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
