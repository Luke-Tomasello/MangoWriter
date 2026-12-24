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

using System.IO;
using MangoWriter.Blob;

namespace MangoWriter
{
    /// <summary>
    /// The document the editor works on: its text, the file it is bound to (if any), and whether it
    /// has unsaved changes. Deliberately UI-agnostic — no editor control, no dialogs, no Avalonia — so
    /// the same model serves the Avalonia shell today and anything else later. Phase 2 handles plain
    /// text; encrypted (.mwe) open/save is layered on in Phase 3.
    /// </summary>
    public sealed class MangoDocument
    {
        private string _text = string.Empty;
        private string _savedText = string.Empty;  // text as of the last open/save, for dirty tracking
        private string? _label;                     // in-memory title (e.g. "Tutorial"), when there is no file

        /// <summary>Full path of the bound file, or null for a new untitled document.</summary>
        public string? FilePath { get; private set; }

        /// <summary>The editable text. Never null.</summary>
        public string Text
        {
            get => _text;
            set => _text = value ?? string.Empty;
        }

        /// <summary>File name for window titles, a label for in-memory docs (Tutorial / What's New), or
        /// "Untitled" when the document has neither a file nor a label.</summary>
        public string DisplayName => FilePath is not null ? Path.GetFileName(FilePath) : _label ?? "Untitled";

        // Set when the session credentials (password/keyfile) have changed but the file has not yet been
        // re-sealed with them. Makes the document dirty so a Save re-encrypts it, matching MW1.
        private bool _credentialsDirty;

        /// <summary>
        /// True when the text differs from the last opened/saved state, or the credentials have changed
        /// since the last save (a pending re-seal).
        /// </summary>
        public bool IsDirty =>
            _credentialsDirty || !string.Equals(_text, _savedText, StringComparison.Ordinal);

        /// <summary>
        /// Mark that the session credentials changed, so the document is dirty until it is saved (which
        /// re-encrypts it with the new password/keyfile). The text itself is unaffected.
        /// </summary>
        public void MarkCredentialsChanged() => _credentialsDirty = true;

        /// <summary>A fresh, empty, untitled document.</summary>
        public static MangoDocument New() => new();

        /// <summary>The file extension MangoWriter uses for encrypted documents.</summary>
        public const string EncryptedExtension = ".mwe";

        /// <summary>True when the path names an encrypted (.mwe) document.</summary>
        public static bool IsEncryptedPath(string path) =>
            string.Equals(Path.GetExtension(path), EncryptedExtension, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Peek an encrypted file's header to decide whether it was sealed with a keyfile (a non-zero
        /// KeyfileHint). Lets the UI prompt for the keyfile up front instead of relying on a failed-open
        /// error. Best-effort: an unreadable or malformed file returns false.
        /// </summary>
        public static bool NeedsKeyfile(string path)
        {
            try
            {
                var header = CryptoBlobHeader.Parse(File.ReadAllBytes(path));
                byte[] hint = header.KeyfileHint;
                return hint is { Length: CryptoBlobHeader.KeyfileHintSize }
                       && (hint[0] | hint[1] | hint[2] | hint[3]) != 0;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Open a plain-text file as a document. I/O errors propagate to the caller.</summary>
        public static MangoDocument OpenPlainText(string path)
        {
            string text = File.ReadAllText(path);
            return new MangoDocument
            {
                _text = text,
                _savedText = text,
                FilePath = Path.GetFullPath(path),
            };
        }

        /// <summary>
        /// Import a plain text file: load its contents into a fresh, untitled document that is already
        /// dirty. The file on disk is not bound — MangoWriter never writes plain text back — so the only
        /// way to persist the imported text is a new encrypted (.mwe) document via Save As.
        /// </summary>
        public static MangoDocument ImportPlainText(string path)
        {
            var doc = New();
            doc.Text = File.ReadAllText(path);
            return doc; // FilePath stays null (Untitled); Text != savedText, so IsDirty is true
        }

        /// <summary>
        /// An in-memory document shown under a label (e.g. "Tutorial", "What's New"), with no bound file.
        /// It starts clean (so it won't prompt to save on its own); editing it makes it dirty, and the only
        /// way to persist it is a new encrypted (.mwe) document via Save As.
        /// </summary>
        public static MangoDocument FromText(string label, string text)
        {
            var doc = New();
            doc._label = label;
            doc.Text = text;
            doc.MarkClean();
            return doc;
        }

        /// <summary>
        /// Open an encrypted (.mwe) document. The caller must first key the engine — set
        /// CryptoWrapper.Password and call CryptoWrapper.DoUpdateFinalKey — so a wrong password or a
        /// tampered file surfaces here as a cryptographic/MwException for the caller to report.
        /// </summary>
        public static MangoDocument OpenEncrypted(string path)
        {
            byte[] blob = File.ReadAllBytes(path);
            string text = CryptoWrapper.Decrypt(blob, out _) ?? string.Empty;
            return new MangoDocument
            {
                _text = text,
                _savedText = text,
                FilePath = Path.GetFullPath(path),
            };
        }

        /// <summary>Write the current text to <paramref name="path"/> as plain UTF-8 and bind to it.</summary>
        public void SavePlainText(string path)
        {
            File.WriteAllText(path, _text);
            FilePath = Path.GetFullPath(path);
            MarkClean();
        }

        /// <summary>
        /// Encrypt the current text with the keyed engine (CryptoWrapper) and write it to
        /// <paramref name="path"/> as a .mwe blob, then bind to it. The engine must already be keyed.
        /// </summary>
        public void SaveEncrypted(string path)
        {
            byte[] blob = CryptoWrapper.Encrypt(_text);
            File.WriteAllBytes(path, blob);
            FilePath = Path.GetFullPath(path);
            MarkClean();
        }

        /// <summary>Treat the current text and credentials as the clean baseline (no unsaved changes).</summary>
        public void MarkClean()
        {
            _savedText = _text;
            _credentialsDirty = false;
        }
    }
}
