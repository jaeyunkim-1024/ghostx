using System.IO;
using System.Text;

namespace GhostX.Setup;

/// <summary>
/// exe 뒤에 붙은 zip 페이로드 찾기. 파일 끝 16바이트 = [페이로드 길이 int64 LE][매직 "GXPAYLD1"].
/// 페이로드가 없으면(= 설치된 GhostX_Uninstall.exe, 또는 make_setup 을 거치지 않은 빌드) null.
/// </summary>
public static class Payload
{
    public const string Magic = "GXPAYLD1";
    public const int TrailerSize = 16;

    public sealed record Info(string ExePath, long Offset, long Length);

    public static Info? Find(string exePath)
    {
        using var fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (fs.Length < TrailerSize) return null;
        fs.Seek(-TrailerSize, SeekOrigin.End);
        var buf = new byte[TrailerSize];
        fs.ReadExactly(buf);
        if (Encoding.ASCII.GetString(buf, 8, 8) != Magic) return null;
        var len = BitConverter.ToInt64(buf, 0);
        var off = fs.Length - TrailerSize - len;
        if (len <= 0 || off <= 0) throw new InvalidDataException($"설치 데이터 꼬리표가 잘못됐습니다 (길이 {len}).");
        return new Info(exePath, off, len);
    }

    public static Stream Open(Info p)
    {
        var fs = new FileStream(p.ExePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20);
        return new SubStream(fs, p.Offset, p.Length);
    }

    /// <summary>바깥 파일의 [offset, offset+length) 만 보이는 읽기 전용 · 탐색 가능한 스트림 (ZipArchive 용)</summary>
    sealed class SubStream : Stream
    {
        readonly Stream _inner;
        readonly long _start, _length;
        long _pos;

        public SubStream(Stream inner, long start, long length)
        {
            _inner = inner; _start = start; _length = length;
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _length;
        public override long Position { get => _pos; set => _pos = Math.Clamp(value, 0, _length); }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var left = _length - _pos;
            if (left <= 0) return 0;
            if (buffer.Length > left) buffer = buffer[..(int)left];
            _inner.Position = _start + _pos;
            var n = _inner.Read(buffer);
            _pos += n;
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            Position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _pos + offset,
                _ => _length + offset,
            };
            return _pos;
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
