/*
 * MangoWriter
 * Copyright (c) Tomasello Software
 * SPDX-License-Identifier: MIT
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
