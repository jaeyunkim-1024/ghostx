package io.ghostx.admin.settings

import io.ghostx.admin.command.CommandType
import io.ghostx.admin.command.ServerCommands
import io.ghostx.admin.meta.GameMeta
import io.ghostx.admin.web.badRequest
import io.ghostx.admin.web.notFound
import org.springframework.jdbc.core.simple.JdbcClient
import org.springframework.transaction.annotation.Transactional
import org.springframework.web.bind.annotation.DeleteMapping
import org.springframework.web.bind.annotation.GetMapping
import org.springframework.web.bind.annotation.PathVariable
import org.springframework.web.bind.annotation.PutMapping
import org.springframework.web.bind.annotation.RequestBody
import org.springframework.web.bind.annotation.RequestMapping
import org.springframework.web.bind.annotation.RequestParam
import org.springframework.web.bind.annotation.RestController
import java.nio.file.Files
import java.security.Principal

/**
 * 캐릭터 스탯 계수 (data/char_stats.csv) 를 대시보드에서 조작 — 2026-11-28 사용자 결정 S1 (08-결정_답변_2026-11-28.md).
 * 기존 운영값과 같은 방식: csv = 기본값, live_override 에 "stat.{열 이름}" 줄이 있으면 덮어씀,
 * 바꾸면 SETTINGS_RELOAD 명령을 같이 넣어 게임 서버가 재시작 없이 다시 읽음(접속 중 캐릭터 능력치 · 정보창도 다시 보냄).
 * 이력 = live_override_log (migration 018). 허용 범위 = 게임 서버 Shared CharStatsDef.Spec 과 같아야 함.
 */
@RestController
@RequestMapping("/admin/char-stats")
class CharStatsController(
	private val jdbc: JdbcClient,
	private val commands: ServerCommands,
	private val meta: GameMeta,
	private val log: OverrideLog,
) {
	data class Spec(val key: String, val min: Double, val max: Double, val integer: Boolean, val desc: String) {
		/** 화면에 크게 보일 한글 이름 (A5 — 키는 작게) */
		val label: String get() = LABELS[key] ?: key
	}
	data class Row(
		val key: String, val label: String, val desc: String, val min: Double, val max: Double, val integer: Boolean,
		/** char_stats.csv 값 */
		val defaultValue: Double?,
		/** 운영값 (없으면 null) */
		val override: Double?,
		/** 지금 게임이 쓰는 값 = override ?: default */
		val effective: Double?,
	)
	data class ValueRequest(val value: Double)
	data class Saved(val key: String, val value: Double?, val reloadCommandId: Long)

	@GetMapping
	fun list(): List<Row> {
		val defaults = defaults()
		val overrides = jdbc.sql("SELECT setting_key, value FROM live_override WHERE setting_key LIKE 'stat.%'")
			.query { rs, _ -> rs.getString(1).removePrefix(PREFIX) to rs.getDouble(2) }.list().toMap()
		return SPEC.map { s ->
			val d = defaults[s.key]; val o = overrides[s.key]
			Row(s.key, s.label, s.desc, s.min, s.max, s.integer, d, o, o ?: d)
		}
	}

	@PutMapping("/{key}")
	@Transactional
	fun put(@PathVariable key: String, @RequestBody req: ValueRequest, principal: Principal?): Saved {
		val s = spec(key)
		val v = req.value
		if (!v.isFinite()) badRequest("값이 숫자가 아닙니다.")
		if (v < s.min || v > s.max) badRequest("${s.key} 는 ${fmt(s.min)}~${fmt(s.max)} 입니다.")
		if (s.integer && v != Math.floor(v)) badRequest("${s.key} 는 정수입니다.")
		val k = PREFIX + s.key
		val old = log.current(k)
		jdbc.sql("INSERT INTO live_override (setting_key, value) VALUES (:k, :v) ON DUPLICATE KEY UPDATE value = VALUES(value)")
			.param("k", k).param("v", v).update()
		log.record(k, old, v, principal?.name)
		return Saved(s.key, v, commands.enqueue(CommandType.SETTINGS_RELOAD))
	}

	/** 운영값을 지워 csv 기본값으로 */
	@DeleteMapping("/{key}")
	@Transactional
	fun delete(@PathVariable key: String, principal: Principal?): Saved {
		val s = spec(key)
		val k = PREFIX + s.key
		val old = log.current(k) ?: notFound("스탯 운영값 ${s.key}")
		jdbc.sql("DELETE FROM live_override WHERE setting_key = :k").param("k", k).update()
		log.record(k, old, null, principal?.name)
		return Saved(s.key, null, commands.enqueue(CommandType.SETTINGS_RELOAD))
	}

	@GetMapping("/history")
	fun history(@RequestParam(defaultValue = "50") limit: Int): List<OverrideLog.Entry> = log.list(PREFIX, limit)

	private fun spec(key: String): Spec = SPEC.firstOrNull { it.key == key }
		?: badRequest("알 수 없는 스탯 키 '$key' — ${SPEC.joinToString(" / ") { it.key }}")

	/** char_stats.csv 한 줄 (열 이름 → 값). 파일이 없거나 열이 없으면 그 키는 null */
	private fun defaults(): Map<String, Double> {
		val file = meta.dataDir.resolve("char_stats.csv")
		if (!Files.exists(file)) return emptyMap()
		val lines = Files.readAllLines(file, Charsets.UTF_8).map { it.removePrefix("﻿") }
			.filter { it.isNotBlank() && !it.trimStart().startsWith("#") }
		if (lines.size < 2) return emptyMap()
		val header = lines[0].split(',').map { it.trim() }
		val cells = lines[1].split(',').map { it.trim() }
		return header.indices.mapNotNull { i -> cells.getOrNull(i)?.toDoubleOrNull()?.let { header[i] to it } }.toMap()
	}

	private fun fmt(d: Double) = if (d == Math.floor(d)) d.toLong().toString() else d.toString()

	companion object {
		const val PREFIX = "stat."

		/** 키 → 한글 이름 (A5 2026-11-30: 영어 키만 보여 읽기 어려움 → 한글 크게 · 키 작게) */
		val LABELS = mapOf(
			"start_stat" to "스탯 시작값", "start_points" to "첫 스탯 포인트", "points_per_level" to "레벨업 스탯 포인트",
			"str_atk" to "힘 → 물리공격", "spr_matk" to "기 → 요력공격", "vit_hp" to "체 → 최대 HP",
			"dex_crit" to "속 → 크리티컬 비율", "pat_rate" to "인 → 방어율 비율", "opt_rate_unit" to "옵션 비율 단위", "def_rate_max" to "방어율 상한",
			"reset_first" to "능력치 초기화 처음 횟수", "reset_every_levels" to "능력치 초기화 레벨 구간",
			"passive_reset_first" to "스킬트리 초기화 처음 횟수", "passive_reset_every_levels" to "스킬트리 초기화 레벨 구간",
			"title_max" to "명예칭호 목록 최대", "title_standby" to "대기 명예칭호 칸",
			"str_skill_pct" to "힘 → 스킬 물리 몫 %", "dex_critmul" to "속 → 치명 배율", "crit_mul_max" to "치명 배율 상한",   // #12 (12-02)
		)

		/** = GhostX.Shared CharStatsDef.Spec (키 = char_stats.csv 열 이름) */
		val SPEC = listOf(
			Spec("start_stat", 1.0, 1000.0, true, "다섯 스탯 시작 · 초기화 값 (원작 10) — 바꾸면 모든 캐릭터의 남은 포인트가 바뀜"),
			Spec("start_points", 0.0, 10000.0, true, "첫 생성 스탯 포인트 (사용자 결정 5)"),
			Spec("points_per_level", 0.0, 100.0, true, "레벨업마다 스탯 포인트 (사용자 결정 5)"),
			Spec("str_atk", 0.0, 100.0, false, "힘 1 = 물리공격"),
			Spec("spr_matk", 0.0, 100.0, false, "기 1 = 요력공격 (스킬 요력 몫 — 요력공격 × elem_coef + elem_flat, #12 12-02 전투 반영)"),
			Spec("vit_hp", 0.0, 1000.0, false, "체 1 = 최대 HP"),
			Spec("dex_crit", 0.0, 0.1, false, "속 1 = 크리티컬 비율 (0.001 = 0.1%)"),
			Spec("pat_rate", 0.0, 0.1, false, "인 1 = 방어율 비율 (0.001 = 0.1%)"),
			Spec("opt_rate_unit", 0.0, 0.1, false, "옵션 13 크리티컬 · 14 방어율 값 1 의 비율"),
			Spec("def_rate_max", 0.0, 0.95, false, "방어율 상한"),
			Spec("reset_first", 0.0, 100.0, true, "능력치 초기화 처음 횟수 (사용자 결정 1)"),
			Spec("reset_every_levels", 0.0, 100.0, true, "능력치 초기화 +1 레벨 구간 (사용자 결정 10, 0 = 늘지 않음)"),
			Spec("passive_reset_first", 0.0, 100.0, true, "스킬트리 초기화 처음 횟수 (정보 창 [스킬트리초기화], 능력치 초기화와 같은 1 로 시작)"),
			Spec("passive_reset_every_levels", 0.0, 100.0, true, "스킬트리 초기화 +1 레벨 구간 (능력치 초기화와 같은 10 으로 시작, 0 = 늘지 않음)"),
			Spec("title_max", 1.0, 100.0, true, "명예칭호 목록 최대"),
			Spec("title_standby", 0.0, 10.0, true, "대기 명예칭호 칸"),
			// #12 데미지 밸런스 (2026-12-02 사용자 확정)
			Spec("str_skill_pct", 0.0, 100.0, false, "스킬 물리 몫에 들어가는 힘 몫 % (사용자 확정 0 = 힘은 기본 공격에만)"),
			Spec("dex_critmul", 0.0, 0.1, false, "속 1 = 치명 배율 증가 (사용자 확정 0.008, 기본 배율 1.5 에 더함)"),
			Spec("crit_mul_max", 1.0, 10.0, false, "속 치명 배율 상한 (사용자 확정 2.2 — 패시브 치명적 손상은 이 위에 더함)"),
		)
	}
}
