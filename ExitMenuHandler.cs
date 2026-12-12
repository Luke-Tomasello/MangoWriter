/*
 * MangoWriter
 * Copyright (c) Tomasello Software
 * SPDX-License-Identifier: MIT
 */

namespace MangoWriter
{
    public partial class MainForm
    {
        // ✅ Track if exit was explicitly triggered
        private bool _isExiting = false;

        private void OnExit(object sender, EventArgs e)
        {
            // 🔒 If locked AND dirty → require unlock before any destructive action
            if (_isLocked && _isDirty)
            {
                UnlockSession(); // prompt; may leave _isLocked == true if user cancels or fails

                // Still locked? Abort exit (prevents a passerby from discarding edits)
                if (_isLocked)
                {
                    SetStatusText("Exit canceled — document locked with unsaved changes.", temporary: true, StatusMode.Warning);
                    SecurityLogger.Log("Exit attempt blocked: locked + dirty (unlock canceled/failed).",
                        category: "Security", documentName: DocumentName);
                    return;
                }
                // else: successfully unlocked → continue with normal dirty handling below
            }

            // 🔒 If locked AND NOT dirty → allow close without forcing unlock
            if (_isLocked && !_isDirty)
            {
                // Do NOT restore any clipboard backup; discard it securely
                if (_clipboardBackup != null)
                {
                    Utilities.Utilities.ClearBuffers(_clipboardBackup);
                    _clipboardBackup = null;
                }

                // Optional: explicitly teardown visuals (not required; Form.Dispose will handle it)
                // DestroyLockOverlay();
                // DestroyScreenMask();

                // Wipe sensitive state and exit
                _isExiting = true;          // allow FormClosing to proceed if you gate on this
                ClearSensitiveData();
                Application.Exit();         // triggers FormClosing/FormClosed
                return;
            }

            // 🔓 Unlocked: handle unsaved changes normally
            if (_isDirty)
            {
                var result = MessageBox.Show(
                    "You have unsaved changes. Do you really want to exit without saving?",
                    "Unsaved Changes",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);

                if (result == DialogResult.No)
                    return;
            }

            // 🧹 Final cleanup and exit
            _isExiting = true;
            ClearSensitiveData();
            Application.Exit();
        }

        // Event handler for FormClosing
        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (_isExiting)
            {
                return; // ✅ Exit was explicitly triggered and validated
            }

            // ❌ User clicked the close box — reroute through OnExit
            e.Cancel = true; // Block shutdown for now
            OnExit(null, EventArgs.Empty); // This may re-trigger FormClosing if exit is allowed
        }

        // Event handler for FormClosed
        private void OnFormClosed(object sender, FormClosedEventArgs e)
        {
            // 📋 Check clipboard for Mango-encrypted content
            if (OwnedClipboardData(out byte[] encryptedBytes))
            {
                // 🔐 Wipe encrypted clipboard content
                Clipboard.Clear();
            }

            // Optional: save app settings, release unmanaged resources, etc.
        }

        private void ClearSensitiveData()
        {
            CryptoWrapper.ClearSensitiveData();
            _maskedBackupText = null;
            _clipboardBackup = null;
        }

    }
}
