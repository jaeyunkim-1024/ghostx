using System;
using System.Collections.Generic;
using GhostX.Rendering;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Lookdev
{
    /// <summary>
    /// 룩뎁 실시간 조절 패널 (UI Toolkit 런타임, 플레이 중 동작).
    /// 값을 바꾸면 즉시 RenderProfileApplier.Apply 로 화면에 반영된다.
    /// H = 패널 숨기기/보이기.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class LookdevPanel : MonoBehaviour
    {
        public RenderProfileApplier applier;
        public LookdevCameraRig rig;
        public LookdevABSplit abSplit;
        public LookdevStats stats;
        public LookdevScreenshots screenshots;

        private UIDocument _doc;
        private VisualElement _panel;
        private Label _statsLabel, _statusLabel, _titleLabel;
        private DropdownField _presetDropdown, _bPresetDropdown;
        private TextField _presetName;
        private Toggle _abToggle;
        private readonly List<Action> _refreshers = new List<Action>();
        private bool _built;
        private float _statsTimer;

        private RenderProfileData Edit => applier != null ? applier.Current : null;

        private void Start()
        {
            _doc = GetComponent<UIDocument>();
            if (applier == null) applier = RenderProfileApplier.Instance;
            if (abSplit != null && abSplit.applier == null) abSplit.applier = applier;
            Build();
        }

        private void OnEnable()
        {
            if (_built) Build();
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.hKey.wasPressedThisFrame && _panel != null)
                SetVisible(_panel.style.display == DisplayStyle.None);

            _statsTimer += Time.unscaledDeltaTime;
            if (_statsTimer > 0.5f && _statsLabel != null)
            {
                _statsTimer = 0f;
                _statsLabel.text = stats != null ? stats.Text : "";
            }
        }

        private void SetVisible(bool v)
        {
            if (_panel != null) _panel.style.display = v ? DisplayStyle.Flex : DisplayStyle.None;
        }

        // =================================================================
        // 패널 만들기
        // =================================================================

        private void Build()
        {
            if (_doc == null) _doc = GetComponent<UIDocument>();
            var root = _doc != null ? _doc.rootVisualElement : null;
            if (root == null || applier == null) { Debug.LogWarning("[Lookdev] 패널: UIDocument 또는 RenderProfileApplier 없음"); return; }
            if (applier.Current == null) applier.Reapply();

            _built = true;
            _refreshers.Clear();
            root.Clear();
            root.pickingMode = PickingMode.Ignore;
            TrySetKoreanFont(root);

            _panel = new VisualElement();
            var ps = _panel.style;
            ps.position = Position.Absolute; ps.right = 8; ps.top = 8; ps.bottom = 8; ps.width = 430;
            ps.backgroundColor = new Color(0.08f, 0.09f, 0.11f, 0.90f);
            ps.paddingLeft = 8; ps.paddingRight = 8; ps.paddingTop = 6; ps.paddingBottom = 6;
            ps.borderTopLeftRadius = 6; ps.borderTopRightRadius = 6; ps.borderBottomLeftRadius = 6; ps.borderBottomRightRadius = 6;
            ps.fontSize = 13;
            ps.color = new Color(0.92f, 0.92f, 0.92f);
            root.Add(_panel);

            _titleLabel = new Label();
            _titleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _titleLabel.style.fontSize = 14;
            _panel.Add(_titleLabel);

            _statsLabel = new Label("…");
            _statsLabel.style.color = new Color(0.6f, 0.9f, 0.6f);
            _statsLabel.style.marginBottom = 4;
            _panel.Add(_statsLabel);

            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = 1;
            _panel.Add(scroll);

            BuildPresetSection(scroll);
            BuildViewSection(scroll);
            BuildToon(scroll);
            BuildOutline(scroll);
            BuildLighting(scroll);
            BuildPost(scroll);
            BuildQuality(scroll);
            BuildCamera(scroll);
            BuildEffects(scroll);
            BuildOverrides(scroll);

            _statusLabel = new Label("H = 패널 숨기기 · 드래그 = 회전 · 가운데 드래그 = 이동 · 휠 = 거리 · G = 게임 시점 · 1~4 = 고정 시점");
            _statusLabel.style.whiteSpace = WhiteSpace.Normal;
            _statusLabel.style.color = new Color(0.95f, 0.85f, 0.5f);
            _statusLabel.style.marginTop = 4;
            _panel.Add(_statusLabel);

            if (rig != null) rig.isPointerOverUI = IsOverPanel;
            if (screenshots != null) screenshots.setUiVisible = SetVisible;
            RefreshAll();
        }

        private static void TrySetKoreanFont(VisualElement root)
        {
            try
            {
                var font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "맑은 고딕", "Noto Sans CJK KR", "Apple SD Gothic Neo" }, 14);
                if (font != null) root.style.unityFontDefinition = FontDefinition.FromFont(font);
            }
            catch (Exception e) { Debug.LogWarning($"[Lookdev] 한글 글꼴 설정 실패 (PanelSettings 의 Text Settings 에 한글 글꼴을 지정하세요): {e.Message}"); }
        }

        private bool IsOverPanel(Vector2 screenPos)
        {
            if (_panel == null || _panel.panel == null || _panel.style.display == DisplayStyle.None) return false;
            var p = RuntimePanelUtils.ScreenToPanel(_panel.panel, new Vector2(screenPos.x, Screen.height - screenPos.y));
            return _panel.worldBound.Contains(p);
        }

        private void RefreshAll()
        {
            foreach (var r in _refreshers) r();
            if (_titleLabel != null && Edit != null)
                _titleLabel.text = $"GhostX 룩뎁 — {Edit.presetName}" + (abSplit != null && abSplit.Enabled && abSplit.ProfileB != null ? $"  |  B: {abSplit.ProfileB.presetName}" : "");
        }

        private void Changed()
        {
            if (applier == null || Edit == null) return;
            applier.Apply(Edit);
            if (abSplit != null) abSplit.RefreshShared();
        }

        private void Status(string msg)
        {
            if (_statusLabel != null) _statusLabel.text = msg;
            Debug.Log("[Lookdev] " + msg);
        }

        // ---------------- 프리셋 / 확정 ----------------

        private void BuildPresetSection(VisualElement parent)
        {
            var f = Group(parent, "프리셋 · 저장 · A/B", true);

            var names = LookdevPresetStore.ListNames();
            _presetDropdown = new DropdownField("프리셋", names, 0);
            f.Add(_presetDropdown);
            var row = Row(f);
            row.Add(Btn("불러오기", () =>
            {
                var n = _presetDropdown.value;
                if (string.IsNullOrEmpty(n)) return;
                applier.Apply(LookdevPresetStore.Load(n));
                if (abSplit != null) abSplit.RefreshShared();
                _presetName.SetValueWithoutNotify(Edit.presetName);
                RefreshAll();
                Status($"프리셋 불러옴: {n}");
            }));
            row.Add(Btn("기준값(원작풍+)", () =>
            {
                applier.Apply(RenderProfileData.CreateStandard());
                _presetName.SetValueWithoutNotify(Edit.presetName);
                RefreshAll();
                Status("기준값(§6-1 원작풍+)으로 되돌림");
            }));

            _presetName = new TextField("저장 이름") { value = Edit.presetName };
            f.Add(_presetName);
            var row2 = Row(f);
            row2.Add(Btn("프리셋 저장", () =>
            {
                Edit.presetName = string.IsNullOrWhiteSpace(_presetName.value) ? Edit.presetName : _presetName.value.Trim();
                var path = LookdevPresetStore.Save(Edit, Edit.presetName);
                RefreshPresetLists();
                RefreshAll();
                Status($"프리셋 저장: {path}");
            }));
            row2.Add(Btn("확정 → render_profile.json", () =>
            {
                var path = LookdevPresetStore.Commit(Edit);
                Status($"확정 저장: {path} (+ StreamingAssets 복사). git 커밋하면 게임에 반영됩니다.");
            }));

            _abToggle = new Toggle("A/B 화면 나누기 (왼쪽 A=편집 중, 오른쪽 B)");
            _abToggle.RegisterValueChangedCallback(e =>
            {
                if (abSplit == null) { Status("LookdevABSplit 없음"); return; }
                if (abSplit.ProfileB == null) abSplit.SetProfileB(LookdevPresetStore.Load(_bPresetDropdown.value));
                abSplit.SetEnabled(e.newValue);
                RefreshAll();
            });
            f.Add(_abToggle);
            _bPresetDropdown = new DropdownField("B 프리셋", names, Mathf.Max(0, names.IndexOf(RenderProfileData.Original2010Name)));
            _bPresetDropdown.RegisterValueChangedCallback(e =>
            {
                if (abSplit == null) return;
                abSplit.SetProfileB(LookdevPresetStore.Load(e.newValue));
                RefreshAll();
            });
            f.Add(_bPresetDropdown);
        }

        private void RefreshPresetLists()
        {
            var names = LookdevPresetStore.ListNames();
            _presetDropdown.choices = names;
            _bPresetDropdown.choices = names;
        }

        // ---------------- 시점 / 스크린샷 ----------------

        private void BuildViewSection(VisualElement parent)
        {
            var f = Group(parent, "시점 · 스크린샷", true);
            var row = Row(f);
            row.Add(Btn("게임 시점(G)", () => rig?.GoGameView()));
            if (rig != null)
            {
                for (int i = 0; i < rig.viewpoints.Count; i++)
                {
                    int idx = i;
                    row.Add(Btn($"{i + 1}.{rig.viewpoints[i].name}", () => rig.GoViewpoint(idx)));
                }
            }
            var animRow = Row(f);
            animRow.Add(Btn("동작: 대기", () => { LookdevAnimPlayer.PlayAll(LookdevAnimPlayer.Kind.Idle); Status("동작: 대기"); }));
            animRow.Add(Btn("달리기", () => { LookdevAnimPlayer.PlayAll(LookdevAnimPlayer.Kind.Run); Status("동작: 달리기"); }));
            animRow.Add(Btn("공격", () => { LookdevAnimPlayer.PlayAll(LookdevAnimPlayer.Kind.Attack); Status("동작: 공격"); }));
            f.Add(Btn("스크린샷 4장 저장 (고정 시점)", () =>
            {
                if (screenshots == null) { Status("LookdevScreenshots 없음"); return; }
                screenshots.CaptureAll(Edit.presetName);
                Status($"스크린샷 저장 중… → {LookdevPaths.ScreenshotDir}");
            }));
        }

        // ---------------- 값 묶음 ----------------

        private void BuildToon(VisualElement parent)
        {
            var f = Group(parent, "툰 셰이딩", true);
            Choice(f, "램프", new[] { "원본 cartoon.bmp", "cartoon_dark", "단계(직접)" }, () => (int)Edit.toon.ramp, v => Edit.toon.ramp = (RampSource)v);
            Choice(f, "램프 곱 방식", new[] { "원작 감마 곱(기준)", "선형 곱(Blender 비교)" }, () => (int)Edit.toon.rampSpace, v => Edit.toon.rampSpace = (RampColorSpace)v);
            Slide(f, "경계 이동", -0.5f, 0.5f, () => Edit.toon.rampShift, v => Edit.toon.rampShift = v);
            Slide(f, "N·L 배율", 0.25f, 4f, () => Edit.toon.rampScale, v => Edit.toon.rampScale = v);
            var step = Group(f, "단계 램프 (램프=단계일 때)", false);
            Slide(step, "경계 위치", 0f, 1f, () => Edit.toon.stepThreshold, v => Edit.toon.stepThreshold = v);
            Slide(step, "부드러움", 0f, 0.5f, () => Edit.toon.stepSoftness, v => Edit.toon.stepSoftness = v);
            Slide(step, "그늘 값", 0f, 1f, () => Edit.toon.stepShadow, v => Edit.toon.stepShadow = v);
            Slide(step, "밝음 값", 0f, 1f, () => Edit.toon.stepLit, v => Edit.toon.stepLit = v);
            ColorField(f, "그늘 색조", () => Edit.toon.shadowTint, v => Edit.toon.shadowTint = v);
            Slide(f, "AO 적용 세기", 0f, 1f, () => Edit.toon.aoStrength, v => Edit.toon.aoStrength = v);
            Slide(f, "추가 광원 세기", 0f, 2f, () => Edit.toon.additionalLights, v => Edit.toon.additionalLights = v);
        }

        private void BuildOutline(VisualElement parent)
        {
            var f = Group(parent, "윤곽선", true);
            Check(f, "켜기", () => Edit.outline.enabled, v => Edit.outline.enabled = v);
            Slide(f, "두께(px@1080p)", 0f, 8f, () => Edit.outline.widthPx, v => Edit.outline.widthPx = v);
            ColorField(f, "색", () => Edit.outline.color, v => Edit.outline.color = v);
            Slide(f, "거리 감쇠(0.5=원작)", 0f, 1f, () => Edit.outline.distanceFalloff, v => Edit.outline.distanceFalloff = v);
            Slide(f, "기준 거리(m)", 1f, 50f, () => Edit.outline.referenceDistance, v => Edit.outline.referenceDistance = v);
            Slide(f, "최소 px", 0f, 4f, () => Edit.outline.minWidthPx, v => Edit.outline.minWidthPx = v);
            Slide(f, "최대 px", 1f, 16f, () => Edit.outline.maxWidthPx, v => Edit.outline.maxWidthPx = v);
        }

        private void BuildLighting(VisualElement parent)
        {
            var f = Group(parent, "조명 · 그림자", false);
            Slide(f, "주광 높이각(X)", 0f, 90f, () => Edit.lighting.mainLightEuler.x, v => Edit.lighting.mainLightEuler.x = v);
            Slide(f, "주광 방위(Y)", -180f, 360f, () => Edit.lighting.mainLightEuler.y, v => Edit.lighting.mainLightEuler.y = v);
            Slide(f, "주광 세기", 0f, 3f, () => Edit.lighting.mainLightIntensity, v => Edit.lighting.mainLightIntensity = v);
            ColorField(f, "주광 색", () => Edit.lighting.mainLightColor, v => Edit.lighting.mainLightColor = v);
            ColorField(f, "환경광 색", () => Edit.lighting.ambientColor, v => Edit.lighting.ambientColor = v);
            Slide(f, "환경광 세기(기준 0)", 0f, 1f, () => Edit.lighting.ambientIntensity, v => Edit.lighting.ambientIntensity = v);
            Check(f, "실제 그림자", () => Edit.lighting.shadows, v => Edit.lighting.shadows = v);
            Check(f, "부드러운 그림자", () => Edit.lighting.softShadows, v => Edit.lighting.softShadows = v);
            Choice(f, "그림자 품질", new[] { "Low", "Medium", "High" }, () => Edit.lighting.softShadowQuality - 1, v => Edit.lighting.softShadowQuality = v + 1);
            Slide(f, "그림자 세기", 0f, 1f, () => Edit.lighting.shadowStrength, v => Edit.lighting.shadowStrength = v);
            Slide(f, "그림자 거리", 5f, 150f, () => Edit.lighting.shadowDistance, v => Edit.lighting.shadowDistance = v);
        }

        private void BuildPost(VisualElement parent)
        {
            var f = Group(parent, "후처리 (URP Volume)", false);
            Choice(f, "톤매핑", new[] { "None(기준)", "Neutral", "ACES" }, () => (int)Edit.post.tonemapping, v => Edit.post.tonemapping = (TonemapChoice)v);
            Slide(f, "노출", -3f, 3f, () => Edit.post.exposure, v => Edit.post.exposure = v);
            Slide(f, "채도", -100f, 100f, () => Edit.post.saturation, v => Edit.post.saturation = v);
            Slide(f, "대비", -100f, 100f, () => Edit.post.contrast, v => Edit.post.contrast = v);
            Check(f, "블룸 허용(기준: 끔)", () => Edit.post.allowBloom, v => Edit.post.allowBloom = v);
            Slide(f, "블룸 세기", 0f, 5f, () => Edit.post.bloomIntensity, v => Edit.post.bloomIntensity = v);
            Slide(f, "블룸 임계값", 0f, 2f, () => Edit.post.bloomThreshold, v => Edit.post.bloomThreshold = v);
            Check(f, "SSAO", () => Edit.post.ssao, v => Edit.post.ssao = v);
            Slide(f, "SSAO 세기", 0f, 4f, () => Edit.post.ssaoIntensity, v => Edit.post.ssaoIntensity = v);
            Slide(f, "SSAO 반경(m)", 0.05f, 2f, () => Edit.post.ssaoRadius, v => Edit.post.ssaoRadius = v);
            Slide(f, "비네트", 0f, 1f, () => Edit.post.vignette, v => Edit.post.vignette = v);
        }

        private void BuildQuality(VisualElement parent)
        {
            var f = Group(parent, "품질", false);
            Slide(f, "렌더 스케일", 0.5f, 2f, () => Edit.quality.renderScale, v => Edit.quality.renderScale = v);
            var msaa = new[] { 1, 2, 4, 8 };
            Choice(f, "MSAA", new[] { "끔", "2x", "4x", "8x" }, () => Mathf.Max(0, Array.IndexOf(msaa, Edit.quality.msaa)), v => Edit.quality.msaa = msaa[v]);
            Choice(f, "후처리 AA", new[] { "없음", "FXAA", "SMAA", "TAA" }, () => (int)Edit.quality.postAA, v => Edit.quality.postAA = (PostAAChoice)v);
            Choice(f, "텍스처 세트", new[] { "원본", "업스케일 A (x4)", "업스케일 B (x2)" }, () => (int)Edit.quality.textureSet, v => Edit.quality.textureSet = (TextureSetChoice)v);
            var res = new[] { 512, 1024, 2048, 4096 };
            Choice(f, "그림자 해상도", new[] { "512", "1024", "2048", "4096" }, () => Mathf.Max(0, Array.IndexOf(res, Edit.quality.shadowResolution)), v => Edit.quality.shadowResolution = res[v]);
            SlideInt(f, "그림자 캐스케이드", 1, 4, () => Edit.quality.shadowCascades, v => Edit.quality.shadowCascades = v);
        }

        private void BuildCamera(VisualElement parent)
        {
            var f = Group(parent, "카메라 · 게임 시점", false);
            ColorField(f, "배경색", () => Edit.camera.background, v => Edit.camera.background = v);
            Slide(f, "FOV", 10f, 90f, () => Edit.camera.fov, v => { Edit.camera.fov = v; rig?.GoGameView(); });
            Slide(f, "거리", 2f, 40f, () => Edit.camera.distance, v => { Edit.camera.distance = v; rig?.GoGameView(); });
            Slide(f, "피치", 0f, 89f, () => Edit.camera.pitch, v => { Edit.camera.pitch = v; rig?.GoGameView(); });
            Slide(f, "요", -180f, 180f, () => Edit.camera.yaw, v => { Edit.camera.yaw = v; rig?.GoGameView(); });
            Slide(f, "주시 높이", 0f, 3f, () => Edit.camera.targetHeight, v => { Edit.camera.targetHeight = v; rig?.GoGameView(); });
        }

        /// <summary>이펙트 크기 배율 (render_profile.json "effects", 사용자 결정 12-01 — 1 = 원작 크기). 게임에서 다음에 나오는 이펙트부터 적용</summary>
        private void BuildEffects(VisualElement parent)
        {
            var f = Group(parent, "이펙트 크기 (1 = 원작)", false);
            Slide(f, "타격 이펙트", 0.5f, 3f, () => Edit.effects.hitFxScale, v => Edit.effects.hitFxScale = v);
            Slide(f, "요괴병기 스킬 이펙트", 0.5f, 3f, () => Edit.effects.skillFxScale, v => Edit.effects.skillFxScale = v);
            Slide(f, "기본 공격 · 대쉬 궤적", 0.5f, 3f, () => Edit.effects.trailFxScale, v => Edit.effects.trailFxScale = v);
            // 숫자 크기 (사용자 확정 12-02 #11: 몬스터 3.8 = 50px · 캐릭터 1 = 20px 그대로) — 다음에 뜨는 숫자부터
            Slide(f, "몬스터 데미지 숫자", 0.5f, 5f, () => Edit.effects.damageNumScale, v => Edit.effects.damageNumScale = v);
            Slide(f, "캐릭터 피해 · 회복 숫자", 0.5f, 3f, () => Edit.effects.vitalNumScale, v => Edit.effects.vitalNumScale = v);
        }

        private void BuildOverrides(VisualElement parent)
        {
            var f = Group(parent, "대상별 덮어쓰기", false);
            string[] names = { "캐릭터", "요괴병기", "몬스터", "NPC", "맵", "이펙트" };
            foreach (RenderTargetCategory c in System.Enum.GetValues(typeof(RenderTargetCategory)))
            {
                var cat = c;
                var g = Group(f, names[(int)c], false);
                Check(g, "윤곽선", () => Edit.GetOverride(cat).outlineEnabled, v => Edit.GetOverride(cat).outlineEnabled = v);
                Slide(g, "윤곽선 두께 배율", 0f, 4f, () => Edit.GetOverride(cat).outlineWidthMul, v => Edit.GetOverride(cat).outlineWidthMul = v);
                Slide(g, "램프 경계 이동", -0.5f, 0.5f, () => Edit.GetOverride(cat).rampShift, v => Edit.GetOverride(cat).rampShift = v);
            }
        }

        // =================================================================
        // 작은 도우미
        // =================================================================

        private static Foldout Group(VisualElement parent, string title, bool open)
        {
            var f = new Foldout { text = title, value = open };
            f.style.marginTop = 2;
            parent.Add(f);
            return f;
        }

        private static VisualElement Row(VisualElement parent)
        {
            var r = new VisualElement();
            r.style.flexDirection = FlexDirection.Row;
            r.style.flexWrap = Wrap.Wrap;
            parent.Add(r);
            return r;
        }

        private static Button Btn(string text, Action onClick)
        {
            var b = new Button(onClick) { text = text };
            b.style.flexGrow = 1;
            return b;
        }

        private static void LabelWidth(VisualElement field)
        {
            if (field is BaseField<float> bf) { bf.labelElement.style.minWidth = 140; bf.labelElement.style.width = 140; }
            else if (field is BaseField<int> bi) { bi.labelElement.style.minWidth = 140; bi.labelElement.style.width = 140; }
            else if (field is BaseField<bool> bb) { bb.labelElement.style.minWidth = 140; bb.labelElement.style.width = 140; }
            else if (field is BaseField<string> bs) { bs.labelElement.style.minWidth = 140; bs.labelElement.style.width = 140; }
        }

        private void Slide(VisualElement parent, string label, float min, float max, Func<float> get, Action<float> set)
        {
            var s = new Slider(label, min, max) { showInputField = true };
            LabelWidth(s);
            s.SetValueWithoutNotify(get());
            s.RegisterValueChangedCallback(e => { set(e.newValue); Changed(); });
            _refreshers.Add(() => s.SetValueWithoutNotify(get()));
            parent.Add(s);
        }

        private void SlideInt(VisualElement parent, string label, int min, int max, Func<int> get, Action<int> set)
        {
            var s = new SliderInt(label, min, max) { showInputField = true };
            LabelWidth(s);
            s.SetValueWithoutNotify(get());
            s.RegisterValueChangedCallback(e => { set(e.newValue); Changed(); });
            _refreshers.Add(() => s.SetValueWithoutNotify(get()));
            parent.Add(s);
        }

        private void Check(VisualElement parent, string label, Func<bool> get, Action<bool> set)
        {
            var t = new Toggle(label);
            LabelWidth(t);
            t.SetValueWithoutNotify(get());
            t.RegisterValueChangedCallback(e => { set(e.newValue); Changed(); });
            _refreshers.Add(() => t.SetValueWithoutNotify(get()));
            parent.Add(t);
        }

        private void Choice(VisualElement parent, string label, string[] choices, Func<int> get, Action<int> set)
        {
            var d = new DropdownField(label, new List<string>(choices), Mathf.Clamp(get(), 0, choices.Length - 1));
            LabelWidth(d);
            d.RegisterValueChangedCallback(_ =>
            {
                if (d.index < 0) return;
                set(d.index);
                Changed();
            });
            _refreshers.Add(() =>
            {
                int i = Mathf.Clamp(get(), 0, choices.Length - 1);
                d.SetValueWithoutNotify(choices[i]);
            });
            parent.Add(d);
        }

        private void ColorField(VisualElement parent, string label, Func<Color> get, Action<Color> set)
        {
            var g = Group(parent, label, false);
            string[] ch = { "R", "G", "B" };
            for (int i = 0; i < 3; i++)
            {
                int k = i;
                Slide(g, $"{label} {ch[k]}", 0f, 1f, () => get()[k], v => { var c = get(); c[k] = v; set(c); });
            }
        }
    }
}
