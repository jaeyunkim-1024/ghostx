package io.ghostx.admin.settings

import io.ghostx.admin.command.CommandType
import io.ghostx.admin.command.ServerCommands
import io.ghostx.admin.meta.GameMeta
import io.ghostx.admin.web.badRequest
import org.springframework.jdbc.core.simple.JdbcClient
import org.springframework.transaction.annotation.Transactional
import org.springframework.web.bind.annotation.DeleteMapping
import org.springframework.web.bind.annotation.GetMapping
import org.springframework.web.bind.annotation.PathVariable
import org.springframework.web.bind.annotation.PutMapping
import org.springframework.web.bind.annotation.RequestBody
import org.springframework.web.bind.annotation.RequestMapping
import org.springframework.web.bind.annotation.RestController
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToLong

/**
 * GitHub #29 (2026-12-02) 관리자 「몬스터 드롭」 — 몬스터별 드롭표 · 아이템별 드롭률 변경 · 드롭 안 함.
 *
 * 실제 확률 = min(1, 그룹 chance(운영값 drop.{몬스터}.g{그룹} 있으면 그 값) × drop.mult) × (아이템 weight ÷ 그룹 weight 합).
 * weight = 운영값 drop.{몬스터}.g{그룹}.w{아이템} 있으면 그 값(0 = 드롭 안 함), 없으면 drops.csv. 콘텐츠 단계(content.phase)보다 큰 단계의 아이템은 게임 서버가
 * 굴리지 않음(weight 합에서도 빠짐) — 여기 계산도 같음 (게임 서버 GameWorld.Items.cs OnMonsterLootPartial · Shared DropRoller.Roll).
 * 퀘스트 목표 드롭(quest_objectives 종류 2) · 돈(원) · BP 는 이 표 대상 아님.
 *
 * 아이템 확률 변경 = 같은 그룹 다른 아이템의 실제 확률은 그대로 두도록 그 아이템 weight 와 그룹 chance 만 다시 계산해 저장 (DropMath).
 * 저장 · 되돌리기 때 운영값 변경 이력(live_override_log)을 키마다 남기고 SETTINGS_RELOAD 명령 1개 → 게임 서버가 배포 없이 다시 읽음.
 */
@RestController
@RequestMapping("/admin/drops")
class DropTableController(
	private val jdbc: JdbcClient,
	private val commands: ServerCommands,
	private val meta: GameMeta,
	private val log: OverrideLog,
) {
	data class DropItemView(
		val itemId: Int, val count: Int, val countMax: Int,
		/** drops.csv weight · 지금 weight(운영값 있으면 그 값) · 운영값으로 덮어썼는지 */
		val csvWeight: Int, val weight: Double, val weightOverridden: Boolean,
		/** 지금 콘텐츠 단계에서 굴리는 아이템인지 (false = 2차 중국판 전용이라 1단계에선 안 나옴) */
		val allowed: Boolean,
		/** CSV 그대로일 때 확률 (0~1, drop.mult · 운영값 없이) · 지금 실제 확률 (0~1) */
		val csvRate: Double, val rate: Double,
		/** 되돌릴 운영값이 있는지 — 이 아이템 weight 운영값, 또는 이 아이템만 나오는 그룹의 그룹 확률 운영값 (DropMath.canRevert) */
		val canRevert: Boolean,
	)
	data class DropGroupView(
		val group: Int, val csvChance: Double, val chance: Double, val chanceOverridden: Boolean,
		/** min(1, chance × drop.mult) — 그룹이 한 번 굴려 나올 확률 */
		val effectiveChance: Double,
		val items: List<DropItemView>,
	)
	data class DropTable(
		val monsterId: Int, val dropMult: Double, val dropMultOverridden: Boolean, val contentPhase: Int,
		val groups: List<DropGroupView>,
	)
	data class RateRequest(
		/** 실제 확률 % (0~100) — 0 = 드롭 안 함 */
		val percent: Double,
	)
	data class KeyChange(val key: String, val oldValue: Double?, val newValue: Double?)
	data class DropSaved(val changes: List<KeyChange>, val reloadCommandId: Long?, val table: DropTable)

	@GetMapping("/{monsterId}")
	fun table(@PathVariable monsterId: Int): DropTable = load(monsterId).let { view(it) }

	/** 아이템 실제 확률을 percent % 로 (0 = 드롭 안 함) — 같은 그룹 다른 아이템의 실제 확률은 그대로 */
	@PutMapping("/{monsterId}/{group}/{itemId}")
	@Transactional
	fun set(
		@PathVariable monsterId: Int, @PathVariable group: Int, @PathVariable itemId: Int,
		@RequestBody req: RateRequest, principal: java.security.Principal?,
	): DropSaved {
		if (!req.percent.isFinite() || req.percent < 0 || req.percent > 100) badRequest("확률은 0~100 (%) 입니다.")
		val st = load(monsterId)
		val g = st.group(group)
		val plan = DropMath.planSet(g, itemId, req.percent / 100.0, st.mult)
		return write(st, g, itemId, plan, principal)
	}

	/** 그 아이템 운영값 weight 를 지움 (drops.csv weight 로) — 같은 그룹 다른 아이템의 실제 확률은 그대로 */
	@DeleteMapping("/{monsterId}/{group}/{itemId}")
	@Transactional
	fun revert(
		@PathVariable monsterId: Int, @PathVariable group: Int, @PathVariable itemId: Int, principal: java.security.Principal?,
	): DropSaved {
		val st = load(monsterId)
		val g = st.group(group)
		val plan = DropMath.planRevert(g, itemId, st.mult)
		return write(st, g, itemId, plan, principal)
	}

	// ------------------------------------------------------------------ 읽기 · 쓰기

	private class State(val monsterId: Int, val mult: Double, val multOverridden: Boolean, val phase: Int, val groups: List<DropMath.Group>) {
		fun group(g: Int) = groups.firstOrNull { it.group == g } ?: badRequest("몬스터 $monsterId 의 드롭 그룹 $g 이 data/drops.csv 에 없습니다.")
	}

	private fun load(monsterId: Int): State {
		val mon = meta.monster(monsterId) ?: badRequest("몬스터 $monsterId 이 data/monsters.csv 에 없습니다.")
		val ov = jdbc.sql("SELECT setting_key, value FROM live_override WHERE setting_key IN ('drop.mult', 'content.phase') OR setting_key LIKE :p")
			.param("p", "drop.${mon.id}.g%")
			.query { rs, _ -> rs.getString(1) to rs.getDouble(2) }.list().toMap()
		val mult = ov["drop.mult"] ?: 1.0
		val phase = ov["content.phase"]?.toInt() ?: 1
		val groups = mon.drops.map { g ->
			DropMath.Group(
				g.group, g.chance, ov[DropMath.groupKey(mon.id, g.group)],
				g.items.map { d ->
					val itemPhase = meta.item(d.itemId)?.phase ?: 1   // 모르는 아이템 = 게임 서버도 굴림 (GameWorld.Items.cs 와 같음)
					DropMath.Entry(d.itemId, d.weight, ov[DropMath.weightKey(mon.id, g.group, d.itemId)], phase >= 2 || itemPhase <= phase, d.count, d.countMax)
				},
				mon.id,
			)
		}
		return State(mon.id, mult, ov.containsKey("drop.mult"), phase, groups)
	}

	private fun view(st: State) = DropTable(
		st.monsterId, st.mult, st.multOverridden, st.phase,
		st.groups.map { g ->
			val rates = DropMath.rates(g, st.mult)
			val csvTotal = g.entries.sumOf { it.csvWeight }
			DropGroupView(
				g.group, g.csvChance, g.chance, g.chanceOverride != null, DropMath.effective(g.chance, st.mult),
				g.entries.map { e ->
					DropItemView(
						e.itemId, e.count, e.countMax, e.csvWeight, e.weight, e.weightOverride != null, e.allowed,
						if (csvTotal > 0) min(1.0, g.csvChance) * e.csvWeight / csvTotal else 0.0, rates[e.itemId] ?: 0.0,
						DropMath.canRevert(g, e.itemId),
					)
				},
			)
		},
	)

	private fun write(st: State, g: DropMath.Group, itemId: Int, plan: DropMath.Plan, principal: java.security.Principal?): DropSaved {
		val e = g.entries.first { it.itemId == itemId }
		val gk = DropMath.groupKey(st.monsterId, g.group)
		val wk = DropMath.weightKey(st.monsterId, g.group, itemId)
		// CSV 와 같은 값이면 운영값을 지움 (덮어씀 표시가 남지 않게)
		val newChance = plan.chance.takeUnless { DropMath.same(it, g.csvChance) }
		val newWeight = plan.weight.takeUnless { DropMath.same(it, e.csvWeight.toDouble()) }
		val changes = listOfNotNull(
			KeyChange(gk, g.chanceOverride, newChance).takeUnless { same(it) },
			KeyChange(wk, e.weightOverride, newWeight).takeUnless { same(it) },
		)
		for (c in changes) {
			log.record(c.key, c.oldValue, c.newValue, principal?.name)
			if (c.newValue == null) jdbc.sql("DELETE FROM live_override WHERE setting_key = :k").param("k", c.key).update()
			else jdbc.sql("INSERT INTO live_override (setting_key, value) VALUES (:k, :v) ON DUPLICATE KEY UPDATE value = VALUES(value)")
				.param("k", c.key).param("v", c.newValue).update()
		}
		val cmd = if (changes.isEmpty()) null else commands.enqueue(CommandType.SETTINGS_RELOAD)
		return DropSaved(changes, cmd, view(load(st.monsterId)))
	}

	private fun same(c: KeyChange) =
		(c.oldValue == null && c.newValue == null) || (c.oldValue != null && c.newValue != null && DropMath.same(c.oldValue, c.newValue))
}

/**
 * #29 드롭 확률 다시 계산 (순수 계산 — DropMathTests).
 * 그룹 실효 확률 E = min(1, C × M) (C = 그룹 chance, M = drop.mult), 아이템 i 실제 확률 p_i = E × w_i ÷ W (W = 굴리는 아이템 weight 합).
 * 아이템 k 를 목표 t 로: 다른 아이템 weight 는 그대로, w_k' = t × W ÷ E, W' = W − w_k + w_k', C' = E × W' ÷ W ÷ M
 * → C'/W' = (E/M)/W 이라 다른 아이템 실제 확률은 그대로이고 그룹 실제 합 = 다른 합 + t (100% 넘으면 거절, C' 는 운영값 범위 0~1).
 */
object DropMath {
	const val WEIGHT_MAX = 1_000_000_000.0

	data class Entry(
		val itemId: Int, val csvWeight: Int, val weightOverride: Double?, val allowed: Boolean,
		val count: Int = 1, val countMax: Int = 1,
	) {
		val weight: Double get() = weightOverride ?: csvWeight.toDouble()
		/** 굴릴 때 쓰는 weight (못 굴리는 아이템 = 0) */
		val live: Double get() = if (allowed) max(0.0, weight) else 0.0
	}
	data class Group(val group: Int, val csvChance: Double, val chanceOverride: Double?, val entries: List<Entry>, val monsterId: Int = 0) {
		val chance: Double get() = chanceOverride ?: csvChance
	}
	/** 저장할 그룹 chance · 그 아이템 weight (CSV 와 같으면 저장하는 쪽이 운영값을 지움) */
	data class Plan(val chance: Double, val weight: Double)

	fun groupKey(monsterId: Int, group: Int) = "drop.$monsterId.g$group"
	fun weightKey(monsterId: Int, group: Int, itemId: Int) = "drop.$monsterId.g$group.w$itemId"

	fun effective(chance: Double, mult: Double) = min(1.0, max(0.0, chance * mult))

	fun same(a: Double, b: Double) = abs(a - b) <= 1e-9 * max(1.0, max(abs(a), abs(b)))

	/** 아이템 → 지금 실제 확률 (0~1) */
	fun rates(g: Group, mult: Double): Map<Int, Double> {
		val total = g.entries.sumOf { it.live }
		val e = effective(g.chance, mult)
		return g.entries.associate { it.itemId to if (total > 0) e * it.live / total else 0.0 }
	}

	fun planSet(g: Group, itemId: Int, target: Double, mult: Double): Plan {
		val k = g.entries.firstOrNull { it.itemId == itemId } ?: badRequest("아이템 $itemId 이 이 몬스터의 드롭 그룹 ${g.group} 에 없습니다 (data/drops.csv).")
		if (!target.isFinite() || target < 0 || target > 1) badRequest("확률은 0~100 (%) 입니다.")
		// 드롭 안 함 = weight 0 → 다른 아이템 몫이 커지지 않게 그룹 chance 도 같이 줄임 (일반식 t = 0). 못 굴리는 아이템은 weight 만 0
		if (target == 0.0) return if (k.allowed) planWeighted(g, k, 0.0, mult) else Plan(g.chance, 0.0)
		if (!k.allowed) badRequest("아이템 $itemId 은 2차(중국판 전용) 아이템이라 지금 콘텐츠 단계에서는 나오지 않습니다 — 「드롭 안 함」만 저장할 수 있습니다.")
		if (mult <= 0) badRequest("전체 드롭 배율 drop.mult 가 0 이라 확률을 계산할 수 없습니다 (운영값 화면에서 drop.mult 를 먼저 바꾸세요).")
		return planWeighted(g, k, target, mult)
	}

	private fun planWeighted(g: Group, k: Entry, t: Double, mult: Double): Plan {
		val total = g.entries.sumOf { it.live }
		val others = total - k.live
		val e = effective(g.chance, mult)
		if (others <= 0) {
			// 이 아이템만 나오는 그룹 (혼자이거나 다른 아이템이 전부 드롭 안 함) → weight 는 두고 그룹 chance 로 맞춤
			if (t == 0.0) return Plan(g.chance, 0.0)
			val c = t / mult
			if (c > 1 + 1e-12) badRequest(
				"그룹 ${g.group} 확률이 100% 를 넘습니다 — 전체 드롭 배율 drop.mult ${fmt(mult)} 라 이 아이템은 최대 ${pct(min(1.0, mult))} 입니다."
			)
			val w = if (k.weight > 0) k.weight else if (k.csvWeight > 0) k.csvWeight.toDouble() else 1.0
			return Plan(round(min(1.0, c)), w)
		}
		if (e <= 0) {
			if (t == 0.0) return Plan(g.chance, 0.0)
			badRequest("그룹 ${g.group} 실제 확률이 0 이라(그룹 확률 ${fmt(g.chance)} × drop.mult ${fmt(mult)}) 다른 아이템 확률을 그대로 둔 채 계산할 수 없습니다 — 그룹 확률 운영값 ${groupKey(g.monsterId, g.group)} 을 먼저 되돌리세요.")
		}
		val rest = e * others / total
		val sum = rest + t
		if (sum > 1 + 1e-12) badRequest(
			"그룹 ${g.group} 실제 확률 합이 ${pct(sum)} 로 100% 를 넘습니다 (다른 아이템 합 ${pct(rest)} — 이 아이템은 최대 ${pct(1 - rest)})."
		)
		val w = t * total / e
		if (w > WEIGHT_MAX) badRequest("계산한 weight 가 너무 큽니다 (${fmt(w)}).")
		val c = sum / mult
		if (c > 1 + 1e-12) badRequest(
			"그룹 ${g.group} 확률이 1 을 넘습니다 — 전체 드롭 배율 drop.mult ${fmt(mult)} 라 이 그룹 실제 합은 최대 ${pct(min(1.0, mult))} (다른 아이템 합 ${pct(rest)} — 이 아이템은 최대 ${pct(max(0.0, min(1.0, mult) - rest))})."
		)
		return Plan(round(min(1.0, c)), round(w))
	}

	fun canRevert(g: Group, itemId: Int): Boolean {
		val k = g.entries.firstOrNull { it.itemId == itemId } ?: return false
		if (k.weightOverride != null) return true
		return g.chanceOverride != null && g.entries.none { it.itemId != itemId && it.live > 0 }
	}

	fun planRevert(g: Group, itemId: Int, mult: Double): Plan {
		val k = g.entries.firstOrNull { it.itemId == itemId } ?: badRequest("아이템 $itemId 이 이 몬스터의 드롭 그룹 ${g.group} 에 없습니다 (data/drops.csv).")
		val csvW = k.csvWeight.toDouble()
		val total = g.entries.sumOf { it.live }
		val others = total - k.live
		// 이 아이템만 나오는 그룹(혼자이거나 다른 아이템이 전부 0) = 그룹 확률이 곧 이 아이템 확률 → 그룹 운영값도 지워 CSV 그대로 (다른 아이템은 0 그대로)
		if (others <= 0) return Plan(g.csvChance, csvW)
		if (k.weightOverride == null) return Plan(g.chance, csvW)
		val e = effective(g.chance, mult)
		if (!k.allowed || e <= 0 || mult <= 0) return Plan(g.chance, csvW)   // 다른 아이템 실제 확률이 바뀌지 않음 → 그룹 chance 그대로
		val newTotal = others + csvW
		val c = e * newTotal / total / mult
		if (c > 1 + 1e-12) badRequest(
			"되돌리면 그룹 ${g.group} 실제 확률 합이 ${pct(e * newTotal / total)} 가 되어 다른 아이템 확률을 유지할 수 없습니다 (그룹 확률이 1 을 넘음) — 확률을 직접 입력해 낮추세요."
		)
		return Plan(round(c), csvW)
	}

	/** 저장 값 자리수 (부동소수 끝자리 0.30000000000000004 같은 것 정리 — 10 자리) */
	private fun round(v: Double) = (v * 1e10).roundToLong() / 1e10

	private fun fmt(v: Double) = "%.6g".format(v).let { if (it.contains('.') && !it.contains('e')) it.trimEnd('0').trimEnd('.') else it }
	private fun pct(v: Double) = fmt(v * 100) + "%"
}
