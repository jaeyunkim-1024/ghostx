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
import org.springframework.dao.DuplicateKeyException
import org.springframework.http.HttpStatus
import org.springframework.jdbc.core.simple.JdbcClient
import org.springframework.transaction.annotation.Transactional
import org.springframework.web.bind.annotation.GetMapping
import org.springframework.web.bind.annotation.PathVariable
import org.springframework.web.bind.annotation.PostMapping
import org.springframework.web.bind.annotation.RequestBody
import org.springframework.web.bind.annotation.RequestMapping
import org.springframework.web.bind.annotation.RequestParam
import org.springframework.web.bind.annotation.RestController
import java.security.Principal
import java.time.LocalDateTime

/**
 * 캐릭터 조회 + 변경 명령 (설계 §2-3, §4-8).
 * character·character_item 은 직접 쓰지 않는다 — 이동·이름 변경·아이템 지급 · 회수 · 강화 · 값 수정 · 우편 · 던전 이동은 server_command 로 게임 서버에 맡김
 * (접속 중이든 아니든 게임 서버 한 곳에서만 써서 충돌·덮어쓰기 없음 — 접속 중이면 메모리까지 바로 반영).
 * 예외 = 삭제 · 복구 (A7 2026-11-30): 접속 안 한 캐릭터만, 관리자 서버가 DB 에 직접 (게임 API 의 삭제 규칙과 같음 — slot 비움, 이름은 7일 뒤 API 가 풀어 줌) + 명령 기록.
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
		/** 다섯 스탯 힘 · 기 · 체 · 속 · 인 (migration 010 — 없으면 빈 목록) */
		val stats: List<Int> = emptyList(),
		/** 계정 상태 0 정상 1 비활성 2 삭제 */
		val accountStatus: Int = 0,
	)
	data class ItemRow(val itemUid: Long, val itemId: Int, val itemName: String?, val container: Int, val slot: Int, val count: Int, val enhance: Int)
	data class CharacterDetail(val character: CharacterRow, val items: List<ItemRow>)
	data class CommandAccepted(val cmdId: Long)
	data class Page<T>(val items: List<T>, val total: Long, val page: Int, val size: Int)

	data class MoveRequest(val mapId: Int, val x: Float? = null, val z: Float? = null)
	/** mapId = 그 미션 안 방 (비우면 미션 입장 맵 — 12-03 미션/맵 2단 선택) */
	data class MissionRequest(val missionId: Int, val mapId: Int? = null)
	data class RenameRequest(val name: String)
	data class GrantRequest(val itemId: Int, @field:Min(1) @field:Max(999) val count: Int = 1)
	/** 주어진 칸만 바꿈. 최종 검사(경험치 필요량 · 남은 스탯 포인트 · 패시브)는 게임 서버 CHAR_EDIT */
	data class EditRequest(val level: Int? = null, val exp: Long? = null, val gold: Long? = null, val bp: Long? = null, val stats: List<Int>? = null)
	data class RemoveRequest(val count: Int? = null)
	data class EnhanceRequest(val enhance: Int)
	data class MailRequest(val text: String, val itemId: Int? = null, val count: Int? = null)
	data class RestoreRequest(val name: String? = null, val slot: Int? = null)
	data class DirectResult(val cmdId: Long, val result: String)

	private val select = """
		SELECT c.*, a.email AS account_email, a.status AS account_status, (a.online_char_id = c.char_id) AS is_online
		FROM `character` c JOIN account a ON a.account_id = c.account_id
	""".trimIndent()

	private fun map(rs: java.sql.ResultSet, @Suppress("UNUSED_PARAMETER") n: Int): CharacterRow {
		val cols = (1..rs.metaData.columnCount).map { rs.metaData.getColumnLabel(it) }.toHashSet()
		val stats = STAT_COLS.takeIf { cols.containsAll(it) }?.map { rs.getInt(it) } ?: emptyList()
		return CharacterRow(
			charId = rs.getLong("char_id"), accountId = rs.getLong("account_id"), accountEmail = rs.getString("account_email"),
			slot = rs.getInt("slot").takeUnless { rs.wasNull() }, name = rs.getString("name"),
			gender = rs.getInt("gender"), appearanceId = rs.getInt("appearance_id"), level = rs.getInt("level"),
			exp = rs.getLong("exp"), gold = rs.getLong("gold"), bp = rs.getLong("bp"), hp = rs.getInt("hp"), mp = rs.getInt("mp"),
			mapId = rs.getInt("map_id"), posX = rs.getFloat("pos_x"), posZ = rs.getFloat("pos_z"),
			playSeconds = rs.getInt("play_seconds"), online = rs.getBoolean("is_online"),
			createdAt = rs.getObject("created_at", LocalDateTime::class.java),
			deletedAt = rs.getObject("deleted_at", LocalDateTime::class.java),
			stats = stats, accountStatus = rs.getInt("account_status"),
		)
	}

	/**
	 * 검색 + 페이징 (관리자 화면 원칙: 긴 목록은 전부 페이징). q = 이름 일부 또는 캐릭터 번호, 비우면 전부
	 * (삭제 뒤 7일이 지나 이름이 비워진 캐릭터도 「삭제 포함」이면 나옴 — 예전엔 name LIKE 라 빠졌음).
	 */
	@GetMapping
	fun list(
		@RequestParam(defaultValue = "") q: String,
		@RequestParam(defaultValue = "false") includeDeleted: Boolean,
		@RequestParam(defaultValue = "0") page: Int,
		@RequestParam(defaultValue = "50") size: Int,
	): Page<CharacterRow> {
		val s = size.coerceIn(1, 200)
		val p = page.coerceAtLeast(0)
		val needle = q.trim()
		val conds = buildList {
			if (!includeDeleted) add("c.deleted_at IS NULL")
			if (needle.isNotEmpty()) add(if (needle.toLongOrNull() != null) "(c.char_id = :id OR c.name LIKE :q)" else "c.name LIKE :q")
		}
		val where = if (conds.isEmpty()) "" else "WHERE " + conds.joinToString(" AND ")
		fun spec(sql: String): JdbcClient.StatementSpec {
			var st = jdbc.sql(sql)
			if (needle.isNotEmpty()) st = st.param("q", "%$needle%")
			needle.toLongOrNull()?.let { st = st.param("id", it) }
			return st
		}
		val total = spec("SELECT COUNT(*) FROM `character` c $where").query(Long::class.java).single()
		val items = spec("$select $where ORDER BY c.char_id DESC LIMIT :limit OFFSET :offset")
			.param("limit", s).param("offset", p * s).query(::map).list()
		return Page(items, total, p, s)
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

	/** 캐릭터 이동 — 마을 · 필드 (상시 룸). 던전(미션)은 /mission */
	@PostMapping("/{id}/move")
	fun move(@PathVariable id: Long, @RequestBody req: MoveRequest): CommandAccepted {
		val c = alive(id)
		val m = meta.map(req.mapId) ?: badRequest("맵 ${req.mapId} 이 data/maps.csv 에 없습니다.")
		if (m.kind != "town" && m.kind != "field") badRequest("마을 · 필드로만 옮길 수 있습니다 (${m.name} 은 던전 — 던전은 「던전(미션)으로 이동」).")
		val payload = buildMap<String, Any?> {
			put("mapId", req.mapId)
			req.x?.let { put("x", it) }
			req.z?.let { put("z", it) }
		}
		return CommandAccepted(commands.enqueue(CommandType.CHAR_MOVE, c.accountId, id, payload))
	}

	/**
	 * 던전(미션)으로 — mapId 없으면 입장 맵, 있으면 그 미션 안의 그 방 (12-03). 접속 중 · 혼자일 때만 (던전 = 파티 인스턴스, 오프라인 위치로 저장 안 됨).
	 * 같은 미션 진행 안이면 게임 서버가 같은 진행의 그 방으로 옮김 (GameWorld.AdminCommands.cs CmdMission)
	 */
	@PostMapping("/{id}/mission")
	fun mission(@PathVariable id: Long, @RequestBody req: MissionRequest): CommandAccepted {
		val c = alive(id)
		val m = meta.mission(req.missionId) ?: badRequest("미션 ${req.missionId} 이 data/missions.csv 에 없습니다.")
		if (!c.online) badRequest("접속 중인 캐릭터만 던전(미션)으로 옮길 수 있습니다 — 오프라인이면 마을 · 필드로만.")
		val payload = buildMap<String, Any?> {
			put("missionId", m.id)
			req.mapId?.let { mapId ->
				if (mapId !in m.maps) badRequest("맵 $mapId 은 미션 ${m.title} 의 맵이 아닙니다 (data/mission_maps.csv).")
				if (mapId !in m.enterMaps) badRequest("맵 $mapId 은 아직 조립되지 않아 들어갈 수 없습니다 (data/maps.csv 던전 맵 아님).")
				put("mapId", mapId)
			}
		}
		return CommandAccepted(commands.enqueue(CommandType.CHAR_MISSION, c.accountId, id, payload))
	}

	/** 이름 변경 — 중복은 게임 서버가 최종 확인 (여기서는 미리 걸러 줌) */
	@PostMapping("/{id}/rename")
	fun rename(@PathVariable id: Long, @RequestBody req: RenameRequest): CommandAccepted {
		val c = alive(id)
		val name = req.name.trim()
		if (!NAME.matches(name)) badRequest("캐릭터 이름은 한글·영문·숫자 2~12자입니다.")
		if (nameTaken(name, id)) throw ApiException(HttpStatus.CONFLICT, "name_taken", "이미 쓰이는 캐릭터 이름입니다.")
		return CommandAccepted(commands.enqueue(CommandType.CHAR_RENAME, c.accountId, id, mapOf("name" to name)))
	}

	/** 아이템 지급 → 게임 서버가 가방 빈 칸에 넣고 item_log(4 관리자 지급) */
	@PostMapping("/{id}/grant-item")
	fun grant(@PathVariable id: Long, @Valid @RequestBody req: GrantRequest): CommandAccepted {
		val c = alive(id)
		val item = meta.item(req.itemId) ?: badRequest("아이템 ${req.itemId} 이 아이템 표(items.csv · arm_items.csv)에 없습니다.")
		if (req.count > item.stack) badRequest("${item.name} 은(는) 한 번에 ${item.stack}개까지 지급할 수 있습니다.")
		return CommandAccepted(commands.enqueue(CommandType.ITEM_GRANT, c.accountId, id, mapOf("itemId" to req.itemId, "count" to req.count)))
	}

	data class OwnedTitle(val titleId: Int, val name: String?, val standby: Boolean, val expiresAt: LocalDateTime?, val createdAt: LocalDateTime)
	/** current = 장착한 칭호 (0 = 없음) · owned = 가진 칭호(받은 순서) · all = titles.csv 전체 (고르기용) */
	data class TitlesView(val current: Int, val owned: List<OwnedTitle>, val all: List<GameMeta.Title>)
	data class TitleGrantRequest(val titleId: Int, val equip: Boolean = false)
	data class TitleEquipRequest(val titleId: Int)

	/** 명예칭호 — 읽기는 DB 그대로, 바꾸기는 게임 서버 명령 (접속 중이면 바로, 아니면 다음 접속 때) */
	@GetMapping("/{id}/titles")
	fun titles(@PathVariable id: Long): TitlesView {
		find(id)
		val current = jdbc.sql("SELECT title_id FROM `character` WHERE char_id = :id").param("id", id).query(Int::class.java).single()
		val owned = jdbc.sql("SELECT title_id, standby, expires_at, created_at FROM character_title WHERE char_id = :id ORDER BY created_at, title_id")
			.param("id", id).query { rs, _ ->
				val tid = rs.getInt("title_id")
				OwnedTitle(tid, meta.title(tid)?.name, rs.getInt("standby") != 0,
					rs.getObject("expires_at", LocalDateTime::class.java), rs.getObject("created_at", LocalDateTime::class.java))
			}.list()
		return TitlesView(current, owned, meta.titles)
	}

	/** 칭호 지급 (equip = 같이 장착 — 목록이 가득 차 대기열로 가게 되면 지급도 안 하고 실패) */
	@PostMapping("/{id}/titles/grant")
	fun grantTitle(@PathVariable id: Long, @RequestBody req: TitleGrantRequest): CommandAccepted {
		val c = alive(id)
		meta.title(req.titleId) ?: badRequest("칭호 ${req.titleId} 이 titles.csv 에 없습니다.")
		return CommandAccepted(commands.enqueue(CommandType.TITLE_GRANT, c.accountId, id, mapOf("titleId" to req.titleId, "equip" to req.equip)))
	}

	/** 가진 칭호 회수 (장착 중이면 해제까지) */
	@PostMapping("/{id}/titles/{titleId}/remove")
	fun removeTitle(@PathVariable id: Long, @PathVariable titleId: Int): CommandAccepted {
		val c = alive(id)
		val has = jdbc.sql("SELECT COUNT(*) FROM character_title WHERE char_id = :id AND title_id = :t").param("id", id).param("t", titleId).query(Int::class.java).single()
		if (has == 0) badRequest("이 캐릭터가 가진 칭호가 아닙니다 ($titleId).")
		return CommandAccepted(commands.enqueue(CommandType.TITLE_REMOVE, c.accountId, id, mapOf("titleId" to titleId)))
	}

	/** 장착 · 해제 (titleId 0 = 해제) */
	@PostMapping("/{id}/titles/equip")
	fun equipTitle(@PathVariable id: Long, @RequestBody req: TitleEquipRequest): CommandAccepted {
		val c = alive(id)
		if (req.titleId != 0) meta.title(req.titleId) ?: badRequest("칭호 ${req.titleId} 이 titles.csv 에 없습니다.")
		return CommandAccepted(commands.enqueue(CommandType.TITLE_EQUIP, c.accountId, id, mapOf("titleId" to req.titleId)))
	}

	/** 레벨 · 경험치 · 소지금(원) · BP · 다섯 스탯 직접 수정 → 게임 서버 CHAR_EDIT (접속 중 즉시, 아니면 DB) */
	@PostMapping("/{id}/edit")
	fun edit(@PathVariable id: Long, @RequestBody req: EditRequest): CommandAccepted {
		val c = alive(id)
		val payload = buildMap<String, Any?> {
			req.level?.let { if (it < 1 || it > MAX_LEVEL_GUARD) badRequest("레벨은 1 이상입니다 (만렙은 게임 서버가 확인)."); put("level", it) }
			req.exp?.let { if (it < 0) badRequest("경험치는 0 이상입니다."); put("exp", it) }
			req.gold?.let { if (it < 0 || it > GOLD_MAX) badRequest("소지금은 0 ~ ${"%,d".format(GOLD_MAX)}원 입니다."); put("gold", it) }
			req.bp?.let { if (it < 0 || it > BP_MAX) badRequest("BP 는 0 ~ ${"%,d".format(BP_MAX)} 입니다."); put("bp", it) }
			req.stats?.let {
				if (it.size != 5) badRequest("스탯은 5개(힘 · 기 · 체 · 속 · 인)입니다.")
				if (it.any { v -> v < 1 || v > Short.MAX_VALUE }) badRequest("스탯 값이 올바르지 않습니다.")
				put("stats", it)
			}
		}
		if (payload.isEmpty()) badRequest("바꿀 값이 없습니다.")
		return CommandAccepted(commands.enqueue(CommandType.CHAR_EDIT, c.accountId, id, payload))
	}

	/** 아이템 회수(개수) · 삭제(count 없음 = 그 칸 전부) → 게임 서버 ITEM_REMOVE (item_log 90) */
	@PostMapping("/{id}/items/{uid}/remove")
	fun removeItem(@PathVariable id: Long, @PathVariable uid: Long, @RequestBody req: RemoveRequest): CommandAccepted {
		val c = alive(id)
		val (count, container, slot) = itemOf(id, uid)
		if (req.count != null && (req.count < 1 || req.count > count)) badRequest("회수 개수는 1~$count 입니다.")
		if (container == 1 && slot == 0) badRequest("장착 중인 활성 요괴병기는 회수할 수 없습니다.")
		val payload = buildMap<String, Any?> { put("itemUid", uid); req.count?.let { put("count", it) } }
		return CommandAccepted(commands.enqueue(CommandType.ITEM_REMOVE, c.accountId, id, payload))
	}

	/** character_item.enhance 칸 수정 → 게임 서버 ITEM_ENHANCE */
	@PostMapping("/{id}/items/{uid}/enhance")
	fun enhanceItem(@PathVariable id: Long, @PathVariable uid: Long, @RequestBody req: EnhanceRequest): CommandAccepted {
		val c = alive(id)
		itemOf(id, uid)
		if (req.enhance < 0 || req.enhance > ENHANCE_MAX) badRequest("강화 값은 0~$ENHANCE_MAX 입니다.")
		return CommandAccepted(commands.enqueue(CommandType.ITEM_ENHANCE, c.accountId, id, mapOf("itemUid" to uid, "enhance" to req.enhance)))
	}

	/** 우편(쪽지)으로 보상 → 게임 서버 MAIL_SEND (보낸 사람 「관리자」, 받기는 기존 쪽지 받기) */
	@PostMapping("/{id}/mail")
	fun mail(@PathVariable id: Long, @RequestBody req: MailRequest): CommandAccepted {
		val c = alive(id)
		val text = req.text.trim()
		if (text.isEmpty()) badRequest("우편 내용을 쓰세요.")
		if (text.length > MAIL_TEXT_MAX) badRequest("우편 내용은 ${MAIL_TEXT_MAX}자까지입니다.")
		val payload = buildMap<String, Any?> {
			put("text", text)
			if (req.itemId != null) {
				val item = meta.item(req.itemId) ?: badRequest("아이템 ${req.itemId} 이 아이템 표에 없습니다.")
				val n = req.count ?: 1
				if (n < 1 || n > item.stack.coerceAtLeast(1)) badRequest("${item.name} 은(는) 우편 한 통에 1~${item.stack.coerceAtLeast(1)}개입니다.")
				put("itemId", item.id); put("count", n)
			}
		}
		return CommandAccepted(commands.enqueue(CommandType.MAIL_SEND, c.accountId, id, payload))
	}

	/** 캐릭터 삭제 — 게임 API 삭제와 같은 규칙(접속 중 · 크루 소속이면 거절, slot 비움, 이름은 7일 유지). DB 직접 + 명령 기록 */
	@PostMapping("/{id}/delete")
	@Transactional
	fun delete(@PathVariable id: Long, principal: Principal?): DirectResult {
		val c = alive(id)
		if (c.online) badRequest("접속 중인 캐릭터는 삭제할 수 없습니다 — 먼저 계정 화면에서 접속 끊기.")
		if (inCrew(id)) badRequest("크루에 소속된 캐릭터는 삭제할 수 없습니다 (게임 규칙 s_01798).")
		val n = jdbc.sql(
			"""UPDATE `character` c JOIN account a ON a.account_id = c.account_id
			   SET c.deleted_at = NOW(), c.slot = NULL
			   WHERE c.char_id = :id AND c.deleted_at IS NULL AND (a.online_char_id IS NULL OR a.online_char_id <> c.char_id)"""
		).param("id", id).update()
		if (n == 0) badRequest("삭제하지 못했습니다 (그 사이 접속했거나 이미 삭제됨).")
		val result = "삭제 — ${c.name} (슬롯 ${c.slot} 비움, 이름은 ${NAME_HOLD_DAYS}일 뒤 풀림)"
		return DirectResult(commands.logDirect(CommandType.CHAR_DELETE, c.accountId, id, mapOf("name" to c.name, "slot" to c.slot), result, principal?.name), result)
	}

	/**
	 * 삭제한 캐릭터 복구: 빈 슬롯(지정 또는 가장 앞) · 이름(7일이 지나 비워졌으면 새 이름 필요). 계정이 삭제 상태면 먼저 계정 복구.
	 */
	@PostMapping("/{id}/restore")
	@Transactional
	fun restore(@PathVariable id: Long, @RequestBody req: RestoreRequest, principal: Principal?): DirectResult {
		val c = find(id)
		if (c.deletedAt == null) badRequest("삭제된 캐릭터가 아닙니다.")
		if (c.accountStatus == ACCOUNT_DELETED) badRequest("계정이 삭제 상태입니다 — 계정 화면에서 먼저 계정 복구.")
		val used = jdbc.sql("SELECT slot FROM `character` WHERE account_id = :a AND deleted_at IS NULL AND slot IS NOT NULL FOR UPDATE")
			.param("a", c.accountId).query(Int::class.java).list().toSet()
		val slot = req.slot ?: (0 until MAX_SLOTS).firstOrNull { it !in used } ?: badRequest("빈 슬롯이 없습니다 (캐릭터 $MAX_SLOTS 개 사용 중).")
		if (slot !in 0 until MAX_SLOTS) badRequest("슬롯은 0~${MAX_SLOTS - 1} 입니다.")
		if (slot in used) badRequest("슬롯 $slot 에 다른 캐릭터가 있습니다.")
		val name = c.name ?: req.name?.trim()?.takeIf { it.isNotEmpty() } ?: badRequest("삭제 뒤 ${NAME_HOLD_DAYS}일이 지나 이름이 풀렸습니다 — 새 이름을 넣으세요.")
		if (c.name == null) {
			if (!NAME.matches(name)) badRequest("캐릭터 이름은 한글·영문·숫자 2~12자입니다.")
			if (nameTaken(name, id)) throw ApiException(HttpStatus.CONFLICT, "name_taken", "이미 쓰이는 캐릭터 이름입니다.")
		}
		try {
			jdbc.sql("UPDATE `character` SET deleted_at = NULL, slot = :slot, name = :name WHERE char_id = :id AND deleted_at IS NOT NULL")
				.param("slot", slot).param("name", name).param("id", id).update()
		} catch (e: DuplicateKeyException) {
			throw ApiException(HttpStatus.CONFLICT, "name_taken", "슬롯 또는 이름이 이미 쓰이고 있습니다.")
		}
		val result = "복구 — $name (슬롯 $slot)"
		return DirectResult(commands.logDirect(CommandType.CHAR_RESTORE, c.accountId, id, mapOf("name" to name, "slot" to slot), result, principal?.name), result)
	}

	private fun itemOf(charId: Long, uid: Long): Triple<Int, Int, Int> =
		jdbc.sql("SELECT count, container, slot FROM character_item WHERE item_uid = :u AND char_id = :c").param("u", uid).param("c", charId)
			.query { rs, _ -> Triple(rs.getInt(1), rs.getInt(2), rs.getInt(3)) }.optional().orElseGet { notFound("아이템 칸 $uid") }

	private fun nameTaken(name: String, id: Long) =
		jdbc.sql("SELECT COUNT(*) FROM `character` WHERE name = :n AND char_id <> :id").param("n", name).param("id", id).query(Long::class.java).single() > 0

	private fun inCrew(id: Long): Boolean {
		val has = jdbc.sql("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = DATABASE() AND table_name = 'crew_member'").query(Long::class.java).single() > 0
		return has && jdbc.sql("SELECT COUNT(*) FROM crew_member WHERE char_id = :id").param("id", id).query(Long::class.java).single() > 0
	}

	private fun find(id: Long): CharacterRow =
		jdbc.sql("$select WHERE c.char_id = :id").param("id", id).query(::map).optional().orElseGet { notFound("캐릭터 $id") }

	private fun alive(id: Long): CharacterRow = find(id).also {
		if (it.deletedAt != null) badRequest("삭제된 캐릭터입니다.")
	}

	companion object {
		/** 게임 API 와 같은 규칙 */
		val NAME = Regex("^[가-힣A-Za-z0-9]{2,12}$")
		val STAT_COLS = listOf("stat_str", "stat_spr", "stat_vit", "stat_dex", "stat_pat")
		/** 게임 API CharacterEndpoints.MaxSlots · NameHoldDays 와 같음 */
		const val MAX_SLOTS = 3
		const val NAME_HOLD_DAYS = 7
		const val ACCOUNT_DELETED = 2
		/** 게임 서버 GameWorld.AdminGoldMax · AdminBpMax · AdminEnhanceMax 와 같음 (원작 숫자 없음 — 관리 화면 범위) */
		const val GOLD_MAX = 9_999_999_999L
		const val BP_MAX = 9_999_999_999L
		const val ENHANCE_MAX = 100
		/** 쪽지 글 최대 (Shared SocialRules.MailTextMax) */
		const val MAIL_TEXT_MAX = 200
		/** 레벨 1차 거름 (실제 만렙 player.csv max_level 은 게임 서버가 확인) */
		const val MAX_LEVEL_GUARD = 999
	}
}
