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

		assertEquals(200, c.call("POST", "/admin/characters/$ch/grant-item", """{"itemId":2001,"count":5}""").statusCode())
		var cmd = lastCommand()
		assertEquals("ITEM_GRANT", cmd["type"])
		assertContains(cmd["payload"] as String, "\"itemId\"")
		assertContains(cmd["payload"] as String, "2001")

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
	fun `meta and openapi`() {
		val c = loggedIn()
		val meta = c.call("GET", "/admin/meta").body()
		assertContains(meta, "체력 물약")
		assertContains(meta, "\"kind\":\"town\"")
		val docs = client().call("GET", "/v3/api-docs")
		assertEquals(200, docs.statusCode())
		assertNotNull(docs.body().takeIf { it.contains("/admin/characters/{id}/grant-item") })
	}
}
