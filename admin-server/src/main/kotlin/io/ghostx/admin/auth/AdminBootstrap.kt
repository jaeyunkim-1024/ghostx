package io.ghostx.admin.auth

import io.ghostx.admin.config.GxProperties
import org.slf4j.LoggerFactory
import org.springframework.boot.ApplicationArguments
import org.springframework.boot.ApplicationRunner
import org.springframework.jdbc.core.simple.JdbcClient
import org.springframework.security.crypto.password.PasswordEncoder
import org.springframework.stereotype.Component

/**
 * 최초 구축 시 강제 생성 (설계 06 §2-2 admin_account): admin_account 가 비어 있으면 'admin' 행을 만든다.
 * 비밀번호 원문은 환경변수 GX_ADMIN_INITIAL_PASSWORD 에서만 읽고 해시로만 저장. 리포·SQL·로그에 값을 남기지 않음.
 */
@Component
class AdminBootstrap(
	private val jdbc: JdbcClient,
	private val encoder: PasswordEncoder,
	private val props: GxProperties,
) : ApplicationRunner {
	private val log = LoggerFactory.getLogger(javaClass)

	override fun run(args: ApplicationArguments) {
		val count = jdbc.sql("SELECT COUNT(*) FROM admin_account").query(Long::class.java).single()
		if (count > 0) return
		val pw = props.admin.initialPassword
		if (pw.isBlank()) {
			log.warn("admin_account 가 비어 있지만 GX_ADMIN_INITIAL_PASSWORD 가 없어 'admin' 을 만들지 않았습니다.")
			return
		}
		if (pw.length < 10) {
			log.warn("GX_ADMIN_INITIAL_PASSWORD 가 10자 미만이라 'admin' 을 만들지 않았습니다.")
			return
		}
		jdbc.sql("INSERT INTO admin_account (login_id, password_hash) VALUES ('admin', :h)")
			.param("h", encoder.encode(pw)).update()
		log.info("관리자 계정 'admin' 을 만들었습니다. 첫 로그인 후 비밀번호를 바꾸고 GX_ADMIN_INITIAL_PASSWORD 는 지워도 됩니다.")
	}
}
