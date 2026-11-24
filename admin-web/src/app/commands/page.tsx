"use client";

import { useEffect, useState } from "react";
import { CommandView } from "@/lib/api";
import { useApiData } from "@/lib/useApiData";
import CommandTable from "@/components/CommandTable";
import { Message } from "@/components/Message";

/** server_command 기록 — 게임 서버가 5초마다 읽어 처리 (대기 → 완료/실패) */
export default function CommandsPage() {
  const [status, setStatus] = useState<string>("");
  const { data, error, reload } = useApiData<CommandView[]>(`/commands?limit=200${status === "" ? "" : `&status=${status}`}`);

  useEffect(() => {
    const t = setInterval(reload, 5000); // 대기 중인 명령 결과를 5초마다 갱신
    return () => clearInterval(t);
  }, [reload]);

  return (
    <>
      <h2>명령 기록</h2>
      <Message notice={error ? { kind: "error", text: error } : null} />
      <div className="row" style={{ marginBottom: 12 }}>
        <select value={status} onChange={(e) => setStatus(e.target.value)}>
          <option value="">전체</option>
          <option value="0">대기</option>
          <option value="1">완료</option>
          <option value="2">실패</option>
        </select>
        <span className="muted">5초마다 새로 고침</span>
      </div>
      <CommandTable rows={data ?? []} />
    </>
  );
}
