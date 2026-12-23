// Win32 helpers: monitors, borderless drag/resize with edge snapping, clipboard, thumbnails.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LilClaude
{
    public static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int W, H; }
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }
        delegate bool MonitorProc(IntPtr m, IntPtr dc, ref RECT r, IntPtr l);
        delegate bool WindowProc(IntPtr h, IntPtr l);

        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint f);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int t, uint f);
        [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool ReleaseCapture();
        [DllImport("user32.dll")] public static extern IntPtr SetCapture(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr c);
        [DllImport("user32.dll", EntryPoint = "LoadCursorW")] static extern IntPtr LoadCursor(IntPtr module, IntPtr id);

        // The standard two-way arrow for an edge or corner, given its WM_NCHITTEST code.
        public static void ResizePointer(int hit)
        {
            int id = hit == 10 || hit == 11 ? 32644 : hit == 12 || hit == 15 ? 32645 : hit == 13 || hit == 17 ? 32642 : 32643;
            SetCursor(LoadCursor(IntPtr.Zero, (IntPtr)id));
        }
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc p, IntPtr l);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO i);
        [DllImport("user32.dll")] static extern bool EnumWindows(WindowProc p, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint c);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int k);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr p, uint flags, StringBuilder s, ref int n);

        // Program name without ".exe". Much cheaper than the Process class, so it needs no cache.
        public static string ProcessName(IntPtr window)
        {
            uint pid; GetWindowThreadProcessId(window, out pid);
            IntPtr p = OpenProcess(0x1000, false, pid); if (p == IntPtr.Zero) return ""; // QUERY_LIMITED_INFORMATION
            try { int n = 1024; StringBuilder s = new StringBuilder(n); return QueryFullProcessImageName(p, 0, s, ref n) ? Path.GetFileNameWithoutExtension(s.ToString()) : ""; }
            finally { CloseHandle(p); }
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr h, int i);
        public static bool IsTopmost(IntPtr h) { return (GetWindowLong(h, -20) & 8) != 0; }

        public static string Title(IntPtr h) { StringBuilder s = new StringBuilder(512); GetWindowText(h, s, 512); return s.ToString(); }

        public static Box RectOf(IntPtr h) { RECT r; GetWindowRect(h, out r); return new Box(r.L, r.T, r.R, r.B); }

        public static void Place(IntPtr h, Box b)
        {
            // NOZORDER | NOACTIVATE
            SetWindowPos(h, IntPtr.Zero, (int)Math.Round(b.L), (int)Math.Round(b.T), (int)Math.Round(b.W), (int)Math.Round(b.H), 0x14);
        }

        // Tests substitute a virtual desktop here.
        public static Func<List<Box>> Desktop;

        public static List<Box> WorkAreas()
        {
            if (Desktop != null) return Desktop();
            List<Box> list = new List<Box>();
            MonitorProc cb = delegate(IntPtr m, IntPtr dc, ref RECT r, IntPtr l)
            {
                MONITORINFO i = new MONITORINFO(); i.Size = Marshal.SizeOf(typeof(MONITORINFO));
                if (GetMonitorInfo(m, ref i)) list.Add(new Box(i.Work.L, i.Work.T, i.Work.R, i.Work.B));
                return true;
            };
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, cb, IntPtr.Zero);
            GC.KeepAlive(cb);
            return list;
        }

        // The work area holding most of the box, or the first one if it is off-screen.
        public static Box WorkAreaFor(Box b, IList<Box> areas)
        {
            Box best = areas.Count > 0 ? areas[0] : new Box(0, 0, 1280, 720); double most = 0;
            foreach (Box a in areas) { double o = Overlap(a, b); if (o > most) { most = o; best = a; } }
            return best;
        }

        public static double Overlap(Box a, Box b)
        {
            return Math.Max(0, Math.Min(a.R, b.R) - Math.Max(a.L, b.L)) * Math.Max(0, Math.Min(a.B, b.B) - Math.Max(a.T, b.T));
        }

        // The Claude desktop window nearest the front, if it is open.
        public static IntPtr FindApp(string process, string chat = null)
        {
            IntPtr found = IntPtr.Zero;
            WindowProc cb = delegate(IntPtr h, IntPtr l)
            {
                if (!IsWindowVisible(h)) return true;
                StringBuilder c = new StringBuilder(64); GetClassName(h, c, 64);
                if (c.ToString() != "Chrome_WidgetWin_1" || Title(h).Length == 0) return true;
                if (!string.Equals(ProcessName(h), process, StringComparison.OrdinalIgnoreCase)) return true;
                if (found == IntPtr.Zero) found = h;
                if (chat == null) return false;
                if (SessionIndex.FromWindowTitle(Title(h)) != chat) return true;
                found = h;
                return false;
            };
            EnumWindows(cb, IntPtr.Zero);
            GC.KeepAlive(cb);
            return found;
        }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr bitmap); }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr ctx, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);

        // Explorer's own thumbnail, used for the first frame of videos.
        public static BitmapSource ShellThumbnail(string path, int size)
        {
            Guid iid = typeof(IShellItemImageFactory).GUID; IShellItemImageFactory item;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out item) != 0 || item == null) return null;
            IntPtr bmp = IntPtr.Zero;
            try
            {
                // THUMBNAILONLY: no thumbnail beats a generic file icon here.
                if (item.GetImage(new SIZE { W = size, H = size }, 0x8, out bmp) != 0 || bmp == IntPtr.Zero) return null;
                BitmapSource s = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                s = new FormatConvertedBitmap(s, PixelFormats.Bgr32, null, 0);
                s.Freeze();
                return s;
            }
            finally { if (bmp != IntPtr.Zero) DeleteObject(bmp); Marshal.ReleaseComObject(item); }
        }
    }

    // Turns a borderless window into one that can be dragged, resized from any edge, and snapped.
    public class Frame
    {
        const int WM_SETCURSOR = 0x20, WM_MOUSEMOVE = 0x200, WM_LBUTTONUP = 0x202, WM_CAPTURECHANGED = 0x215, WM_MOVING = 0x216, WM_ENTERSIZEMOVE = 0x231, WM_EXITSIZEMOVE = 0x232, WM_NCHITTEST = 0x84, WM_GETMINMAXINFO = 0x24, WM_NCLBUTTONDOWN = 0xA1;
        readonly Window win;
        public IntPtr Handle { get; private set; }
        public double MinW, MinH, SnapDistance = 18, Grip = 8;
        public bool Busy { get; private set; }
        public event Action Finished, SizeStarted;
        public Func<Native.POINT> Cursor = delegate { Native.POINT p; Native.GetCursorPos(out p); return p; };
        Native.POINT from; Box fromBox; int sizing; // a WMSZ_* edge while resizing

        public Frame(Window w, double minW, double minH)
        {
            win = w; MinW = minW; MinH = minH;
            Handle = new WindowInteropHelper(w).Handle;
            HwndSource.FromHwnd(Handle).AddHook(Hook);
        }

        public double Scale { get { return VisualTreeHelper.GetDpi(win).DpiScaleX; } }

        public void Drag()
        {
            Native.ReleaseCapture();
            Native.SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)2, IntPtr.Zero); // HTCAPTION
        }

        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            switch (msg)
            {
                case WM_NCHITTEST:
                    int hit = Edge((short)((long)l & 0xFFFF), (short)(((long)l >> 16) & 0xFFFF));
                    if (hit != 0) { handled = true; return (IntPtr)hit; }
                    break;
                case WM_ENTERSIZEMOVE: Busy = true; from = Cursor(); fromBox = Native.RectOf(h); break;
                case WM_EXITSIZEMOVE: Busy = false; if (Finished != null) Finished(); break;
                case WM_MOVING:
                {
                    // Measured from where the drag began, so a snapped window lets go cleanly.
                    Native.POINT p = Cursor(); double dx = p.X - from.X, dy = p.Y - from.Y;
                    Box b = new Box(fromBox.L + dx, fromBox.T + dy, fromBox.R + dx, fromBox.B + dy);
                    Write(l, Snapper.Move(b, Native.WorkAreas(), SnapDistance * Scale));
                    handled = true; return (IntPtr)1;
                }
                // Windows only shows resize pointers on, and only resizes, windows that have a sizing
                // frame. A borderless one lacks it, so both are handled here.
                case WM_SETCURSOR:
                {
                    int over = (int)((long)l & 0xFFFF);
                    if (over < 10 || over > 17) break;
                    Native.ResizePointer(over); handled = true; return (IntPtr)1;
                }
                case WM_NCLBUTTONDOWN:
                    if ((int)w < 10 || (int)w > 17) break;
                    sizing = (int)w - 9; Busy = true; from = Cursor(); fromBox = Native.RectOf(h);
                    Native.SetCapture(h); Native.ResizePointer((int)w); handled = true; if (SizeStarted != null) SizeStarted(); return IntPtr.Zero;
                case WM_MOUSEMOVE:
                    if (sizing == 0) break;
                    Native.Place(h, Sized(sizing, Cursor())); handled = true; return IntPtr.Zero;
                case WM_LBUTTONUP:
                    if (sizing == 0) break;
                    EndSize(); Native.ReleaseCapture(); handled = true; return IntPtr.Zero;
                case WM_CAPTURECHANGED: if (sizing != 0 && l != h) EndSize(); break;
            }
            return IntPtr.Zero;
        }

        Box Sized(int e, Native.POINT p)
        {
            double dx = p.X - from.X, dy = p.Y - from.Y; Box b = fromBox;
            if (e == 1 || e == 4 || e == 7) b.L += dx;
            if (e == 2 || e == 5 || e == 8) b.R += dx;
            if (e == 3 || e == 4 || e == 5) b.T += dy;
            if (e == 6 || e == 7 || e == 8) b.B += dy;
            return Snapper.Size(b, e, Native.WorkAreas(), SnapDistance * Scale, MinW * Scale, MinH * Scale);
        }

        void EndSize() { sizing = 0; Busy = false; if (Finished != null) Finished(); }

        public int Edge(int x, int y)
        {
            Box b = Native.RectOf(Handle); double g = Grip * Scale, c = g * 2;
            bool l = x < b.L + g, r = x >= b.R - g, t = y < b.T + g, m = y >= b.B - g;
            // Corners are easier to grab than the edges are thick.
            if ((t && x < b.L + c) || (l && y < b.T + c)) return 13;
            if ((t && x >= b.R - c) || (r && y < b.T + c)) return 14;
            if ((m && x < b.L + c) || (l && y >= b.B - c)) return 16;
            if ((m && x >= b.R - c) || (r && y >= b.B - c)) return 17;
            return l ? 10 : r ? 11 : t ? 12 : m ? 15 : 0;
        }

        static void Write(IntPtr l, Box b)
        {
            Marshal.StructureToPtr(new Native.RECT { L = (int)Math.Round(b.L), T = (int)Math.Round(b.T), R = (int)Math.Round(b.R), B = (int)Math.Round(b.B) }, l, false);
        }
    }

    // Clipboard calls fail while another program holds it open, so retry briefly.
    public static class Board
    {
        public static bool Try(Action a)
        {
            for (int i = 0; i < 8; i++)
            {
                try { a(); return true; }
                catch (ExternalException) { Thread.Sleep(25); }
            }
            return false;
        }
        public static bool SetText(string s) { return Try(delegate { Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, s), true); }); }
        public static string GetText() { string s = null; Try(delegate { s = Clipboard.ContainsText() ? Clipboard.GetText() : null; }); return s; }

        // Text, files and images survive a round trip; anything more exotic does not.
        public static DataObject Save()
        {
            DataObject keep = null;
            Try(delegate
            {
                DataObject d = new DataObject(); bool any = false;
                foreach (string f in new[] { DataFormats.UnicodeText, DataFormats.Html, DataFormats.Rtf })
                    if (Clipboard.ContainsData(f)) { object v = Clipboard.GetData(f); if (v != null) { d.SetData(f, v); any = true; } }
                if (Clipboard.ContainsFileDropList()) { d.SetFileDropList(Clipboard.GetFileDropList()); any = true; }
                if (Clipboard.ContainsImage()) { BitmapSource b = Clipboard.GetImage(); if (b != null) { d.SetImage(b); any = true; } }
                keep = any ? d : null;
            });
            return keep;
        }
        public static void Restore(DataObject d) { Try(delegate { if (d != null) Clipboard.SetDataObject(d, true); else Clipboard.Clear(); }); }
    }
}
