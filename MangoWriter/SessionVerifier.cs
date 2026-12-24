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

using System;
using System.Security.Cryptography;

namespace MangoWriter
{
    // Lets the session be re-verified after the password is wiped on lock (ported from MWS
    // PasswordVerifier). At lock time it seals a random probe with the current session key; at unlock
    // it re-keys with the candidate password and decrypts the probe. AES-GCM authentication means a
    // successful decrypt proves the key — and therefore the password (and keyfile) — is correct, so no
    // password or plaintext is ever retained.
    public sealed class SessionVerifier : IDisposable
    {
        private byte[]? _probe;

        private SessionVerifier(byte[] probe) => _probe = probe;

        // Must be called while the session key is established (HasPassword == true).
        public static SessionVerifier Create()
        {
            string plain = Convert.ToBase64String(RandomNumberGenerator.GetBytes(128));
            return new SessionVerifier(CryptoWrapper.Encrypt(plain));
        }

        // True iff the probe decrypts under the current session credentials.
        public bool Verify()
        {
            if (_probe is null || _probe.Length == 0) return false;
            try
            {
                _ = CryptoWrapper.Decrypt(_probe, out _);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void Dispose()
        {
            if (_probe != null) CryptographicOperations.ZeroMemory(_probe);
            _probe = null;
        }
    }
}
