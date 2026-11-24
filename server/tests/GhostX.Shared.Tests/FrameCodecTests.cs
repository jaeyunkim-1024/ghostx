using System.Buffers;
using GhostX.Shared.Net;

namespace GhostX.Shared.Tests;

public class FrameCodecTests
{
    [Fact]
    public void Header_is_little_endian_length_then_msg_id()
    {
        var f = FrameCodec.Encode(0x0102, new byte[] { 9, 8, 7 });
        Assert.Equal(new byte[] { 3, 0, 0x02, 0x01, 9, 8, 7 }, f);
    }

    [Fact]
    public void Split_and_joined_frames_are_read_correctly()
    {
        var a = FrameCodec.Encode(new C2S_Ping { ClientTime = 42 });
        var b = FrameCodec.Encode(new C2S_Hello { ProtocolVersion = 1, DataVersion = "abc", ClientVersion = "v" });
        var all = a.Concat(b).ToArray();

        // 한 바이트씩 들어와도 정확히 두 프레임
        var got = new List<object>();
        var buf = new List<byte>();
        foreach (var x in all)
        {
            buf.Add(x);
            var seq = new ReadOnlySequence<byte>(buf.ToArray());
            while (FrameCodec.TryRead(ref seq, out var id, out var body) == FrameCodec.ReadResult.Frame)
                got.Add(MessageRegistry.Deserialize(id, body.ToArray())!);
            buf = seq.ToArray().ToList();
        }
        Assert.Equal(42, Assert.IsType<C2S_Ping>(got[0]).ClientTime);
        Assert.Equal("abc", Assert.IsType<C2S_Hello>(got[1]).DataVersion);
    }

    [Fact]
    public void Oversized_frame_is_rejected()
    {
        var seq = new ReadOnlySequence<byte>(new byte[] { 0x01, 0x40, 0x01, 0x00 });   // 0x4001 = 16385 > 16KB
        Assert.Equal(FrameCodec.ReadResult.TooLarge, FrameCodec.TryRead(ref seq, out _, out _));
        Assert.Throws<ArgumentException>(() => FrameCodec.Encode(1, new byte[FrameCodec.MaxBody + 1]));
    }

    [Fact]
    public void Every_registered_message_roundtrips()
    {
        foreach (var (id, type) in MessageRegistry.All)
        {
            var msg = Activator.CreateInstance(type)!;
            var (gotId, body) = MessageRegistry.Serialize(msg);
            Assert.Equal(id, gotId);
            Assert.IsType(type, MessageRegistry.Deserialize(id, body));
        }
        Assert.Null(MessageRegistry.Deserialize(0x7EEE, new byte[] { 1 }));
        Assert.Null(MessageRegistry.Deserialize(MessageRegistry.Hello, new byte[] { 0xFF }));   // 깨진 body
    }
}
