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

// Phase 1 Core contract tests. Drives MangoWriter.Core directly (in-process) — no CLI, no UI. Proves
// the crypto closure (CryptoWrapper + CryptoEngine + the vendored Argon2) lifted out of the WinForms
// app still encrypts and decrypts cross-platform. Zero external dependencies, like the rest of Core.

using System.Security.Cryptography;
using System.Text;
using MangoWriter;
using MangoWriter.Printing;
using MangoWriter.Search;

namespace MangoWriter.CoreTests
{
    internal static class Program
    {
        private static int _passed, _failed;

        private static int Main()
        {
            Console.WriteLine("MangoWriter.Core tests");
            try
            {
                CryptoRoundTrip();
                WrongPasswordFails();
                EmptyTextRejected();
                LineSearch();
                LineSearchWholeWord();
                LineSearchDirections();
                LineSearchWholeDocumentWrap();
                LineSearchWholeDocumentWrapUp();
                LineSearchRegexLineAnchoring();
                ReplaceAllCollector();
                ReplaceAllSplice();
                RedactionSsn();
                RedactionPhone();
                RedactionEmail();
                RedactionUrl();
                RedactionDateTime();
                RedactionAddress();
                RedactionLiteral();
                RedactionPriorityAndConfusion();
                RedactionNamesDormantWithoutSurnames();
                RedactionSurnameSpans();
                RedactionLivingTrustNames();
                RedactionPresetCombinations();
                RedactionOverlappingPresets();
                RedactionMasterSwitch();
                RedactionMaskApply();
                ExportPlainTextFile();
                ExportEncryptedZipStructure();
                PdfPaginationAndWrap();
                PdfHeaderFooterTags();
                ExportPdfStructureAndEncoding();
                DocumentModel();
                ImportPlainText();
                EncryptedDocumentRoundTrip();
                KeyfileRoundTrip();
                KeyfilePersistsThroughDecrypt();
                KeyfilePersistsThroughRederive();
                CredentialDirty();
                CommandLineParsing();
                SecureClipboardSidecar();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("FATAL: " + ex);
                _failed++;
            }

            Console.WriteLine($"\n{_passed} passed, {_failed} failed");
            return _failed == 0 ? 0 : 1;
        }

        // Encrypt a document in one session and read it back: the fast path (session id matches) must
        // return the exact plaintext, and the ciphertext must not be the plaintext in the clear.
        private static void CryptoRoundTrip()
        {
            const string sample = "The quick brown fox — with a unicode em dash and a tab\tand CRLF\r\nlines.";

            CryptoWrapper.Password = Encoding.UTF8.GetBytes("correct horse battery staple");
            CryptoWrapper.DoUpdateFinalKey();

            byte[] blob = CryptoWrapper.Encrypt(sample);
            string back = CryptoWrapper.Decrypt(blob, out _);

            Check("round-trip restores the exact plaintext", back == sample);
            Check("ciphertext is not the plaintext in the clear",
                  !blob.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(sample)));

            // keep the blob for the wrong-password test
            _lastBlob = blob;
        }

        private static byte[] _lastBlob = Array.Empty<byte>();

        // A different password in a fresh session must not recover the earlier document: the session id
        // no longer matches, so decrypt re-derives the key and authentication fails.
        private static void WrongPasswordFails()
        {
            CryptoWrapper.Password = Encoding.UTF8.GetBytes("an entirely different password");
            CryptoWrapper.DoUpdateFinalKey();

            bool denied;
            try
            {
                string? p = CryptoWrapper.Decrypt(_lastBlob, out _);
                denied = p != "The quick brown fox — with a unicode em dash and a tab\tand CRLF\r\nlines.";
            }
            catch
            {
                denied = true;
            }

            Check("wrong password cannot recover the document", denied);
        }

        // The engine refuses to encrypt empty input.
        private static void EmptyTextRejected()
        {
            CryptoWrapper.Password = Encoding.UTF8.GetBytes("whatever");
            CryptoWrapper.DoUpdateFinalKey();

            bool rejected;
            try
            {
                CryptoWrapper.Encrypt(string.Empty);
                rejected = false;
            }
            catch (ArgumentException)
            {
                rejected = true;
            }

            Check("empty text is rejected", rejected);
        }

        // The line-wise Find/Replace engine, lifted intact: case-insensitive matches the first hit,
        // case-sensitive skips to the capitalized one on the next line.
        private static void LineSearch()
        {
            var engine = new TextSearchLinewise();
            string text = "the quick brown fox\njumps over Brown dogs";
            var lines = new List<(int start, string text)>(TextSearchLinewise.EnumeratePhysicalLines(text));

            bool ci = engine.TryFindNextLiteralOrRegex_Linewise(
                text, lines, "brown", isRegex: false, wholeWord: false, matchCase: false,
                SearchMode.Down, start: 0, originalStart: 0, out int ciIdx, out int ciLen);
            Check("case-insensitive search finds the first match",
                  ci && ciIdx == text.IndexOf("brown", StringComparison.Ordinal) && ciLen == 5);

            engine.ClearState();
            bool cs = engine.TryFindNextLiteralOrRegex_Linewise(
                text, lines, "Brown", isRegex: false, wholeWord: false, matchCase: true,
                SearchMode.Down, start: 0, originalStart: 0, out int csIdx, out _);
            Check("case-sensitive search skips to the capitalized match",
                  cs && csIdx == text.IndexOf("Brown", StringComparison.Ordinal));
        }

        // Whole-word honors boundaries (lookaround + the connector-punctuation-aware recheck): "brown"
        // matches as a standalone word, but "row" never matches inside "brown"/"Brown".
        private static void LineSearchWholeWord()
        {
            var engine = new TextSearchLinewise();
            string text = "the quick brown fox\njumps over Brown dogs";
            var lines = new List<(int start, string text)>(TextSearchLinewise.EnumeratePhysicalLines(text));

            bool word = engine.TryFindNextLiteralOrRegex_Linewise(
                text, lines, "brown", isRegex: false, wholeWord: true, matchCase: false,
                SearchMode.Down, start: 0, originalStart: 0, out int wIdx, out int wLen);
            Check("whole-word finds the standalone word",
                  word && wIdx == text.IndexOf("brown", StringComparison.Ordinal) && wLen == 5);

            engine.ClearState();
            bool sub = engine.TryFindNextLiteralOrRegex_Linewise(
                text, lines, "row", isRegex: false, wholeWord: true, matchCase: false,
                SearchMode.Down, start: 0, originalStart: 0, out _, out _);
            Check("whole-word rejects a substring inside a larger word", !sub);
        }

        // Down (no wrap) finds the first match at/after the caret; Up (no wrap) finds the rightmost
        // match strictly before the caret.
        private static void LineSearchDirections()
        {
            var engine = new TextSearchLinewise();
            string text = "X.X.X"; // 'X' at 0, 2, 4
            var lines = new List<(int start, string text)>(TextSearchLinewise.EnumeratePhysicalLines(text));

            bool down = engine.TryFindNextLiteralOrRegex_Linewise(
                text, lines, "X", isRegex: false, wholeWord: false, matchCase: false,
                SearchMode.Down, start: 0, originalStart: 0, out int dIdx, out _);
            Check("Down finds the first match at/after the caret", down && dIdx == 0);

            engine.ClearState();
            bool up = engine.TryFindNextLiteralOrRegex_Linewise(
                text, lines, "X", isRegex: false, wholeWord: false, matchCase: false,
                SearchMode.Up, start: text.Length, originalStart: text.Length, out int uIdx, out _);
            Check("Up finds the rightmost match before the caret", up && uIdx == 4);
        }

        // Full Document is VS-style: from the caret to EOF, then wraps to [0 .. origin), then reports
        // "reached the starting point" (no infinite loop). Origin stays fixed across the session.
        private static void LineSearchWholeDocumentWrap()
        {
            var engine = new TextSearchLinewise();
            string text = "cat dog cat"; // "cat" at 0 and 8
            var lines = new List<(int start, string text)>(TextSearchLinewise.EnumeratePhysicalLines(text));
            const int origin = 4; // caret sitting on "dog"

            bool a = engine.TryFindNextLiteralOrRegex_Linewise(
                text, lines, "cat", false, false, false,
                SearchMode.WholeDocument, start: 4, originalStart: origin, out int i1, out _);
            Check("Full Document: first hit after the caret", a && i1 == 8);

            bool b = engine.TryFindNextLiteralOrRegex_Linewise(
                text, lines, "cat", false, false, false,
                SearchMode.WholeDocument, start: 11, originalStart: origin, out int i2, out _);
            Check("Full Document: wraps to the top", b && i2 == 0);

            bool c = engine.TryFindNextLiteralOrRegex_Linewise(
                text, lines, "cat", false, false, false,
                SearchMode.WholeDocument, start: 3, originalStart: origin, out _, out _);
            Check("Full Document: stops at the starting point", !c);
        }

        // WholeDocumentUp is the backward mirror: from the caret down to BOF, then wraps to EOF and walks
        // down to the origin, then reports "reached the starting point". For "cat dog cat" with the origin
        // on "dog", the forward cycle is 8 → 0 → stop, so the backward cycle must be 0 → 8 → stop.
        private static void LineSearchWholeDocumentWrapUp()
        {
            var engine = new TextSearchLinewise();
            string text = "cat dog cat"; // "cat" at 0 and 8
            var lines = new List<(int start, string text)>(TextSearchLinewise.EnumeratePhysicalLines(text));
            const int origin = 4; // caret sitting on "dog"

            bool a = engine.TryFindNextLiteralOrRegex_Linewise(
                text, lines, "cat", false, false, false,
                SearchMode.WholeDocumentUp, start: 4, originalStart: origin, out int i1, out _);
            Check("Full Document (up): first hit before the caret", a && i1 == 0);

            bool b = engine.TryFindNextLiteralOrRegex_Linewise(
                text, lines, "cat", false, false, false,
                SearchMode.WholeDocumentUp, start: 0, originalStart: origin, out int i2, out _);
            Check("Full Document (up): wraps to the bottom", b && i2 == 8);

            bool c = engine.TryFindNextLiteralOrRegex_Linewise(
                text, lines, "cat", false, false, false,
                SearchMode.WholeDocumentUp, start: 8, originalStart: origin, out _, out _);
            Check("Full Document (up): stops at the starting point", !c);

            // Multi-line: "x" at 0, 2, 4, 6 across three physical lines; origin just after the first x.
            // Backward from there must descend 0, then wrap and walk down 6 → 4 → 2, then stop.
            var eng2 = new TextSearchLinewise();
            string t2 = "x\nx x\nx"; // x at 0 (line0), 2 and 4 (line1), 6 (line2)
            var l2 = new List<(int start, string text)>(TextSearchLinewise.EnumeratePhysicalLines(t2));
            const int o2 = 1;
            int[] expected = { 0, 6, 4, 2 };
            int at = 1; // caret after the first x
            bool ok = true;
            foreach (int exp in expected)
            {
                bool hit = eng2.TryFindNextLiteralOrRegex_Linewise(
                    t2, l2, "x", false, false, false,
                    SearchMode.WholeDocumentUp, start: at, originalStart: o2, out int idx, out _);
                ok &= hit && idx == exp;
                at = idx; // next backward search starts at this match
            }
            bool done = eng2.TryFindNextLiteralOrRegex_Linewise(
                t2, l2, "x", false, false, false,
                SearchMode.WholeDocumentUp, start: at, originalStart: o2, out _, out _);
            Check("Full Document (up): multi-line reverse cycle 0,6,4,2 then stops", ok && !done);
        }

        // Regex is applied per physical line: ^/$ anchor to each line, and a pattern cannot match across
        // a newline. So "^abc$" hits both lines, but a literal query containing a newline never matches.
        private static void LineSearchRegexLineAnchoring()
        {
            string text = "abc\nabc"; // second "abc" starts at index 4
            var lines = new List<(int start, string text)>(TextSearchLinewise.EnumeratePhysicalLines(text));

            var anchored = TextSearchLinewise.CollectAllLiteralOrRegex_Linewise(
                text, lines, "^abc$", isRegex: true, wholeWord: false, matchCase: false);
            Check("regex ^$ anchors per line (both lines match)",
                  anchored.Count == 2 && anchored[0].index == 0 && anchored[1].index == 4);

            var engine = new TextSearchLinewise();
            bool crossLine = engine.TryFindNextLiteralOrRegex_Linewise(
                text, lines, "abc\nabc", isRegex: false, wholeWord: false, matchCase: false,
                SearchMode.Down, start: 0, originalStart: 0, out _, out _);
            Check("a query spanning a newline never matches (line-wise)", !crossLine);
        }

        // Replace All's collector returns every match, sorted by position — the basis for the whole-
        // document rebuild the dialog performs (literal replacement, no $-group substitution).
        private static void ReplaceAllCollector()
        {
            string text = "a a a"; // 'a' at 0, 2, 4
            var lines = new List<(int start, string text)>(TextSearchLinewise.EnumeratePhysicalLines(text));

            var all = TextSearchLinewise.CollectAllLiteralOrRegex_Linewise(
                text, lines, "a", isRegex: false, wholeWord: false, matchCase: false);
            Check("Replace All collects every match in order",
                  all.Count == 3 && all[0].index == 0 && all[1].index == 2 && all[2].index == 4);
        }

        // Mirrors FindReplaceDialog.DoReplaceAll's splice over the engine's matches, so the end-to-end
        // Replace All result (including the LITERAL replacement rule — no $-group substitution) is locked.
        private static void ReplaceAllSplice()
        {
            static string Splice(string text, string query, string repl, bool isRegex, bool wholeWord)
            {
                var lines = new List<(int start, string text)>(TextSearchLinewise.EnumeratePhysicalLines(text));
                var matches = TextSearchLinewise.CollectAllLiteralOrRegex_Linewise(
                    text, lines, query, isRegex, wholeWord, matchCase: false);
                matches.Sort((a, b) => a.index.CompareTo(b.index));
                string outp = "";
                int cursor = 0;
                foreach (var (i, len) in matches)
                {
                    if (i < cursor) continue;
                    outp += text.Substring(cursor, i - cursor) + repl;
                    cursor = i + len;
                }
                return outp + text.Substring(cursor);
            }

            Check("Replace All (literal) replaces every occurrence",
                  Splice("cat cat cat", "cat", "dog", isRegex: false, wholeWord: false) == "dog dog dog");
            Check("Replace All (whole word) skips substrings inside larger words",
                  Splice("cat catalog cat", "cat", "dog", isRegex: false, wholeWord: true) == "dog catalog dog");
            Check("Replace All (regex) replaces each match",
                  Splice("a1 b2 c3", @"[a-z]\d", "X", isRegex: true, wholeWord: false) == "X X X");
            Check("Replace All replacement is literal ($1 is not expanded)",
                  Splice("ab cd", @"\w\w", "$1", isRegex: true, wholeWord: false) == "$1 $1");
            Check("Replace All with no match leaves the text unchanged",
                  Splice("hello world", "zzz", "X", isRegex: false, wholeWord: false) == "hello world");
        }

        // ---- Redaction mask (apply step, Slice A): grapheme-safe █ masking ----

        private static void RedactionMaskApply()
        {
            const char B = RedactionMask.Block;

            // Single line: one block per character, length preserved.
            Check("Mask: ASCII line becomes same-length blocks",
                RedactionMask.Mask("abc") == new string(B, 3));

            // Empty in, empty out.
            Check("Mask: empty string stays empty", RedactionMask.Mask("") == "");

            // Line breaks are preserved; each line masked independently.
            Check("Mask: LF separator preserved", RedactionMask.Mask("ab\ncd") == $"{B}{B}\n{B}{B}");
            Check("Mask: CRLF separator preserved", RedactionMask.Mask("ab\r\ncd") == $"{B}{B}\r\n{B}{B}");
            Check("Mask: CR separator preserved", RedactionMask.Mask("ab\rcd") == $"{B}{B}\r{B}{B}");

            // Empty lines stay empty (no stray block).
            Check("Mask: blank line stays blank", RedactionMask.Mask("a\n\nb") == $"{B}\n\n{B}");

            // A trailing newline keeps its terminator and adds no block after it.
            Check("Mask: trailing newline kept", RedactionMask.Mask("ab\n") == $"{B}{B}\n");

            // Grapheme-safe: an emoji (surrogate pair) is ONE block, not two.
            Check("Mask: emoji is one block (grapheme-safe)",
                RedactionMask.Mask("a\U0001F600b") == new string(B, 3));

            // NextTextElementLength: ASCII = 1, emoji surrogate pair = 2, at/after end = 0.
            Check("NextTextElementLength: ASCII char is length 1", RedactionMask.NextTextElementLength("abc", 0) == 1);
            Check("NextTextElementLength: emoji is length 2", RedactionMask.NextTextElementLength("\U0001F600b", 0) == 2);
            Check("NextTextElementLength: at end is 0", RedactionMask.NextTextElementLength("abc", 3) == 0);
            Check("NextTextElementLength: past end is 0", RedactionMask.NextTextElementLength("abc", 9) == 0);

            // ApplyAll (Redact All apply step): splice masks at the given spans, the rest verbatim.
            Check("ApplyAll: no spans leaves text unchanged",
                RedactionMask.ApplyAll("hello world", new List<(int, int)>()) == "hello world");
            Check("ApplyAll: single span masked, rest verbatim",
                RedactionMask.ApplyAll("abc def", new List<(int, int)> { (0, 3) }) == $"{B}{B}{B} def");
            Check("ApplyAll: two spans masked in order",
                RedactionMask.ApplyAll("ab cd ef", new List<(int, int)> { (0, 2), (6, 2) }) == $"{B}{B} cd {B}{B}");
            Check("ApplyAll: overlapping span skipped (defensive)",
                RedactionMask.ApplyAll("abcdef", new List<(int, int)> { (0, 3), (1, 2) }) == $"{B}{B}{B}def");
            Check("ApplyAll: span clamped to text length",
                RedactionMask.ApplyAll("abc", new List<(int, int)> { (1, 99) }) == $"a{B}{B}");
        }

        // ---- Redaction detection engine (R1): typed/positional oracle ----
        // Each case asserts FindAllHits returns the expected span (index + length) tagged with the
        // expected ruleId, in ORIGINAL text coordinates. Fresh manager per case (singleton has state).

        private static RedactionPresetManager Redactor(params string[] rules)
        {
            var m = new RedactionPresetManager();
            m.EnableRedaction(true);
            foreach (var r in rules) m.EnableRule(r, true);
            return m;
        }

        // True iff some hit covers exactly [IndexOf(sub) .. +sub.Length) with ruleId == rid.
        private static bool HasHit(List<(int index, int length, string ruleId)> hits, string text, string sub, string rid)
        {
            int at = text.IndexOf(sub, StringComparison.Ordinal);
            if (at < 0) return false;
            foreach (var h in hits)
                if (h.index == at && h.length == sub.Length && h.ruleId == rid) return true;
            return false;
        }

        private static int RuleCount(List<(int index, int length, string ruleId)> hits, string rid)
        {
            int n = 0;
            foreach (var h in hits) if (h.ruleId == rid) n++;
            return n;
        }

        private static void RedactionSsn()
        {
            var m = Redactor("pii.ssn");
            string t = "Member SSN 123-45-6789 on file.";
            var hits = m.FindAllHits(t, false, false);
            Check("SSN: valid SSN is detected", HasHit(hits, t, "123-45-6789", "pii.ssn"));
            Check("SSN: exactly one hit", RuleCount(hits, "pii.ssn") == 1);

            var m2 = Redactor("pii.ssn");
            string t2 = "Bad 000-12-3456 and 666-45-6789 and 912-45-6789.";
            Check("SSN: invalid area numbers (000/666/9xx) are rejected",
                  RuleCount(m2.FindAllHits(t2, false, false), "pii.ssn") == 0);
        }

        private static void RedactionPhone()
        {
            var m = Redactor("pii.phone");
            string t = "Call 212-555-1212 or (212) 555-1212 today.";
            var hits = m.FindAllHits(t, false, false);
            Check("Phone: dashed form detected", HasHit(hits, t, "212-555-1212", "pii.phone"));
            Check("Phone: parenthesized form detected", HasHit(hits, t, "(212) 555-1212", "pii.phone"));
        }

        private static void RedactionEmail()
        {
            var m = Redactor("pii.email");
            string t = "Reach me at john.doe+tag@example.co.uk soon.";
            var hits = m.FindAllHits(t, false, false);
            Check("Email: standard address detected", HasHit(hits, t, "john.doe+tag@example.co.uk", "pii.email"));
            Check("Email: exactly one hit", RuleCount(hits, "pii.email") == 1);
        }

        private static void RedactionUrl()
        {
            var m = Redactor("pii.url");
            string t = "See https://example.com/path and www.example.org here.";
            var hits = m.FindAllHits(t, false, false);
            Check("URL: scheme URL detected", HasHit(hits, t, "https://example.com/path", "pii.url"));
            Check("URL: www URL detected", HasHit(hits, t, "www.example.org", "pii.url"));
        }

        private static void RedactionDateTime()
        {
            var m = Redactor("pii.datetime");
            string t = "Signed April 25, 1989 and filed 2024-01-15.";
            var hits = m.FindAllHits(t, false, false);
            Check("Date: verbal month-day-year detected", HasHit(hits, t, "April 25, 1989", "pii.datetime"));
            Check("Date: ISO date detected", HasHit(hits, t, "2024-01-15", "pii.datetime"));
        }

        private static void RedactionAddress()
        {
            var m = Redactor("pii.addr_us");
            string t = "Mail to 123 Main St, Springfield, IL 62704 before noon.";
            var hits = m.FindAllHits(t, false, false);
            Check("Address: full US street address detected",
                  HasHit(hits, t, "123 Main St, Springfield, IL 62704", "pii.addr_us"));
        }

        private static void RedactionLiteral()
        {
            var m = new RedactionPresetManager();
            m.EnableRedaction(true);
            m.SetLiteral("Confidential", matchCase: false, wholeWord: false, isRegex: false);
            string t = "This is CONFIDENTIAL and confidential.";
            var hits = m.FindAllHits(t, matchCase: false, wholeWord: false);
            Check("Literal: case-insensitive literal matches both occurrences",
                  RuleCount(hits, "pii.literal") == 2);
        }

        // With two numeric rules enabled, each span must be classified by the right rule (priority order
        // puts SSN above phone), and neither should bleed onto the other's span.
        private static void RedactionPriorityAndConfusion()
        {
            var m = Redactor("pii.ssn", "pii.phone");
            string t = "SSN 123-45-6789 phone 212-555-1212.";
            var hits = m.FindAllHits(t, false, false);
            Check("Confusion: SSN classified as SSN", HasHit(hits, t, "123-45-6789", "pii.ssn"));
            Check("Confusion: phone classified as phone", HasHit(hits, t, "212-555-1212", "pii.phone"));
            Check("Confusion: exactly one of each, no cross-contamination",
                  RuleCount(hits, "pii.ssn") == 1 && RuleCount(hits, "pii.phone") == 1);
        }

        // pii.names is surname-anchored: with no surname list it must produce nothing (that machinery is
        // the Surnames slice). This pins R1's boundary.
        private static void RedactionNamesDormantWithoutSurnames()
        {
            var m = Redactor("pii.names");
            string t = "Attorney John Michael Smith signed for Jane Doe.";
            Check("Names: dormant without a surname list (no hits)",
                  RuleCount(m.FindAllHits(t, false, false), "pii.names") == 0);
        }

        private static void RedactionSurnameSpans()
        {
            var cases = new (string Description, string Text, string[] Spans)[]
            {
                ("honorific and middle initial", "Dr. Jane A. Smith", ["Dr. Jane A. Smith"]),
                ("undotted medical credential", "Dr. Jane A. Smith, MD", ["Dr. Jane A. Smith, MD"]),
                ("dotted medical credential", "Dr. Jane A. Smith, M.D.", ["Dr. Jane A. Smith, M.D."]),
                ("credential chain", "Dr. Jane A. Smith, MD, Ph.D., CPA", ["Dr. Jane A. Smith, MD, Ph.D., CPA"]),
                ("case-insensitive credentials", "DR. JANE A. SMITH, pHd", ["DR. JANE A. SMITH, pHd"]),
                ("spaced dotted credential", "Jane Smith, M. D.", ["Jane Smith, M. D."]),
                ("generational suffix", "John Smith Jr.", ["John Smith Jr."]),
                ("credential after title and surname", "Dr. Smith, Esq.", ["Dr. Smith, Esq."]),
                ("credential token boundary", "Jane Smith, M.Davis signed", ["Jane Smith"]),
                ("salutation", "Dear Smith:", ["Smith"]),
                ("leading instruction", "Contact Smith today", ["Smith"]),
                ("instruction before full name", "Call Jane Smith, CPA today", ["Jane Smith, CPA"]),
                ("alias", "Liuyang (Ivy) Tomasello", ["Liuyang (Ivy) Tomasello"]),
                ("longest surname first", "Ana Smith-Jones", ["Ana Smith-Jones"]),
                ("apostrophe variants", "Ana O\u2019Neil", ["Ana O\u2019Neil"]),
                ("uppercase surname", "SMITH", ["SMITH"]),
                ("explicit surname that is also a common word", "We met in May.", ["May"]),
                ("state abbreviation after surname", "Send to Smith, OR by Friday", ["Smith"]),
                ("state abbreviation after full name", "Dr. Jane A. Smith, OR by Friday", ["Dr. Jane A. Smith"]),
                ("unrelated words and partial surnames", "Dr. Jane; Main Street; Smithson; Mayfair", []),
                ("multiple names and line breaks", "John Smith signed.\r\nJane Smith signed.", ["John Smith", "Jane Smith"]),
                ("credential on a different line", "Dr. Jane A. Smith,\r\nMD", ["Dr. Jane A. Smith"]),
                ("hyphenated surname, unlisted second element", "Paige Vivian Smith-Prewitt", ["Paige Vivian Smith-Prewitt"]),
                ("hyphen tail must be capitalized to be pulled in", "John Smith-owned parcel", ["John Smith"]),
                ("alias clause with a listed surname", "Karen Liu Tomasello (also known as Hongyan (Karen) Tomasello)", ["Karen Liu Tomasello", "Hongyan (Karen) Tomasello"]),
            };

            string[] surnames = ["Smith", "Smith-Jones", "Tomasello", "O'Neil", "May"];
            var names = Redactor("pii.names");
            names.SetSurnames(surnames);
            foreach (var test in cases)
            {
                var expected = new List<(int index, int length, string ruleId)>();
                int cursor = 0;
                foreach (string span in test.Spans)
                {
                    int start = test.Text.IndexOf(span, cursor, StringComparison.Ordinal);
                    if (start < 0)
                        throw new InvalidOperationException($"Invalid expected span in {test.Description}: {span}");
                    expected.Add((start, span.Length, "pii.names"));
                    cursor = start + span.Length;
                }

                var hits = names.FindAllHits(test.Text, false, false);
                string found = string.Join(" | ", hits.Select(h => test.Text.Substring(h.index, h.length)));
                Check($"Names: {test.Description} (found [{found}])", hits.SequenceEqual(expected));
            }

            const string address = "123 Smith St, Portland, OR 97201";
            var addressesAndNames = Redactor("pii.addr_us", "pii.names");
            addressesAndNames.SetSurnames(surnames);
            var addressHits = addressesAndNames.FindAllHits(address, false, false);
            Check("Names: a matching address owns the overlapping surname",
                  addressHits.Count == 1 && HasHit(addressHits, address, address, "pii.addr_us"));

            const string name = "Dr. Jane A. Smith, M.D.";
            const string document = "Notice\r\n" + name + " signed.\r\nEnd";
            int nameStart = document.IndexOf(name, StringComparison.Ordinal);
            foreach (SearchMode mode in new[] { SearchMode.Down, SearchMode.Up })
            {
                int from = mode == SearchMode.Up ? document.Length : 0;
                var search = Redactor("pii.names");
                search.SetSurnames(surnames);
                Check($"Names: {mode} search returns the full name and credential",
                      search.TryFindNextHit(document, from, mode, from, false, false,
                          out int index, out int length, out string ruleId) &&
                      index == nameStart && length == name.Length && ruleId == "pii.names");
            }
        }

        private static void RedactionPresetCombinations()
        {
            const string literal = "REF-CEDAR";
            const string name = "Dr. Jane A. Smith, MD";
            const string address = "456 Elm Street, Springfield, IL 62704-1345";
            const string ssn = "123-45-6789";
            const string ssnWithoutSeparators = "321546789";
            const string phone = "2125551212";
            const string phoneWithExtension = "+1 (202) 555-0179 ext. 91";
            const string email = "records.audit.team@dept-mail.example.test";
            const string url = "https://example.invalid/guide";
            const string date = "April 25, 2025 7:35 PM";
            const string timestamp = "2025-04-25T19:35:08Z";
            string document = string.Join("\r\n",
                $"Name: {name}",
                $"Address: {address}",
                $"SSN: {ssn} | Phone: {phone}",
                $"SSN: {ssnWithoutSeparators} | Phone: {phoneWithExtension}",
                $"Email: {email} | Site: {url}",
                $"Signed {date} | Recorded {timestamp}",
                $"Reference: {literal} | Controls: 000-12-3456 and 443215467890");

            // Label the synthetic document independently of the detector.
            var annotations = ExpectedRedactionHits(document,
                [(name, "pii.names"), (address, "pii.addr_us"),
                 (ssn, "pii.ssn"), (phone, "pii.phone"),
                 (ssnWithoutSeparators, "pii.ssn"), (phoneWithExtension, "pii.phone"),
                 (email, "pii.email"), (url, "pii.url"), (date, "pii.datetime"),
                 (timestamp, "pii.datetime"), (literal, "pii.literal")]);
            string[] rules = annotations.Select(hit => hit.ruleId).Distinct().ToArray();
            int configurationCount = 1 << rules.Length;
            int failedConfigurations = 0;

            // Cover every subset, including each pair, all enabled, and all disabled.
            for (int mask = 0; mask < configurationCount; mask++)
            {
                var enabled = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < rules.Length; i++)
                    if ((mask & (1 << i)) != 0)
                        enabled.Add(rules[i]);

                var redactor = Redactor(enabled.ToArray());
                redactor.SetSurnames(["Smith"]);
                if (enabled.Contains("pii.literal"))
                    redactor.SetLiteral(literal, matchCase: false, wholeWord: false, isRegex: false);

                var expected = annotations.Where(hit => enabled.Contains(hit.ruleId)).ToArray();
                var actual = redactor.FindAllHits(document, false, false);
                if (actual.SequenceEqual(expected) &&
                    RedactionNavigationMatches(redactor, document, expected, SearchMode.Down) &&
                    RedactionNavigationMatches(redactor, document, expected, SearchMode.Up))
                    continue;

                if (failedConfigurations < 4)
                {
                    Console.WriteLine($"  Presets {string.Join(", ", enabled)} expected [{DescribeRedactionHits(document, expected)}]");
                    Console.WriteLine($"  Actual [{DescribeRedactionHits(document, actual)}]");
                }
                failedConfigurations++;
            }

            Check($"Redaction: {configurationCount} preset configurations through Find All, Down and Up ({failedConfigurations} failed)",
                  failedConfigurations == 0);
        }

        private static void RedactionOverlappingPresets()
        {
            var cases = new (string Description, string Text, string[] Rules, string? Literal,
                (string Text, string Rule)[] Expected)[]
            {
                ("address contains a surname",
                 "123 Smith St, Portland, OR 97201 | Dr. Jane A. Smith, MD",
                 ["pii.addr_us", "pii.names"], null,
                 [("123 Smith St, Portland, OR 97201", "pii.addr_us"), ("Dr. Jane A. Smith, MD", "pii.names")]),
                ("inline state abbreviation is not a full address",
                 "Send to Smith, OR by Friday", ["pii.addr_us", "pii.names"], null, [("Smith", "pii.names")]),
                ("name overlaps the front of an email address",
                 "Jane Smith@example.test", ["pii.names", "pii.email"], null,
                 [("Jane Smith@example.test", "pii.names")]),
                ("email-looking path remains one URL",
                 "https://example.invalid/contact/Smith@example.test", ["pii.url", "pii.email", "pii.names"], null,
                 [("https://example.invalid/contact/Smith@example.test", "pii.url")]),
                ("dotted email address beside a standalone host",
                 "records.audit.team@dept-mail.example.test | www.example.invalid | example.test.",
                 ["pii.email", "pii.url"], null,
                 [("records.audit.team@dept-mail.example.test", "pii.email"),
                  ("www.example.invalid", "pii.url"), ("example.test", "pii.url")]),
                ("literal contained in an SSN",
                 "ID: 123-45-6789", ["pii.ssn"], "45-67", [("123-45-6789", "pii.ssn")]),
                ("literal overlaps the start of an SSN",
                 "ID 123-45-6789", ["pii.ssn"], "ID 123", [("ID 123-45-6789", "pii.literal")]),
                ("literal extends past an SSN with the same start",
                 "123-45-6789 ID", ["pii.ssn"], "123-45-6789 ID", [("123-45-6789 ID", "pii.ssn")]),
                ("literal bridges SSN and phone hits",
                 "123-45-6789 / 212-555-1212", ["pii.ssn", "pii.phone"], "789 / 212",
                 [("123-45-6789 / 212-555-1212", "pii.ssn")]),
                ("adjacent hits stay separate",
                 "123-45-6789!", ["pii.ssn"], "!", [("123-45-6789", "pii.ssn"), ("!", "pii.literal")]),
            };

            foreach (var test in cases)
            {
                var redactor = Redactor(test.Rules);
                redactor.SetSurnames(["Smith"]);
                if (test.Literal != null)
                    redactor.SetLiteral(test.Literal, matchCase: false, wholeWord: false, isRegex: false);

                var expected = ExpectedRedactionHits(test.Text, test.Expected);
                var actual = redactor.FindAllHits(test.Text, false, false);
                Check($"Redaction overlap: {test.Description} (found [{DescribeRedactionHits(test.Text, actual)}])",
                      actual.SequenceEqual(expected) &&
                      RedactionNavigationMatches(redactor, test.Text, expected, SearchMode.Down) &&
                      RedactionNavigationMatches(redactor, test.Text, expected, SearchMode.Up));
            }

            const string wrappedSpan = "ID 123-45-6789";
            const string wrappedDocument = wrappedSpan + "\r\nEnd";
            int origin = wrappedDocument.IndexOf("End", StringComparison.Ordinal);
            var wrapped = Redactor("pii.ssn");
            wrapped.SetLiteral("ID 123", matchCase: false, wholeWord: false, isRegex: false);
            Check("Redaction overlap: Whole Document search wraps to the complete span",
                  wrapped.TryFindNextHit(wrappedDocument, origin, SearchMode.WholeDocument, origin, false, false,
                      out int index, out int length, out string ruleId) &&
                  index == 0 && length == wrappedSpan.Length && ruleId == "pii.literal");
        }

        // Fixture-driven names oracle: verifies the real "Living trust.txt" document (not a synthetic
        // string). Guarded by a content hash so editing the trust without updating these annotations
        // fails the suite instead of silently drifting.
        private const string LivingTrustSha256 = "2905f20dd2d5441ffcd5ae4738860feb4a55fe7a30ca098c651d7df2ef7551b8";

        private static void RedactionLivingTrustNames()
        {
            // Locate the committed fixture without depending on the current working directory.
            string? path = null;
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "Tests", "fixtures", "Living trust.txt");
                if (File.Exists(candidate)) { path = candidate; break; }
            }
            if (path == null)
            {
                Check("LivingTrust names: fixture located under Tests/fixtures", false);
                return;
            }

            byte[] bytes = File.ReadAllBytes(path);
            string actualSha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

            // If the trust content changes, the annotations below are stale: fail loudly and stop
            // rather than verify names against a document that no longer matches.
            if (actualSha != LivingTrustSha256)
            {
                Check($"LivingTrust names: fixture hash matches annotations " +
                      $"(expected {LivingTrustSha256[..12]}..., got {actualSha[..12]}...) - update the " +
                      $"expected names AND LivingTrustSha256", false);
                return;
            }

            string text = Encoding.UTF8.GetString(bytes);
            var redactor = Redactor("pii.names");
            redactor.SetSurnames(["barrett", "hamilton", "hu", "pruitt", "lin"]);

            var found = redactor.FindAllHits(text, false, false)
                                .Where(hit => hit.ruleId == "pii.names")
                                .Select(hit => text.Substring(hit.index, hit.length))
                                .ToList();

            // Recall - every family name anchored on a listed surname is redacted, boundary-exact,
            // including the hyphenated compound and the two parenthetical aliases.
            string[] mustRedact =
            {
                "Cindy Lin Hamilton",
                "Hongmei (Cindy) Lin",
                "Paige Vivian Hamilton-Pruitt",
                "Ethan Brian Hamilton",
                "Gavin Marcus Hamilton",
                "Laura Jade Hamilton",
                "Liudang (Debby) Hu",
            };
            foreach (string name in mustRedact)
                Check($"LivingTrust names: redacts \"{name}\"", found.Contains(name));

            // Precision - the trust's own name carries the surname "Hamilton" but is not a person and
            // must never be swept up as a name.
            Check("LivingTrust names: leaves the trust name (\"... Living Trust\") alone",
                  !found.Any(hit => hit.Contains("Living Trust")));
        }

        private static List<(int index, int length, string ruleId)> ExpectedRedactionHits(
            string text, (string Text, string Rule)[] annotations)
        {
            var expected = new List<(int index, int length, string ruleId)>();
            int cursor = 0;
            foreach (var annotation in annotations)
            {
                int start = text.IndexOf(annotation.Text, cursor, StringComparison.Ordinal);
                if (start < 0)
                    throw new InvalidOperationException($"Redaction fixture is missing {annotation.Text}");
                expected.Add((start, annotation.Text.Length, annotation.Rule));
                cursor = start + annotation.Text.Length;
            }
            return expected;
        }

        private static string DescribeRedactionHits(
            string text, IEnumerable<(int index, int length, string ruleId)> hits) =>
            string.Join(" | ", hits.Select(hit => $"{hit.ruleId}={text.Substring(hit.index, hit.length)}"));

        private static bool RedactionNavigationMatches(RedactionPresetManager redactor, string text,
            IEnumerable<(int index, int length, string ruleId)> expected, SearchMode direction)
        {
            bool forward = direction == SearchMode.Down;
            int caret = forward ? 0 : text.Length;
            foreach (var hit in forward ? expected : expected.Reverse())
            {
                if (!redactor.TryFindNextHit(text, caret, direction, caret, false, false,
                        out int index, out int length, out string ruleId) ||
                    (index, length, ruleId) != hit)
                    return false;
                caret = forward ? index + length : index;
            }
            return !redactor.TryFindNextHit(text, caret, direction, caret, false, false, out _, out _, out _);
        }

        private static void RedactionMasterSwitch()
        {
            var m = new RedactionPresetManager();
            m.EnableRule("pii.ssn", true); // rule enabled, but redaction master switch is OFF
            string t = "SSN 123-45-6789.";
            Check("Master switch: OFF yields no hits even with a rule enabled",
                  m.FindAllHits(t, false, false).Count == 0);
            m.EnableRedaction(true);
            Check("Master switch: ON now yields the SSN hit",
                  m.FindAllHits(t, false, false).Count == 1);

            var literal = new RedactionPresetManager();
            literal.SetLiteral("Private", matchCase: false, wholeWord: false, isRegex: false);
            Check("Master switch: OFF also suppresses literal-only navigation",
                  !literal.TryFindNextHit("Private", 0, SearchMode.Down, 0, false, false, out _, out _, out _));
        }

        // ---- Export egress (4b-1): plaintext + WinZip AES-256 encrypted zip ----
        // The zip is write-only (vendored SharpZipLib has no reader - MangoWriter never imports zips), so
        // the automated check validates STRUCTURE; a true decrypt round-trip is the manual 7-Zip open.

        private static void ExportPlainTextFile()
        {
            string p = Path.Combine(Path.GetTempPath(), "mw2_export_" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                const string content = "Plain export.\r\nLine two, SSN 123-45-6789.";
                ExportService.ExportPlainText(p, content);
                byte[] raw = File.ReadAllBytes(p);
                bool noBom = !(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF);
                Check("Export .txt: exact content written, UTF-8 without BOM",
                      File.ReadAllText(p) == content && noBom);
            }
            finally { if (File.Exists(p)) File.Delete(p); }
        }

        private static void ExportEncryptedZipStructure()
        {
            string p = Path.Combine(Path.GetTempPath(), "mw2_export_" + Guid.NewGuid().ToString("N") + ".zip");
            const string entryName = "Living trust.txt";
            const string content = "Secret trust body.\r\nSSN 123-45-6789.";
            const string pw = "a different passphrase";
            try
            {
                ExportService.ExportEncryptedZip(p, entryName, content, pw);
                byte[] b = File.ReadAllBytes(p);
                bool pk = b.Length > 4 && b[0] == 0x50 && b[1] == 0x4B && b[2] == 0x03 && b[3] == 0x04;          // "PK\x03\x04"
                bool hasEntryName = IndexOfBytes(b, Encoding.ASCII.GetBytes(entryName)) >= 0;                    // filenames aren't encrypted
                bool hasAesExtraId = IndexOfBytes(b, new byte[] { 0x01, 0x99 }) >= 0;                            // WinZip AES extra field id 0x9901 (LE)
                bool hasAeVendor = IndexOfBytes(b, Encoding.ASCII.GetBytes("AE")) >= 0;                          // vendor marker inside 0x9901 field
                Check("Export .zip: local file header signature present", pk);
                Check("Export .zip: entry name stored unencrypted", hasEntryName);
                Check("Export .zip: WinZip AES extra field present (0x9901 + AE)", hasAesExtraId && hasAeVendor);
                Check("Export .zip: archive is larger than the cleartext", b.Length > content.Length);

                bool refused = false;
                try { ExportService.ExportEncryptedZip(p, entryName, content, ""); }
                catch (ArgumentException) { refused = true; }
                Check("Export .zip: empty password is refused", refused);
            }
            finally { if (File.Exists(p)) File.Delete(p); }
        }

        // The shared layout path: pagination boundaries and greedy word-wrap (monospace Courier metrics).
        private static void PdfPaginationAndWrap()
        {
            var layout = new PageLayout(); // Letter, 1" margins, Courier 11pt
            int lpp = layout.LinesPerPage;
            int mc = layout.MaxCharsPerLine;

            string onePage = string.Join("\n", Lines(lpp));
            string twoPages = string.Join("\n", Lines(lpp + 1));
            Check("PDF paginate: exactly LinesPerPage fills one page",
                  DocumentPaginator.Paginate(onePage, layout).Count == 1);
            Check("PDF paginate: one line over spills to a second page",
                  DocumentPaginator.Paginate(twoPages, layout).Count == 2);

            var hardBreak = DocumentPaginator.WrapLines(new string('x', mc + 10), mc);
            Check("PDF wrap: an over-long word hard-breaks at the column width",
                  hardBreak.Count == 2 && hardBreak[0].Length == mc && hardBreak[1].Length == 10);

            var wrapped = DocumentPaginator.WrapLines(string.Join(" ", Lines(60, "word")), mc);
            bool allFit = wrapped.Count > 1;
            foreach (var l in wrapped) if (l.Length > mc) allFit = false;
            Check("PDF wrap: a long line wraps into lines within the column width", allFit);
        }

        // Header/footer tag grammar (&l/&c/&r routing, &p page, &f document name) ported from MWS.
        private static void PdfHeaderFooterTags()
        {
            var parts = DocumentPaginator.ProcessHeaderFooter("&lLeft&cMiddle&rPage &p", 3, "mydoc");
            Check("PDF header/footer: &l/&c/&r routing + &p page number",
                  parts.Left == "Left" && parts.Center == "Middle" && parts.Right == "Page 3");

            var fileParts = DocumentPaginator.ProcessHeaderFooter("&f", 1, "mydoc");
            Check("PDF header/footer: &f expands to the document name", fileParts.Left == "mydoc");

            string p = Path.Combine(Path.GetTempPath(), "mw2_export_" + Guid.NewGuid().ToString("N") + ".pdf");
            try
            {
                ExportService.ExportPdf(p, "body text", new PageLayout { Footer = "&rPage &p" }, "mydoc");
                string s = Encoding.ASCII.GetString(File.ReadAllBytes(p));
                Check("PDF footer: expanded text is rendered into the page content", s.Contains("(Page 1)"));
            }
            finally { if (File.Exists(p)) File.Delete(p); }
        }

        // A valid PDF skeleton, plus WinAnsi literal encoding (escapes + octal highs + '?' fallback).
        private static void ExportPdfStructureAndEncoding()
        {
            string p = Path.Combine(Path.GetTempPath(), "mw2_export_" + Guid.NewGuid().ToString("N") + ".pdf");
            try
            {
                // U+2019 (smart quote) -> WinAnsi byte 0x92 -> octal \222; CJK U+4E2D has no WinAnsi glyph -> '?'.
                ExportService.ExportPdf(p, "quote ’ paren (x)\\y cjk 中", null, "doc");
                byte[] raw = File.ReadAllBytes(p);
                string s = Encoding.ASCII.GetString(raw);

                Check("Export .pdf: %PDF-1.x header", s.StartsWith("%PDF-1."));
                Check("Export .pdf: Catalog + Page objects present",
                      s.Contains("/Type /Catalog") && s.Contains("/Type /Page"));
                Check("Export .pdf: content stream present", s.Contains("stream") && s.Contains("endstream"));
                Check("Export .pdf: xref + trailer + startxref + EOF",
                      s.Contains("\nxref\n") && s.Contains("trailer") && s.Contains("startxref") && s.TrimEnd().EndsWith("%%EOF"));
                Check("Export .pdf: WinAnsi smart quote encoded as octal \\222", s.Contains("\\222"));
                Check("Export .pdf: parentheses and backslash escaped in literals",
                      s.Contains("\\(x\\)") && s.Contains("\\\\y"));
                Check("Export .pdf: non-WinAnsi char falls back to '?'", s.Contains("cjk ?"));
            }
            finally { if (File.Exists(p)) File.Delete(p); }
        }

        // Build n short, distinct lines (helper for pagination/wrap tests).
        private static string[] Lines(int n, string stem = "L")
        {
            var a = new string[n];
            for (int i = 0; i < n; i++) a[i] = stem + i;
            return a;
        }

        private static int IndexOfBytes(byte[] haystack, byte[] needle)
        {
            for (int i = 0; i + needle.Length <= haystack.Length; i++)
            {
                bool ok = true;
                for (int j = 0; j < needle.Length; j++)
                    if (haystack[i + j] != needle[j]) { ok = false; break; }
                if (ok) return i;
            }
            return -1;
        }

        // The plain-text document model: new/dirty tracking and a save -> reopen round trip.
        private static void DocumentModel()
        {
            var doc = MangoDocument.New();
            Check("new document is untitled and clean",
                  doc.FilePath is null && doc.DisplayName == "Untitled" && !doc.IsDirty);

            doc.Text = "hello world";
            Check("editing marks the document dirty", doc.IsDirty);

            string path = Path.Combine(Path.GetTempPath(), "MangoWriter-doc-" + Path.GetRandomFileName() + ".txt");
            try
            {
                doc.SavePlainText(path);
                Check("saving clears dirty and binds the file",
                      !doc.IsDirty && doc.DisplayName == Path.GetFileName(path));

                var reopened = MangoDocument.OpenPlainText(path);
                Check("reopened document restores the text and is clean",
                      reopened.Text == "hello world" && !reopened.IsDirty);
            }
            finally
            {
                try { File.Delete(path); } catch { /* best effort */ }
            }
        }

        // Importing a plain .txt loads the text into a fresh, UNTITLED, dirty document — it does not
        // bind the .txt (MangoWriter never writes plain text back), so the only way to persist it is a
        // new encrypted .mwe.
        private static void ImportPlainText()
        {
            string path = Path.Combine(Path.GetTempPath(), "MangoWriter-import-" + Path.GetRandomFileName() + ".txt");
            try
            {
                File.WriteAllText(path, "imported content");
                var doc = MangoDocument.ImportPlainText(path);
                Check("import is untitled, dirty, and does not bind the source file",
                      doc.FilePath is null && doc.DisplayName == "Untitled" && doc.IsDirty
                      && doc.Text == "imported content");
            }
            finally
            {
                try { File.Delete(path); } catch { /* best effort */ }
            }
        }

        // The encrypted document path (what Phase 3 wires into the UI): with the engine keyed, a
        // document saved as .mwe reads back exactly; the file on disk is not the plaintext; and a
        // different password in a fresh session cannot reopen it.
        private static void EncryptedDocumentRoundTrip()
        {
            const string secret = "dear diary — today the unicode held\r\nand so did the ciphertext.";
            string path = Path.Combine(Path.GetTempPath(), "MangoWriter-enc-" + Path.GetRandomFileName() + MangoDocument.EncryptedExtension);
            try
            {
                Check(".mwe is recognised as an encrypted path", MangoDocument.IsEncryptedPath(path));

                CryptoWrapper.Password = Encoding.UTF8.GetBytes("a long secret passphrase");
                CryptoWrapper.DoUpdateFinalKey();

                var doc = MangoDocument.New();
                doc.Text = secret;
                doc.SaveEncrypted(path);
                Check("saving encrypted clears dirty and binds the file",
                      !doc.IsDirty && doc.FilePath == Path.GetFullPath(path));

                byte[] onDisk = File.ReadAllBytes(path);
                Check("the .mwe on disk is not the plaintext in the clear",
                      !onDisk.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(secret)));

                var reopened = MangoDocument.OpenEncrypted(path);
                Check("reopening encrypted restores the exact text and is clean",
                      reopened.Text == secret && !reopened.IsDirty);

                // a fresh session with the wrong password must not recover it
                CryptoWrapper.Password = Encoding.UTF8.GetBytes("the wrong passphrase entirely");
                CryptoWrapper.DoUpdateFinalKey();
                bool denied;
                try { denied = MangoDocument.OpenEncrypted(path).Text != secret; }
                catch { denied = true; }
                Check("the wrong password cannot reopen the .mwe", denied);
            }
            finally
            {
                try { File.Delete(path); } catch { /* best effort */ }
            }
        }

        // Keyfile protection (Phase 5b): a document sealed with password + keyfile reports NeedsKeyfile,
        // reopens only when both are supplied, and is refused when the keyfile is missing.
        private static void KeyfileRoundTrip()
        {
            const string secret = "sealed with a password and a keyfile.";
            string docPath = Path.Combine(Path.GetTempPath(), "MangoWriter-kf-" + Path.GetRandomFileName() + ".mwe");
            string keyPath = Path.Combine(Path.GetTempPath(), "MangoWriter-kf-" + Path.GetRandomFileName() + ".mwk");
            try
            {
                CryptoWrapper.GenKeyfile(keyPath);
                CryptoWrapper.LoadKeyfile(keyPath);
                CryptoWrapper.Password = Encoding.UTF8.GetBytes("passphrase with keyfile");
                CryptoWrapper.DoUpdateFinalKey();

                var doc = MangoDocument.New();
                doc.Text = secret;
                doc.SaveEncrypted(docPath);

                Check("a keyfile-sealed .mwe reports NeedsKeyfile", MangoDocument.NeedsKeyfile(docPath));

                // reopen with password + keyfile (fresh derive: DoUpdateFinalKey rolls a new session id)
                CryptoWrapper.LoadKeyfile(keyPath);
                CryptoWrapper.Password = Encoding.UTF8.GetBytes("passphrase with keyfile");
                CryptoWrapper.DoUpdateFinalKey();
                Check("password + keyfile reopens the sealed document",
                      MangoDocument.OpenEncrypted(docPath).Text == secret);

                // the right password but no keyfile must be refused
                CryptoWrapper.ResetKeyfile();
                CryptoWrapper.Password = Encoding.UTF8.GetBytes("passphrase with keyfile");
                CryptoWrapper.DoUpdateFinalKey();
                bool refused;
                try { refused = MangoDocument.OpenEncrypted(docPath).Text != secret; }
                catch { refused = true; }
                Check("the correct password without the keyfile is refused", refused);
            }
            finally
            {
                CryptoWrapper.ResetKeyfile();
                try { File.Delete(docPath); } catch { /* best effort */ }
                try { File.Delete(keyPath); } catch { /* best effort */ }
            }
        }

        // Regression probe (shared with MW1's free build): once a keyfile is loaded, it must stay
        // loaded (HasKeyfile) across a key derive, an encrypt, AND a decrypt — the session keeps the
        // keyfile so the open document can be re-saved and the Unload/Remove UI stays meaningful.
        private static void KeyfilePersistsThroughDecrypt()
        {
            string keyPath = Path.Combine(Path.GetTempPath(), "MangoWriter-kp-" + Path.GetRandomFileName() + ".mwk");
            try
            {
                CryptoWrapper.ResetKeyfile();
                CryptoWrapper.GenKeyfile(keyPath);
                CryptoWrapper.LoadKeyfile(keyPath);
                CryptoWrapper.Password = Encoding.UTF8.GetBytes("persist-probe password");
                CryptoWrapper.DoUpdateFinalKey();
                Check("keyfile is loaded after the key derive", CryptoWrapper.HasKeyfile);

                byte[] blob = CryptoWrapper.Encrypt("payload");
                Check("keyfile is still loaded after Encrypt", CryptoWrapper.HasKeyfile);

                string back = CryptoWrapper.Decrypt(blob, out _);
                Check("keyfile is still loaded after Decrypt (persistence)",
                      CryptoWrapper.HasKeyfile && back == "payload");
            }
            finally
            {
                CryptoWrapper.ResetKeyfile();
                try { File.Delete(keyPath); } catch { /* best effort */ }
            }
        }

        // Reproduces opening a keyfile-protected document that was sealed by a DIFFERENT session (as a
        // real .mwe on disk always is): the decrypt takes the re-derive path (SessionId mismatch), not
        // the fast path. The keyfile must still be loaded afterward (HasKeyfile + non-zero KeyfileHint)
        // so the status cue and Unload stay correct. This is the MW1 "keyfile drops after open" symptom.
        private static void KeyfilePersistsThroughRederive()
        {
            string keyPath = Path.Combine(Path.GetTempPath(), "MangoWriter-kr-" + Path.GetRandomFileName() + ".mwk");
            try
            {
                // Session A: load a keyfile, set a password, seal a blob.
                CryptoWrapper.ResetKeyfile();
                CryptoWrapper.GenKeyfile(keyPath);
                CryptoWrapper.LoadKeyfile(keyPath);
                byte[] hintA = (byte[])CryptoWrapper.KeyfileHint.Clone();
                CryptoWrapper.Password = Encoding.UTF8.GetBytes("rederive probe password");
                CryptoWrapper.DoUpdateFinalKey();
                byte[] blob = CryptoWrapper.Encrypt("payload");

                // Session B: a fresh open — reset, reload the same keyfile, re-enter the password,
                // re-derive. New random salt/session, so the blob's SessionId will not match.
                CryptoWrapper.Password = null!;
                CryptoWrapper.ResetKeyfile();
                CryptoWrapper.LoadKeyfile(keyPath);
                CryptoWrapper.Password = Encoding.UTF8.GetBytes("rederive probe password");
                CryptoWrapper.DoUpdateFinalKey();

                string back = CryptoWrapper.Decrypt(blob, out _);
                Check("re-derive open succeeds", back == "payload");
                Check("keyfile still loaded after re-derive open (HasKeyfile)", CryptoWrapper.HasKeyfile);
                Check("KeyfileHint still set after re-derive open",
                      CryptoWrapper.KeyfileHint != null && CryptoWrapper.KeyfileHint.SequenceEqual(hintA));
            }
            finally
            {
                CryptoWrapper.ResetKeyfile();
                try { File.Delete(keyPath); } catch { /* best effort */ }
            }
        }

        // The desktop-shortcut command-line parser (document + -k keyfile) must handle both argument
        // orders, a dangling -k, spaces in paths, and no/null arguments.
        private static void CommandLineParsing()
        {
            var a = CommandLineOptions.Parse(new[] { "C:\\docs\\Passwords.mwe", "-k", "C:\\keys\\Passwords.mwk" });
            Check("CLI: document before -k keyfile",
                  a.DocumentPath == "C:\\docs\\Passwords.mwe" && a.KeyfilePath == "C:\\keys\\Passwords.mwk");

            var b = CommandLineOptions.Parse(new[] { "-k", "C:\\keys\\Passwords.mwk", "C:\\docs\\Passwords.mwe" });
            Check("CLI: -k keyfile before document",
                  b.DocumentPath == "C:\\docs\\Passwords.mwe" && b.KeyfilePath == "C:\\keys\\Passwords.mwk");

            var c = CommandLineOptions.Parse(new[] { "C:\\docs\\Passwords.mwe" });
            Check("CLI: document only", c.DocumentPath == "C:\\docs\\Passwords.mwe" && c.KeyfilePath == null);

            var d = CommandLineOptions.Parse(new[] { "-k", "C:\\keys\\only.mwk" });
            Check("CLI: keyfile only", d.DocumentPath == null && d.KeyfilePath == "C:\\keys\\only.mwk");

            var e = CommandLineOptions.Parse(new[] { "-k" });
            Check("CLI: dangling -k is ignored", e.DocumentPath == null && e.KeyfilePath == null);

            var f = CommandLineOptions.Parse(System.Array.Empty<string>());
            Check("CLI: no arguments", f.DocumentPath == null && f.KeyfilePath == null);

            var g = CommandLineOptions.Parse(new[] { "C:\\my docs\\Pass words.mwe", "-k", "C:\\my keys\\k 1.mwk" });
            Check("CLI: paths with spaces (already de-quoted by the shell)",
                  g.DocumentPath == "C:\\my docs\\Pass words.mwe" && g.KeyfilePath == "C:\\my keys\\k 1.mwk");

            var h = CommandLineOptions.Parse(null);
            Check("CLI: null argv", h.DocumentPath == null && h.KeyfilePath == null);
        }

        // A credential change (password/keyfile) marks the document dirty until it is re-saved, so the
        // editor's Save re-encrypts with the new credentials (MW1's model, Phase 5b).
        private static void CredentialDirty()
        {
            CryptoWrapper.ResetKeyfile();
            CryptoWrapper.Password = Encoding.UTF8.GetBytes("pw for creds-dirty");
            CryptoWrapper.DoUpdateFinalKey();

            string path = Path.Combine(Path.GetTempPath(), "MangoWriter-cd-" + Path.GetRandomFileName() + ".mwe");
            try
            {
                var doc = MangoDocument.New();
                doc.Text = "content to re-seal";
                doc.SaveEncrypted(path);
                Check("a freshly saved document is clean", !doc.IsDirty);

                doc.MarkCredentialsChanged();
                Check("a credential change marks the document dirty (text unchanged)", doc.IsDirty);

                doc.SaveEncrypted(path);
                Check("re-saving clears the credential-dirty flag", !doc.IsDirty);
            }
            finally
            {
                try { File.Delete(path); } catch { /* best effort */ }
            }
        }

        // The clipboard "sidecar" (SecureClipboardBuffer): the in-process, key-independent plaintext store
        // that paste serves so MangoWriter never decodes its own clipboard blob. Core-only; the owner-token /
        // OS-clipboard glue lives in the UI and is covered by the Win32 format probe + manual smoke tests.
        private static void SecureClipboardSidecar()
        {
            using var buf = new SecureClipboardBuffer();

            Check("sidecar starts empty", !buf.HasValue && buf.GetString() is null);

            // Round-trip, including multi-byte UTF-8 (em dash, accented letters, a 4-byte emoji, tab, CRLF)
            // so the UTF-8 byte-count/encode path and surrogate pairs are exercised, not just ASCII.
            const string sample = "Façade — naïve coöperation \U0001F9F7\r\nsecond line\twith tab";
            buf.Set(sample);
            Check("sidecar reports a value after Set", buf.HasValue);
            Check("sidecar round-trips exact UTF-8 text", buf.GetString() == sample);

            // A second Set replaces the first with no residue.
            buf.Set("second value");
            Check("sidecar Set overwrites the prior value", buf.HasValue && buf.GetString() == "second value");

            // Empty / null input clears and leaves it empty.
            buf.Set(string.Empty);
            Check("sidecar Set(\"\") clears and stays empty", !buf.HasValue && buf.GetString() is null);
            buf.Set("x");
            buf.Set(null!);
            Check("sidecar Set(null) clears and stays empty", !buf.HasValue && buf.GetString() is null);

            // Clear empties; use-after-Clear is null; Clear is idempotent (no throw on a second call).
            buf.Set("to be cleared");
            buf.Clear();
            Check("sidecar is empty after Clear", !buf.HasValue && buf.GetString() is null);
            buf.Clear();
            Check("sidecar Clear is idempotent", !buf.HasValue);

            // A large value exercises SecureArray.Best()'s no-swap->pinned (and the plain-array) fallback
            // without crashing, and must still round-trip exactly — including a 4-byte char at the very end.
            string large = new string('A', 400_000) + "\U0001D11Etail";
            buf.Set(large);
            Check("sidecar round-trips a large (~400 KB) value", buf.HasValue && buf.GetString() == large);

            // Dispose scrubs and leaves the instance empty; the enclosing `using` disposes again (safe).
            buf.Dispose();
            Check("sidecar is empty after Dispose", !buf.HasValue && buf.GetString() is null);
        }

        private static void Check(string name, bool ok)
        {
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {name}");
            if (ok) _passed++; else _failed++;
        }
    }
}
