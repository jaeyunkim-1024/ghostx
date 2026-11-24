import type { Metadata } from "next";
import { Suspense } from "react";
import "./globals.css";
import Shell from "@/components/Shell";

export const metadata: Metadata = {
  title: "GhostX 관리",
  description: "GhostX 관리자 대시보드 (내 PC 전용)",
};

export default function RootLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  return (
    <html lang="ko">
      <body>
        {/* 경로·파라미터를 읽는 클라이언트 화면이라 Suspense 안에서 (Next 16 prerender 규칙) */}
        <Suspense fallback={null}>
          <Shell>{children}</Shell>
        </Suspense>
      </body>
    </html>
  );
}
