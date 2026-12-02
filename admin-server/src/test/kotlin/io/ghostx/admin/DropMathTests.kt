package io.ghostx.admin

import io.ghostx.admin.settings.DropMath
import io.ghostx.admin.web.ApiException
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.assertThrows
import kotlin.test.assertContains
import kotlin.test.assertEquals

/**
 * #29 관리자 「몬스터 드롭」 확률 다시 계산 (DB 없이 순수 계산).
 * 같은 그룹 다른 아이템의 실제 확률은 그대로 · 그룹 실제 합 100% 초과 거절 · 되돌리기.
 */
class DropMathTests {
	private fun close(a: Double, b: Double) = assertEquals(a, b, 1e-9)

	/** 징벌의 앨리오 50026 그룹 3 = 나무조각 1종 (CSV 0.3) · 운영값 g3 0.5 · drop.mult 0.3 → 15% */
	private val wood = DropMath.Group(3, 0.3, 0.5, listOf(DropMath.Entry(170032017, 1, null, true)), 50026)

	/** 그룹 1 = 5종 weight 1, chance 0.1 */
	private val five = DropMath.Group(1, 0.1, null, (1..5).map { DropMath.Entry(it, 1, null, true) }, 50026)

	private fun apply(g: DropMath.Group, item: Int, p: DropMath.Plan) =
		g.copy(chanceOverride = p.chance, entries = g.entries.map { if (it.itemId == item) it.copy(weightOverride = p.weight) else it })

	@Test
	fun `single item group changes only group chance`() {
		close(0.15, DropMath.rates(wood, 0.3).getValue(170032017))
		val p = DropMath.planSet(wood, 170032017, 0.20, 0.3)
		close(0.2 / 0.3, p.chance)
		close(1.0, p.weight)   // weight 는 그대로 (운영값 안 생김)
		close(0.20, DropMath.rates(apply(wood, 170032017, p), 0.3).getValue(170032017))
		// drop.mult 0.3 이면 최대 30%
		val e = assertThrows<ApiException> { DropMath.planSet(wood, 170032017, 0.31, 0.3) }
		assertContains(e.message, "최대 30%")
	}

	@Test
	fun `drop off and revert keep wood group`() {
		val off = DropMath.planSet(wood, 170032017, 0.0, 0.3)
		close(0.5, off.chance)
		close(0.0, off.weight)
		val g = apply(wood, 170032017, off)
		close(0.0, DropMath.rates(g, 0.3).getValue(170032017))
		// 나무조각만 나오는 그룹 → 되돌리기 = weight · 그룹 확률 둘 다 CSV (0.3 × drop.mult 0.3 = 9%)
		val back = DropMath.planRevert(g, 170032017, 0.3)
		close(0.3, back.chance)
		close(1.0, back.weight)
		// 지금 운영 DB 값(g3 = 0.5, weight 운영값 없음)도 되돌리기 가능
		assertEquals(true, DropMath.canRevert(wood, 170032017))
		close(0.3, DropMath.planRevert(wood, 170032017, 0.3).chance)
		// 여러 아이템 그룹에서 weight 운영값이 없으면 되돌릴 것 없음
		assertEquals(false, DropMath.canRevert(five.copy(chanceOverride = 0.2), 1))
	}

	@Test
	fun `other items keep their real rate`() {
		val before = DropMath.rates(five, 0.3)
		close(0.006, before.getValue(2))
		val p = DropMath.planSet(five, 1, 0.012, 0.3)
		close(2.0, p.weight)
		close(0.12, p.chance)
		val after = DropMath.rates(apply(five, 1, p), 0.3)
		close(0.012, after.getValue(1))
		for (i in 2..5) close(before.getValue(i), after.getValue(i))

		// 드롭 안 함 → 나머지 그대로, 그룹 chance 줄어듦
		val off = DropMath.planSet(five, 3, 0.0, 0.3)
		close(0.0, off.weight)
		close(0.08, off.chance)
		val a2 = DropMath.rates(apply(five, 3, off), 0.3)
		for (i in listOf(1, 2, 4, 5)) close(before.getValue(i), a2.getValue(i))

		// 되돌리기 → 다른 아이템 그대로, 모두 CSV 로 돌아오면 그룹 chance 도 CSV
		val g = apply(five, 1, p)
		val back = DropMath.planRevert(g, 1, 0.3)
		close(1.0, back.weight)
		close(0.1, back.chance)
	}

	@Test
	fun `group sum over 100 percent is rejected`() {
		val g = DropMath.Group(1, 1.0, null, (1..2).map { DropMath.Entry(it, 1, null, true) })
		// 실제 50% + 50%. 한쪽을 60% 로 → 합 110%
		val e = assertThrows<ApiException> { DropMath.planSet(g, 1, 0.6, 1.0) }
		assertContains(e.message, "100% 를 넘습니다")
		// drop.mult 0.5 → 그룹 실제 최대 50%: 25% + 30% 는 그룹 확률 1 초과
		assertThrows<ApiException> { DropMath.planSet(g, 1, 0.3, 0.5) }
		val ok = DropMath.planSet(g, 1, 0.25, 0.5)
		close(1.0, ok.chance)
	}

	@Test
	fun `phase two item only accepts drop off`() {
		val g = DropMath.Group(1, 0.5, null, listOf(DropMath.Entry(1, 1, null, true), DropMath.Entry(2, 1, null, false)))
		close(0.5, DropMath.rates(g, 1.0).getValue(1))   // 못 굴리는 아이템은 weight 합에서 빠짐
		assertThrows<ApiException> { DropMath.planSet(g, 2, 0.1, 1.0) }
		val off = DropMath.planSet(g, 2, 0.0, 1.0)
		close(0.5, off.chance)
		close(0.0, off.weight)
	}
}
