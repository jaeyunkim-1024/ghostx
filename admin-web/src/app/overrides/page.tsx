"use client";

import Link from "next/link";
import { useState } from "react";
import { api, formatDate, Override } from "@/lib/api";
import { useApiData } from "@/lib/useApiData";
import { itemName, MetaIndex, monsterName, useMeta } from "@/lib/meta";
import { Message, Notice, toNotice } from "@/components/Message";
import { Help, Pager, Picker, slicePage } from "@/components/Ui";

/** 운영값 키 종류 (관리자 서버 OverrideController 키 규칙 · 게임 서버 RuntimeSettings 와 같음) */
const KINDS = [
  { k: "drop.mult", label: "전체 드롭 확률 배율", range: "0~100", mon: false },
  { k: "drop.mon", label: "몬스터 · 그룹 드롭 확률", range: "0~1", mon: true },
  { k: "quest.drop.mult", label: "퀘스트 아이템 드롭 배율 (퀘스트 진행 중에만 나오는 것)", range: "0~100", mon: false },
  { k: "respawn.mult", label: "전체 리스폰 시간 배율", range: "0~100", mon: false },
  { k: "respawn.mon", label: "몬스터 리스폰 초 (원작 리젠 없음 배치도 이 초로 리젠 · 0 = 리젠 안 함)", range: "0 이상", mon: true },
  { k: "exp.mult", label: "경험치 배율 (몬스터 처치)", range: "0~100", mon: false },
  // 12-05 사용자 결정 「배율을 따로 둠」 — 게임 서버 RuntimeSettings.QuestExpMult · MissionExpMult · ArmExpMult
  { k: "quest.exp.mult", label: "퀘스트 보상 경험치 배율", range: "0~100", mon: false },
  { k: "mission.exp.mult", label: "미션 결과(클리어 · 퍼펙트) 경험치 배율", range: "0~100", mon: false },
  { k: "arm.exp.mult", label: "요괴병기 경험치 배율 (처치 경험치 × 경험치 배율 다음에 곱함)", range: "0~100", mon: false },
  { k: "gold.mult", label: "돈(원) 배율", range: "0~100", mon: false },
  { k: "bp.mult", label: "처치 BP 배율", range: "0~100", mon: false },
  { k: "bp.mon", label: "몬스터 처치 BP 최소 · 최대", range: "0~1,000,000 정수", mon: true },
  { k: "yocheon.entry.bp", label: "요천교 입장 BP (비샤포 [입장] 차원의 문 · 기본 500)", range: "0~1,000,000 정수 · 0 = 무료", mon: false },
  { k: "content.phase", label: "콘텐츠 단계", range: "1 또는 2", mon: false },
  // #25 데미지 랜덤 범위 (기본 = data/tuning.csv · 최소 ≤ 최대는 관리자 서버가 검사)
  { k: "combat.player_var_min_pct", label: "플레이어가 주는 피해 랜덤 최소 % (기본 80)", range: "1~500 정수", mon: false },
  { k: "combat.player_var_max_pct", label: "플레이어가 주는 피해 랜덤 최대 % (기본 120)", range: "1~500 정수", mon: false },
  { k: "combat.mob_var_min_pct", label: "몬스터가 주는 피해 랜덤 최소 % (기본 80)", range: "1~500 정수", mon: false },
  { k: "combat.mob_var_max_pct", label: "몬스터가 주는 피해 랜덤 최대 % (기본 100)", range: "1~500 정수", mon: false },
] as const;
type KindKey = (typeof KINDS)[number]["k"];

/** 키 → 한글 설명 (덮어쓴 값 표) */
function describeKey(meta: MetaIndex | null, key: string): string {
  const dw = key.match(/^drop\.(\d+)\.g(\d+)\.w(\d+)$/);   // #29 몬스터 드롭 화면
  if (dw) return `드롭 weight — ${monsterName(meta, Number(dw[1]))} · ${itemName(meta, Number(dw[3]))} (그룹 ${dw[2]} · 몬스터 드롭 화면)`;
  const m = key.match(/^(drop|respawn|bp)\.(\d+)(?:\.g(\d+)|\.(min|max))?$/);
  if (m) {
    const name = monsterName(meta, Number(m[2]));
    if (m[1] === "drop") return `드롭 확률 — ${name} 그룹 ${m[3]}`;
    if (m[1] === "respawn") return `리스폰 초 — ${name}`;
    return `처치 BP ${m[4] === "min" ? "최소" : "최대"} — ${name}`;
  }
  if (key.startsWith("stat.")) return "캐릭터 스탯 (캐릭터 스탯 화면)";
  const mc = key.match(/^mission\.overlevel\.(\d+)$/);   // #16 미션 보정 화면
  if (mc) return `미션 능력치 제한 보정 — ${meta?.missions.find((x) => x.id === Number(mc[1]))?.title ?? `미션 ${mc[1]}`} (미션 보정 화면)`;
  return KINDS.find((x) => x.k === key)?.label ?? key;
}

/** 키 → 폼 상태 (덮어쓴 값 표의 [수정]) */
function parseKey(key: string): { kind: KindKey; mon: number | null; group: number; bound: "min" | "max" } | null {
  const m = key.match(/^(drop|respawn|bp)\.(\d+)(?:\.g(\d+)|\.(min|max))?$/);
  if (m) return { kind: `${m[1]}.mon` as KindKey, mon: Number(m[2]), group: Number(m[3] ?? 1), bound: (m[4] as "min" | "max") ?? "min" };
  const k = KINDS.find((x) => x.k === key);
  return k ? { kind: k.k, mon: null, group: 1, bound: "min" } : null;
}

const PAGE = 50;

/** 운영값 live_override — CSV 기본값 위에 덮어씀. 저장하면 게임 서버에 다시 읽으라는 명령이 같이 들어감 */
export default function OverridesPage() {
  const overrides = useApiData<Override[]>("/overrides");
  const { meta } = useMeta();
  const rows = (overrides.data ?? []).filter((o) => !o.key.startsWith("stat."));
  const [kind, setKind] = useState<KindKey>("drop.mult");
  const [mon, setMon] = useState<number | null>(null);
  const [group, setGroup] = useState(1);
  const [bound, setBound] = useState<"min" | "max">("min");
  const [value, setValue] = useState("1");
  const [page, setPage] = useState(0);
  const [notice, setNotice] = useState<Notice>(null);

  const spec = KINDS.find((x) => x.k === kind)!;
  const groups = mon != null ? meta?.monsterById.get(mon)?.drops ?? [] : [];
  const key = !spec.mon
    ? kind
    : mon == null
      ? ""
      : kind === "drop.mon"
        ? `drop.${mon}.g${group}`
        : kind === "respawn.mon"
          ? `respawn.${mon}`
          : `bp.${mon}.${bound}`;
  const current = rows.find((o) => o.key === key)?.value;

  async function save(k: string, v: string) {
    try {
      await api(`/overrides/${encodeURIComponent(k)}`, { method: "PUT", body: { value: Number(v) } });
      setNotice({ kind: "info", text: `${describeKey(meta, k)} = ${v} 저장 (게임 서버 다시 읽기 명령 등록)` });
      overrides.reload();
    } catch (e) {
      setNotice(toNotice(e));
    }
  }

  async function remove(k: string) {
    if (!confirm(`${describeKey(meta, k)} (${k}) 를 지우고 CSV 기본값으로 되돌릴까요?`)) return;
    try {
      await api(`/overrides/${encodeURIComponent(k)}`, { method: "DELETE" });
      setNotice({ kind: "info", text: `${k} 삭제 (CSV 기본값으로)` });
      overrides.reload();
    } catch (e) {
      setNotice(toNotice(e));
    }
  }

  return (
    <>
      <h2>운영값</h2>
      <Help
        items={[
          ["기본값 = data/*.csv", "여기서 저장한 값이 CSV 위에 덮어씁니다. 지우면 CSV 값으로 돌아갑니다."],
          ["적용 순서", "CSV → 몬스터별 운영값 → 전체 배율 순서로 계산합니다.", "예: 미글 그룹 1 드롭 0.02 → 운영값 0.05 → drop.mult 2 = 0.1"],
          ["바로 반영", "저장 · 삭제하면 게임 서버에 「다시 읽기」 명령이 같이 들어가 재시작 없이 반영됩니다 (명령 기록에서 확인)."],
          ["몬스터별 값", <>몬스터를 이름 · 번호로 검색해서 고르면 키가 자동으로 만들어집니다. 그림 카드로 한눈에 보려면 <Link href="/monsters">몬스터 BP · 드롭 · 리스폰</Link>.</>],
        ]}
      />
      <Message notice={notice} />
      <div className="panel">
        <div className="form-grid" style={{ gridTemplateColumns: "repeat(auto-fill, minmax(200px, 1fr))" }}>
          <label>
            종류
            <select value={kind} onChange={(e) => setKind(e.target.value as KindKey)}>
              {KINDS.map((x) => (
                <option key={x.k} value={x.k}>
                  {x.label}
                </option>
              ))}
            </select>
          </label>
          {spec.mon && (
            <label style={{ gridColumn: "span 2" }}>
              몬스터
              <Picker meta={meta} kind="monster" value={mon} onChange={(id) => { setMon(id); setGroup(meta?.monsterById.get(id ?? 0)?.drops[0]?.group ?? 1); }} />
            </label>
          )}
          {kind === "drop.mon" && mon != null && (
            <label>
              드롭 그룹
              <select value={group} onChange={(e) => setGroup(Number(e.target.value))}>
                {groups.map((g) => (
                  <option key={g.group} value={g.group}>
                    그룹 {g.group} (기본 {g.chance}, {g.items.length}종)
                  </option>
                ))}
                {groups.length === 0 && <option value={1}>드롭 없음</option>}
              </select>
            </label>
          )}
          {kind === "bp.mon" && (
            <label>
              최소 / 최대
              <select value={bound} onChange={(e) => setBound(e.target.value as "min" | "max")}>
                <option value="min">최소</option>
                <option value="max">최대</option>
              </select>
            </label>
          )}
          <label>
            값 ({spec.range})
            <input value={value} onChange={(e) => setValue(e.target.value)} />
          </label>
        </div>
        <div className="row" style={{ marginTop: 10 }}>
          <span className="muted">
            키 <code>{key || "(몬스터를 고르세요)"}</code>
            {current != null && <> · 지금 운영값 {current}</>}
          </span>
          <button disabled={!key || value === "" || Number.isNaN(Number(value))} onClick={() => save(key, value)}>
            저장
          </button>
          <button
            className="secondary"
            onClick={() =>
              api("/overrides/reload", { method: "POST" })
                .then(() => setNotice({ kind: "info", text: "다시 읽기 명령을 넣었습니다." }))
                .catch((e) => setNotice(toNotice(e)))
            }
          >
            게임 서버 다시 읽기
          </button>
        </div>
      </div>

      <h3>덮어쓴 운영값</h3>
      <table>
        <thead>
          <tr>
            <th>항목</th>
            <th className="num">값</th>
            <th>바꾼 시각</th>
            <th></th>
          </tr>
        </thead>
        <tbody>
          {slicePage(rows, page, PAGE).map((o) => (
            <tr key={o.key}>
              <td>
                <span className="label-ko">{describeKey(meta, o.key)}</span>
                <span className="label-key">{o.key}</span>
              </td>
              <td className="num">{o.value}</td>
              <td className="nowrap">{formatDate(o.updatedAt)}</td>
              <td>
                <span className="cell-actions">
                  <button
                    className="secondary"
                    onClick={() => {
                      const p = parseKey(o.key);
                      if (!p) return;
                      setKind(p.kind); setMon(p.mon); setGroup(p.group); setBound(p.bound); setValue(String(o.value));
                      window.scrollTo({ top: 0, behavior: "smooth" }); // 미리보기 문제 1: [수정] 이 맨 위 입력칸만 채우고 안 보이던 것
                    }}
                  >
                    수정
                  </button>
                  <button className="secondary" onClick={() => remove(o.key)}>
                    삭제
                  </button>
                </span>
              </td>
            </tr>
          ))}
          {rows.length === 0 && (
            <tr>
              <td colSpan={4} className="muted">
                덮어쓴 값이 없습니다 (모두 CSV 기본값).
              </td>
            </tr>
          )}
        </tbody>
      </table>
      <Pager page={page} total={rows.length} size={PAGE} onPage={setPage} />
    </>
  );
}
