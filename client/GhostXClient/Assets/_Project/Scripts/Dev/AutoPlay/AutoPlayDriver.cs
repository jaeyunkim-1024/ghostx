using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GhostX.Client;
using GhostX.Client.Net;
using GhostX.Client.Town;
using GhostX.Shared.Api;
using GhostX.Shared.Net;
using UnityEngine;

namespace GhostX.AutoPlay
{
    /// <summary>
    /// Play 중 자동 시나리오 (Claude 에디터 브리지 `runTest`). 사람이 누르는 것과 같은 함수(TownController.Dev*)를 부르고,
    /// 서버 응답은 NetPump.DevTap 으로 엿봄. 결과는 TryGetResult(id) 로 JSON 을 돌려줌 (브리지가 outbox 에 씀).
    /// 시나리오: login · enterTown · combat · dungeon · all (= login → enterTown → dungeon(전투 포함))
    /// 계정: Automation/config.json {"email","password","charName","gender"} 또는 환경변수 GX_TEST_EMAIL / GX_TEST_PASSWORD.
    /// </summary>
    public static class AutoPlayDriver
    {
        static readonly Dictionary<string, string> s_results = new Dictionary<string, string>();
        static Runner s_runner;

        public static bool Start(string scenario, string id, string shotsDir, string configPath, out string error)
        {
            error = null;
            if (!Application.isPlaying) { error = "Play 중이 아닙니다."; return false; }
            if (s_runner != null && s_runner.Busy) { error = $"다른 시나리오({s_runner.Report.scenario})가 도는 중입니다."; return false; }
            if (s_runner == null)
            {
                var go = new GameObject("[GhostX] AutoPlay");
                UnityEngine.Object.DontDestroyOnLoad(go);
                s_runner = go.AddComponent<Runner>();
            }
            Application.runInBackground = true;   // 에디터가 뒤에 있어도 Play 가 멈추지 않게
            s_runner.Begin(scenario, id, shotsDir, configPath);
            return true;
        }

        public static string TryGetResult(string id) => s_results.TryGetValue(id, out var r) ? r : null;

        internal static void Finish(string id, string json) => s_results[id] = json;
    }

    [Serializable]
    public class AutoStep
    {
        public string name;
        public bool ok;
        public string detail;
        public float seconds;
        public string shot;
    }

    [Serializable]
    public class AutoReport
    {
        public string id;
        public string scenario;
        public string status = "running";
        public string message = "";
        public List<AutoStep> steps = new List<AutoStep>();
    }

    [Serializable]
    class AutoConfig
    {
        public string email;
        public string password;
        public string charName;
        public int gender;
    }

    sealed class Runner : MonoBehaviour
    {
        public AutoReport Report;
        public bool Busy;
        string _shots;
        string _config;
        int _shotNo;

        // ---- 서버 메시지 세기 (NetPump.DevTap)
        readonly Dictionary<string, int> _seen = new Dictionary<string, int>();
        readonly List<string> _fails = new List<string>();
        int _myHits, _hitsOnMe, _monsterAttacksOnMe, _kills;
        long _bpGained, _expGained;
        S2C_DungeonEnterResult _dungeonResult;
        int _lastEnterMap;

        public void Begin(string scenario, string id, string shots, string config)
        {
            Report = new AutoReport { id = id, scenario = scenario };
            _shots = shots;
            _config = config;
            _shotNo = 0;
            Busy = true;
            NetPump.DevTap = Tap;
            StartCoroutine(RunAll(scenario));
        }

        void OnDestroy()
        {
            if (NetPump.DevTap == (Action<object>)Tap) NetPump.DevTap = null;
            LocalPlayer.DevInputOverride = null;
        }

        long MyId => NetPump.Existing?.State?.CharId ?? 0;

        void Tap(object m)
        {
            var key = m.GetType().Name;
            _seen[key] = _seen.TryGetValue(key, out var n) ? n + 1 : 1;
            switch (m)
            {
                case S2C_DamageBatch d:
                    if (d.SourceId == MyId) _myHits += d.Hits.Count;
                    foreach (var h in d.Hits) if (h.TargetId == MyId) _hitsOnMe++;
                    break;
                case S2C_MonsterAction a:
                    if (a.Kind == MonsterActionKind.Attack && a.TargetId == MyId) _monsterAttacksOnMe++;
                    break;
                case S2C_SkillFail f:
                    _fails.Add($"{f.SkillId}:{f.Reason}");
                    break;
                case S2C_EntityDie die:
                    if (die.KillerId == MyId) _kills++;
                    break;
                case S2C_BpDelta bp:
                    _bpGained += bp.Delta;
                    break;
                case S2C_ExpGain e:
                    _expGained += e.Gained;
                    break;
                case S2C_DungeonEnterResult dr:
                    _dungeonResult = dr;
                    break;
                case S2C_EnterMap em:
                    _lastEnterMap = em.MapId;
                    break;
            }
        }

        IEnumerator RunAll(string scenario)
        {
            var list = new List<string>();
            switch (scenario)
            {
                case "login": list.Add("login"); break;
                case "enterTown": list.Add("enterTown"); break;
                case "combat": list.Add("combat"); break;
                case "dungeon": list.Add("dungeon"); break;
                case "all": list.AddRange(new[] { "enterTown", "dungeon" }); break;
                default:
                    Done("error", $"모르는 시나리오 '{scenario}' (login · enterTown · combat · dungeon · all)");
                    yield break;
            }
            foreach (var s in list)
            {
                IEnumerator e = s == "login" ? Login() : s == "enterTown" ? EnterTown() : s == "combat" ? Combat() : Dungeon();
                yield return e;
                if (Report.status == "error") yield break;
            }
            Done("ok", Summary());
        }

        string Summary()
        {
            var seen = string.Join(", ", _seen.OrderByDescending(kv => kv.Value).Take(12).Select(kv => $"{kv.Key}×{kv.Value}"));
            return $"내 타격 {_myHits} · 처치 {_kills} · 내가 맞음 {_hitsOnMe} · 몬스터 공격(나에게) {_monsterAttacksOnMe} · EXP +{_expGained} · BP +{_bpGained}"
                   + (_fails.Count > 0 ? $" · 거부 {string.Join(" ", _fails.Take(8))}" : "") + $" | 받은 메시지: {seen}";
        }

        void Done(string status, string message)
        {
            Report.status = status;
            Report.message = message;
            Busy = false;
            LocalPlayer.DevInputOverride = null;
            AutoPlayDriver.Finish(Report.id, JsonUtility.ToJson(Report, true));
        }

        // ------------------------------------------------------------------ 단계 기록

        float _stepStart;
        void StepBegin() => _stepStart = Time.realtimeSinceStartup;

        void Step(string name, bool ok, string detail, string shot = null)
        {
            Report.steps.Add(new AutoStep { name = name, ok = ok, detail = detail, seconds = Time.realtimeSinceStartup - _stepStart, shot = shot });
            Debug.Log($"[자동테스트] {(ok ? "성공" : "실패")} {name}: {detail}");
            if (!ok) Done("error", $"{name} 실패: {detail}");
        }

        /// <summary>Game 화면 캡처 (프레임 끝에 파일이 써짐)</summary>
        IEnumerator Shot(string label, Action<string> got)
        {
            Directory.CreateDirectory(_shots);
            var path = Path.Combine(_shots, $"{Report.id}_{++_shotNo:00}_{label}.png");
            if (File.Exists(path)) File.Delete(path);
            ScreenCapture.CaptureScreenshot(path);
            float until = Time.realtimeSinceStartup + 5f;
            while (!File.Exists(path) && Time.realtimeSinceStartup < until) yield return null;
            yield return null;
            got(File.Exists(path) ? path : null);
        }

        static IEnumerator Await(Task t, float timeout = 20f)
        {
            float until = Time.realtimeSinceStartup + timeout;
            while (!t.IsCompleted && Time.realtimeSinceStartup < until) yield return null;
        }

        static TownController Town => FindFirstObjectByType<TownController>();

        static string Err<T>(Task<ApiResult<T>> t) => !t.IsCompleted ? "응답 없음 (API 서버 확인)" : t.Result?.Error?.Message ?? "알 수 없는 오류";

        // ------------------------------------------------------------------ 시나리오

        AutoConfig LoadConfig()
        {
            var c = new AutoConfig();
            try { if (File.Exists(_config)) c = JsonUtility.FromJson<AutoConfig>(File.ReadAllText(_config)) ?? c; }
            catch (Exception e) { Debug.LogWarning("[AutoPlay] config.json 읽기 실패: " + e.Message); }
            if (string.IsNullOrEmpty(c.email)) c.email = Environment.GetEnvironmentVariable("GX_TEST_EMAIL");
            if (string.IsNullOrEmpty(c.password)) c.password = Environment.GetEnvironmentVariable("GX_TEST_PASSWORD");
            return c;
        }

        List<CharacterSummary> _chars;

        IEnumerator Login()
        {
            StepBegin();
            if (!string.IsNullOrEmpty(ApiClient.AccessToken)) { Step("login", true, "이미 로그인돼 있음"); yield break; }
            var cfg = LoadConfig();
            // 게임과 같은 경로: 런처 토큰 → 개발 계정 Automation/config.json (LaunchAuth)
            var t = LaunchAuth.AcquireAsync();
            yield return Await(t);
            if (!t.IsCompleted) { Step("login", false, "API 응답 없음 (API 서버 5000 확인)"); yield break; }
            if (!t.Result.ok) { Step("login", false, t.Result.message); yield break; }

            var lt = ApiClient.ListCharacters();
            yield return Await(lt);
            if (!lt.IsCompleted || !lt.Result.Ok) { Step("login", false, "캐릭터 목록 실패: " + Err(lt)); yield break; }
            _chars = lt.Result.Value.Characters.OrderBy(c => c.Slot).ToList();
            if (_chars.Count == 0)
            {
                var name = string.IsNullOrEmpty(cfg.charName) ? "자동" + UnityEngine.Random.Range(100, 999) : cfg.charName;
                var ct = ApiClient.CreateCharacter(new CreateCharacterRequest { Slot = 0, Name = name, Gender = cfg.gender, AppearanceId = 0 });
                yield return Await(ct);
                if (!ct.IsCompleted || !ct.Result.Ok) { Step("login", false, "캐릭터 생성 실패: " + Err(ct)); yield break; }
                _chars.Add(ct.Result.Value);
            }
            Step("login", true, $"{t.Result.message} · 캐릭터 {_chars.Count}개 ({string.Join(", ", _chars.Select(c => $"{c.Name} Lv{c.Level}"))})");
        }

        IEnumerator EnterTown()
        {
            if (Town != null && Town.DevReady) { StepBegin(); Step("enterTown", true, $"이미 맵 {Town.DevMapId} 안"); yield break; }
            yield return Login();
            if (Report.status == "error") yield break;
            StepBegin();
            if (_chars == null || _chars.Count == 0)
            {
                var lt = ApiClient.ListCharacters();
                yield return Await(lt);
                _chars = lt.IsCompleted && lt.Result.Ok ? lt.Result.Value.Characters.OrderBy(c => c.Slot).ToList() : new List<CharacterSummary>();
            }
            var cfg = LoadConfig();
            var ch = _chars.FirstOrDefault(c => !string.IsNullOrEmpty(cfg.charName) && c.Name == cfg.charName) ?? _chars.FirstOrDefault();
            if (ch == null) { Step("enterTown", false, "캐릭터가 없습니다"); yield break; }
            var et = ApiClient.Enter(ch.Id);
            yield return Await(et);
            if (!et.IsCompleted || !et.Result.Ok) { Step("enterTown", false, "입장권 실패: " + Err(et)); yield break; }
            var ent = NetPump.Instance.EnterAsync(et.Result.Value);
            yield return Await(ent, 15f);
            if (!ent.IsCompleted) { Step("enterTown", false, "게임 서버 응답 없음 (7777 확인)"); yield break; }
            if (ent.Result != null) { Step("enterTown", false, "게임 서버 거부: " + ent.Result); yield break; }
            float until = Time.realtimeSinceStartup + 30f;
            while ((Town == null || !Town.DevReady) && Time.realtimeSinceStartup < until) yield return null;
            if (Town == null || !Town.DevReady) { Step("enterTown", false, "마을 씬이 30초 안에 준비되지 않음"); yield break; }
            yield return new WaitForSeconds(1.5f);
            string shot = null;
            yield return Shot("town", p => shot = p);
            Step("enterTown", true, $"{ch.Name} → 맵 {Town.DevMapId} 도착 · 위치 {Town.DevMe.position:F1}", shot);
        }

        /// <summary>방향키 입력을 흉내 내 target 쪽으로 걸어감 (카메라 기준 입력으로 바꿔 넣음)</summary>
        IEnumerator WalkTo(Vector3 target, float arrive, float timeout)
        {
            var town = Town;
            var cam = town != null && town.FollowCam != null ? town.FollowCam.transform : Camera.main != null ? Camera.main.transform : null;
            float until = Time.realtimeSinceStartup + timeout;
            Vector3 lastPos = town.DevMe.position; float lastMoveAt = Time.realtimeSinceStartup;
            float side = 0f, sideUntil = 0f;
            try
            {
                while (Time.realtimeSinceStartup < until)
                {
                    town = Town;
                    if (town == null || town.DevMe == null) yield break;
                    var me = town.DevMe.position;
                    var d = target - me; d.y = 0f;
                    if (d.magnitude <= arrive) yield break;
                    if ((me - lastPos).sqrMagnitude > 0.04f) { lastPos = me; lastMoveAt = Time.realtimeSinceStartup; }
                    else if (Time.realtimeSinceStartup - lastMoveAt > 1.0f && Time.realtimeSinceStartup > sideUntil)
                    {
                        side = side >= 0f ? -1f : 1f;              // 막혔으면 옆으로 비켜 감 (벽에서 미끄러짐)
                        sideUntil = Time.realtimeSinceStartup + 0.8f;
                        lastMoveAt = Time.realtimeSinceStartup;
                    }
                    var dir = d.normalized;
                    if (Time.realtimeSinceStartup < sideUntil) dir = (dir + Vector3.Cross(Vector3.up, dir) * side * 1.5f).normalized;
                    float yaw = cam != null ? cam.eulerAngles.y : 0f;
                    var local = Quaternion.Inverse(Quaternion.Euler(0f, yaw, 0f)) * dir;
                    var input = new Vector2(local.x, local.z);
                    LocalPlayer.DevInputOverride = () => input;
                    yield return null;
                }
            }
            finally { LocalPlayer.DevInputOverride = null; }
        }

        IEnumerator EnsureArmed()
        {
            var town = Town;
            if (town == null || town.DevArmed) yield break;
            town.DevToggleArmed();
            yield return new WaitForSeconds(1.2f);
        }

        IEnumerator Combat()
        {
            if (Town == null || !Town.DevReady) { yield return EnterTown(); if (Report.status == "error") yield break; }
            StepBegin();
            var town = Town;
            int hits0 = _myHits, kills0 = _kills; var fails0 = _fails.Count;

            // 1) 합체 전 A → 아무 일 없어야 함
            if (town.DevArmed) { town.DevToggleArmed(); yield return new WaitForSeconds(1.2f); }
            town.DevAttack();
            yield return new WaitForSeconds(0.5f);
            bool noAttackUnarmed = !town.DevArmed && _myHits == hits0;

            // 2) 합체 후 A 연타 (누를 때마다 한 타)
            yield return EnsureArmed();
            int n = town.DevMonsterCount(out var mob);
            if (n > 0) yield return WalkTo(mob, 1.4f, 15f);
            for (int i = 0; i < 8; i++) { Town?.DevAttack(); yield return new WaitForSeconds(0.25f); }
            yield return new WaitForSeconds(1f);
            string shot = null;
            yield return Shot("combat", p => shot = p);
            Step("combat", noAttackUnarmed && Town != null && Town.DevArmed,
                $"합체 전 A 무반응 {(noAttackUnarmed ? "확인" : "실패")} · 합체 {Town?.DevArmed} · 주변 몬스터 {n} · 내 타격 +{_myHits - hits0} · 처치 +{_kills - kills0} · 거부 +{_fails.Count - fails0}", shot);
        }

        /// <summary>원작 시티맵 출구(쇼핑타운 120, 게임 좌표) — 서버 던전 입장 판정 반경 7m</summary>
        static readonly Vector3 CityExit120 = new Vector3(-66f, 0f, -33f);

        IEnumerator Dungeon()
        {
            if (Town == null || !Town.DevReady) { yield return EnterTown(); if (Report.status == "error") yield break; }
            StepBegin();
            var town = Town;
            if (!town.DevInDungeon)
            {
                if (town.DevMapId != 120) { Step("dungeon.portal", false, $"쇼핑타운(120)이 아님 (맵 {town.DevMapId}) — 120 에서 시작해야 함"); yield break; }
                yield return WalkTo(CityExit120, 4f, 40f);
                town = Town;
                var dist = Vector3.Distance(new Vector3(town.DevMe.position.x, 0, town.DevMe.position.z), CityExit120);
                string s1 = null;
                yield return Shot("portal", p => s1 = p);
                Step("dungeon.portal", dist <= 7f, $"시티맵 출구까지 {dist:F1}m", s1);
                if (Report.status == "error") yield break;

                StepBegin();
                _dungeonResult = null;
                town.DevRequestDungeon();
                float until = Time.realtimeSinceStartup + 20f;
                while (Time.realtimeSinceStartup < until && (Town == null || !Town.DevInDungeon || !Town.DevReady))
                {
                    if (_dungeonResult != null && _dungeonResult.Code != DungeonResultCode.Ok) break;
                    yield return null;
                }
                if (Town == null || !Town.DevInDungeon)
                {
                    Step("dungeon.enter", false, _dungeonResult != null ? $"{_dungeonResult.Code} {_dungeonResult.Message}" : "20초 안에 던전에 못 들어감");
                    yield break;
                }
                Step("dungeon.enter", true, $"맵 {Town.DevMapId}");
            }

            StepBegin();
            yield return new WaitForSeconds(2f);
            town = Town;
            int mobs = town.DevMonsterCount(out var nearest);
            string s2 = null;
            yield return Shot("dungeon", p => s2 = p);
            Step("dungeon.spawn", mobs > 0, $"살아 있는 몬스터 {mobs}마리", s2);
            if (Report.status == "error") yield break;

            // 가까운 몬스터에게 가서 싸움 → 몬스터가 나를 때리는지 (예비 동작 → 공격 → 타격)
            StepBegin();
            yield return EnsureArmed();
            int hitsOnMe0 = _hitsOnMe, atk0 = _monsterAttacksOnMe, myHits0 = _myHits, kills0 = _kills;
            float fightUntil = Time.realtimeSinceStartup + 25f;
            while (Time.realtimeSinceStartup < fightUntil && Town != null)
            {
                town = Town;
                if (town.DevState.Dead) break;
                if (town.DevMonsterCount(out nearest) == 0) break;
                yield return WalkTo(nearest, 1.4f, 5f);
                for (int i = 0; i < 4; i++) { Town?.DevAttack(); yield return new WaitForSeconds(0.25f); }
                if (_kills > kills0 && _monsterAttacksOnMe > atk0) break;
            }
            string s3 = null;
            yield return Shot("fight", p => s3 = p);
            var st = Town != null ? Town.DevState : default;
            Step("dungeon.fight", _myHits > myHits0,
                $"내 타격 +{_myHits - myHits0} · 처치 +{_kills - kills0} · 몬스터 공격(나에게) +{_monsterAttacksOnMe - atk0} · 내가 맞음 +{_hitsOnMe - hitsOnMe0} · HP {st.Hp}/{st.MaxHp} · EXP +{_expGained} · BP +{_bpGained}", s3);
        }
    }
}
