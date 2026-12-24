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

// The pure, UI-free members of the Windows edition's Utilities.Utilities class, lifted into
// MangoWriter.Core. Only the engine-relevant helpers live here (byte-buffer zeroing used throughout
// the crypto, and the whitespace canonicalizer used at text ingress). The UI members that shared the
// original class — PromptForPassword, GetModeFromOptions (search-dialog option mapping), DoEvents and
// the like — stay in the app, so this class is defined ONCE, here, and both Core and the app bind to it.

using System.Security.Cryptography;
using System.Text;

namespace Utilities
{
    public class Utilities
    {
        /// <summary>
        /// Canonicalizes “weird” whitespace to make downstream regex/tokenization stable.
        /// </summary>
        /// <param name="s">Arbitrary input text (null or empty allowed).</param>
        /// <returns>
        /// A new string where:
        ///  • All line breaks (CRLF, CR, LF, VT, FF, NEL, LS, PS) are normalized to '\n'.
        ///  • All Unicode space separators (e.g., NBSP, en/figure/thin spaces, 202F/205F/3000) are mapped to ASCII space ' '.
        /// Tabs are preserved. No trimming or collapsing is performed; only CRLF→'\n' and Unicode-space→' ' substitutions occur.
        /// The function is idempotent: calling it multiple times yields the same result.
        /// </returns>
        /// <remarks>
        /// Apply at ingress points (keyboard, clipboard, file I/O) to eliminate invisible chars that break lookarounds/boundaries,
        /// reduce tail ambiguity (e.g., `[ \t]*\n`), and prevent flaky matches. Runs in O(n) with a single StringBuilder allocation.
        /// </remarks>
        public static string NormalizeNewlinesAndSpaces(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                // CRLF → \n
                if (c == '\r')
                {
                    if (i + 1 < s.Length && s[i + 1] == '\n') i++;
                    sb.Append('\n');
                    continue;
                }
                // lone CR, VT, FF, NEL, LS, PS → \n
                if (c == '\n' || c == '\u000B' || c == '\u000C' || c == '\u0085' || c == '\u2028' || c == '\u2029')
                {
                    sb.Append('\n');
                    continue;
                }
                // Unicode spaces → ASCII space
                if (c == ' ' || c == ' ' || (c >= ' ' && c <= ' ') || c == ' ' || c == ' ' || c == '　')
                {
                    sb.Append(' ');
                    continue;
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Securely clears the memory of one or more byte arrays by setting all their elements to zero.
        /// This helps prevent sensitive data from lingering in memory after it's no longer needed,
        /// reducing the risk of memory-dump attacks.
        /// </summary>
        /// <param name="buffers">A variable number of byte arrays to clear.</param>
        public static void ClearBuffers(params byte[][] buffers)
        {
            // Check if the params array itself is null or empty
            if (buffers == null || buffers.Length == 0)
            {
                return;
            }

            // Iterate through each byte array provided
            foreach (byte[] buffer in buffers)
            {
                // Ensure the individual buffer is not null before attempting to clear it
                if (buffer != null)
                {
                    // Clear the buffer by setting all its elements to zero
                    CryptographicOperations.ZeroMemory(buffer);
                }
            }
        }
    }
}
