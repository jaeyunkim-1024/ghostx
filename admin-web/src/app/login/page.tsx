"use client";

import { useRouter } from "next/navigation";
import { useState } from "react";
import { api } from "@/lib/api";
import { Message, Notice, toNotice } from "@/components/Message";

export default function LoginPage() {
  const router = useRouter();
  const [loginId, setLoginId] = useState("admin");
  const [password, setPassword] = useState("");
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState<Notice>(null);

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    setBusy(true);
    setNotice(null);
    try {
      await api("/auth/login", { method: "POST", body: { loginId, password } });
      router.push("/");
    } catch (err) {
      setNotice(toNotice(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="login panel">
      <h2>GhostX 관리자 로그인</h2>
      <Message notice={notice} />
      <form onSubmit={submit}>
        <input value={loginId} onChange={(e) => setLoginId(e.target.value)} placeholder="아이디" autoComplete="username" />
        <input
          type="password"
          value={password}
          onChange={(e) => setPassword(e.target.value)}
          placeholder="비밀번호"
          autoComplete="current-password"
          autoFocus
        />
        <button disabled={busy || !password}>로그인</button>
      </form>
      <p className="muted">관리자 서버(127.0.0.1:7900)에 SSH 터널 또는 로컬 실행으로 연결돼 있어야 합니다.</p>
    </div>
  );
}
