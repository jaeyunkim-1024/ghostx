"use client";

import { CommandView, formatDate } from "@/lib/api";
import { CommandStatus } from "./Message";

/** server_command 목록 (0 대기 1 완료 2 실패) */
export default function CommandTable({ rows }: { rows: CommandView[] }) {
  return (
    <table>
      <thead>
        <tr>
          <th className="num">#</th>
          <th>종류</th>
          <th>대상</th>
          <th>내용</th>
          <th>상태</th>
          <th>결과</th>
          <th>등록</th>
          <th>처리</th>
        </tr>
      </thead>
      <tbody>
        {rows.map((c) => (
          <tr key={c.cmdId}>
            <td className="num">{c.cmdId}</td>
            <td className="mono">{c.type}</td>
            <td className="mono">
              {c.accountId != null && `계정 ${c.accountId} `}
              {c.charId != null && `캐릭터 ${c.charId}`}
            </td>
            <td className="mono">{c.payload ?? "-"}</td>
            <td>
              <CommandStatus status={c.status} />
            </td>
            <td>{c.result ?? "-"}</td>
            <td>{formatDate(c.createdAt)}</td>
            <td>{formatDate(c.processedAt)}</td>
          </tr>
        ))}
        {rows.length === 0 && (
          <tr>
            <td colSpan={8} className="muted">
              명령이 없습니다.
            </td>
          </tr>
        )}
      </tbody>
    </table>
  );
}
