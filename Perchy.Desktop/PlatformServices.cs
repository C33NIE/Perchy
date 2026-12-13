using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Perchy
{
    /// <summary>The few things that work differently on macOS and Windows.</summary>
    public static class PlatformServices
    {
        public static bool IsMac => OperatingSystem.IsMacOS();

        /// <summary>Where tasks/settings live. DDB_DATA_DIR overrides it (handy for testing two people on one machine).</summary>
        public static string DataFolder
        {
            get
            {
                string over = Environment.GetEnvironmentVariable("DDB_DATA_DIR");
                if (!string.IsNullOrWhiteSpace(over)) return over;
                // macOS: ~/Library/Application Support/Perchy. Windows: same folder the Windows app uses.
                string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(root, IsMac ? "Perchy" : "DesktopDisplayBoard");
            }
        }

        public static string ShortcutText => IsMac ? "⌘N" : "Ctrl+Alt+N";
        public static string StartupText => IsMac ? "Open when you log in" : "Open when Windows starts";
        public static string TrayText => IsMac ? "menu bar" : "tray";
        public static string MachineText => IsMac ? "Mac" : "PC";

        // ── open at login ──────────────────────────────────────────────

        private const string LaunchAgentLabel = "com.perchy.app";
        private static string LaunchAgentPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents", LaunchAgentLabel + ".plist");

        /// <summary>The .app bundle when running from one, otherwise the executable.</summary>
        private static string AppPath
        {
            get
            {
                string exe = Environment.ProcessPath ?? "";
                int i = exe.IndexOf(".app/Contents/MacOS/", StringComparison.Ordinal);
                return i > 0 ? exe.Substring(0, i + 4) : exe;
            }
        }

        public static bool IsStartupEnabled()
        {
            try
            {
                if (IsMac) return File.Exists(LaunchAgentPath);
                if (OperatingSystem.IsWindows())
                {
                    using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", false);
                    return key?.GetValue("DesktopDisplayBoard") != null;
                }
            }
            catch { }
            return false;
        }

        public static void SetStartup(bool enabled)
        {
            try
            {
                if (IsMac)
                {
                    if (!enabled) { if (File.Exists(LaunchAgentPath)) File.Delete(LaunchAgentPath); return; }
                    string app = AppPath;
                    string args = app.EndsWith(".app", StringComparison.Ordinal)
                        ? "<string>/usr/bin/open</string><string>-a</string><string>" + Xml(app) + "</string>"
                        : "<string>" + Xml(app) + "</string>";
                    Directory.CreateDirectory(Path.GetDirectoryName(LaunchAgentPath));
                    File.WriteAllText(LaunchAgentPath,
                        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                        "<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n" +
                        "<plist version=\"1.0\"><dict>\n" +
                        "  <key>Label</key><string>" + LaunchAgentLabel + "</string>\n" +
                        "  <key>ProgramArguments</key><array>" + args + "</array>\n" +
                        "  <key>RunAtLoad</key><true/>\n" +
                        "</dict></plist>\n");
                }
                else if (OperatingSystem.IsWindows())
                {
                    using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
                    if (key == null) return;
                    if (enabled) key.SetValue("DesktopDisplayBoard", "\"" + Environment.ProcessPath + "\"");
                    else key.DeleteValue("DesktopDisplayBoard", false);
                }
            }
            catch { }
        }

        private static string Xml(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

        // ── notifications ──────────────────────────────────────────────

        /// <summary>A system notification. On Windows the in-app toast is used instead.</summary>
        public static void Notify(string title, string text)
        {
            if (!IsMac || Environment.GetEnvironmentVariable("PERCHY_NO_NOTIFY") == "1") return;
            try
            {
                var psi = new ProcessStartInfo("/usr/bin/osascript") { UseShellExecute = false, CreateNoWindow = true };
                psi.ArgumentList.Add("-e");
                psi.ArgumentList.Add("display notification \"" + Esc(text) + "\" with title \"" + Esc(title) + "\"");
                Process.Start(psi);
            }
            catch { }
        }

        private static string Esc(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");

        // ── files ──────────────────────────────────────────────────────

        /// <summary>Shows the folder in Finder/Explorer with it selected, one click from Share.</summary>
        public static void RevealFolder(string folder)
        {
            try
            {
                folder = folder.TrimEnd(Path.DirectorySeparatorChar);
                if (IsMac) Process.Start("/usr/bin/open", new[] { "-R", folder });
                else if (OperatingSystem.IsWindows()) Process.Start("explorer.exe", "/select,\"" + folder + "\"");
                else Process.Start("xdg-open", Path.GetDirectoryName(folder));
            }
            catch { }
        }

        /// <summary>Opens a web page in the default browser.</summary>
        public static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch { }
        }

        public static string FriendlyUserName()
        {
            try
            {
                if (IsMac)
                {
                    // the full name from the Mac account, e.g. "Sarah Khan"
                    var psi = new ProcessStartInfo("/usr/bin/id", "-F") { RedirectStandardOutput = true, UseShellExecute = false };
                    using var p = Process.Start(psi);
                    string full = p?.StandardOutput.ReadToEnd().Trim();
                    p?.WaitForExit(1000);
                    if (!string.IsNullOrWhiteSpace(full)) return full;
                }
                string n = Environment.UserName ?? "";
                return n.Length > 0
                    ? System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(n.Replace('.', ' ').Replace('_', ' ').ToLowerInvariant())
                    : "";
            }
            catch { return ""; }
        }
    
        // ── Windows: Ctrl+Alt+N from any app ───────────────────────────

        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
        [DllImport("user32.dll")] private static extern int GetMessage(out NativeMsg msg, IntPtr hWnd, uint min, uint max);
        [StructLayout(LayoutKind.Sequential)]
        private struct NativeMsg { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

        /// <summary>Registers Ctrl+Alt+N on Windows; returns false if another app already uses it.</summary>
        public static bool StartGlobalHotkey(Action onPressed)
        {
            if (!OperatingSystem.IsWindows()) return false;
            bool ok = false;
            using var ready = new ManualResetEventSlim();
            var thread = new Thread(() =>
            {
                const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_NOREPEAT = 0x4000, WM_HOTKEY = 0x0312;
                ok = RegisterHotKey(IntPtr.Zero, 1, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 'N');
                ready.Set();
                if (!ok) return;
                while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
                    if (msg.message == WM_HOTKEY) Avalonia.Threading.Dispatcher.UIThread.Post(onPressed);
            }) { IsBackground = true, Name = "Perchy hotkey" };
            thread.Start();
            ready.Wait(2000);
            return ok;
        }
    }
}
