using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Markup;

[assembly: AssemblyTitle("lilclaude")]
[assembly: AssemblyProduct("lilclaude")]
[assembly: AssemblyDescription("A small see-through window for your Claude Code chat")]
[assembly: AssemblyVersion("1.0.1.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace LilClaude
{
    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            string ask = args.Length > 0 ? args[0] : "";
            if (ask == "--quit") { Quit(); return; }
            if (ask == "--setup") Setup.Register();
            Run();
        }

        // Closes the running copy and waits until it is gone, for updating or removing it.
        static void Quit()
        {
            EventWaitHandle h;
            for (int i = 0; i < 100 && EventWaitHandle.TryOpenExisting("lilclaude.Quit", out h); i++) { h.Set(); h.Dispose(); Thread.Sleep(100); }
            Thread.Sleep(300); // the file itself is let go a moment later
        }

        static void Run()
        {
            bool first;
            using (EventWaitHandle again = new EventWaitHandle(false, EventResetMode.AutoReset, "lilclaude.Show", out first))
            {
                if (!first) { again.Set(); return; } // already running: bring that one forward instead
                Application app = Start();
                string here = Folder(); Guard(app, here);
                OverlayWindow w = new OverlayWindow(ProjectsDir(), Path.Combine(here, "settings.json"));
                RegisteredWaitHandle wait = ThreadPool.RegisterWaitForSingleObject(again, delegate
                {
                    app.Dispatcher.BeginInvoke(new Action(delegate { w.Reveal(); }));
                }, null, -1, false);
                using (EventWaitHandle quit = new EventWaitHandle(false, EventResetMode.AutoReset, "lilclaude.Quit"))
                {
                    RegisteredWaitHandle end = ThreadPool.RegisterWaitForSingleObject(quit, delegate { app.Dispatcher.BeginInvoke(new Action(w.Close)); }, null, -1, true);
                    using (new Tray(w)) app.Run(w);
                    wait.Unregister(null); end.Unregister(null); Pictures.CleanTemp();
                }
            }
        }

        // Settings live next to the program, or in your profile if that folder is read-only.
        static string Folder()
        {
            string here = AppDomain.CurrentDomain.BaseDirectory;
            try { using (File.Create(Path.Combine(here, "write.test"), 1, FileOptions.DeleteOnClose)) return here; }
            catch (UnauthorizedAccessException) { } catch (IOException) { }
            return Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "lilclaude")).FullName;
        }

        // One failed action shouldn't take the window down. Repeated failures still do.
        public static void Guard(Application app, string folder)
        {
            string log = Path.Combine(folder, "error.log"); DateTime since = DateTime.MinValue; int count = 0;
            Action<object> note = delegate(object e)
            {
                try { if (File.Exists(log) && new FileInfo(log).Length > 200000) File.Delete(log); File.AppendAllText(log, DateTime.Now.ToString("u") + "  " + e + "\r\n\r\n"); }
                catch (IOException) { } catch (UnauthorizedAccessException) { }
            };
            app.DispatcherUnhandledException += delegate(object s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
            {
                if (DateTime.UtcNow - since > TimeSpan.FromSeconds(30)) { since = DateTime.UtcNow; count = 0; }
                note(e.Exception); e.Handled = ++count <= 5;
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { note(e.ExceptionObject); };
        }

        public static Application Start()
        {
            Application app = new Application();
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("theme.xaml"))
                app.Resources = (ResourceDictionary)XamlReader.Load(s);
            return app;
        }

        static string ProjectsDir()
        {
            string home = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
            if (string.IsNullOrEmpty(home)) home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
            return Path.Combine(home, "projects");
        }
    }
}
