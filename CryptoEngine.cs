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

using System.Security.Cryptography;
using System.Text;
namespace MangoWriter.Blob;

public class CryptoEngine
{
    private readonly byte[] _passwordBytes; // Pre-derived final key (password [+ keyfile] via KDF)

    public CryptoEngine(byte[] passwordBytes)
    {
        _passwordBytes = passwordBytes ?? throw new ArgumentNullException(nameof(passwordBytes));
        if (_passwordBytes.Length == 0)
            throw new ArgumentException("Password bytes cannot be empty.", nameof(passwordBytes));
    }

    // Blob format: [HEADER] + [AUTH TAG] + [CIPHERTEXT]
    // HEADER is constructed from CryptoBlobHeader and includes:
    //   [VERSION BYTE]            (1 byte)                  // V1, V2, V3 supported
    //   [FLAGS]                   (1 byte)                  // only serialized for V2+
    //   [KEYFILE HINT]            (4 bytes)
    //   [AES-GCM NONCE]           (12 bytes)
    //   [ARGON2 SALT]             (16 bytes)
    //   [PBKDF2 SALT]             (16 bytes)                // present in all versions; ignored for V3
    //   [SESSION ID]              (8 bytes)
    //   [AAD LENGTH]              (1 byte)
    //   [AAD]                     (0–255 bytes)
    public byte[] Encrypt(string plaintext, CryptoBlobHeader header)
    {
        if (string.IsNullOrEmpty(plaintext))
            throw new ArgumentException("Plaintext must not be null or empty.", nameof(plaintext));
        if (header == null)
            throw new ArgumentNullException(nameof(header));

        // Supported versions (header parser also enforces this; keep a guard here)
        if (header.Version != CryptoBlobHeader.VersionV1 &&
            header.Version != CryptoBlobHeader.VersionV2 &&
            header.Version != CryptoBlobHeader.VersionV3)
            throw new ArgumentException($"Unsupported header version: {header.Version}", nameof(header));

        if (header.KeyfileHint?.Length != CryptoConstants.KeyfileHintSize)
            throw new ArgumentException($"Keyfile hint must be {CryptoConstants.KeyfileHintSize} bytes.");
        if (header.Nonce?.Length != CryptoConstants.NonceSize)
            throw new ArgumentException($"Nonce must be {CryptoConstants.NonceSize} bytes.");
        if (header.Argon2Salt?.Length != CryptoConstants.SaltSize)
            throw new ArgumentException($"Argon2 salt must be {CryptoConstants.SaltSize} bytes.");
        if (header.Pbkdf2Salt?.Length != CryptoConstants.SaltSize)
            throw new ArgumentException($"PBKDF2 salt must be {CryptoConstants.SaltSize} bytes."); // present even in V3 (zeroes)
        if (header.SessionId?.Length != CryptoConstants.SessionIdSize)
            throw new ArgumentException($"Session ID must be {CryptoConstants.SessionIdSize} bytes.");

        // Default AAD if null
        byte[] aad = header.AAD ?? "MangoWriter"u8.ToArray();

        // Encrypt using pre-derived FinalKey (_passwordBytes)
        byte[] plainBytes = Encoding.UTF8.GetBytes(plaintext);
        byte[] cipher = new byte[plainBytes.Length];
        byte[] tag = new byte[CryptoConstants.TagSize];

        using var aes = new AesGcm(_passwordBytes, CryptoConstants.TagSize);
        aes.Encrypt(header.Nonce, plainBytes, cipher, tag, aad);

        // Ensure AAD is reflected in the header (if it was null)
        header.AAD = aad;

        // Build header
        byte[] headerBytes = header.ToBytes();

        // Output = [HEADER][TAG][CIPHERTEXT]
        byte[] output = new byte[headerBytes.Length + CryptoConstants.TagSize + cipher.Length];
        Buffer.BlockCopy(headerBytes, 0, output, 0, headerBytes.Length);
        Buffer.BlockCopy(tag, 0, output, headerBytes.Length, CryptoConstants.TagSize);
        Buffer.BlockCopy(cipher, 0, output, headerBytes.Length + CryptoConstants.TagSize, cipher.Length);

        return output;
    }

    // Decrypts a blob previously encrypted with CryptoEngine.Encrypt.
    // Expects input format: [HEADER][TAG][CIPHERTEXT]
    public string Decrypt(byte[] blob, CryptoBlobHeader header, out byte[] aad)
    {
        aad = Array.Empty<byte>();

        if (header == null)
            throw new ArgumentNullException(nameof(header));
        if (header.Version != CryptoBlobHeader.VersionV1 &&
            header.Version != CryptoBlobHeader.VersionV2 &&
            header.Version != CryptoBlobHeader.VersionV3)
            throw new ArgumentException($"Unsupported header version: {header.Version}", nameof(header));

        if (blob == null || blob.Length < header.TotalLength + CryptoConstants.TagSize)
            throw new ArgumentException("Blob is too short or null.", nameof(blob));

        byte[] nonce = header.Nonce ?? throw new ArgumentException("Header is missing nonce.");
        byte[] aadFromHeader = header.AAD ?? "MangoWriter"u8.ToArray();
        aad = aadFromHeader;

        // Calculate positions
        int headerLength = header.TotalLength;
        int tagOffset = headerLength;
        int cipherOffset = tagOffset + CryptoConstants.TagSize;
        int cipherLength = blob.Length - cipherOffset;
        if (cipherLength < 0)
            throw new InvalidDataException("Invalid blob: ciphertext length is negative.");

        byte[] tag = new byte[CryptoConstants.TagSize];
        byte[] cipher = new byte[cipherLength];
        byte[] plain = new byte[cipherLength];

        Buffer.BlockCopy(blob, tagOffset, tag, 0, CryptoConstants.TagSize);
        Buffer.BlockCopy(blob, cipherOffset, cipher, 0, cipherLength);

        using var aes = new AesGcm(_passwordBytes, CryptoConstants.TagSize);
        aes.Decrypt(nonce, cipher, tag, plain, aadFromHeader);

        return Encoding.UTF8.GetString(plain);
    }
}


