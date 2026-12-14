using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace UsbCoder
{
    // A tiny white input box. Replies go to the clipboard; status and errors show
    // as the box's hint text. Right-click for the menu, drag by the left grip.
    public sealed class PoView : Grid
    {
        public const double DefaultWidth = 220, DefaultHeight = 44, MinimumWidth = 80, MinimumHeight = 34, OutputLines = 6;
        public readonly Border Bar, Reply, Shell, Grip;
        public readonly TextBox Input;
        public readonly RichTextBox Transcript;
        // While Po works, a short line runs around the box. No button, no bar.
        public readonly System.Windows.Shapes.Rectangle Loading;
        public static readonly Brush LoadingInk = Color("#3C4048");
        public readonly TextBlock Thought, Output;
        // The whole answer wraps and scrolls with the mouse wheel. It follows the newest text
        // unless you scroll up to read; the near-clear background lets the wheel work between words.
        public readonly ScrollViewer OutputScroll;
        bool followOutput = true;
        const int MaxOutputChars = 20000;
        readonly StackPanel below;
        readonly TextBlock placeholder;
        readonly System.Windows.Threading.DispatcherTimer copied;
        bool hasReply, expanded, busy, notice;
        string badge = "", attached = "";
        // Extra note on the thinking line for this request, e.g. "learned from you ✓".
        public string Badge { get { return badge; } set { badge = value ?? ""; } }
        public bool ReplyExpanded { get { return expanded; } }
        public bool HasReply { get { return hasReply; } }
        public static readonly Brush Light = Color("#1F2328"), Muted = Color("#8A9099"), Accent = Color("#2F7D5B"),
            Surface = Color("#FFFFFF"), Subtle = Color("#F5F6F8"), Line = Color("#D9DCE1"), CodeText = Color("#24292F"), ErrorText = Color("#B42318");
        const string Hint = "Ask Po...";

        public PoView()
        {
            UseLayoutRounding = true; SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            var layout = new Grid();
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Drag grip on the left edge.
            Grip = new Border { Width = 9, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, ToolTip = "Drag to move · right-click for menu",
                Child = new TextBlock { Text = "⋮", Foreground = Line, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            Grip.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            { var window = Window.GetWindow(this); if (window != null && e.ButtonState == MouseButtonState.Pressed) { try { window.DragMove(); } catch (InvalidOperationException) { } e.Handled = true; } };
            layout.Children.Add(Grip);

            var editor = new Grid { Margin = new Thickness(0, 2, 4, 2) };
            Input = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxLength = 60000, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalContentAlignment = VerticalAlignment.Center,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Light, CaretBrush = Accent, Padding = new Thickness(0), FontFamily = new FontFamily("Segoe UI"), FontSize = 12 };
            System.Windows.Automation.AutomationProperties.SetName(Input, "Ask Po anything");
            placeholder = new TextBlock { Text = Hint, Foreground = Muted, FontFamily = Input.FontFamily, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false };
            Input.TextChanged += delegate { placeholder.Visibility = Input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            editor.Children.Add(Input); editor.Children.Add(placeholder);
            Grid.SetColumn(editor, 1); layout.Children.Add(editor);

            // Not shown: kept so the reply text, copy and errors still have a home.
            Transcript = new RichTextBox { IsReadOnly = true, Visibility = Visibility.Collapsed };
            Transcript.Document = new FlowDocument { PagePadding = new Thickness(0), FontFamily = new FontFamily("Segoe UI"), FontSize = 12 };
            Reply = new Border { Child = Transcript, Visibility = Visibility.Collapsed };

            Shell = new Border { Child = layout, Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Height = DefaultHeight, VerticalAlignment = VerticalAlignment.Top };
            Bar = Shell;
            // Below the box: no background, just Po's thinking line and its answer.
            Thought = new TextBlock { FontSize = 10, FontStyle = FontStyles.Italic, Foreground = Muted, TextTrimming = TextTrimming.CharacterEllipsis, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            Output = new TextBlock { FontSize = 10.5, Foreground = Light, TextWrapping = TextWrapping.Wrap, LineHeight = 14, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
            OutputScroll = new ScrollViewer { Content = Output, MaxHeight = 14 * OutputLines, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Background = Color("#01FFFFFF"), Focusable = false, PanningMode = PanningMode.VerticalOnly, Visibility = Visibility.Collapsed };
            OutputScroll.ScrollChanged += delegate(object sender, ScrollChangedEventArgs e)
            {
                if (e.ExtentHeightChange == 0) followOutput = OutputScroll.VerticalOffset >= OutputScroll.ScrollableHeight - 1;
                else if (followOutput) OutputScroll.ScrollToEnd();
            };
            below = new StackPanel { Margin = new Thickness(10, 3, 8, 0) };
            below.Children.Add(Thought); below.Children.Add(OutputScroll);
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(below, 1);
            Loading = new System.Windows.Shapes.Rectangle { RadiusX = 9, RadiusY = 9, StrokeThickness = 1.6, Stroke = LoadingInk, StrokeDashCap = PenLineCap.Round,
                Height = DefaultHeight, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            Loading.SizeChanged += delegate { if (busy) StartLoading(); };
            Children.Add(Shell); Children.Add(Loading); Children.Add(Reply); Children.Add(below);
            copied = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
            copied.Tick += delegate { copied.Stop(); if (!busy && !notice) placeholder.Text = Hint; if (!busy) IdleThought(); };
        }
        public static Brush Color(string value) { return (Brush)new BrushConverter().ConvertFromInvariantString(value); }
        public void SetReplyAvailable(bool available)
        { hasReply = available; expanded = available; if (!available) ClearNotice(); }
        public void SetExpanded(bool value, bool animate) { expanded = value && hasReply; }
        // Errors show in red as the hint; the full text is in the tooltip.
        public void ShowNotice(string text, bool error)
        {
            notice = error; placeholder.Text = text; placeholder.Foreground = error ? ErrorText : Muted;
            Shell.ToolTip = text; Shell.BorderBrush = error ? ErrorText : Line;
        }
        void ClearNotice() { notice = false; placeholder.Foreground = Muted; Shell.ToolTip = null; Shell.BorderBrush = Line; if (!busy) placeholder.Text = Hint; }
        public void SetBusy(bool value, bool canCancel)
        {
            copied.Stop(); busy = value; Input.IsReadOnly = value;
            if (value) ClearNotice();
            if (value) Shell.ToolTip = canCancel ? "Po is working - press Esc to stop" : "Po is working"; else if (!notice) Shell.ToolTip = null;
            SetLoading(value);
            if (!value && !notice) placeholder.Text = Hint;
            if (value) { badge = ""; SetThought("thinking"); ShowOutput(""); } else { badge = ""; IdleThought(); }
        }
        public void Phase(string text, int seconds)
        {
            if (busy) { string shown = seconds > 0 ? text + " · " + seconds + "s" : text; placeholder.Text = shown; SetThought(shown.Replace("Po is working", "thinking") + (badge.Length > 0 ? " \u00B7 " + badge : "")); }
        }
        // Shows the answer as it streams: code-fence marks and blank lines are left out, long
        // lines wrap, and the view stays on the newest text unless the user scrolled up.
        public void ShowOutput(string text)
        {
            text = (text ?? "").Replace("\r", "").Replace("\t", "    ");
            text = System.Text.RegularExpressions.Regex.Replace(text, @"(?m)^[ ]*```.*$", "");
            string shown = string.Join("\n", text.Split('\n').Select(l => l.TrimEnd()).Where(l => l.Trim().Length > 0));
            if (shown.Length > MaxOutputChars) shown = "\u2026" + shown.Substring(shown.Length - MaxOutputChars);
            if (shown.Length == 0) followOutput = true;
            if (Output.Text != shown) Output.Text = shown;
            OutputScroll.Visibility = shown.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (followOutput) OutputScroll.ScrollToEnd();
        }
        void SetLoading(bool on)
        {
            if (!on) { Loading.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty, null); Loading.Visibility = Visibility.Collapsed; return; }
            Loading.Visibility = Visibility.Visible;
            // Needs a layout pass first so the outline's real length is known.
            Loading.Dispatcher.BeginInvoke(new Action(StartLoading), System.Windows.Threading.DispatcherPriority.Loaded);
        }
        void StartLoading()
        {
            if (!busy || Loading.Visibility != Visibility.Visible) return;
            double thickness = Loading.StrokeThickness, length = PathLength(Loading.RenderedGeometry);
            if (length < 20) length = 2 * (Math.Max(1, Loading.ActualWidth) + Math.Max(1, Loading.ActualHeight));
            double dash = Math.Max(18, length * 0.22);
            // Dash + gap equals the full outline, so one cycle of the offset loops seamlessly.
            Loading.StrokeDashArray = new DoubleCollection { dash / thickness, (length - dash) / thickness };
            var run = new System.Windows.Media.Animation.DoubleAnimation(length / thickness, 0, TimeSpan.FromSeconds(1.6)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
            Loading.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty, run);
        }
        static double PathLength(Geometry geometry)
        {
            if (geometry == null || geometry.IsEmpty()) return 0;
            double total = 0;
            foreach (PathFigure figure in geometry.GetFlattenedPathGeometry(0.1, ToleranceType.Absolute).Figures)
            {
                Point last = figure.StartPoint;
                foreach (PathSegment segment in figure.Segments)
                {
                    var poly = segment as PolyLineSegment; var line = segment as LineSegment;
                    var points = poly != null ? (System.Collections.Generic.IEnumerable<Point>)poly.Points : line != null ? new[] { line.Point } : new Point[0];
                    foreach (Point point in points) { total += (point - last).Length; last = point; }
                }
                if (figure.IsClosed) total += (figure.StartPoint - last).Length;
            }
            return total;
        }
        void SetThought(string text) { Thought.Text = text; Thought.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible; }
        public void Flash(string text)
        { if (!busy) { ClearNotice(); placeholder.Text = text; SetThought(text); copied.Stop(); copied.Start(); } }
        // A file attached to the next question shows under the box until it is sent or removed.
        public void SetAttachment(string name) { attached = name ?? ""; if (!busy) IdleThought(); }
        void IdleThought() { SetThought(attached.Length > 0 ? "attached \u00B7 " + attached : ""); }
        public void Dispose() { copied.Stop(); }
    }
}
