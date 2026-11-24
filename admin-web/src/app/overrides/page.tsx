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
  ["exp.mult / gold.mult", "경험치·골드 배율 (0~100)"],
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
