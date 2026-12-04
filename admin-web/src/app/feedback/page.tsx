"use client";

import Link from "next/link";
import { useState } from "react";
import { api, FEEDBACK_CATEGORY, FEEDBACK_QA, FEEDBACK_STATUS, FeedbackDetail, FeedbackPage, FeedbackRow, formatDate } from "@/lib/api";
import { useApiData } from "@/lib/useApiData";
import { Message, Notice, toNotice } from "@/components/Message";
import { Help, Pager } from "@/components/Ui";

const COMMENT_MAX = 1000;
const REJECTED = 3;

/** 피드백 처리 상태 (2026-11-30) — 런처 「피드백」 게시판 글(024)에 상태(028)를 붙임. 거절 = 사유를 관리자 댓글로 자동으로 닮 */
export default function FeedbackPageView() {
  const [input, setInput] = useState("");
  // 분류 기본 = QA (처리 상태를 다루는 곳), -1 = 전체
  const [query, setQuery] = useState({ q: "", status: -1, category: FEEDBACK_QA, page: 0 });
  const { data, error, reload } = useApiData<FeedbackPage>(
    `/feedback?q=${encodeURIComponent(query.q)}&status=${query.status}&category=${query.category}&page=${query.page}&size=50`,
  );
  const [notice, setNotice] = useState<Notice>(null);
  const [open, setOpen] = useState<number | null>(null);

  const all = data ? Object.values(data.counts).reduce((a, b) => a + b, 0) : 0;
  const allCat = data ? Object.values(data.categoryCounts ?? {}).reduce((a, b) => a + b, 0) : 0;
  const statusTabs = query.category !== 1;   // 정보공유만 볼 때는 상태가 없으니 상태 탭 숨김

  return (
    <>
      <h2>피드백</h2>
      <Help
        items={[
          ["분류", "런처 피드백 메뉴의 두 탭: QA(버그 · 고칠 점 — 처리 상태 있음) · 정보공유(회원끼리 정보 공유 — 처리 상태 없음, 런처에 상태 칩 안 보임). 잘못 고른 글은 '보기 · 처리'에서 분류를 옮길 수 있습니다."],
          ["처리 상태", "QA 글만: 요청 → 진행 중 → 처리 완료 / 거절. 런처 피드백 목록 · 글 제목 옆에 칩으로 그대로 보입니다. 새 글은 '요청'으로 시작합니다."],
          ["거절", "거절 사유를 꼭 입력해야 합니다. 입력한 사유는 지금 로그인한 관리자 이름으로 그 글에 댓글로 자동으로 달립니다 (런처에 '관리자 ○○' 로 보이고, 회원은 고치거나 지울 수 없음)."],
          ["관리자 댓글", "다른 상태로 바꿀 때도 댓글을 입력하면 같이 달립니다 (비우면 상태만 바뀜)."],
        ]}
      />
      <Message notice={notice ?? (error ? { kind: "error", text: error } : null)} />

      <div className="tabs">
        {FEEDBACK_CATEGORY.map((label, i) => (
          <button key={label} className={query.category === i ? "on" : ""} onClick={() => setQuery({ ...query, category: i, status: -1, page: 0 })}>
            {label} {data ? (data.categoryCounts?.[String(i)] ?? 0) : ""}
          </button>
        ))}
        <button className={query.category === -1 ? "on" : ""} onClick={() => setQuery({ ...query, category: -1, status: -1, page: 0 })}>
          분류 전체 {data ? allCat : ""}
        </button>
      </div>
      {statusTabs && (
      <div className="tabs">
        <button className={query.status === -1 ? "on" : ""} onClick={() => setQuery({ ...query, status: -1, page: 0 })}>
          전체 {data ? all : ""}
        </button>
        {FEEDBACK_STATUS.map((s, i) => (
          <button key={s.label} className={query.status === i ? "on" : ""} onClick={() => setQuery({ ...query, status: i, page: 0 })}>
            {s.label} {data ? (data.counts[String(i)] ?? 0) : ""}
          </button>
        ))}
      </div>
      )}
      <form className="row" style={{ marginBottom: 12 }} onSubmit={(e) => { e.preventDefault(); setQuery({ ...query, q: input, page: 0 }); }}>
        <input value={input} onChange={(e) => setInput(e.target.value)} placeholder="제목 · 내용 · 작성자 검색" style={{ width: 260 }} />
        <button>검색</button>
      </form>

      <table>
        <thead>
          <tr>
            <th className="num">번호</th>
            <th>분류</th>
            <th>상태</th>
            <th>제목</th>
            <th>작성자</th>
            <th className="num">댓글</th>
            <th>쓴 때</th>
            <th>상태 바꾼 때</th>
            <th></th>
          </tr>
        </thead>
        <tbody>
          {data?.items.map((r) => (
            <FeedbackLine
              key={r.postId}
              r={r}
              open={open === r.postId}
              onToggle={() => setOpen(open === r.postId ? null : r.postId)}
              onChanged={(text) => {
                setNotice({ kind: "info", text });
                reload();
              }}
              onError={(e) => setNotice(toNotice(e))}
            />
          ))}
          {data?.items.length === 0 && (
            <tr>
              <td colSpan={9} className="muted">
                피드백이 없습니다.
              </td>
            </tr>
          )}
        </tbody>
      </table>
      {data && <Pager page={query.page} total={data.total} size={data.size} onPage={(p) => setQuery({ ...query, page: p })} />}
    </>
  );
}

function StatusBadge({ status }: { status: number }) {
  const s = FEEDBACK_STATUS[status];
  return <span className={`badge ${s?.cls ?? ""}`}>{s?.label ?? `알 수 없음(${status})`}</span>;
}

function CategoryBadge({ category }: { category: number }) {
  return <span className="badge">{FEEDBACK_CATEGORY[category] ?? `알 수 없음(${category})`}</span>;
}

function FeedbackLine({
  r,
  open,
  onToggle,
  onChanged,
  onError,
}: {
  r: FeedbackRow;
  open: boolean;
  onToggle: () => void;
  onChanged: (text: string) => void;
  onError: (e: unknown) => void;
}) {
  return (
    <>
      <tr>
        <td className="num">{r.postId}</td>
        <td>
          <CategoryBadge category={r.category} />
        </td>
        <td>{r.category === FEEDBACK_QA ? <StatusBadge status={r.status} /> : <span className="muted">-</span>}</td>
        <td style={{ minWidth: 220 }}>
          <button className="link" onClick={onToggle} style={{ background: "none", border: "none", padding: 0, color: "inherit", textAlign: "left", cursor: "pointer" }}>
            {r.title}
          </button>
        </td>
        <td className="nowrap">
          <Link href={`/accounts/${r.accountId}`}>{r.author}</Link>
        </td>
        <td className="num">{r.comments}</td>
        <td className="nowrap">{formatDate(r.createdAt).slice(0, 16)}</td>
        <td className="nowrap">
          {r.statusUpdatedAt ? (
            <>
              {formatDate(r.statusUpdatedAt).slice(0, 16)} <span className="muted">{r.statusAdmin}</span>
            </>
          ) : (
            <span className="muted">-</span>
          )}
        </td>
        <td>
          <button className="secondary" onClick={onToggle}>
            {open ? "닫기" : "보기 · 처리"}
          </button>
        </td>
      </tr>
      {open && (
        <tr>
          <td colSpan={9}>
            <FeedbackDetailView id={r.postId} onChanged={onChanged} onError={onError} />
          </td>
        </tr>
      )}
    </>
  );
}

function FeedbackDetailView({ id, onChanged, onError }: { id: number; onChanged: (text: string) => void; onError: (e: unknown) => void }) {
  const { data, reload } = useApiData<FeedbackDetail>(`/feedback/${id}`);
  const [status, setStatus] = useState<number | null>(null);
  const [comment, setComment] = useState("");
  const [busy, setBusy] = useState(false);
  if (!data) return <span className="muted">읽는 중…</span>;

  const target = status ?? data.post.status;
  const needComment = target === REJECTED && comment.trim().length === 0;
  const unchanged = target === data.post.status && comment.trim().length === 0;

  const isQa = data.post.category === FEEDBACK_QA;

  async function move(to: number) {
    setBusy(true);
    try {
      await api(`/feedback/${id}/category`, { method: "PATCH", body: { category: to } });
      reload();
      onChanged(`피드백 #${id}: 분류 ${FEEDBACK_CATEGORY[data!.post.category]} → ${FEEDBACK_CATEGORY[to]}`);
    } catch (e) {
      onError(e);
    } finally {
      setBusy(false);
    }
  }

  async function save() {
    setBusy(true);
    try {
      await api(`/feedback/${id}/status`, { method: "PATCH", body: { status: target, comment: comment.trim() || null } });
      setComment("");
      setStatus(null);
      reload();
      onChanged(`피드백 #${id}: ${FEEDBACK_STATUS[target].label}${comment.trim() ? " · 관리자 댓글 달림" : ""}`);
    } catch (e) {
      onError(e);
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="panel" style={{ marginBottom: 0 }}>
      <div style={{ whiteSpace: "pre-wrap", marginBottom: 12 }}>{data.body}</div>
      {(data.images ?? []).length > 0 && (
        <div style={{ display: "flex", flexDirection: "column", gap: 8, marginBottom: 12 }}>
          {data.images.map((iid) => (
            <a key={iid} href={`/api/admin/feedback/images/${iid}`} target="_blank" rel="noreferrer">
              {/* eslint-disable-next-line @next/next/no-img-element -- 관리자 서버가 쿠키 세션으로 주는 그림이라 next/image 최적화 대상 아님 */}
              <img src={`/api/admin/feedback/images/${iid}`} alt={`첨부 사진 ${iid}`} style={{ maxWidth: "100%", maxHeight: 540, border: "1px solid var(--line)" }} />
            </a>
          ))}
        </div>
      )}
      {data.comments.length > 0 && (
        <div style={{ marginBottom: 12 }}>
          <h3 style={{ margin: "0 0 6px" }}>댓글 {data.comments.length}</h3>
          {data.comments.map((c) => (
            <div key={c.commentId} style={{ padding: "6px 0", borderTop: "1px solid var(--line)" }}>
              <b>{c.author}</b> {c.admin && <span className="badge wait">관리자</span>}{" "}
              <span className="muted">{formatDate(c.createdAt).slice(0, 16)}</span>
              <div style={{ whiteSpace: "pre-wrap" }}>{c.body}</div>
            </div>
          ))}
        </div>
      )}
      <div className="row" style={{ marginBottom: 12 }}>
        <span>
          분류: <CategoryBadge category={data.post.category} />
        </span>
        {FEEDBACK_CATEGORY.map((label, i) =>
          i === data.post.category ? null : (
            <button key={label} className="secondary" disabled={busy} onClick={() => void move(i)}>
              {label}(으)로 옮기기
            </button>
          ),
        )}
      </div>
      {!isQa ? (
        <span className="muted">정보공유 글에는 처리 상태가 없습니다 (런처에도 상태 칩이 안 보임). QA 글이면 먼저 QA 로 옮기세요.</span>
      ) : (
      <>
      <h3 style={{ margin: "0 0 6px" }}>처리</h3>
      <div className="tabs">
        {FEEDBACK_STATUS.map((s, i) => (
          <button key={s.label} className={target === i ? "on" : ""} onClick={() => setStatus(i)}>
            {s.label}
          </button>
        ))}
      </div>
      <label style={{ display: "block" }}>
        {target === REJECTED ? "거절 사유 (필수 — 관리자 이름으로 댓글이 달립니다)" : "관리자 댓글 (선택 — 비우면 상태만 바뀜)"}
        <textarea
          value={comment}
          onChange={(e) => setComment(e.target.value)}
          maxLength={COMMENT_MAX}
          rows={3}
          style={{ width: "100%", marginTop: 4 }}
          placeholder={target === REJECTED ? "예: 원작과 같은 동작이라 그대로 둡니다." : ""}
        />
      </label>
      <div className="row" style={{ marginTop: 8 }}>
        <button className={target === REJECTED ? "danger" : ""} disabled={busy || needComment || unchanged} onClick={() => void save()}>
          {target === REJECTED ? "거절하고 댓글 달기" : "저장"}
        </button>
        <span className="muted">
          지금: <StatusBadge status={data.post.status} /> {comment.length}/{COMMENT_MAX}
        </span>
      </div>
      </>
      )}
    </div>
  );
}
