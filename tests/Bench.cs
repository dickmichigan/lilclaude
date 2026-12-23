// Measures what the overlay costs, off-screen, on a heavy made-up chat that is being written to.
// Tests.exe --bench <empty folder> [shift]
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LilClaude
{
    public static class Bench
    {
        [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr p, int kind);
        static bool quick; static string clip;
        static readonly Process me = Process.GetCurrentProcess();
        static void Say(string s, params object[] a) { Console.WriteLine(string.Format(s, a)); Console.Out.Flush(); }
        static double Cpu() { me.Refresh(); return me.TotalProcessorTime.TotalMilliseconds; }
        static double Alloc() { return AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize / 1048576.0; }
        static string Holds() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); me.Refresh(); return string.Format("private {0} MB, handles {1}, gdi {2}, user {3}, threads {4}", me.PrivateMemorySize64 >> 20, me.HandleCount, GetGuiResources(me.Handle, 0), GetGuiResources(me.Handle, 1), me.Threads.Count); }

        [STAThread]
        public static int Main(string[] a)
        {
            if (a[0] == "--bench") a = a.Skip(1).ToArray();
            AppDomain.MonitoringIsEnabled = true;
            string dir = Path.GetFullPath(a[0]); double shift = a.Length > 1 ? double.Parse(a[1]) : 0;
            string live = Make(dir);
            Race(dir);
            if (a.Contains("soft")) RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
            if (a.Contains("hard")) RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.Default;
            quick = a.Contains("quick"); clip = a.FirstOrDefault(x => x.EndsWith(".mp4")); if (clip != null) clip = Path.GetFullPath(clip);
            Native.Desktop = () => new List<Box> { new Box(-9000 - shift, 0, -7400 - shift, 1300) };
            Application app = Program.Start(); app.ShutdownMode = ShutdownMode.OnExplicitShutdown; int errors = 0;
            app.DispatcherUnhandledException += (s, e) => { errors++; Say("ERROR {0}", e.Exception.GetType().Name + ": " + e.Exception.Message); e.Handled = true; };
            app.Startup += async delegate { try { await Run(app, dir, live); } catch (Exception e) { errors++; Say("ERROR {0}", e); } app.Shutdown(); };
            app.Run(); return errors;
        }

        static async Task Phase(string name, int ms, Func<Task> during = null)
        {
            var late = new List<double>(); bool stop = false; Dispatcher ui = Dispatcher.CurrentDispatcher;
            // How long a click would have to wait for the window to react.
            Thread probe = new Thread(delegate() { while (!stop) { long t = Stopwatch.GetTimestamp(); ui.BeginInvoke(DispatcherPriority.Input, new Action(delegate { late.Add((Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency); })); Thread.Sleep(20); } }) { IsBackground = true };
            if (during != null) probe.Start();
            double c = Cpu(), m = Alloc(); Stopwatch w = Stopwatch.StartNew();
            if (during != null) await during(); int left = ms - (int)w.ElapsedMilliseconds; if (left > 0) await Task.Delay(left);
            double s = w.Elapsed.TotalSeconds; c = Cpu() - c; m = Alloc() - m; stop = true; if (during != null) probe.Join();
            late.Sort();
            Say("{0,-34} cpu {1,5:0.00}% of a core  garbage {2,6:0.00} MB/s{3}", name, c / s / 10, m / s, late.Count > 0 ? string.Format("  reacts in {0:0.0} ms typically, {1:0} ms worst", late[late.Count / 2], late[late.Count - 1]) : "");
        }

        static async Task Run(Application app, string dir, string live)
        {
            Stopwatch t = Stopwatch.StartNew();
            OverlayWindow o = new OverlayWindow(Path.Combine(dir, "projects"), Path.Combine(dir, "bench.json")) { ShowActivated = false, ShowInTaskbar = false };
            bool over = false; o.MouseOver = p => over; o.Sender.App = "claude"; o.Show();
            while (o.Feed.Children.Count < 5 && t.ElapsedMilliseconds < 15000) await Task.Delay(5);
            await app.Dispatcher.InvokeAsync(delegate { }, DispatcherPriority.ApplicationIdle);
            Say("{0,-34} {1} ms, {2} blocks", "open and show the chat", t.ElapsedMilliseconds, o.Feed.Children.Count);
            await Task.Delay(2500); Say("{0,-34} {1}", "holding", Holds());
            if (!quick)
            {
                await Phase("resting", 6000);
                o.SetBehindClaude(true); await Phase("resting, hide behind Claude", 6000); o.SetBehindClaude(false);
            }

            IntPtr h = o.Frame.Handle; Box b = Native.RectOf(h);
            if (!quick) await Phase("Claude busy, resting", 8000, async delegate { for (int i = 0; i < 28; i++) { Write(live, i); await Task.Delay(270); } });
            Func<Func<int, Box>, int, Task<string>> size = async (at, n) =>
            {
                var steps = new List<double>();
                for (int i = 0; i < n; i++) { Stopwatch s = Stopwatch.StartNew(); Native.Place(h, at(i)); app.Dispatcher.Invoke(delegate { }, DispatcherPriority.Loaded); steps.Add(s.Elapsed.TotalMilliseconds); await Task.Delay(8); }
                steps.Sort(); return string.Format("{0:0.0} ms typically, {1:0.0} ms worst", steps[n / 2], steps[n - 1]);
            };
            over = true; await Task.Delay(1500);
            await Phase("mouse on it, idle", 3000);
            foreach (double rest in new[] { .55, 0 })
            {
                o.Prefs.RestWindow = rest; o.Prefs.RestText = rest == 0 ? 0 : .9; var gaps = new List<double>(); Stopwatch frame = new Stopwatch(); TimeSpan last = TimeSpan.Zero;
                EventHandler tick = (x, e) => { TimeSpan now = ((RenderingEventArgs)e).RenderingTime; if (now == last) return; last = now; if (frame.IsRunning) gaps.Add(frame.Elapsed.TotalMilliseconds); frame.Restart(); };
                await Phase(rest == 0 ? "fading to nothing and back" : "fading, with halo", 4000, async delegate { for (int i = 0; i < 8; i++) { over = !over; o.MouseOver = o.MouseOver; await Task.Delay(500); } });
                // Counting frames slows them down, so it is done separately.
                for (int i = 0; i < 4; i++) { over = !over; o.MouseOver = o.MouseOver; if (!over) await Task.Delay(200); frame.Reset(); CompositionTarget.Rendering += tick; await Task.Delay(300); CompositionTarget.Rendering -= tick; await Task.Delay(100); }
                gaps.Sort(); Say("{0,-34} {1:0} frames a second, longest gap {2:0} ms", "", 1000 / gaps.Average(), gaps[gaps.Count - 1]);
            }
            // The real path: press the left edge, move, let go.
            Native.POINT hand; Native.GetCursorPos(out hand); o.Frame.Cursor = () => hand; var drag = new List<double>();
            Native.SendMessage(h, 0xA1, (IntPtr)10, IntPtr.Zero);
            for (int i = 0; i < 60; i++) { hand.X -= 5; Stopwatch s = Stopwatch.StartNew(); Native.SendMessage(h, 0x200, IntPtr.Zero, IntPtr.Zero); app.Dispatcher.Invoke(delegate { }, DispatcherPriority.Loaded); drag.Add(s.Elapsed.TotalMilliseconds); await Task.Delay(8); }
            Stopwatch end = Stopwatch.StartNew(); Native.SendMessage(h, 0x202, IntPtr.Zero, IntPtr.Zero); app.Dispatcher.Invoke(delegate { }, DispatcherPriority.Loaded); long tidy = end.ElapsedMilliseconds;
            drag.Sort(); Say("{0,-34} {1:0.0} ms typically, {2:0.0} ms worst, {3} ms to finish", "dragging an edge", drag[30], drag[59], tidy); Native.Place(h, b); await Task.Delay(200);
            Say("{0,-34} {1}", "resize step, height only", await size(i => new Box(b.L, b.T + i * 3, b.R, b.B), 40));
            Say("{0,-34} {1}", "resize step, width", await size(i => new Box(b.L - i * 5, b.T, b.R, b.B), 60));
            Say("{0,-34} {1}", "move step", await size(i => new Box(b.L - i * 5, b.T, b.R - i * 5, b.B), 40));
            Native.Place(h, b); await Task.Delay(300);

            Button pic = All<Button>(o.Feed).First(x => x.Tag is Media); over = true;
            for (int i = 0; i < 3; i++) { o.Pop.Open((Media)pic.Tag); await Task.Delay(350); o.Pop.Dismiss(); await Task.Delay(260); }
            o.Pop.Open((Media)pic.Tag); await Task.Delay(700); var pan = new List<double>(); Size v = o.Pop.ViewerSize;
            for (int i = 0; i < 40; i++) { Stopwatch s = Stopwatch.StartNew(); o.Pop.ZoomAt(new Point(v.Width * i / 40, v.Height / 2), i < 20 ? 1.06 : .95); app.Dispatcher.Invoke(delegate { }, DispatcherPriority.Loaded); pan.Add(s.Elapsed.TotalMilliseconds); await Task.Delay(12); }
            pan.Sort(); Say("{0,-34} {1:0.0} ms typically, {2:0.0} ms worst", "zoom step in the pop-out", pan[20], pan[39]);
            if (clip != null) { o.Pop.Open(new Media { Path = clip, Name = "clip" }); await Task.Delay(900); await Phase("playing a video", 3000); }
            o.Pop.Dismiss(); await Task.Delay(400);
            string was = Holds();
            for (int i = 0; i < 25; i++) { over = i % 2 == 0; o.Pop.Open((Media)pic.Tag); await Task.Delay(120); Write(live, 100 + i); o.Pop.Dismiss(); await Task.Delay(230); }
            over = false; await Task.Delay(800);
            Say("{0,-34} {1}", "before 25 pop-outs", was); Say("{0,-34} {1}", "after", Holds());
            for (int i = 0; i < 900; i++) Write(live, 200 + i, i % 60 == 59); await Task.Delay(2500);
            Say("{0,-34} {1} blocks, {2}", "after 900 more messages", o.Feed.Children.Count, Holds());
            over = true; await Task.Delay(1300); Say("{0,-34} {1}", "resize step then", await size(i => new Box(b.L - i * 5, b.T, b.R, b.B), 30));
            o.Close();
        }

        // Reading the pending step while the file reader runs, as happens when resizing during a reply.
        static void Race(string dir)
        {
            string f = Path.Combine(dir, "race.jsonl"); File.WriteAllText(f, User("go"));
            Transcript t = new Transcript(f); t.LoadTail(10); int bad = 0; long reads = 0; bool stop = false; string kind = "";
            Thread reader = new Thread(delegate() { for (int i = 0; i < 400; i++) { StringBuilder s = new StringBuilder(); for (int j = 0; j < 40; j++) s.Append(Tool("r" + i + "-" + j, false)); File.AppendAllText(f, s.ToString()); t.Poll(); } stop = true; });
            reader.Start(); while (!stop) { try { t.PendingTool(); reads++; } catch (Exception e) { bad++; kind = e.GetType().Name; } } reader.Join(); File.Delete(f);
            Say("{0,-34} {1} failed of {2} {3}", "status read during file reading", bad, reads, kind);
        }

        static IEnumerable<T> All<T>(DependencyObject d) where T : DependencyObject { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) { DependencyObject c = VisualTreeHelper.GetChild(d, i); if (c is T) yield return (T)c; foreach (T x in All<T>(c)) yield return x; } }

        // ---- the made-up chat ----

        static string shot;
        public static string User(string s) { return "{\"type\":\"user\",\"origin\":{\"kind\":\"human\"},\"timestamp\":\"2026-01-01T00:00:00Z\",\"message\":{\"role\":\"user\",\"content\":\"" + s + "\"}}\n"; }
        static string Says(string s) { return "{\"type\":\"assistant\",\"timestamp\":\"2026-01-01T00:00:00Z\",\"message\":{\"role\":\"assistant\",\"stop_reason\":\"tool_use\",\"content\":[{\"type\":\"text\",\"text\":\"" + s + "\"}]}}\n"; }
        public static string Tool(string id, bool done)
        {
            string use = "{\"type\":\"assistant\",\"timestamp\":\"2026-01-01T00:00:00Z\",\"message\":{\"role\":\"assistant\",\"stop_reason\":\"tool_use\",\"content\":[{\"type\":\"tool_use\",\"id\":\"" + id + "\",\"name\":\"Bash\",\"input\":{\"description\":\"Step " + id + "\"}}]}}\n{\"type\":\"call-started\",\"toolUseId\":\"" + id + "\"}\n";
            return done ? use + "{\"type\":\"user\",\"timestamp\":\"2026-01-01T00:00:00Z\",\"message\":{\"role\":\"user\",\"content\":[{\"type\":\"tool_result\",\"tool_use_id\":\"" + id + "\",\"content\":[{\"type\":\"text\",\"text\":\"ok\"}]}]}}\n" : use;
        }
        static string Shot(string id) { return Tool(id, false) + "{\"type\":\"user\",\"timestamp\":\"2026-01-01T00:00:00Z\",\"message\":{\"role\":\"user\",\"content\":[{\"type\":\"tool_result\",\"tool_use_id\":\"" + id + "\",\"content\":[{\"type\":\"image\",\"source\":{\"type\":\"base64\",\"data\":\"" + shot + "\"}}]}]}}\n"; }
        const string Reply = "## Part done\\n\\nThis changes **several things** in `the file` and explains *why* at some length, so the line has to wrap a few times in a narrow window.\\n\\n- First point with a [link](https://example.com)\\n- Second point\\n\\n| A | B |\\n|---|---|\\n| 1 | 2 |\\n\\n```\\ncode here\\n```";
        static void Write(string file, int i, bool picture = false) { File.AppendAllText(file, picture ? Shot("p" + i) : i % 3 == 0 ? Says(Reply) : Tool("w" + i, true)); }

        public static string Make(string dir)
        {
            Directory.CreateDirectory(dir);
            string root = Path.Combine(dir, "projects"); if (Directory.Exists(root)) Directory.Delete(root, true); File.Delete(Path.Combine(dir, "bench.json"));
            byte[] px = new byte[900 * 500 * 4]; Random r = new Random(1); for (int i = 0; i < px.Length; i++) px[i] = (byte)(i / 900 % 200 + r.Next(24));
            JpegBitmapEncoder e = new JpegBitmapEncoder { QualityLevel = 85 }; e.Frames.Add(BitmapFrame.Create(BitmapSource.Create(900, 500, 96, 96, PixelFormats.Bgr32, null, px, 3600)));
            using (MemoryStream m = new MemoryStream()) { e.Save(m); shot = Convert.ToBase64String(m.ToArray()); }
            for (int d = 0; d < 30; d++) for (int n = 0; n < 6; n++)
            {
                Directory.CreateDirectory(Path.Combine(root, "p" + d)); string f = Path.Combine(root, "p" + d, n + ".jsonl");
                File.WriteAllText(f, User("hello") + "{\"type\":\"custom-title\",\"customTitle\":\"Chat " + d + "-" + n + "\"}\n"); File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddHours(-1 - d));
            }
            string live = Path.Combine(root, "p0", "live.jsonl"); StringBuilder s = new StringBuilder("{\"type\":\"custom-title\",\"customTitle\":\"The busy chat\"}\n");
            for (int i = 0; i < 160; i++) { s.Append(User("Question " + i)); for (int j = 0; j < 4; j++) { s.Append(Tool("t" + i + "-" + j, true)); s.Append(Says(Reply)); } if (i % 8 == 0) s.Append(Shot("s" + i)); }
            File.WriteAllText(live, s.ToString()); return live;
        }
    }
}
