using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using UsbCoder;

public static class StartupChecks
{
    static int passed;
    static void Check(bool value, string name)
    { if (!value) throw new Exception("FAILED: " + name); Console.WriteLine("PASS " + name); passed++; }
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--signal") return WindowWakeup.Request(args[1]) ? 0 : 1;
        try
        {
            CheckSignals();
            var area = new Rect(0, 0, 1920, 1080);
            var centered = WindowPlacement.VisiblePosition(double.NaN, double.PositiveInfinity, 700, 90, area);
            Check(centered == new Point(610, 495), "unset window coordinates produce a visible centered chat bar");
            var negativeScreen = new Rect(-1920, -100, 1920, 1080);
            var clamped = WindowPlacement.VisiblePosition(9000, -9000, 700, 90, negativeScreen);
            Check(clamped == new Point(-700, -100), "off-screen coordinates are clamped even for a negative monitor origin");
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Startup += async delegate
            {
                try { await CheckWindow(args[0]); Console.WriteLine("All " + passed + " startup checks passed."); app.Shutdown(0); }
                catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
            };
            return app.Run();
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    static void CheckSignals()
    {
        string name = @"Local\Po-Startup-Test-" + Guid.NewGuid().ToString("N");
        Check(!WindowWakeup.Request(name), "a missing primary instance is not falsely reported as restored");
        using (var wake = new WindowWakeup(name))
        using (var seen = new AutoResetEvent(false))
        {
            Check(WindowWakeup.Request(name), "a second launch can signal while the first window is still constructing");
            wake.Listen(() => seen.Set());
            Check(seen.WaitOne(3000), "a startup-time restore request is delivered once the dispatcher listener attaches");
            var start = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--signal \"" + name + "\"") { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
            using (var child = Process.Start(start))
            { if (!child.WaitForExit(5000)) { child.Kill(); throw new Exception("Restore signal subprocess did not exit."); } Check(child.ExitCode == 0 && seen.WaitOne(3000), "another process reliably wakes the existing instance"); }
        }
        Check(!WindowWakeup.Request(name), "closing the primary instance releases its restore channel");
    }
    static async Task Until(Func<bool> ready, string description)
    {
        var clock = Stopwatch.StartNew();
        while (!ready()) { if (clock.ElapsedMilliseconds > 8000) throw new Exception("Timed out waiting for " + description); await Task.Delay(25); }
    }
    static AppPaths Fixture(string root, string name)
    {
        var paths = new AppPaths(Path.Combine(root, name)); Directory.CreateDirectory(paths.Root); paths.EnsureMarker(); paths.EnsureMind();
        Directory.CreateDirectory(Path.GetDirectoryName(paths.Runtime)); Directory.CreateDirectory(Path.GetDirectoryName(paths.Model));
        File.WriteAllText(paths.Runtime, "test fixture; never executed"); File.WriteAllText(paths.Model, "same host fixture"); return paths;
    }
    static async Task CheckWindow(string root)
    {
        var paths = Fixture(root, "blocking-model");
        using (var host = new BlockingHost(false))
        {
            var window = new ChatWindow(paths, host, false, false);
            using (var wake = new WindowWakeup(@"Local\Po-Window-Test-" + Guid.NewGuid().ToString("N")))
            {
                // Use the same cross-thread dispatcher delivery as the real entry point.
                string name = @"Local\Po-Window-Restore-" + Guid.NewGuid().ToString("N");
                using (var restore = new WindowWakeup(name))
                {
                    restore.Listen(() => window.Dispatcher.BeginInvoke(new Action(window.Reveal)));
                    window.Show();
                    await Until(() => host.Started.IsSet, "background model startup");
                    var view = (PoView)window.Content;
                    Check(window.IsVisible && window.ActualWidth <= PoView.DefaultWidth + 1 && window.ActualHeight <= PoView.DefaultHeight + 6 && window.ResizeMode == System.Windows.ResizeMode.CanResize && view.Bar.IsVisible && !window.ShowInTaskbar && !host.Ready,
                        "the actual chat window renders and dispatches input while synchronous model startup is blocked");
                    window.Hide(); WindowWakeup.Request(name);
                    await Until(() => window.IsVisible, "existing hidden window to reappear");
                    Check(window.IsVisible && !window.ShowInTaskbar && !window.Topmost && host.Calls == 1,
                        "reopening restores WPF visibility without restarting the model or adding a taskbar entry");
                    host.Release.Set(); await Until(() => host.Ready, "model preload completion");
                    Check(window.IsVisible && !view.ReplyExpanded && host.Calls == 1,
                        "preloading completes once and keeps the square UI without a reply");
                    window.Close(); window.Reveal();
                    Check(!window.IsVisible, "a late restore callback cannot resurrect a closed window");
                }
            }
        }
        using (var host = new BlockingHost(true))
        {
            var window = new ChatWindow(Fixture(root, "failed-model"), host, false, false); window.Show();
            var view = (PoView)window.Content;
            await Until(() => view.ReplyExpanded, "visible model startup error");
            Check(window.IsVisible && new System.Windows.Documents.TextRange(view.Transcript.Document.ContentStart, view.Transcript.Document.ContentEnd).Text.Contains("Model startup test failure"),
                "a failed preload produces a visible error beneath the bar instead of silently disappearing");
            window.Close();
        }
        using (var host = new ModelHost(Fixture(root, "stopped-host")))
        using (var stop = new CancellationTokenSource())
        {
            stop.Cancel(); bool cancelled = false;
            try { await host.EnsureReadyAsync(text => { }, stop.Token); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled && !host.Ready, "a cancelled startup never launches the model process");
            host.Dispose(); bool disposed = false;
            try { await host.EnsureReadyAsync(text => { }, CancellationToken.None); }
            catch (ObjectDisposedException) { disposed = true; }
            Check(disposed && !host.Ready, "a disposed model host cannot start a late background process after Po closes");
        }
    }
    sealed class BlockingHost : IModelHost
    {
        readonly bool fail;
        public readonly ManualResetEventSlim Started = new ManualResetEventSlim();
        public readonly ManualResetEventSlim Release = new ManualResetEventSlim();
        public int Calls;
        public bool Ready { get; private set; }
        public BlockingHost(bool fail) { this.fail = fail; }
        public Task EnsureReadyAsync(Action<string> status, CancellationToken cancel)
        {
            Interlocked.Increment(ref Calls); Started.Set();
            if (fail) throw new InvalidOperationException("Model startup test failure");
            Release.Wait(cancel); status("Model ready"); Ready = true; return Task.FromResult(0);
        }
        public Task<string> AskAsync(List<Dictionary<string, string>> messages, CancellationToken cancel) { throw new NotSupportedException(); }
        public Task<string> AskAsync(List<Dictionary<string, string>> messages, Action<string> chunk, CancellationToken cancel) { throw new NotSupportedException(); }
        public void Stop() { Release.Set(); }
        public void Dispose() { Started.Dispose(); Release.Dispose(); }
    }
}
