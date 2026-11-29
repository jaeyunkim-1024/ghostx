# syntax=docker/dockerfile:1
# GhostX 관리자 서버 (Spring Boot / Kotlin, 127.0.0.1:7900) 컨테이너 이미지 — DEPLOY 2026-11-30
#   빌드 컨텍스트 = 리포 루트(또는 VM 의 /opt/ghostx/releases/<커밋>). 허용 목록 = admin.Dockerfile.dockerignore
#   application.yml 이 server.address 127.0.0.1 · port 7900 → 운영 compose 는 network_mode: host 라 VM 밖에서는 안 보임(내 PC 에서 deploy/admin-tunnel.ps1 로만)
#   DB 계정은 실행 환경변수 SPRING_DATASOURCE_USERNAME / SPRING_DATASOURCE_PASSWORD (/etc/ghostx/app.env), data/*.csv 는 /data 읽기 전용 마운트(GX_DATA_DIR)
#   arm64(오라클 A1) · amd64 둘 다 같은 파일로 빌드됨 (eclipse-temurin 공식 이미지가 다중 아키텍처)

FROM eclipse-temurin:21-jdk AS build
WORKDIR /src/admin-server
# 1) Gradle 래퍼 + 빌드 스크립트 먼저 (의존성 층 캐시)
COPY admin-server/gradlew admin-server/settings.gradle.kts admin-server/build.gradle.kts ./
COPY admin-server/gradle/ gradle/
# 윈도우에서 체크아웃하면 gradlew 가 CRLF 일 수 있음 → LF 로 (VM 은 git archive 라 원래 LF)
RUN sed -i 's/\r$//' gradlew && chmod +x gradlew && ./gradlew --no-daemon -q dependencies > /dev/null
# 2) 소스 → 실행 jar (테스트는 로컬 개발에서 — 운영 빌드는 jar 만)
COPY admin-server/src/ src/
RUN ./gradlew --no-daemon -q bootJar -x test \
 && cp "$(ls build/libs/*.jar | grep -v -- '-plain.jar' | head -n 1)" /admin-server.jar

FROM eclipse-temurin:21-jre AS final
# 설계 §4-6: 관리자 서버 메모리 ~400MB → 힙 384MB 상한 (A1 12GB 라 여유, 예전 systemd 파일과 같은 값)
ENV TZ=Asia/Seoul \
    LANG=C.UTF-8 \
    JAVA_TOOL_OPTIONS="-Xmx384m -Dfile.encoding=UTF-8 -Duser.timezone=Asia/Seoul" \
    GX_DATA_DIR=/data
WORKDIR /app
COPY --from=build /admin-server.jar /app/admin-server.jar
# 루트 아님 (temurin 이미지에는 정해진 일반 사용자가 없어 만듦)
RUN useradd --system --uid 1655 --no-create-home --shell /usr/sbin/nologin gxadmin
USER 1655
EXPOSE 7900
ENTRYPOINT ["java", "-jar", "/app/admin-server.jar"]
