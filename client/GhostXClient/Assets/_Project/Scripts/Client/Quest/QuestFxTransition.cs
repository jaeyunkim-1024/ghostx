using System.Collections;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.Quest
{
    /// <summary>
    /// 원작 화면 전환 "playtrans" (중국판 hmzy.exe — 27-이벤트장면_트리거_연출.md §1-3 · §2-2).
    /// - trigger_cfg success eff "playtrans<번호>" → 메시지 0x422(번호) (0x53fa07~0x53fa5b) → 0x5ef200(번호).
    ///   장면 EFT "[playtrans]" → 0x5ef200(그 줄의 actor 번호) (0x4f5025~0x4f5052).
    /// - 0x5ef200: 지금 3D 장면을 렌더 타깃에 한 번 그려 잡고(HUD 는 안 들어감) 0x612dd0(번호) 로 전환 물체를 만듦. 진짜 화면은 그 뒤에서 계속 그려짐.
    /// - 번호 0~23 (점프 표 0x6133a4). 데이터가 쓰는 번호만 풀어 구현:
    ///   · 4 = 기본 전환(0x609840) 모드 14, 1.0초 (0x613157): 잡은 화면 한 장이 가운데에서 오른쪽 아래로 화면 크기만큼 날아가며
    ///     크기 (T−t)/T 로 줄어듦 (중심 = W/2 + W·t/T, H/2 + H·t/T — 0x609ca9~0x609d2c). es49.
    ///   · 18 = 격자 전환(0x612a20, vtable 0x8426a0), 0.8초 (0x61324a): 잡은 화면을 10×10 칸 격자로 (0x60a698), 매 프레임 꼭짓점마다
    ///     x += (rand()%100 − 50)·(T − t) + (중심 − x)·0.4·t/T (0x60aa00~0x60ab1d, y 도 같음) → 흔들리며 가운데로 빨려 들어감. 퀘스트 548.
    ///   그 밖 번호는 Error (원작 클래스 미해석).
    /// 리메이크: 잡기 = 주 카메라를 한 프레임 RenderTexture 로 (HUD 제외 — 원작과 같음), 그리기 = HUD 맨 위 UI Toolkit 메시.
    /// 격자 흔들림은 원작이 프레임마다라 1/60초 고정 걸음으로 (원작 프레임 수 미확인 — 추정), 흔들림 px 는 1024×768 기준을 화면 높이 비율로.
    /// </summary>
    public sealed class QuestFxTransition : MonoBehaviour
    {
        const int Grid = 10;                // 0x60a698 mov eax, 0xa → 칸 수 (+0x3c · +0x40)
        const float BaseH = 768f;

        VisualElement _root, _el;
        RenderTexture _rt;
        int _type;
        float _t, _dur, _acc;
        Vector2[] _v;                       // 격자 꼭짓점 (원작 화면 px 기준 — 화면 크기)
        float _w, _h;

        public static bool Supported(int type) => type == 4 || type == 18;

        public static void Play(int type, Camera cam, VisualElement uiRoot, string who)
        {
            if (!Supported(type)) { Debug.LogError($"[GhostX] {who}: 원작 화면 전환 playtrans {type} 은 원작 클래스를 아직 안 풀어 못 그림 (풀린 것: 4 · 18)"); return; }
            if (cam == null) cam = Camera.main;
            if (cam == null || uiRoot == null) { Debug.LogError($"[GhostX] {who}: 화면 전환 {type} — 카메라나 HUD 가 없음"); return; }
            var go = new GameObject($"화면 전환 playtrans {type}");
            var t = go.AddComponent<QuestFxTransition>();
            t._type = type;
            t._root = uiRoot;
            t.StartCoroutine(t.Run(cam));
        }

        IEnumerator Run(Camera main)
        {
            // 3D 장면만 한 번 잡기 (원작 0x5ef200: 렌더 타깃 바꿔 장면 그리기 → 되돌림)
            int w = Mathf.Max(64, Screen.width), h = Mathf.Max(64, Screen.height);
            _rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { name = "playtrans 잡은 화면" };
            var capGo = new GameObject("playtrans 잡기 카메라");
            var cap = capGo.AddComponent<Camera>();
            cap.CopyFrom(main);
            cap.targetTexture = _rt;
            cap.depth = main.depth - 1;
            capGo.transform.SetPositionAndRotation(main.transform.position, main.transform.rotation);
            yield return new WaitForEndOfFrame();
            Destroy(capGo);

            _w = w; _h = h;
            _dur = _type == 18 ? 0.8f : 1.0f;
            if (_type == 18)
            {
                _v = new Vector2[(Grid + 1) * (Grid + 1)];
                for (int r = 0; r <= Grid; r++)
                    for (int c = 0; c <= Grid; c++) _v[r * (Grid + 1) + c] = new Vector2(_w * c / Grid, _h * r / Grid);
            }
            _el = new VisualElement { name = "playtrans", pickingMode = PickingMode.Ignore };
            _el.style.position = Position.Absolute;
            _el.style.left = 0; _el.style.top = 0; _el.style.right = 0; _el.style.bottom = 0;
            _el.generateVisualContent += Draw;
            _root.Add(_el);
            _el.BringToFront();
        }

        void Update()
        {
            if (_el == null) return;
            float dt = Time.deltaTime;
            _t += dt;
            if (_type == 18)
            {
                // 원작은 프레임마다 한 번 → 1/60초 걸음으로 (추정)
                _acc += dt;
                float jitterScale = _h / BaseH;
                while (_acc >= 1f / 60f)
                {
                    _acc -= 1f / 60f;
                    float t = Mathf.Min(_t, _dur);
                    var center = new Vector2(_w * 0.5f, _h * 0.5f);
                    for (int i = 0; i < _v.Length; i++)
                    {
                        var p = _v[i];
                        float jx = (Random.Range(0, 100) - 50) * (_dur - t) * jitterScale;
                        float jy = (Random.Range(0, 100) - 50) * (_dur - t) * jitterScale;
                        _v[i] = new Vector2(jx + p.x + (center.x - p.x) * t * 0.4f / _dur, jy + p.y + (center.y - p.y) * t * 0.4f / _dur);
                    }
                }
            }
            _el.MarkDirtyRepaint();
            if (_t >= _dur) Finish();
        }

        void Draw(MeshGenerationContext mgc)
        {
            if (_rt == null) return;
            var rect = _el.contentRect;
            if (rect.width <= 0 || rect.height <= 0) return;
            float sx = rect.width / _w, sy = rect.height / _h;
            if (_type == 4)
            {
                // 모드 14: 중심 (W/2 + W·t/T, H/2 + H·t/T), 크기 W·(T−t)/T × H·(T−t)/T
                float u = Mathf.Clamp01(_t / _dur);
                float cx = _w * 0.5f + _w * u, cy = _h * 0.5f + _h * u;
                float hw = _w * (1f - u) * 0.5f, hh = _h * (1f - u) * 0.5f;
                var mwd = mgc.Allocate(4, 6, _rt);
                Vtx(mwd, (cx - hw) * sx, (cy - hh) * sy, 0f, 1f);
                Vtx(mwd, (cx + hw) * sx, (cy - hh) * sy, 1f, 1f);
                Vtx(mwd, (cx + hw) * sx, (cy + hh) * sy, 1f, 0f);
                Vtx(mwd, (cx - hw) * sx, (cy + hh) * sy, 0f, 0f);
                mwd.SetAllIndices(new ushort[] { 0, 1, 2, 0, 2, 3 });
                return;
            }
            int n = Grid + 1;
            var m = mgc.Allocate(n * n, Grid * Grid * 6, _rt);
            for (int r = 0; r < n; r++)
                for (int c = 0; c < n; c++)
                {
                    var p = _v[r * n + c];
                    Vtx(m, p.x * sx, p.y * sy, (float)c / Grid, 1f - (float)r / Grid);   // 잡은 그림은 아래가 v 0
                }
            var idx = new ushort[Grid * Grid * 6];
            int k = 0;
            for (int r = 0; r < Grid; r++)
                for (int c = 0; c < Grid; c++)
                {
                    ushort a = (ushort)(r * n + c), b = (ushort)(a + 1), d = (ushort)(a + n), e = (ushort)(d + 1);
                    idx[k++] = a; idx[k++] = b; idx[k++] = e; idx[k++] = a; idx[k++] = e; idx[k++] = d;
                }
            m.SetAllIndices(idx);
        }

        static void Vtx(MeshWriteData m, float x, float y, float u, float v)
        {
            // UV 는 렌더러가 알아서 아틀라스 칸으로 바꿈 (Unity 6 — uvRegion 안 씀)
            m.SetNextVertex(new Vertex { position = new Vector3(x, y, Vertex.nearZ), tint = Color.white, uv = new Vector2(u, v) });
        }

        void Finish()
        {
            if (_el != null) { _el.generateVisualContent -= Draw; _el.RemoveFromHierarchy(); _el = null; }
            if (_rt != null) { _rt.Release(); Destroy(_rt); _rt = null; }
            Destroy(gameObject);
        }

        void OnDestroy()
        {
            if (_el != null) _el.RemoveFromHierarchy();
            if (_rt != null) { _rt.Release(); Destroy(_rt); }
        }
    }
}
