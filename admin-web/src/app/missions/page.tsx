"use client";

import { useState } from "react";
import { api, Override } from "@/lib/api";
import { useApiData } from "@/lib/useApiData";
import { useMeta } from "@/lib/meta";
import { Message, Notice, toNotice } from "@/components/Message";
import { Help } from "@/components/Ui";

/**
 * #16 미션별 능력치 제한 보정 (사용자 지정 2026-12-02): 미션마다 「보정 있음」(기본) / 「보정 없음」 라디오.
 * 저장 = 운영값 mission.overlevel.{미션} — 보정 없음 = 0 저장, 보정 있음 = 키 삭제(기본값). 저장 · 삭제하면 게임 서버 다시 읽기 명령이 같이 들어감.
 * 게임 서버: 보정 없음 미션은 제한 ①(레벨 차 보정 레벨 = min(레벨, cap)) · ②(피해 −3%/초과 레벨, 바닥 70%) · 진입 안내 모두 없음.
 */
export default function MissionsPage() {
  const { meta } = useMeta();
  const overrides = useApiData<Override[]>("/overrides");
  const ov = new Map((overrides.data ?? []).map((o) => [o.key, o.value]));
  const [busy, setBusy] = useState<number | null>(null);
  const [notice, setNotice] = useState<Notice>(null);

  const key = (id: number) => `mission.overlevel.${id}`;
  const on = (id: number) => ov.get(key(id)) !== 0;

  async function set(id: number, title: string, want: boolean) {
    if (want === on(id)) return;
    setBusy(id);
    try {
      if (want) await api(`/overrides/${encodeURIComponent(key(id))}`, { method: "DELETE" });
      else await api(`/overrides/${encodeURIComponent(key(id))}`, { method: "PUT", body: { value: 0 } });
      setNotice({ kind: "info", text: `미션 ${id} ${title} → ${want ? "보정 있음" : "보정 없음"} (게임 서버 다시 읽기 명령 등록)` });
      overrides.reload();
    } catch (e) {
      setNotice(toNotice(e));
    } finally {
      setBusy(null);
    }
  }

  const list = meta?.missions ?? [];

  return (
    <>
      <h2>미션 보정</h2>
      <Help
        items={[
          ["보정 있음 (기본)", "미션 안에서 캐릭터 레벨이 기준 레벨(cap_level)을 넘으면 주는 피해를 제한합니다 — 레벨 차 보정은 기준 레벨로, 초과 1레벨마다 피해 −3% (최저 70%). 미션 시작 때 노란 안내가 한 번 뜹니다."],
          ["보정 없음", "그 미션에서는 제한 · 안내 둘 다 없습니다."],
          ["바로 반영", "누르면 저장되고 게임 서버에 「다시 읽기」 명령이 같이 들어갑니다 (재시작 없음)."],
        ]}
      />
      <Message notice={notice} />
      <table>
        <thead>
          <tr>
            <th className="num">번호</th>
            <th>이름</th>
            <th className="num">진입 레벨</th>
            <th className="num">cap_level</th>
            <th>능력치 제한</th>
          </tr>
        </thead>
        <tbody>
          {list.map((m) => (
            <tr key={m.id}>
              <td className="num">{m.id}</td>
              <td>{m.title}</td>
              <td className="num">{m.level}</td>
              <td className="num">{m.capLevel}</td>
              <td>
                <span className="row" style={{ gap: 12, flexWrap: "nowrap" }}>
                  <label className="nowrap">
                    <input type="radio" name={`cap-${m.id}`} checked={on(m.id)} disabled={busy === m.id || !overrides.data} onChange={() => set(m.id, m.title, true)} /> 보정 있음
                  </label>
                  <label className="nowrap">
                    <input type="radio" name={`cap-${m.id}`} checked={!on(m.id)} disabled={busy === m.id || !overrides.data} onChange={() => set(m.id, m.title, false)} /> 보정 없음
                  </label>
                </span>
              </td>
            </tr>
          ))}
          {meta && list.length === 0 && (
            <tr>
              <td colSpan={5} className="muted">
                미션이 없습니다 (data/missions.csv).
              </td>
            </tr>
          )}
        </tbody>
      </table>
    </>
  );
}
