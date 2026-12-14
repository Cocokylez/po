using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace UsbCoder
{
    public sealed class PreparedTurn
    {
        public string Question, Submitted, KnownReply, ExampleQuestion;
        public bool Greeting, DirectAdvice, UseFileTools, Learned;
        public Reaction Reaction;
        public List<Dictionary<string, string>> Messages;
    }
    // Serialize live state through StorageQueue. Once loaded, this queue does no
    // USB reads or writes. DeferredSaves owns physical persistence separately.
    public sealed class AppSession
    {
        readonly AppPaths paths;
        readonly MindStore mind;
        List<Dictionary<string, string>> history;
        readonly UsbFileTools files;
        public readonly UserSettings InitialSettings;
        public readonly string InitialReply, Warning, FileRoot;
        public readonly FileAgent Agent;
        public readonly DeferredSaves Saves;
        public AppSession(AppPaths paths, IModelHost host, bool preview, StorageQueue storage, DeferredSaves saves = null)
        {
            this.paths = paths; Saves = saves ?? new DeferredSaves(); paths.EnsureMarker();
            mind = new MindStore(paths, Saves); history = mind.LoadHistory(); mind.InitializePersonality(history);
            var compact = mind.CompactHistory(history); if (!object.ReferenceEquals(compact, history)) { mind.SaveHistory(compact); history = compact; }
            InitialSettings = UserSettings.Load(paths.Settings); InitialReply = history.Count == 0 ? "" : history[history.Count - 1]["content"];
            Warning = mind.Warning; files = UsbFileTools.ForApp(paths, preview); FileRoot = files == null ? null : files.Root;
            Agent = new FileAgent(host, files, text => BackgroundWork.Observe(storage.Run(() => Audit("usb-action", text))));
        }
        void Audit(string kind, string text) { try { mind.Event(kind, text); } catch { } }
        string lastExample; int judged = -1;
        // The task a chain of follow-ups and complaints belongs to (history alternates user/assistant).
        string RootQuestion(int index)
        {
            for (int i = index, steps = 0; i >= 0 && steps < 8; i -= 2, steps++)
                if (!Feedback.IsContinuation(history[i]["content"])) return history[i]["content"];
            return history[index]["content"];
        }
        // "Is this good? Does my friend like it?" Judge the last answer from this message, once.
        void Judge(string question, PreparedTurn turn)
        {
            if (history.Count < 2 || judged == history.Count) return;
            judged = history.Count; turn.Reaction = Feedback.Classify(question);
            string answer = history[history.Count - 1]["content"], root = RootQuestion(history.Count - 2);
            int score = turn.Reaction == Reaction.Liked ? 3 : turn.Reaction == Reaction.BuildsOn ? 2 : turn.Reaction == Reaction.MovedOn ? 1 : 0;
            if (score > 0) turn.Learned = mind.LearnExample(root, answer, score) && turn.Reaction != Reaction.MovedOn;
            else if (turn.Reaction == Reaction.Disliked) { mind.DemoteAnswer(answer, 3); if (lastExample != null) mind.Demote(lastExample, 1); }
            Audit("reaction", turn.Reaction + (turn.Learned ? " (saved as a good example)" : ""));
        }
        public bool MarkLastGood()
        { return history.Count >= 2 && mind.LearnExample(RootQuestion(history.Count - 2), history[history.Count - 1]["content"], 3, true); }
        public PreparedTurn Prepare(string question, string attachment, string attachmentName, bool remember)
        {
            string submitted = question;
            if (attachment.Length > 0)
            {
                int take = Math.Min(attachment.Length, Math.Min(3500, Math.Max(0, 6500 - question.Length)));
                submitted += "\n\nUser-selected reference file: " + attachmentName + "\n<source_file>\n" + attachment.Substring(0, take) + "\n</source_file>" + (take < attachment.Length ? "\n[Excerpt; the full attachment is saved locally.]" : "");
            }
            Audit("question", submitted);
            var turn = new PreparedTurn { Question = question, Submitted = submitted };
            if (remember) Judge(question, turn);
            if (remember) { mind.LearnPreference(question); mind.ObserveConversation(question); }
            bool greeting = PromptPlan.IsQuickChat(question, attachment.Length > 0);
            bool advice = PromptPlan.IsProjectAdvice(question, attachment.Length > 0);
            var messages = greeting ? PromptPlan.Greeting(mind, question, remember) : advice ? PromptPlan.ProjectAdvice(mind, question, remember) : ChatText.Messages(history, submitted, mind.Prompt(), mind.RuntimeContext(remember, FileRoot) + (remember ? "\n" + mind.Context(question) : ""));
            if (remember && !greeting && !advice)
            {
                // Placed just before the question so the cached prompt prefix stays reusable.
                var example = mind.FindExample(question);
                if (example != null) { messages.Insert(messages.Count - 1, ChatText.Message("system", mind.ExamplePrompt(example))); mind.UsedExample(example); turn.ExampleQuestion = example.Question; }
            }
            turn.Greeting = greeting; turn.DirectAdvice = advice; turn.UseFileTools = PromptPlan.RequiresFileTools(question, attachment.Length > 0);
            turn.Messages = messages; turn.KnownReply = mind.StorageAnswer(question, remember); return turn;
        }
        public void Commit(PreparedTurn turn, string answer)
        {
            var next = new List<Dictionary<string, string>>(history);
            next.Add(ChatText.Message("user", turn.Submitted)); next.Add(ChatText.Message("assistant", answer));
            // Publish the complete exchange in RAM immediately. Immutable reply and
            // archive jobs precede the coalesced current-chat snapshot on disk.
            mind.SaveReply(answer); next = mind.CompactHistory(next); mind.SaveHistory(next); history = next; lastExample = turn.ExampleQuestion; Audit("reply-completed", answer);
        }
        public void Incomplete(string answer) { if (answer.Length > 0) Audit("reply-incomplete", answer); }
        public void SaveSettings(UserSettings settings) { mind.SaveSettings(settings); }
        public string Overview() { return mind.Overview() + "\n\n" + mind.ExamplesOverview() + "\n\n" + mind.PersonaContext(); }
        public void NewChat() { mind.NewChat(history); history.Clear(); judged = -1; lastExample = null; }
        public void Remember(string text) { mind.Remember(text, "note"); }
        public void Forget(string text) { mind.Forget(text); }
        public string Persona() { return mind.PersonaContext(false); }
        public void Reflect(string answer, string question) { if (mind.ApplyReflection(answer, question)) Audit("personality-reflection", "Updated from conversation"); }
        public string[] Attach(string file)
        {
            if (files == null) throw new IOException("Open Po from your USB to use file access.");
            files.Resolve(file, false); return new[] { mind.ImportTextFile(file), files.Relative(file) };
        }
    }
}
