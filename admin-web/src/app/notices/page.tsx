"use client";

import { useState } from "react";
import { api, formatDate, NOTICE_BODY_MAX, NOTICE_TITLE_MAX, NoticeDetail, NoticeRow, Page } from "@/lib/api";
import { useApiData } from "@/lib/useApiData";
import { Message, Notice, toNotice } from "@/components/Message";
import { Help, Pager } from "@/components/Ui";

type Form = { title: string; body: string; pinned: boolean; visible: boolean };
const EMPTY: Form = { title: "", body: "", pinned: false, visible: true };

/** 런처 「공지사항」 관리 (2026-12-01 #40) — 표 notice (031). 런처는 게시 글만 로그인 회원에게 보여 줌 (고정 먼저 · 최신순) */
export default function NoticesPage() {
  const [input, setInput] = useState("");
  const [query, setQuery] = useState({ q: "", page: 0 });
  const { data, error, reload } = useApiData<Page<NoticeRow>>(`/notices?q=${encodeURIComponent(query.q)}&page=${query.page}&size=50`);
  const [notice, setNotice] = useState<Notice>(null);
  /** null = 새 공지 쓰기, 숫자 = 그 공지 수정 중 */
  const [editing, setEditing] = useState<number | null>(null);
  const [form, setForm] = useState<Form>(EMPTY);
  const [busy, setBusy] = useState(false);

  async function run(label: string, fn: () => Promise<unknown>) {
    setBusy(true);
    try {
      await fn();
      setNotice({ kind: "info", text: label });
      reload();
    } catch (e) {
      setNotice(toNotice(e));
    } finally {
      setBusy(false);
    }
  }

  async function startEdit(id: number) {
    try {
      const d = await api<NoticeDetail>(`/notices/${id}`);
      setEditing(id);
      setForm({ title: d.notice.title, body: d.body, pinned: d.notice.pinned, visible: d.notice.visible });
      window.scrollTo({ top: 0, behavior: "smooth" });
    } catch (e) {
      setNotice(toNotice(e));
    }
  }

  function cancelEdit() {
    setEditing(null);
    setForm(EMPTY);
  }

  const invalid = form.title.trim().length === 0 || form.body.trim().length === 0;

  return (
    <>
      <h2>공지사항</h2>
      <Help
        items={[
          ["런처 표시", "런처 「공지사항」 메뉴에 로그인한 회원에게 보입니다. 고정한 공지가 맨 위, 그다음 최신순입니다. 작성자는 '관리자 ○○' (지금 로그인한 관리자 아이디)로 보입니다."],
          ["숨김", "숨긴 공지는 런처에 보이지 않습니다 (지우지 않고 내려 두기). 다시 게시하면 원래 자리로 돌아옵니다."],
          ["삭제", "완전히 지웁니다. 되돌릴 수 없습니다."],
        ]}
      />
      <Message notice={notice ?? (error ? { kind: "error", text: error } : null)} />

      <div className="panel">
        <h3 style={{ marginTop: 0 }}>{editing == null ? "새 공지" : `공지 #${editing} 수정`}</h3>
        <label style={{ display: "block" }}>
          제목 ({form.title.length}/{NOTICE_TITLE_MAX})
          <input value={form.title} onChange={(e) => setForm({ ...form, title: e.target.value })} maxLength={NOTICE_TITLE_MAX} style={{ width: "100%", marginTop: 4 }} />
        </label>
        <label style={{ display: "block", marginTop: 8 }}>
          내용 ({form.body.length}/{NOTICE_BODY_MAX})
          <textarea value={form.body} onChange={(e) => setForm({ ...form, body: e.target.value })} maxLength={NOTICE_BODY_MAX} rows={10} style={{ width: "100%", marginTop: 4 }} />
        </label>
        <div className="row" style={{ marginTop: 8 }}>
          <label className="row">
            <input type="checkbox" checked={form.pinned} onChange={(e) => setForm({ ...form, pinned: e.target.checked })} /> 맨 위 고정
          </label>
          <label className="row">
            <input type="checkbox" checked={form.visible} onChange={(e) => setForm({ ...form, visible: e.target.checked })} /> 게시 (끄면 숨김)
          </label>
        </div>
        <div className="row" style={{ marginTop: 10 }}>
          {editing == null ? (
            <button
              disabled={busy || invalid}
              onClick={() =>
                run("공지를 올렸습니다.", async () => {
                  const r = await api<NoticeDetail>("/notices", { method: "POST", body: form });
                  setForm(EMPTY);
                  setNotice({ kind: "info", text: `공지 #${r.notice.noticeId} 를 올렸습니다.` });
                })
              }
            >
              올리기
            </button>
          ) : (
            <>
              <button
                disabled={busy || invalid}
                onClick={() =>
                  run(`공지 #${editing} 를 고쳤습니다.`, async () => {
                    await api<NoticeDetail>(`/notices/${editing}`, { method: "PUT", body: form });
                    cancelEdit();
                  })
                }
              >
                수정 저장
              </button>
              <button className="secondary" disabled={busy} onClick={cancelEdit}>
                취소
              </button>
            </>
          )}
        </div>
      </div>

      <form className="row" style={{ marginBottom: 12 }} onSubmit={(e) => { e.preventDefault(); setQuery({ q: input, page: 0 }); }}>
        <input value={input} onChange={(e) => setInput(e.target.value)} placeholder="제목 · 내용 검색" style={{ width: 260 }} />
        <button>검색</button>
      </form>

      <table>
        <thead>
          <tr>
            <th className="num">번호</th>
            <th>상태</th>
            <th>제목</th>
            <th>작성</th>
            <th>수정</th>
            <th></th>
          </tr>
        </thead>
        <tbody>
          {data?.items.map((r) => (
            <tr key={r.noticeId}>
              <td className="num">{r.noticeId}</td>
              <td className="nowrap">
                <span className={`badge ${r.visible ? "ok" : "bad"}`}>{r.visible ? "게시" : "숨김"}</span>{" "}
                {r.pinned && <span className="badge wait">고정</span>}
              </td>
              <td style={{ minWidth: 220 }}>{r.title}</td>
              <td className="nowrap">
                {formatDate(r.createdAt).slice(0, 16)} <span className="muted">{r.adminLogin}</span>
              </td>
              <td className="nowrap">
                {r.updatedAt ? (
                  <>
                    {formatDate(r.updatedAt).slice(0, 16)} <span className="muted">{r.updatedAdmin}</span>
                  </>
                ) : (
                  <span className="muted">-</span>
                )}
              </td>
              <td className="nowrap">
                <div className="row">
                  <button className="secondary" disabled={busy} onClick={() => void startEdit(r.noticeId)}>
                    수정
                  </button>
                  <button
                    className="secondary"
                    disabled={busy}
                    onClick={() =>
                      run(`공지 #${r.noticeId} ${r.visible ? "숨김" : "게시"}`, async () => {
                        const d = await api<NoticeDetail>(`/notices/${r.noticeId}`);
                        await api(`/notices/${r.noticeId}`, { method: "PUT", body: { title: d.notice.title, body: d.body, visible: !r.visible } });
                      })
                    }
                  >
                    {r.visible ? "숨기기" : "게시하기"}
                  </button>
                  <button
                    className="danger"
                    disabled={busy}
                    onClick={() => {
                      if (!window.confirm(`공지 #${r.noticeId} '${r.title}' 을(를) 삭제할까요? 되돌릴 수 없습니다.`)) return;
                      void run(`공지 #${r.noticeId} 를 삭제했습니다.`, async () => {
                        await api(`/notices/${r.noticeId}`, { method: "DELETE" });
                        if (editing === r.noticeId) cancelEdit();
                      });
                    }}
                  >
                    삭제
                  </button>
                </div>
              </td>
            </tr>
          ))}
          {data?.items.length === 0 && (
            <tr>
              <td colSpan={6} className="muted">
                공지가 없습니다.
              </td>
            </tr>
          )}
        </tbody>
      </table>
      {data && <Pager page={query.page} total={data.total} size={data.size} onPage={(p) => setQuery({ ...query, page: p })} />}
    </>
  );
}
