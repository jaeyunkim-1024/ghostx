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
enum class CommandType {
	CHAR_MOVE, CHAR_RENAME, ITEM_GRANT, ACCOUNT_KICK, SETTINGS_RELOAD,
	// A7 (2026-11-30) — 게임 서버가 실행 (GameWorld.AdminCommands.cs): 접속 중 = 메모리 + DB, 오프라인 = DB
	CHAR_EDIT, ITEM_REMOVE, ITEM_ENHANCE, MAIL_SEND, CHAR_MISSION,
	// A7 — 관리자 서버가 DB 에 직접 처리하고 기록만 남김 (status 1 로 넣어 게임 서버가 집지 않음). 계정 · 삭제 · 초대 코드는 게임 서버 메모리와 무관
	CHAR_DELETE, CHAR_RESTORE, ACCOUNT_DELETE, ACCOUNT_RESTORE, INVITE_CREATE, INVITE_UPDATE,
	// 2026-11-30 — 피드백 처리 상태 (관리자 서버 직접, FeedbackController)
	FEEDBACK_STATUS,
	// 2026-12-01 — 런처 공지사항 작성 · 수정 · 삭제 (#40, 관리자 서버 직접, NoticeController) · 피드백 분류 이동 (#42, FeedbackController)
	NOTICE_CREATE, NOTICE_UPDATE, NOTICE_DELETE, FEEDBACK_CATEGORY,
	// 2026-11-30 — 명예칭호 지급 · 회수 · 장착 (게임 서버 GameWorld.AdminTitles.cs: 접속 중 = 메모리 + DB, 오프라인 = DB)
	TITLE_GRANT, TITLE_REMOVE, TITLE_EQUIP,
}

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

	/**
	 * 관리자 서버가 DB 에 직접 한 일을 명령 기록에 남김 (status 1 완료 · processed_at 지금). 게임 서버 폴러는 status 0 만 읽으므로 실행되지 않음.
	 * payload 에 "direct": true 와 처리한 관리자 아이디.
	 */
	fun logDirect(type: CommandType, accountId: Long?, charId: Long?, payload: Map<String, Any?>, result: String, admin: String?): Long {
		val keys = GeneratedKeyHolder()
		val p = LinkedHashMap<String, Any?>(payload).apply { put("direct", true); put("admin", admin) }
		jdbc.sql("INSERT INTO server_command (type, account_id, char_id, payload, status, result, processed_at) VALUES (:t, :a, :c, :p, 1, :r, NOW())")
			.param("t", type.name)
			.param("a", accountId)
			.param("c", charId)
			.param("p", json.writeValueAsString(p))
			.param("r", result.take(250))
			.update(keys)
		return keys.key!!.toLong()
	}

	data class CommandPage(val items: List<CommandView>, val total: Long, val page: Int, val size: Int)

	/** 페이징 (관리자 화면 원칙: 긴 목록은 전부 페이징) */
	fun list(status: Int?, charId: Long?, accountId: Long?, type: String?, page: Int, size: Int): CommandPage {
		val where = buildList {
			if (status != null) add("status = :status")
			if (charId != null) add("char_id = :charId")
			if (accountId != null) add("account_id = :accountId")
			if (!type.isNullOrBlank()) add("type = :type")
		}.joinToString(" AND ").let { if (it.isEmpty()) "" else "WHERE $it" }
		fun spec(sql: String): JdbcClient.StatementSpec {
			var q = jdbc.sql(sql)
			if (status != null) q = q.param("status", status)
			if (charId != null) q = q.param("charId", charId)
			if (accountId != null) q = q.param("accountId", accountId)
			if (!type.isNullOrBlank()) q = q.param("type", type)
			return q
		}
		val total = spec("SELECT COUNT(*) FROM server_command $where").query(Long::class.java).single()
		val items = spec("SELECT * FROM server_command $where ORDER BY cmd_id DESC LIMIT :limit OFFSET :offset")
			.param("limit", size).param("offset", page * size).query(::map).list()
		return CommandPage(items, total, page, size)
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
	/** status: 0 대기 1 완료 2 실패 (비우면 전부) · type: 명령 종류 · 페이지 page(0부터) · size */
	@GetMapping
	fun list(
		@RequestParam(required = false) status: Int?,
		@RequestParam(required = false) charId: Long?,
		@RequestParam(required = false) accountId: Long?,
		@RequestParam(required = false) type: String?,
		@RequestParam(defaultValue = "0") page: Int,
		@RequestParam(defaultValue = "50") size: Int,
	): ServerCommands.CommandPage = commands.list(status, charId, accountId, type, page.coerceAtLeast(0), size.coerceIn(1, 200))

	@GetMapping("/{id}")
	fun get(@PathVariable id: Long): CommandView = commands.get(id)
}
