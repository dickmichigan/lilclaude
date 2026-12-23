// The list of messages. Re-wrapping a long chat takes far longer than one frame, so while the
// window is being resized only the blocks near the visible part are laid out again.
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace LilClaude
{
    public class FeedPanel : StackPanel
    {
        public ScrollViewer Scroll;
        bool quick; double keepAt; UIElement keep;

        // Top and bottom of what is on screen, in this panel's own coordinates.
        double Top { get { return Scroll.VerticalOffset - Above(); } }
        double Above() { return System.Windows.Media.VisualTreeHelper.GetOffset(this).Y; }

        public void BeginResize() { if (Scroll != null) quick = true; }

        // Lays out everything properly, without moving the message being read.
        public void EndResize(bool atEnd)
        {
            if (!quick) return;
            double top = Top; keep = null;
            if (!atEnd) foreach (UIElement c in Children) { Rect r = LayoutInformation.GetLayoutSlot((FrameworkElement)c); if (r.Bottom > top) { keep = c; keepAt = r.Top - top; break; } }
            quick = false; InvalidateMeasure();
            if (keep == null) return;
            Scroll.UpdateLayout();
            Scroll.ScrollToVerticalOffset(LayoutInformation.GetLayoutSlot((FrameworkElement)keep).Top - keepAt + Above());
        }

        bool Near(UIElement c)
        {
            Rect r = LayoutInformation.GetLayoutSlot((FrameworkElement)c); double page = Math.Max(Scroll.ViewportHeight, 300);
            return !c.IsMeasureValid || (r.Bottom > Top - page && r.Top < Top + 2 * page);
        }

        protected override Size MeasureOverride(Size room)
        {
            if (!quick) return base.MeasureOverride(room);
            double w = 0, h = 0;
            foreach (UIElement c in Children)
            {
                if (Near(c)) c.Measure(new Size(room.Width, double.PositiveInfinity));
                w = Math.Max(w, c.DesiredSize.Width); h += c.DesiredSize.Height;
            }
            return new Size(Math.Min(w, room.Width), h);
        }

        protected override Size ArrangeOverride(Size size)
        {
            if (!quick) return base.ArrangeOverride(size);
            double y = 0;
            foreach (UIElement c in Children)
            {
                Rect old = LayoutInformation.GetLayoutSlot((FrameworkElement)c); double h = c.DesiredSize.Height;
                // Keeping the old width is what makes the far-away blocks free.
                c.Arrange(new Rect(0, y, Near(c) || old.Width == 0 ? size.Width : old.Width, h)); y += h;
            }
            return size;
        }
    }
}
