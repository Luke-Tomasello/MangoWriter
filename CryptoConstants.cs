/*
 * MangoWriter
 * Copyright (c) Tomasello Software
 * SPDX-License-Identifier: MIT
 */

namespace MangoWriter
{
    internal static class CryptoConstants
    {
        public const int KeyfileHintSize = 4;
        public const int NonceSize = 12;
        public const int SaltSize = 16;
        public const int SessionIdSize = 8;
        public const int AADLenSize = 1;
        public const int TagSize = 16; // AES-GCM standard tag size
        public const int KeySize = 32; // AES-256 key size in bytes
    }
}
