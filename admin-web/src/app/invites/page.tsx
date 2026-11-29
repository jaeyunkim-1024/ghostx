"use client";

import Link from "next/link";
import { useState } from "react";
import { ACCOUNT_STATUS, api, formatDate, InviteAccount, InviteRow, Page } from "@/lib/api";
import { useApiData } from "@/lib/useApiData";
import { Message, Notice, toNotice } from "@/components/Message";
import { Help, Pager } from "@/components/Ui";

/** 초대 코드 관리 (A7①) — 표 invite_code (025). 가입 검사 규칙 = 게임 API 와 같음 */
export default function InvitesPage() {
  const [input, setInput] = useState("");
  const [query, setQuery] = useState({ q: "", page: 0 });
  const { data, error, reload } = useApiData<Page<InviteRow>>(`/invites?q=${encodeURIComponent(query.q)}&page=${query.page}&size=50`);
  const [notice, setNotice] = useState<Notice>(null);
  const [form, setForm] = useState({ code: "", maxUses: "10", expires: "", note: "" });
  const [open, setOpen] = useState<string | null>(null);

  async function run(label: string, fn: () => Promise<unknown>) {
    try {
      await fn();
      setNotice({ kind: "info", text: label });
      reload();
    } catch (e) {
      setNotice(toNotice(e));
    }
  }

  const expiresIso = (d: string) => (d ? `${d}T23:59:59` : null);

  return (
    <>
      <h2>초대 코드</h2>
      <Help
        items={[
          ["가입 = 초대 코드가 있어야", "런처 가입 창에서 친구에게 받은 코드를 넣어야 가입됩니다 (대소문자 무관 — 대문자로 저장)."],
          ["못 쓰는 경우", "꺼짐 · 기한 지남 · 가입 인원이 한도에 닿으면 그 코드로 더 가입할 수 없습니다 (이미 가입한 계정은 그대로).", "예: 한도 10 · 7명 가입 → 3명 더 가능"],
          ["코드 비우고 발급", "GX-XXXX-XXXX 형식으로 자동으로 만듭니다 (헷갈리는 글자 0 · O · 1 · I · L 뺌)."],
        ]}
      />
      <Message notice={notice ?? (error ? { kind: "error", text: error } : null)} />
      <div className="panel">
        <h3 style={{ marginTop: 0 }}>새 초대 코드</h3>
        <div className="form-grid" style={{ gridTemplateColumns: "repeat(auto-fill, minmax(180px, 1fr))" }}>
          <label>
            코드 (비우면 자동)
            <input value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value.toUpperCase() })} placeholder="GX-FRND-2026" />
          </label>
          <label>
            가입 한도 (명)
            <input value={form.maxUses} onChange={(e) => setForm({ ...form, maxUses: e.target.value.trim() })} inputMode="numeric" />
          </label>
          <label>
            기한 (비우면 없음)
            <input type="date" value={form.expires} onChange={(e) => setForm({ ...form, expires: e.target.value })} />
          </label>
          <label>
            메모 (누구에게 줬는지)
            <input value={form.note} onChange={(e) => setForm({ ...form, note: e.target.value })} maxLength={100} />
          </label>
        </div>
        <div className="row" style={{ marginTop: 10 }}>
          <button
            disabled={!/^\d+$/.test(form.maxUses) || Number(form.maxUses) < 1}
            onClick={() =>
              run("초대 코드를 발급했습니다.", async () => {
                const r = await api<InviteRow>("/invites", {
                  method: "POST",
                  body: { code: form.code.trim() || null, maxUses: Number(form.maxUses), expiresAt: expiresIso(form.expires), note: form.note },
                });
                setForm({ code: "", maxUses: form.maxUses, expires: "", note: "" });
                setNotice({ kind: "info", text: `발급: ${r.code}` });
              })
            }
          >
            발급
          </button>
        </div>
      </div>

      <form className="row" style={{ marginBottom: 12 }} onSubmit={(e) => { e.preventDefault(); setQuery({ q: input, page: 0 }); }}>
        <input value={input} onChange={(e) => setInput(e.target.value)} placeholder="코드 · 메모 검색" style={{ width: 240 }} />
        <button>검색</button>
      </form>
      <table>
        <thead>
          <tr>
            <th>코드</th>
            <th>상태</th>
            <th className="num">가입 / 한도</th>
            <th>기한</th>
            <th>메모</th>
            <th>만든 때</th>
            <th></th>
          </tr>
        </thead>
        <tbody>
          {data?.items.map((r) => (
            <InviteLine key={r.code} r={r} open={open === r.code} onToggle={() => setOpen(open === r.code ? null : r.code)} run={run} />
          ))}
          {data?.items.length === 0 && (
            <tr>
              <td colSpan={7} className="muted">
                초대 코드가 없습니다.
              </td>
            </tr>
          )}
        </tbody>
      </table>
      {data && <Pager page={query.page} total={data.total} size={data.size} onPage={(p) => setQuery({ ...query, page: p })} />}
    </>
  );
}

function InviteLine({ r, open, onToggle, run }: { r: InviteRow; open: boolean; onToggle: () => void; run: (label: string, fn: () => Promise<unknown>) => Promise<void> }) {
  const path = `/invites/${encodeURIComponent(r.code)}`;
  return (
    <>
      <tr>
        <td className="mono nowrap" style={{ fontSize: 13 }}>
          {r.code}
        </td>
        <td>
          <span className={`badge ${r.usable ? "ok" : r.disabled ? "bad" : "wait"}`}>{r.state}</span>
        </td>
        <td className="num">
          {r.usedCount} / {r.maxUses}
        </td>
        <td className="nowrap">{r.expiresAt ? formatDate(r.expiresAt).slice(0, 16) : "없음"}</td>
        <td style={{ minWidth: 180 }}>{r.note || <span className="muted">-</span>}</td>
        <td className="nowrap">{formatDate(r.createdAt).slice(0, 16)}</td>
        <td>
          <span className="cell-actions">
            <button
              className={r.disabled ? "" : "danger"}
              onClick={() => {
                if (r.disabled || confirm(`${r.code} 를 끌까요? 이 코드로 더 가입할 수 없습니다.`))
                  void run(r.disabled ? `${r.code} 켬` : `${r.code} 끔`, () => api(path, { method: "PATCH", body: { disabled: !r.disabled } }));
              }}
            >
              {r.disabled ? "켜기" : "끄기"}
            </button>
            <button
              className="secondary"
              onClick={() => {
                const v = prompt(`${r.code} 가입 한도 (지금 ${r.maxUses}, 이미 ${r.usedCount}명 가입)`, String(r.maxUses));
                if (v == null) return;
                void run(`${r.code} 한도 ${v}`, () => api(path, { method: "PATCH", body: { maxUses: Number(v) } }));
              }}
            >
              한도
            </button>
            <button
              className="secondary"
              onClick={() => {
                const v = prompt(`${r.code} 기한 (YYYY-MM-DD, 비우면 기한 없음)`, r.expiresAt ? r.expiresAt.slice(0, 10) : "");
                if (v == null) return;
                if (v.trim() && !/^\d{4}-\d{2}-\d{2}$/.test(v.trim())) return alert("YYYY-MM-DD 형식으로 넣으세요.");
                void run(`${r.code} 기한 ${v.trim() || "없음"}`, () =>
                  api(path, { method: "PATCH", body: v.trim() ? { expiresAt: `${v.trim()}T23:59:59` } : { clearExpires: true } }),
                );
              }}
            >
              기한
            </button>
            <button className="secondary" onClick={onToggle}>
              가입 계정 {r.accounts}
            </button>
          </span>
        </td>
      </tr>
      {open && (
        <tr>
          <td colSpan={7}>
            <InviteAccounts code={r.code} />
          </td>
        </tr>
      )}
    </>
  );
}

function InviteAccounts({ code }: { code: string }) {
  const { data } = useApiData<InviteAccount[]>(`/invites/${encodeURIComponent(code)}/accounts`);
  if (!data) return <span className="muted">읽는 중…</span>;
  if (data.length === 0) return <span className="muted">이 코드로 가입한 계정이 없습니다.</span>;
  return (
    <div className="row">
      {data.map((a) => (
        <Link key={a.accountId} href={`/accounts/${a.accountId}`} className="picked">
          {a.name} <span className="muted">{a.email}</span> <span className={`badge ${ACCOUNT_STATUS[a.status]?.cls ?? ""}`}>{ACCOUNT_STATUS[a.status]?.label}</span>
        </Link>
      ))}
    </div>
  );
}
