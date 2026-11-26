"use client";

import Link from "next/link";
import { useState } from "react";
import { CharacterRow, formatDate } from "@/lib/api";
import { useApiData } from "@/lib/useApiData";
import { Message } from "@/components/Message";

/** 캐릭터 이름 검색 */
export default function CharactersPage() {
  const [input, setInput] = useState("");
  const [withDeleted, setWithDeleted] = useState(false);
  const [query, setQuery] = useState({ q: "", deleted: false });
  const { data: rows, error } = useApiData<CharacterRow[]>(
    `/characters?q=${encodeURIComponent(query.q)}&includeDeleted=${query.deleted}&limit=200`,
  );

  return (
    <>
      <h2>캐릭터</h2>
      <Message notice={error ? { kind: "error", text: error } : null} />
      <form
        className="row"
        style={{ marginBottom: 12 }}
        onSubmit={(e) => {
          e.preventDefault();
          setQuery({ q: input, deleted: withDeleted });
        }}
      >
        <input value={input} onChange={(e) => setInput(e.target.value)} placeholder="캐릭터 이름" style={{ width: 240 }} />
        <label className="row muted">
          <input type="checkbox" checked={withDeleted} onChange={(e) => setWithDeleted(e.target.checked)} /> 삭제된 캐릭터 포함
        </label>
        <button>검색</button>
      </form>
      <table>
        <thead>
          <tr>
            <th className="num">ID</th>
            <th>이름</th>
            <th>계정</th>
            <th className="num">레벨</th>
            <th className="num">맵</th>
            <th className="num">소지금(원)</th>
            <th>상태</th>
          </tr>
        </thead>
        <tbody>
          {rows?.map((c) => (
            <tr key={c.charId}>
              <td className="num">{c.charId}</td>
              <td>
                <Link href={`/characters/${c.charId}`}>{c.name ?? "(이름 해제됨)"}</Link>
              </td>
              <td>
                <Link href={`/accounts/${c.accountId}`}>{c.accountEmail}</Link>
              </td>
              <td className="num">{c.level}</td>
              <td className="num">{c.mapId}</td>
              <td className="num">{c.gold.toLocaleString()}</td>
              <td>
                {c.online && <span className="badge wait">접속 중</span>}
                {c.deletedAt && <span className="badge bad">삭제 {formatDate(c.deletedAt).slice(0, 10)}</span>}
              </td>
            </tr>
          ))}
          {rows?.length === 0 && (
            <tr>
              <td colSpan={7} className="muted">
                캐릭터가 없습니다.
              </td>
            </tr>
          )}
        </tbody>
      </table>
    </>
  );
}
