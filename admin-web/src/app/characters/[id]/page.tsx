"use client";

import Link from "next/link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { api, CharacterDetail, CommandView, formatDate, formatPlayTime, Meta } from "@/lib/api";
import { useApiData } from "@/lib/useApiData";
import { Message, Notice, toNotice } from "@/components/Message";
import CommandTable from "@/components/CommandTable";

/**
 * 캐릭터 상세 + 변경 명령 (이동·이름 변경·아이템 지급).
 * 캐릭터 데이터는 관리자 서버가 직접 쓰지 않고 server_command 로 게임 서버에 맡긴다 → 5초 안에 처리, 아래 명령 기록에서 결과 확인.
 */
export default function CharacterPage() {
  const { id } = useParams<{ id: string }>();
  const detail = useApiData<CharacterDetail>(`/characters/${id}`);
  const commands = useApiData<CommandView[]>(`/commands?charId=${id}&limit=20`);
  const { data: meta } = useApiData<Meta>("/meta");
  const data = detail.data;
  const cmds = commands.data ?? [];
  const [notice, setNotice] = useState<Notice>(null);

  const [mapId, setMapId] = useState(1);
  const [newName, setNewName] = useState("");
  const [pickedItem, setPickedItem] = useState<number | null>(null);
  const [count, setCount] = useState(1);
  const itemId = pickedItem ?? meta?.items[0]?.id ?? 0;
  const setItemId = setPickedItem;

  async function command(label: string, path: string, body: unknown) {
    try {
      const r = await api<{ cmdId: number }>(`/characters/${id}/${path}`, { method: "POST", body });
      setNotice({ kind: "info", text: `${label} 명령 #${r.cmdId} 을 넣었습니다. 게임 서버가 5초 안에 처리합니다.` });
      commands.reload();
    } catch (e) {
      setNotice(toNotice(e));
    }
  }

  if (!data) return <Message notice={detail.error ? { kind: "error", text: detail.error } : notice} />;
  const c = data.character;
  const towns = meta?.maps.filter((m) => m.kind === "town") ?? [];
  const selectedItem = meta?.items.find((i) => i.id === itemId);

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
          Lv {c.level} · {c.exp.toLocaleString()}
        </span>
        <span className="k">소지금</span>
        <span>{c.gold.toLocaleString()}원</span>
        <span className="k">BP</span>
        <span>{c.bp.toLocaleString()}</span>
        <span className="k">HP · GP</span>
        <span>
          {c.hp} · {c.mp}
        </span>
        <span className="k">위치</span>
        <span className="mono">
          맵 {c.mapId} ({c.posX.toFixed(1)}, {c.posZ.toFixed(1)})
        </span>
        <span className="k">플레이 시간</span>
        <span>{formatPlayTime(c.playSeconds)}</span>
      </div>

      {!c.deletedAt && (
        <div className="panel">
          <h3 style={{ marginTop: 0 }}>명령</h3>
          <div className="row" style={{ marginBottom: 10 }}>
            <select value={mapId} onChange={(e) => setMapId(Number(e.target.value))}>
              {towns.map((m) => (
                <option key={m.id} value={m.id}>
                  {m.id} {m.name}
                </option>
              ))}
            </select>
            <button onClick={() => command("이동", "move", { mapId })}>마을로 이동</button>
          </div>
          <div className="row" style={{ marginBottom: 10 }}>
            <input value={newName} onChange={(e) => setNewName(e.target.value)} placeholder="새 이름 (한글·영문·숫자 2~12자)" style={{ width: 240 }} />
            <button disabled={newName.trim().length < 2} onClick={() => command("이름 변경", "rename", { name: newName.trim() })}>
              이름 변경
            </button>
          </div>
          <div className="row">
            <select value={itemId} onChange={(e) => setItemId(Number(e.target.value))}>
              {meta?.items.map((i) => (
                <option key={i.id} value={i.id}>
                  {i.id} {i.name}
                </option>
              ))}
            </select>
            <input
              type="number"
              min={1}
              max={selectedItem?.stack ?? 1}
              value={count}
              onChange={(e) => setCount(Number(e.target.value))}
              style={{ width: 80 }}
            />
            <button disabled={!itemId || count < 1} onClick={() => command("아이템 지급", "grant-item", { itemId, count })}>
              아이템 지급
            </button>
            {selectedItem && <span className="muted">한 번에 최대 {selectedItem.stack}개</span>}
          </div>
        </div>
      )}

      <h3>아이템</h3>
      <table>
        <thead>
          <tr>
            <th>위치</th>
            <th className="num">칸</th>
            <th>아이템</th>
            <th className="num">개수</th>
            <th className="num">강화</th>
          </tr>
        </thead>
        <tbody>
          {data.items.map((i) => (
            <tr key={i.itemUid}>
              <td>{i.container === 1 ? "장비" : i.container === 0 ? "가방" : "창고"}</td>
              <td className="num">{i.slot}</td>
              <td>
                {i.itemName ?? "?"} <span className="muted mono">{i.itemId}</span>
              </td>
              <td className="num">{i.count}</td>
              <td className="num">{i.enhance}</td>
            </tr>
          ))}
        </tbody>
      </table>

      <h3>이 캐릭터의 명령</h3>
      <CommandTable rows={cmds} />
    </>
  );
}
