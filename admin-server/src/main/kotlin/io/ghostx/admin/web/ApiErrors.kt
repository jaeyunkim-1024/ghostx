package io.ghostx.admin.web

import org.springframework.http.HttpStatus
import org.springframework.http.ResponseEntity
import org.springframework.web.bind.MethodArgumentNotValidException
import org.springframework.web.bind.annotation.ExceptionHandler
import org.springframework.web.bind.annotation.GetMapping
import org.springframework.web.bind.annotation.RestController
import org.springframework.web.bind.annotation.RestControllerAdvice

/** 실패 응답 본문 (게임 API 의 ApiError 와 같은 모양) */
data class ApiError(val code: String, val message: String)

class ApiException(val status: HttpStatus, val code: String, override val message: String) : RuntimeException(message)

fun notFound(what: String): Nothing = throw ApiException(HttpStatus.NOT_FOUND, "not_found", "$what 을(를) 찾을 수 없습니다.")
fun badRequest(message: String): Nothing = throw ApiException(HttpStatus.BAD_REQUEST, "invalid_input", message)

@RestControllerAdvice
class ApiErrorHandler {
	@ExceptionHandler(ApiException::class)
	fun api(e: ApiException) = ResponseEntity.status(e.status).body(ApiError(e.code, e.message))

	@ExceptionHandler(MethodArgumentNotValidException::class)
	fun invalid(e: MethodArgumentNotValidException) = ResponseEntity.badRequest().body(
		ApiError("invalid_input", e.bindingResult.fieldErrors.joinToString(" ") { it.defaultMessage ?: "${it.field} 값이 올바르지 않습니다." })
	)
}

@RestController
class HealthController {
	@GetMapping("/health")
	fun health() = mapOf("status" to "ok")
}
