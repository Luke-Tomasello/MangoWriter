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

using Isopoh.Cryptography.Argon2;
using Isopoh.Cryptography.SecureArray;
using MangoWriter.Blob;
using MangoWriter.Errors;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using static Utilities.Utilities;

namespace MangoWriter
{
    public static class CryptoWrapper
    {
        private const int KeyfileByteSize = 128; // The desired size of the keyfile
        private static byte[] PBKDF2Salt { get; set; }              // 16 bytes - salt for PBKDF2 (zeroed for V3)
        private static byte[] Argon2Salt { get; set; }              // 16 bytes - salt for Argon2

        // Legacy only (V1/V2 read path)
        private const int LegacyPbkdf2Iterations = 310_000;

        private static byte[] AesAAD { get; set; }                  // Optional additional authenticated data
        private static byte[] SessionBytes { get; set; }            // 8 bytes - identify this session

        // DO NOT USE DIRECTLY — always go through Password/Keyfile/FinalKey properties.
        // Accessing .Buffer here bypasses zeroing semantics and breaks invariants.
        private static SecureArray<byte> _secureFinalKeyBytes;
        private static SecureArray<byte> _securePasswordBytes;
        private static SecureArray<byte> _secureKeyfileBytes;

        // Public static property that exposes the password as a byte[]
        public static byte[] Password
        {
            get => _securePasswordBytes?.Buffer.Clone() as byte[];
            set
            {
                _securePasswordBytes?.Dispose();
                _securePasswordBytes = null;

                if (value == null || value.Length == 0)
                {
                    _securePasswordBytes = null;
                    CryptoWrapper.UpdateFinalKey();
                }
                else
                {
                    _securePasswordBytes = new SecureArray<byte>(value.Length);
                    Buffer.BlockCopy(value, 0, _securePasswordBytes.Buffer, 0, value.Length);
                    ClearBuffers(value);
                    CryptoWrapper.UpdateFinalKey();
                }
            }
        }

        // public static property that exposes the keyfile bytes
        public static byte[] Keyfile
        {
            get => _secureKeyfileBytes?.Buffer.Clone() as byte[];
            set
            {
                _secureKeyfileBytes?.Dispose();
                _secureKeyfileBytes = null;

                if (value == null || value.Length == 0)
                {
                    _secureKeyfileBytes = null;
                    CryptoWrapper.UpdateFinalKey();
                }
                else
                {
                    _secureKeyfileBytes = new SecureArray<byte>(value.Length);
                    Array.Copy(value, _secureKeyfileBytes.Buffer, value.Length);
                    ClearBuffers(value);
                    CryptoWrapper.UpdateFinalKey();
                }
            }
        }

        // private static property that exposes the final derived key
        private static byte[] FinalKey
        {
            get => _secureFinalKeyBytes?.Buffer.Clone() as byte[];
            set
            {
                _secureFinalKeyBytes?.Dispose();
                _secureFinalKeyBytes = null;

                if (value == null || value.Length == 0)
                {
                    _secureFinalKeyBytes = null;
                }
                else
                {
                    _secureFinalKeyBytes = new SecureArray<byte>(value.Length);
                    Array.Copy(value, _secureFinalKeyBytes.Buffer, value.Length);
                    ClearBuffers(value);
                }
            }
        }

        private static readonly byte[] EmptyHint = new byte[4]; // implicitly [0,0,0,0]
        public static byte[] KeyfileHint { get; set; } = EmptyHint;
        public static byte[] KeyfileName { get; set; } = null;

        public static event Action FinalKeyUpdating;
        public static event Action FinalKeyUpdated;

        public static bool HasPassword =>
            _securePasswordBytes != null &&
            _securePasswordBytes.Buffer != null &&
            _securePasswordBytes.Buffer.Length > 0;

        public static bool HasKeyfile =>
            _secureKeyfileBytes != null &&
            _secureKeyfileBytes.Buffer != null &&
            _secureKeyfileBytes.Buffer.Length > 0;

        public static bool HasSessionKey =>
            _secureFinalKeyBytes != null &&
            _secureFinalKeyBytes.Buffer != null &&
            _secureFinalKeyBytes.Buffer.Length > 0;

        /// <summary>
        /// Triggers a UI-aware re-derive of FinalKey when creds change.
        /// </summary>
        private static void UpdateFinalKey()
        {
            if (!HasPassword)
            {
                FinalKey = null;
                return;
            }

            FinalKeyUpdating?.Invoke();
            // (portable Core) The WinForms edition called Application.DoEvents() here to repaint
            // its lock overlay before the Argon2 derive. Removed for the cross-platform engine:
            // the UI runs the derive off the UI thread and uses the FinalKeyUpdating /
            // FinalKeyUpdated events to drive its overlay, so pumping a message loop from Core is
            // neither needed nor correct.
        }

        // Reentrancy guard
        private static int _isDeriving; // 0/1

        public static void DoUpdateFinalKey()
        {
            if (Interlocked.Exchange(ref _isDeriving, 1) == 1) return;
            try
            {
                if (!HasPassword)
                {
                    FinalKey = null;
                    return;
                }

                Argon2Salt = RandomNumberGenerator.GetBytes(CryptoConstants.SaltSize);
                SessionBytes = RandomNumberGenerator.GetBytes(CryptoConstants.SessionIdSize);
                AesAAD = "MangoWriter"u8.ToArray();

                // For V3 we still carry a PBKDF2 salt in the header (layout invariant), but we don't use it.
                if (CryptoBlobHeader.CurrentVersion == CryptoBlobHeader.VersionV3)
                    PBKDF2Salt = new byte[CryptoConstants.SaltSize]; // all zeros for V3
                else
                    PBKDF2Salt = RandomNumberGenerator.GetBytes(CryptoConstants.SaltSize);

                // Borrow a clone of the password bytes for Argon2, then wipe it
                var pwd = Password;
                var config = GetArgon2Config(pwd, Argon2Salt);
                var hasher = new Argon2(config);
                var argon2Hash = hasher.Hash();
                ClearBuffers(pwd);

                var blended = BlendWithKeyfile(argon2Hash);

                byte[] derived;
                if (CryptoBlobHeader.CurrentVersion == CryptoBlobHeader.VersionV3)
                {
                    // V3: Argon2 (+ keyfile) → HKDF-SHA256 (salt = Argon2Salt, info = "MW:v3") → 32 bytes
                    derived = HkdfSha256(blended, Argon2Salt, "MW:v3"u8.ToArray(), CryptoConstants.KeySize);
                }
                else
                {
                    // Legacy V1/V2: Argon2 (+ keyfile) → PBKDF2
                    derived = DeriveKeyPbkdf2(blended, PBKDF2Salt, LegacyPbkdf2Iterations);
                }

                FinalKey = derived; // setter secures/zeroizes
                ClearBuffers(blended, derived);
                argon2Hash.Dispose();
            }
            catch (Exception e)
            {
                Console.WriteLine(e);
                throw;
            }
            finally
            {
                _isDeriving = 0;
                FinalKeyUpdated?.Invoke();
            }
        }

        // ---- Legacy PBKDF2 derive (used for V1/V2 only) ----
        private static byte[] DeriveKeyPbkdf2(byte[] blended, byte[] salt, int iterations)
        {
            using var pbkdf2 = new Rfc2898DeriveBytes(blended, salt, iterations, HashAlgorithmName.SHA256);
            return pbkdf2.GetBytes(CryptoConstants.KeySize);
        }

        // ---- HKDF-SHA256 (RFC 5869) for V3 key expansion ----
        private static byte[] HkdfSha256(byte[] ikm, byte[] salt, byte[] info, int length)
        {
            // Extract
            byte[] prk;
            using (var hmac = new HMACSHA256(salt ?? Array.Empty<byte>()))
                prk = hmac.ComputeHash(ikm);

            // Expand
            var t = Array.Empty<byte>();
            var okm = new byte[length];
            int offset = 0;
            byte counter = 1;

            while (offset < length)
            {
                using var hmac = new HMACSHA256(prk);
                hmac.TransformBlock(t, 0, t.Length, null, 0);
                if (info != null && info.Length > 0)
                    hmac.TransformBlock(info, 0, info.Length, null, 0);
                hmac.TransformFinalBlock(new[] { counter }, 0, 1);

                t = hmac.Hash;
                int toCopy = Math.Min(t.Length, length - offset);
                Buffer.BlockCopy(t, 0, okm, offset, toCopy);
                offset += toCopy;
                counter++;
            }

            ClearBuffers(prk, t);
            return okm;
        }

        /// <summary>
        /// Combines Argon2 output and optional keyfile bytes into a single blended array.
        /// </summary>
        private static byte[] BlendWithKeyfile(SecureArray<byte> argon2Hash)
        {
            if (argon2Hash == null || argon2Hash.Buffer.Length == 0)
                throw new ArgumentException("Argon2 hash must not be null or empty.", nameof(argon2Hash));

            var kf = Keyfile;
            if (kf != null && kf.Length > 0)
            {
                var blended = new byte[argon2Hash.Buffer.Length + kf.Length];
                Buffer.BlockCopy(argon2Hash.Buffer, 0, blended, 0, argon2Hash.Buffer.Length);
                Buffer.BlockCopy(kf, 0, blended, argon2Hash.Buffer.Length, kf.Length);
                ClearBuffers(kf);
                return blended;
            }
            else
            {
                return (byte[])argon2Hash.Buffer.Clone();
            }
        }

        public static bool PasswordVerify() => !HasPassword;

        public static byte[] Encrypt(string text) => EncryptInternal(text);

        public static string Decrypt(byte[] encryptedData, out byte[] aad) =>
            DecryptInternal(encryptedData, out aad);

        // --- Internal Encryption and Decryption Logic ---

        private static byte[] EncryptInternal(string text)
        {
            if (string.IsNullOrEmpty(text))
                throw new ArgumentException("Text to encrypt must not be null or empty.", nameof(text));

            if (FinalKey == null)
                throw new InvalidOperationException("FinalKey is not initialized. Set Password and optionally Keyfile first.");

            if (PBKDF2Salt == null || Argon2Salt == null)
                throw new InvalidOperationException("Key derivation salts are missing. Ensure DoUpdateFinalKey was called.");

            var finalKey = FinalKey;
            byte[] aad = AesAAD ?? "MangoWriter"u8.ToArray();

            var cbh = new CryptoBlobHeader
            {
                Version = CryptoBlobHeader.CurrentVersion,  // V3 for new saves
                IsCasePreserved = true,
                KeyfileHint = KeyfileHint,
                Nonce = RandomNumberGenerator.GetBytes(CryptoBlobHeader.NonceSize),
                Argon2Salt = Argon2Salt,
                Pbkdf2Salt = PBKDF2Salt,                    // zeroes for V3, random for V1/V2
                SessionId = SessionBytes,
                AAD = aad
            };

            var cgm = new CryptoEngine(finalKey);
            byte[] encrypted = cgm.Encrypt(text, cbh);

            ClearBuffers(finalKey);
            return encrypted;
        }

        /// <summary>
        /// Decrypts a MangoWriter crypto blob and returns the plaintext.
        /// </summary>
        private static string DecryptInternal(byte[] encryptedData, out byte[] aad)
        {
            aad = Array.Empty<byte>();
            if (encryptedData == null || encryptedData.Length == 0)
                return null;

            // 1) Parse header
            var cbh = CryptoBlobHeader.Parse(encryptedData);
            Debug.WriteLine($"[Decrypt] Header v={cbh.Version}" +
                            ((cbh.Version == CryptoBlobHeader.VersionV2 || cbh.Version == CryptoBlobHeader.VersionV3)
                                ? $" flags=0x{cbh.Flags:X2}" : ""));

            // 2) Validate KeyfileHint (throws if mismatch)
            VerifyKeyfileHint(cbh);

            // 3) Ensure password exists
            if (!HasPassword)
                throw new InvalidOperationException("Password is not set.");

            // Try a single decrypt with the provided finalKey bytes
            static string TryDecryptOnce(byte[] finalKey, byte[] encrypted, CryptoBlobHeader h, out byte[] outAad)
            {
                var cgm = new CryptoEngine(finalKey);
                var plain = cgm.Decrypt(encrypted, h, out outAad);
                return plain;
            }

            bool allowLowercaseRetry = (cbh.Version == CryptoBlobHeader.VersionV1); // v1 only
#if DEBUG
            bool sidMatch = SessionBytes != null && cbh.SessionId.SequenceEqual(SessionBytes);
            bool hasFK = FinalKey != null;
            Debug.WriteLine($"[Decrypt] allowLowercaseRetry={allowLowercaseRetry}  sidMatch={sidMatch}  hasFinalKey={hasFK}");
#endif
            byte[] finalKey = null;
            byte[] pwd = null;
            try
            {
                // 4) Fast path: reuse session key if SessionId matches
                if (SessionBytes != null && cbh.SessionId.SequenceEqual(SessionBytes) && FinalKey != null)
                {
                    Debug.WriteLine("[Decrypt] FAST PATH: using cached FinalKey");
                    finalKey = FinalKey;
                    try
                    {
                        var decrypted = TryDecryptOnce(finalKey, encryptedData, cbh, out aad);
                        Debug.WriteLine("[Decrypt] FAST PATH: success");
                        return decrypted;
                    }
                    catch (CryptographicException)
                    {
                        Debug.WriteLine("[Decrypt] FAST PATH: auth failed; falling back to derive");
                        ClearBuffers(finalKey);
                        finalKey = null;
                    }
                }

                // 5) Compute FinalKey (as-typed), try decrypt
                Debug.WriteLine("[Decrypt] DERIVE (as-typed)");
                pwd = Password; // deep clone
                finalKey = DeriveFinalKey(pwd, cbh);
                try
                {
                    var decrypted = TryDecryptOnce(finalKey, encryptedData, cbh, out aad);
                    Debug.WriteLine("[Decrypt] DERIVE (as-typed): success");
                    if (aad != null && aad.Length > 0)
                    {
                        string aadString = Encoding.UTF8.GetString(aad);
                        if (aadString != "MangoWriter")
                            throw new InvalidOperationException("Invalid AAD data. Expected 'MangoWriter'.");
                    }
                    return decrypted;
                }
                catch (CryptographicException) when (allowLowercaseRetry && HasUppercaseUtf8(pwd))
                {
                    // 5b) Legacy v1 compatibility: retry once with lowercase-invariant password
                    Debug.WriteLine("[Decrypt] DERIVE (as-typed): auth failed; attempting v1 LOWERCASE fallback");
                    ClearBuffers(finalKey);
                    finalKey = null;

                    byte[] lower = null;
                    try
                    {
                        lower = ToLowerInvariantUtf8(pwd);
                        Debug.WriteLine("[Decrypt] V1 FALLBACK: deriving with lower-cased password");

                        finalKey = DeriveFinalKey(lower, cbh);

                        var decrypted = TryDecryptOnce(finalKey, encryptedData, cbh, out aad);
                        Debug.WriteLine("[Decrypt] V1 FALLBACK: success → updating session password + FinalKey");

                        if (aad != null && aad.Length > 0)
                        {
                            var aadString = Encoding.UTF8.GetString(aad);
                            if (aadString != "MangoWriter")
                                throw new InvalidOperationException("Invalid AAD data. Expected 'MangoWriter'.");
                        }

                        #region Patch Credentials
                        if (_securePasswordBytes == null || _securePasswordBytes.Buffer.Length != lower.Length)
                        {
                            _securePasswordBytes?.Dispose();
                            _securePasswordBytes = new SecureArray<byte>(lower.Length);
                        }
                        Buffer.BlockCopy(lower, 0, _securePasswordBytes.Buffer, 0, lower.Length);

                        if (FinalKey != null) ClearBuffers(FinalKey);
                        FinalKey = (byte[])finalKey.Clone();
                        #endregion

                        return decrypted;
                    }
                    finally
                    {
                        if (lower != null) ClearBuffers(lower);
                    }
                }
            }
            finally
            {
                if (finalKey != null) ClearBuffers(finalKey);
                if (pwd != null) ClearBuffers(pwd);
            }
        }

        // Helper to derive FinalKey from supplied password bytes (version-aware)
        internal static byte[] DeriveFinalKey(byte[] pwd, CryptoBlobHeader h)
        {
            var config = GetArgon2Config(pwd, h.Argon2Salt);
            using var hasher = new Argon2(config);
            using var argon2Hash = hasher.Hash();
            var blended = BlendWithKeyfile(argon2Hash);
            try
            {
                if (h.Version == CryptoBlobHeader.VersionV1 || h.Version == CryptoBlobHeader.VersionV2)
                {
                    // Legacy: PBKDF2 (uses static PBKDF2Iterations constant)
                    return DeriveKeyPbkdf2(blended, h.Pbkdf2Salt, LegacyPbkdf2Iterations);
                }
                else if (h.Version == CryptoBlobHeader.VersionV3)
                {
                    // V3: HKDF-SHA256 (salt = Argon2Salt from header, info = "MW:v3")
                    return HkdfSha256(blended, h.Argon2Salt, "MW:v3"u8.ToArray(), CryptoConstants.KeySize);
                }
                else
                {
                    throw new MwException(MwErrorCode.UnsupportedVersion, $"Unsupported blob version: {h.Version}");
                }
            }
            finally
            {
                ClearBuffers(blended);
            }
        }

        private static bool HasUppercaseUtf8(byte[] pwdBytes)
        {
            var s = Encoding.UTF8.GetString(pwdBytes);
            foreach (var ch in s)
                if (char.IsUpper(ch)) return true;
            return false;
        }

        private static byte[] ToLowerInvariantUtf8(byte[] pwdBytes)
        {
            var s = Encoding.UTF8.GetString(pwdBytes);
            var lower = s.ToLowerInvariant();
            return Encoding.UTF8.GetBytes(lower);
        }

        private static void VerifyKeyfileHint(CryptoBlobHeader cbh)
        {
            if (cbh.KeyfileHint == null || cbh.KeyfileHint.Length != CryptoBlobHeader.KeyfileHintSize ||
                KeyfileHint == null || KeyfileHint.Length != CryptoBlobHeader.KeyfileHintSize)
            {
                Debug.WriteLine("Keyfile hint state invalid.");
                throw new InvalidOperationException("Keyfile hint state invalid.");
            }

            bool docNeeds = !AllZero(cbh.KeyfileHint);
            bool sessionHas = !AllZero(KeyfileHint);

            if (docNeeds && !sessionHas)
                throw new MwException(MwErrorCode.NeedsKeyfile, "Keyfile required.");

            if (docNeeds && sessionHas && !ConstantTimeEquals(cbh.KeyfileHint, KeyfileHint))
                throw new CryptographicException("Authentication failed.");

            if (!docNeeds && sessionHas)
                throw new CryptographicException("Authentication failed.");
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool AllZero(byte[] b) => b[0] == 0 && b[1] == 0 && b[2] == 0 && b[3] == 0;

        static bool ConstantTimeEquals(byte[] a, byte[] b)
        {
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        public static bool MatchKeyfileHint(byte[] encryptedData)
        {
            try
            {
                if (encryptedData is null) return false;

                var header = CryptoBlobHeader.Parse(encryptedData);
                var storedHint = header.KeyfileHint;

                if (storedHint == null || storedHint.Length != CryptoBlobHeader.KeyfileHintSize)
                    return false;

                return storedHint.AsSpan().SequenceEqual(KeyfileHint);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"MatchKeyfileHint: {ex}");
                return false;
            }
        }

        public static bool GenKeyfile(string filename)
        {
            if (filename == null) throw new ArgumentNullException(nameof(filename));
            if (string.IsNullOrWhiteSpace(filename)) throw new ArgumentException("Filename cannot be empty or white-space.", nameof(filename));

            byte[] keyfileBytes;
            byte[] hash;

            using (var sha256 = SHA256.Create())
            {
                do
                {
                    keyfileBytes = RandomNumberGenerator.GetBytes(KeyfileByteSize);
                    hash = sha256.ComputeHash(keyfileBytes);
                    sha256.Initialize();
                } while (hash.Take(CryptoConstants.KeyfileHintSize).All(b => b == 0x00));
            }

            try
            {
                File.WriteAllBytes(filename, keyfileBytes);
                return true;
            }
            catch (Exception ex) when (
                ex is PathTooLongException ||
                ex is DirectoryNotFoundException ||
                ex is IOException ||
                ex is UnauthorizedAccessException ||
                ex is NotSupportedException ||
                ex is System.Security.SecurityException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"An unexpected error occurred while saving the keyfile: {ex.Message}", ex);
            }
        }

        public static bool LoadKeyfile(string filename)
        {
            if (filename == null) throw new ArgumentNullException(nameof(filename));
            if (string.IsNullOrWhiteSpace(filename)) throw new ArgumentException("Filename cannot be empty or white-space.", nameof(filename));

            byte[] loadedKeyfileBytes;
            try
            {
                loadedKeyfileBytes = File.ReadAllBytes(filename);
            }
            catch (Exception ex) when (
                ex is FileNotFoundException ||
                ex is PathTooLongException ||
                ex is DirectoryNotFoundException ||
                ex is IOException ||
                ex is UnauthorizedAccessException ||
                ex is NotSupportedException ||
                ex is System.Security.SecurityException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"An unexpected error occurred while loading the keyfile: {ex.Message}", ex);
            }

            if (loadedKeyfileBytes.Length != KeyfileByteSize)
                throw new CryptographicException($"Invalid keyfile size. Expected {KeyfileByteSize} bytes, but found {loadedKeyfileBytes.Length} bytes.");

            byte[] hash;
            using (var sha256 = SHA256.Create())
                hash = sha256.ComputeHash(loadedKeyfileBytes);

            if (hash.Take(CryptoConstants.KeyfileHintSize).All(b => b == 0x00))
                throw new CryptographicException($"Invalid keyfile hash. The hash prefix (first {CryptoConstants.KeyfileHintSize} bytes) is all zeros, which is not allowed.");

            Keyfile = loadedKeyfileBytes;
            KeyfileHint = hash.Take(CryptoConstants.KeyfileHintSize).ToArray();
            KeyfileName = Encoding.UTF8.GetBytes(Path.GetFullPath(filename));
            return true;
        }

        public static void ClearSensitiveData()
        {
            ClearBuffers(KeyfileHint, KeyfileName);

            KeyfileHint = null;
            KeyfileName = null;

            Password = null;
            Keyfile = null;
            FinalKey = null;
        }

        public static void ResetKeyfile()
        {
            KeyfileHint = EmptyHint;
            Keyfile = null;
            KeyfileName = null;
        }

        public static Argon2Config GetArgon2Config(byte[] passwordBytes, byte[] saltBytes)
        {
            if (passwordBytes == null) throw new ArgumentNullException(nameof(passwordBytes), "Password bytes cannot be null.");
            if (passwordBytes.Length == 0) throw new ArgumentException("Password bytes cannot be empty.", nameof(passwordBytes));
            if (saltBytes == null) throw new ArgumentNullException(nameof(saltBytes), "Salt bytes cannot be null.");
            if (saltBytes.Length == 0) throw new ArgumentException("Salt bytes cannot be empty.", nameof(saltBytes));

            return new Argon2Config
            {
                Type = Argon2Type.HybridAddressing, // Argon2id
                Version = Argon2Version.Nineteen,
                Password = passwordBytes,
                Salt = saltBytes,
                TimeCost = 4,
                MemoryCost = 65536,
                Lanes = 2,
                Threads = 2,
                HashLength = 32
            };
        }

        // NOTE: ClearBuffers(...) must already exist elsewhere in your codebase.
    }

}
