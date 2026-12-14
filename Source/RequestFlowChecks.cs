using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Threading;
using UsbCoder;

public static class RequestFlowChecks
{
    static int passed, pulses;
    static void Check(bool value, string name) { if (!value) throw new Exception("FAILED: " + name); Console.WriteLine("PASS " + name); passed++; }
    static async Task Until(Func<bool> ready, string name)
    { var clock = Stopwatch.StartNew(); while (!ready()) { if (clock.ElapsedMilliseconds > 10000) throw new Exception("Timed out: " + name); await Task.Delay(15); } }
    [STAThread]
    public static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var pulse = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) }; pulse.Tick += delegate { pulses++; };
        app.Startup += async delegate
        {
            pulse.Start();
            try { await LiveChat(args[0]); await SaveOrder(args[0]); await ContextChecks(); Console.WriteLine("All " + passed + " request-flow checks passed."); app.Shutdown(0); }
            catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
        };
        return app.Run();
    }
    static string Visible(PoView view) { return new TextRange(view.Transcript.Document.ContentStart, view.Transcript.Document.ContentEnd).Text; }
    static async Task LiveChat(string root)
    {
        var paths = new AppPaths(Path.Combine(root, "live")); Directory.CreateDirectory(paths.Root); paths.EnsureMind();
        new MindStore(paths).SaveHistory(new List<Dictionary<string,string>> { ChatText.Message("user", "hi"), ChatText.Message("assistant", "OLD GREETING") });
        MindStore.WriteAtomic(paths.Settings, Json.Stringify(new UserSettings { CodeOnly = false }));
        using (var stalled = new ManualResetEventSlim())
        using (var began = new ManualResetEventSlim())
        using (var host = new WireHost())
        {
            var saves = new DeferredSaves((file, text) => { began.Set(); stalled.Wait(); MindStore.WriteAtomic(file, text); });
            string copied = null;
            var window = new ChatWindow(paths, host, true, false, null, text => copied = text, saves); var view = (PoView)window.Content;
            window.Show(); await Until(() => window.SessionReady, "session ready");
            File.Move(paths.Prompt, paths.Prompt + ".test-cache");
            File.Move(Path.Combine(paths.Mind, "profile.md"), Path.Combine(paths.Mind, "profile.test-cache"));
            File.Move(Path.Combine(paths.Mind, "notes.md"), Path.Combine(paths.Mind, "notes.test-cache"));
            view.Input.Text = "make a project using stack and queues"; var clock = Stopwatch.StartNew(); var send = window.SendAsync();
            await Until(() => began.IsSet, "physical USB writer blocked"); await Until(() => send.IsCompleted, "first reply during stalled save"); await send;
            Check(clock.ElapsedMilliseconds < 3000 && host.Requests.Count == 1 && copied == "WIRE ANSWER 1" && !view.Input.IsReadOnly && saves.Pending, "the exact reported prompt completes and copies while physical USB saving is blocked");
            Check(!Visible(view).Contains("OLD GREETING") && !Visible(view).Contains("too long") && view.Input.Text.Length == 0, "a new answer replaces the stale greeting without adding storage-timeout errors");
            Check(!host.Requests[0].Contains("<po_action>") && PromptPlan.IsProjectAdvice("make a project using stack and queues", false), "ordinary stack-and-queue advice reaches the model without file-tool protocol");
            view.Input.Text = "/remember I prefer arrays for Java examples"; await window.SendAsync();
            string complex = "Build a Java stack and circular queue with linear and binary search. Include overflow, underflow, invalid input, wrap-around, runnable code and explanations.\n" + string.Join("\n", Enumerable.Range(0, 400).Select(i => "Requirement " + i + ": keep every record ID unique; test all operations.")) + "\nFINAL REQUIREMENT: do not omit binary search.";
            view.Input.Text = complex; Check(view.Input.Text == complex, "the compact input accepts a problem larger than the old 5000-character limit");
            await window.SendAsync();
            var large = Json.Parse<Dictionary<string,object>>(host.Requests[1]);
            var messages = (ArrayList)large["messages"]; var last = (Dictionary<string,object>)messages[messages.Count - 1];
            Check((string)last["content"] == complex && copied == "WIRE ANSWER 2" && !view.Input.IsReadOnly && saves.Pending, "a complex pasted problem reaches the HTTP model request intact during the same USB stall");
            view.Input.Text = "explain the previous answer using my preferred structure"; await window.SendAsync();
            Check(host.Requests[2].Contains("WIRE ANSWER 2") && host.Requests[2].Contains("I prefer arrays for Java examples"), "the next prompt sees committed chat and newly learned preferences immediately from RAM");
            Check(!host.Requests[2].Contains("<po_action>"), "conversation follow-ups keep history without enabling unrelated file operations");
            host.Fail = true; view.Input.Text = "explain an empty queue"; await window.SendAsync(); await window.SendAsync();
            bool dispatched = false; BackgroundWork.Observe(window.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => dispatched = true)).Task); await Until(() => dispatched, "dispatcher after error");
            Check(view.Transcript.Document.Blocks.Count(b => b is Paragraph && new TextRange(b.ContentStart,b.ContentEnd).Text.Contains("HTTP 400")) == 1 && !Visible(view).Contains("WIRE ANSWER"), "repeated failed requests show one current error and keep the dispatcher responsive");
            host.Fail = false; host.WaitForCancel = true; view.Input.Text = "please explain push"; send = window.SendAsync();
            await Until(() => host.Requests.Count == 6, "cancellable wire request"); window.CancelCurrentWork(); await Until(() => send.IsCompleted, "Stop"); await send;
            Check(!view.Input.IsReadOnly && view.Input.Text == "please explain push" && host.Requests.Count == 6, "Stop releases an in-flight network request and keeps the unsent input without a replay");
            window.Close(); dispatched = false; BackgroundWork.Observe(window.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => dispatched = true)).Task); await Until(() => dispatched, "dispatcher while closing");
            Check(window.IsVisible && saves.Pending, "Quit waits for pending USB saves without hanging Windows");
            stalled.Set(); await saves.FlushAsync(); await Until(() => !window.IsVisible, "close after durable save");
            var reopened = new MindStore(paths); var history = reopened.LoadHistory();
            Check(history.Count == 8 && history[history.Count - 1]["content"] == "WIRE ANSWER 3" && reopened.Context("Java").Contains("I prefer arrays"), "all completed exchanges and learned preferences survive flush and restart; failures are excluded");
            Check(Directory.GetFiles(paths.Outputs, "reply-*.md").Length == 3, "each completed answer is also saved as a separate recoverable reply");
        }
        Check(!PromptPlan.RequiresFileTools("write a Java program using stacks and queues", false) && PromptPlan.RequiresFileTools("save Main.java on my USB", false) && PromptPlan.RequiresFileTools("explain this", true), "file access stays available for explicit USB requests and attachments");
    }
    static async Task SaveOrder(string root)
    {
        var order = new List<string>(); int failures = 0;
        using (var gate = new ManualResetEventSlim())
        using (var began = new ManualResetEventSlim())
        {
            var saves = new DeferredSaves((file,text) => { if (file == "block") { began.Set(); gate.Wait(); } if (file == "archive" && Interlocked.Increment(ref failures) == 1) throw new IOException("temporary unplug"); lock(order) order.Add(file + "=" + text); });
            saves.Create("block", "start"); await Until(() => began.IsSet, "ordered writer");
            saves.Snapshot("current", "old"); saves.Create("archive", "all old messages"); saves.Snapshot("current", "compacted"); saves.Snapshot("settings", "one"); saves.Snapshot("settings", "latest");
            gate.Set(); await saves.FlushAsync();
            Check(order.SequenceEqual(new[] { "block=start", "archive=all old messages", "current=compacted", "settings=latest" }), "coalescing preserves archive-before-current order and keeps the newest snapshots");
            Check(failures == 2 && saves.Error == null && !saves.Pending, "a transient write failure retries without dropping saved chat or blocking inference");
        }
    }
    static async Task ContextChecks()
    {
        Check(ContextPlan.Required(1000) == 8192 && ContextPlan.Required(7000) == 16384 && ContextPlan.Required(16000) == 32768, "large prompts select a bigger context with the same 3072-token answer budget");
        bool rejected = false; try { ContextPlan.Required(32000); } catch (ArgumentException ex) { rejected = ex.Message.Contains("input has been kept"); }
        Check(rejected, "oversized requests get a specific limit instead of silent truncation or a generic backend failure");
        using (var host = new WireHost())
        using (var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = host.BaseUri })
        {
            int count = await ContextPlan.CountAsync(client, new List<Dictionary<string,string>> { ChatText.Message("user", "Unicode: 你好 🙂") }, CancellationToken.None);
            Check(count == 7200 && host.RequestPaths.SequenceEqual(new[] { "/apply-template", "/tokenize" }), "large-request preflight uses the active model's chat template and tokenizer over HTTP");
        }
    }
    sealed class WireHost : IModelHost
    {
        readonly TcpListener server; readonly ChatApi api; readonly CancellationTokenSource stopped = new CancellationTokenSource();
        public readonly List<string> Requests = new List<string>(), RequestPaths = new List<string>();
        public Uri BaseUri; public volatile bool Fail, WaitForCancel;
        public WireHost()
        { server = new TcpListener(IPAddress.Loopback, 0); server.Start(); BaseUri = new Uri("http://127.0.0.1:" + ((IPEndPoint)server.LocalEndpoint).Port + "/"); api = new ChatApi(BaseUri.ToString(), null); BackgroundWork.Observe(Task.Run((Func<Task>)Serve)); }
        async Task Serve()
        {
            while (!stopped.IsCancellationRequested)
            {
                TcpClient socket; try { socket = await server.AcceptTcpClientAsync(); } catch { return; }
                BackgroundWork.Observe(Task.Run(async delegate
                {
                    using (socket)
                    {
                        try
                        {
                            var stream = socket.GetStream(); var bytes = new List<byte>(); int b;
                            while ((b = stream.ReadByte()) >= 0) { bytes.Add((byte)b); if (bytes.Count >= 4 && bytes[bytes.Count-4] == 13 && bytes[bytes.Count-3] == 10 && bytes[bytes.Count-2] == 13 && bytes[bytes.Count-1] == 10) break; }
                            string header = Encoding.ASCII.GetString(bytes.ToArray()), path = header.Split(' ')[1]; int size = 0;
                            if (header.IndexOf("Expect: 100-continue", StringComparison.OrdinalIgnoreCase) >= 0) Send(stream, "HTTP/1.1 100 Continue\r\n\r\n");
                            foreach (string line in header.Split(new[] { "\r\n" }, StringSplitOptions.None)) if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) size = int.Parse(line.Substring(15).Trim());
                            byte[] body = new byte[size]; int n = 0; while (n < size) { int read = stream.Read(body,n,size-n); if (read == 0) return; n += read; }
                            lock(RequestPaths) RequestPaths.Add(path);
                            if (path == "/apply-template" || path == "/tokenize")
                            { string json = path == "/apply-template" ? Json.Stringify(new { prompt = "test model template" }) : Json.Stringify(new { tokens = Enumerable.Repeat(12,7200).ToArray() }); Send(stream,"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " + Encoding.UTF8.GetByteCount(json) + "\r\nConnection: close\r\n\r\n" + json); return; }
                            int index; lock(Requests) { Requests.Add(Encoding.UTF8.GetString(body)); index = Requests.Count; }
                            if (WaitForCancel) { await Task.Delay(2000, stopped.Token); return; }
                            if (Fail) { Send(stream, "HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"); return; }
                            string sse = "data: " + Json.Stringify(new { choices = new[] { new { delta = new { content = "WIRE ANSWER " + index }, finish_reason = "stop" } } }) + "\n\n";
                            Send(stream,"HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nContent-Length: " + Encoding.UTF8.GetByteCount(sse) + "\r\nConnection: close\r\n\r\n" + sse);
                        }
                        catch (IOException) { } catch (OperationCanceledException) { }
                    }
                }));
            }
        }
        static void Send(NetworkStream stream,string text) { byte[] bytes=Encoding.UTF8.GetBytes(text); stream.Write(bytes,0,bytes.Length); stream.Flush(); }
        public bool Ready { get { return true; } }
        public Task EnsureReadyAsync(Action<string> status, CancellationToken cancel) { return Task.FromResult(0); }
        public Task<string> AskAsync(List<Dictionary<string,string>> messages,CancellationToken cancel) { return api.AskAsync(messages,cancel); }
        public Task<string> AskAsync(List<Dictionary<string,string>> messages,Action<string> chunk,CancellationToken cancel) { return api.AskAsync(messages,chunk,cancel); }
        public void Stop() { } public void Dispose() { stopped.Cancel(); server.Stop(); api.Dispose(); stopped.Dispose(); }
    }
}
