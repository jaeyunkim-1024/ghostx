"use client";

import { useState } from "react";
import { api } from "@/lib/api";
import { Message, Notice, toNotice } from "@/components/Message";

export default function PasswordPage() {
  const [current, setCurrent] = useState("");
  const [next, setNext] = useState("");
  const [again, setAgain] = useState("");
  const [notice, setNotice] = useState<Notice>(null);

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    if (next !== again) return setNotice({ kind: "error", text: "새 비밀번호가 서로 다릅니다." });
    try {
      await api("/auth/password", { method: "POST", body: { currentPassword: current, newPassword: next } });
      setNotice({ kind: "info", text: "비밀번호를 바꿨습니다." });
      setCurrent(""); setNext(""); setAgain("");
    } catch (err) {
      setNotice(toNotice(err));
    }
  }

  return (
    <>
      <h2>관리자 비밀번호 변경</h2>
      <div className="panel" style={{ maxWidth: 420 }}>
        <Message notice={notice} />
        <form onSubmit={submit} style={{ display: "flex", flexDirection: "column", gap: 10 }}>
          <input type="password" placeholder="현재 비밀번호" value={current} onChange={(e) => setCurrent(e.target.value)} />
          <input type="password" placeholder="새 비밀번호 (10자 이상)" value={next} onChange={(e) => setNext(e.target.value)} />
          <input type="password" placeholder="새 비밀번호 확인" value={again} onChange={(e) => setAgain(e.target.value)} />
          <button disabled={!current || next.length < 10}>변경</button>
        </form>
      </div>
    </>
  );
}
