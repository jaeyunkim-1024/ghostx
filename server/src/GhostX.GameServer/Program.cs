using GhostX.GameServer;

// GhostX.GameServer — TCP 7777 소켓 서버 (설계 06 §3·§4). W5: 프레임·세션·Hello/Auth·하트비트. W6~: 틱 루프·룸
//   필수 설정(환경변수): ConnectionStrings__GhostX, Jwt__Key (API 와 같은 값) — 로컬은 `. deploy/dev-env.ps1`
//   선택: GameServer__Bind (기본 0.0.0.0), GameServer__Port (기본 7777), Data__Dir
return await GameServerApp.RunAsync(args);
