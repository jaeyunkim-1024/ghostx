"use client";

import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { api, ApiError } from "@/lib/api";

const LINKS = [
  { href: "/", label: "계정" },
  { href: "/characters", label: "캐릭터" },
  { href: "/invites", label: "초대 코드" },
  { href: "/notices", label: "공지사항" },
  { href: "/feedback", label: "피드백" },
  { href: "/commands", label: "명령 기록" },
  { href: "/overrides", label: "운영값" },
  { href: "/monsters", label: "몬스터 BP · 드롭" },
  { href: "/drops", label: "몬스터 드롭" },
  { href: "/missions", label: "미션 보정" },
  { href: "/char-stats", label: "캐릭터 스탯" },
];

/** 왼쪽 메뉴 + 로그인 확인 (안 돼 있으면 /login 으로). /login 은 메뉴 없이 */
export default function Shell({ children }: { children: React.ReactNode }) {
  const path = usePathname();
  const router = useRouter();
  const [me, setMe] = useState<string | null>(null);

  useEffect(() => {
    if (path === "/login") return;
    let alive = true;
    api<{ loginId: string }>("/auth/me").then(
      (m) => alive && setMe(m.loginId),
      (e: unknown) => {
        if (alive && e instanceof ApiError && e.status === 401) router.replace("/login");
      },
    );
    return () => {
      alive = false;
    };
  }, [path, router]);

  if (path === "/login") return <>{children}</>;

  async function logout() {
    await api("/auth/logout", { method: "POST" }).catch(() => {});
    router.push("/login");
  }

  return (
    <div className="shell">
      <nav className="nav">
        <h1>GhostX 관리</h1>
        {LINKS.map((l) => {
          const active = l.href === "/" ? path === "/" || path.startsWith("/accounts") : path.startsWith(l.href);
          return (
            <Link key={l.href} href={l.href} className={active ? "active" : ""}>
              {l.label}
            </Link>
          );
        })}
        <div className="spacer" />
        {me && <div className="who">{me} 로그인</div>}
        <Link href="/password">비밀번호 변경</Link>
        <button className="secondary" onClick={logout}>
          로그아웃
        </button>
      </nav>
      <main>{children}</main>
    </div>
  );
}
