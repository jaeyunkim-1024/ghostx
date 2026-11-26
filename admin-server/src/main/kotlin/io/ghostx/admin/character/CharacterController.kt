package io.ghostx.admin.character

import io.ghostx.admin.command.CommandType
import io.ghostx.admin.command.ServerCommands
import io.ghostx.admin.meta.GameMeta
import io.ghostx.admin.web.ApiException
import io.ghostx.admin.web.badRequest
import io.ghostx.admin.web.notFound
import jakarta.validation.Valid
import jakarta.validation.constraints.Max
import jakarta.validation.constraints.Min
import org.springframework.http.HttpStatus
import org.springframework.jdbc.core.simple.JdbcClient
import org.springframework.web.bind.annotation.GetMapping
import org.springframework.web.bind.annotation.PathVariable
import org.springframework.web.bind.annotation.PostMapping
import org.springframework.web.bind.annotation.RequestBody
import org.springframework.web.bind.annotation.RequestMapping
import org.springframework.web.bind.annotation.RequestParam
import org.springframework.web.bind.annotation.RestController
import java.time.LocalDateTime

/**
 * 캐릭터 조회 + 변경 명령 (설계 §2-3, §4-8).
 * character·character_item 은 직접 쓰지 않는다 — 이동·이름 변경·아이템 지급은 server_command 로 게임 서버에 맡김
 * (접속 중이든 아니든 게임 서버 한 곳에서만 써서 충돌·덮어쓰기 없음).
 */
@RestController
@RequestMapping("/admin/characters")
class CharacterController(
	private val jdbc: JdbcClient,
	private val commands: ServerCommands,
	private val meta: GameMeta,
) {
	data class CharacterRow(
		val charId: Long, val accountId: Long, val accountEmail: String, val slot: Int?, val name: String?,
		val gender: Int, val appearanceId: Int, val level: Int, val exp: Long, val gold: Long, val bp: Long,
		val hp: Int, val mp: Int, val mapId: Int, val posX: Float, val posZ: Float,
		val playSeconds: Int, val online: Boolean,
		val createdAt: LocalDateTime, val deletedAt: LocalDateTime?,
	)
	data class ItemRow(val itemUid: Long, val itemId: Int, val itemName: String?, val container: Int, val slot: Int, val count: Int, val enhance: Int)
	data class CharacterDetail(val character: CharacterRow, val items: List<ItemRow>)
	data class CommandAccepted(val cmdId: Long)

	data class MoveRequest(val mapId: Int, val x: Float? = null, val z: Float? = null)
	data class RenameRequest(val name: String)
	data class GrantRequest(val itemId: Int, @field:Min(1) @field:Max(999) val count: Int = 1)

	private val select = """
		SELECT c.*, a.email AS account_email, (a.online_char_id = c.char_id) AS is_online
		FROM `character` c JOIN account a ON a.account_id = c.account_id
	""".trimIndent()

	private fun map(rs: java.sql.ResultSet, @Suppress("UNUSED_PARAMETER") n: Int) = CharacterRow(
		charId = rs.getLong("char_id"), accountId = rs.getLong("account_id"), accountEmail = rs.getString("account_email"),
		slot = rs.getInt("slot").takeUnless { rs.wasNull() }, name = rs.getString("name"),
		gender = rs.getInt("gender"), appearanceId = rs.getInt("appearance_id"), level = rs.getInt("level"),
		exp = rs.getLong("exp"), gold = rs.getLong("gold"), bp = rs.getLong("bp"), hp = rs.getInt("hp"), mp = rs.getInt("mp"),
		mapId = rs.getInt("map_id"), posX = rs.getFloat("pos_x"), posZ = rs.getFloat("pos_z"),
		playSeconds = rs.getInt("play_seconds"), online = rs.getBoolean("is_online"),
		createdAt = rs.getObject("created_at", LocalDateTime::class.java),
		deletedAt = rs.getObject("deleted_at", LocalDateTime::class.java),
	)

	/** 이름 검색 (삭제된 캐릭터 포함 여부 선택) */
	@GetMapping
	fun list(
		@RequestParam(defaultValue = "") q: String,
		@RequestParam(defaultValue = "false") includeDeleted: Boolean,
		@RequestParam(defaultValue = "100") limit: Int,
	): List<CharacterRow> {
		val del = if (includeDeleted) "" else "AND c.deleted_at IS NULL"
		return jdbc.sql("$select WHERE c.name LIKE :q $del ORDER BY c.char_id DESC LIMIT :limit")
			.param("q", "%${q.trim()}%").param("limit", limit.coerceIn(1, 500))
			.query(::map).list()
	}

	@GetMapping("/{id}")
	fun detail(@PathVariable id: Long): CharacterDetail {
		val c = find(id)
		val items = jdbc.sql(
			"SELECT item_uid, item_id, container, slot, count, enhance FROM character_item WHERE char_id = :id ORDER BY container DESC, slot"
		).param("id", id).query { rs, _ ->
			val itemId = rs.getInt("item_id")
			ItemRow(rs.getLong("item_uid"), itemId, meta.item(itemId)?.name, rs.getInt("container"), rs.getInt("slot"), rs.getInt("count"), rs.getInt("enhance"))
		}.list()
		return CharacterDetail(c, items)
	}

	/** 캐릭터 이동 (마을 맵만 — 던전은 파티 인스턴스라 지정 불가) */
	@PostMapping("/{id}/move")
	fun move(@PathVariable id: Long, @RequestBody req: MoveRequest): CommandAccepted {
		val c = alive(id)
		val m = meta.map(req.mapId) ?: badRequest("맵 ${req.mapId} 이 data/maps.csv 에 없습니다.")
		if (m.kind != "town") badRequest("마을 맵으로만 옮길 수 있습니다 (${m.name} 은 ${m.kind}).")
		val payload = buildMap<String, Any?> {
			put("mapId", req.mapId)
			req.x?.let { put("x", it) }
			req.z?.let { put("z", it) }
		}
		return CommandAccepted(commands.enqueue(CommandType.CHAR_MOVE, c.accountId, id, payload))
	}

	/** 이름 변경 — 중복은 게임 서버가 최종 확인 (여기서는 미리 걸러 줌) */
	@PostMapping("/{id}/rename")
	fun rename(@PathVariable id: Long, @RequestBody req: RenameRequest): CommandAccepted {
		val c = alive(id)
		val name = req.name.trim()
		if (!NAME.matches(name)) badRequest("캐릭터 이름은 한글·영문·숫자 2~12자입니다.")
		val taken = jdbc.sql("SELECT COUNT(*) FROM `character` WHERE name = :n AND char_id <> :id").param("n", name).param("id", id)
			.query(Long::class.java).single()
		if (taken > 0) throw ApiException(HttpStatus.CONFLICT, "name_taken", "이미 쓰이는 캐릭터 이름입니다.")
		return CommandAccepted(commands.enqueue(CommandType.CHAR_RENAME, c.accountId, id, mapOf("name" to name)))
	}

	/** 아이템 지급 → 게임 서버가 가방 빈 칸에 넣고 item_log(4 관리자 지급) */
	@PostMapping("/{id}/grant-item")
	fun grant(@PathVariable id: Long, @Valid @RequestBody req: GrantRequest): CommandAccepted {
		val c = alive(id)
		val item = meta.item(req.itemId) ?: badRequest("아이템 ${req.itemId} 이 data/items.csv 에 없습니다.")
		if (req.count > item.stack) badRequest("${item.name} 은(는) 한 번에 ${item.stack}개까지 지급할 수 있습니다.")
		return CommandAccepted(commands.enqueue(CommandType.ITEM_GRANT, c.accountId, id, mapOf("itemId" to req.itemId, "count" to req.count)))
	}

	private fun find(id: Long): CharacterRow =
		jdbc.sql("$select WHERE c.char_id = :id").param("id", id).query(::map).optional().orElseGet { notFound("캐릭터 $id") }

	private fun alive(id: Long): CharacterRow = find(id).also {
		if (it.deletedAt != null) badRequest("삭제된 캐릭터입니다.")
	}

	companion object {
		/** 게임 API 와 같은 규칙 */
		val NAME = Regex("^[가-힣A-Za-z0-9]{2,12}$")
	}
}
