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
 *
 * 아이템 = items.csv + arm_items.csv (게임 서버 GameData.LoadArmMenu 와 같음 — 요괴병기 생성 재료 · GX-Seed 142종은 items.csv 에 없음.
 * 2026-11-30 A2: 예전엔 items.csv 만 읽어 170021002 모레의 낡은 철판조각 · 160000001 GX-seed 비류 등이 「?」로 나왔음).
 * 그림이 있는지(icon) = 관리자 아이콘 폴더 index.json (IconStore — tools/admin/gen_admin_icons.py 생성물).
 */
@Component
class GameMeta(props: GxProperties, private val icons: IconStore) {
	data class Item(
		val id: Int, val name: String, val type: String, val stack: Int,
		/** 원작 종류 번호 (도감 item_kinds) — kindName 은 그 이름 */
		val kind: Int, val kindName: String,
		/** 원작 고유 장비 등급 1~5 (0 = 없음) */
		val grade: Int,
		/** 원작 착용 · 사용 레벨 */
		val level: Int,
		val price: Int,
		/** 요괴병기 계열 1~5 (요괴병기만) */
		val family: Int,
		/** 의상 성별 1 남 2 여 (0 = 공용) */
		val gender: Int,
		val atk: Int, val def: Int, val hp: Int, val mp: Int,
		/** 원작 출처 KR / CN / RM(리메이크 전용) · 원작 번호 */
		val origin: String, val origId: Int,
		/** 1 = 1차(공통 · 한국판) 2 = 2차(중국판 전용) */
		val phase: Int,
		/** 관리자 아이콘 폴더에 그림이 있으면 true (/admin/icons/item/{id}) */
		val icon: Boolean,
	)
	data class DropItem(val itemId: Int, val weight: Int, val count: Int, val countMax: Int)
	data class DropGroup(val group: Int, val chance: Double, val items: List<DropItem>)
	/** bpMin·bpMax = monsters.csv 처치 BP 기본값 (운영값 bp.{몬스터}.min/max 가 덮어씀) · respawn = 기본 리스폰 초 (respawn.{몬스터}) · drops = drops.csv (drop.{몬스터}.g{그룹}) */
	data class Monster(
		val id: Int, val name: String, val level: Int, val boss: Boolean, val bpMin: Int, val bpMax: Int,
		val hp: Int, val exp: Int, val respawn: Double, val model: String,
		val origin: String, val origId: Int, val phase: Int,
		/** 관리자 아이콘 폴더에 그림이 있으면 true (/admin/icons/monster/{id}) */
		val icon: Boolean,
		val drops: List<DropGroup>,
	)
	data class MapInfo(val id: Int, val name: String, val kind: String)
	/** 명예칭호 (titles.csv) — ability = 옵션종류:값;… · explain = 원작 얻는 조건 */
	data class Title(val id: Int, val name: String, val unique: Boolean, val ability: String, val explain: String)
	/**
	 * capLevel = 미션 안 능력치 제한 기준 레벨 (missions.csv cap_level — 이슈 #16, 미션 보정 화면)
	 * maps = 그 미션 안 맵(방) 번호 전부 — mission_maps.csv seq 순 (12-03 캐릭터 상세 미션/맵 2단 선택 · 현재 위치 → 미션 찾기, 게임 서버 GameData.MissionOfMap 과 같은 표)
	 * enterMaps = maps 가운데 들어갈 수 있게 조립된 방 (maps.csv kind = dungeon — 게임 서버 GameData.MissionMapAssembled 와 같은 기준)
	 */
	data class Mission(
		val id: Int, val title: String, val phase: Int, val startMap: Int, val level: Int, val capLevel: Int,
		val maps: List<Int>, val enterMaps: List<Int>,
	)
	data class Meta(
		val items: List<Item>, val monsters: List<Monster>, val maps: List<MapInfo>, val missions: List<Mission>,
		val dataDir: String,
		/** player.csv max_level · exp.csv need (레벨 → 다음 레벨 필요 경험치) — 캐릭터 값 수정 화면 안내용 (최종 검사는 게임 서버) */
		val maxLevel: Int, val expNeed: Map<Int, Long>,
		/** 아이콘 폴더 상태 (없으면 그림 자리 비움 — 관리자 화면이 안내) */
		val iconsReady: Boolean, val iconsNote: String,
	)

	val dataDir: Path = resolve(props.dataDir)
	@Volatile private var current: Meta = load()
	val meta: Meta get() = current
	@Volatile private var itemById: Map<Int, Item> = current.items.associateBy { it.id }
	@Volatile private var monsterById: Map<Int, Monster> = current.monsters.associateBy { it.id }
	@Volatile private var mapById: Map<Int, MapInfo> = current.maps.associateBy { it.id }
	/** 명예칭호 목록 (Meta 와 따로 — /admin/characters/{id}/titles 가 함께 내려 줌) */
	@Volatile private var titleList: List<Title> = loadTitles()
	val titles: List<Title> get() = titleList

	fun reload(): Meta {
		current = load()
		itemById = current.items.associateBy { it.id }
		monsterById = current.monsters.associateBy { it.id }
		mapById = current.maps.associateBy { it.id }
		titleList = loadTitles()
		return current
	}

	fun item(id: Int) = itemById[id]
	fun monster(id: Int) = monsterById[id]
	fun map(id: Int) = mapById[id]
	fun mission(id: Int) = current.missions.firstOrNull { it.id == id }
	/** data/tuning.csv 정수 값 (없으면 null) — 운영값 짝 검사용 (#25 데미지 랜덤 범위 최소 ≤ 최대). 바꿀 일이 드물어 그때그때 읽음 */
	fun tuning(key: String): Long? = rows("tuning.csv").firstOrNull { it.strOr("key") == key }?.strOr("value")?.toLongOrNull()
	fun title(id: Int) = titles.firstOrNull { it.id == id }

	private fun loadTitles(): List<Title> = rows("titles.csv").map {
		Title(it.int("id"), it["name"], it.intOr("unique") != 0, it.strOr("ability"), it.strOr("explain"))
	}

	private fun load(): Meta {
		val items = rows("items.csv").map {
			val kind = it.intOr("kind")
			Item(
				it.int("id"), it["name"], it["type"], it.int("stack"), kind, KIND_NAMES[kind] ?: "", it.intOr("grade"), it.intOr("level"), it.intOr("price"),
				it.intOr("family"), it.intOr("gender"), it.intOr("atk"), it.intOr("def"), it.intOr("hp"), it.intOr("mp"),
				it.strOr("origin"), it.intOr("orig_id"), it.intOr("phase", 1), icons.hasItem(it.int("id")),
			)
		}
		val seen = items.map { it.id }.toHashSet()
		// arm_items.csv (요괴병기 생성 재료 17 · GX-Seed 16) — 게임 서버도 같은 표로 아이템을 더함
		val armItems = rows("arm_items.csv").filter { it.int("id") !in seen }.map {
			val type = it["type"]
			val kind = if (type == "seed") 16 else 17
			Item(
				it.int("id"), it["name"], type, it.int("stack"), kind, KIND_NAMES[kind] ?: "", 0, 0, 0, 0, 0, 0, 0, 0, 0,
				it.strOr("origin"), it.intOr("orig_id"), 1, icons.hasItem(it.int("id")),
			)
		}
		val drops = rows("drops.csv").groupBy { it.int("monster_id") }.mapValues { (_, list) ->
			list.groupBy { it.int("group") }.toSortedMap().map { (g, rs) ->
				DropGroup(g, rs.first()["chance"].toDouble(), rs.map { r ->
					val c = r.int("count")
					DropItem(r.int("item_id"), r.int("weight"), c, r.strOr("count_max").toIntOrNull() ?: c)
				})
			}
		}
		val monsters = rows("monsters.csv").map {
			val id = it.int("id")
			Monster(
				id, it["name"], it.int("level"), it["boss"] == "1", it.int("bp_min"), it.int("bp_max"),
				it.intOr("hp"), it.intOr("exp"), it.strOr("respawn").toDoubleOrNull() ?: 0.0, it.strOr("model"),
				it.strOr("origin"), it.intOr("orig_id"), it.intOr("phase", 1), icons.hasMonster(id), drops[id] ?: emptyList(),
			)
		}
		val maps = rows("maps.csv").map { MapInfo(it.int("id"), it["name"], it["kind"]) }
		val dungeonMaps = maps.filter { it.kind == "dungeon" }.map { it.id }.toHashSet()
		val missionMaps = rows("mission_maps.csv").groupBy { it.int("mission_id") }
			.mapValues { (_, rs) -> rs.sortedBy { it.int("seq") }.map { it.int("map_id") }.distinct() }
		val missions = rows("missions.csv").map {
			val id = it.int("id")
			val inside = missionMaps[id] ?: emptyList()
			Mission(id, it["title"], it.intOr("phase", 1), it.intOr("start_map"), it.intOr("level"), it.intOr("cap_level"), inside, inside.filter { m -> m in dungeonMaps })
		}
		val maxLevel = rows("player.csv").firstOrNull()?.intOr("max_level") ?: 0
		val expNeed = rows("exp.csv").associate { it.int("level") to it.strOr("need").toLong() }
		return Meta(items + armItems, monsters, maps, missions, dataDir.toString(), maxLevel, expNeed, icons.ready, icons.note)
	}

	private class Row(private val header: Map<String, Int>, private val cells: List<String>) {
		operator fun get(col: String): String = cells[header[col] ?: error("열 $col 없음")].trim()
		fun int(col: String): Int = get(col).toInt()
		fun strOr(col: String): String = header[col]?.let { cells.getOrNull(it)?.trim() } ?: ""
		fun intOr(col: String, def: Int = 0): Int = strOr(col).toIntOrNull() ?: def
	}

	private fun rows(file: String): List<Row> {
		val path = dataDir.resolve(file)
		if (!Files.exists(path)) return emptyList()
		val lines = Files.readAllLines(path, Charsets.UTF_8)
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
		/** 원작 아이템 종류 이름 (도감 02.Content/99.Etc/01.GhostX_Encyclopedia data.js item_kinds — 원작 표 그대로) */
		val KIND_NAMES = mapOf(
			1 to "모자·헤어", 2 to "상의", 3 to "하의", 4 to "장갑", 5 to "신발", 6 to "반지", 7 to "목걸이", 9 to "장신구",
			10 to "소비", 11 to "강화", 12 to "큐브", 13 to "요혼", 15 to "부활", 16 to "요괴병기 씨앗", 17 to "재료", 18 to "보석(옥)",
			19 to "소마(진)", 20 to "소마(인)", 21 to "특수", 22 to "천연석", 23 to "봉인의 궤적", 24 to "캐시 사용", 25 to "촉매", 26 to "계약", 53 to "패키지",
			// tools/data/gen_items.py 머리 설명에 이름이 적힌 것만 (52 서비스 · 중국판 전용 = 번호 앞 세 자리 270 촉매 · 310 경험치 알 · 380 선물상자).
			// 그 밖 중국판 전용 분류(251 · 252 · 600 …)는 이름 자료가 없어 화면에 「중국판 분류 번호」로 (지어내지 않음)
			52 to "서비스", 270 to "촉매", 310 to "경험치 알", 380 to "선물상자",
		)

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
