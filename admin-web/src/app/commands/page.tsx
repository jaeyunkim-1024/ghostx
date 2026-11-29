"use client";

import { useEffect, useState } from "react";
import { COMMAND_TYPE, CommandPage } from "@/lib/api";
import { useApiData } from "@/lib/useApiData";
import CommandTable from "@/components/CommandTable";
import { Message } from "@/components/Message";
import { Help, Pager } from "@/components/Ui";

/** server_command 기록 — 게임 서버가 5초마다 읽어 처리 (대기 → 완료/실패). 관리자 서버가 직접 한 일(삭제 · 복구 · 초대 코드)도 완료로 남음 */
export default function CommandsPage() {
  const [status, setStatus] = useState<string>("");
  const [type, setType] = useState<string>("");
  const [page, setPage] = useState(0);
  const { data, error, reload } = useApiData<CommandPage>(
    `/commands?page=${page}&size=50${status === "" ? "" : `&status=${status}`}${type === "" ? "" : `&type=${type}`}`,
  );

  useEffect(() => {
    const t = setInterval(reload, 5000); // 대기 중인 명령 결과를 5초마다 갱신
    return () => clearInterval(t);
  }, [reload]);

  return (
    <>
      <h2>명령 기록</h2>
      <Help
        items={[
          ["게임 서버 명령", "이동 · 이름 · 아이템 · 값 수정 · 우편 · 운영값 다시 읽기는 게임 서버가 5초 안에 읽어 처리합니다.", "대기 → 완료 / 실패 (실패면 결과 칸에 이유)"],
          ["관리자 서버 직접", "캐릭터 · 계정 삭제 · 복구, 초대 코드 발급 · 수정은 관리자 서버가 DB 에 바로 하고 「완료」로 남깁니다.", "내용 칸 끝에 (관리자 서버 직접 · 관리자 아이디)"],
        ]}
      />
      <Message notice={error ? { kind: "error", text: error } : null} />
      <div className="row" style={{ marginBottom: 12 }}>
        <select value={status} onChange={(e) => { setStatus(e.target.value); setPage(0); }}>
          <option value="">상태 전체</option>
          <option value="0">대기</option>
          <option value="1">완료</option>
          <option value="2">실패</option>
        </select>
        <select value={type} onChange={(e) => { setType(e.target.value); setPage(0); }}>
          <option value="">종류 전체</option>
          {Object.entries(COMMAND_TYPE).map(([k, v]) => (
            <option key={k} value={k}>
              {v}
            </option>
          ))}
        </select>
        <span className="muted">5초마다 새로 고침</span>
      </div>
      <CommandTable rows={data?.items ?? []} />
      {data && <Pager page={page} total={data.total} size={data.size} onPage={setPage} />}
    </>
  );
}
