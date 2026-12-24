/*
 * MangoWriter
 * Copyright (C) 2025-2026 Luke Tomasello <luke@tomasello.com>
 *
 * This file is part of MangoWriter.
 *
 * MangoWriter is free software: you can redistribute it and/or modify it under
 * the terms of the GNU General Public License as published by the Free Software
 * Foundation, either version 3 of the License, or (at your option) any later
 * version.
 *
 * MangoWriter is distributed in the hope that it will be useful, but WITHOUT ANY
 * WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR
 * A PARTICULAR PURPOSE. See the GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License along with
 * MangoWriter. If not, see <https://www.gnu.org/licenses/>.
 *
 * SPDX-License-Identifier: GPL-3.0-or-later
 */

// PageLayout.cs
// The cross-platform page-layout + pagination seam shared by PDF export (4b-2) and, later, Print (4d).
// It carries forward the behavior worth keeping from MWS PrintMenuHandlers.cs - margins, measure-and-
// advance pagination, and the header/footer tag grammar (&d &t &f &p; &l &c &r) - but re-measures in
// managed code instead of GDI/PrintDocument so it runs on every platform. v1 lays out in the monospace
// Courier Standard-14 font, which makes wrapping exact with no glyph-width tables; Helvetica/Times (which
// need real AFM widths) are reserved for a later pass.

namespace MangoWriter.Printing
{
    // The three Standard-14 font families a minimal, non-embedding PDF can rely on. Only Courier is wired
    // for layout in v1 (uniform 600/1000-em advance); the others are placeholders for the AFM-width pass.
    public enum PdfFont { Courier, Helvetica, Times }

    // Header/footer resolved into its three alignment cells. Positioned by the writer; no padding hacks.
    public readonly record struct HeaderFooterParts(string Left, string Center, string Right)
    {
        public bool IsEmpty => Left.Length == 0 && Center.Length == 0 && Right.Length == 0;
    }

    // All measurements are in PDF points (72 pt == 1 inch), matching the PDF coordinate space directly.
    public sealed class PageLayout
    {
        public const double PointsPerInch = 72.0;

        // US Letter by default.
        public double PageWidth { get; set; } = 612.0;   // 8.5"
        public double PageHeight { get; set; } = 792.0;   // 11"

        public double MarginLeft { get; set; } = 72.0;
        public double MarginRight { get; set; } = 72.0;
        public double MarginTop { get; set; } = 72.0;
        public double MarginBottom { get; set; } = 72.0;

        public PdfFont Font { get; set; } = PdfFont.Courier;
        public double FontSize { get; set; } = 11.0;
        public double Leading { get; set; } = 1.2; // line height as a multiple of the font size

        // Header/footer templates (empty by default; Page Setup in 4d will expose them in the UI).
        public string Header { get; set; } = string.Empty;
        public string Footer { get; set; } = string.Empty;

        // The small fixed font used for header/footer bands (MWS used 10pt).
        public const double HeaderFooterFontSize = 10.0;
        public const double HeaderFooterPadding = 10.0;

        public double UsableWidth => PageWidth - MarginLeft - MarginRight;
        public double LineHeight => FontSize * Leading;

        public static double InchesToPoints(double inches) => inches * PointsPerInch;

        // Average/exact character advance in points. Courier is monospace at 600/1000 em.
        public double CharWidth => FontSize * 0.6;

        // How many monospace characters fit across the usable width (at least one).
        public int MaxCharsPerLine => Math.Max(1, (int)(UsableWidth / CharWidth));

        // Vertical span available for body text, after reserving a band for a non-empty header/footer.
        public double TextAreaTop
        {
            get
            {
                double top = PageHeight - MarginTop;
                if (Header.Length > 0) top -= HeaderFooterFontSize + HeaderFooterPadding;
                return top;
            }
        }

        public double TextAreaBottom
        {
            get
            {
                double bottom = MarginBottom;
                if (Footer.Length > 0) bottom += HeaderFooterFontSize + HeaderFooterPadding;
                return bottom;
            }
        }

        // Body lines per page (at least one).
        public int LinesPerPage => Math.Max(1, (int)((TextAreaTop - TextAreaBottom) / LineHeight));
    }

    // Lays text out into pages of wrapped lines, and expands header/footer templates. Pure + deterministic
    // so CoreTests can assert pagination boundaries and tag expansion without any rendering surface.
    public static class DocumentPaginator
    {
        // Break the document into pages; each page is a list of already-wrapped visual lines. Always
        // returns at least one (possibly empty) page so the PDF writer can emit a valid single page.
        public static List<List<string>> Paginate(string content, PageLayout layout)
        {
            var visualLines = WrapLines(content ?? string.Empty, layout.MaxCharsPerLine);

            var pages = new List<List<string>>();
            int perPage = layout.LinesPerPage;
            for (int i = 0; i < visualLines.Count; i += perPage)
                pages.Add(visualLines.GetRange(i, Math.Min(perPage, visualLines.Count - i)));

            if (pages.Count == 0) pages.Add(new List<string>());
            return pages;
        }

        // Greedy word-wrap. Paragraphs are split on newlines (CRLF/CR normalized); a word longer than the
        // line is hard-broken. Tabs are expanded to four spaces so column math stays monospace-exact.
        public static List<string> WrapLines(string content, int maxChars)
        {
            if (maxChars < 1) maxChars = 1;
            string normalized = content.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ");

            var lines = new List<string>();
            foreach (string paragraph in normalized.Split('\n'))
            {
                if (paragraph.Length == 0) { lines.Add(string.Empty); continue; }

                string cur = string.Empty;
                foreach (string rawWord in paragraph.Split(' '))
                {
                    string word = rawWord;
                    while (word.Length > maxChars)
                    {
                        if (cur.Length > 0) { lines.Add(cur); cur = string.Empty; }
                        lines.Add(word.Substring(0, maxChars));
                        word = word.Substring(maxChars);
                    }

                    string candidate = cur.Length == 0 ? word : cur + " " + word;
                    if (candidate.Length <= maxChars) cur = candidate;
                    else { lines.Add(cur); cur = word; }
                }
                lines.Add(cur);
            }
            return lines;
        }

        // Port of MWS ProcessHeaderFooter's tag grammar: expand the value tags (&d date, &t time, &f file,
        // &p page), then route text into left/center/right cells by the &l/&c/&r markers (default = left).
        public static HeaderFooterParts ProcessHeaderFooter(string template, int pageNumber, string documentName)
        {
            if (string.IsNullOrEmpty(template)) return default;

            string result = template
                .Replace("&d", DateTime.Now.ToShortDateString())
                .Replace("&t", DateTime.Now.ToShortTimeString())
                .Replace("&f", documentName ?? string.Empty)
                .Replace("&p", pageNumber.ToString());

            string left = string.Empty, center = string.Empty, right = string.Empty;
            int pos = 0;
            while (pos < result.Length)
            {
                if (result[pos] == '&' && pos + 1 < result.Length)
                {
                    char next = result[pos + 1];
                    int end = result.IndexOf('&', pos + 2);
                    if (end == -1) end = result.Length;
                    string part = result.Substring(pos + 2, end - (pos + 2));
                    if (next == 'l') left += part;
                    else if (next == 'c') center += part;
                    else if (next == 'r') right += part;
                    pos = end;
                }
                else
                {
                    int nextTag = result.IndexOf('&', pos);
                    if (nextTag == -1) nextTag = result.Length;
                    left += result.Substring(pos, nextTag - pos);
                    pos = nextTag;
                }
            }
            return new HeaderFooterParts(left, center, right);
        }

        // The PostScript BaseFont name for the chosen family (v1 lays out as Courier regardless).
        public static string BaseFontName(PdfFont font) => font switch
        {
            PdfFont.Helvetica => "Helvetica",
            PdfFont.Times => "Times-Roman",
            _ => "Courier",
        };
    }
}
