"use client";

import { useEffect, useMemo, useState } from "react";
import { FAMILY, GRADE, ITEM_TABS, itemClass, matches, MetaIndex } from "@/lib/meta";

/** 페이징 (관리자 화면 원칙: 긴 목록은 전부 페이징). page 는 0부터 */
export function Pager({ page, total, size, onPage }: { page: number; total: number; size: number; onPage: (p: number) => void }) {
  const pages = Math.max(1, Math.ceil(total / size));
  if (total <= size) return total > 0 ? <div className="pager"><span className="info">{total.toLocaleString()}개</span></div> : null;
  // 앞뒤 2쪽 + 처음 · 끝
  const nums = new Set<number>([0, pages - 1]);
  for (let i = page - 2; i <= page + 2; i++) if (i >= 0 && i < pages) nums.add(i);
  const list = [...nums].sort((a, b) => a - b);
  return (
    <div className="pager">
      <button className="secondary" disabled={page === 0} onClick={() => onPage(page - 1)}>
        이전
      </button>
      {list.map((p, i) => (
        <span key={p} style={{ display: "contents" }}>
          {i > 0 && list[i - 1] !== p - 1 && <span className="muted">…</span>}
          <button className={p === page ? "cur" : "secondary"} onClick={() => onPage(p)}>
            {p + 1}
          </button>
        </span>
      ))}
      <button className="secondary" disabled={page + 1 >= pages} onClick={() => onPage(page + 1)}>
        다음
      </button>
      <span className="info">
        {page * size + 1}–{Math.min(total, (page + 1) * size)} / {total.toLocaleString()}개
      </span>
    </div>
  );
}

/** 목록 일부 (클라이언트 페이징) */
export function slicePage<T>(rows: T[], page: number, size: number): T[] {
  return rows.slice(page * size, (page + 1) * size);
}

/**
 * 원작 그림 (관리자 서버 /admin/icons — 아이템 = 게임과 같은 원작 아이콘, 몬스터 = 변환 모델 렌더).
 * 그림이 없으면 몰래 다른 그림을 넣지 않고 「그림 없음」 빈 자리.
 */
export function Pic({ kind, id, has, alt }: { kind: "item" | "monster"; id: number; has: boolean; alt: string }) {
  const [broken, setBroken] = useState(false);
  if (!has || broken) return <div className="none">그림 없음</div>;
  // eslint-disable-next-line @next/next/no-img-element -- 관리자 서버가 주는 원작 그림 (Next 이미지 최적화 안 씀)
  return <img src={`/api/admin/icons/${kind}/${id}`} alt={alt} loading="lazy" onError={() => setBroken(true)} />;
}

export function MiniPic({ kind, id, has, title }: { kind: "item" | "monster"; id: number; has: boolean; title: string }) {
  const [broken, setBroken] = useState(false);
  if (!has || broken) return <span className="mini-none" title={title}>없음</span>;
  // eslint-disable-next-line @next/next/no-img-element -- 관리자 서버가 주는 원작 그림
  return <img className="mini-pic" src={`/api/admin/icons/${kind}/${id}`} alt={title} title={title} loading="lazy" onError={() => setBroken(true)} />;
}

/**
 * 설명 문단 공통 (A5: 한 문단으로 풀어 쓰지 않고 항목별로). items = [제목, 설명, 예시?]
 */
export function Help({ items }: { items: [string, React.ReactNode, React.ReactNode?][] }) {
  return (
    <ul className="help">
      {items.map(([t, d, ex], i) => (
        <li key={i}>
          <span className="no">{["①", "②", "③", "④", "⑤", "⑥", "⑦", "⑧", "⑨"][i] ?? i + 1}</span>
          <span>
            <span className="t">{t}</span> <span className="d">{d}</span>
            {ex && <span className="ex">{ex}</span>}
          </span>
        </li>
      ))}
    </ul>
  );
}

/** 아이템 · 몬스터 고르기 — 단추 → 고르기 팝업 (A8, 예전 검색 드롭다운 대신). 고른 것은 작은 그림 + 이름 + [바꾸기] */
export function Picker({
  meta, kind, value, onChange, placeholder, filter,
}: {
  meta: MetaIndex | null;
  kind: "item" | "monster";
  value: number | null;
  onChange: (id: number | null) => void;
  placeholder?: string;
  filter?: (id: number) => boolean;
}) {
  const [open, setOpen] = useState(false);
  const entries = useMemo(() => (meta ? (kind === "item" ? itemEntries(meta) : monsterEntries(meta)) : []), [meta, kind]);
  const cur = value == null ? null : entries.find((o) => o.id === value);
  const what = kind === "item" ? "아이템" : "몬스터";
  return (
    <span className="picker">
      {cur ? (
        <span className="picked">
          <MiniPic kind={kind} id={cur.id} has={cur.icon} title={cur.name} />
          {cur.name} <span className="muted mono">{cur.id}</span> <span className="muted">· {cur.cls}</span>
          <button className="secondary" style={{ padding: "2px 8px" }} onClick={() => setOpen(true)}>
            바꾸기
          </button>
        </span>
      ) : (
        <button className="secondary" onClick={() => setOpen(true)} disabled={!meta}>
          {placeholder ?? `${what} 고르기…`}
        </button>
      )}
      {open && (
        <PickModal
          title={`${what} 고르기`}
          kind={kind}
          entries={filter ? entries.filter((e) => filter(e.id)) : entries}
          tabs={kind === "item" ? itemTabs : MONSTER_TABS}
          onPick={(e) => { onChange(e.id); setOpen(false); }}
          onClose={() => setOpen(false)}
        />
      )}
    </span>
  );
}

/** 고르기 팝업 한 칸 */
export type PickEntry = {
  key: string;
  id: number;
  name: string;
  icon: boolean;
  /** 분류 한글 */
  cls: string;
  /** 카드 아래 짧은 줄들 (등급 · 레벨 · 위치 · 개수 등) */
  lines: string[];
  /** 탭 거르기 */
  tab: string[];
  /** 그림 위 왼쪽 표시 (위치 등) · 오른쪽 아래 개수 */
  tag?: string;
  count?: number;
};

export type PickTab = { key: string; label: string };

const itemTabs: PickTab[] = ITEM_TABS.map((t) => ({ key: t.key, label: t.label }));
const MONSTER_TABS: PickTab[] = [
  { key: "all", label: "전체" },
  { key: "boss", label: "보스" },
  { key: "normal", label: "일반" },
  { key: "p2", label: "2차(중국판 전용)" },
];

/** meta 아이템 → 고르기 칸 (분류 = itemClass 한글, 탭 = ITEM_TABS — 실제 type · 원작 kind 기준) */
export function itemEntries(meta: MetaIndex): PickEntry[] {
  return meta.items.map((i) => ({
    key: String(i.id),
    id: i.id,
    name: i.name,
    icon: i.icon,
    cls: itemClass(i),
    lines: [
      i.type === "weapon" && i.family > 0 ? `계열 ${FAMILY[i.family] ?? i.family}` : "",
      i.grade > 0 ? `등급 ${GRADE[i.grade] ?? i.grade}` : "",
      i.level > 0 ? `레벨 ${i.level}` : "",
      `묶음 ${i.stack}`,
      i.phase === 2 ? "2차" : "",
    ].filter(Boolean),
    tab: ITEM_TABS.filter((t) => t.test(i)).map((t) => t.key),
  }));
}

export function monsterEntries(meta: MetaIndex): PickEntry[] {
  return meta.monsters.map((m) => ({
    key: String(m.id),
    id: m.id,
    name: m.name,
    icon: m.icon,
    cls: m.boss ? "보스" : "일반",
    lines: [`Lv ${m.level}`, `BP ${m.bpMin}~${m.bpMax}`, m.drops.length ? `드롭 ${m.drops.length}그룹` : "드롭 없음"],
    tab: ["all", m.boss ? "boss" : "normal", ...(m.phase === 2 ? ["p2"] : [])],
    tag: m.boss ? "보스" : undefined,
  }));
}

const PICK_PAGE = 24;

/**
 * 고르기 팝업 (A8 — 드롭다운 스크롤 목록 대신): 검색 + 분류 탭 + 그림 카드 그리드 + 페이징, 카드를 누르면 고름.
 * 아이템 = 원작 아이콘 · 몬스터 = 변환 모델 렌더 (그림 없으면 빈 자리). Esc · 바깥 누르면 닫힘.
 */
export function PickModal({
  title, kind, entries, tabs, onPick, onClose, note,
}: {
  title: string;
  kind: "item" | "monster";
  entries: PickEntry[];
  tabs: PickTab[];
  onPick: (e: PickEntry) => void;
  onClose: () => void;
  note?: React.ReactNode;
}) {
  const [q, setQ] = useState("");
  const [tab, setTab] = useState("all");
  const [page, setPage] = useState(0);
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => e.key === "Escape" && onClose();
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [onClose]);
  const byText = entries.filter((e) => matches(q, e.id, e.name));
  const count = (k: string) => (k === "all" ? byText.length : byText.filter((e) => e.tab.includes(k)).length);
  const list = tab === "all" ? byText : byText.filter((e) => e.tab.includes(tab));
  return (
    <div className="modal-back" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <div className="modal" role="dialog" aria-label={title}>
        <div className="modal-head">
          <h3>{title}</h3>
          <input
            autoFocus
            value={q}
            onChange={(e) => { setQ(e.target.value); setPage(0); }}
            placeholder="이름 또는 번호 검색"
            style={{ width: 300 }}
          />
          <span className="muted">{list.length.toLocaleString()}개</span>
          <button className="secondary" style={{ marginLeft: "auto" }} onClick={onClose}>
            닫기 (Esc)
          </button>
        </div>
        {note && <div className="muted" style={{ margin: "0 0 8px" }}>{note}</div>}
        <div className="tabs">
          {tabs.map((t) => {
            const c = count(t.key);
            if (t.key !== "all" && c === 0) return null;
            return (
              <button key={t.key} className={tab === t.key ? "on" : ""} onClick={() => { setTab(t.key); setPage(0); }}>
                {t.label} {c.toLocaleString()}
              </button>
            );
          })}
        </div>
        <div className="modal-body">
          <div className="cards" style={{ ["--card-w" as string]: "132px" }}>
            {slicePage(list, page, PICK_PAGE).map((e) => (
              <button key={e.key} className="card pick" onClick={() => onPick(e)} title={`${e.name} (${e.id})`}>
                <div className="pic">
                  <Pic kind={kind} id={e.id} has={e.icon} alt={e.name} />
                  {e.tag && <span className="tag">{e.tag}</span>}
                  {e.count != null && e.count > 1 && <span className="cnt">×{e.count}</span>}
                </div>
                <div className="name">{e.name}</div>
                <div className="id">{e.id}</div>
                <div className="cls">{e.cls}</div>
                {e.lines.length > 0 && <div className="lines">{e.lines.join(" · ")}</div>}
              </button>
            ))}
          </div>
          {list.length === 0 && <p className="muted">맞는 것이 없습니다.</p>}
        </div>
        <Pager page={page} total={list.length} size={PICK_PAGE} onPage={setPage} />
      </div>
    </div>
  );
}
