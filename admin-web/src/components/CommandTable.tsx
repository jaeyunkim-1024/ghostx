"use client";

import Link from "next/link";
import { COMMAND_TYPE, CommandView, formatDate } from "@/lib/api";
import { itemName, mapName, MetaIndex, useMeta } from "@/lib/meta";
import { CommandStatus } from "./Message";

/** payload JSON → 읽을 수 있는 한 줄 (미리보기 문제 4: JSON 원문 · 아이템 번호만 보이던 것) */
function describe(meta: MetaIndex | null, c: CommandView): string {
  if (!c.payload) return "-";
  let p: Record<string, unknown>;
  try {
    p = JSON.parse(c.payload);
  } catch {
    return c.payload;
  }
  const num = (k: string) => (typeof p[k] === "number" ? (p[k] as number) : null);
  const parts: string[] = [];
  if (num("itemId") != null) parts.push(`${itemName(meta, num("itemId"))}${num("count") != null ? ` ×${num("count")}` : ""}`);
  else if (num("count") != null) parts.push(`${num("count")}개`);
  if (num("mapId") != null) parts.push(mapName(meta, num("mapId")));
  if (num("missionId") != null) parts.push(meta?.missions.find((m) => m.id === num("missionId"))?.title ?? `미션 ${num("missionId")}`);
  if (num("itemUid") != null) parts.push(`칸 #${num("itemUid")}`);
  if (num("enhance") != null) parts.push(`강화 ${num("enhance")}`);
  if (num("level") != null) parts.push(`레벨 ${num("level")}`);
  if (num("exp") != null) parts.push(`경험치 ${num("exp")!.toLocaleString()}`);
  if (num("gold") != null) parts.push(`소지금 ${num("gold")!.toLocaleString()}원`);
  if (num("bp") != null) parts.push(`BP ${num("bp")!.toLocaleString()}`);
  if (Array.isArray(p.stats)) parts.push(`스탯 ${(p.stats as number[]).join(" / ")}`);
  if (typeof p.name === "string") parts.push(`이름 ${p.name}`);
  if (typeof p.text === "string") parts.push(`「${(p.text as string).slice(0, 30)}${(p.text as string).length > 30 ? "…" : ""}」`);
  if (typeof p.code === "string") parts.push(p.code as string);
  if (p.direct) parts.push(`(관리자 서버 직접${typeof p.admin === "string" ? ` · ${p.admin}` : ""})`);
  return parts.length ? parts.join(" · ") : "-";
}

/** server_command 목록 (0 대기 1 완료 2 실패) */
export default function CommandTable({ rows }: { rows: CommandView[] }) {
  const { meta } = useMeta();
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
            <td className="nowrap">
              {COMMAND_TYPE[c.type] ?? c.type}
              <span className="label-key">{c.type}</span>
            </td>
            <td className="nowrap">
              {c.charId != null && <Link href={`/characters/${c.charId}`}>캐릭터 #{c.charId}</Link>}
              {c.charId == null && c.accountId != null && <Link href={`/accounts/${c.accountId}`}>계정 #{c.accountId}</Link>}
              {c.charId == null && c.accountId == null && <span className="muted">{c.type === "SETTINGS_RELOAD" ? "게임 서버 전체" : "-"}</span>}
            </td>
            <td>{describe(meta, c)}</td>
            <td>
              <CommandStatus status={c.status} />
            </td>
            <td>{c.result ?? "-"}</td>
            <td className="nowrap">{formatDate(c.createdAt)}</td>
            <td className="nowrap">{formatDate(c.processedAt)}</td>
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
