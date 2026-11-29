"use client";

import { useState } from "react";
import { api, CharStatRow, formatDate, HistoryRow } from "@/lib/api";
import { useApiData } from "@/lib/useApiData";
import { Message, Notice, toNotice } from "@/components/Message";
import { Help, Pager, slicePage } from "@/components/Ui";

/**
 * 캐릭터 스탯 계수 (2026-11-28 사용자 결정 S1 · S2): data/char_stats.csv = 기본값, 여기서 저장하면 운영값 stat.{키} 로 덮어씀.
 * 저장 · 되돌리기 때 게임 서버 다시 읽기 명령이 같이 들어가 재시작 없이 반영(접속 중 캐릭터 능력치 · 정보창도 다시).
 * 남은 스탯 포인트 · 남은 능력치 초기화 횟수는 저장하지 않고 이 값으로 계산 → 바꾸면 모든 캐릭터에 바로 따라감.
 */
export default function CharStatsPage() {
  const rows = useApiData<CharStatRow[]>("/char-stats");
  const history = useApiData<HistoryRow[]>("/char-stats/history?limit=200");
  const [draft, setDraft] = useState<Record<string, string>>({});
  const [notice, setNotice] = useState<Notice>(null);
  const [hPage, setHPage] = useState(0);

  async function reload() {
    await rows.reload();
    await history.reload();
  }

  async function save(r: CharStatRow, v: string) {
    try {
      await api(`/char-stats/${encodeURIComponent(r.key)}`, { method: "PUT", body: { value: Number(v) } });
      setNotice({ kind: "info", text: `${r.label} = ${v} 저장 (게임 서버 다시 읽기 명령 등록)` });
      setDraft((d) => ({ ...d, [r.key]: "" }));
      await reload();
    } catch (e) {
      setNotice(toNotice(e));
    }
  }

  async function revert(r: CharStatRow) {
    if (!confirm(`${r.label} 을(를) csv 기본값(${r.defaultValue})으로 되돌릴까요?`)) return;
    try {
      await api(`/char-stats/${encodeURIComponent(r.key)}`, { method: "DELETE" });
      setNotice({ kind: "info", text: `${r.label} → csv 기본값` });
      await reload();
    } catch (e) {
      setNotice(toNotice(e));
    }
  }

  function check(r: CharStatRow, v: string): string | null {
    if (v === "") return null;
    const x = Number(v);
    if (Number.isNaN(x)) return "숫자가 아닙니다";
    if (x < r.min || x > r.max) return `${r.min}~${r.max}`;
    if (r.integer && !Number.isInteger(x)) return "정수만";
    return null;
  }

  // 공식 예시 숫자 = 지금 쓰는 값
  const v = (k: string) => rows.data?.find((r) => r.key === k)?.effective ?? 0;
  const sp = v("start_points"), ppl = v("points_per_level");
  const rf = v("reset_first"), re = v("reset_every_levels"), pf = v("passive_reset_first"), pe = v("passive_reset_every_levels");
  const resets = (first: number, every: number, lv: number) => first + (every > 0 ? Math.floor(lv / every) : 0);
  const labelOf = (key: string) => rows.data?.find((r) => `stat.${r.key}` === key)?.label ?? key;
  const hist = history.data ?? [];

  return (
    <>
      <h2>캐릭터 스탯</h2>
      <Help
        items={[
          ["기본값 = data/char_stats.csv", "여기서 저장한 값이 csv 를 덮어씁니다. 「기본값으로」를 누르면 csv 값으로 돌아갑니다."],
          [
            "총 스탯 포인트",
            "= 첫 스탯 포인트 + 레벨업 스탯 포인트 × (레벨 − 1)",
            `지금 값: ${sp} + ${ppl} × (레벨 − 1) → 예: 10레벨 = ${sp + ppl * 9} · 30레벨 = ${sp + ppl * 29}`,
          ],
          [
            "능력치 초기화 횟수",
            "= 처음 횟수 + (레벨 ÷ 레벨 구간, 소수점 버림) — 구간이 0 이면 늘지 않음",
            `지금 값: ${rf} + (레벨 ÷ ${re}) → 예: 9레벨 = ${resets(rf, re, 9)}회 · 25레벨 = ${resets(rf, re, 25)}회`,
          ],
          [
            "스킬트리 초기화 횟수",
            "= 처음 횟수 + (레벨 ÷ 레벨 구간, 소수점 버림)",
            `지금 값: ${pf} + (레벨 ÷ ${pe}) → 예: 9레벨 = ${resets(pf, pe, 9)}회 · 25레벨 = ${resets(pf, pe, 25)}회`,
          ],
          ["저장하면 바로 반영", "게임 서버가 재시작 없이 다시 읽습니다 (접속 중 캐릭터 능력치 · 정보창도). 명령 기록의 「운영값 다시 읽기」에서 확인."],
        ]}
      />
      <Message notice={notice} />
      <table>
        <colgroup>
          <col style={{ width: "22%" }} />
          <col />
          <col style={{ width: 90 }} />
          <col style={{ width: 110 }} />
          <col style={{ width: 130 }} />
          <col style={{ width: 120 }} />
          <col style={{ width: 170 }} />
        </colgroup>
        <thead>
          <tr>
            <th>항목</th>
            <th>설명</th>
            <th className="num">기본(csv)</th>
            <th className="num">지금 값</th>
            <th className="nowrap">범위</th>
            <th>새 값</th>
            <th></th>
          </tr>
        </thead>
        <tbody>
          {(rows.data ?? []).map((r) => {
            const d = draft[r.key] ?? "";
            const err = check(r, d);
            return (
              <tr key={r.key}>
                <td>
                  <span className="label-ko">{r.label}</span>
                  <span className="label-key">{r.key}</span>
                </td>
                <td>{r.desc}</td>
                <td className="num">{r.defaultValue ?? "-"}</td>
                <td className="num">
                  {r.effective ?? "-"}
                  {r.override != null && <span className="badge wait" style={{ marginLeft: 6 }}>운영값</span>}
                </td>
                <td className="muted nowrap">
                  {r.min} ~ {r.max}
                  {r.integer ? " 정수" : ""}
                </td>
                <td>
                  <input id={`cs-${r.key}`} value={d} onChange={(e) => setDraft({ ...draft, [r.key]: e.target.value.trim() })} style={{ width: 100 }} />
                  {err && <span className="muted nowrap" style={{ display: "block", fontSize: 12 }}>{err}</span>}
                </td>
                <td>
                  <span className="cell-actions">
                    <button disabled={d === "" || err != null} onClick={() => save(r, d)}>
                      저장
                    </button>
                    {r.override != null && (
                      <button className="secondary" onClick={() => revert(r)}>
                        기본값으로
                      </button>
                    )}
                  </span>
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      <h3>변경 이력</h3>
      <table>
        <thead>
          <tr>
            <th>시각</th>
            <th>항목</th>
            <th className="num">전</th>
            <th className="num">후</th>
            <th>관리자</th>
          </tr>
        </thead>
        <tbody>
          {slicePage(hist, hPage, 20).map((h) => (
            <tr key={h.logId}>
              <td className="nowrap">{formatDate(h.createdAt)}</td>
              <td>
                <span className="label-ko">{labelOf(h.key)}</span>
                <span className="label-key">{h.key}</span>
              </td>
              <td className="num">{h.oldValue ?? "기본값"}</td>
              <td className="num">{h.newValue ?? "기본값"}</td>
              <td>{h.admin ?? "-"}</td>
            </tr>
          ))}
          {hist.length === 0 && (
            <tr>
              <td colSpan={5} className="muted">
                바꾼 기록이 없습니다.
              </td>
            </tr>
          )}
        </tbody>
      </table>
      <Pager page={hPage} total={hist.length} size={20} onPage={setHPage} />
    </>
  );
}
