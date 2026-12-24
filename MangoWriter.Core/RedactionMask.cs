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

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MangoWriter
{
    /// <summary>
    /// Turns text into a redaction mask: every visible grapheme becomes a U+2588 (█) block, and line
    /// breaks are preserved. The sizing is by character count (grapheme-safe), not by rendered pixel
    /// width as the old WinForms build did — MW2's editor is plain text and the redaction tests assert
    /// exact character spans. Redaction is destructive: the masked form replaces the original text.
    /// </summary>
    public static class RedactionMask
    {
        /// <summary>The full-block mask character, U+2588 (█).</summary>
        public const char Block = '█';

        /// <summary>
        /// Replaces every grapheme in <paramref name="text"/> with <paramref name="maskChar"/> — one block
        /// per grapheme — while preserving the line breaks (<c>\r\n</c>, <c>\r</c>, or <c>\n</c>) between
        /// physical lines. Empty lines stay empty. A multi-line selection masks each line independently so
        /// the document's line structure survives the redaction.
        /// </summary>
        public static string Mask(string text, char maskChar = Block)
        {
            if (string.IsNullOrEmpty(text)) return text ?? string.Empty;

            var sb = new StringBuilder(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                var (line, sep, next) = ReadPhysicalLine(text, i);
                for (int n = GraphemeCount(line); n > 0; n--)
                    sb.Append(maskChar);
                sb.Append(sep);
                i = next;
            }
            return sb.ToString();
        }

        /// <summary>
        /// Replaces each span of <paramref name="text"/> with its grapheme mask, returning the whole new
        /// document in one pass. Spans are expected sorted ascending and non-overlapping (as
        /// <c>RedactionPresetManager.FindAllHits</c> returns them); any span that overlaps an earlier one,
        /// or falls outside the text, is skipped defensively. This is the "Redact All" apply step: feed its
        /// result to a single document replace so the whole redaction is one undo unit.
        /// </summary>
        public static string ApplyAll(string text, IReadOnlyList<(int index, int length)> spans, char maskChar = Block)
        {
            if (string.IsNullOrEmpty(text) || spans is null || spans.Count == 0)
                return text ?? string.Empty;

            var sb = new StringBuilder(text.Length);
            int cursor = 0;
            foreach (var (index, length) in spans)
            {
                if (index < cursor || index >= text.Length || length <= 0) continue; // skip overlaps / out of range
                int end = Math.Min(index + length, text.Length);
                sb.Append(text, cursor, index - cursor);                        // text before the span, verbatim
                sb.Append(Mask(text.Substring(index, end - index), maskChar));   // the span, masked
                cursor = end;
            }
            sb.Append(text, cursor, text.Length - cursor);                      // remainder, verbatim
            return sb.ToString();
        }

        /// <summary>
        /// Length (in chars) of the grapheme cluster that starts at <paramref name="startIndex"/>, so an
        /// unselected single-character redact never splits a surrogate pair or a combining sequence.
        /// Returns 0 at or past the end of the string.
        /// </summary>
        public static int NextTextElementLength(string text, int startIndex)
        {
            if (string.IsNullOrEmpty(text) || startIndex < 0 || startIndex >= text.Length) return 0;
            var e = StringInfo.GetTextElementEnumerator(text, startIndex);
            return e.MoveNext() ? e.GetTextElement().Length : 0;
        }

        private static int GraphemeCount(string line)
        {
            if (line.Length == 0) return 0;
            int count = 0;
            var e = StringInfo.GetTextElementEnumerator(line);
            while (e.MoveNext()) count++;
            return count;
        }

        // Reads one physical line plus its terminator, returning the line (without terminator), the
        // terminator itself (empty at end of text), and the index just past it.
        private static (string line, string sep, int nextIndex) ReadPhysicalLine(string text, int i)
        {
            int start = i;
            while (i < text.Length && text[i] != '\r' && text[i] != '\n') i++;

            string sep = "";
            if (i < text.Length)
            {
                if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') { sep = "\r\n"; i += 2; }
                else { sep = text[i].ToString(); i += 1; }
            }
            return (text.Substring(start, i - start - sep.Length), sep, i);
        }
    }
}
