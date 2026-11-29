package io.ghostx.admin.meta

import io.ghostx.admin.config.GxProperties
import io.ghostx.admin.web.notFound
import org.slf4j.LoggerFactory
import org.springframework.http.CacheControl
import org.springframework.http.MediaType
import org.springframework.http.ResponseEntity
import org.springframework.stereotype.Component
import org.springframework.web.bind.annotation.GetMapping
import org.springframework.web.bind.annotation.PathVariable
import org.springframework.web.bind.annotation.RestController
import tools.jackson.databind.ObjectMapper
import java.nio.file.Files
import java.nio.file.Path
import java.nio.file.Paths
import java.util.concurrent.TimeUnit

/**
 * 관리자 화면 그림 (A2 아이템 카드 · A4 몬스터 카드, 2026-11-30).
 * 그림 = 원작 에셋(JoyCity) 가공물이라 공개 리포에 넣지 않는다 → tools/admin/gen_admin_icons.py 가 이 PC 에서 build/admin_icons/ 에 만들고
 * deploy/deploy-server.ps1 -Only admin -Icons 가 VM /opt/ghostx/admin-icons 로 올림(compose 가 /icons 로 읽기 전용 마운트, GX_ICON_DIR).
 *   index.json = {"items": {"<아이템 id>": "i/<파일>"}, "monsters": {"<몬스터 id>": "m/<파일>"}, "missing": {...}}
 *   아이템 = 게임과 같은 원작 아이콘 (요괴병기 = arm_assets 초상, 그 밖 = cubes → souls → arm_items · items png 칸, 리메이크ID → 출처 → 원작ID)
 *   몬스터 = 02.Content/00.Blender 변환 모델 렌더(블렌더 갤러리 mob.js 의 대표 각도, monsters.csv model)
 * 폴더 · 그림이 없으면 몰래 대체하지 않음: 404 + 화면은 빈 자리 「그림 없음」, 기동 로그 경고.
 */
@Component
class IconStore(props: GxProperties, json: ObjectMapper) {
	private val log = LoggerFactory.getLogger(IconStore::class.java)
	private class Index(val dir: Path?, val items: Map<Int, String>, val monsters: Map<Int, String>, val ready: Boolean, val note: String)

	private val index: Index = load(resolve(props.iconDir), json)
	val ready: Boolean get() = index.ready
	val note: String get() = index.note

	private fun load(dir: Path?, json: ObjectMapper): Index {
		val file = dir?.resolve("index.json")
		if (file == null || !Files.exists(file)) {
			log.warn("관리자 그림 폴더 없음: {} — 아이템 · 몬스터 카드는 빈 자리로 보임", dir ?: "(GX_ICON_DIR 비어 있음)")
			return Index(dir, emptyMap(), emptyMap(), false,
				"그림 폴더가 없습니다 (GX_ICON_DIR — tools/admin/gen_admin_icons.py 로 만들고 deploy-server.ps1 -Only admin -Icons 로 올림).")
		}
		val root = json.readTree(Files.readString(file))
		fun map(name: String): Map<Int, String> = buildMap {
			val node = root.get(name) ?: return@buildMap
			for (e in node.properties()) {
				val k = e.key.toIntOrNull() ?: continue
				val v = e.value.asString()
				// 폴더 밖 경로 금지
				if (v.contains("..") || v.startsWith("/") || v.contains('\\')) continue
				put(k, v)
			}
		}
		val items = map("items"); val monsters = map("monsters")
		val note = "아이템 그림 ${items.size} · 몬스터 그림 ${monsters.size}"
		log.info("관리자 그림 폴더 {} — {}", dir, note)
		return Index(dir, items, monsters, true, note)
	}

	fun hasItem(id: Int) = index.items.containsKey(id)
	fun hasMonster(id: Int) = index.monsters.containsKey(id)

	fun file(kind: String, id: Int): Path? {
		val dir = index.dir ?: return null
		val rel = (if (kind == "item") index.items else index.monsters)[id] ?: return null
		val p = dir.resolve(rel).normalize()
		if (!p.startsWith(dir.normalize()) || !Files.isRegularFile(p)) return null
		return p
	}

	companion object {
		fun resolve(configured: String): Path? {
			if (configured.isNotBlank()) return Paths.get(configured).toAbsolutePath()
			var d: Path? = Paths.get("").toAbsolutePath()
			while (d != null) {
				val p = d.resolve("build").resolve("admin_icons")
				if (Files.exists(p.resolve("index.json"))) return p
				d = d.parent
			}
			return null
		}
	}
}

@RestController
class IconController(private val icons: IconStore) {
	@GetMapping("/admin/icons/{kind}/{id}")
	fun icon(@PathVariable kind: String, @PathVariable id: Int): ResponseEntity<ByteArray> {
		if (kind != "item" && kind != "monster") notFound("그림 종류 $kind")
		val f = icons.file(kind, id) ?: notFound("그림 $kind/$id")
		val type = when (f.fileName.toString().substringAfterLast('.').lowercase()) {
			"webp" -> MediaType.parseMediaType("image/webp")
			"png" -> MediaType.IMAGE_PNG
			else -> MediaType.APPLICATION_OCTET_STREAM
		}
		return ResponseEntity.ok().contentType(type).cacheControl(CacheControl.maxAge(1, TimeUnit.DAYS).cachePrivate()).body(Files.readAllBytes(f))
	}
}
