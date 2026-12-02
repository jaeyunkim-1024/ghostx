"""원작 요괴병기 스킬 → data/skills.csv (플레이어 스킬 행 — 9자리 원작 ID 행만 바꿈, 주석 · 손 행 3001~3901 유지) + data/weapon_skills.csv 생성.
#12 (2026-12-02): elem_coef · elem_flat = 원작 elementmulti ÷ 10 · elementadditional (요력 몫 — 스킬 데미지 += 요력공격 × elem_coef + elem_flat).
근거: 원작 interface/list_arm.xml (무기별 skill 슬롯 8칸 — 판·원작 ID 는 data/arm_assets.csv 를 거침. 중국판 출신은 도감 data.js skills, arm_skill_slots 참고), master/skill.csv (한국판 value 우선),
      interface/skill_list.xml <info> (value 열 이름), sap atk/send 이벤트 (타격 시각), 중국판 Config/list_skillinfo.xml·exe 동작 이름 순서 (동작 짝).
쓰는 법: python -I tools/data/gen_weapon_skills.py  (리포 루트 03.Dev/ghostx 에서). 01.Rebuild/03.원작_동작_분석/08-스킬.md 참고.
"""
import csv, io, json, os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))       # 03.Dev/ghostx
WS = os.path.dirname(os.path.dirname(ROOT))                                                  # ghostx 워크스페이스
MASTER = os.path.join(WS, "02.Content", "02.중국판_컨텐츠", "master", "skill.csv")
REMAP = os.path.join(WS, "02.Content", "02.중국판_컨텐츠", "master", "id_remap.csv")
# 원작 list_arm.xml 은 판별로 다름 — 어느 판·어느 원작 ID 를 읽을지는 data/arm_assets.csv 가 정함
# (2026-11-26: 예전엔 리메이크 ID 로 한국판 list_arm 을 바로 찾았음 — 중국판 출신 요괴병기면 다른 병기의 슬롯을 읽게 됨)
ARMXML = {"KR": (os.path.join(WS, "02.Content", "00.Blender", "00.원본모델", "raw", "interface", "list_arm.xml"), "cp949"),
          "CN": (os.path.join(WS, "02.Content", "00.Blender", "02.중국판원본모델", "raw", "interface", "list_arm.xml"), "gb2312")}
DATA = os.path.join(ROOT, "data")
ARM_ASSETS = os.path.join(DATA, "arm_assets.csv")
DOGAM = os.path.join(WS, "02.Content", "99.Etc", "01.GhostX_Encyclopedia", "data.js")   # 중국판 출신 슬롯 (아래 arm_skill_slots)
# #45 (12-03) 스킬 설명 desc 열 — 원작 스킬 표 comment. 한국판 = list_skill.gml(0xE2 XOR · cp949) comment 글 그대로,
#   중국판 = list_skill.xml comment 문자열 번호(l_xxxxx) → StringTable/l_string_table.xml Korean 열
SKILLXML = {"KR": os.path.join(WS, "02.Content", "00.Blender", "00.원본모델", "raw", "interface", "list_skill.gml"),
            "CN": os.path.join(WS, "02.Content", "00.Blender", "02.중국판원본모델", "raw", "interface", "list_skill.xml")}
STRTAB_CN = os.path.join(WS, "02.Content", "00.Blender", "02.중국판원본모델", "raw", "StringTable", "l_string_table.xml")


def read_csv(path):
    with open(path, encoding="utf-8-sig") as f:
        return list(csv.DictReader(l for l in f if not l.startswith("#")))


def csv_cell(v):
    """쉼표·따옴표가 든 칸은 큰따옴표로 감쌈 (CsvTable 규칙 — 설명 글에 쉼표가 있음. 줄바꿈은 데이터 칸 금지)"""
    v = str(v)
    if "\n" in v or "\r" in v:
        raise SystemExit(f"데이터 칸에 줄바꿈: {v!r}")
    return '"' + v.replace('"', '""') + '"' if ("," in v or '"' in v) else v


_DESC = None

def skill_desc(sid):
    """리메이크 스킬 ID → 원작 설명 (#45 12-03). 출처·원작 ID 는 gen_skill_assets.py 와 같은 규칙:
    master/skill.csv source 둘다·한국판 → KR, 중국판 → CN (원작 ID = id_remap.csv table=skill new_id → cn_id, 없으면 그대로).
    KR = 한국판 list_skill.gml comment (리메이크 플레이어 스킬 289개 전부 있음, 겹치는 286개는 중국판 문자열표 Korean 과 글자까지 같음 — 12-03 대조).
    KR 에 글이 없으면 같은 엔진 중국판 list_skill.xml comment → l_string_table Korean. 둘 다 없으면 오류 (빈 설명으로 몰래 넣지 않음)"""
    global _DESC
    if _DESC is None:
        import html
        def comments(text):
            out = {}
            for m in re.finditer(r'<skill id="(\d+)"([^>]*)>', text):
                c = re.search(r'\scomment="([^"]*)"', m.group(2))
                out.setdefault(int(m.group(1)), html.unescape(c.group(1)).strip() if c else "")
            return out
        kr = comments(bytes(x ^ 0xE2 for x in open(SKILLXML["KR"], "rb").read()).decode("cp949"))
        cn = comments(open(SKILLXML["CN"], "rb").read().decode("utf-8"))
        st = open(STRTAB_CN, encoding="utf-8").read()
        tab = {i: html.unescape(k).strip() for i, k in re.findall(r"<Id>(l_\d+)</Id>\s*<Korean>(.*?)</Korean>", st, re.S)}
        cn = {k: tab.get(v, "") for k, v in cn.items()}
        master = {int(r["id"]): r["source"].strip() for r in read_csv(MASTER)}
        remap = {int(r["new_id"]): int(r["cn_id"]) for r in read_csv(REMAP) if r["table"].strip() == "skill" and r["new_id"] and r["cn_id"]}
        _DESC = (kr, cn, master, remap)
    kr, cn, master, remap = _DESC
    origin = {"둘다": "KR", "한국판": "KR", "중국판": "CN"}.get(master.get(sid, ""))
    if origin is None:
        raise SystemExit(f"스킬 {sid}: master/skill.csv 출처(source)를 모름 — 설명을 찾을 판을 정할 수 없음")
    orig = remap.get(sid, sid) if origin == "CN" else sid
    d = (kr.get(orig) or cn.get(orig, "")) if origin == "KR" else cn.get(orig, "")
    if not d:
        raise SystemExit(f"스킬 {sid} (원작 {origin} {orig}): 원작 스킬 표에 설명(comment)이 없음 — 빈 설명으로 넣지 않음")
    return d


def arm_skill_slots(weapons):
    """리메이크 요괴병기 ID → 출처(KR/CN) → 원작 ID (arm_assets.csv) → 그 판 list_arm.xml skill 8칸 → 리메이크 스킬 ID (id_remap table=skill).
    표에 없거나 원작에 항목이 없으면 오류로 멈춤 (다른 병기·판으로 대신하지 않음). 반환 [(weapon, slot, remake_skill_id)]"""
    assets = {int(r["remake_id"]): r for r in read_csv(ARM_ASSETS)}
    # 원작(CN) 스킬 ID → 리메이크 ID. 스킬 remap 이 생기면 CN 출신 슬롯도 새 ID 로 바뀜 (지금 0줄)
    skill_new = {r["cn_id"]: r["new_id"] for r in read_csv(REMAP) if r["table"].strip() == "skill" and r["new_id"] and r["cn_id"]}
    texts = {o: open(p, "rb").read().decode(enc, "replace") for o, (p, enc) in ARMXML.items()}
    t = open(DOGAM, encoding="utf-8").read()
    dogam = {str(x["id"]): x for x in json.loads(t[t.index("{"):t.rstrip().rstrip(";").rindex("}") + 1])["nanobots"]["arms"]}
    links, errors = [], []
    for w in weapons:
        a = assets.get(w)
        if a is None:
            errors.append(f"{w}: arm_assets.csv 에 없음 → tools/data/gen_arm_assets.py")
            continue
        origin, orig = a["origin"], a["orig_id"]
        m = re.search(r'<arm id="%s"[^>]*?\sskill="([^"]*)"' % re.escape(orig), texts.get(origin, ""))
        if m is None:
            errors.append(f"{w} {a['name']}: 원작 {origin} list_arm.xml 에 {orig} 의 skill 이 없음")
            continue
        if origin == "CN":
            # 중국판 출신 (2026-11-27, 파천의 칼날 30069): 중국판 list_arm skill 은 8칸 형식이 아님 — 235종 모두 0~1칸(대표 스킬 1개,
            # 예 30069 = 960026003 타오르는 염화3Lv 패시브, 레비아탄 CN = 310050210 vs KR 5칸). 중국판은 일반 스킬을 따로 배우는 구조.
            # → 한국판 8칸 형식으로 이 병기를 담은 확정 자료 = 도감 data.js(m37_expansion, 238종 정본) skills 순서대로 슬롯 1~,
            #   형태 전환(xx0000000)만 한국판 관례대로 슬롯 8. 도감에 없으면 오류 (다른 병기로 대신하지 않음)
            dg = dogam.get(orig)
            if dg is None:
                errors.append(f"{w} {a['name']}: 중국판 출신인데 도감 data.js 에 {orig} 가 없음")
                continue
            #   + 중국판 대표 스킬(중국판 list_arm skill 첫 칸, 도감 목록에 없을 때)도 원작 중국판 컨텐츠라 넣음 (2026-11-27 결정) —
            #     중국판 클라는 이 칸을 정보창 스킬 1칸째에 그대로 보여 주지만(8칸 = list_arm skill 순서) 1~ 은 도감 스킬이 차지하므로
            #     한국판 관례(패시브는 보통 스킬 바로 뒤 6·7칸 — 한국판 list_arm 패시브 48개 중 40개)대로 도감 스킬 다음 빈 칸 (추정)
            slot = 0
            ids = [str(s[0]) for s in dg.get("skills") or []]
            rep = [x for x in m.group(1).split() if x != "0"][:1]
            ids += [x for x in rep if x not in ids]
            for sid in ids:
                rid = int(skill_new.get(sid, sid))
                if rid % 1000000 == 0:
                    links.append((w, 8, rid))
                else:
                    slot += 1
                    if slot > 7:
                        errors.append(f"{w} {a['name']}: 도감 스킬 + 중국판 대표 스킬이 7칸을 넘음 ({ids})")
                        break
                    links.append((w, slot, rid))
            continue
        for slot, sid in enumerate(m.group(1).split(), start=1):
            if sid != "0":
                links.append((w, slot, int(sid)))
    if errors:
        for e in errors:
            sys.stdout.buffer.write(("  ✗ " + e + "\n").encode("utf-8"))
        raise SystemExit(f"요괴병기 스킬 슬롯 오류 {len(errors)} — 표를 쓰지 않음")
    return links

# 게임에 들어가 있는 요괴병기 (items.csv weapon)
WEAPONS = [10001, 10002, 20001, 20002, 30001, 30002, 40001, 40002, 50001, 50002,
           # 개발·테스트용 추가 (2026-11-26, 사용자: 스킬·이펙트를 최대한 많이) — 아직 안 들어간 동작을 가진 원작 요괴병기
           10010, 10011, 20017, 20018, 30021, 30025]
# 그 밖의 items.csv weapon 은 파일 순서대로 뒤에 붙임 (2026-11-26: 큐브·슈퍼큐브 연성 결과 40종 — 빠뜨리지 않게 items.csv 에서 직접 읽음)
WEAPONS += [int(r["id"]) for r in (lambda p: list(csv.DictReader(l for l in open(p, encoding="utf-8-sig") if not l.startswith("#"))))(os.path.join(DATA, "items.csv"))
            if r["type"] == "weapon" and int(r["id"]) not in WEAPONS]

# 스킬 → 원작 동작(CA_X_ 뒤) · 타격 시각(초, sap atk) · 근거
#   확인 = 중국판 list_skillinfo.xml 이 직접 적음 / 순서 = exe 동작 이름 순서(스킬 번호 오름차순)와 맞춤 / 뜻 = 이름 뜻 / 없음 = sap 에 atk 없음 → send+0.3 (추정)
ANIM = {
    110030001: ("W_HALFMOON", [0.83], "확인"),
    110030002: ("W_7PIERCE", [0.70, 0.80, 0.90, 1.00, 1.10, 1.20, 1.33], "확인"),
    110030004: ("W_FLYSKY", [0.77], "확인"),
    110030006: ("W_FLASH", [0.23, 0.50], "순서"),
    110030009: ("W_SONIC", [0.83], "순서"),
    110030010: ("W_SONIC2", [0.83], "순서"),
    110030011: ("W_SCALE", [0.90, 1.00, 1.10, 1.20, 1.30, 1.40], "순서"),
    110030013: ("W_CUTSUN", [0.37], "순서"),
    210030003: ("2_YSBEE", [0.33, 0.40], "확인"),
    210030004: ("2_CROSS", [0.80, 1.07], "확인"),
    210030011: ("2_DYCHAM", [0.47], "확인"),
    210030012: ("2_FFRYU", [0.30, 0.50, 0.70], "확인"),
    # 2026-11-26 정정 (exe 스위치): 예전 "뜻"으로 맞춘 쌍월아=DMOON·선풍비=WWIND·섬전궁=ARROW_2 는 틀렸음
    210050001: ("2_WWIND", [1.13], "exe·없음"),       # 쌍월아 — sap atk 없음 → send 0.83 + 0.3
    210050010: ("2_WDIVE", [0.53], "exe"),            # 선풍비
    210130014: ("2_ARROW_1", [0.63], "exe"),          # 섬전궁 — 이도류 형태 전용
    210000000: ("2_COMBINE", [], "확인"),             # 이도류합체/해제 — 형태 전환
    310030004: ("B_FLYTIGER", [0.80], "순서·뜻"),
    310030015: ("B_LIFT", [0.53], "순서"),
    310050001: ("B_CUTEVIL", [1.40], "순서·뜻"),
    310050002: ("B_WAVE", [0.67], "순서·뜻"),
    310050005: ("B_GAIL", [0.83, 1.17, 1.43], "순서·뜻"),
    310050009: ("B_COUNTER", [0.30], "순서"),
    510030002: ("N_UPPER", [0.57], "순서·뜻"),
    510030006: ("N_YHGAG", [0.27, 0.43, 0.83], "순서·뜻"),
    510030008: ("N_STRAIGHT", [0.47], "순서·뜻"),
    510030010: ("N_8GYHS", [0.20, 0.47, 0.73], "순서·뜻"),
    510050001: ("N_DANCE", [0.90], "순서·뜻·없음"),
    510050005: ("N_BSGAG", [0.47], "순서·뜻"),
    520050012: ("N_CANNON", [0.87], "뜻"),
    # ---- 테스트 키트로 추가 (타격 시각 = sap atk, 남녀 같음 — 2026-11-26)
    110030003: ("W_CHERRY", [0.83, 1.17, 1.50], "확인"),          # 벚꽃의춤 (중국판 xml)
    110030005: ("W_CUTSKY", [0.77], "순서"),                      # 비룡단천검
    110030007: ("W_CUTSOUL", [0.67], "순서"),                     # 단혼일섬
    110030008: ("W_CUTMOON", [2.23], "확인"),                     # 천절월영류 (중국판 xml)
    110030012: ("W_SCALE2", [1.33, 1.43, 1.53, 1.63, 1.73], "순서"),   # 폭우검린
    110030014: ("W_UPPER", [0.63], "순서"),                       # 단천검
    110030015: ("W_3LINK", [0.27, 0.53, 0.83], "순서"),           # 삼검뢰
    210030016: ("2_MOONDANCE", [0.30, 0.50, 0.57], "뜻"),         # 달그림자의춤
    210030017: ("2_SSANGTO", [0.50, 0.80], "뜻"),                 # 쌍환투월
    210050002: ("2_TORADO", [0.40], "뜻"),                        # 회풍무류 (회풍 = 회오리)
    210050005: ("2_STORM", [0.53, 1.13], "뜻"),                   # 풍뢰무쌍도 (풍뢰 = 폭풍)
    310030003: ("B_LIFTEVIL", [0.90], "확인"),                    # 질풍단마류 (중국판 xml)
    310030006: ("B_2COMB", [1.00, 1.67], "뜻"),                   # 츠바메가에시 (제비 되돌리기 = 2연격)
    310050008: ("B_GUILO", [0.93], "뜻"),                         # 길로틴
    310050010: ("B_YAMA", [1.10], "확인"),                        # 염왕도 (중국판 xml)
    # ---- 큐브·슈퍼큐브 연성 결과 40종 (2026-11-26). 동작 = 중국판 hmzy.exe 스킬 ID → CA_X_ 스위치(0x424c49, 인자 [ebp+8] = 스킬 ID)를
    #      스킬 ID 마다 그대로 따라가 얻음 ("exe"). 대조: 중국판 list_skillinfo.xml 80줄 중 71줄 같음(다른 9줄은 중국판 전용 12005xxxx 등의 강·약 변형 분기), 기존 "순서" 분 모두 같음 (01.Rebuild/03.원작_동작_분석/17-연성_요괴병기_스킬.md).
    #      타격 시각 = 한국판 sap atk (c1000N·c2000N 남녀 모두 뽑음 — 다른 곳은 엘디아블로 4타 남 0.90 / 여 0.87 하나)
    110030016: ("W_SCALE", [0.90, 1.00, 1.10, 1.20, 1.30, 1.40], "exe"),     # 소닉블레이드 (비천검린과 같은 동작)
    110030017: ("W_SCALE2", [1.33, 1.43, 1.53, 1.63, 1.73], "exe"),         # 건곤검 (폭우검린과 같은 동작)
    210130013: ("2_ARROW_2", [1.17], "exe"),                                  # 분뢰궁 — 이도류 형태 전용
    210130015: ("2_ARROW_3", [0.63, 0.73, 0.83], "exe"),                      # 이도류 형태 전용
    210150007: ("2_DMOON", [0.90], "exe·없음"),                               # 마경망월아 — 이도류 형태 전용, sap atk 없음 → send 0.6 + 0.3
    310000000: ("B_COMBINE", [], "추정"),     # 건슬링거 형태 전환 — exe 는 이도류합체/해제와 같은 함수 0x433240 호출, 클립 B_COMBINE(sap comb 0.33)
    310150011: ("B_FLAME", [0.23, 0.57, 0.90, 1.23], "exe"),                 # 플레임스로워 — 건슬링거 형태 전용
    310150012: ("B_MGUN", [0.20, 0.30, 0.37, 0.43, 0.50, 0.57], "exe·b_mg"),  # 머신건 — sap atk 대신 b_mg(발사) 이벤트 6개
    310150013: ("B_SGUN", [0.13], "exe"),                                     # 샷건
    310150014: ("B_DIABLO", [0.60, 0.70, 0.80, 0.90, 1.00, 1.10], "exe"),    # 엘디아블로 (여자 4타 0.87)
    310150016: ("B_FLAME", [0.23, 0.57, 0.90, 1.23], "exe"),                 # 건슬링거 형태 전용 (플레임스로워와 같은 동작)
    510030003: ("N_DRAGON", [0.87], "exe"),
    510030007: ("N_CHUNG", [0.37, 0.63], "exe"),                              # 충추
    510030015: ("N_THUNDER", [0.90], "exe"),
    510030016: ("N_DOLGAE", [0.37, 0.67], "exe"),
    510030017: ("N_CLOUD", [0.27, 0.43, 0.77], "exe"),
    510030018: ("N_YONG", [0.20, 0.43], "exe"),
    510030019: ("N_CB3YG", [0.47, 0.83, 1.27], "exe"),                       # 천붕삼연격
    510050004: ("N_MULNIR", [0.83], "exe"),                                   # 묠니르 (클립 길이 남 1.90 / 여 2.20, 타격 같음)
    510050011: ("N_TEARSP", [1.50], "exe"),                                   # 공간단열
    520050014: ("N_CANNON", [0.87], "exe"),                                   # 레이저빔포 (하전입자포와 같은 동작)
    # ---- 한국판 요괴병기 37종 (2026-11-29 C7 — 원작 경로: BP상점 시드 · 드랍 · 퀘스트 · 진화 · 합성 · 큐브). 동작 = 중국판 exe 스위치 0x424c49 (갈래 0x425d79 · 0x425da3),
    #      타격 = 같은 클립의 한국판 sap atk (위 비천검린 · 폭우검린 줄과 같은 클립 → 같은 값, 남녀 같음)
    110030018: ("W_SCALE2", [1.33, 1.43, 1.53, 1.63, 1.73], "exe"),         # 식신:아귀 (칠지도 · 서큐버스)
    110030019: ("W_SCALE", [0.90, 1.00, 1.10, 1.20, 1.30, 1.40], "exe"),     # 식신:백귀소환 (칠지도)
    #      아래 셋은 예전엔 트리로만 얻었음(gen_skill_tree.TREE_ANIM 과 같은 값 — 21 문서 §6). 37종이 기본 칸에 가져서 skills.csv 로 옮김 (gen_skill_tree 다시 돌리면 skills_tree.csv 에서 빠짐)
    310150019: ("B_YUTAN", [0.43], "exe"),                 # 유탄포 — 건슬링거 형태 전용 (그레네이더)
    520030009: ("N_CANNON", [0.87], "exe"),                # 굉뢰(轟雷) — 하전입자포와 같은 동작 (워터캐논 · 금강 · 금강야차 · 적룡왕)
    510050013: ("N_DGWIND", [1.20, 1.77], "exe·throw"),    # 용권풍 — sap atk 없음, throw 0.545·0.803 × 2.2 (빅보스 · 빅보스(改) · 트리플너클)
}

# 캐릭터 동작이 없는 원작 능동 공격 스킬 (2026-11-29 C7, 메인 결정으로 사용 가능하게): 근거 C7 분석 문서 §4
#   - 동작: 중국판 exe 스위치 0x424c49 → 기본 갈래 0x4270d4 (스킬ID ÷ 10⁷ == 96 만 동작) → 캐릭터 동작 없음 (확인).
#   - 원작 설명(한국판 list_skill.gml comment): 「절대중력이 발동되는 결계를 만들어 적들을 찌부라트린다」 · 「요계의 저주받은 혜성을 지면에 충돌시킨다」 = 공격.
#     value(skill_list.xml <info>): damagemulti 93 · damageadditional 5 · energycost 60 · cooltime 912 · atktype 92/91 · rangemax 500 · indexbuff 91002/91001.
#   - indexbuff = 특수 연출 번호: 중국판 exe 0x4fb8b0 버프 연출 스위치 → 0x508c60: 91001 = 발밑(Bip01 Footsteps) gx_spc_met_1 + gx_spc_met_0 · 소리 gx_91001,
#     91002 = gx_spc_qua_2 + gx_spc_qua_0 · 소리 gx_91002, 둘 다 연출 시간 +0xe90 = 6.0초 (확인). fx 열 = 두 이펙트 ';' (클라가 차례로 재생).
#   - 판정 모양: atktype 9x 는 원작 분류 자료 없음 → 시전자 둘레 원형 반지름 rangemax ÷ 100 = 5m (추정: "결계" · "지면 충돌").
#     타격 시각 · 횟수 = 원작 숫자 없음(서버 값) → 시전 즉시 1회 (서버 즉시 판정 경로, 추정).
NO_MOTION_SPECIAL = {
    990001001: ("gx_spc_qua_2;gx_spc_qua_0", "절대중력결계 — 특수 연출 91002 (스톰블링거 · 금강 · 금강야차)"),
    990002001: ("gx_spc_met_1;gx_spc_met_0", "붉은혜성 — 특수 연출 91001 (데빌블레이드)"),
}

def shape_of(atktype, rmax, rmin):
    """원작 atktype → 판정 모양 (추정: 이름·동작으로 맞춘 분류. 0x·1x 단일, 2x 원형, 4x 전방 직선, 5x 원거리 직선)"""
    t = atktype // 10
    if t == 2: return "circle", 0.0, rmax / 100.0
    if t in (4, 5): return "line", rmax / 100.0, 1.5
    return "single", rmax / 100.0, 0.0

def main():
    sk = {r["id"]: r for r in csv.DictReader(open(MASTER, encoding="utf-8-sig"))}
    rows, links = [], arm_skill_slots(WEAPONS)
    seen = set()
    for _, _, sid in links:
        if sid in seen: continue
        seen.add(sid)
        r = sk[str(sid)]
        v = [int(x) for x in r["value"].split()]
        level, mp, dmul, emul, dadd, eadd, cast, delay, cool, atk, rmax, rmin, buff = v[:13]
        name = re.sub(r"Lv1$", "", r["ko_name"].replace("1Lv", "")).strip()   # 원작 이름 끝 "1Lv" · "Lv1"(99 계열) 둘 다 뗌 (2026-11-29 C7)
        active = int(r["SkillActive"] or 0)
        anim, hits, src = ANIM.get(sid, ("", [], "없음"))
        form = 9 if sid % 1000000 == 0 else (1 if (sid // 100000) % 10 == 1 else 0)   # x1x0xxxx = 두 번째 형태 전용
        if not active: form = 8   # 패시브·버프 (원작 SkillActive=0) — 키로 쓰지 않음
        special = NO_MOTION_SPECIAL.get(sid)   # 위 설명 — 동작 없음 · 특수 연출
        if special: src = "exe·동작없음·특수연출"
        if form != 8 and sid not in ANIM and not special:   # 몰래 빈 동작으로 넣지 않음
            raise SystemExit(f"스킬 {sid} {name}: 동작 표(ANIM)에 없음 — 중국판 exe 스위치 0x424c49 로 찾아 넣을 것")
        shape, rng, rad = ("circle", 0.0, rmax / 100.0) if special else shape_of(atk, rmax, rmin)
        rows.append(dict(id=sid, name=name, user="player", coef=round(dmul / 10.0, 2), flat=dadd,
                         elem_coef=round(emul / 10.0, 2), elem_flat=eadd, mp=mp,   # #12 (12-02): 요력 몫 = 원작 elementmulti ÷ 10 · elementadditional (value 4 · 6번째)
                         cooldown=round(cool * 0.0875, 1), cast=0, shape=shape, range=round(rng, 2), radius=round(rad, 2),
                         level=level, anim=anim, hits=";".join("%.2f" % h for h in hits), form=form, atktype=atk,
                         fx=(special[0] if special else "" if form in (8, 9) else "ask_%d_%d_sl" % (sid // 100000000, sid % 100)),
                         desc=skill_desc(sid), src=src))   # #45 원작 설명
    return rows, links

SKILL_COLS = ["id", "name", "user", "coef", "flat", "elem_coef", "elem_flat", "mp", "cooldown", "cast", "shape", "range", "radius",
              "level", "anim", "hits", "form", "atktype", "fx", "desc"]   # desc = #45 (12-03) 원작 스킬 설명 (리메이크 손 행 = 빈 칸)


def write_skills(rows):
    """data/skills.csv 의 원작 요괴병기 스킬 행(9자리 ID)만 이 생성 결과로 바꿈 — 주석 줄 · 리메이크 손 행(3001~3901)은 그대로 두고 열만 SKILL_COLS 로 맞춤
    (#12 12-02: 예전엔 표준 출력만 하고 손으로 붙였음 → elem_coef · elem_flat 열 추가하며 파일에 직접 씀. 손 행의 요력 몫 = 0)"""
    path = os.path.join(DATA, "skills.csv")
    with open(path, encoding="utf-8") as f:
        lines = f.read().splitlines()
    out, old_hdr, put = [], None, False
    for l in lines:
        if l.startswith("#") or not l.strip():
            out.append(l)
            continue
        if old_hdr is None:
            old_hdr = l.split(",")
            out.append(",".join(SKILL_COLS))
            continue
        d = dict(zip(old_hdr, next(csv.reader([l]))))
        if int(d["id"]) >= 100000000:   # 생성 행 → 처음 만난 자리에 새 생성 행 전부
            if not put:
                out.extend(",".join(csv_cell(r[k]) for k in SKILL_COLS) for r in rows)
                put = True
            continue
        d.setdefault("elem_coef", "0")
        d.setdefault("elem_flat", "0")
        out.append(",".join(csv_cell(d.get(k, "")) for k in SKILL_COLS))
    if not put:
        out.extend(",".join(csv_cell(r[k]) for k in SKILL_COLS) for r in rows)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(out) + "\n")
    sys.stdout.buffer.write(f"skills.csv: 생성 행 {len(rows)} 줄 씀 (요력 몫 있는 행 {sum(1 for r in rows if r['elem_coef'] or r['elem_flat'])}, 설명 있는 행 {sum(1 for r in rows if r['desc'])})\n".encode("utf-8"))


if __name__ == "__main__":
    rows, links = main()
    write_skills(rows)
    with open(os.path.join(DATA, "weapon_skills.csv"), "w", encoding="utf-8", newline="\n") as f:
        f.write("# 요괴병기별 스킬 슬롯 (arm_assets.csv 출처 판의 원작 interface/list_arm.xml skill 8칸 — 중국판 출신은 중국판 list_arm 이 1칸 형식이라 도감 data.js skills). slot 1~8 = 키 Q W E R Z X C V. 생성: tools/data/gen_weapon_skills.py\n")
        f.write("weapon_id,slot,skill_id\n")
        for w, s, i in links: f.write("%d,%d,%d\n" % (w, s, i))
