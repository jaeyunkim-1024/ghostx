package io.ghostx.admin

import org.junit.jupiter.api.BeforeAll
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.condition.EnabledIfEnvironmentVariable
import org.springframework.beans.factory.annotation.Autowired
import org.springframework.boot.test.context.SpringBootTest
import org.springframework.core.env.Environment
import org.springframework.jdbc.core.simple.JdbcClient
import java.net.CookieManager
import java.net.URI
import java.net.http.HttpClient
import java.net.http.HttpRequest
import java.net.http.HttpResponse
import java.sql.DriverManager
import kotlin.test.assertContains
import kotlin.test.assertEquals
import kotlin.test.assertNotNull
import kotlin.test.assertTrue

/**
 * 실제 MySQL 테스트 DB(ghostx_test_admin, 001·002 적용)에 붙여 HTTP 로 확인.
 * DB 계정은 SPRING_DATASOURCE_USERNAME / PASSWORD (로컬: . deploy/dev-env.ps1). 없으면 건너뜀.
 */
@SpringBootTest(
	webEnvironment = SpringBootTest.WebEnvironment.RANDOM_PORT,
	properties = [
		"spring.datasource.url=" + AdminServerApplicationTests.URL,
		"gx.admin.initial-password=" + AdminServerApplicationTests.ADMIN_PW,
	],
)
@EnabledIfEnvironmentVariable(named = "SPRING_DATASOURCE_PASSWORD", matches = ".+")
class AdminServerApplicationTests {

	@Autowired lateinit var env: Environment
	@Autowired lateinit var jdbc: JdbcClient

	companion object {
		const val URL = "jdbc:mysql://127.0.0.1:3306/ghostx_test_admin?useUnicode=true&characterEncoding=utf8&allowPublicKeyRetrieval=true&useSSL=false"
		const val ADMIN_PW = "test-admin-password-1"

		/** 스프링 컨텍스트가 뜨기 전에 비워야 첫 기동 'admin' 생성까지 확인됨 */
		@BeforeAll
		@JvmStatic
		fun cleanDb() {
			DriverManager.getConnection(URL, System.getenv("SPRING_DATASOURCE_USERNAME"), System.getenv("SPRING_DATASOURCE_PASSWORD")).use { c ->
				c.createStatement().use { s ->
					val tables = mutableListOf<String>()
					s.executeQuery("SELECT table_name FROM information_schema.tables WHERE table_schema = DATABASE() AND table_name <> 'schemaversions'")
						.use { rs -> while (rs.next()) tables += rs.getString(1) }
					s.execute("SET FOREIGN_KEY_CHECKS = 0")
					tables.forEach { s.execute("TRUNCATE TABLE `$it`") }
					s.execute("SET FOREIGN_KEY_CHECKS = 1")
					// 이 테스트 DB 는 DbUp 마이그레이션을 돌리지 않음(001·002 표만) → 운영값 변경 이력 표(migration 018)를 같은 정의로 만듦
					s.execute(
						"""CREATE TABLE IF NOT EXISTS live_override_log (
							log_id BIGINT NOT NULL AUTO_INCREMENT, setting_key VARCHAR(64) NOT NULL, old_value DOUBLE NULL, new_value DOUBLE NULL,
							admin_login VARCHAR(32) NULL, created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
							PRIMARY KEY (log_id), KEY ix_live_override_log_key (setting_key, log_id)
						) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci"""
					)
					s.execute("TRUNCATE TABLE live_override_log")
					// 초대 코드 (migration 025 와 같은 정의 — A7 관리 화면 테스트용)
					s.execute(
						"""CREATE TABLE IF NOT EXISTS invite_code (
							code VARCHAR(32) NOT NULL, max_uses INT NOT NULL, used_count INT NOT NULL DEFAULT 0, expires_at DATETIME NULL,
							disabled TINYINT NOT NULL DEFAULT 0, note VARCHAR(100) NOT NULL DEFAULT '', created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
							PRIMARY KEY (code), CONSTRAINT ck_invite_code_uses CHECK (max_uses >= 1 AND used_count >= 0)
						) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci"""
					)
					s.execute("TRUNCATE TABLE invite_code")
					// 공지사항 (migration 031 과 같은 정의 — #40 관리 화면 테스트용)
					s.execute(
						"""CREATE TABLE IF NOT EXISTS notice (
							notice_id BIGINT NOT NULL AUTO_INCREMENT, title VARCHAR(100) NOT NULL, body TEXT NOT NULL,
							pinned TINYINT NOT NULL DEFAULT 0, visible TINYINT NOT NULL DEFAULT 1, admin_login VARCHAR(32) NOT NULL,
							updated_admin VARCHAR(32) NULL, created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP, updated_at DATETIME NULL,
							PRIMARY KEY (notice_id), KEY ix_notice_list (visible, pinned, notice_id)
						) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci"""
					)
					s.execute("TRUNCATE TABLE notice")
					// 피드백 게시판 (migration 024 · 028 · 031 열 — FK 없이, #42 분류 테스트용)
					s.execute(
						"""CREATE TABLE IF NOT EXISTS feedback_post (
							post_id BIGINT NOT NULL AUTO_INCREMENT, account_id BIGINT NOT NULL, title VARCHAR(100) NOT NULL, body TEXT NOT NULL,
							created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP, updated_at DATETIME NULL,
							status TINYINT NOT NULL DEFAULT 0, status_updated_at DATETIME NULL, status_admin VARCHAR(32) NULL,
							category TINYINT NOT NULL DEFAULT 0, PRIMARY KEY (post_id)
						) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci"""
					)
					s.execute(
						"""CREATE TABLE IF NOT EXISTS feedback_comment (
							comment_id BIGINT NOT NULL AUTO_INCREMENT, post_id BIGINT NOT NULL, account_id BIGINT NULL, admin_login VARCHAR(32) NULL,
							body VARCHAR(1000) NOT NULL, created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP, updated_at DATETIME NULL, PRIMARY KEY (comment_id)
						) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci"""
					)
					// 첨부 그림 (migration 037 과 같은 열 — FK 없이, 관리자 웹 사진 보기 테스트용)
					s.execute(
						"""CREATE TABLE IF NOT EXISTS feedback_image (
							image_id BIGINT NOT NULL AUTO_INCREMENT, post_id BIGINT NOT NULL, mime VARCHAR(20) NOT NULL, size_bytes INT NOT NULL,
							data MEDIUMBLOB NOT NULL, created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP, PRIMARY KEY (image_id)
						) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci"""
					)
					s.execute("TRUNCATE TABLE feedback_post")
					s.execute("TRUNCATE TABLE feedback_comment")
					s.execute("TRUNCATE TABLE feedback_image")
					val hasInviteCol = s.executeQuery("SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = 'account' AND column_name = 'invite_code'")
						.use { rs -> rs.next(); rs.getInt(1) > 0 }
					if (!hasInviteCol) s.execute("ALTER TABLE account ADD COLUMN invite_code VARCHAR(32) NULL")
				}
			}
		}
	}

	private val base get() = "http://127.0.0.1:${env.getProperty("local.server.port")}"

	private fun client() = HttpClient.newBuilder().cookieHandler(CookieManager()).build()

	private fun HttpClient.call(method: String, path: String, json: String? = null): HttpResponse<String> {
		val b = HttpRequest.newBuilder(URI.create(base + path)).header("Content-Type", "application/json")
		b.method(method, if (json == null) HttpRequest.BodyPublishers.noBody() else HttpRequest.BodyPublishers.ofString(json))
		return send(b.build(), HttpResponse.BodyHandlers.ofString(Charsets.UTF_8))
	}

	private fun loggedIn(): HttpClient = client().also {
		val r = it.call("POST", "/admin/auth/login", """{"loginId":"admin","password":"$ADMIN_PW"}""")
		assertEquals(200, r.statusCode(), r.body())
	}

	private fun seedAccount(online: Boolean): Pair<Long, Long> {
		val tag = System.nanoTime()
		jdbc.sql("INSERT INTO account (email, name, password_hash) VALUES (:e, '관리대상', 'x')").param("e", "adm$tag@test.local").update()
		val acc = jdbc.sql("SELECT LAST_INSERT_ID()").query(Long::class.java).single()
		jdbc.sql("INSERT INTO `character` (account_id, slot, name, gender, hp, mp, map_id) VALUES (:a, 0, :n, 0, 100, 50, 1)")
			.param("a", acc).param("n", "관$tag".take(12)).update()
		val ch = jdbc.sql("SELECT LAST_INSERT_ID()").query(Long::class.java).single()
		if (online) jdbc.sql("UPDATE account SET online_char_id = :c WHERE account_id = :a").param("c", ch).param("a", acc).update()
		return acc to ch
	}

	private fun lastCommand(): Map<String, Any?> =
		jdbc.sql("SELECT type, account_id, char_id, payload, status FROM server_command ORDER BY cmd_id DESC LIMIT 1")
			.query { rs, _ -> mapOf("type" to rs.getString(1), "account" to rs.getLong(2), "char" to rs.getLong(3), "payload" to rs.getString(4), "status" to rs.getInt(5)) }
			.single()

	@Test
	fun `first boot creates admin and login works`() {
		val anon = client()
		assertEquals(401, anon.call("GET", "/admin/accounts").statusCode())
		assertEquals(401, anon.call("POST", "/admin/auth/login", """{"loginId":"admin","password":"wrong-password"}""").statusCode())

		val hash = jdbc.sql("SELECT password_hash FROM admin_account WHERE login_id = 'admin'").query(String::class.java).single()
		assertTrue(hash.startsWith("$2") && hash.contains("$11$"), "BCrypt work 11")

		val c = loggedIn()
		assertContains(c.call("GET", "/admin/auth/me").body(), "admin")
		assertEquals(200, c.call("GET", "/admin/accounts").statusCode())
		c.call("POST", "/admin/auth/logout")
		assertEquals(401, c.call("GET", "/admin/accounts").statusCode())
	}

	@Test
	fun `disable online account kicks via command`() {
		val (acc, ch) = seedAccount(online = true)
		val c = loggedIn()
		val r = c.call("POST", "/admin/accounts/$acc/disable")
		assertEquals(200, r.statusCode(), r.body())
		assertEquals(1, jdbc.sql("SELECT status FROM account WHERE account_id = :a").param("a", acc).query(Int::class.java).single())
		val cmd = lastCommand()
		assertEquals("ACCOUNT_KICK", cmd["type"])
		assertEquals(ch, cmd["char"])
		assertEquals(0, cmd["status"])

		assertEquals(200, c.call("POST", "/admin/accounts/$acc/enable").statusCode())
		assertEquals(0, jdbc.sql("SELECT status FROM account WHERE account_id = :a").param("a", acc).query(Int::class.java).single())

		// 검색
		assertContains(c.call("GET", "/admin/accounts?q=ADM").body(), "\"accountId\":$acc")
	}

	@Test
	fun `character changes go through server_command only`() {
		val (_, ch) = seedAccount(online = false)
		val c = loggedIn()
		val before = jdbc.sql("SELECT name FROM `character` WHERE char_id = :c").param("c", ch).query(String::class.java).single()

		// 리메이크 물약 2001 은 026 에서 원작 삼각김밥 100010001 로 바뀜 (예전 테스트가 2001 을 써서 실패하던 것 고침)
		assertEquals(200, c.call("POST", "/admin/characters/$ch/grant-item", """{"itemId":100010001,"count":5}""").statusCode())
		var cmd = lastCommand()
		assertEquals("ITEM_GRANT", cmd["type"])
		assertContains(cmd["payload"] as String, "\"itemId\"")
		assertContains(cmd["payload"] as String, "100010001")
		// A2: arm_items.csv 재료도 지급 가능 (예전엔 items.csv 에 없다고 400)
		assertEquals(200, c.call("POST", "/admin/characters/$ch/grant-item", """{"itemId":170021002,"count":5}""").statusCode())

		assertEquals(400, c.call("POST", "/admin/characters/$ch/grant-item", """{"itemId":99999,"count":1}""").statusCode())
		assertEquals(400, c.call("POST", "/admin/characters/$ch/grant-item", """{"itemId":10001,"count":2}""").statusCode())   // 장비는 1개씩

		assertEquals(200, c.call("POST", "/admin/characters/$ch/rename", """{"name":"새이름"}""").statusCode())
		cmd = lastCommand()
		assertEquals("CHAR_RENAME", cmd["type"])
		assertEquals(before, jdbc.sql("SELECT name FROM `character` WHERE char_id = :c").param("c", ch).query(String::class.java).single())   // 직접 안 씀

		assertEquals(200, c.call("POST", "/admin/characters/$ch/move", """{"mapId":120}""").statusCode())
		assertEquals("CHAR_MOVE", lastCommand()["type"])
		assertEquals(400, c.call("POST", "/admin/characters/$ch/move", """{"mapId":10010004}""").statusCode())   // 던전은 불가

		assertContains(c.call("GET", "/admin/commands?charId=$ch").body(), "CHAR_MOVE")
	}

	@Test
	fun `live override validation and reload command`() {
		val c = loggedIn()
		assertEquals(200, c.call("PUT", "/admin/overrides/drop.1001.g2", """{"value":0.5}""").statusCode())
		assertEquals("SETTINGS_RELOAD", lastCommand()["type"])
		assertEquals(200, c.call("PUT", "/admin/overrides/respawn.mult", """{"value":0.5}""").statusCode())
		assertContains(c.call("GET", "/admin/overrides").body(), "drop.1001.g2")

		assertEquals(400, c.call("PUT", "/admin/overrides/drop.1001.g2", """{"value":1.5}""").statusCode())
		assertEquals(400, c.call("PUT", "/admin/overrides/drop.9999.g1", """{"value":0.1}""").statusCode())
		assertEquals(400, c.call("PUT", "/admin/overrides/hack.everything", """{"value":1}""").statusCode())

		assertEquals(200, c.call("DELETE", "/admin/overrides/drop.1001.g2").statusCode())
		assertEquals(404, c.call("DELETE", "/admin/overrides/drop.1001.g2").statusCode())
	}

	@Test
	fun `bp overrides per monster keep min le max`() {
		val c = loggedIn()
		// monsters.csv 1001 기본 bp 1~2
		assertEquals(200, c.call("PUT", "/admin/overrides/bp.1001.max", "{\"value\":10}").statusCode())
		assertEquals("SETTINGS_RELOAD", lastCommand()["type"])
		assertEquals(200, c.call("PUT", "/admin/overrides/bp.1001.min", "{\"value\":5}").statusCode())
		assertEquals(400, c.call("PUT", "/admin/overrides/bp.1001.min", "{\"value\":11}").statusCode())   // min > max(10)
		assertEquals(400, c.call("PUT", "/admin/overrides/bp.1001.max", "{\"value\":4}").statusCode())    // max < min(5)
		assertEquals(400, c.call("PUT", "/admin/overrides/bp.1001.max", "{\"value\":2.5}").statusCode())  // 정수만
		assertEquals(400, c.call("PUT", "/admin/overrides/bp.9999.max", "{\"value\":3}").statusCode())    // 없는 몬스터
		assertEquals(400, c.call("PUT", "/admin/overrides/bp.1001", "{\"value\":3}").statusCode())        // min/max 없음
		assertEquals(200, c.call("PUT", "/admin/overrides/bp.mult", "{\"value\":2}").statusCode())
		assertContains(c.call("GET", "/admin/meta").body(), "\"bpMin\"")
		listOf("bp.1001.min", "bp.1001.max", "bp.mult").forEach { assertEquals(200, c.call("DELETE", "/admin/overrides/$it").statusCode()) }
	}

	@Test
	fun `char stats live override with range check history and reload`() {
		// 2026-11-28 사용자 결정 S1: char_stats.csv = 기본값, 대시보드에서 바꾸면 live_override "stat.{열}" + SETTINGS_RELOAD + 이력
		val c = loggedIn()
		val list = c.call("GET", "/admin/char-stats")
		assertEquals(200, list.statusCode(), list.body())
		assertContains(list.body(), "\"key\":\"points_per_level\"")
		assertContains(list.body(), "\"defaultValue\":5.0")   // start_points · points_per_level 기본 5 (사용자 결정)
		assertContains(list.body(), "\"key\":\"reset_every_levels\"")

		assertEquals(200, c.call("PUT", "/admin/char-stats/str_atk", """{"value":4}""").statusCode())
		assertEquals("SETTINGS_RELOAD", lastCommand()["type"])
		assertEquals(4.0, jdbc.sql("SELECT value FROM live_override WHERE setting_key = 'stat.str_atk'").query(Double::class.java).single())
		assertEquals(200, c.call("PUT", "/admin/char-stats/str_atk", """{"value":5}""").statusCode())
		assertContains(c.call("GET", "/admin/char-stats").body(), "\"override\":5.0")

		// 범위 · 정수 · 모르는 키
		assertEquals(400, c.call("PUT", "/admin/char-stats/def_rate_max", """{"value":0.99}""").statusCode())
		assertEquals(400, c.call("PUT", "/admin/char-stats/points_per_level", """{"value":2.5}""").statusCode())
		assertEquals(400, c.call("PUT", "/admin/char-stats/nope", """{"value":1}""").statusCode())

		// 이력: 없음 → 4 → 5 → 지움
		assertEquals(200, c.call("DELETE", "/admin/char-stats/str_atk").statusCode())
		assertEquals(404, c.call("DELETE", "/admin/char-stats/str_atk").statusCode())
		val hist = jdbc.sql("SELECT old_value, new_value, admin_login FROM live_override_log WHERE setting_key = 'stat.str_atk' ORDER BY log_id")
			.query { rs, _ -> Triple(rs.getObject(1) as Double?, rs.getObject(2) as Double?, rs.getString(3)) }.list()
		assertEquals(listOf(Triple(null, 4.0, "admin"), Triple(4.0, 5.0, "admin"), Triple(5.0, null, "admin")), hist)
		assertContains(c.call("GET", "/admin/char-stats/history").body(), "stat.str_atk")

		// 일반 운영값도 이력이 남음
		assertEquals(200, c.call("PUT", "/admin/overrides/exp.mult", """{"value":2}""").statusCode())
		assertEquals(1, jdbc.sql("SELECT COUNT(*) FROM live_override_log WHERE setting_key = 'exp.mult'").query(Int::class.java).single())
		assertEquals(200, c.call("DELETE", "/admin/overrides/exp.mult").statusCode())
	}

	@Test
	fun `A7 character edit item mail mission enqueue and delete restore direct`() {
		val (acc, ch) = seedAccount(online = false)
		val c = loggedIn()
		jdbc.sql("INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (:c, 170021002, 0, 3, 27)").param("c", ch).update()
		val uid = jdbc.sql("SELECT LAST_INSERT_ID()").query(Long::class.java).single()

		// 값 수정 · 회수 · 강화 · 우편 = 게임 서버 명령 (DB 는 안 바뀜)
		assertEquals(200, c.call("POST", "/admin/characters/$ch/edit", """{"level":5,"gold":1000,"stats":[10,10,12,10,10]}""").statusCode())
		assertEquals("CHAR_EDIT", lastCommand()["type"])
		assertEquals(400, c.call("POST", "/admin/characters/$ch/edit", """{"gold":-1}""").statusCode())
		assertEquals(400, c.call("POST", "/admin/characters/$ch/edit", "{}").statusCode())
		assertEquals(200, c.call("POST", "/admin/characters/$ch/items/$uid/remove", """{"count":7}""").statusCode())
		assertEquals("ITEM_REMOVE", lastCommand()["type"])
		assertEquals(400, c.call("POST", "/admin/characters/$ch/items/$uid/remove", """{"count":28}""").statusCode())
		assertEquals(200, c.call("POST", "/admin/characters/$ch/items/$uid/enhance", """{"enhance":3}""").statusCode())
		assertEquals("ITEM_ENHANCE", lastCommand()["type"])
		assertEquals(27, jdbc.sql("SELECT count FROM character_item WHERE item_uid = :u").param("u", uid).query(Int::class.java).single())
		assertEquals(200, c.call("POST", "/admin/characters/$ch/mail", """{"text":"점검 보상","itemId":170021002,"count":5}""").statusCode())
		assertEquals("MAIL_SEND", lastCommand()["type"])
		// 필드 이동 가능 · 던전은 접속 중만
		assertEquals(200, c.call("POST", "/admin/characters/$ch/move", """{"mapId":1001}""").statusCode())
		assertEquals(400, c.call("POST", "/admin/characters/$ch/mission", """{"missionId":1}""").statusCode())

		// 삭제 · 복구 = DB 직접 + 기록(status 1)
		val del = c.call("POST", "/admin/characters/$ch/delete")
		assertEquals(200, del.statusCode(), del.body())
		assertEquals("CHAR_DELETE", lastCommand()["type"])
		assertEquals(1, lastCommand()["status"])
		assertEquals(1, jdbc.sql("SELECT COUNT(*) FROM `character` WHERE char_id = :c AND deleted_at IS NOT NULL AND slot IS NULL").param("c", ch).query(Int::class.java).single())
		assertContains(c.call("GET", "/admin/characters?q=&includeDeleted=true").body(), "\"charId\":$ch")
		val res = c.call("POST", "/admin/characters/$ch/restore", "{}")
		assertEquals(200, res.statusCode(), res.body())
		assertEquals(0, jdbc.sql("SELECT slot FROM `character` WHERE char_id = :c").param("c", ch).query(Int::class.java).single())

		// 계정 삭제 → 캐릭터도 삭제, 복구(enable)
		assertEquals(200, c.call("POST", "/admin/accounts/$acc/delete").statusCode())
		assertEquals(2, jdbc.sql("SELECT status FROM account WHERE account_id = :a").param("a", acc).query(Int::class.java).single())
		assertEquals(0, jdbc.sql("SELECT COUNT(*) FROM `character` WHERE account_id = :a AND deleted_at IS NULL").param("a", acc).query(Int::class.java).single())
		assertEquals(400, c.call("POST", "/admin/characters/$ch/restore", "{}").statusCode())   // 계정 먼저 복구
		assertEquals(200, c.call("POST", "/admin/accounts/$acc/enable").statusCode())
		assertEquals("ACCOUNT_RESTORE", lastCommand()["type"])
		assertEquals(200, c.call("POST", "/admin/characters/$ch/restore", "{}").statusCode())

		// 접속 중이면 삭제 거절
		val (_, onlineCh) = seedAccount(online = true)
		assertEquals(400, c.call("POST", "/admin/characters/$onlineCh/delete").statusCode())
		assertEquals(200, c.call("POST", "/admin/characters/$onlineCh/mission", """{"missionId":1}""").statusCode())
		assertEquals("CHAR_MISSION", lastCommand()["type"])
		assertContains(c.call("GET", "/admin/commands?accountId=$acc&page=0&size=10").body(), "\"total\":")
	}

	@Test
	fun `A7 invite codes follow API rules`() {
		val c = loggedIn()
		val r = c.call("POST", "/admin/invites", """{"code":" gx-test-1 ","maxUses":2,"note":"친구들"}""")
		assertEquals(200, r.statusCode(), r.body())
		assertContains(r.body(), "\"code\":\"GX-TEST-1\"")   // API 와 같이 Trim · 대문자
		assertContains(r.body(), "\"usable\":true")
		assertEquals("INVITE_CREATE", lastCommand()["type"])
		assertEquals(409, c.call("POST", "/admin/invites", """{"code":"GX-TEST-1","maxUses":1}""").statusCode())
		assertEquals(400, c.call("POST", "/admin/invites", """{"code":"bad code!","maxUses":1}""").statusCode())
		assertEquals(400, c.call("POST", "/admin/invites", """{"maxUses":0}""").statusCode())
		val gen = c.call("POST", "/admin/invites", """{"maxUses":5}""")
		assertEquals(200, gen.statusCode(), gen.body())
		assertContains(gen.body(), "\"code\":\"GX-")

		val off = c.call("PATCH", "/admin/invites/gx-test-1", """{"disabled":true}""")
		assertEquals(200, off.statusCode(), off.body())
		assertContains(off.body(), "\"state\":\"막힘\"")
		jdbc.sql("UPDATE invite_code SET disabled = 0, used_count = 2 WHERE code = 'GX-TEST-1'").update()
		assertContains(c.call("GET", "/admin/invites?q=TEST").body(), "인원 다 참")
		assertEquals(400, c.call("PATCH", "/admin/invites/GX-TEST-1", """{"maxUses":1}""").statusCode())   // 이미 2명 씀
		val exp = c.call("PATCH", "/admin/invites/GX-TEST-1", """{"maxUses":3,"expiresAt":"2020-01-01T00:00:00"}""")
		assertContains(exp.body(), "기한 지남")
		assertContains(c.call("PATCH", "/admin/invites/GX-TEST-1", """{"clearExpires":true}""").body(), "\"usable\":true")
	}

	@Test
	fun `notice crud pin hide and command log`() {
		// #40 (2026-12-01): 공지 작성 · 수정 · 고정 · 숨김 · 삭제 — DB 직접 + 명령 기록 NOTICE_*
		val c = loggedIn()
		val r = c.call("POST", "/admin/notices", """{"title":"  점검 안내 ","body":"오늘 밤 점검합니다.","pinned":true}""")
		assertEquals(200, r.statusCode(), r.body())
		assertContains(r.body(), "\"title\":\"점검 안내\"")
		assertContains(r.body(), "\"pinned\":true")
		assertContains(r.body(), "\"visible\":true")
		assertContains(r.body(), "\"adminLogin\":\"admin\"")
		assertEquals("NOTICE_CREATE", lastCommand()["type"])
		assertEquals(1, lastCommand()["status"])
		val id = jdbc.sql("SELECT MAX(notice_id) FROM notice").query(Long::class.java).single()

		assertEquals(400, c.call("POST", "/admin/notices", """{"title":" ","body":"x"}""").statusCode())
		assertEquals(400, c.call("POST", "/admin/notices", """{"title":"x","body":""}""").statusCode())
		assertEquals(400, c.call("POST", "/admin/notices", """{"title":"${"가".repeat(101)}","body":"x"}""").statusCode())

		// 수정: pinned 안 주면 그대로, visible=false 면 숨김
		val u = c.call("PUT", "/admin/notices/$id", """{"title":"점검 안내 (v2)","body":"내일로 미룹니다.","visible":false}""")
		assertEquals(200, u.statusCode(), u.body())
		assertContains(u.body(), "\"pinned\":true")
		assertContains(u.body(), "\"visible\":false")
		assertContains(u.body(), "\"updatedAdmin\":\"admin\"")
		assertEquals("NOTICE_UPDATE", lastCommand()["type"])
		assertEquals(0, jdbc.sql("SELECT visible FROM notice WHERE notice_id = :id").param("id", id).query(Int::class.java).single())
		assertContains(c.call("GET", "/admin/notices?q=v2").body(), "\"noticeId\":$id")
		assertEquals(404, c.call("PUT", "/admin/notices/999999", """{"title":"x","body":"x"}""").statusCode())

		assertEquals(200, c.call("DELETE", "/admin/notices/$id").statusCode())
		assertEquals("NOTICE_DELETE", lastCommand()["type"])
		assertEquals(404, c.call("GET", "/admin/notices/$id").statusCode())
		assertEquals(401, client().call("GET", "/admin/notices").statusCode())
	}

	@Test
	fun `feedback category filter move and status only for qa`() {
		// #42 (2026-12-01): 분류 0 QA · 1 정보공유 — 목록 필터 · 분류별 수, 정보공유 글은 상태 변경 거절, 분류 옮기기 + 명령 기록
		val (acc, _) = seedAccount(online = false)
		jdbc.sql("INSERT INTO feedback_post (account_id, title, body) VALUES (:a, 'qa 글', '버그')").param("a", acc).update()
		val qa = jdbc.sql("SELECT LAST_INSERT_ID()").query(Long::class.java).single()
		jdbc.sql("INSERT INTO feedback_post (account_id, title, body, category) VALUES (:a, 'info 글', '미션 6 여는 법', 1)").param("a", acc).update()
		val info = jdbc.sql("SELECT LAST_INSERT_ID()").query(Long::class.java).single()
		val c = loggedIn()

		val qaList = c.call("GET", "/admin/feedback?category=0").body()
		assertContains(qaList, "\"postId\":$qa")
		assertTrue(!qaList.contains("\"postId\":$info"), qaList)
		assertContains(qaList, "\"categoryCounts\":{\"0\":")
		val infoList = c.call("GET", "/admin/feedback?category=1").body()
		assertContains(infoList, "\"postId\":$info")
		assertContains(infoList, "\"categoryLabel\":\"정보공유\"")
		assertContains(c.call("GET", "/admin/feedback").body(), "\"postId\":$qa")   // 기본 = 전체

		assertEquals(400, c.call("PATCH", "/admin/feedback/$info/status", """{"status":1}""").statusCode())   // 정보공유 = 상태 없음
		assertEquals(400, c.call("PATCH", "/admin/feedback/$info/category", """{"category":1}""").statusCode())   // 이미 정보공유
		assertEquals(400, c.call("PATCH", "/admin/feedback/$info/category", """{"category":2}""").statusCode())
		val mv = c.call("PATCH", "/admin/feedback/$info/category", """{"category":0}""")
		assertEquals(200, mv.statusCode(), mv.body())
		assertEquals("FEEDBACK_CATEGORY", lastCommand()["type"])
		assertEquals(0, jdbc.sql("SELECT category FROM feedback_post WHERE post_id = :id").param("id", info).query(Int::class.java).single())
		val st = c.call("PATCH", "/admin/feedback/$info/status", """{"status":1}""")
		assertEquals(200, st.statusCode(), st.body())
		assertEquals("FEEDBACK_STATUS", lastCommand()["type"])

		// 037 첨부 그림 (2026-12-04): 상세에 번호 목록, 그림은 바이트 그대로 · 저장된 mime · nosniff
		val png = byteArrayOf(0x89.toByte(), 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3)
		jdbc.sql("INSERT INTO feedback_image (post_id, mime, size_bytes, data) VALUES (:p, 'image/png', :n, :d)")
			.param("p", qa).param("n", png.size).param("d", png).update()
		val iid = jdbc.sql("SELECT LAST_INSERT_ID()").query(Long::class.java).single()
		assertContains(c.call("GET", "/admin/feedback/$qa").body(), "\"images\":[$iid]")
		assertContains(c.call("GET", "/admin/feedback/$info").body(), "\"images\":[]")
		val img = c.send(HttpRequest.newBuilder(URI.create("$base/admin/feedback/images/$iid")).GET().build(), HttpResponse.BodyHandlers.ofByteArray())
		assertEquals(200, img.statusCode())
		assertEquals("image/png", img.headers().firstValue("Content-Type").orElse(""))
		assertEquals("nosniff", img.headers().firstValue("X-Content-Type-Options").orElse(""))
		assertTrue(png.contentEquals(img.body()))
		assertEquals(404, c.call("GET", "/admin/feedback/images/${iid + 999}").statusCode())
		assertEquals(401, client().call("GET", "/admin/feedback/images/$iid").statusCode())
	}

	@Test
	fun `meta and openapi`() {
		val c = loggedIn()
		val meta = c.call("GET", "/admin/meta").body()
		assertContains(meta, "삼각김밥")
		assertContains(meta, "\"kind\":\"town\"")
		// A2: arm_items.csv 재료 · 시드도 이름이 나와야 함 (예전엔 「?」)
		assertContains(meta, "모레의 낡은 철판조각")
		assertContains(meta, "\"missions\"")
		val detail = c.call("GET", "/admin/characters/${seedAccount(online = false).second}")
		assertEquals(200, detail.statusCode(), detail.body())
		val docs = client().call("GET", "/v3/api-docs")
		assertEquals(200, docs.statusCode())
		assertNotNull(docs.body().takeIf { it.contains("/admin/characters/{id}/grant-item") })
	}
}
