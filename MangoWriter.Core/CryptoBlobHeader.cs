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

using MangoWriter.Errors;

namespace MangoWriter.Blob
{

    using System;
    using System.IO;

    public sealed class CryptoBlobHeader
    {
        // ---- Versions ----
        public const byte VersionV1 = 0x01;        // legacy (no Flags)
        public const byte VersionV2 = 0x02;        // adds 1-byte Flags
        public const byte VersionV3 = 0x03;        // same layout as V2 (Flags present)
        public const byte CurrentVersion = VersionV3;

        // ---- Fixed sizes ----
        public const int KeyfileHintSize = 4;
        public const int NonceSize = 12;
        public const int SaltSize = 16;
        public const int SessionIdSize = 8;
        public const int AADLenSize = 1;           // 1-byte length, 0..255

        // ---- Flags (v2+) ----
        public const byte Flag_CasePreserved = 0x01;      // password is case-preserving (“v5-compatible”)

        // ---- Fields ----
        public byte Version { get; set; } = CurrentVersion;
        public byte Flags { get; set; } = 0x00;     // only serialized for v2+

        public byte[] KeyfileHint { get; set; } = new byte[KeyfileHintSize];
        public byte[] Nonce { get; set; } = new byte[NonceSize];
        public byte[] Argon2Salt { get; set; } = new byte[SaltSize];
        public byte[] Pbkdf2Salt { get; set; } = new byte[SaltSize];
        public byte[] SessionId { get; set; } = new byte[SessionIdSize];
        public byte[] AAD { get; set; } = Array.Empty<byte>(); // arbitrary AAD (0..255 bytes)

        public bool IsCasePreserved
        {
            get => (Flags & Flag_CasePreserved) != 0;
            set => Flags = value ? (byte)(Flags | Flag_CasePreserved) : (byte)(Flags & ~Flag_CasePreserved);
        }

        // ---- Length helpers ----
        public static int MinimumLengthV1 =>
            1 /*Version*/ + KeyfileHintSize + NonceSize + SaltSize + SaltSize + SessionIdSize + AADLenSize;

        public static int MinimumLengthV2 =>
            1 /*Version*/ + 1 /*Flags*/ + KeyfileHintSize + NonceSize + SaltSize + SaltSize + SessionIdSize + AADLenSize;

        public int BaseLength =>
            (Version == VersionV2 || Version == VersionV3 ? MinimumLengthV2 : MinimumLengthV1);

        public int TotalLength => BaseLength + (AAD?.Length ?? 0);

        // ---- Serialize ----
        public byte[] ToBytes()
        {
            var aadLen = (byte)((AAD?.Length) ?? 0);
            if (aadLen != (AAD?.Length ?? 0)) throw new InvalidOperationException("AAD too long (must be ≤ 255 bytes).");

            // Ensure arrays are correct size (defensive)
            EnsureExactLength(KeyfileHint, KeyfileHintSize, nameof(KeyfileHint));
            EnsureExactLength(Nonce, NonceSize, nameof(Nonce));
            EnsureExactLength(Argon2Salt, SaltSize, nameof(Argon2Salt));
            EnsureExactLength(Pbkdf2Salt, SaltSize, nameof(Pbkdf2Salt));
            EnsureExactLength(SessionId, SessionIdSize, nameof(SessionId));

            var buf = new byte[TotalLength];
            int o = 0;
            buf[o++] = Version;
            if (Version == VersionV2 || Version == VersionV3)
                buf[o++] = Flags;

            Buffer.BlockCopy(KeyfileHint, 0, buf, o, KeyfileHintSize); o += KeyfileHintSize;
            Buffer.BlockCopy(Nonce, 0, buf, o, NonceSize); o += NonceSize;
            Buffer.BlockCopy(Argon2Salt, 0, buf, o, SaltSize); o += SaltSize;
            Buffer.BlockCopy(Pbkdf2Salt, 0, buf, o, SaltSize); o += SaltSize;
            Buffer.BlockCopy(SessionId, 0, buf, o, SessionIdSize); o += SessionIdSize;

            buf[o++] = aadLen;
            if (aadLen > 0)
                Buffer.BlockCopy(AAD!, 0, buf, o, aadLen);

            return buf;
        }

        // ---- Parse ----
        public static CryptoBlobHeader Parse(byte[] blob)
        {
            if (blob == null || blob.Length < 1)
                throw new InvalidDataException("Blob too short.");

            int o = 0;
            var h = new CryptoBlobHeader
            {
                Version = blob[o++]
            };

            int minLen;
            if (h.Version == VersionV1)
            {
                minLen = MinimumLengthV1;
            }
            else if (h.Version == VersionV2 || h.Version == VersionV3)
            {
                if (blob.Length < 2) throw new InvalidDataException("Blob too short for flags.");
                h.Flags = blob[o++];
                minLen = MinimumLengthV2;
            }
            else
            {
                throw new MwException(MwErrorCode.UnsupportedVersion, $"Unsupported blob version: {h.Version}");
            }

            if (blob.Length < minLen)
                throw new InvalidDataException("Blob too short to contain a valid header.");

            h.KeyfileHint = new byte[KeyfileHintSize];
            Buffer.BlockCopy(blob, o, h.KeyfileHint, 0, KeyfileHintSize); o += KeyfileHintSize;

            h.Nonce = new byte[NonceSize];
            Buffer.BlockCopy(blob, o, h.Nonce, 0, NonceSize); o += NonceSize;

            h.Argon2Salt = new byte[SaltSize];
            Buffer.BlockCopy(blob, o, h.Argon2Salt, 0, SaltSize); o += SaltSize;

            h.Pbkdf2Salt = new byte[SaltSize];
            Buffer.BlockCopy(blob, o, h.Pbkdf2Salt, 0, SaltSize); o += SaltSize;

            h.SessionId = new byte[SessionIdSize];
            Buffer.BlockCopy(blob, o, h.SessionId, 0, SessionIdSize); o += SessionIdSize;

            if (o >= blob.Length)
                throw new InvalidDataException("Missing AAD length.");

            int aadLen = blob[o++];
            if (aadLen < 0 || o + aadLen > blob.Length)
                throw new InvalidDataException("AAD truncated.");

            if (aadLen > 0)
            {
                h.AAD = new byte[aadLen];
                Buffer.BlockCopy(blob, o, h.AAD, 0, aadLen);
            }
            else
            {
                h.AAD = Array.Empty<byte>();
            }

            return h;
        }

        // ---- Helpers ----
        private static void EnsureExactLength(byte[] arr, int expected, string name)
        {
            if (arr == null || arr.Length != expected)
                throw new InvalidOperationException($"{name} must be exactly {expected} bytes.");
        }
    }



}
