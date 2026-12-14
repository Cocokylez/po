using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;

namespace UsbCoder
{
    // A second launch wakes the WPF dispatcher, rather than showing a hidden HWND
    // without changing WPF's own Visibility state. Signals also survive startup.
    public sealed class WindowWakeup : IDisposable
    {
        readonly EventWaitHandle signal;
        RegisteredWaitHandle listener;
        volatile bool disposed;
        public WindowWakeup(string name) { signal = new EventWaitHandle(false, EventResetMode.AutoReset, name); }
        public void Listen(Action show)
        {
            if (disposed) throw new ObjectDisposedException("WindowWakeup");
            if (listener != null) throw new InvalidOperationException("Already listening for window requests.");
            listener = ThreadPool.RegisterWaitForSingleObject(signal, delegate
            {
                if (!disposed) { try { show(); } catch (InvalidOperationException) { } }
            }, null, Timeout.Infinite, false);
        }
        public static bool Request(string name)
        {
            try { using (var existing = EventWaitHandle.OpenExisting(name)) return existing.Set(); }
            catch (WaitHandleCannotBeOpenedException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
        public void Dispose()
        {
            disposed = true;
            if (listener != null) listener.Unregister(null);
            signal.Dispose();
        }
    }
    public static class WindowPlacement
    {
        public static Point VisiblePosition(double left, double top, double width, double height, Rect area)
        {
            width = double.IsNaN(width) || double.IsInfinity(width) || width <= 0 ? Math.Min(520, area.Width) : width;
            height = double.IsNaN(height) || double.IsInfinity(height) || height <= 0 ? 60 : height;
            if (double.IsNaN(left) || double.IsInfinity(left)) left = area.Left + (area.Width - width) / 2;
            if (double.IsNaN(top) || double.IsInfinity(top)) top = area.Top + (area.Height - height) / 2;
            return new Point(Math.Max(area.Left, Math.Min(left, area.Right - width)), Math.Max(area.Top, Math.Min(top, area.Bottom - height)));
        }
    }
    public static class StartupDiagnostics
    {
        static readonly StorageQueue writes = new StorageQueue();
        public static void Write(string text)
        { try { BackgroundWork.Observe(writes.Run(() => WriteNow(text))); } catch { } }
        static void WriteNow(string text)
        {
            try
            {
                var paths = new AppPaths(AppDomain.CurrentDomain.BaseDirectory);
                AppPaths.AssertLocalDirectory(paths.Mind);
                string folder = Path.Combine(paths.Mind, "logs");
                AppPaths.AssertLocalDirectory(folder); Directory.CreateDirectory(folder);
                string file = Path.Combine(folder, "startup.log");
                AppPaths.AssertLocalDirectory(file);
                if (File.Exists(file) && new FileInfo(file).Length > 262144) File.Move(file, Path.Combine(folder, "startup-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff") + ".log"));
                File.AppendAllText(file, DateTime.UtcNow.ToString("o") + " " + text + Environment.NewLine, new UTF8Encoding(false));
            }
            catch { } // Reporting a startup failure must still work on a read-only USB.
        }
    }
}
