package io.ghostx.admin.account

import io.ghostx.admin.command.CommandType
import io.ghostx.admin.command.ServerCommands
import io.ghostx.admin.web.notFound
import jakarta.validation.Valid
import jakarta.validation.constraints.Size
import org.springframework.jdbc.core.simple.JdbcClient
import org.springframework.security.crypto.password.PasswordEncoder
import org.springframework.transaction.annotation.Transactional
import org.springframework.web.bind.annotation.GetMapping
import org.springframework.web.bind.annotation.PatchMapping
import org.springframework.web.bind.annotation.PathVariable
import org.springframework.web.bind.annotation.PostMapping
import org.springframework.web.bind.annotation.RequestBody
import org.springframework.web.bind.annotation.RequestMapping
import org.springframework.web.bind.annotation.RequestParam
import org.springframework.web.bind.annotation.RestController
import java.time.LocalDateTime

/**
 * 게임 계정 관리 (설계 §4-8). account 는 관리자 서버가 직접 수정 (§2-3 소유권).
 * 비활성화하면 로그인 API 가 거부하고, 접속 중이면 ACCOUNT_KICK 명령으로 게임 서버가 끊는다.
 */
@RestController
@RequestMapping("/admin/accounts")
class AccountController(
	private val jdbc: JdbcClient,
	private val encoder: PasswordEncoder,
	private val commands: ServerCommands,
) {
	data class AccountRow(
		val accountId: Long,
		val email: String,
		val name: String,
		/** 0 정상 1 비활성 */
		val status: Int,
		val onlineCharId: Long?,
		val createdAt: LocalDateTime,
		val lastLoginAt: LocalDateTime?,
		val characterCount: Int,
	)

	data class CharacterBrief(
		val charId: Long, val slot: Int?, val name: String?, val gender: Int, val level: Int,
		val mapId: Int, val deletedAt: LocalDateTime?,
	)

	data class AccountDetail(val account: AccountRow, val characters: List<CharacterBrief>)
	data class Page<T>(val items: List<T>, val total: Long, val page: Int, val size: Int)

	data class UpdateRequest(@field:Size(min = 2, max = 20, message = "이름은 2~20자입니다.") val name: String)
	data class PasswordRequest(@field:Size(min = 8, max = 64, message = "비밀번호는 8~64자입니다.") val newPassword: String)
	data class StatusResult(val status: Int, val kickCommandId: Long?)

	private val select = """
		SELECT a.account_id, a.email, a.name, a.status, a.online_char_id, a.created_at, a.last_login_at,
		       (SELECT COUNT(*) FROM `character` c WHERE c.account_id = a.account_id AND c.deleted_at IS NULL) AS char_count
		FROM account a
	""".trimIndent()

	private fun map(rs: java.sql.ResultSet, @Suppress("UNUSED_PARAMETER") n: Int) = AccountRow(
		accountId = rs.getLong("account_id"),
		email = rs.getString("email"),
		name = rs.getString("name"),
		status = rs.getInt("status"),
		onlineCharId = rs.getLong("online_char_id").takeUnless { rs.wasNull() },
		createdAt = rs.getObject("created_at", LocalDateTime::class.java),
		lastLoginAt = rs.getObject("last_login_at", LocalDateTime::class.java),
		characterCount = rs.getInt("char_count"),
	)

	/** 이메일·이름 검색 (부분 일치) */
	@GetMapping
	fun list(
		@RequestParam(defaultValue = "") q: String,
		@RequestParam(defaultValue = "0") page: Int,
		@RequestParam(defaultValue = "50") size: Int,
	): Page<AccountRow> {
		val s = size.coerceIn(1, 200)
		val p = page.coerceAtLeast(0)
		val like = "%${q.trim().lowercase()}%"
		val where = "WHERE LOWER(a.email) LIKE :q OR a.name LIKE :q"
		val total = jdbc.sql("SELECT COUNT(*) FROM account a $where").param("q", like).query(Long::class.java).single()
		val items = jdbc.sql("$select $where ORDER BY a.account_id DESC LIMIT :limit OFFSET :offset")
			.param("q", like).param("limit", s).param("offset", p * s)
			.query(::map).list()
		return Page(items, total, p, s)
	}

	@GetMapping("/{id}")
	fun detail(@PathVariable id: Long): AccountDetail {
		val acc = find(id)
		val chars = jdbc.sql(
			"SELECT char_id, slot, name, gender, level, map_id, deleted_at FROM `character` WHERE account_id = :id ORDER BY deleted_at IS NOT NULL, slot, char_id"
		).param("id", id).query { rs, _ ->
			CharacterBrief(
				rs.getLong("char_id"), rs.getInt("slot").takeUnless { rs.wasNull() }, rs.getString("name"),
				rs.getInt("gender"), rs.getInt("level"), rs.getInt("map_id"),
				rs.getObject("deleted_at", LocalDateTime::class.java),
			)
		}.list()
		return AccountDetail(acc, chars)
	}

	@PatchMapping("/{id}")
	fun update(@PathVariable id: Long, @Valid @RequestBody req: UpdateRequest): AccountRow {
		find(id)
		jdbc.sql("UPDATE account SET name = :n WHERE account_id = :id").param("n", req.name.trim()).param("id", id).update()
		return find(id)
	}

	/** 비밀번호 재설정 — BCrypt work 11 (게임 API 와 같은 강도) */
	@PostMapping("/{id}/password")
	fun resetPassword(@PathVariable id: Long, @Valid @RequestBody req: PasswordRequest) {
		find(id)
		jdbc.sql("UPDATE account SET password_hash = :h WHERE account_id = :id")
			.param("h", encoder.encode(req.newPassword)).param("id", id).update()
	}

	@PostMapping("/{id}/disable")
	@Transactional
	fun disable(@PathVariable id: Long): StatusResult {
		val acc = find(id)
		jdbc.sql("UPDATE account SET status = 1 WHERE account_id = :id").param("id", id).update()
		val kick = acc.onlineCharId?.let { commands.enqueue(CommandType.ACCOUNT_KICK, accountId = id, charId = it) }
		return StatusResult(1, kick)
	}

	@PostMapping("/{id}/enable")
	fun enable(@PathVariable id: Long): StatusResult {
		find(id)
		jdbc.sql("UPDATE account SET status = 0 WHERE account_id = :id").param("id", id).update()
		return StatusResult(0, null)
	}

	/** 접속 중이면 끊기만 (계정은 그대로) */
	@PostMapping("/{id}/kick")
	fun kick(@PathVariable id: Long): StatusResult {
		val acc = find(id)
		val cmd = commands.enqueue(CommandType.ACCOUNT_KICK, accountId = id, charId = acc.onlineCharId)
		return StatusResult(acc.status, cmd)
	}

	private fun find(id: Long): AccountRow =
		jdbc.sql("$select WHERE a.account_id = :id").param("id", id).query(::map).optional().orElseGet { notFound("계정 $id") }
}
