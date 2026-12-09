using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace DesktopDisplayBoard.Services
{
    /// <summary>"Start with Windows" via the current user's Run key.</summary>
    public static class StartupManager
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "DesktopDisplayBoard";

        /// <summary>True if Windows will start the app at sign-in (the installer can also set this).</summary>
        public static bool IsEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey, false))
                    return key?.GetValue(ValueName) != null;
            }
            catch { return false; }
        }

        public static void Apply(bool enabled)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (key == null) return;
                    if (enabled)
                        key.SetValue(ValueName, "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\"");
                    else if (key.GetValue(ValueName) != null)
                        key.DeleteValue(ValueName, false);
                }
            }
            catch { /* policy may block this; not fatal */ }
        }
    }

    /// <summary>System-wide shortcut (Ctrl+Alt+N) to jump to the quick-add box from any app.</summary>
    public sealed class GlobalHotKey : IDisposable
    {
        private const int WM_HOTKEY = 0x0312;
        private const int Id = 0xB0A2;
        public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000;

        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private readonly HwndSource _source;
        private readonly Action _onPressed;
        public bool IsRegistered { get; }

        public GlobalHotKey(Window window, uint modifiers, uint virtualKey, Action onPressed)
        {
            _onPressed = onPressed;
            var helper = new WindowInteropHelper(window);
            _source = HwndSource.FromHwnd(helper.Handle);
            _source?.AddHook(Hook);
            IsRegistered = RegisterHotKey(helper.Handle, Id, modifiers | MOD_NOREPEAT, virtualKey);
        }

        private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY && wParam.ToInt32() == Id)
            {
                _onPressed?.Invoke();
                handled = true;
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (_source == null) return;
            UnregisterHotKey(_source.Handle, Id);
            _source.RemoveHook(Hook);
        }
    }
}
