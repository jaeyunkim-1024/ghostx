import type { components } from "./api-types";

/** 관리자 서버 OpenAPI 에서 생성한 타입 (npm run gen:api) */
export type Schemas = components["schemas"];
export type AccountRow = Schemas["AccountRow"];
export type AccountDetail = Schemas["AccountDetail"];
export type CharacterRow = Schemas["CharacterRow"];
export type CharacterDetail = Schemas["CharacterDetail"];
export type CommandView = Schemas["CommandView"];
export type Override = Schemas["Override"];
export type Meta = Schemas["Meta"];
export type Page<T> = { items: T[]; total: number; page: number; size: number };

export class ApiError extends Error {
  constructor(public status: number, public code: string, message: string) {
    super(message);
  }
}

/** 브라우저에서 /api/admin/* (Route Handler) 호출. 401 이면 Shell 이 로그인 화면으로 보냄 */
export async function api<T>(path: string, init?: { method?: string; body?: unknown }): Promise<T> {
  const res = await fetch(`/api/admin${path}`, {
    method: init?.method ?? "GET",
    headers: init?.body === undefined ? undefined : { "content-type": "application/json" },
    body: init?.body === undefined ? undefined : JSON.stringify(init.body),
    cache: "no-store",
  });
  const text = await res.text();
  const data = text ? JSON.parse(text) : undefined;
  if (!res.ok) throw new ApiError(res.status, data?.code ?? "error", data?.message ?? `요청 실패 (${res.status})`);
  return data as T;
}

export const COMMAND_STATUS = ["대기", "완료", "실패"] as const;

export function formatDate(v?: string | null): string {
  if (!v) return "-";
  return v.replace("T", " ").slice(0, 19);
}

export function formatPlayTime(sec: number): string {
  const h = Math.floor(sec / 3600);
  const m = Math.floor((sec % 3600) / 60);
  return h > 0 ? `${h}시간 ${m}분` : `${m}분`;
}
