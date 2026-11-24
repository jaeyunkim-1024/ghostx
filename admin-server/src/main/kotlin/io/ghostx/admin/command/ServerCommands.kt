package io.ghostx.admin.command

import io.ghostx.admin.web.notFound
import org.springframework.jdbc.core.simple.JdbcClient
import org.springframework.jdbc.support.GeneratedKeyHolder
import org.springframework.stereotype.Service
import org.springframework.web.bind.annotation.GetMapping
import org.springframework.web.bind.annotation.PathVariable
import org.springframework.web.bind.annotation.RequestMapping
import org.springframework.web.bind.annotation.RequestParam
import org.springframework.web.bind.annotation.RestController
import tools.jackson.databind.ObjectMapper
import java.time.LocalDateTime

/**
 * 관리자 서버 → 게임 서버 명령 대기열 (설계 06 §4-8). 둘은 직접 통신하지 않는다:
 * INSERT(status 0) → 게임 서버가 5초 안에 읽어 다음 틱에 실행 → status 1/2 + result.
 */
enum class CommandType { CHAR_MOVE, CHAR_RENAME, ITEM_GRANT, ACCOUNT_KICK, SETTINGS_RELOAD }

data class CommandView(
	val cmdId: Long,
	val type: String,
	val accountId: Long?,
	val charId: Long?,
	/** JSON 원문 */
	val payload: String?,
	/** 0 대기 1 완료 2 실패 */
	val status: Int,
	val result: String?,
	val createdAt: LocalDateTime,
	val processedAt: LocalDateTime?,
)

@Service
class ServerCommands(private val jdbc: JdbcClient, private val json: ObjectMapper) {

	fun enqueue(type: CommandType, accountId: Long? = null, charId: Long? = null, payload: Map<String, Any?>? = null): Long {
		val keys = GeneratedKeyHolder()
		jdbc.sql("INSERT INTO server_command (type, account_id, char_id, payload) VALUES (:t, :a, :c, :p)")
			.param("t", type.name)
			.param("a", accountId)
			.param("c", charId)
			.param("p", payload?.let { json.writeValueAsString(it) })
			.update(keys)
		return keys.key!!.toLong()
	}

	fun list(status: Int?, charId: Long?, limit: Int): List<CommandView> {
		val where = buildList {
			if (status != null) add("status = :status")
			if (charId != null) add("char_id = :charId")
		}.joinToString(" AND ").let { if (it.isEmpty()) "" else "WHERE $it" }
		var q = jdbc.sql("SELECT * FROM server_command $where ORDER BY cmd_id DESC LIMIT :limit").param("limit", limit)
		if (status != null) q = q.param("status", status)
		if (charId != null) q = q.param("charId", charId)
		return q.query(::map).list()
	}

	fun get(id: Long): CommandView =
		jdbc.sql("SELECT * FROM server_command WHERE cmd_id = :id").param("id", id).query(::map).optional()
			.orElseGet { notFound("명령 $id") }

	private fun map(rs: java.sql.ResultSet, @Suppress("UNUSED_PARAMETER") n: Int) = CommandView(
		cmdId = rs.getLong("cmd_id"),
		type = rs.getString("type"),
		accountId = rs.getLong("account_id").takeUnless { rs.wasNull() },
		charId = rs.getLong("char_id").takeUnless { rs.wasNull() },
		payload = rs.getString("payload"),
		status = rs.getInt("status"),
		result = rs.getString("result"),
		createdAt = rs.getObject("created_at", LocalDateTime::class.java),
		processedAt = rs.getObject("processed_at", LocalDateTime::class.java),
	)
}

@RestController
@RequestMapping("/admin/commands")
class CommandController(private val commands: ServerCommands) {
	/** status: 0 대기 1 완료 2 실패 (비우면 전부) */
	@GetMapping
	fun list(
		@RequestParam(required = false) status: Int?,
		@RequestParam(required = false) charId: Long?,
		@RequestParam(defaultValue = "100") limit: Int,
	): List<CommandView> = commands.list(status, charId, limit.coerceIn(1, 500))

	@GetMapping("/{id}")
	fun get(@PathVariable id: Long): CommandView = commands.get(id)
}
