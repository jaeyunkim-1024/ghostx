package io.ghostx.admin.settings

import org.springframework.jdbc.core.simple.JdbcClient
import org.springframework.stereotype.Service
import java.time.LocalDateTime

/**
 * 운영값 변경 이력 live_override_log (migration 018 — 2026-11-28 EQUIP 사용자 결정 S1 "변경 이력").
 * 운영값을 PUT · DELETE 할 때 한 줄씩: 키 · 전 값(NULL = csv 기본값이었음) · 새 값(NULL = 지워 csv 기본값으로) · 관리자.
 */
@Service
class OverrideLog(private val jdbc: JdbcClient) {
	data class Entry(val logId: Long, val key: String, val oldValue: Double?, val newValue: Double?, val admin: String?, val createdAt: LocalDateTime)

	/** 지금 덮어쓴 값 (없으면 null) */
	fun current(key: String): Double? =
		jdbc.sql("SELECT value FROM live_override WHERE setting_key = :k").param("k", key).query(Double::class.java).optional().orElse(null)

	fun record(key: String, oldValue: Double?, newValue: Double?, admin: String?) {
		jdbc.sql("INSERT INTO live_override_log (setting_key, old_value, new_value, admin_login) VALUES (:k, :o, :n, :a)")
			.param("k", key).param("o", oldValue).param("n", newValue).param("a", admin?.take(32)).update()
	}

	/** 최근 이력 (prefix 로 거름, 예 "stat.") */
	fun list(prefix: String?, limit: Int): List<Entry> {
		val where = if (prefix.isNullOrEmpty()) "" else "WHERE setting_key LIKE :p"
		var q = jdbc.sql("SELECT log_id, setting_key, old_value, new_value, admin_login, created_at FROM live_override_log $where ORDER BY log_id DESC LIMIT :limit")
			.param("limit", limit.coerceIn(1, 500))
		if (!prefix.isNullOrEmpty()) q = q.param("p", prefix.replace("%", "") + "%")
		return q.query { rs, _ ->
			Entry(
				rs.getLong(1), rs.getString(2),
				rs.getDouble(3).takeUnless { rs.wasNull() }, rs.getDouble(4).takeUnless { rs.wasNull() },
				rs.getString(5), rs.getObject(6, LocalDateTime::class.java),
			)
		}.list()
	}
}
