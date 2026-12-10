// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace TiaMcpXE.UI;

/// <summary>
/// Renders GitHub release notes (GitHub Flavored Markdown) as a themed <see cref="FlowDocument"/>: headings, paragraphs
/// (a single line break is kept, as on GitHub), nested bullet, numbered and task lists, block quotes, fenced and indented
/// code, tables, horizontal rules and the inline forms code, bold, italic, strike-through, links, autolinks and bare URLs.
/// HTML comments are dropped, other HTML is shown as text. All colors are theme resources, so a theme switch applies
/// to an open document as well.
/// </summary>
internal static class ReleaseNotesDocument
{
    private const double BaseFontSize = 13;

    private static readonly Regex HtmlComment = new Regex("<!--.*?-->", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Heading = new Regex(@"^ {0,3}(#{1,6})(?:[ \t]+(.*?))?(?:[ \t]+#+)?[ \t]*$", RegexOptions.Compiled);
    private static readonly Regex Rule = new Regex(@"^ {0,3}(?:(?:\*[ \t]*){3,}|(?:-[ \t]*){3,}|(?:_[ \t]*){3,})$", RegexOptions.Compiled);
    private static readonly Regex ListItemLine = new Regex(@"^( *)([-*+]|\d{1,9}[.)])(?:[ \t]+(.*))?$", RegexOptions.Compiled);
    private static readonly Regex Fence = new Regex(@"^( *)(`{3,}|~{3,})", RegexOptions.Compiled);
    private static readonly Regex Quote = new Regex(@"^ {0,3}>[ ]?", RegexOptions.Compiled);
    private static readonly Regex TableSeparator = new Regex(@"^ {0,3}\|?[ \t]*:?-+:?[ \t]*(\|[ \t]*:?-+:?[ \t]*)*\|?[ \t]*$", RegexOptions.Compiled);
    private static readonly Regex SetextUnderline = new Regex(@"^ {0,3}(=+|-+)[ \t]*$", RegexOptions.Compiled);
    private static readonly Regex TaskBox = new Regex(@"^\[([ xX])\][ \t]+", RegexOptions.Compiled);

    /// <summary>Builds the document for one release; <paramref name="releaseUrl"/> (may be empty) is linked at the end.</summary>
    public static FlowDocument Build(string markdown, string releaseUrl)
    {
        var document = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, system-ui"),
            FontSize = BaseFontSize,
            PagePadding = new Thickness(0, 0, 8, 0),
            TextAlignment = TextAlignment.Left,
            IsOptimalParagraphEnabled = false,
            IsHyphenationEnabled = false,
        };
        document.SetResourceReference(TextElement.ForegroundProperty, "Brush.Text");

        var baseUri = Uri.TryCreate(releaseUrl ?? "", UriKind.Absolute, out var u) ? u : null;
        var text = HtmlComment.Replace(markdown ?? "", "");
        if (string.IsNullOrWhiteSpace(text))
        {
            var empty = new Paragraph(new Italic(new Run("No release notes."))) { Margin = new Thickness(0) };
            empty.SetResourceReference(TextElement.ForegroundProperty, "Brush.TextMuted");
            document.Blocks.Add(empty);
        }
        else
        {
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ").Split('\n');
            new BlockParser(baseUri).Parse(lines, document.Blocks);
        }

        if (baseUri != null)
        {
            var footer = new Paragraph { Margin = new Thickness(0, 14, 0, 0), FontSize = BaseFontSize - 1 };
            footer.Inlines.Add(CreateLink("Open this release on GitHub", baseUri));
            document.Blocks.Add(footer);
        }

        TrimFirstBlockMargin(document.Blocks);
        return document;
    }

    private static void TrimFirstBlockMargin(BlockCollection blocks)
    {
        if (blocks.FirstBlock is Block first)
        {
            first.Margin = new Thickness(first.Margin.Left, 0, first.Margin.Right, first.Margin.Bottom);
        }
    }

    private static Hyperlink CreateLink(string text, Uri uri)
    {
        var link = new Hyperlink(new Run(text)) { NavigateUri = uri, ToolTip = uri.ToString(), Cursor = System.Windows.Input.Cursors.Hand };
        link.SetResourceReference(TextElement.ForegroundProperty, "Brush.Link");
        return link;
    }

    private static Run CreateCode(string text)
    {
        var run = new Run(text) { FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New"), FontSize = BaseFontSize - 1 };
        run.SetResourceReference(TextElement.BackgroundProperty, "Brush.SurfaceRaised");
        return run;
    }

    /// <summary>Block structure: one pass over the lines with a small look-ahead.</summary>
    private sealed class BlockParser
    {
        private readonly Uri _baseUri;

        public BlockParser(Uri baseUri) => _baseUri = baseUri;

        public void Parse(IReadOnlyList<string> lines, BlockCollection target)
        {
            var i = 0;
            while (i < lines.Count)
            {
                var line = lines[i];
                if (string.IsNullOrWhiteSpace(line))
                {
                    i++;
                    continue;
                }

                Match m;
                if ((m = Fence.Match(line)).Success)
                {
                    i = ParseFence(lines, i, m, target);
                }
                else if (IsIndentedCode(line))
                {
                    i = ParseIndentedCode(lines, i, target);
                }
                else if ((m = Heading.Match(line)).Success)
                {
                    target.Add(CreateHeading(m.Groups[1].Value.Length, m.Groups[2].Value));
                    i++;
                }
                else if (Rule.IsMatch(line))
                {
                    target.Add(CreateRule());
                    i++;
                }
                else if (Quote.IsMatch(line))
                {
                    i = ParseQuote(lines, i, target);
                }
                else if (ListItemLine.IsMatch(line))
                {
                    i = ParseList(lines, i, target);
                }
                else if (IsTableStart(lines, i))
                {
                    i = ParseTable(lines, i, target);
                }
                else
                {
                    i = ParseParagraph(lines, i, target);
                }
            }
        }

        private static bool IsIndentedCode(string line) => line.StartsWith("    ", StringComparison.Ordinal) && line.Trim().Length > 0;

        /// <summary>True when the line starts a block other than a paragraph (ends a paragraph without a blank line).</summary>
        private static bool StartsBlock(string line)
            => Fence.IsMatch(line) || Heading.IsMatch(line) || Rule.IsMatch(line) || Quote.IsMatch(line) || ListItemLine.IsMatch(line);

        private int ParseFence(IReadOnlyList<string> lines, int start, Match open, BlockCollection target)
        {
            var indent = open.Groups[1].Value.Length;
            var fence = open.Groups[2].Value;
            var code = new List<string>();
            var i = start + 1;
            while (i < lines.Count)
            {
                var trimmed = lines[i].TrimStart(' ');
                if (trimmed.StartsWith(fence, StringComparison.Ordinal) && trimmed.Trim().Trim(fence[0]).Length == 0)
                {
                    i++;
                    break;
                }

                code.Add(RemoveIndent(lines[i], indent));
                i++;
            }

            target.Add(CreateCodeBlock(code));
            return i;
        }

        private static int ParseIndentedCode(IReadOnlyList<string> lines, int start, BlockCollection target)
        {
            var code = new List<string>();
            var i = start;
            while (i < lines.Count && (IsIndentedCode(lines[i]) || string.IsNullOrWhiteSpace(lines[i])))
            {
                code.Add(lines[i].Length >= 4 ? lines[i].Substring(4) : "");
                i++;
            }

            while (code.Count > 0 && code[code.Count - 1].Trim().Length == 0)
            {
                code.RemoveAt(code.Count - 1);
            }

            target.Add(CreateCodeBlock(code));
            return i;
        }

        private int ParseQuote(IReadOnlyList<string> lines, int start, BlockCollection target)
        {
            var inner = new List<string>();
            var i = start;
            while (i < lines.Count && !string.IsNullOrWhiteSpace(lines[i]))
            {
                var m = Quote.Match(lines[i]);
                if (m.Success)
                {
                    inner.Add(lines[i].Substring(m.Length));
                }
                else if (StartsBlock(lines[i]))
                {
                    break;
                }
                else
                {
                    inner.Add(lines[i]); // lazy continuation
                }

                i++;
            }

            var section = new Section
            {
                Margin = new Thickness(0, 0, 0, 10),
                Padding = new Thickness(12, 2, 0, 2),
                BorderThickness = new Thickness(3, 0, 0, 0),
            };
            section.SetResourceReference(Block.BorderBrushProperty, "Brush.Border");
            section.SetResourceReference(TextElement.ForegroundProperty, "Brush.TextMuted");
            Parse(inner, section.Blocks);
            if (section.Blocks.LastBlock is Block last)
            {
                last.Margin = new Thickness(last.Margin.Left, last.Margin.Top, last.Margin.Right, 0);
            }

            TrimFirstBlockMargin(section.Blocks);
            target.Add(section);
            return i;
        }

        private int ParseParagraph(IReadOnlyList<string> lines, int start, BlockCollection target)
        {
            var parts = new List<string> { lines[start].Trim() };
            var i = start + 1;
            while (i < lines.Count && !string.IsNullOrWhiteSpace(lines[i]))
            {
                var setext = SetextUnderline.Match(lines[i]);
                if (setext.Success)
                {
                    target.Add(CreateHeading(setext.Groups[1].Value[0] == '=' ? 1 : 2, string.Join(" ", parts)));
                    return i + 1;
                }

                if (StartsBlock(lines[i]) || IsTableStart(lines, i))
                {
                    break;
                }

                parts.Add(lines[i].Trim());
                i++;
            }

            var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 10) };
            AddLines(paragraph.Inlines, parts);
            target.Add(paragraph);
            return i;
        }

        private sealed class ListLevel
        {
            public List List;
            public int MarkerIndent;
            public int ContentIndent;
            public bool Ordered;
        }

        private int ParseList(IReadOnlyList<string> lines, int start, BlockCollection target)
        {
            var levels = new List<ListLevel>();
            Paragraph current = null;
            var i = start;
            var blank = false;
            while (i < lines.Count)
            {
                var line = lines[i];
                if (string.IsNullOrWhiteSpace(line))
                {
                    blank = true;
                    i++;
                    continue;
                }

                var indent = line.Length - line.TrimStart(' ').Length;
                var item = ListItemLine.Match(line);
                if (item.Success && !Rule.IsMatch(line))
                {
                    var marker = item.Groups[2].Value;
                    var ordered = char.IsDigit(marker[0]);
                    var content = item.Groups[3].Value;
                    var contentIndent = indent + marker.Length + 1;

                    // Leave deeper levels this item is not part of.
                    while (levels.Count > 0 && indent < levels[levels.Count - 1].MarkerIndent)
                    {
                        levels.RemoveAt(levels.Count - 1);
                    }

                    var top = levels.Count > 0 ? levels[levels.Count - 1] : null;
                    if (top != null && indent >= top.ContentIndent && top.List.ListItems.LastListItem is System.Windows.Documents.ListItem parent)
                    {
                        top = AddLevel(levels, parent.Blocks, indent, contentIndent, ordered, marker);
                    }
                    else if (top == null || top.Ordered != ordered)
                    {
                        if (top != null)
                        {
                            levels.RemoveAt(levels.Count - 1);
                        }

                        var owner = levels.Count > 0 && levels[levels.Count - 1].List.ListItems.LastListItem is System.Windows.Documents.ListItem p
                            ? p.Blocks
                            : target;
                        top = AddLevel(levels, owner, indent, contentIndent, ordered, marker);
                    }

                    current = new Paragraph { Margin = new Thickness(0, 0, 0, 3) };
                    var task = TaskBox.Match(content);
                    if (task.Success)
                    {
                        var box = new Run(task.Groups[1].Value == " " ? "☐ " : "☑ ");
                        box.SetResourceReference(TextElement.ForegroundProperty, "Brush.TextMuted");
                        current.Inlines.Add(box);
                        content = content.Substring(task.Length);
                    }

                    new InlineParser(_baseUri).Parse(content.Trim(), current.Inlines);
                    top.List.ListItems.Add(new System.Windows.Documents.ListItem(current));
                    blank = false;
                    i++;
                    continue;
                }

                var deepest = levels[levels.Count - 1];
                if (blank && indent < 2)
                {
                    break; // a blank line and unindented text end the list
                }

                if (!blank && indent < 2 && StartsBlock(line))
                {
                    break;
                }

                // Code fence inside an item.
                var fence = Fence.Match(line);
                var host = deepest.List.ListItems.LastListItem;
                if (fence.Success && host != null)
                {
                    i = ParseFence(lines, i, fence, host.Blocks);
                    current = null;
                    blank = false;
                    continue;
                }

                // Continuation of the item text (indented or lazy).
                if (current == null || blank)
                {
                    current = new Paragraph { Margin = new Thickness(0, 2, 0, 3) };
                    host?.Blocks.Add(current);
                }
                else
                {
                    current.Inlines.Add(new LineBreak());
                }

                new InlineParser(_baseUri).Parse(line.Trim(), current.Inlines);
                blank = false;
                i++;
            }

            if (target.LastBlock is List list)
            {
                list.Margin = new Thickness(0, 0, 0, 10);
            }

            return i;
        }

        private static ListLevel AddLevel(List<ListLevel> levels, BlockCollection owner, int indent, int contentIndent, bool ordered, string marker)
        {
            var list = new List
            {
                MarkerStyle = ordered ? TextMarkerStyle.Decimal : levels.Count == 0 ? TextMarkerStyle.Disc : levels.Count == 1 ? TextMarkerStyle.Circle : TextMarkerStyle.Square,
                Padding = new Thickness(22, 0, 0, 0),
                MarkerOffset = 8,
                Margin = new Thickness(0, levels.Count == 0 ? 0 : 3, 0, levels.Count == 0 ? 10 : 0),
            };
            if (ordered && int.TryParse(marker.TrimEnd('.', ')'), out var startIndex) && startIndex > 0)
            {
                list.StartIndex = startIndex;
            }

            owner.Add(list);
            var level = new ListLevel { List = list, MarkerIndent = indent, ContentIndent = contentIndent, Ordered = ordered };
            levels.Add(level);
            return level;
        }

        private static bool IsTableStart(IReadOnlyList<string> lines, int i)
            => i + 1 < lines.Count && lines[i].Contains("|") && TableSeparator.IsMatch(lines[i + 1]) && lines[i + 1].Contains("-");

        private int ParseTable(IReadOnlyList<string> lines, int start, BlockCollection target)
        {
            var header = SplitRow(lines[start]);
            var alignments = SplitRow(lines[start + 1]).Select(c =>
            {
                var t = c.Trim();
                return t.StartsWith(":") && t.EndsWith(":") ? TextAlignment.Center : t.EndsWith(":") ? TextAlignment.Right : TextAlignment.Left;
            }).ToList();
            var rows = new List<List<string>>();
            var i = start + 2;
            while (i < lines.Count && !string.IsNullOrWhiteSpace(lines[i]) && lines[i].Contains("|"))
            {
                rows.Add(SplitRow(lines[i]));
                i++;
            }

            var columns = header.Count;
            var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 10), BorderThickness = new Thickness(1) };
            table.SetResourceReference(Block.BorderBrushProperty, "Brush.Border");
            for (var c = 0; c < columns; c++)
            {
                table.Columns.Add(new TableColumn());
            }

            var group = new TableRowGroup();
            table.RowGroups.Add(group);
            group.Rows.Add(CreateRow(header, alignments, columns, true));
            foreach (var row in rows)
            {
                group.Rows.Add(CreateRow(row, alignments, columns, false));
            }

            target.Add(table);
            return i;
        }

        private TableRow CreateRow(IReadOnlyList<string> cells, IReadOnlyList<TextAlignment> alignments, int columns, bool header)
        {
            var row = new TableRow();
            if (header)
            {
                row.SetResourceReference(TextElement.BackgroundProperty, "Brush.SurfaceRaised");
                row.FontWeight = FontWeights.SemiBold;
            }

            for (var c = 0; c < columns; c++)
            {
                var paragraph = new Paragraph { Margin = new Thickness(0), TextAlignment = c < alignments.Count ? alignments[c] : TextAlignment.Left };
                new InlineParser(_baseUri).Parse(c < cells.Count ? cells[c].Trim() : "", paragraph.Inlines);
                var cell = new TableCell(paragraph) { Padding = new Thickness(8, 4, 8, 4), BorderThickness = new Thickness(0, 0, 0, 1) };
                cell.SetResourceReference(TableCell.BorderBrushProperty, "Brush.BorderSubtle");
                row.Cells.Add(cell);
            }

            return row;
        }

        private static List<string> SplitRow(string line)
        {
            var t = line.Trim();
            if (t.StartsWith("|"))
            {
                t = t.Substring(1);
            }

            if (t.EndsWith("|") && !t.EndsWith("\\|"))
            {
                t = t.Substring(0, t.Length - 1);
            }

            var cells = new List<string>();
            var cell = new StringBuilder();
            var inCode = false;
            for (var k = 0; k < t.Length; k++)
            {
                var ch = t[k];
                if (ch == '\\' && k + 1 < t.Length && t[k + 1] == '|')
                {
                    cell.Append('|');
                    k++;
                }
                else if (ch == '`')
                {
                    inCode = !inCode;
                    cell.Append(ch);
                }
                else if (ch == '|' && !inCode)
                {
                    cells.Add(cell.ToString());
                    cell.Clear();
                }
                else
                {
                    cell.Append(ch);
                }
            }

            cells.Add(cell.ToString());
            return cells;
        }

        private void AddLines(InlineCollection target, IReadOnlyList<string> parts)
        {
            for (var k = 0; k < parts.Count; k++)
            {
                if (k > 0)
                {
                    target.Add(new LineBreak());
                }

                var part = parts[k];
                if (part.EndsWith("\\", StringComparison.Ordinal))
                {
                    part = part.Substring(0, part.Length - 1);
                }

                new InlineParser(_baseUri).Parse(part, target);
            }
        }

        private Paragraph CreateHeading(int level, string text)
        {
            var size = level switch { 1 => 20.0, 2 => 17.0, 3 => 15.0, 4 => 14.0, _ => BaseFontSize };
            var paragraph = new Paragraph
            {
                FontSize = size,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, level <= 2 ? 16 : 12, 0, level <= 2 ? 8 : 4),
                KeepWithNext = true,
            };
            if (level <= 2)
            {
                paragraph.Padding = new Thickness(0, 0, 0, 5);
                paragraph.BorderThickness = new Thickness(0, 0, 0, 1);
                paragraph.SetResourceReference(Block.BorderBrushProperty, "Brush.BorderSubtle");
            }

            if (level >= 5)
            {
                paragraph.SetResourceReference(TextElement.ForegroundProperty, "Brush.TextMuted");
            }

            new InlineParser(_baseUri).Parse((text ?? "").Trim(), paragraph.Inlines);
            return paragraph;
        }

        private static Paragraph CreateRule()
        {
            var rule = new Paragraph { Margin = new Thickness(0, 6, 0, 14), BorderThickness = new Thickness(0, 1, 0, 0), FontSize = 1 };
            rule.SetResourceReference(Block.BorderBrushProperty, "Brush.Border");
            return rule;
        }

        private static Paragraph CreateCodeBlock(IReadOnlyList<string> code)
        {
            var paragraph = new Paragraph
            {
                FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New"),
                FontSize = BaseFontSize - 1,
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 2, 0, 10),
                BorderThickness = new Thickness(1),
            };
            paragraph.SetResourceReference(Block.BorderBrushProperty, "Brush.BorderSubtle");
            paragraph.SetResourceReference(TextElement.BackgroundProperty, "Brush.SurfaceRaised");
            for (var k = 0; k < code.Count; k++)
            {
                if (k > 0)
                {
                    paragraph.Inlines.Add(new LineBreak());
                }

                paragraph.Inlines.Add(new Run(code[k]));
            }

            return paragraph;
        }

        private static string RemoveIndent(string line, int indent)
        {
            var k = 0;
            while (k < indent && k < line.Length && line[k] == ' ')
            {
                k++;
            }

            return line.Substring(k);
        }
    }

    /// <summary>Inline forms within one line of text.</summary>
    private sealed class InlineParser
    {
        private readonly Uri _baseUri;

        public InlineParser(Uri baseUri) => _baseUri = baseUri;

        public void Parse(string text, InlineCollection target)
        {
            var plain = new StringBuilder();
            void Flush()
            {
                if (plain.Length > 0)
                {
                    target.Add(new Run(plain.ToString()));
                    plain.Clear();
                }
            }

            var i = 0;
            while (i < text.Length)
            {
                var ch = text[i];

                // Backslash escape of ASCII punctuation.
                if (ch == '\\' && i + 1 < text.Length && (char.IsPunctuation(text[i + 1]) || char.IsSymbol(text[i + 1])))
                {
                    plain.Append(text[i + 1]);
                    i += 2;
                    continue;
                }

                // `code` with any number of backticks.
                if (ch == '`')
                {
                    var run = CountRun(text, i, '`');
                    var close = FindRun(text, i + run, '`', run);
                    if (close >= 0)
                    {
                        Flush();
                        var code = text.Substring(i + run, close - i - run);
                        if (code.Length >= 2 && code[0] == ' ' && code[code.Length - 1] == ' ' && code.Trim().Length > 0)
                        {
                            code = code.Substring(1, code.Length - 2);
                        }

                        target.Add(CreateCode(code));
                        i = close + run;
                        continue;
                    }

                    plain.Append(text, i, run);
                    i += run;
                    continue;
                }

                // [text](url) and ![alt](url)
                if (ch == '[' || (ch == '!' && i + 1 < text.Length && text[i + 1] == '['))
                {
                    var image = ch == '!';
                    if (TryParseLink(text, image ? i + 1 : i, out var label, out var url, out var end))
                    {
                        Flush();
                        var uri = ResolveUri(url);
                        if (uri != null)
                        {
                            var link = new Hyperlink { NavigateUri = uri, ToolTip = uri.ToString(), Cursor = System.Windows.Input.Cursors.Hand };
                            link.SetResourceReference(TextElement.ForegroundProperty, "Brush.Link");
                            if (image)
                            {
                                link.Inlines.Add(new Run("Image: " + (label.Length > 0 ? label : url)));
                            }
                            else
                            {
                                Parse(label, link.Inlines);
                            }

                            target.Add(link);
                        }
                        else
                        {
                            Parse(label, target);
                        }

                        i = end;
                        continue;
                    }
                }

                // <https://autolink>
                if (ch == '<')
                {
                    var close = text.IndexOf('>', i + 1);
                    if (close > i)
                    {
                        var inner = text.Substring(i + 1, close - i - 1);
                        if (IsWebUrl(inner) && inner.IndexOf(' ') < 0)
                        {
                            Flush();
                            target.Add(CreateLink(inner, new Uri(inner)));
                            i = close + 1;
                            continue;
                        }
                    }
                }

                // Bare URL at a word start.
                if ((ch == 'h' || ch == 'H') && (i == 0 || !char.IsLetterOrDigit(text[i - 1])) && StartsWithWebScheme(text, i))
                {
                    var end = i;
                    while (end < text.Length && !char.IsWhiteSpace(text[end]) && text[end] != '<')
                    {
                        end++;
                    }

                    // Trailing punctuation is not part of the URL; a closing parenthesis only when unbalanced.
                    while (end > i && ".,:;!?\"'*_~".IndexOf(text[end - 1]) >= 0)
                    {
                        end--;
                    }

                    if (end > i && text[end - 1] == ')' && Count(text, i, end, '(') < Count(text, i, end, ')'))
                    {
                        end--;
                    }

                    var url = text.Substring(i, end - i);
                    if (Uri.TryCreate(url, UriKind.Absolute, out var bare) && IsWebUrl(url))
                    {
                        Flush();
                        target.Add(CreateLink(url, bare));
                        i = end;
                        continue;
                    }
                }

                // **bold**, __bold__, *italic*, _italic_, ~~strike~~
                if (ch == '*' || ch == '_' || ch == '~')
                {
                    var run = CountRun(text, i, ch);
                    if (TryParseEmphasis(text, i, ch, run, out var consumed, out var inline))
                    {
                        Flush();
                        target.Add(inline);
                        i += consumed;
                        continue;
                    }

                    plain.Append(text, i, run);
                    i += run;
                    continue;
                }

                plain.Append(ch);
                i++;
            }

            Flush();
        }

        private bool TryParseEmphasis(string text, int i, char ch, int run, out int consumed, out Inline inline)
        {
            consumed = 0;
            inline = null;
            if (ch == '~' && run != 2)
            {
                return false;
            }

            var width = ch == '~' ? 2 : Math.Min(run, 3);
            var openEnd = i + width;
            if (openEnd >= text.Length || char.IsWhiteSpace(text[openEnd]))
            {
                return false; // not left-flanking
            }

            if (ch == '_' && i > 0 && char.IsLetterOrDigit(text[i - 1]))
            {
                return false; // snake_case words stay as they are
            }

            var search = openEnd;
            while (true)
            {
                var close = FindRun(text, search, ch, width);
                if (close < 0)
                {
                    return false;
                }

                // Skip delimiters inside code spans.
                var tick = text.IndexOf('`', search);
                if (tick >= 0 && tick < close)
                {
                    var tickRun = CountRun(text, tick, '`');
                    var tickClose = FindRun(text, tick + tickRun, '`', tickRun);
                    if (tickClose > close)
                    {
                        search = tickClose + tickRun;
                        continue;
                    }
                }

                var rightFlanking = close > openEnd && !char.IsWhiteSpace(text[close - 1]);
                var afterOk = ch != '_' || close + width >= text.Length || !char.IsLetterOrDigit(text[close + width]);
                if (!rightFlanking || !afterOk)
                {
                    search = close + width;
                    continue;
                }

                var inner = text.Substring(openEnd, close - openEnd);
                Span span;
                if (ch == '~')
                {
                    span = new Span();
                    span.TextDecorations = TextDecorations.Strikethrough;
                }
                else if (width == 3)
                {
                    span = new Bold(new Italic());
                }
                else
                {
                    span = width == 2 ? (Span)new Bold() : new Italic();
                }

                var host = span.Inlines.FirstInline is Italic nested ? nested : span;
                Parse(inner, host.Inlines);
                inline = span;
                consumed = close + width - i;
                return true;
            }
        }

        private static bool TryParseLink(string text, int open, out string label, out string url, out int end)
        {
            label = url = "";
            end = open;
            var depth = 0;
            var close = -1;
            for (var k = open; k < text.Length; k++)
            {
                if (text[k] == '\\')
                {
                    k++;
                    continue;
                }

                if (text[k] == '[')
                {
                    depth++;
                }
                else if (text[k] == ']' && --depth == 0)
                {
                    close = k;
                    break;
                }
            }

            if (close < 0 || close + 1 >= text.Length || text[close + 1] != '(')
            {
                return false;
            }

            var parens = 0;
            var urlEnd = -1;
            for (var k = close + 1; k < text.Length; k++)
            {
                if (text[k] == '(')
                {
                    parens++;
                }
                else if (text[k] == ')' && --parens == 0)
                {
                    urlEnd = k;
                    break;
                }
            }

            if (urlEnd < 0)
            {
                return false;
            }

            label = text.Substring(open + 1, close - open - 1);
            var target = text.Substring(close + 2, urlEnd - close - 2).Trim();
            if (target.StartsWith("<", StringComparison.Ordinal) && target.IndexOf('>') > 0)
            {
                target = target.Substring(1, target.IndexOf('>') - 1);
            }
            else
            {
                var space = target.IndexOfAny(new[] { ' ', '\t' });
                if (space > 0)
                {
                    target = target.Substring(0, space); // drop an optional "title"
                }
            }

            url = target;
            end = urlEnd + 1;
            return true;
        }

        private Uri ResolveUri(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return null;
            }

            if (Uri.TryCreate(url, UriKind.Absolute, out var absolute))
            {
                return absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps || absolute.Scheme == Uri.UriSchemeMailto
                    ? absolute
                    : null;
            }

            return _baseUri != null && Uri.TryCreate(_baseUri, url, out var relative) ? relative : null;
        }

        private static bool IsWebUrl(string text)
            => Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

        private static bool StartsWithWebScheme(string text, int i)
            => string.Compare(text, i, "https://", 0, 8, StringComparison.OrdinalIgnoreCase) == 0
               || string.Compare(text, i, "http://", 0, 7, StringComparison.OrdinalIgnoreCase) == 0;

        private static int CountRun(string text, int i, char ch)
        {
            var k = i;
            while (k < text.Length && text[k] == ch)
            {
                k++;
            }

            return k - i;
        }

        /// <summary>Index of the next run of exactly <paramref name="length"/> characters <paramref name="ch"/>, or -1.</summary>
        private static int FindRun(string text, int from, char ch, int length)
        {
            var k = from;
            while (k < text.Length)
            {
                if (text[k] == ch)
                {
                    var run = CountRun(text, k, ch);
                    if (run == length)
                    {
                        return k;
                    }

                    k += run;
                }
                else
                {
                    k++;
                }
            }

            return -1;
        }

        private static int Count(string text, int from, int to, char ch)
        {
            var n = 0;
            for (var k = from; k < to; k++)
            {
                if (text[k] == ch)
                {
                    n++;
                }
            }

            return n;
        }
    }
}
