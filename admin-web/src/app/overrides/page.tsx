"use client";

import { useState } from "react";
import { api, formatDate, Meta, Override } from "@/lib/api";
import { useApiData } from "@/lib/useApiData";
import { Message, Notice, toNotice } from "@/components/Message";

const KEY_HELP = [
  ["drop.mult", "전체 드롭 확률 배율 (0~100)"],
  ["drop.{몬스터}.g{그룹}", "그 몬스터·그룹의 드롭 확률 (0~1)"],
  ["respawn.mult", "전체 리스폰 시간 배율 (0~100)"],
  ["respawn.{몬스터}", "그 몬스터 리스폰 초"],
  ["exp.mult / gold.mult", "경험치·돈(원) 배율 (0~100). 키 이름 gold = 원작 화폐 '원'"],
  ["bp.mult", "처치 BP 배율 (0~100)"],
  ["bp.{몬스터}.min / .max", "그 몬스터 처치 BP 최소·최대 (정수). 아래 '몬스터별 BP' 에서 바꾸는 게 편함"],
  ["content.phase", "콘텐츠 단계 1 또는 2 (없으면 1 = 1차: 공통 + 한국판). 2 = 2차 중국판 전용 퀘스트 · 미션까지. 접속 중인 사람은 다시 접속하면 목록에 반영"],
];

/** 운영값 live_override — CSV 기본값 위에 덮어씀. 저장하면 게임 서버에 다시 읽으라는 명령이 같이 들어감 */
export default function OverridesPage() {
  const overrides = useApiData<Override[]>("/overrides");
  const { data: meta } = useApiData<Meta>("/meta");
  const rows = overrides.data ?? [];
  const load = async () => overrides.reload();
  const [key, setKey] = useState("drop.mult");
  const [value, setValue] = useState("1");
  const [notice, setNotice] = useState<Notice>(null);

  async function save(k: string, v: string) {
    try {
      await api(`/overrides/${encodeURIComponent(k)}`, { method: "PUT", body: { value: Number(v) } });
      setNotice({ kind: "info", text: `${k} = ${v} 저장 (게임 서버 다시 읽기 명령 등록)` });
      await load();
    } catch (e) {
      setNotice(toNotice(e));
    }
  }

  async function remove(k: string) {
    if (!confirm(`${k} 를 지우고 CSV 기본값으로 되돌릴까요?`)) return;
    try {
      await api(`/overrides/${encodeURIComponent(k)}`, { method: "DELETE" });
      setNotice({ kind: "info", text: `${k} 삭제 (CSV 기본값으로)` });
      await load();
    } catch (e) {
      setNotice(toNotice(e));
    }
  }

  return (
    <>
      <h2>운영값</h2>
      <Message notice={notice} />
      <div className="panel">
        <div className="row" style={{ marginBottom: 10 }}>
          <input value={key} onChange={(e) => setKey(e.target.value.trim())} placeholder="키" style={{ width: 220 }} className="mono" />
          <input value={value} onChange={(e) => setValue(e.target.value)} placeholder="값" style={{ width: 100 }} />
          <button disabled={!key || value === "" || Number.isNaN(Number(value))} onClick={() => save(key, value)}>
            저장
          </button>
          <button className="secondary" onClick={() => api("/overrides/reload", { method: "POST" }).then(() => setNotice({ kind: "info", text: "다시 읽기 명령을 넣었습니다." })).catch((e) => setNotice(toNotice(e)))}>
            게임 서버 다시 읽기
          </button>
        </div>
        <div className="grid2 muted">
          {KEY_HELP.map(([k, d]) => (
            <span key={k} style={{ display: "contents" }}>
              <span className="mono">{k}</span>
              <span>{d}</span>
            </span>
          ))}
        </div>
        {meta && (
          <p className="muted">
            몬스터: {meta.monsters.map((m) => `${m.id} ${m.name}`).join(" · ")}
          </p>
        )}
      </div>
      <MonsterBp meta={meta} overrides={rows} onSave={save} onRemove={remove} />
      <h3>덮어쓴 운영값 전체</h3>
      <table>
        <thead>
          <tr>
            <th>키</th>
            <th className="num">값</th>
            <th>바꾼 시각</th>
            <th></th>
          </tr>
        </thead>
        <tbody>
          {rows.map((o) => (
            <tr key={o.key}>
              <td className="mono">{o.key}</td>
              <td className="num">{o.value}</td>
              <td>{formatDate(o.updatedAt)}</td>
              <td>
                <button className="secondary" onClick={() => { setKey(o.key); setValue(String(o.value)); }}>
                  수정
                </button>{" "}
                <button className="secondary" onClick={() => remove(o.key)}>
                  삭제
                </button>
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
    </>
  );
}

/**
 * 몬스터별 처치 BP (2026-11-25 결정: PvP 없음, BP 는 사냥으로). 처치하면 경험치 받는 사람이 각자 최소~최대 사이에서 랜덤으로 받음.
 * 기본값 = data/monsters.csv bp_min/bp_max, 여기서 저장하면 운영값 bp.{몬스터}.min/max 로 덮어씀.
 */
function MonsterBp({
  meta, overrides, onSave, onRemove,
}: {
  meta: Meta | undefined;
  overrides: Override[];
  onSave: (k: string, v: string) => Promise<void>;
  onRemove: (k: string) => Promise<void>;
}) {
  const [draft, setDraft] = useState<Record<string, string>>({});
  if (!meta) return null;
  const ov = (k: string) => overrides.find((o) => o.key === k)?.value;
  const mult = ov("bp.mult");
  return (
    <div className="panel">
      <h3 style={{ marginTop: 0 }}>몬스터별 BP</h3>
      <p className="muted">
        처치하면 경험치를 받는 사람(막타 + 30m 안 파티원)이 각자 최소~최대 사이에서 랜덤으로 받습니다. 전체 배율 bp.mult = {mult ?? 1}
        {mult == null ? " (기본)" : ""}
      </p>
      <table>
        <thead>
          <tr>
            <th>몬스터</th>
            <th className="num">Lv</th>
            <th className="num">기본 (CSV)</th>
            <th className="num">최소</th>
            <th className="num">최대</th>
            <th></th>
          </tr>
        </thead>
        <tbody>
          {meta.monsters.map((m) => {
            const kMin = `bp.${m.id}.min`, kMax = `bp.${m.id}.max`;
            const curMin = ov(kMin), curMax = ov(kMax);
            const dMin = draft[kMin] ?? String(curMin ?? m.bpMin);
            const dMax = draft[kMax] ?? String(curMax ?? m.bpMax);
            const bad = dMin === "" || dMax === "" || !Number.isInteger(Number(dMin)) || !Number.isInteger(Number(dMax)) || Number(dMin) < 0 || Number(dMin) > Number(dMax);
            const changed = dMin !== String(curMin ?? m.bpMin) || dMax !== String(curMax ?? m.bpMax);
            return (
              <tr key={m.id}>
                <td>
                  <span className="mono">{m.id}</span> {m.name}
                  {m.boss ? " (보스)" : ""}
                </td>
                <td className="num">{m.level}</td>
                <td className="num">
                  {m.bpMin} ~ {m.bpMax}
                </td>
                <td className="num">
                  <input id={`bp-${m.id}-min`} value={dMin} onChange={(e) => setDraft({ ...draft, [kMin]: e.target.value.trim() })} style={{ width: 80 }} inputMode="numeric" />
                </td>
                <td className="num">
                  <input id={`bp-${m.id}-max`} value={dMax} onChange={(e) => setDraft({ ...draft, [kMax]: e.target.value.trim() })} style={{ width: 80 }} inputMode="numeric" />
                </td>
                <td>
                  <button
                    disabled={bad || !changed}
                    onClick={async () => {
                      // 최소를 올리면 최대부터, 최대를 내리면 최소부터 저장해야 서버 검사(min ≤ max)를 통과
                      const order = Number(dMin) > Number(curMax ?? m.bpMax) ? [[kMax, dMax], [kMin, dMin]] : [[kMin, dMin], [kMax, dMax]];
                      for (const [k, v] of order) await onSave(k, v);
                      setDraft({});
                    }}
                  >
                    저장
                  </button>{" "}
                  {(curMin != null || curMax != null) && (
                    <button
                      className="secondary"
                      onClick={async () => {
                        if (curMin != null) await onRemove(kMin);
                        if (curMax != null) await onRemove(kMax);
                        setDraft({});
                      }}
                    >
                      기본값으로
                    </button>
                  )}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      <p className="muted">최소 ≤ 최대, 0 이상 정수. 저장하면 게임 서버에 다시 읽기 명령이 같이 들어갑니다.</p>
    </div>
  );
}
