package io.ghostx.admin

import org.springframework.boot.autoconfigure.SpringBootApplication
import org.springframework.boot.context.properties.ConfigurationPropertiesScan
import org.springframework.boot.runApplication

/**
 * GhostX 관리자 서버 (설계 06 §4-8).
 * 게임 서버와 직접 통신하지 않는다 — account·admin_account·live_override 는 직접 쓰고,
 * 캐릭터 데이터 변경은 항상 server_command 대기열에 넣어 게임 서버에 맡긴다 (§2-3).
 */
@SpringBootApplication
@ConfigurationPropertiesScan
class AdminServerApplication

fun main(args: Array<String>) {
	runApplication<AdminServerApplication>(*args)
}
