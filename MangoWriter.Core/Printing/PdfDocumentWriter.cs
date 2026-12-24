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

// PdfDocumentWriter.cs
// A minimal, self-contained PDF/1.4 writer: rather than pull in a third-party PDF library, it hand-emits
// the object/xref/trailer structure itself. Text is drawn with a Standard-14 non-embedded font
// (Courier by default) under WinAnsi encoding, so no font file ships - the honest trade-off is that only
// WinAnsi-representable characters render (CJK/emoji would require an embedded font, deferred). Fed by
// DocumentPaginator so Export (4b-2) and, later, Print (4d) share one layout path.

using System.Globalization;
using System.Text;

namespace MangoWriter.Printing
{
    public static class PdfDocumentWriter
    {
        // Build the complete PDF document bytes for the already-paginated lines.
        public static byte[] Write(List<List<string>> pages, PageLayout layout, string documentName)
        {
            if (pages == null) throw new ArgumentNullException(nameof(pages));
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            if (pages.Count == 0) pages.Add(new List<string>());
            documentName ??= string.Empty;

            int pageCount = pages.Count;
            int totalObjects = 3 + pageCount * 2; // 1 Catalog, 2 Pages, 3 Font, then (Page, Contents) pairs
            var offsets = new long[totalObjects + 1]; // 1-indexed; [0] is the free object

            using var ms = new MemoryStream();
            void Ascii(string s) { byte[] b = Encoding.ASCII.GetBytes(s); ms.Write(b, 0, b.Length); }

            // Header: a classic "%PDF-1.4" plus a binary-marker comment so tools treat the file as binary.
            Ascii("%PDF-1.4\n");
            ms.WriteByte((byte)'%'); ms.Write(new byte[] { 0xE2, 0xE3, 0xCF, 0xD3 }, 0, 4); ms.WriteByte((byte)'\n');

            // Object 1: Catalog.
            offsets[1] = ms.Position;
            Ascii("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

            // Object 2: the Pages tree.
            var kids = new StringBuilder();
            for (int i = 0; i < pageCount; i++) kids.Append(4 + i * 2).Append(" 0 R ");
            offsets[2] = ms.Position;
            Ascii($"2 0 obj\n<< /Type /Pages /Kids [ {kids.ToString().Trim()} ] /Count {pageCount} >>\nendobj\n");

            // Object 3: the shared Standard-14 font (non-embedded, WinAnsi).
            offsets[3] = ms.Position;
            Ascii($"3 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /{DocumentPaginator.BaseFontName(layout.Font)} /Encoding /WinAnsiEncoding >>\nendobj\n");

            // Page + Contents object pairs.
            for (int i = 0; i < pageCount; i++)
            {
                int pageObj = 4 + i * 2;
                int contentObj = pageObj + 1;

                string content = BuildPageContent(pages[i], i + 1, layout, documentName);
                byte[] contentBytes = Encoding.ASCII.GetBytes(content);

                offsets[pageObj] = ms.Position;
                Ascii($"{pageObj} 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Num(layout.PageWidth)} {Num(layout.PageHeight)}] " +
                      $"/Resources << /Font << /F1 3 0 R >> >> /Contents {contentObj} 0 R >>\nendobj\n");

                offsets[contentObj] = ms.Position;
                Ascii($"{contentObj} 0 obj\n<< /Length {contentBytes.Length} >>\nstream\n");
                ms.Write(contentBytes, 0, contentBytes.Length);
                Ascii("\nendstream\nendobj\n");
            }

            // Cross-reference table + trailer.
            long xrefOffset = ms.Position;
            int size = totalObjects + 1;
            Ascii("xref\n");
            Ascii($"0 {size}\n");
            Ascii("0000000000 65535 f \n");
            for (int i = 1; i <= totalObjects; i++)
                Ascii($"{offsets[i].ToString("D10", CultureInfo.InvariantCulture)} 00000 n \n");
            Ascii($"trailer\n<< /Size {size} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n");

            return ms.ToArray();
        }

        // Emit one page's content stream: the body lines, then the optional header and footer bands.
        private static string BuildPageContent(List<string> lines, int pageNumber, PageLayout layout, string documentName)
        {
            var c = new StringBuilder();

            double x = layout.MarginLeft;
            double yTop = layout.TextAreaTop - layout.FontSize; // first baseline, one line below the top
            c.Append("BT\n");
            c.Append($"/F1 {Num(layout.FontSize)} Tf\n");
            c.Append($"{Num(layout.LineHeight)} TL\n");
            c.Append($"{Num(x)} {Num(yTop)} Td\n");
            for (int i = 0; i < lines.Count; i++)
            {
                if (i > 0) c.Append("T* ");
                c.Append(Literal(lines[i])).Append(" Tj\n");
            }
            c.Append("ET\n");

            if (layout.Header.Length > 0)
            {
                var h = DocumentPaginator.ProcessHeaderFooter(layout.Header, pageNumber, documentName);
                double baseline = (layout.PageHeight - layout.MarginTop) - PageLayout.HeaderFooterFontSize;
                AppendBand(c, h, baseline, layout);
            }
            if (layout.Footer.Length > 0)
            {
                var f = DocumentPaginator.ProcessHeaderFooter(layout.Footer, pageNumber, documentName);
                double baseline = layout.MarginBottom + PageLayout.HeaderFooterPadding;
                AppendBand(c, f, baseline, layout);
            }

            return c.ToString();
        }

        // Draw a header/footer's three alignment cells at the small header/footer font size.
        private static void AppendBand(StringBuilder c, HeaderFooterParts p, double baseline, PageLayout layout)
        {
            double charWidth = PageLayout.HeaderFooterFontSize * 0.6; // Courier monospace advance
            if (p.Left.Length > 0)
                EmitText(c, layout.MarginLeft, baseline, p.Left);
            if (p.Center.Length > 0)
            {
                double w = p.Center.Length * charWidth;
                EmitText(c, layout.MarginLeft + (layout.UsableWidth - w) / 2, baseline, p.Center);
            }
            if (p.Right.Length > 0)
            {
                double w = p.Right.Length * charWidth;
                EmitText(c, layout.PageWidth - layout.MarginRight - w, baseline, p.Right);
            }
        }

        private static void EmitText(StringBuilder c, double x, double y, string text)
        {
            c.Append("BT\n");
            c.Append($"/F1 {Num(PageLayout.HeaderFooterFontSize)} Tf\n");
            c.Append($"{Num(x)} {Num(y)} Td\n");
            c.Append(Literal(text)).Append(" Tj\n");
            c.Append("ET\n");
        }

        private static string Num(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        // The WinAnsi high glyphs (bytes 0x80-0x9F) live at these Unicode code points; everything else in
        // 0x00-0x7F and 0xA0-0xFF maps to its own byte (ASCII / Latin-1 overlap WinAnsi there).
        private static readonly Dictionary<char, byte> WinAnsiHigh = new()
        {
            ['€'] = 0x80, ['‚'] = 0x82, ['ƒ'] = 0x83, ['„'] = 0x84,
            ['…'] = 0x85, ['†'] = 0x86, ['‡'] = 0x87, ['ˆ'] = 0x88,
            ['‰'] = 0x89, ['Š'] = 0x8A, ['‹'] = 0x8B, ['Œ'] = 0x8C,
            ['Ž'] = 0x8E, ['‘'] = 0x91, ['’'] = 0x92, ['“'] = 0x93,
            ['”'] = 0x94, ['•'] = 0x95, ['–'] = 0x96, ['—'] = 0x97,
            ['˜'] = 0x98, ['™'] = 0x99, ['š'] = 0x9A, ['›'] = 0x9B,
            ['œ'] = 0x9C, ['ž'] = 0x9E, ['Ÿ'] = 0x9F,
        };

        // Map a char to its WinAnsi byte, or -1 when WinAnsi has no glyph for it.
        private static int WinAnsiByte(char c)
        {
            if (c <= 0x7F) return c;
            if (c >= 0xA0 && c <= 0xFF) return c;
            return WinAnsiHigh.TryGetValue(c, out byte b) ? b : -1;
        }

        // Encode a string as a PDF literal string: "(...)", WinAnsi bytes, parens/backslash escaped, and
        // non-printing or high bytes written as 3-digit octal. Unrepresentable characters become '?'.
        internal static string Literal(string s)
        {
            var sb = new StringBuilder();
            sb.Append('(');
            foreach (char ch in s ?? string.Empty)
            {
                int b = WinAnsiByte(ch);
                if (b < 0) b = (byte)'?';
                if (b == '(') sb.Append("\\(");
                else if (b == ')') sb.Append("\\)");
                else if (b == '\\') sb.Append("\\\\");
                else if (b >= 32 && b <= 126) sb.Append((char)b);
                else sb.Append('\\').Append(Convert.ToString(b, 8).PadLeft(3, '0'));
            }
            sb.Append(')');
            return sb.ToString();
        }
    }
}
