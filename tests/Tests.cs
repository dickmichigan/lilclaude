// Runs the real windows on a virtual desktop off the side of the screen, against made-up chats.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LilClaude
{
    public static class Tests
    {
        static int failed, passed;
        static void Check(string what, bool ok, string got = "") { if (ok) passed++; else failed++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (ok || got == "" ? "" : "  -> " + got)); }

        [STAThread]
        public static int Main(string[] a)
        {
            Console.OutputEncoding = Encoding.UTF8;
            if (a[0] == "--perf") return Perf(a[1]);
            if (a[0] == "--window") return StandIn(a);
            if (a[0] == "--bench") return Bench.Main(a);
            if (a[0] == "--robust") return Robust(Path.GetFullPath(a[1]));
            if (a[0] == "--behind") return Behind(a[1]);
            if (a[0] == "--mouse") return Mouse(a[1], a.Length > 2 ? a[2] : "");
            if (a[0] == "--render") return RenderAll(a[1]);
            if (a[0] == "--share") return ShareCheck(a[1]);
            if (a[0] == "--send") return SendRun(a[1], a[2], a[3]);
            string dir = Path.GetFullPath(a[0]);
            Logic();
            Application app = Program.Start();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            app.DispatcherUnhandledException += (s, e) => { Check("no unhandled error", false, e.Exception.ToString()); e.Handled = true; app.Shutdown(); };
            app.Startup += async delegate { try { await Live(dir); } catch (Exception e) { Check("run finished", false, e.ToString()); } app.Shutdown(); };
            app.Run();
            Console.WriteLine("\n" + passed + " passed, " + failed + " failed");
            return failed;
        }

        // Lays out real chats and decodes their pictures. Prints counts only.
        static int RenderAll(string root)
        {
            Program.Start(); int texts = 0, pics = 0, bad = 0; var errors = new Dictionary<string, int>();
            Action<Action> run = f => { try { f(); } catch (Exception e) { bad++; string k = e.GetType().Name + " at " + (e.StackTrace ?? "").Split('\n')[0].Trim(); errors[k] = (errors.ContainsKey(k) ? errors[k] : 0) + 1; } };
            foreach (SessionInfo s in new SessionIndex(root).Recent(40))
            {
                Transcript x = new Transcript(s.Path); List<Item> items = x.LoadTail(120); items.AddRange(x.LoadEarlier(120));
                foreach (Item it in items)
                {
                    if (it.Kind == Kind.Assistant) run(() => { StackPanel p = new StackPanel(); foreach (UIElement e in Markdown.Render(it.Text, 13)) p.Children.Add(e); p.Measure(new Size(360, double.PositiveInfinity)); p.Arrange(new Rect(p.DesiredSize)); texts++; });
                    foreach (Media m in it.Media) run(() => { if (m.IsVideo) Native.ShellThumbnail(m.Path, 256); else Pictures.Load(m, 300); pics++; });
                }
            }
            Console.WriteLine("real chats: " + texts + " replies laid out, " + pics + " pictures/clips decoded, " + bad + " failures");
            foreach (var e in errors) Console.WriteLine("  " + e.Value + " x " + e.Key);
            return bad;
        }

        static int ShareCheck(string file)
        {
            Application app = Program.Start(); string r = "no answer";
            Window own = new Window { Left = -9000, Width = 100, Height = 60, Content = "x", ShowActivated = false, ShowInTaskbar = false };
            own.Loaded += async delegate { try { await WinShare.File(new WindowInteropHelper(own).Handle, file, false); r = "ready"; } catch (Exception e) { r = e.GetType().Name + ": " + e.Message; } own.Close(); };
            app.Run(own); Console.WriteLine("windows share: " + r); return r == "ready" ? 0 : 1;
        }

        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int Style(IntPtr h, int i);
        [DllImport("user32.dll")] static extern IntPtr GetSystemMenu(IntPtr h, bool revert);
        [DllImport("user32.dll")] static extern uint GetMenuState(IntPtr m, uint id, uint f);

        [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr h, IntPtr r);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
        [DllImport("gdi32.dll")] static extern bool PtInRegion(IntPtr r, int x, int y);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);

        static readonly PopSide[] Sides = { PopSide.Above, PopSide.Below, PopSide.Left, PopSide.Right };
        static PopSide Across(PopSide s) { return s == PopSide.Above ? PopSide.Below : s == PopSide.Below ? PopSide.Above : s == PopSide.Left ? PopSide.Right : PopSide.Left; }
        static Box Docked(PopSide s) { return s == PopSide.Above ? new Box(800, 0, 1200, 300) : s == PopSide.Below ? new Box(800, 1200, 1200, 1500) : s == PopSide.Left ? new Box(0, 600, 400, 900) : new Box(1600, 600, 2000, 900); }

        // Every side, picture shape and a grid of window places and sizes, against the plain rules.
        static void Sweep()
        {
            Box work = new Box(-300, 50, 1700, 1250); int tried = 0; string bad = null;
            foreach (PopSide want in Sides) foreach (double tall in new[] { .2, .5625, 1, 2.5 })
            foreach (double w in new[] { 200.0, 500, 1300, 2000 }) foreach (double h in new[] { 120.0, 500, 900, 1200 })
            for (double l = work.L; l <= work.R - w; l += 90) for (double t = work.T; t <= work.B - h; t += 70)
            {
                Box m = new Box(l, t, l + w, t + h); PopSpot s = Placer.Place(m, work, 1000, 1000 * tall, 40, 1, want); Box p = s.Box; tried++;
                bool up = t - work.T >= 190, down = work.B - m.B >= 190, left = l - work.L >= 340, right = work.R - m.R >= 340, tb = want == PopSide.Above || want == PopSide.Below;
                Func<PopSide, bool> fits = x => x == PopSide.Above ? up : x == PopSide.Below ? down : x == PopSide.Left ? left : right;
                PopSide expect = want;
                if (!fits(want) && fits(Across(want))) expect = Across(want);
                else if (!fits(want)) { PopSide more = tb ? (work.R - m.R > l - work.L ? PopSide.Right : PopSide.Left) : (work.B - m.B > t - work.T ? PopSide.Below : PopSide.Above); if (fits(more)) expect = more; }
                bool room = up || down || left || right, over = p.L < m.R - .01 && p.R > m.L + .01 && p.T < m.B - .01 && p.B > m.T + .01;
                bool on = p.L >= work.L - .01 && p.R <= work.R + .01 && p.T >= work.T - .01 && p.B <= work.B + .01 && p.W >= 339.9 && p.H >= 189.9;
                if (bad == null && (s.Side != expect || !on || (room && over))) bad = "want " + want + " got " + s.Side + " expected " + expect + ", window " + m + ", pop-out " + p;
            }
            Check("every position: right side, on screen, never covering the chat if anything fits (" + tried + " cases)", bad == null && tried > 5000, bad ?? "");
        }

        // Is this spot of the window (0..1 across and down) showing, or cut away?
        static bool Shows(IntPtr h, double x, double y)
        {
            Box b = Native.RectOf(h); IntPtr r = CreateRectRgn(0, 0, 0, 0);
            return GetWindowRgn(h, r) == 0 || PtInRegion(r, (int)(b.W * x), (int)(b.H * y));
        }

        // A plain window in its own process, standing in for Claude or another app.
        static int StandIn(string[] a)
        {
            Application app = new Application();
            Window s = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false, Title = a[5], Background = (Brush)new BrushConverter().ConvertFromString(a[6]), Content = new TextBlock { Text = a[5], FontSize = 26, Margin = new Thickness(16), Foreground = Brushes.White } };
            s.SourceInitialized += delegate { Native.Place(new WindowInteropHelper(s).Handle, new Box(int.Parse(a[1]), int.Parse(a[2]), int.Parse(a[3]), int.Parse(a[4]))); };
            var life = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(25) }; life.Tick += delegate { s.Close(); }; life.Start();
            app.Run(s); return 0;
        }
        static System.Diagnostics.Process Launch(string dir, string exe, Box b, string color)
        {
            string path = Path.Combine(dir, exe + ".exe"); File.Copy(System.Reflection.Assembly.GetExecutingAssembly().Location, path, true);
            return System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path, string.Format("--window {0:0} {1:0} {2:0} {3:0} {4} {5}", b.L, b.T, b.R, b.B, exe, color)) { UseShellExecute = false });
        }
        static async Task<IntPtr> Handle(System.Diagnostics.Process p) { for (int i = 0; i < 60; i++) { p.Refresh(); if (p.MainWindowHandle != IntPtr.Zero) return p.MainWindowHandle; await Task.Delay(50); } return IntPtr.Zero; }
        // Windows may refuse to raise a background window, so if needed the other one is lowered instead.
        static bool ToFront(IntPtr h, IntPtr over)
        {
            Native.SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, 0x13);
            if (!InFront(h, over)) Native.SetWindowPos(over, h, 0, 0, 0, 0, 0x13);
            return InFront(h, over);
        }

        [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int Size, Flags; public IntPtr Cursor; public Native.POINT At; }
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO i);
        [DllImport("user32.dll", EntryPoint = "LoadCursorW")] static extern IntPtr LoadCursor(IntPtr m, IntPtr id);
        // The pointer actually on screen right now.
        static string Pointer()
        {
            CURSORINFO i = new CURSORINFO(); i.Size = Marshal.SizeOf(typeof(CURSORINFO)); GetCursorInfo(ref i);
            var known = new Dictionary<int, string> { { 32512, "arrow" }, { 32642, "nwse" }, { 32643, "nesw" }, { 32644, "we" }, { 32645, "ns" }, { 32649, "hand" }, { 32513, "text" } };
            foreach (var k in known) if (LoadCursor(IntPtr.Zero, (IntPtr)k.Key) == i.Cursor) return k.Value;
            return "other";
        }
        // Says so if a person moved the mouse during the test.
        static string Moved(double x, double y) { Native.POINT p; Native.GetCursorPos(out p); return Math.Abs(p.X - (int)x) + Math.Abs(p.Y - (int)y) > 2 ? " (someone moved the mouse)" : ""; }
        static async Task Pointers(OverlayWindow o)
        {
            Box b = Native.RectOf(o.Frame.Handle); double mx = b.L + b.W * .6, my = b.T + b.H * .55;
            var spots = new[] { Tuple.Create("left", b.L + 4, my, "we"), Tuple.Create("right", b.R - 4, my, "we"), Tuple.Create("top", mx, b.T + 4, "ns"), Tuple.Create("bottom", mx, b.B - 4, "ns"),
                Tuple.Create("top left", b.L + 5, b.T + 5, "nwse"), Tuple.Create("bottom right", b.R - 5, b.B - 5, "nwse"), Tuple.Create("top right", b.R - 5, b.T + 5, "nesw"), Tuple.Create("bottom left", b.L + 5, b.B - 5, "nesw") };
            foreach (var t in spots) { SetCursorPos((int)t.Item2, (int)t.Item3); await Task.Delay(110); string got = Pointer() + Moved(t.Item2, t.Item3); Check("pointer on " + t.Item1 + " edge is " + t.Item4, got == t.Item4, got); }
            SetCursorPos((int)(b.L + b.W * .5), (int)b.T + 34); await Task.Delay(110); string back = Pointer(); Check("pointer inside is normal again", back == "arrow", back);
        }

        // Largest color difference between two captures of the same spot.
        static int Differs(System.Drawing.Bitmap a, System.Drawing.Bitmap b)
        {
            int most = 0;
            for (int x = 0; x < a.Width; x += 3) for (int y = 0; y < a.Height; y += 3)
            { var p = a.GetPixel(x, y); var q = b.GetPixel(x, y); most = Math.Max(most, Math.Max(Math.Abs(p.R - q.R), Math.Max(Math.Abs(p.G - q.G), Math.Abs(p.B - q.B)))); }
            return most;
        }
        static System.Drawing.Bitmap Grab(Box b) { var m = new System.Drawing.Bitmap((int)b.W, (int)b.H); using (var g = System.Drawing.Graphics.FromImage(m)) g.CopyFromScreen((int)b.L, (int)b.T, 0, 0, m.Size); return m; }

        // Pictures of the real screen with the pop-out on each side. Doesn't touch the mouse.
        static async Task SideShots(OverlayWindow o, string dir, Box m, List<System.Diagnostics.Process> procs)
        {
            Box all = Native.WorkAreas()[0]; Box around = new Box(Math.Max(all.L, m.L - 760), all.T, Math.Min(all.R, m.R + 760), all.B);
            procs.Add(Launch(dir, "FakeOther", around, "SteelBlue")); await Handle(procs[0]);
            Native.Place(o.Frame.Handle, m); Click(Find<Button>(o.Feed).First(x => x.Tag is Media && !((Media)x.Tag).IsVideo)); await Task.Delay(500);
            foreach (PopSide side in Sides)
            {
                o.SetPopFrom(side); await Task.Delay(120); if (side == PopSide.Right) Grab(around).Save(Path.Combine(dir, "out", "16-side-mid.png"));
                await Task.Delay(480); Grab(around).Save(Path.Combine(dir, "out", "16-side-" + side + ".png"));
                Check("on screen: pop-out " + side, o.Pop.Side == side, o.Pop.Side + "");
            }
        }

        // Pop-out and chat window at zero, with the real mouse: they must come and go together.
        static async Task Pair(OverlayWindow o, string dir, Box s, List<System.Diagnostics.Process> procs)
        {
            Box all = Native.WorkAreas()[0]; Box around = new Box(s.L - 60, all.T, s.R + 60, s.B + 60); double offX = around.L + 10, offY = around.B - 10;
            procs.Add(Launch(dir, "FakeOther", around, "SteelBlue")); await Handle(procs[0]);
            SetCursorPos((int)offX, (int)offY); Native.Place(o.Frame.Handle, new Box(s.L + 9000, s.T, s.R + 9000, s.B)); await Task.Delay(300);
            Box area = new Box(s.L - 20, s.T - 460, s.R + 20, s.B + 20); var bare = Grab(area); var mid = bare.GetPixel(bare.Width / 2, bare.Height / 2);
            Check("comparison shot is the plain backdrop", mid.R == 70 && mid.G == 130 && mid.B == 180, mid + "");
            Native.Place(o.Frame.Handle, s); o.Prefs.RestWindow = 0; o.ApplyLook(true);
            Click(Find<Button>(o.Feed).First(x => x.Tag is Media && !((Media)x.Tag).IsVideo)); await Task.Delay(700); Box pop = Native.RectOf(new WindowInteropHelper(o.Pop).Handle);
            int d = Differs(bare, Grab(area)); Check("mouse away: chat and open pop-out are both invisible", o.Pop.IsVisible && d <= 2, d + "");
            Func<double, double, Task> to = async (x, y) => { SetCursorPos((int)x, (int)y); await Task.Delay(500); };
            Func<bool> bothSolid = () => o.Attention.Active && Near2(o.Front.Opacity, 1) && Near2(o.Pop.Front.Opacity, 1) && Near2(o.Pop.Back.Opacity, o.Prefs.MouseWindow);
            await to(pop.L + pop.W * .5, pop.T + pop.H * .5); Check("mouse on the invisible pop-out: both come back", bothSolid()); Grab(area).Save(Path.Combine(dir, "out", "17-pair-on.png"));
            Native.POINT now; Native.GetCursorPos(out now); Press(o, Key.A); await Task.Delay(450); Check("typing with the mouse resting on the pop-out leaves both solid", bothSolid());
            await to(s.L + s.W * .5, s.T + s.H * .5); Check("mouse on the chat: both come back", bothSolid());
            o.Pop.SetDrawing(true); await to(pop.L + pop.W * .6, pop.T + pop.H * .5); Native.GetCursorPos(out now);
            bool on = Native.GetAncestor(Native.WindowFromPoint(now), 2) == new WindowInteropHelper(o.Pop).Handle;
            if (on)
            {
                mouse_event(2, 0, 0, 0, IntPtr.Zero); await Task.Delay(60); SetCursorPos((int)(pop.L + pop.W * .8), (int)(pop.T + pop.H * .5)); await Task.Delay(40); SetCursorPos((int)pop.R + 30, (int)(pop.T + pop.H * .5)); await Task.Delay(600);
                Check("drawing past the edge doesn't fade it mid-stroke", bothSolid()); mouse_event(4, 0, 0, 0, IntPtr.Zero);
            }
            else Check("mouse reached the pop-out", false);
            await to(offX, offY); await Task.Delay(300); d = Differs(bare, Grab(area)); Check("moving away fades both to nothing", d <= 2, d + "");
            o.Prefs.RestWindow = .3; o.ApplyLook(true); await Task.Delay(100); Grab(area).Save(Path.Combine(dir, "out", "17-pair-rest.png"));
        }

        // Faded to zero over a plain backdrop: nothing may show, and only the mouse brings it back.
        static async Task Zero(OverlayWindow o, string dir, Box s, List<System.Diagnostics.Process> procs)
        {
            Box around = new Box(s.L - 60, s.T - 60, s.R + 60, s.B + 60);
            procs.Add(Launch(dir, "FakeOther", around, "SteelBlue")); await Handle(procs[0]);
            SetCursorPos((int)around.L + 10, (int)around.T + 10); Native.Place(o.Frame.Handle, new Box(s.L + 9000, s.T, s.R + 9000, s.B)); await Task.Delay(300);
            var bare = Grab(s); Native.Place(o.Frame.Handle, s);
            var mid = bare.GetPixel(bare.Width / 2, bare.Height / 2); var far = bare.GetPixel(bare.Width - 5, bare.Height - 5);
            Check("comparison shot is the plain backdrop", mid.R == 70 && mid.G == 130 && mid.B == 180 && far == mid, mid + "");
            o.Prefs.RestWindow = 0; o.ApplyLook(true); await Task.Delay(700);
            int d = Differs(bare, Grab(s)); Check("at zero nothing is visible on screen", d <= 2, "differs by " + d + " of 255");
            Press(o, Key.A); await Task.Delay(400); d = Differs(bare, Grab(s)); Check("typing doesn't bring it back", d <= 2, d + "");
            SetCursorPos((int)(s.L + s.W * .5), (int)(s.T + s.H * .5)); await Task.Delay(500);
            d = Differs(bare, Grab(s)); Check("real mouse over it fades it back in", d > 100 && o.Attention.Active, d + "");
            SetCursorPos((int)around.L + 10, (int)around.T + 10); await Task.Delay(900);
            d = Differs(bare, Grab(s)); Check("moving away fades it to nothing again", d <= 2, d + Moved(around.L + 10, around.T + 10));
        }

        [DllImport("user32.dll")] static extern IntPtr GetTopWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        // Which of two windows Windows itself says is in front.
        static bool InFront(IntPtr a, IntPtr b) { for (IntPtr h = GetTopWindow(IntPtr.Zero); h != IntPtr.Zero; h = GetWindow(h, 2)) { if (h == a) return true; if (h == b) return false; } return false; }

        // Swap Claude and another app over and over; the overlay must always match the true order.
        static int Behind(string dir)
        {
            Native.Desktop = () => new List<Box> { new Box(-9000, 0, -7400, 1300) };
            Application app = Program.Start(); File.Delete(Path.Combine(dir, "behind.json"));
            OverlayWindow o = new OverlayWindow(Path.Combine(dir, "projects"), Path.Combine(dir, "behind.json")) { ShowActivated = false, ShowInTaskbar = false };
            o.MouseOver = q => false; o.Sender.App = "FakeClaude"; var procs = new List<System.Diagnostics.Process>();
            o.Loaded += async delegate
            {
                try
                {
                    await Task.Delay(400); IntPtr h = o.Frame.Handle; Box b = Native.RectOf(h);
                    procs.Add(Launch(dir, "FakeClaude", new Box(b.L - 20, b.T - 20, b.L + b.W / 2, b.B), "SaddleBrown")); IntPtr c = await Handle(procs[0]);
                    procs.Add(Launch(dir, "FakeOther", new Box(b.L - 30, b.T - 30, b.R, b.B), "SteelBlue")); IntPtr f = await Handle(procs[1]);
                    o.SetBehindClaude(true); await Task.Delay(300); int ignored = 0, wrong = 0; long slowest = 0;
                    for (int i = 0; i < 40; i++)
                    {
                        bool claude = i % 2 == 0; ToFront(claude ? c : f, claude ? f : c); var sw = System.Diagnostics.Stopwatch.StartNew(); await Task.Delay(20);
                        if (InFront(c, f) != claude) ignored++;
                        await Until(() => Shows(h, .2, .5) != InFront(c, f), 1000);
                        if (Shows(h, .2, .5) == InFront(c, f)) wrong++; slowest = Math.Max(slowest, sw.ElapsedMilliseconds);
                    }
                    Console.WriteLine("swaps Windows ignored: " + ignored + " of 40; overlay wrong for the true order: " + wrong + "; slowest catch-up " + slowest + " ms");
                }
                finally { foreach (var p in procs) try { p.Kill(); } catch (InvalidOperationException) { } o.Close(); }
            };
            app.Run(o); return 0;
        }

        // What is in the feed, block by block.
        static List<string> Read(OverlayWindow o)
        {
            var all = new List<string>();
            foreach (UIElement e in o.Feed.Children)
            {
                Steps s = e as Steps; if (s != null) { all.AddRange(s.Items.Select(i => i.Text)); continue; }
                TextBlock t = ((StackPanel)((Border)e).Child).Children[0] as TextBlock; all.Add(t != null && t.Text.StartsWith("Question") ? t.Text : "reply");
            }
            return all;
        }
        static object Do(object o, string method, params object[] a) { return o.GetType().GetMethod(method, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(o, a); }
        static void Put(object o, string field, object v) { o.GetType().GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(o, v); }
        static bool Tail(List<string> got, List<string> all) { return got.Count > 0 && got.Count <= all.Count && got.SequenceEqual(all.Skip(all.Count - got.Count)); }

        // Long chats, locked files, minimizing, lost monitors and errors.
        static int Robust(string dir)
        {
            string live = Bench.Make(dir); var all = new List<string>();
            for (int i = 0; i < 160; i++) { all.Add("Question " + i); for (int j = 0; j < 4; j++) { all.Add("Step t" + i + "-" + j); all.Add("reply"); } if (i % 8 == 0) all.Add("Step s" + i); }
            Func<Item, string> say = x => x.Kind == Kind.Assistant ? "reply" : x.Text;

            Transcript t = new Transcript(live); List<Item> got = t.LoadTail(40); int first = got.Count, pages = 0;
            Check("opens with a short, exact end of the chat", first >= 80 && first < 120 && Tail(got.Select(say).ToList(), all), first + "");
            while (t.HasEarlier && pages++ < 200) got.InsertRange(0, t.LoadEarlier(40));
            Check("paging back gives every message once, in order", got.Select(say).SequenceEqual(all), got.Count + " of " + all.Count);
            Check("every screenshot came along", got.Sum(x => x.Media.Count) == 20, got.Sum(x => x.Media.Count) + "");

            string root = Path.Combine(dir, "titles"), f = Path.Combine(root, "p", "a.jsonl"); if (Directory.Exists(root)) Directory.Delete(root, true); Directory.CreateDirectory(Path.Combine(root, "p"));
            SessionIndex ix = new SessionIndex(root); Func<string> name = () => ix.Recent(5).Select(x => x.Title).FirstOrDefault();
            Func<string, string, string> title = (kind, v) => "{\"type\":\"" + kind + "-title\",\"" + (kind == "ai" ? "aiTitle" : "customTitle") + "\":\"" + v + "\"}\n";
            File.WriteAllText(f, title("ai", "First")); bool ok = name() == "First"; File.AppendAllText(f, new string('x', 400000) + "\n"); ok &= name() == "First"; File.AppendAllText(f, title("ai", "Second")); ok &= name() == "Second";
            Check("automatic name follows changes", ok, name());
            File.AppendAllText(f, title("custom", "Mine")); ok = name() == "Mine"; File.AppendAllText(f, title("ai", "Third")); Check("your own name wins over automatic ones", ok && name() == "Mine", name());
            string line = title("custom", "Renamed"); File.AppendAllText(f, line.Substring(0, 30)); ok = name() == "Mine"; File.AppendAllText(f, line.Substring(30)); Check("a half-written name waits until it is complete", ok && name() == "Renamed", name());
            File.WriteAllText(f, title("ai", "New")); Check("a replaced file is read afresh", name() == "New", name());

            Native.Desktop = () => new List<Box> { new Box(-19000, 0, -17400, 1300) };
            Application app = Program.Start(); app.ShutdownMode = ShutdownMode.OnExplicitShutdown; File.Delete(Path.Combine(dir, "error.log")); Program.Guard(app, dir);
            app.Startup += async delegate { try { await RobustWindow(dir, live, all); } catch (Exception e) { Check("run finished", false, e.ToString()); } app.Shutdown(); };
            app.Run(); Console.WriteLine(passed + " passed, " + failed + " failed"); return failed;
        }

        static async Task RobustWindow(string dir, string live, List<string> all)
        {
            string prefs = Path.Combine(dir, "bench.json"); File.Delete(prefs);
            OverlayWindow o = new OverlayWindow(Path.Combine(dir, "projects"), prefs) { ShowActivated = false }; o.Sender.App = "no-such-app"; o.MouseOver = p => false; o.Show();
            await Until(() => o.Feed.Children.Count > 5, 6000); IntPtr h = o.Frame.Handle; Box b = Native.RectOf(h); Button earlier = Find<Button>(o).First(x => x.Content as string == "Show earlier messages");

            // Long run while following along.
            for (int i = 0; i < 40; i++) { StringBuilder s = new StringBuilder(); for (int j = 0; j < 12; j++) { s.Append(Bench.User("Question x" + i + "-" + j)); all.Add("Question x" + i + "-" + j); s.Append(Bench.Tool("x" + i + "-" + j, true)); all.Add("Step x" + i + "-" + j); } File.AppendAllText(live, s.ToString()); await Task.Delay(60); }
            await Task.Delay(900); List<string> seen = Read(o);
            Check("a long run stays light and exact", seen.Count <= 230 && Tail(seen, all) && o.Scroll.VerticalOffset >= o.Scroll.ScrollableHeight - 2, seen.Count + " " + o.Scroll.VerticalOffset + "/" + o.Scroll.ScrollableHeight);
            for (int i = 0; i < 3; i++) { Click(earlier); await Task.Delay(500); }
            List<string> more = Read(o); Check("dropped messages come back with nothing missing or doubled", more.Count > seen.Count + 150 && Tail(more, all), more.Count + "");

            // Resizing by the left edge while reading in the middle, then at the end.
            Native.POINT hand = new Native.POINT { X = (int)b.L, Y = 900 }; o.Frame.Cursor = () => hand;
            Func<int, Task> drag = async by => { Native.SendMessage(h, 0xA1, (IntPtr)10, IntPtr.Zero); for (int i = 0; i < 12; i++) { hand.X += by; Native.SendMessage(h, 0x200, IntPtr.Zero, IntPtr.Zero); await Task.Delay(15); } Native.SendMessage(h, 0x202, IntPtr.Zero, IntPtr.Zero); await Task.Delay(150); };
            o.Scroll.ScrollToVerticalOffset(o.Scroll.ScrollableHeight * .5); await Task.Delay(200);
            Func<UIElement, double> place = e => e.TranslatePoint(new Point(0, 0), o.Scroll).Y; UIElement top = o.Feed.Children.Cast<UIElement>().First(e => place(e) + e.RenderSize.Height > 0); double y = place(top);
            await drag(-20); double y2 = place(top); Check("resizing keeps the message you are reading in place", Math.Abs(y - y2) < 3 && Native.RectOf(h).W > b.W + 200, y + " -> " + y2);
            Func<bool> tidy = () => o.Feed.Children.Cast<FrameworkElement>().All(e => Math.Abs(LayoutInformation.GetLayoutSlot(e).Width - o.Feed.ActualWidth) < 1 && e.IsMeasureValid && e.IsArrangeValid);
            Check("every message is laid out for the new width", tidy());
            o.Scroll.ScrollToEnd(); await Task.Delay(700); await drag(20);
            Check("resizing at the end stays at the end", o.Scroll.VerticalOffset >= o.Scroll.ScrollableHeight - 2 && tidy(), o.Scroll.VerticalOffset + "/" + o.Scroll.ScrollableHeight);

            // Away and back.
            o.WindowState = WindowState.Minimized; await Task.Delay(300); int n = Read(o).Count; File.AppendAllText(live, Bench.User("Question while away")); all.Add("Question while away"); await Task.Delay(900);
            bool idle = Read(o).Count == n && Read(o).Last() != "Question while away"; o.Reveal(); await Task.Delay(500); Check("minimized: does nothing, then catches up at once", idle && Read(o).Last() == "Question while away", idle + "");
            o.SetTrayOnly(true); await Task.Delay(150); Check("hide from taskbar: off the taskbar, still on screen, saved", !o.ShowInTaskbar && o.IsVisible && Native.IsTopmost(h) && Settings.Load(prefs).TrayOnly);
            o.PutAway(); await Task.Delay(150); bool gone = !o.IsVisible && o.Away; o.Reveal(); await Task.Delay(300); Check("minimize then hides it, and the tray icon brings it back", gone && o.IsVisible && !o.Away && Native.RectOf(h).L > -19100);
            Box now = Native.RectOf(h); Native.ShowWindow(h, 6); await Task.Delay(400); gone = !o.IsVisible; o.Reveal(); await Task.Delay(300); Box then = Native.RectOf(h);
            Check("minimized by Windows instead: same, back in the same place", gone && o.IsVisible && !Native.IsIconic(h) && Near(then.L, now.L) && Near(then.W, now.W), gone + " " + then + " vs " + now);
            o.SetTrayOnly(false); await Task.Delay(150); Check("setting off: back on the taskbar", o.ShowInTaskbar && o.IsVisible);

            // Someone without any chats yet.
            string none = Path.Combine(dir, "nothing"); OverlayWindow fresh = new OverlayWindow(none, Path.Combine(dir, "fresh.json")) { ShowActivated = false, ShowInTaskbar = false }; fresh.Sender.App = "no-such-app"; fresh.MouseOver = p => false; fresh.Show();
            await Task.Delay(700); bool told = fresh.empty.Text.Contains("nothing to connect"); Directory.CreateDirectory(Path.Combine(none, "p")); File.WriteAllText(Path.Combine(none, "p", "a.jsonl"), Bench.User("Question 1") + "{\"type\":\"ai-title\",\"aiTitle\":\"First chat\"}\n");
            await Until(() => fresh.Feed.Children.Count == 1, 3000); await Task.Delay(1300); Check("first run explains itself, then picks up the first chat alone", told && fresh.Feed.Children.Count == 1 && fresh.empty.Text == "", told + " " + fresh.Feed.Children.Count); fresh.Close(); Directory.Delete(none, true);

            // Its monitor disappears.
            Native.Place(h, new Box(20000, 100, 20500, 600)); await Task.Delay(1700); then = Native.RectOf(h); Check("lost monitor: moves back to one you have", then.R <= -17399 && then.L >= -19001, then + "");

            // A chat file that is locked for a moment.
            string other = Path.Combine(dir, "projects", "p1", "0.jsonl"); SessionInfo pick = new SessionInfo { Path = other, Title = "Chat 1-0" };
            using (new FileStream(other, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { Put(o, "follow", false); Put(o, "pinned", pick); Do(o, "Load", pick); await Task.Delay(1500); }
            await Until(() => o.Feed.Children.Count == 1, 5000); Check("a locked chat file is tried again until it opens", o.Feed.Children.Count == 1, o.Feed.Children.Count + "");

            // One broken action.
            for (int i = 0; i < 2; i++) await o.Dispatcher.BeginInvoke(new Action(delegate { throw new InvalidOperationException("made up"); })).Task.ContinueWith(x => { });
            await Task.Delay(200); string log = Path.Combine(dir, "error.log"); Check("an unexpected error is written down and the window lives on", File.Exists(log) && File.ReadAllText(log).Contains("made up") && o.IsVisible);
            o.Close();
        }

        // A few seconds of real mouse input, only ever pressed over this test's own window.
        static int Mouse(string dir, string mode)
        {
            Application app = Program.Start(); File.Delete(Path.Combine(dir, "mouse.json"));
            Box area = Native.WorkAreas()[0]; double cx = (area.L + area.R) / 2, cy = (area.T + area.B) / 2;
            OverlayWindow o = new OverlayWindow(Path.Combine(dir, "projects"), Path.Combine(dir, "mouse.json")); o.Sender.App = "FakeClaude";
            string held = ""; Native.POINT home; Native.GetCursorPos(out home); var procs = new List<System.Diagnostics.Process>();
            o.Loaded += async delegate
            {
                try
                {
                    IntPtr h = o.Frame.Handle; Box s = new Box(cx - 330, cy - 40, cx + 330, cy + 560); Native.Place(h, s);
                    await Until(() => o.Feed.Children.Count > 3, 4000); await Task.Delay(500);
                    if (mode == "sides") { await SideShots(o, dir, new Box(cx - 330, cy - 200, cx + 330, cy + 200), procs); return; }
                    if (mode == "pair") { await Pair(o, dir, s, procs); return; }
                    if (mode == "zero") { await Zero(o, dir, s, procs); return; }
                    await Pointers(o); if (mode == "only") return;
                    Func<double, double, double, double, IntPtr, Task<bool>> drag = async (x, y, dx, dy, on) =>
                    {
                        SetCursorPos((int)x, (int)y); await Task.Delay(90);
                        Native.POINT p; Native.GetCursorPos(out p);
                        if (Native.GetAncestor(Native.WindowFromPoint(p), 2) != on || Math.Abs(p.X - x) > 2) return false;
                        mouse_event(2, 0, 0, 0, IntPtr.Zero);
                        for (int i = 1; i <= 12; i++) { await Task.Delay(16); SetCursorPos((int)(x + dx * i / 12), (int)(y + dy * i / 12)); }
                        await Task.Delay(60); held = Pointer(); mouse_event(4, 0, 0, 0, IntPtr.Zero); await Task.Delay(120); return true;
                    };
                    bool ok = await drag(s.R - 4, cy + 200, 120, 0, h); Box b = Native.RectOf(h);
                    Check("pointer stays a resize pointer during the drag", held == "we", held);
                    Check("real mouse: right edge resizes", ok && Near(b.W, s.W + 120) && Near(b.L, s.L), ok + " " + b); s = b;
                    ok = await drag(s.L + 4, cy + 200, 90, 0, h); b = Native.RectOf(h);
                    Check("real mouse: left edge resizes", ok && Near(b.W, s.W - 90) && Near(b.R, s.R), ok + " " + b); s = b;
                    ok = await drag((s.L + s.R) / 2, s.T + 4, 0, 60, h); b = Native.RectOf(h);
                    Check("real mouse: top edge resizes", ok && Near(b.T, s.T + 60) && Near(b.B, s.B), ok + " " + b); s = b;
                    ok = await drag(s.L + 6, s.B - 6, -80, -70, h); b = Native.RectOf(h);
                    Check("real mouse: corner resizes both ways", ok && Near(b.L, s.L - 80) && Near(b.B, s.B - 70), ok + " " + b); s = b;
                    ok = await drag(s.L + s.W * .6, s.T + 30, 40, 50, h); b = Native.RectOf(h);
                    Check("real mouse: top bar still moves it", ok && Near(b.L, s.L + 40) && Near(b.T, s.T + 50) && Near(b.W, s.W), ok + " " + b); s = b;
                    Check("real mouse: resting on it turns it solid", o.Attention.Active);

                    Button pic = Find<Button>(o.Feed).First(x => x.Tag is Media && !((Media)x.Tag).IsVideo);
                    Click(pic); await Task.Delay(700); o.Pop.SetDrawing(true); IntPtr ph = new WindowInteropHelper(o.Pop).Handle; Box pb = Native.RectOf(ph);
                    ok = await drag(pb.L + pb.W * .3, pb.T + pb.H * .4, pb.W * .3, pb.H * .2, ph);
                    Check("real mouse: drawing leaves one line", ok && o.Pop.Ink.Strokes.Count == 1, ok + " " + o.Pop.Ink.Strokes.Count);
                    o.Pop.Dismiss(); await Task.Delay(350); SetCursorPos(home.X, home.Y);

                    // Claude covering the left half; the overlay must vanish there and only there.
                    procs.Add(Launch(dir, "FakeOther", new Box(s.L - 60, s.T - 60, s.R + 60, s.B + 60), "SteelBlue")); await Handle(procs[0]);
                    procs.Add(Launch(dir, "FakeClaude", new Box(s.L - 60, s.T - 60, (s.L + s.R) / 2, s.B + 60), "SaddleBrown")); await Handle(procs[1]);
                    o.SetBehindClaude(true); await Task.Delay(500);
                    using (var g = new System.Drawing.Bitmap((int)s.W + 120, (int)s.H + 120)) { using (var gr = System.Drawing.Graphics.FromImage(g)) gr.CopyFromScreen((int)s.L - 60, (int)s.T - 60, 0, 0, g.Size); g.Save(Path.Combine(dir, "out", "15-behind.png")); }
                    Check("on screen: covered by Claude, still over the other app", !Shows(h, .2, .5) && Shows(h, .8, .5));
                }
                catch (Exception e) { Check("mouse run finished", false, e.ToString()); }
                finally { if (mode != "sides") { mouse_event(4, 0, 0, 0, IntPtr.Zero); SetCursorPos(home.X, home.Y); } foreach (var p in procs) try { p.Kill(); } catch (InvalidOperationException) { } o.Close(); }
            };
            app.Run(o); Console.WriteLine(passed + " passed, " + failed + " failed"); return failed;
        }

        // Timings and counts only; never prints chat content.
        static int Perf(string root)
        {
            var t = System.Diagnostics.Stopwatch.StartNew();
            SessionIndex ix = new SessionIndex(root); List<SessionInfo> all = ix.Recent(40);
            Console.WriteLine("index: " + all.Count + " chats, first scan " + t.ElapsedMilliseconds + " ms"); t.Restart(); ix.Recent(40);
            Console.WriteLine("index: rescan " + t.ElapsedMilliseconds + " ms");
            foreach (SessionInfo s in all.Take(8))
            {
                Transcript x = new Transcript(s.Path); t.Restart(); List<Item> items = x.LoadTail(40); long tail = t.ElapsedMilliseconds; t.Restart(); List<Item> old = x.LoadEarlier(40);
                Console.WriteLine(string.Format("{0,6} MB: tail {1} ms, {2} items ({3}); earlier {4} ms, {5} items; working={6}", new FileInfo(s.Path).Length / 1048576, tail, items.Count,
                    string.Join(" ", items.GroupBy(i => i.Kind).Select(g => g.Key + ":" + g.Count())) + " media:" + items.Sum(i => i.Media.Count), t.ElapsedMilliseconds, old.Count, x.TurnOpen));
            }
            string open = SessionIndex.FromWindowTitle(Native.Title(Native.FindApp("claude")));
            Console.WriteLine("Claude window found: " + (Native.FindApp("claude") != IntPtr.Zero) + ", open chat matches a transcript: " + all.Any(s => s.Title == open));
            return 0;
        }

        // Sends into a stand-in page in a throwaway browser window. Never aimed at Claude itself.
        static int SendRun(string process, string chat, string text)
        {
            if (process == "claude") return 1;
            Application app = Program.Start(); SendResult r = SendResult.LostFocus; bool back = false;
            Window own = new Window { Width = 260, Height = 60, Left = 40, Top = 40, Title = "send test", Content = "Testing", Topmost = true, WindowStyle = WindowStyle.ToolWindow };
            own.ContentRendered += async delegate
            {
                IntPtr h = new WindowInteropHelper(own).Handle; Sender.Raise(h); await Task.Delay(250);
                Console.WriteLine("  raised");
                r = await new Sender { App = process, Trace = x => Console.WriteLine("  " + x) }.Send(text.Replace("\\n", "\n"), chat, () => false, h);
                await Task.Delay(250); back = Native.GetForegroundWindow() == h; own.Close();
            };
            app.Run(own);
            Console.WriteLine(r + ", focus returned: " + back);
            return 0;
        }

        // Only a real question may stop a message from being sent, and only a likely approval is mentioned.
        static void Steps()
        {
            string f = Path.GetTempFileName();
            Func<string, string[], Transcript> after = (mode, lines) =>
            {
                File.WriteAllText(f, "{\"type\":\"user\",\"permissionMode\":\"" + mode + "\",\"timestamp\":\"2026-01-01T00:00:00Z\",\"message\":{\"role\":\"user\",\"content\":\"Go\"}}\n" + string.Join("\n", lines) + "\n");
                Transcript x = new Transcript(f); x.LoadTail(40); return x;
            };
            Func<string, string, string> use = (id, name) => "{\"type\":\"assistant\",\"timestamp\":\"2026-01-01T00:00:01Z\",\"message\":{\"role\":\"assistant\",\"stop_reason\":\"tool_use\",\"content\":[{\"type\":\"tool_use\",\"id\":\"" + id + "\",\"name\":\"" + name + "\",\"input\":{}}]}}";
            Func<string, string, string> began = (id, name) => "{\"type\":\"call-started\",\"toolUseId\":\"" + id + "\",\"name\":\"" + name + "\"}";
            Func<string, string> result = id => "{\"type\":\"user\",\"timestamp\":\"2026-01-01T00:00:02Z\",\"message\":{\"role\":\"user\",\"content\":[{\"type\":\"tool_result\",\"tool_use_id\":\"" + id + "\",\"content\":\"ok\"}]}}";

            Transcript q = after("default", new[] { use("a", "Bash") }); Check("a command that hasn't started may need approval", q.MayNeedApproval && !q.Asking);
            q = after("default", new[] { use("a", "Bash"), use("b", "Bash"), began("a", "Bash") }); Check("a step queued behind a running one isn't waiting for you", !q.MayNeedApproval && q.PendingTool().ToolId == "a");
            q = after("default", new[] { use("a", "Bash"), use("b", "Bash"), began("a", "Bash"), result("a") }); Check("its turn comes: now it may need approval", q.MayNeedApproval && q.PendingTool().ToolId == "b");
            q = after("default", new[] { use("a", "Read") }); Check("reading a file never needs approval", !q.MayNeedApproval && q.TurnOpen);
            q = after("auto", new[] { use("a", "Bash") }); Check("auto mode: a quiet command isn't taken for an approval", !q.MayNeedApproval && !q.Asking && q.TurnOpen);
            q = after("auto", new[] { use("a", "AskUserQuestion") }); Check("a question stops sending in any mode", q.Asking);
            q = after("auto", new[] { use("a", "AskUserQuestion"), result("a") }); Check("answered: sending works again", !q.Asking);
            File.Delete(f);

            Check("read back: spacing and list marks don't matter, words do", Sender.Same("Fix this:\n\n\u2022 one\n\u2022 two", "Fix this:\n- one\n- two") && !Sender.Same("Fix this: one", "Fix this: one two") && !Sender.Same(null, "x") && !Sender.Same("", "x"));
            Check("read back: a message without any words still has to match", Sender.Same("?!", "?!") && !Sender.Same("?", "!"));
        }

        static void Logic()
        {
            List<Box> d = new List<Box> { new Box(0, 0, 1000, 800) };
            Box m = Snapper.Move(new Box(12, 300, 212, 500), d, 18);
            Check("drag snaps to left edge", m.L == 0 && m.W == 200, m.ToString());
            m = Snapper.Move(new Box(790, 590, 990, 790), d, 18);
            Check("drag snaps into a corner", m.R == 1000 && m.B == 800, m.ToString());
            m = Snapper.Move(new Box(40, 300, 240, 500), d, 18);
            Check("no snap when far from edges", m.L == 40, m.ToString());
            m = Snapper.Size(new Box(300, 10, 500, 400), 3, d, 18, 100, 100);
            Check("resize snaps the dragged edge only", m.T == 0 && m.B == 400 && m.L == 300, m.ToString());
            m = Snapper.Size(new Box(480, 100, 500, 400), 1, d, 18, 100, 100);
            Check("resize respects minimum width", m.W == 100 && m.R == 500, m.ToString());

            Box work = new Box(0, 0, 1000, 800);
            PopSpot s = Placer.Place(new Box(600, 400, 1000, 800), work, 1600, 900, 40, 1, PopSide.Above);
            Check("pop-out sits on top, same width, aligned", s.Side == PopSide.Above && s.Box.B == 400 && s.Box.L == 600 && s.Box.R == 1000, s.Side + s.Box.ToString());
            s = Placer.Place(new Box(600, 400, 1000, 800), work, 500, 3000, 40, 1, PopSide.Above);
            Check("tall image stays on screen", s.Box.T >= 0 && s.Box.B == 400, s.Box.ToString());
            s = Placer.Place(new Box(700, 0, 1000, 800), work, 1600, 900, 40, 1, PopSide.Above);
            Check("full-height docked window pops to the side", s.Side == PopSide.Left && s.Box.R == 700 && s.Box.T == 0, s.Side + s.Box.ToString());
            s = Placer.Place(new Box(0, 0, 1000, 300), work, 1600, 900, 40, 1, PopSide.Above);
            Check("docked to the top pops below", s.Side == PopSide.Below && s.Box.T == 300, s.Side + s.Box.ToString());

            foreach (PopSide want in Sides)
            {
                s = Placer.Place(new Box(800, 600, 1200, 900), new Box(0, 0, 2000, 1500), 1600, 900, 40, 1, want);
                Check("open space: pops out " + want, s.Side == want, s.Side + "");
                s = Placer.Place(Docked(want), new Box(0, 0, 2000, 1500), 1600, 900, 40, 1, want);
                Check("no room " + want + ": uses the opposite side", s.Side == Across(want), s.Side + "");
            }
            s = Placer.Place(new Box(800, 0, 1300, 1500), new Box(0, 0, 2000, 1500), 1600, 900, 40, 1, PopSide.Below);
            Check("top and bottom both blocked: roomier side", s.Side == PopSide.Left, s.Side + "");
            s = Placer.Place(new Box(0, 500, 2000, 800), new Box(0, 0, 2000, 1500), 1600, 900, 40, 1, PopSide.Left);
            Check("left and right both blocked: roomier of top and bottom", s.Side == PopSide.Below, s.Side + "");
            s = Placer.Place(new Box(400, 600, 900, 860), new Box(0, 0, 2000, 1500), 1600, 900, 40, 1, PopSide.Right);
            Check("beside the window: top and bottom edges line up", s.Box.L == 900 && Near(s.Box.T, 600) && Near(s.Box.B, 860), s.Box + "");
            Sweep();
            Steps();

            Attention t = new Attention();
            Check("starts faded", !t.Update(0, false));
            Check("mouse over makes it solid at once", t.Update(10, true));
            Check("a slip off the edge doesn't fade it", t.Update(60, false) && t.Update(110, true) && t.Update(260, false));
            Check("leaving fades it after a moment", !t.Update(500, false));

            Check("window title gives the chat name", SessionIndex.FromWindowTitle("Fix the - login — Claude") == "Fix the - login" && SessionIndex.FromWindowTitle("Claude") == null);
            Check("hidden app text is removed", Transcript.Clean("<system-reminder>\nx\n</system-reminder>\nhello") == "hello");
        }

        const double R = Flush.Radius;
        static OverlayWindow w; static Native.POINT cursor; static bool over;

        static async Task Live(string dir)
        {
            Native.Desktop = () => new List<Box> { new Box(-9000, 0, -7400, 1300) };
            string prefs = Path.Combine(dir, "settings.json"); File.Delete(prefs);
            w = new OverlayWindow(Path.Combine(dir, "projects"), prefs) { ShowActivated = false, ShowInTaskbar = false };
            w.MouseOver = at0 => over; w.Sender.App = "no-such-app";
            w.SourceInitialized += delegate { w.Frame.Cursor = () => cursor; };
            w.Show();
            await Until(() => w.Feed.Children.Count > 3, 6000); await Task.Delay(700);
            double k = w.Frame.Scale; Box b = Native.RectOf(w.Frame.Handle);
            Check("opens docked bottom right", Near(b.R, -7400) && Near(b.B, 1300), b.ToString());
            Check("newest chat loaded with messages", w.Feed.Children.Count > 3, w.Feed.Children.Count + "");
            Check("scrolled to the latest message", w.Scroll.VerticalOffset >= w.Scroll.ScrollableHeight - 2, w.Scroll.VerticalOffset + "/" + w.Scroll.ScrollableHeight);
            Check("at rest: window and text both see-through", Near2(w.Back.Opacity, .7) && Near2(w.Front.Opacity, .7), w.Back.Opacity + " " + w.Front.Opacity);
            Shot(w, dir, "1-rest");

            Hover(true); cursor = new Native.POINT { X = -7500, Y = 1000 }; await Task.Delay(500);
            Check("mouse over: solid", Near2(w.Back.Opacity, .97) && Near2(w.Front.Opacity, 1), w.Back.Opacity + " " + w.Front.Opacity);
            Shot(w, dir, "2-hover");
            Button fold = Find<Steps>(w.Feed).Last().Children.OfType<Button>().First(); Click(fold);
            w.UpdateLayout(); fold.BringIntoView(new Rect(0, -110, 10, 330)); await Task.Delay(200);
            Shot(w, dir, "11-steps"); Click(fold); w.Scroll.ScrollToEnd(); await Task.Delay(150);
            // Panels that would open on the real screen are drawn directly instead.
            FrameworkElement panel = (FrameworkElement)w.look.Child; panel.Measure(new Size(400, 600)); panel.Arrange(new Rect(panel.DesiredSize)); panel.UpdateLayout();
            StackPanel menu = new StackPanel { Width = 240, Background = (Brush)Application.Current.Resources["Panel"] };
            foreach (string x in new[] { "Follow the chat open in Claude", "Fix the checkout button", "Another chat" }) menu.Children.Add(new MenuItem { Header = x, IsChecked = menu.Children.Count == 0 });
            menu.Measure(new Size(400, 600)); menu.Arrange(new Rect(menu.DesiredSize)); menu.UpdateLayout();
            WrapPanel set = new WrapPanel { Width = 9 * 56, Background = (Brush)Application.Current.Resources["Bg"] };
            foreach (string x in Icons.Names) { FrameworkElement ic = Icons.Make(x, 32); ic.Margin = new Thickness(12); System.Windows.Documents.TextElement.SetForeground(ic, Brushes.White); set.Children.Add(ic); }
            set.Measure(new Size(600, 600)); set.Arrange(new Rect(set.DesiredSize)); set.UpdateLayout(); Shot(set, dir, "14-icons");
            Shot(panel, dir, "12-look"); Shot(menu, dir, "13-menu");
            foreach (Key x in new[] { Key.H, Key.E, Key.Y }) { Type(x); await Task.Delay(200); }
            Check("typing with the mouse resting on it: stays solid", Near2(w.Back.Opacity, .97) && Near2(w.Front.Opacity, 1), w.Back.Opacity + "");
            Hover(false); await Task.Delay(800);
            Type(Key.I); await Task.Delay(400);
            Check("typing with the mouse away: stays see-through", Near2(w.Back.Opacity, .7), w.Back.Opacity + "");

            Check("locked on top to begin with", w.Topmost && Native.IsTopmost(w.Frame.Handle));
            Click(w.Lock); await Task.Delay(100);
            Check("lock click releases it", !w.Topmost && !Native.IsTopmost(w.Frame.Handle));
            Shot(w, dir, "9-unlocked");
            Check("lock choice is saved", !Settings.Load(prefs).OnTop);
            Click(w.Lock); await Task.Delay(100);
            Check("second click locks it again", Native.IsTopmost(w.Frame.Handle));
            Panel bar = (Panel)VisualTreeHelper.GetParent(w.Lock);
            List<Point> spots = bar.Children.Cast<FrameworkElement>().Select(x => x.TranslatePoint(new Point(0, 0), w)).ToList();
            Check("four matching icons at the top right, lock among them", spots.Count == 4 && spots.All(q => Math.Abs(q.Y - spots[0].Y) < .1) && Enumerable.Range(1, 3).All(i => Math.Abs(spots[i].X - spots[i - 1].X - 28) < .1) && w.ActualWidth - spots[3].X - 28 < 6, string.Join(" ", spots));
            Check("docked in the corner: only the top left is rounded", Same(w.Back.CornerRadius, R, 0, 0, 0) && w.Back.BorderThickness.Right == 0 && w.Back.BorderThickness.Left == 1, w.Back.CornerRadius + "");
            Native.Place(w.Frame.Handle, new Box(b.L - 200, b.T - 200, b.R - 200, b.B - 200)); await Task.Delay(60);
            Check("floating free: all four corners rounded", Same(w.Back.CornerRadius, R, R, R, R), w.Back.CornerRadius + "");
            Native.Place(w.Frame.Handle, new Box(b.L, b.T - 200, b.R, b.B - 200)); await Task.Delay(60);
            Check("against one edge: only the far corners rounded", Same(w.Back.CornerRadius, R, 0, 0, R), w.Back.CornerRadius + "");
            Shot(w, dir, "10-edge");
            Native.Place(w.Frame.Handle, new Box(b.L, 0, b.R, 1300)); await Task.Delay(60);
            Check("full height: no rounding where every corner touches", Same(w.Back.CornerRadius, 0, 0, 0, 0), w.Back.CornerRadius + "");
            Native.Place(w.Frame.Handle, b); await Task.Delay(60);

            double rw = w.Prefs.RestWindow;
            List<Slider> sl = ((Panel)((Border)w.look.Child).Child).Children.OfType<Slider>().ToList();
            sl[0].Value = .5; await Task.Delay(100); Check("one slider fades the window and the text alike", sl.Count == 3 && Near2(w.Back.Opacity, .5) && Near2(w.Front.Opacity, .5), sl.Count + " " + w.Back.Opacity + " " + w.Front.Opacity);
            sl[0].Value = 0; await Task.Delay(100);
            Check("the mouse-away slider reaches zero", w.Prefs.RestWindow == 0 && w.Back.Opacity < .001 && w.Front.Opacity < .001, w.Back.Opacity + " " + w.Front.Opacity);
            w.Prefs.Save(prefs); Settings z = Settings.Load(prefs); Check("zero is remembered", z.RestWindow == 0);
            File.WriteAllText(prefs + ".old", "{\"RestWindow\":0.38,\"RestText\":0.32,\"TextSize\":14}"); z = Settings.Load(prefs + ".old"); File.Delete(prefs + ".old"); Check("settings from v1.0 still load", z.RestWindow == .38 && z.TextSize == 14);
            sl[0].Value = rw; await Task.Delay(100);

            // Real move/size messages, driven by a pretend cursor.
            Native.RECT r = Loop(0x216, 0, -300, -40);
            Check("window drag moves freely", Near(r.L, b.L - 300) && Near(r.T, b.T - 40), r.L + "," + r.T);
            r = Loop(0x216, 0, -300, -12);
            Check("window drag snaps to the bottom edge", Near(r.B, 1300) && Near(r.L, b.L - 300), r.L + "," + r.B);
            r = Drag(13, -200, -100);
            Check("corner resize changes both dimensions", Near(r.L, b.L - 200) && Near(r.T, b.T - 100) && Near(r.R, b.R), r.L + "," + r.T);
            Check("edges and corners are grabbable", w.Frame.Edge((int)b.L + 1, (int)(b.T + b.H / 2)) == 10 && w.Frame.Edge((int)b.R - 2, (int)b.B - 2) == 17 && w.Frame.Edge((int)(b.L + b.W / 2), (int)(b.T + b.H / 2)) == 0);

            // Hidden behind Claude, using stand-in windows from other processes.
            Box over1 = new Box(b.L - 20, b.T - 20, b.L + b.W / 2, b.B); Box all1 = new Box(b.L - 30, b.T - 30, b.R, b.B); IntPtr oh = w.Frame.Handle;
            w.Sender.App = "FakeClaude"; var pc = Launch(dir, "FakeClaude", over1, "SaddleBrown"); IntPtr ch = await Handle(pc);
            try
            {
                await Task.Delay(150); Check("setting off: stays over Claude", Shows(oh, .2, .5));
                w.SetBehindClaude(true); await Task.Delay(200);
                Check("setting on: hidden where Claude is, shown elsewhere", !Shows(oh, .2, .5) && Shows(oh, .8, .5) && w.Topmost);
                var po = Launch(dir, "FakeOther", all1, "SteelBlue"); IntPtr fh = await Handle(po);
                try
                {
                    Check("stand-in app is in front", ToFront(fh, ch)); var sw = System.Diagnostics.Stopwatch.StartNew(); await Until(() => Shows(oh, .2, .5) && Shows(oh, .8, .5), 3000);
                    Console.WriteLine("      overlay came back after " + sw.ElapsedMilliseconds + " ms"); Check("another app covers Claude: overlay fully back on top", Shows(oh, .2, .5) && Shows(oh, .8, .5));
                    Check("stand-in Claude is in front", ToFront(ch, fh)); await Task.Delay(250); Check("Claude comes forward: hidden there again", !Shows(oh, .2, .5) && Shows(oh, .8, .5));
                }
                finally { po.Kill(); }
                w.SetBehindClaude(false); await Task.Delay(150); Check("setting off again: fully shown, choice saved", Shows(oh, .2, .5) && !Settings.Load(prefs).BehindClaude);
            }
            finally { pc.Kill(); w.Sender.App = "no-such-app"; }
            using (Tray tray = new Tray(w)) Check("tray menu has its five entries", tray.Menu().Items.Count == 5);

            // Media
            List<Button> tiles = Find<Button>(w.Feed).Where(x => x.Tag is Media).ToList();
            Button pic = tiles.First(x => !((Media)x.Tag).IsVideo && ((Media)x.Tag).Data != null), vid = tiles.FirstOrDefault(x => ((Media)x.Tag).IsVideo);
            Click(pic); await Task.Delay(130);
            Shot(w.Pop, dir, "3-popping");
            await Task.Delay(900);
            Box p = Native.RectOf(new WindowInteropHelper(w.Pop).Handle);
            Check("screenshot pops out above, edges lined up", w.Pop.Side == PopSide.Above && Near(p.L, b.L) && Near(p.R, b.R) && Near(p.B, b.T), p + " vs " + b);
            Check("slide finished in place", Near(((TranslateTransform)w.Pop.Card.RenderTransform).Y, 0) && Near2(w.Pop.Card.Opacity, 1));
            double fit = w.Pop.Zoom; Size v = w.Pop.ViewerSize; Rect sr = w.Pop.StageRect;
            Check("picture fits inside the frame", sr.Width <= v.Width + 1 && sr.Height <= v.Height + 1, sr + " in " + v);
            Point at = new Point(v.Width * .7, v.Height * .4); Point under = new Point((at.X - sr.X) / fit, (at.Y - sr.Y) / fit);
            w.Pop.ZoomAt(at, 3); sr = w.Pop.StageRect;
            Check("zoom keeps the spot under the mouse", Math.Abs((at.X - sr.X) / w.Pop.Zoom - under.X) < 2, sr + "");
            Check("zoomed picture still fills its frame", sr.X <= .5 && sr.Y <= .5 && sr.Right >= v.Width - .5 && sr.Bottom >= v.Height - .5, sr + " in " + v);
            w.Pop.SetDrawing(true);
            Check("pen gets finer when zoomed in", Math.Abs(w.Pop.Ink.DefaultDrawingAttributes.Width * w.Pop.Zoom - 3.5) < .01);
            Draw(w.Pop.Ink, under, 60);
            Shot(w.Pop, dir, "4-zoom-draw");
            w.Pop.Fit(); await Task.Delay(100); Shot(w.Pop, dir, "5-fit-draw");
            BitmapSource flat = w.Pop.Flatten(); Pictures.SavePng(flat, Path.Combine(dir, "out", "6-export.png"));
            Check("export is full resolution with the drawing on it", flat.PixelWidth == 1280 && flat.PixelHeight == 720 && Pixel(flat, (int)under.X + 60, (int)under.Y).R > 200, flat.PixelWidth + "x" + flat.PixelHeight + " " + Pixel(flat, (int)under.X + 60, (int)under.Y));

            // It must travel with the chat window.
            Native.Place(w.Frame.Handle, new Box(b.L - 400, b.T - 60, b.R - 400, b.B - 60)); await Task.Delay(150);
            Box p2 = Native.RectOf(new WindowInteropHelper(w.Pop).Handle);
            Check("pop-out follows when the window moves", Near(p2.L, b.L - 400) && Near(p2.B, b.T - 60), p2 + "");
            Native.Place(w.Frame.Handle, new Box(b.L, 0, b.R, 1300)); await Task.Delay(150);
            Check("pop-out moves beside a full-height window", w.Pop.Side == PopSide.Left, w.Pop.Side + "");
            // The pop-out uses the chat window's fade.
            Func<bool> alike = () => Near2(w.Pop.Back.Opacity, w.Back.Opacity) && Near2(w.Pop.Front.Opacity, w.Front.Opacity);
            var stub = w.MouseOver; w.MouseOver = q => false; await Task.Delay(700);
            Check("mouse away: pop-out fades like the chat, buttons hidden", !w.Attention.Active && alike() && Near2(w.Pop.Back.Opacity, w.Prefs.RestWindow) && Near2(w.Pop.Front.Opacity, w.Prefs.RestWindow) && w.Pop.Tools.Opacity < .01 && w.Pop.Actions.Opacity < .01, w.Pop.Back.Opacity + " " + w.Pop.Front.Opacity);
            BitmapSource faint = w.Pop.Flatten(); Check("a faded pop-out still exports at full strength", Pixel(faint, (int)under.X + 60, (int)under.Y).R > 200 && Pixel(faint, 5, 5).A == 255, Pixel(faint, 5, 5) + "");
            w.MouseOver = q => true; await Task.Delay(400);
            Check("mouse on: pop-out returns with the chat", w.Attention.Active && alike() && Near2(w.Pop.Front.Opacity, 1) && Near2(w.Pop.Tools.Opacity, 1));
            Click((Button)w.Pop.Actions.Children[1]); w.MouseOver = q => false; await Task.Delay(700);
            Check("share menu open: pop-out doesn't fade under it", w.Pop.Menu.IsOpen && Near2(w.Pop.Front.Opacity, 1));
            w.Pop.Menu.IsOpen = false; await Task.Delay(700); Check("share menu closed: it fades again", Near2(w.Pop.Front.Opacity, w.Prefs.RestWindow), w.Pop.Front.Opacity + "");
            w.MouseOver = stub; await Task.Delay(100);

            // Choosing a side in the settings, with a screenshot open.
            var picks = ((Panel)((Border)w.look.Child).Child).Children.OfType<Border>().Select(x => x.Child).OfType<System.Windows.Controls.Primitives.UniformGrid>().First().Children.OfType<RadioButton>().ToList();
            Box free = new Box(-8400, 440, -8000, 860); Native.Place(w.Frame.Handle, free); w.Pop.Fit();
            foreach (PopSide side in new[] { PopSide.Left, PopSide.Below, PopSide.Right, PopSide.Above })
            {
                picks.First(x => (PopSide)x.Tag == side).IsChecked = true; await Task.Delay(450);
                Box q = Native.RectOf(new WindowInteropHelper(w.Pop).Handle); TranslateTransform tt = (TranslateTransform)w.Pop.Card.RenderTransform;
                bool joined = side == PopSide.Left ? Near(q.R, free.L) : side == PopSide.Right ? Near(q.L, free.R) : side == PopSide.Above ? Near(q.B, free.T) : Near(q.T, free.B);
                Check("setting " + side + ": open pop-out moves there and settles", w.Pop.Side == side && joined && Near2(tt.X, 0) && Near2(tt.Y, 0) && Near2(w.Pop.Card.Opacity, 1), w.Pop.Side + " " + q);
                Rect st = w.Pop.StageRect; Size vw = w.Pop.ViewerSize;
                Check("setting " + side + ": whole picture still shows", st.X >= -.5 && st.Y >= -.5 && st.Right <= vw.Width + .5 && st.Bottom <= vw.Height + .5, st + " in " + vw);
                Check("setting " + side + ": remembered", Settings.Load(prefs).PopFrom == side);
            }
            Native.Place(w.Frame.Handle, b); await Task.Delay(100); // docked bottom right
            w.SetPopFrom(PopSide.Right); await Task.Delay(100); Check("Right chosen, docked right: opens left", w.Pop.Side == PopSide.Left, w.Pop.Side + "");
            w.SetPopFrom(PopSide.Below); await Task.Delay(100); Check("Bottom chosen, docked at the bottom: opens on top", w.Pop.Side == PopSide.Above, w.Pop.Side + "");
            Native.Place(w.Frame.Handle, free); await Task.Delay(100); Check("moved away from the edge: back to the chosen side", w.Pop.Side == PopSide.Below, w.Pop.Side + "");
            w.SetPopFrom(PopSide.Above);

            Native.Place(w.Frame.Handle, b); await Task.Delay(100);
            w.Pop.Dismiss(); await Task.Delay(500);
            Check("close slides it away", !w.Pop.IsVisible);

            if (vid != null)
            {
                Click(vid); await Task.Delay(1800); w.Pop.SetPlaying(false); await Task.Delay(200);
                Check("video opens above", w.Pop.IsVisible && w.Pop.Current.IsVideo);
                Rect vr = w.Pop.StageRect; Size vs = w.Pop.ViewerSize;
                Check("whole video is visible, not cropped", vr.X >= -.5 && vr.Y >= -.5 && vr.Right <= vs.Width + .5 && vr.Bottom <= vs.Height + .5 && Math.Abs(vr.X - (vs.Width - vr.Right)) < 1 && (vr.Width > vs.Width - 1 || vr.Height > vs.Height - 1), vr + " in " + vs);
                BitmapSource f = w.Pop.Flatten(); Color c = Pixel(f, f.PixelWidth / 2, f.PixelHeight / 2);
                Check("video frame is really drawn", c.R + c.G + c.B > 60, f.PixelWidth + "x" + f.PixelHeight + " " + c);
                Shot(w.Pop, dir, "7-video"); w.Pop.Dismiss(); await Task.Delay(400);
            }
            else Check("video tile present", false);

            // Live updates
            string file = Directory.GetFiles(Path.Combine(dir, "projects"), "demo.jsonl", SearchOption.AllDirectories)[0];
            int n = w.Feed.Children.Count;
            string stamp = DateTime.UtcNow.ToString("o");
            File.AppendAllText(file, "{\"type\":\"user\",\"timestamp\":\"" + stamp + "\",\"message\":{\"role\":\"user\",\"content\":\"One more thing\"}}\n{\"type\":\"assistant\",\"timestamp\":\"" + stamp + "\",\"message\":{\"stop_reason\":\"end_turn\",\"content\":[{\"type\":\"text\",\"text\":\"half");
            await Task.Delay(1200);
            Check("new message appears, half-written line ignored", w.Feed.Children.Count == n + 1, n + " -> " + w.Feed.Children.Count);
            File.AppendAllText(file, " done\"}]}}\n"); await Task.Delay(1200);
            Check("reply appears once complete", w.Feed.Children.Count == n + 2, w.Feed.Children.Count + "");

            Check("no jump button when already at the end", !Find<Button>(w).Any(x => Equals(x.Content, "Jump to latest") && x.IsVisible));
            Native.Place(w.Frame.Handle, new Box(b.L, b.B - 170 * k, b.R - 60 * k, b.B)); await Task.Delay(300); Shot(w, dir, "8-small");
            w.Close();
            Settings saved = Settings.Load(prefs);
            Check("position and size are remembered", Near(saved.H, 170 * k) && Near(saved.L(), b.L), saved.X + " " + saved.H);
        }

        static bool Same(CornerRadius c, double a, double b, double d, double e) { return c.TopLeft == a && c.TopRight == b && c.BottomRight == d && c.BottomLeft == e; }
        static double L(this Settings s) { return s.X; }
        static bool Near(double a, double b) { return Math.Abs(a - b) <= 2; }
        static bool Near2(double a, double b) { return Math.Abs(a - b) < .02; }
        static async Task Until(Func<bool> f, int ms) { for (int i = 0; i < ms / 50 && !f(); i++) await Task.Delay(50); }
        static void Click(Button b) { b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
        static void Type(Key k) { w.Composer.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w), 0, k) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); }

        static Native.RECT Loop(int msg, int edge, int dx, int dy)
        {
            Native.RECT r; Native.GetWindowRect(w.Frame.Handle, out r);
            IntPtr m = Marshal.AllocHGlobal(16); Marshal.StructureToPtr(r, m, false);
            Native.SendMessage(w.Frame.Handle, 0x231, IntPtr.Zero, IntPtr.Zero);
            cursor.X += dx; cursor.Y += dy;
            Native.SendMessage(w.Frame.Handle, msg, (IntPtr)edge, m);
            r = (Native.RECT)Marshal.PtrToStructure(m, typeof(Native.RECT)); Marshal.FreeHGlobal(m);
            Native.SendMessage(w.Frame.Handle, 0x232, IntPtr.Zero, IntPtr.Zero);
            return r;
        }

        // Press an edge, move, let go, and put the window back.
        static Native.RECT Drag(int hit, int dx, int dy)
        {
            Box was = Native.RectOf(w.Frame.Handle); Native.RECT r; Native.POINT c = cursor;
            Native.SendMessage(w.Frame.Handle, 0xA1, (IntPtr)hit, IntPtr.Zero); cursor.X += dx; cursor.Y += dy;
            Native.SendMessage(w.Frame.Handle, 0x200, IntPtr.Zero, IntPtr.Zero); Native.SendMessage(w.Frame.Handle, 0x202, IntPtr.Zero, IntPtr.Zero);
            Native.GetWindowRect(w.Frame.Handle, out r); cursor.X += 50; Native.SendMessage(w.Frame.Handle, 0x200, IntPtr.Zero, IntPtr.Zero);
            Native.RECT after; Native.GetWindowRect(w.Frame.Handle, out after); Check("resize ends when the button is released", after.L == r.L && after.R == r.R && !w.Frame.Busy);
            Native.Place(w.Frame.Handle, was); cursor = c; return r;
        }

        static void Hover(bool on) { over = on; w.MouseOver = w.MouseOver; }
        static void Press(OverlayWindow o, Key k) { o.Composer.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(o), 0, k) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); }

        static void Draw(InkCanvas ink, Point c, double radius)
        {
            StylusPointCollection p = new StylusPointCollection();
            for (int i = 0; i <= 40; i++) p.Add(new StylusPoint(c.X + radius * Math.Cos(i * Math.PI / 20), c.Y + radius * Math.Sin(i * Math.PI / 20)));
            DrawingAttributes d = ink.DefaultDrawingAttributes.Clone(); d.Width = d.Height = 8;
            ink.Strokes.Add(new Stroke(p, d));
        }

        static Color Pixel(BitmapSource s, int x, int y)
        {
            byte[] b = new byte[4]; new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), b, 4, 0);
            return Color.FromRgb(b[2], b[1], b[0]);
        }

        static IEnumerable<T> Find<T>(DependencyObject o) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            {
                DependencyObject c = VisualTreeHelper.GetChild(o, i);
                if (c is T) yield return (T)c;
                foreach (T t in Find<T>(c)) yield return t;
            }
        }

        // The window drawn over a stand-in desktop, half dark editor and half white page.
        static void Shot(FrameworkElement from, string dir, string name)
        {
            FrameworkElement e = from is Window ? (FrameworkElement)((Window)from).Content : from; double k = 1.75, W = e.ActualWidth, H = e.ActualHeight;
            DrawingVisual v = new DrawingVisual();
            using (DrawingContext dc = v.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(30, 34, 42)), null, new Rect(0, 0, W + 40, H + 40));
                dc.DrawRectangle(Brushes.White, null, new Rect((W + 40) / 2, 0, (W + 40) / 2, H + 40));
                for (int i = 0; i < (H + 40) / 18; i++) dc.DrawText(new FormattedText("desktop behind the window, line " + i + " of an open document", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Consolas"), 12, i % 3 == 0 ? Brushes.SteelBlue : Brushes.Gray, 1), new Point(8 + (i % 2) * W / 2, i * 18));
                dc.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, W, H) }, null, new Rect(20, 20, W, H));
            }
            RenderTargetBitmap b = new RenderTargetBitmap((int)((W + 40) * k), (int)((H + 40) * k), 96 * k, 96 * k, PixelFormats.Pbgra32); b.Render(v);
            Directory.CreateDirectory(Path.Combine(dir, "out")); Pictures.SavePng(b, Path.Combine(dir, "out", name + ".png"));
        }
    }
}
