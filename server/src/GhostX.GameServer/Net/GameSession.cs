using System.Buffers;
using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using GhostX.Shared.Net;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.Net;

/// <summary>
/// 클라 연결 하나 (설계 06 §4: 세션마다 수신 루프 → 디코드 → 처리기, 송신은 큐 → I/O).
/// 상태: Connected → (Hello) → HelloDone → (Auth) → InGame. 단계를 건너뛴 메시지는 Protocol Kick.
/// 송신은 Send() 로 큐에 넣기만 하고, 쓰기 루프가 소켓으로 내보낸다 (어느 스레드에서 불러도 안전).
/// </summary>
public sealed class GameSession
{
    public enum Phase { Connected, HelloDone, InGame, Closed }

    static long s_nextId;

    public long Id { get; } = Interlocked.Increment(ref s_nextId);
    public EndPoint? Remote { get; }
    public Phase State { get; internal set; } = Phase.Connected;
    public DateTime ConnectedAt { get; } = DateTime.UtcNow;
    public DateTime LastReceived { get; private set; } = DateTime.UtcNow;

    /// <summary>Auth 성공 후 채워짐</summary>
    public long AccountId { get; internal set; }
    public long CharId { get; internal set; }
    public string CharName { get; internal set; } = "";
    /// <summary>마지막으로 API 토큰을 내준 때 (인게임 리포트 C2S_ApiTokenReq — 세션당 3초에 1번, TcpGameServer.OnApiToken)</summary>
    internal DateTime LastApiToken { get; set; } = DateTime.MinValue;

    /// <summary>초당 받은 메시지 수 (초당 제한용)</summary>
    int _windowCount;
    long _windowSecond;

    readonly Socket _socket;
    readonly Channel<byte[]> _out = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(1024) { SingleReader = true, FullMode = BoundedChannelFullMode.DropWrite });
    readonly CancellationTokenSource _cts = new();
    readonly ILogger _log;
    int _closing;

    public GameSession(Socket socket, ILogger log)
    {
        _socket = socket;
        _socket.NoDelay = true;
        Remote = socket.RemoteEndPoint;
        _log = log;
    }

    public bool IsClosed => Volatile.Read(ref _closing) != 0;

    /// <summary>수신·송신 루프를 돌리고, 연결이 끝나면 반환</summary>
    public async Task RunAsync(Func<GameSession, ushort, object, ValueTask> onMessage, int maxPerSecond)
    {
        var stream = new NetworkStream(_socket, ownsSocket: false);
        var reader = PipeReader.Create(stream, new StreamPipeReaderOptions(bufferSize: 8192));
        var writeTask = WriteLoopAsync(stream);
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var read = await reader.ReadAsync(_cts.Token);
                var buf = read.Buffer;
                try
                {
                    while (true)
                    {
                        var r = FrameCodec.TryRead(ref buf, out var msgId, out var body);
                        if (r == FrameCodec.ReadResult.NeedMore) break;
                        if (r == FrameCodec.ReadResult.TooLarge) { Kick(KickReason.Protocol, "프레임이 너무 큽니다."); return; }

                        LastReceived = DateTime.UtcNow;
                        if (!CountMessage(maxPerSecond)) { Kick(KickReason.TooManyMessages, "메시지가 너무 많습니다."); return; }

                        var msg = Decode(msgId, body);
                        if (msg == null) { Kick(KickReason.Protocol, $"알 수 없는 메시지 0x{msgId:X4}"); return; }
                        await onMessage(this, msgId, msg);
                        if (IsClosed) return;
                    }
                }
                finally
                {
                    reader.AdvanceTo(buf.Start, buf.End);
                }
                if (read.IsCompleted) break;
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (SocketException) { }
        catch (Exception ex)
        {
            _log.LogError(ex, "세션 {Id} 수신 오류", Id);
        }
        finally
        {
            _out.Writer.TryComplete();
            await writeTask;
            await reader.CompleteAsync();
            CloseSocket();
        }
    }

    static object? Decode(ushort msgId, ReadOnlySequence<byte> body)
    {
        if (body.IsSingleSegment) return MessageRegistry.Deserialize(msgId, body.FirstSpan);
        var tmp = ArrayPool<byte>.Shared.Rent((int)body.Length);
        try
        {
            body.CopyTo(tmp);
            return MessageRegistry.Deserialize(msgId, tmp.AsSpan(0, (int)body.Length));
        }
        finally { ArrayPool<byte>.Shared.Return(tmp); }
    }

    bool CountMessage(int maxPerSecond)
    {
        var sec = Environment.TickCount64 / 1000;
        if (sec != _windowSecond) { _windowSecond = sec; _windowCount = 0; }
        return ++_windowCount <= maxPerSecond;
    }

    async Task WriteLoopAsync(NetworkStream stream)
    {
        try
        {
            await foreach (var frame in _out.Reader.ReadAllAsync())
                await stream.WriteAsync(frame);
        }
        catch (IOException) { }
        catch (SocketException) { }
        catch (ObjectDisposedException) { }
    }

    /// <summary>메시지를 송신 큐에 넣는다. 큐가 가득 차면(느린 클라) 끊는다.</summary>
    public void Send(object message)
    {
        if (IsClosed) return;
        if (!_out.Writer.TryWrite(FrameCodec.Encode(message)))
        {
            _log.LogWarning("세션 {Id} 송신 큐 가득 참 — 끊음", Id);
            Close();
        }
    }

    /// <summary>이유를 보내고 끊는다 (Kick 은 큐에 남은 것까지 보낸 뒤 연결 종료)</summary>
    public void Kick(KickReason reason, string message)
    {
        if (IsClosed) return;
        _log.LogInformation("세션 {Id} Kick {Reason}: {Message} (계정 {Account})", Id, reason, message, AccountId);
        _out.Writer.TryWrite(FrameCodec.Encode(new S2C_Kick { Reason = reason, Message = message }));
        Close();
    }

    public void Close()
    {
        if (Interlocked.Exchange(ref _closing, 1) != 0) return;
        State = Phase.Closed;
        _out.Writer.TryComplete();
        try { _cts.CancelAfter(TimeSpan.FromSeconds(2)); } catch (ObjectDisposedException) { }   // 남은 송신(Kick 등)을 내보낼 시간
        try { _socket.Shutdown(SocketShutdown.Receive); } catch { }
    }

    void CloseSocket()
    {
        Interlocked.Exchange(ref _closing, 1);
        State = Phase.Closed;
        try { _socket.Shutdown(SocketShutdown.Both); } catch { }
        _socket.Dispose();
        _cts.Dispose();
    }
}
