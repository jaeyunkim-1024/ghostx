"use client";

import { useState } from "react";
import { api, formatDate } from "@/lib/api";
import { useApiData } from "@/lib/useApiData";
import { Message, Notice, toNotice } from "@/components/Message";

/** GET /admin/char-stats 한 줄 (관리자 서버 CharStatsController.Row) */
type CharStatRow = {
  key: string;
  desc: string;
  min: number;
  max: number;
  integer: boolean;
  defaultValue: number | null;
  override: number | null;
  effective: number | null;
};

/** GET /admin/char-stats/history 한 줄 (OverrideLog.Entry) */
type HistoryRow = {
  logId: number;
  key: string;
  oldValue: number | null;
  newValue: number | null;
  admin: string | null;
  createdAt: string;
};

/**
 * 캐릭터 스탯 계수 (2026-11-28 사용자 결정 S1 · S2): data/char_stats.csv = 기본값, 여기서 저장하면 운영값 stat.{키} 로 덮어씀.
 * 저장 · 되돌리기 때 게임 서버 다시 읽기 명령이 같이 들어가 재시작 없이 반영(접속 중 캐릭터 능력치 · 정보창도 다시).
 * 남은 스탯 포인트 · 남은 능력치 초기화 횟수는 저장하지 않고 이 값으로 계산 → 바꾸면 모든 캐릭터에 바로 따라감.
 */
export default function CharStatsPage() {
  const rows = useApiData<CharStatRow[]>("/char-stats");
  const history = useApiData<HistoryRow[]>("/char-stats/history?limit=30");
  const [draft, setDraft] = useState<Record<string, string>>({});
  const [notice, setNotice] = useState<Notice>(null);

  async function reload() {
    await rows.reload();
    await history.reload();
  }

  async function save(r: CharStatRow, v: string) {
    try {
      await api(`/char-stats/${encodeURIComponent(r.key)}`, { method: "PUT", body: { value: Number(v) } });
      setNotice({ kind: "info", text: `${r.key} = ${v} 저장 (게임 서버 다시 읽기 명령 등록)` });
      setDraft((d) => ({ ...d, [r.key]: "" }));
      await reload();
    } catch (e) {
      setNotice(toNotice(e));
    }
  }

  async function revert(r: CharStatRow) {
    if (!confirm(`${r.key} 를 지우고 csv 기본값(${r.defaultValue})으로 되돌릴까요?`)) return;
    try {
      await api(`/char-stats/${encodeURIComponent(r.key)}`, { method: "DELETE" });
      setNotice({ kind: "info", text: `${r.key} → csv 기본값` });
      await reload();
    } catch (e) {
      setNotice(toNotice(e));
    }
  }

  function check(r: CharStatRow, v: string): string | null {
    if (v === "") return null;
    const n = Number(v);
    if (Number.isNaN(n)) return "숫자가 아닙니다";
    if (n < r.min || n > r.max) return `${r.min}~${r.max}`;
    if (r.integer && !Number.isInteger(n)) return "정수만";
    return null;
  }

  return (
    <>
      <h2>캐릭터 스탯</h2>
      <Message notice={notice} />
      <p className="muted">
        char_stats.csv 가 기본값이고, 여기서 저장한 값이 덮어씁니다. 레벨 L 총 스탯 포인트 = start_points + points_per_level × (L − 1), 능력치 초기화 횟수 =
        reset_first + ⌊L ÷ reset_every_levels⌋, 스킬트리 초기화 횟수 = passive_reset_first + ⌊L ÷ passive_reset_every_levels⌋. 저장하면 게임 서버가 재시작 없이 다시 읽습니다 (명령 기록에서 SETTINGS_RELOAD 확인).
      </p>
      <table>
        <thead>
          <tr>
            <th>키</th>
            <th>설명</th>
            <th className="num">기본 (csv)</th>
            <th className="num">지금 값</th>
            <th>범위</th>
            <th>새 값</th>
            <th></th>
          </tr>
        </thead>
        <tbody>
          {(rows.data ?? []).map((r) => {
            const v = draft[r.key] ?? "";
            const err = check(r, v);
            return (
              <tr key={r.key}>
                <td className="mono">{r.key}</td>
                <td>{r.desc}</td>
                <td className="num">{r.defaultValue ?? "-"}</td>
                <td className="num">
                  {r.effective ?? "-"}
                  {r.override != null ? " (운영값)" : ""}
                </td>
                <td className="muted">
                  {r.min} ~ {r.max}
                  {r.integer ? " 정수" : ""}
                </td>
                <td>
                  <input id={`cs-${r.key}`} value={v} onChange={(e) => setDraft({ ...draft, [r.key]: e.target.value.trim() })} style={{ width: 90 }} />
                  {err && <span className="muted"> {err}</span>}
                </td>
                <td>
                  <button disabled={v === "" || err != null} onClick={() => save(r, v)}>
                    저장
                  </button>{" "}
                  {r.override != null && (
                    <button className="secondary" onClick={() => revert(r)}>
                      기본값으로
                    </button>
                  )}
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
            <th>키</th>
            <th className="num">전</th>
            <th className="num">후</th>
            <th>관리자</th>
          </tr>
        </thead>
        <tbody>
          {(history.data ?? []).map((h) => (
            <tr key={h.logId}>
              <td>{formatDate(h.createdAt)}</td>
              <td className="mono">{h.key}</td>
              <td className="num">{h.oldValue ?? "기본값"}</td>
              <td className="num">{h.newValue ?? "기본값"}</td>
              <td>{h.admin ?? "-"}</td>
            </tr>
          ))}
          {(history.data ?? []).length === 0 && (
            <tr>
              <td colSpan={5} className="muted">
                바꾼 기록이 없습니다.
              </td>
            </tr>
          )}
        </tbody>
      </table>
    </>
  );
}
