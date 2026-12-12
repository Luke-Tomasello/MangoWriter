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

using MangoWriter;
using MangoWriter.Errors;
using MangoWriter.Search;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Utilities
{
    internal static class WhatsNewManager
    {
        private const string WhatsNewKey = "What's New Version";

        // Compare only the marketing version (Major.Minor.Patch). The full MWVersion carries
        // build metadata (+svn.rN) and a pre-release tag (-dev) that change on every revision;
        // without stripping them What's New would re-pop on every build.
        private static string CoreVersion(string v)
        {
            if (string.IsNullOrEmpty(v)) return v;
            int plus = v.IndexOf('+');
            if (plus >= 0) v = v.Substring(0, plus);
            int dash = v.IndexOf('-');
            if (dash >= 0) v = v.Substring(0, dash);
            return v;
        }

        public static bool HasSeenWhatsNew(out bool firstRun)
        {
            // Check both config scopes
            string appValue = AppSettings.Get(WhatsNewKey, SaveLocation.Application);
            string userValue = AppSettings.Get(WhatsNewKey, SaveLocation.User);

            firstRun = string.IsNullOrEmpty(appValue) && string.IsNullOrEmpty(userValue);
            var version = CoreVersion(BuildInfo.MWVersion);

            return string.Equals(CoreVersion(appValue), version, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(CoreVersion(userValue), version, StringComparison.OrdinalIgnoreCase);
        }

        public static void SetHasSeenWhatsNew()
        {
            // Persist knowledge in User scope
            var version = CoreVersion(BuildInfo.MWVersion);
            AppSettings.Set(WhatsNewKey, version, SaveLocation.User);
        }
    }
    public static class TooltipHelper
    {
        public static Point CalcOffset(Control parentControl, Rectangle labelBounds, string tooltipText)
        {
            if (parentControl == null || parentControl.FindForm() == null)
                return labelBounds.Location; // fallback

            Form mainForm = parentControl.FindForm();

            // Measure the tooltip text height using the system font
            using var g = mainForm.CreateGraphics();
            Size textSize = TextRenderer.MeasureText(tooltipText, SystemFonts.DefaultFont, new Size(300, 0), TextFormatFlags.WordBreak);

            int tooltipHeight = textSize.Height;
            int tooltipWidth = textSize.Width;

            // Get the center Y of the label in screen space
            Point labelScreen = parentControl.PointToScreen(labelBounds.Location);
            int labelCenterY = labelScreen.Y + labelBounds.Height / 2;

            // Determine the vertical midpoint of the form
            Rectangle mainBounds = mainForm.Bounds;
            int mainMidY = mainBounds.Top + mainBounds.Height / 2;

            // Decide whether to offset up or down
            int yOffset;
            if (labelCenterY > mainMidY)
            {
                // Closer to bottom — show above
                yOffset = labelScreen.Y - tooltipHeight + 4; //8;
            }
            else
            {
                // Closer to top — show below
                yOffset = labelScreen.Y + labelBounds.Height + 4;
            }

            int xOffset = labelScreen.X + (labelBounds.Width - tooltipWidth) / 2;

            return new Point(xOffset, yOffset);
        }
    }

    public class Utilities
    {
        /// <summary>
        /// Map mutually-exclusive UI options to a SearchMode.
        /// Exactly one of (down, up, wholeDocument) must be true.
        /// </summary>
        internal static SearchMode GetModeFromOptions(bool down, bool up, bool wholeDocument)
        {
            int picked = (down ? 1 : 0) + (up ? 1 : 0) + (wholeDocument ? 1 : 0);
            if (picked != 1)
                throw new InvalidOperationException("Exactly one of Down, Up, or Whole Document must be selected.");

            if (wholeDocument) return SearchMode.WholeDocument; // forward + wrap (VS-style)
            if (down) return SearchMode.Down;          // forward, no wrap
            /* up */
            return SearchMode.Up;            // backward, no wrap
        }
        /// <summary>
        /// Canonicalizes “weird” whitespace to make downstream regex/tokenization stable.
        /// </summary>
        /// <param name="s">Arbitrary input text (null or empty allowed).</param>
        /// <returns>
        /// A new string where:
        ///  • All line breaks (CRLF, CR, LF, VT, FF, NEL, LS, PS) are normalized to '\n'.
        ///  • All Unicode space separators (e.g., NBSP, en/figure/thin spaces, 202F/205F/3000) are mapped to ASCII space ' '.
        /// Tabs are preserved. No trimming or collapsing is performed; only CRLF→'\n' and Unicode-space→' ' substitutions occur.
        /// The function is idempotent: calling it multiple times yields the same result.
        /// </returns>
        /// <remarks>
        /// Apply at ingress points (keyboard, clipboard, file I/O) to eliminate invisible chars that break lookarounds/boundaries,
        /// reduce tail ambiguity (e.g., `[ \t]*\n`), and prevent flaky matches. Runs in O(n) with a single StringBuilder allocation.
        /// </remarks>
        public static string NormalizeNewlinesAndSpaces(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                // CRLF → \n
                if (c == '\r')
                {
                    if (i + 1 < s.Length && s[i + 1] == '\n') i++;
                    sb.Append('\n');
                    continue;
                }
                // lone CR, VT, FF, NEL, LS, PS → \n
                if (c == '\n' || c == '\u000B' || c == '\u000C' || c == '\u0085' || c == '\u2028' || c == '\u2029')
                {
                    sb.Append('\n');
                    continue;
                }
                // Unicode spaces → ASCII space
                if (c == '\u00A0' || c == '\u1680' || (c >= '\u2000' && c <= '\u200A') || c == '\u202F' || c == '\u205F' || c == '\u3000')
                {
                    sb.Append(' ');
                    continue;
                }
                sb.Append(c);
            }
            return sb.ToString();
        }


        /// <summary>
        /// Securely clears the memory of one or more byte arrays by setting all their elements to zero.
        /// This helps prevent sensitive data from lingering in memory after it's no longer needed,
        /// reducing the risk of memory-dump attacks.
        /// </summary>
        /// <param name="buffers">A variable number of byte arrays to clear.</param>
        public static void ClearBuffers(params byte[][] buffers)
        {
            // Check if the params array itself is null or empty
            if (buffers == null || buffers.Length == 0)
            {
                return;
            }

            // Iterate through each byte array provided
            foreach (byte[] buffer in buffers)
            {
                // Ensure the individual buffer is not null before attempting to clear it
                if (buffer != null)
                {
                    // Clear the buffer by setting all its elements to zero
                    CryptographicOperations.ZeroMemory(buffer);
                }
            }
        }

    }
}

namespace MangoWriter
{
    public partial class MainForm
    {

        public void LoadPlaintextToEditor(string content)
        {
            const int LargeTextThreshold = 150_000; // 150K characters ~= 150KB

            bool showLoading = content.Length > LargeTextThreshold;

            if (showLoading)
                ShowWaitingOverlay("Reading file...");

            SuspendLayout();
            textBox.Text = content;
            ResumeLayout();

            if (showLoading)
                BeginInvoke(() => HideWaitingOverlay("File read complete"));
        }
        private bool RequirePasswordGate(string actionName, bool saveDirty = true)
        {
            SecurityLogger.Log($"{actionName} initiated.", category: actionName, documentName: DocumentName);

            // Block if dirty
            if (_isDirty && saveDirty)
            {
                SetStatusText($"Document \"{DocumentName}\" must be saved before {actionName.ToLower()} is allowed", temporary: false, StatusMode.Information);

                MessageBox.Show($"Please save your changes before {actionName.ToLower()}.", "Unsaved Changes",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);

                SecurityLogger.Log($"{actionName} aborted — unsaved changes present.", category: actionName, documentName: DocumentName);
                SetStatusText($"Cannot {actionName.ToLower()} unsaved document", temporary: true, StatusMode.Warning);
                return false;
            }

            // If password not set, prompt to create one
            bool canceled;
            if (CryptoWrapper.Password == null)
            {
                string setPrompt = $"Set a password to enable protected operation: {actionName}";
                SetStatusText(setPrompt, temporary: false, StatusMode.Information);

                byte[] newPassword = MainForm.PromptForPassword(verify: true, out canceled, setPrompt);

                if (canceled || newPassword == null || newPassword.Length == 0)
                {
                    SecurityLogger.Log($"{actionName} aborted — password setup canceled or empty.", category: actionName, documentName: DocumentName);
                    SetStatusText($"{actionName} aborted — no password set", temporary: true, StatusMode.Warning);
                    return false;
                }

                CryptoWrapper.Password = newPassword;
                SetStatusText(); // Clear prompt
                return true;
            }

            // Otherwise, prompt for verification
            string verifyPrompt = $"Enter password for protected operation: {actionName}";
            SetStatusText(verifyPrompt, temporary: false, StatusMode.Information);

            byte[] testPassword = MainForm.PromptForPassword(verify: false, out canceled, verifyPrompt);

            if (canceled)
            {
                SecurityLogger.Log($"{actionName} canceled by user at password prompt.", category: actionName, documentName: DocumentName);
                SetStatusText($"{actionName} canceled", temporary: true, StatusMode.Information);
                return false;
            }

            if (testPassword == null || testPassword.Length == 0)
            {
                SecurityLogger.Log($"{actionName} aborted — empty password entered.", category: actionName, documentName: DocumentName);
                SetStatusText($"{actionName} aborted — empty password", temporary: true, StatusMode.Warning);
                return false;
            }

            if (!testPassword.SequenceEqual(CryptoWrapper.Password))
            {
                SetStatusText($"Authentication failed, the password is incorrect", temporary: false, StatusMode.Error);

                MessageBox.Show("Incorrect password.", "Authentication Failed",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);

                SecurityLogger.Log($"{actionName} aborted — incorrect password.", category: actionName, documentName: DocumentName);
                SetStatusText($"{actionName} aborted — incorrect password", temporary: true, StatusMode.Error);
                Utilities.Utilities.ClearBuffers(testPassword);
                return false;
            }

            Utilities.Utilities.ClearBuffers(testPassword);
            SetStatusText(); // Clear prompt
            return true;
        }
        private void ShowWaitingOverlay(string prompt)
        {
            menuStrip.Enabled = false;
            textBox.Enabled = false;
            SetStatusText(prompt, temporary: false, StatusMode.Information);
            ShowLockOverlay(prompt);
            Application.DoEvents();  // 🫙 flushes WM_PAINT etc.
        }
        private void HideWaitingOverlay(string prompt)
        {
            menuStrip.Enabled = true;
            textBox.Enabled = true;
            SetStatusText(prompt, temporary: true, StatusMode.Information);
            DestroyLockOverlay();
        }
        private void UpdateTitle()
        {
            string name = string.IsNullOrEmpty(_filename) ? "Untitled" : Path.GetFileName(_filename);
            string dirtyMark = _isDirty ? "*" : "";

            string keySuffix = string.Empty;

            if (CryptoWrapper.KeyfileName is byte[] keyBytes && keyBytes.Length > 0)
            {
                try
                {
                    string keyName = System.Text.Encoding.UTF8.GetString(keyBytes);
                    keySuffix = $" ({Path.GetFileName(keyName)})";
                }
                catch
                {
                    keySuffix = " (Invalid Keyfile)";
                }
            }

            Text = $"{dirtyMark}{name} - MangoWriter{keySuffix}";
        }
        private void MarkAsClean()
        {
            _cleanHash = textBox.Text.GetHashCode(); // Session-local, fast
            _isDirty = false;
            UpdateTitle();
        }

        public void MarkAsDirty(string reason = null)
        {
            _isDirty = true;
            UpdateTitle();

            if (!string.IsNullOrEmpty(reason))
            {
                SecurityLogger.Log(reason, category: "Document", documentName: DocumentName);
            }
        }
        private bool IsDocumentEmpty()
        {
            return textBox == null || textBox.IsDisposed || string.IsNullOrEmpty(textBox.Text);
        }

        public void CLIOpen(string[] args)
        {
            string path = null;
            string keyfile = null;

            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "-k" && i + 1 < args.Length)
                {
                    keyfile = args[++i];
                }
                else if (path == null && File.Exists(args[i]))
                {
                    path = args[i];
                }
            }

            if (keyfile != null)
            {
                // Attempt to load the associated keyfile before opening the document.
                // If this fails, there's no point in loading the actual file — without its keyfile,
                // the contents will be unreadable. The wrapper already logs and displays errors.
                if (!LoadKeyfileWrapper(keyfile, checkDirty: false))
                    return;
            }

            if (path == null || !File.Exists(path))
            {
                Dialogs.ShieldDialog.Show("The specified file could not be found.", "File Not Found");
                return;
            }

            try
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                string content;

                if (ext == ".mwe")
                {
                    if (CryptoWrapper.Password == null)
                    {
                        bool canceled;
                        byte[] input = PromptForPassword(false, out canceled);
                        if (canceled || input == null || input.Length == 0)
                            return;

                        CryptoWrapper.Password = input;
                    }

                    byte[] encrypted = File.ReadAllBytes(path);
                    content = CryptoWrapper.Decrypt(encrypted, out _);
                    _filename = path; // ✅ Track MWE files
                }
                else
                {
                    content = File.ReadAllText(path);
                    _filename = null; // ✅ Treat TXT as imported content
                }

                textBox.Text = content;
                MarkAsClean();
                UpdateTitle();

                _redactionMonitor = new RedactionOverwriteMonitor(textBox, _filename); // reset monitor state
                if (_redactionMonitor.HasRedactions() == false)
                {
                    _redactionMonitor.StartTracking();
                }
            }
            catch (MwException ex) when (ex.Code == MwErrorCode.UnsupportedVersion)
            {
                Dialogs.ShieldDialog.Show(ex.Message, "Version Mismatch");
            }
            catch (MwException ex) when (ex.Code == MwErrorCode.NeedsKeyfile)
            {
                Dialogs.ShieldDialog.Show(ex.Message, "Keyfile Missing");
            }
            catch
            {
                Dialogs.ShieldDialog.Show(
                    "This file could not be opened.\n\nThe password may be incorrect, a required keyfile was not loaded, or the file has been tampered with.\n\nTip: If your current session credentials don’t match this document, go to Security → Change Password (and Security → Load Keyfile, if used), then try opening the file again.",
                    "Access Denied");
            }
        }
        private void SaveToFile(string path)
        {
            // 💾 Save the encrypted file
            string content = textBox.Text;
            byte[] encrypted = CryptoWrapper.Encrypt(content);
            File.WriteAllBytes(path, encrypted);

            _filename = path;

            // 📂 Track filename and clear dirty flag
            MarkAsClean();
            UpdateTitle();
        }
        public static byte[] PromptForPassword(bool verify, out bool canceled, string prompt1 = null, string prompt2 = null)
        {
            canceled = true; // default

            if (prompt1 == null) prompt1 = "Enter password";
            if (prompt2 == null) prompt2 = "Confirm your password";

            string password = null;

            using (var form = new Dialogs.PasswordPromptForm(prompt1))
            {
                form.ShowDialog();
                if (form.Canceled) return null;

                password = form.Password;
            }

            if (verify)
            {
                using (var confirmForm = new Dialogs.PasswordPromptForm(prompt2))
                {
                    confirmForm.ShowDialog();
                    if (confirmForm.Canceled) return null;

                    if (!confirmForm.Password.SequenceEqual(password))
                    {
                        MessageBox.Show("Passwords do not match.", "Verification Failed",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return null;
                    }
                }
            }

            canceled = false;

            // Convert to UTF-8 bytes
            byte[] passwordBytes = Encoding.UTF8.GetBytes(password);

            // Wipe string from memory (best-effort)
            password = null;

            return passwordBytes;
        }

    }
    internal static class BuildInfo
    {
        // Compute once, reuse everywhere.
        public static readonly string MWVersion = GetVersion();

        private static string GetVersion()
        {
            var asm = typeof(BuildInfo).Assembly;

            // Prefer InformationalVersion (what you set as “Package Version” / product version)
            var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
                return info;

            // Fallback: FileVersion
            var file = asm.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version;
            if (!string.IsNullOrWhiteSpace(file))
                return file;

            // Last resort: assembly identity version
            return asm.GetName().Version?.ToString() ?? "1.0.0";
        }
    }
}

namespace MangoWriter.Errors
{
    public enum MwErrorCode
    {
        UnsupportedVersion, BlobTooShort, HeaderTruncated,
        NeedsKeyfile, KeyfileHintMismatch, PasswordMissing, AadInvalid, AuthFailed, Unknown
    }

    public sealed class MwException : Exception
    {
        public MwErrorCode Code { get; }
        public string? Detail { get; }  // technical/context info for logs

        // Pluggable mapper (UI can override at startup for localization)
        public static Func<MwErrorCode, string> Friendly = code => code switch
        {
            MwErrorCode.UnsupportedVersion => "This document was created with a newer MangoWriter and can’t be opened by this copy.\n\n" +
                                              "Please update from mangowriter.net, then try again.",
            MwErrorCode.BlobTooShort or MwErrorCode.HeaderTruncated => "This file isn’t a valid MangoWriter document or is corrupted.",
            MwErrorCode.KeyfileHintMismatch => "The loaded key file doesn’t match this document.",
            MwErrorCode.NeedsKeyfile => "A key file is required to open this document.\n\nLoad your key file (Security → Load Keyfile) and try again.",
            MwErrorCode.PasswordMissing => "Enter your password to open this document.",
            MwErrorCode.AadInvalid => "This file appears corrupted.",
            MwErrorCode.AuthFailed => "Authentication failed.",
            _ => "An unexpected error occurred."
        };

        public MwException(MwErrorCode code, string? detail = null, Exception? inner = null)
            : base(Friendly(code), inner)
        {
            Code = code;
            Detail = detail;
        }
    }
}

