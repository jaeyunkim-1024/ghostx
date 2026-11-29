using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GhostX.Launcher;

/// <summary>
/// 게임 파일 받기 · 설치 · 버전 확인 (LAUNCH 2026-11-29).
/// 출처 = launcher.json releaseSource(release.json) 와 같은 폴더/릴리스의 game_manifest.json (로컬 경로 또는 http(s) 주소 — 3-1 로컬 build/dist, 3-3 GitHub Releases latest).
/// 조각 파일도 같은 곳에 있다.
/// game_manifest.json (tools/dist/make_release.ps1 이 만듦):
///   { "build": 3, "version": "0.3.3", "protocol": 25, "builtAt": "…", "zipSize": n, "zipSha256": "…",
///     "unpackedSize": n, "fileCount": n, "parts": [ { "file": "GhostX_Game_b3.zip.001", "size": n, "sha256": "…" } ] }
///   조각 = 게임 zip 을 1.9GB 이하로 자른 것 (GitHub Releases 첨부 2GB 한도).
/// 받기: Downloads\&lt;조각&gt;.part 에 이어받기(HTTP Range / 로컬 파일 위치 이동) → 조각마다 SHA256 확인(틀리면 지우고 한 번 더, 또 틀리면 오류)
///   → 조각들을 이어 붙인 스트림으로 zip 풀기 → Game.new\ → 파일 수 확인 → 옛 Game\ 지우고 바꿔치기 → Game\game_manifest.json.
/// 실패는 이유를 담은 예외 (몰래 옛 게임으로 실행하지 않음 — 화면이 [다시 시도] 를 보여 줌).
/// </summary>
public static class GameUpdater
{
    public const string ManifestName = "game_manifest.json";

    public sealed class Part { public string File { get; set; } = ""; public long Size { get; set; } public string Sha256 { get; set; } = ""; }
    public sealed class Manifest
    {
        public int Build { get; set; }
        public string Version { get; set; } = "";
        public int Protocol { get; set; }
        public string BuiltAt { get; set; } = "";
        public long ZipSize { get; set; }
        public string ZipSha256 { get; set; } = "";
        public long UnpackedSize { get; set; }
        public int FileCount { get; set; }
        public List<Part> Parts { get; set; } = new();
    }

    public readonly record struct Progress(string Stage, long Done, long Total, double BytesPerSec, string Detail);

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = true, AutomaticDecompression = DecompressionMethods.None })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    internal static bool IsUrl(string s) => s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    internal static string ResolveSource(string source) =>
        IsUrl(source) ? source : Path.GetFullPath(Path.IsPathRooted(source) ? source : Path.Combine(LauncherEnv.ExeDir, source));

    /// <summary>같은 폴더 · 같은 릴리스 주소의 다른 파일 (release.json → game_manifest.json · GhostXLauncher.exe · 조각)</summary>
    internal static string PartLocation(string manifestSource, string file)
    {
        if (IsUrl(manifestSource))
        {
            var u = new Uri(manifestSource);
            return new Uri(u, Uri.EscapeDataString(file)).ToString();
        }
        return Path.Combine(Path.GetDirectoryName(manifestSource)!, file);
    }

    /// <summary>설치된 게임 manifest (없으면 null)</summary>
    public static Manifest? Installed()
    {
        var p = Path.Combine(LauncherEnv.GameDir, ManifestName);
        if (!File.Exists(p) || !File.Exists(LauncherEnv.GameExe)) return null;
        try { return JsonSerializer.Deserialize<Manifest>(File.ReadAllText(p, Encoding.UTF8), Json); }
        catch (Exception e) { LauncherEnv.Error($"설치된 게임 정보를 읽지 못함 ({p}): {e.Message}"); return null; }
    }

    public static bool IsCurrent(Manifest? installed, Manifest remote) =>
        installed != null && installed.Build == remote.Build && string.Equals(installed.ZipSha256, remote.ZipSha256, StringComparison.OrdinalIgnoreCase);

    /// <summary>HTTP 실패 이유 (GitHub Releases 기준 — 비공개 레포는 로그인 없이 404)</summary>
    internal static string HttpReason(int status) => status switch
    {
        404 => "HTTP 404 — 파일이 없습니다. 아직 릴리스에 올리지 않았거나, 레포가 비공개라 로그인 없이 받을 수 없습니다.",
        401 or 403 => $"HTTP {status} — 받을 권한이 없습니다 (비공개 레포 · 접근 제한).",
        429 => "HTTP 429 — 요청이 너무 많습니다. 잠시 뒤 다시 시도해 주세요.",
        >= 500 => $"HTTP {status} — 배포 서버 오류입니다. 잠시 뒤 다시 시도해 주세요.",
        _ => $"HTTP {status}",
    };

    /// <summary>로컬 경로 또는 http(s) 에서 글 읽기. 실패는 무엇을 · 어디서 · 왜 를 담은 IOException</summary>
    internal static async Task<string> FetchTextAsync(string src, string what, CancellationToken ct)
    {
        try
        {
            if (IsUrl(src))
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(30));
                HttpResponseMessage res;
                try { res = await Http.GetAsync(src, cts.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("응답 시간 초과 (30초)"); }
                using var _ = res;
                if (!res.IsSuccessStatusCode) throw new IOException(HttpReason((int)res.StatusCode));
                return await res.Content.ReadAsStringAsync(ct);
            }
            return await File.ReadAllTextAsync(src, Encoding.UTF8, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new IOException($"{what}를 가져오지 못했습니다: {src}\n{e.Message}", e);
        }
    }

    /// <summary>출처의 최신 manifest (gameSource = game_manifest.json 위치)</summary>
    public static async Task<Manifest> FetchAsync(string gameSource, CancellationToken ct)
    {
        var src = ResolveSource(gameSource);
        var text = await FetchTextAsync(src, "게임 정보(game_manifest.json)", ct);
        var m = JsonSerializer.Deserialize<Manifest>(text, Json) ?? throw new InvalidDataException($"게임 정보가 비어 있습니다: {src}");
        if (m.Build <= 0 || m.Protocol <= 0 || m.Parts.Count == 0 || m.Parts.Any(p => string.IsNullOrEmpty(p.File) || p.Size <= 0 || p.Sha256.Length != 64))
            throw new InvalidDataException($"게임 정보 내용이 올바르지 않습니다: {src}");
        if (m.Parts.Any(p => p.File.Contains('/') || p.File.Contains('\\') || p.File.Contains("..")))
            throw new InvalidDataException("게임 정보의 조각 이름이 올바르지 않습니다.");
        return m;
    }

    /// <summary>받기 + 설치. 끝나면 Game\ 가 remote 판.</summary>
    public static async Task InstallAsync(string gameSource, Manifest m, IProgress<Progress> progress, CancellationToken ct)
    {
        var src = ResolveSource(gameSource);
        var install = LauncherEnv.InstallDir;
        var running = SelfInstall.RunningIn(install).Where(r => r.StartsWith("게임")).ToList();
        if (running.Count > 0) throw new InvalidOperationException("게임이 실행 중입니다. 게임을 끄고 다시 시도해 주세요.");

        Directory.CreateDirectory(LauncherEnv.DownloadDir);
        CheckFreeSpace(install, m);
        LauncherEnv.Info($"게임 받기 시작: 빌드 {m.Build} (v{m.Version}, 프로토콜 {m.Protocol}, 조각 {m.Parts.Count}개 {m.ZipSize / 1048576}MB) ← {src}");

        // ---- 1. 조각 받기 (이어받기 + SHA256)
        long total = m.Parts.Sum(p => p.Size);
        long before = 0;
        foreach (var part in m.Parts)
        {
            var dest = Path.Combine(LauncherEnv.DownloadDir, part.File + ".part");
            for (int attempt = 1; ; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                await DownloadPartAsync(PartLocation(src, part.File), dest, part, before, total, progress, ct);
                progress.Report(new Progress("확인", before + part.Size, total, 0, $"{part.File} 검사 중"));
                var sha = await Sha256Async(dest, ct);
                if (string.Equals(sha, part.Sha256, StringComparison.OrdinalIgnoreCase)) break;
                LauncherEnv.Error($"조각 해시 불일치: {part.File} (받은 {sha}, 기대 {part.Sha256}) — {attempt}번째");
                File.Delete(dest);
                if (attempt >= 2) throw new InvalidDataException($"받은 게임 파일이 손상됐습니다 ({part.File} 해시 불일치 2회). 잠시 뒤 다시 시도해 주세요.");
            }
            before += part.Size;
        }

        // ---- 2. 풀기 → Game.new
        var staging = Path.Combine(install, "Game.new");
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        Directory.CreateDirectory(staging);
        var parts = m.Parts.Select(p => Path.Combine(LauncherEnv.DownloadDir, p.File + ".part")).ToList();
        int files = 0;
        await Task.Run(() =>
        {
            using var cat = new ConcatStream(parts);
            using var zip = new ZipArchive(cat, ZipArchiveMode.Read);
            var entries = zip.Entries.Where(e => !(e.FullName.EndsWith('/') || e.FullName.EndsWith('\\'))).ToList();
            long unpacked = entries.Sum(e => e.Length), done = 0;
            var buf = new byte[1 << 20];
            var sw = Stopwatch.StartNew();
            foreach (var e in entries)
            {
                ct.ThrowIfCancellationRequested();
                var rel = e.FullName.Replace('/', '\\').TrimStart('\\');
                var dest = Path.GetFullPath(Path.Combine(staging, rel));
                if (!dest.StartsWith(staging + "\\", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"게임 파일에 잘못된 경로가 있습니다: {rel}");
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                using (var s = e.Open())
                using (var d = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                {
                    int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        d.Write(buf, 0, n);
                        done += n;
                        if (sw.ElapsedMilliseconds > 100) { progress.Report(new Progress("설치", done, unpacked, 0, rel)); sw.Restart(); }
                    }
                }
                files++;
            }
        }, ct);
        if (m.FileCount > 0 && files != m.FileCount) throw new InvalidDataException($"게임 파일 수가 맞지 않습니다 (풀린 {files}개, 기대 {m.FileCount}개).");
        if (!File.Exists(Path.Combine(staging, "GhostX.exe"))) throw new InvalidDataException("받은 게임에 GhostX.exe 가 없습니다.");

        // ---- 3. 바꿔치기
        progress.Report(new Progress("마무리", 1, 1, 0, "게임 폴더 교체"));
        File.WriteAllText(Path.Combine(staging, ManifestName), JsonSerializer.Serialize(m, Json), Encoding.UTF8);
        var game = LauncherEnv.GameDir;
        if (Directory.Exists(game))
        {
            try { Directory.Delete(game, true); }
            catch (Exception e) { throw new IOException($"옛 게임 폴더를 지우지 못했습니다 (게임이 켜져 있는지 확인): {game}\n{e.Message}", e); }
        }
        Directory.Move(staging, game);
        foreach (var p in parts) File.Delete(p);
        SelfInstall.UpdateEstimatedSize(install);
        LauncherEnv.Info($"게임 설치 완료: 빌드 {m.Build} → {game} (파일 {files}개)");
    }

    static void CheckFreeSpace(string dir, Manifest m)
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))!);
            long have = m.Parts.Sum(p =>
            {
                var f = new FileInfo(Path.Combine(LauncherEnv.DownloadDir, p.File + ".part"));
                return f.Exists ? Math.Min(f.Length, p.Size) : 0;
            });
            long need = (m.ZipSize - have) + (long)(m.UnpackedSize * 1.05) + 200L * 1024 * 1024;
            if (drive.AvailableFreeSpace < need)
                throw new IOException($"디스크 공간이 부족합니다 ({drive.Name} 남은 {drive.AvailableFreeSpace / 1073741824.0:0.0}GB, 필요 약 {need / 1073741824.0:0.0}GB).");
        }
        catch (IOException) { throw; }
        catch (Exception e) { LauncherEnv.Error($"디스크 공간 확인 실패 (계속 진행): {e.Message}"); }
    }

    internal static async Task DownloadPartAsync(string from, string dest, Part part, long before, long total, IProgress<Progress> progress, CancellationToken ct)
    {
        long have = File.Exists(dest) ? new FileInfo(dest).Length : 0;
        if (have > part.Size) { File.Delete(dest); have = 0; }
        if (have == part.Size) return;
        if (have > 0) LauncherEnv.Info($"이어받기: {part.File} {have / 1048576}MB 부터");

        Stream src;
        HttpResponseMessage? res = null;
        if (IsUrl(from))
        {
            var req = new HttpRequestMessage(HttpMethod.Get, from);
            if (have > 0) req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);
            res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!res.IsSuccessStatusCode) throw new IOException($"파일을 받지 못했습니다: {from}\n{HttpReason((int)res.StatusCode)}");
            if (have > 0 && res.StatusCode != HttpStatusCode.PartialContent)
            {
                LauncherEnv.Info($"서버가 이어받기를 지원하지 않음 → 처음부터: {part.File}");
                have = 0;
            }
            src = await res.Content.ReadAsStreamAsync(ct);
        }
        else
        {
            if (!File.Exists(from)) throw new FileNotFoundException($"게임 파일 조각이 없습니다: {from}");
            var fs = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
            fs.Seek(have, SeekOrigin.Begin);
            src = fs;
        }

        try
        {
            await using var dst = new FileStream(dest, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true);
            var buf = new byte[1 << 20];
            var sw = Stopwatch.StartNew();
            long windowStart = have, pos = have;
            var report = Stopwatch.StartNew();
            int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                pos += n;
                if (pos > part.Size) throw new InvalidDataException($"게임 파일 조각이 예상보다 큽니다: {part.File}");
                if (report.ElapsedMilliseconds > 200)
                {
                    var speed = (pos - windowStart) / Math.Max(0.001, sw.Elapsed.TotalSeconds);
                    progress.Report(new Progress("받기", before + pos, total, speed, part.File));
                    report.Restart();
                    if (sw.Elapsed.TotalSeconds > 3) { sw.Restart(); windowStart = pos; }
                }
            }
            if (pos != part.Size) throw new IOException($"게임 파일 조각을 끝까지 받지 못했습니다 ({part.File} {pos}/{part.Size}). 다시 시도하면 이어받습니다.");
        }
        finally
        {
            src.Dispose();
            res?.Dispose();
        }
    }

    internal static async Task<string> Sha256Async(string path, CancellationToken ct)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
        var hash = await SHA256.HashDataAsync(fs, ct);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>여러 조각 파일을 이어 붙인 읽기 전용 · 탐색 가능 스트림 (ZipArchive 용)</summary>
    sealed class ConcatStream : Stream
    {
        readonly List<FileStream> _parts;
        readonly long[] _starts;
        readonly long _length;
        long _pos;

        public ConcatStream(IEnumerable<string> files)
        {
            _parts = files.Select(f => new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20)).ToList();
            _starts = new long[_parts.Count];
            long s = 0;
            for (int i = 0; i < _parts.Count; i++) { _starts[i] = s; s += _parts[i].Length; }
            _length = s;
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _length;
        public override long Position { get => _pos; set => _pos = Math.Clamp(value, 0, _length); }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (_pos >= _length || buffer.Length == 0) return 0;
            int i = Array.BinarySearch(_starts, _pos);
            if (i < 0) i = ~i - 1;
            while (i < _parts.Count - 1 && _starts[i + 1] <= _pos) i++;
            var p = _parts[i];
            p.Position = _pos - _starts[i];
            var n = p.Read(buffer[..(int)Math.Min(buffer.Length, p.Length - p.Position)]);
            _pos += n;
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            Position = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => _pos + offset, _ => _length + offset };
            return _pos;
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) foreach (var p in _parts) p.Dispose();
            base.Dispose(disposing);
        }
    }
}
