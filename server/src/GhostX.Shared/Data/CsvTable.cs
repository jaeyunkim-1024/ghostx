using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GhostX.Shared.Data
{
    /// <summary>데이터 파일 오류. 파일·줄·열을 같이 알려 준다.</summary>
    public sealed class GameDataException : Exception
    {
        public GameDataException(string message) : base(message) { }
    }

    /// <summary>
    /// data/*.csv 한 파일. 규칙: UTF-8, 첫 데이터 줄 = 헤더, '#' 으로 시작하는 줄·빈 줄은 무시,
    /// 쉼표 구분, 큰따옴표로 감싼 칸 안에서는 쉼표·"" 허용. 열은 이름으로 찾는다(순서 무관).
    /// </summary>
    public sealed class CsvTable
    {
        public string FileName { get; }
        public IReadOnlyList<string> Header { get; }
        public IReadOnlyList<CsvRow> Rows { get; }

        private readonly Dictionary<string, int> _col;

        private CsvTable(string fileName, List<string> header, List<CsvRow> rows, Dictionary<string, int> col)
        {
            FileName = fileName; Header = header; Rows = rows; _col = col;
        }

        internal int ColumnIndex(string name, int line)
        {
            if (_col.TryGetValue(name, out var i)) return i;
            throw new GameDataException($"{FileName}:{line}: 열 '{name}' 이 헤더에 없음");
        }

        public bool HasColumn(string name) => _col.ContainsKey(name);

        public static CsvTable Parse(string fileName, string text) => Parse(fileName, text, 0);

        /// <summary>optionalTrailing = 헤더 맨 뒤 몇 열은 줄에서 생략해도 됨(빈 칸으로 채움). 예: spawns.csv respawn 열 (C7 2026-11-29 — 열 추가 전 줄 · 다른 작업자가 7칸으로 넣는 줄이 깨지지 않게)</summary>
        public static CsvTable Parse(string fileName, string text, int optionalTrailing)
        {
            if (text.Length > 0 && text[0] == '﻿') text = text.Substring(1);
            List<string>? header = null;
            var col = new Dictionary<string, int>(StringComparer.Ordinal);
            var rows = new List<CsvRow>();
            CsvTable? table = null;

            int lineNo = 0;
            int pos = 0;
            while (pos < text.Length)
            {
                // 한 줄 읽기 (따옴표 안의 줄바꿈은 허용하지 않음 — 데이터 칸에 줄바꿈 금지)
                int end = text.IndexOf('\n', pos);
                if (end < 0) end = text.Length;
                var raw = text.Substring(pos, end - pos).TrimEnd('\r');
                pos = end + 1;
                lineNo++;

                if (raw.Trim().Length == 0 || raw.TrimStart().StartsWith("#", StringComparison.Ordinal)) continue;
                var cells = SplitLine(raw, fileName, lineNo);

                if (header == null)
                {
                    header = new List<string>();
                    for (int i = 0; i < cells.Count; i++)
                    {
                        var h = cells[i].Trim();
                        if (h.Length == 0) throw new GameDataException($"{fileName}:{lineNo}: 빈 헤더 칸 ({i + 1}번째)");
                        if (col.ContainsKey(h)) throw new GameDataException($"{fileName}:{lineNo}: 헤더 '{h}' 중복");
                        col[h] = i;
                        header.Add(h);
                    }
                    table = new CsvTable(fileName, header, rows, col);
                    continue;
                }
                if (cells.Count < header.Count && cells.Count >= header.Count - optionalTrailing)
                    while (cells.Count < header.Count) cells.Add("");
                if (cells.Count != header.Count)
                    throw new GameDataException($"{fileName}:{lineNo}: 칸 수 {cells.Count} ≠ 헤더 {header.Count}");
                rows.Add(new CsvRow(table!, lineNo, cells));
            }
            if (header == null) throw new GameDataException($"{fileName}: 헤더 없음 (빈 파일)");
            return table!;
        }

        private static List<string> SplitLine(string line, string file, int lineNo)
        {
            var cells = new List<string>();
            var sb = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (quoted)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                        else quoted = false;
                    }
                    else sb.Append(c);
                }
                else if (c == '"' && sb.ToString().Trim().Length == 0) { sb.Clear(); quoted = true; }
                else if (c == ',') { cells.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(c);
            }
            if (quoted) throw new GameDataException($"{file}:{lineNo}: 따옴표가 닫히지 않음");
            cells.Add(sb.ToString());
            return cells;
        }
    }

    /// <summary>CSV 한 줄. 값은 열 이름으로 읽고, 형식이 틀리면 파일:줄 과 함께 예외.</summary>
    public sealed class CsvRow
    {
        private readonly CsvTable _table;
        private readonly List<string> _cells;
        public int Line { get; }

        internal CsvRow(CsvTable table, int line, List<string> cells)
        {
            _table = table; Line = line; _cells = cells;
        }

        public string Where => $"{_table.FileName}:{Line}";

        public bool HasColumn(string col) => _table.HasColumn(col);

        public string Str(string col) => _cells[_table.ColumnIndex(col, Line)].Trim();

        public string StrOr(string col, string fallback) => _table.HasColumn(col) ? Str(col) : fallback;

        public int Int(string col)
        {
            var s = Str(col);
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)) return v;
            throw Bad(col, s, "정수");
        }

        public float Float(string col)
        {
            var s = Str(col);
            if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && !float.IsNaN(v) && !float.IsInfinity(v)) return v;
            throw Bad(col, s, "실수");
        }

        public bool Bool(string col)
        {
            var s = Str(col);
            if (s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
            if (s == "0" || s.Equals("false", StringComparison.OrdinalIgnoreCase) || s.Length == 0) return false;
            throw Bad(col, s, "0/1");
        }

        public T Enum<T>(string col) where T : struct
        {
            var s = Str(col);
            if (System.Enum.TryParse<T>(s, true, out var v) && System.Enum.IsDefined(typeof(T), v) && !int.TryParse(s, out _)) return v;
            throw Bad(col, s, string.Join("/", System.Enum.GetNames(typeof(T))).ToLowerInvariant());
        }

        private GameDataException Bad(string col, string value, string expect) =>
            new GameDataException($"{Where}: '{col}' 값 '{value}' 은(는) {expect} 이어야 함");
    }
}
