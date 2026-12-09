using System.Net.WebSockets;
using System.Text.Json;
using LiveSub.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

internal static class SocketReplay
{
    public static async Task RunAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var ct = timeout.Token;
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        app.UseWebSockets();
        var gotAudio = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Map("/wait", async (HttpContext ctx) =>
        {
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            waiting.SetResult();
            try { await Receive(socket, ct); } catch (IOException) { } catch (WebSocketException) { }
        });
        app.Map("/session", async (HttpContext ctx) =>
        {
            try
            {
                using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
                await Send(socket, new { type = "session.created" }, ct);
                var config = (await Receive(socket, ct)).GetProperty("session");
                Check(config.GetProperty("translation").GetProperty("language").GetString() == "zh");
                Check(config.GetProperty("audio").GetProperty("input").GetProperty("turn_detection").GetProperty("type").GetString() == "server_vad");
                Check(config.GetProperty("input_modalities")[0].GetString() == "audio");
                Check(config.GetProperty("output_modalities").GetArrayLength() == 1 && config.GetProperty("output_modalities")[0].GetString() == "text");
                Check(!AudioCaptureService.Active);
                await Send(socket, new { type = "session.updated" }, ct);
                var audio = await Receive(socket, ct);
                Check(audio.GetProperty("type").GetString() == "input_audio_buffer.append");
                Check(audio.GetProperty("audio").GetBytesFromBase64().SequenceEqual(new byte[] { 0, 128, 0, 0, 255, 127 }));
                gotAudio.SetResult();
                Check((await Receive(socket, ct)).GetProperty("type").GetString() == "session.finish");
                Check(!AudioCaptureService.Active);
                await Send(socket, new { type = "conversation.item.input_audio_transcription.delta", item_id = "old", delta = "late" }, ct);
                await Send(socket, new { type = "session.finished" }, ct);
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "", ct);
                finished.SetResult();
            }
            catch (Exception ex) { gotAudio.TrySetException(ex); finished.TrySetException(ex); }
        });
        await app.StartAsync(ct);
        var address = app.Urls.Single().Replace("http://", "ws://");
        // 首次连接握手中停止，第二次收到配置确认后才产生合成样本。
        var first = new BailianSession();
        var connecting = first.StartAsync(new Uri(address + "/wait"), "test", null);
        await waiting.Task.WaitAsync(ct);
        await first.StopAsync();
        try { await connecting; throw new Exception("应取消握手"); }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or ObjectDisposedException) { }
        var second = new BailianSession();
        var trace = new System.Collections.Concurrent.ConcurrentQueue<string>();
        second.Diagnostic += trace.Enqueue;
        var captions = 0;
        second.Caption += _ => Interlocked.Increment(ref captions);
        await second.StartAsync(new Uri(address + "/session"), "test", null);
        await gotAudio.Task.WaitAsync(ct);
        await second.StopAsync();
        await finished.Task.WaitAsync(ct);
        Check(captions == 0);
        // 停止后到达的原文仍有回包记录，仅记录字数而不泄露正文。
        Check(trace.Any(s => s.Contains("item_id=\"old\"") && s.Contains("delta.length=4")));
        Check(!trace.Any(s => s.Contains("late", StringComparison.Ordinal)));
        await app.StopAsync(ct);
        Console.WriteLine("PASS: 模拟服务握手取消、重新启动、纯文本配置、PCM16、停止采集及屏蔽尾部事件");
    }

    private static void Check(bool ok) { if (!ok) throw new InvalidDataException("模拟服务协议校验失败"); }
    private static Task Send(WebSocket socket, object value, CancellationToken ct) => socket.SendAsync(
        new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(value)), WebSocketMessageType.Text, true, ct);
    private static async Task<JsonElement> Receive(WebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[8192];
        var part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
        if (!part.EndOfMessage || part.MessageType != WebSocketMessageType.Text) throw new IOException("预期文本帧");
        using var doc = JsonDocument.Parse(buffer.AsMemory(0, part.Count));
        return doc.RootElement.Clone();
    }
}

namespace LiveSub.Services
{
    // 测试替身只产生已知样本，不打开电脑播放设备。
    internal sealed class AudioCaptureService : IDisposable
    {
        public static volatile bool Active;
        public event Action<string>? Error { add { } remove { } }
        public event Action<float>? LevelChanged { add { } remove { } }
        public event Action<float[], int>? SamplesReady;
        public void Start(string? device) { Active = true; SamplesReady?.Invoke(new float[] { -1, 0, 1 }, 3); }
        public void Dispose() => Active = false;
    }
}
