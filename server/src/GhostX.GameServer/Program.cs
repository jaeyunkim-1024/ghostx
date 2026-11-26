using GhostX.GameServer;

// GhostX.GameServer — TCP 7777 소켓 서버 (설계 06 §3·§4). W5: 프레임·세션·Hello/Auth·하트비트. W6~: 틱 루프·룸
//   필수 설정(환경변수): ConnectionStrings__GhostX, Jwt__Key (API 와 같은 값) — 로컬은 `. deploy/dev-env.ps1`
//   선택: GameServer__Bind (기본 0.0.0.0), GameServer__Port (기본 7777), Data__Dir
//   Docker 로 실행: deploy/game-start.ps1 (deploy/README.md "게임 서버 컨테이너")
// 한글 로그가 Windows 콘솔(기본 CP949)에서 깨지지 않게 UTF-8 로 출력. 리눅스 컨테이너는 원래 UTF-8 이라 같은 결과
try { Console.OutputEncoding = System.Text.Encoding.UTF8; }
catch (IOException) { /* 콘솔 창 없이 실행(출력 리다이렉트 등) — 출력은 그대로 UTF-8 스트림 */ }
return await GameServerApp.RunAsync(args);
