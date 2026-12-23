// Window-independent logic: snapping, pop-out placement and the opacity rule.
// Kept free of UI code so tests can exercise it directly.
using System;
using System.Collections.Generic;

namespace LilClaude
{
    public struct Box
    {
        public double L, T, R, B;
        public Box(double l, double t, double r, double b) { L = l; T = t; R = r; B = b; }
        public double W { get { return R - L; } }
        public double H { get { return B - T; } }
        public override string ToString() { return string.Format("({0:0},{1:0} {2:0}x{3:0})", L, T, W, H); }
    }

    public static class Snapper
    {
        // Pulls a moving box flush to any screen edge it comes within `dist` of.
        public static Box Move(Box r, IList<Box> areas, double dist)
        {
            double dx = 0, dy = 0, bestX = dist + 1, bestY = dist + 1;
            foreach (Box a in areas)
            {
                bool nearY = r.B > a.T - dist && r.T < a.B + dist;
                bool nearX = r.R > a.L - dist && r.L < a.R + dist;
                if (nearY) { Closer(a.L - r.L, ref dx, ref bestX); Closer(a.R - r.R, ref dx, ref bestX); }
                if (nearX) { Closer(a.T - r.T, ref dy, ref bestY); Closer(a.B - r.B, ref dy, ref bestY); }
            }
            return new Box(r.L + dx, r.T + dy, r.R + dx, r.B + dy);
        }

        // Same for a resize, but only the edges being dragged may move. `edge` is a WMSZ_* code.
        public static Box Size(Box r, int edge, IList<Box> areas, double dist, double minW, double minH)
        {
            bool left = edge == 1 || edge == 4 || edge == 7, right = edge == 2 || edge == 5 || edge == 8;
            bool top = edge == 3 || edge == 4 || edge == 5, bottom = edge == 6 || edge == 7 || edge == 8;
            double dx = 0, dy = 0, bestX = dist + 1, bestY = dist + 1;
            foreach (Box a in areas)
            {
                if (left) Closer(a.L - r.L, ref dx, ref bestX);
                if (right) Closer(a.R - r.R, ref dx, ref bestX);
                if (top) Closer(a.T - r.T, ref dy, ref bestY);
                if (bottom) Closer(a.B - r.B, ref dy, ref bestY);
            }
            if (left) r.L = Math.Min(r.L + dx, r.R - minW);
            if (right) r.R = Math.Max(r.R + dx, r.L + minW);
            if (top) r.T = Math.Min(r.T + dy, r.B - minH);
            if (bottom) r.B = Math.Max(r.B + dy, r.T + minH);
            return r;
        }

        static void Closer(double delta, ref double pick, ref double best)
        {
            if (Math.Abs(delta) < best) { best = Math.Abs(delta); pick = delta; }
        }
    }

    // Which window edges sit flush against a screen edge, and what that does to its frame.
    public struct Flush
    {
        public const double Radius = 4;
        public bool L, T, R, B;
        public static Flush Of(Box b, IList<Box> areas)
        {
            Flush d = new Flush();
            foreach (Box a in areas)
            {
                bool besideX = b.R > a.L && b.L < a.R, besideY = b.B > a.T && b.T < a.B;
                if (besideY) { d.L |= Touch(b.L, a.L); d.R |= Touch(b.R, a.R); }
                if (besideX) { d.T |= Touch(b.T, a.T); d.B |= Touch(b.B, a.B); }
            }
            return d;
        }
        static bool Touch(double a, double b) { return Math.Abs(a - b) <= 1.5; }

        // A corner is rounded only when neither of its two edges is flush.
        public double TopLeft { get { return T || L ? 0 : Radius; } }
        public double TopRight { get { return T || R ? 0 : Radius; } }
        public double BottomRight { get { return B || R ? 0 : Radius; } }
        public double BottomLeft { get { return B || L ? 0 : Radius; } }
    }

    public enum PopSide { Above, Left, Right, Below }

    public struct PopSpot { public Box Box; public PopSide Side; }

    public static class Placer
    {
        // Opens on the wanted side, attached to the chat window and lined up with it: same width
        // above and below, same height at the sides where the picture's shape allows.
        public static PopSpot Place(Box main, Box work, double mediaW, double mediaH, double chrome, double k, PopSide want)
        {
            double gap = 8 * k, frame = 18 * k, minH = 190 * k, minW = 340 * k, roomy = 480 * k;
            if (mediaW <= 0 || mediaH <= 0) { mediaW = 16; mediaH = 9; }
            double aspect = mediaH / mediaW, w, h;
            PopSpot s = new PopSpot(); s.Side = Choose(main, work, minW, minH, want);
            double room = Room(s.Side, main, work);
            if (Beside(s.Side))
            {
                w = (main.H - chrome) / aspect + gap + frame;
                w = Math.Min(Math.Max(w, minW), Math.Min(Math.Max(room, minW), Math.Max(main.W, roomy)));
                h = Math.Min(Math.Max((w - gap - frame) * aspect + chrome, minH), work.H);
                // If no side has room it covers part of the chat window, but never leaves the screen.
                double x = s.Side == PopSide.Left ? Math.Max(main.L, work.L + w) - w : Math.Min(main.R, work.R - w), y = AlignY(main, work, h);
                s.Box = new Box(x, y, x + w, y + h);
            }
            else
            {
                w = Math.Min(Math.Max(main.W, minW), work.W);
                h = Math.Min(Math.Max((w - frame) * aspect + chrome + gap, minH), Math.Max(room, minH));
                double x = AlignX(main, work, w), y = s.Side == PopSide.Above ? Math.Max(main.T, work.T + h) - h : Math.Min(main.B, work.B - h);
                s.Box = new Box(x, y, x + w, y + h);
            }
            return s;
        }

        // The wanted side if it has room, else the opposite one, else the roomier of the other two.
        static PopSide Choose(Box main, Box work, double minW, double minH, PopSide want)
        {
            PopSide a = Beside(want) ? PopSide.Above : PopSide.Left, b = Opposite(a);
            if (Room(b, main, work) > Room(a, main, work)) { a = b; b = Opposite(a); }
            foreach (PopSide s in new[] { want, Opposite(want), a, b })
                if (Room(s, main, work) >= (Beside(s) ? minW : minH)) return s;
            return want;
        }

        static bool Beside(PopSide s) { return s == PopSide.Left || s == PopSide.Right; }
        static PopSide Opposite(PopSide s) { return s == PopSide.Above ? PopSide.Below : s == PopSide.Below ? PopSide.Above : s == PopSide.Left ? PopSide.Right : PopSide.Left; }
        static double Room(PopSide s, Box main, Box work) { return s == PopSide.Above ? main.T - work.T : s == PopSide.Below ? work.B - main.B : s == PopSide.Left ? main.L - work.L : work.R - main.R; }

        // Keep whichever side of the chat window is closer to its screen edge lined up.
        static double AlignX(Box main, Box work, double w)
        {
            double x = (work.R - main.R) < (main.L - work.L) ? main.R - w : main.L;
            return Math.Max(work.L, Math.Min(x, work.R - w));
        }
        static double AlignY(Box main, Box work, double h)
        {
            double y = (work.B - main.B) < (main.T - work.T) ? main.B - h : main.T;
            return Math.Max(work.T, Math.Min(y, work.B - h));
        }
    }

    // Decides whether the window is "attended". Only the mouse does that: typing neither
    // brings the window back nor fades it.
    public class Attention
    {
        const long LeaveDelay = 180;
        public bool Active { get; private set; }
        long leftAt = -1;

        public bool Update(long now, bool on)
        {
            if (on) { leftAt = -1; Active = true; }
            else if (Active)
            {
                if (leftAt < 0) leftAt = now;
                else if (now - leftAt >= LeaveDelay) { Active = false; leftAt = -1; }
            }
            return Active;
        }
    }
}
