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

using ICSharpCode.SharpZipLib.Zip;
using System.Text;
using static MangoWriter.Dialogs;
using static Utilities.Utilities;

namespace MangoWriter
{
    public partial class MainForm
    {
        private void OnCreateKeyfile(object sender, EventArgs e)
        {

            SecurityLogger.Log("Keyfile export initiated.", category: "Keyfile", documentName: DocumentName);
            SetStatusText("Please choose a secure location (ideally on a removable USB drive)", temporary: false, StatusMode.Information);

            string filePath = DialogHelpers.ShowSecureKeyfileSaveDialog(this);
            if (filePath == null)
            {
                SecurityLogger.Log("Keyfile export canceled by user.", category: "Keyfile", documentName: DocumentName);
                SetStatusText("Keyfile export canceled", temporary: true, StatusMode.Warning);
                return;
            }

            try
            {
                CryptoWrapper.GenKeyfile(filePath);
                SecurityLogger.Log($"Keyfile successfully exported to: {filePath}", category: "Keyfile", documentName: DocumentName);
                SetStatusText("Keyfile created successfully", temporary: true, StatusMode.Success);
            }
            catch (Exception ex)
            {
                SecurityLogger.Log($"Keyfile export failed: {ex.Message}", category: "Keyfile", documentName: DocumentName);
                MessageBox.Show($"Failed to create keyfile:\n{ex.Message}", "Keyfile Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                SetStatusText("Keyfile export failed", temporary: true, StatusMode.Error);
            }
        }

        // 1) UI handler: only handles the OpenFileDialog, then defers to the wrapper.
        private void OnLoadKeyfile(object sender, EventArgs e)
        {
            SecurityLogger.Log("Keyfile load initiated (UI).", category: "Keyfile", documentName: DocumentName);

            using var dialog = new OpenFileDialog
            {
                Title = "Load Keyfile",
                Filter = "Mango Keyfile (*.mwk)|*.mwk|All Files (*.*)|*.*",
                DefaultExt = "mwk",
                CheckFileExists = true,
                InitialDirectory = AppSettings.Get("keyfile save path", SaveLocation.User) ??
                                   Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            };

            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                SecurityLogger.Log("Keyfile load canceled by user.", category: "Keyfile", documentName: DocumentName);
                SetStatusText("Keyfile load canceled", temporary: true, StatusMode.Warning);
                return;
            }

            // Persist last-used folder from dialog flow
            AppSettings.Set("keyfile save path", Path.GetDirectoryName(dialog.FileName), SaveLocation.User);

            // Delegate actual work
            LoadKeyfileWrapper(dialog.FileName, checkDirty: true);
        }


        // 2) Shared wrapper: can be called from UI OR command-line flow.
        public bool LoadKeyfileWrapper(string path, bool checkDirty)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                SecurityLogger.Log("Keyfile load failed: empty path.", category: "Keyfile", documentName: DocumentName);
                SetStatusText("Keyfile load failed: empty path", temporary: true, StatusMode.Error);
                return false;
            }

            try
            {
                if (!File.Exists(path))
                    throw new FileNotFoundException("Keyfile not found.", path);

                CryptoWrapper.LoadKeyfile(path);

                // If this call didn't come from the dialog path, still remember the folder for next time.
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                    AppSettings.Set("keyfile save path", dir, SaveLocation.User);

                SecurityLogger.Log($"Keyfile successfully loaded from: {path}", category: "Keyfile", documentName: DocumentName);

                SetStatusText($"Keyfile loaded: {Path.GetFileName(path)}", temporary: true, StatusMode.Success);
                SetCipherLabelColorFromHint(CryptoWrapper.KeyfileHint);

                if (checkDirty && !IsDocumentEmpty())
                {
                    // Marks the working doc as dirty since crypto state changed.
                    // NOTE: When called from the CLI, both the file and keyfile are loaded as a package,
                    // so nothing should be marked dirty in that scenario.
                    MarkAsDirty("Keyfile loaded");
                }

                return true;
            }
            catch (Exception ex)
            {
                SecurityLogger.Log($"Keyfile load failed: {ex.Message}", category: "Keyfile", documentName: DocumentName);
                SetStatusText("Keyfile load failed", temporary: true, StatusMode.Error);

                // Show a concise, user-friendly error (keep details in log)
                Dialogs.ShieldDialog.Show("The specified keyfile could not be loaded.\n\nPlease check the file path and format.", "Keyfile Error");

                return false;
            }
            finally
            {
                UpdateTitle();
            }
        }

        private void OnUnloadKeyfile(object sender, EventArgs e)
        {
            if (CryptoWrapper.Keyfile != null)
            {
                CryptoWrapper.ResetKeyfile();
                SetStatusText("Keyfile unloaded", temporary: true, StatusMode.Information);
                SecurityLogger.Log("Keyfile unloaded by user.", category: "Keyfile", documentName: DocumentName);
                SetCipherLabelColorFromHint(CryptoWrapper.KeyfileHint);

                if (!IsDocumentEmpty())
                {
                    MarkAsDirty("Keyfile unloaded");
                }

                UpdateTitle();
            }
            else
            {
                SetStatusText("No keyfile loaded", temporary: true, StatusMode.Warning);
            }
        }

        private void OnChangePassword(object sender, EventArgs e)
        {
            // 🔒 Require current password if already set
            if (CryptoWrapper.Password != null)
            {
                bool canceled;
                byte[] current = PromptForPassword(verify: false, out canceled, "Enter your current password");

                if (canceled)
                    return;

                if (!current.SequenceEqual(CryptoWrapper.Password))
                {
                    MessageBox.Show("Incorrect password. Password was not changed.",
                        "Authentication Failed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                ClearBuffers(current); // 🧼 scrub current password
            }

            // ⚠️ Warn if clipboard contains MangoWriter content
            if (Clipboard.ContainsData("MangoEncrypted"))
            {
                try
                {
                    if (Clipboard.GetData("MangoEncrypted") is byte[] encrypted)
                    {
                        string decrypted;
                        byte[] aad = null;
                        try
                        {
                            decrypted = CryptoWrapper.Decrypt(encrypted, out aad);
                        }
                        catch { decrypted = null; }

                        if (decrypted != null && aad != null &&
                            Encoding.UTF8.GetString(aad) == "MangoWriter")
                        {
                            var result = MessageBox.Show(
                                "This action will invalidate the encrypted content currently on your clipboard.\n\nDo you want to continue?",
                                "Warning: Clipboard Data Will Be Lost",
                                MessageBoxButtons.YesNo,
                                MessageBoxIcon.Warning
                            );
                            if (result != DialogResult.Yes)
                                return; // User chose not to proceed

                        }
                    }
                }
                catch { /* Graceful fallback if clipboard inaccessible */ }
            }

            // 🔐 Prompt for new password (with verification)
            byte[] newPassword = PromptForPassword(verify: true, out bool newCanceled,
                "Enter your new password", "Confirm your new password");

            if (newCanceled || newPassword == null || newPassword.Length == 0)
                return;

            SetStatusText("Password changed", temporary: true, StatusMode.Information);
            SecurityLogger.Log("User changed session password.", category: "Security", documentName: DocumentName);

            // ✅ Store new password for session
            CryptoWrapper.Password = newPassword;

            // 🖊️ Mark document as dirty if a non-empty document is open
            //      This ensures the content will be re-encrypted using the new password
            if (!IsDocumentEmpty())
            {
                MarkAsDirty("Password changed");
            }
        }

        private void OnExport(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(textBox.Text))
            {
                MessageBox.Show("There is no content to export.", "Nothing to Export", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (!RequirePasswordGate("Export"))
                return;

            // 📂 Show SaveFileDialog with export options
            using (var dialog = new SaveFileDialog())
            {
                dialog.Title = "Export As...";
                dialog.Filter = "Text File (*.txt)|*.txt|Encrypted Zip (*.zip)|*.zip";
                dialog.DefaultExt = "txt";

                string baseName = Path.GetFileNameWithoutExtension(this.Text);
                if (string.IsNullOrWhiteSpace(baseName) || baseName == "Untitled")
                    baseName = $"MangoWriter_{DateTime.Now:yyyyMMdd_HHmmss}";

                dialog.FileName = baseName;

                if (dialog.ShowDialog() != DialogResult.OK)
                {
                    SecurityLogger.Log("Export dialog canceled.", category: "Export", documentName: DocumentName);
                    SetStatusText("Export canceled", temporary: true, StatusMode.Information);
                    return;
                }

                string selectedPath = dialog.FileName;
                string extension = Path.GetExtension(selectedPath).ToLowerInvariant();
                string content = textBox.Text;

                try
                {
                    if (extension == ".txt")
                    {
                        File.WriteAllText(selectedPath, content);
                        SecurityLogger.Log($"Exported as plaintext to {selectedPath}", category: "Export", documentName: DocumentName);
                        SetStatusText("Exported as plaintext", temporary: true, StatusMode.Success);
                    }
                    else if (extension == ".zip")
                    {
                        ExportHelper exportHelper = new ExportHelper(this);
                        bool success = exportHelper.ExportToEncryptedZip(selectedPath, content, CryptoWrapper.Password);

                        if (success)
                        {
                            SecurityLogger.Log($"Exported as encrypted ZIP to {selectedPath}", category: "Export", documentName: DocumentName);
                            SetStatusText("Exported as encrypted ZIP", temporary: true, StatusMode.Success);
                        }
                        else
                        {
                            SetStatusText("Export aborted", temporary: true, StatusMode.Warning);
                        }
                    }
                    else
                    {
                        MessageBox.Show("Unsupported export format.", "Export Failed",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);

                        SecurityLogger.Log($"Export failed — unsupported format: {extension}", category: "Export", documentName: DocumentName);
                        SetStatusText("Export failed — unsupported format", temporary: true, StatusMode.Error);
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Failed to export file: {ex.Message}", "Export Error",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);

                    SecurityLogger.Log($"Export error: {ex.Message}", category: "Export", documentName: DocumentName);
                    SetStatusText("Export failed — unexpected error", temporary: true, StatusMode.Error);
                }
            }
        }

        private static bool allowPlaintextClipboard = false;
        public static bool AllowPlaintextClipboard => allowPlaintextClipboard;

        private void OnAllowPlaintextClipboard(object sender, EventArgs e)
        {
            if (sender is not ToolStripMenuItem item) return;

            bool enabling = !item.Checked;

            if (enabling)
            {
                var result = ShieldDialogQuery.Show(
                    "Enabling plaintext clipboard will allow copied text to leave MangoWriter unencrypted.\n\n" +
                    "This may expose sensitive content to clipboard snooping, keyloggers, or other applications.\n\n" +
                    "This setting is temporary (not saved) and requires re-authentication now.\n\n" +
                    "Do you want to continue?",
                    "Clipboard Security Warning",
                    null, null, // Auto-size
                    ("Continue", DialogResult.OK),
                    ("Cancel", DialogResult.Cancel)
                );

                if (result != DialogResult.OK)
                    return; // user canceled

                // Password re-authorization (gate)
                if (!RequirePasswordGate("Plaintext Clipboard", saveDirty: false))
                    return; // auth failed/canceled

                allowPlaintextClipboard = true;
                item.Checked = true;

                SecurityLogger.Log("User enabled plaintext clipboard mode", "Security");
                SetStatusText("Plaintext clipboard enabled (temporary)", temporary: true, StatusMode.Warning);

                // (Optional) auto-disable after N minutes:
                // StartClipboardAutoDisableTimer(TimeSpan.FromMinutes(10));
            }
            else
            {
                // Disabling
                allowPlaintextClipboard = false;
                item.Checked = false;

                SecurityLogger.Log("User disabled plaintext clipboard mode", "Security");
                SetStatusText("Clipboard encryption restored", temporary: true, StatusMode.Success);
            }
        }

        private void OnAutoLock(object sender, EventArgs e)
        {
            var item = sender as ToolStripMenuItem;
            if (item == null) return;

            bool enabling = !item.Checked;

            if (enabling)
            {
                // Prefill with current (or defaults)
                int currentMinutes = AppSettings.Get("AutoLockMinutes", SaveLocation.User, "10") is string s && int.TryParse(s, out var m) ? m : 10;

                using (var dlg = new AutoLockDialog(currentMinutes))
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK)
                        return;

                    int minutes = dlg.TimeoutMinutes; // validated 1..120
                    AppSettings.Set("AutoLockEnabled", "true", SaveLocation.User);
                    AppSettings.Set("AutoLockMinutes", minutes.ToString(), SaveLocation.User);

                    AutoLockService.Enable(minutes);          // start/reset timer
                    item.Checked = true;

                    SecurityLogger.Log($"Auto-lock enabled ({minutes} min timeout)", "Security");
                    SetStatusText($"Auto-lock enabled ({minutes} min)", temporary: true, StatusMode.Success);
                }
            }
            else
            {
                AppSettings.Set("AutoLockEnabled", "false", SaveLocation.User);
                AutoLockService.Disable();
                item.Checked = false;

                SecurityLogger.Log("Auto-lock disabled", "Security");
                SetStatusText("Auto-lock disabled", temporary: true, StatusMode.Success);
            }
        }
        public static class AutoLockService
        {
            private static readonly IdleMessageFilter _filter = new IdleMessageFilter(ResetIdle);
            private static readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer { Interval = 1000 }; // 1s tick

            private static DateTime _lastInputUtc = DateTime.UtcNow;
            private static TimeSpan _timeout = TimeSpan.FromMinutes(10);
            private static bool _enabled;

            // Hooked in by app at startup:
            private static Func<bool> _isDocumentUnlocked;
            private static Action _performLock;

            public static void Initialize(Func<bool> isDocumentUnlocked, Action performLock)
            {
                _isDocumentUnlocked = isDocumentUnlocked ?? throw new ArgumentNullException(nameof(isDocumentUnlocked));
                _performLock = performLock ?? throw new ArgumentNullException(nameof(performLock));

                _timer.Tick -= OnTick;
                _timer.Tick += OnTick;

                // One-time global input filter to reset idle on any keyboard/mouse message
                Application.AddMessageFilter(_filter);
            }

            public static void Enable(int minutes)
            {
                if (minutes < 1) minutes = 1;
                if (minutes > 120) minutes = 120;

                _timeout = TimeSpan.FromMinutes(minutes);
                _lastInputUtc = DateTime.UtcNow;
                _enabled = true;
                _timer.Start();
            }

            public static void Disable()
            {
                _enabled = false;
                _timer.Stop();
            }

            public static void NotifyManualLock()
            {
                // Call this from your existing manual lock handler to stop timers while locked.
                _timer.Stop();
            }

            public static void NotifyUnlocked()
            {
                if (_enabled)
                {
                    _lastInputUtc = DateTime.UtcNow;
                    _timer.Start();
                }
            }

            private static void ResetIdle() => _lastInputUtc = DateTime.UtcNow;

            private static void OnTick(object sender, EventArgs e)
            {
                if (!_enabled || _isDocumentUnlocked == null || _performLock == null) return;
                if (!_isDocumentUnlocked()) return;

                if (DateTime.UtcNow - _lastInputUtc >= _timeout)
                {
                    _timer.Stop();          // prevent double-fire
                    _performLock();         // MUST call your existing lock: mask UI, wipe keys, clear MW clipboard/session
                }
            }

            // Captures keyboard/mouse activity app-wide to reset idle timer
            private sealed class IdleMessageFilter : IMessageFilter
            {
                private readonly Action _onInput;
                public IdleMessageFilter(Action onInput) { _onInput = onInput; }

                public bool PreFilterMessage(ref Message m)
                {
                    const int WM_MOUSEFIRST = 0x0200; // MouseMove
                    const int WM_MOUSELAST = 0x020D;
                    const int WM_KEYFIRST = 0x0100; // KeyDown
                    const int WM_KEYLAST = 0x0109;

                    int msg = m.Msg;
                    if ((msg >= WM_MOUSEFIRST && msg <= WM_MOUSELAST) ||
                        (msg >= WM_KEYFIRST && msg <= WM_KEYLAST))
                    {
                        _onInput?.Invoke();
                    }
                    return false; // don’t eat the message
                }
            }
        }

        private void InitializeAutoSave()
        {
            // Tell the service how to lock and when we’re unlocked
            AutoLockService.Initialize(
                isDocumentUnlocked: () => !_isLocked,
                performLock: () =>
                {
                    LockSession();  // mask screen, wipe keys, clear MW clipboard/session
                    SecurityLogger.Log("Auto-lock fired (inactivity)", "Security");
                    SetStatusText("Auto-locked due to inactivity", temporary: true, StatusMode.Warning);
                    AutoLockService.NotifyManualLock(); // stop timer while locked
                });

            // Restore persisted setting
            bool enabled = bool.TryParse(AppSettings.Get("AutoLockEnabled", SaveLocation.User, "false"), out var b) && b;
            int minutes = int.TryParse(AppSettings.Get("AutoLockMinutes", SaveLocation.User, "10"), out var m) ? m : 10;
            minutes = Math.Min(120, Math.Max(1, minutes));

            autoLockMenuItem.Checked = enabled;
            if (enabled) AutoLockService.Enable(minutes);
        }
        public class ExportHelper
        {
            private MainForm mainForm = null;
            public ExportHelper(MainForm mainForm)
            {
                this.mainForm = mainForm;
            }
            /// <summary>
            /// Creates an encrypted ZIP file containing the given plaintext content.
            /// </summary>
            /// <param name="zipPath">Full path to the destination .zip file.</param>
            /// <param name="plaintext">Plaintext content to embed inside the archive.</param>
            /// <param name="password">Encryption password (e.g., Crypto.Password).</param>
            public bool ExportToEncryptedZip(string zipPath, string plaintext, byte[] sessionPassword)
            {
                // 🔐 Prompt for export password (must not reuse session password)
                byte[] zipPassword = MainForm.PromptForPassword(verify: true, out bool canceled,
                    "Enter a new password for the exported ZIP file");

                if (canceled)
                {
                    SecurityLogger.Log("Export canceled by user at ZIP password prompt.", category: "Export", documentName: mainForm.DocumentName);
                    return false;
                }

                if (zipPassword == null || zipPassword.Length == 0)
                {
                    MessageBox.Show("Password cannot be empty.", "Export Aborted",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    SecurityLogger.Log("Export aborted — empty ZIP password entered.", category: "Export", documentName: mainForm.DocumentName);
                    return false;
                }

                if (zipPassword.SequenceEqual(sessionPassword))
                {
                    MessageBox.Show("Please choose a password different from your session password. This is required for secure export separation.",
                        "Password Reuse Not Allowed",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);

                    SecurityLogger.Log("Export aborted — user attempted to reuse session password.", category: "Export", documentName: mainForm.DocumentName);
                    Array.Clear(zipPassword, 0, zipPassword.Length);
                    return false;
                }

                using var fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write);
                using var zipStream = new ZipOutputStream(fs);

                // Set AES encryption level and password
                zipStream.Password = Encoding.UTF8.GetString(zipPassword); // Zip library likely expects string
                                                                           // zipStream.EncryptionMethod = EncryptionAlgorithm.Aes256;

                var entry = new ZipEntry(mainForm.DocumentName + ".txt")
                {
                    AESKeySize = 256,
                    CompressionMethod = CompressionMethod.Deflated,
                    DateTime = DateTime.Now
                };

                zipStream.PutNextEntry(entry);

                byte[] buffer = Encoding.UTF8.GetBytes(plaintext);
                zipStream.Write(buffer, 0, buffer.Length);
                zipStream.CloseEntry();

                SecurityLogger.Log($"Encrypted ZIP created at '{zipPath}'", category: "Export", documentName: mainForm.DocumentName);

                // 🧼 Clear zip password after use
                ClearBuffers(zipPassword);

                return true;
            }
        }

        public static class DialogHelpers
        {
            public static string ShowSecureKeyfileSaveDialog(IWin32Window owner)
            {
                // warn the user about safely storing the keyfile
                //    "Please choose a secure location (ideally on a removable USB drive)."
                //    "Keyfiles act as a second factor — losing it means losing access to encrypted documents.",
                Dialogs.SecurityReminderDialog.ShowReminder(owner);

                string lastPath = AppSettings.Get("keyfile save path", SaveLocation.User)
                                  ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

                using var dialog = new SaveFileDialog
                {
                    Title = "Create Keyfile",
                    Filter = "Mango Keyfile (*.mwk)|*.mwk",
                    DefaultExt = "mwk",
                    FileName = "mango.key.mwk",
                    AddExtension = true,
                    OverwritePrompt = true,
                    InitialDirectory = lastPath
                };

                if (dialog.ShowDialog(owner) == DialogResult.OK)
                {
                    string selectedDir = Path.GetDirectoryName(dialog.FileName);
                    AppSettings.Set("keyfile save path", selectedDir, SaveLocation.User);
                    return dialog.FileName;
                }

                return null; // User canceled or dialog failed
            }
        }
    }
}
