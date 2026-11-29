"use client";

import { useEffect, useState } from "react";
import { api, Meta } from "./api";

export type MetaItem = Meta["items"][number];
export type MetaMonster = Meta["monsters"][number];
export type MetaMap = Meta["maps"][number];

/**
 * GET /admin/meta 한 번만 읽어 화면들이 같이 씀 (아이템 3천여 · 몬스터 957 · 맵 446 · 드롭 — 크니까 화면마다 다시 받지 않음).
 * setState 는 promise 콜백에서만 (React 19 lint).
 */
let cache: Meta | null = null;
let pending: Promise<Meta> | null = null;

export type MetaIndex = Meta & {
  itemById: Map<number, MetaItem>;
  monsterById: Map<number, MetaMonster>;
  mapById: Map<number, MetaMap>;
};

function index(m: Meta): MetaIndex {
  return {
    ...m,
    itemById: new Map(m.items.map((i) => [i.id, i])),
    monsterById: new Map(m.monsters.map((x) => [x.id, x])),
    mapById: new Map(m.maps.map((x) => [x.id, x])),
  };
}
let indexed: MetaIndex | null = null;

export function useMeta(): { meta: MetaIndex | null; error?: string } {
  const [state, setState] = useState<{ meta: MetaIndex | null; error?: string }>({ meta: indexed });
  useEffect(() => {
    if (indexed) return;
    let alive = true;
    pending ??= api<Meta>("/meta");
    pending.then(
      (m) => {
        cache = m;
        indexed ??= index(cache);
        if (alive) setState({ meta: indexed });
      },
      (e: unknown) => {
        pending = null;
        if (alive) setState({ meta: null, error: e instanceof Error ? e.message : String(e) });
      },
    );
    return () => {
      alive = false;
    };
  }, []);
  return state;
}

/** 맵 종류 한글 */
export const MAP_KIND: Record<string, string> = { town: "마을", field: "필드", dungeon: "던전" };

/** A1: 맵 번호 대신 맵 이름 (모르는 번호면 「맵 번호」 그대로 — 지어내지 않음) */
export function mapName(meta: MetaIndex | null, id: number | null | undefined): string {
  if (id == null) return "-";
  const m = meta?.mapById.get(id);
  return m ? m.name : `맵 ${id}`;
}

export function itemName(meta: MetaIndex | null, id: number | null | undefined): string {
  if (id == null) return "-";
  return meta?.itemById.get(id)?.name ?? `아이템 ${id}`;
}

export function monsterName(meta: MetaIndex | null, id: number): string {
  return meta?.monsterById.get(id)?.name ?? `몬스터 ${id}`;
}

/** 아이템 type (items.csv 머리 설명) → 한글 */
export const ITEM_TYPE: Record<string, string> = {
  consumable: "소비", weapon: "요괴병기", armor: "방어구", accessory: "장신구", material: "재료", revive: "부활",
  cube: "큐브", soul: "요혼", seed: "GX-Seed", costume: "의상", gear: "장비", etc: "기타",
};

/** 원작 고유 장비 등급 (data/tuning.csv enchant.durability 주석: 2 고급 · 3 희귀 · 4 궁극 · 5 전설, 1 = 일반) */
export const GRADE: Record<number, string> = { 1: "일반", 2: "고급", 3: "희귀", 4: "궁극", 5: "전설" };

/** 아이템 칸 container → 위치 이름 (게임 서버: 0 가방 1 장비 2 창고 3 요괴병기 창고) */
export const CONTAINER: Record<number, string> = { 0: "가방", 1: "장비", 2: "창고", 3: "요괴병기 창고" };

/** 요괴병기 계열 (data/families.csv) */
export const FAMILY: Record<number, string> = { 1: "세검", 2: "이도", 3: "대검", 4: "탑승", 5: "너클" };

/** 검색 (이름 일부 · 번호) */
export function matches(q: string, id: number, name: string): boolean {
  const s = q.trim().toLowerCase();
  if (!s) return true;
  return String(id).includes(s) || name.toLowerCase().includes(s);
}
