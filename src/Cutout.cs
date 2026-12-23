// "Hide behind Claude": removes the parts of a window that lie over Claude's visible window,
// so Claude always covers it while other apps still don't.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace LilClaude
{
    public class Cutout
    {
        delegate bool WindowProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(WindowProc p, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr r, bool redraw);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out Native.RECT v, int size);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
        [DllImport("gdi32.dll")] static extern int CombineRgn(IntPtr to, IntPtr a, IntPtr b, int mode);
        [DllImport("gdi32.dll")] static extern bool EqualRgn(IntPtr a, IntPtr b);
        [DllImport("gdi32.dll")] static extern int OffsetRgn(IntPtr r, int x, int y);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        const int And = 1, Or = 2, Diff = 4, Copy = 5, Empty = 1;

        IntPtr last = IntPtr.Zero; // the region now applied, or zero for none
        static readonly uint me = (uint)Process.GetCurrentProcess().Id;
        public bool Active { get { return last != IntPtr.Zero; } }

        public void Update(IntPtr target, string app, bool on)
        {
            IntPtr shape = on ? Shape(target, app) : IntPtr.Zero;
            bool same = shape == IntPtr.Zero ? last == IntPtr.Zero : last != IntPtr.Zero && EqualRgn(shape, last);
            if (same) { if (shape != IntPtr.Zero) DeleteObject(shape); return; }
            if (last != IntPtr.Zero) DeleteObject(last);
            last = shape;
            IntPtr give = IntPtr.Zero; // Windows takes ownership of the region it is handed
            if (shape != IntPtr.Zero) { give = CreateRectRgn(0, 0, 0, 0); CombineRgn(give, shape, IntPtr.Zero, Copy); }
            SetWindowRgn(target, give, true);
        }

        // Window-relative region left after Claude is taken out, or zero if Claude isn't under it.
        static IntPtr Shape(IntPtr target, string app)
        {
            Box b = Native.RectOf(target);
            IntPtr hole = CreateRectRgn(0, 0, 0, 0), covered = CreateRectRgn(0, 0, 0, 0);
            WindowProc each = delegate(IntPtr h, IntPtr l)
            {
                if (!IsWindowVisible(h) || Native.IsIconic(h)) return true;
                uint pid; Native.GetWindowThreadProcessId(h, out pid); if (pid == me) return true;
                // Cheapest test first: nearly every window is somewhere else.
                Native.RECT r; Native.GetWindowRect(h, out r);
                if (r.R <= b.L || r.L >= b.R || r.B <= b.T || r.T >= b.B) return true;
                StringBuilder c = new StringBuilder(32); GetClassName(h, c, 32); string cls = c.ToString();
                if (cls == "Progman" || cls == "WorkerW") return true;
                bool claude = string.Equals(Native.ProcessName(h), app, StringComparison.OrdinalIgnoreCase);
                int ex = GetWindowLong(h, -20);
                // Click-through layers, such as a graphics card's overlay, cover nothing.
                if (!claude && (ex & (0x20 | 0x80 | 0x08000000)) != 0 && cls != "Shell_TrayWnd") return true;
                int cloaked; if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
                Native.RECT seenRect; // the visible frame, without the invisible border around it
                if (DwmGetWindowAttribute(h, 9, out seenRect, 16) == 0) r = seenRect;
                if (r.R <= b.L || r.L >= b.R || r.B <= b.T || r.T >= b.B) return true;
                IntPtr w = CreateRectRgn(r.L, r.T, r.R, r.B);
                if (claude)
                {
                    IntPtr seen = CreateRectRgn(0, 0, 0, 0);
                    CombineRgn(seen, w, covered, Diff); CombineRgn(hole, hole, seen, Or); DeleteObject(seen);
                }
                CombineRgn(covered, covered, w, Or); DeleteObject(w);
                return true;
            };
            EnumWindows(each, IntPtr.Zero); GC.KeepAlive(each);
            IntPtr all = CreateRectRgn((int)b.L, (int)b.T, (int)b.R, (int)b.B);
            bool any = CombineRgn(hole, hole, all, And) > Empty;
            CombineRgn(all, all, hole, Diff); OffsetRgn(all, -(int)b.L, -(int)b.T);
            DeleteObject(hole); DeleteObject(covered);
            if (any) return all;
            DeleteObject(all); return IntPtr.Zero;
        }
    }

    // Reports windows coming forward, being moved or minimized, so nothing has to be checked constantly.
    public class WindowEvents : IDisposable
    {
        delegate void Proc(IntPtr hook, uint what, IntPtr h, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint from, uint to, IntPtr module, Proc p, uint pid, uint thread, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        const uint Foreground = 3, MoveStart = 0xA, MoveEnd = 0xB, MinimizeStart = 0x16, MinimizeEnd = 0x17;
        readonly Proc keep; readonly List<IntPtr> hooks = new List<IntPtr>();
        public bool Moving { get; private set; }

        public WindowEvents(Action changed)
        {
            keep = delegate(IntPtr hook, uint what, IntPtr h, int obj, int child, uint thread, uint time)
            {
                if (what == MoveStart) Moving = true; else if (what == MoveEnd || what == Foreground) Moving = false;
                changed();
            };
            foreach (uint[] r in new[] { new[] { Foreground, Foreground }, new[] { MoveStart, MoveEnd }, new[] { MinimizeStart, MinimizeEnd } })
                hooks.Add(SetWinEventHook(r[0], r[1], IntPtr.Zero, keep, 0, 0, 2)); // skip our own windows
        }
        public void Dispose() { foreach (IntPtr h in hooks) UnhookWinEvent(h); hooks.Clear(); }
    }
}
