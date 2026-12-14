using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Threading;
using UsbCoder;

public static class ResponsivenessChecks
{
    static int passed, pulses;
    static void Check(bool value, string name) { if (!value) throw new Exception("FAILED: " + name); Console.WriteLine("PASS " + name); passed++; }
    static async Task Until(Func<bool> ready, string name)
    { var clock = Stopwatch.StartNew(); while (!ready()) { if (clock.ElapsedMilliseconds > 10000) throw new Exception("Timed out: " + name); await Task.Delay(20); } }
    [STAThread]
    public static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var pulse = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) }; pulse.Tick += delegate { pulses++; };
        app.Startup += async delegate
        {
            pulse.Start();
            try { await QueueChecks(); await ClipboardChecks(); await WindowChecks(args[0]); await CloseSaveChecks(args[0]); await HistoryChecks(args[0]); Console.WriteLine("All " + passed + " responsiveness checks passed."); app.Shutdown(0); }
            catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
        };
        return app.Run();
    }
    static async Task QueueChecks()
    {
        int ui = Thread.CurrentThread.ManagedThreadId; var queue = new StorageQueue();
        Check(await queue.Run(() => Thread.CurrentThread.ManagedThreadId) != ui, "storage operations execute away from the WPF dispatcher");
        using (var gate = new ManualResetEventSlim())
        using (var began = new ManualResetEventSlim())
        using (var cancel = new CancellationTokenSource())
        {
            var blocked = queue.Run(delegate { began.Set(); gate.Wait(); }); await Until(() => began.IsSet, "blocked storage job");
            var later = queue.Run(() => 42); bool timedOut = false;
            try { await BackgroundWork.WaitAsync(blocked, CancellationToken.None, 120); } catch (StorageWaitException) { timedOut = true; }
            Check(timedOut && !later.IsCompleted, "a storage timeout does not let another write overtake a stalled write");
            var waiting = BackgroundWork.WaitAsync(blocked, cancel.Token); cancel.Cancel(); bool cancelled = false;
            try { await waiting; } catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled && !blocked.IsCompleted, "Stop can end a storage wait without blocking on the drive");
            gate.Set(); Check(await later == 42 && blocked.IsCompleted, "the ordered storage queue resumes after the original operation finishes");
        }
    }
    static async Task ClipboardChecks()
    {
        using (var gate = new ManualResetEventSlim())
        using (var began = new ManualResetEventSlim())
        using (var clipboard = new ClipboardWorker(text => { began.Set(); gate.Wait(); }))
        {
            var copy = clipboard.CopyAsync("complete answer"); await Until(() => began.IsSet, "blocked clipboard owner");
            int before = pulses; bool timedOut = false;
            try { await BackgroundWork.WaitAsync(copy, CancellationToken.None, 160); } catch (StorageWaitException) { timedOut = true; }
            Check(timedOut && pulses > before + 2, "a blocked clipboard owner cannot stop the UI heartbeat");
            bool rejected = false; try { BackgroundWork.Observe(clipboard.CopyAsync("another answer")); } catch (InvalidOperationException) { rejected = true; }
            Check(rejected, "a stalled clipboard does not accumulate more clipboard threads or requests");
            gate.Set(); await copy;
        }
    }
    static async Task WindowChecks(string root)
    {
        Directory.CreateDirectory(root); var paths = new AppPaths(Path.Combine(root, "po")); Directory.CreateDirectory(paths.Root); paths.EnsureMind();
        MindStore.WriteAtomic(paths.Settings, Json.Stringify(new UserSettings { AutoCopy = true, CodeOnly = false, Remember = false }));
        var queue = new StorageQueue(); var saves = new DeferredSaves(); var host = new TestHost(); string copied = null; int copyThread = 0; ApartmentState copyApartment = ApartmentState.Unknown;
        var gate = new ManualResetEventSlim(); var began = new ManualResetEventSlim();
        var blocked = queue.Run(delegate { began.Set(); gate.Wait(); }); await Until(() => began.IsSet, "initial USB stall");
        int ui = Thread.CurrentThread.ManagedThreadId;
        var window = new ChatWindow(paths, host, true, false, queue, text => { copyThread = Thread.CurrentThread.ManagedThreadId; copyApartment = Thread.CurrentThread.GetApartmentState(); copied = text; }, saves);
        var view = (PoView)window.Content; window.Show(); await Until(() => view.Bar.IsVisible, "bar before USB initialization");
        int before = pulses; await Task.Delay(140);
        Check(window.IsVisible && !window.SessionReady && pulses > before + 2, "Po's first frame and input dispatcher work while USB initialization is stalled");
        view.Input.Text = "hello bro"; var send = window.SendAsync(); await Task.Delay(40); window.CancelCurrentWork(); await Until(() => send.IsCompleted, "Stop during initialization");
        Check(!view.Input.IsReadOnly && view.Input.Text == "hello bro", "Stop during a stalled startup returns control and retains the unsent question");
        gate.Set(); await blocked; await window.Initialization; await Until(() => window.SessionReady, "loaded session"); gate.Dispose(); began.Dispose();
        gate = new ManualResetEventSlim(); began = new ManualResetEventSlim();
        blocked = queue.Run(delegate { began.Set(); gate.Wait(); }); await Until(() => began.IsSet, "question preparation stall");
        view.Input.Text = "hello again"; send = window.SendAsync(); before = pulses; await Task.Delay(140); window.Hide(); window.Reveal();
        Check(window.IsVisible && view.Input.IsReadOnly && pulses > before + 2, "a stalled question preparation does not freeze hide, restore or the UI heartbeat");
        window.CancelCurrentWork(); await Until(() => send.IsCompleted, "Stop during preparation");
        Check(!view.Input.IsReadOnly && view.Input.Text == "hello again" && host.Calls == 0, "cancelling queued preparation keeps the question and does not run inference");
        gate.Set(); await blocked; await queue.Run(() => 0); gate.Dispose(); began.Dispose();
        gate = new ManualResetEventSlim(); began = new ManualResetEventSlim(); Task saveBlock = null;
        host.BeforeReply = delegate { saveBlock = queue.Run(delegate { began.Set(); gate.Wait(); }); };
        host.Answer = "Hey! We can work on your code."; view.Input.Text = "hello po"; copied = null; send = window.SendAsync();
        await Until(() => began.IsSet && copied == host.Answer, "reply and clipboard before stalled saving"); before = pulses; await Task.Delay(140);
        Check(window.IsVisible && view.HasReply && pulses > before + 2 && !send.IsCompleted, "a completed answer is visible and copied while a slow save remains pending");
        Check(host.AskThread != ui && copyThread != ui && copyApartment == ApartmentState.STA, "inference and clipboard ownership run off the UI thread with the correct clipboard apartment");
        window.CancelCurrentWork(); await Until(() => send.IsCompleted, "Stop waiting for save"); gate.Set(); await saveBlock; await queue.Run(() => 0); await saves.FlushAsync();
        string history = await Task.Run(() => File.ReadAllText(Path.Combine(paths.Mind, "sessions", "current.json")));
        Check(history.Contains("hello po") && history.Contains(host.Answer), "a completed reply still commits safely after Stop ends the UI's save wait");
        gate.Dispose(); began.Dispose(); host.BeforeReply = null; host.Answer = new string('z', 60000); host.DelayAfterChunks = 350;
        view.Input.Text = "hello"; copied = null; send = window.SendAsync(); await Until(() => host.Calls >= 2 && host.ChunksFinished, "burst of streamed text");
        view.SetExpanded(true, false); before = pulses; await Task.Delay(150);
        string visible = new TextRange(view.Transcript.Document.ContentStart, view.Transcript.Document.ContentEnd).Text;
        Check(pulses > before + 2 && visible.Length <= ReplyBuffer.PreviewLimit + 200, "a burst of 20000 stream chunks keeps UI rendering bounded and responsive");
        await send; await saves.FlushAsync();
        history = await Task.Run(() => File.ReadAllText(Path.Combine(paths.Mind, "sessions", "current.json")));
        Check(copied == host.Answer && history.Contains(host.Answer), "the complete long answer is copied and saved even when its UI preview is bounded");
        var formatted = new StringBuilder(); for (int i = 0; i < 2000; i++) formatted.Append("```java\nx\n```\n");
        host.Answer = formatted.ToString(); host.DelayAfterChunks = 0; view.Input.Text = "hello po"; copied = null; await window.SendAsync();
        Check(view.Transcript.Document.Blocks.Count <= 70 && copied == host.Answer, "thousands of code fences cannot create an unbounded rich-text layout or truncate the copied answer");
        var stopGate = new ManualResetEventSlim(); host.StopGate = stopGate; window.Close(); await Until(() => host.StopBegan, "background engine stop");
        before = pulses; await Task.Delay(140);
        Check(!window.IsVisible && !stopGate.IsSet && host.StopThread != ui, "closing Po runs a blocked model shutdown off the dispatcher");
        stopGate.Set();
    }
    static async Task CloseSaveChecks(string root)
    {
        var paths = new AppPaths(Path.Combine(root, "close-save")); Directory.CreateDirectory(paths.Root); paths.EnsureMind();
        MindStore.WriteAtomic(paths.Settings, Json.Stringify(new UserSettings { AutoCopy = true, CodeOnly = false, Remember = false }));
        var queue = new StorageQueue(); var host = new TestHost { Answer = "This completed answer must be saved." }; string copied = null;
        using (var gate = new ManualResetEventSlim())
        using (var began = new ManualResetEventSlim())
        {
            host.BeforeReply = delegate { BackgroundWork.Observe(queue.Run(delegate { began.Set(); gate.Wait(); })); };
            var window = new ChatWindow(paths, host, true, false, queue, text => copied = text); window.Show();
            await Until(() => window.SessionReady, "close-save session"); var view = (PoView)window.Content; view.Input.Text = "hello po";
            var send = window.SendAsync(); await Until(() => began.IsSet && copied == host.Answer, "close-save pending commit");
            window.Close(); int before = pulses; await Task.Delay(120);
            Check(window.IsVisible && pulses > before && !gate.IsSet, "Quit waits asynchronously for a pending completed reply while keeping the window responsive");
            gate.Set(); await send; await Until(() => !window.IsVisible, "graceful close after save");
            string saved = await Task.Run(() => File.ReadAllText(Path.Combine(paths.Mind, "sessions", "current.json")));
            Check(saved.Contains(host.Answer), "a completed reply finishes its atomic save before a normal graceful close");
        }
    }
    static async Task HistoryChecks(string root)
    {
        var queue = new StorageQueue();
        var result = await queue.Run(delegate
        {
            var paths = new AppPaths(Path.Combine(root, "large-history")); Directory.CreateDirectory(paths.Root); var mind = new MindStore(paths);
            mind.Remember("Prefer simple Java examples", "preference"); var original = new List<Dictionary<string,string>>();
            for (int i = 0; i < 80; i++) { original.Add(ChatText.Message("user", "question " + i)); original.Add(ChatText.Message("assistant", new string('x', 8000))); }
            var compact = mind.CompactHistory(original); mind.SaveHistory(compact);
            var archived = Json.Parse<List<Dictionary<string,string>>>(File.ReadAllText(Directory.GetFiles(Path.Combine(paths.Mind, "sessions"), "history-*.json")[0]));
            archived.AddRange(compact);
            bool allKept = Json.Stringify(archived) == Json.Stringify(original);
            var reopened = new MindStore(paths); var reloaded = reopened.LoadHistory();
            return new[] { allKept && compact.Count < original.Count && compact[compact.Count - 2]["content"] == "question 79", reloaded.Count == compact.Count && reopened.Context("Java").Contains("Prefer simple Java examples") };
        });
        Check(result[0], "large active chats archive complete old exchanges and preserve every message in order");
        Check(result[1], "the smaller active chat and learned preferences survive restart");
    }
    sealed class TestHost : IModelHost
    {
        public string Answer = "Hello";
        public Action BeforeReply;
        public int Calls, AskThread, DelayAfterChunks, StopThread;
        public volatile bool ChunksFinished, StopBegan;
        public ManualResetEventSlim StopGate;
        public bool Ready { get { return true; } }
        public Task EnsureReadyAsync(Action<string> status, CancellationToken token) { return Task.FromResult(0); }
        public Task<string> AskAsync(List<Dictionary<string,string>> messages, CancellationToken token) { return AskAsync(messages, null, token); }
        public async Task<string> AskAsync(List<Dictionary<string,string>> messages, Action<string> chunk, CancellationToken token)
        {
            ChunksFinished = false; Interlocked.Increment(ref Calls); AskThread = Thread.CurrentThread.ManagedThreadId;
            string answer = Answer; if (BeforeReply != null) BeforeReply();
            for (int i = 0; i < answer.Length; i += 3) { token.ThrowIfCancellationRequested(); if (chunk != null) chunk(answer.Substring(i, Math.Min(3, answer.Length - i))); }
            ChunksFinished = true; if (DelayAfterChunks > 0) await Task.Delay(DelayAfterChunks, token); return answer;
        }
        public void Stop() { StopThread = Thread.CurrentThread.ManagedThreadId; StopBegan = true; var gate = StopGate; if (gate != null) gate.Wait(); }
        public void Dispose() { }
    }
}
