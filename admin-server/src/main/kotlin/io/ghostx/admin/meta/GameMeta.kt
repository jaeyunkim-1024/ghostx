package io.ghostx.admin.meta

import io.ghostx.admin.config.GxProperties
import org.springframework.stereotype.Component
import org.springframework.web.bind.annotation.GetMapping
import org.springframework.web.bind.annotation.RestController
import java.nio.file.Files
import java.nio.file.Path
import java.nio.file.Paths

/**
 * data 폴더의 csv 의 이름 목록 (설계 §4-8: 아이템·몬스터·맵 이름 목록은 관리자 서버가 csv 를 읽어 GET /admin/meta 로 제공).
 * 게임 서버와 같은 파일을 읽기만 한다. 형식: UTF-8, '#' 주석, 첫 줄 헤더, 큰따옴표 칸.
 */
@Component
class GameMeta(props: GxProperties) {
	data class Item(val id: Int, val name: String, val type: String, val stack: Int)
	/** bpMin·bpMax = monsters.csv 처치 BP 기본값 (운영값 bp.{몬스터}.min/max 가 덮어씀) */
	data class Monster(val id: Int, val name: String, val level: Int, val boss: Boolean, val bpMin: Int, val bpMax: Int)
	data class MapInfo(val id: Int, val name: String, val kind: String)
	data class Meta(val items: List<Item>, val monsters: List<Monster>, val maps: List<MapInfo>, val dataDir: String)

	val dataDir: Path = resolve(props.dataDir)
	@Volatile private var current: Meta = load()
	val meta: Meta get() = current

	fun reload(): Meta { current = load(); return current }

	fun item(id: Int) = meta.items.firstOrNull { it.id == id }
	fun monster(id: Int) = meta.monsters.firstOrNull { it.id == id }
	fun map(id: Int) = meta.maps.firstOrNull { it.id == id }

	private fun load(): Meta {
		val items = rows("items.csv").map { Item(it.int("id"), it["name"], it["type"], it.int("stack")) }
		val monsters = rows("monsters.csv").map { Monster(it.int("id"), it["name"], it.int("level"), it["boss"] == "1", it.int("bp_min"), it.int("bp_max")) }
		val maps = rows("maps.csv").map { MapInfo(it.int("id"), it["name"], it["kind"]) }
		return Meta(items, monsters, maps, dataDir.toString())
	}

	private class Row(private val header: Map<String, Int>, private val cells: List<String>) {
		operator fun get(col: String): String = cells[header[col] ?: error("열 $col 없음")].trim()
		fun int(col: String): Int = get(col).toInt()
	}

	private fun rows(file: String): List<Row> {
		val lines = Files.readAllLines(dataDir.resolve(file), Charsets.UTF_8)
			.map { it.removePrefix("﻿") }
			.filter { it.isNotBlank() && !it.trimStart().startsWith("#") }
		if (lines.isEmpty()) return emptyList()
		val header = split(lines.first()).mapIndexed { i, h -> h.trim() to i }.toMap()
		return lines.drop(1).map { Row(header, split(it)) }
	}

	private fun split(line: String): List<String> {
		val out = mutableListOf<String>()
		val sb = StringBuilder()
		var quoted = false
		var i = 0
		while (i < line.length) {
			val c = line[i]
			when {
				quoted && c == '"' && i + 1 < line.length && line[i + 1] == '"' -> { sb.append('"'); i++ }
				c == '"' -> quoted = !quoted
				c == ',' && !quoted -> { out += sb.toString(); sb.clear() }
				else -> sb.append(c)
			}
			i++
		}
		out += sb.toString()
		return out
	}

	companion object {
		fun resolve(configured: String): Path {
			if (configured.isNotBlank()) return Paths.get(configured).toAbsolutePath()
			var d: Path? = Paths.get("").toAbsolutePath()
			while (d != null) {
				val p = d.resolve("data")
				if (Files.exists(p.resolve("player.csv"))) return p
				d = d.parent
			}
			error("data/ 폴더를 찾지 못함 — 환경변수 GX_DATA_DIR 로 지정하세요.")
		}
	}
}

@RestController
class MetaController(private val meta: GameMeta) {
	@GetMapping("/admin/meta")
	fun meta(): GameMeta.Meta = meta.meta
}
