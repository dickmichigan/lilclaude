// The viewer that slides out of the top of the chat window: zoom, pan, draw, share, close.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LilClaude
{
    public class MediaPop : Window
    {
        const double Bar = 36, MaxZoom = 12;
        static readonly string[] Inks = { "#F0484D", "#FFD43B", "#40C463", "#4DA3FF", "#FFFFFF" };
        readonly Window host; readonly Func<Box> hostBox;
        // The card slides; its frame and its content fade separately, like the chat window's.
        public readonly Border Card, Back; public readonly DockPanel Front = new DockPanel();
        public readonly StackPanel Tools = new StackPanel { Orientation = Orientation.Horizontal }, Actions = new StackPanel { Orientation = Orientation.Horizontal };
        readonly DockPanel top = new DockPanel { Height = Bar, Margin = new Thickness(4, 0, 4, 0) };
        public readonly InkCanvas Ink = new InkCanvas();
        public Media Current { get; private set; }
        public PopSide Side { get; private set; } // where it is
        public PopSide Prefer;                    // where it should be when there is room
        public double Zoom { get; private set; }
        public double FitZoom { get; private set; }
        readonly TranslateTransform slide = new TranslateTransform();
        readonly Canvas viewer = new Canvas { ClipToBounds = true, Background = Brushes.Transparent };
        readonly Grid stage = new Grid { ClipToBounds = true };
        readonly MatrixTransform view = new MatrixTransform();
        readonly Border frame = new Border { Background = new SolidColorBrush(Color.FromRgb(20, 20, 19)) };
        readonly Image image = new Image { Stretch = Stretch.Fill };
        readonly MediaElement video = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, ScrubbingEnabled = true, Stretch = Stretch.Fill };
        readonly TextBlock name = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontSize = 12, Margin = new Thickness(4, -2, 4, 0) };
        readonly TextBlock message = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(20) };
        readonly StackPanel inkTools = new StackPanel { Orientation = Orientation.Horizontal };
        readonly Button pen, undo, zoomLabel, play, mute, share;
        readonly Slider seek = new Slider { Minimum = 0, Maximum = 1, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock clock = new TextBlock { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, -2, 8, 0) };
        readonly DockPanel videoBar = new DockPanel { Height = Bar, Margin = new Thickness(4, 0, 4, 0) };
        readonly DispatcherTimer tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        readonly Stack<StrokeCollection> history = new Stack<StrokeCollection>();
        double natW = 16, natH = 9, ox, oy; bool drawing, playing, syncing, closing, menuOpen; int load;
        Point grab; bool panning, moved; BitmapSource full;

        static object Res(string k) { return Application.Current.Resources[k]; }

        public MediaPop(Window host, Func<Box> hostBox)
        {
            this.host = host; this.hostBox = hostBox;
            Owner = host; ShowInTaskbar = false; ShowActivated = false;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true;
            Background = Brushes.Transparent; Foreground = (Brush)Res("Text"); FontFamily = new FontFamily("Segoe UI");
            Title = "lilclaude media"; UseLayoutRounding = true;

            pen = Tool("pen", "Draw (D)", delegate { SetDrawing(!drawing); });
            undo = Tool("undo", "Undo (Ctrl+Z)", delegate { Undo(); });
            Button clear = Tool("trash", "Clear drawing", delegate { ClearInk(); });
            foreach (string c in Inks)
            {
                Color col = (Color)ColorConverter.ConvertFromString(c);
                Button b = new Button { Style = (Style)Res("Ghost"), Width = 24, Height = 28, Padding = new Thickness(0), Tag = col, Content = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(col), BorderBrush = Brushes.White } };
                b.Click += delegate { PickInk(col); };
                inkTools.Children.Add(b);
            }
            inkTools.Children.Add(undo); inkTools.Children.Add(clear);

            zoomLabel = new Button { Style = (Style)Res("Ghost"), FontSize = 11, Height = 28, Padding = new Thickness(8, 3, 8, 5), ToolTip = "Fit to window (0)" };
            zoomLabel.Click += delegate { Fit(); };
            share = Tool("share", "Share", delegate { ShareMenu(); });
            Button close = Tool("close", "Close (Esc)", delegate { Dismiss(); });

            foreach (Button b in new[] { zoomLabel, share, close }) Actions.Children.Add(b);
            Tools.Children.Add(pen); Tools.Children.Add(inkTools);
            DockPanel.SetDock(Actions, Dock.Right); DockPanel.SetDock(Tools, Dock.Left);
            top.Children.Add(Actions); top.Children.Add(Tools); top.Children.Add(name);

            play = Tool("pause", "Play or pause (Space)", delegate { SetPlaying(!playing); });
            mute = Tool("sound", "Mute", delegate { video.IsMuted = !video.IsMuted; mute.Content = Icons.Make(video.IsMuted ? "muted" : "sound"); });
            DockPanel.SetDock(play, Dock.Left); DockPanel.SetDock(mute, Dock.Right); DockPanel.SetDock(clock, Dock.Right);
            videoBar.Children.Add(play); videoBar.Children.Add(mute); videoBar.Children.Add(clock); videoBar.Children.Add(seek);
            seek.ValueChanged += delegate { if (!syncing) Seek(seek.Value); };

            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            Ink.Background = Brushes.Transparent; Ink.ClipToBounds = true; Ink.UseCustomCursor = true; Ink.Cursor = Cursors.Pen;
            Ink.StrokeCollected += delegate(object s, InkCanvasStrokeCollectedEventArgs e)
            {
                history.Push(new StrokeCollection(Ink.Strokes.Where(k => k != e.Stroke)));
                Buttons();
            };
            stage.Children.Add(image); stage.Children.Add(video); stage.Children.Add(Ink);
            stage.RenderTransform = view; viewer.Children.Add(stage);
            Grid middle = new Grid(); middle.Children.Add(viewer); middle.Children.Add(message);

            Front.Margin = new Thickness(1);
            DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(videoBar, Dock.Bottom);
            Front.Children.Add(top); Front.Children.Add(videoBar);
            frame.Child = middle; Front.Children.Add(frame);
            Back = new Border { CornerRadius = new CornerRadius(Flush.Radius), Background = (Brush)Res("Bg"), BorderBrush = (Brush)Res("Line"), BorderThickness = new Thickness(1) };
            // Too faint to see, but lets the pop-out notice the mouse when it is faded to zero.
            Card = new Border { Child = new Grid { Children = { Back, Front } }, Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), RenderTransform = slide };
            Content = new Grid { ClipToBounds = true, Children = { Card } };

            viewer.SizeChanged += delegate { bool wasFit = Zoom <= FitZoom * 1.001; Measure2(); if (wasFit) Fit(); else Apply(); };
            viewer.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e) { ZoomAt(e.GetPosition(viewer), Math.Pow(1.0018, e.Delta)); e.Handled = true; };
            viewer.PreviewMouseDown += GrabStart; viewer.PreviewMouseMove += GrabMove; viewer.PreviewMouseUp += GrabEnd;
            PreviewKeyDown += delegate(object s, KeyEventArgs e) { e.Handled = Shortcut(e.Key); };

            video.MediaOpened += delegate
            {
                if (video.NaturalVideoWidth > 0) { natW = video.NaturalVideoWidth; natH = video.NaturalVideoHeight; Resize(); Fit(); }
                if (video.NaturalDuration.HasTimeSpan) seek.Maximum = Math.Max(.1, video.NaturalDuration.TimeSpan.TotalSeconds);
            };
            video.MediaEnded += delegate { video.Position = TimeSpan.Zero; SetPlaying(false); };
            video.MediaFailed += delegate { Fail("Windows can't play this video format here. Use Share, then Open in default app."); };
            tick.Tick += delegate
            {
                if (playing) { syncing = true; seek.Value = video.Position.TotalSeconds; syncing = false; }
                clock.Text = Time(video.Position.TotalSeconds) + " / " + Time(seek.Maximum);
            };
            Closed += delegate { tick.Stop(); video.Close(); };
            PickInk((Color)ColorConverter.ConvertFromString(Inks[0]));
            SetDrawing(false);
        }

        Button Tool(string icon, string tip, Action act)
        {
            Button b = new Button { Style = (Style)Res("Icon"), Content = Icons.Make(icon), ToolTip = tip };
            b.Click += delegate { act(); };
            return b;
        }

        static string Time(double s) { TimeSpan t = TimeSpan.FromSeconds(Math.Max(0, s)); return string.Format("{0}:{1:00}", (int)t.TotalMinutes, t.Seconds); }

        // ---- opening and closing ----

        public async void Open(Media m)
        {
            int mine = ++load;
            Current = m; closing = false; full = null; message.Text = "";
            Ink.Strokes.Clear(); history.Clear(); SetDrawing(false);
            tick.Stop(); playing = false; video.Close(); video.Source = null; image.Source = null;
            name.Text = m.Name ?? ""; name.ToolTip = m.Path;
            bool isVideo = m.IsVideo;
            videoBar.Visibility = video.Visibility = isVideo ? Visibility.Visible : Visibility.Collapsed;
            image.Visibility = isVideo ? Visibility.Collapsed : Visibility.Visible;

            BitmapSource bmp = null; string problem = null;
            try { bmp = await Task.Run(() => isVideo ? Native.ShellThumbnail(m.Path, 256) : Pictures.Load(m, 0)); }
            catch (Exception e)
            {
                if (!(e is IOException || e is NotSupportedException || e is UnauthorizedAccessException || e is ArgumentException || e is System.Runtime.InteropServices.COMException || e is FileFormatException)) throw;
                problem = "This file can't be shown here.";
            }
            if (mine != load) return;
            natW = bmp != null ? bmp.PixelWidth : 16; natH = bmp != null ? bmp.PixelHeight : 9;
            if (!isVideo) { full = bmp; image.Source = bmp; }
            // Until the video reports its real size, its thumbnail gives the right shape.
            else if (natW < 400) { natW *= 4; natH *= 4; }

            bool fresh = !IsVisible;
            if (fresh) { Card.Opacity = 0; Show(); }
            Resize(); Fit(); Buttons();
            if (problem != null) Fail(problem);
            if (isVideo) { seek.Maximum = 1; syncing = true; seek.Value = 0; syncing = false; video.Source = new Uri(m.Path); tick.Start(); SetPlaying(true); }
            Animate(true, null);
        }

        void Fail(string why) { message.Text = why; SetPlaying(false); }

        public void Dismiss()
        {
            if (closing || !IsVisible) return;
            closing = true; load++;
            video.Pause(); playing = false;
            Animate(false, delegate { if (closing) { closing = false; tick.Stop(); video.Close(); video.Source = null; image.Source = null; full = null; Current = null; Hide(); } });
        }

        // The card starts fully hidden behind the chat window's edge and slides out from it.
        void Animate(bool show, Action done)
        {
            double w = ActualWidth, h = ActualHeight, dx = 0, dy = 0;
            if (Side == PopSide.Above) dy = h; else if (Side == PopSide.Below) dy = -h; else dx = Side == PopSide.Left ? w : -w;
            Duration d = TimeSpan.FromMilliseconds(show ? 300 : 200);
            IEasingFunction ease = new CubicEase { EasingMode = show ? EasingMode.EaseOut : EasingMode.EaseIn };
            DoubleAnimation x = new DoubleAnimation(show ? 0 : dx, d) { EasingFunction = ease }, y = new DoubleAnimation(show ? 0 : dy, d) { EasingFunction = ease };
            if (show && Card.Opacity < 1) { x.From = dx; y.From = dy; }
            if (done != null) y.Completed += delegate { done(); };
            slide.BeginAnimation(TranslateTransform.XProperty, x);
            slide.BeginAnimation(TranslateTransform.YProperty, y);
            Card.BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(show ? 160 : 200)));
        }

        // Called by the chat window with its own fade, so both always look the same.
        public void Look(bool on, double window, double content, TimeSpan time, System.Windows.Media.Effects.Effect halo)
        {
            OverlayWindow.Fade(Back, window, time); OverlayWindow.Fade(Front, content, time);
            frame.Background.BeginAnimation(Brush.OpacityProperty, OverlayWindow.Fading(window, time));
            OverlayWindow.Fade(Tools, on ? 1 : 0, time); OverlayWindow.Fade(Actions, on ? 1 : 0, time);
            top.Effect = videoBar.Effect = message.Effect = halo;
        }

        // In use even if the mouse has left it: mid-stroke, mid-drag, or with its menu open.
        public bool Held { get { return IsVisible && !closing && (menuOpen || (Menu != null && Menu.IsOpen) || IsMouseCaptureWithin); } }
        public ContextMenu Menu { get; private set; } // the share menu, once opened

        // Re-attach to the chat window after it moves or changes size.
        public void Resize()
        {
            IntPtr h = new WindowInteropHelper(this).Handle;
            if (h == IntPtr.Zero || !IsVisible) return;
            double k = VisualTreeHelper.GetDpi(host).DpiScaleX;
            Box b = hostBox();
            bool bar = videoBar.Visibility == Visibility.Visible;
            frame.Margin = new Thickness(8, 0, 8, bar ? 4 : 8);
            double chrome = (Bar + 2 + (bar ? Bar + 4 : 8)) * k;
            PopSpot s = Placer.Place(b, Native.WorkAreaFor(b, Native.WorkAreas()), natW, natH, chrome, k, Prefer);
            bool moved = Side != s.Side; Side = s.Side;
            Card.Margin = new Thickness(Side == PopSide.Right ? 8 : 0, Side == PopSide.Below ? 8 : 0, Side == PopSide.Left ? 8 : 0, Side == PopSide.Above ? 8 : 0);
            Thickness m = Card.Margin;
            Flush f = Flush.Of(new Box(s.Box.L + m.Left * k, s.Box.T + m.Top * k, s.Box.R - m.Right * k, s.Box.B - m.Bottom * k), Native.WorkAreas());
            OverlayWindow.Shape(Back, f);
            Native.Place(h, s.Box);
            Measure2();
            // Slide out again when it switches sides, rather than jumping there.
            if (moved && !closing) { Card.BeginAnimation(OpacityProperty, null); Card.Opacity = 0; Animate(true, null); }
        }

        // ---- zoom and pan, always kept inside the frame ----

        void Measure2()
        {
            stage.Width = natW; stage.Height = natH;
            if (viewer.ActualWidth > 0 && viewer.ActualHeight > 0) FitZoom = Math.Min(4, Math.Min(viewer.ActualWidth / natW, viewer.ActualHeight / natH));
        }

        public void Fit() { Zoom = FitZoom; Apply(); }

        public void ZoomAt(Point p, double factor)
        {
            double z = Math.Max(FitZoom, Math.Min(MaxZoom * Math.Max(1, FitZoom), Zoom * factor));
            ox = p.X - (p.X - ox) * z / Zoom; oy = p.Y - (p.Y - oy) * z / Zoom;
            Zoom = z; Apply();
        }

        void Apply()
        {
            if (Zoom < FitZoom) Zoom = FitZoom;
            ox = Bound(ox, natW * Zoom, viewer.ActualWidth); oy = Bound(oy, natH * Zoom, viewer.ActualHeight);
            view.Matrix = new Matrix(Zoom, 0, 0, Zoom, ox, oy);
            zoomLabel.Content = Math.Round(100 * Zoom / Math.Max(.0001, FitZoom)) + "%";
            Nib();
        }

        static double Bound(double at, double size, double room) { return size <= room ? (room - size) / 2 : Math.Max(room - size, Math.Min(0, at)); }

        public Rect StageRect { get { return new Rect(ox, oy, natW * Zoom, natH * Zoom); } }
        public Size ViewerSize { get { return new Size(viewer.ActualWidth, viewer.ActualHeight); } }

        void GrabStart(object s, MouseButtonEventArgs e)
        {
            bool pan = e.ChangedButton == MouseButton.Left ? !drawing : true;
            if (!pan) return;
            if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2 && !Current.IsVideo) { if (Zoom > FitZoom * 1.01) Fit(); else ZoomAt(e.GetPosition(viewer), 2.5); e.Handled = true; return; }
            grab = e.GetPosition(viewer); panning = true; moved = false; viewer.CaptureMouse(); e.Handled = true;
        }
        void GrabMove(object s, MouseEventArgs e)
        {
            if (!panning) return;
            Point p = e.GetPosition(viewer);
            if (!moved && (p - grab).Length < 4) return;
            moved = true; ox += p.X - grab.X; oy += p.Y - grab.Y; grab = p; Apply();
        }
        void GrabEnd(object s, MouseButtonEventArgs e)
        {
            if (!panning) return;
            panning = false; viewer.ReleaseMouseCapture(); e.Handled = true;
            if (!moved && Current != null && Current.IsVideo && e.ChangedButton == MouseButton.Left) SetPlaying(!playing);
        }

        // ---- drawing ----

        public void SetDrawing(bool on)
        {
            drawing = on;
            Ink.EditingMode = on ? InkCanvasEditingMode.Ink : InkCanvasEditingMode.None;
            Ink.IsHitTestVisible = on;
            inkTools.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            name.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            pen.Foreground = (Brush)Res(on ? "Accent" : "Text");
            if (on && playing) SetPlaying(false);
        }

        void PickInk(Color c)
        {
            Ink.DefaultDrawingAttributes = new DrawingAttributes { Color = c, FitToCurve = true };
            foreach (Button b in inkTools.Children.OfType<Button>()) { Border dot = b.Content as Border; if (dot != null) dot.BorderThickness = new Thickness((Color)b.Tag == c ? 2 : 0); }
            Nib();
        }

        // Same visible thickness at every zoom level.
        void Nib() { if (Zoom > 0) Ink.DefaultDrawingAttributes.Width = Ink.DefaultDrawingAttributes.Height = Math.Max(DrawingAttributes.MinWidth, 3.5 / Zoom); }

        void Undo() { if (history.Count == 0) return; Ink.Strokes = history.Pop(); Buttons(); }
        void ClearInk() { if (Ink.Strokes.Count == 0) return; history.Push(new StrokeCollection(Ink.Strokes)); Ink.Strokes = new StrokeCollection(); Buttons(); }
        void Buttons() { undo.IsEnabled = history.Count > 0; }

        // ---- video ----

        public void SetPlaying(bool on)
        {
            playing = on;
            if (Current != null && Current.IsVideo) { if (on) video.Play(); else video.Pause(); }
            play.Content = Icons.Make(on ? "pause" : "play");
        }
        void Seek(double s) { video.Position = TimeSpan.FromSeconds(s); }

        bool Shortcut(Key k)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (k == Key.Escape) Dismiss();
            else if (ctrl && k == Key.Z) Undo();
            else if (ctrl && k == Key.C) CopyOut();
            else if (ctrl && k == Key.S) SaveOut();
            else if (!ctrl && k == Key.D) SetDrawing(!drawing);
            else if (!ctrl && (k == Key.D0 || k == Key.NumPad0)) Fit();
            else if (k == Key.Space && Current != null && Current.IsVideo) SetPlaying(!playing);
            else return false;
            return true;
        }

        // ---- sharing ----

        // What you see, at full resolution: the picture or current video frame plus any drawing.
        public BitmapSource Flatten()
        {
            Rect r = new Rect(0, 0, natW, natH);
            DrawingVisual v = new DrawingVisual();
            using (DrawingContext dc = v.RenderOpen())
            {
                dc.PushClip(new RectangleGeometry(r));
                if (Current.IsVideo) dc.DrawRectangle(new VisualBrush(video) { Stretch = Stretch.Fill }, null, r); else dc.DrawImage(full, r);
                Ink.Strokes.Draw(dc);
                dc.Pop();
            }
            RenderTargetBitmap b = new RenderTargetBitmap((int)natW, (int)natH, 96, 96, PixelFormats.Pbgra32);
            b.Render(v); b.Freeze();
            return b;
        }

        // An untouched video is shared as the video itself; everything else as a picture.
        bool AsFile { get { return Current.IsVideo && Ink.Strokes.Count == 0; } }

        void ShareMenu()
        {
            if (Current == null) return;
            ContextMenu m = new ContextMenu { PlacementTarget = share, Placement = PlacementMode.Bottom, VerticalOffset = 4 };
            bool ok = AsFile || full != null || Current.IsVideo;
            Add(m, AsFile ? "Copy video file" : Current.IsVideo ? "Copy this frame" : "Copy image", ok, delegate { CopyOut(); });
            Add(m, "Save as…", ok, delegate { SaveOut(); });
            Add(m, "Share with Windows…", ok, delegate { WindowsShare(); });
            if (Current.Path != null)
            {
                string p = Current.Path;
                Add(m, "Show in folder", true, delegate { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + p + "\""); });
                Add(m, "Open in default app", true, delegate { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(p) { UseShellExecute = true }); } catch (System.ComponentModel.Win32Exception) { } });
            }
            Menu = m; m.IsOpen = true;
        }
        static void Add(ContextMenu m, string text, bool on, Action a) { MenuItem i = new MenuItem { Header = text, IsEnabled = on }; i.Click += delegate { a(); }; m.Items.Add(i); }

        void CopyOut()
        {
            if (Current == null) return;
            if (AsFile) { System.Collections.Specialized.StringCollection f = new System.Collections.Specialized.StringCollection(); f.Add(Current.Path); Board.Try(delegate { Clipboard.SetFileDropList(f); }); }
            else { BitmapSource b = Flatten(); Board.Try(delegate { Clipboard.SetImage(b); }); }
            Flash("Copied");
        }

        void SaveOut()
        {
            if (Current == null) return;
            string ext = AsFile ? System.IO.Path.GetExtension(Current.Path) : ".png";
            Microsoft.Win32.SaveFileDialog d = new Microsoft.Win32.SaveFileDialog { FileName = BaseName() + ext, DefaultExt = ext, Filter = AsFile ? "Video|*" + ext : "PNG image|*.png" };
            menuOpen = true; bool? yes = d.ShowDialog(this); menuOpen = false;
            if (yes != true) return;
            try { if (AsFile) { if (!string.Equals(d.FileName, Current.Path, StringComparison.OrdinalIgnoreCase)) File.Copy(Current.Path, d.FileName, true); } else Pictures.SavePng(Flatten(), d.FileName); Flash("Saved"); }
            catch (IOException e) { MessageBox.Show(this, e.Message, "Couldn't save"); }
            catch (UnauthorizedAccessException e) { MessageBox.Show(this, e.Message, "Couldn't save"); }
        }

        string BaseName() { return Current.Path != null ? System.IO.Path.GetFileNameWithoutExtension(Current.Path) : "claude-screenshot-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"); }

        async void WindowsShare()
        {
            try
            {
                string file = Current.Path;
                if (!AsFile) { file = System.IO.Path.Combine(Pictures.TempDir(), BaseName() + ".png"); Pictures.SavePng(Flatten(), file); }
                await WinShare.File(new WindowInteropHelper(this).Handle, file);
            }
            catch (Exception e) { MessageBox.Show(this, "Windows sharing isn't available here. Use Copy or Save as instead.\n\n" + e.Message, "Couldn't share"); }
        }

        async void Flash(string s) { string was = name.Text; name.Text = s; await Task.Delay(1100); if (name.Text == s) name.Text = was; }
    }

    public static class Pictures
    {
        // width 0 means full resolution. Frozen, so it can be decoded off the UI thread.
        public static BitmapSource Load(Media m, int width)
        {
            using (Stream s = m.Data != null ? (Stream)new MemoryStream(m.Data) : new FileStream(m.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                BitmapImage b = new BitmapImage();
                b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                if (width > 0) b.DecodePixelWidth = width;
                b.StreamSource = s; b.EndInit(); b.Freeze();
                return b;
            }
        }
        public static void SavePng(BitmapSource b, string path)
        {
            PngBitmapEncoder e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b));
            using (FileStream f = File.Create(path)) e.Save(f);
        }
        public static string TempDir() { string d = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lilclaude"); Directory.CreateDirectory(d); return d; }
        public static void CleanTemp() { try { string d = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lilclaude"); if (Directory.Exists(d)) Directory.Delete(d, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
