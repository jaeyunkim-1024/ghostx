package io.ghostx.admin.auth

import io.ghostx.admin.web.ApiException
import jakarta.servlet.http.HttpServletRequest
import jakarta.servlet.http.HttpServletResponse
import jakarta.validation.Valid
import jakarta.validation.constraints.NotBlank
import jakarta.validation.constraints.Size
import org.springframework.http.HttpStatus
import org.springframework.jdbc.core.simple.JdbcClient
import org.springframework.security.authentication.AuthenticationManager
import org.springframework.security.authentication.UsernamePasswordAuthenticationToken
import org.springframework.security.core.Authentication
import org.springframework.security.core.AuthenticationException
import org.springframework.security.core.context.SecurityContextHolder
import org.springframework.security.crypto.password.PasswordEncoder
import org.springframework.security.web.context.SecurityContextRepository
import org.springframework.transaction.annotation.Transactional
import org.springframework.web.bind.annotation.GetMapping
import org.springframework.web.bind.annotation.PostMapping
import org.springframework.web.bind.annotation.RequestBody
import org.springframework.web.bind.annotation.RequestMapping
import org.springframework.web.bind.annotation.RestController

@RestController
@RequestMapping("/admin/auth")
class AuthController(
	private val authManager: AuthenticationManager,
	private val contextRepo: SecurityContextRepository,
	private val jdbc: JdbcClient,
	private val encoder: PasswordEncoder,
) {
	data class LoginRequest(@field:NotBlank val loginId: String, @field:NotBlank val password: String)
	data class Me(val loginId: String)
	data class ChangePasswordRequest(
		@field:NotBlank val currentPassword: String,
		@field:Size(min = 10, max = 64, message = "관리자 비밀번호는 10~64자입니다.") val newPassword: String,
	)

	@PostMapping("/login")
	fun login(@Valid @RequestBody req: LoginRequest, request: HttpServletRequest, response: HttpServletResponse): Me {
		val auth = try {
			authManager.authenticate(UsernamePasswordAuthenticationToken.unauthenticated(req.loginId, req.password))
		} catch (e: AuthenticationException) {
			throw ApiException(HttpStatus.UNAUTHORIZED, "login_failed", "아이디 또는 비밀번호가 맞지 않습니다.")
		}
		request.getSession(false)?.invalidate()   // 세션 고정 방지
		request.getSession(true)
		val ctx = SecurityContextHolder.createEmptyContext().apply { authentication = auth }
		SecurityContextHolder.setContext(ctx)
		contextRepo.saveContext(ctx, request, response)
		jdbc.sql("UPDATE admin_account SET last_login_at = NOW() WHERE login_id = :id").param("id", auth.name).update()
		return Me(auth.name)
	}

	@PostMapping("/logout")
	fun logout(request: HttpServletRequest) {
		request.getSession(false)?.invalidate()
		SecurityContextHolder.clearContext()
	}

	@GetMapping("/me")
	fun me(auth: Authentication): Me = Me(auth.name)

	/** 설계 §4-8: 관리자 비밀번호 변경도 로그인 화면에서 */
	@PostMapping("/password")
	@Transactional
	fun changePassword(@Valid @RequestBody req: ChangePasswordRequest, auth: Authentication) {
		val hash = jdbc.sql("SELECT password_hash FROM admin_account WHERE login_id = :id").param("id", auth.name)
			.query(String::class.java).single()
		if (!encoder.matches(req.currentPassword, hash))
			throw ApiException(HttpStatus.BAD_REQUEST, "password_mismatch", "현재 비밀번호가 맞지 않습니다.")
		jdbc.sql("UPDATE admin_account SET password_hash = :h WHERE login_id = :id")
			.param("h", encoder.encode(req.newPassword)).param("id", auth.name).update()
	}
}
