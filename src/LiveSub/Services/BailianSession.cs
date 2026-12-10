using System.Buffers.Binary;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace LiveSub.Services;

internal sealed class BailianSession
{
    private readonly ClientWebSocket _socket = new();
    private readonly AudioCaptureService _capture = new();
    private readonly CancellationTokenSource _life = new();
    private readonly Channel<byte[]> _frames = Channel.CreateBounded<byte[]>(128);
    private readonly BailianCaptions _captions = new();
    private Task _sending = Task.CompletedTask, _receiving = Task.CompletedTask;
    private volatile bool _stopping;
    private bool _active;
    public event Action<BilingualCaption>? Caption;
    public event Action<string>? Failed;
    public event Action<float>? Level;
    public event Action<bool>? WaitingForText;
    public event Action<string>? Diagnostic;
    private long _audibleSamples, _sentFrames, _textEvents;
    private int _waiting;
    private readonly string _traceId = Guid.NewGuid().ToString("N")[..8];
    private long _receivedEvents;

    internal void Trace(string message) => Diagnostic?.Invoke($"[百炼逐句 {_traceId}] {message}");

    // 只取事件元数据。字幕内容、音频和鉴权信息均不写入逐句日志。
    private void TraceEvent(JsonElement e)
    {
        var fields = new List<string>();
        void Add(JsonElement obj, string key, string? label = null)
        {
            if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(key, out var v)) return;
            if (v.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                fields.Add($"{label ?? key}={JsonSerializer.Serialize(v)}");
        }
        foreach (var key in new[] { "type", "event_id", "item_id", "previous_item_id", "response_id", "audio_start_ms", "audio_end_ms" }) Add(e, key);
        if (e.TryGetProperty("item", out var item)) { Add(item, "id", "item.id"); Add(item, "role"); }
        if (e.TryGetProperty("error", out var error)) Add(error, "code", "error.code");
        foreach (var key in new[] { "delta", "text", "transcript" })
            if (e.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String)
                fields.Add($"{key}.length={value.GetString()!.Length}");
        Trace($"recv={++_receivedEvents} sentFrames={Interlocked.Read(ref _sentFrames)} {string.Join(' ', fields)}");
    }

    public static Uri Endpoint(string workspace, string region)
    {
        if (!Regex.IsMatch(workspace, @"\A[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?\z"))
            throw new ArgumentException("请填写有效的百炼业务空间 ID");
        if (region is not ("cn-beijing" or "ap-southeast-1")) throw new ArgumentException("请选择百炼地域");
        return new Uri($"wss://{workspace}.{region}.maas.aliyuncs.com/api-ws/v1/realtime?model=qwen3.8-livetranslate-flash-realtime");
    }

    // 启停均由 UI 线程调用，握手结束后再打开回环采集设备。
    public async Task StartAsync(Uri uri, string key, string? device, string turnDetection = "server_vad", bool usePlaybackDevice = true)
    {
        using var handshake = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
        handshake.CancelAfter(TimeSpan.FromSeconds(20));
        Trace($"start turn_detection={turnDetection}");
        _socket.Options.SetRequestHeader("Authorization", "Bearer " + key);
        await _socket.ConnectAsync(uri, handshake.Token);
        await ExpectAsync("session.created", handshake.Token);
        await SendAsync(new { type = "session.update", session = new {
            input_modalities = new[] { "audio" }, output_modalities = new[] { "text" },
            audio = new { input = new { format = new { type = "pcm", sample_rate = 16000 }, turn_detection = new { type = turnDetection } } },
            translation = new { language = "zh" }
        } }, handshake.Token);
        await ExpectAsync("session.updated", handshake.Token);
        handshake.Token.ThrowIfCancellationRequested();
        _capture.Error += _ => Failed?.Invoke("播放设备已断开或采集失败");
        _capture.LevelChanged += value => Level?.Invoke(value);
        _capture.SamplesReady += Enqueue;
        if (usePlaybackDevice) _capture.Start(device);
        _sending = PumpAsync(true, _life.Token);
        _receiving = PumpAsync(false, _life.Token);
        _active = true;
    }

    // 实测与播放设备共用编码和发送路径，录音按实际时钟送入。
    internal void Enqueue(float[] samples, int count)
    {
        var pcm = new byte[count * 2];
        double energy = 0;
        for (var i = 0; i < count; i++)
        {
            energy += samples[i] * samples[i];
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2), (short)Math.Clamp((int)(samples[i] * 32768), -32768, 32767));
        }
        // 用有声样本的累计时长判断等待时间，静音不会触发提示。
        if (energy > count * 0.0001 && Interlocked.Add(ref _audibleSamples, count) >= 16000 * 15 && Interlocked.Exchange(ref _waiting, 1) == 0)
        {
            Diagnostic?.Invoke($"持续有声但未收到可显示字幕，发送帧={Interlocked.Read(ref _sentFrames)}，字幕事件={Interlocked.Read(ref _textEvents)}");
            WaitingForText?.Invoke(true);
        }
        if (!_frames.Writer.TryWrite(pcm) && !_life.IsCancellationRequested)
            Failed?.Invoke("网络发送积压，请重新开始字幕");
    }

    private Task SendAsync(object message, CancellationToken ct) => _socket.SendAsync(
        new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(message)), WebSocketMessageType.Text, true, ct);

    private async Task<JsonDocument> ReadAsync(CancellationToken ct)
    {
        using var bytes = new MemoryStream();
        var buffer = new byte[8192];
        WebSocketReceiveResult part;
        do
        {
            part = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
            if (part.MessageType != WebSocketMessageType.Text || bytes.Length + part.Count > 2_000_000)
                throw new IOException("百炼连接已关闭或返回了异常消息");
            bytes.Write(buffer, 0, part.Count);
        } while (!part.EndOfMessage);
        var doc = JsonDocument.Parse(bytes.ToArray());
        TraceEvent(doc.RootElement);
        if (doc.RootElement.GetProperty("type").GetString() != "error") return doc;
        doc.Dispose();
        throw new IOException("百炼拒绝请求，请核对地域、业务空间、密钥及模型权限");
    }

    private async Task ExpectAsync(string type, CancellationToken ct)
    {
        using var doc = await ReadAsync(ct).ConfigureAwait(false);
        if (doc.RootElement.GetProperty("type").GetString() != type) throw new IOException("百炼会话配置未确认");
    }

    private async Task PumpAsync(bool sending, CancellationToken ct)
    {
        try
        {
            if (sending)
            {
                await foreach (var frame in _frames.Reader.ReadAllAsync(ct).ConfigureAwait(false))
                {
                    ct.ThrowIfCancellationRequested();
                    if (_stopping) break;
                    await SendAsync(new { type = "input_audio_buffer.append", audio = Convert.ToBase64String(frame) }, ct).ConfigureAwait(false);
                    Interlocked.Increment(ref _sentFrames);
                }
            }
            else while (!ct.IsCancellationRequested)
            {
                using var doc = await ReadAsync(ct).ConfigureAwait(false);
                if (doc.RootElement.GetProperty("type").GetString() == "session.finished")
                {
                    if (_stopping) return;
                    throw new IOException("会话已结束");
                }
                if (_stopping) continue;
                if (_captions.Apply(doc.RootElement) is { } caption)
                {
                    if (caption.English.Length + caption.Chinese.Length > 0)
                    {
                        Interlocked.Exchange(ref _audibleSamples, 0);
                        Interlocked.Increment(ref _textEvents);
                        if (Interlocked.Exchange(ref _waiting, 0) != 0) WaitingForText?.Invoke(false);
                    }
                    Caption?.Invoke(caption);
                }
            }
        }
        catch (Exception) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Diagnostic?.Invoke($"百炼{(sending ? "发送" : "接收")}中断，异常={ex.GetType().Name}，发送帧={Interlocked.Read(ref _sentFrames)}，字幕事件={Interlocked.Read(ref _textEvents)}");
            Failed?.Invoke("百炼连接中断，请检查网络、账户权限或额度后重新开始");
        }
    }

    public async Task StopAsync()
    {
        _stopping = true;
        Trace($"stop sentFrames={Interlocked.Read(ref _sentFrames)} recv={Interlocked.Read(ref _receivedEvents)}");
        try
        {
            _capture.Dispose();
            _frames.Writer.TryComplete();
            if (_active && _socket.State == WebSocketState.Open)
            {
                // 丢弃积压音频，只为结束会话和关闭握手保留有限时间。
                _life.CancelAfter(TimeSpan.FromSeconds(1));
                await _sending;
                await SendAsync(new { type = "session.finish" }, _life.Token);
                await _receiving;
                await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "", _life.Token);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException) { }
        finally
        {
            _life.Cancel();
            _socket.Abort();
            await Task.WhenAll(_sending, _receiving);
            _socket.Dispose();
            _life.Dispose();
        }
    }
}
