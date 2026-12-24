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

// TextSearchLinewise.cs
// Shared line-by-line literal/regex search helpers (forward/back + wrap + whole-word)
// NOTE: These helpers are intentionally UI/preset-agnostic.
// Throwing behavior: invalid patterns (ArgumentException) and timeouts (RegexMatchTimeoutException)
// are allowed to bubble to the caller for UI handling.

using System.Globalization;
using System.Text.RegularExpressions;

namespace MangoWriter.Search
{
    public enum SearchMode
    {
        Down,           // caret → EOF, no wrap
        Up,             // caret → BOF, no wrap
        WholeDocument,  // VS-style forward: caret → EOF, then wrap BOF → originalStart (exclusive)
        WholeDocumentUp // mirror of WholeDocument, backward: caret → BOF, then wrap EOF → originalStart (inclusive)
    }

    public class TextSearchLinewise
    {
        private bool _hasWrapped;

        public void ClearState() => _hasWrapped = false;

        // ---------- CORE (new) ----------
        // Generic search engine: caller supplies how to enumerate matches on a line
        // and a predicate to accept a global (index,len) pair.
        public bool TryFindNext_Linewise(
            string text,
            IEnumerable<(int start, string text)> lines,
            SearchMode mode,
            int start,
            int originalStart,
            Func<string, int, IEnumerable<(int localIndex, int length)>> getMatchesOnLine,
            Func<int, int, bool> acceptGlobal,
            out int index,
            out int length)
        {
            index = -1;
            length = 0;

            int docLen = text?.Length ?? 0;
            if (originalStart < 0) originalStart = 0;
            if (originalStart > docLen) originalStart = docLen;
            if (start < 0) start = 0;
            if (start > docLen) start = docLen;

            switch (mode)
            {
                case SearchMode.Down:
                    {
                        foreach (var (lineStart, line) in lines)
                        {
                            int lineLen = line.Length;
                            if (lineStart + lineLen <= start) continue;

                            int localStart = ClampStart(start, lineStart, lineLen);
                            foreach (var (li, ll) in getMatchesOnLine(line, localStart))
                            {
                                int globalIdx = lineStart + li;
                                if (globalIdx >= start && acceptGlobal(globalIdx, ll))
                                {
                                    index = globalIdx;
                                    length = ll;
                                    return true;
                                }
                            }
                        }
                        return false;
                    }

                case SearchMode.Up:
                    {
                        var list = lines is IList<(int start, string text)> il
                            ? il
                            : new List<(int start, string text)>(lines);

                        for (int i = list.Count - 1; i >= 0; i--)
                        {
                            var (lineStart, line) = list[i];
                            if (lineStart >= start) continue;

                            int lineLen = line.Length;
                            int cutoff = Math.Min(lineLen, Math.Max(0, start - lineStart));
                            if (cutoff <= 0) continue;

                            int bestLocal = -1, bestLen = 0;
                            foreach (var (li, ll) in getMatchesOnLine(line, 0))
                            {
                                if (li >= cutoff) break; // beyond backward window
                                int globalIdx = lineStart + li;
                                if (acceptGlobal(globalIdx, ll))
                                {
                                    bestLocal = li;
                                    bestLen = ll; // keep last (rightmost) within cutoff
                                }
                            }

                            if (bestLocal != -1)
                            {
                                index = lineStart + bestLocal;
                                length = bestLen;
                                return true;
                            }
                        }
                        return false;
                    }

                case SearchMode.WholeDocument:
                    {
                        // Session-wrapped behavior is kept via _hasWrapped.
                        if (!_hasWrapped)
                        {
                            // Pass 1: [start .. EOF)
                            foreach (var (lineStart, line) in lines)
                            {
                                int lineLen = line.Length;
                                if (lineStart + lineLen <= start) continue;

                                int localStart = ClampStart(start, lineStart, lineLen);
                                foreach (var (li, ll) in getMatchesOnLine(line, localStart))
                                {
                                    int globalIdx = lineStart + li;
                                    if (globalIdx >= start && acceptGlobal(globalIdx, ll))
                                    {
                                        index = globalIdx;
                                        length = ll;
                                        return true;
                                    }
                                }
                            }

                            // Pass 2: wrap [0 .. originalStart)
                            _hasWrapped = true;
                            foreach (var (lineStart, line) in lines)
                            {
                                if (lineStart >= originalStart) break;

                                foreach (var (li, ll) in getMatchesOnLine(line, 0))
                                {
                                    int globalIdx = lineStart + li;
                                    if (globalIdx >= originalStart) break;
                                    if (acceptGlobal(globalIdx, ll))
                                    {
                                        index = globalIdx;
                                        length = ll;
                                        return true;
                                    }
                                }
                            }

                            return false;
                        }
                        else
                        {
                            // Already wrapped: restrict to [start .. originalStart)
                            foreach (var (lineStart, line) in lines)
                            {
                                int lineLen = line.Length;
                                if (lineStart + lineLen <= start) continue;
                                if (lineStart >= originalStart) break;

                                int localStart = ClampStart(start, lineStart, lineLen);
                                foreach (var (li, ll) in getMatchesOnLine(line, localStart))
                                {
                                    int globalIdx = lineStart + li;
                                    if (globalIdx >= originalStart) break;
                                    if (acceptGlobal(globalIdx, ll))
                                    {
                                        index = globalIdx;
                                        length = ll;
                                        return true;
                                    }
                                }
                            }

                            return false;
                        }
                    }

                case SearchMode.WholeDocumentUp:
                    {
                        // Backward mirror of WholeDocument. Over repeated calls it walks matches below the
                        // caret downward to BOF, then wraps to EOF and walks down to the origin — the exact
                        // reverse of the forward cycle — then reports "reached the starting point".
                        var list = lines is IList<(int start, string text)> ilu
                            ? ilu
                            : new List<(int start, string text)>(lines);

                        if (!_hasWrapped)
                        {
                            // Pass 1: [0 .. start) — nearest match strictly before the caret (largest index).
                            for (int i = list.Count - 1; i >= 0; i--)
                            {
                                var (lineStart, line) = list[i];
                                if (lineStart >= start) continue;
                                int lineLen = line.Length;
                                int cutoff = Math.Min(lineLen, Math.Max(0, start - lineStart));
                                if (cutoff <= 0) continue;

                                int bestLocal = -1, bestLen = 0;
                                foreach (var (li, ll) in getMatchesOnLine(line, 0))
                                {
                                    if (li >= cutoff) break; // beyond the backward window on this line
                                    int globalIdx = lineStart + li;
                                    if (acceptGlobal(globalIdx, ll)) { bestLocal = li; bestLen = ll; } // keep rightmost
                                }
                                if (bestLocal != -1) { index = lineStart + bestLocal; length = bestLen; return true; }
                            }

                            // Pass 2: wrap to EOF and walk down to the origin — [originalStart .. EOF), largest first.
                            _hasWrapped = true;
                            for (int i = list.Count - 1; i >= 0; i--)
                            {
                                var (lineStart, line) = list[i];
                                int lineLen = line.Length;
                                if (lineStart + lineLen <= originalStart) break; // this and all earlier lines are below the origin

                                int bestLocal = -1, bestLen = 0;
                                foreach (var (li, ll) in getMatchesOnLine(line, 0))
                                {
                                    int globalIdx = lineStart + li;
                                    if (globalIdx < originalStart) continue; // below the origin
                                    if (acceptGlobal(globalIdx, ll)) { bestLocal = li; bestLen = ll; } // keep rightmost
                                }
                                if (bestLocal != -1) { index = lineStart + bestLocal; length = bestLen; return true; }
                            }

                            return false;
                        }
                        else
                        {
                            // Already wrapped: restrict to [originalStart .. start), largest first, walking down to the origin.
                            for (int i = list.Count - 1; i >= 0; i--)
                            {
                                var (lineStart, line) = list[i];
                                if (lineStart >= start) continue;
                                int lineLen = line.Length;
                                if (lineStart + lineLen <= originalStart) break;
                                int cutoff = Math.Min(lineLen, Math.Max(0, start - lineStart));
                                if (cutoff <= 0) continue;

                                int bestLocal = -1, bestLen = 0;
                                foreach (var (li, ll) in getMatchesOnLine(line, 0))
                                {
                                    if (li >= cutoff) break;
                                    int globalIdx = lineStart + li;
                                    if (globalIdx < originalStart) continue;
                                    if (acceptGlobal(globalIdx, ll)) { bestLocal = li; bestLen = ll; }
                                }
                                if (bestLocal != -1) { index = lineStart + bestLocal; length = bestLen; return true; }
                            }

                            return false;
                        }
                    }

                default:
                    return false;
            }
        }

        /// <summary>
        /// Literal/regex wrapper (unchanged behavior), now implemented via the generic core.
        /// </summary>
        public bool TryFindNextLiteralOrRegex_Linewise(
            string text,
            IEnumerable<(int start, string text)> lines,
            string query,
            bool isRegex,
            bool wholeWord,
            bool matchCase,
            SearchMode mode,
            int start,
            int originalStart,
            out int index,
            out int length,
            int timeoutMs = 100)
        {
            index = -1;
            length = 0;
            if (string.IsNullOrEmpty(query)) return false;

            int docLen = text?.Length ?? 0;
            if (originalStart < 0) originalStart = 0;
            if (originalStart > docLen) originalStart = docLen;
            if (start < 0) start = 0;
            if (start > docLen) start = docLen;

            var opts = RegexOptions.CultureInvariant | (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase);
            string pattern = BuildPattern(query, isRegex, wholeWord);
            var rx = new Regex(pattern, opts, TimeSpan.FromMilliseconds(timeoutMs));

            // Per-line enumerator for regex matches
            IEnumerable<(int localIndex, int length)> RegexOnLine(string line, int seed)
            {
                var m = rx.Match(line, Math.Max(0, seed));
                while (m.Success)
                {
                    yield return (m.Index, m.Length);
                    m = m.NextMatch();
                }
            }

            // Global acceptance (preserve whole-word parity)
            bool Accept(int globalIdx, int len)
                => !wholeWord || IsWholeWordMatch(text, globalIdx, len);

            return TryFindNext_Linewise(
                text: text,
                lines: lines,
                mode: mode,
                start: start,
                originalStart: originalStart,
                getMatchesOnLine: RegexOnLine,
                acceptGlobal: Accept,
                out index,
                out length);
        }

        // ---------- existing helpers (unchanged) ----------

        public static IEnumerable<(int start, string text)> EnumeratePhysicalLines(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                yield return (0, string.Empty);
                yield break;
            }

            int i = 0;
            int lineStart = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '\r' || c == '\n')
                {
                    int lineLen = i - lineStart;
                    yield return (lineStart, lineLen > 0 ? text.Substring(lineStart, lineLen) : string.Empty);

                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    i++;
                    lineStart = i;
                }
                else
                {
                    i++;
                }
            }

            if (lineStart <= text.Length)
            {
                int lineLen = text.Length - lineStart;
                yield return (lineStart, lineLen > 0 ? text.Substring(lineStart, lineLen) : string.Empty);
            }
        }

        // (The WinForms EnumeratePhysicalLines(RichTextBox) overload stayed in the app; the
        // string overload above is the real, portable implementation.)

        public static List<(int index, int length)> CollectAllLiteralOrRegex_Linewise(
            string text,
            IEnumerable<(int start, string text)> lines,
            string query,
            bool isRegex,
            bool wholeWord,
            bool matchCase,
            int timeoutMs = 100)
        {
            var results = new List<(int index, int length)>();
            if (string.IsNullOrEmpty(query))
                return results;

            var opts = RegexOptions.CultureInvariant | (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase);
            string pattern = BuildPattern(query, isRegex, wholeWord);

            var rx = new Regex(pattern, opts, TimeSpan.FromMilliseconds(timeoutMs));

            foreach (var (lineStart, line) in lines)
            {
                foreach (Match m in rx.Matches(line))
                {
                    if (!m.Success) continue;
                    int global = lineStart + m.Index;
                    if (!wholeWord || IsWholeWordMatch(text, global, m.Length))
                        results.Add((global, m.Length));
                }
            }

            results.Sort((a, b) => a.index.CompareTo(b.index));
            return results;
        }

        public static bool IsWholeWordMatch(string text, int index, int length)
        {
            if (text is null || index < 0 || length <= 0 || index + length > text.Length)
                return false;

            static bool IsWordChar(char c)
            {
                if (char.IsLetterOrDigit(c)) return true;
                if (c == '_') return true;
                return char.GetUnicodeCategory(c) == UnicodeCategory.ConnectorPunctuation;
            }

            bool leftOk = (index == 0) || !IsWordChar(text[index - 1]);
            int rightPos = index + length;
            bool rightOk = (rightPos >= text.Length) || !IsWordChar(text[rightPos]);

            return leftOk && rightOk;
        }

        private static int ClampStart(int absStart, int lineStart, int lineLen)
            => Math.Max(0, Math.Min(absStart - lineStart, lineLen));

        private static string BuildPattern(string query, bool isRegex, bool wholeWord)
        {
            string core = isRegex ? query : Regex.Escape(query);
            if (wholeWord) core = $@"(?<!\w){core}(?!\w)";
            return core;
        }
    }

}
