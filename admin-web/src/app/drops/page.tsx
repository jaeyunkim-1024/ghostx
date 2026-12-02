"use client";

import { useState } from "react";
import { api, DropGroupView, DropItemView, DropSaved, DropTable } from "@/lib/api";
import { useApiData } from "@/lib/useApiData";
import { itemName, matches, MetaIndex, MetaMonster, useMeta } from "@/lib/meta";
import { Message, Notice, toNotice } from "@/components/Message";
import { Help, Pager, slicePage } from "@/components/Ui";

const PAGE = 20;

/** 확률(0~1) → 「12.5%」 (소수 4자리까지, 끝 0 지움) */
function pct(r: number): string {
  return `${Number((r * 100).toFixed(4))}%`;
}

/**
 * GitHub #29 (2026-12-02) 몬스터별 드롭표 — 아이템별 드롭률 변경 · 드롭 안 함 · 되돌리기.
 * 관리자 서버 /admin/drops (DropTableController): 실제 확률 = min(1, 그룹 chance × drop.mult) × weight 몫.
 * 확률을 바꾸면 같은 그룹 다른 아이템 실제 확률은 그대로 두도록 그룹 chance(drop.{몬스터}.g{그룹}) · 그 아이템 weight(drop.{몬스터}.g{그룹}.w{아이템})를 다시 계산해 저장 + 게임 서버 다시 읽기.
 */
export default function DropsPage() {
  const { meta } = useMeta();
  const [input, setInput] = useState("");
  const [q, setQ] = useState("");
  const [page, setPage] = useState(0);
  const [sel, setSel] = useState<number | null>(null);
  const [notice, setNotice] = useState<Notice>(null);
  const table = useApiData<DropTable>(sel != null ? `/drops/${sel}` : null);

  const list = (meta?.monsters ?? []).filter((m) => matches(q, m.id, m.name));
  const mon = sel != null ? meta?.monsterById.get(sel) : undefined;

  return (
    <>
      <h2>몬스터 드롭</h2>
      <Help
        items={[
          ["실제 확률", "그룹마다 한 번 굴려(그룹 확률 × 전체 드롭 배율 drop.mult, 최대 100%) 나오면 그룹 안 아이템 하나가 weight 비율로 나옵니다. 퀘스트 목표 아이템 · 돈(원) · BP 는 이 표에 없습니다."],
          ["확률 바꾸기", "아이템 확률을 넣고 저장하면 같은 그룹 다른 아이템의 실제 확률은 그대로 두고, 그룹 확률과 그 아이템 weight 를 다시 계산해 저장합니다. 그룹 실제 합이 100% 를 넘으면 저장되지 않습니다."],
          ["드롭 안 함 · 되돌리기", "드롭 안 함 = 그 아이템 weight 0 (그룹 아이템이 전부 0 이면 그룹이 안 나옴). 되돌리기 = 그 아이템 운영값을 지워 drops.csv weight 로 (다른 아이템 확률은 그대로). 아이템이 하나뿐인 그룹은 그룹 확률 운영값도 지웁니다."],
          ["바로 반영", "저장 · 되돌리기 하면 게임 서버에 「다시 읽기」 명령이 같이 들어갑니다 (재시작 · 배포 없음)."],
        ]}
      />
      <Message notice={notice} />
      <div style={{ display: "grid", gridTemplateColumns: "minmax(260px, 340px) 1fr", gap: 16, alignItems: "start" }}>
        <div>
          <form
            className="row"
            style={{ marginBottom: 12 }}
            onSubmit={(e) => {
              e.preventDefault();
              setQ(input);
              setPage(0);
            }}
          >
            <input value={input} onChange={(e) => setInput(e.target.value)} placeholder="몬스터 이름 또는 번호" style={{ flex: 1, minWidth: 0 }} />
            <button>검색</button>
          </form>
          <table>
            <thead>
              <tr>
                <th className="num">번호</th>
                <th>이름</th>
                <th className="num">레벨</th>
              </tr>
            </thead>
            <tbody>
              {slicePage(list, page, PAGE).map((m) => (
                <tr
                  key={m.id}
                  onClick={() => { setSel(m.id); setNotice(null); }}
                  style={{ cursor: "pointer", background: m.id === sel ? "var(--bg)" : undefined, fontWeight: m.id === sel ? 600 : undefined }}
                >
                  <td className="num">{m.id}</td>
                  <td>{m.name}</td>
                  <td className="num">{m.level}</td>
                </tr>
              ))}
              {meta && list.length === 0 && (
                <tr>
                  <td colSpan={3} className="muted">
                    맞는 몬스터가 없습니다.
                  </td>
                </tr>
              )}
            </tbody>
          </table>
          <Pager page={page} total={list.length} size={PAGE} onPage={setPage} />
        </div>
        <div style={{ minWidth: 0 }}>
          {sel == null && <p className="muted">왼쪽 목록에서 몬스터를 고르세요.</p>}
          {sel != null && table.error && <div className="msg error">{table.error}</div>}
          {sel != null && mon && table.data && (
            <Detail meta={meta} mon={mon} t={table.data} onSaved={(text) => { setNotice({ kind: "info", text }); table.reload(); }} onError={(e) => setNotice(toNotice(e))} />
          )}
        </div>
      </div>
    </>
  );
}

function Detail({ meta, mon, t, onSaved, onError }: { meta: MetaIndex | null; mon: MetaMonster; t: DropTable; onSaved: (text: string) => void; onError: (e: unknown) => void }) {
  return (
    <>
      <div className="section-title">
        <h3>
          {mon.name} <span className="muted">({mon.id} · Lv {mon.level})</span>
        </h3>
        <span className="muted">
          전체 드롭 배율 drop.mult = {t.dropMult}
          {t.dropMultOverridden ? "" : " (기본)"} · 콘텐츠 단계 {t.contentPhase}
        </span>
      </div>
      {t.groups.length === 0 && <p className="muted">드롭 없음 (data/drops.csv).</p>}
      {t.groups.map((g) => (
        <GroupTable key={`${t.monsterId}-${g.group}`} meta={meta} monsterId={t.monsterId} g={g} onSaved={onSaved} onError={onError} />
      ))}
    </>
  );
}

function GroupTable({ meta, monsterId, g, onSaved, onError }: { meta: MetaIndex | null; monsterId: number; g: DropGroupView; onSaved: (text: string) => void; onError: (e: unknown) => void }) {
  const sum = g.items.reduce((a, it) => a + it.rate, 0);
  return (
    <>
      <h3>
        그룹 {g.group}{" "}
        <span className="muted" style={{ fontWeight: 400 }}>
          · 그룹 확률 CSV {g.csvChance}
          {g.chanceOverridden ? ` → 운영값 ${g.chance}` : ""} · 실제 {pct(g.effectiveChance)} · 아이템 실제 합 {pct(sum)}
        </span>
      </h3>
      <table>
        <thead>
          <tr>
            <th>아이템</th>
            <th className="num">개수</th>
            <th className="num">CSV 확률</th>
            <th className="num">지금 실제 확률</th>
            <th>덮어씀</th>
            <th>확률 (%)</th>
            <th></th>
          </tr>
        </thead>
        <tbody>
          {g.items.map((it) => (
            <ItemRow key={it.itemId} meta={meta} monsterId={monsterId} group={g.group} it={it} onSaved={onSaved} onError={onError} />
          ))}
        </tbody>
      </table>
    </>
  );
}

function ItemRow({ meta, monsterId, group, it, onSaved, onError }: { meta: MetaIndex | null; monsterId: number; group: number; it: DropItemView; onSaved: (text: string) => void; onError: (e: unknown) => void }) {
  const [draft, setDraft] = useState("");
  const [busy, setBusy] = useState(false);
  const name = itemName(meta, it.itemId);
  const n = Number(draft);
  const bad = draft === "" || Number.isNaN(n) || n < 0 || n > 100;
  const path = `/drops/${monsterId}/${group}/${it.itemId}`;

  async function run(what: string, req: Promise<DropSaved>) {
    setBusy(true);
    try {
      const r = await req;
      setDraft("");
      onSaved(r.changes.length === 0 ? `${name}: 바뀐 값이 없습니다.` : `${name}: ${what} — ${r.changes.map((c) => `${c.key} ${c.oldValue ?? "CSV"} → ${c.newValue ?? "CSV"}`).join(", ")} (게임 서버 다시 읽기 명령 등록)`);
    } catch (e) {
      onError(e);
    } finally {
      setBusy(false);
    }
  }

  return (
    <tr>
      <td>
        <span className="label-ko">{name}</span>
        <span className="label-key">
          {it.itemId}
          {it.allowed ? "" : " · 2차 아이템 (지금 단계에선 안 나옴)"}
        </span>
      </td>
      <td className="num">{it.count === it.countMax ? it.count : `${it.count}~${it.countMax}`}</td>
      <td className="num">{pct(it.csvRate)}</td>
      <td className="num">
        {it.rate === 0 && it.weight === 0 ? <span className="badge bad">드롭 안 함</span> : pct(it.rate)}
      </td>
      <td>
        {it.weightOverridden ? (
          <span className="badge wait">weight {Number(it.weight.toFixed(6))}</span>
        ) : it.canRevert ? (
          <span className="badge wait">그룹 확률</span>
        ) : (
          <span className="muted">-</span>
        )}
      </td>
      <td>
        <span className="cell-actions">
          <input value={draft} onChange={(e) => setDraft(e.target.value.trim())} inputMode="decimal" placeholder={String(Number((it.rate * 100).toFixed(4)))} style={{ width: 90 }} aria-label="확률 %" />
          <button disabled={busy || bad} onClick={() => run(`확률 ${n}%`, api<DropSaved>(path, { method: "PUT", body: { percent: n } }))}>
            저장
          </button>
        </span>
      </td>
      <td>
        <span className="cell-actions">
          <button className="secondary" disabled={busy || (it.weightOverridden && it.weight === 0)} onClick={() => run("드롭 안 함", api<DropSaved>(path, { method: "PUT", body: { percent: 0 } }))}>
            드롭 안 함
          </button>
          {it.canRevert && (
            <button
              className="secondary"
              disabled={busy}
              onClick={() => {
                if (confirm(`${name} 운영값을 지워 drops.csv 값으로 되돌릴까요?`)) void run("되돌리기", api<DropSaved>(path, { method: "DELETE" }));
              }}
            >
              되돌리기
            </button>
          )}
        </span>
      </td>
    </tr>
  );
}
