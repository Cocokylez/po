using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Interop;
using System.Windows.Threading;
using W = System.Windows;
using C = System.Windows.Controls;
using D = System.Windows.Documents;
using M = System.Windows.Media;
using F = System.Windows.Forms;

namespace UsbCoder
{
    public static class TrayIcon
    {
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
        // A small green rounded square with "Po", drawn at runtime so no icon file is needed.
        public static System.Drawing.Icon Create()
        {
            try
            {
                using (var bmp = new System.Drawing.Bitmap(32, 32))
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    using (var path = new System.Drawing.Drawing2D.GraphicsPath())
                    using (var fill = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(47, 125, 91)))
                    using (var font = new System.Drawing.Font("Segoe UI", 13f, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Pixel))
                    using (var format = new System.Drawing.StringFormat { Alignment = System.Drawing.StringAlignment.Center, LineAlignment = System.Drawing.StringAlignment.Center })
                    {
                        int r = 9; path.AddArc(1, 1, r * 2, r * 2, 180, 90); path.AddArc(30 - r * 2, 1, r * 2, r * 2, 270, 90); path.AddArc(30 - r * 2, 30 - r * 2, r * 2, r * 2, 0, 90); path.AddArc(1, 30 - r * 2, r * 2, r * 2, 90, 90); path.CloseFigure();
                        g.FillPath(fill, path); g.DrawString("Po", font, System.Drawing.Brushes.White, new System.Drawing.RectangleF(0, 1, 32, 32), format);
                    }
                    IntPtr handle = bmp.GetHicon();
                    try { return (System.Drawing.Icon)System.Drawing.Icon.FromHandle(handle).Clone(); } finally { DestroyIcon(handle); }
                }
            }
            catch { return System.Drawing.SystemIcons.Application; }
        }
    }
    public sealed class ChatWindow : W.Window
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        readonly AppPaths paths;
        readonly IModelHost host;
        readonly StorageQueue storage;
        readonly DeferredSaves saves;
        readonly Task<AppSession> initialization;
        readonly ClipboardWorker clipboard;
        readonly PoView view;
        readonly C.ContextMenu menu;
        readonly F.NotifyIcon tray;
        readonly DispatcherTimer ticker;
        readonly Stopwatch elapsed = new Stopwatch();
        readonly bool preview, nativeIntegration;
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        readonly IdleReflectionQueue pendingReflection = new IdleReflectionQueue();
        AppSession session;
        UserSettings settings = new UserSettings();
        Task warmup, reflection = Task.FromResult(0), stoppingModel = Task.FromResult(0), pendingSave = Task.FromResult(0);
        CancellationTokenSource work, reflectionCancel, warmupCancel;
        HwndSource source;
        ModifierShortcut shortcut;
        ReplyBuffer activeReply;
        D.Run streamRun;
        int streamVersion;
        string lastAnswer = "", phase = "Ready", postedStatus, attachment = "", attachmentName = "";
        bool busy, closing, firstFrame, keepReplyOpen, sessionApplied, waitingToClose, allowClose;
        public Task Initialization { get { return initialization; } }
        public bool SessionReady { get { return sessionApplied; } }

        public ChatWindow(AppPaths paths, IModelHost host, bool preview, bool nativeIntegration = true, StorageQueue storage = null, Action<string> copyText = null, DeferredSaves saves = null)
        {
            this.paths = paths; this.host = host; this.preview = preview; this.nativeIntegration = nativeIntegration;
            this.storage = storage ?? new StorageQueue(); this.saves = saves ?? new DeferredSaves();
            clipboard = new ClipboardWorker(copyText ?? new Action<string>(text => new WindowsClipboardSink().SetText(text)));
            Title = "Po"; Width = PoView.DefaultWidth; SizeToContent = W.SizeToContent.Height;
            MinWidth = PoView.MinimumWidth; MinHeight = PoView.MinimumHeight; UseLayoutRounding = true; WindowStartupLocation = W.WindowStartupLocation.CenterScreen;
            WindowStyle = W.WindowStyle.None; AllowsTransparency = true; Background = M.Brushes.Transparent;
            ResizeMode = W.ResizeMode.CanResize;
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new W.Thickness(4), GlassFrameThickness = new W.Thickness(0), CornerRadius = new W.CornerRadius(0), UseAeroCaptionButtons = false }); ShowInTaskbar = false; FontFamily = new M.FontFamily("Segoe UI");
            view = new PoView(); Content = view;
            view.Input.TextChanged += delegate { pendingReflection.Touch(DateTime.UtcNow); };
            view.Input.PreviewKeyDown += async delegate(object sender, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key == System.Windows.Input.Key.Enter && (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) == 0)
                { e.Handled = true; if (!busy) await SendAsync(); }
                else if (e.Key == System.Windows.Input.Key.Escape)
                { e.Handled = true; if (busy) CancelCurrentWork(); else HideToTray(); }
            };
            menu = new C.ContextMenu { Background = PoView.Surface, Foreground = PoView.Light, BorderBrush = PoView.Line };
            BuildMenu(false); view.Bar.ContextMenu = menu; view.Input.ContextMenu = menu; view.Grip.ContextMenu = menu; view.OutputScroll.ContextMenu = menu;
            if (nativeIntegration)
            {
                var trayMenu = new F.ContextMenuStrip();
                trayMenu.Items.Add("Show Po", null, delegate { Dispatcher.BeginInvoke(new Action(Reveal)); });
                trayMenu.Items.Add("Quit Po", null, delegate { Dispatcher.BeginInvoke(new Action(Close)); });
                tray = new F.NotifyIcon { Icon = TrayIcon.Create(), Text = preview ? "Po - preview" : "Po", ContextMenuStrip = trayMenu, Visible = true };
                tray.DoubleClick += delegate { Dispatcher.BeginInvoke(new Action(Reveal)); };
            }
            ticker = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
            ticker.Tick += delegate
            {
                string status = Interlocked.Exchange(ref postedStatus, null); if (status != null) SetStatus(status);
                if (busy) view.Phase(phase, (int)elapsed.Elapsed.TotalSeconds);
                else { view.Phase(this.saves.Delayed ? "USB save pending; chat is ready" : phase, 0); }
                FlushReplyPreview(); ReflectionBatch batch;
                if (!closing && session != null && !preview && settings.Remember && reflection.IsCompleted && pendingReflection.TryTake(DateTime.UtcNow, busy, out batch)) BeginReflection(batch);
            }; ticker.Start();
            SourceInitialized += delegate
            {
                source = (HwndSource)W.PresentationSource.FromVisual(this); source.AddHook(WindowHook);
                
                if (nativeIntegration)
                {
                    RegisterHotKey(source.Handle, 902, 0x0001 | 0x0002 | 0x4000, (uint)F.Keys.Space);
                    shortcut = new ModifierShortcut(delegate { Dispatcher.BeginInvoke(new Action(delegate { if (!closing) { if (IsVisible) HideToTray(); else Reveal(); } })); });
                }
            };
            StateChanged += delegate { if (WindowState == W.WindowState.Minimized) HideToTray(); };
            SizeChanged += delegate { FitToScreen(); };
            Closing += async delegate(object sender, System.ComponentModel.CancelEventArgs e)
            {
                if (allowClose || (pendingSave.IsCompleted && !this.saves.Pending)) return;
                e.Cancel = true; if (waitingToClose) return; waitingToClose = true; SetStatus("Finishing save");
                var flush = FlushSavesAsync(); await Task.WhenAny(flush, Task.Delay(5000)); waitingToClose = false;
                if (!flush.IsCompleted) { Reveal(); ShowError("USB saving is still pending. Keep Po open until saving finishes; you can continue chatting."); return; }
                allowClose = true; if (!closing) Close();
            };
            Closed += delegate
            {
                closing = true; ticker.Stop(); BackgroundWork.Cancel(lifetime); BackgroundWork.Cancel(work); BackgroundWork.Cancel(reflectionCancel); BackgroundWork.Cancel(warmupCancel);
                QueueModelStop(); clipboard.Dispose(); view.Dispose();
                if (source != null && nativeIntegration) UnregisterHotKey(source.Handle, 902); if (shortcut != null) shortcut.Dispose();
                if (tray != null) { tray.Visible = false; tray.Dispose(); }
            };
            Loaded += delegate { Reveal(); };
            ContentRendered += async delegate
            {
                if (firstFrame || closing) return;
                firstFrame = true; Reveal(); StartupDiagnostics.Write("Chat bar rendered"); await InitializeWindowAsync();
            };
            view.SetExpanded(false, false); SetStatus("Loading saved data");
            // No drive inspection, JSON parsing or USB flushing in the UI constructor.
            initialization = this.storage.Run(() => new AppSession(paths, host, preview, this.storage, this.saves), lifetime.Token);
        }
        async Task InitializeWindowAsync()
        {
            try
            {
                var loaded = await initialization; if (closing) return;
                ApplySession(loaded);
                if (!busy) SetStatus("Ready");
                if (!preview)
                {
                    BackgroundWork.Observe(Task.Run((Action)Updates.CleanTemp));
                    string notice = await storage.Run(() => Updates.TakeNotice(paths.Mind));
                    if (notice != null && !closing) view.ShowOutput(notice);
                }
                // A fresh install has no engine or model yet, and a USB from Po 1.9 has no new engine, so Po
                // offers the download straight away.
                if (!preview && !busy && host is ModelHost && !paths.HasModel)
                {
                    await DownloadAsync();
                    if (!closing && !busy && !paths.HasModel) { modelHint = true; view.ShowOutput((paths.HasAnyModel ? "Po needs its new engine." : "Po has no model yet.") + " Right-click > Coding model... to download it (internet needed once)."); }
                }
                else if (!preview && !busy) StartWarmup();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!closing) ShowError(ex.Message); }
        }
        void ApplySession(AppSession loaded)
        {
            if (sessionApplied || closing) return;
            session = loaded; settings = loaded.InitialSettings; Topmost = settings.OnTop; BuildMenu(true); sessionApplied = true;
            if (!busy && loaded.InitialReply.Length > 0) { lastAnswer = loaded.InitialReply; RenderAnswer(lastAnswer); view.SetReplyAvailable(true); }
            if (!string.IsNullOrEmpty(loaded.Warning)) ShowError(loaded.Warning);
        }
        void BuildMenu(bool ready)
        {
            menu.Items.Clear();
            ActionItem("Paste", delegate { view.Input.Paste(); view.Input.Focus(); }, false, true); ActionItem("Stop", CancelCurrentWork, true, true);
            Item("Attach a file...", AttachFileAsync, false, ready); Item("New chat", () => RunCommandAsync("/new"), false, ready);
            Item("Copy reply", CopyAnswerAsync, true, ready); Item("Save last answer as a good example", MarkGoodAsync, false, ready);
            menu.Items.Add(new C.Separator());
            Toggle("Auto-copy replies", settings.AutoCopy, value => settings.AutoCopy = value, ready);
            Toggle("Copy code only", settings.CodeOnly, value => settings.CodeOnly = value, ready);
            Toggle("Keep on top", settings.OnTop, delegate(bool value) { settings.OnTop = value; Topmost = value; }, ready);
            Toggle("Learn from our conversations", settings.Remember, delegate(bool value) { settings.Remember = value; if (!value) { pendingReflection.Clear(); BackgroundWork.Cancel(reflectionCancel); } }, ready);
            Item("Memory and personality", () => RunCommandAsync("/memory"), false, ready);
            Item("Open mind folder", () => OpenFolderAsync(paths.Mind), false, ready); Item("Open saved replies", () => OpenFolderAsync(paths.Outputs), false, ready);
            ActionItem("Remove attached file", delegate { attachment = ""; attachmentName = ""; view.SetAttachment(""); }, false, ready);
            menu.Items.Add(new C.Separator()); Item("Coding model...", DownloadAsync, false, ready); Item("Check for updates...", CheckUpdatesAsync, false, ready); Item("Open Po when USB is plugged in...", EnableHelperAsync, false, ready);
            Item("Stop opening Po on plug-in", () => RunOperationAsync(async token => { await BackgroundWork.WaitAsync(Task.Run((Action)UsbWatcher.Disable, token), token); SetStatus("Plug-in opening turned off"); }), false, ready);
            menu.Items.Add(new C.Separator()); ActionItem("Hide Po", HideToTray, true, true); ActionItem("Quit Po", Close, true, true);
        }
        void Toggle(string label, bool initial, Action<bool> changed, bool enabled)
        {
            var item = new C.MenuItem { Header = label, IsCheckable = true, IsChecked = initial, IsEnabled = enabled };
            item.Click += async delegate
            {
                try { changed(item.IsChecked); var snapshot = SnapshotSettings(); var current = session; await BackgroundWork.WaitAsync(storage.Run(() => current.SaveSettings(snapshot)), lifetime.Token); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { ShowError(ex.Message); }
            }; menu.Items.Add(item);
        }
        UserSettings SnapshotSettings()
        { return new UserSettings { AutoCopy = settings.AutoCopy, CodeOnly = settings.CodeOnly, OnTop = settings.OnTop, SolidBackground = settings.SolidBackground, Remember = settings.Remember }; }
        void Item(string label, Func<Task> action, bool allowBusy, bool enabled)
        {
            var item = new C.MenuItem { Header = label, IsEnabled = enabled };
            item.Click += async delegate { if (closing || (busy && !allowBusy)) return; try { await action(); } catch (Exception ex) { ShowError(ex.Message); } }; menu.Items.Add(item);
        }
        void ActionItem(string label, Action action, bool allowBusy, bool enabled)
        { Item(label, delegate { action(); return Task.FromResult(0); }, allowBusy, enabled); }
        void FitToScreen()
        { if (!IsLoaded) return; var point = WindowPlacement.VisiblePosition(Left, Top, ActualWidth, ActualHeight, W.SystemParameters.WorkArea); Left = point.X; Top = point.Y; }
        void SetStatus(string text) { if (!closing) { phase = text; view.Phase(text, (int)elapsed.Elapsed.TotalSeconds); } }
        void PostStatus(string text) { Interlocked.Exchange(ref postedStatus, text); }
        void SetBusy(bool value) { busy = value; view.SetBusy(value, work != null); }
        D.Paragraph errorBlock;
        void ShowError(string text)
        {
            if (closing) return; SetStatus(text); StartupDiagnostics.Write("Action failed: " + text);
            if (errorBlock != null) view.Transcript.Document.Blocks.Remove(errorBlock);
            errorBlock = new D.Paragraph(new D.Run(text)) { Foreground = PoView.ErrorText, FontSize = 12 }; view.Transcript.Document.Blocks.Add(errorBlock); view.SetReplyAvailable(true); view.SetExpanded(true, true); view.ShowNotice(text, true);
        }
        Task OpenFolderAsync(string path)
        { return Task.Run(() => { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true }); }); }
        void HideToTray() { Hide(); ShowInTaskbar = false; }
        public void Reveal()
        {
            if (closing) return; ShowInTaskbar = false; WindowState = W.WindowState.Normal; if (!IsVisible) Show(); FitToScreen();
            if (nativeIntegration) { if (source != null) { ShowWindow(source.Handle, 9); SetForegroundWindow(source.Handle); } Topmost = true; Activate(); Topmost = settings.OnTop; view.Input.Focus(); }
        }
        IntPtr WindowHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        { if (message == 0x0312 && wParam.ToInt32() == 902) { if (IsVisible && IsActive) HideToTray(); else Reveal(); handled = true; } return IntPtr.Zero; }
        D.Paragraph Paragraph(string text, bool code)
        { return new D.Paragraph(new D.Run(text)) { Margin = new W.Thickness(0, 0, 0, 9), FontFamily = code ? new M.FontFamily("Consolas") : FontFamily, FontSize = code ? 11 : 12, Foreground = code ? PoView.CodeText : PoView.Light, Background = code ? PoView.Subtle : null, Padding = code ? new W.Thickness(8, 6, 8, 6) : new W.Thickness(0), LineHeight = 17 }; }
        void RenderAnswer(string complete)
        {
            string answer = ReplyBuffer.Clip(complete); view.Transcript.Document.Blocks.Clear(); int start = 0, segments = 0;
            foreach (Match match in Regex.Matches(answer, @"(?m)^[ \t]*```([^\r\n]*)\r?\n([\s\S]*?)^[ \t]*```[ \t]*(?:\r?$)"))
            {
                if (++segments > 32) break;
                string prose = answer.Substring(start, match.Index - start).Trim(); if (prose.Length > 0) view.Transcript.Document.Blocks.Add(Paragraph(prose, false));
                view.Transcript.Document.Blocks.Add(Paragraph(match.Groups[2].Value.TrimEnd('\r', '\n'), true)); start = match.Index + match.Length;
            }
            string tail = answer.Substring(start).Trim(); if (tail.Length > 0) view.Transcript.Document.Blocks.Add(Paragraph(tail, false));
        }
        void FlushReplyPreview()
        {
            var buffer = activeReply; if (buffer == null || !buffer.HasText) return;
            if (!view.HasReply) view.SetReplyAvailable(true); if (keepReplyOpen && !view.ReplyExpanded) view.SetExpanded(true, true);
            if (!view.ReplyExpanded) return; string text; if (!buffer.Preview(ref streamVersion, out text)) return;
            streamRun.Text = text; view.ShowOutput(text); view.Transcript.ScrollToEnd();
        }
        public void CancelCurrentWork() { if (work != null) { SetStatus("Stopping"); BackgroundWork.Cancel(work); } }
        async Task RunOperationAsync(Func<CancellationToken, Task> action)
        {
            if (busy || closing) return;
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); work = cancellation; elapsed.Restart(); SetBusy(true);
            try { await action(cancellation.Token); }
            catch (Exception ex)
            {
                if (!closing)
                {
                    if (activeReply != null && activeReply.HasText)
                    {
                        lastAnswer = activeReply.FullText; RenderAnswer(lastAnswer); view.SetReplyAvailable(true);
                        var incomplete = lastAnswer; var current = session; if (current != null) { try { BackgroundWork.Observe(storage.Run(() => current.Incomplete(incomplete))); } catch { } }
                    }
                    if (ex is TimeoutException && !(ex is StorageWaitException)) QueueModelStop();
                    if (cancellation.IsCancellationRequested) SetStatus("Stopped"); else ShowError(ex.Message);
                }
            }
            finally { activeReply = null; streamRun = null; elapsed.Stop(); if (work == cancellation) work = null; if (!closing) { SetBusy(false); view.Input.Focus(); } BackgroundWork.Finish(cancellation); }
        }
        async Task<AppSession> SessionAsync(CancellationToken token)
        { var ready = await BackgroundWork.WaitAsync(initialization, token); ApplySession(ready); return ready; }
        public Task SendAsync()
        {
            string question = view.Input.Text.Trim(); if (question.Length == 0) return Task.FromResult(0);
            return RunOperationAsync(async token =>
            {
                keepReplyOpen = true; view.Transcript.Document.Blocks.Clear(); errorBlock = null; view.SetReplyAvailable(false); lastAnswer = "";
                var current = await SessionAsync(token);
                if (await CommandAsync(current, question, token)) { view.Input.Clear(); return; }
                await CancelReflectionAsync(token); token.ThrowIfCancellationRequested(); SetStatus("Reading memory");
                var selectedText = attachment; var selectedName = attachmentName; bool remember = settings.Remember;
                var prepared = await BackgroundWork.WaitAsync(storage.Run(() => current.Prepare(question, selectedText, selectedName, remember), token), token);
                view.Badge = prepared.Learned ? "learned from you \u2713" : "";
                if (prepared.Reaction == Reaction.Liked || prepared.Reaction == Reaction.Disliked || prepared.Reaction == Reaction.BuildsOn)
                    pendingReflection.React(prepared.Reaction.ToString().ToLowerInvariant(), question);
                
                var buffer = new ReplyBuffer(); activeReply = buffer; streamVersion = 0;
                streamRun = new D.Run(); view.Transcript.Document.Blocks.Add(new D.Paragraph(streamRun) { FontFamily = new M.FontFamily("Consolas"), FontSize = 12, LineHeight = 19, Margin = new W.Thickness(0) });
                string answer = prepared.KnownReply;
                if (answer == null)
                {
                    var starting = warmup; warmup = null; var stop = stoppingModel;
                    var generation = Task.Run(async delegate
                    {
                        if (starting != null) await StartupLatch.WaitAsync(starting, token); await StartupLatch.WaitAsync(stop, token);
                        await host.EnsureReadyAsync(PostStatus, token); PostStatus("Po is working");
                        return await current.Agent.AskAsync(prepared.Messages, question, buffer.Append, PostStatus, token, prepared.Greeting, prepared.UseFileTools);
                    }, token);
                    BackgroundWork.Observe(generation); await StartupLatch.WaitAsync(generation, token); answer = await generation;
                }
                token.ThrowIfCancellationRequested(); if (closing) return;
                activeReply = null; RenderAnswer(answer); view.ShowOutput(answer); lastAnswer = answer; view.SetReplyAvailable(true); if (keepReplyOpen) view.SetExpanded(true, true);
                // Commit to the live session before accepting another turn. This task
                // only captures save payloads; physical USB writes never hold it.
                var save = storage.Run(() => current.Commit(prepared, answer)); pendingSave = save;
                if (settings.AutoCopy) await CopyAnswerAsync(false);
                await BackgroundWork.WaitAsync(save, token); if (closing) return;
                view.Input.Clear(); attachment = ""; attachmentName = ""; view.SetAttachment(""); SetStatus("Ready");
                if (settings.Remember && !preview) pendingReflection.Schedule(question, answer, DateTime.UtcNow);
            });
        }
        Task RunCommandAsync(string command)
        { return RunOperationAsync(async token => { var current = await SessionAsync(token); await CancelReflectionAsync(token); await CommandAsync(current, command, token); }); }
        async Task<bool> CommandAsync(AppSession current, string command, CancellationToken token)
        {
            if (command.Equals("/memory", StringComparison.OrdinalIgnoreCase))
            { string overview = await BackgroundWork.WaitAsync(storage.Run<string>(current.Overview, token), token); RenderAnswer(overview); view.SetReplyAvailable(true); view.SetExpanded(true, true); return true; }
            if (command.StartsWith("/remember ", StringComparison.OrdinalIgnoreCase))
            { await BackgroundWork.WaitAsync(storage.Run(() => current.Remember(command.Substring(10)), token), token); SetStatus("Remembered"); return true; }
            if (command.StartsWith("/forget ", StringComparison.OrdinalIgnoreCase))
            { await BackgroundWork.WaitAsync(storage.Run(() => current.Forget(command.Substring(8)), token), token); SetStatus("Memory updated"); return true; }
            if (command.Equals("/new", StringComparison.OrdinalIgnoreCase))
            { await BackgroundWork.WaitAsync(storage.Run(current.NewChat, token), token); lastAnswer = ""; view.Transcript.Document.Blocks.Clear(); view.ShowOutput(""); view.SetReplyAvailable(false); attachment = ""; attachmentName = ""; view.SetAttachment(""); SetStatus("New chat"); return true; }
            return false;
        }
        async Task AttachFileAsync()
        {
            if (busy || session == null) return;
            var choose = new Microsoft.Win32.OpenFileDialog { Title = "Attach a USB text file", Filter = "Source and text|*.java;*.py;*.js;*.jsx;*.ts;*.tsx;*.cs;*.c;*.cpp;*.h;*.html;*.css;*.sql;*.json;*.xml;*.md;*.txt;*.yml;*.yaml|All files|*.*" };
            if (session.FileRoot != null) choose.InitialDirectory = session.FileRoot; if (choose.ShowDialog(this) != true) return; string file = choose.FileName;
            await RunOperationAsync(async token => { var current = await SessionAsync(token); var selected = await BackgroundWork.WaitAsync(Task.Run(() => current.Attach(file), token), token); attachment = selected[0]; attachmentName = selected[1]; view.SetAttachment(attachmentName); });
        }
        async Task MarkGoodAsync()
        {
            var current = session; if (current == null || lastAnswer.Length == 0) return;
            bool saved = await BackgroundWork.WaitAsync(storage.Run<bool>(() => current.MarkLastGood()), lifetime.Token);
            view.Flash(saved ? "Saved as a good example \u2713" : "Nothing to save yet");
        }
        public void CopyAnswer() { BackgroundWork.Observe(CopyAnswerAsync()); }
        public Task CopyAnswerAsync() { return CopyAnswerAsync(true); }
        // Auto-copy after each reply is silent; only a copy you ask for shows a brief note.
        async Task CopyAnswerAsync(bool announce)
        {
            if (lastAnswer.Length == 0 || closing) return; string answer = lastAnswer; bool codeOnly = settings.CodeOnly;
            try { var token = work == null ? lifetime.Token : work.Token; string text = await Task.Run(() => ChatText.ForClipboard(answer, codeOnly)); await BackgroundWork.WaitAsync(clipboard.CopyAsync(text), token, 2000); if (!closing && announce && !busy) view.Flash("Copied \u2713"); }
            catch (OperationCanceledException) { }
            catch (Exception) { if (!closing) ShowError("Clipboard is busy. Right-click > Copy reply to try again."); }
        }
        async Task FlushSavesAsync() { await pendingSave; await storage.Run(() => 0); await saves.FlushAsync(); }
        void QueueModelStop() { stoppingModel = Task.Run(() => host.Stop()); BackgroundWork.Observe(stoppingModel); }
        void ObserveWarmup(Task task)
        {
            task.ContinueWith(t => { var error = t.Exception.GetBaseException(); StartupDiagnostics.Write("Model preload failed: " + error); if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(delegate { if (closing) return; if (warmup == task) warmup = null; if (!busy) ShowError(error.Message); })); }, TaskContinuationOptions.OnlyOnFaulted);
        }
        async Task CancelReflectionAsync(CancellationToken token)
        {
            BackgroundWork.Cancel(reflectionCancel); if (reflection.IsCompleted) { await reflection; return; }
            if (await Task.WhenAny(reflection, Task.Delay(750, token)) == reflection) await reflection;
            else { token.ThrowIfCancellationRequested(); QueueModelStop(); await StartupLatch.WaitAsync(stoppingModel, token); }
        }
        void BeginReflection(ReflectionBatch batch)
        { reflectionCancel = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); reflection = ReflectAsync(batch, reflectionCancel); BackgroundWork.Observe(reflection); }
        async Task ReflectAsync(ReflectionBatch batch, CancellationTokenSource cancellation)
        {
            try
            {
                var current = session; var token = cancellation.Token; string persona = await BackgroundWork.WaitAsync(storage.Run<string>(current.Persona, token), token);
                string question = batch.Question, answer = batch.Answer;
                // The reaction is the user's own words, so it can back a learned preference.
                string evidence = question + (batch.Reaction.Length > 0 ? "\n" + batch.Reaction : "");
                var messages = FileAgent.ReflectionMessages(question, answer, persona, batch.Reaction);
                string result = await Task.Run(async delegate { if (!host.Ready) return null; var reflector = host as IReflectionHost; return reflector == null ? await host.AskAsync(messages, token) : await reflector.ReflectAsync(messages, token); }, token);
                if (!closing && settings.Remember && !token.IsCancellationRequested && result != null) await BackgroundWork.WaitAsync(storage.Run(() => current.Reflect(result, evidence), token), token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { StartupDiagnostics.Write("Reflection skipped: " + ex.Message); }
            finally { if (reflectionCancel == cancellation) reflectionCancel = null; cancellation.Dispose(); }
        }
        async Task EnableHelperAsync()
        {
            if (busy || preview) return;
            if (W.MessageBox.Show(this, "Open Po automatically whenever this USB is plugged into this PC?\n\nA small helper runs on this Windows account and only opens the exact Po on your enrolled USB. You can turn it off from the Po menu or the helper's tray icon.", "Po plug-in", W.MessageBoxButton.YesNo, W.MessageBoxImage.Question) != W.MessageBoxResult.Yes) return;
            await RunOperationAsync(async token => { await Task.Run(() => UsbWatcher.InstallAsync(paths), token); SetStatus("Done - Po opens next time you plug in"); });
        }
        bool modelHint;
        void StartWarmup()
        {
            if (closing || (warmup != null && !warmup.IsCompleted)) return;
            warmupCancel = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); var token = warmupCancel.Token;
            warmup = Task.Run(async delegate { await stoppingModel; if (paths.HasModel) await host.EnsureReadyAsync(PostStatus, token); }, token);
            ObserveWarmup(warmup);
        }
        // Right-click > Check for updates...: the only time Po contacts GitHub, and only on request.
        async Task CheckUpdatesAsync()
        {
            if (busy) return;
            ReleaseInfo release = null; bool checkedOnline = false;
            await RunOperationAsync(async token => { SetStatus("Checking for updates"); release = await Updates.LatestAsync(token); checkedOnline = true; });
            if (closing || !checkedOnline) return;
            var current = Updates.Current;
            if (release == null || !Updates.IsNewer(release.Version, current))
            { W.MessageBox.Show(this, "You have the newest Po (" + Updates.Show(current) + ").", "Po", W.MessageBoxButton.OK, W.MessageBoxImage.Information); return; }
            if (W.MessageBox.Show(this, "Po " + Updates.Show(release.Version) + " is available. You have " + Updates.Show(current) + ".\n\nDownload it from GitHub and update now? Po closes and opens again; your chats, memory and models stay.",
                "Update Po", W.MessageBoxButton.YesNo, W.MessageBoxImage.Question) != W.MessageBoxResult.Yes) return;
            string downloaded = null, exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
            await RunOperationAsync(async token => { downloaded = await Updates.DownloadAsync(release, exe, new Progress<string>(SetStatus), token); });
            if (closing || downloaded == null) return;
            Updates.StartFinish(downloaded, exe, Process.GetCurrentProcess().Id);
            SetStatus("Updating"); Close();
        }
        async Task DownloadAsync()
        {
            if (busy) return;
            var choice = ModelSetupWindow.Ask(this, paths);
            if (choice == null) return;
            await RunOperationAsync(async token => { await CancelReflectionAsync(token); BackgroundWork.Cancel(warmupCancel); warmup = null; QueueModelStop(); await StartupLatch.WaitAsync(stoppingModel, token); await Task.Run(() => Downloads.SetupAsync(paths, choice, new WorkerProgress(PostStatus), token), token); SetStatus("Model ready"); });
            if (!closing && paths.HasModel) { if (modelHint) { modelHint = false; view.ShowOutput(""); } StartWarmup(); }
        }
    }
}
