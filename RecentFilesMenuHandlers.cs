/*
 * MangoWriter
 * Copyright (c) Tomasello Software
 * SPDX-License-Identifier: MIT
 */

namespace MangoWriter
{
    using System;
    using System.Drawing;
    using System.IO;
    using System.Reflection;
    using System.Text.Json;
    using System.Windows.Forms;

    public partial class MainForm
    {
        private void OnRecentFilesToggled(object sender, EventArgs e)
        {
            bool enabled = recentFilesAdminMenuItem.Checked;
            AppSettings.Set("TrackRecentFiles", enabled.ToString(), SaveLocation.User);
            recentFilesAdminMenuItem.Image = enabled
                ? Image.FromStream(Assembly.GetExecutingAssembly().GetManifestResourceStream("MangoWriter.Folder-teal-private.ico"))
                : Image.FromStream(Assembly.GetExecutingAssembly().GetManifestResourceStream("MangoWriter.Folder-red-private.ico"));
            SetStatusText("Recent Files tracking " + (enabled ? "enabled" : "disabled"), temporary: true, StatusMode.Information);
        }

        private void OnRecentFileClicked(object sender, EventArgs e)
        {
            if (sender is ToolStripMenuItem menuItem && menuItem.Tag is string filePath)
            {
                if (!File.Exists(filePath))
                {
                    MessageBox.Show($"File not found: {filePath}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    RemoveRecentFile(filePath);
                    return;
                }

                if (_isDirty)
                {
                    var result = Dialogs.ConfirmSave(_filename);
                    if (result == DialogResult.Yes)
                    {
                        OnSave(sender, e);

                        // if it's still dirty, then cancled the SaveAs, don't continue
                        if (_isDirty)
                            return;
                    }
                    else if (result == DialogResult.Cancel)
                    {
                        return;
                    }
                }

                if (LoadFile(filePath))
                {
                    if (recentFilesAdminMenuItem.Checked)
                    {
                        UpdateRecentFiles(filePath);
                    }
                    UpdateTitle();

                    // Start fresh tracking on the newly opened document
                    _redactionMonitor = new RedactionOverwriteMonitor(textBox, filePath);
                    if (_redactionMonitor.HasRedactions() == false)
                    {
                        _redactionMonitor.StartTracking();
                    }
                }
            }
        }

        private void UpdateRecentFiles(string filePath)
        {
            string recentFilesJson = AppSettings.Get("RecentFiles", SaveLocation.User);
            var recentFiles = string.IsNullOrEmpty(recentFilesJson)
                ? new List<string>()
                : JsonSerializer.Deserialize<List<string>>(recentFilesJson);
            recentFiles.Remove(filePath); // Remove duplicate
            recentFiles.Insert(0, filePath); // Add to top
            while (recentFiles.Count > MAX_RECENT_FILES)
            {
                recentFiles.RemoveAt(recentFiles.Count - 1); // Remove oldest
            }
            AppSettings.Set("RecentFiles", JsonSerializer.Serialize(recentFiles), SaveLocation.User);
        }

        private void RemoveRecentFile(string filePath)
        {
            string recentFilesJson = AppSettings.Get("RecentFiles", SaveLocation.User);
            if (!string.IsNullOrEmpty(recentFilesJson))
            {
                var recentFiles = JsonSerializer.Deserialize<List<string>>(recentFilesJson);
                if (recentFiles != null)
                {
                    recentFiles.Remove(filePath);
                    AppSettings.Set("RecentFiles", JsonSerializer.Serialize(recentFiles), SaveLocation.User);
                }
            }
        }
    }
}
