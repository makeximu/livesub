using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using LiveSub;
using LiveSub.Services;
using NAudio.Wave;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var app = new Application();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        app.Startup += async (_, _) =>
        {
            try
            {
                var settings = SettingsStore.Load();
                var uri = BailianSession.Endpoint(settings.BailianWorkspace, settings.BailianRegion);
                var key = BailianCredentials.Read() ?? throw new InvalidOperationException("缺少百炼凭据");
                using var file = new AudioFileReader(args.Single());
                if (file.WaveFormat.SampleRate != 16000 || file.WaveFormat.Channels != 1) throw new ArgumentException("需要单声道 16 kHz 录音");
                var audio = new float[(int)(file.Length / sizeof(float))];
                file.ReadExactlySamples(audio);
                var overlay = new OverlayWindow();
                overlay.Show();
                for (var i = 1; i <= 3; i++)
                    foreach (var mode in new[] { "server_vad", "speaker_detection" })
                        await Trial(overlay, uri, key, audio, mode, i);
                overlay.Close();
                app.Shutdown(0);
            }
            catch (Exception ex) { Console.Error.WriteLine($"实测中止 {ex.GetType().Name} {ex.Message}"); app.Shutdown(1); }
        };
        return app.Run();
    }

    private static void ReadExactlySamples(this AudioFileReader file, float[] audio)
    {
        for (int i = 0, n; i < audio.Length; i += n)
        {
            n = file.Read(audio, i, audio.Length - i);
            if (n == 0) throw new System.IO.EndOfStreamException();
        }
    }

    private static async Task Trial(OverlayWindow overlay, Uri uri, string key, float[] audio, string mode, int run)
    {
        var session = new BailianSession();
        var clock = new Stopwatch();
        long arrival = -1, visible = -1;
        bool hasChinese = false, closed = false;
        var failure = new TaskCompletionSource<string>();
        session.Failed += reason => failure.TrySetResult(reason);
        session.Diagnostic += message =>
        {
            if (message.Contains("type=\"response.text.delta\"") && !message.Contains("delta.length=0"))
                Interlocked.CompareExchange(ref arrival, clock.ElapsedMilliseconds, -1);
        };
        session.Caption += value => overlay.Dispatcher.BeginInvoke(() =>
        {
            if (closed || !value.Current) return;
            overlay.ShowCloudCaption(value);
            hasChinese = value.Chinese.Length > 0;
        });
        void Frame(object? sender, EventArgs e) { if (hasChinese && visible < 0) visible = clock.ElapsedMilliseconds; }
        CompositionTarget.Rendering += Frame;
        try
        {
            overlay.Clear();
            await session.StartAsync(uri, key, null, mode, usePlaybackDevice: false);
            clock.Start();
            var samples = new float[800];
            long end = -1;
            // 50 ms 一帧，尾部静音用于观察句末返回的译文。
            for (int offset = 0; offset < audio.Length + 16000 * 5; offset += samples.Length)
            {
                if (failure.Task.IsCompleted) throw new System.IO.IOException(await failure.Task);
                int count = Math.Clamp(audio.Length - offset, 0, samples.Length);
                Array.Clear(samples);
                if (count > 0) Array.Copy(audio, offset, samples, 0, count);
                else if (end < 0) end = clock.ElapsedMilliseconds;
                session.Enqueue(samples, samples.Length);
                var delay = (offset + samples.Length) / 16 - (int)clock.ElapsedMilliseconds;
                if (delay > 0) await Task.Delay(delay);
            }
            Console.WriteLine($"{mode} run={run} firstDeltaMs={arrival} overlayFrameMs={visible} recordingEndMs={end}");
        }
        finally { closed = true; CompositionTarget.Rendering -= Frame; await session.StopAsync(); }
    }
}
