using System;
using System.Buffers;
using System.Buffers.Binary;

namespace GhostX.Shared.Net
{
    /// <summary>
    /// TCP 프레임 (설계 06 §3-3): 리틀엔디언 헤더 4바이트 | u16 bodyLength | u16 msgId | body(MemoryPack) |, body 최대 16KB.
    /// 서버(Pipelines)와 클라(Unity)가 같은 코드로 나누고 붙인다.
    /// </summary>
    public static class FrameCodec
    {
        public const int HeaderSize = 4;
        public const int MaxBody = 16 * 1024;

        public enum ReadResult { NeedMore, Frame, TooLarge }

        /// <summary>
        /// buffer 앞에서 프레임 하나를 꺼낸다. Frame 이면 body 는 buffer 를 가리키는 조각(복사 안 함)이고 buffer 는 그 뒤로 잘린다.
        /// </summary>
        public static ReadResult TryRead(ref ReadOnlySequence<byte> buffer, out ushort msgId, out ReadOnlySequence<byte> body)
        {
            msgId = 0;
            body = default;
            if (buffer.Length < HeaderSize) return ReadResult.NeedMore;

            Span<byte> header = stackalloc byte[HeaderSize];
            buffer.Slice(0, HeaderSize).CopyTo(header);
            int len = BinaryPrimitives.ReadUInt16LittleEndian(header);
            msgId = BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(2));
            if (len > MaxBody) return ReadResult.TooLarge;
            if (buffer.Length < HeaderSize + len) return ReadResult.NeedMore;

            body = buffer.Slice(HeaderSize, len);
            buffer = buffer.Slice(HeaderSize + len);
            return ReadResult.Frame;
        }

        /// <summary>헤더 + body 를 한 배열로</summary>
        public static byte[] Encode(ushort msgId, ReadOnlySpan<byte> body)
        {
            if (body.Length > MaxBody) throw new ArgumentException($"body {body.Length}바이트 > 최대 {MaxBody}");
            var frame = new byte[HeaderSize + body.Length];
            BinaryPrimitives.WriteUInt16LittleEndian(frame, (ushort)body.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(2), msgId);
            body.CopyTo(frame.AsSpan(HeaderSize));
            return frame;
        }

        /// <summary>메시지 객체 → 프레임 바이트</summary>
        public static byte[] Encode(object message)
        {
            var (id, body) = MessageRegistry.Serialize(message);
            return Encode(id, body);
        }
    }
}
