// A small markdown renderer covering what Claude's replies use: headings, lists, quotes,
// tables, code, links and emphasis.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace LilClaude
{
    public static class Markdown
    {
        static readonly FontFamily Mono = new FontFamily("Cascadia Mono, Consolas");
        static readonly Regex Bullet = new Regex(@"^(\s*)([-*+]|\d{1,3}[.)])\s+(.*)$");
        static readonly Regex Heading = new Regex(@"^(#{1,6})\s+(.*?)\s*#*$");
        static readonly Regex Rule = new Regex(@"^\s*([-*_])(\s*\1){2,}\s*$");
        static readonly Regex TableRule = new Regex(@"^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?\s*$");
        static readonly Regex Inline = new Regex(
            @"(?<tick>`+)(?<code>.+?)\k<tick>(?!`)" +
            @"|!\[(?<alt>[^\]]*)\]\([^)]*\)" +
            @"|\[(?<label>(?:[^\[\]]|\[[^\]]*\])+)\]\(<?(?<href>[^)>\s]+)>?[^)]*\)" +
            @"|\*\*(?<bold>.+?)\*\*(?!\*)" +
            @"|~~(?<strike>.+?)~~" +
            @"|(?<![\*\w])\*(?=\S)(?<em>[^*\n]+?)(?<=\S)\*(?![\*\w])" +
            @"|(?<!\w)_(?=\S)(?<em>[^_\n]+?)(?<=\S)_(?!\w)" +
            @"|(?<url>https?://[^\s<>()\[\]]+[^\s<>()\[\].,;:!?'""])", RegexOptions.Compiled);

        static Brush Res(string k) { return (Brush)Application.Current.Resources[k]; }

        public static List<UIElement> Render(string text, double size)
        {
            List<UIElement> o = new List<UIElement>();
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            StringBuilder para = new StringBuilder();
            Action flush = delegate
            {
                if (para.Length > 0) o.Add(Text(para.ToString().TrimEnd(), size, new Thickness(0, 0, 0, size * .6)));
                para.Length = 0;
            };
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i], trim = line.Trim();
                Match m;
                if (trim.StartsWith("```", StringComparison.Ordinal) || trim.StartsWith("~~~", StringComparison.Ordinal))
                {
                    flush();
                    string fence = Regex.Match(trim, @"^(`{3,}|~{3,})").Value;
                    StringBuilder code = new StringBuilder();
                    for (i++; i < lines.Length && !lines[i].Trim().StartsWith(fence, StringComparison.Ordinal); i++) code.Append(lines[i]).Append('\n');
                    o.Add(Code(code.ToString().TrimEnd('\n'), size));
                }
                else if (trim.Length == 0) flush();
                else if ((m = Heading.Match(line)).Success)
                {
                    flush();
                    int level = m.Groups[1].Length;
                    TextBlock h = Text(m.Groups[2].Value, size + Math.Max(0, 5 - level * 1.5), new Thickness(0, size * .4, 0, size * .4));
                    h.FontWeight = FontWeights.SemiBold; h.Tag = "h";
                    o.Add(h);
                }
                else if (Rule.IsMatch(line))
                {
                    flush();
                    o.Add(new Border { Height = 1, Background = Res("Line"), Margin = new Thickness(0, 4, 0, 10) });
                }
                else if (trim.StartsWith(">", StringComparison.Ordinal))
                {
                    flush();
                    StringBuilder q = new StringBuilder();
                    for (; i < lines.Length && lines[i].TrimStart().StartsWith(">", StringComparison.Ordinal); i++)
                        q.Append(Regex.Replace(lines[i], @"^\s*>\s?", "")).Append('\n');
                    i--;
                    StackPanel inner = new StackPanel();
                    foreach (UIElement e in Render(q.ToString(), size)) inner.Children.Add(e);
                    o.Add(new Border { BorderBrush = Res("Line"), BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(12, 0, 0, 0), Child = inner });
                }
                else if (line.IndexOf('|') >= 0 && i + 1 < lines.Length && lines[i + 1].IndexOf('-') >= 0 && lines[i + 1].IndexOf('|') >= 0 && TableRule.IsMatch(lines[i + 1]))
                {
                    flush();
                    List<string[]> rows = new List<string[]> { Cells(line) };
                    for (i += 2; i < lines.Length && lines[i].IndexOf('|') >= 0 && lines[i].Trim().Length > 0; i++) rows.Add(Cells(lines[i]));
                    i--;
                    o.Add(Table(rows, size));
                }
                else if ((m = Bullet.Match(line)).Success)
                {
                    flush();
                    string body = m.Groups[3].Value;
                    // Lazy continuation lines belong to the bullet above them.
                    while (i + 1 < lines.Length && lines[i + 1].Trim().Length > 0 && !Bullet.IsMatch(lines[i + 1]) && !Heading.IsMatch(lines[i + 1])
                        && !lines[i + 1].Trim().StartsWith("```", StringComparison.Ordinal)) body += "\n" + lines[++i].Trim();
                    o.Add(ListRow(m.Groups[1].Value.Replace("\t", "    ").Length, m.Groups[2].Value, body, size));
                }
                else para.Append(line.TrimEnd()).Append('\n');
            }
            flush();
            Space(o);
            return o;
        }

        // Blocks are 8 apart, list rows 4, and the last one adds nothing below itself.
        static void Space(List<UIElement> o)
        {
            for (int i = 0; i < o.Count; i++)
            {
                FrameworkElement e = (FrameworkElement)o[i];
                bool heading = Equals(e.Tag, "h"), row = Equals(e.Tag, "li") && i + 1 < o.Count && Equals(((FrameworkElement)o[i + 1]).Tag, "li");
                e.Margin = new Thickness(e.Margin.Left, heading && i > 0 ? 4 : 0, 0, i == o.Count - 1 ? 0 : row || heading ? 4 : 8);
            }
        }

        static TextBlock Text(string s, double size, Thickness margin)
        {
            TextBlock t = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = size, LineHeight = size * 1.5, Margin = margin, Foreground = Res("Text") };
            Fill(t.Inlines, s, size);
            return t;
        }

        static UIElement ListRow(int indent, string mark, string body, double size)
        {
            Grid g = new Grid { Tag = "li", Margin = new Thickness(Math.Min(indent, 12) * size * .5, 0, 0, 0) };
            bool number = char.IsDigit(mark[0]);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(size * (number ? 1.8 : 1.2)) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            TextBlock dot = new TextBlock { Text = number ? mark : "•", FontSize = size, LineHeight = size * 1.5, Foreground = Res("Muted") };
            TextBlock t = Text(Regex.Replace(Regex.Replace(body, @"^\[ \]\s", "☐ "), @"^\[[xX]\]\s", "☑ "), size, new Thickness(0));
            Grid.SetColumn(t, 1);
            g.Children.Add(dot); g.Children.Add(t);
            return g;
        }

        static UIElement Code(string code, double size)
        {
            Grid g = new Grid();
            g.Children.Add(new TextBlock { Text = code, FontFamily = Mono, FontSize = size - 1, TextWrapping = TextWrapping.Wrap, Foreground = Res("Text"), Margin = new Thickness(12, 8, 36, 8) });
            Button copy = new Button { Style = (Style)Application.Current.Resources["Icon"], Content = Icons.Make("copy"), ToolTip = "Copy code", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4) };
            copy.Click += delegate { if (Board.SetText(code)) copy.Content = Icons.Make("check"); };
            copy.MouseLeave += delegate { copy.Content = Icons.Make("copy"); };
            g.Children.Add(copy);
            return new Border { Background = Res("Soft"), CornerRadius = (CornerRadius)Application.Current.Resources["Round"], Child = g };
        }

        static string[] Cells(string line)
        {
            line = line.Trim();
            if (line.StartsWith("|", StringComparison.Ordinal)) line = line.Substring(1);
            if (line.EndsWith("|", StringComparison.Ordinal) && !line.EndsWith("\\|", StringComparison.Ordinal)) line = line.Substring(0, line.Length - 1);
            string[] c = Regex.Split(line, @"(?<!\\)\|");
            for (int i = 0; i < c.Length; i++) c[i] = c[i].Trim().Replace("\\|", "|");
            return c;
        }

        static UIElement Table(List<string[]> rows, double size)
        {
            Grid g = new Grid();
            int cols = rows[0].Length;
            for (int c = 0; c < cols; c++)
            {
                int widest = 4;
                foreach (string[] r in rows) if (c < r.Length) widest = Math.Max(widest, Math.Min(40, r[c].Length));
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(widest, GridUnitType.Star) });
            }
            for (int r = 0; r < rows.Count; r++)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                for (int c = 0; c < cols; c++)
                {
                    TextBlock t = Text(c < rows[r].Length ? rows[r][c] : "", size - .5, new Thickness(0));
                    if (r == 0) t.FontWeight = FontWeights.SemiBold;
                    Border b = new Border { Child = t, Padding = new Thickness(8, 4, 8, 4), BorderBrush = Res("Line"), BorderThickness = new Thickness(0, 0, 0, r < rows.Count - 1 ? 1 : 0) };
                    Grid.SetRow(b, r); Grid.SetColumn(b, c);
                    g.Children.Add(b);
                }
            }
            return new Border { Child = g, BorderBrush = Res("Line"), BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)Application.Current.Resources["Round"] };
        }

        static void Fill(InlineCollection to, string s, double size)
        {
            int at = 0;
            foreach (Match m in Inline.Matches(s))
            {
                if (m.Index > at) to.Add(new Run(Unescape(s.Substring(at, m.Index - at))));
                at = m.Index + m.Length;
                if (m.Groups["code"].Success)
                    to.Add(new Run(m.Groups["code"].Value) { FontFamily = Mono, FontSize = size - 1, Background = Res("Soft") });
                else if (m.Groups["bold"].Success) { Span b = new Bold { FontWeight = FontWeights.SemiBold }; Fill(b.Inlines, m.Groups["bold"].Value, size); to.Add(b); }
                else if (m.Groups["em"].Success) { Span b = new Italic(); Fill(b.Inlines, m.Groups["em"].Value, size); to.Add(b); }
                else if (m.Groups["strike"].Success) { Span b = new Span { TextDecorations = TextDecorations.Strikethrough }; Fill(b.Inlines, m.Groups["strike"].Value, size); to.Add(b); }
                else if (m.Groups["url"].Success) to.Add(Link(m.Groups["url"].Value, m.Groups["url"].Value, size));
                else if (m.Groups["label"].Success) to.Add(Link(m.Groups["label"].Value, m.Groups["href"].Value, size));
                else if (m.Groups["alt"].Success) to.Add(new Run(m.Groups["alt"].Value) { Foreground = Res("Muted") });
            }
            if (at < s.Length) to.Add(new Run(Unescape(s.Substring(at))));
        }

        static string Unescape(string s) { return Regex.Replace(s, @"\\([\\`*_{}\[\]()#+.!|>~-])", "$1"); }

        static System.Windows.Documents.Inline Link(string label, string href, double size)
        {
            Uri uri;
            bool web = Uri.TryCreate(href, UriKind.Absolute, out uri) && (uri.Scheme == "http" || uri.Scheme == "https");
            Span span;
            if (web)
            {
                Hyperlink h = new Hyperlink { Foreground = Res("Accent"), ToolTip = href, Cursor = Cursors.Hand };
                // Only web links open, and only in the default browser. Nothing local is ever run.
                h.Click += delegate { try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); } catch (System.ComponentModel.Win32Exception) { } };
                span = h;
            }
            else span = new Span { Foreground = Res("Accent"), ToolTip = href };
            if (label == href) span.Inlines.Add(new Run(label)); else Fill(span.Inlines, label, size);
            return span;
        }
    }
}
