using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace UsbCoder
{
    // Disk latency must never own the live conversation queue. Payloads are
    // immutable strings, captured before the worker is scheduled. Snapshots
    // coalesce at the tail so an archive always precedes its replacement chat.
    public sealed class DeferredSaves
    {
        sealed class Job { public string File, Text; public bool Append; }
        readonly object sync = new object();
        readonly LinkedList<Job> queue = new LinkedList<Job>();
        readonly Dictionary<string, LinkedListNode<Job>> snapshots = new Dictionary<string, LinkedListNode<Job>>(StringComparer.OrdinalIgnoreCase);
        readonly Action<string, string> write, append;
        TaskCompletionSource<bool> idle;
        bool running;
        string error;
        DateTime pendingSince;
        public DeferredSaves(Action<string, string> write = null, Action<string, string> append = null)
        {
            this.write = write ?? MindStore.WriteAtomic;
            this.append = append ?? ((file, text) => File.AppendAllText(file, text, new UTF8Encoding(false)));
        }
        public bool Pending { get { lock (sync) return running; } }
        public string Error { get { lock (sync) return error; } }
        public bool Delayed { get { lock (sync) return running && (error != null || DateTime.UtcNow - pendingSince > TimeSpan.FromSeconds(5)); } }
        public Task FlushAsync() { lock (sync) return running ? (Task)idle.Task : Task.FromResult(0); }
        public void Snapshot(string file, string text) { Enqueue(file, text, false, true); }
        public void Create(string file, string text) { Enqueue(file, text, false, false); }
        public void Append(string file, string text) { Enqueue(file, text, true, false); }
        void Enqueue(string file, string text, bool isAppend, bool coalesce)
        {
            lock (sync)
            {
                LinkedListNode<Job> old;
                if (coalesce && snapshots.TryGetValue(file, out old)) { queue.Remove(old); snapshots.Remove(file); }
                var node = queue.AddLast(new Job { File = file, Text = text, Append = isAppend });
                if (coalesce) snapshots[file] = node;
                if (!running)
                {
                    running = true; pendingSince = DateTime.UtcNow; idle = new TaskCompletionSource<bool>();
                    BackgroundWork.Observe(Task.Run((Func<Task>)DrainAsync));
                }
            }
        }
        async Task DrainAsync()
        {
            while (true)
            {
                Job job;
                lock (sync)
                {
                    if (queue.Count == 0) { running = false; error = null; idle.TrySetResult(true); return; }
                    var node = queue.First; job = node.Value; queue.RemoveFirst();
                    LinkedListNode<Job> pending;
                    if (snapshots.TryGetValue(job.File, out pending) && pending == node) snapshots.Remove(job.File);
                }
                int failures = 0;
                while (true)
                {
                    try { if (job.Append) append(job.File, job.Text); else write(job.File, job.Text); lock (sync) error = null; break; }
                    catch (Exception ex)
                    {
                        lock (sync) error = ex.Message;
                        failures++;
                    }
                    await Task.Delay(Math.Min(10000, 500 * Math.Min(failures, 20)));
                }
            }
        }
    }
}
