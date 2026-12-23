// Reads Claude Code session transcripts (~/.claude/projects/<project>/<session>.jsonl).
// Read-only. Transcripts can exceed a gigabyte, so only the tail is loaded, and earlier
// parts are paged in on request.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace LilClaude
{
    public enum Kind { User, Assistant, Tool, Note }

    public class Media
    {
        public byte[] Data;      // embedded image bytes, or null when Path is set
        public string Path;
        public string Name;
        static readonly string[] VideoExt = { ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".webm", ".mkv", ".gif" };
        static readonly string[] ImageExt = { ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".tif", ".tiff", ".ico" };
        public bool IsVideo { get { return Path != null && Has(VideoExt, Path); } }
        public static bool IsMediaPath(string p) { return Has(VideoExt, p) || Has(ImageExt, p); }
        static bool Has(string[] set, string p)
        {
            int dot = p.LastIndexOf('.');
            return dot >= 0 && Array.IndexOf(set, p.Substring(dot).ToLowerInvariant()) >= 0;
        }
    }

    public class Item
    {
        public Kind Kind;
        public string Text = "";
        public List<Media> Media = new List<Media>();
        public List<string> Files = new List<string>();
        public string ToolId, ToolName;
        public bool Started, Done, Failed;
        public DateTime Time;
        public long At; // where its line starts in the file
    }

    public class SessionInfo { public string Path; public string Title; public DateTime Changed; }

    public class Transcript
    {
        const int FirstChunk = 2 * 1024 * 1024;
        const long MaxLoad = 48L * 1024 * 1024, MaxCatchUp = 16L * 1024 * 1024;
        const int Keep = 80;
        public readonly string Path;
        long start, end;
        readonly Dictionary<string, Item> tools = new Dictionary<string, Item>();
        readonly Dictionary<string, Item> orphanResults = new Dictionary<string, Item>();
        readonly HashSet<string> startedIds = new HashSet<string>();
        public bool HasEarlier { get { return start > 0; } }
        // Files are read in the background, so the window only sees finished results.
        bool open; volatile Item pending;
        string mode, olderMode; readonly HashSet<string> reporting = new HashSet<string> { "Bash", "PowerShell", "Write", "Edit", "NotebookEdit" };
        public bool TurnOpen { get; private set; }
        public bool Asking { get; private set; }        // a question or a plan is waiting for an answer
        public bool MayNeedApproval { get; private set; } // only a guess: Claude doesn't record approvals
        public long Position { get { return end; } }
        public DateTime LastWrite { get; private set; }

        public Transcript(string path) { Path = path; }

        FileStream Open()
        {
            return new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        }

        public List<Item> LoadTail(int wanted)
        {
            using (FileStream f = Open())
            {
                // Stop at the last complete line; a half-written one is picked up by Poll.
                end = LastNewline(f, f.Length);
                start = end;
                LastWrite = File.GetLastWriteTimeUtc(Path);
                List<Item> all = Newest(Back(f, wanted, true));
                Publish();
                return all;
            }
        }

        public List<Item> LoadEarlier(int wanted)
        {
            using (FileStream f = Open()) return Newest(Back(f, wanted, false));
        }

        // Returns new items, or null if the file was replaced and must be reloaded.
        public List<Item> Poll()
        {
            FileInfo info = new FileInfo(Path);
            if (!info.Exists) return new List<Item>();
            // Far behind, for example after hours minimized: starting over is quicker than catching up.
            if (info.Length < end || info.Length - end > MaxCatchUp) return null;
            if (info.Length == end) return new List<Item>();
            using (FileStream f = Open())
            {
                long stop = LastNewline(f, f.Length);
                if (stop <= end) return new List<Item>();
                List<Item> fresh = Parse(Read(f, end, stop - end), 0, end, true);
                end = stop;
                LastWrite = info.LastWriteTimeUtc;
                Publish();
                return fresh;
            }
        }

        public Item PendingTool() { return pending; }

        void Publish()
        {
            // Steps run in order, so the first unfinished one is what Claude is on. The rest are queued.
            Item first = null; bool ask = false;
            foreach (Item t in tools.Values)
            {
                if (t.Done) continue;
                if (first == null || t.At < first.At) first = t;
                ask |= t.ToolName == "AskUserQuestion" || t.ToolName == "ExitPlanMode";
            }
            // Many steps never report that they started, and in auto mode Claude rarely asks.
            bool asks = mode == "default" || mode == "acceptEdits" || mode == "plan";
            pending = first; TurnOpen = open; Asking = open && ask;
            MayNeedApproval = open && asks && first != null && !first.Started && reporting.Contains(first.ToolName);
        }

        // Keeps the latest part of what was read; the rest can still be paged in. Never splits a
        // line, or a step from its result.
        List<Item> Newest(List<Item> all)
        {
            int i = all.Count - Keep;
            while (i > 0 && (all[i].Kind == Kind.Tool || all[i - 1].At == all[i].At)) i--;
            if (i <= 0) return all;
            Forget(all[i].At);
            return all.GetRange(i, all.Count - i);
        }

        // Everything before this point counts as not loaded. Not while Poll or a load is running.
        public void Forget(long at)
        {
            start = at;
            foreach (string id in tools.Where(t => t.Value.At < at).Select(t => t.Key).ToList()) tools.Remove(id);
        }

        List<Item> Back(FileStream f, int wanted, bool newest)
        {
            List<Item> all = new List<Item>();
            long loaded = 0, size = FirstChunk;
            while (start > 0 && all.Count < wanted && loaded < MaxLoad)
            {
                long from = Math.Max(0, start - size);
                byte[] buf = Read(f, from, start - from);
                int skip = 0;
                if (from > 0)
                {
                    skip = Array.IndexOf(buf, (byte)'\n') + 1;
                    // One line is bigger than the chunk: widen until its start is included.
                    if (skip <= 0 || skip >= buf.Length) { size *= 2; if (size > 512L * 1024 * 1024) break; continue; }
                }
                List<Item> part = Parse(buf, skip, from, newest && all.Count == 0);
                if (mode == null) mode = olderMode;
                part.AddRange(all);
                all = part;
                loaded += buf.Length - skip;
                start = from + skip;
            }
            return all;
        }

        static byte[] Read(FileStream f, long at, long count)
        {
            byte[] buf = new byte[count];
            f.Seek(at, SeekOrigin.Begin);
            int got = 0, n;
            while (got < count && (n = f.Read(buf, got, (int)(count - got))) > 0) got += n;
            return buf;
        }

        static long LastNewline(FileStream f, long from)
        {
            long at = from;
            while (at > 0)
            {
                int n = (int)Math.Min(65536, at);
                byte[] b = Read(f, at - n, n);
                int i = Array.LastIndexOf(b, (byte)'\n');
                if (i >= 0) return at - n + i + 1;
                at -= n;
            }
            return 0;
        }

        static readonly string[] Wanted = { "user", "assistant", "system", "call-started", "attachment" };

        List<Item> Parse(byte[] buf, int at, long from, bool live)
        {
            List<Item> items = new List<Item>();
            JavaScriptSerializer js = Json.New();
            while (at < buf.Length)
            {
                int nl = Array.IndexOf(buf, (byte)'\n', at);
                if (nl < 0) nl = buf.Length;
                int len = nl - at;
                if (len > 2 && Relevant(buf, at, len))
                {
                    string line = Encoding.UTF8.GetString(buf, at, len);
                    bool attachment = line.IndexOf("\"type\":\"attachment\"", StringComparison.Ordinal) >= 0;
                    if (!attachment || line.IndexOf("\"queued_command\"", StringComparison.Ordinal) >= 0)
                    {
                        // One unreadable line must not take down the rest of the chat.
                        int had = items.Count;
                        try { Record(js.DeserializeObject(line) as Dictionary<string, object>, items, live, from + at); }
                        catch (ArgumentException) { }
                        catch (InvalidOperationException) { }
                        for (; had < items.Count; had++) items[had].At = from + at;
                    }
                }
                at = nl + 1;
            }
            return items;
        }

        // Most lines are bookkeeping and start with their type, so they can be skipped unparsed.
        static bool Relevant(byte[] b, int at, int len)
        {
            string head = Encoding.ASCII.GetString(b, at, Math.Min(len, 48));
            const string p = "{\"type\":\"";
            if (!head.StartsWith(p, StringComparison.Ordinal)) return true;
            int q = head.IndexOf('"', p.Length);
            return q > 0 && Array.IndexOf(Wanted, head.Substring(p.Length, q - p.Length)) >= 0;
        }

        void Record(Dictionary<string, object> o, List<Item> items, bool live, long at)
        {
            if (o == null || Json.Flag(o, "isSidechain") || Json.Flag(o, "isMeta")) return;
            string type = Json.Str(o, "type");
            DateTime time;
            DateTime.TryParse(Json.Str(o, "timestamp"), null, System.Globalization.DateTimeStyles.AdjustToUniversal, out time);

            if (type == "call-started")
            {
                string id = Json.Str(o, "toolUseId"); Item t; reporting.Add(Json.Str(o, "name"));
                if (tools.TryGetValue(id, out t)) t.Started = true; else startedIds.Add(id);
                return;
            }
            if (type == "system")
            {
                string sub = Json.Str(o, "subtype");
                if (sub == "compact_boundary") items.Add(Note("Earlier messages were summarized", time));
                if (sub == "stop_hook_summary" && live) open = false;
                return;
            }
            if (type == "attachment")
            {
                Dictionary<string, object> a = Json.Obj(o, "attachment");
                if (Json.Str(a, "type") != "queued_command" || !Human(a)) return;
                User(Json.Get(a, "prompt"), items, time);
                if (live) open = true;
                return;
            }
            Dictionary<string, object> m = Json.Obj(o, "message");
            object content = Json.Get(m, "content");
            if (type == "assistant")
            {
                Assistant(content as object[], items, time, Json.Str(o, "cwd"), live, at);
                if (live) open = Json.Str(m, "stop_reason") != "end_turn" && !Json.Flag(o, "isApiErrorMessage");
            }
            else if (type == "user")
            {
                string m1 = Json.Str(o, "permissionMode");
                if (m1.Length > 0) { if (live) mode = m1; else olderMode = m1; }
                if (Json.Flag(o, "isCompactSummary") || Json.Flag(o, "isVisibleInTranscriptOnly")) return;
                bool results = Results(content as object[], items, time);
                if (!results)
                {
                    // A new turn means any unanswered step before it was abandoned.
                    if (live) foreach (Item t in tools.Values) t.Done = true;
                    if (Human(o)) User(content, items, time);
                    if (live) open = !Interrupted(content);
                }
            }
        }

        static bool Human(Dictionary<string, object> o)
        {
            string kind = Json.Str(Json.Obj(o, "origin"), "kind");
            return kind == "" || kind == "human";
        }

        static bool Interrupted(object content)
        {
            object[] list = content as object[];
            string s = content as string;
            if (s == null && list != null && list.Length > 0) s = Json.Str(list[0] as Dictionary<string, object>, "text");
            return s != null && s.StartsWith("[Request interrupted", StringComparison.Ordinal);
        }

        void User(object content, List<Item> items, DateTime time)
        {
            Item it = new Item { Kind = Kind.User, Time = time };
            StringBuilder sb = new StringBuilder();
            string whole = content as string;
            if (whole != null) sb.Append(Clean(whole));
            object[] list = content as object[];
            if (list != null)
                foreach (object x in list)
                {
                    Dictionary<string, object> b = x as Dictionary<string, object>;
                    string t = Json.Str(b, "type");
                    if (t == "text")
                    {
                        string c = Clean(Json.Str(b, "text"));
                        if (c.Length > 0) { if (sb.Length > 0) sb.Append("\n\n"); sb.Append(c); }
                    }
                    else if (t == "image") { Media m = Picture(b, "Your image"); if (m != null) it.Media.Add(m); }
                }
            it.Text = sb.ToString();
            if (it.Text.StartsWith("[Request interrupted", StringComparison.Ordinal)) items.Add(Note("Stopped", time));
            else if (it.Text.Length > 0 || it.Media.Count > 0) items.Add(it);
        }

        // Drops text the app adds for the model that the chat UI never shows.
        public static string Clean(string s)
        {
            s = Regex.Replace(s, @"<(system-reminder|local-command-caveat|local-command-stdout|task-notification)\b[^>]*>.*?</\1>", "", RegexOptions.Singleline);
            Match cmd = Regex.Match(s, @"<command-name>(.*?)</command-name>", RegexOptions.Singleline);
            if (cmd.Success)
            {
                Match args = Regex.Match(s, @"<command-args>(.*?)</command-args>", RegexOptions.Singleline);
                return (cmd.Groups[1].Value.Trim() + " " + args.Groups[1].Value.Trim()).Trim();
            }
            s = Regex.Replace(s, @"</?pasted_content\b[^>]*>", "");
            return s.Trim();
        }

        // Matches tool results to their tool. Returns false if this was an ordinary message.
        bool Results(object[] list, List<Item> items, DateTime time)
        {
            if (list == null) return false;
            bool any = false;
            foreach (object x in list)
            {
                Dictionary<string, object> b = x as Dictionary<string, object>;
                if (Json.Str(b, "type") != "tool_result") continue;
                any = true;
                string id = Json.Str(b, "tool_use_id");
                Item tool;
                if (!tools.TryGetValue(id, out tool))
                {
                    // Its tool call is in an earlier part of the file that is not loaded yet.
                    tool = new Item { Kind = Kind.Tool, ToolId = id, Text = "Earlier step", Time = time };
                    orphanResults[id] = tool;
                }
                tool.Done = true;
                tool.Failed = Json.Flag(b, "is_error");
                object[] parts = Json.Get(b, "content") as object[];
                List<Media> media = new List<Media>(tool.Media);
                if (parts != null)
                    foreach (object p in parts)
                    {
                        Dictionary<string, object> d = p as Dictionary<string, object>;
                        Media m = Json.Str(d, "type") == "image" ? Picture(d, "Screenshot") : null;
                        if (m != null) media.Add(m);
                    }
                // Swapped in whole, because the window may be reading the old list right now.
                bool image = media.Count > tool.Media.Count; tool.Media = media;
                if (image && orphanResults.ContainsKey(id)) items.Add(tool);
                tools.Remove(id); // answered, so nothing more will refer to it
            }
            return any;
        }

        static Media Picture(Dictionary<string, object> block, string name)
        {
            Dictionary<string, object> src = Json.Obj(block, "source");
            if (Json.Str(src, "type") != "base64") return null;
            try { return new Media { Data = Convert.FromBase64String(Json.Str(src, "data")), Name = name }; }
            catch (FormatException) { return null; }
        }

        void Assistant(object[] list, List<Item> items, DateTime time, string cwd, bool live, long at)
        {
            if (list == null) return;
            foreach (object x in list)
            {
                Dictionary<string, object> b = x as Dictionary<string, object>;
                string t = Json.Str(b, "type");
                if (t == "text")
                {
                    string text = Json.Str(b, "text").Trim();
                    if (text.Length == 0) continue;
                    Item it = new Item { Kind = Kind.Assistant, Text = text, Time = time };
                    foreach (Match m in Regex.Matches(text, @"\]\(<?([^)>\n]+?)>?\)"))
                        AddFile(it, m.Groups[1].Value, cwd, true);
                    items.Add(it);
                }
                else if (t == "tool_use")
                {
                    string id = Json.Str(b, "id"), name = Json.Str(b, "name");
                    Dictionary<string, object> input = Json.Obj(b, "input");
                    Item it = new Item { Kind = Kind.Tool, ToolId = id, ToolName = name, Time = time, At = at };
                    if (name.EndsWith("SendUserFile", StringComparison.Ordinal))
                    {
                        it.Kind = Kind.Assistant; it.Text = Json.Str(input, "caption");
                        object[] files = Json.Get(input, "files") as object[];
                        if (files != null) foreach (object f in files) AddFile(it, f as string, cwd, false);
                        if (it.Media.Count == 0 && it.Files.Count == 0 && it.Text.Length == 0) continue;
                        items.Add(it);
                        continue;
                    }
                    it.Text = Describe(name, input);
                    Item early;
                    if (orphanResults.TryGetValue(id, out early)) { it.Done = true; it.Failed = early.Failed; orphanResults.Remove(id); }
                    if (startedIds.Remove(id)) it.Started = true;
                    if (!live) it.Done = true; // older than the newest chunk, so nothing is waiting on it
                    tools[id] = it;
                    items.Add(it);
                }
            }
        }

        static void AddFile(Item it, string p, string cwd, bool mediaOnly)
        {
            if (string.IsNullOrEmpty(p) || p.IndexOf("://", StringComparison.Ordinal) >= 0 || p.StartsWith("#", StringComparison.Ordinal)) return;
            bool media = Media.IsMediaPath(p);
            if (mediaOnly && !media) return;
            string full;
            try
            {
                full = System.IO.Path.IsPathRooted(p) || cwd == "" ? p : System.IO.Path.Combine(cwd, p);
                full = System.IO.Path.GetFullPath(full);
            }
            catch (ArgumentException) { return; }
            catch (NotSupportedException) { return; }
            catch (PathTooLongException) { return; }
            // Opening a \\server\share path would contact that server just by showing the chat.
            if (full.StartsWith(@"\\", StringComparison.Ordinal)) return;
            if (media && File.Exists(full)) it.Media.Add(new Media { Path = full, Name = System.IO.Path.GetFileName(full) });
            else if (!mediaOnly) it.Files.Add(full);
        }

        static string Describe(string name, Dictionary<string, object> input)
        {
            string file = Json.Str(input, "file_path");
            if (file != "") file = file.Substring(file.LastIndexOfAny(new[] { '/', '\\' }) + 1);
            string note = Json.Str(input, "description");
            switch (name)
            {
                case "Read": return "Read " + file;
                case "Edit": return "Edited " + file;
                case "Write": return "Wrote " + file;
                case "Grep": case "Glob": return "Searched for " + Short(Json.Str(input, "pattern"));
                case "WebSearch": return "Searched the web for " + Short(Json.Str(input, "query"));
                case "WebFetch": return "Read " + Short(Json.Str(input, "url"));
                case "AskUserQuestion": return "Asked you a question";
                case "Bash": case "PowerShell": return note != "" ? note : Short(Json.Str(input, "command"));
            }
            int cut = name.LastIndexOf("__", StringComparison.Ordinal);
            string nice = (cut >= 0 ? name.Substring(cut + 2) : name).Replace('_', ' ');
            nice = nice.Length > 0 ? char.ToUpperInvariant(nice[0]) + nice.Substring(1) : "Tool";
            return note != "" ? nice + ": " + Short(note) : nice;
        }

        static string Short(string s)
        {
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s.Length > 90 ? s.Substring(0, 88) + "…" : s;
        }

        static Item Note(string s, DateTime t) { return new Item { Kind = Kind.Note, Text = s, Time = t }; }
    }

    public class SessionIndex
    {
        readonly string root;
        class Seen { public long Length, Next; public string Title; public bool Custom; }
        readonly Dictionary<string, Seen> cache = new Dictionary<string, Seen>();
        byte[] scratch = new byte[256 * 1024];
        public SessionIndex(string root) { this.root = root; }

        public List<SessionInfo> Recent(int count)
        {
            List<SessionInfo> found = new List<SessionInfo>();
            if (!Directory.Exists(root)) return found;
            IEnumerable<FileInfo> files = new DirectoryInfo(root).GetDirectories()
                .SelectMany(d => { try { return d.GetFiles("*.jsonl"); } catch (IOException) { return new FileInfo[0]; } catch (UnauthorizedAccessException) { return new FileInfo[0]; } })
                .OrderByDescending(f => f.LastWriteTimeUtc).Take(count);
            foreach (FileInfo f in files)
            {
                Seen s;
                if (!cache.TryGetValue(f.FullName, out s) || s.Length > f.Length) cache[f.FullName] = s = new Seen();
                if (s.Length != f.Length)
                {
                    // A file that can't be read right now keeps its old title and is tried again next time.
                    try { Retitle(f.FullName, s); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
                if (s.Title != null) found.Add(new SessionInfo { Path = f.FullName, Title = s.Title, Changed = f.LastWriteTimeUtc });
            }
            return found;
        }

        static readonly byte[] CustomMark = Encoding.ASCII.GetBytes("{\"type\":\"custom-title\""), AiMark = Encoding.ASCII.GetBytes("{\"type\":\"ai-title\"");

        // The title is rewritten regularly, so the last one is current. A file seen before only
        // needs the part that was added; a new one is searched from the end.
        void Retitle(string path, Seen s)
        {
            using (FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1))
            {
                long size = f.Length;
                if (s.Length > 0 && size - s.Next <= 8 * 1024 * 1024) Search(f, s.Next, size, s);
                else foreach (int n in new[] { 256 * 1024, 6 * 1024 * 1024 }) if (Search(f, Math.Max(0, size - n), size, s) || n >= size) break;
                s.Length = size;
            }
        }

        bool Search(FileStream f, long from, long to, Seen s)
        {
            int n = (int)(to - from), got = 0, r; byte[] b = n <= scratch.Length ? scratch : new byte[n];
            f.Seek(from, SeekOrigin.Begin); while (got < n && (r = f.Read(b, got, n - got)) > 0) got += r;
            int whole = got > 0 ? Array.LastIndexOf(b, (byte)'\n', got - 1) + 1 : 0; // a half-written line waits for next time
            s.Next = from + whole;
            string t = Last(b, whole, CustomMark, "customTitle");
            if (t != null) { s.Title = t; s.Custom = true; return true; }
            if (s.Custom) return true;
            t = Last(b, whole, AiMark, "aiTitle"); if (t != null) s.Title = t;
            return t != null;
        }

        static string Last(byte[] b, int size, byte[] mark, string key)
        {
            for (int i = size - mark.Length; i >= 0; i--)
            {
                i = Array.LastIndexOf(b, mark[0], i); if (i < 0) return null;
                int k = 1; while (k < mark.Length && i + k < size && b[i + k] == mark[k]) k++;
                if (k < mark.Length) continue;
                int e = Array.IndexOf(b, (byte)'\n', i, size - i); if (e < 0) return null;
                try { string t = Json.Str(Json.New().DeserializeObject(Encoding.UTF8.GetString(b, i, e - i)) as Dictionary<string, object>, key); return t == "" ? null : t; }
                catch (ArgumentException) { return null; }
            }
            return null;
        }

        // "Chat name — Claude" -> "Chat name"; the bare app title gives null.
        public static string FromWindowTitle(string w)
        {
            Match m = Regex.Match(w ?? "", @"^(.*\S)\s+[\u2014\u2013-]\s+Claude$");
            return m.Success ? m.Groups[1].Value : null;
        }
    }

    public static class Json
    {
        public static JavaScriptSerializer New() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 400 }; }
        public static object Get(Dictionary<string, object> o, string k) { object v; return o != null && o.TryGetValue(k, out v) ? v : null; }
        public static string Str(Dictionary<string, object> o, string k) { return Get(o, k) as string ?? ""; }
        public static bool Flag(Dictionary<string, object> o, string k) { object v = Get(o, k); return v is bool && (bool)v; }
        public static Dictionary<string, object> Obj(Dictionary<string, object> o, string k) { return Get(o, k) as Dictionary<string, object>; }
    }
}
