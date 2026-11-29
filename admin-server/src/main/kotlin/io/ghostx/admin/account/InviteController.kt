package io.ghostx.admin.account

import io.ghostx.admin.command.CommandType
import io.ghostx.admin.command.ServerCommands
import io.ghostx.admin.web.ApiException
import io.ghostx.admin.web.badRequest
import io.ghostx.admin.web.notFound
import org.springframework.dao.DuplicateKeyException
import org.springframework.http.HttpStatus
import org.springframework.jdbc.core.simple.JdbcClient
import org.springframework.transaction.annotation.Transactional
import org.springframework.web.bind.annotation.GetMapping
import org.springframework.web.bind.annotation.PatchMapping
import org.springframework.web.bind.annotation.PathVariable
import org.springframework.web.bind.annotation.PostMapping
import org.springframework.web.bind.annotation.RequestBody
import org.springframework.web.bind.annotation.RequestMapping
import org.springframework.web.bind.annotation.RequestParam
import org.springframework.web.bind.annotation.RestController
import java.security.Principal
import java.security.SecureRandom
import java.time.LocalDateTime

/**
 * 초대 코드 관리 (A7 ① 2026-11-30) — 표 invite_code (migration 025) 그대로. 가입 검사 규칙은 게임 API AuthEndpoints.CheckInvite 와 같음:
 * 코드는 대문자(API 가 입력을 Trim · 대문자로 바꿔 찾음, 최대 32자) · 막힘(disabled) · 기한(expires_at < 지금) · 횟수(used_count ≥ max_uses) 면 가입 불가.
 * 계정 테이블처럼 관리자 서버가 직접 씀 (게임 서버 메모리와 무관) + 명령 기록(INVITE_CREATE · INVITE_UPDATE).
 */
@RestController
@RequestMapping("/admin/invites")
class InviteController(private val jdbc: JdbcClient, private val commands: ServerCommands) {
	data class InviteRow(
		val code: String, val maxUses: Int, val usedCount: Int, val expiresAt: LocalDateTime?, val disabled: Boolean, val note: String,
		val createdAt: LocalDateTime,
		/** 지금 이 코드로 가입할 수 있는지 + 못 하면 이유 (API 와 같은 순서: 막힘 → 기한 → 횟수) */
		val usable: Boolean, val state: String,
		/** 이 코드로 가입한 계정 수 (account.invite_code) */
		val accounts: Long,
	)
	data class Page<T>(val items: List<T>, val total: Long, val page: Int, val size: Int)
	data class InviteCreateRequest(val code: String? = null, val maxUses: Int, val expiresAt: LocalDateTime? = null, val note: String = "")
	/** 주어진 칸만 바꿈. clearExpires = true 면 기한 없음으로 */
	data class InviteUpdateRequest(val maxUses: Int? = null, val expiresAt: LocalDateTime? = null, val clearExpires: Boolean = false, val disabled: Boolean? = null, val note: String? = null)
	data class InviteAccount(val accountId: Long, val email: String, val name: String, val status: Int, val createdAt: LocalDateTime)

	private val select = """
		SELECT i.*, IF(i.expires_at IS NOT NULL AND i.expires_at < NOW(), 1, 0) AS expired,
		       (SELECT COUNT(*) FROM account a WHERE a.invite_code = i.code) AS acc_count
		FROM invite_code i
	""".trimIndent()

	private fun map(rs: java.sql.ResultSet, @Suppress("UNUSED_PARAMETER") n: Int): InviteRow {
		val disabled = rs.getInt("disabled") != 0
		val expired = rs.getInt("expired") != 0
		val max = rs.getInt("max_uses"); val used = rs.getInt("used_count")
		val state = when {
			disabled -> "막힘"
			expired -> "기한 지남"
			used >= max -> "인원 다 참"
			else -> "사용 가능"
		}
		return InviteRow(
			rs.getString("code"), max, used, rs.getObject("expires_at", LocalDateTime::class.java), disabled, rs.getString("note"),
			rs.getObject("created_at", LocalDateTime::class.java), state == "사용 가능", state, rs.getLong("acc_count"),
		)
	}

	@GetMapping
	fun list(
		@RequestParam(defaultValue = "") q: String,
		@RequestParam(defaultValue = "0") page: Int,
		@RequestParam(defaultValue = "50") size: Int,
	): Page<InviteRow> {
		val s = size.coerceIn(1, 200); val p = page.coerceAtLeast(0)
		val like = "%${q.trim()}%"
		val where = "WHERE i.code LIKE :q OR i.note LIKE :q"
		val total = jdbc.sql("SELECT COUNT(*) FROM invite_code i $where").param("q", like).query(Long::class.java).single()
		val items = jdbc.sql("$select $where ORDER BY i.created_at DESC, i.code LIMIT :limit OFFSET :offset")
			.param("q", like).param("limit", s).param("offset", p * s).query(::map).list()
		return Page(items, total, p, s)
	}

	/** 발급. code 를 비우면 GX-XXXX-XXXX 로 만듦 (헷갈리는 글자 0 O 1 I L 뺌) */
	@PostMapping
	@Transactional
	fun create(@RequestBody req: InviteCreateRequest, principal: Principal?): InviteRow {
		val code = normalize(req.code).ifEmpty { generate() }
		if (!CODE.matches(code)) badRequest("초대 코드는 영문 대문자 · 숫자 · '-' 4~32자입니다.")
		checkUses(req.maxUses, 0)
		val note = req.note.trim()
		if (note.length > 100) badRequest("메모는 100자까지입니다.")
		try {
			jdbc.sql("INSERT INTO invite_code (code, max_uses, expires_at, note) VALUES (:c, :m, :e, :n)")
				.param("c", code).param("m", req.maxUses).param("e", req.expiresAt).param("n", note).update()
		} catch (e: DuplicateKeyException) {
			throw ApiException(HttpStatus.CONFLICT, "code_taken", "이미 있는 초대 코드입니다: $code")
		}
		commands.logDirect(CommandType.INVITE_CREATE, null, null, mapOf("code" to code, "maxUses" to req.maxUses, "expiresAt" to req.expiresAt?.toString(), "note" to note),
			"초대 코드 발급 $code (${req.maxUses}명${req.expiresAt?.let { " · ${it.toString().replace('T', ' ')} 까지" } ?: ""})", principal?.name)
		return find(code)
	}

	/** 한도 · 기한 · 끄기/켜기 · 메모 바꾸기 */
	@PatchMapping("/{code}")
	@Transactional
	fun update(@PathVariable code: String, @RequestBody req: InviteUpdateRequest, principal: Principal?): InviteRow {
		val cur = find(normalize(code))
		val changes = mutableListOf<String>()
		req.maxUses?.let { checkUses(it, cur.usedCount); changes += "한도 ${cur.maxUses}→$it" }
		val note = req.note?.trim()
		if (note != null && note.length > 100) badRequest("메모는 100자까지입니다.")
		if (req.clearExpires) changes += "기한 없음" else req.expiresAt?.let { changes += "기한 ${it.toString().replace('T', ' ')}" }
		req.disabled?.let { changes += if (it) "끔" else "켬" }
		if (note != null) changes += "메모"
		if (changes.isEmpty()) badRequest("바꿀 값이 없습니다.")
		jdbc.sql(
			"""UPDATE invite_code SET
			     max_uses = COALESCE(:m, max_uses),
			     expires_at = CASE WHEN :clear = 1 THEN NULL WHEN :e IS NOT NULL THEN :e ELSE expires_at END,
			     disabled = COALESCE(:d, disabled),
			     note = COALESCE(:n, note)
			   WHERE code = :c"""
		).param("m", req.maxUses).param("clear", if (req.clearExpires) 1 else 0).param("e", req.expiresAt)
			.param("d", req.disabled?.let { if (it) 1 else 0 }).param("n", note).param("c", cur.code).update()
		commands.logDirect(CommandType.INVITE_UPDATE, null, null, mapOf("code" to cur.code, "changes" to changes), "초대 코드 ${cur.code}: ${changes.joinToString(" · ")}", principal?.name)
		return find(cur.code)
	}

	@GetMapping("/{code}/accounts")
	fun accounts(@PathVariable code: String): List<InviteAccount> =
		jdbc.sql("SELECT account_id, email, name, status, created_at FROM account WHERE invite_code = :c ORDER BY account_id DESC LIMIT 500")
			.param("c", normalize(code))
			.query { rs, _ -> InviteAccount(rs.getLong(1), rs.getString(2), rs.getString(3), rs.getInt(4), rs.getObject(5, LocalDateTime::class.java)) }.list()

	private fun checkUses(max: Int, used: Int) {
		if (max < 1 || max > 10_000) badRequest("가입 한도는 1~10,000 명입니다.")
		if (max < used) badRequest("가입 한도($max)가 이미 쓴 횟수($used)보다 작습니다.")
	}

	private fun find(code: String): InviteRow =
		jdbc.sql("$select WHERE i.code = :c").param("c", code).query(::map).optional().orElseGet { notFound("초대 코드 $code") }

	companion object {
		val CODE = Regex("^[A-Z0-9-]{4,32}$")
		private const val ALPHABET = "ABCDEFGHJKMNPQRSTUVWXYZ23456789"
		private val rnd = SecureRandom()

		/** = 게임 API AuthEndpoints.NormalizeInvite (Trim · 대문자) */
		fun normalize(code: String?) = (code ?: "").trim().uppercase()

		fun generate(): String {
			fun part() = (1..4).map { ALPHABET[rnd.nextInt(ALPHABET.length)] }.joinToString("")
			return "GX-${part()}-${part()}"
		}
	}
}
