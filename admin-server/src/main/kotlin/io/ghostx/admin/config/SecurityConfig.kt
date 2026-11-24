package io.ghostx.admin.config

import org.springframework.context.annotation.Bean
import org.springframework.context.annotation.Configuration
import org.springframework.http.MediaType
import org.springframework.jdbc.core.simple.JdbcClient
import org.springframework.security.authentication.AuthenticationManager
import org.springframework.security.authentication.ProviderManager
import org.springframework.security.authentication.dao.DaoAuthenticationProvider
import org.springframework.security.config.annotation.web.builders.HttpSecurity
import org.springframework.security.core.userdetails.User
import org.springframework.security.core.userdetails.UserDetailsService
import org.springframework.security.core.userdetails.UsernameNotFoundException
import org.springframework.security.crypto.bcrypt.BCryptPasswordEncoder
import org.springframework.security.crypto.password.PasswordEncoder
import org.springframework.security.web.SecurityFilterChain
import org.springframework.security.web.context.HttpSessionSecurityContextRepository
import org.springframework.security.web.context.SecurityContextRepository

/**
 * 관리자 로그인 = 서버 세션 쿠키 (설계 06 §4-8: 내 PC 전용, SSH 터널로만 닿음).
 * - POST /admin/auth/login 에 JSON 으로 로그인 → 세션에 인증 저장
 * - CSRF 는 끔: 7900 은 127.0.0.1 에만 뜨고 브라우저가 아니라 admin-web 의 서버 쪽(Route Handler)만 부름
 */
@Configuration
class SecurityConfig {

	/** BCrypt work 11 — 게임 API(C# BCrypt.Net)와 같은 강도라 비밀번호 재설정 값을 게임 로그인이 그대로 검증 */
	@Bean
	fun passwordEncoder(): PasswordEncoder = BCryptPasswordEncoder(11)

	@Bean
	fun securityContextRepository(): SecurityContextRepository = HttpSessionSecurityContextRepository()

	@Bean
	fun userDetailsService(jdbc: JdbcClient): UserDetailsService = UserDetailsService { loginId ->
		jdbc.sql("SELECT login_id, password_hash FROM admin_account WHERE login_id = :id")
			.param("id", loginId)
			.query { rs, _ -> User.withUsername(rs.getString(1)).password(rs.getString(2)).roles("ADMIN").build() }
			.optional()
			.orElseThrow { UsernameNotFoundException("관리자 계정 없음") }
	}

	@Bean
	fun authenticationManager(users: UserDetailsService, encoder: PasswordEncoder): AuthenticationManager =
		ProviderManager(DaoAuthenticationProvider(users).apply { setPasswordEncoder(encoder) })

	@Bean
	fun filterChain(http: HttpSecurity, repo: SecurityContextRepository): SecurityFilterChain {
		http
			.csrf { it.disable() }
			.formLogin { it.disable() }
			.httpBasic { it.disable() }
			.logout { it.disable() }
			.securityContext { it.securityContextRepository(repo) }
			.authorizeHttpRequests {
				it.requestMatchers("/admin/auth/login", "/health", "/v3/api-docs", "/v3/api-docs/**").permitAll()
					.anyRequest().authenticated()
			}
			.exceptionHandling {
				it.authenticationEntryPoint { _, res, _ ->
					res.status = 401
					res.contentType = MediaType.APPLICATION_JSON_VALUE
					res.characterEncoding = "UTF-8"
					res.writer.write("""{"code":"unauthorized","message":"로그인이 필요합니다."}""")
				}
			}
		return http.build()
	}
}
