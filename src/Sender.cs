// Delivers a message to the Claude app the way a person would: paste it into the message box
// and press Enter. Claude doesn't expose that box to other programs, so every step is checked,
// and Enter is pressed only once the text has been read back from the box. Anything unexpected
// stops the send, because a stray Enter could approve a prompt or run something in a terminal.
// While the text box has focus, Claude keeps Enter for the message, even with an approval showing.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;

namespace LilClaude
{
    public enum SendResult { Sent, NoApp, OtherChat, Asking, Draft, NoBox, Mismatch, LostFocus }

    public class Sender
    {
        [StructLayout(LayoutKind.Sequential)] struct KEYBD { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }
        [StructLayout(LayoutKind.Explicit)] struct INPUT { [FieldOffset(0)] public uint Type; [FieldOffset(8)] public KEYBD Key; [FieldOffset(32)] public long Pad; }
        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] i, int size);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint key, uint how);
        const ushort Shift = 0x10, Ctrl = 0x11, Enter = 0x0D, End = 0x23;
        const string Probe = "claude-overlay";
        class Lost : Exception { }

        public string App = "claude";
        public Action<string> Trace = delegate { };
        IntPtr app;

        public async Task<SendResult> Send(string text, string chat, Func<bool> asking, IntPtr overlay)
        {
            app = Native.FindApp(App, chat);
            if (app == IntPtr.Zero) return SendResult.NoApp;
            if (!Showing(chat)) return SendResult.OtherChat;
            if (asking()) return SendResult.Asking;
            for (int i = 0; i < 40 && Held(); i++) await Task.Delay(25);

            bool minimized = Native.IsIconic(app), entered = false;
            IntPtr above = Native.GetWindow(app, 3); // the window it was sitting behind
            Trace("saving clipboard");
            DataObject keep = Board.Save();
            Trace("bringing app forward");
            try
            {
                if (minimized) { Native.ShowWindow(app, 9); await Task.Delay(250); }
                if (!await Front(app)) return SendResult.LostFocus;

                Trace("app in front, testing the box");
                // Claude's own shortcut for its message box, in case something else was clicked last.
                Press(Ctrl, Shift, 'H'); await Task.Delay(100);
                // A harmless word first. If focus is somewhere else, nothing of yours goes there.
                if (!Board.SetText(Probe)) return SendResult.LostFocus;
                Press(Ctrl, 'V'); await Task.Delay(120);
                string got = await ReadBack();
                Trace("read back: " + (got == null ? "nothing usable" : got.Length + " characters"));
                if (got != Probe)
                {
                    bool draft = got != null && got.Contains(Probe);
                    if (draft) { Press(Ctrl, End); Press(Ctrl, 'Z'); await Task.Delay(60); }
                    return draft ? SendResult.Draft : SendResult.NoBox;
                }
                // Still selected, so this replaces the test word.
                if (!Board.SetText(text)) { Press(0x2E); return SendResult.LostFocus; }
                Press(Ctrl, 'V'); await Task.Delay(150 + Math.Min(600, text.Length / 20));
                if (!Same(await ReadBack(), text)) return SendResult.Mismatch;
                Press(Ctrl, End);
                if (asking() || !Showing(chat)) return SendResult.Mismatch;
                Press(Enter); entered = true;
                // The box empties once the message is out. Text that stays there wasn't sent.
                for (int i = 0; i < 3; i++)
                {
                    await Task.Delay(150 + 200 * i);
                    if (!Same(await ReadBack(6), text)) return SendResult.Sent;
                }
                Press(Ctrl, End);
                return SendResult.Mismatch;
            }
            catch (Lost) { return entered ? SendResult.Sent : SendResult.LostFocus; }
            finally
            {
                Trace("restoring clipboard");
                Board.Restore(keep);
                Trace("restored");
                if (Native.GetForegroundWindow() == app)
                {
                    Raise(overlay);
                    // Put Claude back where it was instead of leaving it over your other work.
                    if (minimized) Native.ShowWindow(app, 7);
                    else if (above != IntPtr.Zero && !Native.IsTopmost(above)) Native.SetWindowPos(app, above, 0, 0, 0, 0, 0x13);
                }
            }
        }

        bool Showing(string chat) { return string.Equals(SessionIndex.FromWindowTitle(Native.Title(app)), chat, StringComparison.Ordinal); }

        // Selects all, copies, and returns the text, or null unless it came from a rich text box.
        // Terminals and code fields copy plain text only, so they are rejected here.
        async Task<string> ReadBack(int tries = 20)
        {
            uint before = Native.GetClipboardSequenceNumber();
            Press(Ctrl, 'A'); await Task.Delay(30);
            Press(Ctrl, 'C');
            for (int i = 0; i < tries && Native.GetClipboardSequenceNumber() == before; i++) await Task.Delay(25);
            if (Native.GetClipboardSequenceNumber() == before) return null;
            await Task.Delay(30);
            string html = null; Board.Try(delegate { html = Clipboard.ContainsText(TextDataFormat.Html) ? Clipboard.GetText(TextDataFormat.Html) : null; });
            if (html == null || html.Contains("vscode-editor-data")) return null;
            string t = Board.GetText();
            return t == null ? null : t.Trim();
        }

        // Claude may turn typed marks into formatting, such as a list, so the words decide.
        public static bool Same(string a, string b)
        {
            if (a == null || b == null) return false;
            string x = Words(a), y = Words(b);
            return x.Length > 0 || y.Length > 0 ? x == y : Squash(a) == Squash(b);
        }
        static string Words(string s) { return new string(s.Where(char.IsLetterOrDigit).ToArray()); }
        static string Squash(string s) { return s == null ? null : new string(s.Where(c => !char.IsWhiteSpace(c) && c != '\u200B' && c != '\uFEFF').ToArray()); }

        static bool Held() { return new[] { 0x0D, 0x10, 0x11, 0x12, 0x5B, 0x5C, 0x01 }.Any(k => (Native.GetAsyncKeyState(k) & 0x8000) != 0); }

        void Press(params int[] keys)
        {
            if (Native.GetForegroundWindow() != app) throw new Lost();
            List<INPUT> i = new List<INPUT>();
            foreach (int k in keys) i.Add(Key(k, 0));
            foreach (int k in keys.Reverse()) i.Add(Key(k, 2));
            SendInput((uint)i.Count, i.ToArray(), Marshal.SizeOf(typeof(INPUT)));
        }
        static INPUT Key(int k, uint up)
        {
            bool ext = k == End || k == 0x2E;
            // Shortcuts in Claude can go by the physical key, so that is filled in too.
            return new INPUT { Type = 1, Key = new KEYBD { Vk = (ushort)k, Scan = (ushort)MapVirtualKey((uint)k, 0), Flags = up | (ext ? 1u : 0u) } };
        }

        static async Task<bool> Front(IntPtr h)
        {
            for (int i = 0; i < 12; i++)
            {
                if (Native.GetForegroundWindow() == h) { await Task.Delay(90); return Native.GetForegroundWindow() == h; }
                if (i % 3 == 0) Raise(h);
                await Task.Delay(50);
            }
            return false;
        }

        // Windows may refuse a focus change unless this program just produced input, so it
        // first sends a mouse event that moves nothing.
        public static bool Raise(IntPtr h)
        {
            for (int i = 0; i < 4 && Native.GetForegroundWindow() != h; i++)
            {
                if (i > 0) System.Threading.Thread.Sleep(25);
                SendInput(1, new[] { new INPUT() }, Marshal.SizeOf(typeof(INPUT)));
                Native.SetForegroundWindow(h);
            }
            return Native.GetForegroundWindow() == h;
        }
    }
}
