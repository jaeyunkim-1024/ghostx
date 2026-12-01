package io.ghostx.admin.notice

import io.ghostx.admin.command.CommandType
import io.ghostx.admin.command.ServerCommands
import io.ghostx.admin.web.badRequest
import io.ghostx.admin.web.notFound
import org.springframework.jdbc.core.simple.JdbcClient
import org.springframework.jdbc.support.GeneratedKeyHolder
import org.springframework.transaction.annotation.Transactional
import org.springframework.web.bind.annotation.DeleteMapping
import org.springframework.web.bind.annotation.GetMapping
import org.springframework.web.bind.annotation.PathVariable
import org.springframework.web.bind.annotation.PostMapping
import org.springframework.web.bind.annotation.PutMapping
import org.springframework.web.bind.annotation.RequestBody
import org.springframework.web.bind.annotation.RequestMapping
import org.springframework.web.bind.annotation.RequestParam
import org.springframework.web.bind.annotation.RestController
import java.security.Principal
import java.time.LocalDateTime

/**
 * 런처 「공지사항」 관리 (2026-12-01 사용자 피드백 #40) — 표 notice (031). 작성 · 수정 · 고정 · 게시/숨김 · 삭제.
 * 런처 API(NoticeEndpoints)는 게시(visible) 글만 로그인 회원에게 읽기 전용으로 보여 줌 (고정 먼저 · 최신순, 작성자 "관리자 {login_id}").
 * 게임 서버 메모리와 무관 → 관리자 서버가 DB 에 직접 쓰고 명령 기록(NOTICE_*)만 남김.
 */
@RestController
@RequestMapping("/admin/notices")
class NoticeController(private val jdbc: JdbcClient, private val commands: ServerCommands) {
	data class NoticeRow(
		val noticeId: Long, val title: String, val pinned: Boolean, val visible: Boolean, val adminLogin: String, val updatedAdmin: String?,
		val createdAt: LocalDateTime, val updatedAt: LocalDateTime?,
	)
	data class NoticeDetail(val notice: NoticeRow, val body: String)
	data class NoticePage(val items: List<NoticeRow>, val total: Long, val page: Int, val size: Int)
	/** 쓰기 · 수정 공용. pinned · visible 을 비우면 쓰기 = 고정 안 함 · 게시, 수정 = 그대로 */
	data class NoticeRequest(val title: String? = null, val body: String? = null, val pinned: Boolean? = null, val visible: Boolean? = null)

	private val select = "SELECT notice_id, title, pinned, visible, admin_login, updated_admin, created_at, updated_at FROM notice"

	private fun map(rs: java.sql.ResultSet, @Suppress("UNUSED_PARAMETER") n: Int) = NoticeRow(
		rs.getLong("notice_id"), rs.getString("title"), rs.getInt("pinned") != 0, rs.getInt("visible") != 0, rs.getString("admin_login"),
		rs.getString("updated_admin"), rs.getObject("created_at", LocalDateTime::class.java), rs.getObject("updated_at", LocalDateTime::class.java),
	)

	/** 목록 (숨김 포함) — q = 제목 · 본문 검색. 런처와 같은 순서(고정 먼저 · 최신순) */
	@GetMapping
	fun list(
		@RequestParam(defaultValue = "") q: String,
		@RequestParam(defaultValue = "0") page: Int,
		@RequestParam(defaultValue = "50") size: Int,
	): NoticePage {
		val s = size.coerceIn(1, 200); val p = page.coerceAtLeast(0)
		val like = "%${q.trim()}%"
		val where = "WHERE (title LIKE :q OR body LIKE :q)"
		val total = jdbc.sql("SELECT COUNT(*) FROM notice $where").param("q", like).query(Long::class.java).single()
		val items = jdbc.sql("$select $where ORDER BY pinned DESC, notice_id DESC LIMIT :limit OFFSET :offset")
			.param("q", like).param("limit", s).param("offset", p * s).query(::map).list()
		return NoticePage(items, total, p, s)
	}

	@GetMapping("/{id}")
	fun get(@PathVariable id: Long): NoticeDetail {
		val row = find(id)
		val body = jdbc.sql("SELECT body FROM notice WHERE notice_id = :id").param("id", id).query(String::class.java).single()
		return NoticeDetail(row, body)
	}

	@PostMapping
	@Transactional
	fun create(@RequestBody req: NoticeRequest, principal: Principal?): NoticeDetail {
		val admin = principal?.name ?: badRequest("관리자 로그인이 필요합니다.")
		val (title, body) = check(req)
		val keys = GeneratedKeyHolder()
		jdbc.sql("INSERT INTO notice (title, body, pinned, visible, admin_login) VALUES (:t, :b, :p, :v, :a)")
			.param("t", title).param("b", body).param("p", if (req.pinned == true) 1 else 0).param("v", if (req.visible == false) 0 else 1)
			.param("a", admin).update(keys)
		val id = keys.key!!.toLong()
		commands.logDirect(CommandType.NOTICE_CREATE, null, null, mapOf("noticeId" to id, "title" to title), "공지 #$id '$title' 작성", admin)
		return get(id)
	}

	@PutMapping("/{id}")
	@Transactional
	fun update(@PathVariable id: Long, @RequestBody req: NoticeRequest, principal: Principal?): NoticeDetail {
		val admin = principal?.name ?: badRequest("관리자 로그인이 필요합니다.")
		val cur = find(id)
		val (title, body) = check(req)
		val pinned = req.pinned ?: cur.pinned
		val visible = req.visible ?: cur.visible
		jdbc.sql("UPDATE notice SET title = :t, body = :b, pinned = :p, visible = :v, updated_admin = :a, updated_at = NOW() WHERE notice_id = :id")
			.param("t", title).param("b", body).param("p", if (pinned) 1 else 0).param("v", if (visible) 1 else 0).param("a", admin).param("id", id).update()
		val what = buildList {
			if (title != cur.title) add("제목")
			if (pinned != cur.pinned) add(if (pinned) "고정" else "고정 해제")
			if (visible != cur.visible) add(if (visible) "게시" else "숨김")
		}.ifEmpty { listOf("내용") }.joinToString(" · ")
		commands.logDirect(
			CommandType.NOTICE_UPDATE, null, null, mapOf("noticeId" to id, "title" to title, "pinned" to pinned, "visible" to visible),
			"공지 #$id '$title' 수정 ($what)", admin,
		)
		return get(id)
	}

	@DeleteMapping("/{id}")
	@Transactional
	fun delete(@PathVariable id: Long, principal: Principal?): Map<String, Any> {
		val admin = principal?.name ?: badRequest("관리자 로그인이 필요합니다.")
		val cur = find(id)
		jdbc.sql("DELETE FROM notice WHERE notice_id = :id").param("id", id).update()
		commands.logDirect(CommandType.NOTICE_DELETE, null, null, mapOf("noticeId" to id, "title" to cur.title), "공지 #$id '${cur.title}' 삭제", admin)
		return mapOf("deleted" to id)
	}

	/** 앞뒤 공백 제거 · 빈 값 · 길이 (런처 피드백 게시판과 같은 규칙, 본문은 공지라 더 길게) */
	private fun check(req: NoticeRequest): Pair<String, String> {
		val title = req.title?.trim().orEmpty()
		val body = req.body?.trim().orEmpty()
		if (title.isEmpty()) badRequest("제목을 입력해 주세요.")
		if (title.length > TITLE_MAX) badRequest("제목은 ${TITLE_MAX}자까지 쓸 수 있습니다.")
		if (title.any { it.isISOControl() }) badRequest("제목에 줄바꿈 · 제어 문자는 쓸 수 없습니다.")
		if (body.isEmpty()) badRequest("내용을 입력해 주세요.")
		if (body.length > BODY_MAX) badRequest("내용은 ${BODY_MAX}자까지 쓸 수 있습니다.")
		return title to body
	}

	private fun find(id: Long): NoticeRow =
		jdbc.sql("$select WHERE notice_id = :id").param("id", id).query(::map).optional().orElseGet { notFound("공지 #$id") }

	companion object {
		const val TITLE_MAX = 100
		const val BODY_MAX = 8000
	}
}
