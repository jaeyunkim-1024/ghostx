"use client";

import Link from "next/link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { api, CharacterDetail, CharacterRow, CharStatRow, CommandPage, formatDate, formatPlayTime, ItemRow, n, TitlesView } from "@/lib/api";
import { useApiData } from "@/lib/useApiData";
import { CONTAINER, FAMILY, GRADE, itemClass, MAP_KIND, mapName, MetaIndex, useMeta } from "@/lib/meta";
import { Message, Notice, toNotice } from "@/components/Message";
import CommandTable from "@/components/CommandTable";
import { Pager, Pic, PickEntry, PickModal, Picker, slicePage } from "@/components/Ui";

const ITEM_PAGE = 24; // 6 × 4 카드
const STAT_NAMES = ["힘", "기", "체", "속", "인"];

/**
 * 캐릭터 상세 + 변경 명령.
 * 캐릭터 데이터는 관리자 서버가 직접 쓰지 않고 server_command 로 게임 서버에 맡긴다 (접속 중이면 바로, 아니면 DB) → 5초 안에 처리, 아래 명령 기록에서 결과 확인.
 * 삭제 · 복구만 관리자 서버가 DB 에 직접 (접속 안 한 캐릭터만).
 */
export default function CharacterPage() {
  const { id } = useParams<{ id: string }>();
  const detail = useApiData<CharacterDetail>(`/characters/${id}`);
  const [cmdPage, setCmdPage] = useState(0);
  const commands = useApiData<CommandPage>(`/commands?charId=${id}&page=${cmdPage}&size=10`);
  const { meta } = useMeta();
  const data = detail.data;
  const [notice, setNotice] = useState<Notice>(null);

  async function command(label: string, path: string, body: unknown) {
    try {
      const r = await api<{ cmdId: number }>(`/characters/${id}/${path}`, { method: "POST", body });
      setNotice({ kind: "info", text: `${label} 명령 #${r.cmdId} 을 넣었습니다. 게임 서버가 5초 안에 처리합니다 (아래 명령 기록에서 결과 확인).` });
      commands.reload();
      setTimeout(() => { detail.reload(); commands.reload(); }, 6000);
    } catch (e) {
      setNotice(toNotice(e));
    }
  }

  async function direct(path: string, body: unknown) {
    try {
      const r = await api<{ cmdId: number; result: string }>(`/characters/${id}/${path}`, { method: "POST", body });
      setNotice({ kind: "info", text: `${r.result} (기록 #${r.cmdId})` });
      detail.reload();
      commands.reload();
    } catch (e) {
      setNotice(toNotice(e));
    }
  }

  if (!data) return <Message notice={detail.error ? { kind: "error", text: detail.error } : notice} />;
  const c = data.character;

  return (
    <>
      <h2>
        {c.name ?? "(이름 해제됨)"} <span className="muted">#{c.charId}</span>
      </h2>
      <Message notice={notice} />

      <div className="panel grid2">
        <span className="k">계정</span>
        <span>
          <Link href={`/accounts/${c.accountId}`}>{c.accountEmail}</Link>
        </span>
        <span className="k">상태</span>
        <span>
          {c.online ? <span className="badge wait">접속 중</span> : <span className="badge">오프라인</span>}{" "}
          {c.deletedAt && <span className="badge bad">삭제 {formatDate(c.deletedAt)}</span>}
        </span>
        <span className="k">성별 · 외형</span>
        <span>
          {c.gender === 0 ? "남" : "여"} · {c.appearanceId}
        </span>
        <span className="k">레벨 · 경험치</span>
        <span>
          Lv {c.level} · {n(c.exp)}
          {meta?.expNeed?.[c.level] != null && <span className="muted"> / 다음 레벨 {n(meta.expNeed[c.level])}</span>}
        </span>
        <span className="k">소지금</span>
        <span>{n(c.gold)}원</span>
        <span className="k">BP</span>
        <span>{n(c.bp)}</span>
        <span className="k">HP · GP</span>
        <span>
          {c.hp} · {c.mp}
        </span>
        {c.stats.length === 5 && (
          <>
            <span className="k">스탯</span>
            <span>{c.stats.map((v, i) => `${STAT_NAMES[i]} ${v}`).join(" · ")}</span>
          </>
        )}
        <span className="k">위치</span>
        <span>
          {mapName(meta, c.mapId)} <span className="muted mono">({c.posX.toFixed(1)}, {c.posZ.toFixed(1)}) · 맵 번호 {c.mapId}</span>
        </span>
        <span className="k">플레이 시간</span>
        <span>{formatPlayTime(c.playSeconds)}</span>
      </div>

      {!c.deletedAt && (
        <>
          <MovePanel meta={meta} c={c} command={command} />
          <GrantPanel meta={meta} command={command} />
          <TitlePanel charId={id} command={command} />
          <EditPanel key={`${c.level}-${c.exp}-${c.gold}-${c.bp}-${c.stats.join(",")}`} meta={meta} c={c} command={command} />
          <MailPanel meta={meta} command={command} />
        </>
      )}
      <DangerPanel c={c} direct={direct} />

      <Items meta={meta} items={data.items} deleted={!!c.deletedAt} command={command} />

      <h3>이 캐릭터의 명령 기록</h3>
      <CommandTable rows={commands.data?.items ?? []} />
      {commands.data && <Pager page={cmdPage} total={commands.data.total} size={commands.data.size} onPage={setCmdPage} />}
    </>
  );
}

type Cmd = (label: string, path: string, body: unknown) => Promise<void>;

/**
 * A1 · A7②: 마을 · 필드로 이동(오프라인도), 던전(미션)은 접속 중 · 혼자일 때만.
 * 12-03: 기본 선택 = 이 캐릭터의 지금 위치(DB character.map_id — 게임 서버가 맵 이동 · 저장 때 씀). 마을 · 필드면 필드 칸, 미션 맵이면 미션 · 맵 칸.
 * 미션 이동 = 2단 선택: ① 미션 → ② 그 미션 안의 맵 (data/mission_maps.csv 중 maps.csv 에 조립된 던전 맵 — GET /admin/meta missions[].enterMaps)
 */
function MovePanel({ meta, c, command }: { meta: MetaIndex | null; c: CharacterRow; command: Cmd }) {
  const shared = meta?.maps.filter((m) => m.kind === "town" || m.kind === "field") ?? [];
  const missions = meta?.missions ?? [];
  const hereShared = shared.some((m) => m.id === c.mapId);
  const hereMission = missions.find((m) => m.maps.includes(c.mapId));
  const [mapId, setMapId] = useState<number | null>(null);
  const [missionId, setMissionId] = useState<number | null>(null);
  const [missionMapId, setMissionMapId] = useState<number | null>(null);
  const [newName, setNewName] = useState("");
  const pickMap = mapId ?? (hereShared ? c.mapId : shared[0]?.id ?? 0);
  const pickMission = missionId ?? hereMission?.id ?? missions[0]?.id ?? 0;
  const mission = missions.find((m) => m.id === pickMission);
  const roomIds = mission?.enterMaps ?? [];
  const pickRoom = missionMapId ?? (mission && mission.id === hereMission?.id && roomIds.includes(c.mapId) ? c.mapId : roomIds[0] ?? 0);
  return (
    <div className="panel">
      <div className="section-title">
        <h3>이동 · 이름</h3>
        <span className="muted">접속 중이면 카운트다운 뒤 바로 이동, 오프라인이면 다음 접속 위치만 바꿈</span>
      </div>
      <div className="row" style={{ marginBottom: 10 }}>
        <select value={pickMap} onChange={(e) => setMapId(Number(e.target.value))} style={{ minWidth: 260 }}>
          {(["town", "field"] as const).map((k) => (
            <optgroup key={k} label={MAP_KIND[k]}>
              {shared.filter((m) => m.kind === k).map((m) => (
                <option key={m.id} value={m.id}>
                  {m.name}
                </option>
              ))}
            </optgroup>
          ))}
        </select>
        <button onClick={() => command(`${mapName(meta, pickMap)}(으)로 이동`, "move", { mapId: pickMap })}>마을 · 필드로 이동</button>
        {meta && !hereShared && <span className="muted">지금 위치 {mapName(meta, c.mapId)} 은 마을 · 필드가 아님{hereMission ? " (미션 맵 — 아래 미션 칸에 선택됨)" : ""}</span>}
      </div>
      <div className="row" style={{ marginBottom: 10 }}>
        <select
          value={pickMission}
          onChange={(e) => {
            setMissionId(Number(e.target.value));
            setMissionMapId(null);
          }}
          style={{ minWidth: 260 }}
        >
          {missions.map((m) => (
            <option key={m.id} value={m.id}>
              {m.title} (Lv {m.level}{m.phase === 2 ? " · 2차" : ""})
            </option>
          ))}
        </select>
        <select value={pickRoom} onChange={(e) => setMissionMapId(Number(e.target.value))} disabled={roomIds.length === 0} style={{ minWidth: 220 }}>
          {roomIds.length === 0 && <option value={0}>들어갈 수 있는 맵 없음 (조립 전)</option>}
          {roomIds.map((r) => (
            <option key={r} value={r}>
              {mapName(meta, r)} · {r}
            </option>
          ))}
        </select>
        <button
          disabled={!c.online || roomIds.length === 0}
          onClick={() => command(`${mission?.title ?? "미션"} ${mapName(meta, pickRoom)}(으)로 이동`, "mission", { missionId: pickMission, mapId: pickRoom })}
        >
          던전(미션)으로 이동
        </button>
        {!c.online && <span className="muted">접속 중일 때만 (던전 = 파티 인스턴스라 오프라인 위치로 저장 안 됨)</span>}
      </div>
      <div className="row">
        <input value={newName} onChange={(e) => setNewName(e.target.value)} placeholder="새 이름 (한글·영문·숫자 2~12자)" style={{ width: 260 }} />
        <button disabled={newName.trim().length < 2} onClick={() => command("이름 변경", "rename", { name: newName.trim() })}>
          이름 변경
        </button>
      </div>
    </div>
  );
}

function GrantPanel({ meta, command }: { meta: MetaIndex | null; command: Cmd }) {
  const [itemId, setItemId] = useState<number | null>(null);
  const [count, setCount] = useState(1);
  const item = itemId != null ? meta?.itemById.get(itemId) : undefined;
  return (
    <div className="panel">
      <div className="section-title">
        <h3>아이템 지급</h3>
        <span className="muted">가방 빈 칸에 넣음 (가득 차면 실패)</span>
      </div>
      <div className="row">
        <Picker meta={meta} kind="item" value={itemId} onChange={setItemId} />
        <input type="number" min={1} max={item?.stack ?? 1} value={count} onChange={(e) => setCount(Number(e.target.value))} style={{ width: 90 }} />
        <button disabled={!itemId || count < 1} onClick={() => command(`${item?.name ?? "아이템"} ×${count} 지급`, "grant-item", { itemId, count })}>
          아이템 지급
        </button>
        {item && <span className="muted">한 번에 최대 {item.stack}개</span>}
      </div>
    </div>
  );
}

/** 명예칭호 지급 · 장착 · 회수 (2026-11-30) — titles.csv 이름으로 검색해 고름. 게임 서버가 처리(접속 중이면 바로, 아니면 다음 접속 때) */
function TitlePanel({ charId, command }: { charId: string; command: Cmd }) {
  const view = useApiData<TitlesView>(`/characters/${charId}/titles`);
  const [q, setQ] = useState("");
  const [pick, setPick] = useState<number | null>(null);
  const [equip, setEquip] = useState(true);
  const v = view.data;
  const run = async (label: string, path: string, body: unknown) => {
    await command(label, path, body);
    setTimeout(() => view.reload(), 6000);
  };
  if (!v) return <div className="panel"><h3>명예칭호</h3><p className="muted">{view.error ?? "읽는 중…"}</p></div>;
  const owned = new Set(v.owned.map((t) => t.titleId));
  const needle = q.trim();
  const matches = v.all.filter((t) => !needle || t.name.includes(needle) || String(t.id).includes(needle));
  const picked = pick != null ? v.all.find((t) => t.id === pick) : undefined;
  const titleName = (id: number) => v.all.find((t) => t.id === id)?.name ?? `칭호 ${id} (titles.csv 에 없음)`;
  return (
    <div className="panel">
      <div className="section-title">
        <h3>명예칭호</h3>
        <span className="muted">
          장착 중: {v.current ? <b>{titleName(v.current)}</b> : "없음"} · 가진 칭호 {v.owned.length}개 · 목록이 가득 차면 대기열로 (게임과 같은 규칙)
        </span>
      </div>
      <div className="row" style={{ marginBottom: 10 }}>
        <input value={q} onChange={(e) => setQ(e.target.value)} placeholder="칭호 이름 또는 번호로 검색 (예: GM)" style={{ width: 240 }} />
        <select value={pick ?? ""} onChange={(e) => setPick(e.target.value ? Number(e.target.value) : null)} style={{ minWidth: 300 }}>
          <option value="">칭호 고르기 ({matches.length}개)</option>
          {matches.map((t) => (
            <option key={t.id} value={t.id} disabled={owned.has(t.id) && !equip}>
              {t.name} · {t.id}{owned.has(t.id) ? " (가지고 있음)" : ""}
            </option>
          ))}
        </select>
        <label className="row" style={{ gap: 4 }}>
          <input type="checkbox" checked={equip} onChange={(e) => setEquip(e.target.checked)} /> 같이 장착
        </label>
        <button
          disabled={!picked || (owned.has(picked.id) && (!equip || v.current === picked.id))}
          onClick={() => {
            if (!picked) return;
            const has = owned.has(picked.id);
            if (confirm(`${picked.name} 을(를) ${has ? "장착" : equip ? "지급하고 장착" : "지급"}할까요?`))
              void run(`명예칭호 ${picked.name} ${has ? "장착" : "지급"}`, has ? "titles/equip" : "titles/grant", has ? { titleId: picked.id } : { titleId: picked.id, equip });
          }}
        >
          {picked && owned.has(picked.id) ? "장착" : "지급"}
        </button>
      </div>
      {picked && (
        <p className="muted" style={{ marginTop: 0 }}>
          {picked.explain || "얻는 조건 없음"} · 능력치(옵션종류:값) <span className="mono">{picked.ability || "없음"}</span>
          {picked.unique ? " · 원작 서버 전체 한 명 칭호" : ""}
        </p>
      )}
      {v.owned.length === 0 ? (
        <p className="muted">가진 칭호가 없습니다.</p>
      ) : (
        <table>
          <thead>
            <tr>
              <th>칭호</th>
              <th>상태</th>
              <th>받은 때</th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            {v.owned.map((t) => {
              const name = t.name ?? titleName(t.titleId);
              const cur = v.current === t.titleId;
              return (
                <tr key={t.titleId}>
                  <td>
                    {name} <span className="muted mono">{t.titleId}</span>
                  </td>
                  <td>{cur ? <span className="badge ok">장착 중</span> : t.standby ? <span className="badge wait">대기열</span> : <span className="badge">목록</span>}</td>
                  <td>{formatDate(t.createdAt)}</td>
                  <td className="row" style={{ gap: 6 }}>
                    {cur ? (
                      <button className="secondary" onClick={() => void run("명예칭호 장착 해제", "titles/equip", { titleId: 0 })}>
                        해제
                      </button>
                    ) : (
                      <button className="secondary" disabled={t.standby} title={t.standby ? "대기열 칭호는 장착할 수 없음" : ""} onClick={() => void run(`명예칭호 ${name} 장착`, "titles/equip", { titleId: t.titleId })}>
                        장착
                      </button>
                    )}
                    <button
                      className="danger"
                      onClick={() => {
                        if (confirm(`${name} 을(를) 회수할까요?${cur ? " (장착 중 — 해제됨)" : ""}`)) void run(`명예칭호 ${name} 회수`, `titles/${t.titleId}/remove`, {});
                      }}
                    >
                      회수
                    </button>
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      )}
    </div>
  );
}

/** A7⑤: 레벨 · 경험치 · 소지금(원) · BP · 스탯 직접 수정 (바꾼 칸만 보냄, 최종 검사는 게임 서버) */
function EditPanel({ meta, c, command }: { meta: MetaIndex | null; c: CharacterRow; command: Cmd }) {
  const stats = useApiData<CharStatRow[]>("/char-stats");
  const eff = (k: string) => stats.data?.find((r) => r.key === k)?.effective ?? null;
  const [f, setF] = useState({
    level: String(c.level), exp: String(c.exp), gold: String(c.gold), bp: String(c.bp),
    stats: c.stats.length === 5 ? c.stats.map(String) : ["", "", "", "", ""],
  });
  const lv = Number(f.level);
  const need = meta?.expNeed?.[lv];
  const start = eff("start_stat"), sp = eff("start_points"), ppl = eff("points_per_level");
  const total = sp != null && ppl != null && lv >= 1 ? sp + ppl * (lv - 1) : null;
  const spent = start != null && f.stats.every((s) => s !== "") ? f.stats.reduce((a, s) => a + Number(s) - start, 0) : null;
  const left = total != null && spent != null ? total - spent : null;

  const body: Record<string, unknown> = {};
  if (f.level !== String(c.level)) body.level = lv;
  if (f.exp !== String(c.exp)) body.exp = Number(f.exp);
  if (f.gold !== String(c.gold)) body.gold = Number(f.gold);
  if (f.bp !== String(c.bp)) body.bp = Number(f.bp);
  if (c.stats.length === 5 && f.stats.some((s, i) => s !== String(c.stats[i]))) body.stats = f.stats.map(Number);
  const changed = Object.keys(body).length > 0;
  const bad =
    [f.level, f.exp, f.gold, f.bp, ...f.stats].some((s) => s !== "" && !/^\d+$/.test(s)) ||
    lv < 1 || (meta?.maxLevel != null && meta.maxLevel > 0 && lv > meta.maxLevel) ||
    (need != null && Number(f.exp) >= need) || (left != null && left < 0);

  return (
    <div className="panel">
      <div className="section-title">
        <h3>캐릭터 값 수정</h3>
        <span className="muted">바꾼 칸만 보냄 · 접속 중이면 바로 반영(HP · 정보창 다시)</span>
      </div>
      <div className="form-grid">
        <label>
          레벨 (1~{meta?.maxLevel ?? "?"})
          <input value={f.level} onChange={(e) => setF({ ...f, level: e.target.value.trim() })} inputMode="numeric" />
        </label>
        <label>
          경험치 {need != null ? `(0~${n(need - 1)})` : ""}
          <input value={f.exp} onChange={(e) => setF({ ...f, exp: e.target.value.trim() })} inputMode="numeric" />
        </label>
        <label>
          소지금(원)
          <input value={f.gold} onChange={(e) => setF({ ...f, gold: e.target.value.trim() })} inputMode="numeric" />
        </label>
        <label>
          BP
          <input value={f.bp} onChange={(e) => setF({ ...f, bp: e.target.value.trim() })} inputMode="numeric" />
        </label>
        {STAT_NAMES.map((s, i) => (
          <label key={s}>
            {s} {start != null ? `(${start} 이상)` : ""}
            <input
              value={f.stats[i]}
              disabled={c.stats.length !== 5}
              onChange={(e) => setF({ ...f, stats: f.stats.map((v, j) => (j === i ? e.target.value.trim() : v)) })}
              inputMode="numeric"
            />
          </label>
        ))}
      </div>
      <div className="row" style={{ marginTop: 10 }}>
        <button
          disabled={!changed || bad}
          onClick={() => {
            if (confirm(`캐릭터 값을 바꿀까요?\n${Object.entries(body).map(([k, v]) => `${k} = ${Array.isArray(v) ? v.join("/") : v}`).join("\n")}`))
              void command("캐릭터 값 수정", "edit", body);
          }}
        >
          값 저장
        </button>
        {total != null && (
          <span className={left != null && left < 0 ? "msg error" : "muted"} style={{ margin: 0 }}>
            레벨 {lv} 총 스탯 포인트 {total} · 분배 {spent ?? "-"} · 남음 {left ?? "-"}
            {left != null && left < 0 ? " — 스탯을 낮추거나 레벨을 올리세요" : ""}
          </span>
        )}
      </div>
    </div>
  );
}

/** A7④: 우편(쪽지)으로 보상 — 보낸 사람 「관리자」, 받는 사람이 쪽지 창에서 [받기] */
function MailPanel({ meta, command }: { meta: MetaIndex | null; command: Cmd }) {
  const [text, setText] = useState("");
  const [itemId, setItemId] = useState<number | null>(null);
  const [count, setCount] = useState(1);
  const item = itemId != null ? meta?.itemById.get(itemId) : undefined;
  return (
    <div className="panel">
      <div className="section-title">
        <h3>우편으로 보상 보내기</h3>
        <span className="muted">게임 쪽지함으로 · 글만 3일 / 아이템 31일 보관 (원작) · 받은 함 50통이 차면 실패</span>
      </div>
      <div className="row" style={{ alignItems: "flex-start" }}>
        <textarea
          value={text}
          onChange={(e) => setText(e.target.value)}
          placeholder="우편 내용 (200자까지)"
          maxLength={200}
          rows={3}
          style={{ width: 420, background: "var(--bg)", color: "var(--text)", border: "1px solid var(--line)", borderRadius: 6, padding: 8, font: "inherit" }}
        />
        <div style={{ display: "flex", flexDirection: "column", gap: 8 }}>
          <div className="row">
            <Picker meta={meta} kind="item" value={itemId} onChange={setItemId} placeholder="첨부 아이템 (없으면 글만)" />
            {itemId != null && (
              <>
                <input type="number" min={1} max={item?.stack ?? 1} value={count} onChange={(e) => setCount(Number(e.target.value))} style={{ width: 80 }} />
                <button className="secondary" onClick={() => setItemId(null)}>
                  첨부 빼기
                </button>
              </>
            )}
          </div>
          <div className="row">
            <button
              disabled={text.trim().length === 0}
              onClick={() => {
                if (confirm(`우편을 보낼까요?${item ? `\n첨부: ${item.name} ×${count}` : ""}`))
                  void command("우편 보상", "mail", itemId != null ? { text: text.trim(), itemId, count } : { text: text.trim() });
              }}
            >
              우편 보내기
            </button>
            <span className="muted">{text.length}/200</span>
          </div>
        </div>
      </div>
    </div>
  );
}

function DangerPanel({ c, direct }: { c: CharacterRow; direct: (path: string, body: unknown) => Promise<void> }) {
  const [name, setName] = useState("");
  return (
    <div className="panel danger-zone">
      <div className="section-title">
        <h3>캐릭터 삭제 · 복구</h3>
        <span className="muted">게임 삭제 규칙 그대로 — 슬롯 비움, 이름은 7일 뒤 풀림 · 접속 중 · 크루 소속이면 안 됨</span>
      </div>
      {c.deletedAt ? (
        <div className="row">
          {c.name == null && <input value={name} onChange={(e) => setName(e.target.value)} placeholder="새 이름 (이름이 풀려서 필요)" style={{ width: 240 }} />}
          <button
            disabled={c.name == null && name.trim().length < 2}
            onClick={() => {
              if (confirm("이 캐릭터를 복구할까요? (빈 슬롯 중 가장 앞)")) void direct("restore", c.name == null ? { name: name.trim() } : {});
            }}
          >
            캐릭터 복구
          </button>
          {c.accountStatus === 2 && <span className="muted">계정이 삭제 상태 — 계정 화면에서 먼저 복구</span>}
        </div>
      ) : (
        <button
          className="danger"
          disabled={c.online}
          onClick={() => {
            if (confirm(`${c.name} 을(를) 삭제할까요?\n슬롯이 비고 이름은 7일 뒤 풀립니다. (복구 가능)`)) void direct("delete", {});
          }}
        >
          캐릭터 삭제{c.online ? " (접속 중 — 먼저 접속 끊기)" : ""}
        </button>
      )}
    </div>
  );
}

/** A2: 아이템 = 원작 아이콘 카드 n×m 그리드 + 페이징 + 위치별 탭, 카드마다 회수 · 삭제 · 강화 (A7④) */
function Items({ meta, items, deleted, command }: { meta: MetaIndex | null; items: ItemRow[]; deleted: boolean; command: Cmd }) {
  const [tab, setTab] = useState<number | null>(null);
  const [page, setPage] = useState(0);
  const rows = items.filter((i) => tab == null || i.container === tab);
  const tabs = [null, ...[1, 0, 2, 3].filter((k) => items.some((i) => i.container === k))];
  return (
    <>
      <div className="section-title" style={{ marginTop: 24 }}>
        <h3>아이템</h3>
        <span className="muted">{items.length}칸 · 그림 = 게임과 같은 원작 아이콘</span>
      </div>
      {!deleted && <RevokePanel meta={meta} items={items} command={command} />}
      <div className="tabs">
        {tabs.map((k) => (
          <button key={String(k)} className={tab === k ? "on" : ""} onClick={() => { setTab(k); setPage(0); }}>
            {k == null ? "전체" : CONTAINER[k] ?? `칸 ${k}`} {k == null ? items.length : items.filter((i) => i.container === k).length}
          </button>
        ))}
      </div>
      <div className="cards" style={{ ["--card-w" as string]: "170px" }}>
        {slicePage(rows, page, ITEM_PAGE).map((i) => (
          <ItemCard key={i.itemUid} meta={meta} i={i} deleted={deleted} command={command} />
        ))}
      </div>
      {rows.length === 0 && <p className="muted">아이템이 없습니다.</p>}
      <Pager page={page} total={rows.length} size={ITEM_PAGE} onPage={setPage} />
    </>
  );
}

/** A8: 회수할 아이템 고르기 — 같은 고르기 팝업(이 캐릭터가 가진 칸만, 위치별 탭) → 개수 → 회수 / 칸 삭제 */
function RevokePanel({ meta, items, command }: { meta: MetaIndex | null; items: ItemRow[]; command: Cmd }) {
  const [open, setOpen] = useState(false);
  const [picked, setPicked] = useState<ItemRow | null>(null);
  const [count, setCount] = useState(1);
  const entries: PickEntry[] = items
    .filter((i) => !(i.container === 1 && i.slot === 0)) // 활성 요괴병기는 회수 불가
    .map((i) => {
      const def = meta?.itemById.get(i.itemId);
      return {
        key: String(i.itemUid),
        id: i.itemId,
        name: def?.name ?? i.itemName ?? `아이템 ${i.itemId}`,
        icon: !!def?.icon,
        cls: itemClass(def),
        lines: [`${CONTAINER[i.container] ?? `칸 ${i.container}`} ${i.slot}`, `개수 ${i.count}`, i.enhance ? `강화 ${i.enhance}` : ""].filter(Boolean),
        tab: ["all", `c${i.container}`],
        tag: `${CONTAINER[i.container] ?? i.container} ${i.slot}`,
        count: i.count,
      };
    });
  const tabs = [{ key: "all", label: "전체" }, ...[1, 0, 2, 3].map((k) => ({ key: `c${k}`, label: CONTAINER[k] }))];
  const name = picked ? meta?.itemById.get(picked.itemId)?.name ?? picked.itemName ?? `아이템 ${picked.itemId}` : "";
  return (
    <div className="panel">
      <div className="qty-row">
        <b>아이템 회수</b>
        {picked ? (
          <span className="picked">
            {name} <span className="muted">· {CONTAINER[picked.container]} {picked.slot} · 가진 개수 {picked.count}</span>
            <button className="secondary" style={{ padding: "2px 8px" }} onClick={() => setOpen(true)}>
              바꾸기
            </button>
          </span>
        ) : (
          <button className="secondary" onClick={() => setOpen(true)}>
            회수할 아이템 고르기…
          </button>
        )}
        {picked && (
          <>
            <input type="number" min={1} max={picked.count} value={count} onChange={(e) => setCount(Number(e.target.value))} style={{ width: 90 }} />
            <button
              disabled={count < 1 || count > picked.count}
              onClick={() => {
                if (confirm(`${name} ×${count} 을(를) 회수할까요? (되돌릴 수 없음)`)) void command(`${name} ×${count} 회수`, `items/${picked.itemUid}/remove`, { count });
              }}
            >
              회수
            </button>
            <button
              className="danger"
              onClick={() => {
                if (confirm(`${name} 칸(×${picked.count})을 통째로 삭제할까요? (되돌릴 수 없음)`)) void command(`${name} 삭제`, `items/${picked.itemUid}/remove`, {});
              }}
            >
              칸 삭제
            </button>
          </>
        )}
        <span className="muted">아래 카드의 [회수] · [삭제] 와 같음 · 활성 요괴병기는 안 됨</span>
      </div>
      {open && (
        <PickModal
          title="회수할 아이템 고르기"
          kind="item"
          entries={entries}
          tabs={tabs}
          note="이 캐릭터가 가진 칸만 보입니다."
          onPick={(e) => { const it = items.find((x) => String(x.itemUid) === e.key) ?? null; setPicked(it); setCount(1); setOpen(false); }}
          onClose={() => setOpen(false)}
        />
      )}
    </div>
  );
}

function ItemCard({ meta, i, deleted, command }: { meta: MetaIndex | null; i: ItemRow; deleted: boolean; command: Cmd }) {
  const def = meta?.itemById.get(i.itemId);
  const name = def?.name ?? i.itemName ?? `아이템 ${i.itemId} (표에 없음)`;
  const kind = itemClass(def);
  const activeWeapon = i.container === 1 && i.slot === 0;
  return (
    <div className="card">
      <div className="pic">
        <Pic kind="item" id={i.itemId} has={!!def?.icon} alt={name} />
        <span className="tag">
          {CONTAINER[i.container] ?? `칸 ${i.container}`} {i.slot}
        </span>
        {i.count > 1 && <span className="cnt">×{i.count}</span>}
      </div>
      <div className="name">{name}</div>
      <div className="id">{i.itemId}</div>
      <div className="kv">
        <span className="k">종류</span>
        <span className="v">{kind}</span>
        {def?.type === "weapon" && def.family > 0 && (
          <>
            <span className="k">계열</span>
            <span className="v">{FAMILY[def.family] ?? def.family}</span>
          </>
        )}
        {def != null && def.grade > 0 && (
          <>
            <span className="k">등급</span>
            <span className="v">{GRADE[def.grade] ?? def.grade}</span>
          </>
        )}
        {def != null && def.level > 0 && (
          <>
            <span className="k">레벨</span>
            <span className="v">{def.level}</span>
          </>
        )}
        <span className="k">개수</span>
        <span className="v">
          {i.count}
          {def ? ` / ${def.stack}` : ""}
        </span>
        <span className="k">강화</span>
        <span className="v">{i.enhance}</span>
        {def?.origin && (
          <>
            <span className="k">출처</span>
            <span className="v">{def.origin === "RM" ? "리메이크" : def.origin === "CN" ? "중국판" : "한국판"}</span>
          </>
        )}
      </div>
      {!deleted && (
        <div className="acts">
          <button
            className="secondary"
            disabled={activeWeapon}
            title={activeWeapon ? "장착 중인 활성 요괴병기는 회수할 수 없음" : ""}
            onClick={() => {
              const v = i.count > 1 ? prompt(`${name} 몇 개를 회수할까요? (1~${i.count})`, "1") : "1";
              if (v == null) return;
              const cnt = Number(v);
              if (!Number.isInteger(cnt) || cnt < 1 || cnt > i.count) return alert(`1~${i.count} 사이 정수를 넣으세요.`);
              if (confirm(`${name} ×${cnt} 을(를) 회수할까요? (되돌릴 수 없음)`)) void command(`${name} ×${cnt} 회수`, `items/${i.itemUid}/remove`, { count: cnt });
            }}
          >
            회수
          </button>
          <button
            className="danger"
            disabled={activeWeapon}
            onClick={() => {
              if (confirm(`${name} 칸(×${i.count})을 통째로 삭제할까요? (되돌릴 수 없음)`)) void command(`${name} 삭제`, `items/${i.itemUid}/remove`, {});
            }}
          >
            삭제
          </button>
          <button
            className="secondary"
            onClick={() => {
              const v = prompt(`${name} 강화 값 (0~100, 지금 ${i.enhance})`, String(i.enhance));
              if (v == null) return;
              const e = Number(v);
              if (!Number.isInteger(e) || e < 0 || e > 100) return alert("0~100 사이 정수를 넣으세요.");
              void command(`${name} 강화 ${i.enhance}→${e}`, `items/${i.itemUid}/enhance`, { enhance: e });
            }}
          >
            강화
          </button>
        </div>
      )}
    </div>
  );
}
