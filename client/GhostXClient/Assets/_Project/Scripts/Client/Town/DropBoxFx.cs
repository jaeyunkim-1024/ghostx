using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 처치 드롭 상자 연출 — 원작 그대로 (근거 01.Rebuild/03.원작_동작_분석/03-몬스터_전투_UI.md §6-1-1).
    /// 중국판 hmzy.exe 드롭 관리자(전역 0x88f38c):
    ///  · 모델 = interface/mapIcon_N.smd (로더 0x4eaa10, N = 아이템 번호 구간표 0x4eafd0, 기본 mapIcon_8), 모델별 크기 1.5/5/0.9/3/1/2
    ///  · 상태 1 "튀어나옴" 0.75초 (0x4ec10e): 가로 = 출발→착지 직선, 높이 = 착지 높이 + 4u(1−u)×1 (꼭대기 1), 크기 0→0.4
    ///    끝나면 효과음 ui_item_04 (0x4ec252), 바닥에 놓임(크기 0.4)
    ///  · 캐릭터가 수평 0.8·수직 0.5 안이면 자동 줍기 요청 (0x4ebded·0x4ebdfd → 상태 3)
    ///  · 획득 성공(모드 2) = 상태 4 "캐릭터로 빨려 들어감" 0.75초 (0x4ebfbb): 목표 = 매 프레임 캐릭터 위치,
    ///    가로 = 시작 + (캐릭터−시작)×u², 높이 = 캐릭터 높이 + (2u−u²)×1, 크기 0.6→0.2 → 사라짐
    ///  · 남이 주움·시간 지남(모드 1) = 상태 5 제자리에서 0.75초 동안 크기 0.6→0
    /// 영상 kFnlcPcfxOk 1:47.6 출현 → 1:48.3 캐릭터 발 앞 착지(동시에 획득 말풍선) → 1:49.05 사라짐 과 맞음.
    /// 서버가 바닥 상자(S2C_DropSpawn: 출발점·착지점·착지까지 ms)를 만들고 근접 자동 줍기를 판정 → S2C_DropDespawn 으로 끝.
    /// QA-45 즉시 줍기(tuning drop.instant_pick 1 — 사용자 지정 이벤트 방식): 처치 순간 DropSpawn 과 DropDespawn(나) 이 한 번에 옴 → 받은 그 프레임에
    /// 몬스터 자리(Wait)에서 바로 Suck(drop.suck_ms 0.5초) — 가방 반영(InventoryDelta)을 기다리지 않음. 가방 가득이면 서버가 DropSpawn 을 다시 보내 바닥에 놓임(Spawn)
    /// 모델: 02.Content/00.Blender 변환 glb (한국판 00.원본모델/glb/interface 1~30, 중국판 02.중국판원본모델/glb/interface 31~46 — 블렌더 갤러리 검수본과 같은 파일).
    /// 그래픽: 프로젝트 툰 셰이더(외곽선). 바닥 높이 위 0.02 m 에 놓아 바닥과 겹치지 않게(z-fighting 금지).
    /// </summary>
    public sealed class DropBoxFx
    {
        // 튀어나옴 · 빨려 들어감 시간 = data/tuning.csv drop.pop_ms · drop.suck_ms (원작 0.75초 0x838a34 · 상태 4) — 서버 줍기 판정과 같은 값 (QA-35, Shared DropPickupRules)
        static float PopTime => TuningSec(ClientData.Data.Tuning.DropPopMs, "drop.pop_ms");
        static float SuckTime => TuningSec(ClientData.Data.Tuning.DropSuckMs, "drop.suck_ms");
        const float PopPeak = GhostX.Shared.Rules.DropPickupRules.PopPeak;   // 4u(1−u)×1
        const float ShrinkTime = 0.75f;   // 상태 5
        const float OriginalSec = 0.75f;  // 원작 값 (tuning.csv 에 값이 없을 때만 — Error 로그)
        static bool s_tuningErr;

        static float TuningSec(int ms, string key)
        {
            if (ms > 0) return ms / 1000f;
            if (!s_tuningErr) { s_tuningErr = true; Debug.LogError($"[GhostX] 드롭 상자: StreamingAssets/data/tuning.csv 에 {key} 가 없음 — 원작 0.75초로 보임. GhostX.Shared 다시 빌드(데이터 복사) 필요"); }
            return OriginalSec;
        }
        const float GroundLift = 0.02f;   // 바닥 면과 겹치지 않게 (원작 값 아님 — z-fighting 금지 규칙)
        const string ResDir = "DropModel/";

        enum Phase { Wait, Pop, Idle, Suck, Shrink }

        sealed class Box
        {
            public GameObject Go;
            public float Base;          // 모델 로더 크기 (원작 0x4eaa10)
            public Vector3 Start, Land;
            public float T, Delay;
            public Phase Phase;
        }

        readonly Transform _root;
        readonly Shader _toon;
        readonly Dictionary<long, Box> _boxes = new Dictionary<long, Box>();
        readonly List<long> _done = new List<long>();
        readonly Dictionary<int, GameObject> _prefabs = new Dictionary<int, GameObject>();

        public DropBoxFx(Transform root, Shader toon) { _root = root; _toon = toon; }

        /// <summary>
        /// 원작 아이템 번호 → mapIcon 번호(1부터)·크기. 중국판 exe 0x4eafd0 구간표·0x4eaa10 크기표를 그대로 옮김.
        /// </summary>
        public static (int Icon, float Scale) OriginalModel(long id)
        {
            int i;
            if (id >= 100010003 && id <= 100010004) i = 0;
            else if (id >= 100010005 && id <= 100010007) i = 0x17;
            else if (id >= 100010008 && id <= 100010009) i = 0x15;
            else if (id == 100010010) i = 0x13;
            else if (id == 210000001) i = 0x18;
            else if (id >= 220000209 && id <= 220000212) i = 0x1e + (int)(id - 220000209);
            else if (id >= 290000001 && id <= 290000003) i = 0x26 + (int)(id - 290000001);
            else if (id >= 100020000 && id <= 100020005) i = 1;
            else if (id >= 100020006 && id <= 100020010) i = 0x16;
            else if (id >= 100030001 && id <= 100030004) i = 0x14;
            else if (id >= 60000000 && id < 70000000) i = 2;
            else if (id >= 70000000 && id < 80000000) i = 3;
            else if (id >= 40000000 && id < 50000000) i = 4;
            else if (id >= 10000000 && id < 20000000) i = 5;
            else if (id >= 100010001 && id <= 100010002) i = 6;
            else if (id >= 20000000 && id < 30000000) i = 8;
            else if (id >= 50000000 && id < 60000000) i = 9;
            else if (id > 30000000 && id < 40000000) i = 0xa;
            else if (id > 190000000 && id < 200000000) i = 0xb;
            else if (id >= 220000000 && id < 230000000) i = 0x19;
            else if (id > 200000000 && id < 210000000) i = 0xc;
            else if (id > 170010000 && id < 170020000) i = 0xe;
            else if (id > 160000000 && id < 170000000) i = 0xf;
            else if (id > 170020000 && id < 170030000) i = 0x10;
            else if (id > 170030000 && id < 170040000) i = 0x11;
            else if (id > 170040000 && id < 170050000) i = 0x12;
            else if (id >= 90000000 && id <= 99999999) i = 0x1a;
            else if (id >= 120000001 && id <= 121000000) i = 0x1b;
            else if (id >= 121000001 && id <= 122000000) i = 0x1c;
            else if (id >= 122000001 && id <= 123000000) i = 0x1d;
            else if (id == 251000970) i = 0x2c;
            else if (id == 251000971) i = 0x2d;
            else i = 7;   // 원작 기본 (mapIcon_8)

            float s;
            if (i == 0x18) s = 1.5f;
            else if (i == 0x14 || i == 0x16 || i == 0x17 || i == 0x19 || i == 0x1a) s = 5f;
            else if (i == 0x1e) s = 0.9f;
            else if (i >= 0x13) s = 3f;
            else if (i >= 0xb) s = 1f;
            else s = 2f;
            return (i + 1, s);
        }

        /// <summary>
        /// 리메이크 아이템 번호 → 원작 번호. 요괴병기·부활의 생령 등 원작 번호를 그대로 쓰는 것은 그대로.
        /// 리메이크 전용 시험 아이템(방어구 · 장신구 · 재료 A)만 같은 종류 원작 아이템 겉모습으로.
        /// (리메이크 물약 2001 · 2002 는 2026-11-30 QA-43 결정으로 폐기 — 드롭 · 지급이 원작 삼각김밥 100010001 · 소다수 100020001 그대로라 바꿀 것 없음)
        /// </summary>
        public static long ToOriginalId(int remakeId)
        {
            switch (remakeId)
            {
                // 2026-11-29: 리메이크 전용 시험 아이템도 같은 종류 원작 아이템 겉모습 (tools/data/gen_items.py RM_LOOK 과 같게)
                case 2201: return 20013004;   // 방어구 T1 = 귀 T셔츠
                case 2202: return 20013009;   // 방어구 T2 = Y 셔츠
                case 2301: return 60110146;   // 장신구 T2 = 잡동사니 반지
                case 2901: return 170011087;  // 재료 A = 바쿠이의 티타늄바퀴
                default: return remakeId;
            }
        }

        /// <summary>
        /// 원작 처치 순간 효과음 (exe 0x4ebc95): 원작 번호 % 140,000,000 &lt; 1,000,000 → ui_item_03,
        /// 그 밖은 (% 100,000) &gt; 30,000 → ui_item_05, 아니면 ui_item_04
        /// </summary>
        public static string SpawnSound(long origId)
        {
            long r = origId % 140000000;
            if (r < 1000000) return "ui_item_03";
            return r % 100000 > 30000 ? "ui_item_05" : "ui_item_04";
        }

        /// <summary>서버 바닥 상자 — 착지까지 남았으면 몬스터 자리에서 튀어나오고, 이미 바닥이면 바로 놓음</summary>
        public void Spawn(GhostX.Shared.Net.DropInfo d, float groundY)
        {
            if (_boxes.TryGetValue(d.DropId, out var old))
            {
                // 서버 줍기 DB 실패로 다시 온 상자 (QA-35 — 날아가던 중이면 지우고 바닥에 다시 놓음). 그 밖엔 이미 있음
                if (old.Phase != Phase.Suck && old.Phase != Phase.Shrink) return;
                if (old.Go != null) Object.Destroy(old.Go);
                _boxes.Remove(d.DropId);
            }
            var orig = ToOriginalId(d.ItemId);
            var (icon, scale) = OriginalModel(orig);
            var prefab = Prefab(icon);
            if (prefab == null) return;
            var go = Object.Instantiate(prefab, _root, false);
            go.name = $"드롭 상자 {d.DropId} 아이템 {d.ItemId} (mapIcon_{icon})";
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
            if (_toon != null) GhostX.Client.View.CharacterView.ToToon(go, _toon);
            UseUpscaled(go, icon);
            var land =new Vector3(d.X, groundY + GroundLift, d.Z);
            var b = new Box { Go = go, Base = scale, Start = new Vector3(d.FromX, groundY + GroundLift, d.FromZ), Land = land };
            if (d.LandMsLeft > 0)
            {
                // 서버 착지 시각에 맞춤: 지연(원작 거리/2 초) 뒤 0.75초 튀어나옴. 이미 튀어나오는 중이면 그만큼 앞에서 시작 (늦게 받은 상자)
                float left = d.LandMsLeft / 1000f;
                b.Delay = Mathf.Max(0f, left - PopTime);
                b.T = Mathf.Max(0f, PopTime - left);
                b.Phase = Phase.Wait;
                go.transform.localScale = Vector3.zero;
                go.transform.position = b.Start;
                GhostX.Client.Audio.GxAudio.Play(SpawnSound(orig));
            }
            else
            {
                b.Phase = Phase.Idle;
                go.transform.position = land;
                go.transform.localScale = Vector3.one * scale;
            }
            _boxes[d.DropId] = b;
        }

        /// <summary>서버가 상자를 치움 — mine = 내가 주움(빨려 들어감), 아니면 제자리에서 작아짐</summary>
        public void Despawn(long dropId, bool mine)
        {
            if (!_boxes.TryGetValue(dropId, out var b)) return;
            if (b.Go == null) return;
            // 원작: 튀어나오는 중(상태 1~3)에 주워지면 그 자리(공중)에서 바로 빨려 들어감 (QA-35 — 서버가 착지 전에도 주움).
            // 아직 안 나온 상자(지연 중)는 몬스터 자리에서, 남이 주운 상자는 착지점에서 작아짐
            if (b.Phase == Phase.Wait) b.Go.transform.position = mine ? b.Start : b.Land;
            else if (b.Phase == Phase.Pop && !mine) b.Go.transform.position = b.Land;
            b.Start = b.Go.transform.position;
            b.T = 0f;
            b.Phase = mine ? Phase.Suck : Phase.Shrink;
        }

        readonly Dictionary<string, Texture2D> _hd = new Dictionary<string, Texture2D>();

        /// <summary>
        /// 원본 저해상도 텍스처 → 업스케일판 (02.Content/00.Blender/03.업스케일/<판>/interface, Real-ESRGAN x4plus-anime ×4·최대 1024 —
        /// upscale_all.py 와 같은 규칙. 반입본 Resources/DropModel/tex/&lt;소문자 이름&gt;.png). 없으면 Error 로그 (원본으로 몰래 대체 금지 규칙)
        /// </summary>
        void UseUpscaled(GameObject go, int icon)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || !m.HasProperty("_BaseMap")) continue;
                    var cur = m.GetTexture("_BaseMap");
                    if (cur == null) continue;
                    var key = cur.name.ToLowerInvariant();
                    if (key.EndsWith(".png")) key = key.Substring(0, key.Length - 4);
                    if (!_hd.TryGetValue(key, out var hd))
                    {
                        hd = Resources.Load<Texture2D>(ResDir + "tex/" + key);
                        if (hd == null && !(cur is Texture2D t2 && t2.width >= 512))
                            Debug.LogError($"[GhostX] 드롭 상자 업스케일 텍스처 없음: Resources/{ResDir}tex/{key} (mapIcon_{icon}) — 원본 저해상도가 보임. 03.업스케일 결과 반입 필요");
                        _hd[key] = hd;
                    }
                    if (hd != null && cur != hd) m.SetTexture("_BaseMap", hd);
                }
        }

        GameObject Prefab(int icon)
        {
            if (_prefabs.TryGetValue(icon, out var p)) return p;
            p = Resources.Load<GameObject>(ResDir + "mapicon_" + icon);
            if (p == null) Debug.LogError($"[GhostX] 드롭 상자 모델 없음: Resources/{ResDir}mapicon_{icon} (02.Content/00.Blender 변환 glb 반입 필요) — 이 상자는 화면에 안 보임 (줍기는 서버가 그대로 처리)");
            _prefabs[icon] = p;
            return p;
        }

        public void Tick(Transform player)
        {
            float dt = Time.deltaTime;
            _done.Clear();
            foreach (var kv in _boxes)
            {
                var b = kv.Value;
                if (b.Go == null) { _done.Add(kv.Key); continue; }
                switch (b.Phase)
                {
                    case Phase.Wait:
                        b.Delay -= dt;
                        if (b.Delay <= 0f) b.Phase = Phase.Pop;   // T = 튀어나옴 시작 위치 (Spawn 에서 정함, 보통 0)
                        break;

                    case Phase.Pop:
                    {
                        b.T += dt;
                        float u = Mathf.Clamp01(b.T / PopTime);
                        var p = Vector3.Lerp(b.Start, b.Land, u);
                        p.y = b.Land.y + 4f * u * (1f - u) * PopPeak;
                        b.Go.transform.position = p;
                        // 원작 크기 0.4−0.4(1−u)² (끝 = 0.4 = 바닥에 놓인 크기). 0.4 를 모델 원래 크기 1 로 봄
                        b.Go.transform.localScale = Vector3.one * b.Base * (1f - (1f - u) * (1f - u));
                        if (b.T >= PopTime)
                        {
                            b.Go.transform.position = b.Land;
                            b.Go.transform.localScale = Vector3.one * b.Base;
                            GhostX.Client.Audio.GxAudio.Play("ui_item_04");   // 착지 (exe 0x4ec252, 04/05 고르는 값 미확인 → 04)
                            b.Phase = Phase.Idle;
                        }
                        break;
                    }

                    case Phase.Suck:
                    {
                        b.T += dt;
                        float u = Mathf.Clamp01(b.T / SuckTime);
                        var target = player != null ? player.position : b.Start;
                        var p = b.Start + (target - b.Start) * (u * u);
                        p.y = (player != null ? target.y : b.Start.y) + (2f * u - u * u) * 1f + GroundLift;
                        b.Go.transform.position = p;
                        // 원작 0.2+0.4(1−u)² (시작 0.6 → 끝 0.2), 0.4 = 1 기준
                        b.Go.transform.localScale = Vector3.one * b.Base * ((0.2f + 0.4f * (1f - u) * (1f - u)) / 0.4f);
                        if (b.T >= SuckTime) _done.Add(kv.Key);
                        break;
                    }

                    case Phase.Shrink:
                    {
                        b.T += dt;
                        float u = Mathf.Clamp01(b.T / ShrinkTime);
                        // 원작 0.6(1−u)², 0.4 = 1 기준
                        b.Go.transform.localScale = Vector3.one * b.Base * (0.6f * (1f - u) * (1f - u) / 0.4f);
                        if (b.T >= ShrinkTime) _done.Add(kv.Key);
                        break;
                    }
                }
            }
            foreach (var id in _done)
            {
                if (_boxes.TryGetValue(id, out var b) && b.Go != null) Object.Destroy(b.Go);
                _boxes.Remove(id);
            }
        }

        public void Clear()
        {
            foreach (var b in _boxes.Values) if (b.Go != null) Object.Destroy(b.Go);
            _boxes.Clear();
        }
    }
}
