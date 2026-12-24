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

using Isopoh.Cryptography.SecureArray;
using System.Security.Cryptography;
using System.Text;

namespace MangoWriter
{
    /// <summary>
    /// Holds the plaintext of MangoWriter's last encrypted clipboard copy in page-locked, zero-on-dispose
    /// memory — the clipboard "sidecar". Paste reads this directly, so MangoWriter never decodes its own
    /// encrypted clipboard blob (instant, no Argon2 re-derive) and the value is key-independent: it survives
    /// a session lock/unlock and password/keyfile changes just like the editor's text, yet is scrubbed when
    /// replaced or disposed. Not thread-safe; drive it from the UI thread.
    /// </summary>
    public sealed class SecureClipboardBuffer : IDisposable
    {
        private SecureArray<byte>? _secure;   // preferred backing: pinned, best-effort no-swap, zeroed on dispose
        private byte[]? _fallback;            // used only if a secure allocation fails (e.g. an unusually large copy)
        private int _length;

        /// <summary>True when a value is stored.</summary>
        public bool HasValue => _length > 0;

        /// <summary>Replace the contents with the UTF-8 bytes of <paramref name="text"/>, zeroing any prior value.</summary>
        public void Set(string text)
        {
            Clear();
            if (string.IsNullOrEmpty(text))
                return;

            int n = Encoding.UTF8.GetByteCount(text);
            try
            {
                // Best() tries locked + pinned + zeroed, falling back to pinned + zeroed if the OS won't lock
                // (e.g. a large selection past the working-set lock quota).
                _secure = SecureArray<byte>.Best(n, SecureArray.DefaultCall);
                Encoding.UTF8.GetBytes(text, 0, text.Length, _secure.Buffer, 0);
            }
            catch
            {
                // Even pinned+zeroed allocation failed (rare). Fall back to a plain array we still zero on
                // Clear/Dispose: no weaker than the editor's own in-memory text buffer.
                _secure?.Dispose();
                _secure = null;
                _fallback = new byte[n];
                Encoding.UTF8.GetBytes(text, 0, text.Length, _fallback, 0);
            }
            _length = n;
        }

        /// <summary>The stored text, or null when empty. Materializes a managed string (unavoidable for a paste).</summary>
        public string? GetString()
        {
            if (_length == 0)
                return null;
            byte[] src = _secure?.Buffer ?? _fallback!;
            return Encoding.UTF8.GetString(src, 0, _length);
        }

        /// <summary>Zero and release any stored value.</summary>
        public void Clear()
        {
            _secure?.Dispose();   // zeroes the locked buffer
            _secure = null;
            if (_fallback != null)
            {
                CryptographicOperations.ZeroMemory(_fallback);
                _fallback = null;
            }
            _length = 0;
        }

        public void Dispose() => Clear();
    }
}
