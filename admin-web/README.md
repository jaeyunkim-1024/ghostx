# admin-web

GhostX 관리자 대시보드 (설계 06 §4-8, W16). Next.js 16 (App Router) · React 19 · TypeScript. **내 PC 에서만** 실행.

브라우저(localhost:3000) → Next Route Handler `/api/admin/*`(서버 쪽) → 관리자 서버 `http://127.0.0.1:7900`
(VM 이면 `deploy/admin-tunnel.ps1` 로 SSH 터널을 먼저 연다). 다른 주소면 환경변수 `GX_ADMIN_API`.

```powershell
npm install
npm run dev            # http://localhost:3000
npm run gen:api        # 관리자 서버가 켜져 있을 때: /v3/api-docs → src/lib/api-types.ts
npm run gen:api:file   # 서버 없이: 저장해 둔 openapi.json → src/lib/api-types.ts
npm run lint; npm run build
```

화면: 로그인 · 계정(검색·이름·비밀번호·비활성화·킥) · 캐릭터(이동·이름 변경·아이템 지급) · 명령 기록(5초마다 갱신) · 운영값 · 관리자 비밀번호 변경.
캐릭터 변경은 명령 대기열(server_command)에 들어가고 게임 서버가 5초 안에 처리한다 — 결과는 명령 기록에서 확인.
