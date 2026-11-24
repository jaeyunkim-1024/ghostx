# 내 PC → VM 관리자 서버 SSH 터널 (설계 06 §4-8: 유일한 관리 통로)
# 내 PC 의 localhost:7900 → VM 의 127.0.0.1:7900. 이 창을 켜 둔 동안만 연결됨 (Ctrl+C 로 종료).
# 그다음 admin-web 실행: cd admin-web; npm run dev → http://localhost:3000
#
# 사용:
#   .\deploy\admin-tunnel.ps1 -VmHost <VM 공인 IP 또는 도메인> -KeyPath <개인 키 경로>
#   .\deploy\admin-tunnel.ps1 -VmHost 1.2.3.4 -KeyPath $HOME\.ssh\ghostx_oci -User ubuntu
param(
    [Parameter(Mandatory = $true)][string]$VmHost,
    [Parameter(Mandatory = $true)][string]$KeyPath,
    [string]$User = "ubuntu",
    [int]$LocalPort = 7900
)

if (-not (Test-Path $KeyPath)) { Write-Error "개인 키가 없습니다: $KeyPath"; exit 1 }
if (-not (Get-Command ssh -ErrorAction SilentlyContinue)) { Write-Error "ssh 가 없습니다 (Windows 설정 → 선택적 기능 → OpenSSH 클라이언트)"; exit 1 }

Write-Host "터널 연결: localhost:$LocalPort → ${VmHost}:127.0.0.1:7900 (Ctrl+C 로 종료)"
# -N: 명령 실행 없이 포워딩만, ExitOnForwardFailure: 포트가 이미 쓰이면 바로 실패, ServerAlive: 끊김 감지
ssh -N -i $KeyPath `
    -o ExitOnForwardFailure=yes -o ServerAliveInterval=30 -o ServerAliveCountMax=3 `
    -L "${LocalPort}:127.0.0.1:7900" "$User@$VmHost"
