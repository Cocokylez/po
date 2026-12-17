using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace UsbCoder
{
    // Po installs itself. The downloaded USB-Coder.exe, opened from this PC's Windows drive (say the
    // Downloads folder) and not from inside a Po folder, copies itself into <USB>\USB-Coder and starts
    // from there; that copy then offers to download the engine and models (ModelSetupWindow).
    public static class Installer
    {
        public const string FolderName = "USB-Coder";
        public static string SystemRoot { get { return Path.GetPathRoot(Environment.SystemDirectory); } }
        public static bool ShouldOffer(string root)
        {
            string full = Path.GetFullPath(root);
            if (!string.Equals(Path.GetPathRoot(full), SystemRoot, StringComparison.OrdinalIgnoreCase)) return false;
            var po = new AppPaths(full);
            return !Directory.Exists(po.Mind) && !Directory.Exists(Path.Combine(full, "models")) && !File.Exists(po.Runtime) && !File.Exists(po.OldRuntime);
        }
        public sealed class Target
        {
            public string Root, Label, Format; public bool Removable; public long Free;
            public bool Fat32 { get { return string.Equals(Format, "FAT32", StringComparison.OrdinalIgnoreCase) || string.Equals(Format, "FAT", StringComparison.OrdinalIgnoreCase); } }
            public override string ToString()
            {
                string name = string.IsNullOrWhiteSpace(Label) ? (Removable ? "USB drive" : "Drive") : Label;
                return Root.TrimEnd('\\') + "   " + name + "   (" + Gb(Free) + " free" + (Removable ? "" : ", not a USB stick") + ")";
            }
        }
        public static string Gb(long bytes) { return (bytes / 1e9).ToString("0.0", CultureInfo.InvariantCulture) + " GB"; }
        // Every ready drive except the Windows one, USB sticks first. USB SSDs report as fixed drives,
        // so those are listed too, marked "not a USB stick".
        public static List<Target> Drives()
        {
            var list = new List<Target>();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    // Type first: asking a network or CD drive whether it's ready can stall the window.
                    if (d.DriveType != DriveType.Removable && d.DriveType != DriveType.Fixed) continue;
                    if (string.Equals(d.Name, SystemRoot, StringComparison.OrdinalIgnoreCase) || !d.IsReady) continue;
                    list.Add(new Target { Root = d.Name, Label = d.VolumeLabel, Format = d.DriveFormat, Removable = d.DriveType == DriveType.Removable, Free = d.AvailableFreeSpace });
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return list.OrderBy(t => t.Removable ? 0 : 1).ThenBy(t => t.Root, StringComparer.OrdinalIgnoreCase).ToList();
        }
        // Copies this exe into <drive>\USB-Coder and returns the installed exe's path. Models, memory
        // and settings already in that folder stay, so installing again updates Po in place.
        public static string Install(string sourceExe, string driveRoot)
        {
            string folder = Path.Combine(driveRoot, FolderName), exe = Path.Combine(folder, "USB-Coder.exe");
            AppPaths.AssertLocalDirectory(folder);
            Directory.CreateDirectory(folder);
            if (string.Equals(Path.GetFullPath(sourceExe), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase)) return exe;
            try { File.Copy(sourceExe, exe, true); }
            catch (IOException ex)
            {
                if (File.Exists(exe)) throw new IOException("Po is open from that drive. Quit it there (right-click > Quit Po), then install again.", ex);
                throw new IOException("Po could not be copied to " + driveRoot + ": " + ex.Message, ex);
            }
            return exe;
        }
        public static void Run(string sourceExe)
        {
            try { new Application().Run(new InstallerWindow(sourceExe)); }
            catch (Exception ex) { MessageBox.Show("The Po installer stopped: " + ex.Message, "Install Po", MessageBoxButton.OK, MessageBoxImage.Error); }
        }
    }

    static class Ui
    {
        static readonly FontFamily Font = new FontFamily("Segoe UI");
        public static TextBlock Text(string text, double size, Brush brush, FontWeight weight, double top)
        { return new TextBlock { Text = text, FontSize = size, Foreground = brush, FontWeight = weight, FontFamily = Font, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) }; }
        public static Button Button(string text, bool primary)
        {
            return new Button { Content = text, MinWidth = 86, Height = 28, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 0, 12, 0), FontSize = 12, FontFamily = Font,
                Background = primary ? PoView.Accent : PoView.Subtle, Foreground = primary ? Brushes.White : PoView.Light, BorderBrush = primary ? PoView.Accent : PoView.Line, IsDefault = primary, IsCancel = !primary };
        }
        public static StackPanel Buttons(params Button[] buttons)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            foreach (var b in buttons) row.Children.Add(b); return row;
        }
    }

    public sealed class InstallerPanel : Border
    {
        public readonly ComboBox Drives; public readonly Button Install, Cancel; readonly TextBlock note; bool error;
        public InstallerPanel()
        {
            var stack = new StackPanel { Margin = new Thickness(22, 18, 22, 18), Width = 350 };
            stack.Children.Add(Ui.Text("Install Po on a USB", 16, PoView.Light, FontWeights.SemiBold, 0));
            stack.Children.Add(Ui.Text("Po is an offline coding helper that lives on a USB stick and works on any Windows PC. Pick the USB to put it on:", 12, PoView.Muted, FontWeights.Normal, 6));
            Drives = new ComboBox { Margin = new Thickness(0, 14, 0, 0), Height = 30, FontSize = 12, VerticalContentAlignment = VerticalAlignment.Center };
            stack.Children.Add(Drives);
            note = Ui.Text("", 11, PoView.Muted, FontWeights.Normal, 8); stack.Children.Add(note);
            Cancel = Ui.Button("Cancel", false); Install = Ui.Button("Install", true);
            stack.Children.Add(Ui.Buttons(Cancel, Install));
            Child = stack; Background = PoView.Surface;
            Drives.SelectionChanged += delegate { error = false; UpdateNote(); };
            UpdateNote();
        }
        public Installer.Target Selected { get { return Drives.SelectedItem as Installer.Target; } }
        public string Note { get { return note.Text; } }
        public void Refresh(List<Installer.Target> targets)
        {
            // Rebuilt only when the drives changed, so an open list or a shown error isn't disturbed.
            if (Drives.Items.Cast<Installer.Target>().Select(t => t.ToString()).SequenceEqual(targets.Select(t => t.ToString()))) return;
            string keep = Selected != null ? Selected.Root : null;
            Drives.Items.Clear(); foreach (var t in targets) Drives.Items.Add(t);
            Drives.SelectedItem = targets.FirstOrDefault(t => t.Root == keep) ?? targets.FirstOrDefault();
            UpdateNote();
        }
        public void ShowNote(string text, bool isError) { error = isError; note.Text = text; note.Foreground = isError ? PoView.ErrorText : PoView.Muted; }
        void UpdateNote()
        {
            var t = Selected; Install.IsEnabled = t != null;
            if (error) return;
            if (t == null) ShowNote("No USB found. Plug one in and it shows up here.", false);
            else if (t.Fat32) ShowNote("This USB is formatted as FAT32, which can't hold files over 4 GB, so only Po's small model fits. For the others, reformat it as exFAT first (that erases it).", false);
            else if (t.Free < ModelSetup.EngineBytes + ModelSetup.SmallBytes + ModelSetup.SpareBytes) ShowNote("Only " + Installer.Gb(t.Free) + " free: Po needs at least " + Installer.Gb(ModelSetup.EngineBytes + ModelSetup.SmallBytes + ModelSetup.SpareBytes) + " for its engine and smallest model.", false);
            else ShowNote("Po goes into " + t.Root + Installer.FolderName + ", then offers to download its engine and models: about 10 GB, or 30 GB with the big model.", false);
        }
    }

    public sealed class InstallerWindow : Window
    {
        public readonly InstallerPanel Panel = new InstallerPanel();
        public InstallerWindow(string sourceExe)
        {
            Title = "Install Po"; SizeToContent = SizeToContent.WidthAndHeight; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; Background = PoView.Surface; Content = Panel;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += delegate { Panel.Refresh(Installer.Drives()); };
            Loaded += delegate { Panel.Refresh(Installer.Drives()); timer.Start(); };
            Closed += delegate { timer.Stop(); };
            Panel.Cancel.Click += delegate { Close(); };
            Panel.Install.Click += delegate
            {
                var target = Panel.Selected; if (target == null) return;
                try
                {
                    string exe = Installer.Install(sourceExe, target.Root);
                    Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = true });
                    Close();
                }
                catch (Exception ex) { Panel.ShowNote(ex.Message, true); }
            };
        }
    }

    public sealed class ModelChoiceSet
    {
        public bool Coder, Small, Big;
        public bool Any { get { return Coder || Small || Big; } }
    }

    public static class ModelSetup
    {
        // The engine is a 1.8 GB download that unpacks to 2.4 GB on the USB; each model takes its own size.
        public const long EngineDownloadBytes = Downloads.EngineZipSize, EngineBytes = 2414420022L, CoderBytes = 4683073536L, SmallBytes = 3032091584L, BigBytes = 20542732576L;
        public const long SpareBytes = 268435456L, Fat32MaxFile = 4294967295L;
        public static string DriveOf(string path) { return Path.GetPathRoot(Path.GetFullPath(path)); }
        public static bool IsFat32(string path)
        {
            try { string f = new DriveInfo(DriveOf(path)).DriveFormat; return string.Equals(f, "FAT32", StringComparison.OrdinalIgnoreCase) || string.Equals(f, "FAT", StringComparison.OrdinalIgnoreCase); }
            catch (Exception) { return false; }
        }
        public static long FreeBytes(string path) { try { return new DriveInfo(DriveOf(path)).AvailableFreeSpace; } catch (Exception) { return 0; } }
        // What still has to come down for this choice; files already on the USB cost nothing.
        public static long Needed(AppPaths paths, ModelChoiceSet choice) { return Total(paths, choice, EngineDownloadBytes); }
        // The room this takes on the USB: the engine unpacks to more than its download.
        public static long Space(AppPaths paths, ModelChoiceSet choice) { return Total(paths, choice, EngineBytes); }
        static long Total(AppPaths paths, ModelChoiceSet choice, long engine)
        {
            long need = File.Exists(paths.Runtime) ? 0 : engine;
            if (choice.Coder && !File.Exists(paths.Model)) need += CoderBytes;
            if (choice.Small && !File.Exists(paths.SmallModel)) need += SmallBytes;
            if (choice.Big && !File.Exists(paths.BigModel)) need += BigBytes;
            return need;
        }
        // Ticked at first: the 7B (best on most laptops) and the small model (for low-memory PCs) when
        // they fit; the big model only when the user ticks it.
        public static ModelChoiceSet Defaults(long free, bool fat32, bool hasEngine, bool hasCoder, bool hasSmall)
        {
            long left = free - (hasEngine ? 0 : EngineBytes) - SpareBytes; var choice = new ModelChoiceSet();
            if (!hasCoder && !fat32 && left >= CoderBytes) { choice.Coder = true; left -= CoderBytes; }
            if (!hasSmall && left >= SmallBytes) choice.Small = true;
            return choice;
        }
    }

    public sealed class ModelSetupPanel : Border
    {
        public readonly CheckBox Coder, Small, Big; public readonly Button Download, Later;
        readonly TextBlock summary; readonly AppPaths paths; readonly long free;
        readonly bool hasCoder, hasSmall, hasBig;
        public ModelSetupPanel(AppPaths paths, long free, bool fat32)
        {
            this.paths = paths; this.free = free;
            hasCoder = File.Exists(paths.Model); hasSmall = File.Exists(paths.SmallModel); hasBig = File.Exists(paths.BigModel);
            var stack = new StackPanel { Margin = new Thickness(22, 18, 22, 18), Width = 370 };
            stack.Children.Add(Ui.Text("Po's engine and models", 16, PoView.Light, FontWeights.SemiBold, 0));
            stack.Children.Add(Ui.Text("Po picks the right model on each PC by itself. This needs internet once; after that Po works offline.", 12, PoView.Muted, FontWeights.Normal, 6));
            stack.Children.Add(Ui.Text(File.Exists(paths.Runtime) ? "Engine: already on this USB." : "Engine (llama.cpp from Ollama, signed; uses NVIDIA, AMD and Intel Arc graphics cards): " + Installer.Gb(ModelSetup.EngineDownloadBytes) + " to download, always included." + (File.Exists(paths.OldRuntime) ? " It replaces the old engine, llamafile, which Po no longer uses." : ""), 11, PoView.Muted, FontWeights.Normal, 10));
            string fat = "Not possible on this USB: it's formatted as FAT32, which can't hold files over 4 GB.";
            Coder = Box(stack, "Standard: Qwen2.5-Coder 7B · 4.7 GB", "Best for most laptops (about 16 GB of memory).", hasCoder, fat32 ? fat : null);
            Small = Box(stack, "Small: Qwen3.5 4B · 3.0 GB", "For PCs with 8 to 12 GB of memory.", hasSmall, null);
            Big = Box(stack, "Big: Qwen3.6 35B-A3B · 20.5 GB", "For strong PCs: about 32 GB of memory, or a graphics card with 16 GB.", hasBig, fat32 ? fat : null);
            summary = Ui.Text("", 11, PoView.Muted, FontWeights.Normal, 14); stack.Children.Add(summary);
            Later = Ui.Button("Not now", false); Download = Ui.Button("Download", true);
            stack.Children.Add(Ui.Buttons(Later, Download));
            Child = stack; Background = PoView.Surface;
            var ticks = ModelSetup.Defaults(free, fat32, File.Exists(paths.Runtime), hasCoder, hasSmall);
            if (ticks.Coder) Coder.IsChecked = true; if (ticks.Small) Small.IsChecked = true;
            foreach (var box in new[] { Coder, Small, Big }) { box.Checked += delegate { UpdateSummary(); }; box.Unchecked += delegate { UpdateSummary(); }; }
            UpdateSummary();
        }
        public string Summary { get { return summary.Text; } }
        // Only what isn't on the USB yet; files already there are shown ticked and can't be unticked.
        public ModelChoiceSet Choice
        {
            get { return new ModelChoiceSet { Coder = Coder.IsChecked == true && !hasCoder, Small = Small.IsChecked == true && !hasSmall, Big = Big.IsChecked == true && !hasBig }; }
        }
        static CheckBox Box(StackPanel parent, string title, string detail, bool present, string blocked)
        {
            var box = new CheckBox { Margin = new Thickness(0, 12, 0, 0), IsChecked = present, IsEnabled = !present && blocked == null, VerticalContentAlignment = VerticalAlignment.Center,
                Content = Ui.Text(title + (present ? "   ✓ on this USB" : ""), 12, PoView.Light, FontWeights.Normal, 0) };
            parent.Children.Add(box);
            var line = Ui.Text(blocked ?? detail, 11, blocked != null ? PoView.ErrorText : PoView.Muted, FontWeights.Normal, 1); line.Margin = new Thickness(20, 1, 0, 0);
            parent.Children.Add(line);
            return box;
        }
        void UpdateSummary()
        {
            var choice = Choice; long need = ModelSetup.Needed(paths, choice);
            bool models = choice.Any || hasCoder || hasSmall || hasBig, fits = ModelSetup.Space(paths, choice) + ModelSetup.SpareBytes <= free;
            if (need == 0) summary.Text = "Nothing to download: everything ticked is already on this USB.";
            else if (!models) summary.Text = "Tick at least one model.";
            else summary.Text = "Download " + Installer.Gb(need) + " · free on this USB: " + Installer.Gb(free) + (fits ? "" : ". Not enough space: untick something.");
            summary.Foreground = need > 0 && (!fits || !models) ? PoView.ErrorText : PoView.Muted;
            Download.IsEnabled = need > 0 && fits && models;
        }
    }

    public sealed class ModelSetupWindow : Window
    {
        public readonly ModelSetupPanel Panel; ModelChoiceSet result;
        public ModelSetupWindow(AppPaths paths)
        {
            Title = "Po's models"; SizeToContent = SizeToContent.WidthAndHeight; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; Background = PoView.Surface;
            Panel = new ModelSetupPanel(paths, ModelSetup.FreeBytes(paths.Root), ModelSetup.IsFat32(paths.Root)); Content = Panel;
            Panel.Later.Click += delegate { DialogResult = false; };
            Panel.Download.Click += delegate { result = Panel.Choice; DialogResult = true; };
        }
        // Returns what to download, or null when the user chose "Not now".
        public static ModelChoiceSet Ask(Window owner, AppPaths paths)
        {
            var window = new ModelSetupWindow(paths);
            try { if (owner != null && owner.IsVisible) { window.Owner = owner; window.Topmost = owner.Topmost; } } catch (InvalidOperationException) { }
            window.ShowInTaskbar = window.Owner == null;
            return window.ShowDialog() == true ? window.result : null;
        }
    }
}
