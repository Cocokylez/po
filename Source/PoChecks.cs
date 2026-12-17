using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using UsbCoder;

public static class PoChecks
{
    static int passed;
    static void Check(bool value, string name) { if (!value) throw new Exception("FAILED: " + name); Console.WriteLine("PASS " + name); passed++; }
    static Dictionary<string, object> Action(string tool, string path, string content)
    { var a = new Dictionary<string, object>{{"tool",tool},{"path",path}}; if (content != null) a["content"] = content; return a; }
    static bool Refused(System.Action work) { try { work(); return false; } catch (IOException) { return true; } }
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            Directory.CreateDirectory(args[0]); CheckView(args[0]); CheckSetupViews(args[0]); CheckMind(args[0]); CheckLearning(args[0]); CheckFiles(args[0]);
            CheckAgent(args[0]).GetAwaiter().GetResult(); Console.WriteLine("All " + passed + " Po checks passed."); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    static void Layout(PoView view) { view.Measure(new Size(720, double.PositiveInfinity)); view.Arrange(new Rect(view.DesiredSize)); view.UpdateLayout(); }
    static void Image(PoView view, string file)
    {
        Layout(view); var bitmap = new RenderTargetBitmap((int)Math.Ceiling(view.DesiredSize.Width), (int)Math.Ceiling(view.DesiredSize.Height), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view); var image = new PngBitmapEncoder(); image.Frames.Add(BitmapFrame.Create(bitmap)); using (var output = File.Create(file)) image.Save(output);
    }
    static void Picture(FrameworkElement element, string file)
    {
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); element.Arrange(new Rect(element.DesiredSize)); element.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.DesiredSize.Width), (int)Math.Ceiling(element.DesiredSize.Height), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element); var image = new PngBitmapEncoder(); image.Frames.Add(BitmapFrame.Create(bitmap)); using (var output = File.Create(file)) image.Save(output);
    }
    static void CheckSetupViews(string root)
    {
        var installer = new InstallerPanel();
        Check(!installer.Install.IsEnabled && installer.Note.StartsWith("No USB found"), "with no USB plugged in, the installer says so and can't install");
        installer.Refresh(new List<Installer.Target> {
            new Installer.Target { Root = @"F:\", Label = "KINGSTON", Format = "exFAT", Removable = true, Free = 61800000000L },
            new Installer.Target { Root = @"G:\", Label = "", Format = "FAT32", Removable = true, Free = 15200000000L } });
        Picture(installer, Path.Combine(root, "installer.png"));
        Check(installer.Selected.Root == @"F:\" && installer.Install.IsEnabled && installer.Note.Contains(@"F:\USB-Coder"), "the installer picks the first USB and says where Po goes");
        installer.Drives.SelectedIndex = 1;
        Check(installer.Note.Contains("FAT32"), "a FAT32 USB gets a warning that the bigger models won't fit");
        installer.ShowNote("Po is open from that drive.", true); installer.Refresh(new List<Installer.Target> {
            new Installer.Target { Root = @"F:\", Label = "KINGSTON", Format = "exFAT", Removable = true, Free = 61800000000L },
            new Installer.Target { Root = @"G:\", Label = "", Format = "FAT32", Removable = true, Free = 15200000000L } });
        Check(installer.Note == "Po is open from that drive.", "an install error stays visible while the drive list refreshes");
        var app = new AppPaths(Path.Combine(root, "setup-usb")); Directory.CreateDirectory(Path.Combine(app.Root, "models"));
        var fresh = new ModelSetupPanel(app, 61800000000L, false);
        Picture(fresh, Path.Combine(root, "model-setup.png"));
        Check(fresh.Choice.Coder && fresh.Choice.Small && !fresh.Choice.Big && fresh.Download.IsEnabled && fresh.Summary.StartsWith("Download 9.5 GB"), "a fresh USB gets the engine, 7B and small model ticked: 9.5 GB");
        fresh.Big.IsChecked = true;
        Check(fresh.Download.IsEnabled && fresh.Summary.StartsWith("Download 30.1 GB"), "ticking the big model adds it to the download");
        var small = new ModelSetupPanel(app, 9000000000L, false); small.Small.IsChecked = true; small.Big.IsChecked = true;
        Check(!small.Download.IsEnabled && small.Summary.Contains("Not enough space"), "a choice that doesn't fit can't be downloaded");
        var fat = new ModelSetupPanel(app, 15200000000L, true);
        Check(!fat.Coder.IsEnabled && !fat.Big.IsEnabled && fat.Choice.Small && !fat.Choice.Coder, "on a FAT32 USB only the small model can be picked");
        File.WriteAllText(app.Model, "model"); Directory.CreateDirectory(Path.GetDirectoryName(app.Runtime)); File.WriteAllText(app.Runtime, "engine");
        var installed = new ModelSetupPanel(app, 20000000000L, false);
        Picture(installed, Path.Combine(root, "model-setup-installed.png"));
        Check(installed.Coder.IsChecked == true && !installed.Coder.IsEnabled && !installed.Choice.Coder && installed.Choice.Small, "models already on the USB show as there and aren't downloaded again");
    }
    static void CheckView(string root)
    {
        double w = PoView.DefaultWidth, h = PoView.DefaultHeight;
        var view = new PoView(); Fit(view, w, h);
        Check(w <= 240 && h <= 50 && view.Reply.Visibility == Visibility.Collapsed && view.Input.IsVisible == view.IsVisible && view.Shell.Background.ToString() == "#FFFFFFFF" && view.Effect == null && view.Shell.Effect == null, "default UI is a tiny white input box with no blur effect and no output area");
        Image(view, w, h, Path.Combine(root, "po-tiny.png"));
        view.Input.Text = "hello"; view.Transcript.Document.Blocks.Add(new Paragraph(new Run(string.Join("\n", Enumerable.Repeat("Line of source code", 60)))));
        view.SetReplyAvailable(true); Fit(view, w, h);
        Check(view.ReplyExpanded && view.HasReply && view.Shell.ActualHeight <= h + 0.5 && view.Input.Text == "hello", "long replies never grow the box");
        view.SetBusy(true, true);
        Fit(view, w, h); view.Dispatcher.Invoke(new System.Action(delegate { }), System.Windows.Threading.DispatcherPriority.ContextIdle);
        Check(view.Input.IsReadOnly && view.Loading.Visibility == Visibility.Visible && view.Loading.StrokeDashArray.Count == 2 && !Tree(view).OfType<System.Windows.Controls.Button>().Any() && !Tree(view).OfType<System.Windows.Controls.ProgressBar>().Any() && ((view.Shell.ToolTip as string) ?? "").Contains("Esc"), "working UI is a clean loading line around the box: no button, no bar, Esc to stop"); Image(view, w, h, Path.Combine(root, "po-working.png"));
        view.SetBusy(false, false); Check(!view.Input.IsReadOnly && view.Loading.Visibility == Visibility.Collapsed && view.Shell.ToolTip == null, "finished UI returns to just the input");
        view.SetAttachment("Main.java"); Check(view.Thought.Visibility == Visibility.Visible && view.Thought.Text.Contains("Main.java"), "an attached file shows under the box");
        view.SetBusy(true, true); view.SetBusy(false, false); Check(view.Thought.Text.Contains("Main.java"), "the attachment note comes back after Po finishes");
        view.SetAttachment(""); Check(view.Thought.Visibility == Visibility.Collapsed, "removing the attachment clears the note");
        view.SetBusy(true, true); view.Phase("Po is working", 12); view.ShowOutput("```java\nclass Stack {}\n```\n" + string.Join("\n", Enumerable.Range(1, 30).Select(i => "line " + i)));
        Fit(view, w, 200); Fit(view, w, 200);
        Check(view.Thought.Text.Contains("thinking") && view.Output.Text.StartsWith("class Stack {}") && view.Output.Text.EndsWith("line 30") && !view.Output.Text.Contains("```") && view.Shell.ActualHeight <= h + 0.5, "the whole answer shows below the box without growing it");
        Check(view.Output.TextWrapping == TextWrapping.Wrap && view.Output.TextTrimming == TextTrimming.None && view.OutputScroll.ActualHeight <= 14 * PoView.OutputLines + 1 && view.OutputScroll.ScrollableHeight > 0 && view.OutputScroll.VerticalOffset >= view.OutputScroll.ScrollableHeight - 1, "long answers wrap instead of being cut, scroll, and follow the newest text");
        Image(view, w, 120, Path.Combine(root, "po-thinking.png")); view.SetBusy(false, false);
        view.ShowNotice("HTTP 400", true); Check(view.Shell.ToolTip as string == "HTTP 400", "errors appear in the box with full text in the tooltip"); view.Dispose();
    }
    static IEnumerable<DependencyObject> Tree(DependencyObject root) { yield return root; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) foreach (var child in Tree(VisualTreeHelper.GetChild(root, i))) yield return child; }
    static void Fit(PoView view, double w, double h) { view.Measure(new Size(w, h)); view.Arrange(new Rect(0, 0, w, h)); view.UpdateLayout(); }
    static void Image(PoView view, double w, double h, string file)
    {
        Fit(view, w, h); var bitmap = new RenderTargetBitmap((int)(w * 3), (int)(h * 3), 288, 288, PixelFormats.Pbgra32); bitmap.Render(view);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using (var stream = File.Create(file)) encoder.Save(stream);
    }
    static void CheckLearning(string root)
    {
        Check(Feedback.Classify("thanks po, it works!") == Reaction.Liked && Feedback.Classify("it works now, thanks") == Reaction.Liked && Feedback.Classify("nice") == Reaction.Liked && Feedback.Classify("salamat po") == Reaction.Liked, "thanks / it works / nice / salamat are read as liking the answer");
        Check(Feedback.Classify("it doesn't compile") == Reaction.Disliked && Feedback.Classify("Exception in thread \"main\" java.lang.NullPointerException") == Reaction.Disliked && Feedback.Classify("still wrong") == Reaction.Disliked && Feedback.Classify("thanks but it doesn't work") == Reaction.Disliked, "errors and complaints are read as disliking the answer");
        Check(Feedback.Classify("now add isFull") == Reaction.BuildsOn && Feedback.Classify("perfect number program in java") == Reaction.MovedOn && Feedback.Classify("how do I handle exceptions in Java?") == Reaction.MovedOn && Feedback.Classify("what is a null pointer error") == Reaction.MovedOn, "follow-ups build on an answer; new questions with similar words are not mistaken for praise or complaints");
        string good = "Here you go:\n\n```java\npublic class ArrayStack {\n    private int[] data = new int[10];\n    private int top = -1;\n    public void push(int v) { if (top == data.length - 1) { System.out.println(\"Stack is full\"); return; } data[++top] = v; }\n    public int pop() { if (top < 0) { System.out.println(\"Stack is empty {\"); return -1; } return data[top--]; }\n}\n```";
        Check(AnswerQuality.LooksGood(good) && !AnswerQuality.LooksGood(good.Replace("return data[top--]; }", "return data[top--];")) && !AnswerQuality.LooksGood("Sure:\n```java\nclass A {\n    // ... rest of code\n    int x = 1;\n}\n```") && !AnswerQuality.LooksGood("A stack is a last-in, first-out structure used for undo and recursion."), "the quality check accepts complete code and rejects unbalanced, omitted or code-free answers");
        Directory.CreateDirectory(Path.Combine(root, "learn-app")); var app = new AppPaths(Path.Combine(root, "learn-app")); var saves = new DeferredSaves();
        var session = new AppSession(app, new PreviewHost(), true, new StorageQueue(), saves);
        var t1 = session.Prepare("Write a Java stack using an array with push, pop, peek", "", "", true); session.Commit(t1, good);
        var t2 = session.Prepare("thanks po, it works!", "", "", true);
        Check(t2.Reaction == Reaction.Liked && t2.Learned, "liking an answer saves it as a good example");
        session.Commit(t2, "You're welcome!");
        var t3 = session.Prepare("Write a Java queue using an array with enqueue, dequeue and peek", "", "", true);
        var hint = t3.Messages[t3.Messages.Count - 2];
        Check(hint["role"] == "system" && hint["content"].Contains("Answer the user liked") && hint["content"].Contains("ArrayStack") && t3.Messages.Last()["content"].StartsWith("Write a Java queue") && t3.ExampleQuestion != null && !t3.Learned, "a similar new request gets the liked answer as a guide just before the question; small talk is not learned");
        session.Commit(t3, good.Replace("ArrayStack", "ArrayQueue"));
        var t4 = session.Prepare("now add isFull", "", "", true);
        Check(t4.Reaction == Reaction.BuildsOn && t4.Learned && !t4.Messages.Any(m => m["content"].Contains("Answer the user liked")), "building on an answer counts as liking it, and follow-ups use the chat instead of an old example");
        session.Commit(t4, "Add this method:\n```java\npublic boolean isFull() { return top == data.length - 1; }\n```");
        var t5 = session.Prepare("Write a Java stack of strings using an array with push and pop", "", "", true);
        Check(t5.ExampleQuestion != null && t5.ExampleQuestion.Contains("stack") && session.Overview().Contains("Good answers learned (2)"), "the closest liked answer is chosen and shown in Po's memory overview");
        session.Commit(t5, "```java\nclass Broken {\n    void push( {\n}\n```");
        var t6 = session.Prepare("that's wrong", "", "", true);
        Check(t6.Reaction == Reaction.Disliked && !t6.Learned, "a complaint is never saved as a good answer");
        saves.FlushAsync().GetAwaiter().GetResult();
        var reopened = new MindStore(app); var stack = reopened.Examples.FirstOrDefault(e => e.Question.Contains("stack"));
        var queue = reopened.Examples.FirstOrDefault(e => e.Question.Contains("queue"));
        Check(reopened.Examples.Count == 2 && stack != null && stack.Score == 2 && queue != null && queue.Answer.Contains("ArrayQueue") && !queue.Answer.Contains("isFull()"), "scores survive a restart; the disliked answer's guide loses a point; a partial follow-up never replaces the full program");
        Check(reopened.Forget("queue") >= 1 && reopened.Examples.Count == 1, "/forget also removes learned answers");
        Check(session.Prepare("thanks!", "", "", false).Reaction == Reaction.None, "turning learning off stops reading reactions");
        var chat = new List<Dictionary<string, string>>(); string lastStart = null; int sameStart = 0; bool newestKept = true;
        for (int t = 0; t < 24; t++)
        {
            var sent = ChatText.Messages(chat, "next question " + t, "sys", "");
            if (chat.Count >= 2 && !sent.Any(m => ReferenceEquals(m, chat[chat.Count - 1]))) newestKept = false;
            string start = sent.Count > 2 ? sent[1]["content"] : "";
            if (start == lastStart) sameStart++; lastStart = start;
            chat.Add(ChatText.Message("user", "question " + t + " " + new string('q', 300))); chat.Add(ChatText.Message("assistant", "answer " + t + " " + new string('a', 900)));
        }
        Check(newestKept && sameStart >= 14, "the kept chat keeps the same start for most questions, so the engine rarely re-reads it");
        var big = new List<Dictionary<string, string>> { ChatText.Message("user", "Write a big program"), ChatText.Message("assistant", new string('x', 9000)) };
        Check(!ChatText.Messages(big, "what is recursion?", "sys", "").Any(m => m["content"].Length == 9000) && ChatText.Messages(big, "now add comments", "sys", "").Any(m => m["content"].Length == 9000), "a big earlier answer is re-sent only for follow-ups, not for new questions");
        var reflections = new IdleReflectionQueue(); var now = DateTime.UtcNow; ReflectionBatch batch;
        reflections.Schedule("Write a menu program", "code", now); reflections.React("liked", "thanks po, I love the menu");
        Check(reflections.TryTake(now.AddSeconds(IdleReflectionQueue.IdleSeconds + 1), false, out batch) && batch.Reaction.Contains("I love the menu") && FileAgent.ReflectionMessages(batch.Question, batch.Answer, "persona", batch.Reaction)[1]["content"].Contains("I love the menu"), "your reaction reaches Po's reflection so its personality learns what you like");
    }
    static void CheckMind(string root)
    {
        var app = new AppPaths(Path.Combine(root, "mind-app")); var mind = new MindStore(app);
        Check(new AppPaths("E:\\").Model == "E:\\models\\coder.gguf", "an app placed at the USB root keeps absolute USB paths");
        var old = "You are USB Coder, an offline programming tutor. You cannot execute commands, browse the web or independently edit a project. Custom preference: use arrays.";
        File.WriteAllText(app.Prompt, old);
        Check(mind.Prompt().Contains("You are Po,") && mind.Prompt().Contains("Custom preference: use arrays") && !mind.Prompt().Contains("cannot execute commands, browse"), "old prompt identity and obsolete file-access claims migrate while custom preferences remain");
        File.WriteAllText(app.Prompt, MindStore.PreviousPrompts[0]);
        Check(new MindStore(app).Prompt() == MindStore.DefaultPrompt && MindStore.DefaultPrompt.Contains("decide and do it now"), "an untouched older built-in prompt upgrades to the study-partner prompt");
        File.WriteAllText(app.Prompt, MindStore.PreviousPrompts[0] + "\nCustom preference: use arrays.");
        Check(new MindStore(app).Prompt().Contains("Custom preference: use arrays") && !new MindStore(app).Prompt().Contains("decide and do it now"), "an edited prompt is never replaced");
        Check(mind.RuntimeContext(true, "E:\\").Contains("no internet") && PromptPlan.Greeting(mind, "hi", false)[0]["content"].Contains("no internet"), "Po knows it is offline and never offers to study online");
        File.WriteAllText(app.Prompt, old); mind = new MindStore(app);
        mind.ObserveConversation("yeah bro keep it short");
        mind.ApplyReflection("{\"personality\":\"Po is a patient, playful coding friend who works alongside Player.\",\"principles\":\"Stay curious and explain bugs clearly.\",\"preference\":\"The user likes short answers.\",\"evidence\":\"keep it short\"}", "yeah bro keep it short");
        var reopened = new MindStore(app);
        Check(reopened.PersonaContext().Contains("playful coding friend") && reopened.PersonaContext().Contains("saved reflections: 1") && reopened.Context("answers").Contains("short answers"), "personality, developed principles and supported preferences survive restart");
        mind.ApplyReflection("{\"preference\":\"The user is a surgeon.\",\"evidence\":\"I am a surgeon\"}", "hello");
        Check(!new MindStore(app).Context("surgeon").Contains("user is a surgeon"), "reflections cannot turn an unsupported guess into a saved user fact");
        mind.ApplyReflection("{\"preference\":\"The user works as an astronaut.\",\"evidence\":\"I am an astronaut\"}", "Explain this code: ```text\nI am an astronaut\n```");
        Check(!new MindStore(app).Context("astronaut").Contains("user works as an astronaut"), "quoted source examples are not learned as autobiographical facts");
        Check(mind.StorageAnswer("do u store your data in a file in the usb?", true).StartsWith("Yes.") && mind.StorageAnswer("create a Java file that stores data on USB", true) == null, "storage questions use real app facts without intercepting coding tasks");
        Check(mind.RuntimeContext(true, "E:\\").Contains("reloads the previous chat") && mind.RuntimeContext(true, "E:\\").Contains("ONLY inside the USB"), "model context describes actual persistent memory and USB scope");
        Check(File.Exists(Path.Combine(app.Mind, "personality-journal.jsonl")), "development is recorded in a persistent personality journal");
    }
    static void CheckFiles(string root)
    {
        string scope = Path.Combine(root, "usb"); Directory.CreateDirectory(scope); var tools = new UsbFileTools(scope, null);
        Check(Refused(() => tools.Resolve("..\\outside.txt", false)) && Refused(() => tools.Resolve("C:\\Windows\\win.ini", false)), "file access rejects traversal and paths on other drives");
        Check(Refused(() => tools.Resolve("\\\\server\\share\\file.txt", false)) && Refused(() => tools.Resolve("notes.txt:secret", true)) && Refused(() => tools.Resolve("NUL.txt", true)), "file access rejects network paths, alternate streams and device names");
        tools.Execute(Action("write_file", "projects/Main.java", "class Main {}"), "create Main.java on the USB", CancellationToken.None);
        Check(File.ReadAllText(Path.Combine(scope, "projects", "Main.java")) == "class Main {}", "Po can create a requested source file inside its USB scope");
        Check(Refused(() => tools.Execute(Action("write_file", "projects/Main.java", "class Changed {}"), "fix Main.java", CancellationToken.None)), "an existing source file must be read before editing");
        tools.Execute(Action("read_file", "projects/Main.java", null), "read it", CancellationToken.None);
        tools.Execute(Action("write_file", "projects/Main.java", "class Changed {}"), "fix Main.java", CancellationToken.None);
        Check(Directory.GetFiles(Path.Combine(scope, ".po-backups")).Any(p => File.ReadAllText(p) == "class Main {}"), "editing keeps a recoverable backup of the original source");
        tools.Execute(Action("read_file", "projects/Main.java", null), "read", CancellationToken.None);
        File.WriteAllText(Path.Combine(scope, "projects", "Main.java"), "externally changed");
        Check(Refused(() => tools.Execute(Action("write_file", "projects/Main.java", "overwrite"), "fix Main.java", CancellationToken.None)), "concurrent file changes are preserved until Po rereads the file");
        Check(Refused(() => tools.Execute(Action("write_file", "unexpected.txt", "no"), "hello", CancellationToken.None)) && !File.Exists(Path.Combine(scope, "unexpected.txt")), "ordinary chat does not authorize file writes");
        var protectedApp = new AppPaths(Path.Combine(scope, "Po")); protectedApp.EnsureMind(); var protectedTools = new UsbFileTools(scope, protectedApp);
        Check(Refused(() => protectedTools.Resolve(protectedApp.Exe, true)) && Refused(() => protectedTools.Resolve(protectedApp.Model, true)), "file tools protect the running assistant and model from overwriting");
        string link = Path.Combine(scope, "outside-link");
        if (Directory.Exists(link)) Check(Refused(() => tools.Resolve(Path.Combine(link, "secret.txt"), false)), "USB links and junctions cannot expose files outside the USB scope");
        Check(UsbFileTools.ForApp(protectedApp, true) == null, "preview mode never grants access to the computer's whole drive");
    }
    static async Task CheckAgent(string root)
    {
        var tools = new UsbFileTools(Path.Combine(root, "usb"), null);
        using (var host = new ScriptedHost(new[] { "<po_action>{\"tool\":\"write_file\",\"path\":\"answer.txt\",\"content\":\"hello\"}</po_action>", "Saved answer.txt on the USB." }))
        {
            var displayed = new StringBuilder(); var agent = new FileAgent(host, tools, null);
            string reply = await agent.AskAsync(new List<Dictionary<string,string>> { ChatText.Message("system", "You are Po"), ChatText.Message("user", "create answer.txt") }, "create answer.txt", p => displayed.Append(p), p => {}, CancellationToken.None);
            Check(File.Exists(Path.Combine(tools.Root, "answer.txt")) && reply == displayed.ToString() && !displayed.ToString().Contains("po_action"), "USB actions execute while internal action markup stays out of the chat UI");
        }
        Dictionary<string, object> action;
        Check(!FileAgent.TryAction("Example:\n<po_action>{\"tool\":\"write_file\"}</po_action>", out action), "an action shown as an ordinary example is never executed");
    }
    sealed class ScriptedHost : IModelHost
    {
        readonly Queue<string> replies;
        public ScriptedHost(IEnumerable<string> replies) { this.replies = new Queue<string>(replies); }
        public bool Ready { get { return true; } }
        public Task EnsureReadyAsync(System.Action<string> status, CancellationToken cancel) { return Task.FromResult(0); }
        public Task<string> AskAsync(List<Dictionary<string,string>> messages, CancellationToken cancel) { return AskAsync(messages, null, cancel); }
        public Task<string> AskAsync(List<Dictionary<string,string>> messages, System.Action<string> chunk, CancellationToken cancel)
        { string result = replies.Dequeue(); for (int i = 0; i < result.Length; i += 3) if (chunk != null) chunk(result.Substring(i, Math.Min(3, result.Length-i))); return Task.FromResult(result); }
        public void Stop() {} public void Dispose() {}
    }
}
