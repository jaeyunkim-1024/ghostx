package io.ghostx.admin.feedback

import io.ghostx.admin.command.CommandType
import io.ghostx.admin.command.ServerCommands
import io.ghostx.admin.web.badRequest
import io.ghostx.admin.web.notFound
import org.springframework.jdbc.core.simple.JdbcClient
import org.springframework.transaction.annotation.Transactional
import org.springframework.web.bind.annotation.GetMapping
import org.springframework.web.bind.annotation.PatchMapping
import org.springframework.web.bind.annotation.PathVariable
import org.springframework.web.bind.annotation.RequestBody
import org.springframework.web.bind.annotation.RequestMapping
import org.springframework.web.bind.annotation.RequestParam
import org.springframework.web.bind.annotation.RestController
import org.springframework.http.CacheControl
import org.springframework.http.MediaType
import org.springframework.http.ResponseEntity
import java.security.Principal
import java.time.Duration
import java.time.LocalDateTime

/**
 * 피드백 처리 상태 관리 (2026-11-30 사용자 요청) — 런처 「피드백」 게시판 글(feedback_post · 024)에 상태(028)를 붙임.
 * 상태 0 요청 · 1 진행 중 · 2 처리 완료 · 3 거절. 거절은 사유 입력 필수 → 그 관리자 이름(login_id)으로 댓글을 자동으로 단다
 * (feedback_comment account_id NULL · admin_login). 런처 API(FeedbackEndpoints)는 상태를 제목 옆 칩으로, 관리자 댓글은 "관리자 ○○" 로 보여 줌.
 * 게임 서버 메모리와 무관 → 관리자 서버가 DB 에 직접 쓰고 명령 기록(FEEDBACK_STATUS)만 남김.
 */
@RestController
@RequestMapping("/admin/feedback")
class FeedbackController(private val jdbc: JdbcClient, private val commands: ServerCommands) {
	data class FeedbackRow(
		val postId: Long, val title: String, val accountId: Long, val author: String, val status: Int, val statusLabel: String,
		val comments: Long, val createdAt: LocalDateTime, val updatedAt: LocalDateTime?, val statusUpdatedAt: LocalDateTime?, val statusAdmin: String?,
		/** 분류 0 QA · 1 정보공유 (031, #42) */
		val category: Int, val categoryLabel: String,
	)
	data class FeedbackComment(val commentId: Long, val author: String, val admin: Boolean, val body: String, val createdAt: LocalDateTime, val updatedAt: LocalDateTime?)
	/** images = 첨부 그림 번호 (037, 올린 순) — 그림은 GET /admin/feedback/images/{번호} (읽기만) */
	data class FeedbackDetail(val post: FeedbackRow, val body: String, val comments: List<FeedbackComment>, val images: List<Long>)
	/** counts = 상태별 글 수 (고른 분류 안), categoryCounts = 분류별 글 수 (전체) */
	data class Page<T>(val items: List<T>, val total: Long, val page: Int, val size: Int, val counts: Map<Int, Long>, val categoryCounts: Map<Int, Long>)
	/** status 0~3. 거절(3)이면 comment(거절 사유) 필수 — 관리자 댓글로 달림. 다른 상태에서 comment 를 주면 그것도 관리자 댓글로 달림 */
	data class StatusRequest(val status: Int, val comment: String? = null)
	/** 분류 옮기기 (회원이 잘못 고른 분류를 관리자가 바로잡음) */
	data class CategoryRequest(val category: Int)

	private val select = """
		SELECT p.post_id, p.title, p.account_id, a.name, p.status, p.category, p.created_at, p.updated_at, p.status_updated_at, p.status_admin,
		       (SELECT COUNT(*) FROM feedback_comment fc WHERE fc.post_id = p.post_id) AS comment_count
		FROM feedback_post p JOIN account a ON a.account_id = p.account_id
	""".trimIndent()

	private fun map(rs: java.sql.ResultSet, @Suppress("UNUSED_PARAMETER") n: Int): FeedbackRow {
		val st = rs.getInt("status")
		val cat = rs.getInt("category")
		return FeedbackRow(
			rs.getLong("post_id"), rs.getString("title"), rs.getLong("account_id"), rs.getString("name"), st, label(st),
			rs.getLong("comment_count"), rs.getObject("created_at", LocalDateTime::class.java), rs.getObject("updated_at", LocalDateTime::class.java),
			rs.getObject("status_updated_at", LocalDateTime::class.java), rs.getString("status_admin"), cat, categoryLabel(cat),
		)
	}

	/**
	 * 목록 — q = 제목 · 본문 · 작성자 검색, status = -1 전체 / 0~3 그 상태만, category = -1 전체 / 0 QA / 1 정보공유.
	 * counts = 상태별 글 수 (검색과 무관, 고른 분류 안), categoryCounts = 분류별 글 수 (전체)
	 */
	@GetMapping
	fun list(
		@RequestParam(defaultValue = "") q: String,
		@RequestParam(defaultValue = "-1") status: Int,
		@RequestParam(defaultValue = "-1") category: Int,
		@RequestParam(defaultValue = "0") page: Int,
		@RequestParam(defaultValue = "50") size: Int,
	): Page<FeedbackRow> {
		val s = size.coerceIn(1, 200); val p = page.coerceAtLeast(0)
		val like = "%${q.trim()}%"
		val where = "WHERE (p.title LIKE :q OR p.body LIKE :q OR a.name LIKE :q) AND (:st < 0 OR p.status = :st) AND (:cat < 0 OR p.category = :cat)"
		val total = jdbc.sql("SELECT COUNT(*) FROM feedback_post p JOIN account a ON a.account_id = p.account_id $where")
			.param("q", like).param("st", status).param("cat", category).query(Long::class.java).single()
		val items = jdbc.sql("$select $where ORDER BY p.post_id DESC LIMIT :limit OFFSET :offset")
			.param("q", like).param("st", status).param("cat", category).param("limit", s).param("offset", p * s).query(::map).list()
		val counts = STATUS.indices.associateWith { 0L }.toMutableMap()
		jdbc.sql("SELECT status, COUNT(*) FROM feedback_post WHERE (:cat < 0 OR category = :cat) GROUP BY status").param("cat", category)
			.query { rs, _ -> rs.getInt(1) to rs.getLong(2) }.list()
			.forEach { (k, v) -> counts[k] = v }
		val categoryCounts = CATEGORY.indices.associateWith { 0L }.toMutableMap()
		jdbc.sql("SELECT category, COUNT(*) FROM feedback_post GROUP BY category").query { rs, _ -> rs.getInt(1) to rs.getLong(2) }.list()
			.forEach { (k, v) -> categoryCounts[k] = v }
		return Page(items, total, p, s, counts, categoryCounts)
	}

	/** 분류 옮기기 — QA ↔ 정보공유. 처리 상태 값은 그대로 둠 (정보공유에선 안 보일 뿐, QA 로 되돌리면 다시 보임) */
	@PatchMapping("/{id}/category")
	@Transactional
	fun updateCategory(@PathVariable id: Long, @RequestBody req: CategoryRequest, principal: Principal?): FeedbackDetail {
		val cur = find(id)
		if (req.category !in CATEGORY.indices) badRequest("분류는 0 QA · 1 정보공유 중 하나입니다.")
		if (req.category == cur.category) badRequest("이미 '${categoryLabel(cur.category)}' 분류입니다.")
		val admin = principal?.name ?: badRequest("관리자 로그인이 필요합니다.")
		jdbc.sql("UPDATE feedback_post SET category = :c WHERE post_id = :id").param("c", req.category).param("id", id).update()
		commands.logDirect(
			CommandType.FEEDBACK_CATEGORY, cur.accountId, null, mapOf("postId" to id, "from" to cur.category, "to" to req.category),
			"피드백 #$id '${cur.title}': 분류 ${categoryLabel(cur.category)} → ${categoryLabel(req.category)}", admin,
		)
		return get(id)
	}

	@GetMapping("/{id}")
	fun get(@PathVariable id: Long): FeedbackDetail {
		val row = find(id)
		val body = jdbc.sql("SELECT body FROM feedback_post WHERE post_id = :id").param("id", id).query(String::class.java).single()
		val comments = jdbc.sql(
			"""SELECT fc.comment_id, COALESCE(a.name, CONCAT('관리자 ', fc.admin_login)) AS author, fc.admin_login IS NOT NULL AS is_admin,
			          fc.body, fc.created_at, fc.updated_at
			   FROM feedback_comment fc LEFT JOIN account a ON a.account_id = fc.account_id
			   WHERE fc.post_id = :id ORDER BY fc.comment_id"""
		).param("id", id).query { rs, _ ->
			FeedbackComment(rs.getLong(1), rs.getString(2), rs.getInt(3) != 0, rs.getString(4), rs.getObject(5, LocalDateTime::class.java), rs.getObject(6, LocalDateTime::class.java))
		}.list()
		val images = jdbc.sql("SELECT image_id FROM feedback_image WHERE post_id = :id ORDER BY image_id").param("id", id).query { rs, _ -> rs.getLong(1) }.list()
		return FeedbackDetail(row, body, comments, images)
	}

	/**
	 * 첨부 그림 (037 — 런처 사진 첨부 · 인게임 리포트 스크린샷). 형식은 API 가 저장 때 앞 바이트로 판정한 mime 그대로, nosniff.
	 * 관리자 웹 상세에서 &lt;img src="/api/admin/feedback/images/{번호}"&gt; 로 씀 (쿠키 세션 그대로 — 프록시 route.ts 가 바이트 · content-type · cache-control 을 넘김)
	 */
	@GetMapping("/images/{iid}")
	fun image(@PathVariable iid: Long): ResponseEntity<ByteArray> {
		val row = jdbc.sql("SELECT mime, data FROM feedback_image WHERE image_id = :iid").param("iid", iid)
			.query { rs, _ -> rs.getString(1) to rs.getBytes(2) }.optional().orElseGet { notFound("피드백 사진 #$iid") }
		return ResponseEntity.ok()
			.contentType(MediaType.parseMediaType(row.first))
			.cacheControl(CacheControl.maxAge(Duration.ofDays(1)).cachePrivate())
			.header("X-Content-Type-Options", "nosniff")
			.body(row.second)
	}

	/** 상태 바꾸기. 거절 = 사유 필수 → 관리자 이름으로 댓글 자동 */
	@PatchMapping("/{id}/status")
	@Transactional
	fun updateStatus(@PathVariable id: Long, @RequestBody req: StatusRequest, principal: Principal?): FeedbackDetail {
		val cur = find(id)
		// 처리 상태는 QA 에만 의미 (#42) — 정보공유 글은 런처에 상태 칩이 없으므로 바꾸지 않음 (잘못 분류된 글이면 먼저 QA 로 옮김)
		if (cur.category != CATEGORY_QA) badRequest("정보공유 글에는 처리 상태가 없습니다. QA 글이면 먼저 분류를 QA 로 옮겨 주세요.")
		if (req.status !in STATUS.indices) badRequest("상태는 0 요청 · 1 진행 중 · 2 처리 완료 · 3 거절 중 하나입니다.")
		val comment = req.comment?.trim().orEmpty()
		if (req.status == REJECTED && comment.isEmpty()) badRequest("거절할 때는 거절 사유(댓글)를 입력해야 합니다.")
		if (comment.length > COMMENT_MAX) badRequest("댓글은 ${COMMENT_MAX}자까지 쓸 수 있습니다.")
		if (req.status == cur.status && comment.isEmpty()) badRequest("이미 '${label(cur.status)}' 상태입니다.")
		val admin = principal?.name ?: badRequest("관리자 로그인이 필요합니다.")
		jdbc.sql("UPDATE feedback_post SET status = :st, status_updated_at = NOW(), status_admin = :adm WHERE post_id = :id")
			.param("st", req.status).param("adm", admin).param("id", id).update()
		if (comment.isNotEmpty())
			jdbc.sql("INSERT INTO feedback_comment (post_id, account_id, admin_login, body) VALUES (:id, NULL, :adm, :b)")
				.param("id", id).param("adm", admin).param("b", comment).update()
		commands.logDirect(
			CommandType.FEEDBACK_STATUS, cur.accountId, null,
			mapOf("postId" to id, "from" to cur.status, "to" to req.status, "comment" to comment.ifEmpty { null }),
			"피드백 #$id '${cur.title}': ${label(cur.status)} → ${label(req.status)}${if (comment.isNotEmpty()) " (관리자 댓글)" else ""}", admin,
		)
		return get(id)
	}

	private fun find(id: Long): FeedbackRow =
		jdbc.sql("$select WHERE p.post_id = :id").param("id", id).query(::map).optional().orElseGet { notFound("피드백 #$id") }

	companion object {
		/** = 런처 API FeedbackEndpoints.StatusLabels */
		val STATUS = listOf("요청", "진행 중", "처리 완료", "거절")
		const val REJECTED = 3
		/** = 런처 API FeedbackEndpoints.CommentMax */
		const val COMMENT_MAX = 1000
		fun label(st: Int) = STATUS.getOrElse(st) { "알 수 없음($st)" }
		/** = 런처 API FeedbackEndpoints.CategoryLabels (031) */
		val CATEGORY = listOf("QA", "정보공유")
		const val CATEGORY_QA = 0
		fun categoryLabel(c: Int) = CATEGORY.getOrElse(c) { "알 수 없음($c)" }
	}
}
