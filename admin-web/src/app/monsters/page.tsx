"use client";

import { useState } from "react";
import { api, Override } from "@/lib/api";
import { useApiData } from "@/lib/useApiData";
import { itemName, matches, MetaIndex, MetaMonster, useMeta } from "@/lib/meta";
import { Message, Notice, toNotice } from "@/components/Message";
import { Help, MiniPic, Pager, Pic, slicePage } from "@/components/Ui";

type Tab = "bp" | "drop";
type Save = (k: string, v: string) => Promise<boolean>;
type Remove = (k: string) => Promise<boolean>;

/**
 * 몬스터별 처치 BP (A4) · 드롭 확률 · 리스폰 (A7⑥) — 몬스터 그림 카드 n×m + 검색 + 페이징.
 * 그림 = 02.Content/00.Blender 변환 모델 렌더 (관리자 서버 /admin/icons/monster). 없으면 빈 자리.
 * 기본값 = data/monsters.csv · drops.csv, 저장하면 운영값 bp.{몬스터}.min/max · drop.{몬스터}.g{그룹} · respawn.{몬스터} 로 덮어씀 + 게임 서버 다시 읽기.
 */
export default function MonstersPage() {
  const { meta } = useMeta();
  const overrides = useApiData<Override[]>("/overrides");
  const ov = new Map((overrides.data ?? []).map((o) => [o.key, o.value]));
  const [tab, setTab] = useState<Tab>("bp");
  const [input, setInput] = useState("");
  const [q, setQ] = useState("");
  const [only, setOnly] = useState<"" | "boss" | "changed" | "drops">("");
  const [page, setPage] = useState(0);
  const [notice, setNotice] = useState<Notice>(null);
  const size = tab === "bp" ? 24 : 12;

  const changed = (m: MetaMonster) =>
    tab === "bp"
      ? ov.has(`bp.${m.id}.min`) || ov.has(`bp.${m.id}.max`)
      : ov.has(`respawn.${m.id}`) || m.drops.some((g) => ov.has(`drop.${m.id}.g${g.group}`));
  const list = (meta?.monsters ?? []).filter(
    (m) =>
      matches(q, m.id, m.name) &&
      (only !== "boss" || m.boss) &&
      (only !== "changed" || changed(m)) &&
      (only !== "drops" || m.drops.length > 0),
  );

  const save: Save = async (k, v) => {
    try {
      await api(`/overrides/${encodeURIComponent(k)}`, { method: "PUT", body: { value: Number(v) } });
      setNotice({ kind: "info", text: `${k} = ${v} 저장 (게임 서버 다시 읽기 명령 등록)` });
      overrides.reload();
      return true;
    } catch (e) {
      setNotice(toNotice(e));
      return false;
    }
  };
  const remove: Remove = async (k) => {
    try {
      await api(`/overrides/${encodeURIComponent(k)}`, { method: "DELETE" });
      setNotice({ kind: "info", text: `${k} → CSV 기본값` });
      overrides.reload();
      return true;
    } catch (e) {
      setNotice(toNotice(e));
      return false;
    }
  };

  return (
    <>
      <h2>몬스터 BP · 드롭 · 리스폰</h2>
      <Help
        items={[
          ["처치 BP", "처치하면 경험치를 받는 사람(막타 + 30m 안 파티원)이 각자 최소~최대 사이에서 랜덤으로 받습니다 (PvP 없음 — BP 는 사냥).", `전체 배율 bp.mult = ${ov.get("bp.mult") ?? 1}${ov.has("bp.mult") ? "" : " (기본)"}`],
          ["드롭 확률", "그룹마다 확률(0~1)로 굴려 맞으면 그 그룹 아이템 중 하나가 나옵니다. 운영값은 그룹 확률을 바꿉니다.", `그 위에 전체 배율 drop.mult = ${ov.get("drop.mult") ?? 1}`],
          ["리스폰", "기본 = monsters.csv 초 (맵 배치에 원작 값이 따로 있으면 그것). 운영값을 넣으면 그 몬스터 전부 이 초로.", `그 위에 전체 배율 respawn.mult = ${ov.get("respawn.mult") ?? 1}`],
          ["바로 반영", "저장 · 기본값으로 하면 게임 서버에 다시 읽기 명령이 같이 들어갑니다 (재시작 없음)."],
        ]}
      />
      <Message notice={notice} />
      <div className="tabs">
        <button className={tab === "bp" ? "on" : ""} onClick={() => { setTab("bp"); setPage(0); }}>
          처치 BP
        </button>
        <button className={tab === "drop" ? "on" : ""} onClick={() => { setTab("drop"); setPage(0); }}>
          드롭 · 리스폰
        </button>
      </div>
      <form
        className="row"
        style={{ marginBottom: 12 }}
        onSubmit={(e) => {
          e.preventDefault();
          setQ(input);
          setPage(0);
        }}
      >
        <input value={input} onChange={(e) => setInput(e.target.value)} placeholder="몬스터 이름 또는 번호" style={{ width: 240 }} />
        <select value={only} onChange={(e) => { setOnly(e.target.value as typeof only); setPage(0); }}>
          <option value="">전체</option>
          <option value="boss">보스만</option>
          <option value="changed">운영값 바꾼 것만</option>
          {tab === "drop" && <option value="drops">드롭 있는 것만</option>}
        </select>
        <button>검색</button>
        <span className="muted">{list.length.toLocaleString()}마리</span>
      </form>
      <div className="cards" style={{ ["--card-w" as string]: tab === "bp" ? "190px" : "300px" }}>
        {slicePage(list, page, size).map((m) =>
          tab === "bp" ? (
            <BpCard key={m.id} m={m} ov={ov} save={save} remove={remove} />
          ) : (
            <DropCard key={m.id} meta={meta} m={m} ov={ov} save={save} remove={remove} />
          ),
        )}
      </div>
      {meta && list.length === 0 && <p className="muted">맞는 몬스터가 없습니다.</p>}
      <Pager page={page} total={list.length} size={size} onPage={setPage} />
    </>
  );
}

function Head({ m }: { m: MetaMonster }) {
  return (
    <>
      <div className="pic">
        <Pic kind="monster" id={m.id} has={m.icon} alt={m.name} />
        {m.boss && <span className="tag">보스</span>}
      </div>
      <div className="name">{m.name}</div>
      <div className="id">
        {m.id} · Lv {m.level}
        {m.phase === 2 ? " · 2차" : ""}
      </div>
    </>
  );
}

/** A4: 몬스터별 처치 BP 카드 */
function BpCard({ m, ov, save, remove }: { m: MetaMonster; ov: Map<string, number>; save: Save; remove: Remove }) {
  const kMin = `bp.${m.id}.min`, kMax = `bp.${m.id}.max`;
  const curMin = ov.get(kMin), curMax = ov.get(kMax);
  const [dMin, setMin] = useState<string | null>(null);
  const [dMax, setMax] = useState<string | null>(null);
  const vMin = dMin ?? String(curMin ?? m.bpMin);
  const vMax = dMax ?? String(curMax ?? m.bpMax);
  const bad = vMin === "" || vMax === "" || !/^\d+$/.test(vMin) || !/^\d+$/.test(vMax) || Number(vMin) > Number(vMax);
  const changed = vMin !== String(curMin ?? m.bpMin) || vMax !== String(curMax ?? m.bpMax);
  return (
    <div className="card">
      <Head m={m} />
      <div className="kv">
        <span className="k">기본 BP</span>
        <span className="v">
          {m.bpMin} ~ {m.bpMax}
        </span>
        <span className="k">운영값</span>
        <span className="v">{curMin != null || curMax != null ? `${curMin ?? m.bpMin} ~ ${curMax ?? m.bpMax}` : "없음"}</span>
      </div>
      <div className="two muted" style={{ fontSize: 11, marginBottom: -4 }}>
        <span>최소</span>
        <span>최대</span>
      </div>
      <div className="two">
        <input value={vMin} onChange={(e) => setMin(e.target.value.trim())} inputMode="numeric" aria-label="최소" title="최소" />
        <input value={vMax} onChange={(e) => setMax(e.target.value.trim())} inputMode="numeric" aria-label="최대" title="최대" />
      </div>
      <div className="acts">
        <button
          disabled={bad || !changed}
          onClick={async () => {
            // 최소를 올리면 최대부터, 최대를 내리면 최소부터 저장해야 서버 검사(min ≤ max)를 통과
            const order: [string, string][] = Number(vMin) > Number(curMax ?? m.bpMax) ? [[kMax, vMax], [kMin, vMin]] : [[kMin, vMin], [kMax, vMax]];
            for (const [k, v] of order) if (!(await save(k, v))) return;
            setMin(null); setMax(null);
          }}
        >
          저장
        </button>
        {(curMin != null || curMax != null) && (
          <button
            className="secondary"
            onClick={async () => {
              if (!confirm(`${m.name} BP 를 CSV 기본값(${m.bpMin}~${m.bpMax})으로 되돌릴까요?`)) return;
              if (curMin != null) await remove(kMin);
              if (curMax != null) await remove(kMax);
              setMin(null); setMax(null);
            }}
          >
            기본값으로
          </button>
        )}
      </div>
    </div>
  );
}

/** A7⑥: 드롭 그룹 확률 · 리스폰 카드 */
function DropCard({ meta, m, ov, save, remove }: { meta: MetaIndex | null; m: MetaMonster; ov: Map<string, number>; save: Save; remove: Remove }) {
  const kRes = `respawn.${m.id}`;
  const curRes = ov.get(kRes);
  const [draft, setDraft] = useState<Record<string, string>>({});
  const val = (k: string, base: number) => draft[k] ?? String(ov.get(k) ?? base);
  const setV = (k: string, v: string) => setDraft({ ...draft, [k]: v.trim() });
  const resV = val(kRes, m.respawn);
  return (
    <div className="card">
      <div style={{ display: "grid", gridTemplateColumns: "96px 1fr", gap: 10 }}>
        <div className="pic">
          <Pic kind="monster" id={m.id} has={m.icon} alt={m.name} />
        </div>
        <div style={{ display: "flex", flexDirection: "column", gap: 4, minWidth: 0 }}>
          <div className="name">
            {m.name} {m.boss && <span className="badge wait">보스</span>}
          </div>
          <div className="id">
            {m.id} · Lv {m.level}
          </div>
          <div className="kv">
            <span className="k">리스폰</span>
            <span className="v">
              기본 {m.respawn}초{curRes != null ? ` → ${curRes}초` : ""}
            </span>
          </div>
          <div className="row" style={{ gap: 6, flexWrap: "nowrap" }}>
            <input value={resV} onChange={(e) => setV(kRes, e.target.value)} inputMode="decimal" style={{ width: 80 }} aria-label="리스폰 초" />
            <button
              style={{ padding: "4px 10px", fontSize: 12 }}
              disabled={resV === String(curRes ?? m.respawn) || Number.isNaN(Number(resV)) || Number(resV) < 0}
              onClick={async () => { if (await save(kRes, resV)) setDraft({}); }}
            >
              저장
            </button>
            {curRes != null && (
              <button className="secondary" style={{ padding: "4px 10px", fontSize: 12 }} onClick={async () => { if (confirm(`${m.name} 리스폰을 기본값으로?`) && (await remove(kRes))) setDraft({}); }}>
                기본
              </button>
            )}
          </div>
        </div>
      </div>
      {m.drops.length === 0 && <div className="drop muted">드롭 없음 (drops.csv)</div>}
      {m.drops.map((g) => {
        const k = `drop.${m.id}.g${g.group}`;
        const cur = ov.get(k);
        const v = val(k, g.chance);
        const total = g.items.reduce((a, it) => a + it.weight, 0);
        return (
          <div className="drop" key={g.group}>
            <div className="row" style={{ gap: 6, flexWrap: "nowrap" }}>
              <span className="nowrap">
                그룹 {g.group} · 기본 {g.chance}
                {cur != null ? ` → ${cur}` : ""}
              </span>
              <input value={v} onChange={(e) => setV(k, e.target.value)} inputMode="decimal" style={{ width: 70, marginLeft: "auto" }} aria-label="드롭 확률" />
              <button
                style={{ padding: "4px 10px", fontSize: 12 }}
                disabled={v === String(cur ?? g.chance) || Number.isNaN(Number(v)) || Number(v) < 0 || Number(v) > 1}
                onClick={async () => { if (await save(k, v)) setDraft({}); }}
              >
                저장
              </button>
              {cur != null && (
                <button className="secondary" style={{ padding: "4px 10px", fontSize: 12 }} onClick={async () => { if (confirm(`그룹 ${g.group} 확률을 기본값으로?`) && (await remove(k))) setDraft({}); }}>
                  기본
                </button>
              )}
            </div>
            <div className="items">
              {g.items.map((it) => {
                const title = `${itemName(meta, it.itemId)} ×${it.count === it.countMax ? it.count : `${it.count}~${it.countMax}`} (${Math.round((it.weight / Math.max(1, total)) * 100)}%)`;
                return <MiniPic key={it.itemId} kind="item" id={it.itemId} has={!!meta?.itemById.get(it.itemId)?.icon} title={title} />;
              })}
            </div>
          </div>
        );
      })}
    </div>
  );
}
