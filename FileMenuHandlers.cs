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

namespace MangoWriter
{

    using System;
    using System.IO;
    using System.Windows.Forms;
    using static MangoWriter.Dialogs;

    public partial class MainForm
    {
        private void OnNew(object sender, EventArgs e)
        {
            if (FakeLockOverlayActive())
                DestroyFakeLockOverlay();

            if (_isDirty)
            {
                var result = Dialogs.ConfirmSave(_filename);
                if (result == DialogResult.Yes)
                {
                    OnSave(sender, e);
                }
                else if (result == DialogResult.Cancel)
                {
                    return; // User chose to cancel
                }
            }
            textBox.Clear();
            _filename = null;
            MarkAsClean();
            UpdateTitle();

            // Start fresh tracking on the new document (we know there are no redactions yet)
            _redactionMonitor = new RedactionOverwriteMonitor(textBox, _filename);
            _redactionMonitor.StartTracking();
        }

        private void OnOpen(object sender, EventArgs e)
        {
            if (_isDirty)
            {
                var result = Dialogs.ConfirmSave(_filename);
                if (result == DialogResult.Yes)
                {
                    OnSave(sender, e);
                }
                else if (result == DialogResult.Cancel)
                {
                    return;
                }
            }

            using (var dlg = new OpenFileDialog())
            {
                dlg.Filter = "Encrypted Files (*.mwe)|*.mwe|Text Files (*.txt)|*.txt|All Files (*.*)|*.*";
                dlg.DefaultExt = "mwe";

                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    if (LoadFile(dlg.FileName))
                    {
                        if (recentFilesAdminMenuItem.Checked)
                        {
                            UpdateRecentFiles(dlg.FileName);
                        }
                        UpdateTitle();

                        // Start fresh tracking on the newly opened document
                        _redactionMonitor = new RedactionOverwriteMonitor(textBox, dlg.FileName);
                        if (_redactionMonitor.HasRedactions() == false)
                        {
                            _redactionMonitor.StartTracking();
                        }
                    }
                }
            }
        }

        private void OnSave(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(textBox.Text))
            {
                MessageBox.Show("There is no content to save.", "Nothing to Save", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // If no filename yet, or not a .mwe file, or credentials not set — silently route to Save As
            if (string.IsNullOrEmpty(_filename) ||
                !_filename.EndsWith(".mwe", StringComparison.OrdinalIgnoreCase) ||
                CryptoWrapper.Password == null)
            {
                OnSaveAs(sender, e);
            }
            else
            {
                #region Redaction Overwrite Check
                // Before Save — check for redaction overwrite risk
                if (_redactionMonitor.CheckWarning() && _redactionMonitor.Overwrite(_filename))
                {
                    var choice = RedactionOverwriteDialog.Show();
                    if (choice == RedactionSaveChoice.Cancel)
                        return;

                    if (choice == RedactionSaveChoice.SaveAs)
                    {
                        OnSaveAs(sender, e);
                        return;
                    }

                    // else just continue to Save
                }

                // see if this file contains redactions
                if (_redactionMonitor.HasRedactions())
                    // the user has successfully saved the redacted file, so we can now end tracking
                    _redactionMonitor.EndTracking();
                #endregion Redaction Overwrite Check

                // 💾 Save the encrypted file
                SaveToFile(_filename);
                _isDirty = false;
                if (recentFilesAdminMenuItem.Checked)
                {
                    UpdateRecentFiles(_filename);
                }
                UpdateTitle();
            }
        }

        private void OnSaveAs(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(textBox.Text))
            {
                MessageBox.Show("There is no content to save.", "Nothing to Save", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (var dlg = new SaveFileDialog())
            {
                dlg.FileName = string.IsNullOrEmpty(_filename) ? "Untitled" : Path.GetFileNameWithoutExtension(_filename);
                dlg.DefaultExt = "mwe";          // no dot
                dlg.AddExtension = true;
                dlg.Filter = "Mango Writer (*.mwe)|*.mwe";

                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    // make sure password is set
                    if (CryptoWrapper.Password == null)
                    {
                        bool canceled;
                        byte[] testPassword = MainForm.PromptForPassword(CryptoWrapper.PasswordVerify(), out canceled);
                        if (canceled || testPassword == null || testPassword.Length == 0)
                            return;

                        CryptoWrapper.Password = testPassword;
                    }

                    #region Redaction Overwrite Check
                    // Before Save As — caution on saving without having an original file
                    if (_redactionMonitor.CheckWarning() && _redactionMonitor.Overwrite(dlg.FileName))
                    {
                        var choice = RedactionUnSavedDialog.Show();
                        if (choice != RedactionSaveChoice.Save)
                            return;

                        // just continue to Save As
                    }

                    // see if this file contains redactions
                    if (_redactionMonitor.HasRedactions())
                        // the user has successfully saved the redacted file, so we can now end tracking
                        _redactionMonitor.EndTracking();
                    #endregion Redaction Overwrite Check

                    // 💾 Save the encrypted file
                    var path = dlg.FileName.Trim();
                    var ext = Path.GetExtension(path);
                    if (string.IsNullOrEmpty(ext) || !ext.Equals(".mwe", StringComparison.OrdinalIgnoreCase))
                        path = Path.ChangeExtension(path, "mwe"); // ensures exactly one .mwe
                    SaveToFile(dlg.FileName);
                    _isDirty = false;
                    if (recentFilesAdminMenuItem.Checked)
                    {
                        UpdateRecentFiles(dlg.FileName);
                    }
                    UpdateTitle();
                }
            }
        }

    }
}

