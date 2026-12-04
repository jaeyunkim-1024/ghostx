using System;
using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Client
{
    /// <summary>
    /// 최근 클라 로그 보관 (인게임 [리포트] 본문용 — 사용자 요청 2026-12-04, TownController.Report).
    /// 게임이 켜질 때(첫 씬 전)부터 Unity 로그(Debug.Log · Warning · Error · 예외)를 한 항목 한 줄로 최근 Capacity 개만 메모리에 둠.
    /// 줄 = 「HH:mm:ss 종류 첫 줄」 (예외 · Error 는 호출 위치 첫 줄을 붙임). 비밀값 · 주소 가리기는 보낼 때 Shared ReportRules.Scrub 이 함.
    /// 파일에 쓰지 않음(Player.log 는 Unity 가 따로 씀).
    /// </summary>
    public static class ClientLogBuffer
    {
        public const int Capacity = 300;
        const int LineMax = 300;

        static readonly object s_lock = new object();
        static readonly Queue<string> s_lines = new Queue<string>(Capacity);
        static bool s_hooked;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Hook()
        {
            if (s_hooked) return;
            s_hooked = true;
            Application.logMessageReceivedThreaded += OnLog;
        }

        static void OnLog(string message, string stack, LogType type)
        {
            if (string.IsNullOrEmpty(message)) return;
            string kind;
            switch (type)
            {
                case LogType.Error: kind = "오류"; break;
                case LogType.Assert: kind = "검사"; break;
                case LogType.Warning: kind = "경고"; break;
                case LogType.Exception: kind = "예외"; break;
                default: kind = "정보"; break;
            }
            var first = FirstLine(message);
            if ((type == LogType.Exception || type == LogType.Error) && !string.IsNullOrEmpty(stack))
            {
                var where = FirstLine(stack);
                if (where.Length > 0) first += " ← " + where;
            }
            if (first.Length > LineMax) first = first.Substring(0, LineMax - 1) + "…";
            var line = $"{DateTime.Now:HH:mm:ss} {kind} {first}";
            lock (s_lock)
            {
                while (s_lines.Count >= Capacity) s_lines.Dequeue();
                s_lines.Enqueue(line);
            }
        }

        static string FirstLine(string s)
        {
            int n = s.IndexOfAny(new[] { '\r', '\n' });
            return (n >= 0 ? s.Substring(0, n) : s).Trim();
        }

        /// <summary>지금까지의 줄 (오래된 순) 복사본</summary>
        public static List<string> Snapshot()
        {
            lock (s_lock) return new List<string>(s_lines);
        }
    }
}
