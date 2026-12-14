using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace UsbCoder
{
    public interface IModelRequestRecovery { Task RestartForRetryAsync(CancellationToken cancel); }
    public sealed class ModelHttpException : InvalidOperationException
    {
        public readonly int StatusCode;
        public ModelHttpException(int status, string text, Exception inner) : base(text, inner) { StatusCode = status; }
    }
    public sealed class CpuProgress
    {
        readonly Func<long> read;
        long previous;
        public CpuProgress(Func<long> read) { this.read = read; try { previous = read(); } catch { } }
        public bool Advanced()
        {
            try { long current = read(); long old = Interlocked.Exchange(ref previous, current); return current - old > TimeSpan.FromMilliseconds(5).Ticks; }
            catch { return false; }
        }
    }
    // A live compute counter can extend a soft deadline, never the hard limit.
    // Empty SSE events and HTTP keep-alives alone are not evidence of progress.
    public sealed class InferenceDeadline : IDisposable
    {
        readonly object sync = new object();
        readonly CancellationTokenSource deadline;
        readonly Func<bool> progressing;
        readonly Action<string> status;
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly Timer timer;
        readonly int first, idle, maximumFirst, maximumIdle, sample;
        long due, lastText, lastProgress = -1000000;
        bool textSeen, disposed, timedOut;
        string message;
        public InferenceDeadline(CancellationTokenSource deadline, int first, int idle, Func<bool> progressing = null, Action<string> status = null, int maximumFirst = 0, int maximumIdle = 0)
        {
            if (first <= 0 || idle <= 0) throw new ArgumentOutOfRangeException("Timeouts must be positive.");
            this.deadline = deadline; this.first = first; this.idle = idle; this.progressing = progressing; this.status = status;
            this.maximumFirst = maximumFirst > 0 ? Math.Max(first, maximumFirst) : (int)Math.Max(first, Math.Min(600000L, first * 5L));
            this.maximumIdle = maximumIdle > 0 ? Math.Max(idle, maximumIdle) : (int)Math.Max(idle, Math.Min(180000L, idle * 4L));
            sample = Math.Max(10, Math.Min(1000, Math.Min(first, idle) / 4));
            due = first; timer = new Timer(Tick, null, Timeout.Infinite, Timeout.Infinite); timer.Change(sample, sample);
        }
        public string Message { get { lock (sync) return message ?? "The model connection was interrupted."; } }
        public void TextReceived()
        {
            lock (sync)
            {
                if (disposed || timedOut) return;
                textSeen = true; lastText = clock.ElapsedMilliseconds; due = lastText + idle;
            }
        }
        void Tick(object state)
        {
            bool expire = false, extended = false;
            lock (sync)
            {
                if (disposed || timedOut || deadline.IsCancellationRequested) return;
                long now = clock.ElapsedMilliseconds;
                if (progressing != null) { try { if (progressing()) lastProgress = now; } catch { } }
                if (now < due) return;
                long hard = textSeen ? lastText + maximumIdle : maximumFirst;
                bool working = now < hard && now - lastProgress <= sample * 3L;
                if (working)
                {
                    int grace = Math.Max(10, Math.Min(30000, (textSeen ? idle : first) / 2));
                    due = Math.Min(hard, now + grace); extended = true;
                }
                else
                {
                    timedOut = true; expire = true;
                    message = textSeen ? "The model paused before completing its reply. Any partial text has been kept." : "The model did not produce an answer before the response deadline.";
                }
            }
            if (extended && status != null) { try { status("Allowing more time for model processing; Stop remains available"); } catch { } }
            if (expire) { try { deadline.Cancel(); } catch (ObjectDisposedException) { } }
        }
        public void Dispose() { lock (sync) { disposed = true; timer.Dispose(); } }
    }
    public static class ModelRequestRecovery
    {
        public static async Task<string> AskAsync(Func<Action<string>, Task<string>> ask, Func<Task> recover, Action<string> chunk, Action<string> status, CancellationToken cancel)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                cancel.ThrowIfCancellationRequested(); bool emitted = false; Exception failure = null;
                try
                {
                    return await ask(delegate(string text) { if (text.Length > 0) emitted = true; if (chunk != null) chunk(text); });
                }
                catch (Exception ex) { failure = ex; }
                cancel.ThrowIfCancellationRequested();
                // The caller supplies only visible output, rebuilding any hidden
                // action buffer per attempt. No tool runs before this call succeeds.
                if (attempt != 0 || emitted || !Transient(failure)) { ExceptionDispatchInfo.Capture(failure).Throw(); throw failure; }
                if (status != null) status("Restarting the model and retrying this request once");
                await recover();
            }
            throw new InvalidOperationException("Model recovery could not complete the request.");
        }
        static bool Transient(Exception error)
        {
            var http = error as ModelHttpException;
            if (http != null) return http.StatusCode == 408 || http.StatusCode == 429 || http.StatusCode >= 500;
            return error is TimeoutException || error is IOException || error is WebException;
        }
    }
}
