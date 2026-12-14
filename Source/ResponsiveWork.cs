using System;
using System.Collections.Concurrent;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace UsbCoder
{
    // A small ordered worker queue. The live AppSession uses its own queue for
    // RAM-only state changes; disk IO belongs to an independent DeferredSaves.
    // Never enqueue physical USB operations onto the live conversation queue.
    public sealed class StorageQueue
    {
        readonly object sync = new object();
        Task tail = Task.FromResult(0);
        int pending;
        public Task<T> Run<T>(Func<T> action, CancellationToken cancel = default(CancellationToken))
        {
            lock (sync)
            {
                if (pending >= 64) throw new InvalidOperationException("The USB is still busy. Wait for the pending work before trying again.");
                pending++;
                var result = tail.ContinueWith(delegate
                {
                    try { cancel.ThrowIfCancellationRequested(); return action(); }
                    finally { lock (sync) pending--; }
                }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                tail = result.ContinueWith(t => { if (t.IsFaulted) { var ignored = t.Exception; } }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                return result;
            }
        }
        public Task Run(Action action, CancellationToken cancel = default(CancellationToken))
        { return Run(delegate { action(); return 0; }, cancel); }
    }
    public sealed class StorageWaitException : TimeoutException
    { public StorageWaitException() : base("The USB is taking too long to respond. Po is still usable. Pending writes stay in order; wait for the drive before retrying.") { } }
    public static class BackgroundWork
    {
        public static async Task<T> WaitAsync<T>(Task<T> task, CancellationToken cancel, int milliseconds = 15000)
        {
            using (var delay = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                var timer = Task.Delay(milliseconds, delay.Token);
                if (await Task.WhenAny(task, timer) != task)
                { cancel.ThrowIfCancellationRequested(); throw new StorageWaitException(); }
                delay.Cancel(); cancel.ThrowIfCancellationRequested(); return await task;
            }
        }
        public static async Task WaitAsync(Task task, CancellationToken cancel, int milliseconds = 15000)
        {
            using (var delay = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                var timer = Task.Delay(milliseconds, delay.Token);
                if (await Task.WhenAny(task, timer) != task)
                { cancel.ThrowIfCancellationRequested(); throw new StorageWaitException(); }
                delay.Cancel(); cancel.ThrowIfCancellationRequested(); await task;
            }
        }
        public static void Observe(Task task)
        { task.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted); }
        public static void Cancel(CancellationTokenSource source)
        {
            if (source == null) return;
            Observe(Task.Run(delegate { try { source.Cancel(); } catch (ObjectDisposedException) { } }));
        }
        public static void Finish(CancellationTokenSource source)
        {
            Observe(Task.Run(delegate { try { source.Cancel(); } catch (ObjectDisposedException) { } finally { source.Dispose(); } }));
        }
    }
    // The worker appends tokens without posting one dispatcher action per token.
    // The UI samples a bounded preview; the complete answer remains available.
    public sealed class ReplyBuffer
    {
        readonly object sync = new object();
        readonly StringBuilder text = new StringBuilder();
        int version;
        public const int PreviewLimit = 16000;
        public void Append(string part) { lock (sync) { text.Append(part); version++; } }
        public bool HasText { get { lock (sync) return text.Length > 0; } }
        public string FullText { get { lock (sync) return text.ToString(); } }
        public bool Preview(ref int previousVersion, out string preview)
        {
            lock (sync)
            {
                preview = null; if (previousVersion == version) return false;
                previousVersion = version; preview = text.ToString(0, Math.Min(PreviewLimit, text.Length));
                if (text.Length > PreviewLimit) preview += "\n\u2026 Full reply is available with Copy reply.";
                return true;
            }
        }
        public static string Clip(string answer)
        { return answer.Length <= PreviewLimit ? answer : answer.Substring(0, PreviewLimit) + "\n\u2026 Full reply is available with Copy reply."; }
    }
    // Clipboard calls can wait on another application. Keep those calls on a
    // separate STA worker, with one outstanding request and a bounded UI wait.
    public sealed class ClipboardWorker : IDisposable
    {
        readonly BlockingCollection<Action> jobs = new BlockingCollection<Action>(1);
        readonly Action<string> sink;
        readonly Thread thread;
        int busy, disposed;
        public ClipboardWorker(Action<string> sink)
        {
            this.sink = sink;
            thread = new Thread(delegate() { foreach (var job in jobs.GetConsumingEnumerable()) job(); });
            thread.IsBackground = true; thread.Name = "Po clipboard"; thread.SetApartmentState(ApartmentState.STA); thread.Start();
        }
        public Task CopyAsync(string text)
        {
            if (Volatile.Read(ref disposed) != 0 || Interlocked.CompareExchange(ref busy, 1, 0) != 0)
                throw new InvalidOperationException("Clipboard is busy. Use + > Copy reply to try again.");
            var result = new TaskCompletionSource<bool>();
            try
            {
                jobs.Add(delegate
                {
                    try { sink(text); result.TrySetResult(true); }
                    catch (Exception ex) { result.TrySetException(ex); }
                    finally { Volatile.Write(ref busy, 0); }
                });
            }
            catch { Volatile.Write(ref busy, 0); throw; }
            BackgroundWork.Observe(result.Task); return result.Task;
        }
        public void Dispose() { if (Interlocked.Exchange(ref disposed, 1) == 0) jobs.CompleteAdding(); }
    }
    public sealed class WorkerProgress : IProgress<string>
    {
        readonly Action<string> report;
        public WorkerProgress(Action<string> report) { this.report = report; }
        public void Report(string text) { report(text); }
    }
}
