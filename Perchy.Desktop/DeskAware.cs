using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;

namespace Perchy
{
    /// <summary>
    /// Knows what else is on the desktop, so Perchy can stay out of the way:
    /// which window you're working in, where the cursor is, and which corner is least covered.
    /// Windows only; on other systems every method is a harmless no-op.
    /// </summary>
    internal static class DeskAware
    {
        public static bool Supported => OperatingSystem.IsWindows();

        // ── what you're working in ──────────────────────────────────────

        /// <summary>The window you're working in, if it's another app's and it overlaps <paramref name="mine"/>.</summary>
        public static bool ForegroundOverlaps(IntPtr myHwnd, PixelRect mine)
        {
            if (!Supported) return false;
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == myHwnd || IsMine(fg) || IsDesktopOrShell(fg)) return false;
            if (!GetWindowRect(fg, out var r)) return false;
            return r.ToRect().Intersects(mine);
        }

        /// <summary>True when one of Perchy's own windows (or menus) is active.</summary>
        public static bool PerchyIsActive()
        {
            if (!Supported) return false;
            var fg = GetForegroundWindow();
            return fg != IntPtr.Zero && IsMine(fg);
        }

        public static PixelPoint? Cursor()
        {
            if (!Supported || !GetCursorPos(out var p)) return null;
            return new PixelPoint(p.X, p.Y);
        }

        /// <summary>Lets mouse clicks fall through the window to whatever is under it.</summary>
        public static void SetClickThrough(IntPtr hwnd, bool on)
        {
            if (!Supported || hwnd == IntPtr.Zero) return;
            long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            long want = on ? ex | WS_EX_TRANSPARENT | WS_EX_LAYERED : ex & ~WS_EX_TRANSPARENT;
            if (want == ex) return;
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(want));
            if (on && (ex & WS_EX_LAYERED) == 0)
                SetLayeredWindowAttributes(hwnd, 0, 255, LWA_ALPHA); // a new layered window must be given its alpha, or it vanishes
        }

        // ── where to sit ────────────────────────────────────────────────

        /// <summary>Other apps' visible windows, front to back, in screen pixels.</summary>
        public static List<PixelRect> OtherWindows(IntPtr myHwnd)
        {
            var list = new List<PixelRect>();
            if (!Supported) return list;
            EnumWindows((h, _) =>
            {
                if (h == myHwnd || !IsWindowVisible(h) || IsIconic(h) || IsMine(h) || IsDesktopOrShell(h)) return true;
                if (IsCloaked(h)) return true;                                     // hidden UWP / other virtual desktop
                long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
                if ((ex & WS_EX_TOOLWINDOW) != 0 && (ex & WS_EX_APPWINDOW) == 0) return true;
                if (GetWindowTextLength(h) == 0) return true;
                if (GetWindowRect(h, out var r) && r.Right - r.Left > 40 && r.Bottom - r.Top > 40) list.Add(r.ToRect());
                return true;
            }, IntPtr.Zero);
            return list;
        }

        /// <summary>
        /// The best place for a window of <paramref name="size"/> pixels: a corner of a second monitor if there is one,
        /// otherwise the corner of the main screen that's least covered by other windows (top-right wins ties).
        /// </summary>
        public static PixelPoint FreeSpot(IReadOnlyList<(PixelRect work, bool primary)> screens, PixelSize size, int gap, List<PixelRect> windows)
        {
            var pool = screens.Count > 1 ? screens.Where(s => !s.primary).ToList() : screens.ToList();
            if (pool.Count == 0) pool = screens.ToList();
            PixelPoint best = default;
            double bestScore = double.MaxValue;
            foreach (var (wa, _) in pool)
            {
                int w = Math.Min(size.Width, wa.Width), h = Math.Min(size.Height, wa.Height);
                var corners = new[]
                {
                    new PixelPoint(wa.Right - w - gap, wa.Y + gap),       // top-right
                    new PixelPoint(wa.Right - w - gap, wa.Bottom - h - gap), // bottom-right
                    new PixelPoint(wa.X + gap, wa.Y + gap),               // top-left
                    new PixelPoint(wa.X + gap, wa.Bottom - h - gap),      // bottom-left
                };
                for (int i = 0; i < corners.Length; i++)
                {
                    var spot = new PixelRect(corners[i], new PixelSize(w, h));
                    double covered = 0;
                    for (int z = 0; z < windows.Count; z++)
                    {
                        var win = windows[z];
                        if (win.Width >= wa.Width - 8 && win.Height >= wa.Height - 8) continue; // a maximised window covers every corner alike
                        var o = spot.Intersect(win);
                        if (o.Width > 0 && o.Height > 0) covered += (double)o.Width * o.Height / (1 + z * 0.35); // front windows count most
                    }
                    double score = covered + i * 1000; // small nudge keeps the familiar top-right on ties
                    if (score < bestScore) { bestScore = score; best = corners[i]; }
                }
            }
            return best;
        }

        // ── helpers ─────────────────────────────────────────────────────

        private static readonly int MyPid = Environment.ProcessId;

        private static bool IsMine(IntPtr h)
        {
            GetWindowThreadProcessId(h, out uint pid);
            return pid == MyPid;
        }

        private static bool IsDesktopOrShell(IntPtr h)
        {
            if (h == GetShellWindow()) return true;
            var sb = new StringBuilder(64);
            GetClassName(h, sb, sb.Capacity);
            string c = sb.ToString();
            return c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd"
                || c == "NotifyIconOverflowWindow" || c == "Windows.UI.Core.CoreWindow" || c == "XamlExplorerHostIslandWindow";
        }

        private static bool IsCloaked(IntPtr h)
            => DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

        private const int GWL_EXSTYLE = -20;
        private const long WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000;
        private const uint LWA_ALPHA = 0x2;
        private const int DWMWA_CLOAKED = 14;

        [StructLayout(LayoutKind.Sequential)] private struct RECT
        {
            public int Left, Top, Right, Bottom;
            public PixelRect ToRect() => new PixelRect(Left, Top, Math.Max(0, Right - Left), Math.Max(0, Bottom - Top));
        }
        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
        [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);
        [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint key, byte alpha, uint flags);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hWnd, int attr, out int value, int size);
    }
}
