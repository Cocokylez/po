using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UsbCoder;

public static class ModelRequestChecks
{
    static int passed;
    static void Check(bool value, string name) { if (!value) throw new Exception("FAILED: " + name); Console.WriteLine("PASS " + name); passed++; }
    public static int Main(string[] args)
    {
        try { Run(args[0]).GetAwaiter().GetResult(); Console.WriteLine("All " + passed + " model request checks passed."); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
    static string Content(string text) { return "data: " + Json.Stringify(new { choices = new[] { new { delta = new { content = text } } } }); }
    static string Finish(string reason) { return "data: " + Json.Stringify(new { choices = new[] { new { delta = new { }, finish_reason = reason } } }); }
    static Task<string> Fail(Exception error) { var result = new TaskCompletionSource<string>(); result.SetException(error); return result.Task; }
    static async Task WaitCancelled(CancellationTokenSource source)
    { var clock = Stopwatch.StartNew(); while (!source.IsCancellationRequested) { if (clock.ElapsedMilliseconds > 4000) throw new Exception("Deadline failed to expire."); await Task.Delay(10); } }
    static async Task Run(string root)
    {
        Directory.CreateDirectory(root);
        using (var stop = new CancellationTokenSource(1000))
        using (var input = new NoEofReader(new[] { Content("Hello"), Finish("stop") }))
            Check(await StreamApi.ReadAsync(input, null, stop.Token) == "Hello", "a finish marker completes the reply without waiting for DONE or a socket close");
        using (var stop = new CancellationTokenSource(1000))
        using (var input = new NoEofReader(new[] { Content("A"), Finish(""), Content("B"), Finish("stop") }))
            Check(await StreamApi.ReadAsync(input, null, stop.Token) == "AB", "an empty finish field does not truncate an active reply");
        using (var stop = new CancellationTokenSource(1000))
        using (var input = new NoEofReader(new[] { Content("code"), Finish("length") }))
            Check((await StreamApi.ReadAsync(input, null, stop.Token)).Contains("Reply limit reached"), "a terminal length marker keeps the continuation notice");
        bool dropped = false;
        try { await StreamApi.ReadAsync(new StringReader(Content("incomplete") + "\n"), null, CancellationToken.None); } catch (IOException) { dropped = true; }
        Check(dropped, "a stream without a finish marker is still rejected as incomplete");
        using (var deadline = new CancellationTokenSource())
        using (var monitor = new InferenceDeadline(deadline, 60, 60, () => true, null, 500, 500))
        {
            await Task.Delay(160); Check(!deadline.IsCancellationRequested, "real compute progress extends the first-response soft deadline");
            monitor.TextReceived(); await Task.Delay(160); Check(!deadline.IsCancellationRequested, "compute progress can extend a slow token gap without losing the partial answer");
        }
        using (var deadline = new CancellationTokenSource())
        using (var monitor = new InferenceDeadline(deadline, 40, 40, () => true, null, 150, 150))
        { await WaitCancelled(deadline); Check(monitor.Message.Contains("did not produce"), "even an active process has a bounded first-response recovery limit"); }
        using (var deadline = new CancellationTokenSource())
        using (var monitor = new InferenceDeadline(deadline, 40, 40, () => true, null, 150, 150))
        { monitor.TextReceived(); await WaitCancelled(deadline); Check(monitor.Message.Contains("partial"), "an active process cannot extend a stalled token gap forever"); }
        using (var deadline = new CancellationTokenSource())
        using (var monitor = new InferenceDeadline(deadline, 50, 50, () => false))
        { await WaitCancelled(deadline); Check(deadline.IsCancellationRequested, "a genuinely idle backend still times out"); }
        using (var deadline = new CancellationTokenSource())
        using (var monitor = new InferenceDeadline(deadline, 1000, 1000, () => true))
        { deadline.Cancel(); Check(deadline.IsCancellationRequested, "Stop takes precedence over deadline extensions"); }
        long cpu = 0; var progress = new CpuProgress(() => cpu); cpu += TimeSpan.FromMilliseconds(100).Ticks;
        Check(progress.Advanced() && !progress.Advanced(), "CPU progress measures new work instead of treating a live process as progress");
        int calls = 0, restarts = 0; var output = new StringBuilder();
        string answer = await ModelRequestRecovery.AskAsync(chunk => { calls++; if (calls == 1) return Fail(new TimeoutException()); chunk("OK"); return Task.FromResult("OK"); }, () => { restarts++; return Task.FromResult(0); }, text => output.Append(text), null, CancellationToken.None);
        Check(answer == "OK" && output.ToString() == "OK" && calls == 2 && restarts == 1, "a no-output failure retries the same model call once");
        calls = 0; restarts = 0; bool failed = false;
        try { await ModelRequestRecovery.AskAsync(chunk => { calls++; return Fail(new TimeoutException()); }, () => { restarts++; return Task.FromResult(0); }, null, null, CancellationToken.None); } catch (TimeoutException) { failed = true; }
        Check(failed && calls == 2 && restarts == 1, "recovery cannot enter an infinite restart loop");
        calls = 0; restarts = 0; output.Clear(); failed = false;
        try { await ModelRequestRecovery.AskAsync(chunk => { calls++; chunk("partial"); return Fail(new IOException()); }, () => { restarts++; return Task.FromResult(0); }, text => output.Append(text), null, CancellationToken.None); } catch (IOException) { failed = true; }
        Check(failed && calls == 1 && restarts == 0 && output.ToString() == "partial", "visible partial replies are retained instead of replayed");
        calls = 0; restarts = 0; failed = false;
        try { await ModelRequestRecovery.AskAsync(chunk => { calls++; return Fail(new ModelHttpException(400, "bad request", null)); }, () => { restarts++; return Task.FromResult(0); }, null, null, CancellationToken.None); } catch (ModelHttpException) { failed = true; }
        Check(failed && calls == 1 && restarts == 0, "invalid requests are not retried as backend stalls");
        using (var cancelled = new CancellationTokenSource())
        {
            cancelled.Cancel(); calls = 0; restarts = 0; bool stopped = false;
            try { await ModelRequestRecovery.AskAsync(chunk => { calls++; return Task.FromResult("wrong"); }, () => { restarts++; return Task.FromResult(0); }, null, null, cancelled.Token); } catch (OperationCanceledException) { stopped = true; }
            Check(stopped && calls == 0 && restarts == 0, "a stopped request cannot trigger recovery or another model call");
        }
        await FileRecovery(root, 1); await FileRecovery(root, 2);
        string question = "make a stack and queues project to build";
        Check(PromptPlan.IsProjectAdvice(question, false), "the reported project-idea request uses the direct coding path");
        Check(!PromptPlan.IsProjectAdvice(question, true) && !PromptPlan.IsProjectAdvice(question + " on USB", false) && !PromptPlan.IsProjectAdvice(question + " like the previous one", false) && !PromptPlan.IsProjectAdvice(question + " in Main.java", false), "attachments, file requests and conversation references keep the full workflow");
        var paths = new AppPaths(Path.Combine(root, "advice")); Directory.CreateDirectory(paths.Root); var mind = new MindStore(paths);
        File.WriteAllText(paths.Prompt, MindStore.DefaultPrompt + "\nCustom preference: use arrays."); mind.Remember("Call me Player", "preference");
        var history = new List<Dictionary<string,string>>(); for (int i = 0; i < 10; i++) { history.Add(ChatText.Message("user", "old coding question")); history.Add(ChatText.Message("assistant", new string('x', 500))); }
        var full = ChatText.Messages(history, question, mind.Prompt(), mind.RuntimeContext(true, "E:\\") + mind.Context(question));
        var lean = PromptPlan.ProjectAdvice(mind, question, true);
        int fullSize = full.Sum(message => message["content"].Length), leanSize = lean.Sum(message => message["content"].Length);
        Check(leanSize < fullSize && lean[0]["content"].Contains("Custom preference: use arrays") && lean[0]["content"].Contains("Player"), "the smaller advice prompt preserves coding instructions, personality and saved preferences");
        Console.WriteLine("Project advice prompt characters: full=" + fullSize + ", direct=" + leanSize);
        var direct = new ScriptedHost(0); var agent = new FileAgent(direct, null, null); output.Clear();
        answer = await agent.AskAsync(lean, question, text => output.Append(text), text => { }, CancellationToken.None, false, false);
        Check(direct.Calls == 1 && answer == "Model answer" && answer == output.ToString() && direct.Messages.Count == lean.Count, "direct project advice still streams an actual answer from the selected model");
    }
    static async Task FileRecovery(string root, int scenario)
    {
        string scope = Path.Combine(root, "usb-" + scenario); Directory.CreateDirectory(scope); var host = new ScriptedHost(scenario); int actions = 0;
        var agent = new FileAgent(host, new UsbFileTools(scope, null), text => actions++); var visible = new StringBuilder();
        string answer = await agent.AskAsync(new List<Dictionary<string,string>> { ChatText.Message("system", "You are Po"), ChatText.Message("user", "create example.txt on USB") }, "create example.txt on USB", text => visible.Append(text), text => { }, CancellationToken.None);
        Check(host.Restarts == 1 && actions == 1 && answer == "Saved" && visible.ToString() == "Saved" && File.ReadAllText(Path.Combine(scope, "example.txt")) == "sample", scenario == 1 ? "a partial hidden action is discarded and retried before executing one file write" : "recovering a later model step does not replay a completed file action");
    }
    sealed class NoEofReader : TextReader
    {
        readonly Queue<string> lines; readonly TaskCompletionSource<string> pending = new TaskCompletionSource<string>();
        public NoEofReader(IEnumerable<string> lines) { this.lines = new Queue<string>(lines); }
        public override Task<string> ReadLineAsync() { return lines.Count > 0 ? Task.FromResult(lines.Dequeue()) : pending.Task; }
    }
    sealed class ScriptedHost : IModelHost, IModelRequestRecovery
    {
        readonly int scenario;
        public int Calls, Restarts; public List<Dictionary<string,string>> Messages;
        public ScriptedHost(int scenario) { this.scenario = scenario; }
        public bool Ready { get { return true; } }
        public Task EnsureReadyAsync(Action<string> status, CancellationToken cancel) { return Task.FromResult(0); }
        public Task RestartForRetryAsync(CancellationToken cancel) { cancel.ThrowIfCancellationRequested(); Restarts++; return Task.FromResult(0); }
        public Task<string> AskAsync(List<Dictionary<string,string>> messages, CancellationToken cancel) { return AskAsync(messages, null, cancel); }
        public Task<string> AskAsync(List<Dictionary<string,string>> messages, Action<string> chunk, CancellationToken cancel)
        {
            Calls++; Messages = new List<Dictionary<string,string>>(messages);
            if (scenario == 0) { chunk("Model answer"); return Task.FromResult("Model answer"); }
            if (scenario == 1 && Calls == 1) { chunk("<po_action>{\"tool\":"); return Fail(new TimeoutException()); }
            if (scenario == 2 && Calls == 2) return Fail(new TimeoutException());
            string answer = Calls <= (scenario == 1 ? 2 : 1) ? "<po_action>{\"tool\":\"write_file\",\"path\":\"example.txt\",\"content\":\"sample\"}</po_action>" : "Saved";
            chunk(answer); return Task.FromResult(answer);
        }
        public void Stop() { } public void Dispose() { }
    }
}
