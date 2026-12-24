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

namespace MangoWriter
{
    // Regex cheat-sheet shown by RegexHelpDialog. Ported from MWS's embedded RtfDocs/RegEx_Generic.rtf
    // (rendered as plain text for Avalonia). Example names are neutral so the product ships no personal
    // data. The Redaction/Surname variants (MWS RegEx_Redaction / RegEx_Surnames) arrive with Phase 4d.
    internal static class RegexHelpText
    {
        public const string Generic =
@"Regex Basics Cheat Sheet

Character classes
  .            any character except newline
  \w \d \s     word, digit, whitespace
  \W \D \S     not word, digit, whitespace
  [abc]        any of a, b, or c
  [^abc]       not a, b, or c
  [a-g]        character between a and g

Anchors
  ^abc$        start / end of the string
  \b           word boundary

Escaped characters
  \. \* \\     literal dot, star, backslash
  \t \n \r     tab, linefeed, carriage return
  ©       unicode escaped ©

Groups & Lookaround
  (abc)        capture group
  \1           backreference to group 1
  (?:abc)      non-capturing group
  (?=abc)      positive lookahead
  (?!abc)      negative lookahead

Quantifiers & Alternation
  a* a+ a?     0 or more, 1 or more, 0 or 1
  a{5} a{2,}   exactly five, two or more
  a{1,3}       between one and three
  a*? a{2,}?   match as few as possible (lazy)
  ab|cd        match 'ab' or 'cd'

Tip: MangoWriter handles the whole-word and case options for you; you usually do not
need inline flags like (?i) or \b yourself.


Handy Regex Snippets

(These are core patterns; MangoWriter handles whole-word and case options.)

1) 2-3 word name ending with a specific surname
   \b(?-i:[A-Z][a-z]+)(?:\s+(?-i:(?:[A-Z]\.|[A-Z][a-z]+)))?\s+(?i:Smith)\b

2) Alternates (either/or, simple name list)
   john smith|jane doe|acme corp

3) Bates number (letters + 6-8 digits)
   \b[A-Z]{2,4}\d{6,8}\b

4) Bates with specific prefixes (e.g., ACME, ABC)
   \b(?:ACME|ABC)\d{6}\b

5) Docket / case no. (generic style)
   \b\d{2,4}-[A-Z]{1,4}-\d{1,6}\b

6) Dates (Month word + day [, year])
   (?i:(Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec))[a-z]*\s+\d{1,2}(?:,\s*\d{2,4})?

7) Dollar amounts (with commas, optional cents)
   \$\s?\d{1,3}(?:,\d{3})*(?:\.\d{2})?

8) Emails
   \b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,63}\b

9) US phone numbers
   \b(?:\+?1[\s.-]?)?(?:\(\d{3}\)\s?|\d{3}[\s.-])\d{3}[\s.-]\d{4}\b

10) Between markers (non-greedy, spans lines)
   (?s)(?<=BEGIN CONFIDENTIAL).*?(?=END CONFIDENTIAL)
";
    }
}
