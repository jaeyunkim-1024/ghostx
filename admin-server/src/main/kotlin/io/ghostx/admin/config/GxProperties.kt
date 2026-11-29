package io.ghostx.admin.config

import org.springframework.boot.context.properties.ConfigurationProperties

@ConfigurationProperties("gx")
data class GxProperties(
	/** data 폴더의 csv 폴더. 비면 위로 올라가며 찾음 */
	val dataDir: String = "",
	/** 관리자 화면 그림 폴더 (index.json · i/ · m/). 비면 위로 올라가며 build/admin_icons 를 찾음 (VM: /icons) */
	val iconDir: String = "",
	val admin: Admin = Admin(),
) {
	data class Admin(
		/** 첫 'admin' 계정 비밀번호 (환경변수 GX_ADMIN_INITIAL_PASSWORD) */
		val initialPassword: String = "",
	)
}
