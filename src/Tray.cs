// The icon by the clock. Also the way back if the overlay is hidden behind Claude.
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace LilClaude
{
    public class Tray : IDisposable
    {
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        readonly Forms.NotifyIcon icon; readonly OverlayWindow win;

        public Tray(OverlayWindow w)
        {
            win = w;
            int size = GetSystemMetrics(49); // small icon size at the current display scale
            using (System.IO.Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
                icon = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(s, size, size), Text = "lilclaude", Visible = true };
            icon.MouseUp += delegate(object o, Forms.MouseEventArgs e)
            {
                if (e.Button == Forms.MouseButtons.Left) win.Reveal();
                else if (e.Button == Forms.MouseButtons.Right) OpenMenu();
            };
        }

        void OpenMenu()
        {
            ContextMenu m = Menu();
            m.Placement = PlacementMode.MousePoint; m.IsOpen = true;
            // Without focus the menu would stay open when you click elsewhere.
            HwndSource s = PresentationSource.FromVisual(m) as HwndSource;
            if (s != null) Native.SetForegroundWindow(s.Handle);
        }

        public ContextMenu Menu()
        {
            ContextMenu m = new ContextMenu();
            bool down = win.Away;
            Add(m, down ? "Show overlay" : "Hide overlay", false, delegate { if (down) win.Reveal(); else win.PutAway(); });
            Add(m, "Keep on top", win.Prefs.OnTop, delegate { win.SetOnTop(!win.Prefs.OnTop); });
            Add(m, "Hide behind Claude", win.Prefs.BehindClaude, delegate { win.SetBehindClaude(!win.Prefs.BehindClaude); });
            Add(m, "Hide from taskbar", win.Prefs.TrayOnly, delegate { win.SetTrayOnly(!win.Prefs.TrayOnly); });
            Add(m, "Quit", false, delegate { win.Close(); });
            return m;
        }

        static void Add(ContextMenu m, string text, bool on, Action a) { MenuItem i = new MenuItem { Header = text, IsChecked = on }; i.Click += delegate { a(); }; m.Items.Add(i); }
        public void Dispose() { icon.Visible = false; icon.Dispose(); }
    }
}
