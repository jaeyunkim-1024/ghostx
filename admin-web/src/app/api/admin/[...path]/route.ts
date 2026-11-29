import type { NextRequest } from "next/server";

/**
 * 브라우저 → (이 Route Handler, 서버 쪽) → 관리자 서버 (설계 06 §4-8).
 * 관리자 서버는 127.0.0.1:7900 에만 뜨고, VM 에서는 SSH 터널(deploy/admin-tunnel.ps1)로 내 PC 의 7900 에 연결된다.
 * 세션 쿠키(GXADMIN)는 그대로 주고받는다.
 */
const UPSTREAM = process.env.GX_ADMIN_API ?? "http://127.0.0.1:7900";

async function relay(req: NextRequest, ctx: RouteContext<"/api/admin/[...path]">) {
  const { path } = await ctx.params;
  const url = `${UPSTREAM}/admin/${path.map(encodeURIComponent).join("/")}${req.nextUrl.search}`;

  const headers = new Headers();
  const cookie = req.headers.get("cookie");
  if (cookie) headers.set("cookie", cookie);
  const contentType = req.headers.get("content-type");
  if (contentType) headers.set("content-type", contentType);

  const body = req.method === "GET" || req.method === "HEAD" ? undefined : await req.arrayBuffer();

  let res: Response;
  try {
    res = await fetch(url, { method: req.method, headers, body, redirect: "manual", cache: "no-store" });
  } catch {
    return Response.json(
      { code: "upstream_down", message: "관리자 서버(7900)에 연결할 수 없습니다. 운영이면 deploy-server.ps1 -Status 로 관리자 컨테이너를, 로컬이면 관리자 서버 실행을 확인하세요." },
      { status: 502 },
    );
  }

  const out = new Headers();
  const resType = res.headers.get("content-type");
  if (resType) out.set("content-type", resType);
  // 그림(/admin/icons)은 관리자 서버가 private 1일 캐시를 줌 → 그대로 넘겨 쪽 넘길 때 다시 받지 않게
  const cacheControl = res.headers.get("cache-control");
  if (cacheControl) out.set("cache-control", cacheControl);
  for (const c of res.headers.getSetCookie()) out.append("set-cookie", c);
  const payload = res.status === 204 ? null : await res.arrayBuffer();
  return new Response(payload, { status: res.status, headers: out });
}

export { relay as GET, relay as POST, relay as PUT, relay as PATCH, relay as DELETE };
