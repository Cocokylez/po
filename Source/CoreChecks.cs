using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UsbCoder;

public static class CoreChecks
{
    static int passed;
    static void Check(bool success, string label) { if (!success) throw new Exception("FAILED: " + label); Console.WriteLine("PASS " + label); passed++; }
    public static int Main(string[] args)
    {
        try { ThreadPool.SetMinThreads(8, 8); Run(args[0]).GetAwaiter().GetResult(); Console.WriteLine("All " + passed + " checks passed."); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    static async Task Run(string root)
    {
        var paths = new AppPaths(Path.Combine(root, "app"));
        Directory.CreateDirectory(paths.Root);
        File.WriteAllText(Path.Combine(paths.Root, "settings.json"), "{\"AutoCopy\":false,\"CodeOnly\":true,\"OnTop\":true}");
        var mind = new MindStore(paths);
        Check(!UserSettings.Load(paths.Settings).AutoCopy && UserSettings.Load(paths.Settings).OnTop, "legacy settings migrate without resetting preferences");
        Check(mind.LearnPreference("I prefer examples using arrays in Java"), "explicit coding preferences are learned");
        Check(!mind.LearnPreference("Here is code: ```java\nI prefer invalid data\n```"), "source code is not mistaken for a user preference");
        mind.Remember("My project is a library system using a circular queue", "project");
        var reopened = new MindStore(paths);
        Check(reopened.Context("Help with my library queue").Contains("circular queue") && reopened.Context("Java").Contains("examples using arrays"), "saved preferences and relevant project notes survive restart");
        var history = new List<Dictionary<string, string>> { ChatText.Message("user", "one"), ChatText.Message("assistant", "answer one") };
        mind.SaveHistory(history);
        history.Add(ChatText.Message("user", "two")); history.Add(ChatText.Message("assistant", "answer two")); mind.SaveHistory(history);
        File.WriteAllText(Path.Combine(paths.Mind, "sessions", "current.json"), "{broken");
        var recovered = new MindStore(paths);
        Check(recovered.LoadHistory().Count == 2 && Directory.GetFiles(Path.Combine(paths.Mind, "sessions"), "*.corrupt-*").Length == 1, "damaged current chat recovers from backup and preserves damaged bytes");
        mind.NewChat(history);
        Check(new MindStore(paths).LoadHistory().Count == 0 && Directory.GetFiles(Path.Combine(paths.Mind, "sessions"), "chat-*.json").Length == 1 && new MindStore(paths).Count == 2, "new chat archives history and keeps learned memory");
        Check(reopened.Forget("circular queue") == 1 && new MindStore(paths).Context("library").IndexOf("circular queue", StringComparison.Ordinal) < 0, "forget removes a saved memory from future context");
        var longHistory = new List<Dictionary<string, string>>();
        for (int i = 0; i < 20; i++) { longHistory.Add(ChatText.Message("user", new string('a', 900))); longHistory.Add(ChatText.Message("assistant", new string('b', 900))); }
        var messages = ChatText.Messages(longHistory, "latest question", "coding instructions", "saved facts");
        Check(messages.Sum(m => m["content"].Length) < 11200 && messages.Last()["content"] == "latest question" && (messages.Count - 3) % 2 == 0, "model context is bounded and preserves whole conversation pairs");
        Check(ChatText.ForClipboard("Intro\n```java\nint x = 1;\n```\nEnd", true) == "int x = 1;", "automatic copy extracts clean code without prose");
        string media = Path.Combine(root, "media"); string app = Path.Combine(media, "USB-Coder"); Directory.CreateDirectory(app);
        string exe = Path.Combine(app, "USB-Coder.exe"); File.WriteAllText(exe, "test app version 1"); File.WriteAllText(Path.Combine(app, "usb-coder.id"), "test-usb");
        var cfg = new HelperConfig { Id = "test-usb", RelativeExe = "USB-Coder\\USB-Coder.exe", Hash = Downloads.Hash(exe) };
        Check(UsbWatcher.ResolveCandidate(media, cfg) == exe, "notification candidate must match the enrolled app and marker");
        File.WriteAllText(exe, "modified app");
        Check(UsbWatcher.ResolveCandidate(media, cfg) == null, "replaced executable cannot launch through an old notification enrollment");
        cfg.RelativeExe = "..\\outside.exe";
        Check(UsbWatcher.ResolveCandidate(media, cfg) == null, "notification paths cannot escape the enrolled volume");
        var chord = new ModifierChord();
        bool first = chord.Feed(0xA2, true); bool second = chord.Feed(0xA4, true); bool release = chord.Feed(0xA4, false); bool last = chord.Feed(0xA2, false);
        Check(!first && !second && release && !last, "bare Ctrl+Alt toggles once when released");
        chord.Feed(0xA2, true); chord.Feed(0xA4, true); chord.Feed(0x41, true); chord.Feed(0x41, false);
        Check(!chord.Feed(0xA4, false) && !chord.Feed(0xA2, false), "Ctrl+Alt shortcuts with another key do not hide the assistant");
        chord.Feed(0xA2, true); chord.Feed(0xA5, true);
        Check(!chord.Feed(0xA5, false) && !chord.Feed(0xA2, false), "AltGr text entry is not intercepted as the hide shortcut");

        string requestBody = ""; var received = new StringBuilder(); var firstChunk = new ManualResetEventSlim();
        await WithServer(async delegate(string uri) {
            using (var api = new ChatApi(uri, "test-key")) {
                string answer = await api.AskAsync(new List<Dictionary<string, string>> { ChatText.Message("user", "hello") }, delegate(string p) { received.Append(p); firstChunk.Set(); }, CancellationToken.None);
                Check(answer == "Hello Java \u2713" && received.ToString() == answer, "streaming replies arrive incrementally and preserve Unicode");
            }
        }, delegate(TcpClient socket) {
            requestBody = ReadRequest(socket.GetStream());
            Header(socket.GetStream());
            Chunk(socket.GetStream(), "data: {\"choices\":[{\"delta\":{\"role\":\"assistant\"},\"finish_reason\":null}]}\n\n");
            int sent = 0;
            foreach (var part in new[] { "Hello ", "Java ", "\u2713" }) {
                Chunk(socket.GetStream(), "data: " + Json.Stringify(new { choices = new[] { new { delta = new { content = part }, finish_reason = (string)null } } }) + "\n\n");
                if (sent++ == 0 && !firstChunk.Wait(1500)) throw new Exception("Streaming was buffered until response completion");
                Thread.Sleep(35);
            }
            Chunk(socket.GetStream(), "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n"); Send(socket.GetStream(), "0\r\n\r\n");
        });
        Check(requestBody.Contains("\"stream\":true") && requestBody.Contains("\"max_tokens\":3072"), "model requests use streaming and allow longer coding answers");
        Check(requestBody.Contains("\"cache_prompt\":true"), "requests enable reuse of unchanged prompt prefixes");

        await WithServer(async delegate(string uri) {
            using (var api = new ChatApi(uri, "test-key")) {
                bool failed = false;
                try { await api.AskAsync(new List<Dictionary<string, string>>(), CancellationToken.None); } catch (IOException) { failed = true; } catch (WebException) { failed = true; }
                Check(failed, "dropped streams are not saved as complete answers");
            }
        }, delegate(TcpClient socket) {
            ReadRequest(socket.GetStream()); Header(socket.GetStream()); Chunk(socket.GetStream(), "data: {\"choices\":[{\"delta\":{\"content\":\"partial\"},\"finish_reason\":null}]}\n\n");
        });

        await WithServer(async delegate(string uri) {
            using (var api = new ChatApi(uri, "test-key")) using (var cancel = new CancellationTokenSource()) {
                var watch = System.Diagnostics.Stopwatch.StartNew(); bool cancelled = false;
                try { await api.AskAsync(new List<Dictionary<string, string>>(), delegate(string part) { cancel.CancelAfter(120); }, cancel.Token); }
                catch (OperationCanceledException) { cancelled = true; }
                Check(cancelled && watch.ElapsedMilliseconds < 1800, "Stop cancels a blocked stream promptly");
            }
        }, delegate(TcpClient socket) {
            ReadRequest(socket.GetStream()); Header(socket.GetStream()); Chunk(socket.GetStream(), "data: {\"choices\":[{\"delta\":{\"content\":\"partial\"},\"finish_reason\":null}]}\n\n"); Thread.Sleep(2000);
        });
        await WithServer(async delegate(string uri) {
            bool timedOut = false;
            try { await StreamApi.AskAsync(new Uri(uri), null, new List<Dictionary<string,string>>(), null, CancellationToken.None, 3072, 150, 150); }
            catch (TimeoutException) { timedOut = true; }
            Check(timedOut, "a model that never produces text times out instead of spinning indefinitely");
        }, delegate(TcpClient socket) { ReadRequest(socket.GetStream()); Header(socket.GetStream()); Thread.Sleep(600); });
        await WithServer(async delegate(string uri) {
            bool timedOut = false; var partial = new StringBuilder();
            try { await StreamApi.AskAsync(new Uri(uri), null, new List<Dictionary<string,string>>(), p=>partial.Append(p), CancellationToken.None, 3072, 2000, 150); }
            catch (TimeoutException) { timedOut = true; }
            Check(timedOut && partial.ToString() == "one", "a stalled reply preserves streamed text and releases the request");
        }, delegate(TcpClient socket) {
            ReadRequest(socket.GetStream()); Header(socket.GetStream()); Chunk(socket.GetStream(), "data: {\"choices\":[{\"delta\":{\"content\":\"one\"},\"finish_reason\":null}]}\n\n"); Thread.Sleep(600);
        });
        await WithServer(async delegate(string uri) {
            string answer = await StreamApi.AskAsync(new Uri(uri), null, new List<Dictionary<string,string>>(), null, CancellationToken.None, 3072, 200, 180);
            Check(answer == "abcd", "active long replies keep streaming beyond the first-token deadline");
        }, delegate(TcpClient socket) {
            ReadRequest(socket.GetStream()); Header(socket.GetStream());
            foreach (string part in new[] {"a","b","c","d"}) {
                Chunk(socket.GetStream(), "data: " + Json.Stringify(new {choices = new[] {new {delta = new {content = part}, finish_reason = (string)null}}}) + "\n\n"); Thread.Sleep(80);
            }
            Chunk(socket.GetStream(), "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n"); Send(socket.GetStream(), "0\r\n\r\n");
        });
    }
    static async Task WithServer(Func<string, Task> client, Action<TcpClient> respond)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(delegate { using (var socket = listener.AcceptTcpClient()) respond(socket); });
        try { await client("http://127.0.0.1:" + port + "/"); await server; }
        finally { listener.Stop(); }
    }
    static string ReadRequest(NetworkStream stream)
    {
        var bytes = new List<byte>(); int b;
        while ((b = stream.ReadByte()) >= 0) { bytes.Add((byte)b); int n = bytes.Count; if (n >= 4 && bytes[n-4] == 13 && bytes[n-3] == 10 && bytes[n-2] == 13 && bytes[n-1] == 10) break; }
        string header = Encoding.ASCII.GetString(bytes.ToArray());
        if (header.IndexOf("Expect: 100-continue", StringComparison.OrdinalIgnoreCase) >= 0) Send(stream, "HTTP/1.1 100 Continue\r\n\r\n");
        int size = 0;
        foreach (string line in header.Split(new[] { "\r\n" }, StringSplitOptions.None)) if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) size = int.Parse(line.Substring(15).Trim());
        byte[] body = new byte[size]; int read = 0;
        while (read < size) { int count = stream.Read(body, read, size-read); if (count == 0) throw new IOException("Request ended early"); read += count; }
        return Encoding.UTF8.GetString(body);
    }
    static void Send(NetworkStream stream, string text) { byte[] bytes = Encoding.UTF8.GetBytes(text); stream.Write(bytes, 0, bytes.Length); stream.Flush(); }
    static void Header(NetworkStream stream) { Send(stream, "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n"); }
    static void Chunk(NetworkStream stream, string text) { Send(stream, Encoding.UTF8.GetByteCount(text).ToString("X") + "\r\n" + text + "\r\n"); }
}
