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
    /// <summary>
    /// Parses MangoWriter's command line for the common desktop-shortcut form:
    /// <c>MangoWriter.exe "C:\...\doc.mwe" -k "C:\...\doc.mwk"</c>. The first non-flag argument is the
    /// document to open; <c>-k &lt;path&gt;</c> preloads the keyfile (loaded before the document so the
    /// open finds a matching keyfile and only needs the password). This is pure and filesystem-free so
    /// it can be unit tested; the caller validates that the paths exist at open time.
    /// </summary>
    public sealed class CommandLineOptions
    {
        public string? DocumentPath { get; }
        public string? KeyfilePath { get; }

        public CommandLineOptions(string? documentPath, string? keyfilePath)
        {
            DocumentPath = documentPath;
            KeyfilePath = keyfilePath;
        }

        public static CommandLineOptions Parse(string[]? args)
        {
            string? document = null;
            string? keyfile = null;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (string.IsNullOrEmpty(a))
                        continue;

                    if (a == "-k")
                    {
                        // Keyfile path is the next token (ignored if -k is dangling).
                        if (i + 1 < args.Length)
                            keyfile = args[++i];
                    }
                    else if (document == null && !a.StartsWith("-"))
                    {
                        document = a;
                    }
                    // Any other token (unknown flag, extra path) is ignored.
                }
            }

            return new CommandLineOptions(document, keyfile);
        }
    }
}
