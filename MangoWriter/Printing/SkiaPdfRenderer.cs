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

// SkiaPdfRenderer.cs
// The 4d print/preview renderer. SkiaSharp already ships with the app (Avalonia.Skia), so this adds no
// new DLL. Unlike the zero-dep Core PdfDocumentWriter (Courier/WinAnsi only), Skia measures real glyph
// advances, so this wraps text by actual width (proportional fonts work) and draws Unicode directly -
// no WinAnsi '?' fallback. The same page layout + draw routine feed the on-screen Print Preview (4d-3),
// so preview and print never drift. Margins, header/footer, and the tag grammar come from PageLayout /
// DocumentProcessing the same way PDF export already does.

using System;
using System.Collections.Generic;
using System.IO;
using MangoWriter.Printing; // Core PageLayout + DocumentPaginator
using SkiaSharp;

namespace MangoWriter.Rendering
{
    internal static class SkiaPdfRenderer
    {
        // One laid-out page: its already-wrapped visual lines.
        internal sealed class RenderDocument
        {
            public List<List<string>> Pages { get; } = new();
            public required PageLayout Layout { get; init; }
            public required string DocumentName { get; init; }
            public int PageCount => Pages.Count;
        }

        // Resolve the PageLayout font family to an SKTypeface (falls back to the platform default).
        private static SKTypeface ResolveTypeface(PageLayout layout)
        {
            string family = DocumentPaginator.BaseFontName(layout.Font) switch
            {
                "Helvetica" => "Arial",
                "Times-Roman" => "Times New Roman",
                _ => "Courier New",
            };
            return SKTypeface.FromFamilyName(family) ?? SKTypeface.Default;
        }

        // Width-based word wrap + pagination using real font metrics. Reused by both the PDF writer and
        // the in-app preview so the two stay identical.
        internal static RenderDocument Layout(string content, PageLayout layout, string documentName)
        {
            var doc = new RenderDocument { Layout = layout, DocumentName = documentName ?? string.Empty };

            using var typeface = ResolveTypeface(layout);
            using var font = new SKFont(typeface, (float)layout.FontSize);

            var visualLines = WrapByWidth(content ?? string.Empty, font, (float)layout.UsableWidth);

            int linesPerPage = LinesPerPage(layout, font);
            for (int i = 0; i < visualLines.Count; i += linesPerPage)
                doc.Pages.Add(visualLines.GetRange(i, Math.Min(linesPerPage, visualLines.Count - i)));

            if (doc.Pages.Count == 0) doc.Pages.Add(new List<string>());
            return doc;
        }

        // Render the whole document to a PDF byte array.
        internal static byte[] RenderPdf(string content, PageLayout layout, string documentName)
        {
            var render = Layout(content, layout, documentName);

            using var ms = new MemoryStream();
            using (var pdf = SKDocument.CreatePdf(ms))
            {
                using var typeface = ResolveTypeface(layout);
                using var bodyFont = new SKFont(typeface, (float)layout.FontSize);
                using var hfFont = new SKFont(typeface, (float)PageLayout.HeaderFooterFontSize);
                using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };

                for (int p = 0; p < render.Pages.Count; p++)
                {
                    var canvas = pdf.BeginPage((float)layout.PageWidth, (float)layout.PageHeight);
                    DrawPage(canvas, render.Pages[p], p + 1, layout, bodyFont, hfFont, paint, render.DocumentName);
                    pdf.EndPage();
                }
                pdf.Close();
            }
            return ms.ToArray();
        }

        // Rasterize one page (0-based index) to a PNG at the given pixels-per-point, on a white sheet.
        // The in-app Print Preview shows these, drawn through the very same DrawPage path the PDF uses,
        // so what you preview is what prints.
        internal static byte[] RenderPagePng(RenderDocument render, int pageIndex, float pixelsPerPoint)
        {
            var layout = render.Layout;
            var info = new SKImageInfo(
                Math.Max(1, (int)Math.Round(layout.PageWidth * pixelsPerPoint)),
                Math.Max(1, (int)Math.Round(layout.PageHeight * pixelsPerPoint)));

            using var surface = SKSurface.Create(info);
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.White);
            canvas.Scale(pixelsPerPoint);

            using var typeface = ResolveTypeface(layout);
            using var bodyFont = new SKFont(typeface, (float)layout.FontSize);
            using var hfFont = new SKFont(typeface, (float)PageLayout.HeaderFooterFontSize);
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };

            DrawPage(canvas, render.Pages[pageIndex], pageIndex + 1, layout, bodyFont, hfFont, paint, render.DocumentName);

            using var image = surface.Snapshot();
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }

        // Draw a single page (1-based pageNumber). Skia PDF pages use top-left origin, y increasing down.
        // Public to the app so the Print Preview (4d-3) can draw the same page onto an on-screen surface.
        internal static void DrawPage(SKCanvas canvas, List<string> lines, int pageNumber, PageLayout layout,
            SKFont bodyFont, SKFont hfFont, SKPaint paint, string documentName)
        {
            double left = layout.MarginLeft;
            double right = layout.PageWidth - layout.MarginRight;
            double usableWidth = right - left;

            double topMargin = layout.MarginTop;
            double bottomEdge = layout.PageHeight - layout.MarginBottom;

            float hfLineHeight = hfFont.Spacing;
            bool hasHeader = layout.Header.Length > 0;
            bool hasFooter = layout.Footer.Length > 0;

            // Header band (above the body).
            if (hasHeader)
            {
                var parts = DocumentPaginator.ProcessHeaderFooter(layout.Header, pageNumber, documentName);
                float baseline = (float)topMargin - hfFont.Metrics.Ascent; // Ascent is negative
                DrawBand(canvas, parts, baseline, left, right, usableWidth, hfFont, paint);
            }

            // Footer band (below the body).
            if (hasFooter)
            {
                var parts = DocumentPaginator.ProcessHeaderFooter(layout.Footer, pageNumber, documentName);
                float baseline = (float)bottomEdge - hfFont.Metrics.Descent;
                DrawBand(canvas, parts, baseline, left, right, usableWidth, hfFont, paint);
            }

            // Body text.
            double bodyTop = topMargin + (hasHeader ? hfLineHeight + PageLayout.HeaderFooterPadding : 0);
            float lineHeight = bodyFont.Spacing;
            float y = (float)bodyTop - bodyFont.Metrics.Ascent; // first baseline

            foreach (string line in lines)
            {
                if (line.Length > 0)
                    canvas.DrawText(line, (float)left, y, bodyFont, paint);
                y += lineHeight;
            }
        }

        // Draw the three alignment cells of a header/footer on one baseline.
        private static void DrawBand(SKCanvas canvas, HeaderFooterParts parts, float baseline,
            double left, double right, double usableWidth, SKFont font, SKPaint paint)
        {
            if (parts.Left.Length > 0)
                canvas.DrawText(parts.Left, (float)left, baseline, font, paint);
            if (parts.Center.Length > 0)
            {
                float w = font.MeasureText(parts.Center);
                canvas.DrawText(parts.Center, (float)(left + (usableWidth - w) / 2), baseline, font, paint);
            }
            if (parts.Right.Length > 0)
            {
                float w = font.MeasureText(parts.Right);
                canvas.DrawText(parts.Right, (float)(right - w), baseline, font, paint);
            }
        }

        // Body lines that fit between the header and footer bands (at least one).
        private static int LinesPerPage(PageLayout layout, SKFont font)
        {
            double topMargin = layout.MarginTop;
            double bottomEdge = layout.PageHeight - layout.MarginBottom;

            double bodyTop = topMargin +
                (layout.Header.Length > 0 ? font.Spacing + PageLayout.HeaderFooterPadding : 0);
            double bodyBottom = bottomEdge -
                (layout.Footer.Length > 0 ? font.Spacing + PageLayout.HeaderFooterPadding : 0);

            double usableHeight = bodyBottom - bodyTop;
            return Math.Max(1, (int)(usableHeight / font.Spacing));
        }

        // Greedy word wrap by measured width. Paragraphs split on newlines (CRLF/CR normalized); tabs
        // expand to four spaces; a word wider than the line is hard-broken.
        private static List<string> WrapByWidth(string content, SKFont font, float maxWidth)
        {
            string normalized = content.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ");
            var lines = new List<string>();

            foreach (string paragraph in normalized.Split('\n'))
            {
                if (paragraph.Length == 0) { lines.Add(string.Empty); continue; }

                string cur = string.Empty;
                foreach (string rawWord in paragraph.Split(' '))
                {
                    string word = rawWord;

                    // Hard-break a single word too wide to ever fit on one line.
                    while (font.MeasureText(word) > maxWidth && word.Length > 1)
                    {
                        if (cur.Length > 0) { lines.Add(cur); cur = string.Empty; }
                        int fit = FitChars(font, word, maxWidth);
                        lines.Add(word.Substring(0, fit));
                        word = word.Substring(fit);
                    }

                    string candidate = cur.Length == 0 ? word : cur + " " + word;
                    if (font.MeasureText(candidate) <= maxWidth) cur = candidate;
                    else { lines.Add(cur); cur = word; }
                }
                lines.Add(cur);
            }
            return lines;
        }

        // Largest prefix length (>=1) of s that fits within maxWidth.
        private static int FitChars(SKFont font, string s, float maxWidth)
        {
            int n = 1;
            while (n < s.Length && font.MeasureText(s.Substring(0, n + 1)) <= maxWidth) n++;
            return n;
        }
    }
}
