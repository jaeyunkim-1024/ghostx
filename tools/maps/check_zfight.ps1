# z-fighting 린트 (data/maps/README.md "z-fighting 금지"). 게임 맵을 조립과 같은 분리를 적용한 상태로 검사.
# 사용: powershell -File tools/maps/check_zfight.ps1 [맵번호 ...]   — 겹침이 남으면 종료 코드 1
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Set-Location $repo
python tools/maps/zfight_lint.py --fixed --detail @args
exit $LASTEXITCODE
