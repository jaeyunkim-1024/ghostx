"use client";

import Link from "next/link";
import { useState } from "react";
import { CharacterRow, formatDate, Page } from "@/lib/api";
import { useApiData } from "@/lib/useApiData";
import { mapName, useMeta } from "@/lib/meta";
import { Message } from "@/components/Message";
import { Pager } from "@/components/Ui";

const SIZE = 50;

/** 캐릭터 검색 (이름 일부 · 캐릭터 번호, 비우면 전부) + 페이징 */
export default function CharactersPage() {
  const [input, setInput] = useState("");
  const [withDeleted, setWithDeleted] = useState(false);
  const [query, setQuery] = useState({ q: "", deleted: false, page: 0 });
  const { data, error } = useApiData<Page<CharacterRow>>(
    `/characters?q=${encodeURIComponent(query.q)}&includeDeleted=${query.deleted}&page=${query.page}&size=${SIZE}`,
  );
  const { meta } = useMeta();
  const rows = data?.items;

  return (
    <>
      <h2>캐릭터</h2>
      <Message notice={error ? { kind: "error", text: error } : null} />
      <form
        className="row"
        style={{ marginBottom: 12 }}
        onSubmit={(e) => {
          e.preventDefault();
          setQuery({ q: input, deleted: withDeleted, page: 0 });
        }}
      >
        <input value={input} onChange={(e) => setInput(e.target.value)} placeholder="캐릭터 이름 또는 번호" style={{ width: 240 }} />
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
            <th>맵</th>
            <th className="num">소지금(원)</th>
            <th className="num">BP</th>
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
              <td className="mapname" title={`맵 번호 ${c.mapId}`}>
                {mapName(meta, c.mapId)}
              </td>
              <td className="num">{c.gold.toLocaleString()}</td>
              <td className="num">{c.bp.toLocaleString()}</td>
              <td className="nowrap">
                {c.online && <span className="badge wait">접속 중</span>}
                {c.deletedAt && <span className="badge bad">삭제 {formatDate(c.deletedAt).slice(0, 10)}</span>}
              </td>
            </tr>
          ))}
          {rows?.length === 0 && (
            <tr>
              <td colSpan={8} className="muted">
                캐릭터가 없습니다.
              </td>
            </tr>
          )}
        </tbody>
      </table>
      {data && <Pager page={query.page} total={data.total} size={data.size} onPage={(p) => setQuery({ ...query, page: p })} />}
    </>
  );
}
