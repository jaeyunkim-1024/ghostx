using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 원작 보스 정보 bossinfo.xml (ID_PARTITION_BOSSINFO 4260) — 23-원작_UI_창.md §1-1 (중국판 exe 0x73ab00 · 0x73ad70 · 0x73a5d1 · 0x73b25c).
    /// - 자리: 원작 = 오른위 + (−441, 0), 바탕 BACK(yogeect_02 0,0 434×127).
    ///   **사용자 지정 2026-12-02: 화면 위 가운데** (오른위라 잘 안 보임) — 기준점 1(위 가운데) · BACK 폭 434 의 가운데가 화면 가운데(x −217),
    ///   BACK 위 끝 = 화면 위에서 TopPx (위 가운데 대상 창 · 원작 sysmsg 칸 아래). 이 창이 떠 있는 동안 아이템 획득 · 맵 이동 알림은 그 아래로 (TownHud.TopCenterReserve)
    /// - 뜨는 때: 내가 때린 보스 몬스터(monsters.csv boss = 원작 list_mob boss=1)의 HP 가 바뀔 때마다 갱신, 타이머 7초 (exe 0x73ad9d)
    /// - 닫힘: 마지막 갱신 7초 뒤, 현재 HP 0 이면 바로 (exe 0x73b25c · 0x73adc3)
    /// - HP 막대 줄 수: 최대 HP ≥ 60000 → 3줄, ≥ 30000 → 2줄, 그 밖 1줄(HP3·SLOW3 만). 막대 하나가 최대 HP 의 1/n, 위 줄(HP1)부터 깎임 (exe 0x73ad97~0x73adbd)
    /// - SLOW = HP 를 천천히 따라 내려가는 잔상 (원작 값 0.0002, 단위 못 찾음 → 초당 막대 20% 로 둠, 추정)
    /// - 이름: "%s[blue] (Lv%d)[/blue]" 14pt 빨강 오른쪽 정렬 (exe 0x73aea0)
    /// - 초상: list_mob png "열 행" → bossPic.png 117px 칸 (bosspic.txt = 원작 번호 → 칸, import_hud_assets.py). 행 ≥ 8 은 bossPic2(반입 안 함) → Error
    /// - DANGER: 현재 HP &lt; 최대 × 10% 일 때 알파 0→1→0, 1초 주기 (exe 0x73a5d1 · 0x73a4d0)
    /// - WARNING: 켜는 조건 못 찾음 → 숨김
    /// - HP 숫자 「현재 / 최대」: **사용자 요청 리메이크 개선 2026-12-03** — 원작 bossinfo.xml 에 HP 숫자 칸 없음(요소 = BACK · WARNING · PRO_HP1~3 · PRO_SLOW1~3 · TXT_NAME · SPR_PIC · SPR_DANGER).
    ///   이름 줄과 같은 줄(원작 TXT_NAME y 38~54) 왼쪽 끝 — 왼쪽 끝 = HP 막대 왼쪽 끝 x 3, 왼쪽 정렬. 이름 줄은 원작 자리 그대로(x 164~304 오른쪽 정렬).
    ///   글자 크기 · 글꼴 · 굵기 · 외곽선 = 이름 줄과 같음(같은 창 Root 상속 + 이름 칸 인라인 값 복사), 색 = 머리 위 플레이어 이름 색 NamePlate.PlayerNameColor.
    ///   형식 = 내 HP 표시(OriginalHud ID_USERBAR_TXT_HP)와 같이 쉼표 없는 "{현재} / {최대}"
    /// </summary>
    public sealed class MapUiBossInfo
    {
        public const float HoldSeconds = 7f;
        public const float SlowPerSecond = 0.2f;   // 추정 (원작 0.0002 단위 못 찾음)
        const int PicCell = 117;
        /// <summary>
        /// 위 가운데로 옮긴 BACK 위 끝(화면 px — 패널은 ConstantPixelSize 라 화면 px = UI px).
        /// 위 가운데 대상 창(TownHud.BuildTargetFrame: 위 10 · 이름 + HP 막대 + [파티 초대] 단추 ≈ 72) 아래 8 = 90.
        /// 원작 sysmsg 칸(위 5 · 14px × 4줄 = 61)도 이 위. 둘 다 화면 px 고정이라 해상도와 무관한 고정값
        /// </summary>
        public const float TopPx = 90f;
        /// <summary>BACK 가로 가운데 (원작 px) — WARNING(272~472)은 켜는 조건이 없어 늘 숨김 · DANGER(294~449)는 초상 위 덧그림이라 보이는 판 = BACK 0~434 기준</summary>
        const float CenterX = -434f * 0.5f;
        /// <summary>BACK 위 끝 · 보이는 요소 아래 끝 (원작 px, partition 원점 기준 — BACK 4~131 · DANGER −12~143)</summary>
        const float BackTop = 4f, VisibleBottom = 143f;
        float _scale = 1f;
        /// <summary>HP 숫자 칸 (원작 px) — 왼쪽 끝 = HP 막대 왼쪽 끝 3, 세로 = 이름 줄 TXT_NAME 38~54, 오른쪽 끝 = 이름 칸 왼쪽 164 (겹침 없음)</summary>
        const float HpNumLeft = 3f, HpNumTop = 38f, HpNumRight = 164f, HpNumH = 16f;
        Label _hpNum;

        readonly VisualElement _root;
        readonly OriginalPanel _p;
        float _timer, _hpFrac, _slowFrac, _dangerT;
        int _rows = 1, _monsterId;
        bool _visible;

        static Dictionary<int, (int Col, int Row)> s_pics;

        public bool Visible => _visible;

        /// <summary>떠 있을 때 이 창 아래 끝(화면 px), 숨었으면 0 — 위 가운데 알림이 이 아래로 비켜남</summary>
        public float BottomPx => _visible && _p.Loaded ? TopPx + (VisibleBottom - BackTop) * _scale : 0f;

        public MapUiBossInfo(VisualElement root)
        {
            _root = root;
            _p = new OriginalPanel(root, "bossinfo.xml", new[] { "ID_BOSSINFO_WARNING" });
            _p.Root.style.display = DisplayStyle.None;
            if (!_p.Loaded) { Debug.LogError("[GhostX] 보스 정보 창(bossinfo.xml)을 만들지 못함 → python -I tools/ui/import_hud_assets.py"); return; }
            _p.Show("ID_BOSSINFO_SPR_DANGER", false);   // HP < 10% 일 때만 (Tick)
            var name = _p.Get<Label>("ID_BOSSINFO_TXT_NAME");
            if (name != null) name.enableRichText = true;
            // HP 숫자 (사용자 요청 리메이크 개선 2026-12-03 — 원작 칸 없음). 창 Root 안이라 창과 함께 보이고 숨음
            _hpNum = new Label { name = "GX_BOSSINFO_TXT_HPNUM", pickingMode = PickingMode.Ignore, enableRichText = false };
            _hpNum.style.position = Position.Absolute;
            _hpNum.style.left = HpNumLeft; _hpNum.style.top = HpNumTop;
            _hpNum.style.width = HpNumRight - HpNumLeft; _hpNum.style.height = HpNumH;
            _hpNum.style.unityTextAlign = TextAnchor.MiddleLeft;
            _hpNum.style.whiteSpace = WhiteSpace.NoWrap;
            _hpNum.style.overflow = Overflow.Visible;
            _hpNum.style.marginLeft = _hpNum.style.marginRight = _hpNum.style.marginTop = _hpNum.style.marginBottom = 0;
            _hpNum.style.paddingLeft = _hpNum.style.paddingRight = _hpNum.style.paddingTop = _hpNum.style.paddingBottom = 0;
            if (name != null)
            {
                // 이름 줄과 같은 글자 (크기 14 · 글꼴 · 굵기 · 외곽선 · 그림자 — 이름 칸에 인라인으로 정한 값만 복사, 나머지는 같은 Root 상속)
                _hpNum.style.fontSize = name.style.fontSize;
                _hpNum.style.unityFontDefinition = name.style.unityFontDefinition;
                _hpNum.style.unityFontStyleAndWeight = name.style.unityFontStyleAndWeight;
                _hpNum.style.unityTextOutlineColor = name.style.unityTextOutlineColor;
                _hpNum.style.unityTextOutlineWidth = name.style.unityTextOutlineWidth;
                _hpNum.style.textShadow = name.style.textShadow;
            }
            else Debug.LogError("[GhostX] 보스 창 이름 칸(ID_BOSSINFO_TXT_NAME)이 없음 — HP 숫자 글자 크기를 맞출 기준이 없음");
            _hpNum.style.color = NamePlate.PlayerNameColor;
            _p.Root.Add(_hpNum);
            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
            Relayout();
        }

        /// <summary>내 타격으로 보스 HP 가 바뀜 (원작 0x73ad70 갱신 — 표시 여부 = 때린 사람이 나)</summary>
        public void OnMyHit(int monsterId, string name, int level, int hp, int maxHp)
        {
            if (!_p.Loaded || maxHp <= 0) return;
            if (hp <= 0) { Hide(); return; }   // 원작: 현재 HP 0 이면 바로 숨김
            if (!_visible || monsterId != _monsterId)
            {
                _monsterId = monsterId;
                _rows = maxHp >= 60000 ? 3 : maxHp >= 30000 ? 2 : 1;
                for (int i = 1; i <= 3; i++)
                {
                    bool on = i > 3 - _rows;   // 1줄 = HP3 · SLOW3 만, 2줄 = 2·3, 3줄 = 1·2·3
                    _p.Show($"ID_BOSSINFO_PRO_HP{i}", on);
                    _p.Show($"ID_BOSSINFO_PRO_SLOW{i}", on);
                }
                _p.SetText("ID_BOSSINFO_TXT_NAME", $"{Escape(name)}<color=#{ColorUtility.ToHtmlStringRGB(Blue)}> (Lv{level})</color>");
                _p.SetSprite("ID_BOSSINFO_SPR_PIC", Portrait(monsterId));
                _slowFrac = hp / (float)maxHp;
            }
            _hpFrac = Mathf.Clamp01(hp / (float)maxHp);
            if (_hpNum != null) _hpNum.text = $"{hp} / {maxHp}";   // 내 HP 표시와 같은 형식 (쉼표 없음)
            if (_slowFrac < _hpFrac) _slowFrac = _hpFrac;
            _timer = HoldSeconds;
            if (!_visible)
            {
                _visible = true;
                _p.Root.style.display = DisplayStyle.Flex;
                Relayout();
            }
            Apply();
        }

        /// <summary>원작 [blue] 글자 색 (LootFx 의 [blue] 와 같은 색)</summary>
        static readonly Color Blue = new Color(0.33f, 0.86f, 0.84f);

        static string Escape(string s) => (s ?? "").Replace("<", "‹").Replace(">", "›");

        public void Hide()
        {
            _visible = false;
            _monsterId = 0;
            if (_p.Loaded) _p.Root.style.display = DisplayStyle.None;
        }

        public void Tick(float dt)
        {
            if (!_visible) return;
            _timer -= dt;
            if (_timer <= 0f) { Hide(); return; }
            if (_slowFrac > _hpFrac) _slowFrac = Mathf.Max(_hpFrac, _slowFrac - SlowPerSecond * dt);
            // DANGER: HP < 10% 동안 알파 0→1→0 (1초 주기)
            bool danger = _hpFrac < 0.1f;
            var d = _p.Get("ID_BOSSINFO_SPR_DANGER");
            if (d != null)
            {
                d.style.display = danger ? DisplayStyle.Flex : DisplayStyle.None;
                if (danger) { _dangerT = (_dangerT + dt) % 1f; d.style.opacity = 1f - Mathf.Abs(_dangerT * 2f - 1f); }
            }
            Apply();
        }

        void Apply()
        {
            // 막대 i (아래 HP3 = 첫 1/n 부터 위로) 채움 = clamp01(비율 × n − 단계)
            for (int k = 0; k < _rows; k++)
            {
                int id = 3 - k;
                _p.SetBar($"ID_BOSSINFO_PRO_HP{id}", Mathf.Clamp01(_hpFrac * _rows - k));
                _p.SetBar($"ID_BOSSINFO_PRO_SLOW{id}", Mathf.Clamp01(_slowFrac * _rows - k));
            }
        }

        static Sprite Portrait(int monsterId)
        {
            if (!ClientData.Data.Monsters.TryGetValue(monsterId, out var def)) return null;
            if (s_pics == null)
            {
                s_pics = new Dictionary<int, (int, int)>();
                var ta = Resources.Load<TextAsset>("GhostXOriginalUI/hud/bosspic");
                if (ta == null) Debug.LogError("[GhostX] 보스 초상 표(bosspic.txt) 없음 → python -I tools/ui/import_hud_assets.py");
                else
                    foreach (var line in ta.text.Split('\n'))
                    {
                        var c = line.Trim().Split('\t');
                        if (c.Length >= 3 && int.TryParse(c[0], out var id) && int.TryParse(c[1], out var col) && int.TryParse(c[2], out var row)) s_pics[id] = (col, row);
                    }
            }
            // 리메이크 id → 출처 → 원작 번호 (bosspic.txt 는 한국판 list_mob)
            if (def.Origin != "KR" || !s_pics.TryGetValue(def.OrigId, out var cell))
            {
                Debug.LogError($"[GhostX] 보스 초상 없음: 몬스터 {monsterId} (원작 {def.Origin} {def.OrigId}) — 한국판 list_mob png 칸이 없음");
                return null;
            }
            if (cell.Row >= 8) { Debug.LogError($"[GhostX] 보스 초상 {def.OrigId}: 행 {cell.Row} ≥ 8 = bossPic2 (원작 컨트롤 4277, 반입 안 함)"); return null; }
            return HudArt.Crop("bosspic", cell.Col * PicCell, cell.Row * PicCell, (cell.Col + 1) * PicCell, (cell.Row + 1) * PicCell);
        }

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            _scale = MapUiKit.HudScale(h);   // bossinfo 는 HUD(UIBIG 배율 없음) — 원작 px × 화면 높이/1080
            _p.OverridePos(1);   // 사용자 지정 2026-12-02: 원작 오른위(2) → 위 가운데(1)
            _p.OverridePt(new Vector2(CenterX, TopPx / _scale - BackTop));
            _p.Layout(w, h, _scale);
        }
    }
}
