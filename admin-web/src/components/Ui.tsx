"use client";

import { useState } from "react";
import { matches, MetaIndex } from "@/lib/meta";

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

/** 이름 · 번호로 검색해서 고르기 (아이템 · 몬스터 — 드롭다운 3천 개 대신, 미리보기 문제 2) */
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
  const [q, setQ] = useState("");
  const [open, setOpen] = useState(false);
  const source: { id: number; name: string; icon: boolean; sub: string }[] = !meta
    ? []
    : kind === "item"
      ? meta.items.map((i) => ({ id: i.id, name: i.name, icon: i.icon, sub: i.kindName || i.type }))
      : meta.monsters.map((m) => ({ id: m.id, name: m.name, icon: m.icon, sub: `Lv ${m.level}${m.boss ? " · 보스" : ""}` }));
  const list = open ? source.filter((o) => (!filter || filter(o.id)) && matches(q, o.id, o.name)).slice(0, 40) : [];
  const cur = value == null ? null : source.find((o) => o.id === value);
  return (
    <span className="picker">
      {cur && !open ? (
        <span className="picked">
          <MiniPic kind={kind} id={cur.id} has={cur.icon} title={cur.name} />
          {cur.name} <span className="muted mono">{cur.id}</span>
          <button className="secondary" style={{ padding: "2px 8px" }} onClick={() => { setOpen(true); setQ(""); }}>
            바꾸기
          </button>
        </span>
      ) : (
        <input
          value={q}
          autoFocus={open}
          onFocus={() => setOpen(true)}
          onBlur={() => setTimeout(() => setOpen(false), 150)}
          onChange={(e) => { setQ(e.target.value); setOpen(true); }}
          placeholder={placeholder ?? (kind === "item" ? "아이템 이름 · 번호 검색" : "몬스터 이름 · 번호 검색")}
          style={{ width: 260 }}
        />
      )}
      {open && list.length > 0 && (
        <div className="list">
          {list.map((o) => (
            <div
              key={o.id}
              className={`opt ${o.id === value ? "on" : ""}`}
              onMouseDown={(e) => {
                e.preventDefault();
                onChange(o.id);
                setOpen(false);
              }}
            >
              <MiniPic kind={kind} id={o.id} has={o.icon} title={o.name} />
              <span>
                {o.name} <span className="muted">· {o.sub}</span>
              </span>
              <span className="id">{o.id}</span>
            </div>
          ))}
        </div>
      )}
    </span>
  );
}
