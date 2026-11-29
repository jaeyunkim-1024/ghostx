using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using GhostX.Shared.Net;
using UnityEngine;

namespace GhostX.Client.Net
{
    /// <summary>
    /// 게임 서버 TCP 연결 하나 (설계 06 §3-3). 수신은 백그라운드 스레드가 프레임을 잘라 Inbox 에 넣고,
    /// 메인 스레드(NetPump)가 꺼내 처리한다. Send 는 어느 스레드에서 불러도 됨.
    /// </summary>
    public sealed class GameConnection : IDisposable
    {
        readonly TcpClient _tcp = new TcpClient { NoDelay = true };
        readonly object _sendLock = new object();
        NetworkStream _stream;
        Thread _thread;
        /// <summary>하트비트(C2S_Ping) 타이머 — 메인 스레드 프레임과 무관하게 보냄 (QA 3-2 #4: 포커스 잃어 프레임이 멈춰도 서버 무응답 끊김 없게)</summary>
        Timer _keepAlive;
        volatile bool _closed;

        public ConcurrentQueue<object> Inbox { get; } = new ConcurrentQueue<object>();
        public bool IsClosed => _closed;
        /// <summary>끊긴 이유 (서버 Kick 이 아니라 소켓이 끊긴 경우)</summary>
        public string CloseReason { get; private set; }

        public async Task ConnectAsync(string host, int port, int timeoutMs = 5000)
        {
            var connect = _tcp.ConnectAsync(host, port);
            if (await Task.WhenAny(connect, Task.Delay(timeoutMs)) != connect)
            {
                _tcp.Dispose();
                throw new TimeoutException($"게임 서버({host}:{port})에 연결하지 못했습니다.");
            }
            await connect;   // 예외 전달
            _stream = _tcp.GetStream();
            _thread = new Thread(ReceiveLoop) { IsBackground = true, Name = "GhostX.Net.Receive" };
            _thread.Start();
            int pingMs = (int)(ClientConfig.PingInterval * 1000f);
            _keepAlive = new Timer(_ => SendPing(), null, pingMs, pingMs);
        }

        /// <summary>타이머 스레드에서 호출 (Send 는 스레드 안전). 서버는 30초 무응답이면 끊음</summary>
        void SendPing()
        {
            if (_closed) return;
            try { Send(new C2S_Ping { ClientTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }); }
            catch (Exception e) { Debug.LogError("[GhostX] 하트비트 전송 실패: " + e.Message); }
        }

        public void Send(object message)
        {
            if (_closed || _stream == null) return;
            var frame = FrameCodec.Encode(message);
            try
            {
                lock (_sendLock) _stream.Write(frame, 0, frame.Length);
            }
            catch (Exception e)
            {
                Close("연결이 끊어졌습니다. (" + e.GetType().Name + ")");
            }
        }

        void ReceiveLoop()
        {
            var buf = new byte[64 * 1024];
            int len = 0;
            try
            {
                while (!_closed)
                {
                    int n = _stream.Read(buf, len, buf.Length - len);
                    if (n <= 0) { Close("서버가 연결을 닫았습니다."); return; }
                    len += n;

                    var seq = new ReadOnlySequence<byte>(buf, 0, len);
                    while (true)
                    {
                        var r = FrameCodec.TryRead(ref seq, out var id, out var body);
                        if (r == FrameCodec.ReadResult.NeedMore) break;
                        if (r == FrameCodec.ReadResult.TooLarge) { Close("서버에서 잘못된 데이터를 받았습니다."); return; }
                        var msg = MessageRegistry.Deserialize(id, body.ToArray());
                        if (msg != null) Inbox.Enqueue(msg);
                        else Debug.LogWarning($"[GhostX] 모르는 메시지 0x{id:X4} (클라 버전 확인)");
                    }
                    var consumed = len - (int)seq.Length;
                    if (consumed > 0)
                    {
                        Buffer.BlockCopy(buf, consumed, buf, 0, len - consumed);
                        len -= consumed;
                    }
                }
            }
            catch (Exception e)
            {
                if (!_closed) Close("연결이 끊어졌습니다. (" + e.GetType().Name + ")");
            }
        }

        public void Close(string reason)
        {
            if (_closed) return;
            CloseReason = reason;
            _closed = true;
            try { _keepAlive?.Dispose(); } catch { }
            try { _tcp.Close(); } catch { }
        }

        public void Dispose() => Close("종료");
    }
}
