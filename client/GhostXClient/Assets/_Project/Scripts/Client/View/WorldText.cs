using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>
    /// 월드 공간 글자 — 깊이 판정이 있어 앞에 있는 캐릭터·벽에 가려진다.
    /// 원작 출구 이름은 문 앞 3D 글자 (영상 krgsaUzze2w 0:31: 캐릭터가 "루나연구소" 앞을 가림 — 확인).
    /// 예전에는 화면 UI 층(UI Toolkit)에 그려 캐릭터 앞을 뚫고 보였음 (사용자 지적 2026-11-26).
    /// - 글꼴: 프로젝트 Pretendard (Resources/GhostXFonts — UiKit 과 같은 파일). 없으면 Console Error 로 알리고 글자 없음 (다른 글꼴로 몰래 대체하지 않음)
    /// - 방향: 카메라를 향해 세로로 선 빌보드 (좌우만 돔). 원작 영상에서 늘 정면으로 보임 — 고정 방향인지 빌보드인지는 추정
    /// - 셰이더 GhostX/WorldText (Rendering/Shaders/Resources/GX_WorldText.shader): Transparent, ZWrite Off, ZTest LEqual
    /// - 외곽선: 검은 사본 8장을 글자 뒤 3mm 에 두고 renderQueue 2999 로 먼저 그림 (본문 3000) — 같은 평면 겹침 없음 (z-fighting 금지 규칙)
    /// </summary>
    public sealed class WorldText : MonoBehaviour
    {
        public const string ShaderResource = "GX_WorldText";
        // 게임 전체 글꼴 = 도현체 (사용자 결정 2026-11-26). 굵기가 하나라 Regular·Bold 같은 파일
        public const string FontRegular = GhostX.Client.UI.UiKit.MainFont;
        public const string FontBold = GhostX.Client.UI.UiKit.MainFont;

        /// <summary>TextMesh 글꼴 크기 (아틀라스 해상도 — 크면 가까이서도 선명)</summary>
        const int AtlasFontSize = 64;
        /// <summary>외곽선 두께 (글자 높이 대비)</summary>
        const float OutlineRatio = 0.06f;
        /// <summary>외곽선 사본을 글자 뒤로 미는 거리 (m) — 본문과 같은 평면 금지</summary>
        const float OutlineBack = 0.003f;

        static Shader s_shader;
        static bool s_shaderTried;
        static readonly Dictionary<string, Font> s_fonts = new Dictionary<string, Font>();
        static bool s_fontErrorLogged;

        float _height;
        bool _calibrated;
        TextMesh _main;
        MeshRenderer _mainR;
        readonly List<TextMesh> _outline = new List<TextMesh>();
        readonly List<Material> _mats = new List<Material>();
        Font _font;

        /// <summary>
        /// parent 아래 localPos 에 글자를 만든다. height = 글자 줄 높이(m). 글꼴·셰이더가 없으면 Console Error 후 null
        /// </summary>
        public static WorldText Create(Transform parent, Vector3 localPos, string text, Color color, float height, bool bold, Color outline)
        {
            var font = LoadFont(bold ? FontBold : FontRegular);
            var shader = LoadShader();
            if (font == null || shader == null) return null;

            var go = new GameObject("WorldText " + text);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var wt = go.AddComponent<WorldText>();
            wt.Build(font, shader, text, color, height, outline);
            return wt;
        }

        static Font LoadFont(string path)
        {
            if (s_fonts.TryGetValue(path, out var f) && f != null) return f;
            f = Resources.Load<Font>(path);
            if (f == null)
            {
                if (!s_fontErrorLogged)
                {
                    s_fontErrorLogged = true;
                    Debug.LogError($"[GhostX] 월드 글자 글꼴 없음: Resources/{path} (Assets/_Project/Fonts/Resources/GhostXFonts/*.otf) → 포털 이름이 안 그려짐");
                }
                return null;
            }
            s_fonts[path] = f;
            return f;
        }

        static Shader LoadShader()
        {
            if (s_shaderTried) return s_shader;
            s_shaderTried = true;
            s_shader = Resources.Load<Shader>(ShaderResource);
            if (s_shader == null) s_shader = Shader.Find("GhostX/WorldText");
            if (s_shader == null || !s_shader.isSupported)
            {
                Debug.LogError($"[GhostX] 월드 글자 셰이더 GhostX/WorldText 없음 또는 지원 안 됨 (Rendering/Shaders/Resources/{ShaderResource}.shader) → 포털 이름이 안 그려짐");
                s_shader = null;
            }
            return s_shader;
        }

        void Build(Font font, Shader shader, string text, Color color, float height, Color outline)
        {
            _font = font;
            _height = height;
            float thick = height * OutlineRatio;
            // 외곽선 사본 8장 (먼저 그림)
            for (int i = 0; i < 8; i++)
            {
                float ang = i * Mathf.PI / 4f;
                var off = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f) * thick;
                var tm = MakeText("outline", text, outline, off + new Vector3(0f, 0f, OutlineBack), shader, 2999);
                _outline.Add(tm);
            }
            _main = MakeText("main", text, color, Vector3.zero, shader, 3000);
            _mainR = _main.GetComponent<MeshRenderer>();
            // 첫 크기 추정: TextMesh 줄 높이 ≈ fontSize × characterSize × 0.1 (LateUpdate 에서 실제 메시 높이로 한 번 보정)
            transform.localScale = Vector3.one * (height / (AtlasFontSize * 0.1f));
            Font.textureRebuilt += OnAtlasRebuilt;
        }

        TextMesh MakeText(string name, string text, Color color, Vector3 localPos, Shader shader, int queue)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;   // 크기 1 기준 — 부모 크기로 같이 늘어남 (아래 Calibrate 에서 오프셋을 다시 맞춤)
            var tm = go.AddComponent<TextMesh>();
            tm.font = _font;
            tm.fontSize = AtlasFontSize;
            tm.characterSize = 1f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.richText = false;
            tm.text = text;
            tm.color = color.linear;   // Linear 프로젝트: 정점색은 변환되지 않으므로 직접 선형으로
            var r = go.GetComponent<MeshRenderer>();
            var m = new Material(shader) { name = "WorldText " + name, renderQueue = queue };
            m.mainTexture = _font.material != null ? _font.material.mainTexture : null;
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            WorldDrawOrder.Apply(r, WorldDrawOrder.Marker);   // 맵 판 위. 외곽선(큐 2999) → 본문(3000) 순서는 같은 정렬 값 안에서 큐로 유지
            _mats.Add(m);
            return tm;
        }

        void OnAtlasRebuilt(Font f)
        {
            if (f != _font) return;
            var tex = _font.material != null ? _font.material.mainTexture : null;
            foreach (var m in _mats) if (m != null) m.mainTexture = tex;
        }

        void LateUpdate()
        {
            var cam = Camera.main;
            if (cam != null)
            {
                // 빌보드: 세로로 선 채 카메라 쪽을 봄 (글자 앞면 = 로컬 −Z 쪽이 카메라)
                var d = transform.position - cam.transform.position;
                d.y = 0f;
                if (d.sqrMagnitude > 1e-6f) transform.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
            }
            if (!_calibrated) Calibrate();
        }

        /// <summary>실제 메시 높이로 크기를 한 번 보정해 글자 줄 높이 = _height(m) 가 되게. 외곽선 두께·뒤로 민 거리도 m 단위로 다시 맞춤</summary>
        void Calibrate()
        {
            if (_mainR == null) return;
            float worldH = _mainR.bounds.size.y;
            if (worldH < 1e-5f) return;   // 아직 메시가 안 만들어짐 → 다음 프레임
            float s = transform.lossyScale.y;
            if (s < 1e-6f) return;
            float unscaled = worldH / s;
            float k = _height / unscaled;
            transform.localScale = Vector3.one * k;
            float thick = _height * OutlineRatio / k;
            float back = OutlineBack / k;
            for (int i = 0; i < _outline.Count; i++)
            {
                float ang = i * Mathf.PI / 4f;
                _outline[i].transform.localPosition = new Vector3(Mathf.Cos(ang) * thick, Mathf.Sin(ang) * thick, back);
            }
            _calibrated = true;
        }

        public void SetText(string text)
        {
            if (_main != null) _main.text = text;
            foreach (var o in _outline) if (o != null) o.text = text;
            _calibrated = false;
        }

        void OnDestroy()
        {
            Font.textureRebuilt -= OnAtlasRebuilt;
            foreach (var m in _mats) if (m != null) Destroy(m);
        }
    }
}
