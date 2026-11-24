"use client";

import Link from "next/link";
import { useState } from "react";
import { AccountRow, formatDate, Page } from "@/lib/api";
import { useApiData } from "@/lib/useApiData";
import { Message } from "@/components/Message";

/** 계정 목록·검색 (이메일/이름) */
export default function AccountsPage() {
  const [input, setInput] = useState("");
  const [query, setQuery] = useState({ q: "", page: 0 });
  const { data, error } = useApiData<Page<AccountRow>>(`/accounts?q=${encodeURIComponent(query.q)}&page=${query.page}&size=50`);
  const pages = data ? Math.max(1, Math.ceil(data.total / data.size)) : 1;

  return (
    <>
      <h2>계정</h2>
      <Message notice={error ? { kind: "error", text: error } : null} />
      <form
        className="row"
        style={{ marginBottom: 12 }}
        onSubmit={(e) => {
          e.preventDefault();
          setQuery({ q: input, page: 0 });
        }}
      >
        <input value={input} onChange={(e) => setInput(e.target.value)} placeholder="이메일 또는 이름" style={{ width: 280 }} />
        <button>검색</button>
        {data && <span className="muted">{data.total}개</span>}
      </form>
      <table>
        <thead>
          <tr>
            <th className="num">ID</th>
            <th>이메일</th>
            <th>이름</th>
            <th>상태</th>
            <th className="num">캐릭터</th>
            <th>가입</th>
            <th>마지막 로그인</th>
          </tr>
        </thead>
        <tbody>
          {data?.items.map((a) => (
            <tr key={a.accountId}>
              <td className="num">{a.accountId}</td>
              <td>
                <Link href={`/accounts/${a.accountId}`}>{a.email}</Link>
              </td>
              <td>{a.name}</td>
              <td>
                {a.status === 0 ? <span className="badge ok">정상</span> : <span className="badge bad">비활성</span>}{" "}
                {a.onlineCharId != null && <span className="badge wait">접속 중</span>}
              </td>
              <td className="num">{a.characterCount}</td>
              <td>{formatDate(a.createdAt)}</td>
              <td>{formatDate(a.lastLoginAt)}</td>
            </tr>
          ))}
          {data?.items.length === 0 && (
            <tr>
              <td colSpan={7} className="muted">
                계정이 없습니다.
              </td>
            </tr>
          )}
        </tbody>
      </table>
      {pages > 1 && (
        <div className="row" style={{ marginTop: 12 }}>
          <button className="secondary" disabled={query.page === 0} onClick={() => setQuery({ ...query, page: query.page - 1 })}>
            이전
          </button>
          <span className="muted">
            {query.page + 1} / {pages}
          </span>
          <button className="secondary" disabled={query.page + 1 >= pages} onClick={() => setQuery({ ...query, page: query.page + 1 })}>
            다음
          </button>
        </div>
      )}
    </>
  );
}
