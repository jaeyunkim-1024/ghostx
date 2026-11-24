"use client";

import Link from "next/link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { AccountDetail, api, formatDate } from "@/lib/api";
import { useApiData } from "@/lib/useApiData";
import { Message, Notice, toNotice } from "@/components/Message";

/** 계정 상세: 이름 수정, 비밀번호 재설정, 비활성화/해제, 접속 끊기, 캐릭터 목록 */
export default function AccountPage() {
  const { id } = useParams<{ id: string }>();
  const { data, error, reload } = useApiData<AccountDetail>(`/accounts/${id}`);
  const [notice, setNotice] = useState<Notice>(null);

  async function run(label: string, fn: () => Promise<unknown>) {
    try {
      await fn();
      setNotice({ kind: "info", text: label });
      reload();
    } catch (e) {
      setNotice(toNotice(e));
    }
  }

  if (!data) return <Message notice={error ? { kind: "error", text: error } : null} />;
  const a = data.account;

  return (
    <>
      <h2>
        계정 #{a.accountId} <span className="muted">{a.email}</span>
      </h2>
      <Message notice={notice} />

      <div className="panel grid2">
        <span className="k">상태</span>
        <span>
          {a.status === 0 ? <span className="badge ok">정상</span> : <span className="badge bad">비활성</span>}{" "}
          {a.onlineCharId != null && <span className="badge wait">접속 중 (캐릭터 {a.onlineCharId})</span>}
        </span>
        <span className="k">가입</span>
        <span>{formatDate(a.createdAt)}</span>
        <span className="k">마지막 로그인</span>
        <span>{formatDate(a.lastLoginAt)}</span>
      </div>

      <div className="panel">
        <h3 style={{ marginTop: 0 }}>관리</h3>
        {/* key: 저장 뒤 서버 값으로 입력칸을 다시 채움 */}
        <NameForm key={a.name} initial={a.name} onSave={(name) => run("이름을 바꿨습니다.", () => api(`/accounts/${id}`, { method: "PATCH", body: { name } }))} />
        <PasswordForm onSave={(pw) => run("비밀번호를 재설정했습니다.", () => api(`/accounts/${id}/password`, { method: "POST", body: { newPassword: pw } }))} />
        <div className="row">
          {a.status === 0 ? (
            <button
              className="danger"
              onClick={() => {
                if (confirm("이 계정을 비활성화할까요? 접속 중이면 바로 끊깁니다."))
                  void run("비활성화했습니다.", () => api(`/accounts/${id}/disable`, { method: "POST" }));
              }}
            >
              비활성화
            </button>
          ) : (
            <button onClick={() => run("비활성화를 해제했습니다.", () => api(`/accounts/${id}/enable`, { method: "POST" }))}>비활성화 해제</button>
          )}
          <button
            className="secondary"
            disabled={a.onlineCharId == null}
            onClick={() => run("접속을 끊는 명령을 넣었습니다 (5초 안에 처리).", () => api(`/accounts/${id}/kick`, { method: "POST" }))}
          >
            접속 끊기
          </button>
        </div>
      </div>

      <h3>캐릭터</h3>
      <table>
        <thead>
          <tr>
            <th className="num">ID</th>
            <th className="num">슬롯</th>
            <th>이름</th>
            <th>성별</th>
            <th className="num">레벨</th>
            <th className="num">맵</th>
            <th>삭제</th>
          </tr>
        </thead>
        <tbody>
          {data.characters.map((c) => (
            <tr key={c.charId}>
              <td className="num">{c.charId}</td>
              <td className="num">{c.slot ?? "-"}</td>
              <td>
                <Link href={`/characters/${c.charId}`}>{c.name ?? "(이름 해제됨)"}</Link>
              </td>
              <td>{c.gender === 0 ? "남" : "여"}</td>
              <td className="num">{c.level}</td>
              <td className="num">{c.mapId}</td>
              <td>{c.deletedAt ? formatDate(c.deletedAt) : "-"}</td>
            </tr>
          ))}
          {data.characters.length === 0 && (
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

function NameForm({ initial, onSave }: { initial: string; onSave: (name: string) => void }) {
  const [name, setName] = useState(initial);
  return (
    <div className="row" style={{ marginBottom: 10 }}>
      <input value={name} onChange={(e) => setName(e.target.value)} style={{ width: 200 }} />
      <button disabled={name.trim().length < 2 || name === initial} onClick={() => onSave(name.trim())}>
        이름 저장
      </button>
    </div>
  );
}

function PasswordForm({ onSave }: { onSave: (pw: string) => void }) {
  const [pw, setPw] = useState("");
  return (
    <div className="row" style={{ marginBottom: 10 }}>
      <input type="password" value={pw} onChange={(e) => setPw(e.target.value)} placeholder="새 비밀번호 (8자 이상)" style={{ width: 200 }} />
      <button
        disabled={pw.length < 8}
        onClick={() => {
          onSave(pw);
          setPw("");
        }}
      >
        비밀번호 재설정
      </button>
    </div>
  );
}
