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

// ExportService.cs
// UI-free document egress for the Export As... command (4b): plaintext (.txt) and WinZip AES-256
// encrypted .zip. Ported from the MWS ExportToEncryptedZip path onto the vendored SharpZipLib source.
// The password PROMPT and policy (non-empty, must differ from the session key) live in the app layer;
// Core only writes the bytes. PDF export (the Print-reusable layout path) lands in a sibling file (4b-2).

using System.Text;
using ICSharpCode.SharpZipLib.Zip;
using MangoWriter.Printing;

namespace MangoWriter
{
    public static class ExportService
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        // Write the document content verbatim as a plaintext file (UTF-8, no BOM).
        public static void ExportPlainText(string path, string content)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("Path must not be empty.", nameof(path));
            File.WriteAllText(path, content ?? string.Empty, Utf8NoBom);
        }

        // Write the document content as a single UTF-8 entry inside a WinZip AES-256 encrypted .zip.
        // A standard archive: 7-Zip / WinRAR open it with the same password. Deflated, then AES-encrypted.
        public static void ExportEncryptedZip(string zipPath, string entryName, string content, string password)
        {
            if (string.IsNullOrEmpty(zipPath)) throw new ArgumentException("Path must not be empty.", nameof(zipPath));
            if (string.IsNullOrEmpty(entryName)) throw new ArgumentException("Entry name must not be empty.", nameof(entryName));
            if (string.IsNullOrEmpty(password)) throw new ArgumentException("Password must not be empty.", nameof(password));

            using var fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write);
            using var zip = new ZipOutputStream(fs);
            zip.Password = password; // presence of a password + AESKeySize selects WinZip AES on the entry

            var entry = new ZipEntry(entryName)
            {
                AESKeySize = 256,
                CompressionMethod = CompressionMethod.Deflated,
                DateTime = DateTime.Now,
            };
            zip.PutNextEntry(entry);

            byte[] buffer = Utf8NoBom.GetBytes(content ?? string.Empty);
            zip.Write(buffer, 0, buffer.Length);
            zip.CloseEntry();
            zip.Finish();
        }

        // Render the document content to a PDF file via the shared layout path (DocumentPaginator +
        // PdfDocumentWriter). No added PDF dependency, Standard-14 WinAnsi; the same layout Print will reuse (4d).
        // Pass a PageLayout to control page size/margins/font/header/footer, or null for the Letter default.
        public static void ExportPdf(string path, string content, PageLayout? layout = null, string? documentName = null)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("Path must not be empty.", nameof(path));
            layout ??= new PageLayout();
            var pages = DocumentPaginator.Paginate(content ?? string.Empty, layout);
            byte[] pdf = PdfDocumentWriter.Write(pages, layout, documentName ?? string.Empty);
            File.WriteAllBytes(path, pdf);
        }
    }
}
