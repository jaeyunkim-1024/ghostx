# 원작 전투 UI 그림 — 사용 중단 (2026-11-25)

사용자 결정: "동작·액션·상호작용은 다 원본 따라가. 그외 그래픽·디자인·렌더는 내가 설정한대로 개선."

- `Editor/CombatUiImporter.cs` : 원작 combo.png · atkd_num_*.png 를 Resources 로 복사하던 반입기 (메뉴 'GhostX/Client/전투 UI 그림 반입' + 컴파일 때 자동 반입). Assets 밖으로 옮겨 더 이상 컴파일·실행되지 않음.
- `Art/CombatUI/` : 반입돼 있던 원작 그림. 빌드에 들어가지 않게 Assets 밖으로 옮김.
- 클라 `Client/Town/CombatArt.cs` 는 남겨 두되 `UseOriginalArt = false` 로 항상 null → `TownHud` 가 프로젝트 글꼴·팔레트로 그림.
- 콤보 세기·리셋, CRITICAL 표시, 데미지 종류 구분, 이름표 정보 구성은 원작 규칙 그대로 유지.
