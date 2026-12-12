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

using MangoWriter.Blob;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using static Utilities.Utilities;
using Font = System.Drawing.Font;

namespace MangoWriter
{
    public partial class MainForm
    {
        private string _maskedBackupText = null;
        private byte[] _clipboardBackup = null;
        private PasswordVerifier _passwordVerifier;
        private void LockSession()
        {
            // 🔐 Ensure password is set — critical for decrypting clipboard and masking context
            if (CryptoWrapper.Password == null)
            {
                bool canceled;
                byte[] input = PromptForPassword(true, out canceled);
                if (canceled || input == null || input.Length == 0)
                    return; // ❌ User cancelled or empty input → abort lock

                CryptoWrapper.Password = input; // ✅ ownership transferred
            }

            // 🧠 Mark session as locked
            _isLocked = true;

            // 🔁 Update UI: Swap icon + tooltip
            _lockIconLabel.Image = LoadIcon("MangoWriter.lock.ico");
            _lockIconLabel.ToolTipText = "Unlock session";

            SetStatusText($"Session locked", temporary: true, StatusMode.Information);

            // 📋 Check clipboard for Mango-encrypted content
            if (OwnedClipboardData(out byte[] encryptedBytes))
            {
                // ✅ It's our data — backup and clear it
                _clipboardBackup = encryptedBytes;
                Clipboard.Clear();
            }

            // Non-destructive screen mask: overlay a read-only clone that mirrors size/scroll and shows an 'X'-masked copy, visually hiding content without touching the real buffer (Undo/Redo preserved).
            CreateScreenMask(textBox);

            // Disable textbox/file menu to prevent interaction (cut/copy/paste)
            textBox.Enabled = false;
            menuStrip.Enabled = false;

            // ✅ Lock is active — shows a subtle message/overlay here
            ShowLockOverlay();

            _passwordVerifier = PasswordVerifier.Create();
            CryptoWrapper.Password = null;
        }

        private void UnlockSession()
        {
            bool canceled;
            byte[] testPassword = PromptForPassword(verify: false, out canceled);
            if (canceled || testPassword == null || testPassword.Length == 0)
                return;

            // zeros testPassword
            CryptoWrapper.Password = testPassword;

            if (_passwordVerifier == null || !_passwordVerifier.Verify())
            {
                // handle errors
                Dialogs.ShieldDialog.Show(
                    "The password is incorrect.",
                    "Access Denied");
                return;
            }

            _passwordVerifier.Dispose();
            _passwordVerifier = null;

            // 🧩 Clipboard conflict handling (if a session backup exists)
            if (_clipboardBackup != null)
            {
                if (Clipboard.ContainsData("MangoEncrypted"))
                {
                    // Compare with our own backup
                    var currentClipboard = Clipboard.GetData("MangoEncrypted") as byte[];
                    if (currentClipboard != null && !currentClipboard.SequenceEqual(_clipboardBackup))
                    {
                        var result = MessageBox.Show(
                            "Unlocking this session will overwrite Mango-encrypted clipboard data created by another session.\n\n" +
                            "Do you want to continue and restore this session’s clipboard contents?",
                            "Overwrite Encrypted Clipboard?",
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Warning
                        );

                        if (result != DialogResult.Yes)
                        {
                            ClearBuffers(testPassword);
                            return;
                        }
                    }
                }
                else if (Clipboard.ContainsText() || Clipboard.ContainsImage() ||
                         Clipboard.ContainsData(DataFormats.Rtf))
                {
                    var result = MessageBox.Show(
                        "Unlocking this session will overwrite your current clipboard contents with the data saved when this session was locked.\n\n" +
                        "Do you want to proceed?",
                        "Clipboard Will Be Overwritten",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning
                    );

                    if (result != DialogResult.Yes)
                    {
                        ClearBuffers(testPassword);
                        return;
                    }
                }
            }

            // 🟢 Passed all verification — unlock session
            _isLocked = false;
            _lockIconLabel.Image = LoadIcon("MangoWriter.unlock.ico");
            _lockIconLabel.ToolTipText = "Lock session";
            menuStrip.Enabled = true;
            textBox.Enabled = true;

            SetStatusText($"Session unlocked", temporary: true, StatusMode.Information);

            // Unmask the text
            if (!string.IsNullOrEmpty(_maskedBackupText))
            {
                // 🔓 Restore the original document text that was saved during lock/masking
                textBox.Text = _maskedBackupText;

                // 🧼 Clear backup to avoid accidental reuse or data leakage
                _maskedBackupText = null;
            }

            if (_clipboardBackup != null)
            {
                Clipboard.SetData("MangoEncrypted", _clipboardBackup);
                ClearBuffers(_clipboardBackup);
                _clipboardBackup = null;
            }

            if (!ReferenceEquals(testPassword, CryptoWrapper.Password))
                ClearBuffers(testPassword);

            DestroyLockOverlay();
            DestroyScreenMask();
            AutoLockService.NotifyUnlocked();
        }

        // Field on your form/class
        private MangoTextBox _screenMask;

        private static string MaskLettersDigits(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var sb = new System.Text.StringBuilder(s.Length);
            foreach (char c in s)
                sb.Append(char.IsLetterOrDigit(c) ? 'X' : c);
            return sb.ToString();
        }

        private void DestroyScreenMask()
        {
            if (_screenMask == null || _screenMask.IsDisposed) return;
            _screenMask.Dispose();
            _screenMask = null;
        }
        private void CreateScreenMask(MangoTextBox realEditBox)
        {
            if (realEditBox == null || realEditBox.IsDisposed) return;

            // Create (or reuse) the overlay
            if (_screenMask == null || _screenMask.IsDisposed)
            {
                _screenMask = new MangoTextBox
                {
                    ReadOnly = true,           // non-editable
                    TabStop = false,           // keep tab focus out
                    ShortcutsEnabled = false,  // no Ctrl+C etc.
                    DetectUrls = false,
                    BorderStyle = realEditBox.BorderStyle
                };

                // Optional: swallow input without graying text
                //screenMask.KeyPress += (s, e) => e.Handled = true;
                //screenMask.MouseDown += (s, e) => e.Handled = true;
                //screenMask.MouseMove += (s, e) => e.Handled = true;
                //screenMask.MouseWheel += (s, e) => e.Handled = true;
            }

            _screenMask.SuspendLayout();

            // Mirror appearance
            _screenMask.Font = realEditBox.Font;
            _screenMask.BackColor = realEditBox.BackColor;
            _screenMask.ForeColor = realEditBox.ForeColor;
            _screenMask.WordWrap = realEditBox.WordWrap;
            _screenMask.RightToLeft = realEditBox.RightToLeft;

            // Mirror layout/placement
            _screenMask.Bounds = realEditBox.Bounds;
            _screenMask.Anchor = realEditBox.Anchor;
            _screenMask.Dock = realEditBox.Dock;

            // Ensure same parent, then sit above the real editor
            if (_screenMask.Parent != realEditBox.Parent)
                realEditBox.Parent.Controls.Add(_screenMask);

            // Mirror content in masked form
            _screenMask.Text = MaskLettersDigits(realEditBox.Text);

            // Sync scroll position using your helpers
            var scrollPos = realEditBox.GetScrollPos();  // whatever type your method returns
            _screenMask.SetScrollPos(scrollPos);

            // Bring to front and show (keep Enabled=true to avoid gray text)
            _screenMask.BringToFront();
            _screenMask.Show();

            _screenMask.ResumeLayout();
        }

        private Panel _lockOverlayPanel;

        // Add these fields (so we can detach later)
        private EventHandler _hostResizeHandler;
        private EventHandler _tbResizeHandler;
        private EventHandler _tbLocChangedHandler;

        private void ShowLockOverlay(string prompt = "Session is locked")
        {
            if (_lockOverlayPanel != null) return; // already shown

            _lockOverlayPanel = new Panel
            {
                Size = new Size(300, 60),
                BackColor = Color.FromArgb(230, 255, 255, 255),
                BorderStyle = BorderStyle.FixedSingle,
                Enabled = false
            };

            // Icon (embedded) + fallback
            Bitmap iconBmp;
            var asm = Assembly.GetExecutingAssembly();
            using (Stream iconStream = asm.GetManifestResourceStream("MangoWriter.lock.ico"))
            {
                if (iconStream != null)
                {
                    using var ico = new Icon(iconStream, new Size(32, 32));
                    iconBmp = ico.ToBitmap();
                }
                else
                {
                    iconBmp = SystemIcons.Shield.ToBitmap();
                }
            }

            var picture = new PictureBox
            {
                Image = iconBmp,
                Size = new Size(32, 32),
                Location = new Point(10, 14),
                SizeMode = PictureBoxSizeMode.StretchImage
            };

            var label = new Label
            {
                Text = prompt,
                Font = new Font("Segoe UI", 11, FontStyle.Regular),
                AutoSize = true,
                Location = new Point(52, 18)
            };

            _lockOverlayPanel.Controls.Add(picture);
            _lockOverlayPanel.Controls.Add(label);

            // Add to MainForm, center over textBox
            var host = textBox.FindForm();
            host.Controls.Add(_lockOverlayPanel);
            CenterOverlayOverHost(_lockOverlayPanel, host, textBox);
            _lockOverlayPanel.BringToFront();

            // keep centered on form or textBox resize/move (your style; with guard)
            _hostResizeHandler = (_, __) =>
            {
                if (_lockOverlayPanel == null || _lockOverlayPanel.IsDisposed) return;
                CenterOverlayOverHost(_lockOverlayPanel, host, textBox);
            };
            _tbResizeHandler = (_, __) =>
            {
                if (_lockOverlayPanel == null || _lockOverlayPanel.IsDisposed) return;
                CenterOverlayOverHost(_lockOverlayPanel, host, textBox);
            };
            _tbLocChangedHandler = (_, __) =>
            {
                if (_lockOverlayPanel == null || _lockOverlayPanel.IsDisposed) return;
                CenterOverlayOverHost(_lockOverlayPanel, host, textBox);
            };

            host.Resize += _hostResizeHandler;
            textBox.Resize += _tbResizeHandler;
            textBox.LocationChanged += _tbLocChangedHandler;
        }

        private void DestroyLockOverlay()
        {
            if (_lockOverlayPanel == null) return;

            var host = textBox?.FindForm();
            if (host != null && _hostResizeHandler != null)
                host.Resize -= _hostResizeHandler;
            if (textBox != null)
            {
                if (_tbResizeHandler != null) textBox.Resize -= _tbResizeHandler;
                if (_tbLocChangedHandler != null) textBox.LocationChanged -= _tbLocChangedHandler;
            }
            _hostResizeHandler = _tbResizeHandler = _tbLocChangedHandler = null;

            var main = textBox.FindForm();
            main.Controls.Remove(_lockOverlayPanel);
            _lockOverlayPanel.Dispose();
            _lockOverlayPanel = null;
        }

        private static void CenterOverlayOverHost(Control overlay, Control host, Control anchor)
        {
            // anchor's client rect in screen coords
            var anchorOnScreen = anchor.RectangleToScreen(anchor.ClientRectangle);

            // top-left of anchor (in host coords)
            var topLeftInHost = host.PointToClient(anchorOnScreen.Location);

            // center the overlay inside the anchor's box
            int x = topLeftInHost.X + (anchorOnScreen.Width - overlay.Width) / 2;
            int y = topLeftInHost.Y + (anchorOnScreen.Height - overlay.Height) / 2;

            overlay.Location = new Point(x, y);
        }

        private bool OwnedClipboardData(out byte[] encryptedBytes)
        {
            encryptedBytes = null;

            if (Clipboard.ContainsData("MangoEncrypted"))
            {
                try
                {
                    if (Clipboard.GetData("MangoEncrypted") is byte[] rawBytes)
                    {
                        byte[] extractedAAD;
                        string decryptedText;

                        try
                        {
                            decryptedText = CryptoWrapper.Decrypt(rawBytes, out extractedAAD);
                        }
                        catch
                        {
                            return false; // Decryption failed
                        }

                        if (decryptedText != null &&
                            extractedAAD != null &&
                            Encoding.UTF8.GetString(extractedAAD) == "MangoWriter")
                        {
                            encryptedBytes = rawBytes;
                            return true;
                        }
                    }
                }
                catch
                {
                    // Clipboard access failed — ignore
                }
            }

            return false;
        }

        /// <summary>Ephemeral verifier used for Lock/Unlock.</summary>
        /// <remarks>
        /// Purpose: prove the user still knows the password (+ keyfile) after Lock without keeping a session key in memory.
        ///
        /// How it works:
        /// - On Lock: generate 128 random bytes, Base64 them, build a v2 CryptoBlobHeader with fresh Nonce/Argon2Salt/Pbkdf2Salt/SessionId/AAD.
        /// - Derive a key from (typed password + the verifier header salts), then AES-GCM encrypt the plaintext with that key.
        /// - The encrypted blob stays only in RAM.
        ///
        /// Unlock:
        /// - Decrypt this blob with the typed password; key is re-derived from the blob’s header salts.
        /// - If it’s a v1 doc and auth fails once, DecryptInternal tries a single lowercase-password retry (legacy .4).
        ///
        /// Security notes:
        /// - No retained session key while locked.
        /// - Verifier is self-contained (fresh salts); safe to regenerate each Lock.
        /// - No oracle: only success/failure; plaintext is random; blob never persisted.
        ///
        /// Lifecycle:
        /// - Create on Lock(), consume on Unlock(). After a successful Unlock you may rekey; the next Lock creates a new verifier.
        /// </remarks>
        internal sealed class PasswordVerifier : IDisposable
        {
            // Encrypted check payload (nonce/tag/etc. are encapsulated by CryptoWrapper)
            private byte[] _encryptedCheck;
            private bool _disposed;

            private PasswordVerifier(byte[] encryptedCheck)
            {
                _encryptedCheck = encryptedCheck ?? throw new ArgumentNullException(nameof(encryptedCheck));
            }

            /// <summary>
            /// Factory: creates a verifier by encrypting a 128-byte random buffer.
            /// No plaintext is retained; we rely on GCM auth to validate during Verify().
            /// </summary>

            public static PasswordVerifier Create()
            {
                // 128 random bytes → base64 string
                var random = RandomNumberGenerator.GetBytes(128);
                string plain = Convert.ToBase64String(random);

                // Build a self-contained header for the verifier
                var h = new CryptoBlobHeader
                {
                    Version = CryptoBlobHeader.VersionV2,
                    IsCasePreserved = true,
                    KeyfileHint = CryptoWrapper.KeyfileHint,
                    Nonce = RandomNumberGenerator.GetBytes(CryptoBlobHeader.NonceSize),
                    Argon2Salt = RandomNumberGenerator.GetBytes(CryptoBlobHeader.SaltSize),
                    Pbkdf2Salt = RandomNumberGenerator.GetBytes(CryptoBlobHeader.SaltSize),
                    SessionId = RandomNumberGenerator.GetBytes(CryptoBlobHeader.SessionIdSize),
                    AAD = "MangoWriter"u8.ToArray()
                };

                // Derive a key from the *current password* and *these verifier salts*
                var pwd = CryptoWrapper.Password;                 // deep clone getter
                var fk = CryptoWrapper.DeriveFinalKey(pwd, h);                 // Argon2(pwd,h.Argon2Salt) → Blend → PBKDF2(h.Pbkdf2Salt)

                // Encrypt the probe with the derived key (not FinalKey)
                var cgm = new CryptoEngine(fk);
                var encrypted = cgm.Encrypt(plain, h);

                CryptographicOperations.ZeroMemory(random);
                ClearBuffers(pwd, fk);

                return new PasswordVerifier(encrypted);
            }

            /// <summary>
            /// Attempts to decrypt the check payload with the current session key.
            /// Returns true if the GCM tag validates (i.e., decryption succeeds), false otherwise.
            /// </summary>
            public bool Verify()
            {
                if (_disposed || _encryptedCheck == null || _encryptedCheck.Length == 0)
                    return false;

                try
                {
                    // We don't need the plaintext; success of Decrypt implies correct key.
                    _ = CryptoWrapper.Decrypt(_encryptedCheck, out _);
                    ClearBuffers(_encryptedCheck);
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            /// <summary>
            /// Wipes and releases the encrypted payload.
            /// </summary>
            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;

                if (_encryptedCheck != null)
                {
                    CryptographicOperations.ZeroMemory(_encryptedCheck);
                    _encryptedCheck = null;
                }
                GC.SuppressFinalize(this);
            }
        }
    }
}
