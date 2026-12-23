// One hand-drawn icon set: every icon is on the same 16-unit grid with the same line weight,
// so they line up and look equally heavy next to each other.
using System.Collections.Generic;
using System.Windows;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace LilClaude
{
    public static class Icons
    {
        const string Speaker = "M3,6.25 H5.25 L8.25,3.5 V12.5 L5.25,9.75 H3 Z ";
        static readonly Dictionary<string, string> Shapes = new Dictionary<string, string>
        {
            { "gear", "M6.96,4.14 L7.03,2.49 L8.97,2.49 L9.04,4.14 L10.00,4.54 L11.21,3.41 L12.59,4.79 L11.46,6.00 L11.86,6.96 L13.51,7.03 L13.51,8.97 L11.86,9.04 L11.46,10.00 L12.59,11.21 L11.21,12.59 L10.00,11.46 L9.04,11.86 L8.97,13.51 L7.03,13.51 L6.96,11.86 L6.00,11.46 L4.79,12.59 L3.41,11.21 L4.54,10.00 L4.14,9.04 L2.49,8.97 L2.49,7.03 L4.14,6.96 L4.54,6.00 L3.41,4.79 L4.79,3.41 L6.00,4.54 Z M9.75,8 A1.75,1.75 0 1 1 6.25,8 A1.75,1.75 0 1 1 9.75,8 Z" },
            { "locked", "M3.25,7.5 H12.75 V13 H3.25 Z M5.25,7.5 V5.75 A2.75,2.75 0 0 1 10.75,5.75 V7.5" },
            { "unlocked", "M3.25,7.5 H12.75 V13 H3.25 Z M5.25,7.5 V4.75 A2.75,2.75 0 0 1 10.75,4.75 V5.25" },
            { "minimize", "M2.75,8 H13.25" },
            { "close", "M3.25,3.25 L12.75,12.75 M12.75,3.25 L3.25,12.75" },
            { "chevron", "M5,6.5 L8,9.5 L11,6.5" },
            { "file", "M4,3 H9.5 L12,5.5 V13 H4 Z M9.5,3 V5.5 H12" },
            { "play", "M5,3.5 L12.5,8 L5,12.5 Z" },
            { "pause", "M5.75,3.5 V12.5 M10.25,3.5 V12.5" },
            { "sound", Speaker + "M10.5,6 A2.8,2.8 0 0 1 10.5,10 M12,4.25 A5.2,5.2 0 0 1 12,11.75" },
            { "muted", Speaker + "M10.5,6.25 L13.5,9.75 M13.5,6.25 L10.5,9.75" },
            { "pen", "M3.25,12.75 L4,9.75 L10.75,3 L13,5.25 L6.25,12 Z M9.25,4.5 L11.5,6.75" },
            { "undo", "M6,3.5 L3.25,6.25 L6,9 M3.25,6.25 H9.5 A3.25,3.25 0 0 1 9.5,12.75 H6" },
            { "trash", "M3.25,4.75 H12.75 M6,4.75 V3 H10 V4.75 M4.5,4.75 L5,13 H11 L11.5,4.75" },
            { "share", "M8,10 V3 M5.25,5.75 L8,3 L10.75,5.75 M5.5,7.75 H3.5 V13 H12.5 V7.75 H10.5" },
            { "copy", "M6,6 H13 V13 H6 Z M10,6 V3 H3 V10 H6" },
            { "check", "M3.25,8.5 L6.5,11.75 L12.75,4.5" },
        };

        public static IEnumerable<string> Names { get { return Shapes.Keys; } }

        // Takes its color from whatever button or text it sits in.
        public static Path Make(string name, double size = 16)
        {
            Path p = new Path
            {
                Data = Geometry.Parse(Shapes[name]), Width = 16, Height = 16, StrokeThickness = 1.15 * 16 / size, Stretch = Stretch.None,
                StrokeLineJoin = PenLineJoin.Miter, StrokeStartLineCap = PenLineCap.Flat, StrokeEndLineCap = PenLineCap.Flat,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false
            };
            if (size != 16) p.LayoutTransform = new ScaleTransform(size / 16, size / 16);
            p.SetBinding(Shape.StrokeProperty, new Binding { Path = new PropertyPath(TextElement.ForegroundProperty), RelativeSource = RelativeSource.Self });
            return p;
        }
    }
}
