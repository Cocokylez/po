using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace UsbCoder
{
    public static class PromptPlan
    {
        public static bool IsProjectAdvice(string question, bool hasAttachment)
        {
            if (hasAttachment || question.Length > 700) return false;
            if (Regex.IsMatch(question, @"\b(usb|file|files|folder|directory|save|read|open|edit|existing|above|previous|continue|earlier|same|this|that|discussed|mentioned|our|my|last|before|again)\b|[\\/]|\.[a-z]{1,5}\b", RegexOptions.IgnoreCase)) return false;
            return Regex.IsMatch(question, @"\b(project|exercise|problem|practice|idea)\b", RegexOptions.IgnoreCase) &&
                Regex.IsMatch(question, @"\b(to build|to make|to practice|for practice|idea|suggest|give me|make|build|create)\b", RegexOptions.IgnoreCase);
        }
        public static List<Dictionary<string, string>> ProjectAdvice(MindStore mind, string question, bool useMemory)
        {
            string system = mind.Prompt() + "\nThis is a standalone programming advice request. Follow it fully: describe a project challenge when requested, and provide complete code when code is requested. This reply has no file tools; do not claim to have changed files.";
            if (useMemory) system += "\n" + mind.GreetingContext();
            return new List<Dictionary<string, string>> { ChatText.Message("system", system), ChatText.Message("user", question) };
        }
        public static bool RequiresFileTools(string question, bool hasAttachment)
        {
            return hasAttachment || Regex.IsMatch(question, @"\b(usb|files?|folders?|directories|directory|repository|repo|workspace)\b|\bsave (?:it|this|that)\b|[A-Za-z]:[\\/]|\b[\w-]+\.(?:java|py|js|ts|cs|cpp|html|css|json|md|txt)\b", RegexOptions.IgnoreCase);
        }
        public static bool IsGreeting(string question, bool hasAttachment)
        {
            return !hasAttachment && question.Length <= 45 && Regex.IsMatch(question.Trim(), @"^(?:hi|hello|hey|hiya|yo|good morning|good afternoon|good evening)(?:\s+(?:po|bro|there|again|everyone))?[!?.\s]*$", RegexOptions.IgnoreCase);
        }
        public static bool IsQuickChat(string question, bool hasAttachment)
        {
            return IsGreeting(question, hasAttachment) || (!hasAttachment && question.Length < 90 && Regex.IsMatch(question.Trim(), @"^(?:how are you(?: doing)?|what(?:'s| is) up|how(?:'s| is) it going|thanks(?: po| bro| a lot)?|thank you(?: po)?|good night(?: po)?|what(?:'s| is) your name|who are you|talk to me|can we chat)[!?.\s]*$", RegexOptions.IgnoreCase));
        }
        public static List<Dictionary<string, string>> Greeting(MindStore mind, string question, bool useMemory)
        {
            string system = "You are Po, a warm, relaxed companion. Respond naturally and briefly to the user's greeting or small talk. Use your saved conversational style; avoid generic AI disclaimers. Do not add code or file actions to small talk. You run offline with no internet.";
            if (useMemory) system += "\n" + mind.GreetingContext();
            return new List<Dictionary<string, string>> { ChatText.Message("system", system), ChatText.Message("user", question) };
        }
    }
    public sealed class StartupLatch
    {
        readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
        public async Task EnsureAsync(Func<bool> ready, Func<Task> start, CancellationToken cancel)
        {
            await gate.WaitAsync(cancel);
            try { cancel.ThrowIfCancellationRequested(); if (!ready()) await start(); }
            finally { gate.Release(); }
        }
        public static async Task WaitAsync(Task pending, CancellationToken cancel)
        {
            var stopped = new TaskCompletionSource<bool>();
            using (cancel.Register(delegate { stopped.TrySetResult(true); }))
            { if (await Task.WhenAny(pending, stopped.Task) != pending) cancel.ThrowIfCancellationRequested(); cancel.ThrowIfCancellationRequested(); await pending; }
        }
    }
    public sealed class ReflectionBatch { public string Question, Answer, Reaction = ""; }
    public sealed class IdleReflectionQueue
    {
        readonly List<ReflectionBatch> pending = new List<ReflectionBatch>();
        DateTime due;
        // Reflection shares the engine slot and evicts the cached chat, so wait until the user is clearly idle.
        public const int IdleSeconds = 180;
        public void Schedule(string question, string answer, DateTime now)
        { pending.Add(new ReflectionBatch { Question = question, Answer = answer }); while (pending.Count > 3) pending.RemoveAt(0); due = now.AddSeconds(IdleSeconds); }
        public void Touch(DateTime now) { if (pending.Count > 0) due = now.AddSeconds(IdleSeconds); }
        public void Clear() { pending.Clear(); }
        // Attach the user's reaction ("liked: \"thanks po\"") to the latest pending exchange.
        public void React(string label, string words)
        {
            if (pending.Count == 0 || string.IsNullOrWhiteSpace(words)) return;
            string text = words.Trim(); if (text.Length > 300) text = text.Substring(0, 300);
            pending[pending.Count - 1].Reaction = label + ": \"" + text + "\"";
        }
        public bool TryTake(DateTime now, bool busy, out ReflectionBatch batch)
        {
            batch = null; if (busy || pending.Count == 0 || now < due) return false;
            batch = new ReflectionBatch { Question = string.Join("\n\n", pending.Select(p => p.Question)), Answer = string.Join("\n\n", pending.Select(p => p.Answer)),
                Reaction = string.Join("\n", pending.Where(p => !string.IsNullOrEmpty(p.Reaction)).Select(p => p.Reaction)) };
            pending.Clear(); return true;
        }
    }
    public static class EnginePerformance
    {
        [StructLayout(LayoutKind.Sequential)]
        sealed class MemoryStatus
        {
            public uint Length = (uint)Marshal.SizeOf(typeof(MemoryStatus));
            public uint Load;
            public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
        }
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatus status);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetLogicalProcessorInformationEx(int relationship, IntPtr buffer, ref uint length);
        public static int PhysicalCores()
        {
            try
            {
                uint length = 0; GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref length);
                if (length == 0 || length > 1048576) return Math.Max(1, Environment.ProcessorCount / 2);
                IntPtr buffer = Marshal.AllocHGlobal((int)length);
                try
                {
                    if (!GetLogicalProcessorInformationEx(0, buffer, ref length)) return Math.Max(1, Environment.ProcessorCount / 2);
                    int count = 0, offset = 0;
                    while (offset + 8 <= length)
                    { int size = Marshal.ReadInt32(buffer, offset + 4); if (size < 8 || offset + size > length) break; if (Marshal.ReadInt32(buffer, offset) == 0) count++; offset += size; }
                    return Math.Max(1, Math.Min(Environment.ProcessorCount, count));
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            catch { return Math.Max(1, Environment.ProcessorCount / 2); }
        }
        public static ulong AvailableMemory()
        { try { var status = new MemoryStatus(); return GlobalMemoryStatusEx(status) ? status.AvailablePhysical : 0; } catch { return 0; } }
        public static ulong TotalMemory()
        { try { var status = new MemoryStatus(); return GlobalMemoryStatusEx(status) ? status.TotalPhysical : 0; } catch { return 0; } }
        public static string LoadMode(long modelBytes, ulong availableBytes)
        { return modelBytes > 0 && availableBytes > (ulong)modelBytes * 2UL + 2147483648UL ? "none" : "mmap"; }
        public static string Options(long modelBytes, ulong availableBytes, int logical, int physical)
        {
            int generation = Math.Max(1, Math.Min(logical, physical)); int batch = generation; // hyperthreads slow llama.cpp batches on laptop CPUs
            // No fixed layer count: the engine puts as much of the model on a graphics card as its memory
            // holds (its --fit default) and keeps the rest in RAM, so a big model never overfills a card.
            return "--load-mode " + LoadMode(modelBytes, availableBytes) + " -c 8192 -t " + generation + " -tb " + batch;
        }
    }
    // What this PC offers for running a model, read in milliseconds without admin rights:
    // its total RAM and the graphics card with the most memory of its own.
    // Where the engine runs. Its folder holds the processor code; each graphics card family's code sits in
    // a subfolder that the engine loads only when started from it. NVIDIA cards try CUDA 13, then CUDA 12
    // (older cards and drivers), then Vulkan; AMD and Intel Arc cards use Vulkan. Built-in graphics stay
    // off: they share the PC's memory and ran slower than the processor in Po's tests.
    public sealed class GraphicsChoice
    {
        public string Folder, Device, Describe;
        public static GraphicsChoice Processor(AppPaths paths) { return new GraphicsChoice { Folder = paths.Engine, Device = "--device none", Describe = "processor only" }; }
        public static string[] Families(PcHardware pc)
        {
            if (pc == null || !pc.DedicatedGpu) return new string[0];
            return pc.Gpu.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0 ? new[] { "cuda_v13", "cuda_v12", "vulkan" } : new[] { "vulkan" };
        }
        public sealed class Card { public string Id, Name; public long MiB; }
        // Reads the engine's --list-devices lines, such as "  Vulkan0: NVIDIA GeForce RTX 3060 (12288 MiB, 11520 MiB free)".
        public static List<Card> Cards(string listing)
        {
            var cards = new List<Card>();
            foreach (Match m in Regex.Matches(listing ?? "", @"^\s*([A-Za-z]+[0-9]+):\s*(.+?)\s*\(([0-9]+) MiB", RegexOptions.Multiline))
                cards.Add(new Card { Id = m.Groups[1].Value, Name = m.Groups[2].Value, MiB = long.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) });
            return cards;
        }
        static string Plain(string name) { return Regex.Replace((name ?? "").ToLowerInvariant().Replace("(r)", "").Replace("(tm)", ""), "[^a-z0-9]", ""); }
        // The device argument for a family: "" uses every card CUDA found (it lists NVIDIA cards only).
        // Vulkan also lists built-in graphics, so Po names the card that matches Windows' name for the PC's
        // graphics card. null means this family found no card to use.
        public static string DeviceFor(string family, List<Card> cards, string gpu)
        {
            if (cards.Count == 0) return null;
            if (!family.StartsWith("vulkan", StringComparison.OrdinalIgnoreCase)) return "";
            string want = Plain(gpu);
            var card = cards.FirstOrDefault(c => { string have = Plain(c.Name); return want.Length > 0 && have.Length > 0 && (have.Contains(want) || want.Contains(have)); });
            return card == null ? null : "--device " + card.Id;
        }
        public static async Task<GraphicsChoice> PickAsync(AppPaths paths, PcHardware pc, Action<string> log, CancellationToken cancel)
        {
            foreach (string family in Families(pc))
            {
                string folder = Path.Combine(paths.Engine, family);
                if (!Directory.Exists(folder)) continue;
                string listing;
                try { listing = await ListAsync(paths.Runtime, folder, paths.Engine, cancel); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { log("Graphics check (" + family + ") failed: " + ex.Message); continue; }
                var cards = Cards(listing); string device = DeviceFor(family, cards, pc.Gpu);
                log("Graphics check (" + family + "): " + (cards.Count == 0 ? "no card" : string.Join(", ", cards.Select(c => c.Id + " " + c.Name + " " + c.MiB + " MiB"))) + (device != null ? ", using it" : ""));
                if (device != null) return new GraphicsChoice { Folder = folder, Device = device, Describe = "graphics card " + pc.Gpu + " (" + family + ")" };
            }
            return Processor(paths);
        }
        static async Task<string> ListAsync(string exe, string folder, string engine, CancellationToken cancel)
        {
            var info = new ProcessStartInfo(exe, "--list-devices") { WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            Prepare(info.EnvironmentVariables, folder, engine);
            using (var process = Process.Start(info))
            {
                var read = Task.WhenAll(process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
                if (await Task.WhenAny(read, Task.Delay(30000, cancel)) != read)
                {
                    try { process.Kill(); } catch (Exception) { }
                    cancel.ThrowIfCancellationRequested();
                    return "";
                }
                string[] text = await read; return text[0] + "\n" + text[1];
            }
        }
        // The engine finds a card family's helper files through PATH. It also reads LLAMA_* variables as
        // settings, including ones that would open a remote tunnel or give the model file and shell tools;
        // Po passes everything it wants on the command line, so it clears them.
        public static void Prepare(System.Collections.Specialized.StringDictionary environment, string folder, string engine)
        {
            foreach (string name in environment.Keys.Cast<string>().ToList())
                if (name.StartsWith("LLAMA_", StringComparison.OrdinalIgnoreCase)) environment.Remove(name);
            environment["PATH"] = (string.Equals(folder, engine, StringComparison.OrdinalIgnoreCase) ? engine : folder + ";" + engine) + ";" + environment["PATH"];
        }
    }

    public sealed class PcHardware
    {
        public const ulong GiB = 1UL << 30;
        public ulong Ram, GpuMemory; public string Gpu = "";
        public static PcHardware Read()
        {
            var pc = new PcHardware { Ram = EnginePerformance.TotalMemory() };
            try
            {
                using (var adapters = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (adapters != null)
                        foreach (string id in adapters.GetSubKeyNames())
                        {
                            if (id.Length != 4 || !id.All(char.IsDigit)) continue;
                            using (var adapter = adapters.OpenSubKey(id))
                            {
                                if (adapter == null) continue;
                                string name = Convert.ToString(adapter.GetValue("DriverDesc") ?? "").Trim();
                                ulong memory = OwnMemory(adapter);
                                if (name.Length > 0 && (pc.Gpu.Length == 0 || memory > pc.GpuMemory)) { pc.Gpu = name; pc.GpuMemory = memory; }
                            }
                        }
                }
            }
            catch { }
            return pc;
        }
        static ulong OwnMemory(Microsoft.Win32.RegistryKey adapter)
        {
            try
            {
                object value = adapter.GetValue("HardwareInformation.qwMemorySize");
                if (value is long) return (ulong)(long)value;
                if (value is byte[] && ((byte[])value).Length >= 8) return BitConverter.ToUInt64((byte[])value, 0);
                value = adapter.GetValue("HardwareInformation.MemorySize");
                if (value is int) return (uint)(int)value;
                if (value is byte[] && ((byte[])value).Length >= 4) return BitConverter.ToUInt32((byte[])value, 0);
            }
            catch { }
            return 0;
        }
        // Only a real graphics card adds memory; built-in graphics borrow the same RAM.
        public bool DedicatedGpu { get { return GpuMemory >= 2 * GiB; } }
        static string Gb(ulong bytes) { return (bytes / (double)GiB).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " GB"; }
        public string Describe()
        {
            string ram = Gb(Ram) + " RAM";
            if (Gpu.Length == 0) return ram + ", no graphics card found";
            return ram + ", " + Gpu + (DedicatedGpu ? " (" + Gb(GpuMemory) + ")" : " (shares RAM)");
        }
        // A short anonymous name for this PC; the machine name itself is never stored.
        public string Key()
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(Environment.MachineName + "|" + (Ram / GiB) + "|" + Gpu));
                return BitConverter.ToString(hash, 0, 8).Replace("-", "").ToLowerInvariant();
            }
        }
    }
    // Picks the model for this PC: the big one only where it fits in RAM plus a real graphics
    // card's memory with room left for Windows, otherwise the small one.
    public static class ModelChoice
    {
        const ulong GiB = PcHardware.GiB;
        public static ulong Room(PcHardware pc)
        {
            ulong ram = pc.Ram > 8 * GiB ? pc.Ram - 8 * GiB : 0;    // Windows, Po and other apps keep 8 GB
            ulong card = pc.DedicatedGpu ? pc.GpuMemory - GiB : 0;  // the card keeps 1 GB for its own work
            return ram + card;
        }
        public static bool FitsBig(PcHardware pc, long bigBytes) { return bigBytes > 0 && Room(pc) >= (ulong)bigBytes + 2 * GiB; }
        public static bool FitsCoder(PcHardware pc, long coderBytes) { return coderBytes > 0 && Room(pc) >= (ulong)coderBytes + GiB; }
        // The rule itself, kept apart from the files so the checks can use real model sizes.
        // Order: the big model where it fits; else the 7B coding model, which reuses a trimmed chat
        // (the small model can't, so it re-reads long chats on a processor); else the small model.
        public static ModelKind Choose(PcHardware pc, long bigBytes, long coderBytes, bool hasSmall, bool bigFailedHere, out string reason)
        {
            if (bigBytes > 0 && !bigFailedHere && FitsBig(pc, bigBytes)) { reason = "big model, this PC has room for it (" + pc.Describe() + ")"; return ModelKind.Big; }
            string why = bigBytes <= 0 ? "no big model on the USB" : bigFailedHere ? "the big model failed on this PC before" : "the big model needs more memory than this PC has (" + pc.Describe() + ")";
            if (coderBytes > 0 && (FitsCoder(pc, coderBytes) || !hasSmall)) { reason = "7B coding model, " + why; return ModelKind.Coder; }
            if (hasSmall) { reason = coderBytes > 0 ? "small model, this PC has too little memory for the 7B model (" + pc.Describe() + ")" : "small model, " + why; return ModelKind.Small; }
            if (bigBytes > 0) { reason = "big model, the only model on the USB"; return ModelKind.Big; }
            reason = "no model on the USB"; return ModelKind.None;
        }
        public static string Pick(AppPaths paths, PcHardware pc, bool bigFailedHere, out string reason)
        {
            long bigBytes = System.IO.File.Exists(paths.BigModel) ? new System.IO.FileInfo(paths.BigModel).Length : 0;
            long coderBytes = System.IO.File.Exists(paths.Model) ? new System.IO.FileInfo(paths.Model).Length : 0;
            switch (Choose(pc, bigBytes, coderBytes, System.IO.File.Exists(paths.SmallModel), bigFailedHere, out reason))
            {
                case ModelKind.Big: return paths.BigModel;
                case ModelKind.Coder: return paths.Model;
                default: return paths.SmallModel;
            }
        }
    }
    public enum ModelKind { None, Small, Coder, Big }
    // PCs where the big model failed to start, kept on the USB so Po goes straight to the small one there.
    public sealed class PcModelNotes
    {
        public List<string> SmallOnly { get; set; }
        public PcModelNotes() { SmallOnly = new List<string>(); }
        public static PcModelNotes Load(string file)
        {
            try { return System.IO.File.Exists(file) ? (Json.Parse<PcModelNotes>(System.IO.File.ReadAllText(file)) ?? new PcModelNotes()) : new PcModelNotes(); }
            catch { return new PcModelNotes(); }
        }
        public static void MarkSmallOnly(string file, string pcKey)
        {
            var notes = Load(file); if (notes.SmallOnly == null) notes.SmallOnly = new List<string>();
            if (!notes.SmallOnly.Contains(pcKey)) notes.SmallOnly.Add(pcKey);
            while (notes.SmallOnly.Count > 50) notes.SmallOnly.RemoveAt(0);
            System.IO.File.WriteAllText(file, Json.Stringify(notes));
        }
    }
    // Copies the USB model to this PC once, so later starts read from the local SSD
    // instead of memory-mapping 4+ GB over USB (slow, and a USB hiccup crashes the engine).
    public static class ModelCache
    {
        static int copying;
        public static string Folder { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Po", "models"); } }
        static string Stamp(System.IO.FileInfo source) { return source.Length + "|" + source.LastWriteTimeUtc.Ticks; }
        public static bool Worthwhile(string model)
        {
            try
            {
                string root = System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(model));
                string local = System.IO.Path.GetPathRoot(Folder);
                // Any other drive (USB sticks often report as Fixed) is worth caching; never network shares.
                return !string.Equals(root, local, StringComparison.OrdinalIgnoreCase) && new System.IO.DriveInfo(root).DriveType != System.IO.DriveType.Network;
            }
            catch { return false; }
        }
        // Returns the local copy when it matches the USB model, otherwise the USB path.
        public static string Resolve(string model)
        {
            try
            {
                if (!Worthwhile(model)) return model;
                var source = new System.IO.FileInfo(model); string cached = System.IO.Path.Combine(Folder, source.Name);
                string stamp = cached + ".source";
                if (System.IO.File.Exists(cached) && System.IO.File.Exists(stamp) && System.IO.File.ReadAllText(stamp) == Stamp(source) && new System.IO.FileInfo(cached).Length == source.Length) return cached;
            }
            catch { }
            return model;
        }
        // Each PC keeps a copy of only the model it uses, so switching models never piles up copies.
        public static void Prune(string folder, string keepName)
        {
            try
            {
                foreach (string file in System.IO.Directory.GetFiles(folder))
                    if (!System.IO.Path.GetFileName(file).StartsWith(keepName, StringComparison.OrdinalIgnoreCase)) { try { System.IO.File.Delete(file); } catch { } }
            }
            catch { }
        }
        // Background copy after the model is ready; never blocks a reply.
        public static Task CopyInBackgroundAsync(string model, Action<string> log, CancellationToken cancel)
        {
            if (!Worthwhile(model) || Resolve(model) != model || Interlocked.Exchange(ref copying, 1) == 1) return Task.FromResult(0);
            return Task.Run(async delegate
            {
                string partial = null;
                try
                {
                    var source = new System.IO.FileInfo(model); System.IO.Directory.CreateDirectory(Folder);
                    Prune(Folder, source.Name);
                    var drive = new System.IO.DriveInfo(System.IO.Path.GetPathRoot(Folder));
                    if (drive.AvailableFreeSpace < source.Length + 4L * 1024 * 1024 * 1024) { log("Model cache skipped: not enough free space on " + drive.Name); return; }
                    string cached = System.IO.Path.Combine(Folder, source.Name); partial = cached + ".partial";
                    log("Copying model to local cache for faster starts: " + cached);
                    using (var input = new System.IO.FileStream(model, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite, 1 << 20, true))
                    using (var output = new System.IO.FileStream(partial, System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.None, 1 << 20, true))
                        await input.CopyToAsync(output, 4 << 20, cancel);
                    if (new System.IO.FileInfo(partial).Length != source.Length) throw new System.IO.IOException("copy size mismatch");
                    if (System.IO.File.Exists(cached)) System.IO.File.Delete(cached);
                    System.IO.File.Move(partial, cached); partial = null;
                    System.IO.File.WriteAllText(cached + ".source", Stamp(source));
                    log("Model cache ready; next start loads from this PC");
                }
                catch (Exception ex) { log("Model cache copy stopped: " + ex.Message); }
                finally { if (partial != null) { try { System.IO.File.Delete(partial); } catch { } } Interlocked.Exchange(ref copying, 0); }
            });
        }
    }
}
