// The floating chat window.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace LilClaude
{
    public class Settings
    {
        public double X { get; set; } public double Y { get; set; } public double W { get; set; } public double H { get; set; }
        public double RestWindow { get; set; } public double RestText { get; set; } public double MouseWindow { get; set; } public double TextSize { get; set; }
        public bool OnTop { get; set; } public bool BehindClaude { get; set; } public PopSide PopFrom { get; set; } public bool TrayOnly { get; set; }
        public Settings() { OnTop = true; RestWindow = .55; RestText = .9; MouseWindow = .97; TextSize = 13; }

        public static Settings Load(string path)
        {
            Settings s = null;
            try { if (File.Exists(path)) s = Json.New().Deserialize<Settings>(File.ReadAllText(path)); }
            catch (IOException) { } catch (UnauthorizedAccessException) { } catch (ArgumentException) { } catch (InvalidOperationException) { }
            s = s ?? new Settings();
            s.RestWindow = Clamp(s.RestWindow, 0, 1); s.RestText = Clamp(s.RestText, 0, 1); s.MouseWindow = Clamp(s.MouseWindow, .3, 1); s.TextSize = Clamp(s.TextSize, 10, 20);
            if (!Enum.IsDefined(typeof(PopSide), s.PopFrom)) s.PopFrom = PopSide.Above;
            return s;
        }
        static double Clamp(double v, double a, double b) { return double.IsNaN(v) ? b : Math.Max(a, Math.Min(b, v)); }
        public void Save(string path) { try { File.WriteAllText(path, Json.New().Serialize(this)); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    public class OverlayWindow : Window
    {
        readonly string settingsPath, projects;
        public readonly Settings Prefs;
        public readonly Attention Attention = new Attention();
        public readonly Border Back; public readonly Grid Front;
        // Spacing: 12 around and between blocks, 8 inside them, 4 around small controls.
        const double Pad = 12;
        public readonly FeedPanel Feed = new FeedPanel { Margin = new Thickness(Pad, 4, Pad, -8) };
        public readonly TextBox Composer;
        public readonly ScrollViewer Scroll;
        public readonly Button Lock;
        public Frame Frame { get; private set; }
        public MediaPop Pop { get; private set; }
        public readonly Sender Sender = new Sender();
        Func<Native.POINT, bool> over;
        public Func<Native.POINT, bool> MouseOver { get { return over; } set { over = value; if (Frame != null) Wake(); } } // tests swap this
        readonly SessionIndex index;
        readonly Button titleButton, earlier, latest, statusAction;
        readonly TextBlock title = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -2, 0, 0) };
        readonly TextBlock status = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        readonly Ellipse dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        readonly StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal };
        readonly TextBlock hint = new TextBlock { Text = "Message Claude…", IsHitTestVisible = false, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        public readonly TextBlock empty; readonly Border composerBox; readonly DockPanel statusRow; public readonly Popup look;
        readonly DispatcherTimer mouse = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(50) };
        readonly DispatcherTimer poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        readonly DispatcherTimer cutTimer = new DispatcherTimer();
        readonly DispatcherTimer watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        List<SessionInfo> sessions = new List<SessionInfo>();
        readonly List<Item> items = new List<Item>();
        Transcript chat; string chatTitle; bool follow = true, polling, watching, sending, menuOpen, previewRest, shownActive, atEnd = true; int loadId, ticks, tries, limit = 200;
        SessionInfo pinned; string tried, notice; DateTime noticeUntil;

        static object Res(string k) { return Application.Current.Resources[k]; }

        public OverlayWindow(string projects, string settingsPath)
        {
            this.projects = projects; this.settingsPath = settingsPath;
            Prefs = Settings.Load(settingsPath); index = new SessionIndex(projects);
            Title = "lilclaude"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.CanMinimize;
            AllowsTransparency = true; Background = Brushes.Transparent; UseLayoutRounding = true;
            Foreground = (Brush)Res("Text"); FontFamily = new FontFamily("Segoe UI"); Width = 400; Height = 480;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

            Back = new Border { Background = (Brush)Res("Bg"), BorderBrush = (Brush)Res("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(Flush.Radius) };
            Front = new Grid { Margin = new Thickness(1) };
            foreach (GridLength g in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto }) Front.RowDefinitions.Add(new RowDefinition { Height = g });

            // Header
            DockPanel head = new DockPanel { Height = 36, Margin = new Thickness(4, 0, 4, 0), Background = Brushes.Transparent };
            DockPanel t = new DockPanel(); Shape chevron = Icons.Make("chevron"); chevron.Margin = new Thickness(4, 0, -4, 0);
            DockPanel.SetDock(dot, Dock.Left); DockPanel.SetDock(chevron, Dock.Right);
            t.Children.Add(dot); t.Children.Add(chevron); t.Children.Add(title);
            titleButton = new Button { Style = (Style)Res("Ghost"), Content = t, Height = 28, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "Choose a chat" };
            titleButton.Click += delegate { ChatMenu(); };
            Button lookButton = IconButton("gear", "Settings", delegate { });
            Lock = IconButton("locked", "", delegate { SetOnTop(!Prefs.OnTop); });
            buttons.Children.Add(lookButton); buttons.Children.Add(Lock);
            buttons.Children.Add(IconButton("minimize", "Minimize", delegate { PutAway(); }));
            buttons.Children.Add(IconButton("close", "Close", delegate { Close(); }));
            DockPanel.SetDock(buttons, Dock.Right); head.Children.Add(buttons); head.Children.Add(titleButton);
            SizeChanged += delegate { Compact(); };

            // Messages
            earlier = new Button { Style = (Style)Res("Ghost"), Content = "Show earlier messages", Foreground = (Brush)Res("Muted"), FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 4), Visibility = Visibility.Collapsed };
            earlier.Click += delegate { LoadEarlier(); };
            StackPanel inner = new StackPanel(); inner.Children.Add(earlier); inner.Children.Add(Feed);
            Scroll = new ScrollViewer { Style = (Style)Res("FloatingScroll"), Content = inner, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Background = Brushes.Transparent };
            Feed.Scroll = Scroll;
            Scroll.ScrollChanged += delegate(object s, ScrollChangedEventArgs e)
            {
                // Content growth keeps the reader's place; only their own scrolling changes atEnd.
                if (e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0) atEnd = Scroll.VerticalOffset >= Scroll.ScrollableHeight - 24;
                else if (atEnd) Scroll.ScrollToEnd();
                else if (Scroll.VerticalOffset >= Scroll.ScrollableHeight - 2) atEnd = true;
                latest.Visibility = atEnd ? Visibility.Collapsed : Visibility.Visible;
            };
            latest = new Button { Style = (Style)Res("Ghost"), Content = "Jump to latest", FontSize = 11.5, Background = (Brush)Res("Panel"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
            latest.Click += delegate { atEnd = true; Scroll.ScrollToEnd(); };
            empty = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontSize = 13, LineHeight = 20, Foreground = (Brush)Res("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 0, 24, 0), IsHitTestVisible = false };
            Grid middle = new Grid { ClipToBounds = true, Margin = new Thickness(0, 0, 0, 8) }; middle.Children.Add(Scroll); middle.Children.Add(empty); middle.Children.Add(latest);

            // Status
            statusAction = new Button { Style = (Style)Res("Ghost"), Content = "Open Claude", FontSize = 11.5, Foreground = (Brush)Res("Accent"), Margin = new Thickness(4, -4, -8, -4) };
            statusAction.Click += delegate { OpenClaude(); };
            statusRow = new DockPanel { Margin = new Thickness(Pad, 0, Pad, Pad) };
            DockPanel.SetDock(statusAction, Dock.Right); statusRow.Children.Add(statusAction); statusRow.Children.Add(status);

            // Composer
            Composer = new TextBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = (Brush)Res("Text"), CaretBrush = (Brush)Res("Text"), SelectionBrush = (Brush)Res("Accent"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 34, MaxHeight = 120, FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 7, 8, 7), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FocusVisualStyle = null };
            Grid row = new Grid(); row.Children.Add(hint); row.Children.Add(Composer);
            hint.Foreground = (Brush)Res("Muted");
            composerBox = new Border { Child = row, Background = (Brush)Res("Soft"), BorderBrush = (Brush)Res("Line"), BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)Res("Round"), Margin = new Thickness(Pad, 0, Pad, Pad) };
            Composer.TextChanged += delegate { hint.Visibility = Composer.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            Composer.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; Send(); }
                else if (e.Key == Key.Escape && Pop != null) Pop.Dismiss();
            };

            UIElement[] rows = { head, middle, statusRow, composerBox };
            for (int i = 0; i < rows.Length; i++) { Grid.SetRow(rows[i], i); Front.Children.Add(rows[i]); }
            // Windows ignores the mouse over pixels that are fully transparent. This layer is too faint
            // to see, but lets the window notice the mouse even when it is faded to zero.
            Grid root = new Grid { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) }; root.Children.Add(Back); root.Children.Add(Front);
            Content = root;

            look = LookPanel(lookButton);
            lookButton.Click += delegate { look.IsOpen = !look.IsOpen; };

            // Anything that isn't a control is a handle for moving the window.
            MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { if (Frame != null && !e.Handled) { e.Handled = true; Frame.Drag(); } };
            SourceInitialized += delegate { Attach(); };
            Closing += delegate { Remember(); };
            StateChanged += delegate
            {
                // Without a taskbar button a minimized window would leave a stub on the desktop.
                if (WindowState == WindowState.Minimized && Prefs.TrayOnly) Dispatcher.BeginInvoke(new Action(delegate { Hide(); WindowState = WindowState.Normal; }));
                Rest();
            };
            IsVisibleChanged += delegate { Rest(); };
            ShowInTaskbar = !Prefs.TrayOnly;
            Closed += delegate { foreach (DispatcherTimer d in new[] { mouse, poll, watch, cutTimer }) d.Stop(); if (events != null) events.Dispose(); };
            ApplyLock();
            ApplyLook(true);
            ShowStatus();
        }

        Button IconButton(string icon, string tip, Action a) { Button b = new Button { Style = (Style)Res("Icon"), Content = Icons.Make(icon), ToolTip = tip }; b.Click += delegate { a(); }; return b; }

        // ---- window ----

        void Attach()
        {
            Frame = new Frame(this, 230, 120);
            if (over == null) over = delegate(Native.POINT p)
            {
                IntPtr at = Native.GetAncestor(Native.WindowFromPoint(p), 2);
                return at == Frame.Handle || (Pop != null && Pop.IsVisible && at == new WindowInteropHelper(Pop).Handle);
            };
            Box box = new Box(Prefs.X, Prefs.Y, Prefs.X + Prefs.W, Prefs.Y + Prefs.H);
            Native.Place(Frame.Handle, Prefs.W < 100 || Prefs.H < 60 || Lost(box) ? Home() : box);
            Frame.Finished += Remember; Frame.SizeStarted += Feed.BeginResize; Frame.Finished += delegate { Feed.EndResize(atEnd); };
            HwndSource.FromHwnd(Frame.Handle).AddHook(delegate(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
            {
                if (msg == 0x47) { Box now = Native.RectOf(h); if (!Native.IsIconic(h) && Whole(now)) last = now; Square(); if (Pop != null && Pop.IsVisible) Pop.Resize(); if (cutTimer.IsEnabled) CutAway(); } // WM_WINDOWPOSCHANGED
                else if (msg == 0x20) Wake(); // WM_SETCURSOR: the mouse is on it
                return IntPtr.Zero;
            });
            Pop = new MediaPop(this, delegate { return Native.RectOf(Frame.Handle); }) { Prefer = Prefs.PopFrom };
            Pop.SourceInitialized += delegate { HwndSource.FromHwnd(new WindowInteropHelper(Pop).Handle).AddHook(delegate(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) { if (msg == 0x20) Wake(); return IntPtr.Zero; }); };
            ApplyLook(true);
            ApplyLock();
            mouse.Tick += delegate { CheckMouse(); }; poll.Tick += delegate { Poll(); }; watch.Tick += delegate { Watch(); };
            cutTimer.Tick += delegate { if (hurry > 0) hurry--; Pace(); CutAway(); };
            Rest(); BehindChanged();
        }

        // Where it was when last shown properly. Windows shrinks minimized windows to a stub.
        Box last;
        bool Whole(Box b) { return b.W >= Frame.MinW * Frame.Scale - 2 && b.H >= Frame.MinH * Frame.Scale - 2; }

        // Nothing runs while minimized.
        void Rest()
        {
            if (Frame == null) return;
            if (Away) { mouse.Stop(); poll.Stop(); watch.Stop(); }
            else { poll.Start(); watch.Start(); Poll(); Watch(); }
        }

        // First run, or the monitor it was last on is gone.
        static bool Lost(Box b) { return Native.WorkAreas().Sum(a => Native.Overlap(a, b)) < 80 * 40; }
        Box Home()
        {
            Box work = Native.WorkAreaFor(new Box(), Native.WorkAreas()); double k = Frame.Scale;
            return new Box(work.R - Math.Min(400 * k, work.W * .9), work.B - Math.Min(480 * k, work.H * .6), work.R, work.B);
        }

        // Edges resting on the screen edge lose their border and their rounded corners.
        void Square()
        {
            Flush f = Flush.Of(Native.RectOf(Frame.Handle), Native.WorkAreas());
            Shape(Back, f);
        }
        public static void Shape(Border b, Flush f)
        {
            Thickness t = new Thickness(f.L ? 0 : 1, f.T ? 0 : 1, f.R ? 0 : 1, f.B ? 0 : 1);
            CornerRadius c = new CornerRadius(f.TopLeft, f.TopRight, f.BottomRight, f.BottomLeft);
            if (b.BorderThickness != t) b.BorderThickness = t;
            if (b.CornerRadius != c) b.CornerRadius = c;
        }

        public void SetOnTop(bool on) { Prefs.OnTop = on; ApplyLock(); Prefs.Save(settingsPath); }

        public void SetBehindClaude(bool on)
        {
            Prefs.BehindClaude = on; Prefs.Save(settingsPath);
            behindBox.IsChecked = on; BehindChanged();
        }

        // Follows Claude's window from Windows' own notifications, with a slow check for anything they miss.
        WindowEvents events; int hurry; bool cutting;
        void BehindChanged()
        {
            if (Prefs.BehindClaude && events == null) events = new WindowEvents(delegate { hurry = 8; Pace(); CutAway(); });
            else if (!Prefs.BehindClaude && events != null) { events.Dispose(); events = null; }
            Pace(); cutTimer.IsEnabled = Prefs.BehindClaude; CutAway();
        }
        void Pace()
        {
            TimeSpan t = TimeSpan.FromMilliseconds(hurry > 0 || (events != null && events.Moving) ? 30 : 100);
            if (cutTimer.Interval != t) cutTimer.Interval = t;
        }

        public void SetPopFrom(PopSide side)
        {
            Prefs.PopFrom = side; Prefs.Save(settingsPath);
            if (Pop != null) { Pop.Prefer = side; Pop.Resize(); }
        }

        // Not while the settings are open, or turning it on would take the window away mid-click.
        void CutAway()
        {
            if (cutting) return; cutting = true; // trimming the window reports back as a change to it
            bool on = Prefs.BehindClaude && !look.IsOpen && !Away;
            cut.Update(Frame.Handle, Sender.App, on);
            if (Pop != null) popCut.Update(new WindowInteropHelper(Pop).Handle, Sender.App, on && Pop.IsVisible);
            cutting = false;
        }
        public readonly Cutout cut = new Cutout(), popCut = new Cutout();
        CheckBox behindBox, trayBox;

        // From the tray icon: bring the window back wherever it went.
        public void Reveal()
        {
            if (!IsVisible) Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            if (Native.IsIconic(Frame.Handle)) Native.ShowWindow(Frame.Handle, 9);
            if (!Whole(Native.RectOf(Frame.Handle)) && Whole(last)) Native.Place(Frame.Handle, last);
            Activate();
        }
        public void PutAway() { look.IsOpen = false; if (Prefs.TrayOnly) Hide(); else WindowState = WindowState.Minimized; }
        public bool Away { get { return !IsVisible || WindowState == WindowState.Minimized; } }

        public void SetTrayOnly(bool on)
        {
            Prefs.TrayOnly = on; Prefs.Save(settingsPath);
            trayBox.IsChecked = on; ShowInTaskbar = !on; ApplyLock();
        }

        void ApplyLock()
        {
            Topmost = Prefs.OnTop;
            if (Pop != null) Pop.Topmost = Prefs.OnTop;
            Lock.Content = Icons.Make(Prefs.OnTop ? "locked" : "unlocked");
            Lock.Foreground = (Brush)Res(Prefs.OnTop ? "Accent" : "Text");
            Lock.ToolTip = Prefs.OnTop ? "Locked on top. Click to let other windows cover it." : "Click to keep on top of other windows";
        }

        void Remember()
        {
            if (Frame == null || !Whole(last)) return;
            Box b = last;
            Prefs.X = b.L; Prefs.Y = b.T; Prefs.W = b.W; Prefs.H = b.H; Prefs.Save(settingsPath);
        }

        // Small sizes give the space to the conversation.
        void Compact()
        {
            composerBox.Visibility = ActualHeight < 175 ? Visibility.Collapsed : Visibility.Visible;
            ShowStatus();
        }

        // ---- transparency ----

        // The mouse is only followed from when it touches a window until that has faded again.
        void Wake() { if (!mouse.IsEnabled && !Away) { mouse.Start(); CheckMouse(); } }

        void CheckMouse()
        {
            Native.POINT p = Frame.Cursor();
            bool on = (IsVisible && over(p)) || Frame.Busy || look.IsOpen || menuOpen || (Pop != null && Pop.Held);
            Attention.Update(clock.ElapsedMilliseconds, on);
            ApplyLook(false);
            if (!on && !Attention.Active) mouse.Stop();
        }

        public void ApplyLook(bool force)
        {
            bool on = Attention.Active && !previewRest;
            if (!force && on == shownActive) return;
            shownActive = on;
            TimeSpan time = TimeSpan.FromMilliseconds(force ? 0 : on ? 140 : 320);
            Fade(Back, on ? Prefs.MouseWindow : Prefs.RestWindow, time);
            double text = on ? 1 : Prefs.RestText;
            Fade(Front, text, time);
            Fade(buttons, on ? 1 : 0, time);
            // A dark halo keeps light text readable when something bright shows through.
            Front.Effect = !on && Prefs.RestWindow < .85 && Prefs.RestText > 0 ? halo : null;
            if (Pop != null) Pop.Look(on, on ? Prefs.MouseWindow : Prefs.RestWindow, text, time, Front.Effect);
        }
        static readonly System.Windows.Media.Effects.Effect halo = MakeHalo();
        static System.Windows.Media.Effects.Effect MakeHalo()
        {
            System.Windows.Media.Effects.DropShadowEffect e = new System.Windows.Media.Effects.DropShadowEffect { Color = Colors.Black, ShadowDepth = 0, BlurRadius = 7, Opacity = 1, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
            e.Freeze(); return e;
        }
        // 60 frames a second is plenty for a fade. More would crowd out clicks and typing on fast screens.
        public static DoubleAnimation Fading(double to, TimeSpan time) { DoubleAnimation a = new DoubleAnimation(to, time); Timeline.SetDesiredFrameRate(a, 60); return a; }
        public static void Fade(UIElement e, double to, TimeSpan time) { e.BeginAnimation(OpacityProperty, Fading(to, time)); }

        Popup LookPanel(Button at)
        {
            StackPanel p = new StackPanel { Width = 210 };
            Setting(p, "Window, mouse away", 0, 1, Prefs.RestWindow, true, true, v => Prefs.RestWindow = Math.Round(v, 2));
            Setting(p, "Text, mouse away", 0, 1, Prefs.RestText, true, true, v => Prefs.RestText = Math.Round(v, 2));
            Setting(p, "Window, mouse on it", .3, 1, Prefs.MouseWindow, false, true, v => Prefs.MouseWindow = v);
            Setting(p, "Text size", 10, 20, Prefs.TextSize, false, false, v => { double r = Math.Round(v); if (r != Prefs.TextSize) { Prefs.TextSize = r; Rebuild(); } });
            Border b = new Border { Child = p, Background = (Brush)Res("Panel"), BorderBrush = (Brush)Res("Line"), BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)Res("Round"), Padding = new Thickness(Pad) };
            p.Children.Add(new TextBlock { Text = "Pop-out side", FontSize = 12 });
            UniformGrid sides = new UniformGrid { Rows = 1, ToolTip = "Without room there, it uses the opposite side, then whichever other side has more room" };
            foreach (PopSide s in new[] { PopSide.Above, PopSide.Below, PopSide.Left, PopSide.Right })
            {
                PopSide side = s;
                RadioButton r = new RadioButton { Content = side == PopSide.Above ? "Top" : side == PopSide.Below ? "Bottom" : side.ToString(), Tag = side, GroupName = "side", IsChecked = side == Prefs.PopFrom };
                r.Checked += delegate { SetPopFrom(side); };
                sides.Children.Add(r);
            }
            p.Children.Add(new Border { Child = sides, Margin = new Thickness(0, 8, 0, Pad), Background = (Brush)Res("Soft"), CornerRadius = (CornerRadius)Res("Round") });
            behindBox = new CheckBox { Content = "Hide behind Claude", FontSize = 12, IsChecked = Prefs.BehindClaude, ToolTip = "Claude's own window always covers the overlay, even when it is locked on top" };
            behindBox.Click += delegate { SetBehindClaude(behindBox.IsChecked == true); };
            p.Children.Add(behindBox);
            trayBox = new CheckBox { Content = "Hide from taskbar", FontSize = 12, IsChecked = Prefs.TrayOnly, Margin = new Thickness(0, Pad, 0, 0), ToolTip = "Only the icon by the clock shows. Click it to bring the overlay back after minimizing." };
            trayBox.Click += delegate { SetTrayOnly(trayBox.IsChecked == true); };
            p.Children.Add(trayBox);
            Popup pop = new Popup { Child = b, PlacementTarget = at, Placement = PlacementMode.Bottom, HorizontalOffset = -124, VerticalOffset = 4, StaysOpen = false, AllowsTransparency = true };
            pop.Closed += delegate { previewRest = false; Prefs.Save(settingsPath); CutAway(); };
            TextElement.SetForeground(b, (Brush)Res("Text")); TextElement.SetFontFamily(b, FontFamily);
            return pop;
        }

        void Setting(StackPanel to, string label, double min, double max, double value, bool atRest, bool percent, Action<double> set)
        {
            TextBlock number = new TextBlock { FontSize = 11.5, Foreground = (Brush)Res("Muted") };
            Func<double, string> show = v => percent ? Math.Round(v * 100) + "%" : Math.Round(v).ToString();
            DockPanel row = new DockPanel(); DockPanel.SetDock(number, Dock.Right); row.Children.Add(number); row.Children.Add(new TextBlock { Text = label, FontSize = 12 });
            Slider s = new Slider { Minimum = min, Maximum = max, Value = value, Margin = new Thickness(0, 4, 0, Pad) };
            number.Text = show(value);
            s.ValueChanged += delegate { set(s.Value); number.Text = show(s.Value); ApplyLook(true); };
            // While adjusting a "mouse away" value, show what it will really look like.
            s.PreviewMouseLeftButtonDown += delegate { previewRest = atRest; ApplyLook(true); };
            s.PreviewMouseLeftButtonUp += delegate { previewRest = false; ApplyLook(false); };
            to.Children.Add(row); to.Children.Add(s);
        }

        // ---- which chat ----

        async void Watch()
        {
            if (watching) return; watching = true;
            // The taskbar, screen size or monitors may have changed.
            if (!Frame.Busy && !Native.IsIconic(Frame.Handle) && Lost(Native.RectOf(Frame.Handle))) Native.Place(Frame.Handle, Home());
            Square(); Wake();
            try
            {
                // Claude's title is checked every time, but the chat files only now and then, or
                // when Claude shows a chat that isn't the one here.
                string open = null, app = Sender.App, known = follow ? chatTitle : null; bool full = chat == null || ticks++ % 4 == 0;
                List<SessionInfo> found = await Task.Run(() =>
                {
                    open = SessionIndex.FromWindowTitle(Native.Title(Native.FindApp(app)));
                    if (open != tried) { tried = open; tries = 5; }
                    return full || (known != null && open != null && open != known && tries-- > 0) ? index.Recent(40) : null;
                });
                if (found != null) sessions = found; else found = sessions;
                if (follow)
                {
                    SessionInfo pick = Pick(found, open, chat == null ? null : chat.Path);
                    if (pick != null && (chat == null || pick.Path != chat.Path)) Load(pick);
                }
                else if (chat == null && pinned != null) Load(pinned);
                if (chat != null) { SessionInfo now = found.FirstOrDefault(s => s.Path == chat.Path); if (now != null) SetTitle(now.Title); }
                else if (found.Count == 0) SetTitle(null);
                empty.Text = ready != null || found.Count > 0 ? "" : "Your Claude chat will show up here.\n\nOpen the Claude desktop app and start or open a chat under Code. There is nothing to connect.";
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            finally { watching = false; }
        }

        // The chat Claude has open wins; otherwise stay put, or start with the latest one.
        public static SessionInfo Pick(List<SessionInfo> all, string open, string current)
        {
            SessionInfo cur = all.FirstOrDefault(s => s.Path == current);
            if (open != null && cur != null && cur.Title == open) return cur;
            return all.FirstOrDefault(s => s.Title == open) ?? cur ?? (current == null ? all.FirstOrDefault() : null);
        }

        void SetTitle(string s) { chatTitle = s; title.Text = s ?? "Waiting for a chat"; titleButton.ToolTip = s ?? "Choose a chat"; }

        void ChatMenu()
        {
            ContextMenu m = new ContextMenu { PlacementTarget = titleButton, Placement = PlacementMode.Bottom, VerticalOffset = 4, MaxWidth = 340 };
            MenuItem f = new MenuItem { Header = "Follow the chat open in Claude", IsChecked = follow };
            f.Click += delegate { follow = true; Watch(); };
            m.Items.Add(f);
            foreach (SessionInfo s in sessions.Take(15))
            {
                SessionInfo pick = s;
                MenuItem i = new MenuItem { Header = new TextBlock { Text = s.Title, TextTrimming = TextTrimming.CharacterEllipsis }, IsChecked = !follow && chat != null && s.Path == chat.Path };
                i.Click += delegate { follow = false; pinned = pick; SetTitle(pick.Title); Load(pick); };
                m.Items.Add(i);
            }
            m.Closed += delegate { menuOpen = false; };
            menuOpen = true; m.IsOpen = true;
        }

        // ---- messages ----

        async void Load(SessionInfo s)
        {
            int mine = ++loadId;
            Transcript t = new Transcript(s.Path);
            chat = t; SetTitle(s.Title);
            List<Item> first = null; string problem = null;
            try { first = await Task.Run(() => t.LoadTail(40)); }
            catch (IOException e) { problem = e.Message; }
            catch (UnauthorizedAccessException e) { problem = e.Message; }
            if (mine != loadId) return;
            // Having no chat makes Watch try again shortly.
            if (problem != null) { chat = null; Notice("Couldn't read this chat, trying again: " + problem, 5); return; }
            if (Pop != null) Pop.Dismiss();
            items.Clear(); items.AddRange(first); atEnd = true; limit = 200; ready = t;
            Rebuild();
        }
        Transcript ready;

        void Rebuild()
        {
            Feed.Children.Clear();
            AddViews(items, Feed.Children.Count);
            earlier.Visibility = ready != null && ready.HasEarlier ? Visibility.Visible : Visibility.Collapsed;
            if (atEnd) Scroll.ScrollToEnd();
            ShowStatus();
        }

        async void LoadEarlier()
        {
            Transcript t = ready; if (t == null || polling) return;
            polling = true; earlier.IsEnabled = false;
            try
            {
                List<Item> older = await Task.Run(() => t.LoadEarlier(40));
                if (t != ready) return;
                double fromEnd = Scroll.ExtentHeight - Scroll.VerticalOffset;
                items.InsertRange(0, older); atEnd = false; limit = items.Count + 100;
                AddViews(older, 0);
                earlier.Visibility = t.HasEarlier ? Visibility.Visible : Visibility.Collapsed;
                Scroll.UpdateLayout(); Scroll.ScrollToVerticalOffset(Scroll.ExtentHeight - fromEnd);
            }
            catch (IOException) { }
            finally { polling = false; earlier.IsEnabled = true; }
        }

        async void Poll()
        {
            Transcript t = ready;
            if (t == null || t != chat || polling) return;
            polling = true; bool reload = false; long was = t.Position;
            try
            {
                List<Item> fresh = await Task.Run(() => t.Poll());
                if (t != ready || t != chat) return;
                if (fresh == null) reload = true;
                else
                {
                    if (fresh.Count > 0) { items.AddRange(fresh); AddViews(fresh, Feed.Children.Count); }
                    if (t.Position != was) foreach (Steps s in Feed.Children.OfType<Steps>().Where(s => s.Open)) s.Refresh();
                    if (atEnd && items.Count > limit) Shed(t);
                    ShowStatus();
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally { polling = false; }
            if (reload && chatTitle != null) Load(new SessionInfo { Path = t.Path, Title = chatTitle });
        }

        // While you follow along, old messages drop off the top so a long chat stays light.
        // "Show earlier messages" brings them back.
        void Shed(Transcript t)
        {
            int cut = 0, blocks = 0;
            for (int i = 0, n = 0; i < Feed.Children.Count && n <= items.Count - 100; i++)
            {
                Steps s = Feed.Children[i] as Steps;
                if (s == null && (n == 0 || items[n - 1].At != items[n].At)) { cut = n; blocks = i; }
                n += s != null ? s.Items.Count : 1;
            }
            if (cut == 0) return;
            limit = 200; Feed.Children.RemoveRange(0, blocks); items.RemoveRange(0, cut); t.Forget(items[0].At);
            earlier.Visibility = Visibility.Visible;
        }

        void AddViews(List<Item> list, int at)
        {
            Steps steps = at > 0 && at == Feed.Children.Count ? Feed.Children[at - 1] as Steps : null;
            foreach (Item it in list)
            {
                if (it.Kind == Kind.Tool)
                {
                    if (steps == null) { steps = new Steps(this); Feed.Children.Insert(at++, steps); }
                    steps.Items.Add(it);
                    continue;
                }
                if (steps != null) { steps.Refresh(); steps = null; }
                Feed.Children.Insert(at++, View(it));
            }
            if (steps != null) steps.Refresh();
        }

        UIElement View(Item it)
        {
            double size = Prefs.TextSize;
            if (it.Kind == Kind.Note) return new TextBlock { Text = it.Text, FontSize = size - 2, Foreground = (Brush)Res("Muted"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, Pad) };
            StackPanel p = new StackPanel();
            if (it.Text.Length > 0)
            {
                if (it.Kind == Kind.User) p.Children.Add(new TextBlock { Text = it.Text, FontSize = size, LineHeight = size * 1.5, TextWrapping = TextWrapping.Wrap });
                else foreach (UIElement e in Markdown.Render(it.Text, size)) p.Children.Add(e);
            }
            if (it.Media.Count > 0) { WrapPanel w = new WrapPanel { Margin = new Thickness(0, it.Text.Length > 0 ? 8 : 0, -8, -8) }; foreach (Media m in it.Media) w.Children.Add(Tile(m, it.Media.Count == 1 ? 230 : 110)); p.Children.Add(w); }
            foreach (string f in it.Files) p.Children.Add(FileRow(f, size, p.Children.Count > 0 ? 8 : 0));
            Border b = new Border { Child = p, Background = Brushes.Transparent, Margin = new Thickness(0, 0, 0, Pad) };
            if (it.Kind == Kind.User)
            {
                b.Background = (Brush)Res("Softer"); b.CornerRadius = (CornerRadius)Res("Round"); b.Padding = new Thickness(Pad, 8, Pad, 8);
                b.HorizontalAlignment = HorizontalAlignment.Right; b.Margin = new Thickness(40, 0, 0, Pad);
            }
            if (it.Text.Length > 0)
            {
                string text = it.Text; ContextMenu m = new ContextMenu(); MenuItem copy = new MenuItem { Header = "Copy message" };
                copy.Click += delegate { Board.SetText(text); }; m.Items.Add(copy);
                m.Opened += delegate { menuOpen = true; }; m.Closed += delegate { menuOpen = false; };
                b.ContextMenu = m;
            }
            return b;
        }

        UIElement FileRow(string path, double size, double above)
        {
            StackPanel r = new StackPanel { Orientation = Orientation.Horizontal };
            Shape icon = Icons.Make("file"); icon.Margin = new Thickness(0, 0, 8, 0); r.Children.Add(icon);
            r.Children.Add(new TextBlock { Text = System.IO.Path.GetFileName(path), FontSize = size });
            Button b = new Button { Style = (Style)Res("Ghost"), Content = r, Background = (Brush)Res("Soft"), Padding = new Thickness(8, 8, Pad, 8), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, above, 0, 0), ToolTip = "Show in folder" };
            CheckExists(b, path);
            b.Click += delegate { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\""); };
            return b;
        }

        // In the background, since the file may be on a sleeping or disconnected drive.
        static async void CheckExists(Button b, string path) { b.IsEnabled = await Task.Run(() => File.Exists(path)); }

        // A clickable preview. Decoding happens off the UI thread so long chats stay smooth.
        public FrameworkElement Tile(Media m, double height)
        {
            Image img = new Image { Stretch = Stretch.Uniform, MaxHeight = height };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            Grid g = new Grid { MinWidth = 70, MinHeight = 50, Background = (Brush)Res("Soft") };
            g.Children.Add(img);
            if (m.IsVideo)
            {
                g.Children.Add(new Border { Width = 36, Height = 36, CornerRadius = (CornerRadius)Res("Round"), Background = new SolidColorBrush(Color.FromArgb(190, 20, 20, 19)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Child = Icons.Make("play", 20) });
            }
            Button b = new Button { Style = (Style)Res("Ghost"), Padding = new Thickness(0), Content = g, Margin = new Thickness(0, 0, 8, 8), HorizontalAlignment = HorizontalAlignment.Left, ToolTip = m.Name, Tag = m };
            b.Click += delegate { if (Pop.IsVisible && Pop.Current == m) Pop.Dismiss(); else Pop.Open(m); };
            Decode(m, img, (int)(height * 2.5));
            return b;
        }

        static async void Decode(Media m, Image to, int width)
        {
            await decoding.WaitAsync();
            try { to.Source = await Task.Run(() => m.IsVideo ? Native.ShellThumbnail(m.Path, 512) : Pictures.Load(m, width)); }
            catch (Exception e)
            {
                // An unreadable picture keeps its empty tile; clicking it explains why.
                if (!(e is IOException || e is NotSupportedException || e is UnauthorizedAccessException || e is ArgumentException || e is System.Runtime.InteropServices.COMException || e is FileFormatException)) throw;
            }
            finally { decoding.Release(); }
        }
        static readonly System.Threading.SemaphoreSlim decoding = new System.Threading.SemaphoreSlim(2); // leave the other cores alone

        // ---- status and sending ----

        void Notice(string s, double seconds) { notice = s; noticeUntil = DateTime.UtcNow.AddSeconds(seconds); ShowStatus(); }

        bool MaybeWaiting()
        {
            Item p = ready != null && ready.TurnOpen ? ready.PendingTool() : null;
            return p != null && !p.Started;
        }

        void ShowStatus()
        {
            if (statusRow == null || composerBox == null) return;
            string s = null; bool action = false, attention = false;
            bool open = ready != null && ready.TurnOpen;
            Item p = open ? ready.PendingTool() : null;
            double quiet = ready != null ? (DateTime.UtcNow - ready.LastWrite).TotalSeconds : 0;
            if (open && p == null && quiet > 900) open = false; // the session ended without saying so
            if (notice != null && DateTime.UtcNow < noticeUntil) { s = notice; action = attention = true; }
            else if (p != null && p.ToolName == "AskUserQuestion") { s = "Claude is asking you a question"; action = attention = true; }
            else if (p != null && !p.Started && quiet > 6) { s = "Claude may be waiting for your approval"; action = attention = true; }
            else if (open) s = p != null ? p.Text : "Working…";
            status.Text = s ?? "";
            status.Foreground = (Brush)Res(attention ? "Text" : "Muted");
            statusAction.Visibility = action ? Visibility.Visible : Visibility.Collapsed;
            statusRow.Visibility = s == null || (ActualHeight > 0 && ActualHeight < 150) ? Visibility.Collapsed : Visibility.Visible;
            dot.Fill = attention ? (Brush)Res("Accent") : open ? Brushes.MediumSeaGreen : (Brush)Res("Muted");
        }

        void OpenClaude()
        {
            IntPtr h = Native.FindApp(Sender.App);
            if (h == IntPtr.Zero) { Notice("Claude isn't open.", 5); return; }
            if (Native.IsIconic(h)) Native.ShowWindow(h, 9);
            Sender.Raise(h);
        }

        async void Send()
        {
            string text = Composer.Text.Trim();
            if (text.Length == 0 || sending || chatTitle == null) return;
            sending = true; Composer.IsReadOnly = true;
            SendResult r = SendResult.LostFocus;
            try { r = await Sender.Send(text, chatTitle, MaybeWaiting, Frame.Handle); }
            finally { sending = false; Composer.IsReadOnly = false; }
            switch (r)
            {
                case SendResult.Sent: Composer.Clear(); notice = null; Composer.Focus(); ShowStatus(); break;
                case SendResult.NoApp: Notice("Not sent. The Claude app isn't open.", 10); break;
                case SendResult.OtherChat: Notice("Not sent. Claude is showing a different chat; open this one there first.", 12); break;
                case SendResult.Waiting: Notice("Not sent. Claude may be waiting for your approval; answer that first.", 12); break;
                case SendResult.Draft: Notice("Not sent. Claude's message box already has a draft in it.", 12); break;
                case SendResult.NoBox: Notice("Not sent. Click once in Claude's message box, then send again.", 12); break;
                case SendResult.Mismatch: Notice("Your message is in Claude's box but wasn't sent. Check it and press Enter there.", 15); break;
                case SendResult.LostFocus: Notice("Not sent. Another window took focus; check Claude's message box.", 12); break;
            }
        }
    }

    // A run of tool steps folded into one line, with any screenshots kept visible below it.
    public class Steps : StackPanel
    {
        const int Shown = 4;
        public readonly List<Item> Items = new List<Item>();
        readonly OverlayWindow win; readonly TextBlock line; readonly StackPanel detail = new StackPanel { Margin = new Thickness(16, 8, 0, 0), Visibility = Visibility.Collapsed };
        readonly WrapPanel shots = new WrapPanel { Margin = new Thickness(0, 8, -8, -8) };
        readonly RotateTransform turn = new RotateTransform(-90, 8, 8);
        bool expanded, allShots; string drawn = "";
        public bool Open { get { return Items.Any(i => !i.Done) || Signature() != drawn; } }

        public Steps(OverlayWindow w)
        {
            win = w; Margin = new Thickness(0, 0, 0, 12);
            line = new TextBlock { FontSize = w.Prefs.TextSize - 1, Foreground = (Brush)Application.Current.Resources["Muted"], TextTrimming = TextTrimming.CharacterEllipsis };
            Shape arrow = Icons.Make("chevron"); arrow.RenderTransform = turn; arrow.Margin = new Thickness(-4, 1, 4, 0);
            DockPanel row = new DockPanel(); DockPanel.SetDock(arrow, Dock.Left); row.Children.Add(arrow); row.Children.Add(line);
            Button b = new Button { Style = (Style)Application.Current.Resources["Ghost"], Foreground = line.Foreground, Content = row, Margin = new Thickness(-8, -4, 0, -4), HorizontalAlignment = HorizontalAlignment.Left };
            b.Click += delegate { expanded = !expanded; drawn = ""; Refresh(); };
            Children.Add(b); Children.Add(detail); Children.Add(shots);
        }

        string Signature() { return Items.Count + "/" + Items.Count(i => i.Done) + "/" + Items.Sum(i => i.Media.Count); }

        public void Refresh()
        {
            string sig = Signature();
            if (sig == drawn) return;
            drawn = sig;
            int failed = Items.Count(i => i.Failed);
            string head = Items.Count == 1 ? Items[0].Text : Items.Count + " steps";
            turn.Angle = expanded ? 0 : -90;
            line.Text = head + (failed > 0 ? " · " + failed + " failed" : "");
            detail.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            detail.Children.Clear();
            if (expanded) foreach (Item i in Items)
                detail.Children.Add(new TextBlock { Text = (i.Failed ? "✕ " : i.Done ? "✓ " : "… ") + i.Text, FontSize = win.Prefs.TextSize - 1.5, Foreground = line.Foreground, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });

            List<Media> all = Items.SelectMany(i => i.Media).ToList();
            int first = allShots ? 0 : Math.Max(0, all.Count - Shown), want = all.Count - first;
            // Reuse existing tiles so new screenshots don't make the old ones flicker.
            Dictionary<object, UIElement> have = shots.Children.OfType<Button>().Where(b => b.Tag != null).ToDictionary(b => b.Tag, b => (UIElement)b);
            shots.Children.Clear();
            if (first > 0)
            {
                Button more = new Button { Style = (Style)Application.Current.Resources["Ghost"], Content = "+" + first + " earlier", FontSize = 11.5, Background = (Brush)Application.Current.Resources["Soft"], Margin = new Thickness(0, 0, 8, 8), Height = 84 };
                more.Click += delegate { allShots = true; drawn = ""; Refresh(); };
                shots.Children.Add(more);
            }
            foreach (Media m in all.Skip(first)) { UIElement t; shots.Children.Add(have.TryGetValue(m, out t) ? t : win.Tile(m, want == 1 ? 170 : 84)); }
        }
    }
}
