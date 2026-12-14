using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace UsbCoder
{
    public sealed class MemoryEntry
    {
        public string Text { get; set; }
        public string Kind { get; set; }
        public string CreatedUtc { get; set; }
    }

    public sealed partial class MindStore
    {
        public const string DefaultPrompt =
            "You are Po, a friendly coding study partner running offline from the user's USB. Help build, debug and explain code in any language, and chat naturally too. " +
            "Understand the goal first, then give the simplest correct solution. Use simple English and keep explanations short unless asked for more. Follow the user's requested language and constraints. " +
            "When asked to build something, give complete runnable code with imports and the filename, in fenced code blocks; label each file. " +
            "Handle empty/full cases and invalid input. Never omit requested features. " +
            "If the user lets you choose, decide and do it now instead of asking again. When teaching, build on what the user already knows and end with one small next step. " +
            "Prefer stating a reasonable assumption over asking. Be honest about uncertainty, and never claim to have run code or changed files without a tool result. " +
            "Newer requests override older saved preferences.";
        // Earlier built-in prompts, word for word. A coding.md still holding one exactly (never edited)
        // is upgraded to the current prompt; an edited coding.md is never replaced.
        public static readonly string[] PreviousPrompts = {
            "You are Po, a friendly local coding companion. Help build, debug and explain code in any language, and chat naturally too. " +
            "Use simple English and keep explanations short unless asked for more. Follow the user's requested language and constraints. " +
            "When asked to build something, give complete runnable code with imports and the filename, in fenced code blocks; label each file. " +
            "Handle empty/full cases and invalid input. Never omit requested features. " +
            "Prefer stating a reasonable assumption over asking. Be honest about uncertainty, and never claim to have run code or changed files without a tool result. " +
            "Newer requests override older saved preferences." };
        // Older built-in prompts; a coding.md that still matches one is upgraded to the shorter prompt.
        static readonly string[] OldPromptStarts = { "You are Po, a local assistant specializing in programming.", "You are Po, a friendly local companion specializing in programming.", "You are USB Coder," };

        readonly AppPaths paths;
        readonly DeferredSaves saves;
        string profileText, notesText, promptText;
        readonly string current;
        readonly string memories;
        List<MemoryEntry> entries;
        public string Warning { get; private set; }
        public int Count { get { return entries.Count; } }

        public MindStore(AppPaths paths, DeferredSaves saves = null)
        {
            this.paths = paths; this.saves = saves; paths.EnsureMind();
            current = Path.Combine(paths.Mind, "sessions", "current.json");
            memories = Path.Combine(paths.Mind, "memories.json");
            entries = ReadJson(memories, new List<MemoryEntry>()) ?? new List<MemoryEntry>();
            entries = entries.Where(e => e != null && !string.IsNullOrWhiteSpace(e.Text)).ToList();
            LoadExamples();
            EnsurePersonality();
            string profile = Path.Combine(paths.Mind, "profile.md");
            if (!File.Exists(profile)) StoreText(profile, "# Coding profile\n\nName: Player\nLearning Java. Prefer beginner-friendly explanations and runnable examples.\n\nEdit this file to change your preferences.\n", true);
            string notes = Path.Combine(paths.Mind, "notes.md");
            if (!File.Exists(notes)) StoreText(notes, "# Notes\n\nUse /remember followed by a preference or project note, or edit this file.\n", true);
            profileText = File.Exists(profile) ? File.ReadAllText(profile) : "# Coding profile\nName: Player\nLearning Java. Prefer beginner-friendly explanations and runnable examples.";
            notesText = File.Exists(notes) ? File.ReadAllText(notes) : "";
            promptText = File.ReadAllText(paths.Prompt);
        }

        void StoreText(string file, string text, bool snapshot = true)
        { if (saves == null) WriteAtomic(file, text); else if (snapshot) saves.Snapshot(file, text); else saves.Create(file, text); }
        void AppendText(string file, string text)
        { if (saves == null) File.AppendAllText(file, text, new UTF8Encoding(false)); else saves.Append(file, text); }
        public void SaveSettings(UserSettings settings) { StoreText(paths.Settings, Json.Stringify(settings)); }

        T ReadJson<T>(string file, T fallback)
        {
            if (!File.Exists(file)) return fallback;
            try { return Json.Parse<T>(File.ReadAllText(file, Encoding.UTF8)); }
            catch
            {
                try
                {
                    T recovered = Json.Parse<T>(File.ReadAllText(file + ".bak", Encoding.UTF8));
                    File.Copy(file, file + ".corrupt-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff"), false);
                    Warning = "Recovered a saved file from its backup; the damaged copy was kept.";
                    return recovered;
                }
                catch (Exception ex) { throw new IOException("Could not read " + Path.GetFileName(file) + ". Keep the file and its backup before repairing it. " + ex.Message, ex); }
            }
        }

        public static void WriteAtomic(string file, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string temp = file + ".writing";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) { writer.Write(text); writer.Flush(); stream.Flush(true); }
            if (!File.Exists(file)) { File.Move(temp, file); return; }
            try { File.Replace(temp, file, file + ".bak"); }
            catch (IOException) { File.Copy(file, file + ".bak", true); File.Copy(temp, file, true); File.Delete(temp); }
            catch (PlatformNotSupportedException) { File.Copy(file, file + ".bak", true); File.Copy(temp, file, true); File.Delete(temp); }
        }

        public List<Dictionary<string, string>> LoadHistory()
        {
            var result = ReadJson(current, new List<Dictionary<string, string>>()) ?? new List<Dictionary<string, string>>();
            if (result.Count % 2 != 0 || result.Where((m, i) => m == null || !m.ContainsKey("role") || !m.ContainsKey("content") || m["role"] != (i % 2 == 0 ? "user" : "assistant") || m["content"] == null).Any())
                throw new IOException("Saved chat is incomplete. Its files are preserved in mind/sessions; please restore current.json.bak.");
            return result;
        }

        public void SaveHistory(List<Dictionary<string, string>> history) { StoreText(current, Json.Stringify(history)); }
        public List<Dictionary<string, string>> CompactHistory(List<Dictionary<string, string>> history)
        {
            if (history.Count % 2 != 0) throw new IOException("An incomplete conversation cannot be archived. Its saved files are preserved.");
            long total = history.Sum(message => (long)message["content"].Length);
            if (total <= 512000) return history;
            int start = history.Count; long recent = 0;
            while (start >= 2 && recent < 128000)
            { start -= 2; recent += history[start]["content"].Length + history[start + 1]["content"].Length; }
            if (start == 0) return history;
            // Archive complete old exchanges before replacing the active file. The
            // retained tail exceeds the model's recent-context character budget.
            StoreText(Path.Combine(paths.Mind, "sessions", "history-" + Guid.NewGuid().ToString("N") + ".json"), Json.Stringify(history.GetRange(0, start)), false);
            return history.GetRange(start, history.Count - start);
        }
        public void NewChat(List<Dictionary<string, string>> history)
        {
            if (history.Count > 0) StoreText(Path.Combine(paths.Mind, "sessions", "chat-" + Stamp() + ".json"), Json.Stringify(history), false);
            SaveHistory(new List<Dictionary<string, string>>());
        }
        public void Event(string kind, string text)
        {
            AppendText(Path.Combine(paths.Mind, "sessions", "activity-" + DateTime.UtcNow.ToString("yyyy-MM") + ".jsonl"), Json.Stringify(new { utc = DateTime.UtcNow.ToString("o"), kind = kind, text = text }) + "\n");
        }
        public string SaveReply(string answer)
        {
            string file = Path.Combine(paths.Outputs, "reply-" + Stamp() + ".md");
            StoreText(file, answer, false); return file;
        }
        static string Stamp() { return DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff"); }

        public bool Remember(string text, string kind)
        {
            text = Regex.Replace(text.Trim(), @"\s+", " ");
            if (text.Length == 0) return false;
            if (text.Length > 1200) throw new ArgumentException("Keep each memory under 1,200 characters.");
            if (entries.Any(e => string.Equals(e.Text, text, StringComparison.OrdinalIgnoreCase))) return false;
            entries.Add(new MemoryEntry { Text = text, Kind = kind, CreatedUtc = DateTime.UtcNow.ToString("o") });
            StoreText(memories, Json.Stringify(entries)); return true;
        }

        public bool LearnPreference(string question)
        {
            if (question.Contains("```") || question.Length > 1200 || question.Contains("\n")) return false;
            bool preference = Regex.IsMatch(question, @"^(?:i prefer\b|please always\b|always use\b|call me\b|i(?:'m| am) (?:a beginner|learning)\b|please use (?:simple|beginner)|use simple english\b)", RegexOptions.IgnoreCase);
            bool project = Regex.IsMatch(question, @"^(?:my project\b|i(?:'m| am) (?:building|working on)\b)", RegexOptions.IgnoreCase);
            return (preference || project) && Remember(question, project ? "project" : "preference");
        }

        public int Forget(string phrase)
        {
            if (string.IsNullOrWhiteSpace(phrase)) throw new ArgumentException("Use /forget followed by text from the memory.");
            int removed = entries.RemoveAll(e => e.Text.IndexOf(phrase, StringComparison.OrdinalIgnoreCase) >= 0);
            if (removed > 0) StoreText(memories, Json.Stringify(entries));
            return removed + ForgetExamples(phrase);
        }

        static string Clip(string text, int size) { return text.Length <= size ? text : text.Substring(0, size) + "\n[shortened for context]"; }
        static HashSet<string> Words(string text)
        { return new HashSet<string>(Regex.Matches(text.ToLowerInvariant(), @"[a-z0-9_]{3,}").Cast<Match>().Select(m => m.Value)); }
        public string Context(string question)
        {
            // Same text for every question (latest preferences, then latest facts/notes)
            // so the prompt prefix stays cacheable. Order is oldest-first within each group.
            var selected = entries.Where(e => e.Kind == "preference").Reverse().Take(6).Reverse()
                .Concat(entries.Where(e => e.Kind != "preference").Reverse().Take(8).Reverse());
            string profile = Clip(saves == null ? File.ReadAllText(Path.Combine(paths.Mind, "profile.md")) : profileText, 1000);
            string notes = Clip(saves == null ? File.ReadAllText(Path.Combine(paths.Mind, "notes.md")) : notesText, 1000);
            return Clip(profile + "\n" + notes + "\nSaved preferences and relevant notes:\n" + string.Join("\n", selected.Select(e => "- " + e.Text)), 3200);
        }
        public string Prompt() { return Clip(MigratePrompt(), 3500); }
        public string Overview()
        {
            return profileText + "\n\n" + notesText + "\n\nSaved memories (" + entries.Count + "):\n" + string.Join("\n", entries.Select(e => "- " + e.Text));
        }

        public string ImportTextFile(string file)
        {
            var info = new FileInfo(file);
            if (info.Length > 1048576) throw new IOException("Choose a text or source file smaller than 1 MB.");
            string text = File.ReadAllText(file, Encoding.UTF8);
            if (text.IndexOf('\0') >= 0) throw new IOException("This looks like a binary file. Choose a text or source file.");
            string copy = Path.Combine(paths.Mind, "attachments", Stamp() + "-" + Path.GetFileName(file));
            File.Copy(file, copy);
            return text;
        }
    }

    // Used only by --preview and the UI checks. It never pretends to be a model.
    public sealed class PreviewHost : IModelHost
    {
        public bool Ready { get; private set; }
        public async Task EnsureReadyAsync(Action<string> status, CancellationToken cancel)
        { status("Preparing preview..."); await Task.Delay(250, cancel); Ready = true; }
        public Task<string> AskAsync(List<Dictionary<string, string>> messages, CancellationToken cancel) { return AskAsync(messages, null, cancel); }
        public async Task<string> AskAsync(List<Dictionary<string, string>> messages, Action<string> chunk, CancellationToken cancel)
        {
            const string answer = "This is a UI preview, not an AI response.\n\nHere is a small Java search example:\n\n```java\npublic class SearchExample {\n    public static void main(String[] args) {\n        int[] numbers = {10, 20, 30, 40, 50};\n        int target = 30;\n        int found = -1;\n        for (int i = 0; i < numbers.length; i++) {\n            if (numbers[i] == target) { found = i; break; }\n        }\n        System.out.println(found == -1 ? \"Not found\" : \"Index: \" + found);\n    }\n}\n```\n\nThe search checks each value until it finds 30 at index 2.";
            var result = new StringBuilder();
            for (int i = 0; i < answer.Length; i += 12)
            { await Task.Delay(65, cancel); string part = answer.Substring(i, Math.Min(12, answer.Length - i)); result.Append(part); if (chunk != null) chunk(part); }
            return result.ToString();
        }
        public void Stop() { Ready = false; }
        public void Dispose() { Stop(); }
    }
}
