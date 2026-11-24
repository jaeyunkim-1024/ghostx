"use client";

import { ApiError } from "@/lib/api";

export type Notice = { kind: "error" | "info"; text: string } | null;

export function toNotice(e: unknown): Notice {
  if (e instanceof ApiError) return { kind: "error", text: e.message };
  return { kind: "error", text: e instanceof Error ? e.message : String(e) };
}

export function Message({ notice }: { notice: Notice }) {
  if (!notice) return null;
  return <div className={`msg ${notice.kind}`}>{notice.text}</div>;
}

export function CommandStatus({ status }: { status: number }) {
  const cls = status === 1 ? "ok" : status === 2 ? "bad" : "wait";
  const label = status === 1 ? "완료" : status === 2 ? "실패" : "대기";
  return <span className={`badge ${cls}`}>{label}</span>;
}
