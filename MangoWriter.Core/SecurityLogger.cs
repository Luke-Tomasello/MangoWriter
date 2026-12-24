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
    using System;
    using System.IO;
    using System.Text;

    public static class SecurityLogger
    {
        private static readonly string LogDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MangoWriter", "Logs");

        private static readonly string LogFilePath = Path.Combine(LogDirectory, "Security.log");

        static SecurityLogger()
        {
            try
            {
                Directory.CreateDirectory(LogDirectory);
            }
            catch
            {
                // Silently fail – logging is non-critical
            }
        }

        public static void Log(string message, string category = "General", string documentName = null)
        {
            try
            {
                var timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                var sb = new StringBuilder();
                sb.Append("[").Append(timestamp).Append("] ");
                sb.Append("[").Append(category).Append("] ");

                if (!string.IsNullOrWhiteSpace(documentName))
                    sb.Append("Document: ").Append(documentName).Append(" | ");

                sb.Append(message);

                File.AppendAllText(LogFilePath, sb.ToString() + Environment.NewLine);
            }
            catch
            {
                // Silent fail – do not block user action
            }
        }
    }

}
