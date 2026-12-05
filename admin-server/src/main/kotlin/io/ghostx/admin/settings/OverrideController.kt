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
import org.springframework.web.bind.annotation.PostMapping
import org.springframework.web.bind.annotation.PutMapping
import org.springframework.web.bind.annotation.RequestBody
import org.springframework.web.bind.annotation.RequestMapping
import org.springframework.web.bind.annotation.RestController
import java.time.LocalDateTime

/**
 * 운영값 live_override (설계 §2-2, §4-8): CSV 기본값 위에 덮어씀. 적용 순서 = CSV → live_override(몬스터별) → 전체 배율.
 * 바꾸면 SETTINGS_RELOAD 명령을 같이 넣어 게임 서버가 다시 읽게 한다.
 *
 * 키 (임시 규칙 — 게임 서버 W14 와 맞출 것):
 *   drop.mult            전체 드롭 확률 배율 (0~100)
 *   quest.drop.mult      퀘스트 진행 중에만 나오는 퀘스트 아이템(목표 드롭 수집) 확률 배율 (0~100, 2026-11-30)
 *   drop.{몬스터}.g{그룹}  해당 몬스터·그룹 드롭 확률 (0~1)
 *   drop.{몬스터}.g{그룹}.w{아이템} 그 그룹 안 아이템 weight (0~10억, 0 = 드롭 안 함 — drops.csv 에 있는 몬스터 · 그룹 · 아이템만). 관리자 「몬스터 드롭」 화면 (#29 2026-12-02, DropTableController)
 *   respawn.mult         전체 리스폰 시간 배율 (0~100)
 *   respawn.{몬스터}      해당 몬스터 리스폰 초 (0 이상 — CSV 리젠 0(한 번만) 배치도 이 초로 리젠, 0 = 리젠 안 함. 2026-11-30)
 *   exp.mult / gold.mult 경험치(몬스터 처치)·골드 배율 (0~100)
 *   quest.exp.mult / mission.exp.mult / arm.exp.mult 퀘스트 보상 · 미션 결과 · 요괴병기 경험치 배율 (0~100, 2026-12-05 사용자 결정 「배율을 따로 둠」)
 *   bp.mult              처치 BP 배율 (0~100)
 *   bp.{몬스터}.min/max   해당 몬스터 처치 BP 최소·최대 (정수 0~1,000,000). 2026-11-25 결정: PvP 없음, BP = 사냥
 *   yocheon.entry.bp     요천교 입장 BP — 비샤포 [입장] 차원의 문 700 → 701 (정수 0~1,000,000, 없으면 500. 2026-12-01)
 *   content.phase        콘텐츠 단계 1 · 2 (없으면 1 = 1차 공통 + 한국판). 2 = 2차 중국판 전용 퀘스트 · 미션까지 열림
 *   basic.dmg_pct        기본 공격 계열(3001~3007) 데미지 배율 % (정수 1~10000, 없으면 tuning.csv 400 — #12 2026-12-02)
 *   skill.dmg_pct        요괴병기 스킬 데미지 배율 % (정수 1~10000, 없으면 tuning.csv 300)
 *   skill.falloff_min_pct 요괴병기 스킬 범위 끝 데미지 % (정수 0~100, 없으면 tuning.csv 40 · 100 = 감소 없음 — #14)
 *   mission.overlevel_pct 미션 안 권장 레벨(cap_level) 초과 1레벨마다 플레이어 피해 감소 % (정수 0~100, 없으면 tuning.csv 3 — #16 2026-12-02)
 *   mission.overlevel_min_pct 위 감소의 바닥 % (정수 0~100, 없으면 tuning.csv 70 · 100 = 감소 끔)
 *   mission.overlevel.{미션} 그 미션 능력치 제한 보정 — 0 = 보정 없음, 1 · 키 없음 = 보정 있음(기본). 관리자 「미션 보정」 화면 (#16 사용자 지정 12-02)
 *   combat.player_var_min_pct · combat.player_var_max_pct 플레이어가 주는 피해 랜덤 범위 % (정수 1~500 · 최소 ≤ 최대, 없으면 tuning.csv 80 · 120 — #25 2026-12-02)
 *   combat.mob_var_min_pct · combat.mob_var_max_pct 몬스터가 주는 피해 랜덤 범위 % (정수 1~500 · 최소 ≤ 최대, 없으면 tuning.csv 80 · 100)
 */
@RestController
@RequestMapping("/admin/overrides")
class OverrideController(
	private val jdbc: JdbcClient,
	private val commands: ServerCommands,
	private val meta: GameMeta,
	private val log: OverrideLog,   // 변경 이력 live_override_log (migration 018, 2026-11-28)
) {
	data class Override(val key: String, val value: Double, val updatedAt: LocalDateTime)
	data class ValueRequest(val value: Double)
	data class Saved(val key: String, val value: Double?, val reloadCommandId: Long)

	@GetMapping
	fun list(): List<Override> =
		jdbc.sql("SELECT setting_key, value, updated_at FROM live_override ORDER BY setting_key")
			.query { rs, _ -> Override(rs.getString(1), rs.getDouble(2), rs.getObject(3, LocalDateTime::class.java)) }.list()

	@PutMapping("/{key}")
	@Transactional
	fun put(@PathVariable key: String, @RequestBody req: ValueRequest, principal: java.security.Principal?): Saved {
		validate(key, req.value)
		log.record(key, log.current(key), req.value, principal?.name)
		jdbc.sql(
			"INSERT INTO live_override (setting_key, value) VALUES (:k, :v) ON DUPLICATE KEY UPDATE value = VALUES(value)"
		).param("k", key).param("v", req.value).update()
		return Saved(key, req.value, commands.enqueue(CommandType.SETTINGS_RELOAD))
	}

	@DeleteMapping("/{key}")
	@Transactional
	fun delete(@PathVariable key: String, principal: java.security.Principal?): Saved {
		val old = log.current(key)
		val n = jdbc.sql("DELETE FROM live_override WHERE setting_key = :k").param("k", key).update()
		if (n == 0) notFound("운영값 $key")
		log.record(key, old, null, principal?.name)
		return Saved(key, null, commands.enqueue(CommandType.SETTINGS_RELOAD))
	}

	/** 값은 그대로 두고 게임 서버에 다시 읽으라고만 */
	@PostMapping("/reload")
	fun reload(): Saved = Saved("*", null, commands.enqueue(CommandType.SETTINGS_RELOAD))

	private fun validate(key: String, v: Double) {
		if (!v.isFinite()) badRequest("값이 숫자가 아닙니다.")
		// 콘텐츠 단계 (배포 계획: 1 = 1차 공통 + 한국판, 2 = 2차 중국판 전용까지) — 게임 서버 RuntimeSettings.ContentPhase (QUEST 2026-11-29)
		if (key == "quest.exp.mult" || key == "mission.exp.mult" || key == "arm.exp.mult") {   // 경험치 항목별 배율 — 게임 서버 RuntimeSettings.QuestExpMult · MissionExpMult · ArmExpMult (12-05)
			if (v < 0 || v > 100) badRequest("배율은 0~100 입니다.")
			return
		}
		if (key == "quest.drop.mult") {   // 퀘스트 목표 드롭 수집 배율 — 게임 서버 RuntimeSettings.QuestDropMult (2026-11-30 사용자)
			if (v < 0 || v > 100) badRequest("배율은 0~100 입니다.")
			return
		}
		if (key == "yocheon.entry.bp") {   // 요천교 입장 BP (비샤포 [입장] 차원의 문) — 게임 서버 RuntimeSettings.YocheonEntryBp, 기본 500 (2026-12-01 사용자 결정)
			if (v < 0 || v > 1_000_000 || v != Math.floor(v)) badRequest("요천교 입장 BP 는 0~1,000,000 정수입니다 (0 = 무료).")
			return
		}
		if (key == "content.phase") {
			if (v != 1.0 && v != 2.0) badRequest("콘텐츠 단계는 1(1차: 공통 + 한국판) 또는 2(2차: 중국판 전용까지)입니다.")
			return
		}
		// #12 · #14 데미지 배율 (2026-12-02) — tuning.csv 기본값 위에 덮어씀, 게임 서버 RuntimeSettings.TuningPct
		if (key == "basic.dmg_pct" || key == "skill.dmg_pct") {
			if (v < 1 || v > 10000 || v != Math.floor(v)) badRequest("$key 는 1~10000 정수(%)입니다.")
			return
		}
		if (key == "skill.falloff_min_pct") {
			if (v < 0 || v > 100 || v != Math.floor(v)) badRequest("skill.falloff_min_pct 는 0~100 정수(%)입니다 (100 = 거리 감소 없음).")
			return
		}
		// #16 미션 안 권장 레벨 초과 제한 (2026-12-02) — tuning.csv 3 · 70 위에 덮어씀, 게임 서버 RuntimeSettings.TuningPct
		if (key == "mission.overlevel_pct") {
			if (v < 0 || v > 100 || v != Math.floor(v)) badRequest("mission.overlevel_pct 는 0~100 정수(%)입니다 (초과 1레벨마다 피해 감소, 0 = 감소 끔).")
			return
		}
		if (key == "mission.overlevel_min_pct") {
			if (v < 0 || v > 100 || v != Math.floor(v)) badRequest("mission.overlevel_min_pct 는 0~100 정수(%)입니다 (피해 바닥, 100 = 감소 끔).")
			return
		}
		// #25 데미지 랜덤 범위 (2026-12-02) — tuning.csv 80 · 120 · 80 · 100 위에 덮어씀, 게임 서버 RuntimeSettings.TuningPct.
		// 최소 ≤ 최대: 짝 키(운영값이 있으면 그것, 없으면 tuning.csv)와 비교 — 게임 서버도 어긋나면 Error 로그 + tuning.csv 값
		VAR.matchEntire(key)?.let { vm ->
			if (v < 1 || v > 500 || v != Math.floor(v)) badRequest("$key 는 1~500 정수(%)입니다.")
			val (who, bound) = vm.destructured
			val otherKey = "combat.${who}_var_${if (bound == "min") "max" else "min"}_pct"
			val other = jdbc.sql("SELECT value FROM live_override WHERE setting_key = :k").param("k", otherKey)
				.query(Double::class.java).optional().orElse(null)
				?: meta.tuning(otherKey)?.toDouble()
				?: badRequest("data/tuning.csv 에 $otherKey 가 없습니다.")
			val name = if (who == "player") "플레이어가 주는 피해" else "몬스터가 주는 피해"
			if (bound == "min" && v > other) badRequest("$name 최소 ${v.toLong()}% 가 최대 ${other.toLong()}% 보다 큽니다.")
			if (bound == "max" && v < other) badRequest("$name 최대 ${v.toLong()}% 가 최소 ${other.toLong()}% 보다 작습니다.")
			return
		}
		// #16 미션별 보정 있음 / 없음 (사용자 지정 12-02) — 키 없음 = 보정 있음(기본), 0 = 보정 없음, 1 = 보정 있음. 게임 서버 RuntimeSettings.MissionCapOff
		MISSION_CAP.matchEntire(key)?.let { mc ->
			val id = mc.groupValues[1].toInt()
			meta.mission(id) ?: badRequest("미션 $id 이 data/missions.csv 에 없습니다.")
			if (v != 0.0 && v != 1.0) badRequest("미션 보정 값은 0(보정 없음) 또는 1(보정 있음)입니다.")
			return
		}
		// #29 아이템 weight drop.{몬스터}.g{그룹}.w{아이템} — 게임 서버 RuntimeSettings.DropItemWeight
		DROP_WEIGHT.matchEntire(key)?.let { dw ->
			val (mid, gid, iid) = dw.destructured
			val mon = meta.monster(mid.toInt()) ?: badRequest("몬스터 $mid 이 data/monsters.csv 에 없습니다.")
			val grp = mon.drops.firstOrNull { it.group == gid.toInt() } ?: badRequest("몬스터 ${mon.id} ${mon.name} 의 드롭 그룹 $gid 이 data/drops.csv 에 없습니다.")
			if (grp.items.none { it.itemId == iid.toInt() }) badRequest("아이템 $iid 이 몬스터 ${mon.id} ${mon.name} 드롭 그룹 $gid 에 없습니다 (data/drops.csv).")
			if (v < 0 || v > DropMath.WEIGHT_MAX) badRequest("드롭 weight 는 0~1,000,000,000 입니다 (0 = 드롭 안 함).")
			return
		}
		val m = KEY.matchEntire(key) ?: badRequest(
			"알 수 없는 키 '$key' — drop.mult / quest.drop.mult / quest.exp.mult / mission.exp.mult / arm.exp.mult / yocheon.entry.bp / basic.dmg_pct / skill.dmg_pct / skill.falloff_min_pct / mission.overlevel_pct / mission.overlevel_min_pct / mission.overlevel.{미션} / combat.player_var_min_pct·max_pct / combat.mob_var_min_pct·max_pct / drop.{몬스터}.g{그룹} / drop.{몬스터}.g{그룹}.w{아이템} / respawn.mult / respawn.{몬스터} / exp.mult / gold.mult / bp.mult / bp.{몬스터}.min·max"
		)
		val (kind, target, group, bound) = m.destructured
		when {
			target == "mult" -> {
				if (group.isNotEmpty() || bound.isNotEmpty()) badRequest("배율 키는 ${kind}.mult 형식입니다.")
				if (v < 0 || v > 100) badRequest("배율은 0~100 입니다.")
			}
			kind == "drop" -> {
				if (bound.isNotEmpty()) badRequest("드롭 키는 drop.{몬스터}.g{그룹} 형식입니다.")
				val mon = meta.monster(target.toInt()) ?: badRequest("몬스터 $target 이 data/monsters.csv 에 없습니다.")
				if (group.isEmpty()) badRequest("드롭 키는 drop.${mon.id}.g{그룹} 형식입니다.")
				if (v < 0 || v > 1) badRequest("드롭 확률은 0~1 입니다.")
			}
			kind == "respawn" -> {
				meta.monster(target.toInt()) ?: badRequest("몬스터 $target 이 data/monsters.csv 에 없습니다.")
				if (group.isNotEmpty() || bound.isNotEmpty()) badRequest("리스폰 키는 respawn.{몬스터} 형식입니다.")
				if (v < 0) badRequest("리스폰 시간은 0 이상입니다.")
			}
			kind == "bp" -> {
				val mon = meta.monster(target.toInt()) ?: badRequest("몬스터 $target 이 data/monsters.csv 에 없습니다.")
				if (bound.isEmpty()) badRequest("BP 키는 bp.${mon.id}.min 또는 bp.${mon.id}.max 형식입니다.")
				if (v < 0 || v > 1_000_000 || v != Math.floor(v)) badRequest("BP 는 0~1,000,000 정수입니다.")
				// 반대쪽 값(운영값이 있으면 그것, 없으면 CSV)과 비교해 min ≤ max 유지
				val otherKey = "bp.${mon.id}.${if (bound == "min") "max" else "min"}"
				val other = jdbc.sql("SELECT value FROM live_override WHERE setting_key = :k").param("k", otherKey)
					.query(Double::class.java).optional().orElse(null)
					?: (if (bound == "min") mon.bpMax else mon.bpMin).toDouble()
				if (bound == "min" && v > other) badRequest("최소 BP($v)가 최대 BP(${other.toLong()})보다 큽니다.")
				if (bound == "max" && v < other) badRequest("최대 BP($v)가 최소 BP(${other.toLong()})보다 작습니다.")
			}
			else -> badRequest("${kind}.mult 만 지원합니다.")
		}
	}

	companion object {
		val KEY = Regex("""^(drop|respawn|exp|gold|bp)\.(mult|\d{1,9})(?:\.g(\d{1,3})|\.(min|max))?$""")
		/** #16 미션별 능력치 제한 보정 있음/없음 mission.overlevel.{미션 번호} */
		/** #29 드롭 그룹 안 아이템 weight drop.{몬스터}.g{그룹}.w{아이템} */
		val DROP_WEIGHT = Regex("""^drop\.(\d{1,9})\.g(\d{1,3})\.w(\d{1,9})$""")
		val MISSION_CAP = Regex("""^mission\.overlevel\.(\d{1,9})$""")
		/** #25 데미지 랜덤 범위 combat.{player|mob}_var_{min|max}_pct */
		val VAR = Regex("""^combat\.(player|mob)_var_(min|max)_pct$""")
	}
}
