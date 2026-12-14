using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace UsbCoder
{
    public sealed class ModifierChord
    {
        bool ctrl, alt, armed, other;
        public bool Feed(int key, bool down)
        {
            bool control = key == 0x11 || key == 0xA2 || key == 0xA3;
            bool alternate = key == 0x12 || key == 0xA4 || key == 0xA5;
            if (key == 0xA5) other = true;
            if (down)
            {
                if (control) ctrl = true; else if (alternate) alt = true; else if (ctrl || alt) other = true;
                if (ctrl && alt) armed = true;
                return false;
            }
            bool invoke = (control || alternate) && armed && !other;
            if (control) ctrl = false; if (alternate) alt = false;
            if (invoke) { armed = false; other = true; }
            if (!ctrl && !alt) { armed = false; other = false; }
            return invoke;
        }
    }
    // Watches only whether a bare Ctrl+Alt chord was pressed. No keys or text are recorded.
    public sealed class ModifierShortcut : IDisposable
    {
        delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc callback, IntPtr module, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        readonly HookProc callback;
        readonly Action toggle;
        IntPtr hook;
        readonly ModifierChord chord = new ModifierChord();
        public ModifierShortcut(Action toggle)
        {
            this.toggle = toggle; callback = Handle;
            hook = SetWindowsHookEx(13, callback, GetModuleHandle(null), 0);
        }
        public bool Available { get { return hook != IntPtr.Zero; } }
        static bool Down(int key) { return (GetAsyncKeyState(key) & 0x8000) != 0; }
        IntPtr Handle(int code, IntPtr wParam, IntPtr data)
        {
            if (code >= 0)
            {
                int message = wParam.ToInt32();
                bool down = message == 0x0100 || message == 0x0104;
                bool up = message == 0x0101 || message == 0x0105;
                if (down || up)
                {
                    int key = Marshal.ReadInt32(data);
                    if (chord.Feed(key, down)) toggle();
                }
            }
            return CallNextHookEx(hook, code, wParam, data);
        }
        public void Dispose() { if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; } }
    }
}
