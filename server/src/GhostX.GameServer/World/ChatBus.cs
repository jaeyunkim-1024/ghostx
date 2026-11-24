using GhostX.Shared.Net;
using MemoryPack;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace GhostX.GameServer.World;

/// <summary>
/// 전체 채팅 전달 (2026-11-24 결정: 채팅 = Redis Pub/Sub, DB 저장 없음).
/// 보내면 버스를 한 바퀴 돌아 onReceived 로 돌아오고, 월드가 그때 모두에게 뿌린다 → 서버가 여럿이 돼도 같은 코드.
/// </summary>
public interface IChatBus : IAsyncDisposable
{
    string Name { get; }
    Task StartAsync(Action<S2C_ChatBroadcast> onReceived);
    void Publish(S2C_ChatBroadcast msg);
}

/// <summary>Redis 설정이 없을 때: 서버 안에서 바로 돌려줌</summary>
public sealed class InMemoryChatBus : IChatBus
{
    Action<S2C_ChatBroadcast>? _on;
    public string Name => "서버 내부";
    public Task StartAsync(Action<S2C_ChatBroadcast> onReceived) { _on = onReceived; return Task.CompletedTask; }
    public void Publish(S2C_ChatBroadcast msg) => _on?.Invoke(msg);
    public ValueTask DisposeAsync() => default;
}

/// <summary>Redis Pub/Sub 채널 ghostx:chat:world (본문 = MemoryPack S2C_ChatBroadcast)</summary>
public sealed class RedisChatBus : IChatBus
{
    public const string DefaultChannel = "ghostx:chat:world";
    readonly string _config;
    readonly RedisChannel _channel;
    readonly ILogger _log;
    ConnectionMultiplexer? _mux;
    ISubscriber? _sub;

    public RedisChatBus(string config, ILogger log, string? channel = null)
    {
        _config = config; _log = log;
        _channel = RedisChannel.Literal(string.IsNullOrWhiteSpace(channel) ? DefaultChannel : channel);
    }
    public string Name => $"Redis {_config} ({_channel})";

    public async Task StartAsync(Action<S2C_ChatBroadcast> onReceived)
    {
        var opt = ConfigurationOptions.Parse(_config);
        opt.AbortOnConnectFail = false;   // Redis 가 잠깐 죽어도 서버는 뜨고, 다시 붙으면 이어짐
        _mux = await ConnectionMultiplexer.ConnectAsync(opt);
        _sub = _mux.GetSubscriber();
        await _sub.SubscribeAsync(_channel, (_, value) =>
        {
            try
            {
                var m = MemoryPackSerializer.Deserialize<S2C_ChatBroadcast>((byte[])value!);
                if (m != null) onReceived(m);
            }
            catch (Exception ex) { _log.LogWarning(ex, "채팅 메시지 해석 실패"); }
        });
    }

    public void Publish(S2C_ChatBroadcast msg)
    {
        if (_sub == null) return;
        _sub.Publish(_channel, MemoryPackSerializer.Serialize(msg), CommandFlags.FireAndForget);
    }

    public async ValueTask DisposeAsync()
    {
        if (_mux != null) await _mux.DisposeAsync();
    }
}
