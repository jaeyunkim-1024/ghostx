"use client";

import { useCallback, useEffect, useState } from "react";
import { api, ApiError } from "./api";

type State<T> = { path: string | null; data?: T; error?: string };

/**
 * GET 한 번 + 다시 읽기. path 가 바뀌면 새로 읽는다 (null 이면 읽지 않음).
 * setState 는 promise 콜백에서만 (React 19 lint: 이펙트 안 동기 setState 금지).
 */
export function useApiData<T>(path: string | null) {
  const [state, setState] = useState<State<T>>({ path: null });
  const [tick, setTick] = useState(0);

  useEffect(() => {
    if (!path) return;
    let alive = true;
    api<T>(path).then(
      (data) => alive && setState({ path, data }),
      (e: unknown) => alive && setState((s) => ({ ...s, path, error: e instanceof ApiError ? e.message : String(e) })),
    );
    return () => {
      alive = false;
    };
  }, [path, tick]);

  const reload = useCallback(() => setTick((t) => t + 1), []);
  // path 가 바뀐 직후에는 이전 데이터를 보여 주지 않음
  const current = state.path === path ? state : { path, data: undefined, error: undefined };
  return { data: current.data, error: current.error, reload };
}
